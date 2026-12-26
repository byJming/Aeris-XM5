using System;

namespace Aeris
{
    // One listener, one session. The player owns loudness matching and
    // should hide the curves and running scores until the last vote.
    internal sealed class Listening
    {
        // Broad tone choices first, then more local changes and two fine
        // adjustments. Each row is a +/- offset from the previous winner.
        // Absolute column sums <= 5 dB keep both choices symmetric even
        // after repeatedly choosing one direction. Outer bands are shelves.
        static readonly double[][] Steps =
        {
            //       70   180   400   900  2000  3600  6500 10500 Hz
            new[] { 2.5,  1.5,  0.5,    0,    0,    0,    0,    0 }, // bass
            new[] { 0.0,    0,    0,    0,    0,  0.5,  1.5,  2.5 }, // brightness
            new[] { 0.0,    0,  0.5,  1.0,  1.5,  0.5,    0,    0 }, // vocals
            new[] { 1.5, -0.5, -1.5,    0,    0,    0,    0,    0 }, // bass shape
            new[] { 0.0,    0, -0.5, -0.5,  0.5,  1.5,    0,    0 }, // presence
            new[] { 0.0,    0,    0,    0,    0,  0.5,  1.5, -1.0 }, // treble shape
            new[] { 1.0,  1.0,  0.5,    0,    0,    0,    0,    0 },
            new[] { 0.0,    0,    0,    0,    0,    0,  0.5,  1.0 }
        };

        // A is always the last accepted sound (initially dry). B changes
        // only one aspect. Never add together independently rated extremes.
        static readonly double[][] GuidedSteps =
        {
            new[] { -.2, -1.7, -.85, 0, .25, 0, .35, 1.15 },
            new[] { 1.65, .45, .15, 0, 0, 0, 0, 0 },
            new[] { 0, 0, 0, .45, 1.1, .15, -.65, 0 },
            new[] { 0, 0, 0, 0, 0, 0, .55, 1.6 }
        };
        static readonly double[] SofterTop={0,0,0,0,0,-.35,-1.15,-.85};
        public static double[] ClearProfile => (double[])GuidedSteps[0].Clone();
        static readonly string[] Cues =
        {
            "原声和清新版，哪边听着更自然？",
            "听鼓点和贝斯，哪边更有质感？",
            "听人声，哪边的远近更舒服？",
            "听高音细节，哪边更耐听？"
        };
        public bool Guided { get; }
        public string Question => Guided && !Done ? Cues[Index] : "哪一种听起来更舒服？";

        readonly bool[] positiveIsA;
        readonly double[][] centers;
        readonly double[] baseline, candidate;
        readonly int[] scores;

        public int Index { get; private set; }
        public int Count => positiveIsA.Length;
        public bool Done => Index == Count;
        public bool IsBlind => candidate != null;
        public int Wins => Total(1);
        public int Losses => Total(-1);
        public int Ties => Total(0);

        public Listening(bool guided=false)
        {
            Guided=guided;
            int count=guided?GuidedSteps.Length:Steps.Length;
            centers = new double[count + 1][];
            centers[0] = new double[8];
            positiveIsA = new bool[count];
            var random = new Random(Guid.NewGuid().GetHashCode());
            if(!guided)for (int i = 0; i < Count; ++i) positiveIsA[i] = random.Next(2) == 0;
        }

        public Listening(double[] baseline, double[] candidate)
        {
            this.baseline = CheckedCopy(baseline, nameof(baseline));
            this.candidate = CheckedCopy(candidate, nameof(candidate));
            positiveIsA = new[] { true, true, true, false, false, false };
            scores = new int[Count];
            // Shuffle once. Back must restore the same anonymous pair.
            var random = new Random(Guid.NewGuid().GetHashCode());
            for (int i = Count - 1; i > 0; --i)
            {
                int j = random.Next(i + 1);
                bool temp = positiveIsA[i];
                positiveIsA[i] = positiveIsA[j];
                positiveIsA[j] = temp;
            }
        }

        static double[] CheckedCopy(double[] curve, string name)
        {
            if (curve == null) throw new ArgumentNullException(name);
            if (curve.Length != 8) throw new ArgumentException("需要 8 段均衡器增益。", name);
            // Manual and scene-adjusted curves can exceed the training range.
            // Keep their actual gains so the blind trial compares the saved sound.
            foreach (double gain in curve)
                if (double.IsNaN(gain) || Math.Abs(gain) > 8)
                    throw new ArgumentOutOfRangeException(name, "盲听增益应在 ±8 dB 以内。");
            return (double[])curve.Clone();
        }

        int Total(int score)
        {
            int count = 0;
            if (IsBlind)
                for (int i = 0; i < Index; ++i)
                    if (scores[i] == score) ++count;
            return count;
        }

        public double[] A => Choice(true);
        public double[] B => Choice(false);
        // A blind session never learns from its votes or applies its winner.
        public double[] Result => (double[])(candidate ?? centers[Index]).Clone();

        double[] Choice(bool sideA)
        {
            int round = Math.Min(Index, Count - 1);
            bool positive = sideA == positiveIsA[round];
            if (IsBlind) return (double[])(positive ? candidate : baseline).Clone();
            if (Guided)
            {
                var example=(double[])centers[round].Clone();
                if(sideA)return example;
                var delta=round==3 && centers[1][1]<0 ? SofterTop : GuidedSteps[round];
                for(int i=0;i<8;i++)example[i]=Math.Round(example[i]+delta[i],2);
                return example;
            }
            var gains = (double[])centers[round].Clone();
            for (int band = 0; band < gains.Length; ++band)
                gains[band] += (positive ? 1 : -1) * Steps[round][band];
            return gains;
        }

        // 0 = A, 1 = B, -1 = no preference. A tie leaves the center alone.
        public void Vote(int side)
        {
            if (Done) throw new InvalidOperationException("本次试听已完成。");
            if (side < -1 || side > 1) throw new ArgumentOutOfRangeException(nameof(side));
            if (IsBlind)
                scores[Index] = side == -1 ? 0 : ((side == 0) == positiveIsA[Index] ? 1 : -1);
            else
                centers[Index + 1] = side == -1 ? centers[Index] : Choice(side == 0);
            ++Index;
        }

        public void Back()
        {
            if (Index > 0) --Index;
        }
    }
}
