using System;
using System.Text.RegularExpressions;

namespace ACLISessionManager.Wpf.Services
{
    public static class TopologyInterfaceIdentity
    {
        public static bool MatchesIfIndexAlias(
            string observedPort,
            string interfaceName,
            int interfaceIndex)
        {
            if (string.Equals(
                    Normalize(observedPort),
                    Normalize(interfaceName),
                    StringComparison.OrdinalIgnoreCase))
                return !string.IsNullOrWhiteSpace(observedPort);

            if (interfaceIndex <= 0 || string.IsNullOrWhiteSpace(observedPort))
                return false;

            var text = observedPort.Trim();
            var explicitIndex = Regex.Match(
                text,
                @"^ifIndex\s*[:#-]?\s*(\d+)$",
                RegexOptions.IgnoreCase);
            if (explicitIndex.Success)
                return int.TryParse(explicitIndex.Groups[1].Value, out var parsed)
                    && parsed == interfaceIndex;

            // LLDP local-port-number commonly is the physical ifIndex while CDP
            // reports the IF-MIB name (for example 25 and A1). Accept the numeric
            // alias only when it is compared with the ifIndex from the CDP row.
            return int.TryParse(text, out var numericPort)
                && numericPort == interfaceIndex;
        }

        static string Normalize(string value) => (value ?? "").Trim();
    }
}
