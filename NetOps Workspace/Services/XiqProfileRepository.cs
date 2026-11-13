using ACLISessionManager.Wpf.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ACLISessionManager.Wpf.Services
{
    public static class XiqProfileRepository
    {
        private static readonly byte[] Header = Encoding.ASCII.GetBytes("DPAPI1");
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ACLI Session Manager XIQ-SE storage v1");
        private static readonly byte[] LegacyKey = Encoding.UTF8.GetBytes("DmbJ\\L~R#RMXiL54d0gY+oIrs7NtDfX8"), LegacyIv = Encoding.UTF8.GetBytes("vn@nUR50Z~uBQ-;3");
        private static readonly byte[] OldKey = Encoding.UTF8.GetBytes("0123456789ABCDEF0123456789ABCDEF"), OldIv = Encoding.UTF8.GetBytes("ABCDEF0123456789");
        public static string FileName => NetOpsDataPath.Combine("XIQ-SE-credentials.txt");
        public static bool IsLegacyFile => File.Exists(FileName) && !HasHeader(File.ReadAllBytes(FileName));

        public static List<XiqProfile> Load()
        {
            if (!File.Exists(FileName)) return new List<XiqProfile>();
            var bytes = File.ReadAllBytes(FileName);
            if (bytes.Length == 0) throw new InvalidDataException("The XIQ-SE profile file is empty. It was not overwritten.");
            string json;
            var legacy = !HasHeader(bytes);
            try
            {
                if (!legacy)
                {
                    var protectedBytes = bytes.Skip(Header.Length).ToArray();
                    json = Encoding.UTF8.GetString(ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser));
                }
                else json = DecryptLegacy(bytes, LegacyKey, LegacyIv) ?? DecryptLegacy(bytes, OldKey, OldIv) ?? throw new CryptographicException("The legacy XIQ-SE profiles could not be decrypted.");
                var certificateSettingPresent = ContainsProperty(json, nameof(XiqProfile.AcceptSelfSignedCertificate));
                var values = JsonSerializer.Deserialize<List<XiqProfile>>(json, JsonOptions);
                if (values == null) throw new InvalidDataException("The XIQ-SE profile data is invalid.");
                var namesMigrated = false;
                foreach (var profile in values)
                {
                    if (string.IsNullOrWhiteSpace(profile.Name))
                    {
                        profile.Name = profile.IP;
                        namesMigrated = true;
                    }
                    // Older NetOps versions accepted every XIQ-SE certificate. Keep
                    // existing profiles working, but persist the choice explicitly so
                    // every newly created profile remains secure by default.
                    if (!certificateSettingPresent) profile.AcceptSelfSignedCertificate = true;
                }
                if (legacy || namesMigrated || !certificateSettingPresent)
                {
                    var reason = legacy ? "before-DPAPI-migration"
                        : !certificateSettingPresent ? "before-certificate-setting-migration"
                        : "before-profile-name-migration";
                    BackupExisting(reason);
                    SaveInternal(values);
                }
                return values;
            }
            catch (Exception ex) when (!(ex is InvalidDataException))
            {
                throw new InvalidDataException("The XIQ-SE profile file could not be read and was not overwritten. " + ex.Message, ex);
            }
        }

        public static void Save(List<XiqProfile> values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            if (File.Exists(FileName))
            {
                Load(); // Never overwrite a file that cannot be read successfully.
                BackupExisting("before-change");
            }
            SaveInternal(values);
        }
        private static void SaveInternal(List<XiqProfile> values)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            var json = JsonSerializer.Serialize(values, JsonOptions);
            var protectedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(json), Entropy, DataProtectionScope.CurrentUser);
            var output = new byte[Header.Length + protectedBytes.Length]; Buffer.BlockCopy(Header, 0, output, 0, Header.Length); Buffer.BlockCopy(protectedBytes, 0, output, Header.Length, protectedBytes.Length);
            var temporary = FileName + ".new"; File.WriteAllBytes(temporary, output);
            try { if (File.Exists(FileName)) File.Replace(temporary, FileName, null); else File.Move(temporary, FileName); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        private static bool HasHeader(byte[] value) => value.Length > Header.Length && value.Take(Header.Length).SequenceEqual(Header);
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        private static bool ContainsProperty(string json, string propertyName)
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return false;
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                foreach (var property in item.EnumerateObject())
                    if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
        private static string DecryptLegacy(byte[] value, byte[] key, byte[] iv)
        {
            try { using (var aes = Aes.Create()) { aes.Key = key; aes.IV = iv; using (var decryptor = aes.CreateDecryptor()) return Encoding.UTF8.GetString(decryptor.TransformFinalBlock(value, 0, value.Length)); } }
            catch { return null; }
        }
        private static void BackupExisting(string reason)
        {
            var folder = Path.Combine(Path.GetDirectoryName(FileName), "Backups"); Directory.CreateDirectory(folder);
            var target = Path.Combine(folder, "XIQ-SE-credentials-" + reason + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".bak");
            File.Copy(FileName, target, false);
        }
    }
}
