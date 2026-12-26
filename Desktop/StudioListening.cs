using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Aeris
{
    internal sealed partial class Studio
    {
        Listening round;
        ToneCurve pairA,pairB,basis;
        int trial,heard,hearing=-1,pairId;
        bool switching,scheduled;
        int scheduleId;
        bool Review=>page=="Finish" && round!=null && !round.IsBlind;
        bool Audition=>Review || page=="Compare" || page=="ListenPage";
        Button acceptResult;
        string testName;
        void SetupListening()
        {
            Click("ListenA",()=>Listen(0));Click("ListenB",()=>Listen(1));
            Click("VoteA",()=>Vote(0));Click("VoteB",()=>Vote(1));Click("Tie",()=>Vote(-1));
            Click("Previous",()=>{if(round!=null && round.Index>0 && !switching){round.Back();NextPair();}});
            Click("EndCompare",()=>Back());
            Click("TestMode",()=>{if(round!=null && round.Index==0 && !round.IsBlind)Start(round.Guided?3:0);});
            var autoPair=Get<CheckBox>("AutoPair");
            autoPair.Unchecked+=(_,__)=>{CancelAuto();if(page=="ListenPage")ShowPair();};
            autoPair.Checked+=(_,__)=>{if(page=="ListenPage" && !switching)AutoPair();};
            foreach(string n in new[]{"WavesA","WavesB"})
            {
                var canvas=Get<Canvas>(n);
                for(int k=0;k<47;k++)
                {
                    double t=k/46d;
                    double amp=5+50*Math.Pow(Math.Sin(Math.PI*t),2)*(.28+.72*Math.Abs(Math.Cos(11*t+.4)));
                    var bar=new Rectangle{Width=3,Height=amp,RadiusX=2,RadiusY=2,Opacity=.55+.44*Math.Sin(t*Math.PI),Fill=lavender};
                    Canvas.SetTop(bar,51-amp/2);Canvas.SetLeft(bar,28+4.84*k);canvas.Children.Add(bar);
                }
            }
        }
        bool CanListen()
        {
            if(!connected()&&!simulated){notify("请先连接耳机，并在电脑上播放一段熟悉的声音。");return false;}
            if(dirty||saving){notify("正在保存，请稍后再试。");return false;}
            return true;
        }
        internal void Compare()
        {
            if(!CanListen())return;
            pairA=new ToneCurve();pairB=report.actual.Copy();
            if(pairB.db.All(x=>Math.Abs(x)<.05)){notify("曲线仍是平直的，先试试调音或预设。");return;}
            round=null;heard=0;hearing=-1;switching=false;pairId++;
            B("EndCompare").Content="结束对比";
            Page("Compare","原声对比","仅比较电脑端处理  ·  参考响度配平");
            ShowPair();
        }
        // 0 guided, 1 original vs personal, 2 personal vs scene, 3 detailed.
        internal async void Start(int type)
        {
            if(!CanListen())return;
            if(type==2 && !simulated)
            {
                int id=++pairId,rev=version;
                ToneState latest;
                try{latest=await Call("get");}
                catch(Exception ex){if(id==pairId)notify(ex.Message);return;}
                if(id!=pairId || rev!=version || !visible || page!="ListPage" || !CanListen())return;
                report=latest;
                if(config.mode=="auto" && !config.enabled){notify("请先打开调音，等待识别场景。");return;}
            }
            trial=type;
            var personal=config.curve;
            var first=type==1?new double[8]:personal.db;
            var second=type==1?personal.db:report.actual.db;
            bool training=type==0 || type==3;
            if(!training && !first.Where((v,i)=>Math.Abs(v-second[i])>=.05).Any()){
                notify(type==1?"当前个人曲线与原声相同，请先调音。":"当前场景没有额外修饰，请先选择一个有效场景。");return;
            }
            basis=training?new ToneCurve():personal.Copy();
            round=training?new Listening(type==0):new Listening(first,second);
            testName=type==1?"个人曲线":labels[SceneIndex(report.scene)]+"场景";
            NextPair();
        }
        void NextPair()
        {
            CancelAuto();
            bool play=!simulated && !round.IsBlind && Get<CheckBox>("AutoPair").IsChecked==true;
            if(hearing>=0&&!play)Release();
            pairId++;hearing=-1;heard=0;switching=false;
            pairA=basis.With(round.A);pairB=basis.With(round.B);
            Page("ListenPage",round.IsBlind?"盲听验证":round.Guided?"找到你的声音":"精细调音",
                "第 "+(round.Index+1)+" / "+round.Count+" 轮   ·   "+(round.Guided?"每次只改一处":"参考响度配平"));
            ShowPair();
            if(play)AutoPair();
        }
        void CancelAuto(){scheduled=false;scheduleId++;}
        async void AutoPair()
        {
            if(simulated || page!="ListenPage" || round==null || round.IsBlind || !connected())return;
            int token=++scheduleId,id=pairId;
            scheduled=true;
            Listen(0,true);
            await Task.Delay(3500);
            if(id!=pairId || token!=scheduleId || !visible || page!="ListenPage")return;
            scheduled=false;
            if(connected() && hearing==0 && !switching)Listen(1,true);
            else ShowPair();
        }
        void ShowPair()
        {
            if(Review){ShowReview();return;}
            bool compare=page=="Compare";
            T("Question").Text=compare?"同一段声音，听听区别":round.IsBlind?"这一段，你更愿意一直听哪一个？":round.Question;
            bool training=!compare&&!round.IsBlind;
            bool guided=training&&round.Guided;
            B("VoteA").Content=guided?"保留 A":"更喜欢 A";
            B("VoteB").Content=guided?"选择 B":"更喜欢 B";
            B("Tie").Content=guided?"跳过这项":"没偏好";
            B("TestMode").Visibility=training&&round.Index==0?Visibility.Visible:Visibility.Collapsed;
            if(training)B("TestMode").Content=round.Guided?"切换到 8 轮精调":"切换到 4 轮引导";
            Get<StackPanel>("AutoChoice").Visibility=training?Visibility.Visible:Visibility.Collapsed;
            var steps=Get<UniformGrid>("Steps");
            steps.Children.Clear();
            steps.Visibility=compare?Visibility.Hidden:Visibility.Visible;
            if(!compare){
                steps.Columns=round.Count;
                for(int i=0;i<round.Count;i++)
                    steps.Children.Add(new Border{CornerRadius=new CornerRadius(3),Background=i==round.Index?light:i<round.Index?lavender:chosen,Margin=new Thickness(3,0,3,0)});
            }
            for(int i=0;i<2;i++)
            {
                string key=i==0?"A":"B";
                var button=B("Listen"+key);bool playing=i==hearing;
                button.Background=playing?Artwork.Brush("#453E66"):Artwork.Brush("#292936");
                button.BorderBrush=playing?lavender:Artwork.Brush("#25FFFFFF");
                string label=compare?(i==0?"原声":"当前曲线"):key;
                if(guided)label+=i==0?(round.Index==0?" · 原声":" · 已保留"):(round.Index==0?" · 清新 · 轻调":" · 新调整");
                T(key+"Label").Text=(playing?"正在试听   ":"试听   ")+label+(!playing&&(heard&(1<<i))!=0?"   ✓":"");
                Get<Canvas>("Waves"+key).Opacity=playing?1:.54;
            }
            Get<UniformGrid>("Choices").Visibility=compare?Visibility.Collapsed:Visibility.Visible;
            Get<UniformGrid>("Choices").IsEnabled=heard==3&&!switching;
            B("Previous").Visibility=!compare&&round.Index>0?Visibility.Visible:Visibility.Collapsed;
            B("EndCompare").Visibility=compare?Visibility.Visible:Visibility.Collapsed;
            T("Note").Text=switching?"正在切换…":scheduled?"稍后自动切到 B，也可按 A / B 键手动切换。":heard==3?(compare?"可反复切换，结束后恢复原设置。":guided?"跳过会保留 A。按 A / B 键可随时重听。":"可以按 A / B 键反复听，也可以选「没偏好」。"):
                "请循环播放同一段声音，点击卡片或按 A / B 键切换。";
        }
        internal bool AuditionKey(System.Windows.Input.Key key,bool repeat)
        {
            if(!visible || !Audition || (Review && Get<UniformGrid>("Strength").Visibility!=Visibility.Visible))return false;
            if(key!=System.Windows.Input.Key.A && key!=System.Windows.Input.Key.B)return false;
            if(!repeat)Listen(key==System.Windows.Input.Key.A?0:1);
            return true;
        }
        async void Listen(int side,bool automatic=false)
        {
            if(!automatic && scheduled && !switching){CancelAuto();ShowPair();}
            if(switching||hearing==side || !CanListen())return;
            int id=pairId;
            switching=true;
            try
            {
                await Call("pair",new{a=pairA,b=pairB,side});
                if(id!=pairId)return;
                hearing=side;ShowPair();
                // Allow the transition and typical XM5 transport delay before voting.
                if(!simulated)await Task.Delay(520);
                if(id==pairId)heard|=1<<side;
            }
            catch(Exception ex){if(id==pairId){CancelAuto();Release();hearing=-1;heard=0;notify(ex.Message);}}
            finally{if(id==pairId){switching=false;ShowPair();}}
        }
        void Vote(int side)
        {
            if(round==null || switching || heard!=3 || round.Done)return;
            round.Vote(side);
            if(round.Done)Finish();else NextPair();
        }
        internal void Finish()
        {
            CancelAuto();hearing=-1;heard=0;switching=false;pairId++;
            Page("Finish",round.IsBlind?"盲听结果":"你的声音",round.Count+" 轮已完成");
            var host=Get<Grid>("Summary");host.Children.Clear();
            var actions=Get<StackPanel>("ResultActions");actions.Children.Clear();
            var levels=Get<UniformGrid>("Strength");levels.Children.Clear();levels.Visibility=Visibility.Collapsed;
            host.Height=154;
            void Add(string label,Action click,bool primary=false){
                var b=Option(label,click,primary);b.Margin=new Thickness(6,0,6,0);b.MinWidth=121;actions.Children.Add(b);
            }
            if(round.IsBlind)
            {
                Release();
                var original=trial==1?"原声":"个人曲线";
                T("ResultTitle").Text=round.Wins==round.Losses?"两种声音各有取舍":(round.Wins>round.Losses?testName:original)+"更常被选中";
                T("ResultHint").Text="这 6 次选择只描述本次偏好。结果不参与调音，也不会自动更改当前设置。";
                var totals=new UniformGrid{Columns=3};
                string[] names={testName,original,"没偏好"};
                int[] counts={round.Wins,round.Losses,round.Ties};
                for(int i=0;i<3;i++){
                    var cell=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                    cell.Children.Add(new TextBlock{Text=counts[i].ToString(),FontSize=43,Foreground=i==0?lavender:light,HorizontalAlignment=HorizontalAlignment.Center});
                    cell.Children.Add(new TextBlock{Text=names[i],FontSize=14,Foreground=dim,HorizontalAlignment=HorizontalAlignment.Center});
                    totals.Children.Add(cell);
                }
                host.Children.Add(totals);
                Add("返回调音",()=>Back(),true);
            }
            else
            {
                var result=basis.With(round.Result);
                bool flat=result.db.All(x=>Math.Abs(x)<.05);
                pairA=new ToneCurve();pairB=result.Copy();
                var chart=new TonePlot();host.Children.Add(chart);chart.Update(result,null,-1);
                T("ResultTitle").Text=flat?"保留原声":"这是你最后选中的声音";
                Add("暂不使用",()=>Back());
                Add("返回上一轮",()=>{round.Back();NextPair();});
                if(flat){
                    T("ResultHint").Text="你没有选择额外的调整，当前试听的是原声。";
                    acceptResult=Option("使用原声",()=>{config.enabled=false;Commit();Back();},true);
                }else{
                    levels.Visibility=Visibility.Visible;host.Height=135;
                    levels.Columns=2;levels.Width=278;
                    levels.Children.Add(Chip("A   原声",()=>Listen(0)));
                    levels.Children.Add(Chip("B   我的选择",()=>Listen(1)));
                    acceptResult=Option("保存并使用",()=>{
                        if(config.presets.Count>=32){notify("已保存 32 个预设，请先整理。");return;}
                        string name=NextName();config.presets[name]=result.Copy();config.curve=result.Copy();config.mode="base";
                        config.enabled=true;Commit();Back();
                    },true);
                }
                acceptResult.Margin=new Thickness(6,0,6,0);acceptResult.MinWidth=121;
                actions.Children.Add(acceptResult);
                acceptResult.IsEnabled=false;
                // Preserve exactly what the user picked. The result is live,
                // releasing only on exit or when a permanent choice is saved.
                Listen(flat?0:1);
            }
        }
        void ShowReview()
        {
            var levels=Get<UniformGrid>("Strength");
            bool flat=levels.Visibility!=Visibility.Visible;
            for(int j=0;j<levels.Children.Count;j++)
                ((Button)levels.Children[j]).Background=j==hearing?chosen:panel;
            acceptResult.IsEnabled=!switching && hearing==(flat?0:1);
            T("ResultHint").Text=hearing<0?"试听已暂停，请重新选择。":
                flat?"当前试听的是原声，已有预设仍会保留。":
                hearing==0?"正在听原声。切到「我的选择」可保存曲线。":"正在听你的选择。保存后将使用完全相同的曲线。";
        }
    }
}
