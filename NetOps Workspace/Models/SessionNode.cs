using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Linq;
using System;
using System.Text.RegularExpressions;

namespace ACLISessionManager.Wpf.Models
{
    public sealed class SessionNode : INotifyPropertyChanged
    {
        public string Name { get; set; }
        public string FilePath { get; set; }
        public string ConnectionRoute { get; set; } = "Default";
        public string Host { get; set; }
        public int Port { get; set; } = 22;
        public int HttpsPort { get; set; } = 443;
        public string WebProtocol { get; set; } = "https";
        public int Protocol { get; set; } = 1;
        public int ProfileId { get; set; }
        public string SnmpProfileId { get; set; }
        public int? DiscoverySshProfileId { get; set; }
        internal Services.ResolvedSessionCredentials TransientCredentials { get; set; }
        public string SwitchType { get; set; }
        public string SoftwareVersion { get; set; }
        public string SysUptime { get; set; }
        public string SysLocation { get; set; }
        public string ContainingWindow { get; set; }
        public string DeviceIcon { get; set; }
        public bool TopologyPollingEnabled { get; set; } = true;
        public int? TopologyPollingIntervalMinutes { get; set; }
        public int? InheritedTopologyPollingIntervalMinutes { get; set; }
        public int? EffectiveTopologyPollingIntervalMinutes => TopologyPollingIntervalMinutes ?? InheritedTopologyPollingIntervalMinutes;
        public bool IsFolder { get; set; }
        public bool IsFavoriteFolder { get; set; }
        public bool IsFavoriteSubfolder { get; set; }
        public bool IsFavoriteLink { get; set; }
        public string FavoriteFolderId { get; set; }
        public string FavoriteParentFolderId { get; set; }
        public bool IsFavoriteContainer => IsFavoriteFolder || IsFavoriteSubfolder;
        public bool IsSearchMatch { get; set; }
        public bool IsExpanded { get; set; }
        public bool IsSelected { get; set; }
        public bool IsMultiSelected { get; set; }
        public bool IsXiqSyncRoot { get; set; }
        public string XiqSyncServer { get; set; }
        public System.DateTime? XiqLastSyncUtc { get; set; }
        public bool IsFabricNavigatorSyncRoot { get; set; }
        public string FabricNavigatorSyncServer { get; set; }
        public System.DateTime? FabricNavigatorLastSyncUtc { get; set; }
        public bool HasSyncRoot => IsXiqSyncRoot || IsFabricNavigatorSyncRoot;
        public string FolderIconKind => IsFavoriteContainer ? "FavoriteFolder" : IsFabricNavigatorSyncRoot ? "FabricFolder" : IsXiqSyncRoot ? "XiqFolder" : "Folder";
        public ObservableCollection<SessionNode> Children { get; } = new ObservableCollection<SessionNode>();
        private Services.RelayProfile assignedRelay;
        private bool assignedRelayResolved;
        private int? cachedFolderSessionCount;
        private int? cachedFolderCount;
        // Keep one icon source for the TreeView and its tooltip. The previous RDP
        // glyph (E895) is the synchronization symbol and was misleading.
        public string Glyph => IsFolder ? "\uE8B7" : Protocol == 3 ? "\uE7F4" : "\uE80F";
        public string DeviceIconKind
        {
            get
            {
                if (IsFolder) return "Folder";

                if (!string.IsNullOrWhiteSpace(DeviceIcon) &&
                    !DeviceIcon.Equals("Automatic", StringComparison.OrdinalIgnoreCase))
                    return DeviceIcon;

                var device = string.Join(" ", SwitchType ?? string.Empty, SoftwareVersion ?? string.Empty).Trim().ToLowerInvariant();
                if (device.Length == 0) return "Laptop";

                if (ContainsAny(device, "station only", "generic endpoint")
                    || Regex.IsMatch(device, @"(^|\s)endpoint(\s|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    return "Endpoint";

                if (ContainsAny(device, "site engine", "siteengine", "xiq-se", "xiq se", "extreme management center",
                    "netsight", "analytics", "extreme control", "network access control", "access control engine",
                    "virtual access control", "nac appliance"))
                    return "Server";

                if (ContainsAny(device, "access point", "wireless ap", "wi-fi ap", "wifi ap", "xiq ap",
                    "extreme ap", "aerohive", "wireless access", "ap3", "ap4", "ap5", "ap6"))
                    return "AccessPoint";

                if (ContainsAny(device, "phone", "telephone", "voip", "ip-phone", "ip phone"))
                    return "Phone";

                if (IsFortiGateModel(device) || ContainsAny(device, "firewall", "fortigate", "fortinet", "palo alto", "checkpoint",
                    "check point", "sophos", "sonicwall", "watchguard", "firepower", "security appliance"))
                    return "Firewall";

                if (IsExtremeXSeries(device) || IsExtremeErsSeries(device) || ContainsAny(device, "switch", "fabricengine", "fabric engine", "switchengine", "switch engine",
                    "voss", "exos", "summit", "ers-", "ers3600", "ers3650", "ers4800", "ers4850", "ers4900", "ers5500", "ers5600", "vsp-", "x435", "x440", "x450", "x460", "x465", "x590",
                    "5320", "5420", "5520", "5720", "7520", "7720"))
                    return "Switch";

                return "Laptop";
            }
        }

        private static bool ContainsAny(string value, params string[] candidates) =>
            candidates.Any(candidate => value.IndexOf(candidate, StringComparison.OrdinalIgnoreCase) >= 0);

        private static bool IsExtremeXSeries(string value) =>
            Regex.IsMatch(value ?? string.Empty, @"(^|[^a-z0-9])x\d{3,4}([^0-9]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static bool IsExtremeErsSeries(string value) =>
            Regex.IsMatch(value ?? string.Empty, @"(^|[^a-z0-9])ers[\s-]*\d{3,4}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static bool IsFortiGateModel(string value) =>
            Regex.IsMatch(value ?? string.Empty, @"(^|[^a-z0-9])fg[\s-]*\d{2,4}[a-z]?([^a-z0-9]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        public string ProtocolName => Protocol == 0 ? "TELNET" : Protocol == 2 || Protocol == 4 ? "TERMINAL SERVER" : Protocol == 3 ? "RDP" : "SSH";
        private Services.RelayProfile AssignedRelay
        {
            get
            {
                // Tree bindings ask for UsesRelay, RelayBadgeText and the tooltip
                // separately. Resolving each property used to decrypt the relay
                // profile store and read the session/folder route from disk again.
                // Cache the result on the immutable, freshly loaded tree node.
                if (assignedRelayResolved) return assignedRelay;
                if (string.IsNullOrWhiteSpace(FilePath) || !IsFolder && string.IsNullOrWhiteSpace(Host)) return null;
                try { assignedRelay = Services.RelayRouteResolver.Resolve(Host, FilePath); }
                catch { assignedRelay = null; }
                assignedRelayResolved = true;
                return assignedRelay;
            }
        }
        internal void SetResolvedRelay(Services.RelayProfile relay)
        {
            assignedRelay = relay;
            assignedRelayResolved = true;
        }
        internal Services.RelayProfile ResolvedRelay => AssignedRelay;
        internal SessionNode WithResolvedRelay(Services.RelayProfile relay)
        {
            SetResolvedRelay(relay);
            return this;
        }
        public bool UsesRelay => AssignedRelay != null;
        public string RelayBadgeText => UsesRelay ? "RELAY" : string.Empty;
        public string RelayRouteToolTip
        {
            get
            {
                var relay = AssignedRelay;
                if (relay == null) return string.Empty;
                return Services.LocalizationService.Text("Connection route") + ": " + relay.Name
                    + (relay.TryDirectFirst ? "\n" + Services.LocalizationService.Text("Direct connection is tried first; the relay is used as fallback.") : string.Empty);
            }
        }
        public string Metadata
        {
            get
            {
                var text = Host;
                if (!string.IsNullOrWhiteSpace(SwitchType)) text += "  •  " + SwitchType;
                return text;
            }
        }
        public string TooltipMetadata => IsFolder ? Name : Services.LocalizationService.Format("Tooltip", Name, Host ?? "—", string.IsNullOrWhiteSpace(SwitchType) ? "—" : SwitchType, string.IsNullOrWhiteSpace(SoftwareVersion) ? "—" : SoftwareVersion, Services.UptimeFormatter.Format(SysUptime), ProtocolName, Port);
        public string DisplayHost => string.IsNullOrWhiteSpace(Host) ? "—" : Host;
        public string DisplaySwitchType => string.IsNullOrWhiteSpace(SwitchType) ? "—" : SwitchType;
        public string DisplaySoftwareVersion => string.IsNullOrWhiteSpace(SoftwareVersion) ? "—" : SoftwareVersion;
        public string DisplayUptime => Services.UptimeFormatter.Format(SysUptime);
        public decimal UptimeSortValue => Services.UptimeFormatter.SortValue(SysUptime);
        public string DisplayLocation => string.IsNullOrWhiteSpace(SysLocation) ? "—" : SysLocation;
        public int FolderSessionCount => IsFolder ? cachedFolderSessionCount ?? Children.Sum(child => child.IsFolder ? child.FolderSessionCount : 1) : 0;
        public int FolderCount => IsFolder ? cachedFolderCount ?? Children.Where(child => child.IsFolder).Sum(child => 1 + child.FolderCount) : 0;
        internal void RecalculateFolderStatistics()
        {
            if (!IsFolder) return;
            cachedFolderSessionCount = Children.Sum(child => child.IsFolder ? child.FolderSessionCount : 1);
            cachedFolderCount = Children.Where(child => child.IsFolder).Sum(child => 1 + child.FolderCount);
        }
        public string TooltipTypeLabel => Services.LocalizationService.Text(IsFolder ? "Folder details" : "Session details");
        public string FolderTooltipSummary => IsFolder ? Services.LocalizationService.Format("FolderTooltipSummary", FolderSessionCount, FolderCount) : "";
        public string FolderXiqStatus => IsFolder && IsXiqSyncRoot ? Services.LocalizationService.Format("FolderXiqEnabled", XiqSyncServer) + System.Environment.NewLine + Services.LocalizationService.Text("Last sync") + ": " + (XiqLastSyncUtc.HasValue ? XiqLastSyncUtc.Value.ToLocalTime().ToString("g") : "—") : "";
        public string FolderSyncStatus => IsXiqSyncRoot ? FolderXiqStatus : IsFolder && IsFabricNavigatorSyncRoot ? "FabricNavigator synchronization: Active (" + FabricNavigatorSyncServer + ")" + System.Environment.NewLine + Services.LocalizationService.Text("Last sync") + ": " + (FabricNavigatorLastSyncUtc.HasValue ? FabricNavigatorLastSyncUtc.Value.ToLocalTime().ToString("g") : "—") : "";
        public event PropertyChangedEventHandler PropertyChanged;
        public void Notify([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
