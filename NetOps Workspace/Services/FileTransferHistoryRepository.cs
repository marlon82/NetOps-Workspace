using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;

namespace ACLISessionManager.Wpf.Services
{
    internal sealed class FileTransferHistoryEntry
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public DateTime CompletedUtc { get; set; } = DateTime.UtcNow;
        public string Device { get; set; } = "";
        public string Host { get; set; } = "";
        public string Direction { get; set; } = "";
        public string FileName { get; set; } = "";
        public string LocalPath { get; set; } = "";
        public string RemotePath { get; set; } = "";
        public long TotalBytes { get; set; }
        public ulong TransferredBytes { get; set; }
        public string Status { get; set; } = "";
        public string Error { get; set; } = "";

        [JsonIgnore] public string CompletedText => CompletedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        [JsonIgnore] public string TargetText => string.IsNullOrWhiteSpace(Host) ? Device : Device + "  ·  " + Host;
        [JsonIgnore] public string SizeText => ScpWorkspace.FormatSize(TotalBytes > 0 ? TotalBytes : (long)Math.Min(TransferredBytes, (ulong)long.MaxValue));
        [JsonIgnore] public string StatusText => Status.Equals("Completed", StringComparison.OrdinalIgnoreCase) ? "Successful" : Status;
        [JsonIgnore] public Brush StatusBrush => Status.Equals("Completed", StringComparison.OrdinalIgnoreCase)
            ? new SolidColorBrush(Color.FromRgb(33, 217, 139))
            : Status.Equals("Canceled", StringComparison.OrdinalIgnoreCase)
                ? new SolidColorBrush(Color.FromRgb(242, 188, 59))
                : new SolidColorBrush(Color.FromRgb(229, 91, 101));
        [JsonIgnore] public string DetailsText => string.IsNullOrWhiteSpace(Error) ? "—" : Error;
    }

    internal static class FileTransferHistoryRepository
    {
        private static readonly object Sync = new();
        private static string FileName => Path.Combine(ApplicationDataPath.Root, "file-transfer-history.json");
        private const int MaximumEntries = 1000;

        public static List<FileTransferHistoryEntry> Load()
        {
            lock (Sync)
            {
                try
                {
                    if (!File.Exists(FileName)) return new();
                    return (JsonConvert.DeserializeObject<List<FileTransferHistoryEntry>>(File.ReadAllText(FileName)) ?? new())
                        .OrderByDescending(item => item.CompletedUtc).Take(MaximumEntries).ToList();
                }
                catch { return new(); }
            }
        }

        public static void Save(IEnumerable<FileTransferHistoryEntry> entries)
        {
            lock (Sync)
            {
                try
                {
                    Directory.CreateDirectory(ApplicationDataPath.Root);
                    var json = JsonConvert.SerializeObject(entries.OrderByDescending(item => item.CompletedUtc).Take(MaximumEntries), Formatting.Indented);
                    var temporary = FileName + ".tmp";
                    File.WriteAllText(temporary, json);
                    File.Move(temporary, FileName, true);
                }
                catch { }
            }
        }
    }
}
