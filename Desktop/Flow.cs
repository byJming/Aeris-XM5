using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Aeris
{
    internal sealed partial class Studio
    {
        // These are absolute, moderate base curves. The encoder never sees a
        // style name. Re-selecting a preference cannot accumulate its gain.
        static readonly string[] tastes={"自然","柔和","人声","饱满"};
        static readonly string[] descriptions={"均衡耐听","柔化尖锐高音","歌声更靠近","鼓点更有力"};
        static readonly ToneCurve[] foundations={
            new ToneCurve{db=new[]{-.35,-1.4,-.7,0,.55,.2,-.25,.15}},
            new ToneCurve{db=new[]{-.15,-.85,-.3,.1,.25,-.5,-1.45,-.95}},
            RoomSound.Stock(3),
            new ToneCurve{db=new[]{1.55,.2,-.45,-.1,.4,0,-.25,.3}}
        };
        readonly Button[] tasteButtons=new Button[tastes.Length];
        readonly TextBlock[] tasteMarks=new TextBlock[tastes.Length];
        readonly Brush[] tasteFills=new Brush[tastes.Length], tasteColors=new Brush[tastes.Length];
        readonly ImageSource record=Artwork.Record(),fullRecord=Artwork.Record(true);
        bool fromRoom,flowTools;
        bool Following=>config.follow&&config.mode=="auto";
        int Taste=>Array.FindIndex(foundations,c=>RoomMemory.Equal(c,config.curve));
        bool HasMusicDepth=>!config.depth.TryGetValue("music",out int d)||d>0;
        void SetupFlow()
        {
            WireCompare(B("FlowCompare"));
            Click("FlowMore",()=>{
                CancelHold();flowTools=!flowTools;DrawFlow();
                if(flowTools)B("FlowOther").Focus();
            });
            Click("FlowRoom",()=>{CancelHold();OpenRoom();});
            Click("FlowAdvanced",()=>{CancelHold();OpenStudio(false);});
            Click("FlowAction",()=>ChangeFlow(false));
            Click("FlowOther",()=>ChangeFlow(true));
            string[] colors={"#C3B8FF","#FEBF9F","#8FE1CE","#97C6FF"};
            string[] icons={
                "M2,15 L2,19 M8,10 L8,24 M14,4 L14,30 M20,9 L20,25 M26,13 L26,21 M32,16 L32,18",
                "M19,3 A14,14 0 1 0 31,22 A12,12 0 0 1 19,3 Z M26,4 L26,10 M23,7 L29,7",
                "M11,9 A6,6 0 0 1 23,9 L23,16 A6,6 0 0 1 11,16 Z M6,15 A11,11 0 0 0 28,15 M17,26 L17,31 M12,31 L22,31",
                "M4,17 A13,13 0 1 0 30,17 A13,13 0 1 0 4,17 Z M11,17 A6,6 0 1 0 23,17 A6,6 0 1 0 11,17 Z"
            };
            for(int i=0;i<tastes.Length;i++){
                int k=i;
                var color=(SolidColorBrush)Artwork.Brush(colors[i]);
                tasteColors[i]=color;
                var bg=new LinearGradientBrush(color.Color,color.Color,45);
                bg.GradientStops[0].Color=Color.FromArgb(56,color.Color.R,color.Color.G,color.Color.B);
                bg.GradientStops[1].Color=Color.FromArgb(21,color.Color.R,color.Color.G,color.Color.B);
                bg.Freeze();tasteFills[i]=bg;
                var face=new Grid{Width=155,Height=91};
                face.Children.Add(new Path{Data=Geometry.Parse(icons[i]),Stroke=color,StrokeThickness=2.2,
                    StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,
                    VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left});
                face.Children.Add(tasteMarks[i]=new TextBlock{FontSize=13,Foreground=color,Margin=new Thickness(0,1,0,0),
                    VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Right});
                face.Children.Add(new TextBlock{Text=tastes[i],FontSize=17,FontWeight=FontWeights.SemiBold,
                    Margin=new Thickness(0,38,0,0),VerticalAlignment=VerticalAlignment.Top});
                face.Children.Add(new TextBlock{Text=descriptions[i],FontSize=13,Foreground=dim,VerticalAlignment=VerticalAlignment.Bottom});
                var b=new Button{Content=face,TabIndex=2+i,Padding=new Thickness(0),Margin=new Thickness(6,0,6,0)};
                AutomationProperties.SetAutomationId(b,"Taste"+i);
                b.Click+=(_,__)=>ChangeFlow(false,k);
                Get<UniformGrid>("FlowChoices").Children.Add(tasteButtons[i]=b);
            }
        }
        void OpenStudio(bool viaRoom)
        {
            fromRoom=viaRoom;
            B("RoomReturn").Content=viaRoom?"‹  听音室":"‹  我的声音";
            Page("Main");Render();_=Poll(true);
        }
        void ReturnFromStudio()
        {
            if(fromRoom)OpenRoom();else OpenFlow();
        }
        void OpenFlow()
        {
            if(dirty){save.Stop();edit.Stop();Flush();}
            flowTools=false;Page("Flow");DrawFlow();
        }

        bool FlowReady=>report.profile!=null && report.detection!=null && !report.broken;
        bool FixedTaste=>Taste>=0 && config.mode=="base";
        bool RestoreManual=>!config.enabled&&!Following&&!FixedTaste&&
            (!RoomSound.Dry(config.curve)||config.mode!="base");

        bool OfferAuto=>config.enabled?!Following:FixedTaste;

        // Use the same expiring dry preview as the listening room. A pending
        // room draft must never be sent when this button is released.
        void HoldFlow(bool down)
        {
            if(held==down)return;
            if(down){
                if(!visible||!ready||!FlowReady||!connected()||!config.enabled||
                    saving||roomBusy||roomSending||releasing||RoomSound.Dry(report.actual))return;
                version++;held=true;roomDue=true;_=SendRoom();
            }else{
                version++;EndRoom();
            }
            DrawFlow();
        }

        void ChangeFlow(bool secondary,int choice=-1)
        {
            if(!ready||page!="Flow"||roomBusy||!FlowReady||held||(secondary&&!flowTools))return;
            if(choice>=0){
                if(!config.enabled||flowTools||Taste==choice)return;
                config.curve=foundations[choice].Copy();
            }else if(!secondary&&config.enabled){
                config.enabled=false;
            }else{
                // Keep the user's PEQ when turning on automatic processing.
                // Only a fresh, flat configuration needs a starting curve.
                if(!(secondary&&RestoreManual)){
                    bool auto=secondary?OfferAuto:!FixedTaste;
                    if(!config.enabled&&RoomSound.Dry(config.curve)&&!Following)
                        config.curve=foundations[0].Copy();
                    config.follow=auto;config.mode=auto?"auto":"base";
                }
                config.enabled=true;
            }
            flowTools=false;
            Commit();
            if(saving)DrawFlow();
            if(secondary)B("FlowAction").Focus();
        }

        void DrawFlow()
        {
            bool supported=FlowReady,on=config.enabled,auto=Following;
            int index=Taste;
            string name=index<0?"个人曲线":tastes[index];
            bool flat=RoomSound.Dry(config.curve);
            string state=(auto?"自动调音":config.mode=="base"?"固定听感":config.mode=="auto"?"自动场景":"手动场景")+"   ·   "+name;
            string title,hint;
            string action=on?"关闭调音":FixedTaste?"开启固定听感":"开启自动调音";
            bool changed=!RoomSound.Equivalent(config.curve,report.actual);
            if(!supported){
                state="需要更新核心";title="调音暂不可用";
                hint="从托盘退出 Aeris，更新整套程序后再打开。";action="需要更新";
            }else if(!on){
                state="调音已关闭";title=FixedTaste?"继续听「"+name+"」":"放首歌，剩下的交给 Aeris";
                hint=FixedTaste?"保留上次的听感，换歌时也不改变。":
                    "以「"+(flat&&!auto?"自然":name)+"」为基础，按音乐的低音和亮度自动微调。";
            }else if(held){
                state="原声对比";title=roomLive?"正在听原声":"切换到原声…";hint="松开即可恢复，已保存的听感不会改变。";
            }else if(!connected()){
                title="偏好已保存";hint="耳机连接后就会生效。";
            }else if(!auto){
                title=config.mode=="base"?"固定使用「"+name+"」":labels[SceneIndex(report.scene)]+"场景";
                hint="想让声音随音乐变化，可在「更多设置」中开启自动调音。";
            }else if(saving){
                title="正在应用「"+name+"」";hint="偏好会自动保存。";
            }else if(!HasMusicDepth&&(!report.signal||SceneIndex(report.scene)<=1)){
                title="已暂停音乐微调";hint="专业均衡中的音乐强度为 0%，只使用当前听感。";
            }else if(!report.signal||report.detection=="idle"){
                title="准备好听歌了";hint="用喜欢的播放器放歌，Aeris 会自动识别。";
            }else if(report.detection=="mixed"){
                title="多路声音，暂不切换";hint="多个应用正在播放，等声音来源稳定后再判断。";
            }else if(report.detection=="held"){
                title="暂时沿用上一场景";hint="声音刚有变化，等它稳定后再切换。";
            }else if(report.detection=="pending"){
                title="正在听这一段";hint="已用上「"+name+"」，等声音稳定后再调整。";
            }else if(report.detection=="confirmed"&&report.scene=="base"){
                title="按应用偏好播放";hint="此应用已设为通用，只使用「"+name+"」。";
            }else if(report.detection!="confirmed"||SceneIndex(report.scene)==0){
                title="暂未识别场景";hint="当前声音特征不够明确，继续使用「"+name+"」。";
            }else if(report.scene!="music"){
                title=labels[SceneIndex(report.scene)]+"场景";
                hint=changed?"已应用场景设置，回到音乐时会自动切换。":"保持当前听感，没有额外调整。";
            }else{
                state+="   ·   已识别音乐";
                switch(changed?report.profile:""){
                    case "bass":title="低音已收紧";hint="这段低音偏重，已轻轻压低中低频。";break;
                    case "bright":title="高音已柔化";hint="这段声音偏亮，已轻轻压低高频。";break;
                    case "thin":title="低音已加强";hint="这段低音偏少，已为鼓点和贝斯增加厚度。";break;
                    default:title="保持当前听感";hint="继续使用「"+name+"」，这一段没有额外调整。";break;
                }
            }
#if DEMO
            if(!on){title="试试自动调音";hint="点击开启，预览不同音乐场景下的调音界面。";}
            else if(held){title="原声对比演示";hint="此版本不播放声音，松开可返回调音界面。";}
            else if(auto&&HasMusicDepth)hint+="  演示每 6 秒切换。";
#endif
            T("FlowState").Text=state;
            var accent=on&&supported&&connected()?mint:lavender;
            T("FlowState").Foreground=accent;Get<Ellipse>("FlowDot").Fill=accent;
            T("FlowTitle").Text=title;T("FlowHint").Text=hint;
            var primary=B("FlowAction");
            primary.Content=action;primary.Background=on?panel:lavender;
            primary.Foreground=on?light:ink;primary.IsEnabled=supported&&!held;
            var compare=B("FlowCompare");
            compare.Visibility=supported&&on&&connected()&&!RoomSound.Dry(report.actual)?Visibility.Visible:Visibility.Collapsed;
            compare.Content=held?"松开恢复":"按住听原声";
#if DEMO
            compare.Content=held?"松开恢复":"按住模拟对比";
            compare.ToolTip="演示操作，不播放音频";
#endif
            compare.Background=held?chosen:lavender;
            compare.Foreground=held?light:ink;
            compare.IsEnabled=!saving;
            bool simple=(!on||!supported)&&!flowTools;
            Grid.SetRowSpan(Get<Border>("FlowHero"),simple?3:1);
            var album=Get<Image>("Album");
            album.Source=simple?fullRecord:record;
            album.Width=simple?478:419;album.Height=simple?411:222;
            B("FlowMore").Content=flowTools?"收起设置  ×":"更多设置  ···";
            B("FlowMore").IsEnabled=supported&&!saving;
            Get<UniformGrid>("FlowTools").Visibility=flowTools?Visibility.Visible:Visibility.Collapsed;
            Get<UniformGrid>("FlowChoices").Visibility=!simple&&!flowTools?Visibility.Visible:Visibility.Collapsed;
            T("FlowLabel").Text=simple?"":flowTools?"更多设置":"听感偏好";
            T("FlowTip").Text=simple||held?"":flowTools?"按 Esc 返回":saving?"正在保存…":"可选，点一下就会记住";
#if DEMO
            if(!simple&&!flowTools&&!held)T("FlowTip").Text="只在本次演示中保留";
#endif
            string other=RestoreManual?"恢复上次调音":OfferAuto?"开启自动调音":"固定当前听感";
            T("FlowOtherName").Text=other;
            T("FlowOtherHint").Text=RestoreManual?"沿用上次的模式和曲线":OfferAuto?"按播放内容自动微调":"所有歌曲使用同一种听感";
            AutomationProperties.SetName(B("FlowOther"),other);
            B("FlowRoom").IsEnabled=B("FlowAdvanced").IsEnabled=!saving;
            for(int i=0;i<tasteButtons.Length;i++){
                bool selected=supported&&index==i;
                var b=tasteButtons[i];
                b.IsEnabled=supported&&on&&!held;
                b.Background=selected?tasteFills[i]:roomPanel;
                b.BorderBrush=selected?tasteColors[i]:roomLine;
                string mark=selected?(on&&connected()&&!held?"✓  使用中":"已保存"):"";
                tasteMarks[i].Text=mark;
                AutomationProperties.SetName(b,tastes[i]+"，"+descriptions[i]+" "+mark);
            }
        }
    }
}
