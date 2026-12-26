using System;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Aeris
{
    internal sealed partial class OrbitWindow : Window
    {
        const double Pad = 26, Compact = 88, Expanded = 154;
        readonly DispatcherTimer hide = new DispatcherTimer();
        readonly DispatcherTimer throttle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(48) };
        readonly Func<long, int, Task> send;
        readonly bool allowMedia;
        readonly Func<Action<MediaInfo>, FlyoutMedia> mediaFactory;
        readonly Grid body;
        readonly Slider volume;
        readonly TranslateTransform slide = new TranslateTransform();
        readonly DispatcherTimer hover = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        readonly bool animate = SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
        FlyoutMedia media;
        OrbitGlass glass;
        bool settled;
        internal bool IsPrompt => automatic;
        readonly DispatcherTimer guard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        Headset last;
        IntPtr monitor;
        bool automatic, closed, fading, sending, syncing, docked, fromEdge, explicitClose, expanded;
        int? pending;
        DateTime acceptEcho;

        T Element<T>(string name) where T : FrameworkElement => (T)body.FindName(name);

        internal OrbitWindow(bool automatic, bool allowMedia, Func<long, int, Task> send,
                             Func<Action<MediaInfo>, FlyoutMedia> mediaFactory = null)
        {
            this.automatic = automatic;
            this.allowMedia = allowMedia;
            this.send = send;
            this.mediaFactory = mediaFactory ?? (publish => new FlyoutMedia(publish));
            Title = "Aeris · 耳机悬浮窗";
            ShowActivated = ShowInTaskbar = Focusable = false;
            WindowStyle = WindowStyle.None;
            WindowStartupLocation = WindowStartupLocation.Manual;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = Topmost = true;
            Background = Brushes.Transparent;

            var assembly = Assembly.GetExecutingAssembly();
            using (var source = assembly.GetManifestResourceStream("Orbit")) body = (Grid)XamlReader.Load(source);
            Element<Image>("Product").Source = Artwork.Headset();
            Width = body.Width + 2 * Pad;
            Height = body.Height + 2 * Pad;
            var panel = new Grid { Margin = new Thickness(Pad), VerticalAlignment = VerticalAlignment.Top, RenderTransform = slide };
            if (SystemParameters.HighContrast)
                Element<Border>("Glass").Background = Brushes.Black;
            else
                panel.Children.Add(shadow = new Border
                {
                    CornerRadius = new CornerRadius(44), VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
                    Background = new SolidColorBrush(Color.FromArgb(100, 10, 22, 37)),
                    Effect = new DropShadowEffect { ShadowDepth = 7, Direction = 270, BlurRadius = 24,
                                                    Opacity = .78, Color = Color.FromRgb(3,14,29) }
                });
            if (!SystemParameters.HighContrast && !OrbitGlass.Enabled())
            {
                var matte = ((LinearGradientBrush)Element<Border>("Glass").Background).Clone();
                foreach (var stop in matte.GradientStops)
                    stop.Color = Color.FromRgb(stop.Color.R, stop.Color.G, stop.Color.B);
                Element<Border>("Glass").Background = matte;
            }
            panel.Children.Add(body);
            Content = panel;
            PrepareMotion();

            volume = Element<Slider>("Volume");
            volume.ValueChanged += (_, __) => {
                if (syncing || !volume.IsEnabled || closed) return;
                pending = (int)Math.Round(volume.Value);
                Level(pending);
                if (!throttle.IsEnabled) throttle.Start();
            };
            volume.PreviewMouseLeftButtonDown += (_, e) => {
                e.Handled = true;
                if (volume.CaptureMouse()) { hide.Stop(); Adjust(e.GetPosition(volume).X); }
            };
            volume.PreviewMouseMove += (_, e) => {
                if (volume.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) Adjust(e.GetPosition(volume).X);
            };
            volume.PreviewMouseLeftButtonUp += (_, e) => {
                if (!volume.IsMouseCaptured) return;
                e.Handled = true;
                Adjust(e.GetPosition(volume).X);
                volume.ReleaseMouseCapture();
            };
            volume.LostMouseCapture += (_, __) => { Flush(); Arm(docked ? 800 : 1800); };
            volume.PreviewMouseWheel += (_, e) => {
                volume.Value += Math.Sign(e.Delta) * 2;
                e.Handled = true;
            };
            throttle.Tick += (_, __) => Flush();
            Element<Button>("Dismiss").Click += (_, __) => Dismiss(true);
            Element<Button>("Previous").Click += (_, __) => media?.Command("prev");
            Element<Button>("Toggle").Click += (_, __) => media?.Command("toggle");
            Element<Button>("Next").Click += (_, __) => media?.Command("next");
            body.MouseEnter += (_, __) => {
                hide.Stop();
                if (fading && !explicitClose) { fading = false; Reveal(); }
                if (automatic && docked) hover.Start();
            };
            body.MouseLeave += (_, __) => { hover.Stop(); Arm(docked ? 800 : 1800); };
            hover.Tick += (_, __) => {
                hover.Stop();
                if (docked && body.IsMouseOver && !fading && !closed) { automatic = false; Listen(); }
            };
            hide.Tick += (_, __) => {
                hide.Stop();
                if (body.IsMouseOver || volume.IsMouseCaptureWithin) return;
                if (fromEdge && OrbitEdge.Near(monitor, true) && !OrbitScreen.Quiet()) Arm(700);
                else Dismiss();
            };
            guard.Tick += (_, __) => {
                if (OrbitScreen.Quiet() && !volume.IsMouseCaptureWithin) Dismiss(true);
            };
            SourceInitialized += (_, __) => { OrbitScreen.Attach(this, body, Place, Interactive); Place(); };
            body.SizeChanged += (_, __) => RefreshGlass();
            Closed += (_, __) => {
                glass?.Dispose();
                closed = true;
                guard.Stop();
                hover.Stop();
                StopMotion();
                hide.Stop();
                throttle.Stop();
                media?.Dispose();
            };
        }

        void Place()
        {
            if (closed) return;
            OrbitScreen.Place(this, ref monitor, Pad, docked);
            RefreshGlass();
        }

        void RefreshGlass()
        {
            if (closed || fading || !settled || !IsVisible) return;
            var face = Element<Border>("Glass");
            try
            {
                if (OrbitGlass.Enabled())
                {
                    if (glass == null) glass = new OrbitGlass();
                    if (glass.Place(this, body)) { face.Opacity = .87; return; }
                }
            }
            catch (Exception) { /* The tint is independent of DWM support. */ }
            glass?.Dispose();
            glass = null;
            face.Opacity = 1;
        }

        void Arm(int ms)
        {
            hide.Stop();
            if (closed || fading || body.IsMouseOver || volume.IsMouseCaptureWithin) return;
            hide.Interval = TimeSpan.FromMilliseconds(ms);
            hide.Start();
        }

        internal void Present(Headset state, bool attach = false, IntPtr anchor = default(IntPtr))
        {
            docked = attach && state.OrbitStream != 0;
            fromEdge = docked && anchor != IntPtr.Zero;
            monitor = fromEdge ? anchor : OrbitScreen.SelectMonitor(automatic);
            Update(state);
            InitializePose();
            Show();
            Reveal();
            if (automatic || fromEdge) guard.Start();
            Arm(fromEdge ? 1050 : automatic ? 3600 : 6000);
            Listen();
        }

        internal void Promote()
        {
            if (closed) return;
            automatic = fromEdge = explicitClose = false;
            guard.Stop();
            monitor = OrbitScreen.SelectMonitor(false);
            Place();
            if (fading) { fading = false; Reveal(); }
            Arm(6000);
            Listen();
        }

        void Dismiss(bool byUser = false)
        {
            if (closed || fading) return;
            explicitClose = byUser;
            fading = true;
            hide.Stop();
            hover.Stop();
            Flush();
            Retract();
        }

        internal void Update(Headset state)
        {
            if (closed) return;
            var before = last;
            last = state;
            bool active = state.OrbitStream != 0;
            if (before?.OrbitStream != state.OrbitStream || !state.Volume.HasValue)
            {
                pending = null;
                throttle.Stop();
                acceptEcho = DateTime.MinValue;
                if (volume.IsMouseCaptured) volume.ReleaseMouseCapture();
                if (media != null && before?.OrbitStream != state.OrbitStream)
                { media.Dispose(); media = null; DisplayMedia(null); }
            }
            if (before == null || before.OrbitStream != state.OrbitStream || before.State != state.State)
            {
                bool waiting = state.State == "connecting" || state.State == "reconnecting";
                Element<TextBlock>("Status").Text = active ? "已连接" : waiting ? "连接中" : "未连接";
                Element<Ellipse>("Dot").Opacity = active ? 1 : .4;
                Element<Image>("Product").Opacity = active ? 1 : .68;
                if (IsVisible) Listen();
            }
            if (before == null || before.Battery != state.Battery || before.OrbitStream != state.OrbitStream)
                Charge(active ? state.Battery : null);
            volume.IsEnabled = active && state.Volume >= 0 && state.Volume <= 127;
            volume.Opacity = volume.IsEnabled ? 1 : .34;
            if (!volume.IsEnabled) Sync(null);
            else if (!volume.IsMouseCaptureWithin && !sending && !pending.HasValue && DateTime.UtcNow >= acceptEcho)
                Sync(state.Volume);
        }

        void Charge(int? percent)
        {
            bool known = percent >= 0 && percent <= 100;
            int power = known ? percent.Value : 0;
            Element<TextBlock>("Battery").Text = known ? power + "%" : "—";
            Element<Border>("Charge").Width = 15 * power / 100d;
            var arc = Element<Path>("BatteryArc");
            if (power == 0) arc.Data = null;
            else if (power == 100) arc.Data = new EllipseGeometry(new Point(44,44), 33, 33);
            else
            {
                double angle = 2 * Math.PI * power / 100;
                var end = new Point(44 + 33 * Math.Sin(angle), 44 - 33 * Math.Cos(angle));
                var path = new PathFigure { StartPoint = new Point(44,11) };
                path.Segments.Add(new ArcSegment(end, new Size(33,33), 0, power > 50, SweepDirection.Clockwise, true));
                arc.Data = new PathGeometry(new[] { path });
            }
        }

        void Level(int? raw) => Element<TextBlock>("Level").Text = raw.HasValue ? Math.Round(raw.Value*100d/127)+"%" : "—";

        void Sync(int? value)
        {
            syncing = true;
            volume.Value = value ?? 0;
            Level(value);
            syncing = false;
        }

        internal void Adjust(double x) => volume.Value = Math.Round(127 * Math.Max(0, Math.Min(1, (x - 6.5) / (volume.ActualWidth - 13))));

        // One request in flight. While it is pending the slider stays local
        // and retains only the most recent position, including mouse-up.
        async void Flush()
        {
            throttle.Stop();
            if (sending || closed || !pending.HasValue) return;
            long stream = last.OrbitStream;
            int value = pending.Value;
            pending = null;
            sending = true;
            try
            {
                await send(stream, value);
                if (stream == last.OrbitStream) acceptEcho = DateTime.UtcNow.AddMilliseconds(270);
            }
            catch (Exception)
            {
                if (!closed && stream == last.OrbitStream)
                {
                    pending = null;
                    Sync(volume.IsEnabled ? last.Volume : null);
                }
            }
            finally
            {
                sending = false;
                if (pending.HasValue && !closed) throttle.Start();
            }
        }

        void Listen()
        {
            if (automatic || !allowMedia || media != null || last.OrbitStream == 0) return;
            media = mediaFactory(DisplayMedia);
            media.Start();
        }

        void DisplayMedia(MediaInfo item)
        {
            if (closed || fading) return;
            if (item == null || last.OrbitStream == 0 ||
                (string.IsNullOrWhiteSpace(item.Title) && string.IsNullOrWhiteSpace(item.Artist) &&
                 !item.CanNext && !item.CanPrevious && !item.CanToggle))
            {
                if (expanded) ResizeMedia(false);
                return;
            }
            Element<TextBlock>("TrackTitle").Text = string.IsNullOrWhiteSpace(item.Title) ?
                (item.IsVideo ? "视频" : "媒体播放") : item.Title;
            var artist = Element<TextBlock>("Artist");
            artist.Text = item.Artist;
            artist.Visibility = string.IsNullOrWhiteSpace(item.Artist) ? Visibility.Collapsed : Visibility.Visible;
            Element<Button>("Previous").IsEnabled = item.CanPrevious;
            Element<Button>("Next").IsEnabled = item.CanNext;
            var toggle = Element<Button>("Toggle");
            toggle.IsEnabled = item.CanToggle;
            AutomationProperties.SetName(toggle, item.Playing ? "暂停" : "播放");
            var icon = Element<Path>("Play");
            var mark = (Geometry)body.Resources[item.Playing ? "PauseMark" : "PlayMark"];
            if (!ReferenceEquals(icon.Data, mark))
            {
                icon.Data = mark;
                if (expanded && settled && animate)
                {
                    // Feedback only on a confirmed player state change. Scale
                    // around the shared centre, never translate the button.
                    var pulse = new DoubleAnimation(.80,1,TimeSpan.FromMilliseconds(155))
                        { FillBehavior=FillBehavior.Stop, EasingFunction=new BackEase { Amplitude=.34, EasingMode=EasingMode.EaseOut } };
                    var scale = (ScaleTransform)icon.RenderTransform;
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty,pulse);
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty,pulse);
                }
            }
            if (!expanded) ResizeMedia(true);
        }
    }
}
