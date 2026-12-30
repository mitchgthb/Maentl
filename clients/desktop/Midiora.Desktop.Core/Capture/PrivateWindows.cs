namespace Midiora.Desktop.Core.Capture
{
    /// <summary>One window on the screen. With its process, as Windows gives numbers of closed windows out again.</summary>
    public readonly record struct WindowId(nint Handle, uint ProcessId);

    /// <summary>
    /// "Don't record this window": the windows the user picked in the tray menu, until the user takes that back, the window
    /// closes or Midiora stops. In memory only, never on disk or on the server, and without titles: the menu
    /// asks Windows for those when it opens.
    /// </summary>
    public sealed class PrivateWindows(Func<WindowId, bool> isOpen)
    {
        /// <summary>As many as the menu offers, next to the ones that are private already.</summary>
        public const int Offered = 6;

        private readonly Lock _gate = new();
        private readonly HashSet<WindowId> _private = [];
        private readonly List<(WindowId Window, string App)> _seen = []; // the last one used first

        /// <summary>This window is in front now. True: it is private, so nothing about it may go any further.</summary>
        /// <param name="offer">False for the taskbar and the like, which nobody would pick.</param>
        public bool Seen(WindowId window, string app, bool offer = true)
        {
            lock (_gate)
            {
                ForgetClosed();
                var known = _private.Contains(window);
                if (offer && !(_seen.Count > 0 && _seen[0] == (window, app)))
                {
                    _seen.RemoveAll(s => s.Window == window);
                    _seen.Insert(0, (window, app));
                    for (var i = _seen.Count - 1; i >= Offered; i--)
                        if (!_private.Contains(_seen[i].Window)) _seen.RemoveAt(i); // a private one stays, so that it can be taken back
                }
                return known;
            }
        }

        public void Set(WindowId window, bool isPrivate)
        {
            lock (_gate)
            {
                if (!isPrivate) _private.Remove(window);
                else if (isOpen(window)) _private.Add(window);
            }
        }

        public IReadOnlyList<(WindowId Window, string App, bool Private)> List()
        {
            lock (_gate)
            {
                ForgetClosed();
                return [.. _seen.Select(s => (s.Window, s.App, _private.Contains(s.Window)))];
            }
        }

        public int Count { get { lock (_gate) { ForgetClosed(); return _private.Count; } } }

        private void ForgetClosed()
        {
            _private.RemoveWhere(w => !isOpen(w));
            _seen.RemoveAll(s => !isOpen(s.Window));
        }
    }
}
