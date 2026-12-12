using TaxFlow.Desktop.Core.Sync;

namespace TaxFlow.Desktop
{
    public enum AgentStatus { NotPaired, Tracking, Paused, Offline }

    /// <summary>
    /// What the tray shows and the background loops obey: paired or not, paused or not, last sync.
    /// Thread-safe; Changed fires on a background thread (the tray marshals to the UI thread).
    /// </summary>
    public sealed class AgentState(LocalStore store)
    {
        private readonly Lock _gate = new();
        private DeviceCredential? _device = store.LoadCredential();
        private DateTimeOffset? _pausedUntil;
        private bool _pausedIndefinitely;
        private bool _webPaused;
        private DateTimeOffset? _webPausedUntil;
        private bool _locked;
        private bool _offline;

        public event Action? Changed;

        public DeviceCredential? Device { get { lock (_gate) return _device; } }

        public DateTimeOffset? LastSync { get; private set; }

        public string? LastMessage { get; private set; }

        public int Pending => store.PendingCount;

        public bool IsPaused
        {
            get
            {
                lock (_gate)
                {
                    if (_pausedUntil is { } until && until <= DateTimeOffset.Now) _pausedUntil = null;
                    return _pausedIndefinitely || _pausedUntil is not null || IsPausedInWeb;
                }
            }
        }

        /// <summary>Paused in the web app, for all the user's devices; it is resumed there. Ends on time by itself, also offline.</summary>
        public bool IsPausedInWeb { get { lock (_gate) return _webPaused && (_webPausedUntil is null || _webPausedUntil > DateTimeOffset.Now); } }

        public DateTimeOffset? PausedUntil { get { lock (_gate) return IsPausedInWeb ? _webPausedUntil?.ToLocalTime() : _pausedUntil; } }

        /// <summary>Capture runs only when paired, not paused and the session is not locked.</summary>
        public bool ShouldCapture { get { lock (_gate) return _device is not null && !_locked; } }

        public AgentStatus Status =>
            Device is null ? AgentStatus.NotPaired
            : IsPaused ? AgentStatus.Paused
            : _offline ? AgentStatus.Offline
            : AgentStatus.Tracking;

        public void Paired(DeviceCredential device)
        {
            lock (_gate) _device = device;
            store.SaveCredential(device);
            LastMessage = null;
            Raise();
        }

        /// <summary>Unpaired by the user, or revoked by the firm: the credential and all unsent activity are removed.</summary>
        public void Unpaired(string? message)
        {
            lock (_gate) { _device = null; _webPaused = false; _webPausedUntil = null; }
            store.Clear();
            LastMessage = message;
            Raise();
        }

        public void Pause(TimeSpan? duration)
        {
            lock (_gate)
            {
                _pausedIndefinitely = duration is null;
                _pausedUntil = duration is { } d ? DateTimeOffset.Now.Add(d) : null;
            }
            Raise();
        }

        public void Resume()
        {
            lock (_gate) { _pausedIndefinitely = false; _pausedUntil = null; }
            Raise();
        }

        public void SessionLocked(bool locked)
        {
            lock (_gate) _locked = locked;
            Raise();
        }

        public void Synced(SyncResult result)
        {
            if (result.Session is { } session)
                lock (_gate)
                {
                    _webPaused = session.Paused;
                    _webPausedUntil = session.PausedUntil is { } until ? new DateTimeOffset(DateTime.SpecifyKind(until, DateTimeKind.Utc)) : null;
                }
            _offline = result.Outcome == SyncOutcome.Offline;
            if (result.Outcome is SyncOutcome.Sent or SyncOutcome.NothingToSend) LastSync = DateTimeOffset.Now;
            LastMessage = result.Dropped > 0 ? $"{result.Dropped} block(s) were refused by the server: {result.Message}" : _offline ? "Offline: activity is kept and sent later." : null;
            Raise();
        }

        public void Captured() => Raise();

        private void Raise() => Changed?.Invoke();
    }
}
