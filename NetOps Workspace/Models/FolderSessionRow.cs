namespace ACLISessionManager.Wpf.Models
{
    public sealed class FolderSessionRow
    {
        public string Name { get; set; }
        public string IP { get; set; }
        public int Port { get; set; }
        public string DeviceType { get; set; }
        public string Version { get; set; }
        public string Uptime { get; set; }
        public decimal UptimeSortValue { get; set; }
        public string Location { get; set; }
        public SessionNode Node { get; set; }
    }
}
