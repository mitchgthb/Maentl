using Midiora.Desktop.Core.Sync;

namespace Midiora.Desktop.Core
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
        private PauseState _pause = store.LoadPause();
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
                    return _pause.Indefinitely || _pause.Until > DateTimeOffset.Now || IsPausedInWeb;
                }
            }
        }

        /// <summary>Paused in the web app, for all the user's devices; it is resumed there. Ends on time by itself, also offline.</summary>
        public bool IsPausedInWeb { get { lock (_gate) return _pause.Web && (_pause.WebUntil is null || _pause.WebUntil > DateTimeOffset.Now); } }

        public DateTimeOffset? PausedUntil { get { lock (_gate) return IsPausedInWeb ? _pause.WebUntil?.ToLocalTime() : _pause.Until > DateTimeOffset.Now ? _pause.Until?.ToLocalTime() : null; } }

        /// <summary>Capture runs only when paired, not paused and the session is not locked.</summary>
        public bool ShouldCapture { get { lock (_gate) return _device is not null && !_locked; } }

        public AgentStatus Status =>
            Device is null ? AgentStatus.NotPaired
            : IsPaused ? AgentStatus.Paused
            : _offline ? AgentStatus.Offline
            : AgentStatus.Tracking;

        public void Paired(DeviceCredential device)
        {
            // Nothing of whoever used this computer before: their credential can be gone and their activity still here.
            store.Clear();
            store.SaveCredential(device);
            lock (_gate) { _device = device; _pause = new PauseState(); }
            LastMessage = null;
            Raise();
        }

        /// <summary>Unpaired by the user, or revoked by the firm: the credential and all unsent activity are removed.</summary>
        public void Unpaired(string? message)
        {
            lock (_gate) { _device = null; _pause = new PauseState(); }
            LastMessage = message;
            try { store.Clear(); }
            finally { Raise(); }
        }

        public void Pause(TimeSpan? duration)
        {
            SetPause(p => p with { Indefinitely = duration is null, Until = duration is { } d ? DateTimeOffset.Now.Add(d) : null });
            Raise();
        }

        public void Resume()
        {
            SetPause(p => p with { Indefinitely = false, Until = null });
            Raise();
        }

        private void SetPause(Func<PauseState, PauseState> change)
        {
            lock (_gate)
            {
                var pause = change(_pause);
                if (_device is null || pause == _pause) return;
                _pause = pause; // first: it holds from now, also when the file cannot be written
                try { store.SavePause(pause); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* then only until a restart */ }
            }
        }

        public void SessionLocked(bool locked)
        {
            lock (_gate) _locked = locked;
            Raise();
        }

        public void Synced(SyncResult result)
        {
            if (Device is null) return; // unpaired while this round was under way
            if (result.Session is { } session)
                SetPause(p => p with
                {
                    Web = session.Paused,
                    WebUntil = session.PausedUntil is { } until ? new DateTimeOffset(DateTime.SpecifyKind(until, DateTimeKind.Utc)) : null,
                });
            _offline = result.Outcome == SyncOutcome.Offline;
            if (result.Outcome is SyncOutcome.Sent or SyncOutcome.NothingToSend) LastSync = DateTimeOffset.Now;
            LastMessage = result.Dropped > 0 ? $"{result.Dropped} block(s) were refused by the server: {result.Message}" : _offline ? "Offline: activity is kept and sent later." : null;
            Raise();
        }

        public void Captured() => Raise();

        private void Raise() => Changed?.Invoke();
    }
}
