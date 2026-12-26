using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using Windows.Data.Json;

namespace Aeris
{
    // The shell owns login startup. The core must never register itself,
    // since a direct launch would use BlueCaster's ordinary profile.
    static class EngineHost
    {
        const string Instance = "aeris-preview";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunValue = "AerisXM5Preview";
        const string Conflict = "已有其他蓝牙音频服务运行，请先退出再试。";
        const string KeepEntry = "登录启动项已由其他程序占用，未更改。";
        static readonly string App = AppDomain.CurrentDomain.BaseDirectory;
        static readonly string Core = Path.Combine(App, "bluecaster-core.exe");
        static readonly string Shell = Path.Combine(App, "bluecaster.exe");
        static readonly string Root = Path.GetFullPath(Path.Combine(App, ".."));
        static readonly string Data = Path.Combine(Root, "Data");
        static readonly string Login = "\"" + Shell + "\" --background";
        static readonly object Gate = new object();

        public static bool IsRunning => Inspect(false);

        // An inaccessible process is a conflict, never permission to launch
        // another copy. A process which has already exited is harmless.
        static bool Inspect(bool exclusive)
        {
            bool local = false, other = false;
            int session;
            using (var me = Process.GetCurrentProcess()) session = me.SessionId;
            foreach (var p in Process.GetProcessesByName("bluecaster-core"))
            using (p)
            {
                try
                {
                    if (p.HasExited) continue;
                    if (!local && p.SessionId == session &&
                        string.Equals(p.MainModule?.FileName, Core, StringComparison.OrdinalIgnoreCase))
                        local = true;
                    else other = true;
                }
                catch (Win32Exception) { other = true; }
                catch (InvalidOperationException) { other = true; }
            }
            if (exclusive && other) throw new InvalidOperationException(Conflict);
            return local;
        }

        static bool MutexPresent(string prefix)
        {
            if (!Mutex.TryOpenExisting(@"Local\" + prefix + "-" + Instance, MutexRights.Synchronize, out var mutex))
                return false;
            mutex.Dispose();
            return true;
        }

        static void OrdinaryUser()
        {
            using (var user = WindowsIdentity.GetCurrent())
                if (new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
                    throw new InvalidOperationException("请以普通用户身份打开应用。");
        }

        // No machine-specific profile is shipped. Create only in a new, empty
        // folder. Never regenerate over a damaged or partially moved installation.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void CreateProfile(string data, string path)
        {
            Directory.CreateDirectory(data);
            if (Directory.GetFileSystemEntries(data).Length != 0)
                throw new InvalidOperationException("Data 中已有其他资料，但缺少设置文件。请保留原目录并重新完整解压。");
            var defaults = new {
                schema_version = 10, language = "zh-CN", start_with_windows = false,
                setup_done = false, check_updates_on_startup = false, notify_connected = false,
                debug_mode = true, volume_mixer = true, output_mute = true, volume_sync = false,
                auto_codec = false, connect_at_startup = false, auto_reconnect = false,
                away_reconnect_mode = "off", away_reconnect_minutes = 1, away_reconnect_count = 10,
                le_mode = "classic", le_audio_experimental = false, afh = "auto",
                media_keys = true, tray_click_opens_window = true,
                dev_overrides = new { idle_suspend_secs = 0 },
                hotkeys = new { connect_toggle = "ctrl+alt+b" }
            };
            var bytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(defaults));
            using (var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                f.Write(bytes, 0, bytes.Length);
        }

        internal static void CheckProfile(string data)
        {
            string path = Path.Combine(data, "settings.json");
            if (!File.Exists(path)) CreateProfile(data, path);
            // The login process needs only five booleans. The inbox WinRT
            // parser avoids starting ASP.NET's configuration system here.
            JsonObject settings;
            try
            {
                var raw = File.ReadAllText(path, new UTF8Encoding(false, true));
                settings = JsonObject.Parse(raw);
            }
            catch (Exception) { throw new InvalidOperationException("无法读取 Data 中的设置。原文件已保留，请检查后重试。"); }
            bool? Flag(string key)
            {
                var item = settings.GetNamedValue(key, null);
                return item != null && item.ValueType == JsonValueType.Boolean ? item.GetBoolean() : (bool?)null;
            }
            if (Flag("start_with_windows") != false)
                throw new InvalidOperationException("请先关闭 BlueCaster 自带的登录启动。");
            if (!Flag("setup_done").HasValue || Flag("debug_mode") != true || Flag("volume_mixer") != true ||
                !Flag("output_mute").HasValue)
                throw new InvalidOperationException("个人配置不完整，未启动耳机服务。");
        }

        public static Task EnsureAsync() => Task.Run(() => Ensure(true));
        public static void StartBackground() => Ensure(false);

        static void Ensure(bool checkEarlyExit)
        {
            lock (Gate)
            {
                try
                {
                    OrdinaryUser();
                    if (Inspect(true))
                    {
                        if (!MutexPresent("BlueCaster_Core")) throw new InvalidOperationException(Conflict);
                        return;
                    }
                    if (MutexPresent("BlueCaster_Core") || MutexPresent("A2DPWB_v2_Core"))
                        throw new InvalidOperationException(Conflict);
                    if (!File.Exists(Core)) throw new InvalidOperationException("找不到耳机服务。请完整解压 Windows 版，或先构建核心。");
                    CheckProfile(Data);
                    var launch = new ProcessStartInfo(Core, "--background")
                    {
                        WorkingDirectory = App, UseShellExecute = false,
                        CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
                    };
                    launch.EnvironmentVariables["BLUECASTER_INSTANCE"] = Instance;
                    launch.EnvironmentVariables["BLUECASTER_CONFIG_DIR"] = Data;
                    using (var child = Process.Start(launch))
                    {
                        // Only a visible shell can report an early crash.
                        // Closing the process handle leaves the core running.
                        if (child == null || (checkEarlyExit && child.WaitForExit(800)))
                            throw new InvalidOperationException("耳机服务启动失败，请查看本地日志。");
                    }
                }
                catch (InvalidOperationException) { throw; }
                catch (Exception) { throw new InvalidOperationException("无法启动耳机服务，请检查程序目录和权限。"); }
            }
        }

        // GetValue can return null for an unsupported type. Such a value
        // belongs to someone else and must never be replaced.
        static bool HasEntry(RegistryKey key, string value) => key != null &&
            Array.Exists(key.GetValueNames(), name => string.Equals(name, value, StringComparison.OrdinalIgnoreCase));

        static bool Ours(RegistryKey key) => HasEntry(key, RunValue) &&
            key.GetValueKind(RunValue) == RegistryValueKind.String &&
            string.Equals(key.GetValue(RunValue, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string,
                          Login, StringComparison.OrdinalIgnoreCase);

        public static bool Startup
        {
            get
            {
                try { using (var key = Registry.CurrentUser.OpenSubKey(RunKey)) return Ours(key); }
                catch (Exception) { throw new InvalidOperationException("无法读取登录启动设置。"); }
            }
            set
            {
                if (!Monitor.TryEnter(Gate)) throw new InvalidOperationException("服务操作尚未结束，请稍后再试。");
                try
                {
                    OrdinaryUser();
                    if (value && !File.Exists(Shell)) throw new InvalidOperationException("找不到登录启动所需的应用。");
                    using (var key = value ? Registry.CurrentUser.CreateSubKey(RunKey)
                                           : Registry.CurrentUser.OpenSubKey(RunKey, true))
                    {
                        if (HasEntry(key, RunValue) && !Ours(key)) throw new InvalidOperationException(KeepEntry);
                        if (value) key.SetValue(RunValue, Login, RegistryValueKind.String);
                        else if (Ours(key)) key.DeleteValue(RunValue, false);
                    }
                }
                catch (InvalidOperationException) { throw; }
                catch (Exception) { throw new InvalidOperationException("无法保存登录启动设置。"); }
                finally { Monitor.Exit(Gate); }
            }
        }

        // The caller has already sent app.quit. Never kill a process or
        // elevate the shell.
        public static Task WaitForExitAsync() => Task.Run(() =>
        {
            var clock=Stopwatch.StartNew();
            while(Inspect(false) || MutexPresent("BlueCaster_Core"))
            {
                if(clock.ElapsedMilliseconds>=10000)
                    throw new InvalidOperationException("核心尚未完全退出，请查看托盘后重试。");
                Thread.Sleep(100);
            }
        });

    }
}
