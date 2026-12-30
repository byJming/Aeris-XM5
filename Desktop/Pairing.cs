using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace Aeris
{
    internal sealed class Pairing : Window
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int length);

        readonly Bridge bridge;
        readonly ListBox adapters, devices;
        readonly Button refresh, assign, restore, scan, pair, close;
        readonly TextBlock status;
        readonly Brush accent = Artwork.Brush("#C0B8FF"), warning = Artwork.Brush("#E9BC80");
        bool busy, keepOpen, closed;

        Bridge.Option Adapter => adapters.SelectedItem as Bridge.Option;
        Bridge.Option Device => devices.SelectedItem as Bridge.Option;
        bool Ready => Adapter?.Driver == "winusb";

        internal Pairing(Bridge bridge)
        {
            this.bridge = bridge;
            Title = "设备设置  ·  Aeris";
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Width = Math.Min(644, SystemParameters.WorkArea.Width - 24);
            MaxHeight = SystemParameters.WorkArea.Height - 24;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            Background = Artwork.Brush("#111216");
            Foreground = Artwork.Brush("#F5F6FA");
            FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI, Segoe UI");
            FontSize = 14;
            UseLayoutRounding = true;
            SourceInitialized += (_,__) => {
                int dark = 1;
                DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, 4);
            };

            var root = (ScrollViewer)XamlReader.Parse(View);
            Content = root;
            adapters = (ListBox)root.FindName("Adapters");
            devices = (ListBox)root.FindName("Devices");
            status = (TextBlock)root.FindName("Status");
            refresh = (Button)root.FindName("Refresh");
            assign = (Button)root.FindName("Assign");
            restore = (Button)root.FindName("Restore");
            scan = (Button)root.FindName("Scan");
            pair = (Button)root.FindName("Pair");
            close = (Button)root.FindName("Dismiss");

            adapters.SelectionChanged += (_,__) => {
                // Search results belong to one adapter, even if the names match.
                devices.ItemsSource = null;
                if (!busy) ShowStatus(Adapter?.NeedsRestart == true ? "请重新插拔所选适配器或重启电脑，然后刷新列表。"
                    : Ready && Adapter.Firmware.Length > 0 ? "请先点击「准备固件」，然后再搜索耳机。"
                    : Ready ? "耳机进入配对模式后，点击「搜索耳机」。"
                    : "请确认选中的适配器可以交给 Aeris 独占使用。");
                UpdateButtons();
            };
            devices.SelectionChanged += (_,__) => {
                if (!busy && Device != null) ShowStatus("请确认选中的耳机，然后点击「配对并连接」。");
                UpdateButtons();
            };
            refresh.Click += async (_,__) => await RefreshList();
            assign.Click += async (_,__) => await Driver(false);
            restore.Click += async (_,__) => await Driver(true);
            scan.Click += async (_,__) => await Search();
            pair.Click += async (_,__) => await Connect();
            close.Click += (_,__) => Close();
            PreviewKeyDown += (_,e) => {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                if (!keepOpen) Close();
            };
            Closing += (_,e) => { if (keepOpen) e.Cancel = true; };
            Closed += (_,__) => closed = true;
            UpdateButtons();
#if SHOWCASE
            if (bridge == null) return;
#endif
            Loaded += async (_,__) => await RefreshList();
        }

        void ShowStatus(string message, bool error = false)
        {
            status.Foreground = error ? warning : accent;
            status.Text = message;
        }

        void UpdateButtons()
        {
            adapters.IsEnabled = refresh.IsEnabled = !busy;
            assign.IsEnabled = !busy && Adapter != null && !Adapter.NeedsRestart && !Ready;
            restore.IsEnabled = scan.IsEnabled = !busy && Ready && !Adapter.NeedsRestart;
            scan.Content = Ready && Adapter.Firmware.Length > 0 ? "准备固件" : "搜索耳机";
            devices.IsEnabled = !busy && devices.HasItems;
            pair.IsEnabled = !busy && Ready && Device != null;
            close.IsEnabled = !keepOpen;
        }

        async Task Run(string message, Func<Task> operation, bool waitForResult = false)
        {
            if (busy || closed) return;
            busy = true;
            keepOpen = waitForResult;
            UpdateButtons();
            ShowStatus(message);
            try { await operation(); }
            catch (Exception ex) { if (!closed) ShowStatus(ex.Message, true); }
            finally
            {
                busy = keepOpen = false;
                if (!closed) UpdateButtons();
            }
        }

        Task RefreshList() => Run("正在读取蓝牙适配器…", () => LoadAdapters("请选择要使用的适配器。"));

        async Task LoadAdapters(string prompt)
        {
            adapters.ItemsSource = null;
            var options = await bridge.Adapters();
            if (closed) return;
            adapters.ItemsSource = options;
            ShowStatus(adapters.HasItems ? prompt : "未找到可用的蓝牙适配器。请检查设备，再点击「刷新」。", !adapters.HasItems);
        }

        async Task Driver(bool revert)
        {
            var selected = Adapter;
            if (busy || closed || selected == null || revert != Ready) return;
            string title = revert ? "恢复 Windows 蓝牙" : "使用 WinUSB";
            string impact = revert
                ? "Aeris 将释放这个适配器，恢复 Windows 蓝牙驱动。恢复时可能把本机的配对资料同步回 Windows。"
                : "Aeris 将独占这个适配器。连接到它的 Windows 蓝牙设备会断开，包括蓝牙键盘和鼠标。请先准备可用的有线键鼠或触控板。";
            string message = selected.Label + "\n\n" + impact +
                "\n\nWindows 将请求管理员权限（UAC）。恢复完成前，请保留 Aeris 程序和 Data 文件夹。\n\n确定继续吗？";
            if (MessageBox.Show(this, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;

            await Run("正在更改驱动，请留意 Windows 的权限提示…", async () => {
                // A failed switch may also change the device. Never reuse the old selection.
                adapters.ItemsSource = null;
                await bridge.ConfigureDriver(selected, revert);
                if (closed) return;
                ShowStatus("正在重新检查驱动…");
                await LoadAdapters(revert ? "请在列表中核对驱动状态，并在 Windows 设置中检查蓝牙。"
                    : "请重新选择已显示 WinUSB 的适配器，再搜索耳机。");
            }, true);
        }

        Task Search()
        {
            var selected = Adapter;
            if (!Ready) return Task.CompletedTask;
            if (selected.Firmware.Length > 0)
            {
                if (MessageBox.Show(this, "此适配器需要 Realtek 固件。允许从 kernel.org 下载并校验后保存到本机吗？",
                    "准备固件", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return Task.CompletedTask;
                return Run("正在准备并校验固件…", async () => {
                    await bridge.PrepareFirmware(selected);
                    if (!closed) await LoadAdapters("固件已就绪，请重新选择适配器并搜索耳机。");
                }, true);
            }
            return Run("正在搜索附近的 WH-1000XM5 / XM6…", async () => {
                devices.ItemsSource = null;
                var found = await bridge.Scan(selected);
                if (closed) return;
                devices.ItemsSource = found;
                ShowStatus(devices.HasItems ? "请选择要连接的耳机。"
                    : "没有找到耳机。请确认耳机仍在配对模式，靠近电脑后重新搜索。", !devices.HasItems);
            });
        }

        Task Connect()
        {
            var selected = Device;
            if (!Ready || selected == null) return Task.CompletedTask;
            return Run("正在提交配对请求…", async () => {
                await bridge.Pair(selected);
                if (closed) return;
                keepOpen = false;
                DialogResult = true;
            }, true);
        }

        const string View = @"
<ScrollViewer xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
  xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
  VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled' Focusable='False'>
  <ScrollViewer.Resources>
    <Style TargetType='Button'>
      <Setter Property='Padding' Value='14,8'/>
      <Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Background' Value='#30313C'/>
      <Setter Property='Foreground' Value='#F5F6FA'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='Button'>
            <Border x:Name='Frame' Background='{TemplateBinding Background}' CornerRadius='10'
                    BorderBrush='Transparent' BorderThickness='1.5' Padding='{TemplateBinding Padding}'>
              <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Frame' Property='Opacity' Value='.86'/></Trigger>
              <Trigger Property='IsPressed' Value='True'><Setter TargetName='Frame' Property='Opacity' Value='.65'/></Trigger>
              <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Frame' Property='BorderBrush' Value='#F5F6FA'/></Trigger>
              <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='.48'/><Setter Property='Cursor' Value='Arrow'/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style TargetType='ListBox'>
      <Setter Property='Background' Value='#13141A'/>
      <Setter Property='Foreground' Value='#F5F6FA'/>
      <Setter Property='BorderBrush' Value='#393A47'/>
      <Setter Property='Height' Value='84'/>
      <Setter Property='Padding' Value='3'/>
      <Setter Property='Margin' Value='0,10,0,0'/>
      <Setter Property='IsSynchronizedWithCurrentItem' Value='False'/>
      <Setter Property='ScrollViewer.HorizontalScrollBarVisibility' Value='Disabled'/>
      <Setter Property='ScrollViewer.CanContentScroll' Value='False'/>
      <Setter Property='ItemTemplate'>
        <Setter.Value><DataTemplate><TextBlock Text='{Binding}' TextWrapping='Wrap'/></DataTemplate></Setter.Value>
      </Setter>
      <Setter Property='ItemContainerStyle'>
        <Setter.Value>
          <Style TargetType='ListBoxItem'>
            <Setter Property='Template'>
              <Setter.Value>
                <ControlTemplate TargetType='ListBoxItem'>
                  <Border x:Name='Line' Background='Transparent' BorderThickness='1.5' BorderBrush='Transparent'
                          Padding='9,7' CornerRadius='7'><ContentPresenter/></Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Line' Property='Background' Value='#282933'/></Trigger>
                    <Trigger Property='IsSelected' Value='True'><Setter TargetName='Line' Property='Background' Value='#514970'/></Trigger>
                    <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Line' Property='BorderBrush' Value='#C8C0FF'/></Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>
        </Setter.Value>
      </Setter>
    </Style>
  </ScrollViewer.Resources>
  <StackPanel Margin='22,18,22,20'>
    <TextBlock FontSize='23' FontWeight='SemiBold' Text='连接 WH-1000XM5 / XM6'/>
    <Border Background='#1E1F27' CornerRadius='16' Padding='16' Margin='0,14,0,0'>
      <StackPanel>
        <DockPanel>
          <Button x:Name='Refresh' DockPanel.Dock='Right' Content='刷新' AutomationProperties.Name='刷新适配器列表'/>
          <TextBlock VerticalAlignment='Center' FontSize='16' FontWeight='SemiBold' Text='1   选择蓝牙适配器'/>
        </DockPanel>
        <TextBlock Foreground='#BEBFCE' TextWrapping='Wrap' Margin='0,6,0,0'
          Text='建议使用独立的 USB 蓝牙适配器。已使用 WinUSB 的适配器可直接搜索耳机。'/>
        <ListBox x:Name='Adapters' AutomationProperties.Name='蓝牙适配器'/>
        <WrapPanel>
          <Button x:Name='Assign' Content='使用 WinUSB' Margin='0,10,10,0'/>
          <Button x:Name='Restore' Content='恢复 Windows 蓝牙' Margin='0,10,0,0'/>
        </WrapPanel>
      </StackPanel>
    </Border>
    <Border Background='#1E1F27' CornerRadius='16' Padding='16' Margin='0,12,0,0'>
      <StackPanel>
        <DockPanel>
          <Button x:Name='Scan' DockPanel.Dock='Right' Content='搜索耳机'/>
          <TextBlock VerticalAlignment='Center' FontSize='16' FontWeight='SemiBold' Text='2   选择耳机'/>
        </DockPanel>
        <TextBlock Foreground='#BEBFCE' TextWrapping='Wrap' Margin='0,6,0,0'
          Text='耳机关机后，长按电源键直到听到蓝牙配对提示，再点击「搜索耳机」。'/>
        <ListBox x:Name='Devices' AutomationProperties.Name='找到的 WH-1000XM5 / XM6'/>
      </StackPanel>
    </Border>
    <TextBlock x:Name='Status' TextWrapping='Wrap' Margin='2,12,2,12' MinHeight='22' AutomationProperties.LiveSetting='Polite'/>
    <WrapPanel HorizontalAlignment='Right'>
      <Button x:Name='Dismiss' Content='关闭' Margin='0,0,10,0'/>
      <Button x:Name='Pair' Content='配对并连接' Background='#BBB4FF' Foreground='#191829' FontWeight='SemiBold'/>
    </WrapPanel>
  </StackPanel>
</ScrollViewer>";
    }
}
