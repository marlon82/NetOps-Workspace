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
    public static class FabricNavigatorProfileRepository
    {
        private static readonly byte[] Header = Encoding.ASCII.GetBytes("DPAPI1");
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ACLI Session Manager FabricNavigator storage v1");
        public static string FileName => NetOpsDataPath.Combine("FabricNavigator-credentials.dat");

        public static List<FabricNavigatorProfile> Load()
        {
            if (!File.Exists(FileName)) return new List<FabricNavigatorProfile>();
            var bytes = File.ReadAllBytes(FileName);
            if (bytes.Length <= Header.Length || !bytes.Take(Header.Length).SequenceEqual(Header)) throw new InvalidDataException("The FabricNavigator profile file is invalid and was not overwritten.");
            try
            {
                var json = Encoding.UTF8.GetString(ProtectedData.Unprotect(bytes.Skip(Header.Length).ToArray(), Entropy, DataProtectionScope.CurrentUser));
                return JsonSerializer.Deserialize<List<FabricNavigatorProfile>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new List<FabricNavigatorProfile>();
            }
            catch (Exception ex) { throw new InvalidDataException("The FabricNavigator profiles could not be decrypted for this Windows user.", ex); }
        }

        public static void Save(List<FabricNavigatorProfile> profiles)
        {
            if (profiles == null) throw new ArgumentNullException(nameof(profiles));
            if (File.Exists(FileName)) Load();
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            var json = JsonSerializer.Serialize(profiles);
            var protectedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(json), Entropy, DataProtectionScope.CurrentUser);
            var output = new byte[Header.Length + protectedBytes.Length];
            Buffer.BlockCopy(Header, 0, output, 0, Header.Length); Buffer.BlockCopy(protectedBytes, 0, output, Header.Length, protectedBytes.Length);
            var temporary = FileName + ".new"; File.WriteAllBytes(temporary, output);
            try { if (File.Exists(FileName)) File.Replace(temporary, FileName, null); else File.Move(temporary, FileName); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
