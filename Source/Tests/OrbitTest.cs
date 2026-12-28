// Exercise the real window and controls. Neither the live IPC server nor a
// Windows media session is accessed. Render only our own WPF visual tree.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Aeris
{
    static class OrbitTest
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        const string Log = "OrbitTest.log";
        sealed class Player : FlyoutMedia.ISource
        {
            public MediaInfo Item;
            public int Reads;
            public string Last;
            public bool Closed;
            public event Action Changed;
            public Task<MediaInfo> Read(CancellationToken token)
            {
                Interlocked.Increment(ref Reads);
                return Task.FromResult(Item);
            }
            public Task Send(string action, bool wasPlaying, CancellationToken token)
            {
                Last = action;
                return Task.CompletedTask;
            }
            public void Dispose() { Closed = true; }
            public void Publish(MediaInfo info) { Item = info; Changed?.Invoke(); }
        }

        static void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            File.AppendAllText(Log, "OK " + name + Environment.NewLine);
        }

        static async Task Until(Func<bool> condition, string name)
        {
            for (int i=0; i<60 && !condition(); ++i) await Task.Delay(25);
            Check(condition(), name);
        }

        static async Task Run()
        {
            await MediaTest.Verify();
            EdgeTest.Verify();
            File.AppendAllText(Log, "OK simulated SMTC and edge dwell tests" + Environment.NewLine);
            Check(OrbitWindow.Travel(0)==0 && Math.Abs(OrbitWindow.Travel(1)-1)<.001,"motion endpoints");
            var headset = new Headset { Online=true, OrbitStream=1, State="streaming", Codec="LDAC", Battery=80, Volume=28 };
            var offline = new Headset { Online=true, State="idle" };
            var options = new FlyoutOptions {Mode="auto", Media=true};
            Check(OrbitHost.Allowed(options,true,headset) && !OrbitHost.Allowed(options,true,offline), "automatic needs live target");
            options.Mode = "manual";
            Check(!OrbitHost.Allowed(options,true,headset) && OrbitHost.Allowed(options,false,offline), "manual mode");
            options.Mode = "off";
            Check(!OrbitHost.Allowed(options,false,headset) && !OrbitHost.Allowed(options,true,headset), "off blocks both paths");
            foreach (double scale in new[] {1,1.25,1.5,2})
            {
                var pos = OrbitScreen.Origin(new Rect(-2560,-312,2560,1400),scale,440,26);
                var dock = OrbitScreen.Origin(new Rect(-2560,-312,2560,1400),scale,440,26,true);
                Check(Math.Abs(pos.X+220*scale+1280)<.6 && Math.Abs(pos.Y+312+8*scale)<.6 &&
                    dock.X==pos.X && Math.Abs(dock.Y+312+26*scale)<.6, "left monitor "+scale);
            }

            var writes = new List<int>();
            var slow = new TaskCompletionSource<bool>();
            var player = new Player { Item = new MediaInfo { Title="微光", Artist="Aeris · 试听片段",
                Playing=true, CanToggle=true, CanNext=true, CanPrevious=true } };
            var initial = GetForegroundWindow();
            var window = new OrbitWindow(true,true,(id,value) => {
                if (id!=1) throw new InvalidOperationException("stale stream");
                writes.Add(value);
                if (value==4) return Task.FromException(new InvalidOperationException());
                return writes.Count == 1 ? slow.Task : Task.CompletedTask;
            }, publish => new FlyoutMedia(publish,player));
            window.Present(headset);
            var root = (Grid)((Grid)window.Content).Children[((Grid)window.Content).Children.Count-1];
            T Get<T>(string id) where T:FrameworkElement => (T)root.FindName(id);
            void Click(string id) => Get<Button>(id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var hwnd = new WindowInteropHelper(window).Handle;
            await Task.Delay(440);
            Check(window.IsVisible && !window.IsActive && GetForegroundWindow()!=hwnd && (GetWindowLong(hwnd,-20)&0x08000080)==0x08000080 &&
                SendMessage(hwnd,0x21,IntPtr.Zero,IntPtr.Zero).ToInt32()==3,"tool window and MA_NOACTIVATE");
            File.AppendAllText(Log, "External foreground unchanged = "+(GetForegroundWindow()==initial)+Environment.NewLine);
            Check(root.ActualWidth==388 && root.ActualHeight==88 && player.Reads==0 && Get<TextBlock>("Level").Text=="22%", "automatic 388x88, no metadata");
            window.Promote();
            await Until(()=>Get<Grid>("Media").IsVisible, "manual SMTC expands");
            await Task.Delay(365);
            Check(root.ActualHeight==154 && Get<TextBlock>("TrackTitle").Text=="微光","expanded 388x154");
            TransportTest.Verify(root,true);
            var firstBar = (Border)Get<StackPanel>("Wave").Children[0];
            var scaleY = firstBar.RenderTransform as ScaleTransform;
            bool motion = SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
            Check(Get<Grid>("PlayingSignal").IsVisible && !Get<Grid>("PausedSignal").IsVisible &&
                  (scaleY?.HasAnimatedProperties == true) == motion, "visible playing signal respects reduced motion");
            Click("Toggle");
            await Until(()=>player.Last=="toggle", "playback routed through session");
            player.Publish(new MediaInfo { Title="长曲名 Long title with a long subtitle that must be trimmed at the controls",
                Artist="歌手名称也有可能很长，不能覆盖切歌按钮", CanToggle=true });
            await Until(()=>!Get<Button>("Next").IsEnabled && !Get<Button>("Previous").IsEnabled, "unsupported controls disabled");
            await Task.Delay(245);
            TransportTest.Verify(root,false);
            Check(!Get<Grid>("PlayingSignal").IsVisible && Get<Grid>("PausedSignal").IsVisible &&
                  scaleY?.HasAnimatedProperties != true, "paused signal static, playing clock released");
            player.Publish(new MediaInfo());
            await Until(()=>root.ActualHeight==88,"empty session, compact");
            player.Publish(new MediaInfo { Title="新曲目", CanToggle=true });
            await Until(()=>root.ActualHeight==154,"session restored");
            player.Publish(null);
            await Until(()=>root.ActualHeight==88,"session ended, compact");
            var volume = Get<Slider>("Volume");
            window.Adjust(-5);
            await Until(()=>writes.Count==1,"sent first drag");
            for (int i=0; i<500; ++i) window.Adjust(i/2d);
            await Task.Delay(100);
            Check(writes.Count==1 && writes[0]==0 && volume.Value==127 && Get<TextBlock>("Level").Text=="100%", "coalesced 500 updates");
            slow.SetResult(true);
            await Until(()=>writes.Count==2 && writes[1]==127,"sent final drag");
            volume.Value=4;
            await Until(()=>volume.Value==28 && writes.Count==3,"failed volume restores snapshot");
            headset = new Headset { Online=true, OrbitStream=1, State="streaming", Battery=100, Volume=127 };
            window.Update(headset);
            Check(Get<TextBlock>("Battery").Text=="100%","full battery");
            await Task.Delay(300);
            window.Update(headset);
            window.Update(new Headset {Online=true,OrbitStream=1,State="streaming"});
            Check(!volume.IsEnabled && Get<TextBlock>("Battery").Text=="—" && Get<TextBlock>("Level").Text=="—","unknown values");
            window.Update(headset);
            volume.Value=72;
            window.Update(offline);
            await Until(()=>player.Closed,"disconnect releases session");
            await Task.Delay(120);
            Check(!volume.IsEnabled && writes.Count==3 && Get<TextBlock>("Status").Text=="未连接","disconnect discards pending volume");
            Click("Dismiss");
            await Until(()=>!window.IsVisible,"explicit close");
            var other = new OrbitWindow(true,false,(id,value)=>Task.CompletedTask, _=>throw new InvalidOperationException());
            other.Present(headset,true);
            await Task.Delay(200);
            Check(other.IsVisible && !other.IsActive, "docked prompt without activation");
            await Task.Delay(3900);
            Check(!other.IsVisible, "automatic expiry or quiet mode");
        }

        [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr CreateDesktop(string name, string device, IntPtr mode, int flags, int access, IntPtr security);
        [DllImport("user32.dll", SetLastError=true)] static extern bool SetThreadDesktop(IntPtr desktop);

        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);

        // Runs as a separate QA process. Never switch the interactive desktop
        // or display a fake notification over the user's applications.
        internal static int RunIsolated()
        {
            File.WriteAllText(Log, "");
            var desktop = CreateDesktop("OrbitTest-" + Guid.NewGuid().ToString("N"), null, IntPtr.Zero, 0, 0xC7, IntPtr.Zero);
            if (desktop == IntPtr.Zero)
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            int result = 1;
            var ui = new Thread(() => {
                try
                {
                    if (!SetThreadDesktop(desktop))
                        throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                    result = RunWindow();
                }
                catch (Exception e) { File.AppendAllText(Log, e.ToString()); }
            });
            try
            {
                // The process entry thread may already own a hidden COM window.
                ui.SetApartmentState(ApartmentState.STA);
                ui.Start();
                ui.Join();
                return result;
            }
            finally { CloseDesktop(desktop); }
        }

        static int RunWindow()
        {
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            app.Startup += async (_,__) => {
                try { await Run(); app.Shutdown(0); }
                catch (Exception e) { File.AppendAllText(Log,e.ToString()); app.Shutdown(1); }
            };
            return app.Run();
        }
    }
}
