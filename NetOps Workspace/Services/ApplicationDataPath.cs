using System;
using System.IO;

namespace ACLISessionManager.Wpf.Services
{
    internal static class ApplicationDataPath
    {
        static readonly object Sync = new();
        static bool migrationChecked;
        static string resolvedRoot;

        public static string Root
        {
            get
            {
                EnsureLegacyDataMigrated();
                return resolvedRoot;
            }
        }

        static void EnsureLegacyDataMigrated()
        {
            lock (Sync)
            {
                if (migrationChecked)
                    return;
                migrationChecked = true;

                var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                var legacyRoot = Path.Combine(roaming, "ACLI Session Manager");
                var targetRoot = Path.Combine(roaming, "NetOps Workspace");
                resolvedRoot = targetRoot;
                if (!Directory.Exists(legacyRoot))
                    return;
                try
                {
                    Directory.CreateDirectory(targetRoot);
                    CopyMissingFiles(legacyRoot, targetRoot);
                }
                catch
                {
                    // Preserve access to the existing configuration if the new
                    // roaming folder cannot be created or copied for any reason.
                    resolvedRoot = legacyRoot;
                }
            }
        }

        static void CopyMissingFiles(string source, string target)
        {
            foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(source, directory);
                Directory.CreateDirectory(Path.Combine(target, relative));
            }
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(source, file);
                var destination = Path.Combine(target, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                if (!File.Exists(destination))
                    File.Copy(file, destination, false);
            }
        }
    }
}
