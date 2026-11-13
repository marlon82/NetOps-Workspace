using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ACLISessionManager.Wpf.Services
{
    public sealed class TerminalServerEntry
    {
        public string Server { get; set; }
        public string Protocol { get; set; }
        public int Port { get; set; }
        public string Name { get; set; }
        public string Details { get; set; }
        public string Comments { get; set; }
    }

    internal static class TerminalServerRepository
    {
        private static readonly Regex EntryPattern = new Regex(@"^\s*(\S+)(?:\s+([sStT]))?\s+(\d+)\s+(\S+)(?:\s+(\(.+?\)))?(?:\s+(.+?))?\s*$", RegexOptions.Compiled);
        public static (string File, List<TerminalServerEntry> Entries) Load()
        {
            var candidates = new List<string>();
            var personal = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".acli", "acli.trmsrv");
            if (File.Exists(personal)) candidates.Add(personal);
            var master = ReadMasterPath(); if (!string.IsNullOrWhiteSpace(master) && File.Exists(master)) candidates.Add(master);
            var installed = Path.Combine(IntegratedTerminalService.AcliFolder, "acli.trmsrv"); if (File.Exists(installed)) candidates.Add(installed);
            var file = candidates.OrderByDescending(path => File.GetLastWriteTime(path)).FirstOrDefault();
            var entries = new List<TerminalServerEntry>();
            if (file == null) return (null, entries);
            foreach (var line in File.ReadLines(file))
            {
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("#") || line.TrimStart().StartsWith(":")) continue;
                var match = EntryPattern.Match(line); if (!match.Success || !int.TryParse(match.Groups[3].Value, out var port)) continue;
                entries.Add(new TerminalServerEntry { Server = match.Groups[1].Value, Protocol = match.Groups[2].Value.Equals("s", StringComparison.OrdinalIgnoreCase) ? "SSH" : "TELNET", Port = port, Name = match.Groups[4].Value, Details = match.Groups[5].Value.Trim('(', ')'), Comments = match.Groups[6].Value });
            }
            return (file, entries.OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
        }
        private static string ReadMasterPath()
        {
            try
            {
                var file = File.Exists(AcliIniService.UserFilePath) ? AcliIniService.UserFilePath : Path.Combine(IntegratedTerminalService.AcliFolder, "acli.ini");
                foreach (var source in File.ReadLines(file))
                {
                    var line = source.Trim(); if (line.StartsWith("#") || !line.StartsWith("master_trmsrv_file_str", StringComparison.OrdinalIgnoreCase)) continue;
                    var value = line.Substring("master_trmsrv_file_str".Length).Trim().Trim('\'', '"');
                    if (string.IsNullOrWhiteSpace(value)) return null;
                    value = Environment.ExpandEnvironmentVariables(value); return Path.GetFullPath(Path.IsPathRooted(value) ? value : Path.Combine(IntegratedTerminalService.AcliFolder, value));
                }
            }
            catch { }
            return null;
        }
    }
}
