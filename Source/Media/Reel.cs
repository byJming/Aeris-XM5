using System;
using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;

namespace Aeris
{
    internal static class Reel
    {
        [STAThread]
        static int Main(string[] args)
        {
            try {
                var view = new OrbitWindow(false,false,(_, __) => { throw new InvalidOperationException("Demo is offline"); });
                view.Export(args[0]=="cover");
                return 0;
            } catch(Exception e){File.WriteAllText("reel-error.txt",e.ToString());return 1;}
        }
    }
    internal sealed partial class OrbitWindow
    {
        const int W=728, H=274;
        static Color Ink(string value) => (Color)ColorConverter.ConvertFromString(value);
        static SolidColorBrush Solid(string value) => new SolidColorBrush(Ink(value));
        static LinearGradientBrush Fill(double a,double b,double c,double d, params string[] colors) {
            var brush=new LinearGradientBrush {StartPoint=new Point(a,b),EndPoint=new Point(c,d)};
            for(int i=0;i<colors.Length;i++)
                brush.GradientStops.Add(new GradientStop(Ink(colors[i]),i/(colors.Length-1d)));
            return brush;
        }
        static Point Lerp(Point a, Point b, double t) => a+(b-a)*t;
        // A family of cubic paths sharing a point of inflection with the Aeris wave.
        static void Fabric(DrawingContext dc, Point[] a,Point[] b,Brush ink,double width,int n) {
            for(int i=0;i<=n;i++) {
                double u=i/(double)n;
                double t=1-Math.Cos(u*Math.PI*.5);
                var line=new StreamGeometry();
                using(var path=line.Open()){
                    path.BeginFigure(Lerp(a[0],b[0],t),false,false);
                    for(int j=1;j<a.Length;j+=3)
                        path.BezierTo(Lerp(a[j],b[j],t),Lerp(a[j+1],b[j+1],t),Lerp(a[j+2],b[j+2],t),true,false);
                }
                dc.PushOpacity(Math.Pow(1-u,.92));
                dc.DrawGeometry(null,new Pen(ink,width),line);
                dc.Pop();
            }
        }
        static Point[] PathPts(params double[] a) {
            var points=new Point[a.Length/2];
            for(int i=0;i<points.Length;i++) points[i]=new Point(a[i*2],a[i*2+1]);
            return points;
        }
        static RenderTargetBitmap Backdrop() {
            var paper=new DrawingVisual();
            using(var dc=paper.RenderOpen()){
                dc.DrawRectangle(Fill(0,.5,1,.42,"#121632","#242052","#151C46","#101937"),null,new Rect(0,0,W,H));
                void Pool(string color,double x,double y,double rx,double ry) {
                    var shade=Ink(color);
                    var end=Color.FromArgb(0,shade.R,shade.G,shade.B);
                    dc.DrawEllipse(new RadialGradientBrush(shade,end),null,new Point(x,y),rx,ry);
                }
                Pool("#CD7250D5",118,110,310,215);
                Pool("#E32974CD",638,64,330,242);
                Pool("#94344CFF",390,146,250,210);
                Pool("#8B8984FF",272,210,300,118);
                Pool("#945AC2F4",713,120,125,122);
                var a=PathPts(-20,20, 129,-7,154,241,368,208, 544,180,606,69,752,68);
                var b=PathPts(-20,246, 105,186,204,134,380,190, 508,239,595,257,749,272);
                Fabric(dc,a,b,Fill(0,0,1,.2,"#9299D0FF","#987994ED","#76D4B1FF","#88C1EDFF"),.6,152);
                dc.DrawGeometry(Fill(.14,.2,.34,1,"#001D134A","#95261D73","#04132A"),null,
                        Geometry.Parse("M-10,137 C123,2 221,140 369,206 C550,289 609,51 750,36 L747,300 -10,300Z"));
                var f=PathPts(-26,135,116,-5,222,140,369,206,551,289,609,51,750,36);
                var g=PathPts(-26,216,135,215,220,222,369,205,531,186,628,305,750,292);
                Fabric(dc,f,g,Fill(.03,.3,.96,.5,"#AEBC9BFF","#95E2F0FF","#648AA0FF","#BF77DCFF","#8BE9F7FF"),.54,124);
                Pool("#80395299",510,70,169,140);
                dc.DrawRectangle(Fill(0,.68,0,1,"#00101328","#96090E24"),null,new Rect(0,0,W,H));
                void Letter(string text, double x, double y, double px, FontWeight weight,string col) {
                    var face=new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"),FontStyles.Normal,weight,FontStretches.Normal);
                    var label=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,face,px,Solid(col),2);
                    dc.DrawText(label,new Point(x,y));
                }
                dc.DrawImage(Artwork.Mark(),new Rect(29,224,24,24));
                Letter("Aeris",63,218.7,24,FontWeights.SemiBold,"#F4F6FF");
                Letter("Windows 11",559,228,13,FontWeights.Medium,"#CFD7F3");
                dc.DrawLine(new Pen(Solid("#739BAEE3"),.9),new Point(647,232),new Point(647,242));
                Letter("LDAC",662,227.2,14,FontWeights.SemiBold,"#C6EBFF");
            }
            var result=new RenderTargetBitmap(W*2,H*2,192,192,PixelFormats.Pbgra32);
            result.Render(paper);
            result.Freeze();
            return result;
        }
        internal void Export(bool still) {
            docked=true;
            var playing=true;
            Headset Fixture(int value) => new Headset { Model="WH-1000XM5",Online=true,OrbitStream=1,State="streaming",Battery=80,Volume=value };
            MediaInfo Song(bool active) => new MediaInfo {Playing=active,Title="微光",Artist="Aeris · 示例曲目",CanNext=true,CanPrevious=true,CanToggle=true};
            Update(Fixture(40)); DisplayMedia(Song(true)); StopMotion();
            var panel=(Grid)Content;
            Content=null;
            panel.Margin=new Thickness(0);
            panel.Width=388;
            panel.Height=154;
            var root=new Grid {Width=W,Height=H,ClipToBounds=true,Background=new ImageBrush(Backdrop())};
            root.Children.Add(panel);
            var line=new Image { Width=66,Height=5,VerticalAlignment=VerticalAlignment.Top,
                Source=BitmapSource.Create(132,10,192,192,PixelFormats.Pbgra32,null,OrbitEdge.Pixels(132,10,2),528) };
            root.Children.Add(line);
            var overlay=new Canvas { Width=W,Height=H };
            root.Children.Add(overlay);
            var tap=new System.Windows.Shapes.Ellipse { Stroke=Solid("#E2DBF9FF"),StrokeThickness=1.4 };
            overlay.Children.Add(tap);
            var mouse=new System.Windows.Shapes.Path {Fill=Brushes.White,Stroke=Solid("#0A1127"),StrokeThickness=1.25,
                Data=Geometry.Parse("M0,0 L.1,16.5 4.25,12.8 7.56,20 10.6,18.6 7.3,11.5 13.1,11.3Z"),
                StrokeLineJoin=PenLineJoin.Round,
                Effect=new System.Windows.Media.Effects.DropShadowEffect {BlurRadius=3,ShadowDepth=1.5,Opacity=.53}};
            overlay.Children.Add(mouse);
            var size=new Size(W,H);
            void Layout(){root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();}
            var zoom=new ScaleTransform();
            Element<System.Windows.Shapes.Path>("Play").RenderTransform=zoom;
            var pulse=new BackEase {Amplitude=.34,EasingMode=EasingMode.EaseOut};
            var fall=new EdgeEase(false); var rise=new EdgeEase(true);
            var bytes=new byte[W*H*16];
            System.Diagnostics.Process proc=null;
            if(!still) proc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ffmpeg.exe",
                "-loglevel error -y -f rawvideo -pixel_format bgra -video_size "+(W*2)+"x"+(H*2)+" -framerate 60 -i pipe:0 -an -c:v libx264 -preset fast -threads 4 -crf 13 -pix_fmt yuv420p -movflags +faststart Aeris-Edge.mp4 -an -c:v ffv1 -level 3 -threads 3 -pix_fmt bgr0 master.mkv")
                { CreateNoWindow=true, UseShellExecute=false, RedirectStandardInput=true });
            for(int frame=0;frame<(still?1:408);frame++){
                double t=frame/60d;
                double Phase(double moment, double span)=>Clamp((t-moment)/span);
                double Fade(double moment,double span)=>Smooth(Phase(moment,span));
                double p=t<5?1-fall.Ease(Phase(3.86,.28)):rise.Ease(Phase(5.45,.395));
                panel.Visibility=p>0?Visibility.Visible:Visibility.Hidden;
                line.Visibility=p>0?Visibility.Hidden:Visibility.Visible;
                bool current=t<2.25 || t>=4.26;
                if(current!=playing){playing=current;DisplayMedia(Song(playing));}
                int value=(int)Math.Round(40+19*Fade(.99,.62)*(1-Fade(4.25,.1)));
                Update(Fixture(value));
                zoom.ScaleX=zoom.ScaleY=t<2.25 ? 1 : .8+.2*pulse.Ease(Phase(2.25,.155));
                SetValue(Aperture,p); SetValue(Detail,t<5?1:Phase(5.58,.28));
                DrawPose();
                // Sample the same five easing curves without a live dispatcher.
                if(playing) {
                    int i=0;
                    foreach(Border bar in Element<StackPanel>("Wave").Children) {
                        double from=i%2==0 ? .56 : 1.28, to=i%2==0 ? 1.05 : .46;
                        var phase=t<4.26?t+.40:t-4.26+.40;
                        var sample=.5-.5*Math.Cos(Math.PI*phase*1000/(310+(i*83)%210));
                        bar.RenderTransform=new ScaleTransform(1,from+(to-from)*sample);
                        ++i;
                    }
                }
                var handle=new Point(W/2d-194+127.5+177*value/127d,57);
                var button=new Point(W/2d+110,112);
                Point cursor;
                if(t<1.65) cursor=Lerp(new Point(410,191),handle,Fade(.35,.55));
                else if(t<2.52) cursor=Lerp(handle,button,Fade(1.65,.48));
                else if(t<4.30) cursor=Lerp(button,new Point(548,194),Fade(2.52,.58));
                else if(t<5.76) cursor=Lerp(new Point(548,194),new Point(W/2,3),Fade(4.5,.70));
                else cursor=Lerp(new Point(W/2,3),new Point(410,102),Fade(5.76,.62));
                Canvas.SetLeft(mouse,cursor.X);Canvas.SetTop(mouse,cursor.Y);
                mouse.Opacity=Fade(.26,.15)*(1-Fade(6.12,.29));
                var spot=t<2?new Point(W/2d-194+127.5+177*40/127d,57):button;
                double ring=Phase(t<2?.94:2.20,.31);
                tap.Width=tap.Height=13+37*ring;
                tap.Opacity=.88*Math.Sin(Math.PI*ring);
                Canvas.SetLeft(tap,spot.X-tap.Width/2);Canvas.SetTop(tap,spot.Y-tap.Height/2);
                Layout();
                var shot=new RenderTargetBitmap(W*2,H*2,192,192,PixelFormats.Pbgra32);
                shot.Render(root);
                if(frame==0||frame==94||frame==157||frame==272||frame==334||frame==384){
                    var encoder=new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(shot));
                    using(var stream=File.Create(frame==0?"cover.png":"sample-"+frame+".png")) encoder.Save(stream);
                }
                if(proc!=null){
                    shot.CopyPixels(bytes,W*8,0);
                    proc.StandardInput.BaseStream.Write(bytes,0,bytes.Length);
                }
            }
            if(proc!=null){proc.StandardInput.Close();proc.WaitForExit();if(proc.ExitCode!=0)throw new IOException("Encoder failed");proc.Dispose();}
        }
    }
}
