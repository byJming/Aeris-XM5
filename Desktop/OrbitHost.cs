using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Aeris
{
    // One process arbitrates the edge, the connection prompt and tray requests.
    // It never starts the core, reconnects the headset or opens the main shell.
    internal sealed class OrbitHost
    {
        const string Show = @"Local\Aeris.XM5.Preview.Orbit";
        const string Cancel = Show + ".Cancel", Attach = Show + ".Attach", Connect = Show + ".Connect";
        readonly Bridge bridge;
        readonly Application app;
        readonly DispatcherTimer deadline = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        readonly DispatcherTimer reconnect = new DispatcherTimer { Interval = TimeSpan.FromSeconds(65) };
        bool automatic, keepEdge, manual, stopped, loading;
        int revision;
        Headset last;
        FlyoutOptions options;
        OrbitWindow window;
        OrbitEdge edge;

        // Keep the desktop-only edge preference separate from the core's flyout settings.
        static string EdgeFile => Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                                                               "..", "Data", "orbit-edge.off"));
        internal static bool EdgeEnabled => !File.Exists(EdgeFile);

        internal static void SetEdgeEnabled(bool enabled)
        {
            try
            {
                var file = EdgeFile;
                if (enabled)
                {
                    if (!File.Exists(file)) return;
                    if (new FileInfo(file).Length != 0) throw new IOException();
                    File.Delete(file);
                }
                else if (!File.Exists(file))
                {
                    using (new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {}
                }
                if (EdgeEnabled != enabled) throw new IOException();
            }
            catch (Exception e) { throw new InvalidOperationException("无法保存顶部贴边设置。", e); }
        }

        OrbitHost(Bridge bridge, bool automatic, bool edgeOnly, Application app)
        {
            this.bridge = bridge;
            this.automatic = automatic;
            keepEdge = edgeOnly || automatic;
            manual = !keepEdge;
            this.app = app;
            bridge.Changed += snapshot => Post(() => Update(snapshot));
            bridge.Exiting += () => Post(Stop);
            bridge.Failed += _ => Post(Stop);
            deadline.Tick += (_, __) => Stop();
            reconnect.Tick += (_, __) => Stop();
        }

        static bool Signal(string name)
        {
            try
            {
                if (!EventWaitHandle.TryOpenExisting(name, out var handle)) return false;
                using (handle) return handle.Set();
            }
            catch (UnauthorizedAccessException) { return false; }
            catch (WaitHandleCannotBeOpenedException) { return false; }
        }

        static void Launch(string signal, string argument)
        {
            if (Signal(signal)) return;
            try
            {
                var info = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, argument)
                    { UseShellExecute = false, CreateNoWindow = true };
                using (var process = Process.Start(info))
                    if (process == null) throw new InvalidOperationException();
            }
            catch (Exception e) { throw new InvalidOperationException("无法打开悬浮窗，请稍后重试。", e); }
        }

        internal static void ShowManual() => Launch(Show, "--flyout");
        internal static void EnsureEdge() { if (EdgeEnabled) Launch(Attach, "--edge"); }
        internal static void SettingsChanged() => Signal(Cancel);

        // Recover a missing tab when the main UI opens after a quiet
        // reconnect, without starting anything for disabled/manual mode.
        internal static async void RestoreEdge(Bridge source)
        {
            try
            {
                if (!EdgeEnabled || Signal(Attach)) return;
                if ((await source.FlyoutSettings()).Mode == "auto") EnsureEdge();
            }
            catch (Exception) { /* The view may already have disconnected. */ }
        }

        internal static int Run(bool automatic, bool edgeOnly = false)
        {
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, Show, out bool first))
            using (var attach = new EventWaitHandle(false, EventResetMode.AutoReset, Attach))
            using (var connect = new EventWaitHandle(false, EventResetMode.AutoReset, Connect))
            {
                if (!first) { (edgeOnly ? attach : automatic ? connect : show).Set(); return 0; }
                using (var cancel = new EventWaitHandle(false, EventResetMode.AutoReset, Cancel))
                using (var bridge = new Bridge())
                {
                    System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    var host = new OrbitHost(bridge, automatic, edgeOnly, app);
                    var listeners = new[] { host.Listen(show, host.Promote), host.Listen(cancel, host.Reload),
                        host.Listen(attach, () => host.AttachEdge(false)), host.Listen(connect, () => host.AttachEdge(true)) };
                    try
                    {
                        app.Startup += (_, __) => { host.deadline.Start(); bridge.Start(); };
                        return app.Run();
                    }
                    finally { foreach (var listener in listeners) listener.Unregister(null); }
                }
            }
        }

        void Post(Action action)
        {
            if (!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(action);
        }

        RegisteredWaitHandle Listen(EventWaitHandle evt, Action action) =>
            ThreadPool.RegisterWaitForSingleObject(evt, (_, __) => Post(action), null, Timeout.Infinite, false);

        void Promote()
        {
            if (stopped) return;
            automatic = false;
            if (window != null) { window.Promote(); return; }
            manual = true;
            if (options != null) Present();
        }

        void AttachEdge(bool announce)
        {
            if (stopped) return;
            keepEdge = true;
            if (announce && window == null && !manual) automatic = true;
            if (options != null) Present();
        }

        void Reload()
        {
            if (!keepEdge) { Stop(); return; }
            options = null;
            revision++;
            automatic = false;
            ReleaseEdge();
            if (last != null) ReadOptions();
        }

        void ReleaseEdge()
        {
            edge?.Dispose();
            edge = null;
            window?.Close();
        }

        void Stop()
        {
            if (stopped) return;
            stopped = true;
            deadline.Stop();
            reconnect.Stop();
            ReleaseEdge();
            app.Shutdown();
        }

        internal static bool Allowed(FlyoutOptions options, bool automatic, Headset snapshot) =>
            snapshot.Online && (automatic ? options.Mode == "auto" && snapshot.OrbitStream != 0 :
                options.Mode == "manual" || options.Mode == "auto");

        void Update(Headset state)
        {
            if (stopped) return;
            var previous = last;
            last = state;
            if (!state.Online) { Stop(); return; }
            if (state.OrbitStream == 0 && previous?.OrbitStream > 0 && !keepEdge && window?.IsPrompt == true)
            { Stop(); return; }
            if (state.OrbitStream == 0 && previous?.OrbitStream > 0 && keepEdge)
            {
                // The core coalesces new connection prompts for 60 seconds.
                // Remove every visual and stop cursor checks immediately. During
                // that interval keep only the pipe listening for a fast return.
                reconnect.Start();
                automatic = false;
                ReleaseEdge();
                return;
            }
            if (state.OrbitStream != 0) reconnect.Stop();
            if (options == null) { ReadOptions(); return; }
            if (state.OrbitStream != 0 && previous?.OrbitStream == 0 && keepEdge)
            {
                window?.Update(state);
                Present();
                return;
            }
            window?.Update(state);
        }

        async void ReadOptions()
        {
            if (loading || stopped) return;
            loading = true;
            int request = revision;
            try
            {
                var result = await bridge.FlyoutSettings();
                if (stopped || request != revision) return;
                options = result;
                deadline.Stop();
                Present();
            }
            catch (Exception) { Stop(); }
            finally
            {
                loading = false;
                if (!stopped && request != revision) ReadOptions();
            }
        }

        async void Present()
        {
            if (stopped || last == null || options == null) return;
            if (!Allowed(options, automatic, last)) { Stop(); return; }
            keepEdge = keepEdge && options.Mode == "auto" && EdgeEnabled;
            if (keepEdge && last.OrbitStream != 0 && edge == null)
            {
                try { edge = new OrbitEdge(Hover); edge.Start(); }
                catch (Exception) { edge?.Dispose(); edge = null; keepEdge = false; }
            }
            if (window != null) { edge?.Suspend(true); return; }
            if (manual) { manual = automatic = false; Open(false, IntPtr.Zero); return; }
            if (!automatic)
            {
                if (edge == null && (!keepEdge || !reconnect.IsEnabled)) Stop();
                return;
            }
            int request = revision;
            long stream = last.OrbitStream;
            bool suppress = OrbitScreen.Quiet();
            if (!suppress && options.Media)
            {
                var video = FlyoutMedia.VideoPlayingAsync();
                suppress = await Task.WhenAny(video, Task.Delay(300)) == video && await video;
            }
            if (stopped || !automatic || request != revision || last.OrbitStream != stream || window != null) return;
            automatic = false;
            if (!suppress && !OrbitScreen.Quiet()) Open(true, IntPtr.Zero);
            else if (edge == null) Stop();
        }

        void Hover(IntPtr monitor)
        {
            if (stopped || edge == null || window != null || last.OrbitStream == 0 || OrbitScreen.Quiet()) return;
            automatic = false;
            Open(false, monitor);
        }

        void Open(bool prompt, IntPtr monitor)
        {
            try
            {
                // Load the first WPF view before retiring the native tab.
                var next = new OrbitWindow(prompt, options.Media, bridge.FlyoutVolume);
                if (monitor != IntPtr.Zero && (!OrbitEdge.Near(monitor, true) || OrbitScreen.Quiet()))
                {
                    next.Close();
                    return;
                }
                edge?.Suspend(true);
                window = next;
                window.Closed += (_, __) =>
                {
                    window = null;
                    app.MainWindow = null;
                    if (stopped || options == null || reconnect.IsEnabled) return;
                    if (edge != null) edge.Suspend(false);
                    else Stop();
                };
                window.Present(last, edge != null, monitor);
            }
            catch (Exception) { Stop(); }
        }
    }
}
