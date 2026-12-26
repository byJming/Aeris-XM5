using System;

namespace Aeris
{
    // Pure geometry, timing and raster checks. Never move or hook the pointer.
    internal static class EdgeTest
    {
        static void Expect(bool condition, string what)
        {
            if (!condition) throw new InvalidOperationException("Edge: " + what);
        }

        internal static void Verify()
        {
            var a = new IntPtr(1);
            var b = new IntPtr(2);
            var dwell = new OrbitEdge.Dwell();
            bool At(int ms, double x, double y=0, bool down=false) => dwell.Sample(a,x,y,down,ms);
            Expect(OrbitEdge.Contains(-55,9,false) && !OrbitEdge.Contains(56,0,false) &&
                   !OrbitEdge.Contains(0,10,false) && !OrbitEdge.Contains(0,-1,true) &&
                   OrbitEdge.Contains(149,80,true) && !OrbitEdge.Contains(0,81,true), "bounds");
            Expect(!At(0,0) && !At(300,0), "parked on start");
            Expect(!At(400,100) && !At(510,-49) && !At(620,0) && !At(730,49), "sweeping across");
            Expect(!At(840,0,4) && !At(950,1,2) && At(1060,2), "settled at edge");
            Expect(!At(1170,2) && !At(1280,57) && !At(1390,0) && !At(1610,0), "retrigger");
            Expect(!At(1720,0,40) && !At(1830,0) && !At(1940,0,0,true) && !At(2160,0), "drag release");
            Expect(!At(2270,0,60) && !At(2380,0) && !dwell.Sample(b,0,0,false,2600), "monitor changed");
            Expect(!At(2710,0) && !At(3400,0) && At(3620,0), "stalled dispatcher");
            dwell.Reset();
            Expect(!At(3900,0) && !At(4120,0), "parked after rearm");
            foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
            {
                int w=(int)Math.Round(66*scale), h=(int)Math.Ceiling(5*scale);
                var pixels = OrbitEdge.Pixels(w,h,scale);
                Expect(pixels[(h-1)*w]==0 && (pixels[(h/2)*w+w/2]&255)>100, "corners and line");
                for (int i=0; i<pixels.Length; ++i)
                {
                    int p=pixels[i], alpha=(p>>24)&255;
                    Expect(((p>>16)&255)<=alpha && ((p>>8)&255)<=alpha && (p&255)<=alpha &&
                           pixels[i/w*w+w-1-i%w]==p, "premultiplied symmetric pixels");
                }
            }
        }
    }
}
