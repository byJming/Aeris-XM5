using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Aeris
{
    // Only armed by the host for a connected XM5. A click-through strip
    // cannot receive mouse moves. Sample the pointer without a global hook.
    internal sealed class OrbitEdge : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct XY { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct Info { public int Size; public Rect Bounds, Work; public int Flags; }
        [StructLayout(LayoutKind.Sequential)] struct BitmapHeader
        {
            public int Size, Width, Height;
            public ushort Planes, Bits;
            public int Compression, Bytes, XResolution, YResolution, Colors, Important;
        }
        delegate bool Visit(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, Visit visit, IntPtr data);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr h, ref Info info);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr h, int kind, out uint x, out uint y);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out XY point);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(XY point, int flags);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex, string cls,
            string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr arg);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, int flags);
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref XY pos,
            ref XY size, IntPtr src, ref XY origin, uint key, ref uint blend, uint flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader header,
            int usage, out IntPtr bits, IntPtr section, int offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr bitmap);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

        sealed class Strip
        {
            internal IntPtr Monitor, Window;
            internal int X, Y;
            internal double Scale;
            internal bool Found;
        }

        readonly List<Strip> strips = new List<Strip>();
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        readonly Action<IntPtr> show;
        readonly Dwell dwell = new Dwell();
        bool started, suspended, disposed, quiet;
        int ticks;
        IntPtr foreground;

        internal OrbitEdge(Action<IntPtr> show)
        {
            this.show = show;
            timer.Tick += Tick;
        }

        internal void Start()
        {
            if (started || disposed) return;
            started = true;
            if (!suspended) Resume();
        }

        internal void Suspend(bool hidden)
        {
            if (disposed || suspended == hidden) return;
            suspended = hidden;
            if (!started) return;
            if (hidden) { timer.Stop(); Clear(); }
            else Resume();
        }

        void Resume()
        {
            ticks = 0;
            timer.Start();
            Tick(null, EventArgs.Empty);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            timer.Stop();
            timer.Tick -= Tick;
            Clear();
        }

        void Clear()
        {
            foreach (var strip in strips) DestroyWindow(strip.Window);
            strips.Clear();
            dwell.Reset();
        }

        static bool Anchor(IntPtr monitor, out int x, out int y, out double scale)
        {
            var info = new Info { Size = Marshal.SizeOf(typeof(Info)) };
            bool ok = GetMonitorInfo(monitor, ref info);
            x = (info.Work.Left + info.Work.Right) / 2;
            y = info.Work.Top;
            scale = ok && GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 && dpi > 0 ? dpi / 96d : 1;
            return ok;
        }

        internal static bool Contains(double dx, double dy, bool relaxed) =>
            dy >= 0 && dy <= (relaxed ? 80 : 9) && Math.Abs(dx) <= (relaxed ? 150 : 55);

        internal static bool Near(IntPtr monitor, bool relaxed) =>
            monitor != IntPtr.Zero && GetCursorPos(out var p) && MonitorFromPoint(p, 0) == monitor &&
            Anchor(monitor, out var x, out var y, out var s) && Contains((p.X-x)/s, (p.Y-y)/s, relaxed);

        // Do not reopen under a parked pointer. Require a deliberate pause
        // after entering, never trigger while dragging or crossing the strip.
        internal sealed class Dwell
        {
            bool armed;
            IntPtr candidate;
            int since;
            double x, y;

            internal void Reset() { armed = false; candidate = IntPtr.Zero; }

            internal bool Sample(IntPtr monitor, double dx, double dy, bool pressed, int now)
            {
                if (monitor == IntPtr.Zero || !Contains(dx, dy, false))
                {
                    candidate = IntPtr.Zero;
                    if (monitor == IntPtr.Zero || Math.Abs(dx) > 65 || dy > 15 || dy < 0) armed = true;
                    return false;
                }
                if (pressed) Reset();
                if (!armed) return false;
                int elapsed = unchecked(now - since);
                if (monitor != candidate || Math.Abs(dx-x) > 6 || Math.Abs(dy-y) > 5 || elapsed > 480)
                {
                    candidate = monitor;
                    since = now;
                    x = dx; y = dy;
                    return false;
                }
                if (elapsed < 190) return false;
                Reset();
                return true;
            }
        }

        void Tick(object sender, EventArgs args)
        {
            if (disposed || suspended) return;
            var active = GetForegroundWindow();
            if (ticks++ % 8 == 0 || active != foreground)
            {
                foreground = active;
                quiet = OrbitScreen.Quiet();
                if (quiet) Clear();
                else
                {
                    foreach (var strip in strips) strip.Found = false;
                    EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, CheckMonitor, IntPtr.Zero);
                    for (int i = strips.Count-1; i >= 0; i--)
                        if (!strips[i].Found) { DestroyWindow(strips[i].Window); strips.RemoveAt(i); }
                }
            }
            if (quiet || !GetCursorPos(out var p)) { dwell.Reset(); return; }
            var monitor = MonitorFromPoint(p, 0);
            foreach (var strip in strips)
            {
                if (strip.Monitor != monitor) continue;
                double dx = (p.X-strip.X)/strip.Scale, dy = (p.Y-strip.Y)/strip.Scale;
                bool pressed = Contains(dx, dy, false) &&
                    (GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0 || GetAsyncKeyState(4) < 0 ||
                     GetAsyncKeyState(5) < 0 || GetAsyncKeyState(6) < 0);
                if (dwell.Sample(monitor, dx, dy, pressed, Environment.TickCount) && !OrbitScreen.Quiet())
                    show(monitor);
                return;
            }
            dwell.Reset();
        }

        bool CheckMonitor(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data)
        {
            if (!Anchor(monitor, out var x, out var y, out var scale)) return true;
            foreach (var strip in strips)
                if (strip.Monitor == monitor && strip.X == x && strip.Y == y && strip.Scale == scale)
                { strip.Found = true; return true; }
            var window = CreateStrip(x, y, scale);
            if (window != IntPtr.Zero)
                strips.Add(new Strip { Monitor = monitor, X = x, Y = y, Scale = scale, Window = window, Found = true });
            return true;
        }

        // Premultiplied BGRA, with rounded lower corners and an icy highlight.
        // Rasterize once per monitor and only rebuild on a work area/DPI change.
        internal static int[] Pixels(int width, int height, double scale)
        {
            var pixels = new int[width*height];
            double Clamp(double value) => Math.Max(0, Math.Min(1, value));
            for (int j=0; j<height; j++)
            for (int i=0; i<width; i++)
            {
                double x = Math.Abs((i+.5-width/2d)/scale), y = (j+.5)/scale;
                double u = Math.Max(0, x-28), v = Math.Max(0, x-18), t = y-2.15;
                double alpha = Clamp(.5 + scale*(5-Math.Sqrt(u*u+y*y))) * .91;
                double line = Clamp(.5 + scale*(.85-Math.Sqrt(v*v+t*t))) * (1-.4*Clamp(x/19));
                int Channel(double value) => (int)Math.Round(value*alpha);
                pixels[j*width+i] = Channel(255)<<24 | Channel(15+165*line)<<16 |
                                    Channel(28+201*line)<<8 | Channel(45+210*line);
            }
            return pixels;
        }

        static IntPtr CreateStrip(int x, int y, double scale)
        {
            int w = (int)Math.Round(66*scale), h = (int)Math.Ceiling(5*scale);
            var header = new BitmapHeader { Size=40, Width=w, Height=-h, Planes=1, Bits=32 };
            var dc = CreateCompatibleDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) return IntPtr.Zero;
            var bitmap = CreateDIBSection(dc, ref header, 0, out var bits, IntPtr.Zero, 0);
            var old = IntPtr.Zero;
            try
            {
                if (bitmap == IntPtr.Zero) return IntPtr.Zero;
                Marshal.Copy(Pixels(w,h,scale),0,bits,w*h);
                old = SelectObject(dc,bitmap);
                var pos = new XY { X=x-w/2, Y=y };
                var size = new XY { X=w, Y=h };
                var origin = new XY();
                // LAYERED | TRANSPARENT | NOACTIVATE | TOOLWINDOW | TOPMOST
                var hwnd = CreateWindowEx(0x080800A8, "STATIC", "Aeris", 0x88000000, pos.X,pos.Y,w,h,
                                          IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
                if (hwnd == IntPtr.Zero) return IntPtr.Zero;
                uint blend = 0x01ff0000; // AC_SRC_ALPHA, constant opacity 255
                if (!UpdateLayeredWindow(hwnd,IntPtr.Zero,ref pos,ref size,dc,ref origin,0,ref blend,2))
                { DestroyWindow(hwnd); return IntPtr.Zero; }
                // A hidden background launch can override the first ShowWindow call.
                if (!SetWindowPos(hwnd,new IntPtr(-1),0,0,0,0,0x53)) // SHOWWINDOW, NOACTIVATE, NOMOVE, NOSIZE
                { DestroyWindow(hwnd); return IntPtr.Zero; }
                return hwnd;
            }
            finally
            {
                if (old != IntPtr.Zero) SelectObject(dc,old);
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                DeleteDC(dc);
            }
        }
    }
}
