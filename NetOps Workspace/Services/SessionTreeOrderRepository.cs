using ACLISessionManager.Wpf.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ACLISessionManager.Wpf.Services
{
    /// <summary>
    /// Persists the user-defined order of the session tree independently from the
    /// session files. This avoids renaming folders or INI files merely to control
    /// their visual position.
    /// </summary>
    internal static class SessionTreeOrderRepository
    {
        private static readonly object Sync = new object();
        private static string FileName => Path.Combine(ApplicationDataPath.Root, "session-tree-order.json");

        private sealed class OrderDocument
        {
            public Dictionary<string, List<string>> Parents { get; set; } =
                new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        }

        public static void Apply(IList<SessionNode> nodes, string parentPath)
        {
            if (nodes == null || nodes.Count == 0) return;
            var order = LoadOrder(parentPath);
            if (order.Count > 0)
            {
                var ranks = order.Select((path, index) => new { path, index })
                    .ToDictionary(item => item.path, item => item.index, StringComparer.OrdinalIgnoreCase);
                var original = nodes.Select((node, index) => new { node, index }).ToList();
                var sorted = original
                    .OrderBy(item => item.node.IsFavoriteFolder ? 0 : 1)
                    .ThenBy(item => Rank(item.node, ranks))
                    .ThenBy(item => item.index)
                    .Select(item => item.node)
                    .ToList();
                for (var index = 0; index < sorted.Count; index++) nodes[index] = sorted[index];
            }

            foreach (var folder in nodes.Where(node => node != null && node.IsFolder && !node.IsFavoriteContainer))
                Apply(folder.Children, folder.FilePath);
        }

        public static void Save(string parentPath, IEnumerable<SessionNode> nodes)
        {
            if (string.IsNullOrWhiteSpace(parentPath)) return;
            var paths = (nodes ?? Enumerable.Empty<SessionNode>())
                .Where(node => node != null && !node.IsFavoriteContainer && !string.IsNullOrWhiteSpace(node.FilePath))
                .Select(node => Normalize(node.FilePath))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            lock (Sync)
            {
                var document = Load();
                document.Parents[Normalize(parentPath)] = paths;
                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                var temporary = FileName + ".new";
                File.WriteAllText(temporary, JsonConvert.SerializeObject(document, Formatting.Indented));
                File.Move(temporary, FileName, true);
            }
        }

        private static int Rank(SessionNode node, IReadOnlyDictionary<string, int> ranks)
        {
            if (node == null || node.IsFavoriteFolder || string.IsNullOrWhiteSpace(node.FilePath)) return int.MaxValue;
            return ranks.TryGetValue(Normalize(node.FilePath), out var rank) ? rank : int.MaxValue - 1;
        }

        private static List<string> LoadOrder(string parentPath)
        {
            if (string.IsNullOrWhiteSpace(parentPath)) return new List<string>();
            lock (Sync)
            {
                var document = Load();
                return document.Parents.TryGetValue(Normalize(parentPath), out var order)
                    ? order ?? new List<string>()
                    : new List<string>();
            }
        }

        private static OrderDocument Load()
        {
            try
            {
                if (!File.Exists(FileName)) return new OrderDocument();
                var document = JsonConvert.DeserializeObject<OrderDocument>(File.ReadAllText(FileName)) ?? new OrderDocument();
                document.Parents = new Dictionary<string, List<string>>(
                    document.Parents ?? new Dictionary<string, List<string>>(), StringComparer.OrdinalIgnoreCase);
                return document;
            }
            catch { return new OrderDocument(); }
        }

        private static string Normalize(string path)
        {
            try { return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
            catch { return (path ?? string.Empty).Trim(); }
        }
    }
}
