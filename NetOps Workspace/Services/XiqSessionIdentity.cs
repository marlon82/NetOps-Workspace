using System;
using System.IO;
using System.Linq;

namespace ACLISessionManager.Wpf.Services
{
    /// <summary>
    /// Builds stable storage identities for sessions synchronized from XIQ-SE.
    /// Display names are deliberately kept separate because XIQ-SE permits equal
    /// sysName values for devices that have different management addresses.
    /// </summary>
    internal static class XiqSessionIdentity
    {
        internal static string FileName(string deviceName, string host, bool duplicateName)
        {
            var safeName = Safe(deviceName);
            if (!duplicateName) return safeName + ".ini";

            var safeHost = Safe(NetworkAddress.NormalizeHost(host));
            if (string.IsNullOrWhiteSpace(safeHost)) safeHost = "unknown address";
            return safeName + " [" + safeHost + "].ini";
        }

        internal static string CollisionKey(string sitePath, string deviceName)
        {
            var normalizedSite = (sitePath ?? string.Empty).Replace("/World", string.Empty).Trim('/');
            var safeSite = string.Join("\\", normalizedSite
                .Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(Safe));
            return safeSite + "|" + Safe(deviceName);
        }

        private static string Safe(string value)
        {
            value ??= string.Empty;
            foreach (var character in Path.GetInvalidFileNameChars()) value = value.Replace(character, '_');
            return value.Trim();
        }
    }
}
