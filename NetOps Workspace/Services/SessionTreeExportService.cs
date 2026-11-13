using ACLISessionManager.Wpf.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ACLISessionManager.Wpf.Services
{
    public static class SessionTreeExportService
    {
        public sealed class ExportRow
        {
            public string ItemType { get; set; }
            public string Path { get; set; }
            public string Name { get; set; }
            public string Host { get; set; }
            public int? Port { get; set; }
            public int? HttpsPort { get; set; }
            public string WebProtocol { get; set; }
            public string Protocol { get; set; }
            public string DeviceType { get; set; }
            public string SoftwareVersion { get; set; }
            public string SystemUptime { get; set; }
            public string Location { get; set; }
            public string ContainingWindow { get; set; }
            public string DeviceIcon { get; set; }
            public int? SessionCount { get; set; }
            public int? SubfolderCount { get; set; }
            public string Synchronization { get; set; }
            public string SynchronizationServer { get; set; }
            public DateTime? LastSynchronization { get; set; }
        }

        public static List<ExportRow> Create(IEnumerable<SessionNode> nodes)
        {
            var rows = new List<ExportRow>();
            foreach (var node in nodes ?? Enumerable.Empty<SessionNode>()) Add(rows, node, string.Empty);
            return rows;
        }

        public static void WriteCsv(string fileName, IReadOnlyCollection<ExportRow> rows)
        {
            var separator = CultureInfo.CurrentCulture.TextInfo.ListSeparator;
            var columns = new[] { "Item type", "Path", "Name", "Host", "Port", "Web port", "Web protocol", "Protocol", "Device type", "Software version", "System uptime", "Location", "Containing window", "Device icon", "Sessions", "Subfolders", "Synchronization", "Synchronization server", "Last synchronization" };
            var text = new StringBuilder().AppendLine(string.Join(separator, columns.Select(Csv)));
            foreach (var row in rows)
            {
                var values = new object[] { row.ItemType, row.Path, row.Name, row.Host, row.Port, row.HttpsPort, row.WebProtocol, row.Protocol, row.DeviceType, row.SoftwareVersion, row.SystemUptime, row.Location, row.ContainingWindow, row.DeviceIcon, row.SessionCount, row.SubfolderCount, row.Synchronization, row.SynchronizationServer, row.LastSynchronization?.ToString("o", CultureInfo.InvariantCulture) };
                text.AppendLine(string.Join(separator, values.Select(value => Csv(Convert.ToString(value, CultureInfo.CurrentCulture)))));
            }
            File.WriteAllText(fileName, text.ToString(), new UTF8Encoding(true));
        }

        public static void WriteJson(string fileName, IReadOnlyCollection<ExportRow> rows) => File.WriteAllText(fileName, JsonConvert.SerializeObject(rows, Formatting.Indented), new UTF8Encoding(false));

        private static void Add(ICollection<ExportRow> rows, SessionNode node, string parentPath)
        {
            var path = string.IsNullOrEmpty(parentPath) ? node.Name : parentPath + "/" + node.Name;
            rows.Add(new ExportRow
            {
                ItemType = node.IsFolder ? "Folder" : "Session", Path = path, Name = node.Name,
                Host = node.IsFolder ? null : node.Host, Port = node.IsFolder ? null : node.Port, HttpsPort = node.IsFolder ? null : node.HttpsPort,
                WebProtocol = node.IsFolder ? null : (string.Equals(node.WebProtocol, "http", StringComparison.OrdinalIgnoreCase) ? "http" : "https"),
                Protocol = node.IsFolder ? null : node.ProtocolName, DeviceType = node.IsFolder ? null : node.SwitchType,
                SoftwareVersion = node.IsFolder ? null : node.SoftwareVersion, SystemUptime = node.IsFolder ? null : UptimeFormatter.Format(node.SysUptime),
                Location = node.IsFolder ? null : node.SysLocation, ContainingWindow = node.IsFolder ? null : node.ContainingWindow,
                DeviceIcon = node.IsFolder ? node.FolderIconKind : node.DeviceIconKind,
                SessionCount = node.IsFolder ? node.FolderSessionCount : null, SubfolderCount = node.IsFolder ? node.FolderCount : null,
                Synchronization = node.IsXiqSyncRoot ? "XIQ-SE" : node.IsFabricNavigatorSyncRoot ? "FabricNavigator" : null,
                SynchronizationServer = node.IsXiqSyncRoot ? node.XiqSyncServer : node.IsFabricNavigatorSyncRoot ? node.FabricNavigatorSyncServer : null,
                LastSynchronization = node.IsXiqSyncRoot ? node.XiqLastSyncUtc?.ToLocalTime() : node.IsFabricNavigatorSyncRoot ? node.FabricNavigatorLastSyncUtc?.ToLocalTime() : null
            });
            foreach (var child in node.Children) Add(rows, child, path);
        }

        private static string Csv(string value) => "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";
    }
}
