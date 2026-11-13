using ACLISessionManager.Wpf.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ACLISessionManager.Wpf.Services
{
    internal sealed class SessionProfileHintStore
    {
        private readonly Dictionary<string, List<SessionNode>> byHost = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyDictionary<string, string> SnmpProfileIds { get; }
        public IReadOnlyDictionary<string, int> SshProfileIds { get; }
        public IReadOnlyDictionary<string, string> HostsByName { get; }

        private SessionProfileHintStore(IEnumerable<SessionNode> roots)
        {
            var sessionsByName = Flatten(roots)
                .Where(node => !node.IsFolder && !string.IsNullOrWhiteSpace(node.Host))
                .ToList();
            foreach (var node in sessionsByName)
            {
                var host = NetworkAddress.NormalizeHost(node.Host);
                if (!byHost.TryGetValue(host, out var sessions)) byHost[host] = sessions = new List<SessionNode>();
                sessions.Add(node);
            }
            HostsByName = sessionsByName
                .Where(node => !string.IsNullOrWhiteSpace(node.Name))
                .GroupBy(node => node.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() == 1)
                .ToDictionary(
                    group => group.Key,
                    group => NetworkAddress.NormalizeHost(group.First().Host),
                    StringComparer.OrdinalIgnoreCase);
            var snmpProfileIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var sshProfileIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in byHost)
            {
                var snmpNode = pair.Value.FirstOrDefault(node => !string.IsNullOrWhiteSpace(node.SnmpProfileId));
                if (snmpNode != null)
                {
                    snmpProfileIds.TryAdd(pair.Key, snmpNode.SnmpProfileId);
                }
                var sshNode = pair.Value.FirstOrDefault(node => node.ProfileId > 0 || node.DiscoverySshProfileId > 0);
                if (sshNode != null)
                {
                    var profileId = sshNode.ProfileId > 0 ? sshNode.ProfileId : sshNode.DiscoverySshProfileId.Value;
                    sshProfileIds.TryAdd(pair.Key, profileId);
                }
            }
            SnmpProfileIds = snmpProfileIds;
            SshProfileIds = sshProfileIds;
        }

        public static SessionProfileHintStore Load() => new(new SessionRepository().Load());

        public SessionNode FindSession(SnmpDiscoveredDevice device)
        {
            if (device == null) return null;
            var addresses = new[] { device.Address }
                .Concat(device.ManagementAddressAliases ?? Enumerable.Empty<string>())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(NetworkAddress.NormalizeHost)
                .Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var address in addresses)
                if (byHost.TryGetValue(address, out var sessions))
                {
                    var usable = sessions.FirstOrDefault(session => HasCredentials(SessionCredentialResolver.Resolve(session)));
                    if (usable != null) return usable;
                }
            return null;
        }

        public SessionNode FindAnySession(SnmpDiscoveredDevice device)
        {
            if (device == null) return null;
            var addresses = new[] { device.Address }
                .Concat(device.ManagementAddressAliases ?? Enumerable.Empty<string>())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(NetworkAddress.NormalizeHost)
                .Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var address in addresses)
                if (byHost.TryGetValue(address, out var sessions) && sessions.Count > 0)
                    return sessions[0];
            return null;
        }

        public SessionNode FindSessionWithContainingWindow(SnmpDiscoveredDevice device)
        {
            if (device == null) return null;
            var addresses = new[] { device.Address }
                .Concat(device.ManagementAddressAliases ?? Enumerable.Empty<string>())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(NetworkAddress.NormalizeHost)
                .Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var address in addresses)
                if (byHost.TryGetValue(address, out var sessions))
                {
                    var match = sessions.FirstOrDefault(session => !string.IsNullOrWhiteSpace(session.ContainingWindow));
                    if (match != null) return match;
                }
            return null;
        }

        private static bool HasCredentials(ResolvedSessionCredentials credentials) =>
            credentials != null && !string.IsNullOrWhiteSpace(credentials.User);

        public void Remember(IEnumerable<SnmpDiscoveredDevice> devices)
        {
            foreach (var device in devices ?? Enumerable.Empty<SnmpDiscoveredDevice>())
            {
                var host = NetworkAddress.NormalizeHost(device.Address);
                if (!byHost.TryGetValue(host, out var sessions)) continue;
                foreach (var session in sessions)
                {
                    SessionSnmpAssignment.RememberIfUnassigned(session.FilePath, device.MatchedSnmpProfileId);
                    if (device.MatchedSshProfileId.HasValue) Set(session.FilePath, "discoverysshprofileid", device.MatchedSshProfileId.Value.ToString());
                }
            }
        }

        public bool RememberTopologyPolling(SnmpDiscoveredDevice device, bool enabled, int? intervalMinutes)
        {
            var session = FindAnySession(device);
            if (session == null) return false;
            Set(session.FilePath, "topologypollingenabled", enabled.ToString());
            Set(session.FilePath, "topologypollingintervalminutes", intervalMinutes > 0 ? intervalMinutes.Value.ToString() : "");
            session.TopologyPollingEnabled = enabled;
            session.TopologyPollingIntervalMinutes = intervalMinutes > 0 ? intervalMinutes : null;
            return true;
        }

        private static IEnumerable<SessionNode> Flatten(IEnumerable<SessionNode> nodes)
        {
            foreach (var node in nodes ?? Enumerable.Empty<SessionNode>())
            {
                yield return node;
                foreach (var child in Flatten(node.Children)) yield return child;
            }
        }

        private static void Set(string file, string key, string value)
        {
            if (string.IsNullOrWhiteSpace(file) || !File.Exists(file)) return;
            var lines = File.ReadAllLines(file, Encoding.Default).ToList();
            var index = lines.FindIndex(line => line.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase));
            if (index >= 0) lines[index] = key + "=" + value; else lines.Add(key + "=" + value);
            var temporary = file + ".profilehint.new";
            File.WriteAllLines(temporary, lines, Encoding.Default);
            File.Move(temporary, file, true);
        }
    }
}
