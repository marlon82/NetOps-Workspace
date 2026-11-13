using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ACLISessionManager.Wpf.Services
{
    public sealed class RelayProfile
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "NetOps Relay";
        public string ApiUrl { get; set; } = "https://relay.example.net:7443";
        public string ServerCertificateSha256 { get; set; } = "";
        public string ClientCertificatePath { get; set; } = "";
        public string ClientCertificatePassword { get; set; } = "";
        public bool TryDirectFirst { get; set; }
        public int MaxParallelConnections { get; set; } = 8;
        public bool IsDefault { get; set; }
        public bool RetainImages { get; set; }
        public override string ToString() => Name;
        public void Validate()
        {
            if (!Uri.TryCreate(ApiUrl, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo) || uri.AbsolutePath != "/" || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
                throw new ArgumentException(LocalizationService.Text("Enter an HTTPS origin, for example https://relay.example.net:7443."));
            if (string.IsNullOrWhiteSpace(Name) || Name.Contains('\n') || Name.Contains('\r')) throw new ArgumentException(LocalizationService.Text("Enter a relay name."));
            if (NormalizeFingerprint(ServerCertificateSha256).Length != 64 || !NormalizeFingerprint(ServerCertificateSha256).All(Uri.IsHexDigit)) throw new ArgumentException(LocalizationService.Text("Enter the 64 hexadecimal characters of the relay certificate SHA-256 fingerprint."));
            if (!File.Exists(ClientCertificatePath)) throw new ArgumentException(LocalizationService.Text("Select an existing client certificate PFX file."));
            if (MaxParallelConnections < 1 || MaxParallelConnections > 64) throw new ArgumentException(LocalizationService.Text("Parallel connections must be between 1 and 64."));
        }
        public static string NormalizeFingerprint(string value) => (value ?? "").Replace(":", "").Replace(" ", "").Trim().ToUpperInvariant();
    }

    internal static class RelayProfileRepository
    {
        public static event Action Changed;
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("NetOps Relay profiles v1");
        private static string FileName => Path.Combine(ApplicationDataPath.Root, "relays.secure");
        public static List<RelayProfile> Load()
        {
            if (!File.Exists(FileName)) return new List<RelayProfile>();
            var json = ProtectedData.Unprotect(File.ReadAllBytes(FileName), Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<List<RelayProfile>>(json) ?? new List<RelayProfile>();
        }
        public static void Save(IEnumerable<RelayProfile> profiles)
        {
            var list = profiles.ToList();
            if (list.Count(x => x.IsDefault) > 1 || list.Select(x => x.Id).Distinct().Count() != list.Count) throw new ArgumentException(LocalizationService.Text("Relay IDs must be unique and only one relay may be the default."));
            foreach (var profile in list) profile.Validate();
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(list), Entropy, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(FileName + ".new", bytes);
            File.Move(FileName + ".new", FileName, true);
            Changed?.Invoke();
        }
    }

    internal sealed class RelayRouteChoice
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public override string ToString() => Label;
    }

    internal static class RelayRouteResolver
    {
        private static readonly object IndexLock = new();
        private static DateTime indexExpiresUtc;
        private static string indexedRoot;
        private static Dictionary<string, List<string>> indexedSessions = new(StringComparer.OrdinalIgnoreCase);
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> DiscoveredRoutes = new(StringComparer.OrdinalIgnoreCase);
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> ExplicitRoutes = new(StringComparer.OrdinalIgnoreCase);
        public static void RegisterDiscovered(RelayProfile relay, IEnumerable<string> hosts)
        {
            RegisterRoute(relay.Id, hosts);
        }
        public static void RegisterRoute(string route, IEnumerable<string> hosts)
        {
            if (string.IsNullOrEmpty(route) || route == "Default") return;
            foreach (var host in hosts.Where(h => !string.IsNullOrWhiteSpace(h))) DiscoveredRoutes.AddOrUpdate(host, route, (_, existing) => existing == route ? existing : "AmbiguousRelay");
        }
        public static void RegisterExplicitRoute(string route, IEnumerable<string> hosts)
        {
            if (string.IsNullOrWhiteSpace(route) || route.Equals("Default", StringComparison.OrdinalIgnoreCase)) return;
            foreach (var host in hosts.Where(h => !string.IsNullOrWhiteSpace(h))) ExplicitRoutes[NetworkAddress.NormalizeHost(host)] = route;
        }
        public static List<RelayRouteChoice> Choices(string current = null)
        {
            var values = new List<RelayRouteChoice> {
                new RelayRouteChoice { Id = "Default", Label = LocalizationService.Text("Default / inherit") },
                new RelayRouteChoice { Id = "Direct", Label = LocalizationService.Text("Direct connection") }
            };
            if (RelayFeatureAccess.IsUnlocked) values.AddRange(RelayProfileRepository.Load().Select(p => new RelayRouteChoice { Id = p.Id, Label = p.Name }));
            if (!string.IsNullOrEmpty(current) && !values.Any(v => v.Id == current)) values.Add(new RelayRouteChoice { Id = current, Label = LocalizationService.Text("Unavailable relay (") + current + ")" });
            return values;
        }

        public static RelayProfile Resolve(string host, string sessionPath = null)
        {
            if (!RelayFeatureAccess.IsUnlocked) return null;
            var root = Path.GetFullPath(NetOpsDataPath.Combine("Sessions"));
            if (sessionPath == null || !File.Exists(sessionPath) && !Directory.Exists(sessionPath))
            {
                var normalizedHost = NetworkAddress.NormalizeHost(host);
                if (ExplicitRoutes.TryGetValue(normalizedHost, out var explicitRoute)) return ResolveId(explicitRoute);
                List<string> matches;
                lock (IndexLock)
                {
                    if (DateTime.UtcNow >= indexExpiresUtc || indexedRoot != root)
                    {
                        indexedSessions = new SessionRepository(root).Load().SelectMany(Flatten).Where(n => !n.IsFolder && !string.IsNullOrEmpty(n.Host)).GroupBy(n => NetworkAddress.NormalizeHost(n.Host), StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.Select(n => n.FilePath).ToList(), StringComparer.OrdinalIgnoreCase);
                        indexedRoot = root; indexExpiresUtc = DateTime.UtcNow.AddSeconds(3);
                    }
                    matches = indexedSessions.TryGetValue(normalizedHost, out var paths) ? paths : new List<string>();
                }
                var routes = matches.Select(path => EffectiveRoute(path, root)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (routes.Count > 1) throw new InvalidOperationException(LocalizationService.Text("This host has conflicting session routes. Use a unique host or assign the same route to its sessions."));
                return ResolveId(routes.FirstOrDefault() ?? (DiscoveredRoutes.TryGetValue(host, out var discovered) ? discovered : "Default"));
            }
            return ResolveId(EffectiveRoute(sessionPath, root));
        }

        internal static RelayProfile ResolveRoute(string route) => ResolveId(string.IsNullOrWhiteSpace(route) ? "Default" : route);

        private static IEnumerable<ACLISessionManager.Wpf.Models.SessionNode> Flatten(ACLISessionManager.Wpf.Models.SessionNode node)
        {
            yield return node;
            foreach (var child in node.Children.SelectMany(Flatten)) yield return child;
        }
        private static string ReadRoute(string file)
        {
            if (!File.Exists(file)) return "Default";
            return File.ReadLines(file, Encoding.Default).Where(line => line.StartsWith("connectionroute=", StringComparison.OrdinalIgnoreCase)).Select(line => line.Substring("connectionroute=".Length).Trim()).LastOrDefault() ?? "Default";
        }
        internal static string EffectiveRoute(string sessionPath, string root)
        {
            var route = ReadRoute(sessionPath);
            if (!IsDefault(route)) return route;
            var directory = Directory.Exists(sessionPath) ? sessionPath : Path.GetDirectoryName(sessionPath);
            while (directory != null && (string.Equals(directory, root, StringComparison.OrdinalIgnoreCase) || directory.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            {
                route = ReadRoute(Path.Combine(directory, "__FolderData__.ini"));
                if (!IsDefault(route)) return route;
                if (string.Equals(directory, root, StringComparison.OrdinalIgnoreCase)) break;
                directory = Path.GetDirectoryName(directory);
            }
            return "Default";
        }
        private static bool IsDefault(string route) => string.IsNullOrEmpty(route) || route.Equals("Default", StringComparison.OrdinalIgnoreCase);
        private static RelayProfile ResolveId(string route)
        {
            if (route == "AmbiguousRelay") throw new InvalidOperationException(LocalizationService.Text("This discovered address exists on multiple relays. Create a session with an explicit route before connecting."));
            if (route.Equals("Direct", StringComparison.OrdinalIgnoreCase)) return null;
            var profiles = RelayProfileRepository.Load();
            if (IsDefault(route)) return profiles.SingleOrDefault(p => p.IsDefault);
            return profiles.FirstOrDefault(p => p.Id == route) ?? throw new InvalidOperationException(LocalizationService.Text("The assigned relay is unavailable. Select Direct or another relay explicitly."));
        }
    }
}
