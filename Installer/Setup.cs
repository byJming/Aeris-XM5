using System;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

[assembly: AssemblyTitle("Aeris XM5")]
[assembly: AssemblyProduct("Aeris XM5")]
[assembly: AssemblyVersion("1.8.0.0")]
[assembly: AssemblyInformationalVersion("1.8.0")]

namespace Aeris.Setup
{
    static class Program
    {
        internal static readonly string Release = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion;
        internal static Stream Resource(string name) => Assembly.GetExecutingAssembly().GetManifestResourceStream(name);

        [STAThread]
        static int Main()
        {
#if SETUP_QA
            return Tests.Run();
#else
            try
            {
                using (var user = WindowsIdentity.GetCurrent())
                    if (new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
                        throw new InvalidOperationException("请用普通用户权限打开。");
                if (Environment.OSVersion.Version.Build < 22000)
                    throw new InvalidOperationException("需要 Windows 11 x64。");
                using (var guard = new Mutex(true, @"Local\Aeris.XM5.Setup", out bool first))
                {
                    if (!first) throw new InvalidOperationException("安装或卸载程序已打开。");
                    var app = new Application();
                    return app.Run(new Wizard(new Install(),
#if REMOVE
                        true
#else
                        false
#endif
                    ));
                }
            }
            catch (Exception e)
            {
                MessageBox.Show(e.GetBaseException().Message, "Aeris XM5", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
#endif
        }
    }

    sealed class Wizard : Window
    {
        readonly Install install;
        readonly bool remove;
        readonly Grid root;
        readonly CheckBox option;
        readonly Button accept, cancel;
        readonly ProgressBar busy;
        readonly string action;
        bool working, done;

        T Get<T>(string id) => (T)root.FindName(id);

        internal Wizard(Install install, bool remove)
        {
            this.install = install;
            this.remove = remove;
            bool update = install.Installed;
            action = remove ? "卸载" : update ? "更新" : "安装";
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.CanMinimize;
            SizeToContent = SizeToContent.WidthAndHeight;
            Background = new SolidColorBrush(Color.FromRgb(17,18,22));
            using (var xml = Program.Resource("Window")) root = (Grid)XamlReader.Load(xml);
            using (var icon = Program.Resource("Icon"))
                Icon = Get<Image>("Icon").Source = new IconBitmapDecoder(icon, BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.OnLoad).Frames[8];
            var area = SystemParameters.WorkArea;
            Content = new Viewbox { Child = root, StretchDirection = StretchDirection.DownOnly,
                MaxHeight = Math.Max(180, area.Height - 60), MaxWidth = Math.Max(280, area.Width - 30) };
            option = Get<CheckBox>("Option");
            accept = Get<Button>("Accept");
            cancel = Get<Button>("Cancel");
            busy = Get<ProgressBar>("Busy");
            Get<TextBlock>("Title").Text = Title = action + " Aeris";
            Get<TextBlock>("Version").Text = Program.Release + "    ·    WH-1000XM5 / XM6    ·    Windows 11 x64";
            var folder = Get<TextBlock>("Folder");
            folder.Text = @"%LOCALAPPDATA%\Programs\Aeris XM5";
            folder.ToolTip = install.Root;
            accept.Content = action;
            if (remove)
            {
                Get<TextBlock>("Lead").Text = "先恢复 Windows 蓝牙";
                Get<TextBlock>("Detail").Text = "若切换过驱动，请先在设置中恢复蓝牙并关闭开机自启，再从托盘退出。卸载保留 Data 中的配对和设置，不会恢复驱动。";
                option.Content = "已恢复蓝牙，或无需恢复";
                option.IsChecked = false;
                accept.IsEnabled = false;
                option.Checked += (_,__) => accept.IsEnabled = true;
                option.Unchecked += (_,__) => accept.IsEnabled = false;
            }
            else if (update)
            {
                Get<TextBlock>("Lead").Text = "保留配对和设置";
                Get<TextBlock>("Detail").Text = "请先暂停播放，从托盘退出 Aeris。更新后仍可使用原来的快捷方式。驱动和开机自启设置保持不变。";
                option.IsChecked = File.Exists(install.DesktopLink);
            }
            cancel.Click += (_,__) => Close();
            accept.Click += Apply;
            Closing += (_,e) => e.Cancel = working;
        }

        async void Apply(object sender, RoutedEventArgs args)
        {
            if (working) return;
            if (done) { Close(); return; }
            bool check = option.IsChecked == true;
            if (remove && !check) return;
            try
            {
                working = true;
                accept.IsEnabled = cancel.IsEnabled = option.IsEnabled = false;
                busy.Visibility = Visibility.Visible;
                busy.IsIndeterminate = true;
                accept.Content = action + "中…";
                await Task.Run(() => install.Apply(remove, check));
                Complete();
            }
            catch (Exception e)
            {
                MessageBox.Show(this, e.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                accept.Content = action;
            }
            finally
            {
                working = false;
                busy.IsIndeterminate = false;
                busy.Visibility = Visibility.Hidden;
                accept.IsEnabled = cancel.IsEnabled = option.IsEnabled = true;
                accept.Focus();
            }
        }

        internal void Complete()
        {
            done = true;
            Get<TextBlock>("Title").Text = "已" + action + " Aeris";
            Get<TextBlock>("Lead").Text = remove ? "已保留个人数据" : "从开始菜单打开 Aeris XM5";
            Get<TextBlock>("Detail").Text = remove
                ? "卸载不会改动蓝牙驱动。再次安装后可以继续使用本机 Data 中的配对和设置。"
                : "首次打开时，请按窗口提示配对耳机。若使用 WinUSB，适配器上的其他蓝牙设备会断开，请预先备好有线键鼠。";
            option.Visibility = cancel.Visibility = Visibility.Collapsed;
            accept.Content = "完成";
            accept.IsCancel = true;
        }
    }
}
