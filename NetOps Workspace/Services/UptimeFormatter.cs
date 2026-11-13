using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace ACLISessionManager.Wpf.Services
{
    public static class UptimeFormatter
    {
        private const decimal UnknownSortValue = -1m;

        public static string Format(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "—";
            var text = value.Trim();
            var named = Regex.Match(text, @"(?:(?<d>\d+)\s*(?:d|day|days|tag|tage|jour|jours|día|días))?\s*(?:(?<h>\d+)\s*(?:h|hour|hours|stunde|stunden|heure|heures|hora|horas))?\s*(?:(?<m>\d+)\s*(?:m|min|minute|minutes|minuto|minutos))?", RegexOptions.IgnoreCase);
            if (named.Success && named.Groups.Cast<Group>().Skip(1).Any(group => group.Success)) return Parts(Number(named, "d"), Number(named, "h"), Number(named, "m"));
            if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var timeTicks))
            {
                // XIQ-SE exposes SNMP sysUpTime (TimeTicks): one unit is 1/100 second.
                var maximum = (decimal)TimeSpan.MaxValue.Ticks / (TimeSpan.TicksPerMillisecond * 10);
                if (timeTicks < 0 || timeTicks > maximum) return text;
                var ticks = decimal.ToInt64(decimal.Truncate(timeTicks));
                var span = TimeSpan.FromTicks(ticks * TimeSpan.TicksPerMillisecond * 10);
                return Parts((long)span.TotalDays, span.Hours, span.Minutes);
            }
            if (TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out var parsed)) return Parts((long)parsed.TotalDays, parsed.Hours, parsed.Minutes);
            return text;
        }

        public static decimal SortValue(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return UnknownSortValue;
            var text = value.Trim();
            var named = Regex.Match(text, @"(?:(?<d>\d+)\s*(?:d|day|days|tag|tage|jour|jours|día|días))?\s*(?:(?<h>\d+)\s*(?:h|hour|hours|stunde|stunden|heure|heures|hora|horas))?\s*(?:(?<m>\d+)\s*(?:m|min|minute|minutes|minuto|minutos))?", RegexOptions.IgnoreCase);
            if (named.Success && named.Groups.Cast<Group>().Skip(1).Any(group => group.Success))
            {
                return Number(named, "d") * 24m * 60m * 60m * 100m
                    + Number(named, "h") * 60m * 60m * 100m
                    + Number(named, "m") * 60m * 100m;
            }

            if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var timeTicks))
            {
                var maximum = (decimal)TimeSpan.MaxValue.Ticks / (TimeSpan.TicksPerMillisecond * 10);
                return timeTicks >= 0 && timeTicks <= maximum ? timeTicks : UnknownSortValue;
            }

            if (TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out var parsed) && parsed >= TimeSpan.Zero)
                return (decimal)parsed.Ticks / (TimeSpan.TicksPerMillisecond * 10);

            return UnknownSortValue;
        }

        private static long Number(Match match, string group) => match.Groups[group].Success ? long.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture) : 0;
        private static string Parts(long days, long hours, long minutes) => LocalizationService.Format("Uptime", days, hours, minutes);
    }
}
