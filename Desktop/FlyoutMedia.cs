using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Foundation;
using Windows.Media;
using Windows.Media.Control;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace Aeris
{
    internal sealed class MediaInfo
    {
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public bool Playing { get; set; }
        public bool CanToggle { get; set; }
        public bool CanNext { get; set; }
        public bool CanPrevious { get; set; }
        public bool IsVideo { get; set; }

        internal bool Allows(string action)
        {
            return (action == "toggle" && CanToggle) || (action == "prev" && CanPrevious) ||
                   (action == "next" && CanNext);
        }
    }

    // The only consumer is a visible flyout. No progress clock, global media
    // keys, app identifiers, artwork downloads, logging or metadata storage.
    internal sealed class FlyoutMedia : IDisposable
    {
        internal interface ISource : IDisposable
        {
            event Action Changed;
            Task<MediaInfo> Read(CancellationToken token);
            Task Send(string action, bool wasPlaying, CancellationToken token);
        }

        readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        readonly object gate = new object();
        readonly ISource source;
        Action<MediaInfo> changed;
        MediaInfo shown;
        long revision, displayed;
        bool started, busy, closed;

        internal FlyoutMedia(Action<MediaInfo> changed) : this(changed, new WindowsSource()) {}
        internal FlyoutMedia(Action<MediaInfo> changed, ISource source)
        {
            this.changed = changed;
            this.source = source;
        }

        internal void Start()
        {
            lock (gate)
            {
                if (closed || started) return;
                started = true;
                source.Changed += Refresh;
            }
            Refresh();
        }

        // WinRT notifications can arrive on any thread, including during a
        // read. A burst requests one fresh snapshot, never parallel queries.
        void Refresh()
        {
            lock (gate)
            {
                if (closed) return;
                revision++;
                if (busy) return;
                busy = true;
                Task.Run(() => Pump(null, false, 0));
            }
        }

        internal void Command(string action)
        {
            lock (gate)
            {
                if (closed || busy || displayed != revision || shown == null || !shown.Allows(action)) return;
                busy = true;
                var playing = shown.Playing;
                var requested = ++revision;
                Task.Run(() => Pump(action, playing, requested));
            }
        }

        async Task Pump(string action, bool wasPlaying, long requested)
        {
            while (true)
            {
                long current;
                lock (gate)
                {
                    if (closed) break;
                    current = revision;
                }
                MediaInfo info = null;
                try
                {
                    using (var pending = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
                    {
                        pending.CancelAfter(2000);
                        if (action != null && requested == current)
                            await source.Send(action, wasPlaying, pending.Token).ConfigureAwait(false);
                        if (!pending.IsCancellationRequested)
                            info = await source.Read(pending.Token).ConfigureAwait(false);
                    }
                }
                catch (Exception) { /* Player closed, access denied or request timed out. */ }
                action = null;
                lock (gate)
                {
                    if (closed) break;
                    if (current != revision) continue;
                    busy = false;
                }
                if (!dispatcher.HasShutdownStarted)
                    _ = dispatcher.BeginInvoke(new Action(() => Publish(current, info)));
                return;
            }
            source.Dispose();
        }

        void Publish(long current, MediaInfo info)
        {
            lock (gate)
            {
                if (closed || current != revision) return;
                displayed = current;
                shown = info;
            }
            changed?.Invoke(info);
        }

        public void Dispose()
        {
            bool release;
            lock (gate)
            {
                if (closed) return;
                closed = true;
                shown = null;
                changed = null;
                source.Changed -= Refresh;
                release = !busy;
            }
            lifetime.Cancel();
            // Keep unsubscription and COM calls off the window thread. A
            // pending reader releases its subscriptions as soon as it exits.
            if (release) Task.Run(() => source.Dispose());
        }

        // Windows.Foundation's own completion callback keeps the project
        // compatible with the inbox WinMetadata used by the existing shell.
        static async Task<T> Await<T>(IAsyncOperation<T> operation, CancellationToken token)
        {
            var reply = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed = (op, status) =>
            {
                try { reply.TrySetResult(op.GetResults()); }
                catch (Exception e) { reply.TrySetException(e); }
            };
            using (token.Register(() => reply.TrySetCanceled()))
            {
                try { return await reply.Task.ConfigureAwait(false); }
                catch (OperationCanceledException) { operation.Cancel(); throw; }
            }
        }

        // Automatic hints only need a playback-type check. Do not fetch a
        // title or subscribe to notifications just to suppress a video hint.
        internal static Task<bool> VideoPlayingAsync()
        {
            return Task.Run(async () =>
            {
                try
                {
                    using (var deadline = new CancellationTokenSource(250))
                    {
                        var manager = await Await(Manager.RequestAsync(), deadline.Token).ConfigureAwait(false);
                        var info = manager?.GetCurrentSession()?.GetPlaybackInfo();
                        return !deadline.IsCancellationRequested && info?.PlaybackStatus == Status.Playing &&
                               info.PlaybackType == MediaPlaybackType.Video;
                    }
                }
                catch (Exception) { return false; }
            });
        }

        internal static string ToggleAction(bool playing, bool canPlay, bool canPause, bool toggle)
        {
            if (playing && canPause) return "pause";
            if (!playing && canPlay) return "play";
            return toggle ? "toggle" : null;
        }

        sealed class WindowsSource : ISource
        {
            Manager manager;
            Session session;
            public event Action Changed;
            void Selection(Manager sender, CurrentSessionChangedEventArgs args) => Changed?.Invoke();
            void Metadata(Session sender, MediaPropertiesChangedEventArgs args) => Changed?.Invoke();
            void Playback(Session sender, PlaybackInfoChangedEventArgs args) => Changed?.Invoke();

            void Bind(Session next)
            {
                if (ReferenceEquals(session, next)) return;
                if (session != null)
                {
                    try { session.MediaPropertiesChanged -= Metadata; } catch (Exception) {}
                    try { session.PlaybackInfoChanged -= Playback; } catch (Exception) {}
                }
                session = next;
                if (next == null) return;
                try
                {
                    next.MediaPropertiesChanged += Metadata;
                    next.PlaybackInfoChanged += Playback;
                }
                catch (Exception) { Bind(null); throw; }
            }

            static string Toggle(bool playing, GlobalSystemMediaTransportControlsSessionPlaybackControls c)
            {
                return ToggleAction(playing, c.IsPlayEnabled, c.IsPauseEnabled, c.IsPlayPauseToggleEnabled);
            }

            static string SingleLine(string value)
            {
                return (value ?? "").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
            }

            public async Task<MediaInfo> Read(CancellationToken token)
            {
                if (manager == null)
                {
                    var ready = await Await(Manager.RequestAsync(), token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    ready.CurrentSessionChanged += Selection;
                    manager = ready;
                }
                Bind(manager.GetCurrentSession());
                if (session == null) return null;
                var playback = session.GetPlaybackInfo();
                if (playback == null || playback.PlaybackStatus == Status.Closed) return null;
                var props = await Await(session.TryGetMediaPropertiesAsync(), token).ConfigureAwait(false);
                if (props == null) return null;
                var playing = playback.PlaybackStatus == Status.Playing;
                var controls = playback.Controls;
                return new MediaInfo
                {
                    Title = SingleLine(props.Title),
                    Artist = SingleLine(props.Artist),
                    Playing = playing,
                    IsVideo = (props.PlaybackType ?? playback.PlaybackType) == MediaPlaybackType.Video,
                    CanToggle = controls != null && Toggle(playing, controls) != null,
                    CanPrevious = controls?.IsPreviousEnabled == true,
                    CanNext = controls?.IsNextEnabled == true
                };
            }

            public async Task Send(string action, bool wasPlaying, CancellationToken token)
            {
                // Never redirect the click to a newly selected session, or
                // turn a stale request to pause into a request to play.
                var target = session;
                if (target == null || !ReferenceEquals(manager.GetCurrentSession(), target)) return;
                var playback = target.GetPlaybackInfo();
                if (playback == null || playback.PlaybackStatus == Status.Closed) return;
                var controls = playback.Controls;
                if (controls == null) return;
                token.ThrowIfCancellationRequested();
                IAsyncOperation<bool> command = null;
                if (action == "prev" && controls.IsPreviousEnabled) command = target.TrySkipPreviousAsync();
                if (action == "next" && controls.IsNextEnabled) command = target.TrySkipNextAsync();
                if (action == "toggle" && wasPlaying == (playback.PlaybackStatus == Status.Playing))
                {
                    switch (Toggle(wasPlaying, controls))
                    {
                        case "pause": command = target.TryPauseAsync(); break;
                        case "play": command = target.TryPlayAsync(); break;
                        case "toggle": command = target.TryTogglePlayPauseAsync(); break;
                    }
                }
                if (command != null) await Await(command, token).ConfigureAwait(false);
            }

            public void Dispose()
            {
                Bind(null);
                if (manager == null) return;
                try { manager.CurrentSessionChanged -= Selection; } catch (Exception) {}
                manager = null;
            }
        }
    }
}
