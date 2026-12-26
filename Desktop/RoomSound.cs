using System;
using System.Linq;

namespace Aeris
{
    // Each choice is an absolute destination, never another accumulated test vote.
    internal sealed class RoomSound
    {
        public static readonly string[] Names={"原声","清新","温润","人声","轻盈","沉浸"};
        public static readonly string[] Details={"保留原味","通透清爽","柔和耐听","歌声靠近","低音更轻","鼓点有力"};
        public static readonly string[] Tints={"#C7C8E6","#89ECD9","#FFBF8D","#FDAACB","#94CDFF","#C0A5FF"};
        public static readonly string[] Issues={"有点闷","人声远","太刺耳","低音重","太单薄","缺细节"};
        public static readonly string[] Fix={"收一点中低音，让声音更清透","把人声向前推一点","柔化齿音和偏亮的乐器","减轻低音的压迫感","让声音更有厚度","提亮高音，保留原来的低音"};
        static readonly double[][] Colors={
            new double[8],
            new[]{-.45,-2.65,-1.15,0,.65,0,.25,1.35},
            new[]{1.45,1.4,.55,0,-.25,-.75,-1.25,-.8},
            new[]{-1.6,-1.25,-.3,.75,2.1,.6,-.85,-.35},
            new[]{-2.7,-2.1,-.65,0,.1,0,.4,.5},
            new[]{2.6,.85,-.7,-.8,0,.6,.2,1.2}
        };
        static readonly double[][] Corrections={
            new[]{0,-1.2,-.9,0,.55,0,0,.5},
            new[]{0,-.35,0,.5,1.4,.45,-.3,0},
            new[]{0,0,0,0,-.35,-.95,-1.65,-.8},
            new[]{-1.9,-1.35,-.25,0,0,0,0,0},
            new[]{.85,1.25,.85,.2,0,0,0,0},
            new[]{0,0,0,0,0,.45,.65,1.55}
        };
        static readonly double[] Lightness={0,-.3,-.45,0,.55,.6,.95,1.65};
        static readonly double[] Weight={1.9,1.75,.8,0,-.15,0,0,0};
        static readonly ToneCurve Standard=new ToneCurve();
        public int Style, Origin, Issue=-1;
        public double Depth=100, Light, Body;
        public ToneCurve Personal;
        public RoomSound Copy()=>(RoomSound)MemberwiseClone();
        public static ToneCurve Stock(int style)=>Standard.With(Colors[style]);
        public static bool Dry(ToneCurve c)=>c!=null && c.db.All(x=>Math.Abs(x)<.05);

        // Compare filters actually passed to the processor. Muted bands can
        // move freely and the two shelves always use slope 1, irrespective of Q.
        public static bool Equivalent(ToneCurve a,ToneCurve b)
        {
            if(ReferenceEquals(a,b))return true;
            if(a==null||b==null)return false;
            int i=0,j=0;
            while(true){
                while(i<8&&Math.Abs(a.db[i])<.05)i++;
                while(j<8&&Math.Abs(b.db[j])<.05)j++;
                if(i==8||j==8)return i==j;
                bool shelf=i==0||i==7;
                if((shelf||j==0||j==7)&&i!=j)return false;
                if((float)a.db[i]!=(float)b.db[j]||(float)a.hz[i]!=(float)b.hz[j]||
                    (!shelf&&(float)a.q[i]!=(float)b.q[j]))return false;
                i++;j++;
            }
        }
        public static int Identify(ToneCurve c)
        {
            for(int i=0;i<Colors.Length;i++)
                if(c.Same(Stock(i)))return i;
            return -1;
        }
        public string Title=>Style<0?"个人曲线":Names[Style];
        // Two different PEQ layouts cannot be represented by a single
        // eight-band interpolation. A flat origin works with any layout.
        public bool CanPickOrigin=>Style>=0 || (Personal!=null && Standard.hz.SequenceEqual(Personal.hz) &&
            Standard.q.SequenceEqual(Personal.q));
        int Start=>CanPickOrigin?Origin:0;
        bool Tweaked=>Issue>=0 || Light!=0 || Body!=0;
        public bool Adjusted=>Tweaked || (Style!=Start && Depth!=100);
        public bool CanMix=>!Equivalent(Target(),Stock(Start));

        static double At(double[] v,double f)
        {
            var centers=Standard.hz;
            if(f<=centers[0])return v[0];
            for(int j=1;j<8;j++)if(f<=centers[j])
                return v[j-1]+(v[j]-v[j-1])*Math.Log(f/centers[j-1])/Math.Log(centers[j]/centers[j-1]);
            return v[7];
        }
        static double Span(TonePlot.Curve c)=>c.Values.Max()-c.Values.Min();
        static ToneCurve LimitExtra(ToneCurve original,ToneCurve edited)
        {
            // Turning a control by one tick must never compress an existing
            // professional curve into the smaller range of the built-in styles.
            var baseline=new TonePlot.Curve(original);
            double extent=Math.Max(3.95,baseline.Extent),span=Math.Max(5.45,Span(baseline));
            bool Fits(ToneCurve c){
                var response=new TonePlot.Curve(c);
                return response.Extent<=extent && Span(response)<=span;
            }
            if(Fits(edited))return edited;
            var trial=original.Copy();
            double low=0,high=1;
            void Blend(double t){
                for(int i=0;i<8;i++)trial.db[i]=original.db[i]+(edited.db[i]-original.db[i])*t;
            }
            for(int step=0;step<9;step++){
                double mid=(low+high)/2;
                Blend(mid);
                if(Fits(trial))low=mid;else high=mid;
            }
            Blend(low);
            return trial;
        }
        ToneCurve Target()
        {
            var dest=Style<0?Personal.Copy():Stock(Style);
            if(!Tweaked)return dest;
            // A user-defined PEQ can have different frequencies or Q values.
            // Do not transpose suggestions between unrelated bands by index.
            for(int i=0;i<8;i++){
                double hz=dest.hz[i];
                double value=dest.db[i];
                value+=At(Lightness,hz)*Light*.01+At(Weight,hz)*Body*.01;
                if(Issue>=0)value+=At(Corrections[Issue],hz);
                dest.db[i]=Math.Max(-8,Math.Min(8,value));
            }
            if(Style<0)return LimitExtra(Personal,dest);
            for(int pass=0;pass<3;pass++){
                var response=new TonePlot.Curve(dest);
                double scale=Math.Max(response.Extent/3.95,Span(response)/5.45);
                if(scale<=1)break;
                for(int i=0;i<8;i++)dest.db[i]/=scale*1.005;
            }
            for(int i=0;i<8;i++)dest.db[i]=Math.Round(dest.db[i],3);
            return dest;
        }
        public ToneCurve Render()
        {
            int origin=Start;
            if(Depth<=0)return Stock(origin);
            var dest=Target();
            if(Depth>=100||(!Tweaked&&Style==origin))return dest;
            // Depth blends the complete sound, including all corrections.
            double mix=Depth*.01;
            for(int i=0;i<8;i++){
                double from=At(Colors[origin],dest.hz[i]);
                dest.db[i]=Math.Round(dest.db[i]*mix+from*(1-mix),3);
            }
            return dest;
        }
    }
}
