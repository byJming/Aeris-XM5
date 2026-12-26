using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

[assembly: AssemblyTitle("Aeris")]
[assembly: AssemblyDescription("WH-1000XM5 · LDAC")]
[assembly: AssemblyProduct("Aeris")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.4.0.2")]
[assembly: AssemblyInformationalVersion("1.4.0-preview.2")]

namespace Aeris
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);
        [STAThread]
        static int Main(string[] args)
        {
            try
            {
#if QA
                return Preview.Run(args);
#elif SHOWCASE
                return Showcase.Run();
#else
                if (args.Length>0 && args[0]=="--video") return Video.Open(args);
                if (Array.IndexOf(args, "--background") >= 0)
                {
                    // A logon launch must not load the presentation or steal focus.
                    EngineHost.EnsureAsync().GetAwaiter().GetResult();
                    return 0;
                }
                using (var evt = new EventWaitHandle(false, EventResetMode.AutoReset,
                    @"Local\Aeris.XM5.Preview.Show", out bool first))
                {
                    if (!first)
                    {
                        using (var self = Process.GetCurrentProcess())
                        foreach (var p in Process.GetProcessesByName("bluecaster"))
                        using (p) try
                        {
                            if (self.Id != p.Id && self.MainModule.FileName == p.MainModule.FileName)
                                AllowSetForegroundWindow(p.Id);
                        } catch (Exception) { /* The other window may have just closed. */ }
                        evt.Set();
                        return 0;
                    }
                    var engine = EngineHost.EnsureAsync();
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    var shell = new Shell();
                    var listener = ThreadPool.RegisterWaitForSingleObject(evt, (_, timedOut) =>
                        app.Dispatcher.BeginInvoke(new Action(shell.Raise)), null, Timeout.Infinite, false);
                    shell.ContentRendered += async (_, __) =>
                    {
                        try { await engine; }
                        catch (Exception e) { shell.StartFailed(e.Message); }
                    };
                    try { return app.Run(shell); }
                    finally { listener.Unregister(null); }
                }
#endif
            }
            catch (Exception e)
            {
#if QA || SHOWCASE
                System.IO.File.WriteAllText("preview-error.txt", e.ToString());
#else
                if (Array.IndexOf(args, "--background") < 0)
                    MessageBox.Show(e.GetBaseException().Message, "Aeris", MessageBoxButton.OK, MessageBoxImage.Error);
#endif
                return 1;
            }
        }
    }
}
