using System;
using System.Text.RegularExpressions;

namespace ACLISessionManager.Wpf.Services
{
    internal static class TerminalDeviceBehavior
    {
        private static readonly Regex VossPromptPattern = new Regex(
            @"(?:^|[\r\n])[^\r\n\s]+:\d+(?:\([^\r\n)]*\))?#%",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        internal static bool UsesVossCommandRedrawCompaction(string deviceDescription)
        {
            var value = (deviceDescription ?? string.Empty).Trim();
            return value.IndexOf("FabricEngine", StringComparison.OrdinalIgnoreCase) >= 0
                || value.IndexOf("Fabric Engine", StringComparison.OrdinalIgnoreCase) >= 0
                || value.IndexOf("VOSS", StringComparison.OrdinalIgnoreCase) >= 0
                || Regex.IsMatch(value, @"(^|[^A-Z0-9])VSP[- ]?\d", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                // Older/imported sessions can contain only the universal hardware
                // model plus the VOSS release. SwitchEngine releases use a different
                // major-version range, so keep this fallback deliberately narrow.
                || (Regex.IsMatch(value, @"(^|[^0-9])(4220|5320|5420|5520|5720|7520|7720)([^0-9]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                    && Regex.IsMatch(value, @"(^|[^0-9])(?:8|9)\.\d+(?:\.\d+){1,2}([^0-9]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        }

        internal static bool UsesHpArubaPagerCompatibility(string deviceDescription)
        {
            var value = (deviceDescription ?? string.Empty).Trim();
            if (value.Length == 0) return false;

            if (value.IndexOf("Aruba", StringComparison.OrdinalIgnoreCase) >= 0
                || value.IndexOf("Hewlett Packard", StringComparison.OrdinalIgnoreCase) >= 0
                || value.IndexOf("HPE", StringComparison.OrdinalIgnoreCase) >= 0
                || value.IndexOf("ProCurve", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

            // Common ArubaOS-Switch / ProVision families. Keep this deliberately
            // narrow so similarly numbered Fabric Engine and Cisco models retain
            // the standard terminal behaviour.
            return Regex.IsMatch(value, @"(^|[^0-9])(2510|2520|2530|2540|2610|2620|2810|2910|2920|2930|3810|5400R)([^0-9]|$)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                || Regex.IsMatch(value, @"(^|[^A-Z0-9])J\d{4}[A-Z]?([^A-Z0-9]|$)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        /// <summary>
        /// Detects VOSS/Fabric Engine from the actual terminal stream. Imported
        /// sessions sometimes contain only a generic model name, while ACLI can
        /// identify the platform reliably after login. Runtime detection keeps the
        /// VOSS cursor/redraw handling independent from stale session metadata.
        /// </summary>
        internal static bool IsVossRuntimeOutput(string terminalOutput)
        {
            var value = terminalOutput ?? string.Empty;
            if (value.Length == 0) return false;

            return value.IndexOf("--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--", StringComparison.Ordinal) >= 0
                || Regex.IsMatch(value, @"acli\.pl:\s*Detected\s+VSP[- ]?\d", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                || VossPromptPattern.IsMatch(value);
        }
    }
}
