using System;

namespace ACLISessionManager.Wpf.Services
{
    /// <summary>Relay UI availability. Relay API authentication remains protected by mTLS.</summary>
    internal static class RelayFeatureAccess
    {
        public static bool IsUnlocked => true;
        public static bool IsConfigured => true;
        public static event Action Changed;

        // Kept for binary/source compatibility with older integrations. No password is evaluated.
        public static bool Unlock(string password = null)
        {
            Changed?.Invoke();
            return true;
        }

        // Relay access is part of the standard UI and can no longer be locked.
        public static void Lock() => Changed?.Invoke();
    }
}
