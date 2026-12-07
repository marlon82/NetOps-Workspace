using NetOps.Workspace.Models;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Threading;

namespace NetOps.Workspace.Services
{
    public sealed class XiqImportResult { public int Imported { get; set; } public int Skipped { get; set; } }

    public static class XiqImportService
    {
        private const string Query = @"{ network { devices { deviceDisplayFamily sitePath sysName ip firmware sysLocation sysUpTime up deviceData { profileName deviceDisplayType } } } administration { profiles { profileName snmpType readSecLevel v1 v2 v3 authCred { userName loginPassword type } readCredential { credentialName communityName userName authType authPassword privType privPassword snmpType v1 v2 v3 } } } }";
        private const string QueryWithNickname = @"{ network { devices { deviceDisplayFamily sitePath sysName nickName ip firmware sysLocation sysUpTime up deviceData { profileName deviceDisplayType } } } administration { profiles { profileName snmpType readSecLevel v1 v2 v3 authCred { userName loginPassword type } readCredential { credentialName communityName userName authType authPassword privType privPassword snmpType v1 v2 v3 } } } }";
        private static readonly ConcurrentDictionary<string, bool> NicknameUnsupported = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public static async Task TestConnectionAsync(XiqProfile input, IProgress<string> progress = null, CancellationToken cancellationToken = default)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            var endpoint = NetworkAddress.BuildUri(input.IP, "https", 8443);
            var content = await DownloadCompatibleAsync(input, endpoint, progress, cancellationToken).ConfigureAwait(false);
            var root = JObject.Parse(content);
            var errors = root["errors"] as JArray;
            if (errors != null && errors.Count > 0)
                throw new InvalidOperationException("XIQ-SE GraphQL error: " + string.Join("; ", errors.Select(error => (string)error["message"])));
        }

        public static async Task<XiqImportResult> ImportAsync(XiqProfile input, IProgress<string> progress, CancellationToken cancellationToken = default)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            var credentialError = XiqProfileValidation.SeparateSessionCredentialsError(input);
            if (credentialError != null) throw new InvalidOperationException(credentialError);
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(LocalizationService.Xiq("Connecting"));
            var configuredEndpoint = NetworkAddress.BuildUri(input.IP, "https", 8443);
            var content = await DownloadCompatibleAsync(input, configuredEndpoint, progress, cancellationToken).ConfigureAwait(false);
            var root = JObject.Parse(content);
            var apiErrors = root["errors"] as JArray; if (apiErrors != null && apiErrors.Count > 0) throw new InvalidOperationException("XIQ-SE GraphQL error: " + string.Join("; ", apiErrors.Select(error => (string)error["message"])));
            var devices = root.SelectToken("data.network.devices") as JArray ?? new JArray();
            var apiProfiles = root.SelectToken("data.administration.profiles") as JArray ?? new JArray();
            progress?.Report(LocalizationService.Xiq("ImportingDevices", devices.Count));

            var settings = AppSettings.Load();
            var sessionsRoot = NetOpsDataPath.Combine(settings, "Sessions");
            var importRoot = XiqProfilePath.Resolve(sessionsRoot, input.Path);
            var preservedPreferences = settings.XiqPreserveSessionPreferences ? SessionSyncPreferenceStore.Capture(importRoot) : null;
            var clearSessions = input.ClearSessionsBeforeSync ?? settings.XiqClearSessions;
            if (clearSessions && Directory.Exists(importRoot)) Directory.Delete(importRoot, true);
            Directory.CreateDirectory(importRoot);
            var ignoreFamilies = input.IgnoreDeviceFamilies ?? settings.XiqIgnoreFamily;
            var ignoredFamilyText = string.IsNullOrWhiteSpace(input.IgnoredDeviceFamilies) ? settings.XiqIgnoreFamilyList : input.IgnoredDeviceFamilies;
            var ignored = (ignoredFamilyText ?? "").Split(new[] { ';', ',', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(NormalizeDeviceCategory).Where(value => value.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var profiles = ProfileRepository.Load();
            // SNMP read credentials are synchronized independently from the legacy
            // "ImportProfiles" switch. Older XIQ-SE folder profiles often have that
            // switch disabled, which must not suppress the explicitly enabled SNMP sync.
            var syncSnmpCredentials = settings.XiqSyncSnmpCredentials;
            var snmpProfiles = syncSnmpCredentials ? SnmpProfileRepository.Load() : null;
            var importedSnmpReadProfiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new XiqImportResult();
            var processed = 0;

            // Session files used to be keyed by sysName only. XIQ-SE can legitimately
            // contain multiple devices with the same sysName, so those devices would
            // overwrite each other in the same site folder. Detect such collisions up
            // front and give every affected device a stable, address-qualified file.
            // The session's visible name remains the original sysName/nickName.
            var sessionNameCounts = devices.OfType<JObject>()
                .Select(device =>
                {
                    var deviceHost = NetworkAddress.NormalizeHost(Text(device["ip"]));
                    var deviceName = Text(device["sysName"]);
                    if (string.IsNullOrWhiteSpace(deviceName)) deviceName = Text(device["nickName"]);
                    if (string.IsNullOrWhiteSpace(deviceName)) deviceName = deviceHost;
                    return XiqSessionIdentity.CollisionKey(Text(device["sitePath"]), deviceName);
                })
                .GroupBy(key => key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);

            foreach (var device in devices.OfType<JObject>())
            {
                cancellationToken.ThrowIfCancellationRequested();
                processed++;
                if (processed == 1 || processed % 10 == 0 || processed == devices.Count) progress?.Report(LocalizationService.Xiq("ImportingDevice", processed, devices.Count));
                var family = Text(device["deviceDisplayFamily"]);
                var deviceType = Text(device.SelectToken("deviceData.deviceDisplayType") ?? device["deviceDisplayType"]);
                var nameValue = Text(device["sysName"]);
                if (string.IsNullOrWhiteSpace(nameValue)) nameValue = Text(device["nickName"]);
                var host = NetworkAddress.NormalizeHost(Text(device["ip"]));
                if (string.IsNullOrWhiteSpace(nameValue)) nameValue = host;
                var folder = importRoot;
                var site = Text(device["sitePath"]).Replace("/World", "").Trim('/');
                foreach (var part in site.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries)) folder = Path.Combine(folder, Safe(part));
                var collisionKey = XiqSessionIdentity.CollisionKey(Text(device["sitePath"]), nameValue);
                var duplicateName = sessionNameCounts.TryGetValue(collisionKey, out var sameNameCount) && sameNameCount > 1;
                var sessionFileName = XiqSessionIdentity.FileName(nameValue, host, duplicateName);
                if (ignoreFamilies && IsIgnoredDeviceCategory(ignored, family, deviceType))
                {
                    // A previously imported device must disappear on resync even when
                    // the global "clear synchronized sessions" option is disabled.
                    var existingSession = Path.Combine(folder, sessionFileName);
                    if (File.Exists(existingSession)) File.Delete(existingSession);
                    // Remove a file created by older builds, where equal names shared
                    // one unqualified path. Other colliding devices are recreated below.
                    if (duplicateName)
                    {
                        var legacySession = Path.Combine(folder, Safe(nameValue) + ".ini");
                        if (File.Exists(legacySession)) File.Delete(legacySession);
                    }
                    result.Skipped++; continue;
                }
                var deviceProfileName = Text(device.SelectToken("deviceData.profileName"));
                var apiProfile = apiProfiles.OfType<JObject>().FirstOrDefault(profile => string.Equals(Text(profile["profileName"]), deviceProfileName, StringComparison.Ordinal));
                var auth = apiProfile?["authCred"] as JObject;
                var user = input.SessionCreds ? input.SessionUser : Text(auth?["userName"]);
                var password = input.SessionCreds ? input.SessionPassword : Text(auth?["loginPassword"]);
                var protocolName = Text(auth?["type"]);
                var profileId = 0;
                if (!(input.SessionCreds && !input.ImportProfiles) && apiProfile != null)
                {
                    var name = input.Path + "_" + deviceProfileName;
                    var profile = profiles.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (profile == null) { profile = new ConnectionProfile { Id = profiles.Max(item => item.Id) + 1, Name = name }; profiles.Add(profile); }
                    profile.User = user; profile.EncryptedPassword = ProfileRepository.EncryptPassword(password); profileId = profile.Id; user = ""; password = "";
                }
                var snmpProfile = syncSnmpCredentials && apiProfile != null
                    ? ImportSnmpReadProfile(input, apiProfile, snmpProfiles, importedSnmpReadProfiles)
                    : null;
                var protocol = protocolName.IndexOf("Telnet", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1;
                Directory.CreateDirectory(folder);
                var file = Path.Combine(folder, sessionFileName);
                if (duplicateName)
                {
                    // Clean up the ambiguous path produced by earlier versions. Session
                    // preferences were captured before this removal and are restored by
                    // host address for the new address-qualified file below.
                    var legacySession = Path.Combine(folder, Safe(nameValue) + ".ini");
                    if (!string.Equals(legacySession, file, StringComparison.OrdinalIgnoreCase) && File.Exists(legacySession))
                        File.Delete(legacySession);
                }
                var normalizedDeviceType = deviceType?.Trim() ?? string.Empty;
                var isSiteEngineNms = string.Equals(normalizedDeviceType, "Virtual ExtremeCloud IQ - Site Engine NMS-V", StringComparison.OrdinalIgnoreCase);
                var disableInteractiveMode = isSiteEngineNms
                    || string.Equals(normalizedDeviceType, "Virtual Access Control Engine IA-V", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(normalizedDeviceType, "Virtual Application Analytics Engine PV-V", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(normalizedDeviceType, "NetSNMP", StringComparison.OrdinalIgnoreCase);
                var lines = new[] {
                    "name="+nameValue,"host="+host,"port="+(protocol==0?23:22),"prot="+protocol,"profile="+profileId,
                    "username="+user,"password="+(profileId==0?ProfileRepository.EncryptPassword(password):""),"interactive="+(disableInteractiveMode ? "False" : (settings.DefaultMode=="Interactive").ToString()),"sockets=",
                    "webprotocol=https","httpsport="+(isSiteEngineNms ? "8443" : "443"),
                    "switchtype="+deviceType,"softwareversion="+Text(device["firmware"]),"sysuptime="+Text(device["sysUpTime"]),"syslocation="+Text(device["sysLocation"]),"snmpprofileid="+(snmpProfile?.Id??"")
                };
                if (preservedPreferences != null) lines = preservedPreferences.Restore(file, lines, null, host);
                // These XIQ-SE virtual appliances and NetSNMP targets are not
                // interactive ACLI targets. Apply this after restoring local
                // preferences so a resync also corrects existing sessions.
                if (disableInteractiveMode)
                {
                    lines = SetIniValue(lines, "interactive", "False");
                }
                // XIQ-SE itself additionally requires HTTPS/8443.
                if (isSiteEngineNms)
                {
                    lines = SetIniValue(lines, "webprotocol", "https");
                    lines = SetIniValue(lines, "httpsport", "8443");
                }
                File.WriteAllLines(file, lines, Encoding.Default);
                result.Imported++;
            }
            preservedPreferences?.RestoreFolderRoutes();
            ProfileRepository.Save(profiles.Where(profile => profile.Id != 0));
            if (syncSnmpCredentials) SnmpProfileRepository.Save(snmpProfiles);
            AppendLog(settings, "XIQ-SE import completed: " + result.Imported + " imported, " + result.Skipped + " skipped.");
            return result;
        }

        private static async Task<string> DownloadCompatibleAsync(XiqProfile input, Uri configuredEndpoint, IProgress<string> progress, CancellationToken cancellationToken)
        {
            var cacheKey = configuredEndpoint.Host + ":" + configuredEndpoint.Port;
            var query = NicknameUnsupported.ContainsKey(cacheKey) ? Query : QueryWithNickname;
            var content = await DownloadAsync(input, configuredEndpoint, query, progress, cancellationToken).ConfigureAwait(false);
            if (ReferenceEquals(query, Query) || !HasUnsupportedNicknameError(content)) return content;

            NicknameUnsupported[cacheKey] = true;
            progress?.Report("The XIQ-SE version does not expose a nickname field; continuing with the compatible device query...");
            AppendLog(AppSettings.Load(), "XIQ-SE GraphQL schema does not expose Device.nickName; retrying with the compatible query.");
            return await DownloadAsync(input, configuredEndpoint, Query, progress, cancellationToken).ConfigureAwait(false);
        }

        private static bool HasUnsupportedNicknameError(string content)
        {
            if (string.IsNullOrWhiteSpace(content)) return false;
            try
            {
                var errors = JObject.Parse(content)["errors"] as JArray;
                return errors != null && errors.OfType<JObject>()
                    .Select(error => Text(error["message"]))
                    .Any(message => message.IndexOf("nickname", StringComparison.OrdinalIgnoreCase) >= 0
                        && (message.IndexOf("undefined", StringComparison.OrdinalIgnoreCase) >= 0
                            || message.IndexOf("cannot query", StringComparison.OrdinalIgnoreCase) >= 0
                            || message.IndexOf("unknown field", StringComparison.OrdinalIgnoreCase) >= 0));
            }
            catch
            {
                return false;
            }
        }

        private static async Task<string> DownloadAsync(XiqProfile input, Uri configuredEndpoint, string query, IProgress<string> progress, CancellationToken cancellationToken)
        {
            var settings = AppSettings.Load();
            var route = string.IsNullOrWhiteSpace(input.ConnectionRoute) ? "Default" : input.ConnectionRoute;
            var relay = RelayRouteResolver.ResolveRoute(route);
            AppendLog(settings, "XIQ-SE connection route: " + (relay == null ? "Direct" : "Relay " + relay.Name)
                + "; target=" + configuredEndpoint.Host + ":" + configuredEndpoint.Port + "; routeId=" + route);

            var request = new UriBuilder(configuredEndpoint) {
                Path = "/nbi/graphql/",
                Query = "query=" + Uri.EscapeDataString(query)
            };
            var uri = request.Uri;
            string content;
            progress?.Report(relay == null ? "Connecting directly to XIQ-SE..." : "Connecting to XIQ-SE through relay " + relay.Name + "...");
            using (var handler = new SocketsHttpHandler { UseProxy = false })
            using (var client = new HttpClient(handler) { Timeout = relay == null ? TimeSpan.FromSeconds(30) : TimeSpan.FromMinutes(2) })
            {
                if (input.AcceptSelfSignedCertificate)
                {
                    // XIQ-SE appliances are commonly addressed by IP while their
                    // locally generated certificate contains a host name.  This
                    // explicit compatibility option therefore restores the legacy
                    // NetOps behaviour for this profile only.  Without the option,
                    // SocketsHttpHandler performs the complete platform validation.
                    handler.SslOptions.RemoteCertificateValidationCallback =
                        (_, certificate, __, ___) => certificate != null;
                }
                if (relay != null)
                {
                    // Keep TLS and credential handling in NetOps. The Relay only
                    // transports the TCP stream and never receives XIQ credentials.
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
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(input.User + ":" + input.Password)));
                using (var response = await client.GetAsync(uri, cancellationToken).ConfigureAwait(false))
                {
                    content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode) throw new InvalidOperationException("XIQ-SE returned " + (int)response.StatusCode + " " + response.ReasonPhrase + Detail(content));
                }
            }
            return content;
        }

        private static SnmpProfile ImportSnmpReadProfile(XiqProfile input, JObject apiProfile, IList<SnmpProfile> profiles, ISet<string> imported)
        {
            var credential = apiProfile["readCredential"] as JObject;
            if (credential == null || profiles == null) return null;

            var credentialName = Text(credential["credentialName"]);
            if (string.IsNullOrWhiteSpace(credentialName)) credentialName = Text(apiProfile["profileName"]) + " Read";
            var server = NetworkAddress.NormalizeHost(input.IP);
            imported.Add(server + "|" + credentialName);

            var profileName = "XIQ-SE " + server + " - " + credentialName;
            var synchronizationSource = "XIQ-SE:" + server;
            var profile = profiles.FirstOrDefault(item => string.Equals(item.SynchronizationSource, synchronizationSource, StringComparison.OrdinalIgnoreCase) && string.Equals(item.SynchronizationId, credentialName, StringComparison.OrdinalIgnoreCase))
                ?? profiles.FirstOrDefault(item => string.Equals(item.Name, profileName, StringComparison.OrdinalIgnoreCase));
            if (profile == null)
            {
                profile = new SnmpProfile { Id = Guid.NewGuid().ToString("N"), Name = profileName };
                profiles.Add(profile);
            }

            profile.Name = profileName;
            profile.SynchronizationSource = synchronizationSource;
            profile.SynchronizationId = credentialName;
            profile.Version = SnmpVersion(apiProfile, credential);
            profile.Community = Text(credential["communityName"]);
            profile.UserName = Text(credential["userName"]);
            profile.SecurityLevel = profile.Version == "SNMPv3" ? SnmpSecurityLevel(Text(apiProfile["readSecLevel"])) : "community";
            profile.AuthenticationProtocol = AuthenticationProtocol(Text(credential["authType"]));
            profile.AuthenticationPassword = Text(credential["authPassword"]);
            profile.PrivacyProtocol = PrivacyProtocol(Text(credential["privType"]));
            profile.PrivacyPassword = Text(credential["privPassword"]);
            profile.UseForDiscovery = true;
            return profile;
        }

        private static string SnmpVersion(JObject apiProfile, JObject credential)
        {
            if (Flag(credential["v3"]) || Flag(apiProfile["v3"])) return "SNMPv3";
            if (Flag(credential["v2"]) || Flag(apiProfile["v2"])) return "SNMPv2c";
            if (Flag(credential["v1"]) || Flag(apiProfile["v1"])) return "SNMPv1";
            var value = (Text(credential["snmpType"]) + " " + Text(apiProfile["snmpType"])).ToLowerInvariant();
            if (value.Contains("3")) return "SNMPv3";
            if (value.Contains("2")) return "SNMPv2c";
            return "SNMPv1";
        }

        private static bool Flag(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return false;
            if (token.Type == JTokenType.Boolean) return token.Value<bool>();
            var value = token.ToString().Trim();
            return value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.Equals("yes", StringComparison.OrdinalIgnoreCase);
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
        private static string Text(JToken token) => token?.Type == JTokenType.Null ? "" : token?.ToString() ?? "";
        private static string[] SetIniValue(IEnumerable<string> source, string key, string value)
        {
            var prefix = key + "=";
            var lines = source?.ToList() ?? new List<string>();
            var index = lines.FindIndex(line => line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) lines[index] = prefix + value;
            else lines.Add(prefix + value);
            return lines.ToArray();
        }
        internal static bool IsIgnoredDeviceCategory(IEnumerable<string> ignored, string family, string deviceType)
        {
            var normalizedFamily = NormalizeDeviceCategory(family);
            var normalizedType = NormalizeDeviceCategory(deviceType);
            return ignored.Any(value => normalizedFamily.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0 || normalizedType.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0);
        }
        internal static string NormalizeDeviceCategory(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            var result = new StringBuilder(); var pendingSpace = false;
            foreach (var character in value.Trim())
            {
                if (char.IsLetterOrDigit(character)) { if (pendingSpace && result.Length > 0) result.Append(' '); result.Append(char.ToUpperInvariant(character)); pendingSpace = false; }
                else pendingSpace = true;
            }
            return result.ToString();
        }
        private static string Safe(string value) { value = value ?? ""; foreach (var c in Path.GetInvalidFileNameChars()) value = value.Replace(c, '_'); return value.Trim(); }

        private static string Detail(string content) { if (string.IsNullOrWhiteSpace(content)) return "."; var compact = content.Replace("\r", " ").Replace("\n", " ").Trim(); return ": " + compact.Substring(0, Math.Min(300, compact.Length)); }
        private static void AppendLog(AppSettings settings, string message) { try { var file = NetOpsDataPath.Combine(settings, "log.txt"); Directory.CreateDirectory(Path.GetDirectoryName(file)); File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " - Info - " + message + Environment.NewLine); } catch { } }
    }
}
