using System;
using System.Collections.Generic;
using System.Linq;

namespace ACLISessionManager.Wpf.Services
{
    internal static class TopologyNniSummary
    {
        internal readonly record struct Row(string Type, string Status);
        public static IReadOnlyList<Row> Build(string kind, string linkStatus, bool pollingDown, IEnumerable<(bool Boundary, string Scope, string State)> observations)
        {
            if (kind != "FabricConnect") return new[] { new Row(kind, pollingDown ? "Down" : linkStatus) };
            var entries = observations.Where(v => v.Boundary).ToList();
            var result = new List<Row>();
            foreach (var scope in new[] { "Home", "Remote" })
            {
                var matches = entries.Where(v => string.Equals(v.Scope?.Trim(), scope, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count == 0) continue;
                // Roles belong to the reporting BN, not to the opposite endpoint.
                // Preserve differing observations rather than inventing peer agreement.
                var states = matches.Select(v => string.IsNullOrWhiteSpace(v.State) ? "Unknown" : v.State.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(v => v, StringComparer.OrdinalIgnoreCase);
                result.Add(new Row("IS-IS NNI " + scope, pollingDown ? "Down" : string.Join(" / ", states)));
            }
            return result.Count > 0 ? result : new[] { new Row("IS-IS NNI", pollingDown ? "Down" : linkStatus) };
        }
    }
}
