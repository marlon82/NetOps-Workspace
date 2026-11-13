using System;
using System.IO;
using System.Linq;
using System.Text;

namespace ACLISessionManager.Wpf.Services
{
    internal static class SessionSnmpAssignment
    {
        public static bool RememberIfUnassigned(string file, string profileId)
        {
            if (string.IsNullOrWhiteSpace(profileId) || !File.Exists(file)) return false;
            var lines = File.ReadAllLines(file, Encoding.Default).ToList();
            bool IsAssignment(string line) => line.IndexOf('=') is var separator && separator > 0 && line.Substring(0, separator).Trim().Equals("snmpprofileid", StringComparison.OrdinalIgnoreCase);
            var current = lines.LastOrDefault(IsAssignment);
            if (current != null && !string.IsNullOrWhiteSpace(current.Substring(current.IndexOf('=') + 1))) return false;
            lines.RemoveAll(line => IsAssignment(line));
            lines.Add("snmpprofileid=" + profileId);
            var temporary = file + ".snmpprofile.new";
            File.WriteAllLines(temporary, lines, Encoding.Default); File.Move(temporary, file, true);
            return true;
        }
    }
}
