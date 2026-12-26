using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Aeris
{
    // All coordinates outside WPF are physical pixels, including negative
    // origins on monitors to the left or above the primary screen.
    internal static class OrbitScreen
    {
        [StructLayout(LayoutKind.Sequential)] struct PointPx { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct RectPx { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct Monitor
        {
            public int Size;
            public RectPx Bounds, Work;
            public uint Flags;
        }

        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetCursorPos(out PointPx pos);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(PointPx pt, int flags);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr h, ref Monitor info);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int size);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RectPx rect);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int index, int value);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, int flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr h, int type, out uint x, out uint y);

        static bool Work(IntPtr monitor, out Monitor info)
        {
            info = new Monitor { Size = Marshal.SizeOf(typeof(Monitor)) };
            return GetMonitorInfo(monitor, ref info);
        }

        internal static bool Quiet()
        {
            if (SHQueryUserNotificationState(out int state) != 0 || (state != 5 && state != 7)) return true;
            var window = GetForegroundWindow();
            if (window == IntPtr.Zero) return false;
            var name = new StringBuilder(128);
            GetClassName(window, name, name.Capacity);
            switch (name.ToString())
            {
                case "Progman": case "WorkerW": case "Shell_TrayWnd": case "Shell_SecondaryTrayWnd": return false;
            }
            if (!GetWindowRect(window, out var r) || !Work(MonitorFromWindow(window, 2), out var m)) return true;
            var b = m.Bounds;
            return r.Left <= b.Left && r.Right >= b.Right && r.Top <= b.Top && r.Bottom >= b.Bottom;
        }

        internal static void Attach(Window window, FrameworkElement body, Action reposition, Func<Point, bool> interactive)
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            const int noActivate = 0x08000000, toolWindow = 0x80;
            SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) | noActivate | toolWindow);
            if ((GetWindowLong(hwnd, -20) & noActivate) == 0) throw new InvalidOperationException();
            HwndSource.FromHwnd(hwnd).AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg == 0x21) { handled = true; return new IntPtr(3); } // WM_MOUSEACTIVATE / MA_NOACTIVATE
                // Shadows and the outer corners must not swallow clicks.
                if (msg == 0x84 && body.IsLoaded && GetCursorPos(out var pt))
                {
                    var local = body.PointFromScreen(new Point(pt.X, pt.Y));
                    if (!interactive(local)) { handled = true; return new IntPtr(-1); }
                }
                if (msg == 0x02E0 || msg == 0x7E || msg == 0x1A)
                    window.Dispatcher.BeginInvoke(reposition, DispatcherPriority.Loaded);
                return IntPtr.Zero;
            });
        }

        internal static IntPtr SelectMonitor(bool automatic) =>
            !automatic && GetCursorPos(out var pt) ? MonitorFromPoint(pt, 2) : MonitorFromWindow(GetForegroundWindow(), 2);

        internal static Point Origin(Rect work, double scale, double width, double pad, bool docked = false)
        {
            var x = work.Left + (work.Width - width * scale) / 2;
            return new Point(Math.Round(x), Math.Round(work.Top + ((docked ? 0 : 18) - pad) * scale));
        }

        internal static void Place(Window window, ref IntPtr monitor, double pad, bool docked)
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (!Work(monitor, out var m))
            {
                monitor = MonitorFromWindow(hwnd, 2);
                if (!Work(monitor, out m)) return;
            }
            var r = m.Work;
            double scale = GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi / 96d : 1;
            var pos = Origin(new Rect(r.Left, r.Top, r.Right-r.Left, r.Bottom-r.Top), scale, window.Width, pad, docked);
            SetWindowPos(hwnd, IntPtr.Zero, (int)pos.X, (int)pos.Y, 0, 0, 0x15); // no resize, z-order change or focus
        }
    }
}
