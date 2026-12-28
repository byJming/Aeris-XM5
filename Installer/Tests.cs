#if SETUP_QA
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Aeris.Setup
{
    static class Tests
    {
        // A process-private application hive exercises the real RegistryKey
        // code, including rollback, without writing to the user's HKCU.
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int RegLoadAppKey(string file, out SafeRegistryHandle key, int access, uint options, uint reserved);
        static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException("FAIL " + message);
            File.AppendAllText("Setup.log", "PASS " + message + "\n");
        }
        static void Reject(Action action, string why)
        {
            try { action(); }
            catch (Exception e) { Check(e.Message.Contains(why), "blocked " + why); return; }
            throw new Exception("unexpected success " + why);
        }
        static void Capture(Install install, bool remove, string name)
        {
            var window = new Wizard(install, remove);
            var root = (Grid)((Viewbox)window.Content).Child;
            if (remove)
            {
                var apply = (Button)root.FindName("Accept");
                Check(!apply.IsEnabled, "require explicit driver acknowledgement");
                ((CheckBox)root.FindName("Option")).IsChecked = true;
                Check(apply.IsEnabled, "acknowledgement enables uninstall");
            }
            void Picture(string suffix)
            {
                root.Measure(new Size(518,402));
                root.Arrange(new Rect(0,0,518,402));
                root.UpdateLayout();
                var frame = new RenderTargetBitmap(777,603,144,144,PixelFormats.Pbgra32);
                frame.Render(root);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(frame));
                using (var file = File.Create(name + suffix + ".png")) png.Save(file);
            }
            Picture("");
            window.Complete();
            Picture("-done");
            window.Close();
        }
        internal static int Run()
        {
            try
            {
                var app = new Application {ShutdownMode = ShutdownMode.OnExplicitShutdown};
                string lab = Path.Combine(Environment.CurrentDirectory, "隔离安装 试验");
                if (Directory.Exists(lab)) throw new Exception("Use a fresh test directory");
                int status = RegLoadAppKey(Path.GetFullPath("Private.dat"), out var handle, 0xf003f, 1, 0);
                if (status != 0) throw new System.ComponentModel.Win32Exception(status);
                using var user = RegistryKey.FromHandle(handle);
                var install = new Install(lab, user);
                const string registration = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Aeris.XM5";
                string desktop = install.DesktopLink;
                string menu = Path.Combine(lab, "Menu", "Aeris XM5.lnk");
                string data = Path.Combine(install.Root, "Data");
                string player = Path.Combine(install.Root, "App", "bluecaster.exe");
                string helper = Path.Combine(install.Root, "Uninstall.exe");
                string custom = Path.Combine(install.Root, "App", "my-notes.txt");
                string config = Path.Combine(data, "settings.json");
                string docs = Path.Combine(install.Root, "README.md");
                Capture(install, false, "Setup");
                install.FailRegistration = true;
                Reject(() => install.Apply(false, true), "模拟注册失败");
                Check(!install.Installed && !File.Exists(player) && !File.Exists(menu) && !File.Exists(desktop),
                    "failed fresh install rolled back");
                install.FailRegistration = false;
                Task.Run(() => install.Apply(false, true)).GetAwaiter().GetResult();
                Check(install.Installed && File.Exists(player) && File.Exists(helper) &&
                    !Directory.Exists(data) && File.Exists(menu) && File.Exists(desktop),
                    "install exact ZIP with shortcuts, no Data");
                using (var key = user.OpenSubKey(registration, true))
                {
                    Check((string)key.GetValue("DisplayVersion") == Program.Release &&
                          (string)key.GetValue("UninstallString") == "\"" + helper + "\"",
                          "Windows uninstall command and version in private registry hive");
                    key.SetValue("DisplayVersion", "99.0.0");
                    Reject(() => install.Apply(false, true), "更高版本");
                    key.SetValue("DisplayVersion", "1.6.0");
                }
                Directory.CreateDirectory(data);
                File.WriteAllText(config, "example-profile");
                File.WriteAllText(custom, "custom");
                Capture(install, false, "Update");
                Capture(install, true, "Remove");
                install.FailRegistration = true;
                Reject(() => install.Apply(false, false), "模拟注册失败");
                Check(File.Exists(player) && File.Exists(helper) && File.Exists(desktop) && File.Exists(docs),
                    "failed upgrade rolled back");
                using (var key = user.OpenSubKey(registration))
                    Check((string)key.GetValue("DisplayVersion") == "1.6.0", "restored old uninstall record");
                install.FailRegistration = false;
                install.Apply(false, false);
                Check(install.Installed && !File.Exists(desktop) && File.Exists(menu) &&
                    File.ReadAllText(config) == "example-profile" && File.ReadAllText(custom) == "custom",
                    "upgrade with preserved profile, optional desktop link");
                using (var key = user.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    key.SetValue("AerisXM5Preview", "\"" + player + "\" --background");
                    Reject(() => install.Apply(true, false), "开机自启");
                    key.DeleteValue("AerisXM5Preview");
                }
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
                dynamic foreign = shell.CreateShortcut(desktop);
                foreign.TargetPath = helper;
                foreign.Save();
                var saved = File.ReadAllBytes(desktop);
                Reject(() => install.Apply(false, true), "同名快捷方式");
                File.WriteAllText(docs, "edits");
                Reject(() => install.Apply(false, false), "文件已更改");
                install.FailRegistration = true;
                Reject(() => install.Apply(true, false), "模拟注册失败");
                Check(install.Installed && File.Exists(helper) && File.Exists(player) && File.Exists(menu),
                    "failed uninstall rolled back");
                install.FailRegistration = false;
                install.Apply(true, false);
                Check(!install.Installed && !File.Exists(menu) && !File.Exists(player) && !File.Exists(helper) &&
                    File.ReadAllText(config) == "example-profile" && File.ReadAllText(custom) == "custom" &&
                    File.ReadAllText(docs) == "edits", "uninstall preserves Data, unmanaged and edited files");
                Check(File.ReadAllBytes(desktop).SequenceEqual(saved), "preserve foreign shortcut");
                File.Delete(desktop);
                Check(Directory.EnumerateFiles(lab, "*", SearchOption.AllDirectories).Count() == 3, "no stale files");
                File.Delete(docs);
                install.Apply(false, true);
                Check(File.ReadAllText(config) == "example-profile", "reinstall reuses Data");
                install.Apply(true, false);
                app.Shutdown();
                return 0;
            }
            catch (Exception e) { File.AppendAllText("Setup.log", e.ToString()); return 1; }
        }
    }
}
#endif
