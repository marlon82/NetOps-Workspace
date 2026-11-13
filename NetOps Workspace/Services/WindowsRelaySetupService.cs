using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ACLISessionManager.Wpf.Services
{
    internal enum WindowsRelayInstallMode { Local, RemoteWinRm }

    internal sealed class WindowsRelaySetupRequest
    {
        public WindowsRelayInstallMode Mode { get; init; }
        public string Installer { get; init; }
        public string Name { get; init; }
        public string TargetHost { get; init; }
        public string CertificateHost { get; init; }
        public string TargetNetworks { get; init; }
        public string ClientNetworks { get; init; }
        public int ApiPort { get; init; } = 7443;
        public string PfxPassword { get; init; }
        public bool UseCurrentWindowsCredentials { get; init; } = true;
        public string RemoteUser { get; init; }
        public string RemotePassword { get; init; }
        public bool WinRmUseSsl { get; init; }
        public int WinRmPort { get; init; }

        public (string[] Targets, string[] Clients) Validate()
        {
            if (!RelayFeatureAccess.IsUnlocked) throw new InvalidOperationException(LocalizationService.Text("Relay access is locked."));
            if (!File.Exists(Installer) || !Installer.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Select the Windows Relay installer executable.");
            if (string.IsNullOrWhiteSpace(Name) || Name.IndexOfAny(new[] { '\r', '\n' }) >= 0) throw new ArgumentException("Enter a relay profile name.");
            if (ApiPort is < 1 or > 65535) throw new ArgumentException("The Relay API port is invalid.");
            if ((PfxPassword?.Length ?? 0) < 12 || PfxPassword.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0) throw new ArgumentException(LocalizationService.Text("The PFX password must contain at least 12 characters and no line breaks."));
            if (Mode == WindowsRelayInstallMode.RemoteWinRm)
            {
                if (Uri.CheckHostName((TargetHost ?? string.Empty).Trim()) == UriHostNameType.Unknown) throw new ArgumentException("Enter a valid remote Windows computer name or IP address.");
                if (WinRmPort is < 1 or > 65535) throw new ArgumentException("The WinRM port is invalid.");
                if (!UseCurrentWindowsCredentials && (string.IsNullOrWhiteSpace(RemoteUser) || string.IsNullOrEmpty(RemotePassword) || RemotePassword.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0))
                    throw new ArgumentException("Enter valid Windows administrator credentials.");
            }
            var targets = ParseNetworks(TargetNetworks, true);
            var clients = ParseNetworks(ClientNetworks, false);
            return (targets, clients);
        }

        static string[] ParseNetworks(string value, bool required)
        {
            var networks = (value ?? string.Empty).Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if ((required && networks.Length == 0) || networks.Length > 128) throw new ArgumentException("Enter at least one valid target CIDR network.");
            foreach (var network in networks)
            {
                var parts = network.Split('/');
                if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out var address) || !int.TryParse(parts[1], out var prefix) || prefix < 0 || prefix > address.GetAddressBytes().Length * 8)
                    throw new ArgumentException("Enter valid IPv4 or IPv6 CIDR networks.");
            }
            return networks;
        }
    }

    internal static class WindowsRelaySetupService
    {
        const string ConfigDirectory = @"C:\ProgramData\NetOps Relay\Config";

        public static async Task<RelayProfile> InstallAsync(WindowsRelaySetupRequest request, IProgress<string> progress, CancellationToken token)
        {
            var networks = request.Validate();
            var staging = CreateSecureTemporaryDirectory();
            try
            {
                if (request.Mode == WindowsRelayInstallMode.Local)
                {
                    progress?.Report("Starting the Windows Relay installer with administrator rights…");
                    var passwordFile = CreateSecretFile(staging, request.PfxPassword);
                    await RunLocalInstallerAsync(request, networks.Targets, networks.Clients, passwordFile, token);
                    progress?.Report("Reading the generated Relay certificates and connection information…");
                    return await ImportProfileAsync(request, ConfigDirectory, progress, token);
                }

                progress?.Report("Connecting to the Windows computer through WinRM…");
                await RunRemoteInstallerAsync(request, networks.Targets, networks.Clients, staging, progress, token);
                progress?.Report("Importing the generated client certificate and Relay profile…");
                return await ImportProfileAsync(request, staging, progress, token);
            }
            finally
            {
                TryDeleteDirectory(staging);
            }
        }

        static async Task RunLocalInstallerAsync(WindowsRelaySetupRequest request, string[] targets, string[] clients, string passwordFile, CancellationToken token)
        {
            var start = new ProcessStartInfo(request.Installer) { UseShellExecute = true, Verb = "runas" };
            AddInstallerArguments(start.ArgumentList, request, targets, clients, passwordFile);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("The Windows Relay installer could not be started.");
            await process.WaitForExitAsync(token);
            if (process.ExitCode != 0) throw new InvalidOperationException("The Windows Relay installer returned exit code " + process.ExitCode + ".");
        }

        static async Task RunRemoteInstallerAsync(WindowsRelaySetupRequest request, string[] targets, string[] clients, string staging, IProgress<string> progress, CancellationToken token)
        {
            var passwordFile = CreateSecretFile(staging, request.PfxPassword);
            var scriptFile = Path.Combine(staging, "install-windows-relay.ps1");
            await File.WriteAllTextAsync(scriptFile, RemoteInstallScript, new UTF8Encoding(false), token);
            string expectedHash;
            using (var installerStream = File.OpenRead(request.Installer))
                expectedHash = Convert.ToHexString(await SHA256.HashDataAsync(installerStream, token));
            var start = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", scriptFile,
                         "-ComputerName", request.TargetHost.Trim(), "-WinRmPort", request.WinRmPort.ToString(), "-UseSsl", request.WinRmUseSsl ? "true" : "false",
                         "-UseCurrentCredentials", request.UseCurrentWindowsCredentials ? "true" : "false", "-UserName", request.RemoteUser ?? string.Empty,
                         "-Installer", request.Installer, "-PasswordFile", passwordFile, "-ExpectedHash", expectedHash, "-OutputDirectory", staging,
                         "-Targets", string.Join(",", targets), "-Clients", string.Join(",", clients), "-CertificateHost", request.CertificateHost ?? string.Empty,
                         "-ApiPort", request.ApiPort.ToString() }) start.ArgumentList.Add(argument);

            using var process = Process.Start(start) ?? throw new InvalidOperationException("Windows PowerShell could not be started.");
            if (!request.UseCurrentWindowsCredentials) await process.StandardInput.WriteLineAsync(request.RemotePassword.AsMemory(), token);
            process.StandardInput.Close();
            var outputTask = process.StandardOutput.ReadToEndAsync(token);
            var errorTask = process.StandardError.ReadToEndAsync(token);
            await process.WaitForExitAsync(token);
            var output = await outputTask;
            var error = await errorTask;
            if (process.ExitCode != 0) throw new InvalidOperationException("Remote Windows Relay installation failed.\n\n" + (string.IsNullOrWhiteSpace(error) ? output : error).Trim());
            progress?.Report("The remote Windows service was installed and its certificates were retrieved.");
        }

        static void AddInstallerArguments(ICollection<string> arguments, WindowsRelaySetupRequest request, string[] targets, string[] clients, string passwordFile)
        {
            foreach (var value in new[] { "--install", "--quiet", "--targets", string.Join(",", targets), "--client-networks", string.Join(",", clients),
                         "--api-port", request.ApiPort.ToString(), "--pfx-password-file", passwordFile }) arguments.Add(value);
            if (!string.IsNullOrWhiteSpace(request.CertificateHost)) { arguments.Add("--hostname"); arguments.Add(request.CertificateHost.Trim()); }
        }

        static async Task<RelayProfile> ImportProfileAsync(WindowsRelaySetupRequest request, string sourceDirectory, IProgress<string> progress, CancellationToken token)
        {
            var pfxSource = Path.Combine(sourceDirectory, "netops-client.pfx");
            var serverSource = Path.Combine(sourceDirectory, "server.crt");
            var infoSource = Path.Combine(sourceDirectory, "connection-info.txt");
            if (!File.Exists(pfxSource) || !File.Exists(serverSource) || !File.Exists(infoSource)) throw new IOException("The Windows Relay installation completed without readable connection files.");
            var pfx = await File.ReadAllBytesAsync(pfxSource, token);
            try
            {
                using (var clientCertificate = X509CertificateLoader.LoadPkcs12(pfx, request.PfxPassword, X509KeyStorageFlags.EphemeralKeySet))
                    if (!clientCertificate.HasPrivateKey) throw new InvalidDataException("The generated client certificate has no private key.");
                using var serverCertificate = X509Certificate2.CreateFromPemFile(serverSource);
                var apiUrl = ParseApiUrl(await File.ReadAllTextAsync(infoSource, token), request);
                var id = Guid.NewGuid().ToString("N");
                var certificateDirectory = Path.Combine(ApplicationDataPath.Root, "RelayCertificates");
                SecureDirectory(certificateDirectory);
                var localPfx = Path.Combine(certificateDirectory, id + ".pfx");
                await File.WriteAllBytesAsync(localPfx, pfx, token);
                var profile = new RelayProfile
                {
                    Id = id,
                    Name = request.Name.Trim(),
                    ApiUrl = apiUrl,
                    ServerCertificateSha256 = serverCertificate.GetCertHashString(HashAlgorithmName.SHA256),
                    ClientCertificatePath = localPfx,
                    ClientCertificatePassword = request.PfxPassword
                };
                SaveProfile(profile);
                progress?.Report("Relay profile and certificates saved. Testing connectivity…");
                try
                {
                    using var client = new NetOpsRelayClient(profile);
                    await RelaySetupService.WaitForReadyAsync(ct => client.CapabilitiesAsync(ct), token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex) { throw new RelayConnectionTestException(profile, ex); }
                progress?.Report("Windows Relay installed, connection tested and profile saved.");
                return profile;
            }
            finally { CryptographicOperations.ZeroMemory(pfx); }
        }

        static string ParseApiUrl(string connectionInfo, WindowsRelaySetupRequest request)
        {
            var line = (connectionInfo ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(value => value.StartsWith("Relay API:", StringComparison.OrdinalIgnoreCase));
            if (line != null && Uri.TryCreate(line.Substring(line.IndexOf(':') + 1).Trim(), UriKind.Absolute, out var uri) && uri.Scheme == "https") return uri.GetLeftPart(UriPartial.Authority);
            var host = !string.IsNullOrWhiteSpace(request.CertificateHost) ? request.CertificateHost : request.Mode == WindowsRelayInstallMode.RemoteWinRm ? request.TargetHost : Dns.GetHostName();
            return "https://" + NetworkAddress.HostForUri(host) + ":" + request.ApiPort;
        }

        static void SaveProfile(RelayProfile profile)
        {
            var profiles = RelayProfileRepository.Load();
            var existing = profiles.FirstOrDefault(item => item.ApiUrl.TrimEnd('/').Equals(profile.ApiUrl.TrimEnd('/'), StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                profile.Id = existing.Id; profile.IsDefault = existing.IsDefault; profile.TryDirectFirst = existing.TryDirectFirst;
                profile.RetainImages = existing.RetainImages; profile.MaxParallelConnections = existing.MaxParallelConnections;
                profiles.Remove(existing);
            }
            profiles.Add(profile);
            RelayProfileRepository.Save(profiles);
            RelayTcpBridge.CloseAll();
        }

        static string CreateSecureTemporaryDirectory()
        {
            var path = Path.Combine(Path.GetTempPath(), "netops-windows-relay-" + Guid.NewGuid().ToString("N"));
            SecureDirectory(path);
            return path;
        }

        static void SecureDirectory(string path)
        {
            Directory.CreateDirectory(path);
            var acl = new DirectorySecurity(); acl.SetAccessRuleProtection(true, false);
            foreach (var identity in new[] { WindowsIdentity.GetCurrent().User, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
                acl.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(path).SetAccessControl(acl);
        }

        static string CreateSecretFile(string directory, string password)
        {
            var path = Path.Combine(directory, "pfx-password-" + Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllText(path, password, new UTF8Encoding(false));
            return path;
        }

        static void TryDeleteDirectory(string path) { try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { } }

        const string RemoteInstallScript = @"
param([string]$ComputerName,[int]$WinRmPort,[string]$UseSsl,[string]$UseCurrentCredentials,[string]$UserName,[string]$Installer,[string]$PasswordFile,[string]$ExpectedHash,[string]$OutputDirectory,[string]$Targets,[string]$Clients,[string]$CertificateHost,[int]$ApiPort)
$ErrorActionPreference='Stop'
$session=$null
try {
  $params=@{ComputerName=$ComputerName;Port=$WinRmPort}
  if($UseSsl -eq 'true'){$params.UseSSL=$true}
  if($UseCurrentCredentials -ne 'true'){
    $plain=[Console]::In.ReadLine()
    $secure=ConvertTo-SecureString $plain -AsPlainText -Force
    $params.Credential=[PSCredential]::new($UserName,$secure)
    $plain=$null
  }
  $session=New-PSSession @params
  $remote=Invoke-Command -Session $session -ScriptBlock { $p=Join-Path $env:windir ('Temp\NetOpsRelaySetup-'+[guid]::NewGuid().ToString('N')); New-Item -ItemType Directory -Path $p -Force | Out-Null; $p }
  $remoteInstaller=Join-Path $remote 'installer.exe'; $remotePassword=Join-Path $remote 'password.txt'
  Copy-Item -LiteralPath $Installer -Destination $remoteInstaller -ToSession $session
  Copy-Item -LiteralPath $PasswordFile -Destination $remotePassword -ToSession $session
  $remoteHash=Invoke-Command -Session $session -ArgumentList $remoteInstaller -ScriptBlock { param($p) (Get-FileHash -Algorithm SHA256 -LiteralPath $p).Hash }
  if($remoteHash -ne $ExpectedHash){throw 'The uploaded installer SHA-256 does not match.'}
  Invoke-Command -Session $session -ArgumentList $remoteInstaller,$remotePassword,$Targets,$Clients,$CertificateHost,$ApiPort -ScriptBlock {
    param($exe,$password,$targets,$clients,$hostName,$port)
    $a=@('--install','--quiet','--targets',$targets,'--client-networks',$clients,'--api-port',[string]$port,'--pfx-password-file',$password)
    if($hostName){$a+=@('--hostname',$hostName)}
    & $exe @a
    if($LASTEXITCODE -ne 0){throw ""Windows Relay installer returned exit code $LASTEXITCODE.""}
  }
  foreach($name in @('netops-client.pfx','server.crt','connection-info.txt','appsettings.json')){
    Copy-Item -FromSession $session -LiteralPath (Join-Path 'C:\ProgramData\NetOps Relay\Config' $name) -Destination (Join-Path $OutputDirectory $name) -Force
  }
}
finally {
  if($session){
    if($remote){Invoke-Command -Session $session -ArgumentList $remote -ScriptBlock { param($p) Remove-Item -LiteralPath $p -Recurse -Force -ErrorAction SilentlyContinue } | Out-Null}
    Remove-PSSession $session
  }
}
";
    }
}
