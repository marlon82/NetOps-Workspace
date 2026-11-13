using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ACLISessionManager.Wpf.Services
{
    internal sealed class FolderSettings
    {
        public int? TopologyPollingIntervalMinutes { get; set; }
        public string ConnectionRoute { get; set; } = "Default";
    }

    internal static class FolderSettingsRepository
    {
        private const string FileName = "__FolderData__.ini";
        private const string PollingKey = "topologypollingintervalminutes";

        public static FolderSettings Load(string folderPath)
        {
            var settings = new FolderSettings();
            if (string.IsNullOrWhiteSpace(folderPath)) return settings;
            var path = Path.Combine(folderPath, FileName);
            if (!File.Exists(path)) return settings;

            try
            {
                foreach (var line in File.ReadLines(path, Encoding.Default))
                {
                    var separator = line.IndexOf('=');
                    if (separator < 1) continue;
                    var key = line.Substring(0, separator).Trim();
                    var value = line.Substring(separator + 1).Trim();
                    if (key.Equals("connectionroute", StringComparison.OrdinalIgnoreCase)) settings.ConnectionRoute = value;
                    if (key.Equals(PollingKey, StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(value, out var minutes) && minutes > 0)
                        settings.TopologyPollingIntervalMinutes = minutes;
                }
            }
            catch { }
            return settings;
        }

        public static void Save(string folderPath, FolderSettings settings)
        {
            if (string.IsNullOrWhiteSpace(folderPath)) return;
            Directory.CreateDirectory(folderPath);
            var path = Path.Combine(folderPath, FileName);
            var lines = File.Exists(path)
                ? File.ReadAllLines(path, Encoding.Default).ToList()
                : new List<string>();

            lines.RemoveAll(line =>
            {
                var separator = line.IndexOf('=');
                return separator > 0 && (line.Substring(0, separator).Trim().Equals(PollingKey, StringComparison.OrdinalIgnoreCase) || line.Substring(0, separator).Trim().Equals("connectionroute", StringComparison.OrdinalIgnoreCase));
            });

            if (settings?.TopologyPollingIntervalMinutes is int minutes && minutes > 0)
                lines.Add(PollingKey + "=" + minutes);

            if (!string.IsNullOrEmpty(settings?.ConnectionRoute) && !settings.ConnectionRoute.Equals("Default", StringComparison.OrdinalIgnoreCase)) lines.Add("connectionroute=" + settings.ConnectionRoute);
            if (lines.Count == 0)
            {
                if (File.Exists(path)) File.Delete(path);
                return;
            }
            File.WriteAllLines(path, lines, Encoding.Default);
        }
    }
}
