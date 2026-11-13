using System;
using System.Collections.Generic;
using System.Linq;
using ACLISessionManager.Wpf.Models;

namespace ACLISessionManager.Wpf.Services
{
    public static class SnmpProfileSelection
    {
        public static List<SnmpProfile> ForDiscovery(IEnumerable<SnmpProfile> profiles, IReadOnlyDictionary<string, string> assignments)
        {
            var assigned = new HashSet<string>(assignments?.Values ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            return profiles.Where(p => p != null && (p.UseForDiscovery || assigned.Contains(p.Id))).ToList();
        }
        public static List<SnmpProfile> ForTarget(IEnumerable<SnmpProfile> profiles, string assignedId) =>
            string.IsNullOrWhiteSpace(assignedId) ? profiles.Where(p => p.UseForDiscovery).ToList() : profiles.Where(p => string.Equals(p.Id, assignedId, StringComparison.OrdinalIgnoreCase)).Take(1).ToList();
    }
}
