using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Aeris
{
    // A per-pixel layered WPF window includes its transparent shadow margin.
    // Give DWM only the inside of the pill on a disabled surface underneath.
    // Never sample the desktop. Fall back to the same tinted face on failure.
    internal sealed class OrbitGlass : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct Margins { public int Left, Right, Top, Bottom; }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Margins margins);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int x, int y, int right, int bottom, int width, int height);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr region, bool redraw);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, int flags);
        HwndSource surface;

        internal static bool Enabled()
        {
            if (SystemParameters.HighContrast || SystemParameters.PowerLineStatus == PowerLineStatus.Offline ||
                SystemParameters.IsRemoteSession) return false;
            try
            {
                return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                                         "EnableTransparency", 1) is int value && value == 1;
            }
            catch (Exception) { return false; }
        }

        internal bool Prepare()
        {
            var options = new HwndSourceParameters("Aeris", 1, 1)
            {
                WindowStyle = unchecked((int)0x88000000), // WS_POPUP | WS_DISABLED, initially hidden
                ExtendedWindowStyle = 0x080000A8 // NOACTIVATE | TOOLWINDOW | TRANSPARENT | TOPMOST
            };
            surface = new HwndSource(options);
            surface.CompositionTarget.BackgroundColor = Colors.Transparent;
            var hwnd = surface.Handle;
            var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            int dark = 1, transient = 3;
            DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
            return DwmExtendFrameIntoClientArea(hwnd, ref margins) == 0 &&
                   DwmSetWindowAttribute(hwnd, 38, ref transient, 4) == 0;
        }

        internal bool Place(Window front, FrameworkElement body)
        {
            if (surface == null && !Prepare()) return false;
            var start = body.PointToScreen(new Point(1,1));
            var end = body.PointToScreen(new Point(body.ActualWidth - 1, body.ActualHeight - 1));
            int width = (int)Math.Round(end.X-start.X), height = (int)Math.Round(end.Y-start.Y);
            int diameter = (int)Math.Round(86 * VisualTreeHelper.GetDpi(body).DpiScaleX);
            var region = CreateRoundRectRgn(0, 0, width+1, height+1, diameter, diameter);
            if (region == IntPtr.Zero) return false;
            if (SetWindowRgn(surface.Handle, region, true) == 0) { DeleteObject(region); return false; }
            // Windows owns the region after SetWindowRgn succeeds.
            return SetWindowPos(surface.Handle, new WindowInteropHelper(front).Handle, (int)Math.Round(start.X),
                                (int)Math.Round(start.Y), width, height, 0x250);
        }

        public void Dispose()
        {
            surface?.Dispose();
            surface = null;
        }
    }
}
