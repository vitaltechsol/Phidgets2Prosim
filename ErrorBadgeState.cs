namespace Phidgets2Prosim
{
    /// <summary>
    /// Whether the taskbar error badge shows. It reacts to changes, not levels:
    /// on when an error is logged or the dashboard status turns Failed; off when the log is cleared / acknowledged or the
    /// dashboard status recovers. So whichever of the two the user deals with clears it, and the next problem sets it again.
    /// </summary>
    internal sealed class ErrorBadgeState
    {
        private int _unseenErrors;
        private bool _statusFailed;

        public bool Showing { get; private set; }

        /// <summary>The log's unseen error count changed. Returns <see cref="Showing"/>.</summary>
        public bool OnLogErrors(int unseen)
        {
            if (unseen > _unseenErrors) Showing = true;    // a new error
            else if (unseen == 0) Showing = false;         // log cleared or acknowledged
            _unseenErrors = unseen;
            return Showing;
        }

        /// <summary>The dashboard status was evaluated. Returns <see cref="Showing"/>.</summary>
        public bool OnStatus(bool failed)
        {
            if (failed && !_statusFailed) Showing = true;       // something went missing
            else if (!failed && _statusFailed) Showing = false; // it came back
            _statusFailed = failed;
            return Showing;
        }
    }
}
