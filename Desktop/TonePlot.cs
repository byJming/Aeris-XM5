using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace Aeris
{
    internal sealed class TonePlot : FrameworkElement
    {
        const double Rad = 2 * Math.PI / 48000;
        const int Samples = 768;
        static readonly int[] Ticks = { 20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000 };
        static readonly Typeface Face = new Typeface("Segoe UI");
        static readonly Brush Text = ColorBrush(177, 177, 199);
        static readonly Brush Accent = ColorBrush(189, 181, 255);
        static readonly Brush Handle = ColorBrush(45, 42, 69);
        static readonly Brush Halo = ColorBrush(189, 181, 255, 46);
        static readonly Brush Shade = FillBrush();
        static readonly Pen Grid = Stroke(ColorBrush(215, 213, 255, 24), 0.8);
        static readonly Pen Zero = Stroke(ColorBrush(221, 220, 255, 71), 1);
        static readonly Pen Lead = Stroke(ColorBrush(205, 195, 255, 150), 1);
        static readonly Pen Trace = Stroke(Accent, 2.1);
        static readonly Pen Rim = Stroke(Accent, 1.65);
        static readonly Pen Scene = Stroke(ColorBrush(137, 236, 206, 218), 1.55, true);
        static readonly Pen White = Stroke(Brushes.White, 1.35);
        Curve main, scene;
        int active = -1, hover = -1, drag = -1, wheel;
        double range = 8, startY, startDb, lastDb;
        Rect Area => new Rect(34, 11, Math.Max(1, ActualWidth - 48), Math.Max(1, ActualHeight - 37));

        public event Action<int, double> Edited;
        public event Action<int> Selected;

        public TonePlot()
        {
            AutomationProperties.SetName(this, "均衡器频率响应");
            AutomationProperties.SetHelpText(this, "左右键切换频段，上下键调节增益，每次 0.1 dB。");
        }

        static Brush ColorBrush(byte r, byte g, byte b, byte a = 255)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }

        static Brush FillBrush()
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(.5, 0), EndPoint = new Point(.5, 1) };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(79, 179, 164, 255), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(34, 148, 131, 241), .55));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(2, 130, 116, 232), 1));
            brush.Freeze();
            return brush;
        }

        static Pen Stroke(Brush brush, double width, bool dashed = false)
        {
            var pen = new Pen(brush, width) { LineJoin = PenLineJoin.Round };
            if (dashed) pen.DashStyle = new DashStyle(new double[] { 4, 3 }, 0);
            pen.Freeze();
            return pen;
        }

        // Engine/app/src/crates/dsp/src/biquad.rs, 48 kHz. Factor out
        // 2*exp(-jw) from numerator and denominator. This gives three
        // coefficients per side: (b0+b2)/2, b1/2, (b0-b2)/2.
        struct Band
        {
            double b, c, d, e, f, g;

            public Band(int i, double hz, double gain, double q)
            {
                var w = Math.Max(10, Math.Min(23520, hz)) * Rad;
                var cos = Math.Cos(w);
                var a = Math.Pow(10, gain / 40);
                if (i == 0 || i == 7)
                {
                    // The shelves use S = 1. Only peak filters respond to Q.
                    var p = a + 1;
                    var m = (i == 0 ? 1 : -1) * (a - 1);
                    var sa = Math.Sqrt(2 * a) * Math.Sin(w);
                    b = a * (p - m * cos);
                    c = a * (m - p * cos);
                    d = a * sa;
                    e = p + m * cos;
                    f = -m - p * cos;
                    g = sa;
                }
                else
                {
                    var alpha = Math.Sin(w) / (2 * Math.Max(.05, Math.Min(30, q)));
                    b = e = 1;
                    c = f = -cos;
                    d = alpha * a;
                    g = alpha / a;
                }
            }

            public double Power(double cos, double sin)
            {
                double nr = b * cos + c, ni = d * sin, dr = e * cos + f, di = g * sin;
                return (nr * nr + ni * ni) / (dr * dr + di * di);
            }
        }

        // Copy inputs: the editor can mutate an existing ToneCurve in place.
        internal sealed class Curve
        {
            public readonly double[] Hz, Db, Values = new double[Samples + 1], AtBand = new double[8];
            public double Extent;
            readonly double[] q;
            readonly Band[] bands = new Band[8];
            readonly int count;

            public Curve(ToneCurve src)
            {
                Hz = (double[])src.hz.Clone();
                Db = (double[])src.db.Clone();
                q = (double[])src.q.Clone();
                for (int i = 0; i < 8; ++i)
                    if (Math.Abs(Db[i]) >= .05) bands[count++] = new Band(i, Hz[i], Db[i], q[i]);
                for (int i = 0; i <= Samples; ++i)
                    Values[i] = Response(20 * Math.Pow(1000, (double)i / Samples));
                for (int i = 0; i < 8; ++i) AtBand[i] = Response(Hz[i]);
            }

            double Response(double hz)
            {
                double sin = Math.Sin(hz * Rad), cos = Math.Cos(hz * Rad), power = 1;
                for (int i = 0; i < count; ++i) power *= bands[i].Power(cos, sin);
                double db = 10 * Math.Log10(power);
                Extent = Math.Max(Extent, Math.Abs(db));
                return db;
            }

            public bool Matches(ToneCurve src)
            {
                if (src == null) return false;
                for (int i = 0; i < 8; ++i)
                    if (Hz[i] != src.hz[i] || Db[i] != src.db[i] || q[i] != src.q[i]) return false;
                return true;
            }
        }

        public void Update(ToneCurve curve, ToneCurve overlay, int selected)
        {
            if (curve == null || selected < 0 || selected >= 8) selected = -1;
            bool sameMain = main == null ? curve == null : main.Matches(curve);
            bool sameScene = scene == null ? overlay == null : scene.Matches(overlay);
            if (sameMain && sameScene && active == selected) return;
            if (!sameMain) main = curve == null ? null : new Curve(curve);
            if (!sameScene) scene = overlay == null ? null : new Curve(overlay);
            active = selected;
            if (drag != -1 && drag != active) ReleaseMouseCapture();
            Focusable = IsHitTestVisible = active >= 0;
            if (active < 0) Hover(-1);
            Rescale();
        }

        void Rescale()
        {
            // Never move the vertical scale under the user's pointer.
            if (drag < 0)
                range = Math.Max(8, 4 * Math.Ceiling(Math.Max(main?.Extent ?? 0, scene?.Extent ?? 0) / 4));
            InvalidateVisual();
        }

        static double X(Rect r, double hz) => r.Left + r.Width * Math.Log10(hz / 20) / 3;
        double Y(Rect r, double db) => r.Top + r.Height * (.5 - db / (2 * range));
        Point Knob(Rect r, int i) => new Point(X(r, main.Hz[i]), Y(r, main.Db[i]));

        static StreamGeometry Shape(Rect r, double range, Curve curve)
        {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                path.BeginFigure(r.BottomLeft, true, false);
                for (int i = 0; i <= Samples; ++i)
                {
                    double y = r.Top + r.Height * (.5 - curve.Values[i] / (2 * range));
                    path.LineTo(new Point(r.Left + r.Width * i / Samples, y), i > 0, true);
                }
                path.LineTo(r.BottomRight, false, false);
            }
            geometry.Freeze();
            return geometry;
        }

        FormattedText Label(string text) => new FormattedText(text, CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, Face, 11.5, Text, VisualTreeHelper.GetDpi(this).PixelsPerDip);

        protected override void OnRender(DrawingContext dc)
        {
            if (main == null || ActualWidth < 100 || ActualHeight < 65) return;
            var r = Area;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            foreach (int hz in Ticks)
            {
                double x = X(r, hz);
                dc.DrawLine(Grid, new Point(x, r.Top), new Point(x, r.Bottom));
                var label = Label(hz < 1000 ? hz.ToString() : (hz / 1000) + "k");
                dc.DrawText(label, new Point(x - label.Width / 2, r.Bottom + 5));
            }
            for (int i = -2; i <= 2; ++i)
            {
                double db = i * range / 2, y = Y(r, db);
                dc.DrawLine(i == 0 ? Zero : Grid, new Point(r.Left, y), new Point(r.Right, y));
                var label = Label(db == 0 ? "0 dB" : db.ToString("+0;-0", CultureInfo.InvariantCulture));
                dc.DrawText(label, new Point(r.Left - label.Width - 7, y - label.Height / 2));
            }
            dc.PushClip(new RectangleGeometry(new Rect(r.Left - 1, r.Top - 2, r.Width + 2, r.Height + 4)));
            dc.DrawGeometry(Shade, Trace, Shape(r, range, main));
            if (scene != null) dc.DrawGeometry(null, Scene, Shape(r, range, scene));
            dc.Pop();
            for (int i = 0; i < 8; ++i)
                if (i != active) DrawPoint(dc, r, i);
            if (active >= 0) DrawPoint(dc, r, active);
        }

        void DrawPoint(DrawingContext dc, Rect r, int i)
        {
            var p = Knob(r, i);
            var onCurve = new Point(p.X, Y(r, main.AtBand[i]));
            if (active < 0)
            {
                dc.DrawEllipse(Accent, null, onCurve, 2.6, 2.6);
                return;
            }
            if (Math.Abs(p.Y - onCurve.Y) > 6)
            {
                dc.DrawLine(Lead, p, onCurve);
                dc.DrawEllipse(Accent, null, onCurve, 2.3, 2.3);
            }
            if (i == active || i == hover) dc.DrawEllipse(Halo, null, p, 10, 10);
            if (i == active) dc.DrawEllipse(Accent, White, p, 5.3, 5.3);
            else dc.DrawEllipse(Handle, Rim, p, 4.4, 4.4);
        }

        int Hit(Point p)
        {
            if (active < 0) return -1;
            int best = -1;
            double distance = 13 * 13;
            var r = Area;
            for (int i = 0; i < 8; ++i)
            {
                double d = (p - Knob(r, i)).LengthSquared;
                if (d < distance || (i == active && d == distance)) { best = i; distance = d; }
            }
            return best;
        }

        void Hover(int i)
        {
            if (hover == i) return;
            hover = i;
            wheel = 0;
            Cursor = i < 0 ? null : Cursors.SizeNS;
            InvalidateVisual();
        }

        void Select(int i)
        {
            active = i;
            InvalidateVisual();
            Selected?.Invoke(i);
        }

        void Edit(double db)
        {
            db = Math.Max(-8, Math.Min(8, Math.Round(db, 1, MidpointRounding.AwayFromZero)));
            if (active < 0 || db == (drag >= 0 ? lastDb : main.Db[active])) return;
            lastDb = db;
            Edited?.Invoke(active, db);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            var p = e.GetPosition(this);
            int i = Hit(p);
            if (i < 0) return;
            e.Handled = true;
            Focus();
            Select(i);
            if (active != i || !CaptureMouse()) return;
            drag = i;
            startY = p.Y;
            startDb = lastDb = main.Db[i];
            Hover(i);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var p = e.GetPosition(this);
            if (drag < 0) Hover(Hit(p));
            else if (e.LeftButton == MouseButtonState.Pressed)
                Edit(startDb + (startY - p.Y) * 2 * range / Area.Height);
            else ReleaseMouseCapture();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (drag < 0) return;
            e.Handled = true;
            ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            drag = -1;
            Rescale();
            Hover(Hit(e.GetPosition(this)));
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            if (drag < 0) Hover(-1);
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            if (active < 0 || drag >= 0) return;
            int i = Hit(e.GetPosition(this));
            if (i < 0 && !IsKeyboardFocused) return;
            if (i >= 0 && i != active) Select(i);
            if (active < 0) return;
            e.Handled = true;
            wheel += e.Delta;
            int ticks = wheel / 120;
            wheel %= 120;
            if (ticks != 0) Edit(main.Db[active] + ticks * .1);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (active < 0 || drag >= 0) return;
            switch (e.Key)
            {
                case Key.Left: Select(Math.Max(0, active - 1)); break;
                case Key.Right: Select(Math.Min(7, active + 1)); break;
                case Key.Up: Edit(main.Db[active] + .1); break;
                case Key.Down: Edit(main.Db[active] - .1); break;
                default: return;
            }
            e.Handled = true;
        }
    }
}
