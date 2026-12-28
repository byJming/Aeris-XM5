using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Aeris
{
    static class Preview
    {
        // Test-only fixtures. No pipe or adapter is opened.
        public static int Run(string[] args)
        {
            if (args.Length == 1 && args[0] == "--orbit") return OrbitTest.RunIsolated();
            var app=new Application();
            var shell=new Shell(true);
            var state=new Headset { Online=true, State="streaming", Volume=34, Battery=60, Bitrate=990,
                Rate=48000, Bits=24, Channels=2, Codec="LDAC", GuardAvailable=true, MuteOutput=true, AutoConnect=true, AutoReconnect=true,
                Hotkey="ctrl+alt+b", Quality="abr" };
            shell.ContentRendered += async (_,__) => {
                var root=(Grid)((Viewbox)shell.Content).Child;
                var home=(Grid)root.FindName("Home");
                var row=(CheckBox)root.FindName("Protect");
                var guard=(CheckBox)root.FindName("Guard");
                var shade=(Grid)root.FindName("Shade");
                shell.VerifyWelcome();
                shell.Apply(state);
                Capture(shell,"streaming");
                shell.ShowTone(true);
                shell.studio.VerifyFlow(shell,state,name=>Capture(shell,name));
                await shell.studio.VerifyRoom(shell,root,name=>Capture(shell,name));
                var pcm=new float[768000];
                var trial=Studio.EncodeClip(new ToneCurve(),pcm);
                if(pcm.Length!=768000||trial.Length<4096000||trial.Length>4100000||trial.Contains("/")||trial.Contains("+"))
                    throw new InvalidOperationException("Clip export");
                for(int k=0;k<6;k++){
                    var sound=new RoomSound{Style=k};
                    var a=sound.Render();
                    if(RoomSound.Identify(a)!=k)throw new InvalidOperationException("Recall");
                    for(int j=-1;j<6;j++)
                    foreach(int amount in new[]{-100,100})
                    foreach(int body in new[]{-100,100}){
                        sound.Light=amount;sound.Body=body;sound.Issue=j;
                        var plot=new TonePlot.Curve(sound.Render());
                        if(plot.Extent>3.98||System.Linq.Enumerable.Max(plot.Values)-System.Linq.Enumerable.Min(plot.Values)>5.5)
                            throw new InvalidOperationException("Extreme mix");
                    }
                }
                Capture(shell,"room");
                var roomStatus=shell.studio.Get<TextBlock>("RoomStatus").Text;
                var styles=shell.studio.Get<System.Windows.Controls.Primitives.UniformGrid>("RoomStyles");
                ((Button)styles.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Capture(shell,"fresh");
                var issues=shell.studio.Get<System.Windows.Controls.Primitives.UniformGrid>("RoomIssues");
                var original=shell.studio.Get<TextBlock>("RoomStatus").Text;
                void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Press((Button)issues.Children[1]);
                if(!shell.studio.Get<TextBlock>("RoomTip").Text.Contains("向前"))throw new InvalidOperationException("Fix");
                Press(shell.studio.Get<Button>("RoomUndo"));
                if(shell.studio.Get<TextBlock>("RoomStatus").Text!=original)throw new InvalidOperationException("Undo");
                Press(shell.studio.Get<Button>("RoomReset"));
                if(shell.studio.Get<TextBlock>("RoomStatus").Text!=roomStatus||shell.studio.Get<Button>("RoomApply").IsEnabled)
                    throw new InvalidOperationException("Reset lost the scene");
                Press(shell.studio.Get<Button>("RoomUndo"));
                await System.Threading.Tasks.Task.Delay(85);
                if(shell.studio.Get<Button>("RoomPlay").IsEnabled || shell.studio.Get<Button>("RoomFile").IsEnabled)
                    throw new InvalidOperationException("Offline preview must keep audio controls disabled");
                shell.studio.Get<Button>("RoomAdvanced").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Capture(shell,"tone");
                shell.studio.Library();Capture(shell,"presets");
                shell.studio.Rules();Capture(shell,"rules");
                shell.studio.Verify();Capture(shell,"blind");
                shell.studio.Start(0);Capture(shell,"listen");
                void Hit(string key)=>shell.studio.Get<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for(int i=0;i<4;i++){
                    var choices=shell.studio.Get<System.Windows.Controls.Primitives.UniformGrid>("Choices");
                    if(choices.IsEnabled)throw new InvalidOperationException("New round has stale votes");
                    if(!shell.studio.AuditionKey(System.Windows.Input.Key.A,false) || choices.IsEnabled)
                        throw new InvalidOperationException("A key or vote guard failed");
                    shell.studio.AuditionKey(System.Windows.Input.Key.B,false);
                    if(!choices.IsEnabled)throw new InvalidOperationException("Vote still unavailable");
                    if(i==1)Capture(shell,"voting");
                    Hit(i==0 || i==2?"VoteB":"Tie");
                }
                Capture(shell,"trained");
                if(shell.studio.Get<System.Windows.Controls.Primitives.UniformGrid>("Strength").Visibility!=Visibility.Visible)
                    throw new InvalidOperationException("Missing dry / winner controls");
                var actions=shell.studio.Get<StackPanel>("ResultActions");
                var accept=(Button)actions.Children[actions.Children.Count-1];
                if(!accept.IsEnabled || !shell.studio.AuditionKey(System.Windows.Input.Key.A,false) || accept.IsEnabled)
                    throw new InvalidOperationException("Cannot save a different sound from the selected one");
                shell.studio.AuditionKey(System.Windows.Input.Key.B,false);
                if(!accept.IsEnabled)throw new InvalidOperationException("Result not restored");
                ((Button)actions.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Hit("ListenA"); Hit("ListenB"); Hit("Tie");
                if(shell.studio.Get<TextBlock>("ResultTitle").Text!="这是你最后选中的声音")throw new InvalidOperationException("Result back");
                Hit("Return");
                if(shell.studio.AuditionKey(System.Windows.Input.Key.A,false))throw new InvalidOperationException("Stale audition keys");
                Hit("Train");
                for(int i=0;i<4;i++){Hit("ListenA");Hit("ListenB");Hit("Tie");}
                if(shell.studio.Get<TextBlock>("ResultTitle").Text!="保留原声")throw new InvalidOperationException("Dry baseline");
                Hit("Return");shell.studio.Start(2);
                for(int i=0;i<6;i++){Hit("ListenA");Hit("ListenB");Hit("VoteB");}
                Capture(shell,"score");
                Hit("Return");Hit("RoomReturn");
                Press((Button)styles.Children[1]);
                await System.Threading.Tasks.Task.Delay(85);
                Press(shell.studio.Get<Button>("RoomApply"));
                if(shell.studio.Get<Button>("RoomApply").IsEnabled||!shell.studio.Get<TextBlock>("RoomStatus").Text.Contains("已应用"))
                    throw new InvalidOperationException("Save");
                Hit("RoomAdvanced");
                if(shell.studio.Get<TextBox>("Db").Text!="0" || shell.studio.Master.IsChecked!=true)
                    throw new InvalidOperationException("Save mismatch");
                shell.ShowTone(false);
                var area=row.TransformToAncestor(home).TransformBounds(new Rect(row.RenderSize));
                if(area.Left<0 || area.Top<0 || area.Right>home.ActualWidth+.01 || area.Bottom>home.ActualHeight+.01 ||
                   area.Height<40 || area.Width<420 || row.IsChecked!=true)
                    throw new InvalidOperationException("Clipped or inactive guard row");
                row.IsChecked=false;
                if(row.IsChecked!=true || shade.Visibility!=Visibility.Visible)
                    throw new InvalidOperationException("Guard disabled before confirmation");
                Capture(shell,"confirm");
                ((Button)root.FindName("Cancel")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(shade.Visibility!=Visibility.Collapsed || row.IsChecked!=true)throw new InvalidOperationException("Cancel");
                shell.Page(true);
                Capture(shell,"settings");
                Press((Button)root.FindName("FlyoutPrefsBtn"));
                var page=(Grid)((Grid)root.FindName("FlyoutPrefs")).Children[0];
                var modes=(Panel)page.FindName("FlyoutModes");
                var media=(CheckBox)page.FindName("FlyoutMedia");
                var edge=(CheckBox)page.FindName("FlyoutEdge");
                var show=(Button)page.FindName("FlyoutShow");
                if(!page.IsVisible || !show.IsEnabled || media.IsChecked!=true || !edge.IsEnabled || edge.IsChecked!=true)
                    throw new InvalidOperationException("Flyout defaults");
                Capture(shell,"flyout-settings");
                Press(show);
                foreach(var name in new[]{"EdgeHint","MediaHint"})
                {
                    var caption=(TextBlock)page.FindName(name);
                    if(caption.ActualHeight>26 || caption.ActualHeight<12)
                        throw new InvalidOperationException("Flyout caption "+name);
                }
                Press((Button)modes.Children[2]);
                if(show.IsEnabled || media.IsEnabled || edge.IsEnabled || edge.IsChecked!=false)
                    throw new InvalidOperationException("Flyout disabled");
                Press((Button)modes.Children[1]);
                if(!show.IsEnabled || !media.IsEnabled || edge.IsEnabled || edge.IsChecked!=false)
                    throw new InvalidOperationException("Manual flyout");
                Press((Button)modes.Children[0]);
                if(!edge.IsEnabled || edge.IsChecked!=true)throw new InvalidOperationException("Restore edge mode");
                edge.IsChecked=false;
                edge.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                if(edge.IsChecked!=false || media.IsChecked!=true || !show.IsEnabled)
                    throw new InvalidOperationException("Independent edge switch");
                Press((Button)modes.Children[1]);
                media.IsChecked=false;
                media.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                Press((Button)page.FindName("FlyoutBack"));
                Press((Button)root.FindName("FlyoutPrefsBtn"));
                if(media.IsChecked!=false || ((Button)modes.Children[1]).FontWeight!=FontWeights.SemiBold)
                    throw new InvalidOperationException("Flyout preferences");
                Press((Button)modes.Children[0]);
                if(edge.IsChecked!=false || media.IsChecked!=false || !edge.IsEnabled)
                    throw new InvalidOperationException("Restore independent preferences");
                Press((Button)page.FindName("FlyoutBack"));
                if(guard.IsChecked!=true)throw new InvalidOperationException("Guard mismatch");
                state.MuteOutput=false; shell.Apply(state);
                if(guard.IsChecked!=false || row.IsChecked!=false || !guard.IsEnabled ||
                    !((Button)root.FindName("Hotkey")).IsEnabled)throw new InvalidOperationException("Off state");
                Capture(shell,"settings-off");
                shell.Page(false);
                Capture(shell,"guard-off");
                // A single burst must leave the slider and rate at the last event.
                for(int i=0;i<1000;i++)
                    shell.QueueState(new Headset { Online=true, State="streaming", Volume=i%100, Battery=50, Bitrate=660+i%2*330,
                        Rate=48000, Bits=24, Channels=2, Codec="LDAC", GuardAvailable=true, Quality="abr" });
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                if(((TextBlock)root.FindName("Rate")).Text!="990" || ((Slider)root.FindName("Volume")).Value!=99)
                    throw new InvalidOperationException("Dropped last state");
                shell.Apply(new Headset { Online=true, State="streaming", Volume=41, Battery=70, Bitrate=660,
                    Rate=48000, Bits=24, Channels=2, Codec="LDAC", GuardAvailable=true, Quality="abr" });
                if(((TextBlock)root.FindName("Rate")).Text!="660" || ((Slider)root.FindName("Volume")).Value!=41 ||
                   ((TextBlock)root.FindName("Battery")).Text!="70%")throw new InvalidOperationException("Metric refresh");
                state.MuteOutput=true;
                state.State="idle";state.Message="status.device_off";
                shell.Apply(state);Capture(shell,"idle");
                state.State="connecting";shell.Apply(state);Capture(shell,"connecting");
                shell.Apply(new Headset()); Capture(shell,"offline");
                if(row.IsEnabled || guard.IsEnabled)throw new InvalidOperationException("Guard offline");
                shell.Close();
            };
            shell.ShowActivated=false;
            shell.ShowInTaskbar=false;
            shell.WindowStartupLocation=WindowStartupLocation.Manual;
            shell.Left=-4000; shell.Top=-4000;
            return app.Run(shell);
        }
        static void Capture(Shell shell,string name)
        {
            shell.UpdateLayout();
            var root=(Grid)((Viewbox)shell.Content).Child;
            var bitmap=new RenderTargetBitmap(896,588,96,96,PixelFormats.Pbgra32);
            bitmap.Render(root);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bitmap));
            using (var f=File.Create("ui-"+name+".png"))enc.Save(f);
        }
    }
}
