using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Aeris
{
    internal static class TransportTest
    {
        const string Log = "TransportTest.log";

        static Point Center(Grid body, string name)
        {
            var button = (Button)body.FindName(name);
            if (button == null || button.ActualWidth <= 0 || button.ActualHeight <= 0)
                throw new InvalidOperationException("Transport button missing or not arranged: " + name);
            return button.TranslatePoint(new Point(button.ActualWidth/2, button.ActualHeight/2), body);
        }

        static void Record(string format, params object[] args) =>
            File.AppendAllText(Log, string.Format(CultureInfo.InvariantCulture, format, args) + Environment.NewLine);

        internal static void Verify(Grid body, bool playing)
        {
            if (playing) File.WriteAllText(Log, "");
            body.UpdateLayout();
            var left = Center(body, "Previous");
            var center = Center(body, "Toggle");
            var right = Center(body, "Next");
            var icon = playing ? "pause" : "play";
            double gap1 = center.X-left.X, gap2 = right.X-center.X;
            Record("{0} DIP centers ({1:F3},{2:F3}) ({3:F3},{4:F3}) ({5:F3},{6:F3}), pitch {7:F3}/{8:F3}",
                   icon, left.X, left.Y, center.X, center.Y, right.X, right.Y, gap1, gap2);
            if (!(gap1 > 0 && Math.Abs(gap1-gap2) < .01 &&
                Math.Abs(center.Y-left.Y) < .01 && Math.Abs(center.Y-right.Y) < .01))
                throw new InvalidOperationException("Transport buttons must share a baseline and pitch.");

            var mark = (FrameworkElement)body.FindName("Play");
            if (!(mark.RenderTransform is ScaleTransform) || mark.RenderTransformOrigin != new Point(.5,.5) ||
                (mark.TranslatePoint(new Point(mark.ActualWidth/2,mark.ActualHeight/2),body)-center).Length > .01)
                throw new InvalidOperationException("Transport feedback must scale about the button center.");

            bool passed = true;
            foreach (double scale in new[] { 1d, 1.25, 1.5, 2d })
            {
                // Render the assembled panel at its true fractional pixel phase.
                // A separately centered button could conceal a layout offset.
                int w = (int)Math.Ceiling(body.ActualWidth*scale);
                int h = (int)Math.Ceiling(body.ActualHeight*scale);
                var bitmap = new RenderTargetBitmap(w, h, 96*scale, 96*scale, PixelFormats.Pbgra32);
                bitmap.Render(body);
                var corners = new byte[4];
                foreach (int x in new[] { 1, w-2 })
                foreach (int y in new[] { 1, h-2 })
                {
                    bitmap.CopyPixels(new Int32Rect(x,y,1,1), corners, 4, 0);
                    if (corners[3] != 0) throw new InvalidOperationException("Opaque flyout corner.");
                }
                // Read the composite, not just the ellipse's own layout.
                // A negative margin used to cut off 3 DIP of the left arc.
                var signal = (FrameworkElement)body.FindName("PlaybackState");
                var origin = signal.TranslatePoint(new Point(18,18),body);
                int Blue(double offset)
                {
                    int px = (int)Math.Floor((origin.X + offset)*scale);
                    int py = (int)Math.Floor(origin.Y*scale);
                    bitmap.CopyPixels(new Int32Rect(px,py,1,1), corners, 4, 0);
                    return corners[0];
                }
                int west = Blue(-16.5) - Blue(-20), east = Blue(16.5) - Blue(20);
                Record("{0} {1:F0}% badge left +{2} right +{3}", icon, scale*100, west, east);
                if (west < 8 || east < 8 || Math.Abs(west-east)>4)
                    throw new InvalidOperationException("Playback indicator clipped.");
                var rect = new Int32Rect((int)Math.Floor((center.X-10)*scale),
                    (int)Math.Floor((center.Y-10)*scale), (int)(20*scale), (int)(20*scale));
                var pixels = new byte[rect.Width*rect.Height*4];
                bitmap.CopyPixels(rect, pixels, rect.Width*4, 0);
                double mass=0, momentX=0, momentY=0, middle=0;
                int samples=0;
                for (int y=0; y<rect.Height; ++y)
                for (int x=0; x<rect.Width; ++x)
                {
                    // The whole gradient and hover tint have B=255, the icon B=58.
                    // Measure only blue coverage so the gradient cannot bias the centroid.
                    int i = 4*(y*rect.Width+x);
                    double coverage = Math.Max(0, Math.Min(1, (pixels[i+3]-pixels[i])/197d));
                    double dx = (rect.X+x+.5)/scale-center.X;
                    double dy = (rect.Y+y+.5)/scale-center.Y;
                    mass += coverage;
                    momentX += dx*coverage;
                    momentY += dy*coverage;
                    if (Math.Abs(dx)<=1 && Math.Abs(dy)<=1) { middle+=coverage; ++samples; }
                }
                double offsetX=momentX/mass, offsetY=momentY/mass, ink=mass/(scale*scale);
                double fill=middle/samples;
                bool ok = ink>25 && ink<200 && (playing ? fill<.15 : fill>.65) &&
                    Math.Abs(offsetX)<.35 && Math.Abs(offsetY)<.35;
                Record("{0} {1:F0}% dx={2:F3} dy={3:F3} DIP, ink={4:F2} DIP^2, center={5:F3}, {6}",
                       icon, scale*100, offsetX, offsetY, ink, fill, ok ? "PASS" : "FAIL");
                passed &= ok;
            }
            if (!passed) throw new InvalidOperationException("Misaligned or missing "+icon+" icon. See "+Log);
        }
    }
}
