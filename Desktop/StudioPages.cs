using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Aeris
{
    internal sealed partial class Studio
    {
        StackPanel Entries=>Get<StackPanel>("Entries");
        StackPanel Actions=>Get<StackPanel>("ListActions");
        void Page(string target,string title="",string meta="")
        {
            page=target;
            Get<Grid>("Flow").Visibility=target=="Flow"?Visibility.Visible:Visibility.Collapsed;
            Get<Grid>("Main").Visibility=target=="Main"?Visibility.Visible:Visibility.Collapsed;
            Get<Grid>("Room").Visibility=target=="Room"?Visibility.Visible:Visibility.Collapsed;
            Get<Grid>("Sheet").Visibility=target=="Main"||target=="Room"||target=="Flow"?Visibility.Collapsed:Visibility.Visible;
            foreach(string p in new[]{"ListenPage","ListPage","Finish"})
                Get<Grid>(p).Visibility=(p==target || (p=="ListenPage"&&target=="Compare"))?Visibility.Visible:Visibility.Collapsed;
            T("PageTitle").Text=title;T("PageMeta").Text=meta;
        }
        void List(string title,string sub,string meta)
        {
            Page("ListPage",title,meta);T("ListTitle").Text=sub;
            Actions.Children.Clear();Entries.Children.Clear();
            Get<ScrollViewer>("PageScroll").ScrollToTop();
        }
        internal bool Back()
        {
            if(page=="Flow"){
                CancelHold();
                if(flowTools){flowTools=false;if(visible){DrawFlow();B("FlowMore").Focus();}return true;}
                return false;
            }
            if(page=="Room"){if(visible&&!roomBusy){RememberDraft();EndRoom();OpenFlow();}return true;}
            if(page=="Main"){if(visible)ReturnFromStudio();return true;}
            CancelAuto();
            if(Audition)Release();
            pairId++;switching=false;round=null;Page("Main");Render();
            if(visible)_=Poll(true);
            return true;
        }
        TextBlock Description(string s,bool title=false)=>new TextBlock{Text=s,Foreground=title?light:dim,
            FontSize=title?16:13.5,FontWeight=title?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,
            LineHeight=title?25:22,Margin=new Thickness(0,0,0,12)};
        Button Option(string s,Action action,bool accent=false)
        {
            var b=new Button{Content=s,Height=38,Background=accent?lavender:panel,Foreground=accent?ink:light,
                Padding=new Thickness(12,2,12,2),Margin=new Thickness(0,0,0,9),FontSize=13.5};
            b.Click+=(_,__)=>action();return b;
        }
        static string Stamp(ToneCurve c)
        {
            var m=c.db;
            return m.All(v=>Math.Abs(v)<.05)?"平直曲线":string.Join("    ",new[]{0,4,7}.Select(i=>Hz(c.hz[i])+" Hz  "+m[i].ToString("+0.#;-0.#;0")));
        }
        // Long names are plain text, not access-key labels or XAML.
        void Row(string name,string detail,string action,Action run,Action remove=null)
        {
            var grid=new Grid{Height=59,Margin=new Thickness(0,0,4,0)};
            var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,remove==null?96:154,0)};
            text.Children.Add(new TextBlock{Text=name,ToolTip=name,FontSize=14.5,TextTrimming=TextTrimming.CharacterEllipsis});
            text.Children.Add(new TextBlock{Text=detail,Foreground=dim,FontSize=12.5,Margin=new Thickness(0,4,0,0),TextTrimming=TextTrimming.CharacterEllipsis});
            grid.Children.Add(text);
            var end=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
            var choose=Option(action,run);choose.Height=33;choose.Margin=new Thickness(2,0,6,0);
            end.Children.Add(choose);
            if(remove!=null)
            {
                var del=Option("删除",()=>{});del.Height=33;del.Margin=new Thickness(2,0,6,0);
                del.Background=Brushes.Transparent;del.Foreground=dim;
                del.Click+=(_,__)=>{
                    if((string)del.Content=="确认"){remove();return;}
                    del.Content="确认";del.Foreground=Artwork.Brush("#FFB5AB");
                };
                del.LostKeyboardFocus+=(_,__)=>{del.Content="删除";del.Foreground=dim;};
                end.Children.Add(del);
            }
            grid.Children.Add(end);
            Entries.Children.Add(new Border{Background=Artwork.Brush("#22232B"),CornerRadius=new CornerRadius(12),
                Margin=new Thickness(0,0,6,7),Child=grid});
        }
        static Dictionary<string,double[]> Builtins()
        {
            var result=new Dictionary<string,double[]>();
            for(int i=0;i<RoomSound.Names.Length;i++)result.Add(RoomSound.Names[i],RoomSound.Stock(i).db);
            result.Add("清新 · 轻调",Listening.ClearProfile);
            result.Add("温暖",new[]{1.7,1.1,.2,0,-.2,-.3,-.6,-.4});
            result.Add("人声 · 轻调",new[]{-.9,-.55,-.35,.55,1.25,.6,-.15,.2});
            result.Add("通透",new[]{-.5,-.3,-.5,0,.3,.45,.7,1.3});
            return result;
        }
        static readonly Dictionary<string,double[]> builtins=Builtins();
        internal void Library()
        {
            List("我的预设","已保存与内置曲线","仅保存在这台电脑");
            void Use(ToneCurve c){config.curve=c.Copy();config.enabled=true;Commit();Back();}
            foreach(var item in config.presets)
            {
                string key=item.Key;
                Row(key,Stamp(item.Value),"使用",()=>Use(item.Value),()=>{config.presets.Remove(key);Commit();Library();});
            }
            foreach(var item in builtins)
            {
                var c=new ToneCurve{db=(double[])item.Value.Clone()};
                Row(item.Key,"内置    "+Stamp(c),"使用",()=>{
                    if(RoomSound.Dry(c)){config.enabled=false;Commit();Back();}
                    else Use(c);
                });
            }
            Actions.Children.Add(Description("保存当前曲线",true));
            Actions.Children.Add(Description("保存八段设置，保留场景偏好。"));
            var name=new TextBox{MaxLength=24,Text=NextName(),Margin=new Thickness(0,5,0,14)};
            name.GotKeyboardFocus+=(_,__)=>name.SelectAll();
            Actions.Children.Add(name);
            var write=Option("保存预设",()=>{},true);
            name.TextChanged+=(_,__)=>write.Content="保存预设";
            write.Click+=(_,__)=>{
                string key=name.Text.Trim();
                if(string.IsNullOrEmpty(key)||builtins.ContainsKey(key)||key.Any(char.IsControl)){notify("请换一个预设名称。");return;}
                if(config.presets.ContainsKey(key) && (string)write.Content!="确认覆盖"){write.Content="确认覆盖";return;}
                if(config.presets.Count>=32&&!config.presets.ContainsKey(key)){notify("已保存 32 个预设，请先删除一个。");return;}
                config.presets[key]=config.curve.Copy();Commit();Library();
            };
            Actions.Children.Add(write);
            Actions.Children.Add(Description("可覆盖个人预设，内置曲线请另存。"));
            Actions.Children.Add(Option("返回调音",()=>Back()));
        }
        string NextName()
        {
            int n=1;while(config.presets.ContainsKey("我的声音 "+n))n++;
            return "我的声音 "+n;
        }
        internal void Rules()
        {
            List("偏好与应用规则","每个场景的调音强度","手动指定优先  ·  仅在自动模式识别应用");
            for(int i=1;i<ids.Length;i++)
            {
                int index=i;
                int level=config.depth.TryGetValue(ids[i],out int previous)?previous:70;
                var line=new Grid{Height=65,Margin=new Thickness(0,0,8,8)};
                var title=new TextBlock{Text=labels[i],FontSize=15,Margin=new Thickness(4,5,0,0)};
                line.Children.Add(title);
                var text=new TextBlock{Text=level+"%",Foreground=lavender,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,5,87,0)};
                line.Children.Add(text);
                var bar=new Slider{Style=(Style)View.FindResource("Dial"),Minimum=0,Maximum=100,Value=level,SmallChange=1,LargeChange=10,
                    Width=210,Height=30,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(57,0,0,0)};
                System.Windows.Automation.AutomationProperties.SetName(bar,labels[index]+"场景强度");
                System.Windows.Automation.AutomationProperties.SetAutomationId(bar,"SceneDepth"+index);
                line.Children.Add(bar);
                Button minus=null,plus=null;
                foreach(int sign in new[]{-1,1})
                {
                    var step=Option(sign<0?"−":"+",()=>bar.Value+=sign*10);
                    if(sign<0)minus=step;else plus=step;
                    step.ToolTip=labels[i]+"强度"+(sign<0?"减弱":"增强");
                    step.Width=34;step.Height=30;step.VerticalAlignment=VerticalAlignment.Top;
                    step.Margin=new Thickness(0,0,sign<0?39:0,0);step.HorizontalAlignment=HorizontalAlignment.Right;
                    line.Children.Add(step);
                }
                void UpdateBounds(){minus.IsEnabled=level>0;plus.IsEnabled=level<100;}
                UpdateBounds();
                bar.ValueChanged+=(_,__)=>{
                    int next=(int)Math.Round(bar.Value);
                    if(next==level)return;
                    level=next;config.depth[ids[index]]=level;text.Text=level+"%";UpdateBounds();
                    if(simulated||!bar.IsMouseCaptureWithin){Commit();return;}
                    // Persist the latest drag, not every pointer pixel.
                    dirty=true;version++;editDue=false;edit.Stop();save.Stop();save.Start();
                };
                bar.LostMouseCapture+=(_,__)=>{if(dirty){save.Stop();Flush();}};
                line.Children.Add(new TextBlock{Text=i==1&&Following?"根据音乐的低音和明亮度自动微调。":hints[i],FontSize=12.5,Foreground=dim,Margin=new Thickness(4,35,0,0)});
                Entries.Children.Add(line);
            }
            Entries.Children.Add(Description("强度随场景生效，调到 0% 只保留个人曲线。"));
            foreach(var kv in config.rules)
            {
                var app=kv.Key;
                Row(app,"始终使用 "+labels[SceneIndex(kv.Value)],"修改",()=>Binding(app),()=>{config.rules.Remove(app);Commit();Rules();});
            }
            if(config.mode=="auto" && config.enabled && !string.IsNullOrWhiteSpace(report.app))Binding(report.app);
            else
            {
                Actions.Children.Add(Description("记住应用偏好",true));
                Actions.Children.Add(Description("开启自动识别，让一个应用播放几秒，再打开这里。识别到应用后，可以指定它的场景。"));
                Actions.Children.Add(Description("同一浏览器共用一条规则。不会读取窗口标题或保存播放内容。"));
                Actions.Children.Add(Option("返回调音",()=>Back()));
            }
        }
        void Binding(string app)
        {
            Actions.Children.Clear();
            Actions.Children.Add(Description("为这个应用记住场景",true));
            Actions.Children.Add(new TextBlock{Text=app,ToolTip=app,Foreground=mint,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,0,0,14)});
            Actions.Children.Add(Description("选择后启用自动识别。\n浏览器的所有标签页共用此规则。"));
            for(int i=0;i<ids.Length;i++)
            {
                int j=i;
                var item=Option(labels[i],()=>{
                    if(config.rules.Count>=64&&!config.rules.ContainsKey(app)){notify("应用规则已满，请先删除旧规则。");return;}
                    config.rules[app]=ids[j];config.enabled=true;config.mode="auto";config.follow=report.detection!=null;Commit();Back();
                },config.rules.TryGetValue(app,out string rule)&&rule==ids[i]);
                item.Height=34;
                Actions.Children.Add(item);
            }
        }
        internal void Verify()
        {
            List("盲听验证","选择想比较的两种声音","独立验证  ·  不改变你的设置");
            Row("个人曲线与原声","只比较个人调音，不叠加场景。","开始",()=>Start(1));
            Row("场景调音与个人曲线","固定当前场景，比较调整前后。","开始",()=>Start(2));
            Entries.Children.Add(Description("若当前是通用场景，请先播放内容并等待识别。\n也可以先在调音页选定音乐、直播、电影或游戏。"));
            Actions.Children.Add(Description("准备 6 个片段",true));
            Actions.Children.Add(Description("建议用 3 首没参加调音的曲目，各选 2 段。让播放器循环当前片段，每轮只比较两种声音。"));
            Actions.Children.Add(Description("固定音量、降噪和耳机端 EQ。顺序随机，两侧按参考频谱估算响度。答完才揭晓结果。"));
            Actions.Children.Add(Description("场景盲听只验证调音效果。自动识别是否正确，需要另外观察。"));
            Actions.Children.Add(Option("返回调音",()=>Back()));
        }
    }
}
