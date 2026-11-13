using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;

namespace ACLISessionManager.Wpf.Services
{
    internal static class AcliSocketPreflight
    {
        private static readonly object Sync = new object();
        private static bool completed;

        public static void EnsureAvailableMappings()
        {
            lock (Sync)
            {
                if (completed) return;
                completed = true;
                try
                {
                    var userAcli = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".acli");
                    var file = Path.Combine(userAcli, "acli.sockets");
                    if (!File.Exists(file)) return;
                    var lines = File.ReadAllLines(file);
                    var mappings = new List<(int Line, string Name, int Port)>();
                    for (var index = 0; index < lines.Length; index++)
                    {
                        var match = Regex.Match(lines[index], @"^\s*(\S+)\s+(\d+)\s*$");
                        if (match.Success && int.TryParse(match.Groups[2].Value, out var port) && port > 0 && port <= 65535)
                            mappings.Add((index, match.Groups[1].Value, port));
                    }
                    var reserved = new HashSet<int>(mappings.Select(item => item.Port));
                    var changes = new List<string>();
                    foreach (var mapping in mappings)
                    {
                        if (CanShareUdpPort(mapping.Port)) continue;
                        var replacement = FindAvailablePort(Math.Max(50000, reserved.Max() + 1), reserved);
                        if (replacement == 0) continue;
                        reserved.Add(replacement);
                        lines[mapping.Line] = mapping.Name.PadRight(10) + "\t" + replacement;
                        changes.Add(mapping.Name + ": " + mapping.Port + " -> " + replacement);
                    }
                    if (changes.Count == 0) return;
                    var backup = file + ".backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    File.Copy(file, backup, false);
                    File.WriteAllLines(file, lines);
                    AppendLog("ACLI socket port conflict resolved. " + string.Join(", ", changes) + ". Backup: " + backup);
                }
                catch (Exception ex) { AppendLog("ACLI socket precheck failed: " + ex.Message); }
            }
        }

        private static int FindAvailablePort(int start, ISet<int> reserved)
        {
            for (var port = Math.Max(1024, start); port <= 65535; port++)
                if (!reserved.Contains(port) && CanShareUdpPort(port)) return port;
            return 0;
        }

        private static bool CanShareUdpPort(int port)
        {
            try
            {
                // A test bind to IPAddress.Any causes Windows Defender Firewall to treat
                // the portable manager as a new listening application on every build.
                // Reading the UDP endpoint table detects normal conflicts without opening
                // a socket and therefore needs no firewall exception.
                return !IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(endpoint => endpoint.Port == port);
            }
            catch { return true; }
        }

        private static void AppendLog(string message)
        {
            try
            {
                var folder = NetOpsDataPath.Root; Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder, "log.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " - Info - " + message + Environment.NewLine);
            }
            catch { }
        }
    }
}
