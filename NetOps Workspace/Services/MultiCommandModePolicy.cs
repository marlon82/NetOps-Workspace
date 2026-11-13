namespace ACLISessionManager.Wpf.Services
{
    internal enum MultiCommandModeAction
    {
        OpenSelector,
        FinalizeSelection
    }

    internal static class MultiCommandModePolicy
    {
        internal static bool Next(bool currentlyEnabled, int selectedSessions, MultiCommandModeAction action)
        {
            if (action == MultiCommandModeAction.OpenSelector) return true;
            return currentlyEnabled && selectedSessions > 0;
        }
    }
}
