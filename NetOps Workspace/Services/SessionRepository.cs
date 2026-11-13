using ACLISessionManager.Wpf.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace ACLISessionManager.Wpf.Services
{
    public sealed class SessionRepository
    {
        public string SessionRoot { get; }
        public bool LastQueryWasBoolean { get; private set; }
        public int LastPrimaryMatchCount { get; private set; }
        public int LastCombinedMatchCount { get; private set; }
        private string[] searchTerms = Array.Empty<string>();
        private string[][] searchGroups = Array.Empty<string[]>();
        private IReadOnlyList<RelayProfile> relayProfiles = Array.Empty<RelayProfile>();

        public SessionRepository(string sessionRoot = null)
        {
            SessionRoot = sessionRoot ?? NetOpsDataPath.Combine("Sessions");
        }

        public List<SessionNode> Load(string query = null, CancellationToken cancellationToken = default)
        {
            searchGroups = ParseGroups(query);
            searchTerms = searchGroups.SelectMany(group => group).ToArray();
            LastQueryWasBoolean = searchTerms.Length > 1;
            LastPrimaryMatchCount = 0;
            LastCombinedMatchCount = 0;
            if (!Directory.Exists(SessionRoot)) return new List<SessionNode>();
            try { relayProfiles = RelayFeatureAccess.IsUnlocked ? RelayProfileRepository.Load() : Array.Empty<RelayProfile>(); }
            catch { relayProfiles = Array.Empty<RelayProfile>(); }
            var rootSettings = FolderSettingsRepository.Load(SessionRoot);
            var rootRoute = EffectiveRoute(rootSettings.ConnectionRoute, "Default");
            return LoadDirectory(SessionRoot, query?.Trim(), cancellationToken, rootSettings.TopologyPollingIntervalMinutes, rootRoute).ToList();
        }

        private IEnumerable<SessionNode> LoadDirectory(string path, string query, CancellationToken cancellationToken, int? inheritedPollingIntervalMinutes, string inheritedRoute)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var directory in Directory.EnumerateDirectories(path)
                .OrderBy(x => Path.GetFileName(x), NaturalStringComparer.CurrentCultureIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var folderSettings = FolderSettingsRepository.Load(directory);
                var effectivePollingInterval = folderSettings.TopologyPollingIntervalMinutes ?? inheritedPollingIntervalMinutes;
                var effectiveRoute = EffectiveRoute(folderSettings.ConnectionRoute, inheritedRoute);
                var children = LoadDirectory(directory, query, cancellationToken, effectivePollingInterval, effectiveRoute).ToList();
                var folderMatches = Matches(Path.GetFileName(directory), query);
                if (folderMatches || children.Count > 0)
                {
                    var folder = new SessionNode
                    {
                        Name = Path.GetFileName(directory),
                        FilePath = directory,
                        ConnectionRoute = folderSettings.ConnectionRoute,
                        IsFolder = true,
                        TopologyPollingIntervalMinutes = folderSettings.TopologyPollingIntervalMinutes,
                        InheritedTopologyPollingIntervalMinutes = inheritedPollingIntervalMinutes,
                        IsSearchMatch = folderMatches && !string.IsNullOrWhiteSpace(query),
                        IsExpanded = !string.IsNullOrWhiteSpace(query)
                    };
                    foreach (var child in children) folder.Children.Add(child);
                    var folderRelay = ResolveRelay(effectiveRoute);
                    // Bulk editing a folder intentionally updates the contained
                    // sessions. When the folder itself still inherits "Default",
                    // reflect the common effective route of all descendants in the
                    // tree as well. This keeps folder and subfolder badges aligned
                    // with the sessions they represent without overriding an
                    // explicit Direct folder route.
                    if (effectiveRoute.Equals("Default", StringComparison.OrdinalIgnoreCase))
                        folderRelay = CommonDescendantRelay(children) ?? folderRelay;
                    folder.SetResolvedRelay(folderRelay);
                    folder.RecalculateFolderStatistics();
                    yield return folder;
                }
            }

            // Session filenames can differ from the display name stored inside the
            // INI file (for example after imports or renames). Sort the tree by the
            // name users actually see, not by the backing filename.
            foreach (var session in Directory.EnumerateFiles(path, "*.ini")
                .Where(x => !x.EndsWith("__FolderData__.ini", StringComparison.OrdinalIgnoreCase))
                .Select(file => { cancellationToken.ThrowIfCancellationRequested(); return Read(file); })
                .OrderBy(node => node.Name, NaturalStringComparer.CurrentCultureIgnoreCase))
            {
                session.InheritedTopologyPollingIntervalMinutes = inheritedPollingIntervalMinutes;
                session.SetResolvedRelay(ResolveRelay(EffectiveRoute(session.ConnectionRoute, inheritedRoute)));
                var searchable = string.Join(" ", session.Name, session.Host, session.SwitchType, session.SoftwareVersion, session.SysUptime, session.SysLocation);
                if (searchTerms.Length > 1 && Contains(searchable, searchTerms[0])) LastPrimaryMatchCount++;
                if (Matches(searchable, query)) { if (searchTerms.Length > 1) LastCombinedMatchCount++; session.IsSearchMatch = !string.IsNullOrWhiteSpace(query); yield return session; }
            }
        }

        public List<SessionNode> Filter(IEnumerable<SessionNode> source, string query, CancellationToken cancellationToken = default)
        {
            searchGroups = ParseGroups(query);
            searchTerms = searchGroups.SelectMany(group => group).ToArray();
            LastQueryWasBoolean = searchTerms.Length > 1;
            LastPrimaryMatchCount = 0;
            LastCombinedMatchCount = 0;
            if (searchTerms.Length == 0) return source?.Where(node => !node.IsFavoriteFolder).ToList() ?? new List<SessionNode>();
            return FilterNodes(source ?? Enumerable.Empty<SessionNode>(), query?.Trim(), cancellationToken).ToList();
        }

        private IEnumerable<SessionNode> FilterNodes(IEnumerable<SessionNode> source, string query, CancellationToken cancellationToken)
        {
            foreach (var node in source)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (node.IsFavoriteFolder || node.IsFavoriteLink) continue;
                if (node.IsFolder)
                {
                    var children = FilterNodes(node.Children, query, cancellationToken).ToList();
                    var folderMatches = Matches(node.Name, query);
                    if (!folderMatches && children.Count == 0) continue;
                    var clone = Clone(node);
                    clone.IsSearchMatch = folderMatches;
                    clone.IsExpanded = true;
                    foreach (var child in children) clone.Children.Add(child);
                    clone.RecalculateFolderStatistics();
                    yield return clone;
                    continue;
                }

                var searchable = string.Join(" ", node.Name, node.Host, node.SwitchType, node.SoftwareVersion, node.SysUptime, node.SysLocation);
                if (searchTerms.Length > 1 && Contains(searchable, searchTerms[0])) LastPrimaryMatchCount++;
                if (!Matches(searchable, query)) continue;
                if (searchTerms.Length > 1) LastCombinedMatchCount++;
                var match = Clone(node);
                match.IsSearchMatch = true;
                yield return match;
            }
        }

        private static SessionNode Clone(SessionNode source)
        {
            var clone = new SessionNode
            {
                Name = source.Name, FilePath = source.FilePath, ConnectionRoute = source.ConnectionRoute,
                Host = source.Host, Port = source.Port, HttpsPort = source.HttpsPort, WebProtocol = source.WebProtocol,
                Protocol = source.Protocol, ProfileId = source.ProfileId, SnmpProfileId = source.SnmpProfileId,
                DiscoverySshProfileId = source.DiscoverySshProfileId, SwitchType = source.SwitchType,
                SoftwareVersion = source.SoftwareVersion, SysUptime = source.SysUptime, SysLocation = source.SysLocation,
                ContainingWindow = source.ContainingWindow, DeviceIcon = source.DeviceIcon,
                TopologyPollingEnabled = source.TopologyPollingEnabled,
                TopologyPollingIntervalMinutes = source.TopologyPollingIntervalMinutes,
                InheritedTopologyPollingIntervalMinutes = source.InheritedTopologyPollingIntervalMinutes,
                IsFolder = source.IsFolder, IsXiqSyncRoot = source.IsXiqSyncRoot, XiqSyncServer = source.XiqSyncServer,
                XiqLastSyncUtc = source.XiqLastSyncUtc, IsFabricNavigatorSyncRoot = source.IsFabricNavigatorSyncRoot,
                FabricNavigatorSyncServer = source.FabricNavigatorSyncServer, FabricNavigatorLastSyncUtc = source.FabricNavigatorLastSyncUtc
            };
            // The source tree was resolved once while it was loaded. Reuse that
            // result so a search never reads session/folder files or decrypts the
            // relay profile store again.
            clone.SetResolvedRelay(source.ResolvedRelay);
            return clone;
        }

        private static string EffectiveRoute(string route, string inheritedRoute) =>
            string.IsNullOrWhiteSpace(route) || route.Equals("Default", StringComparison.OrdinalIgnoreCase) ? inheritedRoute : route;

        private RelayProfile ResolveRelay(string route)
        {
            if (route != null && route.Equals("Direct", StringComparison.OrdinalIgnoreCase)) return null;
            if (string.IsNullOrWhiteSpace(route) || route.Equals("Default", StringComparison.OrdinalIgnoreCase))
                return relayProfiles.SingleOrDefault(profile => profile.IsDefault);
            return relayProfiles.FirstOrDefault(profile => string.Equals(profile.Id, route, StringComparison.OrdinalIgnoreCase));
        }

        private static RelayProfile CommonDescendantRelay(IEnumerable<SessionNode> nodes)
        {
            RelayProfile common = null;
            var foundSession = false;
            foreach (var session in FlattenSessions(nodes))
            {
                foundSession = true;
                var relay = session.ResolvedRelay;
                if (relay == null) return null;
                if (common == null) common = relay;
                else if (!string.Equals(common.Id, relay.Id, StringComparison.OrdinalIgnoreCase)) return null;
            }
            return foundSession ? common : null;
        }

        private static IEnumerable<SessionNode> FlattenSessions(IEnumerable<SessionNode> nodes)
        {
            foreach (var node in nodes ?? Enumerable.Empty<SessionNode>())
            {
                if (!node.IsFolder) { yield return node; continue; }
                foreach (var child in FlattenSessions(node.Children)) yield return child;
            }
        }

        private bool Matches(string value, string query)
        {
            if (searchTerms.Length == 0) return true;
            return searchGroups.Any(group => group.All(term => Contains(value, term)));
        }
        private static bool Contains(string value, string term) => (value ?? "").IndexOf(term, StringComparison.CurrentCultureIgnoreCase) >= 0;
        private static string[][] ParseGroups(string query) => string.IsNullOrWhiteSpace(query) ? Array.Empty<string[]>() : query.Split(new[] { "||" }, StringSplitOptions.RemoveEmptyEntries).Select(group => group.Split(new[] { "&&" }, StringSplitOptions.RemoveEmptyEntries).Select(term => term.Trim()).Where(term => term.Length > 0).ToArray()).Where(group => group.Length > 0).ToArray();

        private static SessionNode Read(string file)
        {
            var node = new SessionNode { Name = Path.GetFileNameWithoutExtension(file), FilePath = file };
            try
            {
                foreach (var line in File.ReadLines(file, Encoding.Default))
                {
                    var separator = line.IndexOf('=');
                    if (separator < 1) continue;
                    var key = line.Substring(0, separator).Trim().ToLowerInvariant();
                    var value = line.Substring(separator + 1).Trim();
                    switch (key)
                    {
                        case "connectionroute": node.ConnectionRoute = value; break;
                        // Keep the filename fallback when an older or incomplete
                        // session contains an empty name value. This is especially
                        // important after a failed metadata refresh: the device must
                        // remain identifiable in the tree even without an SNMP reply.
                        case "name": if (!string.IsNullOrWhiteSpace(value)) node.Name = value; break;
                        case "host": node.Host = NetworkAddress.NormalizeHost(value); break;
                        case "port": int.TryParse(value, out var port); node.Port = port; break;
                        case "httpsport": if (int.TryParse(value, out var httpsPort) && httpsPort is >= 1 and <= 65535) node.HttpsPort = httpsPort; break;
                        case "webprotocol": node.WebProtocol = string.Equals(value, "http", StringComparison.OrdinalIgnoreCase) ? "http" : "https"; break;
                        case "prot": int.TryParse(value, out var protocol); node.Protocol = protocol; break;
                        case "profile": if (int.TryParse(value, out var profileId)) node.ProfileId = profileId; break;
                        case "snmpprofileid": node.SnmpProfileId = value; break;
                        case "discoverysshprofileid": if (int.TryParse(value, out var discoveryProfileId)) node.DiscoverySshProfileId = discoveryProfileId; break;
                        case "switchtype": node.SwitchType = value; break;
                        case "softwareversion": node.SoftwareVersion = value; break;
                        case "sysuptime": node.SysUptime = value; break;
                        case "syslocation": node.SysLocation = value; break;
                        case "containingwindow": node.ContainingWindow = value; break;
                        case "deviceicon": node.DeviceIcon = value; break;
                        case "topologypollingenabled": if (bool.TryParse(value, out var pollingEnabled)) node.TopologyPollingEnabled = pollingEnabled; break;
                        case "topologypollingintervalminutes": if (int.TryParse(value, out var pollingMinutes) && pollingMinutes > 0) node.TopologyPollingIntervalMinutes = pollingMinutes; break;
                    }
                }
            }
            catch { }
            return node;
        }
    }
}
