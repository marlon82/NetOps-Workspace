using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace NetOps.Workspace.Services
{
    internal sealed class FavoriteFolderRecord
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string ParentId { get; set; }
    }

    internal sealed class FavoriteSessionRecord
    {
        public string Path { get; set; }
        public string FolderId { get; set; }
    }

    internal sealed class FavoriteSessionLayout
    {
        public int Version { get; set; } = 2;
        public List<FavoriteFolderRecord> Folders { get; set; } = new List<FavoriteFolderRecord>();
        public List<FavoriteSessionRecord> Sessions { get; set; } = new List<FavoriteSessionRecord>();
    }

    internal static class FavoriteSessionRepository
    {
        private static string FileName => NetOpsDataPath.Combine("Favorites.json");

        public static FavoriteSessionLayout LoadLayout(string sessionRoot)
        {
            try
            {
                if (!File.Exists(FileName)) return new FavoriteSessionLayout();
                var json = File.ReadAllText(FileName);
                using var document = JsonDocument.Parse(json);
                FavoriteSessionLayout layout;
                if (document.RootElement.ValueKind == JsonValueKind.Array)
                {
                    // Version 1 stored only a flat array of session paths. Keep it
                    // fully compatible and migrate it on the next write.
                    var paths = JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
                    layout = new FavoriteSessionLayout
                    {
                        Sessions = paths.Select(path => new FavoriteSessionRecord { Path = path }).ToList()
                    };
                }
                else
                {
                    layout = JsonSerializer.Deserialize<FavoriteSessionLayout>(json) ?? new FavoriteSessionLayout();
                }

                layout.Folders ??= new List<FavoriteFolderRecord>();
                layout.Sessions ??= new List<FavoriteSessionRecord>();
                layout.Folders = layout.Folders
                    .Where(folder => folder != null && !string.IsNullOrWhiteSpace(folder.Id) && !string.IsNullOrWhiteSpace(folder.Name))
                    .GroupBy(folder => folder.Id, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToList();
                var folderIds = new HashSet<string>(layout.Folders.Select(folder => folder.Id), StringComparer.OrdinalIgnoreCase);
                foreach (var folder in layout.Folders)
                    if (!string.IsNullOrWhiteSpace(folder.ParentId) && !folderIds.Contains(folder.ParentId)) folder.ParentId = null;

                layout.Sessions = layout.Sessions
                    .Where(item => item != null && !string.IsNullOrWhiteSpace(item.Path))
                    .Select(item => new FavoriteSessionRecord
                    {
                        Path = ResolvePath(sessionRoot, item.Path),
                        FolderId = !string.IsNullOrWhiteSpace(item.FolderId) && folderIds.Contains(item.FolderId) ? item.FolderId : null
                    })
                    .Where(item => PathExists(item.Path))
                    .GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToList();
                return layout;
            }
            catch { return new FavoriteSessionLayout(); }
        }

        public static List<string> Load(string sessionRoot) => LoadLayout(sessionRoot).Sessions.Select(item => item.Path).ToList();

        public static void Add(string sessionRoot, IEnumerable<string> paths, string folderId = null)
        {
            var layout = LoadLayout(sessionRoot);
            var validFolder = layout.Folders.Any(folder => string.Equals(folder.Id, folderId, StringComparison.OrdinalIgnoreCase)) ? folderId : null;
            foreach (var path in paths ?? Array.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(path) || !PathExists(path)) continue;
                var fullPath = Path.GetFullPath(path);
                var existing = layout.Sessions.FirstOrDefault(item => string.Equals(item.Path, fullPath, StringComparison.OrdinalIgnoreCase));
                if (existing == null) layout.Sessions.Add(new FavoriteSessionRecord { Path = fullPath, FolderId = validFolder });
            }
            Save(sessionRoot, layout);
        }

        public static void Move(string sessionRoot, string path, string folderId)
        {
            if (string.IsNullOrWhiteSpace(path) || !PathExists(path)) return;
            var layout = LoadLayout(sessionRoot);
            var validFolder = layout.Folders.Any(folder => string.Equals(folder.Id, folderId, StringComparison.OrdinalIgnoreCase)) ? folderId : null;
            var fullPath = Path.GetFullPath(path);
            var existing = layout.Sessions.FirstOrDefault(item => string.Equals(item.Path, fullPath, StringComparison.OrdinalIgnoreCase));
            if (existing == null) layout.Sessions.Add(new FavoriteSessionRecord { Path = fullPath, FolderId = validFolder });
            else existing.FolderId = validFolder;
            Save(sessionRoot, layout);
        }

        public static void Remove(string sessionRoot, IEnumerable<string> paths)
        {
            var layout = LoadLayout(sessionRoot);
            var removed = new HashSet<string>((paths ?? Array.Empty<string>()).Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
            layout.Sessions.RemoveAll(item => removed.Contains(item.Path));
            Save(sessionRoot, layout);
        }

        public static FavoriteFolderRecord CreateFolder(string sessionRoot, string name, string parentId)
        {
            var layout = LoadLayout(sessionRoot);
            var validParent = layout.Folders.Any(folder => string.Equals(folder.Id, parentId, StringComparison.OrdinalIgnoreCase)) ? parentId : null;
            var baseName = string.IsNullOrWhiteSpace(name) ? "New folder" : name.Trim();
            var uniqueName = UniqueFolderName(layout, baseName, validParent, null);
            var folder = new FavoriteFolderRecord { Id = Guid.NewGuid().ToString("N"), Name = uniqueName, ParentId = validParent };
            layout.Folders.Add(folder);
            Save(sessionRoot, layout);
            return folder;
        }

        public static void RenameFolder(string sessionRoot, string folderId, string name)
        {
            var layout = LoadLayout(sessionRoot);
            var folder = layout.Folders.FirstOrDefault(item => string.Equals(item.Id, folderId, StringComparison.OrdinalIgnoreCase));
            if (folder == null || string.IsNullOrWhiteSpace(name)) return;
            folder.Name = UniqueFolderName(layout, name.Trim(), folder.ParentId, folder.Id);
            Save(sessionRoot, layout);
        }

        public static bool MoveFolder(string sessionRoot, string folderId, string parentId)
        {
            var layout = LoadLayout(sessionRoot);
            var folder = layout.Folders.FirstOrDefault(item => string.Equals(item.Id, folderId, StringComparison.OrdinalIgnoreCase));
            if (folder == null || string.Equals(folderId, parentId, StringComparison.OrdinalIgnoreCase)) return false;
            var descendants = DescendantFolderIds(layout, folderId);
            if (!string.IsNullOrWhiteSpace(parentId) && descendants.Contains(parentId)) return false;
            var validParent = layout.Folders.Any(item => string.Equals(item.Id, parentId, StringComparison.OrdinalIgnoreCase)) ? parentId : null;
            folder.ParentId = validParent;
            folder.Name = UniqueFolderName(layout, folder.Name, validParent, folder.Id);
            Save(sessionRoot, layout);
            return true;
        }

        public static void DeleteFolder(string sessionRoot, string folderId)
        {
            var layout = LoadLayout(sessionRoot);
            var folder = layout.Folders.FirstOrDefault(item => string.Equals(item.Id, folderId, StringComparison.OrdinalIgnoreCase));
            if (folder == null) return;
            // Remove only the grouping container. Its sessions and direct child
            // folders are retained and moved one level upward.
            foreach (var item in layout.Sessions.Where(item => string.Equals(item.FolderId, folderId, StringComparison.OrdinalIgnoreCase))) item.FolderId = folder.ParentId;
            foreach (var child in layout.Folders.Where(item => string.Equals(item.ParentId, folderId, StringComparison.OrdinalIgnoreCase))) child.ParentId = folder.ParentId;
            layout.Folders.Remove(folder);
            Save(sessionRoot, layout);
        }

        private static HashSet<string> DescendantFolderIds(FavoriteSessionLayout layout, string folderId)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { folderId };
            var pending = new Queue<string>();
            pending.Enqueue(folderId);
            while (pending.Count > 0)
            {
                var parent = pending.Dequeue();
                foreach (var child in layout.Folders.Where(item => string.Equals(item.ParentId, parent, StringComparison.OrdinalIgnoreCase)))
                    if (result.Add(child.Id)) pending.Enqueue(child.Id);
            }
            return result;
        }

        private static string UniqueFolderName(FavoriteSessionLayout layout, string name, string parentId, string excludedId)
        {
            var candidate = name;
            for (var number = 2; layout.Folders.Any(folder =>
                     !string.Equals(folder.Id, excludedId, StringComparison.OrdinalIgnoreCase)
                     && string.Equals(folder.ParentId ?? string.Empty, parentId ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                     && string.Equals(folder.Name, candidate, StringComparison.CurrentCultureIgnoreCase)); number++)
                candidate = name + " " + number;
            return candidate;
        }

        private static string ResolvePath(string sessionRoot, string path) => Path.IsPathRooted(path)
            ? Path.GetFullPath(path)
            : Path.GetFullPath(Path.Combine(sessionRoot, path));

        private static void Save(string sessionRoot, FavoriteSessionLayout layout)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            layout.Version = 2;
            layout.Folders = layout.Folders.OrderBy(folder => folder.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            layout.Sessions = layout.Sessions
                .Where(item => !string.IsNullOrWhiteSpace(item.Path) && PathExists(item.Path))
                .GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase).Select(group => group.First())
                .Select(item => new FavoriteSessionRecord
                {
                    Path = Path.GetRelativePath(sessionRoot, Path.GetFullPath(item.Path)),
                    FolderId = item.FolderId
                })
                .OrderBy(item => item.Path, StringComparer.CurrentCultureIgnoreCase).ToList();
            File.WriteAllText(FileName, JsonSerializer.Serialize(layout, new JsonSerializerOptions { WriteIndented = true }));
        }

        private static bool PathExists(string path) => File.Exists(path) || Directory.Exists(path);
    }
}
