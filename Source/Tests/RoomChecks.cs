using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Aeris
{
    // Included only in Preview.exe. No UI injection or connection to the adapter.
    internal sealed partial class Studio
    {
        static void Expect(bool ok,string detail){if(!ok)throw new InvalidOperationException("Room: "+detail);}
        static void Tap(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void ClickSwitch(CheckBox b)=>b.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        internal void VerifyFlow(Shell shell,Headset active,Action<string> capture)
        {
            if(!simulated)throw new InvalidOperationException();
            var old=report;
            try{
                Expect(page=="Flow"&&report.profile!=null,"new landing page");
                var saved=new ToneConfig{curve=RoomSound.Stock(1)};
                saved.presets["Favorite"]=saved.curve.Copy();
                saved.rules["example.exe"]="live";
                report=new ToneState{config=saved,profile="",detection="idle"};
                OpenFlow();
                Expect(!config.enabled&&!Following&&Taste<0,"enter should not rewrite legacy state");
                Tap(B("FlowMore"));Tap(B("FlowOther"));
                Expect(!Following&&config.enabled&&config.curve.Same(RoomSound.Stock(1)),"explicit legacy restore");
                Tap(B("FlowAction"));Tap(B("FlowAction"));
                Expect(Following&&config.enabled&&config.curve.Same(RoomSound.Stock(1)),"custom EQ retained");
                Tap(B("FlowAction"));
                config.curve=new ToneCurve();config.mode="base";config.follow=false;
                OpenFlow();capture("flow-off");
                Expect(!B("FlowRoom").IsVisible&&!B("FlowAdvanced").IsVisible&&!tasteButtons[0].IsVisible,"one start action");
                Tap(tasteButtons[2]);Expect(!config.enabled,"hidden choices cannot enable EQ");
                Tap(B("FlowAction"));
                Expect(Following&&config.enabled&&Taste==0,"one click to natural");
                Expect(config.rules.Count==1&&config.presets["Favorite"].Same(RoomSound.Stock(1)),"preserve other choices");
                capture("flow-wait");
                shell.Apply(new Headset{Online=true,State="idle"});
                Expect(T("FlowTitle").Text=="偏好已保存"&&tasteMarks[0].Text=="已保存"&&Following&&config.enabled,"offline keeps selection");
                capture("flow-offline");
                shell.Apply(active);
                Expect(T("FlowTitle").Text=="准备好听歌了","reconnect");
                report.signal=true;report.detection="mixed";DrawFlow();
                Expect(T("FlowHint").Text.Contains("多个应用"),"mixed sources");
                capture("flow-mixed");
                report.detection="pending";DrawFlow();Expect(T("FlowTitle").Text.Contains("正在听"),"collecting");
                report.detection="unknown";DrawFlow();Expect(T("FlowTitle").Text.Contains("暂未识别"),"uncertain");
                report.detection="held";DrawFlow();Expect(T("FlowTitle").Text.Contains("沿用"),"short gap");
                report.detection="confirmed";report.profile="bass";DrawFlow();
                Expect(T("FlowTitle").Text.Contains("保持"),"no false benefit for unchanged filters");
                foreach(var profile in new[]{"bass","bright","thin",""}){
                    report.profile=profile;report.actual=config.curve.Copy();
                    if(profile!="")report.actual.db[profile=="bright"?6:1]+=profile=="thin"?1:-1;
                    DrawFlow();
                    Expect(T("FlowState").Text.Contains("已识别音乐"),"separate recognition and effect");
                    Expect((profile=="")==T("FlowTitle").Text.Contains("保持"),"profile display");
                    capture("flow-"+(profile==""?"steady":profile));
                }
                var compare=B("FlowCompare");
                var src=PresentationSource.FromVisual(shell);
                string before=json.Serialize(config);
                void KeyCompare(RoutedEvent evt)=>compare.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,src,0,Key.Space){RoutedEvent=evt});
                KeyCompare(Keyboard.PreviewKeyDownEvent);
                Expect(held&&roomLive&&!tasteButtons[0].IsEnabled,"dry preview");
                capture("flow-compare");
                KeyCompare(Keyboard.PreviewKeyUpEvent);
                Expect(!held&&!roomLive&&tasteButtons[0].IsEnabled,"release");
                KeyCompare(Keyboard.PreviewKeyDownEvent);
                compare.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.LostMouseCaptureEvent});
                Expect(!held&&!roomLive,"capture lost");
                KeyCompare(Keyboard.PreviewKeyDownEvent);
                compare.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice,0,compare,null){RoutedEvent=Keyboard.LostKeyboardFocusEvent});
                Expect(!held&&!roomLive,"keyboard focus lost");
                KeyCompare(Keyboard.PreviewKeyDownEvent);MinimizeRoom();Expect(!held&&!roomLive,"minimize");
                KeyCompare(Keyboard.PreviewKeyDownEvent);CancelHold();Expect(!held&&!roomLive,"deactivation");
                KeyCompare(Keyboard.PreviewKeyDownEvent);shell.Apply(new Headset{Online=true,State="idle"});
                Expect(!held&&!roomLive&&!compare.IsVisible,"disconnect");
                shell.Apply(active);
                KeyCompare(Keyboard.PreviewKeyDownEvent);Back();
                Expect(!held&&!roomLive&&before==json.Serialize(config),"exit dry preview without writing");
                Tap(B("FlowMore"));capture("flow-tools");
                Expect(flowTools&&!tasteButtons[0].IsVisible&&B("FlowAdvanced").IsVisible,"secondary tools");
                Expect(Back()&&!flowTools&&page=="Flow","escape keeps landing page");
                for(int i=0;i<tasteButtons.Length;i++){
                    Tap(tasteButtons[i]);Tap(tasteButtons[i]);
                    Expect(Taste==i&&config.enabled&&Following&&config.curve.Same(foundations[i]),"repeat choice");
                    var p=new TonePlot.Curve(config.curve);
                    Expect(p.Extent<2.6&&p.Values.Max()-p.Values.Min()<4.6,"moderate default");
                }
                Expect(RoomMemory.Equal(foundations[2],RoomSound.Stock(3)),"same vocal profile");
                Tap(B("FlowMore"));Tap(B("FlowOther"));Expect(config.mode=="base"&&!config.follow&&Taste==3,"keep taste");
                Tap(tasteButtons[1]);Expect(!Following&&Taste==1,"edit fixed");
                capture("flow-fixed");
                Tap(B("FlowAction"));Expect(!config.enabled&&Taste==1,"dry");
                Tap(B("FlowAction"));Expect(config.enabled&&!Following&&Taste==1,"restore fixed");
                Tap(B("FlowMore"));Tap(B("FlowOther"));Expect(Following&&Taste==1,"resume automatic");
                var wire=json.Serialize(report);
                report=json.Deserialize<ToneState>(wire);
                DrawFlow();
                Expect(Following&&Taste==1&&config.enabled,"reload");
                config.depth["music"]=0;DrawFlow();
                Expect(T("FlowTitle").Text.Contains("暂停"),"disabled music intensity");
                config.depth["music"]=70;
                report.scene="movie";DrawFlow();Expect(T("FlowTitle").Text=="电影场景","other scene");
                Tap(B("FlowMore"));Tap(B("FlowAdvanced"));Expect(page=="Main","professional");
                Tap(B("RoomReturn"));Expect(page=="Flow"&&Following,"professional return");
                Tap(B("FlowMore"));Tap(B("FlowRoom"));Expect(page=="Room","room");
                Tap(B("RoomHome"));Expect(page=="Flow"&&!roomLive&&Following,"room return");
                var current=report;
                KeyCompare(Keyboard.PreviewKeyDownEvent);Expect(held&&roomLive,"start before tab switch");
                shell.ShowTone(false);Expect(!held&&!roomLive,"preview released on page change");
                shell.ShowTone(true);Expect(page=="Flow"&&!flowTools,"reopen landing page");
                report=current;report.detection=null;DrawFlow();Expect(!B("FlowAction").IsEnabled,"old detection protocol");
                report.profile=null;DrawFlow();capture("flow-legacy");
                Expect(!B("FlowAction").IsEnabled&&!tasteButtons[0].IsEnabled&&tasteMarks.All(t=>t.Text==""),"legacy core guard");
                Tap(B("FlowAction"));Expect(Following&&config.enabled&&Taste==1,"unsupported no writes");
            }
            finally{report=old;Render();OpenFlow();}
        }

        internal async Task VerifyRoom(Shell shell,Grid root,Action<string> capture)
        {
            if(!simulated)throw new InvalidOperationException();
            var status=report;
            var previous=memory;
            string storage=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"room-test-"+Guid.NewGuid().ToString("N")+".json");
            try{
                var src=PresentationSource.FromVisual(shell);
                foreach(string id in new[]{"SettingsBtn","ToneTab","Protect"}){
                    var button=(Control)root.FindName(id);
                    button.ApplyTemplate();
                    var ring=button.Template.FindName("keyboardCue",button) as Border;
                    Expect(button.FocusVisualStyle==null&&ring?.Style!=null,id+" missing template cue");
                    button.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,src,0,Key.Tab){RoutedEvent=Keyboard.PreviewKeyDownEvent});
                    Expect((Visibility)shell.Resources["AerisKeyboardCue"]==Visibility.Visible,id+" tab");
                    button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent});
                    Expect((Visibility)shell.Resources["AerisKeyboardCue"]==Visibility.Collapsed,id+" mouse");
                    Expect(ring.Visibility==Visibility.Collapsed,id+" ring after press");
                    Expect(!((System.Windows.Controls.Primitives.ButtonBase)button).IsPressed,id+" pressed");
                }
                var active=(Button)root.FindName("ToneTab");
                active.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,src,0,Key.Tab){RoutedEvent=Keyboard.PreviewKeyDownEvent});
                Tap(active);
                Expect((Visibility)shell.Resources["AerisKeyboardCue"]==Visibility.Collapsed,"Tab then invoke");
                memory=new RoomMemory(storage);
                ToneCurve old=new RoomSound{Style=1,Depth=57}.Render();
                report=new ToneState{config=new ToneConfig{enabled=false,curve=old},actual=old.Copy()};
                OpenRoom();
                Expect(sound.Style==1&&T("RoomPercent").Text=="57%"&&!RoomPower.IsChecked.Value,"1.2.0 57 percent migration");
                Expect(RoomMemory.Equal(sound.Render(),old),"legacy bit parity");
                Expect(RoomSound.Dry(MonitorCurve)&&!B("RoomCompare").IsEnabled,"disabled means dry");
                capture("room-off");
                Tap(B("RoomAdvanced"));
                Tap(bands[2]);
                var box=Get<TextBox>("Db");
                string value=old.db[2].ToString("0.###");
                Expect(box.Text==value,"three digits");
                void FocusField()=>box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice,0,null,box){RoutedEvent=Keyboard.GotKeyboardFocusEvent});
                void BlurField()=>box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice,0,box,null){RoutedEvent=Keyboard.LostKeyboardFocusEvent});
                FocusField();BlurField();Expect(!config.enabled&&config.curve.db[2]==old.db[2],"focus must not enable");
                FocusField();box.Text="-";Render();Expect(box.Text=="-","pending edit clobbered");
                BlurField();Expect(box.Text==value&&!config.enabled,"invalid value");
                Tap(B("RoomReturn"));
                ClickSwitch(RoomPower);
                Expect(config.enabled&&RoomMemory.Equal(MonitorCurve,old)&&RoomPower.IsChecked.Value,"enable existing 57%");
                var compare=B("RoomCompare");
                compare.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,src,0,Key.Space){RoutedEvent=Keyboard.PreviewKeyDownEvent});
                Expect(held&&!B("RoomApply").IsEnabled,"hold dry");
                compare.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,src,0,Key.Space){RoutedEvent=Keyboard.PreviewKeyUpEvent});
                Expect(!held&&RoomMemory.Equal(MonitorCurve,old),"release to 57%");
                Hold(true);CancelHold();Expect(!held,"focus loss must release");
                Tap(flavors[1]);SelectOrigin(0);
                Expect(!modified&&sound.Depth==57,"reselect must not change amount");
                Dial("RoomDepth").Value=100;SelectOrigin(0);
                Expect(sound.Depth==100,"same origin halved");
                Tap(B("RoomReset"));
                Expect(!modified&&sound.Depth==57,"reset baseline");
                SelectOrigin(2);Dial("RoomDepth").Value=42;Dial("RoomLight").Value=-24;Dial("RoomBody").Value=17;
                Tap(fixes[3]);
                await Task.Delay(100);
                Expect(modified&&roomLive&&sound.Origin==2&&sound.Issue==3,"mixed preview");
                var actual=draft.Copy();capture("room-mix");
                Tap(B("RoomAdvanced"));memory=new RoomMemory(storage);Tap(B("RoomReturn"));
                Expect(!memory.Damaged&&modified&&!roomLive&&sound.Depth==42&&sound.Style==1&&sound.Body==17&&sound.Light== -24&&
                       sound.Origin==2&&sound.Issue==3&&draft.Same(actual)&&RoomMemory.Equal(config.curve,old),"draft reopen");
                Expect((string)B("RoomApply").Content=="继续试听","stale draft indicator");
                capture("room-draft");
                Tap(B("RoomApply"));await Task.Delay(85);
                Expect(roomLive&&modified,"manual resume");Tap(B("RoomApply"));
                Expect(!modified&&RoomMemory.Equal(config.curve,actual)&&config.enabled,"apply exact");
                memory=new RoomMemory(storage);OpenRoom();
                Expect(sound.Depth==42&&sound.Style==1&&sound.Light== -24&&sound.Body==17&&sound.Issue==3&&
                    sound.Origin==2&&RoomMemory.Equal(MonitorCurve,actual)&&!modified,"reopen applied recipe");
                Tap(fixes[3]);Tap(fixes[3]);Expect(!modified&&!B("RoomApply").IsEnabled,"no-op change");
                Dial("RoomDepth").Value=0;
                Expect(RoomSound.Equivalent(draft,RoomSound.Stock(2))&&!fixes[0].IsEnabled,"origin is audible");
                SelectOrigin(0);
                Expect(RoomSound.Dry(draft)&&!B("RoomCompare").IsEnabled,"0% with corrections");
                await Task.Delay(90);Tap(B("RoomApply"));memory=new RoomMemory(storage);OpenRoom();
                Expect(!config.enabled&&sound.Depth==0,"zero at restart");
                ClickSwitch(RoomPower);
                Expect(config.enabled&&sound.Depth==42&&RoomMemory.Equal(MonitorCurve,actual),"power should recall");
                Dial("RoomDepth").Value=55;RememberDraft();
                var changed=config.curve.Copy();changed.db[1]+=.12;
                config.curve=changed;report.actual=changed.Copy();OpenRoom();
                Expect(!modified&&sound.Style== -1&&draft.Same(changed),"ignore stale memory");
                var custom=new ToneCurve();custom.db[3]=8;custom.hz[3]=920;
                var manual=new RoomSound{Style= -1,Personal=custom,Depth=99};
                Expect(!manual.CanPickOrigin&&manual.Render().db[3]==7.92,"professional mix");
                manual.Depth=100;manual.Light=1;
                Expect(manual.Render().db[3]>7.95,"professional fine adjustment");
                for(int k=0;k<6;k++){
                    var original=RoomSound.Stock(k);
                    Expect(builtins[RoomSound.Names[k]].SequenceEqual(original.db),"inconsistent names");
                    for(int j=0;j<6;j++){
                        var fixedSound=new RoomSound{Style=k,Issue=j};
                        Expect(!RoomSound.Equivalent(fixedSound.Render(),original),"silent fix "+k+"/"+j);
                        fixedSound.Depth=0;
                        Expect(RoomSound.Dry(fixedSound.Render()),"residual gain");
                    }
                    if(k==0)continue;
                    for(int n=1;n<=100;n++){
                        var plain=new RoomSound{Style=k,Depth=n};
                        var recall=new RoomMemory(null).Recall(plain.Render());
                        Expect(recall.Style==k&&recall.Depth==n,"legacy "+k+"/"+n);
                    }
                }
                Render();Page("Main");Rules();
                var row=(Grid)Entries.Children[0];var bar=row.Children.OfType<Slider>().Single();
                var steps=row.Children.OfType<Button>().ToArray();
                bar.Value=83;Expect(config.depth["music"]==83,"drag scene");
                Tap(steps[0]);Expect(config.depth["music"]==73&&bar.Value==73,"minus scene");
                bar.Value=100;Expect(!steps[1].IsEnabled,"scene overflow");bar.Value=0;Expect(!steps[0].IsEnabled,"scene underflow");
                File.WriteAllText(storage,"{oops");
                var corrupt=new RoomMemory(storage);
                Expect(corrupt.Damaged&&!corrupt.KeepDraft(config,new RoomSound{Style=1})&&File.ReadAllText(storage)=="{oops","corrupt cache protected");
            }
            finally{
                EndRoom();memory=previous;report=status;selected=3;Render();OpenRoom();
                if(File.Exists(storage))File.Delete(storage);
            }
        }
    }
}
