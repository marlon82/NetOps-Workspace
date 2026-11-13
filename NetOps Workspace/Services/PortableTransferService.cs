using ACLISessionManager.Wpf.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ACLISessionManager.Wpf.Services
{
    public sealed class PortableTransferResult { public int Sessions { get; set; } public int Profiles { get; set; } public int XiqProfiles { get; set; } public string BackupFile { get; set; } }
    public sealed class PortablePackage { public int Version { get; set; } public DateTime CreatedUtc { get; set; } public List<PortableSession> Sessions { get; set; } = new List<PortableSession>(); public List<PortableProfile> Profiles { get; set; } = new List<PortableProfile>(); public List<XiqProfile> XiqProfiles { get; set; } = new List<XiqProfile>(); }
    public sealed class PortableSession { public string RelativePath { get; set; } public Dictionary<string, string> Values { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
    public sealed class PortableProfile { public int Id { get; set; } public string Name { get; set; } public string User { get; set; } public string Password { get; set; } }

    public static class PortableTransferService
    {
        private static readonly byte[] Header = Encoding.ASCII.GetBytes("ACLIPORT1");
        private const int Iterations = 200000;

        public static PortableTransferResult Export(string fileName, string password)
        {
            var dataRoot = NetOpsDataPath.Root; var sessionRoot = Path.Combine(dataRoot, "Sessions");
            var package = new PortablePackage { Version = 1, CreatedUtc = DateTime.UtcNow };
            foreach (var profile in ProfileRepository.Load().Where(value => value.Id != 0)) package.Profiles.Add(new PortableProfile { Id = profile.Id, Name = profile.Name, User = profile.User, Password = ProfileRepository.DecryptPassword(profile.EncryptedPassword) });
            if (Directory.Exists(sessionRoot)) foreach (var file in Directory.EnumerateFiles(sessionRoot, "*.ini", SearchOption.AllDirectories)) { var values = ReadValues(file); if (values.TryGetValue("password", out var stored) && !string.IsNullOrWhiteSpace(stored)) values["password"] = ProfileRepository.DecryptPassword(stored); package.Sessions.Add(new PortableSession { RelativePath = file.Substring(sessionRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), Values = values }); }
            if (File.Exists(XiqProfileRepository.FileName)) package.XiqProfiles = XiqProfileRepository.Load();
            var json = JsonSerializer.Serialize(package); File.WriteAllBytes(fileName, Encrypt(Encoding.UTF8.GetBytes(json), password));
            return new PortableTransferResult { Sessions = package.Sessions.Count, Profiles = package.Profiles.Count, XiqProfiles = package.XiqProfiles.Count };
        }

        public static PortableTransferResult Import(string fileName, string password)
        {
            var json = Encoding.UTF8.GetString(Decrypt(File.ReadAllBytes(fileName), password)); var package = JsonSerializer.Deserialize<PortablePackage>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (package == null || package.Version != 1) throw new InvalidDataException("The transfer package version is not supported.");
            var dataRoot = NetOpsDataPath.Root; Directory.CreateDirectory(dataRoot); var backup = Backup(dataRoot);
            var profiles = ProfileRepository.Load().Where(value => value.Id != 0).ToList(); var idMap = new Dictionary<int, int>();
            foreach (var imported in package.Profiles ?? new List<PortableProfile>()) { var target = profiles.FirstOrDefault(value => string.Equals(value.Name, imported.Name, StringComparison.OrdinalIgnoreCase)); if (target == null) { target = new ConnectionProfile { Id = profiles.Any() ? profiles.Max(value => value.Id) + 1 : 1 }; profiles.Add(target); } target.Name = imported.Name; target.User = imported.User; target.EncryptedPassword = ProfileRepository.EncryptPassword(imported.Password); idMap[imported.Id] = target.Id; }
            ProfileRepository.Save(profiles);
            var sessionRoot = Path.Combine(dataRoot, "Sessions"); Directory.CreateDirectory(sessionRoot);
            foreach (var imported in package.Sessions ?? new List<PortableSession>()) { var relative = (imported.RelativePath ?? "").Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar); var target = Path.GetFullPath(Path.Combine(sessionRoot, relative)); var rootPrefix = Path.GetFullPath(sessionRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar; if (!target.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) || !target.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The package contains an invalid session path."); var values = imported.Values ?? new Dictionary<string, string>(); if (values.TryGetValue("profile", out var oldText) && int.TryParse(oldText, out var oldId) && idMap.TryGetValue(oldId, out var newId)) values["profile"] = newId.ToString(); if (values.TryGetValue("password", out var clear) && !string.IsNullOrEmpty(clear)) values["password"] = ProfileRepository.EncryptPassword(clear); Directory.CreateDirectory(Path.GetDirectoryName(target)); File.WriteAllLines(target, values.Select(value => value.Key + "=" + value.Value), Encoding.Default); }
            var xiq = XiqProfileRepository.Load(); foreach (var imported in package.XiqProfiles ?? new List<XiqProfile>()) { var existing = xiq.FirstOrDefault(value => string.Equals(value.IP, imported.IP, StringComparison.OrdinalIgnoreCase) && string.Equals(value.User, imported.User, StringComparison.OrdinalIgnoreCase)); if (existing != null) xiq.Remove(existing); xiq.Add(imported); } if ((package.XiqProfiles ?? new List<XiqProfile>()).Count > 0) XiqProfileRepository.Save(xiq);
            return new PortableTransferResult { Sessions = package.Sessions?.Count ?? 0, Profiles = package.Profiles?.Count ?? 0, XiqProfiles = package.XiqProfiles?.Count ?? 0, BackupFile = backup };
        }

        private static Dictionary<string, string> ReadValues(string file) { var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (var line in File.ReadAllLines(file, Encoding.Default)) { var separator = line.IndexOf('='); if (separator > 0) result[line.Substring(0, separator)] = line.Substring(separator + 1); } return result; }
        private static string Backup(string dataRoot) { if (!Directory.EnumerateFileSystemEntries(dataRoot).Any()) return null; var folder = Path.Combine(dataRoot, "Backups"); Directory.CreateDirectory(folder); var target = Path.Combine(folder, "before-portable-import-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".zip"); using (var archive = ZipFile.Open(target, ZipArchiveMode.Create)) foreach (var file in Directory.EnumerateFiles(dataRoot, "*", SearchOption.AllDirectories).Where(value => !value.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))) archive.CreateEntryFromFile(file, file.Substring(dataRoot.Length).TrimStart(Path.DirectorySeparatorChar), CompressionLevel.Optimal); return target; }
        private static byte[] Encrypt(byte[] clear, string password) { var salt = Random(16); var iv = Random(16); byte[] cipher; var material = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 64); using (var aes = Aes.Create()) { aes.Key = material.Take(32).ToArray(); aes.IV = iv; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7; using (var transform = aes.CreateEncryptor()) cipher = transform.TransformFinalBlock(clear, 0, clear.Length); } var authenticated = Header.Concat(salt).Concat(iv).Concat(cipher).ToArray(); using (var hmac = new HMACSHA256(material.Skip(32).Take(32).ToArray())) return authenticated.Concat(hmac.ComputeHash(authenticated)).ToArray(); }
        private static byte[] Decrypt(byte[] input, string password) { if (input.Length < Header.Length + 64 || !input.Take(Header.Length).SequenceEqual(Header)) throw new InvalidDataException("This is not a valid ACLI transfer package."); var salt = input.Skip(Header.Length).Take(16).ToArray(); var iv = input.Skip(Header.Length + 16).Take(16).ToArray(); var cipher = input.Skip(Header.Length + 32).Take(input.Length - Header.Length - 64).ToArray(); var tag = input.Skip(input.Length - 32).ToArray(); var material = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 64); var authenticated = input.Take(input.Length - 32).ToArray(); byte[] expected; using (var hmac = new HMACSHA256(material.Skip(32).Take(32).ToArray())) expected = hmac.ComputeHash(authenticated); if (!CryptographicOperations.FixedTimeEquals(tag, expected)) throw new CryptographicException("The password is incorrect or the package has been modified."); using (var aes = Aes.Create()) { aes.Key = material.Take(32).ToArray(); aes.IV = iv; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7; using (var transform = aes.CreateDecryptor()) return transform.TransformFinalBlock(cipher, 0, cipher.Length); } }
        private static byte[] Random(int length) { var value = new byte[length]; using (var random = RandomNumberGenerator.Create()) random.GetBytes(value); return value; }
    }
}
