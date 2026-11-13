using System;
using System.Collections.Generic;

namespace ACLISessionManager.Wpf.Services
{
    internal static class DeviceModelNormalizer
    {
        public static string FromSnmp(string description, string sysObjectId)
        {
            if (ExtremeProductOidCatalog.TryGetModel(sysObjectId, out var model))
                return Canonicalize(model);
            if (RapidCityProductOidCatalog.TryGetModel(sysObjectId, out model))
                return Canonicalize(model);
            return Canonicalize(DescriptionModel(description));
        }

        public static string Canonicalize(string model)
        {
            var value = (model ?? string.Empty).Trim();
            if (value.Equals("5320-48P-FabricEngine", StringComparison.OrdinalIgnoreCase)) return "5320-48P";
            if (value.Equals("5420M-16MW-32P-4YE-FabricEngine", StringComparison.OrdinalIgnoreCase)) return "5420M-16MW-32P";
            return value;
        }

        public static string PreferSpecific(string current, string incoming)
        {
            var existing = (current ?? string.Empty).Trim();
            var candidate = (incoming ?? string.Empty).Trim();
            if (!IsUseful(candidate)) return current;
            if (!IsUseful(existing)) return candidate;
            if (IsGeneric(candidate) && !IsGeneric(existing)) return existing;
            // Inventory systems often retain the operating-system family while a
            // shorter SNMP display name contains only the hardware model. Never
            // replace that more useful distinction during a metadata refresh.
            if (IsEngineQualifiedVariant(existing, candidate)) return existing;
            if (HasEngineQualifier(existing) && !HasEngineQualifier(candidate)) return existing;
            return candidate;
        }

        private static bool HasEngineQualifier(string value) =>
            value.Contains("FabricEngine", StringComparison.OrdinalIgnoreCase)
            || value.Contains("Fabric Engine", StringComparison.OrdinalIgnoreCase)
            || value.Contains("SwitchEngine", StringComparison.OrdinalIgnoreCase)
            || value.Contains("Switch Engine", StringComparison.OrdinalIgnoreCase)
            || value.Contains("VOSS", StringComparison.OrdinalIgnoreCase)
            || value.Contains("EXOS", StringComparison.OrdinalIgnoreCase);

        private static bool IsEngineQualifiedVariant(string qualified, string baseModel)
        {
            foreach (var suffix in new[] { "-FabricEngine", "-SwitchEngine", "-VOSS", "-EXOS" })
            {
                if (!qualified.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                return qualified.Substring(0, qualified.Length - suffix.Length)
                    .Equals(baseModel, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        static bool IsUseful(string value) =>
            !string.IsNullOrWhiteSpace(value)
            && !value.Equals("Unknown device", StringComparison.OrdinalIgnoreCase)
            && !value.Equals("Unknown", StringComparison.OrdinalIgnoreCase)
            && !value.Equals("Not specified", StringComparison.OrdinalIgnoreCase)
            && !value.Equals("Not available", StringComparison.OrdinalIgnoreCase)
            && !value.Equals("N/A", StringComparison.OrdinalIgnoreCase)
            && value != "-"
            && value != "—";

        static bool IsGeneric(string value) =>
            value.Equals("Switch", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Router", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Firewall", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Network device", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Endpoint", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Server", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Access Point", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Wireless Access Point", StringComparison.OrdinalIgnoreCase);

        private static string DescriptionModel(string description)
        {
            if (string.IsNullOrWhiteSpace(description)) return "Unknown device";
            var normalized = description.Replace('\r', ' ').Replace('\n', ' ').Trim();
            var lower = normalized.ToLowerInvariant();
            if (lower.Contains("linux mint") || lower.Contains("ubuntu") || lower.Contains("debian")
                || lower.Contains("microsoft windows") || lower.Contains("windows 10") || lower.Contains("windows 11"))
                return "Endpoint";
            if (lower.Contains("cisco ios") || lower.Contains("c1000") || lower.Contains("catalyst")
                || lower.Contains("hirschmann") || lower.Contains("hios") || lower.Contains("rspe")
                || lower.Contains("bobcat") || lower.Contains("octopus"))
                return "Switch";
            var separators = new[] { ",", ";", " Software", " Version", " (" };
            var end = normalized.Length > 70 ? 70 : normalized.Length;
            foreach (var separator in separators)
            {
                var index = normalized.IndexOf(separator, StringComparison.OrdinalIgnoreCase);
                if (index > 3 && index < end) end = index;
            }
            return normalized.Substring(0, end).Trim();
        }
    }
}
