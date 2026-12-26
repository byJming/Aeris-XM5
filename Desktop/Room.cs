using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Aeris
{
    internal sealed partial class Studio
    {
        RoomSound sound=new RoomSound();
        ToneCurve draft=new ToneCurve();
        readonly List<Tuple<RoomSound,bool>> undoRoom=new List<Tuple<RoomSound,bool>>();
        readonly Brush roomPanel=Artwork.Brush("#1D1E25"), roomLine=Artwork.Brush("#17FFFFFF");
        readonly Button[] flavors=new Button[6], fixes=new Button[6];
        readonly Brush[] highlights=new Brush[6], shades=new Brush[6];
        readonly DispatcherTimer adjust=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(55)};
        bool paintingRoom, roomDue, roomSending, roomBusy, roomLive, held, clipOn, modified;
        int roomSession;
        string dragKey;
        RoomMemory memory;
        RoomSound baseline;
        bool canMix;
        bool applyingRoom;
        static readonly ToneCurve drySignal=new ToneCurve();
        CheckBox RoomPower=>Get<CheckBox>("RoomPower");
        ToneCurve MonitorCurve=>modified?draft:!config.enabled?drySignal:config.mode=="base"?config.curve:report.actual;
        Slider Dial(string key)=>Get<Slider>(key);
        bool RoomOnline=>simulated||connected();
        void SetupRoom()
        {
            memory=new RoomMemory(simulated?null:System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,@"..\Data\room.json")));
            RoomPower.Click+=(_,__)=>{
                if(ready&&!roomBusy&&!modified&&!paintingRoom&&!saving)SetPower();
            };
            for(int i=0;i<flavors.Length;i++){
                int idx=i;
                var tint=(Color)ColorConverter.ConvertFromString(RoomSound.Tints[i]);
                highlights[i]=Artwork.Brush(RoomSound.Tints[i]);
                var gradient=new LinearGradientBrush(Color.FromArgb(65,tint.R,tint.G,tint.B),
                    Color.FromArgb(21,tint.R,tint.G,tint.B),86);gradient.Freeze();shades[i]=gradient;
                var label=new StackPanel();
                label.Children.Add(Ribbon(i,tint));
                label.Children.Add(new TextBlock{Text=RoomSound.Names[i],FontSize=16,FontWeight=FontWeights.SemiBold,HorizontalAlignment=HorizontalAlignment.Center});
                label.Children.Add(new TextBlock{Text=RoomSound.Details[i],FontSize=12.5,Foreground=dim,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,4,0,0)});
                var b=new Button{Content=label,Padding=new Thickness(0),Margin=new Thickness(5,0,5,0)};
                AutomationProperties.SetName(b,RoomSound.Names[i]+"  "+RoomSound.Details[i]);
                AutomationProperties.SetAutomationId(b,"Flavor"+i);
                b.Click+=(_,__)=>Choose(idx);
                Get<UniformGrid>("RoomStyles").Children.Add(flavors[i]=b);
                var fix=new Button{Content=RoomSound.Issues[i],FontSize=13.5,Padding=new Thickness(0),Margin=new Thickness(4),ToolTip=RoomSound.Fix[i]};
                AutomationProperties.SetAutomationId(fix,"Fix"+i);
                fix.Click+=(_,__)=>{
                    var trial=sound.Copy();trial.Issue=trial.Issue==idx?-1:idx;
                    if(trial.Issue>=0&&RoomSound.Equivalent(draft,trial.Render())){
                        notify("当前浓度或增益限制下，修正没有改变声音。");
                        return;
                    }
                    Remember();sound=trial;ChangedRoom();
                };
                Get<UniformGrid>("RoomIssues").Children.Add(fixes[i]=fix);
            }
            foreach(string key in new[]{"RoomDepth","RoomLight","RoomBody"}){
                var slider=Dial(key);
                slider.ValueChanged+=(_,__)=>{
                    if(paintingRoom||!ready||page!="Room")return;
                    bool group=slider.IsMouseCaptureWithin||slider.IsMouseOver&&Mouse.LeftButton==MouseButtonState.Pressed;
                    if(!group||dragKey!=key)Remember();
                    dragKey=group?key:null;
                    sound.Depth=Dial("RoomDepth").Value;sound.Light=Dial("RoomLight").Value;sound.Body=Dial("RoomBody").Value;
                    ChangedRoom();
                };
                slider.LostMouseCapture+=(_,__)=>dragKey=null;
                slider.PreviewMouseLeftButtonDown+=(_,e)=>{
                    if(e.ClickCount==2){e.Handled=true;slider.Value=key=="RoomDepth"?100:0;}
                };
            }
            Click("RoomBase",PickOrigin);
            Click("RoomReset",()=>{
                Remember();
                if(modified){sound=baseline.Copy();ChangedRoom(false);}
                else{sound=new RoomSound{Style=sound.Style,Personal=sound.Personal};ChangedRoom();}
            });
            Click("RoomUndo",()=>{
                if(undoRoom.Count==0)return;
                var last=undoRoom.Last();sound=last.Item1;undoRoom.RemoveAt(undoRoom.Count-1);
                ChangedRoom(last.Item2);
            });
            Click("RoomHome",()=>Back());
            Click("RoomAdvanced",()=>{RememberDraft();EndRoom();OpenStudio(true);});
            Click("RoomReturn",ReturnFromStudio);
            Click("RoomApply",ApplyRoom);
            WireCompare(B("RoomCompare"));
            View.IsVisibleChanged+=(_,__)=>{if(!View.IsVisible&&held)Hold(false);};
            adjust.Tick+=async(_,__)=>await SendRoom();
            SetupClip();
        }
        void WireCompare(Button compare)
        {
            compare.PreviewMouseLeftButtonDown+=(_,e)=>{e.Handled=true;compare.Focus();if(compare.CaptureMouse())Hold(true);};
            compare.PreviewMouseLeftButtonUp+=(_,e)=>{e.Handled=true;compare.ReleaseMouseCapture();Hold(false);};
            compare.LostMouseCapture+=(_,__)=>Hold(false);
            compare.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Space||e.Key==Key.Enter){e.Handled=true;Hold(true);}};
            compare.PreviewKeyUp+=(_,e)=>{if(e.Key==Key.Space||e.Key==Key.Enter){e.Handled=true;Hold(false);}};
            compare.Click+=(_,__)=>Hold(!held);
            compare.LostKeyboardFocus+=(_,__)=>{if(compare.IsMouseCaptured)compare.ReleaseMouseCapture();Hold(false);};
        }

        // Six frozen line drawings, sampled once. Keep idle work independent of frame rate.
        static FrameworkElement Ribbon(int k,Color color)
        {
            var drawing=new DrawingGroup();
            using(var dc=drawing.Open()){
                for(int j=0;j<19;j++){
                    double a=j/18d;
                    var path=new StreamGeometry();
                    using(var g=path.Open()){
                        for(int n=0;n<=90;n++){
                            double t=n/90d, x=3+104*t, env=Math.Sin(Math.PI*t);
                            double phase=2*Math.PI*t;
                            double y=21;
                            switch(k){
                                case 0:y+=(a-.5)*18*env+4*Math.Sin(phase+a*2)*env;break;
                                case 1:y+=env*(15*Math.Sin(phase*1.18+2.3*a)+4*Math.Sin(phase*2-.65*a));break;
                                case 2:y+=env*(12*Math.Cos(phase*.9-3.6*a)+6*Math.Sin(phase*1.25+2));break;
                                case 3:y+=env*(14*Math.Sin(phase*2.15+a*2)+7*(a-.5));break;
                                case 4:y+=env*(11*Math.Cos(phase*1.6-4*a)+6*Math.Cos(phase*.7-a));break;
                                default:y+=env*(15*Math.Cos(phase*1.35+4.6*a)+4*Math.Sin(phase*2.7));break;
                            }
                            if(n==0)g.BeginFigure(new Point(x,y),false,false);else g.LineTo(new Point(x,y),true,false);
                        }
                    }
                    var pen=new Pen(new SolidColorBrush(Color.FromArgb((byte)(47+141*a),color.R,color.G,color.B)),.9);
                    dc.DrawGeometry(null,pen,path);
                }
                dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,110,44));
            }
            drawing.Freeze();
            return new Image{Source=new DrawingImage(drawing),Width=110,Height=44,Margin=new Thickness(0,0,0,4)};
        }
        void RememberDraft()
        {
            if(!applyingRoom&&!memory.KeepDraft(config,modified?sound:null)&&visible)
                notify("未能记住本次调整，已应用的声音不受影响。");
        }
        void OpenRoom()
        {
            if(dirty){save.Stop();edit.Stop();Flush();}
            Page("Room");baseline=memory.Active(config);
            var pending=memory.Draft(config);modified=pending!=null;
            sound=pending??baseline.Copy();draft=sound.Render();canMix=sound.CanMix;
            undoRoom.Clear();dragKey=null;
            DrawRoom();
            if(memory.Damaged)notify("听音室记录无法读取，已保留原文件。当前声音取自核心。");
        }
        void Choose(int style)
        {
            if(style==0&&sound.Style==0&&!sound.Adjusted&&!modified&&RoomSound.Dry(MonitorCurve))return;
            if(style==sound.Style&&style!=0){
                if(modified&&!roomLive){ScheduleRoom();return;}
                if(config.enabled||modified)return;
                if(sound.Depth>0){Remember();ChangedRoom();return;}
            }
            Remember();
            sound=style!=0&&style==baseline.Style&&baseline.Depth>0?baseline.Copy():new RoomSound{Style=style};
            ChangedRoom();
        }
        void Change(Action<RoomSound> fn){Remember();fn(sound);ChangedRoom();}
        void Remember()
        {
            dragKey=null;
            if(undoRoom.Count>=32)undoRoom.RemoveAt(0);
            undoRoom.Add(Tuple.Create(sound.Copy(),modified));
        }
        void PickOrigin()
        {
            var list=new StackPanel{Margin=new Thickness(5)};
            var popup=new Popup{PlacementTarget=B("RoomBase"),Placement=PlacementMode.Top,StaysOpen=false,AllowsTransparency=true,
                Child=new Border{Child=list,Background=Artwork.Brush("#272833"),BorderBrush=chosen,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(14)}};
            for(int i=0;i<6;i++){
                int idx=i;
                var b=Chip((idx==sound.Origin?"✓   ":"      ")+RoomSound.Names[i],()=>{
                    popup.IsOpen=false;
                    SelectOrigin(idx);
                });
                b.Style=B("RoomBase").Style;b.Foreground=highlights[idx];b.Height=34;b.Width=113;
                b.FontFamily=View.GetValue(TextElement.FontFamilyProperty) as FontFamily;
                b.IsEnabled=idx!=sound.Style||idx==sound.Origin;
                AutomationProperties.SetAutomationId(b,"Origin"+i);
                if(idx==sound.Origin)b.Background=chosen;
                list.Children.Add(b);
            }
            popup.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){popup.IsOpen=false;e.Handled=true;}};
            popup.Opened+=(_,__)=>((Button)list.Children[sound.Origin]).Focus();
            popup.IsOpen=true;
        }
        void SelectOrigin(int index)
        {
            if(index==sound.Origin||index==sound.Style||!sound.CanPickOrigin)return;
            Change(s=>{s.Origin=index;if(s.Depth==100)s.Depth=50;});
        }
        void ChangedRoom(bool edited=true)
        {
            draft=sound.Render();canMix=sound.CanMix;
            bool same=RoomSound.Equivalent(draft,config.enabled?config.curve:drySignal);
            modified=edited&&!same;
            if(same&&edited&&config.enabled&&config.mode!="base"&&sound.Style==0&&RoomSound.Dry(draft))
                modified=!RoomSound.Dry(report.actual);
            if(!modified&&memory.Draft(config)!=null)RememberDraft();
            ScheduleRoom();DrawRoom();
        }
        internal void CancelHold()
        {
            if(!held)return;
            var compare=B(page=="Flow"?"FlowCompare":"RoomCompare");
            if(compare.IsMouseCaptured)compare.ReleaseMouseCapture();
            Hold(false);
        }
        internal void MinimizeRoom()
        {
            if(page=="Flow")CancelHold();
            if(page!="Room"||!visible)return;
            if(clipOn||cancelClip!=null||roomLive||roomSending||roomDue||held){EndRoom();DrawRoom();}
        }
        void Hold(bool down)
        {
            if(page=="Flow"){HoldFlow(down);return;}
            if(page!="Room"||down==held||(down&&(!RoomOnline||roomBusy||RoomSound.Dry(MonitorCurve))))return;
            held=down;DrawRoom();
            ScheduleRoom();
        }
        void EdgeLabels(string left,string right,string low,string high,double value)
        {
            var a=T(left);var b=T(right);
            a.Text=value<0?low+" "+(-value).ToString("0"):low;
            b.Text=value>0?value.ToString("0")+" "+high:high;
            a.Foreground=value<0?lavender:dim;b.Foreground=value>0?lavender:dim;
        }
        void DrawRoom()
        {
            if(page!="Room")return;
            paintingRoom=true;
            bool pending=modified&&!roomLive&&!roomDue&&!roomSending;
            bool off=!config.enabled&&!modified;
            bool inactive=off&&!RoomSound.Dry(draft);
            bool dry=RoomSound.Dry(MonitorCurve);
            bool atStart=canMix&&RoomSound.Equivalent(draft,RoomSound.Stock(sound.Origin));
            for(int i=0;i<6;i++){
                bool on=sound.Style==i;
                flavors[i].Background=on&&!inactive?shades[i]:roomPanel;
                flavors[i].BorderBrush=on?(inactive?chosen:highlights[i]):roomLine;
                flavors[i].ToolTip=on&&inactive?"点此试听已保存的调整":RoomSound.Details[i];
                fixes[i].Background=sound.Issue==i?chosen:panel;
                fixes[i].Foreground=sound.Issue==i?light:dim;
                fixes[i].IsEnabled=!atStart&&!roomBusy;
            }
            RoomPower.IsChecked=config.enabled;
            RoomPower.Visibility=modified?Visibility.Collapsed:Visibility.Visible;
            RoomPower.IsEnabled=!roomBusy&&!held&&!saving&&!clipOn&&(config.enabled||!RoomSound.Dry(config.curve)||config.mode!="base");
            RoomPower.ToolTip=clipOn?"停止片段后可切换调音":config.enabled?"关闭调音，保留这组设置":
                RoomPower.IsEnabled?"启用已保存的声音":"先选择一种声音并应用";
            ToolTipService.SetShowOnDisabled(RoomPower,true);
            T("RoomStatus").Margin=new Thickness(modified?15:0,0,0,0);
            T("RoomHeading").Text=(inactive?"已存  ·  ":"微调  ·  ")+sound.Title;
            Dial("RoomDepth").Value=sound.Depth;Dial("RoomLight").Value=sound.Light;Dial("RoomBody").Value=sound.Body;
            Dial("RoomDepth").IsEnabled=canMix&&!roomBusy;
            Dial("RoomDepth").ToolTip=canMix?"起点到目标声音的比例，双击恢复 100%":"选择风格或微调后可调浓度";
            ToolTipService.SetShowOnDisabled(Dial("RoomDepth"),true);
            Dial("RoomLight").IsEnabled=Dial("RoomBody").IsEnabled=!atStart&&!roomBusy;
            EdgeLabels("SoftLabel","BrightLabel","柔和","明亮",sound.Light);
            EdgeLabels("ThinLabel","FullLabel","轻薄","饱满",sound.Body);
            T("RoomPercent").Text=canMix?sound.Depth.ToString("0")+"%":"—";
            B("RoomBase").IsEnabled=sound.CanPickOrigin&&!roomBusy;
            B("RoomBase").ToolTip=sound.CanPickOrigin?"选择混合起点，拖动浓度调整比例":"自定义频率或 Q 的曲线只与原声混合";
            ToolTipService.SetShowOnDisabled(B("RoomBase"),true);
            T("OriginLabel").Text="起点  ·  "+RoomSound.Names[sound.Origin];
            AutomationProperties.SetName(B("RoomBase"),T("OriginLabel").Text);
            B("RoomUndo").IsEnabled=undoRoom.Count>0&&!roomBusy;
            B("RoomReset").IsEnabled=(modified||sound.Adjusted)&&!roomBusy;
            B("RoomReset").Content=modified?"还原":"重置";
            B("RoomReset").ToolTip=modified?"放弃草稿，回到已保存的声音":"试听这个风格的默认设置";
            B("RoomCompare").Content=held?"原声中…":"按住听原声";
            B("RoomCompare").IsEnabled=RoomOnline&&!roomBusy&&(held||!dry&&!pending);
            B("RoomCompare").ToolTip=!RoomOnline?"请先连接耳机":pending?"请先继续试听":dry?"当前已是原声":"按住鼠标或空格键，松手继续试听";
            ToolTipService.SetShowOnDisabled(B("RoomCompare"),true);
            B("RoomCompare").Background=held?chosen:panel;
            B("RoomApply").IsEnabled=modified&&!roomBusy&&!held&&!saving;
            B("RoomApply").Content=!modified?(config.enabled?"已应用":inactive?"已保存":"原声"):
                pending&&RoomOnline?"继续试听":dry?"使用原声":config.mode!="base"?"应用到通用":"应用声音";
            B("RoomApply").Background=modified?lavender:panel;
            B("RoomApply").Foreground=modified?ink:light;
            B("RoomAdvanced").IsEnabled=!roomBusy;
            Get<UniformGrid>("RoomStyles").IsEnabled=!roomBusy;
            T("RoomTip").Text=atStart?"当前听到起点声音，调高浓度后可微调":
                pending&&RoomOnline?"草稿已保留，点「继续试听」再决定是否应用":
                inactive?"目前使用原声，打开上方开关可恢复调音":
                sound.Issue>=0?RoomSound.Fix[sound.Issue]+"，再点可撤回":modified?
                (config.mode!="base"&&config.enabled?"应用后使用个人曲线，暂停场景叠加":"草稿会保留，应用后用于日常播放"):
                "可以直接播放电脑里的歌，再点上方风格";
#if DEMO
            B("RoomCompare").Content=held?"松开恢复":"按住模拟对比";
            B("RoomCompare").ToolTip="仅演示交互，不播放声音";
            T("RoomTip").Text="选一种风格，再试试上面的微调选项";
#endif
            var state=T("RoomStatus");
            state.Foreground=held||clipOn||modified?mint:dim;
            string name=atStart?RoomSound.Names[sound.Origin]:sound.Title+(canMix?" "+sound.Depth.ToString("0")+"%":"");
            state.Text=held?"正在对比原声":roomBusy?"正在处理…":!RoomOnline?"未连接  ·  "+(modified?"草稿 ":"")+(off?"原声":name):
                modified?((roomLive?"试听":"草稿")+"  ·  "+name):clipOn?"循环试听  ·  "+(off?"原声":name):
                off?"调音已关  ·  当前原声":(config.mode=="auto"?"自动"+labels[SceneIndex(report.scene)]+"  ·  ":config.mode=="base"?"已应用  ·  ":"固定"+labels[SceneIndex(config.mode)]+"  ·  ")+name;
            DrawClip();
            paintingRoom=false;
        }
        void ScheduleRoom()
        {
            if(!RoomOnline||roomBusy||!visible||page!="Room")return;
            roomDue=true;
            if(!adjust.IsEnabled){adjust.Start();_=SendRoom();}
        }
        async Task SendRoom()
        {
            if(roomSending)return;
            if(!roomDue||roomBusy||!visible||(page!="Room"&&!(page=="Flow"&&held))||!RoomOnline){adjust.Stop();return;}
            int session=roomSession;
            roomDue=false;roomSending=true;
            try{
                if(!held&&!modified&&!clipOn){
                    await Call("release");if(session==roomSession)roomLive=false;return;
                }
                await Call(clipOn?"listen_clip":"listen",held?drySignal:MonitorCurve);
                if(session==roomSession)roomLive=true;
            }
            catch(Exception e){if(session==roomSession){EndRoom();RefreshMonitor();notify(e.Message);}}
            finally{roomSending=false;if(session==roomSession&&!roomDue)RefreshMonitor();}
        }
        void RefreshMonitor()
        {
            if(page=="Flow")DrawFlow();else DrawRoom();
        }
        async Task RoomPulse()
        {
            if(roomBusy||roomSending||roomDue||polling)return;
            int session=roomSession;polling=true;
            try{
                var s=await Call("pulse");
                if(session!=roomSession||roomBusy||!roomLive)return;
                if(!s.preview||clipOn!=s.clip){
                    EndRoom();RefreshMonitor();notify(page=="Flow"?"对比已结束。":"试听已结束，点任一风格重新试听。");
                }else if(clipOn)AlignWave(s.cursor);
            }
            catch{if(session==roomSession){EndRoom();RefreshMonitor();}}
            finally{polling=false;}
        }
        void EndRoom()
        {
            roomSession++;adjust.Stop();roomDue=false;
            cancelClip?.Cancel();
            if(roomLive||roomSending||clipOn)Release();
            roomLive=held=clipOn=false;StopWave();
        }
        async void ApplyRoom()
        {
            if(!modified||roomBusy||saving||held)return;
            if(RoomOnline&&!roomLive&&!roomDue&&!roomSending){ScheduleRoom();return;}
            var updated=json.Deserialize<ToneConfig>(json.Serialize(config));
            updated.enabled=!RoomSound.Dry(draft);
            if(updated.enabled)updated.curve=draft.Copy();
            updated.mode="base";updated.follow=false;
            await SaveRoom(updated,sound.Copy());
        }
        async void SetPower()
        {
            var updated=json.Deserialize<ToneConfig>(json.Serialize(config));
            updated.enabled=!config.enabled;
            await SaveRoom(updated,memory.Recall(config.curve));
        }
        async Task SaveRoom(ToneConfig updated,RoomSound choice)
        {
            applyingRoom=true;
            roomBusy=true;roomDue=false;adjust.Stop();roomSession++;version++;
            int pass=life;
            Get<Grid>("Room").IsEnabled=false;
            try{
                if(simulated){report.config=updated;report.actual=updated.curve.Copy();}
                report=await Call("save",updated);
                roomLive=clipOn=false;StopWave();
                if(config.enabled!=updated.enabled||config.mode!=updated.mode||!RoomMemory.Equal(config.curve,updated.curve))
                    throw new InvalidOperationException("保存结果与选择不一致，已重新读取核心。");
                var remembered=memory.Applied(config,choice);
                modified=false;undoRoom.Clear();
                baseline=memory.Active(config);sound=baseline.Copy();draft=sound.Render();canMix=sound.CanMix;
                if(!remembered&&pass==life&&visible&&page=="Room")notify("声音已保存，但无法记录滑块位置。");
            }
            catch(Exception ex){EndRoom();if(visible)notify(ex.Message);}
            finally{
                roomBusy=applyingRoom=false;Get<Grid>("Room").IsEnabled=true;
                if(visible&&page=="Room"){if(pass!=life)OpenRoom();else DrawRoom();}
            }
        }
    }
}
