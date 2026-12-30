using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Aeris
{
    sealed partial class Shell : Window
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int length);

        readonly Grid root;
        readonly Bridge bridge;
        internal Studio studio;
        bool toneTab;
        readonly bool preview;
        readonly Slider volume;
        readonly Button connect;
        readonly CheckBox startup, auto, protect, guardSwitch;
        readonly DispatcherTimer toast = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        readonly DispatcherTimer volumeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(48) };
        readonly DispatcherTimer startupTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        readonly DispatcherTimer busyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        readonly Brush violet = Artwork.Brush("#B8B2FF"), gray = Artwork.Brush("#A7A8BA"),
            white = Artwork.Brush("#F4F4FA"), green = Artwork.Brush("#81DDB4"), yellow = Artwork.Brush("#E9BC80");
        readonly Brush selected = Artwork.Brush("#414050"), subtle = Artwork.Brush("#282933"), ink = Artwork.Brush("#191829");
        readonly object updateGate = new object();
        Headset queued;
        CheckBox restoringFocus;
        Headset last = new Headset();
        bool startupPending = true, busy, updating, readingStartup, allowClose, editingKey, quitting, readyOnce, sendingVolume, closed;
        string startupFailure;
        int? pending;
        bool? pendingAuto;
        DateTime updateAfter;
        Func<Task> confirm;

        T Get<T>(string key) where T:FrameworkElement => (T)root.FindName(key);
        TextBlock Text(string key) => Get<TextBlock>(key);
        Button Btn(string key) => Get<Button>(key);
        static Stream Resource(string key) => Assembly.GetExecutingAssembly().GetManifestResourceStream(key);
        bool Active => last.Online && last.State == "streaming";
        bool Connecting => last.Online && (last.State == "connecting" || last.State == "reconnecting");
        bool Settings => welcomeFromSettings || flyoutOpen || Get<Grid>("Prefs").IsVisible;

        public Shell(bool preview = false)
        {
            this.preview = preview;
            Title = "Aeris  ·  WH-1000XM5 / XM6";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Artwork.Brush("#111216");
            var scale = Math.Min(1, Math.Min((SystemParameters.WorkArea.Width-32)/896, (SystemParameters.WorkArea.Height-24)/588));
            Width = Math.Round(896*scale); Height = Math.Round(588*scale);
            WindowChrome.SetWindowChrome(this, new WindowChrome {
                CaptionHeight=0, GlassFrameThickness=new Thickness(0), CornerRadius=new CornerRadius(0),
                ResizeBorderThickness=new Thickness(0), UseAeroCaptionButtons=false
            });
            SourceInitialized += (_,__) => {
                var handle = new WindowInteropHelper(this).Handle;
                int dark=1, rounded=2, border=0x383634;
                DwmSetWindowAttribute(handle,20,ref dark,4);
                DwmSetWindowAttribute(handle,33,ref rounded,4);
                DwmSetWindowAttribute(handle,34,ref border,4);
            };
            // Connect while WPF creates the visual tree. All callbacks are dispatched
            // after construction, and closing the window still releases the client.
            if (!preview)
            {
                bridge=new Bridge();
                bridge.Changed += QueueState;
                bridge.Failed += error => Dispatch(() => { if (!quitting && !startupPending) ShowMessage(error); });
                bridge.Exiting += () => Dispatch(() => { if (!quitting) Close(); });
                bridge.Start();
            }
            using (var xml = Resource("Shell")) root = (Grid)XamlReader.Load(xml);
            Content = new Viewbox { Child=root, Stretch=Stretch.Uniform };
            using (var icon = Resource("Icon"))
                if (icon != null) Icon = BitmapFrame.Create(icon, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Get<Image>("Product").Source=Artwork.Headset();
            Get<Image>("Wordmark").Source=Artwork.Mark();
            Get<Image>("Wave").Source=Artwork.Ribbon();
            connect=Btn("Connect");
            volume=Get<Slider>("Volume");
            startup=Get<CheckBox>("Startup");
            auto=Get<CheckBox>("Auto");
            protect=Get<CheckBox>("Protect");
            guardSwitch=Get<CheckBox>("Guard");
            if(!preview)
                foreach(var control in new[]{protect,guardSwitch,auto,startup}) AnimateSwitch(control);
            Get<Grid>("TitleArea").MouseLeftButtonDown += (_,e) => {
                if(e.ButtonState==MouseButtonState.Pressed) DragMove();
            };
            Btn("MinBtn").Click += (_,__) => WindowState = WindowState.Minimized;
            StateChanged+=(_,__)=>{if(WindowState==WindowState.Minimized)studio?.MinimizeRoom();};
            Deactivated+=(_,__)=>studio?.CancelHold();
            Btn("CloseBtn").Click += (_,__) => Close();
            Btn("SettingsBtn").Click += (_,__) => {if(toneTab)ShowTone(false);Page(!Settings);};
            Btn("ToneTab").Click += (_,__) => ShowTone(true);
            Btn("DeviceTab").Click += (_,__) => {ShowTone(false);Page(false);};
            Btn("Back").Click += (_,__) => Page(false);
            Btn("PairingBtn").Click += (_,__) => OpenPairing();
            Btn("GuideBtn").Click += (_,__) => ShowWelcome(true);
            if (!preview) welcomeMarker=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\Data\welcome.seen"));
            Btn("FlyoutPrefsBtn").Click += (_,__) => OpenFlyoutPage();
            foreach (var control in new[]{protect,guardSwitch})
            {
                control.Checked += GuardChanged;
                control.Unchecked += GuardChanged;
            }
            Btn("Hotkey").Click += (_,__) => {
                editingKey=true; Btn("Hotkey").Content="按下组合键…";
                Text("KeyHint").Text="Esc 取消，退格清除";
            };
            Btn("Hotkey").LostKeyboardFocus += (_,__) => { if (editingKey) { editingKey=false; Refresh(); } };
            auto.Checked += AutoChanged;
            auto.Unchecked += AutoChanged;
            startup.Checked += StartupChanged;
            startup.Unchecked += StartupChanged;
            void StartupChanged(object sender, RoutedEventArgs e)
            {
                if (readingStartup) return;
                try { if (!preview) EngineHost.Startup = startup.IsChecked == true; }
                catch(Exception ex) { ShowMessage(ex.Message); }
                ReadStartup();
            }
            connect.Click += async (_,__) => {
                if(!last.Online) { await Retry(); return; }
                if(last.NeedsPairing && !Active && !Connecting) { OpenPairing(); return; }
                if(!last.GuardAvailable && !Active && !Connecting) { Page(true); ShowMessage("请检查外放保护配置"); return; }
                await Command(Active || Connecting ? "stop" : "start");
            };
            Mode("AutoMode","abr"); Mode("StableMode","sq"); Mode("HighMode","hq");
            volume.ValueChanged += (_,__) => {
                if (updating || !Active || !volume.IsEnabled) return;
                pending=(int)Math.Round(volume.Value);
                Text("Level").Text=Percent(pending.Value);
                updateAfter=DateTime.UtcNow.AddMilliseconds(350);
                if (!volumeTimer.IsEnabled) volumeTimer.Start();
            };
            volumeTimer.Tick += async (_,__) => await SendVolume();
            volume.LostMouseCapture += async (_,__) => { if(pending.HasValue) await SendVolume(); };
            busyTimer.Tick += (_,__) => {busyTimer.Stop();if(busy)Refresh();};
            toast.Tick += (_,__) => { toast.Stop(); Get<Border>("Toast").Visibility=Visibility.Collapsed; };
            startupTimer.Tick += (_,__) => { startupTimer.Stop(); startupPending=false; Refresh(); };
            Btn("Quit").Click += async (_,__) => { if(preview)Close(); else await Quit(); };

            Btn("Cancel").Click += (_,__) => Dismiss();
            Btn("Accept").Click += async (_,__) => {
                var action=confirm; Dismiss(); if(action!=null && !preview) await action();
            };
            // Clicking a control that already has Tab focus need not raise a
            // focus change. Hide the template ring on pointer input too.
            void Cue(Visibility state)
            {
                if (!(Resources["AerisKeyboardCue"] is Visibility current) || current!=state)
                    Resources["AerisKeyboardCue"]=state;
            }
            Cue(Visibility.Collapsed);
            bool keyboardPress=false;
            void PointerMode(){keyboardPress=false;Cue(Visibility.Collapsed);}
            PreviewMouseDown+=(_,__)=>PointerMode();
            PreviewTouchDown+=(_,__)=>PointerMode();
            Deactivated+=(_,__)=>PointerMode();
            // Invocations from assistive tools do not necessarily send a
            // pointer event. Clear an earlier Tab cue on activation as well.
            AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent,
                new RoutedEventHandler((_,__)=>{if(!keyboardPress)PointerMode();}),true);
            PreviewKeyDown+=(_,e)=>{
                keyboardPress=e.Key==Key.Space||e.Key==Key.Enter;
                if(e.Key==Key.Tab||e.Key==Key.Up||e.Key==Key.Down||e.Key==Key.Left||e.Key==Key.Right)
                    Cue(Visibility.Visible);
            };
            PreviewKeyUp+=(_,e)=>{
                if(keyboardPress)Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>keyboardPress=false));
            };
            PreviewKeyDown += KeyPress;
            bool drained=false, draining=false;
            Closing += async (_,e) => {
                if(quitting && !allowClose){e.Cancel=true;return;}
                if((studio==null && flyoutSave.IsCompleted) || preview || drained || quitting)return;
                e.Cancel=true;
                if(draining)return;
                draining=true;Hide();
                await flyoutSave;
                if(studio!=null)await studio.Drain();
                await Dispatcher.Yield(DispatcherPriority.Background);
                drained=true;Close();
            };
            Closed += (_,__) => {
                closed=true;
                studio?.Leave();
                volumeTimer.Stop(); toast.Stop(); startupTimer.Stop(); busyTimer.Stop();
                bridge?.Dispose();
            };
            Refresh();
            if (preview) return;
            startupTimer.Start();
        }

        void OpenPairing()
        {
            if(preview || !last.Online || quitting || busy)return;
            if(Active || Connecting){ShowMessage("请先断开耳机，再设置配对或恢复蓝牙。");return;}
            if(new Pairing(bridge){Owner=this,Icon=Icon}.ShowDialog()==true)
                Page(false);
        }

        internal void ShowTone(bool on)
        {
            if(toneTab==on)return;
            if(on && studio==null)
            {
                using(var xml=Resource("Studio"))
                    studio=new Studio((Grid)XamlReader.Load(xml),bridge,preview,ShowMessage,()=>Active);
                Get<Grid>("ToneHost").Children.Add(studio.View);
                AnimateSwitch(studio.Master);
                AnimateSwitch(studio.Get<CheckBox>("RoomPower"));
            }
            if(on)Page(false);
            toneTab=on;
            Get<Grid>("DeviceLeft").Visibility=Get<Grid>("DeviceRight").Visibility=on?Visibility.Collapsed:Visibility.Visible;
            Get<Grid>("ToneHost").Visibility=on?Visibility.Visible:Visibility.Collapsed;
            Btn("ToneTab").Background=on?selected:Brushes.Transparent;
            Btn("ToneTab").Foreground=on?white:gray;
            Btn("DeviceTab").Background=on?Brushes.Transparent:selected;
            Btn("DeviceTab").Foreground=on?gray:white;
            if(on)studio.Enter();else studio?.Leave();
        }
        public void Raise()
        {
            if (WindowState==WindowState.Minimized) WindowState=WindowState.Normal;
            Activate();
        }
        static void AnimateSwitch(CheckBox control)
        {
            bool scheduled=false, shown=false;
            void Changed(object sender,RoutedEventArgs e)
            {
                if(scheduled)return;
                if(!control.IsVisible || !SystemParameters.ClientAreaAnimation)
                {
                    shown=control.IsChecked==true;
                    return;
                }
                // A request to turn protection off is reverted until confirmed.
                // Animate only the state that survives this input event.
                scheduled=true;
                control.Dispatcher.BeginInvoke(DispatcherPriority.Render,new Action(() => {
                    scheduled=false;
                    if(shown==(control.IsChecked==true))return;
                    shown=control.IsChecked==true;
                    if(!control.IsVisible || !(control.Template.FindName("toggle",control) is UIElement knob))return;
                    var move=new TranslateTransform();
                    knob.RenderTransform=move;
                    move.BeginAnimation(TranslateTransform.XProperty,
                        new DoubleAnimation(shown?-19:19,0,TimeSpan.FromMilliseconds(125)) {
                            FillBehavior=FillBehavior.Stop, EasingFunction=new QuadraticEase { EasingMode=EasingMode.EaseOut }
                        });
                }));
            }
            control.Checked+=Changed;
            control.Unchecked+=Changed;
        }
        void Dispatch(Action action)
        {
            if(!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(() => {if(!closed)action();}));
        }
        // The pipe sends complete display snapshots. A burst of reports must not
        // queue a paint per packet ahead of mouse, keyboard or compositor work.
        internal void QueueState(Headset next)
        {
            lock(updateGate)
            {
                bool posted=queued!=null;
                queued=next;
                if(posted || Dispatcher.HasShutdownStarted)return;
            }
            Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(() => {
                Headset state;
                lock(updateGate){state=queued;queued=null;}
                if(!closed)Apply(state);
            }));
        }
        static bool SameLayout(Headset a,Headset b) =>
            !ReferenceEquals(a,b) && a.Online && b.Online && a.State==b.State && a.Message==b.Message &&
            a.Codec==b.Codec && (a.Bitrate>0)==(b.Bitrate>0) && a.Rate==b.Rate && a.Bits==b.Bits &&
            a.Channels==b.Channels && a.Quality==b.Quality && a.AutoConnect==b.AutoConnect &&
            a.AutoReconnect==b.AutoReconnect && a.MuteOutput==b.MuteOutput && a.GuardAvailable==b.GuardAvailable &&
            a.Hotkey==b.Hotkey && a.HotkeyFailed==b.HotkeyFailed && a.NeedsPairing==b.NeedsPairing;
        internal void Apply(Headset state)
        {
            if (quitting) return;
            var previous=last;
            last=state;
            string model = state.Model.Length == 0 ? "WH-1000XM5 / XM6" : state.Model;
            Text("Model").Text = model;
            Title = "Aeris  ·  " + model;
            if(!preview && previous.OrbitStream==0 && state.OrbitStream!=0)OrbitHost.RestoreEdge(bridge);
            if(flyoutOpen && previous.Online!=state.Online)ReadFlyoutSettings();
            if(toneTab && (previous.State!=state.State || previous.Online!=state.Online))studio.ConnectionChanged();
            if(SameLayout(previous,state))
            {
                if(previous.Bitrate!=state.Bitrate && Active && state.Bitrate>0 && state.Codec.Length>0)
                    Text("Rate").Text=state.Bitrate.ToString();
                if(previous.Battery!=state.Battery)RefreshBattery();
                if(previous.Volume!=state.Volume)RefreshVolume();
                return;
            }
            bool firstSnapshot=last.Online && !readyOnce;
            if(last.Online)
            {
                readyOnce=true;
                startupPending=false; startupFailure=null; startupTimer.Stop();
            }
            else if(readyOnce && !preview)
            {
                // A normal tray exit closes both surfaces. A failed core can be
                // launched explicitly without fighting an intentional Quit.
                startupPending=false;
            }
            Refresh();
            if(firstSnapshot && WaitingForPairing && !toneTab && Get<Grid>("Home").Visibility==Visibility.Visible &&
                !File.Exists(welcomeMarker))ShowWelcome(false);
            else if(WelcomeVisible && !welcomeFromSettings && !WaitingForPairing)Page(false);
        }
        internal void StartFailed(string message)
        {
            startupPending=false; startupFailure=message;
            startupTimer.Stop(); Refresh(); ShowMessage(message);
        }
        async Task Retry()
        {
            if(preview || busy) return;
            startupPending=true; startupFailure=null;
            Refresh(); startupTimer.Start();
            try { await EngineHost.EnsureAsync(); }
            catch(Exception e){ StartFailed(e.Message); }
        }
        void Mode(string name,string quality)
        {
            Btn(name).Click += async (_,__) => {
                if (last.Quality==quality) return;
                if (Active) ShowMessage("切换音质时，音频会短暂停顿。");
                await Command("quality",0,quality);
            };
        }
        static string Percent(int raw) => Math.Round(raw*100d/127)+"%";
        static string ShortcutLabel(string raw)
        {
            if(string.IsNullOrEmpty(raw))return "未设置";
            return string.Join(" + ",raw.Split('+').Select(p=>p.Length>0 ? char.ToUpperInvariant(p[0])+p.Substring(1) : ""));
        }
        static string QualityHint(string value)
        {
            switch(value)
            {
                case "abr":return "根据信号质量自动调整码率，最高 990 kbps";
                case "sq":return "固定 660 kbps，减少无线干扰造成的卡顿";
                case "hq":return "固定 990 kbps，适合信号稳定的环境";
                default:return "正在读取音质设置";
            }
        }
        void Refresh()
        {
            updating=true;
            bool offline=!last.Online, starting=offline && startupPending, waiting=Connecting;
            bool noAnswer=last.AutoReconnect && last.Message=="error.connect_no_answer";
            bool error=last.State=="error" && !noAnswer, guard=last.MuteOutput;
            bool captureError=error && last.Message=="error.audio_capture_start";
            string state=captureError?"音频未就绪":starting?"正在启动":offline?"核心未运行":Active?"已连接":waiting?(last.Message=="status.connecting_retry"?"正在重试…":"正在连接"):
                error?"连接失败":noAnswer||(last.AutoReconnect&&last.Message=="status.device_off")?"等待耳机开机":"未连接";
            bool setup=WaitingForPairing;
            Text("Status").Text=setup?"等待配对":state;
            Text("Status").ToolTip=captureError?"请检查默认音频设备和静音状态。":offline ? startupFailure : error ? "请确认耳机已开机，并且未被其他设备占用。" : null;
            Get<System.Windows.Shapes.Ellipse>("StatusDot").Fill=Active?green:waiting||starting?violet:error?yellow:gray;
            RefreshBattery();
            connect.IsEnabled=!busy&&!starting&&!quitting;
            connect.Background=Active||waiting ? subtle : violet;
            connect.Foreground=Active||waiting ? white : ink;
            string action=starting?"正在启动":offline?"重新启动":waiting?"取消连接":Active?"断开连接":error?"重新连接":"连接耳机";
            if(setup)action="配对耳机";
            Text("ConnectLabel").Text=action;
            AutomationProperties.SetName(connect,action);
            connect.ToolTip=last.HotkeyFailed||string.IsNullOrEmpty(last.Hotkey)?null:ShortcutLabel(last.Hotkey);
            bool report=Active && last.Bitrate>0 && last.Codec.Length>0;
            Text("Rate").Text=report?last.Bitrate.ToString():"—";
            Text("RateUnit").Text="kbps";
            Text("Codec").Text=report?last.Codec.ToUpperInvariant():"LDAC";
            Text("Format").Text=report ? string.Join("   ·   ", new [] {
                last.Rate>0?(last.Rate/1000d).ToString("0.#")+" kHz":null,
                last.Bits>0?last.Bits+" bit":null, last.Channels==2?"立体声":last.Channels==1?"单声道":null
            }.Where(t=>t!=null)) : waiting?(last.Message=="status.connecting_device"?"正在查找耳机":"正在协商音频格式"):Active?"正在获取音频参数":(captureError?"请检查 Windows 默认输出和静音状态":noAnswer?"耳机开机后会自动连接":error?"请检查耳机电源与蓝牙连接":last.AutoReconnect?"耳机开机后可自动连接":"连接后显示实时码率");
            Get<Image>("Wave").Opacity=report ? .98 : waiting ? .7 : .52;
            Get<Border>("SignalPanel").ToolTip=report ? "当前编码器码率，随连接状态更新" : "设备连接后显示实际音频参数";
            RefreshVolume();
            foreach(var mode in new[]{("AutoMode","abr"),("StableMode","sq"),("HighMode","hq")})
            {
                var btn=Btn(mode.Item1);
                var on=last.Quality==mode.Item2;
                btn.IsEnabled=!offline&&!waiting&&!busy&&last.GuardAvailable&&!setup;
                btn.Background=on?selected:Brushes.Transparent;
                btn.Foreground=on?white:gray;
                btn.FontWeight=on?FontWeights.SemiBold:FontWeights.Normal;
                AutomationProperties.SetItemStatus(btn,on?"已选择":"");
            }
            Text("QualityHint").Text=setup?"点击「配对耳机」，选择蓝牙适配器并搜索耳机":offline?"启动核心后可选择音质模式":QualityHint(last.Quality);
            Btn("PairingBtn").IsEnabled=!offline&&!busy&&!quitting;
            bool available=last.GuardAvailable&&!offline;
            Text("GuardState").Text=offline?"待确认":captureError||!available?"请检查":guard?"已开启":"已关闭";
            Get<System.Windows.Shapes.Path>("Shield").Stroke=!available?gray:guard&&!captureError?green:yellow;
            Get<System.Windows.Shapes.Path>("Shield").Data=guard ? ShieldOn : ShieldOff;
            auto.IsChecked=pendingAuto??(last.AutoConnect&&last.AutoReconnect); auto.IsEnabled=!busy&&!offline;
            protect.IsChecked=guardSwitch.IsChecked=guard;
            protect.IsEnabled=guardSwitch.IsEnabled=available&&!busy&&!quitting;
            protect.ToolTip=guard?"关闭外放保护…":"开启外放保护";
            Text("GuardCaption").Text=offline?"连接耳机服务后可调整外放保护。":
                !available?"外放保护配置不完整，请检查个人配置。":
                guard?"连接时将默认扬声器静音，断开后保持静音。\n需要外放时，先断开耳机，再手动解除 Windows 静音。":
                "扬声器静音由 Windows 控制。\n取消静音后，扬声器和耳机可能同时出声。";
            Btn("Hotkey").IsEnabled=!offline&&!busy&&last.GuardAvailable;
            if(!editingKey)
            {
                Text("KeyHint").Text=last.HotkeyFailed?"快捷键被占用，请重新设置":"连接或断开耳机";
                Text("KeyHint").Foreground=last.HotkeyFailed?yellow:gray;
                Btn("Hotkey").Content=ShortcutLabel(last.Hotkey);
            }
            if(setup)auto.IsEnabled=guardSwitch.IsEnabled=protect.IsEnabled=Btn("Hotkey").IsEnabled=false;
            updating=false;
        }

        static readonly Geometry ShieldOn=Geometry.Parse("M9,1 Q13,4 17,4 V10 Q17,16 9,20 Q1,16 1,10 V4 Q5,4 9,1 Z M5.4,10 L8,12.6 L13,7.6");
        static readonly Geometry ShieldOff=Geometry.Parse("M9,1 Q13,4 17,4 V10 Q17,16 9,20 Q1,16 1,10 V4 Q5,4 9,1 Z M6,10 L12,10");
        void RefreshBattery()
        {
            Get<StackPanel>("BatteryGroup").Visibility=Active&&last.Battery.HasValue?Visibility.Visible:Visibility.Collapsed;
            int battery=Math.Min(100,Math.Max(last.Battery??0,0));
            Text("Battery").Text=battery+"%";
            Get<Border>("BatteryBar").Width=Math.Round(15*battery/100d);
            Get<Border>("BatteryBar").Background=battery<=20?yellow:green;
        }
        void RefreshVolume()
        {
            bool outer=updating;
            updating=true;
            volume.IsEnabled=Active && last.Volume.HasValue && !quitting;
            if(!Active || !last.Volume.HasValue)
            {
                pending=null; volume.Value=0; Text("Level").Text="—";
                updateAfter=DateTime.MinValue;
                volumeTimer.Stop();
            }
            else if(!volume.IsMouseCaptureWithin && !pending.HasValue && !sendingVolume && DateTime.UtcNow>=updateAfter)
            {
                volume.Value=last.Volume.Value; Text("Level").Text=Percent(last.Volume.Value);
            }
            updating=outer;
        }
        async void GuardChanged(object sender,RoutedEventArgs e)
        {
            if(updating || busy || quitting || !last.Online || !last.GuardAvailable)return;
            var control=(CheckBox)sender;
            if(control.IsChecked==last.MuteOutput)return;
            if(!last.MuteOutput){await Command("protect",1);return;}
            // Keep both switches on until the user confirms and the core agrees.
            updating=true;
            control.IsChecked=true;
            updating=false;
            restoringFocus=control;
            Dialog("关闭外放保护？",
                "关闭后不会自动解除 Windows 静音。\n手动取消静音后，扬声器和耳机可能同时出声。\n\n下次启动时仍会保留此设置。",
                "关闭保护", () => Command("protect",0));
        }

        async Task SendVolume()
        {
            if(sendingVolume) return;
            if(pending.HasValue&&Active)
            {
                int next=pending.Value;
                pending=null; sendingVolume=true;
                try { if(!preview) await bridge.Command("volume",next); }
                catch(Exception e){pending=null; ShowMessage(e.Message);}
                finally { sendingVolume=false; }
            }
            if(!pending.HasValue && DateTime.UtcNow>=updateAfter)
            {
                volumeTimer.Stop(); RefreshVolume();
            }
        }
        internal void Page(bool prefs)
        {
            editingKey=false;
            welcomeFromSettings=false;
            Get<Grid>("Welcome").Visibility=Visibility.Collapsed;
            if(flyoutOpen)CloseFlyoutPage();
            var src=Get<Grid>(prefs?"Home":"Prefs");
            var dst=Get<Grid>(prefs?"Prefs":"Home");
            src.Visibility=Visibility.Collapsed;
            dst.Visibility=Visibility.Visible;
            Btn("SettingsBtn").Background=prefs?subtle:Brushes.Transparent;
            if (prefs) ReadStartup();
            if(!preview && SystemParameters.ClientAreaAnimation)
                dst.BeginAnimation(OpacityProperty,new DoubleAnimation(.68,1,TimeSpan.FromMilliseconds(100))
                    { FillBehavior=FillBehavior.Stop, EasingFunction=new QuadraticEase { EasingMode=EasingMode.EaseOut } });
            Refresh();
        }
        async void AutoChanged(object sender,RoutedEventArgs e)
        {
            if (updating || busy) return;
            await Command("auto",auto.IsChecked==true?1:0);
        }
        void ReadStartup()
        {
            if(preview)return;
            try {readingStartup=true;startup.IsChecked=EngineHost.Startup;startup.IsEnabled=true;}
            catch(Exception ex){startup.IsEnabled=false;ShowMessage(ex.Message);}
            finally {readingStartup=false;}
        }
        void ShowMessage(string message)
        {
            if(closed)return;
            Text("Notice").Text=message;
            Get<Border>("Toast").Visibility=Visibility.Visible;
            toast.Stop();toast.Start();
        }
        async Task Command(string op,int value=0,string text=null)
        {
            if(preview||busy||quitting)return;
            busy=true;
            if(op=="auto")pendingAuto=value==1;
            // Fast IPC replies should not flash all controls into a disabled state.
            busyTimer.Start();
            try
            {
                await bridge.Command(op,value,text);
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
            catch(Exception ex) {ShowMessage(ex.Message);}
            finally {busyTimer.Stop();busy=false;pendingAuto=null;if(!closed)Refresh();}
        }
        async void KeyPress(object sender,KeyEventArgs e)
        {
            var k=e.Key==Key.System?e.SystemKey:e.Key;
            if(confirm!=null)
            {
                if(k==Key.Escape){e.Handled=true;Dismiss();}
                return;
            }
            if(!editingKey)
            {
                if(k==Key.Escape && WelcomeVisible){e.Handled=true;DismissWelcome();return;}
                if(toneTab && Keyboard.Modifiers==ModifierKeys.None && studio.AuditionKey(k,e.IsRepeat)){e.Handled=true;return;}
                if(k==Key.Escape){e.Handled=true;if(toneTab){if(!studio.Back())ShowTone(false);}else if(flyoutOpen)BackFromFlyout();else if(Settings)Page(false);else Close();}
                return;
            }
            e.Handled=true;
            if(k==Key.LeftCtrl||k==Key.RightCtrl||k==Key.LeftAlt||k==Key.RightAlt||
                k==Key.LeftShift||k==Key.RightShift||k==Key.LWin||k==Key.RWin)return;
            if(k==Key.Escape){editingKey=false; Refresh();return;}
            string keys="";
            if(k!=Key.Back)
            {
                var mods=Keyboard.Modifiers;
                if(mods.HasFlag(ModifierKeys.Control))keys+="ctrl+";
                if(mods.HasFlag(ModifierKeys.Alt))keys+="alt+";
                if(mods.HasFlag(ModifierKeys.Shift))keys+="shift+";
                if(mods.HasFlag(ModifierKeys.Windows))keys+="win+";
                if(keys.Length==0){ShowMessage("请同时按住 Ctrl、Alt 或 Shift 等修饰键。");return;}
                if (k >= Key.D0 && k <= Key.D9) keys += ((int)k-(int)Key.D0).ToString();
                else if(k>=Key.NumPad0 && k<=Key.NumPad9) keys += "num"+((int)k-(int)Key.NumPad0);
                else if(k==Key.Multiply||k==Key.Add||k==Key.Subtract||k==Key.Decimal||k==Key.Divide)
                    keys+="num"+k.ToString().ToLowerInvariant();
                else if(k==Key.PageUp || k==Key.PageDown) keys+=k==Key.PageUp?"pageup":"pagedown";
                else keys+=k.ToString().ToLowerInvariant();
            }
            editingKey=false;
            await Command("hotkey",0,keys);
        }
        void Dialog(string prompt,string detail,string action,Func<Task> run)
        {
            Text("Prompt").Text=prompt;
            Text("Detail").Text=detail;
            Btn("Accept").Content=action;
            confirm=run;
            foreach(UIElement child in root.Children)child.IsEnabled=child==Get<Grid>("Shade");
            Get<Grid>("Shade").Visibility=Visibility.Visible;
            Btn("Cancel").Focus();
        }
        void Dismiss()
        {
            confirm=null;Get<Grid>("Shade").Visibility=Visibility.Collapsed;
            foreach(UIElement child in root.Children)child.IsEnabled=true;
            restoringFocus?.Focus(); restoringFocus=null;
        }
        async Task Quit()
        {
            if(quitting||preview)return;
            quitting=true; root.IsEnabled=false;
            try
            {
                if(last.Online)await bridge.Command("quit");
                else if(EngineHost.IsRunning) throw new InvalidOperationException("核心正在重新连接。也可从托盘菜单退出。");
                await EngineHost.WaitForExitAsync();
                allowClose=true;
                Close();
            }
            catch(Exception ex)
            {
                root.IsEnabled=true;quitting=false;
                if(!EngineHost.IsRunning)Apply(new Headset());
                ShowMessage(ex.Message);
            }
        }
    }
}
