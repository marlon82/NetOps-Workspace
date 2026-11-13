using System;
using System.IO;
using System.Linq;

namespace ACLISessionManager.Wpf.Services
{
    internal static class XiqProfilePath
    {
        public static string Resolve(string sessionsRoot, string profilePath)
        {
            var root = Path.GetFullPath(sessionsRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var parts = (profilePath ?? "").Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(part => part != ".").ToArray();
            if (parts.Any(part => part == "..")) throw new InvalidDataException("The XIQ-SE profile path must stay inside the Sessions folder.");
            var resolved = parts.Aggregate(root, (path, part) => Path.Combine(path, SafePart(part)));
            resolved = Path.GetFullPath(resolved);
            if (!resolved.Equals(root, StringComparison.OrdinalIgnoreCase) && !resolved.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The XIQ-SE profile path must stay inside the Sessions folder.");
            return resolved;
        }

        public static string Relative(string sessionsRoot, string folderPath) => Path.GetRelativePath(Path.GetFullPath(sessionsRoot), Path.GetFullPath(folderPath));

        private static string SafePart(string value)
        {
            foreach (var character in Path.GetInvalidFileNameChars()) value = value.Replace(character, '_');
            return value.Trim();
        }
    }
}
