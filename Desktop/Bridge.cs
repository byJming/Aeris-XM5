using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace Aeris
{
    internal sealed class FlyoutOptions
    {
        public string Mode { get; set; }
        public bool Media { get; set; }
        internal static bool Valid(string mode) => mode == "auto" || mode == "manual" || mode == "off";
    }

    public sealed partial class Bridge : IDisposable
    {
        static bool Supported(string name) => name == "WH-1000XM5" || name == "WH-1000XM6";
        const string Toggle = "connect_toggle";
        const string Offline = "耳机服务尚未连接，请稍后重试。";
        const string GuardUnavailable = "无法读取外放保护配置，请检查个人配置文件。";
        const int MaxFrame = 4 * 1024 * 1024;
        static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        // Commands are serialized, including each read/modify/write pair. A
        // pending response belongs to exactly one connection, never its retry.
        sealed class Session
        {
            internal readonly NamedPipeClientStream Pipe;
            internal TaskCompletionSource<Json> Reply;
            internal long Id;
            internal bool Ready;
            internal bool Quitting;
            internal long OrbitStream;
            internal string OrbitModel;
            internal Session(string name)
            {
                Pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
                    PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            }
        }

        readonly string name;
        readonly string serverPath;
        readonly object gate = new object();
        readonly SemaphoreSlim commands = new SemaphoreSlim(1, 1);
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        Session current;
        bool started;
        long nextStream;
        public event Action<Headset> Changed;
        public event Action<string> Failed;
        public event Action Exiting;

        public Bridge() : this(UserPipe(), Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bluecaster-core.exe")) { }
        internal Bridge(string pipeName, string expectedServer) { name = pipeName; serverPath = expectedServer; }

        [DllImport("kernel32.dll")]
        static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

        // Resolve the PID from the connected pipe before sending even the hello.
        // Another installation can use the same instance name and user SID.
        bool LocalServer(NamedPipeClientStream pipe)
        {
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid)) return false;
            try
            {
                using (var server = Process.GetProcessById(checked((int)pid)))
                using (var self = Process.GetCurrentProcess())
                    return !server.HasExited && server.SessionId == self.SessionId &&
                        string.Equals(server.MainModule?.FileName, serverPath, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        static string UserPipe()
        {
            using (var user = WindowsIdentity.GetCurrent())
                return "bluecaster-" + user.User.Value + "-aeris-preview";
        }

        public void Start()
        {
            lock (gate)
            {
                if (started || stop.IsCancellationRequested) return;
                started = true;
                Task.Run(Run);
            }
        }

        public void Dispose()
        {
            stop.Cancel();
            Session s;
            lock (gate) s = current;
            s?.Pipe.Dispose();
        }

        async Task Run()
        {
            string lastFailure = null;
            while (!stop.IsCancellationRequested)
            {
                var s = new Session(name);
                string failure = null;
                try
                {
                    lock (gate)
                    {
                        if (stop.IsCancellationRequested) return;
                        current = s;
                    }
                    s.Pipe.Connect(750);
                    if (!LocalServer(s.Pipe)) throw new UnauthorizedAccessException();
                    Json initial;
                    using (var deadline = new CancellationTokenSource(5000))
                    using (deadline.Token.Register(s.Pipe.Dispose))
                    {
                        await Send(s.Pipe, new { type = "hello", protocol = 1, client = "aeris-preview/1.0" });
                        var welcome = await Receive(s.Pipe);
                        if (Text(welcome, "type") != "welcome" || Number(welcome, "protocol") != 1 ||
                            !Text(welcome, "server").StartsWith("bluecaster-core/", StringComparison.Ordinal))
                            throw new InvalidDataException();
                        initial = await Receive(s.Pipe);
                    }
                    lastFailure = null;
                    await Listen(s, initial);
                }
                catch (TimeoutException) { } // Normal while the core is starting.
                catch (UnauthorizedAccessException) { failure = "无法验证耳机服务，请确认服务来自当前应用目录。"; }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
                catch (Exception) { failure = "耳机服务返回的数据异常，正在重新连接。"; }
                finally
                {
                    lock (gate)
                    {
                        current = null;
                        s.Reply?.TrySetResult(null);
                    }
                    s.Pipe.Dispose();
                }
                if (stop.IsCancellationRequested) break;
                if (s.Ready) Changed?.Invoke(new Headset());
                if (failure != null && failure != lastFailure && !s.Quitting)
                {
                    lastFailure = failure;
                    Failed?.Invoke(failure);
                }
                try { await Task.Delay(600, stop.Token); }
                catch (OperationCanceledException) { break; }
            }
        }

        // Only the reader touches the event snapshot. Responses to explicit
        // state.snapshot requests are separate objects, safe to edit in Command.
        async Task Listen(Session s, Json frame)
        {
            if (Text(frame, "type") != "snapshot") throw new InvalidDataException();
            Json state = null;
            long revision = -1;
            while (!stop.IsCancellationRequested)
            {
                bool changed = false;
                switch (Text(frame, "type"))
                {
                    case "snapshot":
                        state = Require(frame, "state");
                        revision = Revision(frame);
                        changed = true;
                        break;
                    case "response":
                        lock (gate)
                            if (s.Id == Number(frame, "id")) s.Reply?.TrySetResult(frame);
                        break;
                    case "event":
                        var item = Require(frame, "event");
                        var kind = Text(item, "kind");
                        if (kind == "bye")
                        {
                            Exiting?.Invoke();
                            return;
                        }
                        long next = Revision(frame);
                        if (next <= revision) break; // Duplicate or transient event.
                        // A request snapshot lacks a revision. Reopen the subscription
                        // on a gap to get a consistent snapshot and revision together.
                        if (next != revision + 1) return;
                        revision = next;
                        if (kind == "profiles")
                        {
                            var value = Require(item, "value");
                            state["profiles"] = Get(value, "profiles");
                            state["active_profile"] = Get(value, "active_profile");
                            changed = true;
                        }
                        else if (kind == "stream" || kind == "settings" || kind == "hotkeys_failed")
                        {
                            state[kind] = Get(item, "value");
                            changed = true;
                        }
                        break;
                    default: throw new InvalidDataException();
                }
                if (changed)
                {
                    var view = View(state);
                    var stream = Require(state, "stream");
                    bool target = view.State == "streaming" && view.Model.Length != 0 && Text(stream, "profile") == view.Model &&
                        Get(stream, "broadcast") == null && Get(stream, "info") is Json info &&
                        Get(info, "le") == null;
                    lock (gate)
                    {
                        if (!target) s.OrbitStream = 0;
                        else if (s.OrbitStream == 0 || s.OrbitModel != view.Model)
                        {
                            s.OrbitStream = ++nextStream;
                            s.OrbitModel = view.Model;
                        }
                        view.OrbitStream = s.OrbitStream;
                        s.Ready = true;
                    }
                    Changed?.Invoke(view);
                }
                frame = await Receive(s.Pipe);
            }
        }

        internal async Task<FlyoutOptions> FlyoutSettings(string mode = null, bool media = true)
        {
            if (mode != null && !FlyoutOptions.Valid(mode))
                throw new InvalidOperationException("悬浮窗模式无效。");
            Session s;
            lock (gate) s = current;
            if (s == null || !s.Ready || !await commands.WaitAsync(5000).ConfigureAwait(false))
                throw new InvalidOperationException(Offline);
            try
            {
                object args = mode == null ? (object)new { action = "get" } : new { action = "set", mode, media };
                var reply = await Request(s, "aeris.flyout", args).ConfigureAwait(false);
                var data = Require(reply, "result");
                var saved = Text(data, "mode");
                if (!FlyoutOptions.Valid(saved) || !(Get(data, "media") is bool enabled))
                    throw new InvalidOperationException("悬浮窗配置无效。");
                return new FlyoutOptions { Mode = saved, Media = enabled };
            }
            catch (IOException) { throw new InvalidOperationException(Offline); }
            catch (ObjectDisposedException) { throw new InvalidOperationException(Offline); }
            catch (InvalidDataException) { throw new InvalidOperationException("无法读取悬浮窗设置。"); }
            finally { commands.Release(); }
        }

        // A drag from before a disconnect must not be replayed after reconnect.
        internal async Task FlyoutVolume(long stream, int volume)
        {
            if (volume < 0 || volume > 127) throw new InvalidOperationException("音量超出可调范围。");
            if (!await commands.WaitAsync(500).ConfigureAwait(false)) throw new InvalidOperationException(Offline);
            try
            {
                Session s;
                lock (gate)
                {
                    s = current;
                    if (stream == 0 || s == null || s.OrbitStream != stream) throw new InvalidOperationException(Offline);
                }
                await Request(s, "stream.set_volume", new { volume }).ConfigureAwait(false);
            }
            catch (IOException) { throw new InvalidOperationException(Offline); }
            catch (ObjectDisposedException) { throw new InvalidOperationException(Offline); }
            finally { commands.Release(); }
        }

        public async Task<string> Tone(string action, string data = "")
        {
            Session s;
            lock(gate) s=current;
            if (s==null || !s.Ready || !await commands.WaitAsync(5000).ConfigureAwait(false))
                throw new InvalidOperationException(Offline);
            try
            {
                var response=await Request(s,"aeris.tone",new{action,data}).ConfigureAwait(false);
                return Serializer().Serialize(Require(response,"result"));
            }
            catch (IOException){throw new InvalidOperationException(Offline);}
            catch (ObjectDisposedException){throw new InvalidOperationException(Offline);}
            finally {commands.Release();}
        }

        public async Task Command(string op, int value = 0, string text = null)
        {
            Session s;
            lock (gate)
            {
                s = current;
                if (s == null || !s.Ready || stop.IsCancellationRequested)
                    throw new InvalidOperationException(Offline);
            }
            if (!await commands.WaitAsync(6000).ConfigureAwait(false))
                throw new InvalidOperationException("上一项操作尚未完成，请稍后再试。");
            try
            {
                await Execute(s, op, value, text).ConfigureAwait(false);
            }
            catch (IOException) { throw new InvalidOperationException(Offline); }
            catch (ObjectDisposedException) { throw new InvalidOperationException(Offline); }
            catch (InvalidDataException) { throw new InvalidOperationException("耳机配置不完整，请重新连接服务。"); }
            finally { commands.Release(); }
        }

        async Task Execute(Session s, string op, int value, string text)
        {
            switch (op)
            {
                case "quit": await Request(s, "app.quit").ConfigureAwait(false); return;
                case "stop": await Request(s, "stream.stop").ConfigureAwait(false); return;
                case "volume":
                    if (value < 0 || value > 127) throw new InvalidOperationException("音量超出可调范围。");
                    await Request(s, "stream.set_volume", new { volume = value }).ConfigureAwait(false);
                    return;
                case "start": case "quality": case "auto": case "hotkey": case "protect": break;
                default: throw new InvalidOperationException("不支持此操作。");
            }

            // settings.set and profile.save replace whole objects. Never rebuild
            // either from the display model or the potentially stale event cache.
            var snapshot = Require(await Request(s, "state.snapshot").ConfigureAwait(false), "result");
            var settings = Require(snapshot, "settings");
            var profile = FindProfile(snapshot);
            if (profile == null) throw new InvalidOperationException("找不到支持的耳机配置，请重新配对。");
            if ((op == "start" || op == "quality" || (op == "auto" && value == 1) ||
                (op == "hotkey" && !string.IsNullOrEmpty(text))) && !CanProtect(settings))
                throw new InvalidOperationException(GuardUnavailable);
            switch (op)
            {
                case "start":
                    await Request(s, "stream.start", new { profile = Text(profile, "name") }).ConfigureAwait(false);
                    return;
                case "quality":
                    if (text != "abr" && text != "sq" && text != "hq")
                        throw new InvalidOperationException("请选择有效的 LDAC 音质。");
                    if (Flag(settings, "auto_codec") || !Text(profile, "codec").Equals("ldac", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("当前配置未指定 LDAC，无法切换音质。");
                    if (Quality(profile) == text) return;
                    profile["quality"] = text == "sq" ? "sq" : "hq";
                    profile["abr"] = text == "abr";
                    await Request(s, "profile.save", new { profile, original_name = Text(profile, "name") }).ConfigureAwait(false);
                    return;
                case "auto":
                    if (value != 0 && value != 1) throw new InvalidOperationException("自动连接设置无效。");
                    settings["connect_at_startup"] = settings["auto_reconnect"] = value == 1;
                    break;
                case "hotkey":
                    var keys = Require(settings, "hotkeys");
                    if (text == "") keys.Remove(Toggle);
                    else keys[Toggle] = Shortcut(text);
                    break;
                case "protect":
                    if (value != 0 && value != 1) throw new InvalidOperationException("外放保护设置无效。");
                    if (!CanProtect(settings)) throw new InvalidOperationException(GuardUnavailable);
                    if (Flag(settings, "mute_output") == (value == 1)) return;
                    settings["mute_output"] = value == 1;
                    break;
            }
            await Request(s, "settings.set", new { settings }).ConfigureAwait(false);
        }

        async Task<Json> Request(Session s, string method, object parameters = null, int timeoutMs = 5000)
        {
            var reply = new TaskCompletionSource<Json>(TaskCreationOptions.RunContinuationsAsynchronously);
            long id;
            lock (gate)
            {
                if (s != current || s.Quitting || stop.IsCancellationRequested)
                    throw new InvalidOperationException(Offline);
                s.Reply = reply;
                id = ++s.Id;
                s.Quitting = method == "app.quit";
            }
            using (var deadline = new CancellationTokenSource(timeoutMs))
            using (deadline.Token.Register(() => { reply.TrySetResult(null); s.Pipe.Dispose(); }))
            {
                var req = new Json { ["type"] = "request", ["method"] = method, ["id"] = id };
                if (parameters != null) req["params"] = parameters;
                if (method=="aeris.tone" && parameters!=null)
                    await Task.Run(()=>Send(s.Pipe,req)).ConfigureAwait(false);
                else await Send(s.Pipe, req).ConfigureAwait(false);
                var response = await reply.Task.ConfigureAwait(false);
                if (deadline.IsCancellationRequested)
                    throw new InvalidOperationException("耳机服务响应超时，请稍后再试。");
                // app.quit can close the pipe before sending its response.
                if (response == null)
                {
                    if (s.Quitting) return null;
                    throw new InvalidOperationException(Offline);
                }
                if (Get(response, "error") is Json error)
                {
                    lock (gate) s.Quitting = false;
                    switch (Text(error, "code"))
                    {
                        case "profile.not_found": throw new InvalidOperationException("找不到耳机配置。");
                        case "stream.busy": throw new InvalidOperationException("耳机正在连接，请稍后再试。");
                        case "adapter.uac_cancelled": throw new InvalidOperationException("已取消管理员授权，请刷新适配器列表。");
                        case "adapter.restore_other_radio": throw new InvalidOperationException("已恢复驱动，Windows 正在使用另一个适配器。请在系统设置中确认。");
                        case "adapter.driver_failed": throw new InvalidOperationException("未能切换驱动。请保留 Data，刷新后核对适配器状态。");
                        case "firmware.download_failed": throw new InvalidOperationException("固件下载或校验失败，请检查网络并重试。");
                        case "adapter.init_failed": case "adapter.driver_missing":
                            throw new InvalidOperationException("适配器未就绪，请检查 WinUSB 和厂商固件。");
                        case "settings.save_failed": case "profile.save_failed": throw new InvalidOperationException("无法保存设置，请检查 Data 文件夹的写入权限。");
                        case "settings.output_mute_failed": throw new InvalidOperationException("扬声器静音失败，外放保护未开启。请检查 Windows 默认输出。");
                        case "flyout.damaged": throw new InvalidOperationException("悬浮窗设置损坏，已保留原文件。");
                        case "flyout.unavailable": throw new InvalidOperationException("当前核心不支持悬浮窗。");
                        case "flyout.invalid": throw new InvalidOperationException("悬浮窗设置无效。");
                        case "flyout.save": throw new InvalidOperationException("无法保存悬浮窗设置。");
                        case "tone.write": throw new InvalidOperationException("无法保存调音设置，请检查 Data 文件夹。");
                        case "tone.invalid": throw new InvalidOperationException("调音参数无效或超出数量上限。");
                        case "tone.damaged": throw new InvalidOperationException("调音配置无法读取。已保留原文件并切回原声。");
                        case "tone.disconnected": throw new InvalidOperationException("请先连接耳机，再开始试听。");
                        case "tone.format": throw new InvalidOperationException("试听需要 48 kHz 双声道。若刚连接，请稍等一秒再试。");
                        default: throw new InvalidOperationException("耳机服务无法完成操作，请稍后再试。");
                    }
                }
                return response;
            }
        }

        static string Shortcut(string text)
        {
            var parts = (text ?? "").ToLowerInvariant().Split('+').Select(p => p.Trim()).ToArray();
            var mods = new[] { "ctrl", "alt", "shift", "win" };
            var present = mods.Where(parts.Contains).ToArray();
            if (present.Length == 0 || present.Length != parts.Length - 1 || !Regex.IsMatch(parts.Last(),
                @"\A([a-z0-9]|f([1-9]|1[0-9]|2[0-4])|space|page(up|down)|home|end|up|down|left|right|insert|delete|num([0-9]|multiply|add|subtract|decimal|divide))\z"))
                throw new InvalidOperationException("请使用组合键，例如 Ctrl + Alt + B。");
            return string.Join("+", present) + "+" + parts.Last();
        }

        static object Get(Json obj, string key) =>
            obj != null && obj.TryGetValue(key, out var value) ? value : null;
        static Json Require(Json obj, string key) => Get(obj, key) as Json ?? throw new InvalidDataException();
        static string Text(Json obj, string key) => Get(obj, key) as string ?? "";
        static bool Flag(Json obj, string key) => Get(obj, key) is bool flag && flag;
        static int? Number(Json obj, string key) => Get(obj, key) as int?;
        static long Revision(Json frame) => Get(frame, "rev") is long n ? n : Number(frame, "rev") ?? throw new InvalidDataException();
        // False is an explicit choice. Missing or malformed values are not.
        static bool CanProtect(Json s) => Flag(s, "developer_mode") && Flag(s, "volume_mixer") && Get(s, "mute_output") is bool;
        static string Quality(Json p) => Flag(p, "abr") ? "abr" : Text(p, "quality");
        // Reusing Data with an older build can leave both models in the list.
        // Prefer the live stream, or the selected model when pairing, over list order.
        static Json FindProfile(Json state, string pairingModel = null)
        {
            if (!(Get(state, "profiles") is object[] profiles)) return null;
            var stream = Get(state, "stream") as Json;
            string status = Text(stream, "state");
            bool live = status == "connecting" || status == "streaming" || status == "reconnecting";
            string preferred = pairingModel ?? (live ? Text(stream, "profile") : "");
            string active = Text(state, "active_profile");
            Json fallback = null;
            foreach (var profile in profiles.OfType<Json>())
            {
                string name = Text(profile, "name");
                if (!Supported(name) || Flag(profile, "le_audio")) continue;
                if (name == preferred) return profile;
                if (fallback == null || name == active) fallback = profile;
            }
            return fallback;
        }

        static Headset View(Json state)
        {
            var stream = Require(state, "stream");
            var info = Get(stream, "info") as Json;
            var settings = Require(state, "settings");
            var profile = FindProfile(state);
            return new Headset
            {
                Model = Text(profile, "name"),
                Online = true, State = Text(stream, "state"), Message = Text(Get(stream, "message") as Json, "key"),
                NeedsPairing = profile == null || Get(settings, "setup_done") is false,
                Battery = Number(stream, "battery"), Volume = Number(stream, "volume"),
                Codec = Text(info, "codec"), Bitrate = Number(stream, "slow_link") ?? Number(info, "bitrate_kbps") ?? 0,
                Rate = Number(info, "sample_rate") ?? 0, Bits = Number(info, "bits") ?? 0,
                Channels = Number(info, "channels") ?? 0,
                Quality = Quality(profile), AutoConnect = Flag(settings, "connect_at_startup"),
                AutoReconnect = Flag(settings, "auto_reconnect"), GuardAvailable = CanProtect(settings),
                MuteOutput = CanProtect(settings) && Flag(settings, "mute_output"),
                Hotkey = Text(Get(settings, "hotkeys") as Json, Toggle),
                HotkeyFailed = (Get(state, "hotkeys_failed") as object[])?.Contains(Toggle) == true
            };
        }

        static JavaScriptSerializer Serializer() => new JavaScriptSerializer { MaxJsonLength = MaxFrame };

        static async Task Send(Stream pipe, object message)
        {
            var payload = Utf8.GetBytes(Serializer().Serialize(message));
            if (payload.Length > MaxFrame) throw new InvalidDataException();
            var frame = new byte[payload.Length + 4];
            BitConverter.GetBytes(payload.Length).CopyTo(frame, 0);
            payload.CopyTo(frame, 4);
            await pipe.WriteAsync(frame, 0, frame.Length).ConfigureAwait(false);
        }

        static async Task<Json> Receive(Stream pipe)
        {
            var header = await Read(pipe, 4).ConfigureAwait(false);
            int size = BitConverter.ToInt32(header, 0);
            if (size < 2 || size > MaxFrame) throw new InvalidDataException();
            var payload = await Read(pipe, size).ConfigureAwait(false);
            return Serializer().DeserializeObject(Utf8.GetString(payload)) as Json ?? throw new InvalidDataException();
        }

        static async Task<byte[]> Read(Stream pipe, int length)
        {
            var bytes = new byte[length];
            int offset = 0;
            while (offset < length)
            {
                int count = await pipe.ReadAsync(bytes, offset, length - offset).ConfigureAwait(false);
                if (count == 0) throw new EndOfStreamException();
                offset += count;
            }
            return bytes;
        }
    }
}
