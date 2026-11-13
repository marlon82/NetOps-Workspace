using System;
using System.IO;

namespace ACLISessionManager.Wpf.Services
{
    /// <summary>
    /// Resolves the NetOps data directory while preserving the historic
    /// ACLISessionManager directory for existing installations.
    /// </summary>
    internal static class NetOpsDataPath
    {
        const string CurrentFolderName = "NetOps Workspace";
        const string LegacyFolderName = "ACLISessionManager";

        public static string Root => Resolve(AppSettings.Load());

        public static string Resolve(AppSettings settings)
        {
            var configured = Path.GetFullPath(string.IsNullOrWhiteSpace(settings?.DataRoot)
                ? ApplicationDataPath.Root
                : settings.DataRoot);

            if (string.Equals(
                    Path.GetFileName(configured.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                    CurrentFolderName,
                    StringComparison.OrdinalIgnoreCase))
                return configured;

            var legacy = Path.Combine(configured, LegacyFolderName);
            var current = Path.Combine(configured, CurrentFolderName);
            return Directory.Exists(legacy) && !Directory.Exists(current) ? legacy : current;
        }

        public static string Combine(params string[] parts) => Append(Root, parts);

        public static string Combine(AppSettings settings, params string[] parts) =>
            Append(Resolve(settings), parts);

        static string Append(string root, string[] parts)
        {
            var result = root;
            foreach (var part in parts ?? Array.Empty<string>())
                result = Path.Combine(result, part);
            return result;
        }
    }
}
