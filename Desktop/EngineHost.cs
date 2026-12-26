using System;
using System.Collections.Generic;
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

        static void CheckProfile()
        {
            Dictionary<string, object> settings;
            try
            {
                var raw = File.ReadAllText(Path.Combine(Data, "settings.json"), new UTF8Encoding(false, true));
                settings = new JavaScriptSerializer().DeserializeObject(raw) as Dictionary<string, object>;
                if (settings == null) throw new InvalidDataException();
            }
            catch (Exception) { throw new InvalidOperationException("缺少已配置的本地播放环境。直接体验界面请运行 Aeris-Demo.exe。"); }
            bool Is(string key, bool value) => settings.TryGetValue(key, out var x) && x is bool b && b == value;
            if (!Is("start_with_windows", false))
                throw new InvalidOperationException("请先关闭 BlueCaster 自带的登录启动。");
            if (!Is("setup_done", true) || !Is("debug_mode", true) || !Is("volume_mixer", true) ||
                !settings.TryGetValue("output_mute", out var mute) || !(mute is bool))
                throw new InvalidOperationException("个人配置不完整，未启动耳机服务。");
        }

        public static Task EnsureAsync() => Task.Run(() =>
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
                    CheckProfile();
                    if (!File.Exists(Core)) throw new InvalidOperationException("找不到本目录中的耳机服务。");
                    var launch = new ProcessStartInfo(Core, "--background")
                    {
                        WorkingDirectory = App, UseShellExecute = false,
                        CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
                    };
                    launch.EnvironmentVariables["BLUECASTER_INSTANCE"] = Instance;
                    launch.EnvironmentVariables["BLUECASTER_CONFIG_DIR"] = Data;
                    using (var child = Process.Start(launch))
                    {
                        if (child == null || child.WaitForExit(800))
                            throw new InvalidOperationException("耳机服务启动失败，请查看本地日志。");
                    }
                }
                catch (InvalidOperationException) { throw; }
                catch (Exception) { throw new InvalidOperationException("无法启动耳机服务，请检查程序目录和权限。"); }
            }
        });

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
