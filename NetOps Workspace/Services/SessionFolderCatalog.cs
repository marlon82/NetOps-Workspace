using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ACLISessionManager.Wpf.Services
{
    internal static class SessionFolderCatalog
    {
        public static IReadOnlyList<string> RelativeFolders(string root)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return Array.Empty<string>();
            return Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(root, path))
                .OrderBy(path => path, NaturalStringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        public static string CreateUnique(string root, string name)
        {
            if (string.IsNullOrWhiteSpace(root)) throw new ArgumentException("The sessions folder is unavailable.", nameof(root));
            name = (name ?? string.Empty).Trim();
            if (name.Length == 0 || name == "." || name == ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains(Path.DirectorySeparatorChar) || name.Contains(Path.AltDirectorySeparatorChar))
                throw new ArgumentException("Please enter a valid folder name.", nameof(name));
            Directory.CreateDirectory(root);
            var target = Path.Combine(root, name);
            for (var number = 2; Directory.Exists(target); number++) target = Path.Combine(root, name + " " + number);
            Directory.CreateDirectory(target);
            return target;
        }
    }
}
