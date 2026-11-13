using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace ACLISessionManager.Wpf.Services
{
    internal sealed class RelayTransferPreview
    {
        public string Name { get; init; }
        public string ApiUrl { get; init; }
        public string ExistingProfileName { get; init; }
        public bool ReplacesExisting => !string.IsNullOrWhiteSpace(ExistingProfileName);
    }

    internal sealed class RelayTransferImportResult
    {
        public RelayProfile Profile { get; init; }
        public bool ReplacedExisting { get; init; }
    }

    internal sealed class RelayImportConflictException : InvalidOperationException
    {
        public RelayImportConflictException(string profileName) : base("A Relay profile for this API already exists: " + profileName) { }
    }

    internal static class RelayTransferService
    {
        static readonly byte[] Header = Encoding.ASCII.GetBytes("NETOPSRELAY1");
        const int SaltLength = 16;
        const int NonceLength = 12;
        const int TagLength = 16;
        const int Iterations = 350000;
        const int MaximumPackageBytes = 64 * 1024 * 1024;
        const int MaximumPfxBytes = 32 * 1024 * 1024;

        public static void Export(string fileName, string password, RelayProfile profile)
        {
            ValidatePassword(password);
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            profile.Validate();
            var info = new FileInfo(profile.ClientCertificatePath);
            if (info.Length <= 0 || info.Length > MaximumPfxBytes) throw new InvalidDataException("The client certificate is empty or too large for a Relay package.");
            var pfx = File.ReadAllBytes(info.FullName);
            byte[] clear = null;
            try
            {
                ValidatePfx(pfx, profile.ClientCertificatePassword);
                var package = new RelayTransferPackage
                {
                    Version = 1,
                    CreatedUtc = DateTime.UtcNow,
                    Profile = RelayTransferProfile.From(profile),
                    ClientPfx = Convert.ToBase64String(pfx)
                };
                clear = JsonSerializer.SerializeToUtf8Bytes(package);
                var encrypted = Encrypt(clear, password);
                var fullPath = Path.GetFullPath(fileName);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                var temporary = fullPath + ".new";
                try
                {
                    File.WriteAllBytes(temporary, encrypted);
                    File.Move(temporary, fullPath, true);
                }
                finally { TryDelete(temporary); }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(pfx);
                if (clear != null) CryptographicOperations.ZeroMemory(clear);
            }
        }

        public static RelayTransferPreview Preview(string fileName, string password)
        {
            var package = ReadPackage(fileName, password);
            var existing = FindExisting(package.Profile.ApiUrl);
            return new RelayTransferPreview { Name = package.Profile.Name, ApiUrl = package.Profile.ApiUrl, ExistingProfileName = existing?.Name };
        }

        public static RelayTransferImportResult Import(string fileName, string password, bool replaceExisting)
        {
            var package = ReadPackage(fileName, password);
            var pfx = Convert.FromBase64String(package.ClientPfx);
            try
            {
                if (pfx.Length <= 0 || pfx.Length > MaximumPfxBytes) throw new InvalidDataException("The Relay package contains an invalid client certificate.");
                ValidatePfx(pfx, package.Profile.ClientCertificatePassword);
                var profiles = RelayProfileRepository.Load();
                var existing = FindExisting(package.Profile.ApiUrl, profiles);
                if (existing != null && !replaceExisting) throw new RelayImportConflictException(existing.Name);
                var id = existing?.Id ?? Guid.NewGuid().ToString("N");
                var profile = package.Profile.ToProfile(id);
                if (existing == null) profile.Name = UniqueName(profile.Name, profiles);
                profile.IsDefault = profile.IsDefault && !profiles.Any(value => value.IsDefault && value.Id != existing?.Id);

                var certificateDirectory = Path.Combine(ApplicationDataPath.Root, "RelayCertificates");
                SecureDirectory(certificateDirectory);
                var certificatePath = Path.Combine(certificateDirectory, id + "-" + Guid.NewGuid().ToString("N") + ".pfx");
                var temporary = certificatePath + ".new";
                try
                {
                    File.WriteAllBytes(temporary, pfx);
                    File.Move(temporary, certificatePath);
                    profile.ClientCertificatePath = certificatePath;
                    profile.Validate();
                    if (existing != null) profiles.Remove(existing);
                    profiles.Add(profile);
                    RelayProfileRepository.Save(profiles);
                    RelayTcpBridge.CloseAll();
                }
                catch
                {
                    TryDelete(temporary);
                    TryDelete(certificatePath);
                    throw;
                }
                if (existing != null && !string.Equals(existing.ClientCertificatePath, certificatePath, StringComparison.OrdinalIgnoreCase))
                    TryDeleteManagedCertificate(existing.ClientCertificatePath);
                return new RelayTransferImportResult { Profile = profile, ReplacedExisting = existing != null };
            }
            finally { CryptographicOperations.ZeroMemory(pfx); }
        }

        static RelayTransferPackage ReadPackage(string fileName, string password)
        {
            ValidatePassword(password);
            var info = new FileInfo(fileName ?? string.Empty);
            if (!info.Exists) throw new FileNotFoundException("Select an existing Relay package.", fileName);
            if (info.Length <= 0 || info.Length > MaximumPackageBytes) throw new InvalidDataException("The Relay package is empty or too large.");
            var encrypted = File.ReadAllBytes(info.FullName);
            var clear = Decrypt(encrypted, password);
            try
            {
                var package = JsonSerializer.Deserialize<RelayTransferPackage>(clear, new JsonSerializerOptions { PropertyNameCaseInsensitive = true, MaxDepth = 16 });
                ValidatePackage(package);
                return package;
            }
            finally { CryptographicOperations.ZeroMemory(clear); }
        }

        static void ValidatePackage(RelayTransferPackage package)
        {
            if (package?.Version != 1 || package.Profile == null || string.IsNullOrWhiteSpace(package.ClientPfx)) throw new InvalidDataException("This Relay package version is not supported.");
            var candidate = package.Profile.ToProfile("preview");
            candidate.ClientCertificatePath = Path.GetTempFileName();
            try { candidate.Validate(); }
            finally { TryDelete(candidate.ClientCertificatePath); }
            byte[] pfx;
            try { pfx = Convert.FromBase64String(package.ClientPfx); }
            catch (FormatException ex) { throw new InvalidDataException("The Relay package contains invalid certificate data.", ex); }
            try { if (pfx.Length <= 0 || pfx.Length > MaximumPfxBytes) throw new InvalidDataException("The Relay package contains an invalid client certificate."); }
            finally { CryptographicOperations.ZeroMemory(pfx); }
        }

        static void ValidatePfx(byte[] pfx, string password)
        {
            try
            {
                using var certificate = X509CertificateLoader.LoadPkcs12(pfx, password ?? string.Empty, X509KeyStorageFlags.EphemeralKeySet);
                if (!certificate.HasPrivateKey) throw new InvalidDataException("The Relay client certificate does not contain a private key.");
            }
            catch (CryptographicException ex) { throw new InvalidDataException("The Relay client certificate or its embedded password is invalid.", ex); }
        }

        static RelayProfile FindExisting(string apiUrl, IEnumerable<RelayProfile> profiles = null)
        {
            var origin = NormalizeOrigin(apiUrl);
            return (profiles ?? RelayProfileRepository.Load()).FirstOrDefault(value => string.Equals(NormalizeOrigin(value.ApiUrl), origin, StringComparison.OrdinalIgnoreCase));
        }

        static string NormalizeOrigin(string value) => (value ?? string.Empty).Trim().TrimEnd('/');
        static string UniqueName(string name, IEnumerable<RelayProfile> profiles)
        {
            var used = new HashSet<string>(profiles.Select(value => value.Name), StringComparer.OrdinalIgnoreCase);
            if (!used.Contains(name)) return name;
            for (var index = 2; ; index++) { var candidate = name + " (imported " + index + ")"; if (!used.Contains(candidate)) return candidate; }
        }

        static byte[] Encrypt(byte[] clear, string password)
        {
            var salt = RandomNumberGenerator.GetBytes(SaltLength);
            var nonce = RandomNumberGenerator.GetBytes(NonceLength);
            var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
            var cipher = new byte[clear.Length];
            var tag = new byte[TagLength];
            try
            {
                using var aes = new AesGcm(key, TagLength);
                aes.Encrypt(nonce, clear, cipher, tag, Header);
                return Header.Concat(salt).Concat(nonce).Concat(tag).Concat(cipher).ToArray();
            }
            finally { CryptographicOperations.ZeroMemory(key); }
        }

        static byte[] Decrypt(byte[] input, string password)
        {
            var overhead = Header.Length + SaltLength + NonceLength + TagLength;
            if (input.Length <= overhead || !input.AsSpan(0, Header.Length).SequenceEqual(Header)) throw new InvalidDataException("This is not a valid NetOps Relay package.");
            var offset = Header.Length;
            var salt = input.AsSpan(offset, SaltLength).ToArray(); offset += SaltLength;
            var nonce = input.AsSpan(offset, NonceLength).ToArray(); offset += NonceLength;
            var tag = input.AsSpan(offset, TagLength).ToArray(); offset += TagLength;
            var cipher = input.AsSpan(offset).ToArray();
            var clear = new byte[cipher.Length];
            var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
            try
            {
                using var aes = new AesGcm(key, TagLength);
                aes.Decrypt(nonce, cipher, tag, clear, Header);
                return clear;
            }
            catch (AuthenticationTagMismatchException ex)
            {
                CryptographicOperations.ZeroMemory(clear);
                throw new CryptographicException("The password is incorrect or the Relay package has been modified.", ex);
            }
            finally { CryptographicOperations.ZeroMemory(key); }
        }

        static void ValidatePassword(string password)
        {
            if (string.IsNullOrEmpty(password) || password.Length < 10) throw new ArgumentException("The package password must contain at least 10 characters.");
            if (password.Length > 1024 || password.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0) throw new ArgumentException("The package password is invalid.");
        }

        static void SecureDirectory(string path)
        {
            Directory.CreateDirectory(path);
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            foreach (var identity in new[] { WindowsIdentity.GetCurrent().User, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
                acl.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(path).SetAccessControl(acl);
        }

        static void TryDeleteManagedCertificate(string path)
        {
            try
            {
                var root = Path.GetFullPath(Path.Combine(ApplicationDataPath.Root, "RelayCertificates")).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                var fullPath = Path.GetFullPath(path ?? string.Empty);
                if (fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase)) File.Delete(fullPath);
            }
            catch { }
        }
        static void TryDelete(string path) { try { if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) File.Delete(path); } catch { } }

        sealed class RelayTransferPackage
        {
            public int Version { get; set; }
            public DateTime CreatedUtc { get; set; }
            public RelayTransferProfile Profile { get; set; }
            public string ClientPfx { get; set; }
        }

        sealed class RelayTransferProfile
        {
            public string Name { get; set; }
            public string ApiUrl { get; set; }
            public string ServerCertificateSha256 { get; set; }
            public string ClientCertificatePassword { get; set; }
            public bool TryDirectFirst { get; set; }
            public int MaxParallelConnections { get; set; }
            public bool IsDefault { get; set; }
            public bool RetainImages { get; set; }
            public static RelayTransferProfile From(RelayProfile value) => new RelayTransferProfile { Name = value.Name, ApiUrl = value.ApiUrl, ServerCertificateSha256 = value.ServerCertificateSha256, ClientCertificatePassword = value.ClientCertificatePassword, TryDirectFirst = value.TryDirectFirst, MaxParallelConnections = value.MaxParallelConnections, IsDefault = value.IsDefault, RetainImages = value.RetainImages };
            public RelayProfile ToProfile(string id) => new RelayProfile { Id = id, Name = Name?.Trim(), ApiUrl = ApiUrl?.Trim().TrimEnd('/'), ServerCertificateSha256 = ServerCertificateSha256?.Trim(), ClientCertificatePassword = ClientCertificatePassword ?? string.Empty, TryDirectFirst = TryDirectFirst, MaxParallelConnections = MaxParallelConnections, IsDefault = IsDefault, RetainImages = RetainImages };
        }
    }
}
