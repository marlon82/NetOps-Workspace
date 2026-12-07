using NetOps.Workspace.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace NetOps.Workspace
{
    public sealed class DevicePollingStatusInfo
    {
        public string Status { get; set; }
        public string Detail { get; set; }
        public bool? IsOnline { get; set; }
    }

    public partial class TopologyDeviceDetailsWindow : Window
    {
        readonly Func<Task<SnmpDiscoveredDevice>> refresh;
        readonly Func<DevicePollingStatusInfo> pollingStatusProvider;
        SnmpDiscoveredDevice device;

        public TopologyDeviceDetailsWindow(
            SnmpDiscoveredDevice initial,
            Func<Task<SnmpDiscoveredDevice>> refreshProvider,
            bool refreshOnLoad = true,
            Func<DevicePollingStatusInfo> pollingStatusProvider = null)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            ConfigureDashboardPortTable();
            device = initial;
            refresh = refreshProvider;
            this.pollingStatusProvider = pollingStatusProvider;
            ApplyView(AppSettings.Load().TopologyDeviceDetailsView);
            Populate();
            SourceInitialized += (_, __) => ThemeWindowManager.Apply(this);
            if (refreshOnLoad)
                Loaded += async (_, __) => await RefreshAsync();
        }

        void ConfigureDashboardPortTable()
        {
            foreach (var table in new[]
            {
                APortTable, AForwardingTable, AIsisAdjacencyTable, AFabricAttachAssignmentTable, ANeighboursTable,
                AFabricAttachElementTable, BPortTable, CPortTable
            })
            {
                table.CanUserResizeColumns = true;
                foreach (var column in table.Columns)
                    column.Width = DataGridLength.Auto;
            }
        }

        void RefreshAutomaticColumnWidths()
        {
            foreach (var table in new[]
            {
                APortTable, AForwardingTable, AIsisAdjacencyTable, AFabricAttachAssignmentTable, ANeighboursTable,
                AFabricAttachElementTable, BPortTable, CPortTable
            })
            foreach (var column in table.Columns)
            {
                // Reapplying Auto after a data refresh makes WPF measure both
                // the header and all newly populated cells again.
                column.Width = new DataGridLength(0);
                column.Width = DataGridLength.Auto;
            }
        }

        void ApplyView(string mode)
        {
            DashboardView.Visibility = mode == "B" || mode == "C" ? Visibility.Collapsed : Visibility.Visible;
            HardwareView.Visibility = mode == "B" ? Visibility.Visible : Visibility.Collapsed;
            InspectorView.Visibility = mode == "C" ? Visibility.Visible : Visibility.Collapsed;
        }

        async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

        async Task RefreshAsync()
        {
            if (refresh == null) return;
            RefreshButton.IsEnabled = false;
            RefreshTimeText.Text = "Refreshing SNMP data…";
            try
            {
                var updated = await refresh();
                if (updated != null) device = MergeRefreshedDevice(device, updated);
                Populate();
                RefreshTimeText.Text = "Refreshed " + DateTime.Now.ToString("HH:mm:ss");
            }
            catch (Exception ex)
            {
                RefreshTimeText.Text = "Refresh failed";
                ModernMessageWindow.ShowMessage(this, "Device details", ex.Message, ModernMessageKind.Error);
            }
            finally { RefreshButton.IsEnabled = true; }
        }

        static SnmpDiscoveredDevice MergeRefreshedDevice(SnmpDiscoveredDevice existing, SnmpDiscoveredDevice refreshed)
        {
            if (existing == null) return refreshed;
            if (refreshed == null) return existing;

            // A single-device refresh can occasionally return only the interfaces
            // referenced by LLDP or another partial SNMP table. Never discard the
            // complete inventory already shown in the details window in that case.
            refreshed.Interfaces = MergeInterfaces(existing.Interfaces, refreshed.Interfaces);
            if (refreshed.LldpLinks == null || refreshed.LldpLinks.Count == 0)
                refreshed.LldpLinks = existing.LldpLinks ?? new List<SnmpNeighborLink>();
            if (refreshed.LldpNeighbors == null || refreshed.LldpNeighbors.Count == 0)
                refreshed.LldpNeighbors = existing.LldpNeighbors ?? new List<string>();
            if (refreshed.LldpNeighborAddresses == null || refreshed.LldpNeighborAddresses.Count == 0)
                refreshed.LldpNeighborAddresses = existing.LldpNeighborAddresses ?? new List<string>();
            if (refreshed.MltGroups == null || refreshed.MltGroups.Count == 0)
                refreshed.MltGroups = existing.MltGroups ?? new List<SnmpMltGroup>();
            if (refreshed.IsisAdjacencies == null || refreshed.IsisAdjacencies.Count == 0)
                refreshed.IsisAdjacencies = existing.IsisAdjacencies ?? new List<SnmpIsisAdjacencyInfo>();
            if (refreshed.FabricAttachAssignments == null || refreshed.FabricAttachAssignments.Count == 0)
                refreshed.FabricAttachAssignments = existing.FabricAttachAssignments ?? new List<SnmpFabricAttachAssignment>();
            if (refreshed.FabricAttachElements == null || refreshed.FabricAttachElements.Count == 0)
                refreshed.FabricAttachElements = existing.FabricAttachElements ?? new List<SnmpFabricAttachElement>();
            if (refreshed.ForwardingDatabase == null || refreshed.ForwardingDatabase.Count == 0)
                refreshed.ForwardingDatabase = existing.ForwardingDatabase ?? new List<SnmpForwardingEntry>();
            refreshed.ForwardingDatabaseRead |= existing.ForwardingDatabaseRead;
            if (refreshed.IsisRemoteAreas == null || refreshed.IsisRemoteAreas.Count == 0)
                refreshed.IsisRemoteAreas = existing.IsisRemoteAreas ?? new List<string>();

            refreshed.MatchedSshProfileId ??= existing.MatchedSshProfileId;
            refreshed.MatchedSshProfileName = PreferRefreshed(refreshed.MatchedSshProfileName, existing.MatchedSshProfileName);
            refreshed.MatchedSnmpProfileName = PreferRefreshed(refreshed.MatchedSnmpProfileName, existing.MatchedSnmpProfileName);
            return refreshed;
        }

        static List<SnmpInterfaceInfo> MergeInterfaces(
            IEnumerable<SnmpInterfaceInfo> existing,
            IEnumerable<SnmpInterfaceInfo> refreshed)
        {
            var result = new List<SnmpInterfaceInfo>();
            var oldPorts = (existing ?? Enumerable.Empty<SnmpInterfaceInfo>()).Where(port => port != null).ToList();
            var newPorts = (refreshed ?? Enumerable.Empty<SnmpInterfaceInfo>()).Where(port => port != null).ToList();
            var refreshedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var fresh in newPorts)
            {
                var key = InterfaceKey(fresh);
                if (!string.IsNullOrWhiteSpace(key) && !refreshedKeys.Add(key)) continue;
                var previous = oldPorts.FirstOrDefault(port =>
                    string.Equals(InterfaceKey(port), key, StringComparison.OrdinalIgnoreCase));
                result.Add(MergeInterface(previous, fresh));
            }

            foreach (var previous in oldPorts)
            {
                var key = InterfaceKey(previous);
                if (!string.IsNullOrWhiteSpace(key) && refreshedKeys.Contains(key)) continue;
                result.Add(previous);
            }

            return result
                .Where(port => !string.IsNullOrWhiteSpace(port.Name))
                .OrderBy(port => PortSort(port.Name), StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        static string InterfaceKey(SnmpInterfaceInfo port)
        {
            if (port == null) return "";
            if (!string.IsNullOrWhiteSpace(port.Name)) return "name:" + port.Name.Trim();
            return port.Index > 0 ? "index:" + port.Index : "";
        }

        static SnmpInterfaceInfo MergeInterface(SnmpInterfaceInfo previous, SnmpInterfaceInfo fresh)
        {
            if (previous == null) return fresh;
            return new SnmpInterfaceInfo
            {
                Index = fresh.Index > 0 ? fresh.Index : previous.Index,
                Name = PreferRefreshed(fresh.Name, previous.Name),
                Speed = PreferRefreshed(fresh.Speed, previous.Speed),
                AdminStatus = PreferRefreshed(fresh.AdminStatus, previous.AdminStatus),
                OperationalStatus = PreferRefreshed(fresh.OperationalStatus, previous.OperationalStatus),
                Duplex = PreferRefreshed(fresh.Duplex, previous.Duplex),
                PoeStatus = PreferRefreshed(fresh.PoeStatus, previous.PoeStatus),
                VlanAssignment = PreferRefreshed(fresh.VlanAssignment, previous.VlanAssignment),
                VlanTagging = PreferRefreshed(fresh.VlanTagging, previous.VlanTagging),
                Pvid = PreferRefreshed(fresh.Pvid, previous.Pvid),
                UntagPvidOnly = PreferRefreshed(fresh.UntagPvidOnly, previous.UntagPvidOnly),
                PortMediaType = PreferRefreshed(fresh.PortMediaType, previous.PortMediaType),
                AutoSenseStatus = PreferRefreshed(fresh.AutoSenseStatus, previous.AutoSenseStatus),
                Neighbor = PreferRefreshed(fresh.Neighbor, previous.Neighbor),
                LinkTechnology = PreferRefreshed(fresh.LinkTechnology, previous.LinkTechnology),
                MltName = PreferRefreshed(fresh.MltName, previous.MltName)
            };
        }

        static string PreferRefreshed(string refreshed, string existing) =>
            string.IsNullOrWhiteSpace(refreshed) ? existing : refreshed;

        void Populate()
        {
            if (device == null) return;
            DeviceNameText.Text = Value(device.Name, device.Address);
            var pollingStatus = pollingStatusProvider?.Invoke();
            var displayOnline = pollingStatus?.IsOnline ?? device.SnmpReadable;
            DeviceSubtitleText.Text = Value(device.Description, "Unknown device") + " · " + Value(device.Address, "No address")
                + (string.IsNullOrWhiteSpace(pollingStatus?.Detail) ? "" : "\n" + pollingStatus.Detail);
            StatusText.Text = pollingStatus?.Status ?? (device.SnmpReadable ? "Online" : "SNMP unavailable");
            StatusBadge.Background = (Brush)FindResource(displayOnline
                ? "PingOnlineBackgroundBrush" : "PingTimeoutBackgroundBrush");
            StatusBadge.BorderBrush = (Brush)FindResource(displayOnline
                ? "PingOnlineBorderBrush" : "PingTimeoutBorderBrush");
            StatusText.Foreground = (Brush)FindResource(displayOnline
                ? "PingOnlineTextBrush" : "PingTimeoutTextBrush");

            var ports = BuildPorts(device);
            var frontPanelUnits = BuildFrontPanelUnits(ports);
            APorts.ItemsSource = frontPanelUnits; BPorts.ItemsSource = frontPanelUnits; CPorts.ItemsSource = frontPanelUnits;
            APortTable.ItemsSource = ports; BPortTable.ItemsSource = ports; CPortTable.ItemsSource = ports;
            AIsisAdjacencyTable.ItemsSource = device.IsisAdjacencies ?? new List<SnmpIsisAdjacencyInfo>();
            AFabricAttachAssignmentTable.ItemsSource = device.FabricAttachAssignments ?? new List<SnmpFabricAttachAssignment>();
            AFabricAttachElementTable.ItemsSource = device.FabricAttachElements ?? new List<SnmpFabricAttachElement>();
            var neighbours = BuildNeighbourRows(device.LldpLinks);
            ANeighboursTable.ItemsSource = neighbours;
            AForwardingTable.ItemsSource = device.ForwardingDatabase ?? new List<SnmpForwardingEntry>();
            NeighboursTab.Visibility = neighbours.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            var hasIsis = (device.IsisAdjacencies?.Count ?? 0) > 0
                || !string.IsNullOrWhiteSpace(device.IsisArea)
                || (device.IsisRemoteAreas?.Count ?? 0) > 0;
            var hasFabricAttach = (device.FabricAttachAssignments?.Count ?? 0) > 0
                || (device.FabricAttachElements?.Count ?? 0) > 0;
            var hasFabric = hasIsis || hasFabricAttach || device.VirtualIstUp
                || (device.LldpLinks?.Any(link =>
                    string.Equals(link.LinkTechnology, "FabricConnect", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(link.LinkTechnology, "FabricAttach", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(link.LinkTechnology, "FabricExtend", StringComparison.OrdinalIgnoreCase)) ?? false);
            IsisTab.Visibility = hasIsis ? Visibility.Visible : Visibility.Collapsed;
            FabricAttachTab.Visibility = hasFabricAttach ? Visibility.Visible : Visibility.Collapsed;
            TopologyFabricCard.Visibility = hasFabric ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetColumn(ProfilesCard, hasFabric ? 1 : 0);
            Grid.SetColumnSpan(ProfilesCard, hasFabric ? 1 : 2);
            RefreshAutomaticColumnWidths();
            ASoftware.Text = Value(device.SoftwareVersion, "Not available");
            AUptime.Text = FormattedUptime(device.Uptime);
            ALocation.Text = Value(device.Location, "Not available");
            AManagement.Text = device.SnmpReadable ? "SNMP reachable" : "SNMP unavailable";
            ATopology.Text = TopologyText(device);
            AProfiles.Text = "SNMP: " + Value(device.MatchedSnmpProfileName, "No matching profile") + "\nSSH: " + Value(device.MatchedSshProfileName, "No matching profile");
            BModel.Text = Value(device.Description, "Not available");
            BSoftware.Text = Value(device.SoftwareVersion, "Not available");
            BUptime.Text = FormattedUptime(device.Uptime);
            BLocation.Text = Value(device.Location, "Not available");
            CLive.Text = device.SnmpReadable ? "SNMP reachable" : "SNMP unavailable";
            CSystem.Text = Value(device.Description, "Unknown device") + "\n" + Value(device.SoftwareVersion, "Software not available");
            CLocation.Text = FormattedUptime(device.Uptime) + "\n" + Value(device.Location, "Location not available");
            CTopology.Text = TopologyText(device);
            CDetails.Text = "Name: " + Value(device.Name, "—") + "\nAddress: " + Value(device.Address, "—") + "\nModel: " + Value(device.Description, "—") + "\nSoftware: " + Value(device.SoftwareVersion, "—") + "\nUptime: " + FormattedUptime(device.Uptime) + "\nLocation: " + Value(device.Location, "—");
            CSnmp.Text = "Readable: " + (device.SnmpReadable ? "Yes" : "No") + "\nProfile: " + Value(device.MatchedSnmpProfileName, "—") + "\nLLDP neighbors: " + (device.LldpNeighbors?.Count ?? 0) + "\nDiscovered links: " + (device.LldpLinks?.Count ?? 0) + "\nMLT groups: " + (device.MltGroups?.Count ?? 0);
        }

        static string TopologyText(SnmpDiscoveredDevice value) =>
            "IS-IS area: " + Value(value.IsisArea, "—")
            + ((value.IsisRemoteAreas?.Count ?? 0) > 0
                ? "\nRemote area: " + string.Join(", ", value.IsisRemoteAreas.Distinct(StringComparer.OrdinalIgnoreCase))
                : "")
            + "\nVirtual IST: " + (string.IsNullOrWhiteSpace(value.VirtualIstPeerIp) ? "—" : "Peer " + value.VirtualIstPeerIp + " · VLAN " + value.VirtualIstVlanId + " · I-SID " + value.VirtualIstIsid)
            + "\nLinks: " + (value.LldpLinks?.Count ?? 0)
            + " · MLT groups: " + (value.MltGroups?.Count ?? 0);

        static List<PortView> BuildPorts(SnmpDiscoveredDevice value)
        {
            if (value?.Interfaces != null && value.Interfaces.Count > 0)
                return value.Interfaces
                    .Where(x => !string.IsNullOrWhiteSpace(x.Name))
                    .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(x => x.First())
                    .OrderBy(x => PortSort(x.Name), StringComparer.OrdinalIgnoreCase)
                    .Select(x => new PortView(x, value.ForwardingDatabase, value.ForwardingDatabaseRead))
                    .ToList();

            return (value?.LldpLinks ?? Enumerable.Empty<SnmpNeighborLink>())
                .Where(x => !string.IsNullOrWhiteSpace(x.LocalPort))
                .GroupBy(x => x.LocalPort, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderBy(x => PortSort(x.LocalPort), StringComparer.OrdinalIgnoreCase)
                .Select(x => new PortView(x, value?.ForwardingDatabase, value?.ForwardingDatabaseRead == true))
                .ToList();
        }

        static List<NeighbourView> BuildNeighbourRows(IEnumerable<SnmpNeighborLink> links)
        {
            return (links ?? Enumerable.Empty<SnmpNeighborLink>())
                .Where(link => link != null && IsNeighbourProtocol(link.DiscoverySource))
                .GroupBy(link => string.IsNullOrWhiteSpace(link.LocalPort)
                    ? "identity:" + (link.Address ?? link.Name ?? Guid.NewGuid().ToString())
                    : "port:" + link.LocalPort.Trim()
                      + "|remote:" + NeighbourIdentity(link), StringComparer.OrdinalIgnoreCase)
                .Select(group => new
                {
                    Preferred = group
                        .OrderBy(link => ProtocolPriority(link.DiscoverySource))
                        .ThenBy(link => link.Name ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
                        .First(),
                    Sources = group.Select(link => link.DiscoverySource).ToList()
                })
                .OrderBy(row => PortSort(row.Preferred.LocalPort), StringComparer.OrdinalIgnoreCase)
                .Select(row => new NeighbourView
                {
                    Protocol = SnmpTopologyDiscoveryService.FormatDiscoverySources(row.Sources),
                    LocalPort = Value(row.Preferred.LocalPort, "—"),
                    Name = Value(row.Preferred.Name, row.Preferred.Address ?? "Unknown neighbour"),
                    Address = Value(row.Preferred.Address, "—"),
                    RemotePort = Value(row.Preferred.RemotePort, "—"),
                    Description = Value(row.Preferred.Description, "—")
                })
                .ToList();
        }

        static string NeighbourIdentity(SnmpNeighborLink link) =>
            !string.IsNullOrWhiteSpace(link?.Address)
                ? "address:" + link.Address.Trim()
                : "name:" + (link?.Name ?? "unknown").Trim().TrimEnd('.');

        static bool IsNeighbourProtocol(string source) =>
            (source ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Any(value => value.Trim().Equals("LLDP", StringComparison.OrdinalIgnoreCase)
                    || value.Trim().Equals("CDP", StringComparison.OrdinalIgnoreCase)
                    || value.Trim().Equals("SONMP", StringComparison.OrdinalIgnoreCase));

        static int ProtocolPriority(string source) => PreferredProtocol(source) switch
        {
            "LLDP" => 0,
            "CDP" => 1,
            "SONMP" => 2,
            _ => 3
        };

        static string PreferredProtocol(string source)
        {
            var values = (source ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(value => value.Trim()).ToList();
            if (values.Any(value => value.Equals("LLDP", StringComparison.OrdinalIgnoreCase))) return "LLDP";
            if (values.Any(value => value.Equals("CDP", StringComparison.OrdinalIgnoreCase))) return "CDP";
            if (values.Any(value => value.Equals("SONMP", StringComparison.OrdinalIgnoreCase))) return "SONMP";
            return "—";
        }

        sealed class NeighbourView
        {
            public string Protocol { get; set; }
            public string LocalPort { get; set; }
            public string Name { get; set; }
            public string Address { get; set; }
            public string RemotePort { get; set; }
            public string Description { get; set; }
        }

        static int PortNumber(string value)
        {
            var match = System.Text.RegularExpressions.Regex.Match(value ?? "", @"(\d+)\s*$");
            return match.Success && int.TryParse(match.Groups[1].Value, out var number)
                ? number : int.MaxValue;
        }

        static List<FrontPanelUnitView> BuildFrontPanelUnits(List<PortView> ports)
        {
            var availablePorts = (ports ?? new List<PortView>())
                .Where(port => port != null && !string.IsNullOrWhiteSpace(port.Port))
                .ToList();
            var unitNumbers = availablePorts
                .Select(port => PortUnit(port.Port))
                .Where(unit => unit.HasValue)
                .Select(unit => unit.Value)
                .Distinct()
                .OrderBy(unit => unit)
                .ToList();
            if (unitNumbers.Count <= 1)
                return new List<FrontPanelUnitView>
                {
                    new FrontPanelUnitView(null, BuildFrontPanelPorts(availablePorts), false)
                };

            var result = new List<FrontPanelUnitView>();
            foreach (var unit in unitNumbers)
            {
                var unitPorts = availablePorts
                    .Where(port => PortUnit(port.Port) == unit)
                    .ToList();
                result.Add(new FrontPanelUnitView(
                    "UNIT " + unit,
                    BuildFrontPanelPorts(unitPorts),
                    true));
            }
            var remaining = availablePorts.Where(port => !PortUnit(port.Port).HasValue).ToList();
            if (remaining.Count > 0)
                result.Add(new FrontPanelUnitView("OTHER PORTS", BuildFrontPanelPorts(remaining), true));
            return result;
        }

        static int? PortUnit(string value)
        {
            var match = System.Text.RegularExpressions.Regex.Match(value ?? "", @"^\s*(\d+)\s*[\/:]");
            return match.Success && int.TryParse(match.Groups[1].Value, out var unit)
                ? unit
                : null;
        }

        static List<PortView> BuildFrontPanelPorts(List<PortView> ports)
        {
            var odd = ports.Where(port => PortNumber(port.Port) % 2 != 0)
                .OrderBy(port => PortSort(port.Port)).ToList();
            var even = ports.Where(port => PortNumber(port.Port) % 2 == 0)
                .OrderBy(port => PortSort(port.Port)).ToList();
            var columns = Math.Max(odd.Count, even.Count);
            while (odd.Count < columns) odd.Add(PortView.Placeholder());
            while (even.Count < columns) even.Add(PortView.Placeholder());
            return odd.Concat(even).ToList();
        }

        public sealed class FrontPanelUnitView
        {
            public string Label { get; }
            public Visibility LabelVisibility { get; }
            public List<PortView> Ports { get; }

            public FrontPanelUnitView(string label, List<PortView> ports, bool showLabel)
            {
                Label = label;
                Ports = ports ?? new List<PortView>();
                LabelVisibility = showLabel ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        static string PortSort(string value) => System.Text.RegularExpressions.Regex.Replace(
            value ?? "", @"\d+",
            match => int.TryParse(match.Value, out var number) ? number.ToString("D8") : match.Value);
        static string FormattedUptime(string value)
        {
            var formatted = UptimeFormatter.Format(value);
            return string.IsNullOrWhiteSpace(formatted) || formatted == "—" ? "Not available" : formatted;
        }
        static string Value(string value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value;
        void Close_Click(object sender, RoutedEventArgs e) => Close();

        void PortExport_Click(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = PortExportButton, Placement = PlacementMode.Bottom };
            AddPortExportItem(menu, LocalizationService.Text("Export complete table as CSV…"), false, "csv");
            AddPortExportItem(menu, LocalizationService.Text("Export complete table as JSON…"), false, "json");
            menu.Items.Add(new Separator());
            AddPortExportItem(menu, LocalizationService.Text("Export selected rows as CSV…"), true, "csv");
            AddPortExportItem(menu, LocalizationService.Text("Export selected rows as JSON…"), true, "json");
            menu.IsOpen = true;
        }

        void AddPortExportItem(ContextMenu menu, string header, bool selectedOnly, string format)
        {
            var item = new MenuItem { Header = header, IsEnabled = !selectedOnly || APortTable.SelectedItems.Count > 0 };
            item.Icon = new TextBlock
            {
                Text = format == "csv" ? "⇩" : "{}",
                FontFamily = new FontFamily("Consolas"),
                Foreground = (Brush)FindResource("AccentBrush")
            };
            item.Click += (_, __) => ExportPorts(selectedOnly, format);
            menu.Items.Add(item);
        }

        void ExportPorts(bool selectedOnly, string format)
        {
            var ports = (selectedOnly ? APortTable.SelectedItems.Cast<PortView>() : APortTable.Items.Cast<PortView>()).ToList();
            if (ports.Count == 0) return;

            var rows = ports.Select(port => new Dictionary<string, string>
            {
                ["Port"] = port.Port,
                ["Administrative"] = port.AdminStatus,
                ["Link"] = port.State,
                ["Speed"] = port.Speed,
                ["VLANs"] = port.Vlan,
                ["Mode"] = port.Tagging,
                ["PVID"] = port.Pvid,
                ["PoE"] = port.Poe,
                ["Auto-Sense"] = port.AutoSense,
                ["Neighbor"] = port.Neighbor,
                ["Fabric / MLT"] = port.Fabric
            }).ToList();

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = LocalizationService.Text(selectedOnly ? "Export selected table rows" : "Export complete table"),
                FileName = "NetOps-Workspace-Ports-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "." + format,
                DefaultExt = "." + format,
                Filter = format == "csv" ? "CSV files (*.csv)|*.csv|All files (*.*)|*.*" : "JSON files (*.json)|*.json|All files (*.*)|*.*"
            };
            if (dialog.ShowDialog(this) != true) return;

            try
            {
                if (format == "json")
                {
                    File.WriteAllText(dialog.FileName, Newtonsoft.Json.JsonConvert.SerializeObject(rows, Newtonsoft.Json.Formatting.Indented), new UTF8Encoding(false));
                }
                else
                {
                    var separator = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ListSeparator;
                    var headers = rows[0].Keys.ToList();
                    var output = new StringBuilder().AppendLine(string.Join(separator, headers.Select(Csv)));
                    foreach (var row in rows) output.AppendLine(string.Join(separator, headers.Select(header => Csv(row[header]))));
                    File.WriteAllText(dialog.FileName, output.ToString(), new UTF8Encoding(true));
                }
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Export completed"), rows.Count + " port(s)\n" + dialog.FileName, ModernMessageKind.Information);
            }
            catch (Exception ex)
            {
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Export failed"), ex.Message, ModernMessageKind.Error);
            }
        }

        static string Csv(string value) => "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";

        public sealed class PortView
        {
            public string Port { get; }
            public string State { get; }
            public string AdminStatus { get; }
            public bool IsAdministrativelyDisabled { get; }
            public string Speed { get; }
            public string Duplex { get; }
            public string Poe { get; }
            public string Vlan { get; }
            public string Tagging { get; }
            public string Pvid { get; }
            public string UntagPvidOnly { get; }
            public string AutoSense { get; }
            public string MediaType { get; }
            public string Neighbor { get; }
            public string Fabric { get; }
            public int MacAddressCount { get; private set; }
            public string MacAddressStatus { get; private set; }
            public Visibility MissingMacWarningVisibility { get; private set; } = Visibility.Collapsed;
            public object ToolTip { get; }
            public object VlanToolTip { get; }
            public Brush Background { get; }
            public Brush PoeIndicatorBrush { get; }
            public Visibility PoeIndicatorVisibility { get; }
            public Visibility TileVisibility { get; } = Visibility.Visible;

            void SetMacStatus(IEnumerable<SnmpForwardingEntry> entries, int ifIndex, string port, bool databaseAvailable)
            {
                MacAddressCount = (entries ?? Enumerable.Empty<SnmpForwardingEntry>()).Count(entry =>
                    (ifIndex > 0 && entry.IfIndex == ifIndex)
                    || (ifIndex <= 0 && string.Equals(entry.Port, port, StringComparison.OrdinalIgnoreCase)));
                var linkUp = string.Equals(State, "Up", StringComparison.OrdinalIgnoreCase);
                MissingMacWarningVisibility = databaseAvailable && linkUp && MacAddressCount == 0 ? Visibility.Visible : Visibility.Collapsed;
                MacAddressStatus = !databaseAvailable ? "MAC forwarding data is not available" : MissingMacWarningVisibility == Visibility.Visible
                    ? "Link is active, but no MAC address was learned"
                    : MacAddressCount == 1 ? "1 learned MAC address" : MacAddressCount + " learned MAC addresses";
            }
            PortView()
            {
                TileVisibility = Visibility.Hidden;
                PoeIndicatorVisibility = Visibility.Collapsed;
            }
            public static PortView Placeholder() => new PortView();
            public PortView(SnmpNeighborLink link, IEnumerable<SnmpForwardingEntry> forwardingEntries = null, bool databaseAvailable = false)
            {
                Port = link.LocalPort;
                IsAdministrativelyDisabled = IsAdminDown(link.AdminStatus);
                AdminStatus = IsAdministrativelyDisabled ? "Disabled" : Value(link.AdminStatus, "Unknown");
                State = IsAdministrativelyDisabled ? "Disabled" : Value(link.OperationalStatus, "Unknown");
                Speed = Value(link.Speed, "—");
                Duplex = "—";
                Poe = Value(link.PoeStatus, "—");
                Neighbor = Value(link.Name, link.Address ?? "—");
                Vlan = "—";
                Tagging = "—";
                Pvid = "—";
                UntagPvidOnly = "—";
                AutoSense = DisplayAutoSense(link.AutoSenseStatus);
                MediaType = "RJ45";
                Fabric = Value(link.LinkTechnology, Value(link.MltName, "Standard"));
                SetMacStatus(forwardingEntries, 0, Port, databaseAvailable);
                Background = PortBrush(AdminStatus, State, Poe);
                PoeIndicatorVisibility = HasPoeState(Poe) ? Visibility.Visible : Visibility.Collapsed;
                PoeIndicatorBrush = PoeBrush(Poe);
                ToolTip = CreateToolTip(this);
                VlanToolTip = CreateVlanToolTip(this);
            }

            public PortView(SnmpInterfaceInfo info, IEnumerable<SnmpForwardingEntry> forwardingEntries = null, bool databaseAvailable = false)
            {
                Port = info.Name;
                IsAdministrativelyDisabled = IsAdminDown(info.AdminStatus);
                AdminStatus = IsAdministrativelyDisabled ? "Disabled" : Value(info.AdminStatus, "Unknown");
                State = IsAdministrativelyDisabled ? "Disabled" : Value(info.OperationalStatus, "Unknown");
                Speed = Value(info.Speed, "—");
                Duplex = Value(info.Duplex, "—");
                Poe = Value(info.PoeStatus, "—");
                Neighbor = Value(info.Neighbor, "—");
                Vlan = Value(info.VlanAssignment, "—");
                Tagging = Value(info.VlanTagging, "—");
                Pvid = Value(info.Pvid, "—");
                UntagPvidOnly = Value(info.UntagPvidOnly, "—");
                AutoSense = DisplayAutoSense(info.AutoSenseStatus);
                MediaType = Value(info.PortMediaType, "RJ45");
                Fabric = Value(info.LinkTechnology, Value(info.MltName, "Standard"));
                SetMacStatus(forwardingEntries, info.Index, Port, databaseAvailable);
                Background = PortBrush(AdminStatus, State, Poe);
                PoeIndicatorVisibility = HasPoeState(Poe) ? Visibility.Visible : Visibility.Collapsed;
                PoeIndicatorBrush = PoeBrush(Poe);
                ToolTip = CreateToolTip(this);
                VlanToolTip = CreateVlanToolTip(this);
            }

            static string DisplayAutoSense(string value)
            {
                var displayValue = Value(value, "—");
                return displayValue.IndexOf("Manual Fabric Connect", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "Manual NNI"
                    : displayValue;
            }

            static FrameworkElement CreateVlanToolTip(PortView port)
            {
                var card = new Border
                {
                    MaxWidth = 420,
                    Padding = new Thickness(13, 11, 13, 12),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9)
                };
                card.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush");
                card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

                var panel = new StackPanel();
                panel.Children.Add(Text("VLANs on " + port.Port, 13, FontWeights.SemiBold));
                var vlanList = Text(Value(port.Vlan, "No VLAN information available"), 12, FontWeights.SemiBold);
                vlanList.Margin = new Thickness(0, 8, 0, 7);
                panel.Children.Add(vlanList);
                panel.Children.Add(PairGrid("Mode", port.Tagging, "PVID", port.Pvid));
                card.Child = panel;
                return card;
            }

            static FrameworkElement CreateToolTip(PortView port)
            {
                var card = new Border
                {
                    Width = 370,
                    Padding = new Thickness(15, 13, 15, 14),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(11)
                };
                card.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush");
                card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

                var root = new StackPanel();
                var header = new Grid();
                header.ColumnDefinitions.Add(new ColumnDefinition());
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var heading = new StackPanel();
                heading.Children.Add(Text(port.Port, 16, FontWeights.SemiBold));
                heading.Children.Add(Text(port.MediaType + "  ·  " + port.Speed, 11, FontWeights.Normal, true));
                header.Children.Add(heading);

                var state = new Border
                {
                    Background = port.Background,
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 4, 10, 4),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = port.State,
                        Foreground = Brushes.White,
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold
                    }
                };
                Grid.SetColumn(state, 1);
                header.Children.Add(state);
                root.Children.Add(header);
                root.Children.Add(Divider());

                root.Children.Add(SectionTitle("CONNECTION"));
                root.Children.Add(PairGrid("Administrative", port.AdminStatus, "Duplex", port.Duplex));

                root.Children.Add(SectionTitle("VLAN AND TAGGING"));
                root.Children.Add(DetailRow("VLANs", port.Vlan));
                root.Children.Add(PairGrid("Mode", port.Tagging, "PVID", port.Pvid));

                root.Children.Add(SectionTitle("POWER AND AUTOMATION"));
                root.Children.Add(PairGrid("PoE", port.Poe, "Auto-Sense", port.AutoSense));

                root.Children.Add(SectionTitle("CONNECTED DEVICE"));
                root.Children.Add(DetailRow("Neighbor", port.Neighbor));
                root.Children.Add(DetailRow("Learned MACs", port.MacAddressStatus));
                root.Children.Add(DetailRow("Fabric / MLT", port.Fabric));

                card.Child = root;
                return card;
            }

            static TextBlock Text(string value, double size, FontWeight weight, bool secondary = false)
            {
                var text = new TextBlock
                {
                    Text = Value(value, "—"),
                    FontSize = size,
                    FontWeight = weight,
                    TextWrapping = TextWrapping.Wrap
                };
                text.SetResourceReference(TextBlock.ForegroundProperty, secondary ? "SecondaryBrush" : "TextBrush");
                return text;
            }

            static TextBlock SectionTitle(string title)
            {
                var text = Text(title, 10, FontWeights.Bold, true);
                text.Margin = new Thickness(0, 9, 0, 5);
                return text;
            }

            static Border DetailRow(string label, string value)
            {
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(132) });
                grid.ColumnDefinitions.Add(new ColumnDefinition());

                var caption = Text(label, 11, FontWeights.Normal, true);
                caption.Margin = new Thickness(0, 2, 10, 2);
                grid.Children.Add(caption);

                var content = Text(value, 11, FontWeights.SemiBold);
                content.Margin = new Thickness(0, 2, 0, 2);
                Grid.SetColumn(content, 1);
                grid.Children.Add(content);
                return new Border { Child = grid };
            }

            static Grid PairGrid(string label1, string value1, string label2, string value2)
            {
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                var left = Metric(label1, value1);
                var right = Metric(label2, value2);
                right.Margin = new Thickness(12, 0, 0, 0);
                Grid.SetColumn(right, 1);
                grid.Children.Add(left);
                grid.Children.Add(right);
                return grid;
            }

            static StackPanel Metric(string label, string value)
            {
                var panel = new StackPanel();
                panel.Children.Add(Text(label, 10, FontWeights.Normal, true));
                var content = Text(value, 11, FontWeights.SemiBold);
                content.Margin = new Thickness(0, 2, 0, 0);
                panel.Children.Add(content);
                return panel;
            }

            static Border Divider()
            {
                var line = new Border { Height = 1, Margin = new Thickness(0, 10, 0, 0) };
                line.SetResourceReference(Border.BackgroundProperty, "BorderBrush");
                return line;
            }

            static Brush PortBrush(string admin, string state, string poe)
            {
                if (IsAdminDown(admin))
                    return new SolidColorBrush(Color.FromRgb(185, 55, 55));
                if (string.Equals(state, "Up", StringComparison.OrdinalIgnoreCase))
                    return new SolidColorBrush(Color.FromRgb(31, 143, 77));
                return new SolidColorBrush(Color.FromRgb(183, 112, 0));
            }

            static bool IsAdminDown(string admin) =>
                string.Equals(admin, "Down", StringComparison.OrdinalIgnoreCase)
                || string.Equals(admin, "Disabled", StringComparison.OrdinalIgnoreCase)
                || string.Equals(admin, "2", StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(admin)
                    && admin.IndexOf("administratively down", StringComparison.OrdinalIgnoreCase) >= 0);

            static bool HasPoeState(string poe) =>
                !string.IsNullOrWhiteSpace(poe)
                && poe != "—"
                && !string.Equals(poe, "Disabled", StringComparison.OrdinalIgnoreCase);

            static Brush PoeBrush(string poe) =>
                new SolidColorBrush(
                    string.Equals(poe, "Delivering power", StringComparison.OrdinalIgnoreCase)
                        ? Color.FromRgb(74, 222, 128)
                        : Color.FromRgb(251, 146, 60));
        }
    }
}
