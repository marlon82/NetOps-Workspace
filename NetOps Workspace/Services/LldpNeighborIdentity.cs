using System;
using System.Globalization;
using System.Linq;

namespace ACLISessionManager.Wpf.Services
{
    public static class LldpNeighborIdentity
    {
        public static string NormalizeChassisId(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var compact = new string(value.Where(Uri.IsHexDigit).ToArray());
            if (compact.Length == 12)
                return string.Join(":", Enumerable.Range(0, 6)
                    .Select(index => compact.Substring(index * 2, 2).ToUpperInvariant()));
            return value.Trim().TrimEnd('.').ToUpperInvariant();
        }

        public static bool ChassisIdsCompatible(
            string first,
            string second,
            string firstIdentityHint = null,
            string secondIdentityHint = null)
        {
            if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second)) return true;
            var normalizedFirst = NormalizeChassisId(first);
            var normalizedSecond = NormalizeChassisId(second);
            if (string.Equals(normalizedFirst, normalizedSecond, StringComparison.OrdinalIgnoreCase))
                return true;
            var identityHint = (firstIdentityHint ?? "") + " " + (secondIdentityHint ?? "");
            if (identityHint.IndexOf("Broadcom", StringComparison.OrdinalIgnoreCase) < 0
                || identityHint.IndexOf("Quad", StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            return string.Equals(
                QuadPortBlock(normalizedFirst),
                QuadPortBlock(normalizedSecond),
                StringComparison.OrdinalIgnoreCase);
        }

        private static string QuadPortBlock(string value)
        {
            var parts = value?.Split(':');
            if (parts?.Length != 6
                || !byte.TryParse(parts[5], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var last))
                return value;
            parts[5] = ((byte)(last & 0xFC)).ToString("X2", CultureInfo.InvariantCulture);
            return string.Join(":", parts);
        }
    }
}
