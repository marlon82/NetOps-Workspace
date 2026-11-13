using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ACLISessionManager.Wpf.Models;
using Renci.SshNet;

namespace ACLISessionManager.Wpf.Services
{
    internal sealed class RelaySetupRequest
    {
        public SessionNode Device { get; init; }
        public string Installer { get; init; }
        public string Networks { get; init; }
        public string PfxPassword { get; init; }
        public string Name { get; init; }
        public int ApiPort { get; init; } = 7443;
        public bool UpdateExisting { get; init; }
        public string[] Validate()
        {
            if (!RelayFeatureAccess.IsUnlocked || !RelaySetupService.Supports(Device)) throw new InvalidOperationException(LocalizationService.Text("Relay setup is not available for this device."));
            if (!File.Exists(Installer) || !Installer.EndsWith(".run", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException(LocalizationService.Text("Select the Linux relay .run installer."));
            using (var reader = new StreamReader(Installer)) if (reader.ReadLine() != "#!/usr/bin/env bash") throw new ArgumentException(LocalizationService.Text("Select the Linux relay .run installer."));
            if (string.IsNullOrWhiteSpace(Name) || Name.IndexOfAny(new[] { '\r', '\n' }) >= 0 || ApiPort < 1 || ApiPort > 65535) throw new ArgumentException(LocalizationService.Text("Check the relay name and API port."));
            if (Uri.CheckHostName(NetworkAddress.NormalizeHost(Device.Host)) == UriHostNameType.Unknown) throw new ArgumentException(LocalizationService.Text("Check the target hostname or IP address."));
            if ((PfxPassword?.Length ?? 0) < 12 || PfxPassword.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0) throw new ArgumentException(LocalizationService.Text("The PFX password must contain at least 12 characters and no line breaks."));
            var networks = (Networks ?? "").Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToArray();
            if ((!UpdateExisting && networks.Length == 0) || networks.Length > 128) throw new ArgumentException(LocalizationService.Text("Enter at least one valid IPv4 or IPv6 CIDR network."));
            foreach (var network in networks)
            {
                var parts = network.Split('/');
                if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out var address) || !int.TryParse(parts[1], out var prefix) || prefix < 0 || prefix > address.GetAddressBytes().Length * 8) throw new ArgumentException(LocalizationService.Text("Enter at least one valid IPv4 or IPv6 CIDR network."));
            }
            return networks;
        }
    }

    internal interface IRelaySetupTransport : IDisposable
    {
        Task<string> RunAsync(string command, string input, CancellationToken token);
        Task UploadAsync(string local, string remote, CancellationToken token);
        async Task UploadAsync(string local, string remote, IProgress<int> progress, CancellationToken token)
        {
            await UploadAsync(local, remote, token);
            progress?.Report(100);
        }
    }

    internal sealed class RelayConnectionTestException : IOException
    {
        internal RelayConnectionTestException(RelayProfile profile, Exception innerException)
            : base(LocalizationService.Text("The relay was installed and its profile was saved, but the connection test failed."), innerException)
        {
            Profile = profile;
        }

        internal RelayProfile Profile { get; }
    }

    internal static class RelaySetupService
    {
        public const string DeviceType = "Virtual ExtremeCloud IQ - Site Engine NMS-V";
        public static bool Supports(SessionNode node) => node != null && !node.IsFolder && string.Equals(node.SwitchType?.Trim(), DeviceType, StringComparison.OrdinalIgnoreCase);
        internal static string Quote(string value) => "'" + value.Replace("'", "'\"'\"'") + "'";
        internal static async Task WaitForReadyAsync(Func<CancellationToken, Task> check, CancellationToken token)
        {
            using var startup = CancellationTokenSource.CreateLinkedTokenSource(token); startup.CancelAfter(TimeSpan.FromSeconds(45));
            for (var attempt = 0; ; attempt++)
            {
                startup.Token.ThrowIfCancellationRequested();
                try { await check(startup.Token); return; }
                catch (HttpRequestException ex) when (attempt < 29 && ex.HttpRequestError == HttpRequestError.ConnectionError && !startup.IsCancellationRequested) { await Task.Delay(1000, startup.Token); }
            }
        }
        public static async Task<RelayProfile> InstallAsync(RelaySetupRequest request, IRelaySetupTransport remote, IProgress<string> progress, CancellationToken token, Func<RelayProfile, CancellationToken, Task> verify = null, IProgress<int> uploadProgress = null)
        {
            var networks = request.Validate();
            var apiPort = request.ApiPort;
            string temporary = null, localPfx = null; bool saved = false, recoverExisting = false;
            try
            {
                progress?.Report(LocalizationService.Text("Checking Linux prerequisites…"));
                var uid = (await remote.RunAsync("id -u", null, token)).Trim();
                var root = uid == "0" ? "" : "sudo -n ";
                await remote.RunAsync(root + "bash -c " + Quote("test \"$(uname -m)\" = x86_64 && test -d /run/systemd/system && command -v bash && command -v sha256sum && command -v base64"), null, token);
                var config = await remote.RunAsync(root + "bash -c " + Quote("if test -f /etc/netops-relay/appsettings.json; then cat /etc/netops-relay/appsettings.json; fi"), null, token);
                if (!string.IsNullOrWhiteSpace(config))
                {
                    using var document = JsonDocument.Parse(config);
                    var relay = document.RootElement.GetProperty("Relay");
                    var configured = relay.GetProperty("TargetNetworks").EnumerateArray().Select(v => v.GetString()).Where(v => !string.IsNullOrWhiteSpace(v)).ToArray();
                    var configuredPort = relay.GetProperty("ApiPort").GetInt32();
                    if (request.UpdateExisting)
                    {
                        networks = configured;
                        apiPort = configuredPort;
                    }
                    else if (configuredPort != request.ApiPort || !configured.OrderBy(v => v, StringComparer.Ordinal).SequenceEqual(networks.OrderBy(v => v, StringComparer.Ordinal)))
                        throw new InvalidOperationException(LocalizationService.Text("An existing relay uses different networks or API port. Use Update NetOps Relay to preserve its configuration."));
                    else recoverExisting = true;
                }
                else if (request.UpdateExisting) throw new InvalidOperationException(LocalizationService.Text("No existing NetOps Relay installation was found on this Linux host."));
                if (!recoverExisting || request.UpdateExisting)
                {
                    temporary = (await remote.RunAsync("umask 077; mktemp -d /tmp/netops-relay-setup.XXXXXXXXXX", null, token)).Trim();
                    if (!Regex.IsMatch(temporary, @"\A/tmp/netops-relay-setup\.[A-Za-z0-9]{10}\z")) { temporary = null; throw new IOException(LocalizationService.Text("The remote temporary directory could not be verified.")); }
                    progress?.Report(LocalizationService.Text("Uploading and verifying the relay installer…"));
                    var uploaded = temporary + "/installer.run";
                    using var file = File.OpenRead(request.Installer);
                    var expected = Convert.ToHexString(await SHA256.HashDataAsync(file, token));
                    await remote.UploadAsync(request.Installer, uploaded, uploadProgress, token);
                    var digest = (await remote.RunAsync("sha256sum -- " + Quote(uploaded), null, token)).Split(' ', '\t', '\r', '\n')[0];
                    if (!expected.Equals(digest, StringComparison.OrdinalIgnoreCase)) throw new IOException(LocalizationService.Text("The uploaded installer SHA-256 does not match."));
                    progress?.Report(LocalizationService.Text("Installing and starting the Linux relay…"));
                    await remote.RunAsync(root + "bash " + Quote(uploaded) + " --targets " + Quote(string.Join(",", networks)) + " --hostname " + Quote(NetworkAddress.NormalizeHost(request.Device.Host)) + " --api-port " + apiPort + " --pfx-password-stdin", request.PfxPassword + "\n", token);
                }
                else
                    progress?.Report(LocalizationService.Text("Matching existing relay installation found. Recovering its profile and certificates…"));
                progress?.Report(LocalizationService.Text("Retrieving the client certificate…"));
                var encoded = await remote.RunAsync(root + "base64 /etc/netops-relay/netops-client.pfx", null, token);
                if (encoded.Length > 1400000) throw new IOException(LocalizationService.Text("The relay certificate response is invalid."));
                var bytes = Convert.FromBase64String(encoded);
                using (var certificate = X509CertificateLoader.LoadPkcs12(bytes, request.PfxPassword, X509KeyStorageFlags.EphemeralKeySet))
                    if (!certificate.HasPrivateKey) throw new InvalidDataException(LocalizationService.Text("The client certificate has no private key."));
                var pem = await remote.RunAsync(root + "cat /etc/netops-relay/server.crt", null, token);
                using var server = X509Certificate2.CreateFromPem(pem);
                var id = Guid.NewGuid().ToString("N");
                var directory = Path.Combine(ApplicationDataPath.Root, "RelayCertificates"); Directory.CreateDirectory(directory);
                var acl = new DirectorySecurity(); acl.SetAccessRuleProtection(true, false);
                foreach (var identity in new[] { WindowsIdentity.GetCurrent().User, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
                    acl.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                new DirectoryInfo(directory).SetAccessControl(acl);
                localPfx = Path.Combine(directory, id + ".pfx");
                await File.WriteAllBytesAsync(localPfx, bytes, token); CryptographicOperations.ZeroMemory(bytes);
                var profile = new RelayProfile { Id = id, Name = request.Name.Trim(), ApiUrl = "https://" + NetworkAddress.HostForUri(request.Device.Host) + ":" + apiPort, ServerCertificateSha256 = server.GetCertHashString(HashAlgorithmName.SHA256), ClientCertificatePath = localPfx, ClientCertificatePassword = request.PfxPassword };
                token.ThrowIfCancellationRequested();
                if (!RelayFeatureAccess.IsUnlocked) throw new InvalidOperationException(LocalizationService.Text("Relay access is locked."));
                var profiles = RelayProfileRepository.Load();
                var existing = profiles.FirstOrDefault(p => string.Equals(p.ApiUrl.TrimEnd('/'), profile.ApiUrl, StringComparison.OrdinalIgnoreCase));
                if (existing != null) { profile.Id = existing.Id; profile.IsDefault = existing.IsDefault; profile.TryDirectFirst = existing.TryDirectFirst; profile.RetainImages = existing.RetainImages; profile.MaxParallelConnections = existing.MaxParallelConnections; profiles.Remove(existing); }
                profiles.Add(profile); RelayProfileRepository.Save(profiles); saved = true; RelayTcpBridge.CloseAll();
                progress?.Report(LocalizationService.Text("Relay profile and certificates saved. Testing connectivity…"));
                try
                {
                    if (verify != null) await verify(profile, token);
                    else
                    {
                        using var client = new NetOpsRelayClient(profile);
                        await WaitForReadyAsync(ct => client.CapabilitiesAsync(ct), token);
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex) { throw new RelayConnectionTestException(profile, ex); }
                token.ThrowIfCancellationRequested();
                progress?.Report(LocalizationService.Text("Relay installed, connection tested and profile saved."));
                return profile;
            }
            finally
            {
                if (!saved && localPfx != null) File.Delete(localPfx);
                if (temporary != null)
                    try { using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15)); await remote.RunAsync("rm -rf -- " + Quote(temporary), null, cleanup.Token); } catch { progress?.Report(LocalizationService.Text("The temporary installer could not be removed from the server.")); }
            }
        }
    }

    internal sealed class SshRelaySetupTransport : IRelaySetupTransport
    {
        private readonly SshClient ssh;
        private readonly SftpClient sftp;
        private SshRelaySetupTransport(SshClient ssh, SftpClient sftp) { this.ssh = ssh; this.sftp = sftp; }
        public static async Task<SshRelaySetupTransport> ConnectAsync(SessionNode node, string user, string password, Func<string, bool> trust, CancellationToken token)
        {
            var endpoint = await RelayTcpBridge.ResolveAsync(node.Host, node.Port, node.FilePath, token);
            var info = new ConnectionInfo(endpoint.Host, endpoint.Port, user, new PasswordAuthenticationMethod(user, password)) { Timeout = TimeSpan.FromSeconds(20) };
            var ssh = new SshClient(info); SftpClient sftp = null; string accepted = null;
            ssh.HostKeyReceived += (_, args) => { var pin = "SHA256:" + Convert.ToBase64String(SHA256.HashData(args.HostKey)).TrimEnd('='); args.CanTrust = trust(pin); if (args.CanTrust) accepted = pin; };
            try
            {
                await ssh.ConnectAsync(token);
                sftp = new SftpClient(new ConnectionInfo(endpoint.Host, endpoint.Port, user, new PasswordAuthenticationMethod(user, password)) { Timeout = TimeSpan.FromSeconds(20) });
                sftp.HostKeyReceived += (_, args) => args.CanTrust = accepted != null && accepted == "SHA256:" + Convert.ToBase64String(SHA256.HashData(args.HostKey)).TrimEnd('=');
                await sftp.ConnectAsync(token);
                return new SshRelaySetupTransport(ssh, sftp);
            }
            catch { ssh.Dispose(); sftp?.Dispose(); throw; }
        }
        public async Task<string> RunAsync(string command, string input, CancellationToken token)
        {
            using var operation = ssh.CreateCommand(command); operation.CommandTimeout = TimeSpan.FromMinutes(10);
            var executing = operation.ExecuteAsync(token);
            using (var stream = operation.CreateInputStream())
                if (input != null) { var bytes = Encoding.UTF8.GetBytes(input); try { await stream.WriteAsync(bytes, token); } finally { CryptographicOperations.ZeroMemory(bytes); } }
            await executing;
            if (operation.ExitStatus != 0) throw new IOException(LocalizationService.Text("The remote step failed. Check root or passwordless sudo access, Linux prerequisites and the relay journal. Existing installations require their original PFX password."));
            return operation.Result;
        }
        public async Task UploadAsync(string local, string remote, CancellationToken token)
            => await UploadAsync(local, remote, null, token);
        public async Task UploadAsync(string local, string remote, IProgress<int> progress, CancellationToken token)
        {
            using var input = File.OpenRead(local);
            var upload = sftp.UploadFileAsync(input, remote, token);
            while (!upload.IsCompleted)
            {
                progress?.Report((int)Math.Min(99, input.Position * 100L / Math.Max(1L, input.Length)));
                await Task.WhenAny(upload, Task.Delay(150, token));
            }
            await upload;
            progress?.Report(100);
        }
        public void Dispose() { sftp.Dispose(); ssh.Dispose(); }
    }
}
