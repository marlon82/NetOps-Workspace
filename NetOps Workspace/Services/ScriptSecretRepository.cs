using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NetOps.Workspace.Services
{
    internal sealed class ScriptSecret
    {
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
    }

    internal static class ScriptSecretRepository
    {
        private static readonly string FileName = Path.Combine(ApplicationDataPath.Root, "ScriptSecrets.secure");
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("NetOps Workspace global script secrets v1");
        private static readonly Regex ValidName = new("^[A-Za-z_][A-Za-z0-9_.-]{0,79}$", RegexOptions.Compiled);

        internal static List<ScriptSecret> Load()
        {
            if (!File.Exists(FileName)) return new List<ScriptSecret>();
            try
            {
                var clear = ProtectedData.Unprotect(File.ReadAllBytes(FileName), Entropy, DataProtectionScope.CurrentUser);
                return JsonSerializer.Deserialize<List<ScriptSecret>>(clear, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                    ?.Where(item => item != null && !string.IsNullOrWhiteSpace(item.Name)).OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToList()
                    ?? new List<ScriptSecret>();
            }
            catch (Exception error)
            {
                throw new InvalidDataException("The global script secrets could not be decrypted for the current Windows user.", error);
            }
        }

        internal static void Save(IEnumerable<ScriptSecret> secrets)
        {
            var values = (secrets ?? Array.Empty<ScriptSecret>()).Select(item => new ScriptSecret
            {
                Name = NormalizeName(item.Name),
                Description = (item.Description ?? string.Empty).Trim(),
                Value = item.Value ?? string.Empty
            }).OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var duplicate = values.GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1);
            if (duplicate != null) throw new InvalidDataException("Duplicate global script secret: " + duplicate.Key);
            Directory.CreateDirectory(ApplicationDataPath.Root);
            var protectedBytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(values), Entropy, DataProtectionScope.CurrentUser);
            var temporary = FileName + ".tmp";
            File.WriteAllBytes(temporary, protectedBytes);
            File.Move(temporary, FileName, true);
        }

        internal static string Resolve(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            return Load().FirstOrDefault(item => string.Equals(item.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))?.Value ?? string.Empty;
        }

        internal static string NormalizeName(string name)
        {
            var result = (name ?? string.Empty).Trim();
            if (!ValidName.IsMatch(result)) throw new InvalidDataException("Secret names must start with a letter or underscore and may contain letters, numbers, dot, underscore and hyphen.");
            return result;
        }
    }
}
