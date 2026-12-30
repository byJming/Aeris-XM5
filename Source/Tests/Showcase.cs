#if SHOWCASE
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Aeris
{
    // Render the player UI with in-memory examples. No service or audio device is opened.
    static class Showcase
    {
        internal static int Run()
        {
            var app=new Application();
            var shell=new Shell(true);
            shell.ShowActivated=false; shell.ShowInTaskbar=false;
            shell.WindowStartupLocation=WindowStartupLocation.Manual;
            shell.Left=-4000; shell.Top=-4000;
            shell.ContentRendered+=(_,__) => {
                var root=(Grid)((Viewbox)shell.Content).Child;
                shell.Apply(new Headset { Online=true, State="idle", NeedsPairing=true, GuardAvailable=true, MuteOutput=true });
                var guide=(Grid)root.FindName("Welcome");
                if(!guide.IsVisible || ((TextBlock)root.FindName("ConnectLabel")).Text!="配对耳机" ||
                    ((CheckBox)root.FindName("Protect")).IsEnabled) throw new InvalidOperationException("First run");
                Capture("welcome");
                ((Button)((Grid)guide.Children[0]).FindName("GuideBack")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Capture("first");
                shell.Apply(new Headset{Model="WH-1000XM6",Online=true,State="streaming",Volume=40,Battery=80,Bitrate=990,
                    Rate=48000,Bits=24,Channels=2,Codec="LDAC",GuardAvailable=true,MuteOutput=true,Quality="abr"});
                shell.ShowTone(true);
                var studio=shell.studio;
                void Click(string id){
                    var b=studio.Get<Button>(id);
                    if(!b.IsVisible||!b.IsEnabled)throw new InvalidOperationException(id);
                    b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    shell.UpdateLayout();
                }
                void Capture(string name){
                    shell.UpdateLayout();
                    var image=new RenderTargetBitmap(896,588,96,96,PixelFormats.Pbgra32);
                    image.Render(root);
                    var png=new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(image));
                    using(var file=File.Create(name+".png"))png.Save(file);
                }
                Capture("start");
                Click("FlowAction");
                studio.ShowMusicExample();
                if(studio.Get<TextBlock>("FlowTitle").Text!="低音已收紧")throw new InvalidOperationException("Simulated music");
                Capture("auto");
                Click("FlowMore");Click("FlowRoom");
                Capture("room");
                Click("RoomAdvanced");Capture("equalizer");
                shell.ShowTone(false);
                Capture("device");
                shell.Page(true);
                ((Button)root.FindName("FlyoutPrefsBtn")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var preferences=(Grid)root.FindName("FlyoutPrefs");
                if (!preferences.IsVisible || preferences.Children.Count!=1)
                    throw new InvalidOperationException("Flyout settings");
                Capture("flyout-settings");
                shell.Page(false);
                var window = new Pairing(null) { ShowActivated=false, ShowInTaskbar=false,
                    WindowStartupLocation=WindowStartupLocation.Manual, Left=-4000, Top=-4000 };
                window.Show();
                var pane=(ScrollViewer)window.Content;
                pane.Background=window.Background;
                var adapters=(ListBox)pane.FindName("Adapters");
                var devices=(ListBox)pane.FindName("Devices");
                var connect=(Button)pane.FindName("Pair");
                var assign=(Button)pane.FindName("Assign");
                var restore=(Button)pane.FindName("Restore");
                adapters.ItemsSource=new[]{new Bridge.Option("1   USB 蓝牙适配器   ·   WinUSB","winusb","mock")};
                if (assign.IsEnabled || restore.IsEnabled || connect.IsEnabled) throw new InvalidOperationException("Implicit selection");
                adapters.SelectedIndex=0;
                devices.ItemsSource=new[]{
                    new Bridge.Option("WH-1000XM6   ·   尾号 00:02   ·   -38 dBm","","mock6",model:"WH-1000XM6"),
                    new Bridge.Option("WH-1000XM5   ·   尾号 00:01   ·   -45 dBm","","mock5",model:"WH-1000XM5")
                };
                devices.SelectedIndex=0;
                if (!connect.IsEnabled || assign.IsEnabled || !restore.IsEnabled) throw new InvalidOperationException("Pairing controls");
                window.UpdateLayout();
                var shot=new RenderTargetBitmap((int)pane.ActualWidth,(int)pane.ActualHeight,96,96,PixelFormats.Pbgra32);
                shot.Render(pane);
                var output=new PngBitmapEncoder();
                output.Frames.Add(BitmapFrame.Create(shot));
                using(var file=File.Create("pairing.png"))output.Save(file);
                adapters.SelectedIndex=-1;
                if (connect.IsEnabled || restore.IsEnabled || devices.HasItems) throw new InvalidOperationException("Stale scan");
                window.Close();
                shell.Close();
            };
            return app.Run(shell);
        }
    }

    internal sealed partial class Studio
    {
        internal void ShowMusicExample()
        {
            if(!simulated||!ready||!config.enabled||!Following||!HasMusicDepth)
                throw new InvalidOperationException("Automatic tuning must be enabled first");
            report.scene="music";report.detection="confirmed";report.signal=true;
            report.profile="bass";
            report.actual=config.curve.Copy();
            report.actual.db[1]-=1;
            DrawFlow();
        }
    }
}
#endif
