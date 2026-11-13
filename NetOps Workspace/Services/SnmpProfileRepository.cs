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
    public static class SnmpProfileRepository
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("NetOps Workspace SNMP profiles v1");
        private static readonly byte[] Header = Encoding.ASCII.GetBytes("NWSP1");
        private static string FileName => NetOpsDataPath.Combine("SnmpProfiles.secure");
        public static string StoragePath => FileName;

        public static List<SnmpProfile> Load()
        {
            if (!File.Exists(FileName))
            {
                var defaults = new List<SnmpProfile> { new SnmpProfile { Id = Guid.NewGuid().ToString("N"), Name = "public", Version = "SNMPv2c", Community = "public", SecurityLevel = "community", UseForDiscovery = true } };
                Save(defaults);
                return defaults;
            }
            try
            {
                var bytes = File.ReadAllBytes(FileName);
                if (bytes.Length <= Header.Length || !bytes.Take(Header.Length).SequenceEqual(Header)) return new List<SnmpProfile>();
                var clear = ProtectedData.Unprotect(bytes.Skip(Header.Length).ToArray(), Entropy, DataProtectionScope.CurrentUser);
                return JsonSerializer.Deserialize<List<SnmpProfile>>(clear, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new List<SnmpProfile>();
            }
            catch { return new List<SnmpProfile>(); }
        }

        public static void Save(IEnumerable<SnmpProfile> profiles)
        {
            var list = (profiles ?? Enumerable.Empty<SnmpProfile>()).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            var clear = JsonSerializer.SerializeToUtf8Bytes(list);
            var encrypted = ProtectedData.Protect(clear, Entropy, DataProtectionScope.CurrentUser);
            var output = Header.Concat(encrypted).ToArray();
            var temporary = FileName + ".new";
            File.WriteAllBytes(temporary, output);
            if (File.Exists(FileName)) File.Replace(temporary, FileName, null, true); else File.Move(temporary, FileName);
        }
    }
}
