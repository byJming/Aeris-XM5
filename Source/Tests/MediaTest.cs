// Build in the same assembly as Desktop/FlyoutMedia.cs. No radio, pipe,
// audio stream, key injection or live commands.
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Aeris
{
    static class MediaTest
    {
        sealed class Fake : FlyoutMedia.ISource
        {
            public event Action Changed;
            internal MediaInfo Current;
            internal int ReadCount, Calls, Disposed;
            internal string Last;
            internal bool Fail;
            internal readonly TaskCompletionSource<bool> Entered = NewSignal();
            internal readonly TaskCompletionSource<bool> Released = NewSignal();
            internal bool Block;
            internal bool Subscribed => Changed != null;

            internal void Signal() { Changed?.Invoke(); }

            public async Task<MediaInfo> Read(CancellationToken token)
            {
                Interlocked.Increment(ref ReadCount);
                var captured = Current;
                if (Block)
                {
                    Entered.TrySetResult(true);
                    using (token.Register(() => Released.TrySetCanceled()))
                        await Released.Task.ConfigureAwait(false);
                }
                if (Fail) throw new InvalidOperationException("simulated error");
                return captured;
            }

            public Task Send(string action, bool playing, CancellationToken token)
            {
                if (Current == null || playing != Current.Playing || !Current.Allows(action))
                    throw new InvalidOperationException("disallowed command");
                Last = action;
                Interlocked.Increment(ref Calls);
                if (action == "toggle")
                    Current = new MediaInfo { Playing = !playing, CanToggle = true, CanPrevious = true };
                return Task.CompletedTask;
            }

            public void Dispose() { Interlocked.Increment(ref Disposed); }
        }

        static TaskCompletionSource<bool> NewSignal() =>
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        static void Expect(bool ok, string description)
        {
            if (!ok) throw new InvalidOperationException(description);
        }

        static async Task Until(Func<bool> ready, string failure)
        {
            var limit = System.Diagnostics.Stopwatch.StartNew();
            while (!ready())
            {
                Expect(limit.ElapsedMilliseconds < 3500, failure);
                await Task.Delay(10);
            }
        }

        internal static async Task Verify()
        {
            Expect(FlyoutMedia.ToggleAction(true, true, false, false) == null, "no pause");
            Expect(FlyoutMedia.ToggleAction(false, false, true, false) == null, "no play");
            Expect(FlyoutMedia.ToggleAction(true, true, true, true) == "pause", "explicit pause");
            Expect(FlyoutMedia.ToggleAction(false, true, true, true) == "play", "explicit play");
            Expect(FlyoutMedia.ToggleAction(true, false, false, true) == "toggle", "toggle-only player");

            var ui = Dispatcher.CurrentDispatcher;
            var source = new Fake();
            MediaInfo last = null;
            int seen = 0;
            bool onUi = true;
            var adapter = new FlyoutMedia(info => { onUi &= ui.CheckAccess(); last = info; seen++; }, source);
            Expect(!source.Subscribed && source.ReadCount == 0, "lazy");
            adapter.Command("toggle");
            adapter.Start();
            adapter.Start();
            await Until(() => seen == 1, "null session");
            Expect(last == null && source.ReadCount == 1 && source.Calls == 0, "duplicate start");
            source.Current = new MediaInfo { Playing = true, CanToggle = true, CanNext = true };
            await Task.Run(() => source.Signal());
            await Until(() => seen == 2, "session arrived");
            adapter.Command("prev");
            adapter.Command("bad");
            adapter.Command("next");
            adapter.Command("next");
            await Until(() => seen == 3, "next");
            Expect(source.Calls == 1 && source.Last == "next", "permissions or duplicate");
            adapter.Command("toggle");
            await Until(() => seen == 4, "toggle");
            Expect(last != null && !last.Playing && source.Calls == 2, "post-command refresh");
            adapter.Command("prev");
            await Until(() => seen == 5, "prev");
            Expect(source.Calls == 3 && source.Last == "prev", "prev permissions");
            source.Fail = true;
            source.Signal();
            await Until(() => seen == 6, "failed read");
            Expect(last == null, "stale on failure");
            source.Fail = false;
            source.Block = true;
            source.Signal();
            await source.Entered.Task;
            source.Current = new MediaInfo { IsVideo = true, Playing = true };
            for (int i = 0; i < 100; ++i) source.Signal();
            adapter.Command("toggle");
            source.Released.SetResult(true);
            await Until(() => seen >= 7, "coalescing");
            await Task.Delay(100);
            Expect(seen == 7 && last?.IsVideo == true && source.ReadCount == 8 &&
                source.Calls == 3 && onUi, "stale snapshot or wrong thread");
            adapter.Dispose();
            adapter.Dispose();
            await Until(() => source.Disposed == 1, "release");
            Expect(!source.Subscribed, "still subscribed");
            source.Signal();
            adapter.Command("next");
            adapter.Start();
            var blocked = new Fake { Block = true };
            var closing = new FlyoutMedia(_ => seen++, blocked);
            closing.Start();
            await blocked.Entered.Task;
            closing.Dispose();
            await Until(() => blocked.Disposed == 1, "close during pending read");
            Expect(seen == 7 && source.Calls == 3 && !blocked.Subscribed, "callback after dispose");
        }
    }
}
