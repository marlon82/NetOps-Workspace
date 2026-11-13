using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ACLISessionManager.Wpf.Services
{
    internal sealed class SessionSyncPreferenceStore
    {
        private static readonly string[] PreservedKeys = { "connectionroute", "interactive", "sockets", "containingwindow", "httpsport", "webprotocol", "snmpprofileid", "discoverysshprofileid", "profile", "username", "password" };
        private readonly string root;
        private readonly Dictionary<string, Dictionary<string, string>> byPath = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Dictionary<string, string>> byHost = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Dictionary<string, string>> byProviderId = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> folderRoutes = new(StringComparer.OrdinalIgnoreCase);

        private SessionSyncPreferenceStore(string root) => this.root = Path.GetFullPath(root);

        public static SessionSyncPreferenceStore Capture(string root)
        {
            var store = new SessionSyncPreferenceStore(root);
            if (!Directory.Exists(root)) return store;
            foreach (var folderFile in Directory.EnumerateFiles(root, "__FolderData__.ini", SearchOption.AllDirectories))
            {
                var folder = Path.GetDirectoryName(folderFile);
                var route = FolderSettingsRepository.Load(folder).ConnectionRoute;
                if (!string.IsNullOrEmpty(route) && !route.Equals("Default", StringComparison.OrdinalIgnoreCase)) store.folderRoutes[Path.GetRelativePath(store.root, folder)] = route;
            }
            foreach (var file in Directory.EnumerateFiles(root, "*.ini", SearchOption.AllDirectories).Where(path => !path.EndsWith("__FolderData__.ini", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    var values = Read(file);
                    var preferences = PreservedKeys.Where(values.ContainsKey).ToDictionary(key => key, key => values[key], StringComparer.OrdinalIgnoreCase);
                    if (preferences.Count == 0) continue;
                    store.byPath[store.Relative(file)] = preferences;
                    AddUnique(store.byHost, Value(values, "host"), preferences);
                    AddUnique(store.byProviderId, Value(values, "fabricnavigatorid"), preferences);
                }
                catch { }
            }
            return store;
        }

        public string[] Restore(string file, string[] generatedLines, string providerId, string host)
        {
            Dictionary<string, string> preferences = null;
            if (!byPath.TryGetValue(Relative(file), out preferences) && !string.IsNullOrWhiteSpace(providerId)) byProviderId.TryGetValue(providerId.Trim(), out preferences);
            if (preferences == null && !string.IsNullOrWhiteSpace(host)) byHost.TryGetValue(host.Trim(), out preferences);
            if (preferences == null) return generatedLines;
            foreach (var key in PreservedKeys) if (preferences.TryGetValue(key, out var value)) generatedLines = Set(generatedLines, key, value);
            return generatedLines;
        }

        public void RestoreFolderRoutes()
        {
            foreach (var pair in folderRoutes)
            {
                var folder = Path.Combine(root, pair.Key);
                if (!Directory.Exists(folder)) continue;
                var settings = FolderSettingsRepository.Load(folder); settings.ConnectionRoute = pair.Value;
                FolderSettingsRepository.Save(folder, settings);
            }
        }

        private string Relative(string file) => Path.GetRelativePath(root, Path.GetFullPath(file)).Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        private static Dictionary<string, string> Read(string file) => File.ReadLines(file, Encoding.Default)
            .Select(line => new { Line = line, Separator = line.IndexOf('=') }).Where(item => item.Separator > 0)
            .GroupBy(item => item.Line.Substring(0, item.Separator).Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last().Line.Substring(group.Last().Separator + 1), StringComparer.OrdinalIgnoreCase);
        private static string Value(Dictionary<string, string> values, string key) => values.TryGetValue(key, out var value) ? value : "";
        private static void AddUnique(Dictionary<string, Dictionary<string, string>> target, string key, Dictionary<string, string> value)
        {
            if (string.IsNullOrWhiteSpace(key)) return;
            key = key.Trim();
            if (target.ContainsKey(key)) target[key] = null;
            else target[key] = value;
        }
        private static string[] Set(string[] lines, string key, string value)
        {
            for (var index = 0; index < lines.Length; index++)
            {
                if (!lines[index].StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)) continue;
                lines[index] = key + "=" + (value ?? "");
                return lines;
            }
            return lines.Concat(new[] { key + "=" + (value ?? "") }).ToArray();
        }
    }
}
