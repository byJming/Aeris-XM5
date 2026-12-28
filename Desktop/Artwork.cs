using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Aeris
{
    static class Artwork
    {
        public static Brush Brush(string hex)
        {
            var result = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            result.Freeze();
            return result;
        }

        public static ImageSource Mark()
        {
            var shapes = new DrawingGroup();
            using (var c = shapes.Open())
            {
                var pen = new Pen(Brush("#B7B0FF"), 3.1)
                { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                var heights = new double[] { 3.5, 8, 12, 7, 3.2 };
                for (int i = 0; i < heights.Length; ++i)
                    c.DrawLine(pen, new Point(2 + i*5.8, 14 - heights[i]), new Point(2 + i*5.8, 14 + heights[i]));
            }
            var image = new DrawingImage(shapes);
            image.Freeze();
            return image;
        }

        // Decode the same embedded illustration at a lower resolution in the flyout.
        public static ImageSource Headset(int height = 640)
        {
            using (var stream = typeof(Artwork).Assembly.GetManifestResourceStream("Headphones"))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelHeight = height;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }

        // Static album illustration. The record is not an audio meter.
        public static ImageSource Record(bool expanded=false)
        {
            var drawing=new DrawingGroup();
            var box=expanded?new Rect(0,-71,419,360):new Rect(0,0,419,222);
            using(var c=drawing.Open()){
                c.DrawRectangle(Brushes.Transparent,null,box);
                c.PushClip(new RectangleGeometry(box,22,22));
                var center=new Point(241,121);
                var halo=new RadialGradientBrush(Color.FromRgb(113,95,194),Color.FromArgb(0,113,95,194));
                c.DrawEllipse(halo,null,center,235,200);
                c.PushTransform(new RotateTransform(-21,center.X,center.Y));
                c.PushTransform(new ScaleTransform(1,.77,center.X,center.Y));
                void Ring(double radius,string color,double width=1){
                    c.DrawEllipse(null,new Pen(Brush(color),width),center,radius,radius);
                }
                for(int i=0;i<6;i++)Ring(165+i*11,"#20E4DBFF",.8);
                c.DrawEllipse(Brush("#111021"),new Pen(Brush("#6A8E8CDB"),2),new Point(239,127),149,149);
                var vinyl=new LinearGradientBrush{StartPoint=new Point(.1,0),EndPoint=new Point(.88,1)};
                string[] tones={"#101222","#1F2032","#53516F","#242339","#121323","#25283F","#373950","#141525","#121427"};
                for(int i=0;i<tones.Length;i++)vinyl.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(tones[i]),i/8d));
                c.DrawEllipse(vinyl,new Pen(Brush("#ABADACDC"),1.2),center,149,149);
                c.PushClip(new EllipseGeometry(center,148,148));
                // Soft specular stripes across the grooves.
                for(int i=0;i<2;i++){
                    c.PushTransform(new RotateTransform(i*180+9,center.X,center.Y));
                    for(int n=-27;n<27;n++){
                        double a=n*Math.PI/180;
                        var pen=new Pen(new SolidColorBrush(Color.FromArgb((byte)(20*Math.Pow(Math.Cos(a*3.2),2)),176,187,255)),4.2);
                        c.DrawLine(pen,center,new Point(center.X+154*Math.Sin(a),center.Y-154*Math.Cos(a)));
                    }
                    c.Pop();
                }
                for(int i=0;i<50;i++)Ring(59+1.74*i,i%10==0?"#86B7BBDD":"#35BDBCD7",i%10==0?1.2:.75);
                Ring(57,"#B50B0D20",3);Ring(146,"#92070717",2);
                var label=new LinearGradientBrush(Color.FromRgb(210,200,255),Color.FromRgb(127,111,236),68);
                c.DrawEllipse(label,null,center,51,51);
                Ring(44,"#8BEBEAFF");Ring(20,"#42ECE9FF");
                c.DrawEllipse(Brush("#131522"),new Pen(Brush("#F5EBFF"),1.1),center,5,5);
                c.DrawImage(Mark(),new Rect(227,142,28,16));
                c.Pop();c.Pop();c.Pop();
                // Aurora lines echo the headphone screen.
                c.PushOpacity(.85);
                for(int i=0;i<25;i++){
                    var curve=new StreamGeometry();
                    using(var g=curve.Open()){
                        g.BeginFigure(new Point(0,184-i*.6),false,false);
                        g.BezierTo(new Point(100,95+i*4),new Point(116,248-i*3),new Point(250,184+i*1.8),true,false);
                        g.BezierTo(new Point(330,145+i*3.5),new Point(333,75+i*4.1),new Point(444,93+i*.4),true,false);
                    }
                    var ink=new LinearGradientBrush();
                    ink.StartPoint=new Point(0,0);ink.EndPoint=new Point(1,0);
                    ink.GradientStops.Add(new GradientStop(Color.FromArgb(0,195,176,255),0));
                    ink.GradientStops.Add(new GradientStop(Color.FromArgb(146,197,178,255),.3));
                    ink.GradientStops.Add(new GradientStop(Color.FromArgb(195,140,233,219),.78));
                    ink.GradientStops.Add(new GradientStop(Color.FromArgb(75,201,189,254),1));
                    ink.Opacity=.3+.7*(i/24d);
                    c.DrawGeometry(null,new Pen(ink,1.05),curve);
                }
                c.Pop();c.Pop();
            }
            var image=new DrawingImage(drawing);
            image.Freeze();
            return image;
        }

        public static ImageSource Ribbon()
        {
            var shapes = new DrawingGroup();
            using (var c = shapes.Open())
            {
                var bounds = new Rect(0, 0, 432, 162);
                c.DrawRectangle(Brushes.Transparent, null, bounds);
                c.PushClip(new RectangleGeometry(bounds, 20, 20));
                for (int band = 0; band < 2; ++band)
                for (int n = 0; n < 43; ++n)
                {
                    double t = n / 42.0;
                    var geom = new StreamGeometry();
                    using (var g = geom.Open())
                    {
                        if (band == 0)
                        {
                            g.BeginFigure(new Point(140, 83-23*t), false, false);
                            g.BezierTo(new Point(230, 26+70*t), new Point(260, 192-124*t), new Point(322, 79+8*t),true,true);
                            g.BezierTo(new Point(375, -16+66*t), new Point(402, 17+132*t), new Point(465, 112-23*t),true,true);
                        }
                        else
                        {
                            g.BeginFigure(new Point(172, 63+61*t), false, false);
                            g.BezierTo(new Point(261, 157-19*t),new Point(239, 10+76*t),new Point(323, 76+14*t),true,true);
                            g.BezierTo(new Point(399, 134+20*t),new Point(420, 132-93*t),new Point(452, 74-25*t),true,true);
                        }
                    }
                    geom.Freeze();
                    var grad = new LinearGradientBrush { StartPoint = new Point(0,0), EndPoint = new Point(1,0) };
                    grad.GradientStops.Add(new GradientStop(Color.FromArgb(0,144,141,255),0));
                    grad.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(band==1?70:112),136,131,255),.36));
                    grad.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(band==1?120:160),201,193,255),.65));
                    grad.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(band==1?80:120),138,109,255),1));
                    grad.Opacity = (band==0 ? .82 : .6) * (.55+.45*Math.Cos(t*4.3));
                    c.DrawGeometry(null,new Pen(grad, n==0?1.5:.95), geom);
                }
                c.Pop();
            }
            var image = new DrawingImage(shapes);
            image.Freeze();
            return image;
        }
    }
}
