using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace ACLISessionManager.Wpf.Services
{
    internal static class SnmpTargetParser
    {
        public const int MaximumTargets = 65536;

        public static IReadOnlyList<string> Parse(string input, int maximumTargets = MaximumTargets)
        {
            if (maximumTargets < 1) throw new ArgumentOutOfRangeException(nameof(maximumTargets));
            var targets = new List<string>();
            var seen = new HashSet<uint>();
            var lines = (input ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
            {
                var expression = lines[lineIndex].Trim();
                if (expression.Length == 0) continue;
                try { ParseExpression(expression, targets, seen, maximumTargets); }
                catch (FormatException ex) { throw new FormatException($"Line {lineIndex + 1}: {ex.Message}", ex); }
            }
            return targets;
        }

        static void ParseExpression(string expression, List<string> targets, HashSet<uint> seen, int maximumTargets)
        {
            if (expression.Contains('/'))
            {
                ParseCidr(expression, targets, seen, maximumTargets);
                return;
            }

            var compact = Regex.Match(expression,
                @"^(?<prefix>\d{1,3}\.\d{1,3}\.\d{1,3}\.)" +
                @"(?<hosts>\d{1,3}(?:\s*-\s*\d{1,3})?(?:\s*,\s*\d{1,3}(?:\s*-\s*\d{1,3})?)*)$");
            if (compact.Success && compact.Groups["hosts"].Value.Contains(','))
            {
                ParseCompact(compact.Groups["prefix"].Value, compact.Groups["hosts"].Value, targets, seen, maximumTargets);
                return;
            }

            var fullRange = Regex.Match(expression,
                @"^(?<first>\d{1,3}(?:\.\d{1,3}){3})\s*-\s*(?<last>\d{1,3}(?:\.\d{1,3}){3})$");
            if (fullRange.Success)
            {
                var first = ParseIpv4(fullRange.Groups["first"].Value);
                var last = ParseIpv4(fullRange.Groups["last"].Value);
                if (last < first) throw new FormatException("The end of the IP range is smaller than its start.");
                AddRange(first, last, targets, seen, maximumTargets);
                return;
            }

            if (compact.Success && compact.Groups["hosts"].Value.Contains('-'))
            {
                ParseCompact(compact.Groups["prefix"].Value, compact.Groups["hosts"].Value, targets, seen, maximumTargets);
                return;
            }

            Add(ParseIpv4(expression), targets, seen, maximumTargets);
        }

        static void ParseCompact(string prefix, string hostExpression, List<string> targets, HashSet<uint> seen, int maximumTargets)
        {
            var prefixParts = prefix.TrimEnd('.').Split('.').Select(ParseOctet).ToArray();
            if (prefixParts.Length != 3) throw new FormatException("Compact ranges require three IPv4 prefix octets.");
            var prefixValue = ((uint)prefixParts[0] << 24) | ((uint)prefixParts[1] << 16) | ((uint)prefixParts[2] << 8);
            foreach (var item in hostExpression.Split(','))
            {
                var limits = item.Split('-', StringSplitOptions.TrimEntries);
                if (limits.Length is < 1 or > 2) throw new FormatException($"Invalid compact host range '{item.Trim()}'.");
                var first = ParseOctet(limits[0]);
                var last = limits.Length == 2 ? ParseOctet(limits[1]) : first;
                if (last < first) throw new FormatException($"Compact host range '{item.Trim()}' is reversed.");
                for (var host = first; host <= last; host++) Add(prefixValue | (uint)host, targets, seen, maximumTargets);
            }
        }

        static void ParseCidr(string expression, List<string> targets, HashSet<uint> seen, int maximumTargets)
        {
            var parts = expression.Split('/', StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || !int.TryParse(parts[1], out var prefixLength) || prefixLength is < 0 or > 32)
                throw new FormatException("Enter a valid IPv4 CIDR prefix, for example 192.168.1.0/24.");
            var address = ParseIpv4(parts[0]);
            var count = 1UL << (32 - prefixLength);
            if (count > (ulong)maximumTargets || (ulong)targets.Count + count > (ulong)maximumTargets)
                throw new FormatException($"The CIDR range exceeds the limit of {maximumTargets:N0} targets.");
            var mask = prefixLength == 0 ? 0U : uint.MaxValue << (32 - prefixLength);
            var first = address & mask;
            AddRange(first, first + (uint)count - 1, targets, seen, maximumTargets);
        }

        static void AddRange(uint first, uint last, List<string> targets, HashSet<uint> seen, int maximumTargets)
        {
            var count = (ulong)last - first + 1;
            if (count > (ulong)maximumTargets || (ulong)targets.Count + count > (ulong)maximumTargets)
                throw new FormatException($"The range exceeds the limit of {maximumTargets:N0} targets.");
            for (var value = first; ; value++)
            {
                Add(value, targets, seen, maximumTargets);
                if (value == last) break;
            }
        }

        static void Add(uint value, List<string> targets, HashSet<uint> seen, int maximumTargets)
        {
            if (!seen.Add(value)) return;
            if (targets.Count >= maximumTargets) throw new FormatException($"The target limit of {maximumTargets:N0} was reached.");
            targets.Add(ToIpv4(value));
        }

        static int ParseOctet(string value)
        {
            if (!int.TryParse(value.Trim(), out var octet) || octet is < 0 or > 255)
                throw new FormatException($"'{value.Trim()}' is not a valid IPv4 octet.");
            return octet;
        }

        static uint ParseIpv4(string value)
        {
            if (!IPAddress.TryParse(value.Trim(), out var address) || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                throw new FormatException($"'{value.Trim()}' is not a valid IPv4 address.");
            var bytes = address.GetAddressBytes();
            return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
        }

        static string ToIpv4(uint value) =>
            $"{(value >> 24) & 255}.{(value >> 16) & 255}.{(value >> 8) & 255}.{value & 255}";
    }
}
