namespace ACLISessionManager.Wpf.Services
{
    internal sealed class TerminalPagerInputState
    {
        public bool WaitingForNextPrompt { get; private set; }

        public void ContinuationSent(bool quit)
        {
            // A quit key ends paging immediately. Keeping the wait flag set would
            // swallow spaces typed in the next command until another prompt is seen.
            WaitingForNextPrompt = !quit;
        }

        public bool ShouldSuppressContinuationKey(bool atCommandPrompt)
        {
            if (!WaitingForNextPrompt) return false;
            if (!atCommandPrompt) return true;
            WaitingForNextPrompt = false;
            return false;
        }
    }
}
