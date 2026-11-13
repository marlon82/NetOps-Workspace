using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ACLISessionManager.Wpf.Services
{
    internal static class AcliSessionLogService
    {
        public static bool IsEnabled(out string logDirectory)
        {
            logDirectory = IntegratedTerminalService.AcliFolder;
            try
            {
                var file = AcliIniService.UserFilePath;
                if (!File.Exists(file)) file = Path.Combine(IntegratedTerminalService.AcliFolder, "acli.ini");
                if (!File.Exists(file)) return false;
                var enabled = false;
                foreach (var source in File.ReadLines(file))
                {
                    var line = source.Trim(); if (line.Length == 0 || line.StartsWith("#")) continue;
                    var split = line.Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries); if (split.Length < 2) continue;
                    if (split[0].Equals("auto_log_to_file_flg", StringComparison.OrdinalIgnoreCase)) enabled = split[1].Trim('\'', '"', ' ') == "1";
                    else if (split[0].Equals("log_path_str", StringComparison.OrdinalIgnoreCase))
                    {
                        var configured = Environment.ExpandEnvironmentVariables(split[1].Trim('\'', '"', ' '));
                        if (!string.IsNullOrWhiteSpace(configured)) logDirectory = Path.GetFullPath(Path.IsPathRooted(configured) ? configured : Path.Combine(IntegratedTerminalService.AcliFolder, configured));
                    }
                }
                return enabled;
            }
            catch { return false; }
        }

        public static string FindCurrent(string identity, DateTime started)
        {
            if (!IsEnabled(out var folder) || !Directory.Exists(folder)) return null;
            var files = Directory.EnumerateFiles(folder, "*.log", SearchOption.AllDirectories)
                .Select(path => new FileInfo(path)).Where(file => file.LastWriteTime >= started.AddSeconds(-5)).ToList();
            if (!string.IsNullOrWhiteSpace(identity))
            {
                var token = identity.Replace(':', '_').Replace('/', '-').Replace('\\', '-');
                var matching = files.Where(file => file.Name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0).OrderByDescending(file => file.LastWriteTime).FirstOrDefault();
                if (matching != null) return matching.FullName;
            }
            return files.OrderByDescending(file => file.LastWriteTime).FirstOrDefault()?.FullName;
        }

        public static void Open(string file) => Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
    }
}
