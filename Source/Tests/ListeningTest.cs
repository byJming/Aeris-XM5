// Compile together with Desktop/Listening.cs. No audio, services or files.
using System;
using System.Linq;

namespace Aeris
{
    static class ListeningTest
    {
        static void Check(bool ok, string label)
        {
            if (!ok) throw new Exception(label);
        }

        static void Throws<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new Exception("Expected " + typeof(T).Name);
        }

        static void Bounds(double[] curve)
        {
            Check(curve.Length == 8 && curve.All(x => Math.Abs(x) <= 5), "gain limits");
        }

        // Visit all 3^8 possible vote sequences and all corresponding undos.
        static int Train(Listening session)
        {
            var center = session.Result;
            Bounds(center);
            if (session.Done) return 1;
            int index = session.Index, leaves = 0;
            var a = session.A;
            var b = session.B;
            Bounds(a);
            Bounds(b);
            Check(!a.SequenceEqual(b), "identical training alternatives");
            for (int i = 0; i < 8; ++i)
                Check(a[i] + b[i] == 2 * center[i], "not centered on previous choice");
            for (int vote = -1; vote <= 1; ++vote)
            {
                session.Vote(vote);
                Check(session.Index == index + 1, "training index");
                Check(session.Result.SequenceEqual(vote < 0 ? center : vote == 0 ? a : b), "winner or tie");
                leaves += Train(session);
                session.Back();
                Check(session.Index == index && session.Result.SequenceEqual(center), "undo training");
                Check(session.A.SequenceEqual(a) && session.B.SequenceEqual(b), "remapped training sides");
            }
            return leaves;
        }

        static int Blind(Listening s, double[] original, double[] tuned, int wins, int losses, int ties)
        {
            Check(s.Wins == wins && s.Losses == losses && s.Ties == ties, "score");
            Check(s.Index == wins + losses + ties && s.Result.SequenceEqual(tuned), "no learning during validation");
            if (s.Done) return 1;
            var a = s.A;
            var b = s.B;
            int winner = a.SequenceEqual(tuned) ? 0 : 1;
            Check((winner == 0 ? b : a).SequenceEqual(original) &&
                  (winner == 0 ? a : b).SequenceEqual(tuned), "fixed comparison");
            int leaves = 0;
            for (int vote = -1; vote <= 1; ++vote)
            {
                s.Vote(vote);
                leaves += Blind(s, original, tuned, wins + (vote == winner ? 1 : 0),
                    losses + (vote == 1 - winner ? 1 : 0), ties + (vote < 0 ? 1 : 0));
                s.Back();
                Check(s.Wins == wins && s.Losses == losses && s.Ties == ties, "undo scores");
                Check(a.SequenceEqual(s.A) && b.SequenceEqual(s.B), "remapped blind sides");
            }
            return leaves;
        }

        static int Guided(Listening s)
        {
            Bounds(s.Result);
            if(s.Done)return 1;
            var a=s.A;var b=s.B;var center=s.Result;
            Check(!string.IsNullOrWhiteSpace(s.Question) && a.SequenceEqual(center),"A must be the retained sound");
            Check(b.Where((v,i)=>Math.Abs(v-a[i])>=1).Any(),"candidate must differ");
            if(s.Index==0)Check(a.All(x=>x==0) && b.SequenceEqual(Listening.ClearProfile),"start from dry");
            if(s.Index==3)Check((b[7]<a[7])==(a[1]<0),"no extra treble boost after clarity");
            Check(b.All(x=>Math.Abs(x)<=1.71),"moderate guided gain");
            int leaves=0;
            for(int v=-1;v<=1;v++){
                s.Vote(v);
                Check(s.Result.SequenceEqual(v==1?b:a),"exactly the chosen audio, tie keeps A");
                leaves+=Guided(s);s.Back();
                Check(s.Result.SequenceEqual(center)&&s.A.SequenceEqual(a),"restore guided round");
            }
            return leaves;
        }
        static void Main()
        {
            var quick=new Listening(true);
            Check(quick.Guided && quick.Count==4 && Guided(quick)==81,"guided paths");
            Console.WriteLine("Guided listening passed: 81 paths, incumbent retained and winner unchanged.");
            var training = new Listening();
            training.Back();
            Check(!training.IsBlind && training.Count == 8 && training.Index == 0, "training setup");
            training.Result[0] = training.A[0] = training.B[0] = 99;
            Throws<ArgumentOutOfRangeException>(() => training.Vote(-2));
            Throws<ArgumentOutOfRangeException>(() => training.Vote(2));
            Check(Train(training) == 6561, "training paths");
            while (!training.Done) training.Vote(-1);
            Check(training.Result.All(x => x == 0) && training.Ties == 0, "neutral training");
            Throws<InvalidOperationException>(() => training.Vote(1));

            // Manual and scene curves keep all gains beyond training's +/-5.
            var original = new[] { -8.0, 5.1, -6.5, 1, 0, 0, 1, 8 };
            var tuned = new[] { 8.0, -5.1, 6.5, 1, 0, 0, -1, -8 };
            var left = (double[])original.Clone();
            var right = (double[])tuned.Clone();
            var blind = new Listening(left, right);
            left[0] = right[0] = blind.A[0] = blind.B[0] = blind.Result[0] = 99;
            Check(blind.IsBlind && blind.Count == 6 && blind.Index == 0, "blind setup");
            Check(Blind(blind, original, tuned, 0, 0, 0) == 729, "blind paths");
            for (int attempt = 0; attempt < 64; ++attempt)
            {
                var check = new Listening(original, tuned);
                while (!check.Done) check.Vote(0);
                Check(check.Wins == 3 && check.Losses == 3 && check.Ties == 0, "position balance");
                Throws<InvalidOperationException>(() => check.Vote(0));
            }
            Throws<ArgumentNullException>(() => new Listening(null, tuned));
            Throws<ArgumentException>(() => new Listening(original, new double[7]));
            right[0] = tuned[0];
            foreach (var bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 8.001, -8.001 })
            {
                left[0] = bad;
                right[7] = bad;
                Throws<ArgumentOutOfRangeException>(() => new Listening(left, tuned));
                Throws<ArgumentOutOfRangeException>(() => new Listening(original, right));
            }
            Console.WriteLine("Listening passed: 6561 training paths (+/-5), 729 blind paths (+/-8), 64 balanced sessions.");
        }
    }
}
