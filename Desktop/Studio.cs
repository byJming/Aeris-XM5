using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Aeris
{
    internal sealed class ToneCurve
    {
        public double[] hz {get;set;}=new double[]{70,180,400,900,2000,3600,6500,10500};
        public double[] db {get;set;}=new double[8];
        public double[] q {get;set;}=Enumerable.Repeat(1.0,8).ToArray();
        public ToneCurve With(double[] values)=>new ToneCurve { hz=(double[])hz.Clone(),db=(double[])values.Clone(),q=(double[])q.Clone() };
        public ToneCurve Copy()=>With(db);
        public bool Same(ToneCurve other)=>other!=null && db.SequenceEqual(other.db) && hz.SequenceEqual(other.hz) && q.SequenceEqual(other.q);
    }

    internal sealed class ToneConfig
    {
        public bool enabled {get;set;}
        public bool follow {get;set;}
        public string mode {get;set;}="base";
        public ToneCurve curve {get;set;}=new ToneCurve();
        public Dictionary<string,ToneCurve> presets {get;set;}=new Dictionary<string,ToneCurve>();
        public Dictionary<string,string> rules {get;set;}=new Dictionary<string,string>();
        public Dictionary<string,int> depth {get;set;}=new Dictionary<string,int>();
    }
    internal sealed class ToneState
    {
        public ToneConfig config {get;set;}=new ToneConfig();
        public ToneCurve actual {get;set;}=new ToneCurve();
        // Absent on older cores. An empty profile is a valid neutral decision.
        public string profile {get;set;}
        public string detection {get;set;}
        public string scene {get;set;}="base";
        public string reason {get;set;}="";
        public string app {get;set;}="";
        public double pre {get;set;}
        public bool signal {get;set;}
        public bool preview {get;set;}
        public bool clip {get;set;}
        public int cursor {get;set;}
        public bool broken {get;set;}
    }

    internal sealed partial class Studio
    {
        internal readonly Grid View;
        internal CheckBox Master=>Get<CheckBox>("Power");
        readonly Bridge bridge;
        readonly bool simulated;
        readonly Action<string> notify;
        readonly Func<bool> connected;
        readonly JavaScriptSerializer json=new JavaScriptSerializer();
        readonly DispatcherTimer status=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(1200)};
        readonly DispatcherTimer edit=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(65)};
        readonly DispatcherTimer save=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(520)};
        readonly TonePlot plot=new TonePlot();
        readonly Button[] bands=new Button[8], modes=new Button[5];
        readonly Brush lavender=Artwork.Brush("#C0B8FF"), dim=Artwork.Brush("#BEBFCE"), light=Artwork.Brush("#F4F2FF"),
            ink=Artwork.Brush("#171528"), panel=Artwork.Brush("#2A2B34"), chosen=Artwork.Brush("#514970"), mint=Artwork.Brush("#86E6CE");
        static readonly string[] ids={"base","music","live","movie","game"};
        static readonly string[] labels={"通用","音乐","直播","电影","游戏"};
        static readonly string[] hints={"只使用个人曲线，保持原有动态。","轻添低频厚度与高频空气感。","适度收紧低频，突出说话的声音。","保留低频氛围，让对白更清楚。","减轻低频遮蔽，保留细节和方向感。"};
        static int SceneIndex(string s)=>Math.Max(0,Array.IndexOf(ids,s));
        internal T Get<T>(string name) where T:FrameworkElement=>(T)View.FindName(name);
        Button B(string id)=>Get<Button>(id);
        TextBlock T(string id)=>Get<TextBlock>(id);
        void Click(string id,Action action)=>B(id).Click+=(_,__)=>action();
        ToneState report=new ToneState();
        ToneConfig config=>report.config;
        bool visible,ready,refreshing,polling,saving,dirty,editing,editDue;
        int selected=3,version,life;
        TextBox numberFocus;
        int numberBand;
        string numberStart;
        string page="Main";
        internal Studio(Grid view,Bridge bridge,bool preview,Action<string> notify,Func<bool> connected)
        {
            View=view;this.bridge=bridge;simulated=preview;this.notify=notify;this.connected=connected;
            Get<Grid>("PlotRoot").Children.Add(plot);
            plot.Selected+=i=>{selected=i;PaintCurve();};
            plot.Edited+=(i,v)=>{selected=i;config.curve.db[i]=v;Edit();};
            for(int i=0;i<8;i++)
            {
                int index=i;
                bands[i]=Chip("",()=>{selected=index;PaintCurve();});
                Get<UniformGrid>("Bands").Children.Add(bands[i]);
            }
            for(int i=0;i<5;i++)
            {
                int index=i;
                modes[i]=Chip(labels[i],()=>{config.mode=ids[index];config.follow=false;config.enabled=true;Commit();});
                modes[i].ToolTip=hints[i]+" 点击固定此场景";
                Get<UniformGrid>("Modes").Children.Add(modes[i]);
            }
            foreach(string key in new[]{"Hz","Db","Q"})
            {
                var box=Get<TextBox>(key);
                box.ToolTip=key=="Hz"?"20–20000 Hz，保持频段顺序":key=="Db"?"−8 至 +8 dB，可用方向键微调":"0.35–4，值越高，作用范围越窄";
                box.GotKeyboardFocus+=(_,__)=>{
                    numberFocus=box;numberBand=selected;numberStart=box.Text;
                    box.SelectAll();
                };
                box.LostKeyboardFocus+=(_,__)=>{
                    if(numberFocus!=box)return;
                    EditNumber(key,0);
                    numberFocus=null;
                };
                box.PreviewKeyDown+=(_,e)=>{
                    if(e.Key==Key.Enter || e.Key==Key.Up || e.Key==Key.Down)
                    {
                        e.Handled=true;
                        EditNumber(key,e.Key==Key.Up?1:e.Key==Key.Down?-1:0);
                        box.SelectAll();
                    }
                };
            }
            Click("ResetBand",()=>{var c=config.curve;var hz=ClampHz(new ToneCurve().hz[selected]);
                if(c.db[selected]==0&&c.q[selected]==1&&c.hz[selected]==hz)return;
                c.db[selected]=0;c.q[selected]=1;c.hz[selected]=hz;Edit();});
            void MainChanged(object sender,RoutedEventArgs args)
            {
                if(!refreshing&&ready){config.enabled=Master.IsChecked==true;Commit();}
            }
            Master.Checked+=MainChanged;Master.Unchecked+=MainChanged;
            var adapt=Get<CheckBox>("Adapt");
            void AdaptChanged(object sender,RoutedEventArgs args)
            {
                if(!refreshing&&ready){config.mode=adapt.IsChecked==true?"auto":"base";config.follow=config.mode=="auto"&&report.detection!=null;if(config.mode=="auto")config.enabled=true;Commit();}
            }
            adapt.Checked+=AdaptChanged;adapt.Unchecked+=AdaptChanged;
            Click("Return",()=>Back());
            Click("Library",Library);
            Click("Learn",Rules);
            Click("Match",Compare);
            Click("Train",()=>Start(0));
            Click("Verify",Verify);
            SetupListening();
            SetupRoom();
            SetupFlow();
#if DEMO
            T("GuideHint").Text="预览四轮听感选择。\n此演示不播放声音。";
            demoTimer.Tick+=(_,__)=>AdvanceDemo();
#endif
            status.Tick+=async(_,__)=>await Poll();
            save.Tick+=(_,__)=>{save.Stop();Flush();};
            edit.Tick+=async(_,__)=>{
                if(editing)return;
                if(!editDue || !dirty || !connected()){edit.Stop();return;}
                editing=true;editDue=false;
                try{await Call("edit",config.curve);}
                catch(Exception ex){edit.Stop();notify(ex.Message);}
                finally{editing=false;}
            };
            DrawHalo(Get<Canvas>("Halo"));
        }
        static void DrawHalo(Canvas c)
        {
            for(int i=0;i<26;i++)
            {
                double t=i/25d;
                var ring=new Ellipse{Width=35+30*t,Height=57-19*t,Stroke=Artwork.Brush(i<14?"#C8BAFF":"#91DFE8"),
                    Opacity=.37,StrokeThickness=1.05,RenderTransformOrigin=new Point(.5,.5),RenderTransform=new RotateTransform(-38+100*t)};
                Canvas.SetLeft(ring,4+t*19);Canvas.SetTop(ring,11+13*t);
                c.Children.Add(ring);
            }
        }
        Button Chip(string label,Action click)
        {
            var b=new Button{Content=label,Background=Brushes.Transparent,Foreground=dim,BorderThickness=new Thickness(0),
                Padding=new Thickness(0),Margin=new Thickness(1,0,1,0),FontSize=12.5};
            b.Click+=(_,__)=>click();return b;
        }
        static string Hz(double value)=>value>=1000?(value/1000).ToString("0.###")+"k":value.ToString("0");
        void PaintNumber(string key,bool force=false)
        {
            var box=Get<TextBox>(key);
            // A save reply or an automatic scene refresh can arrive between
            // typing a sign, a decimal point and the remaining digits.
            if(!force && box==numberFocus && numberBand==selected && page=="Main" && box.Text!=numberStart)return;
            var c=config.curve;
            string value=key=="Hz"?c.hz[selected].ToString("0"):key=="Db"?c.db[selected].ToString("0.###"):
                selected==0 || selected==7?"—":c.q[selected].ToString("0.###");
            if(box==numberFocus){numberBand=selected;numberStart=value;}
            if(box.Text!=value)box.Text=value;
        }
        void PaintCurve()
        {
            var c=config.curve;refreshing=true;
            var overlay=config.enabled && !dirty && !report.actual.Same(c)?report.actual:null;
            plot.Update(c,overlay,selected);
            T("PlotHelp").Text=overlay==null?"上下拖动圆点调节增益，滚轮微调":"紫色为个人曲线，虚线为叠加场景后的曲线";
            for(int i=0;i<8;i++)
            {
                bands[i].Content=Hz(c.hz[i]);
                bands[i].Background=i==selected?chosen:Brushes.Transparent;
                bands[i].Foreground=i==selected?light:dim;
                AutomationProperties.SetName(bands[i],"第 "+(i+1)+" 段 "+Hz(c.hz[i])+" Hz");
            }
            PaintNumber("Hz");PaintNumber("Db");PaintNumber("Q");
            Get<TextBox>("Q").IsEnabled=selected!=0 && selected!=7;
            T("Type").Text=selected==0?"低频搁架":selected==7?"高频搁架":"峰值滤波";
            refreshing=false;
        }
        double ClampHz(double v)
        {
            var h=config.curve.hz;
            return Math.Max(selected==0?20:h[selected-1]+1,Math.Min(selected==7?20000:h[selected+1]-1,Math.Round(v)));
        }
        void EditNumber(string key,int delta)
        {
            if(!ready||refreshing || page!="Main")return;
            var c=config.curve;var box=Get<TextBox>(key);
            if(box!=numberFocus||!box.IsEnabled||numberBand!=selected)return;
            // Focusing a field is never an edit, even when the model carries
            // more precision than the displayed value.
            if(delta==0 && box.Text==numberStart)return;
            var array=key=="Db"?c.db:key=="Hz"?c.hz:c.q;
            double n=array[selected];
            if(box.Text!=numberStart && !double.TryParse(box.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out n)
                && !double.TryParse(box.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out n))
            {PaintNumber(key,true);return;}
            if(double.IsNaN(n)||double.IsInfinity(n)){PaintNumber(key,true);return;}
            var next=key=="Hz"?ClampHz(n+delta*(n>=1000?50:5)):key=="Db"?Math.Round(Math.Max(-8,Math.Min(8,n+delta*.1)),3):
                Math.Round(Math.Max(.35,Math.Min(4,n+delta*.05)),3);
            if(array[selected]==next){PaintNumber(key,true);return;}
            array[selected]=next;PaintNumber(key,true);Edit();
        }
        void Edit()
        {
            config.enabled=true;version++;dirty=true;editDue=true;
            if(!simulated){edit.Start();save.Stop();save.Start();}
            Render();
            if(simulated)Flush();
        }
        void Render(bool repaint=true)
        {
            refreshing=true;
            Master.IsChecked=config.enabled;
            Get<CheckBox>("Adapt").IsChecked=config.mode=="auto";
            int scene=SceneIndex(config.mode=="auto"?report.scene:config.mode);
            for(int i=0;i<modes.Length;i++)
            {
                bool on=i==scene;
                modes[i].Background=on?chosen:panel;
                modes[i].Foreground=on?light:dim;
            }
            T("ModeText").Text=dirty?"正在调整":!config.enabled?"原始声音":config.mode=="auto"?(Following?"随乐 · ":"自动 · ")+labels[scene]:
                scene==0?"个人曲线":"固定 · "+labels[scene];
            T("Headroom").Text=!config.enabled?"关闭时直通":dirty?"实时试听":Math.Abs(report.pre)>=.05?"响度补偿  "+report.pre.ToString("+0.0;-0.0;0")+" dB":
                report.actual.db.Any(v=>Math.Abs(v)>=.05)?"响度补偿  0 dB":"平直直通";
            T("SceneName").Text=labels[scene]+(config.mode=="auto"?"  ·  "+(report.app==""?"自动识别":report.app):"  ·  手动选择");
            int strength=config.depth.TryGetValue(ids[scene],out int value)?value:70;
            if(config.enabled&&scene!=0)T("SceneName").Text+="  ·  "+strength+"%";
            T("SceneHint").Text=!config.enabled?"开启调音后生效。":scene!=0&&strength==0?"强度为 0%，只使用个人曲线。":config.mode=="auto"?
                (!connected()?"等候连接耳机":Following&&report.detection=="pending"?"已在使用个人曲线，正在识别声音。":
                    Following&&report.detection=="mixed"?"多个应用正在播放，暂不切换。":
                    Following&&report.detection=="held"?"声音刚有变化，暂时沿用上一场景。":
                    Following&&scene==1&&report.signal?
                    (report.profile=="bass"?"低音偏重，正在收紧低频。":report.profile=="bright"?"高音偏亮，正在柔化高频。":
                     report.profile=="thin"?"低音较少，正在增加厚度。":"保持当前听感。"):report.reason==""?"等待播放，识别仅在本机进行。":report.reason):hints[scene];
            refreshing=false;
            if(repaint)PaintCurve();
        }
#if DEMO
        // UI examples only. No audio is read or played by this build.
        readonly DispatcherTimer demoTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(6)};
        int demoStep;
        internal void AdvanceDemo()
        {
            if(!visible||page!="Flow"||!ready||held||flowTools||!config.enabled||!Following)return;
            report.scene="music";report.detection="confirmed";report.signal=true;
            report.actual=config.curve.Copy();
            report.profile=HasMusicDepth?new[]{"bass","bright","thin",""}[demoStep++%4]:"";
            if(report.profile!="")report.actual.db[report.profile=="bright"?6:1]+=report.profile=="thin"?1:-1;
            DrawFlow();
        }
#endif
        internal void Enter()
        {
            visible=true;life++;
            if(simulated)
            {
#if DEMO
                if(report.detection==null)report=new ToneState{profile="",detection="idle"};
                demoTimer.Start();
#else
                report=new ToneState{config=new ToneConfig{curve=new ToneCurve{db=new[]{2.2,1.3,-.8,-.3,1.1,.6,-.5,1.4}},enabled=true,mode="auto"},
                    profile="",detection="confirmed",scene="music",app="Player.exe",reason="音乐播放器与内容特征一致",pre=-3.6};
                report.actual=report.config.curve.With(new[]{2.7,1.44,-1,-.3,1.3,.71,-.5,1.75});
#endif
                Ready();return;
            }
            Get<Border>("Loading").Visibility=Visibility.Visible;ready=false;
            status.Start();ConnectionChanged();
        }
        internal void ConnectionChanged()
        {
            if(!visible)return;
            if(page=="Flow" && ready){
                if(!connected())CancelHold();
                DrawFlow();
            }
            if(simulated)return;
            if(page=="Room" && ready){
                if(!connected())EndRoom();
                DrawRoom();
            }
            if(!connected() && Audition){Back();notify("连接已断开，试听已结束。");}
            _=Poll(true);
        }
        void Ready()
        {
            Get<Border>("Loading").Visibility=Visibility.Collapsed;ready=true;
            if(report.broken){Get<Grid>("Main").IsEnabled=false;Get<Border>("Loading").Visibility=Visibility.Visible;T("WaitText").Text="无法读取 Data 中的 tone.json。原文件已保留，当前使用原声。";return;}
            Get<Grid>("Main").IsEnabled=true;
            Render();
            OpenFlow();
        }
        internal void Leave()
        {
            if(visible&&ready&&page=="Room")RememberDraft();
#if DEMO
            demoTimer.Stop();
#endif
            visible=false;life++;status.Stop();save.Stop();edit.Stop();
            if(dirty)Flush();
            if(page=="Room")EndRoom();
            else if(page!="Main")Back();
        }
        internal async Task Drain()
        {
            Leave();
            // Keep the pipe alive for the final drag value and cancel a preview
            // on a normal close. A crashed UI is covered by the core's lease.
            for(int i=0;i<90 && (saving||editing||releasing||roomBusy||roomSending);i++)await Task.Delay(20);
        }
        bool releasing;
        async Task<ToneState> Call(string action,object data=null)
        {
            if(simulated)return report;
            var response=await bridge.Tone(action,data==null?"":json.Serialize(data));
            return json.Deserialize<ToneState>(response);
        }
        async Task Poll(bool force=false)
        {
            if(polling || !visible || saving || dirty || roomBusy || simulated || releasing || roomSending || roomDue)return;
            if(ready && (page=="Room"||page=="Flow") && roomLive){await RoomPulse();return;}
            bool audition=Audition;
            if(audition && hearing<0)return;
            if(ready && !force && !audition && ((page!="Main"&&page!="Room"&&page!="Flow") || !config.enabled || config.mode!="auto"))return;
            int pass=life,rev=version,pair=pairId;polling=true;
            try
            {
                var s=await Call(audition?"pulse":"get");
                if(pass!=life||!visible||rev!=version||pair!=pairId||dirty||saving||roomBusy||roomLive)return;
                if(audition)
                {
                    if(!s.preview && hearing>=0 && !switching){heard=0;hearing=-1;ShowPair();notify("临时试听已到期，请重新选择 A 或 B。");}
                    return;
                }
                bool repaint=!s.actual.Same(report.actual) || !s.config.curve.Same(config.curve);
                report=s;
                if(!ready)Ready();else if(page=="Room")DrawRoom();else if(page=="Flow")DrawFlow();else Render(repaint);
            }
            catch(Exception e){if(!ready)T("WaitText").Text=e.Message;}
            finally{polling=false;}
        }
        void Commit()
        {
            dirty=true;version++;editDue=false;edit.Stop();save.Stop();Flush();
        }
        async void Flush()
        {
            if(saving || !dirty)return;
            saving=true;
            try
            {
                do
                {
                    dirty=false;int rev=version;
                    if(simulated){report.actual=config.curve.Copy();report.scene=config.mode=="auto"?"music":config.mode;}
#if DEMO
                    report.profile="";report.signal=config.enabled;report.detection=config.enabled?"confirmed":"idle";
#endif
                    var s=await Call("save",config);
                    if(rev==version)report=s;
                }while(dirty && !editDue);
            }
            catch(Exception ex){notify(ex.Message);ready=false;dirty=false;}
            finally
            {
                saving=false;
                if(!ready && visible)_=Poll(true);
                else if(visible && !dirty){Render();if(page=="Room")DrawRoom();else if(page=="Flow")DrawFlow();}
                if(dirty&&!save.IsEnabled)Flush();
            }
        }
        async void Release()
        {
            releasing=true;
            try{await Call("release");}catch(Exception ex){if(visible)notify(ex.Message);}
            finally{releasing=false;}
        }
    }
}
