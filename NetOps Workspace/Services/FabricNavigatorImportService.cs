using ACLISessionManager.Wpf.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ACLISessionManager.Wpf.Services
{
    public sealed class FabricNavigatorImportResult { public int Imported { get; set; } public int Skipped { get; set; } }

    public static class FabricNavigatorImportService
    {
        public static async Task<FabricNavigatorImportResult> ImportAsync(FabricNavigatorProfile profile, IProgress<string> progress, CancellationToken cancellationToken)
        {
            var endpoint = Endpoint(profile.Server);
            var route = string.IsNullOrWhiteSpace(profile.ConnectionRoute) ? "Default" : profile.ConnectionRoute;
            var relay = RelayRouteResolver.ResolveRoute(route);
            progress?.Report(relay == null ? Message("Connecting") : "Connecting to FabricNavigator through relay " + relay.Name + "...");
            using var handler = new SocketsHttpHandler { UseProxy = false };
            if (profile.AllowUntrustedCertificate) handler.SslOptions.RemoteCertificateValidationCallback = (_, __, ___, ____) => true;
            if (relay != null)
            {
                handler.ConnectCallback = async (context, token) =>
                {
                    var routed = await RelayTcpBridge.ResolveRouteAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, route, token).ConfigureAwait(false);
                    var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
                    try
                    {
                        await socket.ConnectAsync(routed.Host, routed.Port, token).ConfigureAwait(false);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch { socket.Dispose(); throw; }
                };
            }
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", profile.Token?.Trim());
            using var response = await client.GetAsync(endpoint, cancellationToken).ConfigureAwait(false);
            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException("FabricNavigator returned HTTP " + (int)response.StatusCode + " " + response.ReasonPhrase + ErrorDetail(json));
            var payload = JsonSerializer.Deserialize<ApiResponse>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? throw new InvalidDataException("FabricNavigator returned an empty response.");
            if (payload.ApiVersion != 1) throw new InvalidDataException("Unsupported FabricNavigator API version: " + payload.ApiVersion);

            var devices = payload.Devices ?? new List<ApiDevice>();
            progress?.Report(Message("Received", devices.Count));
            var settings = AppSettings.Load();
            var sessionsRoot = NetOpsDataPath.Combine(settings, "Sessions");
            var importRoot = XiqProfilePath.Resolve(sessionsRoot, profile.Path);
            var preservedPreferences = settings.FabricNavigatorPreserveSessionPreferences ? SessionSyncPreferenceStore.Capture(importRoot) : null;
            if (settings.FabricNavigatorClearSessions && Directory.Exists(importRoot)) Directory.Delete(importRoot, true);
            Directory.CreateDirectory(importRoot);
            var syncSnmpCredentials = settings.FabricNavigatorSyncSnmpCredentials;
            var snmpProfiles = syncSnmpCredentials ? SnmpProfileRepository.Load() : null;
            var importedSnmpCredentials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new FabricNavigatorImportResult();
            for (var index = 0; index < devices.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var device = devices[index];
                progress?.Report(Message("Importing", index + 1, devices.Count));
                var snmpProfile = syncSnmpCredentials && device.SnmpCredential != null
                    ? ImportSnmpReadProfile(profile, device.SnmpCredential, snmpProfiles, importedSnmpCredentials)
                    : null;
                var credential = device.Credential ?? new ApiCredential();
                if (string.IsNullOrWhiteSpace(device.Host) || (string.IsNullOrEmpty(credential.Password) && !string.IsNullOrEmpty(credential.PrivateKey))) { result.Skipped++; continue; }
                var name = string.IsNullOrWhiteSpace(device.Name) ? device.Host : device.Name;
                var file = Path.Combine(importRoot, Safe(name) + ".ini");
                var lines = new[] {
                    "name=" + Clean(name), "host=" + NetworkAddress.NormalizeHost(Clean(device.Host)), "port=" + (device.Port > 0 ? device.Port : 22), "prot=1", "profile=0",
                    "username=" + Clean(credential.Username), "password=" + ProfileRepository.EncryptPassword(credential.Password ?? ""),
                    "interactive=" + (settings.DefaultMode == "Interactive"), "sockets=", "switchtype=" + Clean(string.IsNullOrWhiteSpace(device.DeviceType) ? device.Platform : device.DeviceType),
                    "softwareversion=" + Clean(device.SoftwareVersion), "sysuptime=" + JsonText(device.SysUptime), "syslocation=" + Clean(device.SysLocation), "sysdescription=" + Clean(device.SysDescription),
                    "fabricnavigatorid=" + Clean(device.Id), "fabricnavigatorserver=" + Clean(profile.Server), "snmpprofileid=" + (snmpProfile?.Id ?? "")
                };
                if (preservedPreferences != null) lines = preservedPreferences.Restore(file, lines, device.Id, device.Host);
                var temporary = file + ".new"; File.WriteAllLines(temporary, lines, Encoding.Default); File.Move(temporary, file, true);
                result.Imported++;
            }
            if (syncSnmpCredentials) SnmpProfileRepository.Save(snmpProfiles);
            AppendLog(settings, "FabricNavigator import completed: " + result.Imported + " imported, " + result.Skipped + " skipped.");
            preservedPreferences?.RestoreFolderRoutes();
            return result;
        }

        private static SnmpProfile ImportSnmpReadProfile(FabricNavigatorProfile source, ApiSnmpCredential credential, IList<SnmpProfile> profiles, ISet<string> imported)
        {
            if (credential == null || profiles == null) return null;
            var server = NetworkAddress.NormalizeHost(source.Server);
            var credentialName = Clean(credential.Name);
            if (string.IsNullOrWhiteSpace(credentialName)) credentialName = "SNMP Read";
            var identity = !string.IsNullOrWhiteSpace(credential.Id) ? credential.Id : credentialName;
            imported.Add(server + "|" + identity);

            var profileName = "FabricNavigator " + server + " - " + credentialName;
            var synchronizationSource = "FabricNavigator:" + server;
            var target = profiles.FirstOrDefault(item => string.Equals(item.SynchronizationSource, synchronizationSource, StringComparison.OrdinalIgnoreCase) && string.Equals(item.SynchronizationId, identity, StringComparison.OrdinalIgnoreCase))
                ?? profiles.FirstOrDefault(item => string.Equals(item.Name, profileName, StringComparison.OrdinalIgnoreCase));
            if (target == null)
            {
                target = new SnmpProfile { Id = Guid.NewGuid().ToString("N"), Name = profileName };
                profiles.Add(target);
            }

            target.Name = profileName;
            target.SynchronizationSource = synchronizationSource;
            target.SynchronizationId = identity;
            target.Version = SnmpVersion(credential.Version);
            target.Community = credential.Community ?? "";
            target.UserName = credential.Username ?? "";
            target.SecurityLevel = target.Version == "SNMPv3" ? SnmpSecurityLevel(credential.SecurityLevel) : "community";
            target.AuthenticationProtocol = AuthenticationProtocol(credential.AuthenticationProtocol);
            target.AuthenticationPassword = credential.AuthenticationPassword ?? "";
            target.PrivacyProtocol = PrivacyProtocol(credential.PrivacyProtocol);
            target.PrivacyPassword = credential.PrivacyPassword ?? "";
            target.UseForDiscovery = true;
            return target;
        }

        private static string SnmpVersion(string value)
        {
            var normalized = (value ?? "").Replace(" ", "").ToLowerInvariant();
            if (normalized.Contains("3")) return "SNMPv3";
            if (normalized.Contains("1") && !normalized.Contains("2")) return "SNMPv1";
            return "SNMPv2c";
        }

        private static string SnmpSecurityLevel(string value)
        {
            var normalized = (value ?? "").Replace("-", "").Replace("_", "").Replace(" ", "").ToLowerInvariant();
            if (normalized.Contains("noauth")) return "noAuthNoPriv";
            if (normalized.Contains("authpriv")) return "authPriv";
            if (normalized.Contains("auth")) return "authNoPriv";
            return "noAuthNoPriv";
        }

        private static string AuthenticationProtocol(string value)
        {
            var normalized = (value ?? "").Replace("_", "-").ToUpperInvariant();
            if (normalized.Contains("256")) return "SHA-256";
            if (normalized.Contains("SHA")) return "SHA";
            if (normalized.Contains("MD5")) return "MD5";
            return "SHA-256";
        }

        private static string PrivacyProtocol(string value)
        {
            var normalized = (value ?? "").Replace("_", "-").ToUpperInvariant();
            if (normalized.Contains("256")) return "AES-256";
            if (normalized.Contains("AES")) return "AES-128";
            if (normalized.Contains("DES")) return "DES";
            return "AES-256";
        }

        private static Uri Endpoint(string server)
        {
            return NetworkAddress.BuildUri(server, "https", 8443, "/api/v1/sessions");
        }
        private static string Safe(string value) { value ??= "session"; foreach (var character in Path.GetInvalidFileNameChars()) value = value.Replace(character, '_'); return string.IsNullOrWhiteSpace(value) ? "session" : value.Trim(); }
        private static string Clean(string value) => (value ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        private static string JsonText(JsonElement value) => value.ValueKind == JsonValueKind.Undefined || value.ValueKind == JsonValueKind.Null ? "" : Clean(value.ToString());
        private static string ErrorDetail(string value) { var compact = Clean(value); return compact.Length == 0 ? "." : ": " + compact.Substring(0, Math.Min(300, compact.Length)); }
        private static string Message(string key, params object[] args)
        {
            var language = LocalizationService.Language;
            if (key == "Connecting") return language == "de" ? "Verbindung mit FabricNavigator wird hergestellt…" : language == "fr" ? "Connexion à FabricNavigator…" : language == "es" ? "Conectando con FabricNavigator…" : "Connecting to FabricNavigator…";
            if (key == "Received") return string.Format(language == "de" ? "{0} Geräte wurden empfangen…" : language == "fr" ? "{0} appareils reçus…" : language == "es" ? "{0} dispositivos recibidos…" : "Received {0} devices…", args);
            return string.Format(language == "de" ? "Gerät {0} von {1} wird importiert…" : language == "fr" ? "Importation de l’appareil {0} sur {1}…" : language == "es" ? "Importando dispositivo {0} de {1}…" : "Importing device {0} of {1}…", args);
        }
        private static void AppendLog(AppSettings settings, string message) { try { var file = NetOpsDataPath.Combine(settings, "log.txt"); Directory.CreateDirectory(Path.GetDirectoryName(file)); File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " - Info - " + message + Environment.NewLine); } catch { } }

        private sealed class ApiResponse { public int ApiVersion { get; set; } public List<ApiDevice> Devices { get; set; } }
        private sealed class ApiDevice { public string Id { get; set; } public string Name { get; set; } public string Host { get; set; } public int Port { get; set; } public string DeviceType { get; set; } public string Platform { get; set; } public string SysLocation { get; set; } public JsonElement SysUptime { get; set; } public string SoftwareVersion { get; set; } public string SysDescription { get; set; } public ApiCredential Credential { get; set; } public ApiSnmpCredential SnmpCredential { get; set; } }
        private sealed class ApiCredential { public string Username { get; set; } public string Password { get; set; } public string PrivateKey { get; set; } }
        private sealed class ApiSnmpCredential { public string Id { get; set; } public string Name { get; set; } public string Version { get; set; } public string Community { get; set; } public string Username { get; set; } public string SecurityLevel { get; set; } public string AuthenticationProtocol { get; set; } public string AuthenticationPassword { get; set; } public string PrivacyProtocol { get; set; } public string PrivacyPassword { get; set; } public string Context { get; set; } }
    }
}
