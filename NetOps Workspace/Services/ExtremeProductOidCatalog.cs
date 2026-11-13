using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ACLISessionManager.Wpf.Services
{
    internal static partial class ExtremeProductOidCatalog
    {
        private static readonly Regex CompactHardwareModel = new(
            @"^(?<series>\d{4}[A-Z]?)(?<ports>(?:\d+[A-Z]+)+)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex PortGroup = new(
            @"\d+[A-Z]+",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static bool TryGetModel(string sysObjectId, out string model)
        {
            model = null;
            var oid = (sysObjectId ?? string.Empty).Trim().TrimStart('.');
            if (!RawProducts.TryGetValue(oid, out var symbol) || IsCategory(symbol))
                return false;

            model = ToDisplayName(symbol);
            return !string.IsNullOrWhiteSpace(model);
        }

        internal static string ToDisplayName(string symbol)
        {
            var value = (symbol ?? string.Empty).Trim();
            if (value.Length == 0) return string.Empty;

            var engine = string.Empty;
            foreach (var suffix in new[] { "SwitchEngine", "FabricEngine", "SLXOS", "EXOS", "VOSS" })
            {
                if (!value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                value = value.Substring(0, value.Length - suffix.Length);
                engine = suffix switch
                {
                    "EXOS" => "SwitchEngine",
                    "VOSS" => "FabricEngine",
                    "SLXOS" => "SLX-OS",
                    _ => suffix
                };
                break;
            }

            if (value.StartsWith("extreme", StringComparison.OrdinalIgnoreCase))
                value = value.Substring("extreme".Length);

            string product;
            var compact = CompactHardwareModel.Match(value);
            if (compact.Success)
            {
                var groups = PortGroup.Matches(compact.Groups["ports"].Value)
                    .Select(match => match.Value)
                    .ToArray();
                product = compact.Groups["series"].Value + "-" + string.Join("-", groups);
            }
            else if (value.StartsWith("summit", StringComparison.OrdinalIgnoreCase))
            {
                product = "Summit " + value.Substring("summit".Length);
            }
            else if (value.StartsWith("blackDiamond", StringComparison.OrdinalIgnoreCase))
            {
                product = "BlackDiamond " + value.Substring("blackDiamond".Length);
            }
            else if (Regex.IsMatch(value, @"^bd\d", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                product = "BlackDiamond " + value.Substring(2);
            }
            else if (value.StartsWith("vsp", StringComparison.OrdinalIgnoreCase))
            {
                product = "VSP " + value.Substring(3);
            }
            else if (Regex.IsMatch(value, @"^x\d", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                product = "X" + value.Substring(1);
            }
            else
            {
                product = Regex.Replace(value, @"(?<=[a-z0-9])(?=[A-Z])", " ").Trim();
            }

            return string.IsNullOrWhiteSpace(engine) ? product : product + "-" + engine;
        }

        private static bool IsCategory(string symbol) =>
            string.IsNullOrWhiteSpace(symbol)
            || symbol.EndsWith("Products", StringComparison.OrdinalIgnoreCase)
            || symbol.Equals("wirelessProducts", StringComparison.OrdinalIgnoreCase)
            || symbol.Equals("extreme8series", StringComparison.OrdinalIgnoreCase)
            || symbol.Equals("extreme9series", StringComparison.OrdinalIgnoreCase);
    }
}
