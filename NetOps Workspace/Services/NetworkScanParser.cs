using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace ACLISessionManager.Wpf.Services
{
    internal static class NetworkScanParser
    {
        public static List<string> ParseHosts(string value, int maximum = 4096)
        {
            var result = new List<string>();
            foreach (var raw in (value ?? "").Split(new[] { ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var part = raw.Trim(); if (part.Length == 0) continue;
                if (part.Contains('/') && TryExpandCidr(part, result, maximum)) continue;
                if (TryExpandRange(part, result, maximum)) continue;
                result.Add(part.Trim('[', ']'));
                if (result.Count > maximum) throw new InvalidOperationException("The scan contains more than " + maximum + " targets.");
            }
            return result.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static List<int> ParsePorts(string value, int maximum = 4096)
        {
            var result = new SortedSet<int>();
            foreach (var raw in (value ?? "").Split(new[] { ',', ';', ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var part = raw.Trim(); var dash = part.IndexOf('-');
                if (dash > 0 && int.TryParse(part[..dash], out var first) && int.TryParse(part[(dash + 1)..], out var last))
                {
                    if (first > last) (first, last) = (last, first);
                    if (first < 1 || last > 65535) throw new InvalidOperationException("Ports must be between 1 and 65535.");
                    for (var port = first; port <= last; port++) { result.Add(port); if (result.Count > maximum) throw new InvalidOperationException("The scan contains more than " + maximum + " ports."); }
                }
                else if (int.TryParse(part, out var port) && port >= 1 && port <= 65535) result.Add(port);
                else throw new InvalidOperationException("Invalid port value: " + part);
            }
            return result.ToList();
        }

        private static bool TryExpandCidr(string value, List<string> output, int maximum)
        {
            var parts = value.Split('/');
            if (parts.Length != 2 || !IPAddress.TryParse(parts[0].Trim(), out var address) || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || !int.TryParse(parts[1], out var prefix) || prefix < 0 || prefix > 32) return false;
            var number = ToUInt(address); var mask = prefix == 0 ? 0u : uint.MaxValue << (32 - prefix); var network = number & mask; var count = 1UL << (32 - prefix);
            if (count > (ulong)maximum || output.Count + (long)count > maximum) throw new InvalidOperationException("The subnet contains more than " + maximum + " addresses. Use a smaller subnet or range.");
            var start = count > 2 ? 1UL : 0UL; var end = count > 2 ? count - 1 : count;
            for (var offset = start; offset < end; offset++) output.Add(ToIpv4(network + (uint)offset));
            return true;
        }

        private static bool TryExpandRange(string value, List<string> output, int maximum)
        {
            var dash = value.LastIndexOf('-'); if (dash <= 0) return false;
            var left = value[..dash].Trim(); var right = value[(dash + 1)..].Trim();
            if (!IPAddress.TryParse(left, out var first) || first.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
            var b = first.GetAddressBytes();
            if (byte.TryParse(right, out var lastOctet))
            {
                var start = b[3]; if (lastOctet < start) (start, lastOctet) = (lastOctet, start);
                for (var current = (int)start; current <= lastOctet; current++) { output.Add($"{b[0]}.{b[1]}.{b[2]}.{current}"); if (output.Count > maximum) throw new InvalidOperationException("The scan contains more than " + maximum + " targets."); }
                return true;
            }
            if (!IPAddress.TryParse(right, out var last) || last.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
            var from = ToUInt(first); var to = ToUInt(last); if (to < from) (from, to) = (to, from);
            if ((ulong)to - from + 1 > (ulong)maximum) throw new InvalidOperationException("The range contains more than " + maximum + " addresses.");
            for (var current = from; current <= to; current++) { output.Add(ToIpv4(current)); if (current == uint.MaxValue) break; }
            return true;
        }
        private static uint ToUInt(IPAddress address) { var b = address.GetAddressBytes(); return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3]; }
        private static string ToIpv4(uint value) => $"{value >> 24}.{(value >> 16) & 255}.{(value >> 8) & 255}.{value & 255}";
    }
}
