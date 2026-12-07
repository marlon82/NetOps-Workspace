using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using Microsoft.Win32;

namespace NetOps.Workspace
{
    public partial class TopologyDiscoveryWindow : Window
    {
        sealed class CoalescingDispatcherProgress : IProgress<string>, IDisposable
        {
            readonly Dispatcher dispatcher;
            readonly Action<string> update;
            readonly System.Threading.Timer timer;
            string latest;
            int dispatchPending;
            int disposed;

            public CoalescingDispatcherProgress(Dispatcher dispatcher, Action<string> update)
            {
                this.dispatcher = dispatcher;
                this.update = update;
                timer = new System.Threading.Timer(Flush, null, 0, 100);
            }

            public void Report(string value)
            {
                if (Volatile.Read(ref disposed) == 0)
                    Interlocked.Exchange(ref latest, value);
            }

            void Flush(object state)
            {
                if (Volatile.Read(ref disposed) != 0 || dispatcher.HasShutdownStarted)
                    return;
                if (Interlocked.CompareExchange(ref dispatchPending, 1, 0) != 0)
                    return;
                var value = Interlocked.Exchange(ref latest, null);
                if (value == null)
                {
                    Interlocked.Exchange(ref dispatchPending, 0);
                    return;
                }
                dispatcher.BeginInvoke(
                    new Action(() =>
                    {
                        try { update(value); }
                        finally { Interlocked.Exchange(ref dispatchPending, 0); }
                    }),
                    DispatcherPriority.Background
                );
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref disposed, 1) != 0)
                    return;
                timer.Dispose();
                var value = Interlocked.Exchange(ref latest, null);
                if (value != null && !dispatcher.HasShutdownStarted)
                    dispatcher.BeginInvoke(new Action(() => update(value)), DispatcherPriority.Background);
            }
        }

        public sealed class TopologyItem
        {
            public string Name { get; set; }
            public string Host { get; set; }
            public string Type { get; set; }
            public string Software { get; set; }
            public string Location { get; set; }
            public string Uptime { get; set; }
            public string LldpCapabilities { get; set; }
            public string LldpChassisId { get; set; }
            public bool? PingReachable { get; set; }
            public bool? SnmpReachable { get; set; }
            public DateTime? LastPolled { get; set; }
            public DateTime? LastSuccessfulPoll { get; set; }
            public DateTime? OfflineSince { get; set; }
            public int ConsecutivePollFailures { get; set; }
            public bool PollingExcluded { get; set; }
            public int? PollingIntervalMinutes { get; set; }
            public bool SnmpReadable { get; set; }
            public string IsisArea { get; set; }
            public string IsisAreaName { get; set; }
            public Dictionary<string, string> IsisAreaNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
            public List<string> IsisRemoteAreas { get; set; } = new();
            public bool IsisAreaBoundary { get; set; }
            public string IsisAreaBoundaryRole { get; set; }
            public int? IsisAdjacencyCount { get; set; }
            public int? IsisHomeAdjacencyCount { get; set; }
            public int? IsisRemoteAdjacencyCount { get; set; }
            public string FabricExtendSourceAddress { get; set; }
            public string ManualGroupId { get; set; }
            public string ManualGroupName { get; set; }
            public bool ManualGroupCollapsed { get; set; }
            public double X { get; set; }
            public double Y { get; set; }
            public bool VirtualIstUp { get; set; }
            public string VirtualIstPeerIp { get; set; }
            public string VirtualIstLocalIp { get; set; }
            public int? VirtualIstVlanId { get; set; }
            public int? VirtualIstIsid { get; set; }
            public List<string> Neighbors { get; set; } = new();
            public List<string> NeighborAddresses { get; set; } = new();
            public List<SnmpNeighborLink> Links { get; set; } = new();
        }

        public sealed class TopologyFile
        {
            public int FormatVersion { get; set; } = 5;
            public string Layout { get; set; }
            public string ConnectionRoute { get; set; } = "Default";
            public bool? AutomaticDeviceGrouping { get; set; }
            public int? DeviceGroupThreshold { get; set; }
            public List<string> VisibleDeviceTypes { get; set; }
            public List<string> HiddenDeviceKeys { get; set; }
            public string ExcludedIpRanges { get; set; } = "";
            public List<string> Seeds { get; set; } = new();
            public List<TopologyItem> Items { get; set; } = new();
            public List<SnmpDiscoveredDevice> Devices { get; set; } = new();
        }

        static readonly JsonSerializerOptions TopologyJsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
        };

        static (TopologyFile File, List<TopologyItem> Items) ParseTopologyJson(string json)
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                var list = JsonSerializer.Deserialize<List<TopologyItem>>(root.GetRawText(), TopologyJsonOptions);
                return (null, list ?? new List<TopologyItem>());
            }

            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("The topology JSON must contain an object or a list of nodes.");

            TopologyFile file;
            try
            {
                file = JsonSerializer.Deserialize<TopologyFile>(root.GetRawText(), TopologyJsonOptions)
                    ?? new TopologyFile();
            }
            catch
            {
                file = new TopologyFile();
            }

            var loadedItems = file.Items ?? new List<TopologyItem>();
            if (loadedItems.Count == 0 &&
                TryFindLegacyArray(root, out var legacyItems, "Items", "Nodes", "TopologyItems", "TopologyNodes"))
            {
                loadedItems = JsonSerializer.Deserialize<List<TopologyItem>>(
                    legacyItems.GetRawText(),
                    TopologyJsonOptions) ?? new List<TopologyItem>();
            }

            // Some very early preview files stored only the discovered device
            // records. Recreate the visual topology nodes from those records.
            if (loadedItems.Count == 0)
            {
                var devices = file.Devices ?? new List<SnmpDiscoveredDevice>();
                if (devices.Count == 0 &&
                    TryFindLegacyArray(root, out var legacyDevices, "Devices", "DiscoveredDevices"))
                {
                    devices = JsonSerializer.Deserialize<List<SnmpDiscoveredDevice>>(
                        legacyDevices.GetRawText(),
                        TopologyJsonOptions) ?? new List<SnmpDiscoveredDevice>();
                    file.Devices = devices;
                }
                loadedItems = devices.Select(TopologyItemFromDevice).ToList();
            }

            if (loadedItems.Count == 0)
            {
                var properties = string.Join(", ", root.EnumerateObject().Select(property => property.Name));
                throw new InvalidDataException(
                    "No topology nodes were found. JSON root fields: " +
                    (string.IsNullOrWhiteSpace(properties) ? "(none)" : properties));
            }

            file.Items = loadedItems;
            return (file, loadedItems);
        }

        static bool TryFindLegacyArray(
            JsonElement root,
            out JsonElement result,
            params string[] propertyNames)
        {
            foreach (var property in root.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.Array &&
                    propertyNames.Any(name => string.Equals(name, property.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    result = property.Value;
                    return true;
                }
            }

            // A few preview builds wrapped the payload in a Topology or Data
            // object. Search one additional level without accepting arbitrary
            // arrays (for example links) as nodes.
            foreach (var wrapper in root.EnumerateObject().Where(property =>
                property.Value.ValueKind == JsonValueKind.Object &&
                (string.Equals(property.Name, "Topology", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(property.Name, "Data", StringComparison.OrdinalIgnoreCase))))
            {
                if (TryFindLegacyArray(wrapper.Value, out result, propertyNames))
                    return true;
            }

            result = default;
            return false;
        }

        static TopologyItem TopologyItemFromDevice(SnmpDiscoveredDevice device) => new()
        {
            Name = string.IsNullOrWhiteSpace(device?.Name) ? device?.Address : device.Name,
            Host = device?.Address,
            Type = device?.Description,
            Software = device?.SoftwareVersion,
            Location = device?.Location,
            Uptime = device?.Uptime,
            LldpCapabilities = device?.LldpCapabilities,
            LldpChassisId = device?.LldpChassisId,
            SnmpReadable = device?.SnmpReadable == true,
            IsisArea = device?.IsisArea,
            IsisAreaName = device?.IsisAreaName,
            IsisAreaNames = device?.IsisAreaNames != null
                ? new Dictionary<string, string>(device.IsisAreaNames, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            IsisRemoteAreas = device?.IsisRemoteAreas?.ToList() ?? new List<string>(),
            IsisAreaBoundary = device?.IsisAreaBoundary == true,
            IsisAreaBoundaryRole = device?.IsisAreaBoundaryRole,
            IsisAdjacencyCount = device?.IsisAdjacencyCount,
            IsisHomeAdjacencyCount = device?.IsisHomeAdjacencyCount,
            IsisRemoteAdjacencyCount = device?.IsisRemoteAdjacencyCount,
            FabricExtendSourceAddress = device?.FabricExtendSourceAddress,
            VirtualIstUp = device?.VirtualIstUp == true,
            VirtualIstPeerIp = device?.VirtualIstPeerIp,
            VirtualIstLocalIp = device?.VirtualIstLocalIp,
            VirtualIstVlanId = device?.VirtualIstVlanId,
            VirtualIstIsid = device?.VirtualIstIsid,
            Neighbors = device?.LldpNeighbors?.ToList() ?? new List<string>(),
            NeighborAddresses = device?.LldpNeighborAddresses?.ToList() ?? new List<string>(),
            Links = device?.LldpLinks?.ToList() ?? new List<SnmpNeighborLink>(),
        };

        sealed class LinkVisual
        {
            public TopologyItem A { get; set; }
            public TopologyItem B { get; set; }
            public Line Line { get; set; }
            public Line HitLine { get; set; }
            public TextBlock APort { get; set; }
            public TextBlock BPort { get; set; }
            public FrameworkElement PoeBolt { get; set; }
            public double ParallelOffset { get; set; }
            public int? MltId { get; set; }
            public string Kind { get; set; }
            public string Speed { get; set; }
            public string LocalPort { get; set; }
            public string RemotePort { get; set; }
            public string Duplex { get; set; }
            public string AdminStatus { get; set; }
            public string OperationalStatus { get; set; }
            public string DiscoverySource { get; set; }
            public bool PollingDown { get; set; }
            public DateTime? LastPolled { get; set; }
            public DateTime? LastSuccessfulPoll { get; set; }
            public DateTime? DownSince { get; set; }
        }

        sealed class MltVisual
        {
            public TopologyItem A { get; set; }
            public TopologyItem B { get; set; }
            public List<LinkVisual> Links { get; set; }
            public Border Outline { get; set; }
        }

        sealed class VistVisual
        {
            public TopologyItem A { get; set; }
            public TopologyItem B { get; set; }
            public Grid Outline { get; set; }
        }

        sealed class AreaVisual
        {
            public List<TopologyItem> Nodes { get; set; } = new();
            public Border Outline { get; set; }
        }

        sealed class ManualGroupVisual
        {
            public List<TopologyItem> Nodes { get; set; } = new();
            public Border Outline { get; set; }
            public Border Header { get; set; }
            public TextBlock HeaderText { get; set; }
        }

        sealed class DrawIoManualGroup
        {
            public string Id { get; set; }
            public string SourceId { get; set; }
            public string Name { get; set; }
            public bool Collapsed { get; set; }
            public List<TopologyItem> Nodes { get; set; } = new();
            public double Left { get; set; }
            public double Top { get; set; }
            public double Right { get; set; }
            public double Bottom { get; set; }
        }

        sealed record ManualGroupState(string Id, string Name, bool Collapsed);

        sealed class CollapsedGroupVisual
        {
            public TopologyItem Parent { get; set; }
            public List<TopologyItem> Children { get; set; } = new();
            public Border Group { get; set; }
            public Line Line { get; set; }
            public double X { get; set; }
            public double Y { get; set; }
        }

        List<TopologyItem> items = new();
        readonly List<LinkVisual> linkVisuals = new();
        readonly List<MltVisual> mltVisuals = new();
        readonly List<VistVisual> vistVisuals = new();
        readonly List<AreaVisual> areaVisuals = new();
        readonly List<ManualGroupVisual> manualGroupVisuals = new();
        readonly List<CollapsedGroupVisual> collapsedGroupVisuals = new();
        readonly Dictionary<TopologyItem, Point> collapsedGroupPositions = new();
        readonly Dictionary<string, int> parallelLinkCounts = new(StringComparer.OrdinalIgnoreCase);
        List<SnmpDiscoveredDevice> discoveredDevices = new();
        string topologyConnectionRoute = "Default";
        string topologyExcludedIpRanges = "";
        SessionProfileHintStore topologySessionHints;
        readonly Dictionary<TopologyItem, SessionNode> actionNodeCache = new();
        CancellationTokenSource discoveryCancellation;
        Border draggedNode;
        TopologyItem draggedItem;
        readonly HashSet<TopologyItem> selectedTopologyItems = new();
        readonly Dictionary<TopologyItem, Border> nodeVisuals = new();
        TopologyItem expandedGroupParent;
        List<TopologyItem> expandedGroupChildren = new();
        Dictionary<TopologyItem, Point> groupOverviewPositions;
        readonly Dictionary<TopologyItem, Point> dragStartPositions = new();
        readonly HashSet<TopologyItem> pendingDragVisualItems = new();
        bool dragVisualUpdateScheduled;
        ManualGroupVisual draggedManualGroup;
        Point manualGroupDragStart;
        readonly Dictionary<TopologyItem, Point> manualGroupStartPositions = new();
        bool manualGroupMoved;
        CollapsedGroupVisual draggedCollapsedGroup;
        Point collapsedGroupDragStart;
        Point collapsedGroupPositionStart;
        bool collapsedGroupMoved;
        readonly List<Rect> occupiedPortLabelBounds = new();
        Point nodeDragStart,
            selectionStart;
        Border selectionRectangle;
        bool drawingSelection;
        bool panningTopology;
        Point topologyPanStart;
        double topologyPanHorizontalStart,
            topologyPanVerticalStart;
        bool draggingLegend;
        Point legendDragStart;
        double legendStartX,
            legendStartY;
        const double LegendExpandedMinHeight = 70;
        double legendExpandedHeight = LegendExpandedMinHeight;
        bool legendSizeCustomized;
        readonly Stopwatch discoveryStopwatch = new();
        readonly DispatcherTimer discoveryElapsedTimer = new() { Interval = TimeSpan.FromSeconds(1) };
        TextBlock discoveryElapsedText;
        TextBlock discoveryStatsText;
        TextBlock lastDiscoveryElapsedText;
        TextBlock lastDiscoveryElapsedSeparator;
        bool discoveryStatisticsFinalized;
        Border topologyMiniMap;
        Canvas topologyMiniMapCanvas;
        Image topologyMiniMapImage;
        Rectangle topologyMiniViewport;
        Thumb topologyMiniResizeThumb;
        bool draggingTopologyMiniViewport;
        Point topologyMiniViewportDragStart;
        double topologyMiniViewportDragLeft,
            topologyMiniViewportDragTop;
        readonly Dictionary<TopologyItem, Border> pollingIndicators = new();
        readonly Dictionary<TopologyItem, Border> pollingHalos = new();
        readonly Dictionary<TopologyItem, Border> pollingSymbols = new();
        readonly Dictionary<TopologyItem, TextBlock> pollingSymbolTexts = new();
        readonly Dictionary<TopologyItem, Border> pollingLabels = new();
        readonly Dictionary<TopologyItem, TextBlock> pollingLabelTexts = new();
        readonly Dictionary<TopologyItem, Border> pollingTooltipDots = new();
        readonly Dictionary<TopologyItem, TextBlock> pollingTooltipTexts = new();
        readonly Dictionary<TopologyItem, Border> pollingHeaderBadges = new();
        readonly Dictionary<TopologyItem, TextBlock> pollingHeaderBadgeTexts = new();
        readonly Dictionary<TopologyItem, FrameworkElement> pollingTooltipDetails = new();
        readonly Dictionary<TopologyItem, Dictionary<string, string>> polledInterfaceStates = new();
        readonly Dictionary<TopologyItem, string> lastStablePollingStatus = new();
        CancellationTokenSource pollingCancellation;
        ToggleButton pollingToggle;
        ComboBox pollingIntervalBox;
        ComboBox pollingDisplayBox;
        readonly HashSet<string> visibleDeviceTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "Switch", "AccessPoint", "Firewall", "Server", "Phone", "Endpoint", "Unknown"
        };
        readonly Dictionary<string, MenuItem> deviceTypeFilterItems = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, TextBlock> deviceTypeFilterLabels = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> deviceTypeFilterCaptions = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Border> deviceTypeFilterBadges = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, TextBlock> deviceTypeFilterBadgeTexts = new(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<TopologyItem> customHiddenNodes = new();
        readonly HashSet<string> customHiddenDeviceKeys = new(StringComparer.OrdinalIgnoreCase);
        MenuItem customHiddenNodesMenu;
        Button deviceTypeFilterButton;
        Border searchResultsBar;
        TextBlock searchResultsCountText;
        CheckBox selectAllSearchResultsCheckBox;
        Button clearSearchSelectionButton;
        Button searchResultsActionsButton;
        readonly List<TopologyItem> currentSearchMatches = new();
        bool updatingSearchSelectionControls;
        Button groupBackButton;
        Button branchLayoutButton;
        string branchLayoutOverride;
        TextBlock deviceTypeFilterCountText;
        TextBlock hiddenDevicesStatusText;
        TextBlock hiddenDevicesStatusSeparator;
        Border pollingAlert;
        TextBlock pollingAlertTitle;
        TextBlock pollingAlertDetail;
        readonly DispatcherTimer pollingAlertTimer = new() { Interval = TimeSpan.FromSeconds(8) };
        Grid pollingCountdownIndicator;
        System.Windows.Shapes.Path pollingCountdownFill;
        readonly DispatcherTimer pollingCountdownTimer = new() { Interval = TimeSpan.FromSeconds(1) };
        DateTime pollingCountdownStartedUtc;
        DateTime pollingCountdownDueUtc;
        bool optimizedTopologyRendering;
        ComboBox savedTopologyCombo;
        int topologyGroupThreshold = 15;
        int topologyLargeModeThreshold = 120;
        Button loadSelectedTopologyButton;
        Button unloadTopologyButton;
        string loadedTopologyPath;

        sealed class SavedTopologyChoice
        {
            public string Name { get; set; }
            public string Path { get; set; }
        }

        public TopologyDiscoveryWindow(IEnumerable<string> initialSeeds = null)
        {
            var requestedSeeds = initialSeeds?
                .Where(seed => !string.IsNullOrWhiteSpace(seed))
                .Select(seed => seed.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList() ?? new List<string>();
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            if (requestedSeeds.Count > 0)
                DiscoveryTargetBox.Text = string.Join(", ", requestedSeeds);
            SelectConnectionRoute("Default");
            // Keep the topology coordinate origin fixed at the visible top-left.
            // Global ScrollViewer styles may otherwise center a canvas that is
            // smaller than the viewport, making Y=0 appear far below the toolbar
            // and preventing nodes from being dragged into the visible free area.
            TopologyScrollViewer.HorizontalContentAlignment = HorizontalAlignment.Left;
            TopologyScrollViewer.VerticalContentAlignment = VerticalAlignment.Top;
            TopologyCanvas.HorizontalAlignment = HorizontalAlignment.Left;
            TopologyCanvas.VerticalAlignment = VerticalAlignment.Top;
            ZoomSlider.Minimum = 10;
            InstallSearchClearButton();
            InstallSearchResultsBar();
            InstallDiscoveryElapsedDisplay();
            InstallTopologyMiniMap();
            InstallPollingControls();
            InstallPollingDisplayControl();
            InstallDeviceTypeFilter();
            LoadCustomHiddenDeviceKeys();
            InstallHiddenDevicesStatus();
            InstallLastDiscoveryElapsedStatus();
            InstallGroupBackButton();
            InstallTopologySettingsButton();
            ApplyTopologySettings();
            InstallPollingAlert();
            InstallPollingCountdownIndicator();
            pollingCountdownTimer.Tick += (_, __) => UpdatePollingCountdownIndicator();
            SourceInitialized += (_, __) => { ThemeWindowManager.Apply(this); TaskbarWindowIdentity.Set(this, "NetOps.Workspace.TopologyDiscovery"); };
            Loaded += async (_, __) =>
            {
                ConfigureDemoTopologyVisibility();
                var count = SnmpProfileRepository.Load().Count(x => x.UseForDiscovery);
                ProfileStatusText.Text =
                    count + " SNMP profile" + (count == 1 ? "" : "s") + " selected";
                await LoadDefaultTopologyAsync();
                // Loading the last topology may restore its former seeds. A context-menu
                // launch must instead retain the sessions explicitly chosen by the user.
                if (requestedSeeds.Count > 0)
                    DiscoveryTargetBox.Text = string.Join(", ", requestedSeeds);
            };
            Closed += (_, __) =>
            {
                pollingCancellation?.Cancel();
                pollingCountdownTimer.Stop();
            };
        }

        void SelectConnectionRoute(string route)
        {
            var selectedRoute = string.IsNullOrWhiteSpace(route) ? "Default" : route;
            ConnectionRouteBox.ItemsSource = RelayRouteResolver.Choices(selectedRoute);
            ConnectionRouteBox.SelectedItem = ConnectionRouteBox.Items.OfType<RelayRouteChoice>()
                .FirstOrDefault(choice => string.Equals(choice.Id, selectedRoute, StringComparison.OrdinalIgnoreCase))
                ?? ConnectionRouteBox.Items.OfType<RelayRouteChoice>().FirstOrDefault();
        }

        string SelectedConnectionRoute() => (ConnectionRouteBox.SelectedItem as RelayRouteChoice)?.Id ?? "Default";

        TopologyDiscoveryWindow(
            TopologyItem parent,
            IEnumerable<TopologyItem> children,
            IEnumerable<SnmpDiscoveredDevice> devices,
            string connectionRoute) : this()
        {
            var sourceItems = new[] { parent }
                .Concat(children ?? Enumerable.Empty<TopologyItem>())
                .Where(item => item != null)
                .Distinct()
                .ToList();
            items = JsonSerializer.Deserialize<List<TopologyItem>>(
                JsonSerializer.Serialize(sourceItems, TopologyJsonOptions),
                TopologyJsonOptions) ?? new List<TopologyItem>();
            var sourceKeys = new HashSet<string>(sourceItems.SelectMany(item => new[] { item.Host, item.Name }).Where(value => !string.IsNullOrWhiteSpace(value)), StringComparer.OrdinalIgnoreCase);
            discoveredDevices = (devices ?? Enumerable.Empty<SnmpDiscoveredDevice>())
                .Where(device => sourceKeys.Contains(device.Address ?? string.Empty) || sourceKeys.Contains(device.Name ?? string.Empty))
                .ToList();
            topologyConnectionRoute = string.IsNullOrWhiteSpace(connectionRoute) ? "Default" : connectionRoute;
            SelectConnectionRoute(topologyConnectionRoute);

            var parentName = parent?.Name;
            if (string.IsNullOrWhiteSpace(parentName)) parentName = parent?.Host;
            if (string.IsNullOrWhiteSpace(parentName)) parentName = LocalizationService.Text("Device group");
            Title = LocalizationService.Text("Device group") + " \u00B7 " + parentName;
            Width = 1180;
            Height = 760;
            MinWidth = 900;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            DiscoveryToolbar.Visibility = Visibility.Collapsed;
            DemoTopologyButton.Visibility = Visibility.Collapsed;
            SshMatchingPanel.Visibility = Visibility.Collapsed;
            NodeGroupingPanel.Visibility = Visibility.Collapsed;
            NodeGroupingToggle.IsChecked = false;
            branchLayoutOverride = "Radial";
            InstallBranchLayoutButton();

            Loaded += (_, __) =>
            {
                DemoTopologyButton.Visibility = Visibility.Collapsed;
                if (items.Count > 0)
                {
                    expandedGroupParent = items[0];
                    expandedGroupChildren = items.Skip(1).ToList();
                    ApplyGroupedBranchLayout();
                    expandedGroupParent = null;
                    expandedGroupChildren.Clear();
                    Draw(true);
                }
                StatusText.Text = Math.Max(0, items.Count - 1) + " " + LocalizationService.Text("grouped devices") + " \u00B7 " + LocalizationService.Text("Connected to") + " " + parentName;
            };
        }

        void InstallBranchLayoutButton()
        {
            if (TopologyOptionsPanel == null || branchLayoutButton != null)
                return;

            var panel = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
            panel.Children.Add(new TextBlock
            {
                Text = LocalizationService.Text("BRANCH LAYOUT"),
                Style = (Style)FindResource("Caption"),
                Margin = new Thickness(1, 0, 0, 3),
            });

            branchLayoutButton = new Button
            {
                Style = (Style)FindResource("CommandButton"),
                Height = 34,
                MinWidth = 150,
                Padding = new Thickness(11, 5, 11, 5),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                ToolTip = LocalizationService.Text("Change the layout for this device group only"),
            };
            branchLayoutButton.Click += (_, __) => branchLayoutButton.ContextMenu?.IsOpen = true;
            branchLayoutButton.ContextMenu = new ContextMenu();

            AddBranchLayoutChoice("Radial", "Star / Radial");
            AddBranchLayoutChoice("Force", "Force-Directed");
            AddBranchLayoutChoice("Orthogonal", "Orthogonal");
            AddBranchLayoutChoice("Tree", "Tree / Balloon");
            AddBranchLayoutChoice("Matrix", "Adjacency Matrix");
            UpdateBranchLayoutButton();

            panel.Children.Add(branchLayoutButton);
            TopologyOptionsPanel.Children.Insert(0, panel);
        }

        void AddBranchLayoutChoice(string id, string caption)
        {
            var item = new MenuItem
            {
                Header = LocalizationService.Text(caption),
                Tag = id,
                IsCheckable = true,
            };
            item.Click += (_, __) =>
            {
                branchLayoutOverride = id;
                UpdateBranchLayoutButton();
                if (items.Count == 0)
                    return;
                expandedGroupParent = items[0];
                expandedGroupChildren = items.Skip(1).ToList();
                ApplyGroupedBranchLayout();
                expandedGroupParent = null;
                expandedGroupChildren.Clear();
                Draw(true);
            };
            branchLayoutButton.ContextMenu.Items.Add(item);
        }

        void UpdateBranchLayoutButton()
        {
            if (branchLayoutButton == null)
                return;
            var caption = branchLayoutOverride switch
            {
                "Force" => "Force-Directed",
                "Orthogonal" => "Orthogonal",
                "Tree" => "Tree / Balloon",
                "Matrix" => "Adjacency Matrix",
                _ => "Star / Radial",
            };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock
            {
                Text = "\uE80F",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                Foreground = (Brush)FindResource("AccentBrush"),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            content.Children.Add(new TextBlock
            {
                Text = LocalizationService.Text(caption),
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            });
            branchLayoutButton.Content = content;
            foreach (var item in branchLayoutButton.ContextMenu.Items.OfType<MenuItem>())
                item.IsChecked = string.Equals(item.Tag?.ToString(), branchLayoutOverride, StringComparison.OrdinalIgnoreCase);
        }

        void InstallPollingCountdownIndicator()
        {
            if (StatusText?.Parent is not StackPanel host)
                return;

            pollingCountdownFill = new System.Windows.Shapes.Path
            {
                Fill = (Brush)FindResource("AccentBrush"),
            };
            var outline = new Ellipse
            {
                Margin = new Thickness(1),
                StrokeThickness = 1.5,
                Fill = (Brush)FindResource("SurfaceBrush"),
            };
            outline.SetResourceReference(Shape.StrokeProperty, "BorderBrush");
            outline.SetResourceReference(Shape.FillProperty, "SurfaceBrush");
            pollingCountdownFill.SetResourceReference(Shape.FillProperty, "AccentBrush");
            pollingCountdownIndicator = new Grid
            {
                Width = 16,
                Height = 16,
                Margin = new Thickness(7, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
            };
            pollingCountdownIndicator.Children.Add(outline);
            pollingCountdownIndicator.Children.Add(pollingCountdownFill);
            host.Children.Insert(host.Children.IndexOf(StatusText) + 1, pollingCountdownIndicator);
        }

        void InstallGroupBackButton()
        {
            if (TopologyScrollViewer?.Parent is not Grid host)
                return;
            groupBackButton = new Button
            {
                Style = (Style)FindResource("CommandButton"),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(16),
                Padding = new Thickness(12, 8, 14, 8),
                Visibility = Visibility.Collapsed,
                ToolTip = "Return to the complete topology overview",
            };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock
            {
                Text = "\uE72B",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                Foreground = (Brush)FindResource("AccentBrush"),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            content.Children.Add(new TextBlock
            {
                Text = "Back to topology",
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            });
            groupBackButton.Content = content;
            groupBackButton.Click += async (_, __) =>
            {
                ExitGroupedBranch();
                await RefreshTopologyWithProgressAsync(() => Draw(true));
            };
            Panel.SetZIndex(groupBackButton, 95);
            host.Children.Add(groupBackButton);
        }

        void InstallTopologySettingsButton()
        {
            if (DiscoverButton?.Parent is not Grid host)
                return;
            host.ColumnDefinitions[0].Width = new GridLength(280);
            host.ColumnDefinitions[5].Width = new GridLength(220);
            host.ColumnDefinitions[6].Width = new GridLength(210);
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var profiles = host.Children.OfType<Button>().FirstOrDefault(x => string.Equals(x.Content?.ToString(), "SNMP profiles", StringComparison.Ordinal));
            if (profiles != null)
                profiles.Content = "Profiles";
            if (DiscoverButton.Content is TextBlock discoverText)
                discoverText.Text = "Discover";

            MakeCompactToolbarButton(host, "Load topology", "\uE8E5", "Load topology", 7);
            MakeCompactToolbarButton(host, "Save topology", "\uE74E", "Save topology", 8);
            var drawIoButton = new Button
            {
                Content = new TextBlock
                {
                    Text = "\uEDE1",
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                },
                Width = 38,
                Height = 38,
                Padding = new Thickness(0),
                Margin = new Thickness(2, 17, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                ToolTip = "Export the visible topology as an editable Draw.io diagram",
            };
            Grid.SetColumn(drawIoButton, 9);
            drawIoButton.Click += ExportDrawIo_Click;
            host.Children.Add(drawIoButton);
            InstallSavedTopologyPicker(host);
            var button = new Button
            {
                Content = new TextBlock { Text = "\uE713", FontFamily = new FontFamily("Segoe MDL2 Assets") },
                Width = 38,
                Height = 38,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(2, 17, 0, 0),
                ToolTip = "Open the global topology settings",
            };
            Grid.SetColumn(button, 10);
            button.Click += TopologySettings_Click;
            host.Children.Add(button);

            if (SshMatchingToggle?.Parent is FrameworkElement row && row.Parent is FrameworkElement group)
                group.Visibility = Visibility.Collapsed;
        }

        void InstallSavedTopologyPicker(Grid host)
        {
            var panel = new StackPanel
            {
                Width = 240,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(8, 0, 8, 0),
            };
            Grid.SetColumn(panel, 4);
            panel.Children.Add(new TextBlock
            {
                Text = "SAVED TOPOLOGY",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("SecondaryBrush"),
                Margin = new Thickness(2, 0, 0, 4),
            });

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            savedTopologyCombo = new ComboBox
            {
                MinWidth = 160,
                Height = 38,
                DisplayMemberPath = nameof(SavedTopologyChoice.Name),
                ToolTip = "Select a recently opened or saved topology",
            };
            savedTopologyCombo.SelectionChanged += (_, __) =>
            {
                var selected = savedTopologyCombo.SelectedItem as SavedTopologyChoice;
                savedTopologyCombo.ToolTip = selected?.Path ?? "Select a recently opened or saved topology";
                if (loadSelectedTopologyButton != null)
                    loadSelectedTopologyButton.IsEnabled = selected != null;
            };
            row.Children.Add(savedTopologyCombo);

            loadSelectedTopologyButton = CompactTopologyButton("\uE8E5", "Load selected topology");
            loadSelectedTopologyButton.IsEnabled = false;
            loadSelectedTopologyButton.Click += LoadSelectedTopology_Click;
            Grid.SetColumn(loadSelectedTopologyButton, 1);
            row.Children.Add(loadSelectedTopologyButton);

            unloadTopologyButton = CompactTopologyButton("\uE74D", "Unload the current topology (the saved file is not deleted)");
            unloadTopologyButton.IsEnabled = items.Count > 0;
            unloadTopologyButton.Click += UnloadTopology_Click;
            Grid.SetColumn(unloadTopologyButton, 2);
            row.Children.Add(unloadTopologyButton);

            panel.Children.Add(row);
            host.Children.Add(panel);
            RefreshSavedTopologyChoices();
        }

        Button CompactTopologyButton(string glyph, string toolTip) => new()
        {
            Content = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets") },
            Width = 38,
            Height = 38,
            Padding = new Thickness(0),
            Margin = new Thickness(4, 0, 0, 0),
            ToolTip = toolTip,
        };

        void RefreshSavedTopologyChoices(string preferredPath = null)
        {
            if (savedTopologyCombo == null)
                return;
            var settings = AppSettings.Load();
            var paths = new List<string>();
            if (!string.IsNullOrWhiteSpace(preferredPath))
                paths.Add(preferredPath);
            if (!string.IsNullOrWhiteSpace(settings.DefaultTopologyPath))
                paths.Add(settings.DefaultTopologyPath);
            paths.AddRange((settings.RecentTopologyPaths ?? "")
                .Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
            var choices = paths
                .Where(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path))
                .Select(path => System.IO.Path.GetFullPath(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(12)
                .Select(path => new SavedTopologyChoice
                {
                    Name = System.IO.Path.GetFileNameWithoutExtension(path),
                    Path = path,
                })
                .ToList();
            var selectedPath = preferredPath ?? loadedTopologyPath ??
                (savedTopologyCombo.SelectedItem as SavedTopologyChoice)?.Path;
            savedTopologyCombo.ItemsSource = choices;
            var selectedChoice = choices.FirstOrDefault(choice =>
                !string.IsNullOrWhiteSpace(selectedPath) &&
                string.Equals(choice.Path, selectedPath, StringComparison.OrdinalIgnoreCase));

            // A ComboBox with an ItemsSource but no selected item looks empty and
            // leaves the adjacent load button disabled. This was especially
            // confusing when only the configured default topology existed. Keep
            // the current/preferred file selected, otherwise select the first
            // available saved topology automatically.
            savedTopologyCombo.SelectedItem = selectedChoice ?? choices.FirstOrDefault();
            if (loadSelectedTopologyButton != null)
                loadSelectedTopologyButton.IsEnabled = savedTopologyCombo.SelectedItem != null;
        }

        void RememberTopologyPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;
            path = System.IO.Path.GetFullPath(path);
            var settings = AppSettings.Load();
            var recent = new[] { path }
                .Concat((settings.RecentTopologyPaths ?? "")
                    .Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(12);
            settings.RecentTopologyPaths = string.Join("|", recent);
            settings.Save();
            loadedTopologyPath = path;
            RefreshSavedTopologyChoices(path);
        }

        async void LoadSelectedTopology_Click(object sender, RoutedEventArgs e)
        {
            if (savedTopologyCombo?.SelectedItem is SavedTopologyChoice selected)
                await LoadTopologyFromFileAsync(selected.Path, true);
        }

        void UnloadTopology_Click(object sender, RoutedEventArgs e)
        {
            discoveryCancellation?.Cancel();
            pollingCancellation?.Cancel();
            pollingCancellation = null;
            StopPollingCountdown();
            InvalidateTopologySessionHints();
            items = new List<TopologyItem>();
            discoveredDevices = new List<SnmpDiscoveredDevice>();
            selectedTopologyItems.Clear();
            customHiddenNodes.Clear();
            expandedGroupParent = null;
            expandedGroupChildren.Clear();
            groupOverviewPositions = null;
            actionNodeCache.Clear();
            DiscoveryTargetBox.Text = "";
            AddToNetOpsButton.IsEnabled = false;
            loadedTopologyPath = null;
            Draw(true);
            unloadTopologyButton.IsEnabled = false;
            StatusText.Text = "Topology unloaded. Saved files were not changed.";
        }

        static void MakeCompactToolbarButton(Grid host, string caption, string glyph, string toolTip, int column)
        {
            var button = host.Children.OfType<Button>().FirstOrDefault(x => string.Equals(x.Content?.ToString(), caption, StringComparison.Ordinal));
            if (button == null)
                return;
            button.Content = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets") };
            button.Width = 38;
            button.Height = 38;
            button.Padding = new Thickness(0);
            button.Margin = new Thickness(2, 17, 0, 0);
            button.ToolTip = toolTip;
            Grid.SetColumn(button, column);
        }

        void ApplyTopologySettings()
        {
            var configured = AppSettings.Load();
            topologyGroupThreshold = Math.Max(3, configured.TopologyGroupThreshold);
            topologyLargeModeThreshold = Math.Max(20, Math.Min(5000, configured.TopologyLargeModeThreshold));
            topologyExcludedIpRanges = configured.TopologyDiscoveryExcludedIpRanges ?? "";
            LayoutBox.SelectedItem = LayoutBox.Items.OfType<ComboBoxItem>().FirstOrDefault(x => string.Equals(x.Tag?.ToString(), configured.TopologyLayout, StringComparison.OrdinalIgnoreCase)) ?? LayoutBox.Items[0];
            NodeLabelToggle.IsChecked = string.Equals(configured.TopologyNodeLabel, "Name", StringComparison.OrdinalIgnoreCase);
            NodeGroupingToggle.IsChecked = configured.TopologyGroupLargeBranches;
            NodeGroupingToggle.ToolTip = GroupingThresholdToolTip(topologyGroupThreshold);
            AnimationToggle.IsChecked = configured.TopologyAnimations;
            LinkDisplayModeToggle.IsChecked = string.Equals(configured.TopologyLinkColorMode, "Type", StringComparison.OrdinalIgnoreCase);
            LinkSpeedBox.IsChecked = configured.TopologyShowPortLabels;
            if (AreaLabelModeToggle != null)
                AreaLabelModeToggle.IsChecked = string.Equals(configured.TopologyAreaLabelMode, "Name", StringComparison.OrdinalIgnoreCase);
            if (RemoteAreaToggle != null)
                RemoteAreaToggle.IsChecked = configured.TopologyShowRemoteAreaFrames;
            if (pollingToggle != null)
                pollingToggle.IsChecked = configured.TopologyPollingEnabled;
            if (pollingIntervalBox != null)
                pollingIntervalBox.SelectedItem = pollingIntervalBox.Items.OfType<ComboBoxItem>().FirstOrDefault(x => string.Equals(x.Tag?.ToString(), configured.TopologyPollingIntervalMinutes.ToString(), StringComparison.OrdinalIgnoreCase)) ?? pollingIntervalBox.Items[2];
            if (pollingDisplayBox != null)
                pollingDisplayBox.SelectedItem = pollingDisplayBox.Items.OfType<ComboBoxItem>().FirstOrDefault(x => string.Equals(x.Tag?.ToString(), configured.TopologyStatusDisplay, StringComparison.OrdinalIgnoreCase)) ?? pollingDisplayBox.Items[0];

            if (NodeLabelToggle.Parent is Panel labels && labels.Children.Count >= 3)
            {
                if (labels.Children[0] is TextBlock left) left.Text = "IP";
                if (labels.Children[2] is TextBlock right) right.Text = "Name";
            }
        }

        static string GroupingThresholdToolTip(int threshold) =>
            LocalizationService.Format("TopologyGroupingThresholdToolTip", Math.Max(3, threshold));

        void TopologySettings_Click(object sender, RoutedEventArgs e)
        {
            SettingsWindow.OpenNormal(dialog => dialog.SelectTopologyTab(), () => {
                ApplyTopologySettings();
                if (items.Count > 0) Draw(true);
            });
        }
        void ConfigureDemoTopologyVisibility()
        {
            var demoButton = FindVisualDescendants<Button>(this)
                .FirstOrDefault(button => string.Equals(
                    button.Content?.ToString(),
                    "Load demo topology",
                    StringComparison.Ordinal));
            if (demoButton != null)
                demoButton.Visibility = string.Equals(
                    Environment.MachineName,
                    "LT-MARLON",
                    StringComparison.OrdinalIgnoreCase)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }

        static IEnumerable<T> FindVisualDescendants<T>(DependencyObject root)
            where T : DependencyObject
        {
            if (root == null)
                yield break;
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            {
                var child = VisualTreeHelper.GetChild(root, index);
                if (child is T match)
                    yield return match;
                foreach (var nested in FindVisualDescendants<T>(child))
                    yield return nested;
            }
        }

        void InstallPollingAlert()
        {
            if (Content is not Grid root)
                return;
            pollingAlertTitle = new TextBlock
            {
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
            };
            pollingAlertDetail = new TextBlock
            {
                Margin = new Thickness(0, 4, 0, 0),
                Foreground = new SolidColorBrush(Color.FromRgb(254, 202, 202)),
                TextWrapping = TextWrapping.Wrap,
            };
            var text = new StackPanel();
            text.Children.Add(pollingAlertTitle);
            text.Children.Add(pollingAlertDetail);
            var layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            layout.ColumnDefinitions.Add(new ColumnDefinition());
            layout.Children.Add(new TextBlock
            {
                Text = "\uE7BA",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 21,
                Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113)),
                VerticalAlignment = VerticalAlignment.Top,
            });
            Grid.SetColumn(text, 1);
            layout.Children.Add(text);
            pollingAlert = new Border
            {
                Width = 390,
                Padding = new Thickness(16, 13, 16, 13),
                Margin = new Thickness(0, 18, 20, 0),
                CornerRadius = new CornerRadius(11),
                Background = new SolidColorBrush(Color.FromRgb(55, 21, 27)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(185, 45, 57)),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed,
                Child = layout,
            };
            Grid.SetRowSpan(pollingAlert, 4);
            Panel.SetZIndex(pollingAlert, 120);
            root.Children.Add(pollingAlert);
            pollingAlertTimer.Tick += (_, __) =>
            {
                pollingAlertTimer.Stop();
                pollingAlert.Visibility = Visibility.Collapsed;
            };
        }

        void InstallDeviceTypeFilter()
        {
            if (DiscoverButton?.Parent is not Grid toolbar)
                return;

            deviceTypeFilterCountText = new TextBlock
            {
                Text = "7 / 7",
                Foreground = (Brush)FindResource("SecondaryBrush"),
                Margin = new Thickness(7, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock
            {
                Text = "\uE71C",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                Foreground = (Brush)FindResource("AccentBrush"),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            content.Children.Add(new TextBlock
            {
                Text = "Device types",
                VerticalAlignment = VerticalAlignment.Center,
            });
            content.Children.Add(deviceTypeFilterCountText);
            deviceTypeFilterButton = new Button
            {
                Content = content,
                Margin = new Thickness(8, 17, 0, 0),
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = "Show or hide device types in the topology",
            };
            var menu = new ContextMenu();
            AddDeviceTypeFilterItem(menu, "Switches", "Switch", "\uE950");
            AddDeviceTypeFilterItem(menu, "Access points", "AccessPoint", "\uE701");
            AddDeviceTypeFilterItem(menu, "Firewalls", "Firewall", "\uE83D");
            AddDeviceTypeFilterItem(menu, "Servers", "Server", "\uE7F8");
            AddDeviceTypeFilterItem(menu, "Phones", "Phone", "\uE717");
            AddDeviceTypeFilterItem(menu, "Endpoints", "Endpoint", "\uE770");
            AddDeviceTypeFilterItem(menu, "Unknown devices", "Unknown", "\uE9CE");
            menu.Items.Add(new Separator());
            customHiddenNodesMenu = new MenuItem
            {
                Header = "Custom hidden devices",
                Icon = new TextBlock
                {
                    Text = "\uED1A",
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    Foreground = (Brush)FindResource("AccentBrush"),
                },
            };
            menu.Items.Add(customHiddenNodesMenu);
            menu.Items.Add(new Separator());
            var showAll = new MenuItem
            {
                Header = "Show all",
                Icon = new TextBlock
                {
                    Text = "\uE73E",
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    Foreground = (Brush)FindResource("AccentBrush"),
                },
            };
            showAll.Click += (_, __) =>
            {
                foreach (var entry in deviceTypeFilterItems)
                {
                    entry.Value.IsChecked = true;
                    visibleDeviceTypes.Add(entry.Key);
                }
                RefreshDeviceTypeFilter();
            };
            menu.Items.Add(showAll);
            deviceTypeFilterButton.ContextMenu = menu;
            deviceTypeFilterButton.Click += (_, __) =>
            {
                UpdateDeviceTypeFilterText();
                menu.PlacementTarget = deviceTypeFilterButton;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
            };
            Grid.SetColumn(deviceTypeFilterButton, 4);
            toolbar.Children.Add(deviceTypeFilterButton);
        }

        void AddDeviceTypeFilterItem(ContextMenu menu, string caption, string kind, string glyph)
        {
            var header = new Grid { MinWidth = 145 };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = new TextBlock
            {
                Text = caption,
                VerticalAlignment = VerticalAlignment.Center,
            };
            header.Children.Add(label);
            var badgeText = new TextBlock
            {
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var badge = new Border
            {
                MinWidth = 50,
                Padding = new Thickness(7, 2, 7, 3),
                Margin = new Thickness(12, 0, 0, 0),
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Right,
                Child = badgeText,
            };
            Grid.SetColumn(badge, 1);
            header.Children.Add(badge);
            var entry = new MenuItem
            {
                Header = header,
                Tag = kind,
                IsCheckable = true,
                IsChecked = true,
                StaysOpenOnClick = true,
                Icon = new TextBlock
                {
                    Text = glyph,
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    Foreground = (Brush)FindResource("AccentBrush"),
                },
            };
            entry.Click += (_, __) =>
            {
                if (entry.IsChecked)
                    visibleDeviceTypes.Add(kind);
                else
                    visibleDeviceTypes.Remove(kind);
                UpdateDeviceTypeFilterItemVisual(kind);
                RefreshDeviceTypeFilter();
            };
            deviceTypeFilterItems[kind] = entry;
            deviceTypeFilterLabels[kind] = label;
            deviceTypeFilterCaptions[kind] = caption;
            deviceTypeFilterBadges[kind] = badge;
            deviceTypeFilterBadgeTexts[kind] = badgeText;
            UpdateDeviceTypeFilterItemVisual(kind);
            menu.Items.Add(entry);
        }

        void UpdateDeviceTypeFilterItemVisual(string kind)
        {
            if (!deviceTypeFilterItems.TryGetValue(kind, out var entry)
                || !deviceTypeFilterBadges.TryGetValue(kind, out var badge)
                || !deviceTypeFilterBadgeTexts.TryGetValue(kind, out var badgeText)
                || !deviceTypeFilterLabels.TryGetValue(kind, out var label)
                || !deviceTypeFilterCaptions.TryGetValue(kind, out var caption))
                return;
            var deviceCount = items.Count(item =>
                string.Equals(DeviceFilterKind(item), kind, StringComparison.OrdinalIgnoreCase));
            label.Text = $"{LocalizationService.Text(caption)} ({deviceCount})";
            var active = visibleDeviceTypes.Contains(kind);
            entry.IsChecked = active;
            entry.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            entry.Opacity = active ? 1.0 : 0.72;
            if (active)
            {
                entry.SetResourceReference(Control.BackgroundProperty, "SelectionBrush");
                badge.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
                badge.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
                badgeText.Text = "Shown";
                badgeText.Foreground = Brushes.White;
            }
            else
            {
                entry.Background = Brushes.Transparent;
                badge.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush");
                badge.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
                badgeText.Text = "Hidden";
                badgeText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            }
        }

        async void RefreshDeviceTypeFilter()
        {
            UpdateDeviceTypeFilterText();
            if (!IsLoaded || items.Count == 0)
                return;
            await RefreshTopologyWithProgressAsync(() => Draw(true));
        }

        async Task RefreshTopologyWithProgressAsync(Action refresh)
        {
            if (refresh == null)
                return;
            TopologyRefreshTitle.Text = LocalizationService.Language switch
            {
                "de" => "Topologie wird aktualisiert",
                "fr" => "Mise à jour de la topologie",
                "es" => "Actualizando topología",
                _ => "Updating topology",
            };
            TopologyRefreshDetail.Text = LocalizationService.Language switch
            {
                "de" => "Darstellung und Layout werden neu berechnet…",
                "fr" => "Recalcul de l’affichage et de la disposition…",
                "es" => "Recalculando la vista y el diseño…",
                _ => "Recalculating the view and layout…",
            };
            TopologyRefreshProgressBar.Value = 15;
            TopologyRefreshOverlay.Visibility = Visibility.Visible;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                // Give WPF a render pass before the synchronous topology rebuild
                // occupies the UI thread for large maps.
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
                TopologyRefreshProgressBar.Value = 65;
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
                refresh();
                TopologyRefreshProgressBar.Value = 100;
            }
            finally
            {
                TopologyRefreshOverlay.Visibility = Visibility.Collapsed;
                TopologyRefreshProgressBar.Value = 0;
                Mouse.OverrideCursor = null;
            }
        }

        void InstallHiddenDevicesStatus()
        {
            if (StatusText?.Parent is not StackPanel statusPanel)
                return;
            hiddenDevicesStatusSeparator = new TextBlock
            {
                Text = "   \u00B7   ",
                Visibility = Visibility.Collapsed,
            };
            hiddenDevicesStatusText = new TextBlock
            {
                Foreground = (Brush)FindResource("SecondaryBrush"),
                Visibility = Visibility.Collapsed,
                ToolTip = "Devices individually hidden from the topology",
            };
            statusPanel.Children.Add(hiddenDevicesStatusSeparator);
            statusPanel.Children.Add(hiddenDevicesStatusText);
        }

        void LoadCustomHiddenDeviceKeys()
        {
            customHiddenDeviceKeys.Clear();
            foreach (var encoded in (AppSettings.Load().TopologyHiddenDevices ?? "")
                .Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var key = Uri.UnescapeDataString(encoded).Trim();
                    if (key.Length > 0)
                        customHiddenDeviceKeys.Add(key);
                }
                catch { }
            }
        }

        void SaveCustomHiddenDeviceKeys()
        {
            var settings = AppSettings.Load();
            settings.TopologyHiddenDevices = string.Join(
                ";",
                customHiddenDeviceKeys
                    .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                    .Select(Uri.EscapeDataString)
            );
            settings.Save();
        }

        static string CustomHiddenDeviceKey(TopologyItem item)
        {
            if (item == null)
                return null;
            var host = (item.Host ?? "").Trim().Trim('[', ']');
            if (System.Net.IPAddress.TryParse(host, out var address))
                host = address.ToString();
            if (host.Length > 0)
                return "host:" + host.ToLowerInvariant();
            var name = (item.Name ?? "").Trim();
            return name.Length == 0 ? null : "name:" + name.ToLowerInvariant();
        }

        bool IsCustomHidden(TopologyItem item)
        {
            var key = CustomHiddenDeviceKey(item);
            return key != null && customHiddenDeviceKeys.Contains(key);
        }

        void RememberCustomHidden(TopologyItem item)
        {
            var key = CustomHiddenDeviceKey(item);
            if (key != null)
                customHiddenDeviceKeys.Add(key);
            if (item != null)
                customHiddenNodes.Add(item);
        }

        void ForgetCustomHidden(TopologyItem item)
        {
            var key = CustomHiddenDeviceKey(item);
            if (key != null)
                customHiddenDeviceKeys.Remove(key);
            if (item != null)
                customHiddenNodes.Remove(item);
            SaveCustomHiddenDeviceKeys();
        }

        void SyncCurrentCustomHiddenNodes()
        {
            customHiddenNodes.Clear();
            foreach (var item in items.Where(IsCustomHidden))
                customHiddenNodes.Add(item);
            var count = customHiddenNodes.Count;
            if (hiddenDevicesStatusText != null)
            {
                hiddenDevicesStatusText.Text = count + " hidden device" + (count == 1 ? "" : "s");
                hiddenDevicesStatusText.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            if (hiddenDevicesStatusSeparator != null)
                hiddenDevicesStatusSeparator.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void UpdateDeviceTypeFilterText()
        {
            if (deviceTypeFilterCountText == null)
                return;
            foreach (var kind in deviceTypeFilterItems.Keys)
                UpdateDeviceTypeFilterItemVisual(kind);
            // Keep this separator as an explicit Unicode escape. The source file has
            // existed in different encodings and a literal middle dot was previously
            // rendered as mojibake in the topology toolbar.
            var visible = items.Count(IsDeviceTypeVisible);
            deviceTypeFilterCountText.Text =
                $"{visibleDeviceTypes.Count} / {deviceTypeFilterItems.Count}  \u00B7  {visible} / {items.Count} {LocalizationService.Text("devices")}";
            deviceTypeFilterButton.ToolTip = items.Count == 0
                ? "Show or hide device types in the topology"
                : $"{visible} of {items.Count} devices visible";
            RefreshCustomHiddenNodesMenu();
        }

        void RefreshCustomHiddenNodesMenu()
        {
            if (customHiddenNodesMenu == null)
                return;
            SyncCurrentCustomHiddenNodes();
            customHiddenNodesMenu.Items.Clear();
            customHiddenNodesMenu.Header = $"Custom hidden devices ({customHiddenNodes.Count})";
            foreach (var item in customHiddenNodes.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var show = new MenuItem { Header = item.Name, ToolTip = "Show this device again" };
                show.Click += (_, __) =>
                {
                    ForgetCustomHidden(item);
                    Draw(true);
                };
                customHiddenNodesMenu.Items.Add(show);
            }
            if (customHiddenNodes.Count == 0)
                customHiddenNodesMenu.Items.Add(new MenuItem { Header = "No individually hidden devices", IsEnabled = false });
            else
            {
                customHiddenNodesMenu.Items.Add(new Separator());
                var showAll = new MenuItem { Header = "Show all custom-hidden devices" };
                showAll.Click += (_, __) =>
                {
                    customHiddenNodes.Clear();
                    customHiddenDeviceKeys.Clear();
                    SaveCustomHiddenDeviceKeys();
                    Draw(true);
                };
                customHiddenNodesMenu.Items.Add(showAll);
            }
        }

        string DeviceFilterKind(TopologyItem item)
        {
            var kind = TopologyDeviceIconKind(item);
            if (kind.Equals("Switch", StringComparison.OrdinalIgnoreCase)) return "Switch";
            if (kind.Equals("AccessPoint", StringComparison.OrdinalIgnoreCase)) return "AccessPoint";
            if (kind.Equals("Firewall", StringComparison.OrdinalIgnoreCase)) return "Firewall";
            if (kind.Equals("Server", StringComparison.OrdinalIgnoreCase)) return "Server";
            if (kind.Equals("Phone", StringComparison.OrdinalIgnoreCase)) return "Phone";
            var text = string.Join(" ", item.Name ?? "", item.Type ?? "", item.Software ?? "");
            return text.Contains("unknown", StringComparison.OrdinalIgnoreCase)
                || text.Contains("LLDP neighbor", StringComparison.OrdinalIgnoreCase)
                ? "Unknown"
                : "Endpoint";
        }

        string TopologyDeviceIconKind(TopologyItem item)
        {
            // Device evidence discovered from SNMP/LLDP is more specific than a
            // missing or accidentally matched session icon. Access points take
            // precedence because they commonly advertise bridge capabilities.
            if (LooksLikeAccessPoint(item)) return "AccessPoint";
            if (LooksLikeSwitch(item)) return "Switch";
            return ActionNode(item).DeviceIconKind ?? "Laptop";
        }

        bool LooksLikeAccessPoint(TopologyItem item)
        {
            if (item == null) return false;
            var value = string.Join(" ", item.Name ?? "", item.Type ?? "", item.Software ?? "")
                .ToUpperInvariant();
            return value.Contains("ACCESS POINT")
                || value.Contains("WIRELESS AP")
                || value.Contains("LANCOM LW-")
                || System.Text.RegularExpressions.Regex.IsMatch(value, @"(^|[^A-Z0-9])AP[- ]?[0-9]{1,4}([^A-Z0-9]|$)");
        }

        bool IsDeviceTypeVisible(TopologyItem item) =>
            visibleDeviceTypes.Contains(DeviceFilterKind(item)) && !IsCustomHidden(item);

        void ApplyDeviceTypeFilter()
        {
            foreach (var pair in nodeVisuals)
                if (!IsDeviceTypeVisible(pair.Key))
                    pair.Value.Visibility = Visibility.Collapsed;
            foreach (var link in linkVisuals)
                if (!IsDeviceTypeVisible(link.A) || !IsDeviceTypeVisible(link.B))
                    SetLinkVisibility(link, false);
            selectedTopologyItems.RemoveWhere(item => !IsDeviceTypeVisible(item));
            UpdateStructuralOverlayVisibility();
            UpdateDeviceTypeFilterText();
            if (!string.IsNullOrWhiteSpace(SearchBox?.Text))
                SearchBox_TextChanged(SearchBox, null);
        }

        void ShowPollingOfflineAlert(TopologyItem item)
        {
            if (pollingAlert == null)
                return;
            pollingAlertTitle.Text = "Device changed to Offline";
            pollingAlertDetail.Text = $"{item.Name} \u00B7 Ping and SNMP unavailable \u00B7 {DateTime.Now:HH:mm:ss}";
            pollingAlert.Visibility = Visibility.Visible;
            pollingAlertTimer.Stop();
            pollingAlertTimer.Start();
        }

        void InstallPollingControls()
        {
            if (AnimationToggle?.Parent is not FrameworkElement animationRow
                || animationRow.Parent is not FrameworkElement animationGroup
                || animationGroup.Parent is not StackPanel host)
                return;
            animationGroup.Margin = new Thickness(0, 0, 16, 0);
            var group = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
            group.Children.Add(new TextBlock
            {
                Text = "DEVICE POLLING",
                Style = (Style)FindResource("Caption"),
                Margin = new Thickness(1, 0, 0, 3),
            });
            var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 34 };
            pollingToggle = new ToggleButton
            {
                Style = (Style)FindResource("NodeLabelSwitch"),
                IsChecked = false,
                ToolTip = "Enable asynchronous Ping and SNMP status polling",
                VerticalAlignment = VerticalAlignment.Center,
            };
            pollingToggle.Checked += PollingToggle_Changed;
            pollingToggle.Unchecked += PollingToggle_Changed;
            pollingIntervalBox = new ComboBox
            {
                Width = 78,
                Height = 28,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "Polling interval",
            };
            foreach (var minutes in new[] { 1, 2, 5, 10, 15, 30 })
                pollingIntervalBox.Items.Add(new ComboBoxItem
                {
                    Content = minutes + " min",
                    Tag = minutes,
                });
            pollingIntervalBox.SelectedIndex = 2;
            pollingIntervalBox.SelectionChanged += PollingIntervalBox_SelectionChanged;
            row.Children.Add(pollingToggle);
            row.Children.Add(pollingIntervalBox);
            group.Children.Add(row);
            host.Children.Insert(0, group);
        }

        void InstallPollingDisplayControl()
        {
            if (AnimationToggle?.Parent is not FrameworkElement animationRow
                || animationRow.Parent is not FrameworkElement animationGroup
                || animationGroup.Parent is not StackPanel host)
                return;
            var group = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
            group.Children.Add(new TextBlock
            {
                Text = "STATUS DISPLAY",
                Style = (Style)FindResource("Caption"),
                Margin = new Thickness(1, 0, 0, 3),
            });
            pollingDisplayBox = new ComboBox
            {
                Width = 132,
                Height = 28,
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "Choose how device polling status is shown on topology nodes",
            };
            pollingDisplayBox.Items.Add(new ComboBoxItem { Content = "Halo + symbol", Tag = "Halo" });
            pollingDisplayBox.Items.Add(new ComboBoxItem { Content = "Dot", Tag = "Dot" });
            pollingDisplayBox.Items.Add(new ComboBoxItem { Content = "Label", Tag = "Label" });
            var configured = AppSettings.Load().TopologyStatusDisplay;
            pollingDisplayBox.SelectedItem = pollingDisplayBox.Items
                .OfType<ComboBoxItem>()
                .FirstOrDefault(x => string.Equals(x.Tag?.ToString(), configured, StringComparison.OrdinalIgnoreCase))
                ?? pollingDisplayBox.Items[0];
            pollingDisplayBox.SelectionChanged += PollingDisplayBox_SelectionChanged;
            group.Children.Add(pollingDisplayBox);
            host.Children.Insert(Math.Min(1, host.Children.Count), group);
        }

        void PollingDisplayBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var settings = AppSettings.Load();
            settings.TopologyStatusDisplay = PollingDisplayMode();
            settings.Save();
            if (items.Count > 0)
                Draw(true);
        }

        string PollingDisplayMode() =>
            (pollingDisplayBox?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Halo";

        void PollingToggle_Changed(object sender, RoutedEventArgs e)
        {
            var saved = AppSettings.Load();
            saved.TopologyPollingEnabled = pollingToggle?.IsChecked == true;
            saved.Save();
            if (pollingToggle?.IsChecked != true)
            {
                pollingCancellation?.Cancel();
                pollingCancellation = null;
                StopPollingCountdown();
                ResetPollingVisualState();
                UpdatePollingTooltipVisibility();
                UpdateLinkLegend();
                StatusText.Text = "Device polling disabled";
                return;
            }
            UpdatePollingTooltipVisibility();
            UpdateLinkLegend();
            RestartPollingImmediately();
        }

        void ResetPollingVisualState()
        {
            lastStablePollingStatus.Clear();
            polledInterfaceStates.Clear();
            pollingAlertTimer.Stop();
            if (pollingAlert != null)
                pollingAlert.Visibility = Visibility.Collapsed;
            foreach (var item in items)
            {
                item.PingReachable = null;
                item.SnmpReachable = null;
                item.OfflineSince = null;
                item.ConsecutivePollFailures = 0;
                UpdatePollingIndicator(item);
            }
            UpdatePolledLinkVisuals();
        }

        void PollingIntervalBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var saved = AppSettings.Load();
            saved.TopologyPollingIntervalMinutes = PollingIntervalMinutes();
            saved.Save();
            if (pollingToggle?.IsChecked != true)
                return;
            StatusText.Text = $"Polling interval changed to {PollingIntervalMinutes()} min";
            RestartPollingImmediately();
        }

        int PollingIntervalMinutes() =>
            (pollingIntervalBox?.SelectedItem as ComboBoxItem)?.Tag is int minutes ? minutes : 5;

        int EffectivePollingIntervalMinutes(TopologyItem item) =>
            item?.PollingIntervalMinutes is > 0 ? item.PollingIntervalMinutes.Value : PollingIntervalMinutes();

        bool IsPollingDue(TopologyItem item, DateTime utcNow) =>
            !item.LastPolled.HasValue
            || item.LastPolled.Value.ToUniversalTime().AddMinutes(EffectivePollingIntervalMinutes(item)) <= utcNow;

        TimeSpan TimeUntilNextPollingDue()
        {
            var eligible = items
                .Where(item => !item.PollingExcluded && !string.IsNullOrWhiteSpace(item.Host))
                .ToList();
            if (eligible.Count == 0)
                return TimeSpan.FromMinutes(PollingIntervalMinutes());

            var now = DateTime.UtcNow;
            var next = eligible
                .Select(item => item.LastPolled?.ToUniversalTime().AddMinutes(EffectivePollingIntervalMinutes(item)) ?? now)
                .Min();
            return next <= now ? TimeSpan.FromSeconds(1) : next - now;
        }

        void RestartPollingImmediately()
        {
            pollingCancellation?.Cancel();
            pollingCancellation = null;
            StopPollingCountdown();
            if (pollingToggle?.IsChecked != true || items.Count == 0)
                return;

            pollingCancellation = new CancellationTokenSource();
            _ = RunPollingLoopSafelyAsync(pollingCancellation.Token);
        }

        async Task RunPollingLoopSafelyAsync(CancellationToken token)
        {
            try { await RunPollingLoopAsync(token); }
            catch (OperationCanceledException) { }
        }

        void UpdatePollingTooltipVisibility()
        {
            var pollingEnabled = pollingToggle?.IsChecked == true;
            foreach (var entry in pollingHeaderBadges)
                entry.Value.Visibility = pollingEnabled && !entry.Key.PollingExcluded
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            foreach (var entry in pollingTooltipDetails)
                entry.Value.Visibility = pollingEnabled && !entry.Key.PollingExcluded
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }

        async Task RunPollingLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                await Dispatcher.InvokeAsync(StopPollingCountdown);
                await PollDevicesAsync(token);
                var interval = TimeUntilNextPollingDue();
                await Dispatcher.InvokeAsync(() => StartPollingCountdown(interval));
                await Task.Delay(interval, token);
            }
        }

        void StartPollingCountdown(TimeSpan interval)
        {
            if (pollingToggle?.IsChecked != true || interval <= TimeSpan.Zero)
            {
                StopPollingCountdown();
                return;
            }

            pollingCountdownStartedUtc = DateTime.UtcNow;
            pollingCountdownDueUtc = pollingCountdownStartedUtc + interval;
            if (pollingCountdownIndicator != null)
                pollingCountdownIndicator.Visibility = Visibility.Visible;
            UpdatePollingCountdownIndicator();
            pollingCountdownTimer.Start();
        }

        void StopPollingCountdown()
        {
            pollingCountdownTimer.Stop();
            pollingCountdownStartedUtc = default;
            pollingCountdownDueUtc = default;
            if (pollingCountdownIndicator != null)
            {
                pollingCountdownIndicator.Visibility = Visibility.Collapsed;
                pollingCountdownIndicator.ToolTip = null;
            }
            if (pollingCountdownFill != null)
                pollingCountdownFill.Data = Geometry.Empty;
        }

        void UpdatePollingCountdownIndicator()
        {
            if (pollingToggle?.IsChecked != true
                || pollingCountdownStartedUtc == default
                || pollingCountdownDueUtc <= pollingCountdownStartedUtc)
            {
                StopPollingCountdown();
                return;
            }

            var now = DateTime.UtcNow;
            var totalSeconds = (pollingCountdownDueUtc - pollingCountdownStartedUtc).TotalSeconds;
            var remainingSeconds = Math.Max(0, (pollingCountdownDueUtc - now).TotalSeconds);
            var elapsedFraction = Math.Max(0, Math.Min(1, 1 - (remainingSeconds / totalSeconds)));

            pollingCountdownIndicator.Visibility = Visibility.Visible;
            pollingCountdownFill.Data = CreatePollingCountdownGeometry(8, elapsedFraction);
            pollingCountdownIndicator.ToolTip = remainingSeconds >= 60
                ? $"Next polling check in {Math.Ceiling(remainingSeconds / 60)} min"
                : $"Next polling check in {Math.Ceiling(remainingSeconds)} sec";
        }

        static Geometry CreatePollingCountdownGeometry(double radius, double fraction)
        {
            const double inset = 2;
            var effectiveRadius = radius - inset;
            if (fraction <= 0)
                return Geometry.Empty;
            if (fraction >= 0.9999)
                return new EllipseGeometry(new Point(radius, radius), effectiveRadius, effectiveRadius);

            var endAngle = (-90 + (fraction * 360)) * Math.PI / 180;
            var top = new Point(radius, radius - effectiveRadius);
            var end = new Point(
                radius + (effectiveRadius * Math.Cos(endAngle)),
                radius + (effectiveRadius * Math.Sin(endAngle)));
            var figure = new PathFigure
            {
                StartPoint = new Point(radius, radius),
                IsClosed = true,
                IsFilled = true,
            };
            figure.Segments.Add(new LineSegment(top, true));
            figure.Segments.Add(new ArcSegment(
                end,
                new Size(effectiveRadius, effectiveRadius),
                0,
                fraction > 0.5,
                SweepDirection.Clockwise,
                true));
            figure.Segments.Add(new LineSegment(new Point(radius, radius), true));
            return new PathGeometry(new[] { figure });
        }

        async Task PollDevicesAsync(CancellationToken token)
        {
            var eligibleTargets = items
                .Where(x => !x.PollingExcluded && !string.IsNullOrWhiteSpace(x.Host))
                .ToList();
            if (eligibleTargets.Count == 0)
            {
                StatusText.Text = items.Any(x => x.PollingExcluded)
                    ? "Device polling enabled \u00B7 all devices excluded"
                    : "Device polling enabled \u00B7 no devices to poll";
                return;
            }
            var targets = eligibleTargets.Where(item => IsPollingDue(item, DateTime.UtcNow)).ToList();
            if (targets.Count == 0)
                return;
            var assignmentHints = SessionProfileHintStore.Load();
            var profiles = SnmpProfileSelection.ForDiscovery(SnmpProfileRepository.Load(), assignmentHints.SnmpProfileIds);
            using var concurrency = new SemaphoreSlim(8);
            var completed = 0;
            StatusText.Text = $"Polling 0 / {targets.Count} devices";
            var tasks = targets.Select(async item =>
            {
                await concurrency.WaitAsync(token);
                try
                {
                    var requestedPorts = (item.Links ?? new List<SnmpNeighborLink>())
                        .Select(link => link.LocalPort)
                        .Where(port => !string.IsNullOrWhiteSpace(port))
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var discovered = discoveredDevices.FirstOrDefault(device =>
                        string.Equals(device.Address, item.Host, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(device.Name, item.Name, StringComparison.OrdinalIgnoreCase));
                    var assignedProfileId = assignmentHints.FindAnySession(discovered ?? new SnmpDiscoveredDevice { Address = item.Host, Name = item.Name })?.SnmpProfileId;
                    var deviceProfiles = SnmpProfileSelection.ForTarget(profiles, assignedProfileId);
                    var knownInterfaceIndexes = (discovered?.Interfaces ?? new List<SnmpInterfaceInfo>())
                        .Where(info => info.Index > 0
                            && !string.IsNullOrWhiteSpace(info.Name)
                            && requestedPorts.Contains(info.Name))
                        .GroupBy(info => info.Name, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(group => group.Key, group => group.First().Index, StringComparer.OrdinalIgnoreCase);
                    // SharpSnmp performs some work synchronously before its first
                    // asynchronous continuation. Keep the complete probe pipeline
                    // off the WPF dispatcher so enabling polling can never stall UI.
                    var result = await Task.Run(async () =>
                    {
                        var pingTask = ProbePingAsync(item.Host, token);
                        var snmpTask = SnmpTopologyDiscoveryService.PollInterfacesAsync(
                            item.Host,
                            deviceProfiles,
                            knownInterfaceIndexes,
                            token
                        );
                        await Task.WhenAll(pingTask, snmpTask).ConfigureAwait(false);
                        return (Ping: await pingTask.ConfigureAwait(false), Snmp: await snmpTask.ConfigureAwait(false));
                    }, token).ConfigureAwait(false);
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (item.PollingExcluded)
                            return;
                        var previousStableStatus = lastStablePollingStatus.TryGetValue(item, out var previous)
                            ? previous
                            : null;
                        item.PingReachable = result.Ping;
                        item.SnmpReachable = result.Snmp.Reachable;
                        if (result.Snmp.Reachable)
                        {
                            polledInterfaceStates[item] = new Dictionary<string, string>(
                                result.Snmp.InterfaceOperationalStatus,
                                StringComparer.OrdinalIgnoreCase);
                            if (!string.IsNullOrWhiteSpace(result.Snmp.Name))
                                item.Name = result.Snmp.Name;
                            item.Type = SessionMetadataRefreshService.PreferredDeviceType(
                                item.Type,
                                result.Snmp.Description);
                            if (!string.IsNullOrWhiteSpace(result.Snmp.SoftwareVersion))
                                item.Software = result.Snmp.SoftwareVersion;
                            if (!string.IsNullOrWhiteSpace(result.Snmp.Location))
                                item.Location = result.Snmp.Location;
                            if (!string.IsNullOrWhiteSpace(result.Snmp.Uptime))
                                item.Uptime = result.Snmp.Uptime;
                            item.SnmpReadable = true;

                            if (!string.IsNullOrWhiteSpace(result.Snmp.Name)
                                || !string.IsNullOrWhiteSpace(result.Snmp.Description)
                                || !string.IsNullOrWhiteSpace(result.Snmp.SoftwareVersion)
                                || !string.IsNullOrWhiteSpace(result.Snmp.Location)
                                || !string.IsNullOrWhiteSpace(result.Snmp.Uptime)
                                || !string.IsNullOrWhiteSpace(result.Snmp.MatchedProfileId))
                            {
                                SessionMetadataRefreshService.PublishMetadata(new SnmpDiscoveredDevice
                                {
                                    Address = item.Host,
                                    Name = result.Snmp.Name,
                                    Description = result.Snmp.Description,
                                    SoftwareVersion = result.Snmp.SoftwareVersion,
                                    Location = result.Snmp.Location,
                                    Uptime = result.Snmp.Uptime,
                                    SnmpReadable = true,
                                    MatchedSnmpProfileId = result.Snmp.MatchedProfileId,
                                    MatchedSnmpProfileName = result.Snmp.MatchedProfileName
                                });
                            }
                        }
                        else
                            polledInterfaceStates.Remove(item);
                        var polledAt = DateTime.Now;
                        item.LastPolled = polledAt;
                        if (!result.Ping && !result.Snmp.Reachable)
                        {
                            item.OfflineSince ??= polledAt;
                            item.ConsecutivePollFailures++;
                        }
                        else
                        {
                            item.LastSuccessfulPoll = polledAt;
                            item.OfflineSince = null;
                            item.ConsecutivePollFailures = 0;
                        }
                        UpdatePollingIndicator(item);
                        UpdatePolledLinkVisuals(item, polledAt);
                        var currentStatus = PollingOverallStatus(item);
                        if (currentStatus is "Online" or "Offline")
                        {
                            lastStablePollingStatus[item] = currentStatus;
                            if (previousStableStatus == "Online" && currentStatus == "Offline")
                                ShowPollingOfflineAlert(item);
                        }
                        StatusText.Text = $"Polling {Interlocked.Increment(ref completed)} / {targets.Count} devices";
                    });
                }
                finally { concurrency.Release(); }
            });
            await Task.WhenAll(tasks);
            var offline = eligibleTargets.Count(x => PollingOverallStatus(x) == "Offline");
            var excluded = items.Count(x => x.PollingExcluded);
            var excludedText = excluded > 0 ? $" \u00B7 {excluded} excluded" : "";
            var nextMinutes = Math.Max(1, (int)Math.Ceiling(TimeUntilNextPollingDue().TotalMinutes));
            StatusText.Text = offline > 0
                ? $"Polling active \u00B7 {eligibleTargets.Count} devices{excludedText} \u00B7 {offline} offline \u00B7 next check in {nextMinutes} min"
                : $"Polling active \u00B7 {eligibleTargets.Count} devices{excludedText} \u00B7 all devices online \u00B7 next check in {nextMinutes} min";
        }
#if false
            StatusText.Text = $"Polling active \u00B7 {targets.Count} devices \u00B7 next check in {PollingIntervalMinutes()} min";
        }

#endif
        static async Task<bool> ProbePingAsync(string host, CancellationToken token)
        {
            try
            {
                var reply = await RelayNetworkProbe.PingAsync(host, TimeSpan.FromMilliseconds(1200), Array.Empty<byte>(), new PingOptions(128,true), token);
                return reply.Status == IPStatus.Success;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch { return false; }
        }

        void InstallTopologyMiniMap()
        {
            if (TopologyScrollViewer.Parent is not Grid host)
                return;
            topologyMiniMapCanvas = new Canvas
            {
                Width = 220,
                Height = 125,
                Cursor = Cursors.Hand,
                ClipToBounds = true,
                Background = Brushes.Transparent,
            };
            topologyMiniMapImage = new Image
            {
                Width = 220,
                Height = 125,
                Stretch = Stretch.None,
                IsHitTestVisible = false,
            };
            topologyMiniMapCanvas.Children.Add(topologyMiniMapImage);
            topologyMiniViewport = new Rectangle
            {
                StrokeThickness = 2,
                Fill = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255)),
                Cursor = Cursors.SizeAll,
            };
            topologyMiniViewport.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
            topologyMiniViewport.MouseLeftButtonDown += TopologyMiniViewport_MouseLeftButtonDown;
            topologyMiniMapCanvas.Children.Add(topologyMiniViewport);
            topologyMiniResizeThumb = new Thumb
            {
                Width = 12,
                Height = 12,
                Cursor = Cursors.SizeNWSE,
                BorderThickness = new Thickness(2),
                ToolTip = "Drag to change the topology zoom",
            };
            topologyMiniResizeThumb.SetResourceReference(Control.BackgroundProperty, "AccentBrush");
            topologyMiniResizeThumb.SetResourceReference(Control.BorderBrushProperty, "ElevatedBrush");
            topologyMiniResizeThumb.DragDelta += TopologyMiniResizeThumb_DragDelta;
            Panel.SetZIndex(topologyMiniResizeThumb, 2);
            topologyMiniMapCanvas.Children.Add(topologyMiniResizeThumb);
            topologyMiniMapCanvas.MouseLeftButtonDown += TopologyMiniMap_MouseLeftButtonDown;
            topologyMiniMapCanvas.MouseMove += TopologyMiniMap_MouseMove;
            topologyMiniMapCanvas.MouseLeftButtonUp += TopologyMiniMap_MouseLeftButtonUp;
            topologyMiniMapCanvas.LostMouseCapture += TopologyMiniMap_LostMouseCapture;

            var content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(125) });
            content.Children.Add(new TextBlock
            {
                Text = "MINIMAP",
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(2, 0, 0, 6),
            });
            Grid.SetRow(topologyMiniMapCanvas, 1);
            content.Children.Add(topologyMiniMapCanvas);
            topologyMiniMap = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(16),
                Padding = new Thickness(8, 7, 8, 8),
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                Child = content,
                Visibility = Visibility.Collapsed,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 13,
                    ShadowDepth = 2,
                    Opacity = .28,
                },
            };
            topologyMiniMap.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush");
            topologyMiniMap.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            Panel.SetZIndex(topologyMiniMap, 88);
            host.Children.Add(topologyMiniMap);
            TopologyScrollViewer.ScrollChanged += (_, __) => UpdateTopologyMiniMapViewport();
            TopologyScrollViewer.SizeChanged += (_, __) => UpdateTopologyMiniMapViewport();
        }

        void UpdateTopologyMiniMapViewport()
        {
            if (topologyMiniMap == null || topologyMiniMapCanvas == null || topologyMiniViewport == null)
                return;
            topologyMiniMap.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (items.Count == 0)
                return;
            var bounds = TopologyContentBounds();
            var scale = Math.Max(.01, TopologyScale?.ScaleX ?? 1);
            var mapWidth = topologyMiniMapCanvas.Width;
            var mapHeight = topologyMiniMapCanvas.Height;
            var visibleWorldWidth = TopologyScrollViewer.ViewportWidth / scale;
            var visibleWorldHeight = TopologyScrollViewer.ViewportHeight / scale;
            var width = Math.Max(12, Math.Min(mapWidth, visibleWorldWidth / Math.Max(1, bounds.Width) * mapWidth));
            var height = Math.Max(10, Math.Min(mapHeight, visibleWorldHeight / Math.Max(1, bounds.Height) * mapHeight));
            topologyMiniViewport.Width = width;
            topologyMiniViewport.Height = height;
            var visibleWorldLeft = TopologyScrollViewer.HorizontalOffset / scale;
            var visibleWorldTop = TopologyScrollViewer.VerticalOffset / scale;
            var left = Math.Max(0, Math.Min(mapWidth - width, (visibleWorldLeft - bounds.Left) / Math.Max(1, bounds.Width) * mapWidth));
            var top = Math.Max(0, Math.Min(mapHeight - height, (visibleWorldTop - bounds.Top) / Math.Max(1, bounds.Height) * mapHeight));
            Canvas.SetLeft(topologyMiniViewport, left);
            Canvas.SetTop(topologyMiniViewport, top);
            if (topologyMiniResizeThumb != null)
            {
                Canvas.SetLeft(topologyMiniResizeThumb, Math.Max(0, left + width - topologyMiniResizeThumb.Width / 2));
                Canvas.SetTop(topologyMiniResizeThumb, Math.Max(0, top + height - topologyMiniResizeThumb.Height / 2));
            }
        }

        void RefreshTopologyMiniMapSnapshot()
        {
            if (topologyMiniMapImage == null || items.Count == 0)
                return;
            var mapWidth = 220d;
            var mapHeight = 125d;
            var bounds = TopologyContentBounds();
            var sourceWidth = Math.Max(1, bounds.Width);
            var sourceHeight = Math.Max(1, bounds.Height);
            var sx = mapWidth / sourceWidth;
            var sy = mapHeight / sourceHeight;
            var group = new DrawingGroup();
            using (var dc = group.Open())
            {
                var linkPen = new Pen(new SolidColorBrush(Color.FromArgb(135, 96, 165, 250)), .65);
                foreach (var visual in linkVisuals.Where(link => link.Line.Visibility == Visibility.Visible))
                    dc.DrawLine(
                        linkPen,
                        new Point((visual.Line.X1 - bounds.Left) * sx, (visual.Line.Y1 - bounds.Top) * sy),
                        new Point((visual.Line.X2 - bounds.Left) * sx, (visual.Line.Y2 - bounds.Top) * sy)
                    );
                foreach (var visual in collapsedGroupVisuals.Where(groupVisual =>
                    groupVisual.Group?.Visibility == Visibility.Visible
                    && groupVisual.Line?.Visibility == Visibility.Visible))
                    dc.DrawLine(
                        linkPen,
                        new Point((visual.Line.X1 - bounds.Left) * sx, (visual.Line.Y1 - bounds.Top) * sy),
                        new Point((visual.Line.X2 - bounds.Left) * sx, (visual.Line.Y2 - bounds.Top) * sy)
                    );
                var nodeBrush = new SolidColorBrush(Color.FromRgb(168, 85, 247));
                foreach (var item in VisibleTopologyItems())
                    dc.DrawEllipse(nodeBrush, null, new Point((item.X + NodeSize(item).Width / 2 - bounds.Left) * sx, (item.Y + NodeSize(item).Height / 2 - bounds.Top) * sy), 1.35, 1.35);
                foreach (var visual in collapsedGroupVisuals.Where(groupVisual =>
                    groupVisual.Group?.Visibility == Visibility.Visible))
                {
                    var center = new Point(
                        (visual.X + visual.Group.Width / 2 - bounds.Left) * sx,
                        (visual.Y + visual.Group.Height / 2 - bounds.Top) * sy);
                    dc.DrawRectangle(nodeBrush, null, new Rect(center.X - 2.2, center.Y - 2.2, 4.4, 4.4));
                }
            }
            group.Freeze();
            var image = new DrawingImage(group);
            image.Freeze();
            topologyMiniMapImage.Source = image;
        }

        void TopologyMiniResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            if (topologyMiniViewport == null || TopologyScale == null)
                return;

            var oldWidth = Math.Max(12, topologyMiniViewport.Width);
            var oldHeight = Math.Max(10, topologyMiniViewport.Height);
            var useHorizontal = Math.Abs(e.HorizontalChange / oldWidth) >= Math.Abs(e.VerticalChange / oldHeight);
            var requestedSize = useHorizontal
                ? Math.Max(12, Math.Min(topologyMiniMapCanvas.Width, oldWidth + e.HorizontalChange))
                : Math.Max(10, Math.Min(topologyMiniMapCanvas.Height, oldHeight + e.VerticalChange));
            var sizeRatio = useHorizontal ? oldWidth / requestedSize : oldHeight / requestedSize;
            var newZoom = Math.Max(.35, Math.Min(2.5, TopologyScale.ScaleX * sizeRatio));
            if (Math.Abs(newZoom - TopologyScale.ScaleX) < .001)
                return;

            var centerX = TopologyScrollViewer.HorizontalOffset + TopologyScrollViewer.ViewportWidth / 2;
            var centerY = TopologyScrollViewer.VerticalOffset + TopologyScrollViewer.ViewportHeight / 2;
            var zoomRatio = newZoom / TopologyScale.ScaleX;
            SetZoom(newZoom);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                TopologyScrollViewer.ScrollToHorizontalOffset(Math.Max(0, centerX * zoomRatio - TopologyScrollViewer.ViewportWidth / 2));
                TopologyScrollViewer.ScrollToVerticalOffset(Math.Max(0, centerY * zoomRatio - TopologyScrollViewer.ViewportHeight / 2));
                UpdateTopologyMiniMapViewport();
            }), DispatcherPriority.Loaded);
        }

        void TopologyMiniMap_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var point = e.GetPosition(topologyMiniMapCanvas);
            var bounds = TopologyContentBounds();
            var scale = Math.Max(.01, TopologyScale?.ScaleX ?? 1);
            var horizontal = (bounds.Left + point.X / topologyMiniMapCanvas.Width * bounds.Width) * scale
                - TopologyScrollViewer.ViewportWidth / 2;
            var vertical = (bounds.Top + point.Y / topologyMiniMapCanvas.Height * bounds.Height) * scale
                - TopologyScrollViewer.ViewportHeight / 2;
            TopologyScrollViewer.ScrollToHorizontalOffset(Math.Max(0, horizontal));
            TopologyScrollViewer.ScrollToVerticalOffset(Math.Max(0, vertical));
            e.Handled = true;
        }

        IEnumerable<TopologyItem> VisibleTopologyItems() =>
            items.Where(IsDeviceTypeVisible).Where(item =>
                !nodeVisuals.TryGetValue(item, out var visual)
                || visual.Visibility == Visibility.Visible);

        Rect TopologyContentBounds()
        {
            var visible = VisibleTopologyItems().ToList();
            var bounds = Rect.Empty;
            foreach (var item in visible)
            {
                if (bounds.IsEmpty) bounds = NodeBounds(item);
                else bounds.Union(NodeBounds(item));
            }
            foreach (var visual in collapsedGroupVisuals.Where(groupVisual =>
                groupVisual.Group?.Visibility == Visibility.Visible))
            {
                var groupBounds = new Rect(
                    visual.X,
                    visual.Y,
                    Math.Max(1, visual.Group.Width),
                    Math.Max(1, visual.Group.Height));
                if (bounds.IsEmpty) bounds = groupBounds;
                else bounds.Union(groupBounds);
            }
            if (bounds.IsEmpty)
                return new Rect(0, 0, Math.Max(1, TopologyCanvas.Width), Math.Max(1, TopologyCanvas.Height));
            bounds.Inflate(45, 45);
            return bounds;
        }

        void InstallDiscoveryElapsedDisplay()
        {
            discoveryElapsedText = new TextBlock
            {
                Text = "Elapsed: 00:00",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 5, 0, 0),
            };
            discoveryElapsedText.SetResourceReference(
                TextBlock.ForegroundProperty,
                "AccentBrush"
            );
            if (DiscoveryPhaseText.Parent is StackPanel panel)
            {
                panel.Children.Add(discoveryElapsedText);
                discoveryStatsText = new TextBlock
                {
                    Text = "0 devices found \u00B7 0 SNMP \u00B7 0 LLDP only",
                    Foreground = (Brush)FindResource("SecondaryBrush"),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 4, 0, 0),
                };
                panel.Children.Add(discoveryStatsText);
            }
            discoveryElapsedTimer.Tick += (_, __) => UpdateDiscoveryElapsed();
        }

        void StartDiscoveryElapsed()
        {
            discoveryStopwatch.Restart();
            UpdateDiscoveryElapsed();
            discoveryElapsedTimer.Start();
        }

        void StopDiscoveryElapsed()
        {
            discoveryElapsedTimer.Stop();
            discoveryStopwatch.Stop();
            UpdateDiscoveryElapsed();
        }

        void UpdateDiscoveryElapsed()
        {
            if (discoveryElapsedText == null) return;
            discoveryElapsedText.Text = "Elapsed: " + FormatElapsed(discoveryStopwatch.Elapsed);
        }

        static string FormatElapsed(TimeSpan elapsed) => elapsed.TotalHours >= 1
            ? $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}"
            : $"{elapsed.Minutes:00}:{elapsed.Seconds:00}";

        void InstallLastDiscoveryElapsedStatus()
        {
            if (StatusText?.Parent is not StackPanel statusPanel)
                return;
            lastDiscoveryElapsedSeparator = new TextBlock
            {
                Text = "   \u00B7   ",
                Visibility = Visibility.Collapsed,
            };
            lastDiscoveryElapsedText = new TextBlock
            {
                Foreground = (Brush)FindResource("SecondaryBrush"),
                Visibility = Visibility.Collapsed,
                ToolTip = "Duration of the last completed topology discovery",
            };
            statusPanel.Children.Add(lastDiscoveryElapsedSeparator);
            statusPanel.Children.Add(lastDiscoveryElapsedText);
        }

        void ShowLastDiscoveryElapsed()
        {
            if (lastDiscoveryElapsedText == null || lastDiscoveryElapsedSeparator == null)
                return;
            lastDiscoveryElapsedText.Text = "Last discovery " + FormatElapsed(discoveryStopwatch.Elapsed);
            lastDiscoveryElapsedText.Visibility = Visibility.Visible;
            lastDiscoveryElapsedSeparator.Visibility = Visibility.Visible;
        }

        bool UpdateDiscoveryStatistics(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;
            var parts = value.Split('|');
            if (discoveryStatisticsFinalized
                && (string.Equals(parts[0], "STATS", StringComparison.Ordinal)
                    || string.Equals(parts[0], "FINALSTATS", StringComparison.Ordinal)))
                return true;
            if (parts.Length == 5 && parts[0] == "STATS")
            {
                var checkedCount = parts[1];
                var snmpCount = parts[2];
                var lldpCandidates = parts[3];
                var queued = parts[4];
                discoveryStatsText.Text = $"{snmpCount} SNMP devices \u00B7 {lldpCandidates} LLDP neighbors observed";
                DiscoveryDetailText.Text = $"{checkedCount} checked \u00B7 {snmpCount} responding to SNMP \u00B7 {queued} queued";
                StatusText.Text = DiscoveryDetailText.Text;
                return true;
            }
            if (parts.Length == 6 && parts[0] == "FINALSTATS")
            {
                discoveryStatsText.Text = $"{parts[2]} devices found \u00B7 {parts[3]} SNMP \u00B7 {parts[4]} LLDP only \u00B7 {parts[5]} links";
                DiscoveryDetailText.Text = $"Discovery completed after checking {parts[1]} targets";
                StatusText.Text = discoveryStatsText.Text;
                return true;
            }
            return false;
        }

        void InstallSearchClearButton()
        {
            if (SearchBox.Parent is not StackPanel host)
                return;
            var index = host.Children.IndexOf(SearchBox);
            host.Children.Remove(SearchBox);
            var field = new Grid();
            SearchBox.Padding = new Thickness(9, 6, 38, 6);
            field.Children.Add(SearchBox);
            var clear = new Button
            {
                Width = 30,
                Height = 28,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 2, 2, 2),
                HorizontalAlignment = HorizontalAlignment.Right,
                ToolTip = "Clear topology search",
                Content = new TextBlock
                {
                    Text = "\uE711",
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 11,
                },
            };
            if (TryFindResource("CommandButton") is Style style)
                clear.Style = style;
            clear.Click += ClearSearch_Click;
            field.Children.Add(clear);
            host.Children.Insert(index, field);
        }

        void ClearSearch_Click(object sender, RoutedEventArgs e)
        {
            SearchBox.Clear();
            SearchBox.Focus();
        }

        void InstallSearchResultsBar()
        {
            if (SearchBox?.Parent is not Grid field || field.Parent is not StackPanel host)
                return;

            searchResultsCountText = new TextBlock
            {
                Text = "0 results",
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
            };
            searchResultsCountText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");

            selectAllSearchResultsCheckBox = new CheckBox
            {
                Content = "Select all",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                ToolTip = "Select all topology nodes matching the current search",
            };
            selectAllSearchResultsCheckBox.Checked += SelectAllSearchResults_Changed;
            selectAllSearchResultsCheckBox.Unchecked += SelectAllSearchResults_Changed;

            clearSearchSelectionButton = new Button
            {
                Content = "Clear",
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 5, 0),
                ToolTip = "Clear the current topology node selection",
            };
            if (TryFindResource("CommandButton") is Style commandButtonStyle)
                clearSearchSelectionButton.Style = commandButtonStyle;
            clearSearchSelectionButton.Click += ClearSearchSelection_Click;

            searchResultsActionsButton = new Button
            {
                Content = "Actions",
                Padding = new Thickness(9, 3, 9, 3),
                ToolTip = "Run an action for the selected search results",
            };
            if (TryFindResource("PrimaryButton") is Style primaryButtonStyle)
                searchResultsActionsButton.Style = primaryButtonStyle;
            searchResultsActionsButton.Click += SearchResultsActions_Click;

            var content = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(searchResultsCountText);
            content.Children.Add(selectAllSearchResultsCheckBox);
            content.Children.Add(clearSearchSelectionButton);
            content.Children.Add(searchResultsActionsButton);

            searchResultsBar = new Border
            {
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 6, 0, 0),
                Padding = new Thickness(7, 5, 7, 5),
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Child = content,
            };
            searchResultsBar.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            searchResultsBar.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            host.Children.Add(searchResultsBar);
        }

        void SelectAllSearchResults_Changed(object sender, RoutedEventArgs e)
        {
            if (updatingSearchSelectionControls)
                return;

            if (selectAllSearchResultsCheckBox?.IsChecked == true)
            {
                selectedTopologyItems.Clear();
                foreach (var item in currentSearchMatches)
                    selectedTopologyItems.Add(item);
            }
            else
            {
                foreach (var item in currentSearchMatches)
                    selectedTopologyItems.Remove(item);
            }
            UpdateNodeSelectionVisuals();
        }

        void ClearSearchSelection_Click(object sender, RoutedEventArgs e)
        {
            selectedTopologyItems.Clear();
            UpdateNodeSelectionVisuals();
        }

        void SearchResultsActions_Click(object sender, RoutedEventArgs e)
        {
            var selectedMatches = currentSearchMatches
                .Where(item => selectedTopologyItems.Contains(item))
                .ToList();
            if (selectedMatches.Count == 0)
                return;

            // Keep the shared context-menu actions scoped to the search result
            // selection, even if nodes outside the current result set had been
            // selected before the search was entered.
            selectedTopologyItems.Clear();
            foreach (var item in selectedMatches)
                selectedTopologyItems.Add(item);
            UpdateNodeSelectionVisuals();

            var menu = NodeMenu(selectedMatches[0]);
            menu.PlacementTarget = searchResultsActionsButton;
            menu.Placement = PlacementMode.Bottom;
            searchResultsActionsButton.ContextMenu = menu;
            menu.IsOpen = true;
        }

        void UpdateSearchResultsControls()
        {
            if (searchResultsBar == null || searchResultsCountText == null)
                return;

            var hasSearch = !string.IsNullOrWhiteSpace(SearchBox?.Text);
            searchResultsBar.Visibility = hasSearch ? Visibility.Visible : Visibility.Collapsed;
            var count = currentSearchMatches.Count;
            searchResultsCountText.Text = count + (count == 1 ? " result" : " results");

            var selectedCount = currentSearchMatches.Count(item => selectedTopologyItems.Contains(item));
            updatingSearchSelectionControls = true;
            selectAllSearchResultsCheckBox.IsEnabled = count > 0;
            selectAllSearchResultsCheckBox.IsThreeState = selectedCount > 0 && selectedCount < count;
            selectAllSearchResultsCheckBox.IsChecked = selectedCount == 0
                ? false
                : selectedCount == count
                    ? true
                    : null;
            updatingSearchSelectionControls = false;

            clearSearchSelectionButton.IsEnabled = selectedTopologyItems.Count > 0;
            searchResultsActionsButton.IsEnabled = selectedCount > 0;
            searchResultsActionsButton.Content = selectedCount > 0
                ? $"Actions ({selectedCount})"
                : "Actions";
        }

        void LinkStatus_Click(object sender, RoutedEventArgs e)
        {
            if (linkVisuals.Count == 0)
                return;

            var rows = linkVisuals
                .Where(visual => IsDeviceTypeVisible(visual.A) && IsDeviceTypeVisible(visual.B))
                .Select(visual =>
                {
                    var normalStroke = visual.Line.Stroke;
                    var normalThickness = visual.Line.StrokeThickness;
                    var normalEffect = visual.Line.Effect;
                    return new TopologyLinkEntry
                    {
                        Device = visual.A.Name,
                        LocalPort = string.IsNullOrWhiteSpace(visual.LocalPort) ? "\u2014" : visual.LocalPort,
                        Neighbor = visual.B.Name,
                        RemotePort = string.IsNullOrWhiteSpace(visual.RemotePort) ? "\u2014" : visual.RemotePort,
                        LinkType = visual.Kind == "FabricExtend" ? "Fabric Extend"
                            : visual.Kind == "FabricConnect" ? "IS-IS NNI"
                            : visual.Kind == "FabricAttach" ? "Fabric Attach"
                            : "Standard",
                        DiscoveredVia = string.IsNullOrWhiteSpace(visual.DiscoverySource)
                            ? (visual.Kind == "FabricExtend" ? "Fabric Extend" : "LLDP")
                            : SnmpTopologyDiscoveryService.FormatDiscoverySources(visual.DiscoverySource),
                        Speed = string.IsNullOrWhiteSpace(visual.Speed) ? "\u2014" : visual.Speed,
                        Status = EffectiveLinkStatus(visual),
                        IsDown = visual.PollingDown
                            || LinkStatusIsDown(visual.AdminStatus, visual.OperationalStatus),
                        ToolTipText = visual.A.Name + "  \u2194  " + visual.B.Name
                            + "\n" + (string.IsNullOrWhiteSpace(visual.LocalPort) ? "\u2014" : visual.LocalPort)
                            + "  \u2192  " + (string.IsNullOrWhiteSpace(visual.RemotePort) ? "\u2014" : visual.RemotePort)
                            + "\nType: " + (visual.Kind == "FabricExtend" ? "Fabric Extend"
                                : visual.Kind == "FabricConnect" ? "IS-IS NNI"
                                : visual.Kind == "FabricAttach" ? "Fabric Attach" : "Standard")
                            + "\nDiscovered via: " + (string.IsNullOrWhiteSpace(visual.DiscoverySource)
                                ? (visual.Kind == "FabricExtend" ? "Fabric Extend" : "LLDP")
                                : SnmpTopologyDiscoveryService.FormatDiscoverySources(visual.DiscoverySource))
                            + "\nStatus: " + EffectiveLinkStatus(visual)
                            + (visual.PollingDown
                                ? "\nDown since: " + (visual.DownSince?.ToString("yyyy-MM-dd HH:mm:ss") ?? "Unknown")
                                    + (visual.LastSuccessfulPoll.HasValue
                                        ? "\nLast successful: " + visual.LastSuccessfulPoll.Value.ToString("yyyy-MM-dd HH:mm:ss")
                                        : "")
                                : ""),
                        SetHighlighted = active =>
                        {
                            if (active)
                            {
                                var highlight = Color.FromRgb(245, 158, 11);
                                visual.Line.Stroke = new SolidColorBrush(highlight);
                                visual.Line.StrokeThickness = normalThickness + 1.5;
                                visual.Line.Effect = new System.Windows.Media.Effects.DropShadowEffect
                                {
                                    Color = highlight,
                                    BlurRadius = 6,
                                    ShadowDepth = 0,
                                    Opacity = .45,
                                };
                                Panel.SetZIndex(visual.Line, 24);
                                if (visual.APort != null)
                                {
                                    visual.APort.Opacity = 1;
                                    Panel.SetZIndex(visual.APort, 100);
                                }
                                if (visual.BPort != null)
                                {
                                    visual.BPort.Opacity = 1;
                                    Panel.SetZIndex(visual.BPort, 100);
                                }
                            }
                            else
                            {
                                visual.Line.Stroke = normalStroke;
                                visual.Line.StrokeThickness = normalThickness;
                                visual.Line.Effect = normalEffect;
                                Panel.SetZIndex(visual.Line, 0);
                                if (visual.APort != null) Panel.SetZIndex(visual.APort, 30);
                                if (visual.BPort != null) Panel.SetZIndex(visual.BPort, 30);
                            }
                        },
                    };
                })
                .OrderBy(row => row.Device, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.LocalPort, StringComparer.OrdinalIgnoreCase)
                .ToList();

            new TopologyLinksWindow(rows) { Owner = this }.Show();
        }

        void UpdateLinkStatusButton()
        {
            if (LinkStatusButton == null || LinkStatusCountText == null)
                return;
            var count = linkVisuals.Count(visual =>
                IsDeviceTypeVisible(visual.A) && IsDeviceTypeVisible(visual.B));
            LinkStatusCountText.Text = count + " topology link" + (count == 1 ? "" : "s");
            LinkStatusButton.IsEnabled = count > 0;
        }

        public void RefreshTopologyTheme()
        {
            if (!IsLoaded)
                return;
            Dispatcher.BeginInvoke(
                new Action(() => Draw(true)),
                System.Windows.Threading.DispatcherPriority.Render
            );
        }

        async void Discover_Click(object s, RoutedEventArgs e) => await DiscoverWithProgressAsync();

        async Task DiscoverAsync()
        {
            var previousPollingExclusions = CapturePollingExclusions();
            var previousManualGroups = CaptureManualGroups();
            var targets = SnmpTopologyDiscoveryService.ParseTargets(DiscoveryTargetBox.Text);
            if (targets.Count == 0)
            {
                ModernMessageWindow.ShowMessage(
                    this,
                    "Topology Discovery",
                    "Enter at least one IP address, IP range or CIDR network. You can combine all formats with commas. CIDR discovery is limited to /22 or smaller networks.",
                    ModernMessageKind.Information
                );
                return;
            }
            var assignmentHints = SessionProfileHintStore.Load();
            var profiles = SnmpProfileSelection.ForDiscovery(SnmpProfileRepository.Load(), assignmentHints.SnmpProfileIds);
            if (profiles.Count == 0)
            {
                ModernMessageWindow.ShowMessage(
                    this,
                    "Topology Discovery",
                    "Select at least one SNMP profile for discovery.",
                    ModernMessageKind.Warning
                );
                return;
            }
            DiscoverButton.IsEnabled = false;
            AddToNetOpsButton.IsEnabled = false;
            discoveryCancellation?.Cancel();
            discoveryCancellation = new CancellationTokenSource();
            StatusText.Text = "Discovering " + targets.Count + " seed target(s)\u2026";
            ProfileStatusText.Text = profiles.Count + " SNMP profiles selected";
            IDisposable routeScope = null;
            try
            {
                var selectedRoute = SelectedConnectionRoute();
                if (string.Equals(selectedRoute, "Default", StringComparison.OrdinalIgnoreCase))
                    topologyConnectionRoute = RelayRouteResolver.Resolve(targets.FirstOrDefault()?.ToString())?.Id ?? "Direct";
                else
                {
                    topologyConnectionRoute = selectedRoute;
                    RelayRouteResolver.RegisterExplicitRoute(selectedRoute, targets.Select(target => target.ToString()));
                    routeScope = RelayOperationContext.ForRoute(selectedRoute);
                }
                var progress = new Progress<string>(x => StatusText.Text = x);
                discoveredDevices = await SnmpTopologyDiscoveryService.DiscoverAsync(
                    targets,
                    profiles,
                    progress,
                    discoveryCancellation.Token,
                    AppSettings.Load().TopologyDiscoveryMaxDepth is var configuredDepth && configuredDepth > 0
                        ? configuredDepth
                        : int.MaxValue,
                    DiscoveryExcludedClasses(), assignmentHints.SnmpProfileIds, selectedRoute, DiscoveryExcludedAddresses()
                );
                if (!string.Equals(selectedRoute, "Default", StringComparison.OrdinalIgnoreCase))
                    RelayRouteResolver.RegisterExplicitRoute(selectedRoute, discoveredDevices.Select(device => device.Address));
                var vistWarning = NormalizeVistDiscoveryRecords();
                    if (AppSettings.Load().TopologySshMatching)
                    await SshProfileMatcher.MatchAsync(
                        discoveredDevices.Where(device => device.SnmpReadable).ToList(),
                        progress,
                        discoveryCancellation.Token
                    );
                InvalidateTopologySessionHints();
                items = discoveredDevices
                    .Select(x => new TopologyItem
                    {
                        Name = x.Name,
                        Host = x.Address,
                        Type = x.Description,
                        Software = x.SoftwareVersion,
                        Location = x.Location,
                        Uptime = x.Uptime,
                        LldpCapabilities = x.LldpCapabilities,
                        LldpChassisId = x.LldpChassisId,
                        SnmpReadable = x.SnmpReadable,
                        IsisArea = x.IsisArea,
                        IsisAreaName = x.IsisAreaName,
                        IsisAreaNames = x.IsisAreaNames != null
                            ? new Dictionary<string, string>(x.IsisAreaNames, StringComparer.OrdinalIgnoreCase)
                            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                        IsisRemoteAreas = x.IsisRemoteAreas?.ToList() ?? new List<string>(),
                        IsisAreaBoundary = x.IsisAreaBoundary,
                        IsisAreaBoundaryRole = x.IsisAreaBoundaryRole,
                        IsisAdjacencyCount = x.IsisAdjacencyCount,
                        IsisHomeAdjacencyCount = x.IsisHomeAdjacencyCount,
                        IsisRemoteAdjacencyCount = x.IsisRemoteAdjacencyCount,
                        VirtualIstUp = x.VirtualIstUp,
                        VirtualIstPeerIp = x.VirtualIstPeerIp,
                        VirtualIstLocalIp = x.VirtualIstLocalIp,
                        VirtualIstVlanId = x.VirtualIstVlanId,
                        VirtualIstIsid = x.VirtualIstIsid,
                        FabricExtendSourceAddress = x.FabricExtendSourceAddress,
                        PollingExcluded = IsPollingExcluded(x, previousPollingExclusions),
                        Neighbors = x.LldpNeighbors,
                        NeighborAddresses = x.LldpNeighborAddresses,
                        Links = x.LldpLinks,
                    })
                    .ToList();
                var restoredManualGroupMembers = RestoreManualGroups(previousManualGroups);
                ApplySessionPollingPreferences();
                var layoutWidth = Math.Max(1100, ActualWidth - 70);
                var layout = SelectedLayout();
                var layoutLabel =
                    (LayoutBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Automatic";
                var nodeSizes = items.ToDictionary(item => item, NodeSize);
                var layoutStopwatch = Stopwatch.StartNew();
                DiscoveryDetailText.Text =
                    $"Calculating optimized {layoutLabel} layout for {items.Count} devices\u2026";
                await Dispatcher.Yield(DispatcherPriority.Render);
                ApplyAutomaticLayoutCore(
                    layoutWidth,
                    layout,
                    nodeSizes,
                    discoveryCancellation.Token
                );
                layoutStopwatch.Stop();
                SnmpTopologyDiscoveryService.AppendRelatedLog(
                    "layout",
                    $"Layout completed. Layout={layout}; Devices={items.Count}; Duration={layoutStopwatch.Elapsed}."
                );
                DiscoveryDetailText.Text = $"Drawing {items.Count} devices and discovered links\u2026";
                await Dispatcher.Yield(DispatcherPriority.Render);
                var drawStopwatch = Stopwatch.StartNew();
                Draw(true);
                drawStopwatch.Stop();
                SnmpTopologyDiscoveryService.AppendRelatedLog(
                    "render",
                    $"Topology rendering completed. Devices={items.Count}; Links={linkVisuals.Count}; Duration={drawStopwatch.Elapsed}."
                );
                FitTopologyAfterDiscovery();
                RestartPollingImmediately();
                var links = linkVisuals.Count;
                var matched = discoveredDevices.Count(x => x.MatchedSshProfileId.HasValue);
                StatusText.Text =
                    items.Count
                    + " devices \u00B7 "
                    + links
                    + " LLDP links \u00B7 "
                    + matched
                    + " SSH profiles matched"
                    + (restoredManualGroupMembers > 0
                        ? " · " + restoredManualGroupMembers + " grouped devices restored"
                        : string.Empty);
                AddToNetOpsButton.IsEnabled = items.Count > 0;
                if (items.Count == 0)
                    ModernMessageWindow.ShowMessage(
                        this,
                        "Topology Discovery",
                        "No SNMP devices answered. Check the target range, UDP port 161, firewall rules and the selected profiles.",
                        ModernMessageKind.Information
                    );
                else if (!string.IsNullOrWhiteSpace(vistWarning))
                    ModernMessageWindow.ShowMessage(
                        this,
                        "vIST cluster warning",
                        vistWarning,
                        ModernMessageKind.Warning
                    );
            }
            catch (OperationCanceledException)
            {
                StatusText.Text = "Discovery cancelled";
            }
            finally
            {
                routeScope?.Dispose();
                DiscoverButton.IsEnabled = true;
            }
        }

        string NormalizeVistDiscoveryRecords()
        {
            static string ClusterKey(SnmpDiscoveredDevice device)
            {
                if (device == null
                    || string.IsNullOrWhiteSpace(device.VirtualIstLocalIp)
                    || string.IsNullOrWhiteSpace(device.VirtualIstPeerIp)
                    || !device.VirtualIstVlanId.HasValue
                    || !device.VirtualIstIsid.HasValue)
                    return null;
                var first = string.Compare(
                    device.VirtualIstLocalIp,
                    device.VirtualIstPeerIp,
                    StringComparison.OrdinalIgnoreCase
                ) <= 0 ? device.VirtualIstLocalIp : device.VirtualIstPeerIp;
                var second = string.Equals(first, device.VirtualIstLocalIp, StringComparison.OrdinalIgnoreCase)
                    ? device.VirtualIstPeerIp
                    : device.VirtualIstLocalIp;
                return $"{first}|{second}|{device.VirtualIstVlanId.Value}|{device.VirtualIstIsid.Value}";
            }

            var clusters = discoveredDevices
                .Select(device => new { Device = device, Key = ClusterKey(device) })
                .Where(entry => entry.Key != null)
                .GroupBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.Select(entry => entry.Device).ToList())
                .ToList();
            var warnings = new List<string>();
            foreach (var cluster in clusters.Where(group => group.Count > 2))
            {
                var sample = cluster[0];
                var addresses = cluster
                    .SelectMany(device => new[] { device.Address }
                        .Concat(device.ManagementAddressAliases ?? new List<string>()))
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var message =
                    $"vIST VLAN {sample.VirtualIstVlanId}, I-SID {sample.VirtualIstIsid}: "
                    + $"{cluster.Count} discovered device records ({string.Join(", ", addresses)}). "
                    + "A vIST cluster may contain only two physical members.";
                warnings.Add(message);
                SnmpTopologyDiscoveryService.AppendRelatedLog("vist-warning", message);
            }

            // The same physical member can be reached through a topology/vIST IP and
            // through its LLDP management address. Collapse such aliases by sysName,
            // retaining the LLDP management address selected by discovery.
            foreach (var cluster in clusters)
            {
                foreach (var aliases in cluster
                    .Where(device => !string.IsNullOrWhiteSpace(device.Name))
                    .GroupBy(device => device.Name, StringComparer.OrdinalIgnoreCase)
                    .Where(group => group.Count() > 1)
                    .Select(group => group.ToList()))
                {
                    var canonical = aliases
                        .OrderByDescending(device => device.ManagementAddressAliases?.Count > 0)
                        .ThenByDescending(device => device.SnmpReadable)
                        .ThenByDescending(device => device.LldpLinks?.Count ?? 0)
                        .First();
                    var obsolete = aliases.Where(device => device != canonical).ToList();
                    var obsoleteAddresses = obsolete
                        .SelectMany(device => new[] { device.Address }
                            .Concat(device.ManagementAddressAliases ?? new List<string>()))
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    foreach (var device in discoveredDevices)
                    {
                        foreach (var link in device.LldpLinks ?? new List<SnmpNeighborLink>())
                            if (!string.IsNullOrWhiteSpace(link.Address)
                                && obsoleteAddresses.Contains(link.Address))
                                link.Address = canonical.Address;
                        if (device.LldpNeighborAddresses != null)
                            device.LldpNeighborAddresses = device.LldpNeighborAddresses
                                .Select(address => obsoleteAddresses.Contains(address)
                                    ? canonical.Address
                                    : address)
                                .Where(address => !string.IsNullOrWhiteSpace(address))
                                .Distinct(StringComparer.OrdinalIgnoreCase)
                                .ToList();
                    }
                    foreach (var duplicate in obsolete)
                        discoveredDevices.Remove(duplicate);
                    SnmpTopologyDiscoveryService.AppendRelatedLog(
                        "vist-alias",
                        $"Collapsed duplicate vIST member {canonical.Name}. Management={canonical.Address}; Aliases={string.Join(",", obsoleteAddresses)}"
                    );
                }
            }
            return warnings.Count == 0
                ? null
                : string.Join(Environment.NewLine + Environment.NewLine, warnings)
                    + Environment.NewLine + Environment.NewLine
                    + "LLDP management addresses were preferred and duplicate address records were consolidated.";
        }

        void Draw(bool preservePositions = false)
        {
            SyncCurrentCustomHiddenNodes();
            // Decide this before the first visual is created. Previously the large-topology
            // mode depended on linkVisuals.Count, so hundreds of animated shadows were
            // created first and only removed after the UI had already stalled.
            optimizedTopologyRendering = ShouldUseOptimizedTopologyRendering();
            TopologyCanvas.Children.Clear();
            nodeVisuals.Clear();
            collapsedGroupVisuals.Clear();
            if (!preservePositions)
                collapsedGroupPositions.Clear();
            linkVisuals.Clear();
            mltVisuals.Clear();
            parallelLinkCounts.Clear();
            pollingIndicators.Clear();
            pollingHalos.Clear();
            pollingSymbols.Clear();
            pollingSymbolTexts.Clear();
            pollingLabels.Clear();
            pollingLabelTexts.Clear();
            pollingTooltipDots.Clear();
            pollingTooltipTexts.Clear();
            pollingHeaderBadges.Clear();
            pollingHeaderBadgeTexts.Clear();
            pollingTooltipDetails.Clear();
            if (items.Count == 0)
            {
                AddText("Enter a discovery target and select Discover.", 40, 40, 18);
                UpdateLinkLegend();
                UpdateLinkStatusButton();
                UpdateTopologyMiniMapViewport();
                return;
            }
            var width = Math.Max(1100, ActualWidth - 70);
            if (!preservePositions)
                ApplyAutomaticLayout(width);
            var drawn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            foreach (var link in item.Links)
            {
                var neighbor = FindNeighbor(link);
                DrawDiscoveredLink(
                    item,
                    neighbor,
                    drawn,
                    link.LocalPort,
                    link.RemotePort,
                    link.MltName,
                    link.MltId,
                    link.Speed,
                    link.Duplex,
                    link.AdminStatus,
                    link.OperationalStatus,
                    link.AutoSenseStatus,
                    link.PoeStatus,
                    link.LinkTechnology,
                    link.DiscoverySource,
                    link.TunnelName,
                    link.TunnelType,
                    link.TunnelVlan,
                    link.TunnelMtu,
                    link.TunnelIpsec
                );
            }
            BuildMltIndicators();
            UpdatePolledLinkVisuals();
            // The saved device filters are restored before Draw is called. Do not
            // create WPF node visuals for filtered devices only to hide them again
            // afterwards. The complete model remains in items, so filters can be
            // changed later and complete exports still retain every device.
            var renderedItems = items.Where(IsDeviceTypeVisible).ToList();
            foreach (var item in renderedItems)
                DrawNode(item);
            ApplyManualGroupCollapse();
            ApplyNodeGrouping();
            ApplyDeviceTypeFilter();
            TopologyCanvas.Width = Math.Max(
                width,
                renderedItems.Count > 0 ? renderedItems.Max(x => x.X) + 240 : width);
            TopologyCanvas.Height = Math.Max(
                650,
                renderedItems.Count > 0 ? renderedItems.Max(x => x.Y) + 140 : 650);
            if (LargeTopologyMode())
            {
                // Hundreds of independent bitmap effects keep WPF's composition
                // thread busy even when link animations are disabled.
                foreach (var element in TopologyCanvas.Children.OfType<UIElement>())
                    element.Effect = null;
            }
            UpdateAdaptiveDetailVisibility();
            UpdateLinkLegend();
            UpdateLinkStatusButton();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                RefreshTopologyMiniMapSnapshot();
                UpdateTopologyMiniMapViewport();
            }), DispatcherPriority.Loaded);
        }

        string SelectedLayout() =>
            !string.IsNullOrWhiteSpace(branchLayoutOverride)
                ? branchLayoutOverride
                : ((LayoutBox.SelectedItem as ComboBoxItem)?.Tag?.ToString()) ?? "Force";

        string SelectedNodeStyle() =>
            ((NodeStyleBox.SelectedItem as ComboBoxItem)?.Tag?.ToString()) ?? "O";

        string NodeLabel(TopologyItem item) =>
            NodeLabelToggle?.IsChecked == true
                ? item.Name
                : (!string.IsNullOrWhiteSpace(item.Host) ? item.Host : item.Name);

        Size NodeSize() =>
            SelectedNodeStyle() switch
            {
                "A" => new Size(190, 76),
                "B" => new Size(190, 92),
                "C" => new Size(190, 62),
                "D" => new Size(210, 86),
                "E" => new Size(150, 104),
                "F" => new Size(112, 82),
                "G" => new Size(210, 88),
                "H" => new Size(116, 116),
                "I" => new Size(190, 76),
                "J" => new Size(160, 56),
                "K" => new Size(144, 110),
                "L" => new Size(124, 116),
                "M" => new Size(220, 82),
                "N" => new Size(200, 92),
                "O" => new Size(132, 46),
                _ => new Size(132, 46),
            };

        Size NodeSize(TopologyItem item) =>
            SelectedNodeStyle() == "O" && !IsSwitchNode(item)
                ? (string.Equals(ActionNode(item).DeviceIconKind, "Firewall", StringComparison.OrdinalIgnoreCase) ? new Size(132, 46) : new Size(82, 60))
                : NodeSize();

        Rect NodeBounds(TopologyItem item)
        {
            var size = NodeSize(item);
            return new Rect(item.X, item.Y, size.Width, size.Height);
        }

        Rect ConnectionRect(TopologyItem item)
        {
            var size = NodeSize(item);
            if (SelectedNodeStyle() != "O")
                return NodeBounds(item);
            if (IsSwitchNode(item))
                return new Rect(item.X, item.Y + 19, size.Width, 27);
            if (string.Equals(ActionNode(item).DeviceIconKind, "Firewall", StringComparison.OrdinalIgnoreCase))
                return new Rect(item.X, item.Y + 19, 132, 27);
            return new Rect(item.X + (size.Width - 38) / 2, item.Y + 19, 38, 38);
        }

        string DeviceFaceplateCode(TopologyItem item)
        {
            var actionNode = ActionNode(item);
            var type = string.Join(
                    " ",
                    item.Name ?? "",
                    item.Type ?? "",
                    item.Software ?? "",
                    item.LldpCapabilities ?? "",
                    actionNode.SwitchType ?? "",
                    actionNode.SoftwareVersion ?? ""
                )
                .ToUpperInvariant();
            var kind = TopologyDeviceIconKind(item).ToUpperInvariant();
            if (
                type.Contains("ETHERNET ROUTING")
                || System.Text.RegularExpressions.Regex.IsMatch(
                    type,
                    @"(^|[^A-Z0-9])ERS[- ]?(3[5-6][0-9]{2}|4[5-9][0-9]{2}|5[5-6][0-9]{2})([^A-Z0-9]|$)"
                )
            )
                return "ERS";
            if (
                type.Contains("FABRICENGINE")
                || type.Contains("FABRIC ENGINE")
                || type.Contains("VOSS")
                || System.Text.RegularExpressions.Regex.IsMatch(
                    type,
                    @"(^|[^A-Z0-9])(VSP[- ]?)?(4900|5320|5420|5520|5720|7400|7520|7720)([^A-Z0-9]|$)"
                )
            )
                return "FE";
            if (
                type.Contains("SWITCHENGINE")
                || type.Contains("SWITCH ENGINE")
                || type.Contains("EXOS")
                || type.Contains("SUMMIT")
                || new[]
                {
                    "X435",
                    "X440",
                    "X450",
                    "X460",
                    "X465",
                    "X590",
                    "X620",
                    "X690",
                    "X695",
                    "X770",
                    "X870",
                }.Any(type.Contains)
            )
                return "SE";
            if (kind.Contains("SWITCH") || type.Contains("SWITCH"))
                return "SW";
            if (kind.Contains("ACCESSPOINT"))
                return "AP";
            if (kind.Contains("FIREWALL"))
                return "FW";
            if (kind.Contains("SERVER"))
                return "SRV";
            if (kind.Contains("PHONE"))
                return "TEL";
            return "DEV";
        }

        bool IsSwitchNode(TopologyItem item)
        {
            return string.Equals(TopologyDeviceIconKind(item), "Switch", StringComparison.OrdinalIgnoreCase);
        }

        bool LooksLikeSwitch(TopologyItem item)
        {
            if (item == null)
                return false;
            if (LooksLikeAccessPoint(item))
                return false;

            var value = string.Join(
                    " ",
                    item.Name ?? "",
                    item.Type ?? "",
                    item.Software ?? "",
                    item.LldpCapabilities ?? ""
                )
                .ToUpperInvariant();
            return (value.Contains("BRIDGE") && value.Contains("ROUTER"))
                || value.Contains("SWITCH")
                || value.Contains("FABRICENGINE")
                || value.Contains("FABRIC ENGINE")
                || value.Contains("SWITCHENGINE")
                || value.Contains("SWITCH ENGINE")
                || value.Contains("SUMMIT")
                || value.Contains("ETHERNET ROUTING")
                || value.Contains("VOSS")
                || value.Contains("EXOS")
                || value.Contains("LANCOM GS-")
                || System.Text.RegularExpressions.Regex.IsMatch(value, @"(^|[^A-Z0-9])GS[- ]?[0-9]{3,6}([^A-Z0-9]|$)")
                || System.Text.RegularExpressions.Regex.IsMatch(
                    value,
                    @"(^|[^A-Z0-9])(ERS|VSP|5320|5420|5520|5720|7520|7720|X435|X440|X450|X460|X465|X590|X620|X690|X695|X770|X870)([^A-Z0-9]|$)"
                );
        }

        bool IsFabricEngineOrVossNode(TopologyItem item)
        {
            if (item == null) return false;
            var actionNode = ActionNode(item);
            var value = string.Join(
                " ",
                item.Name ?? "",
                item.Type ?? "",
                item.Software ?? "",
                actionNode?.SwitchType ?? "",
                actionNode?.SoftwareVersion ?? "")
                .ToUpperInvariant();
            return value.Contains("FABRICENGINE")
                || value.Contains("FABRIC ENGINE")
                || value.Contains("VOSS")
                || System.Text.RegularExpressions.Regex.IsMatch(
                    value,
                    @"(^|[^A-Z0-9])VSP[- ]?[0-9A-Z-]+([^A-Z0-9]|$)");
        }

        TopologyItem FindNeighbor(SnmpNeighborLink link)
        {
            if (link == null) return null;
            if (!string.IsNullOrWhiteSpace(link.Address))
            {
                var byAddress = items.FirstOrDefault(x =>
                    string.Equals(x.Host, link.Address, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(x.FabricExtendSourceAddress, link.Address, StringComparison.OrdinalIgnoreCase));
                if (byAddress != null) return byAddress;
            }
            if (!string.IsNullOrWhiteSpace(link.ChassisId))
            {
                var byChassis = items.FirstOrDefault(x =>
                    !string.IsNullOrWhiteSpace(x.LldpChassisId)
                    && LldpNeighborIdentity.ChassisIdsCompatible(
                        x.LldpChassisId, link.ChassisId, x.Name, link.Name));
                if (byChassis != null) return byChassis;
            }
            return items.FirstOrDefault(x =>
                (string.Equals(x.Name, link.Name, StringComparison.OrdinalIgnoreCase)
                    || x.Name.StartsWith((link.Name ?? "") + ".", StringComparison.OrdinalIgnoreCase))
                && LldpNeighborIdentity.ChassisIdsCompatible(
                    x.LldpChassisId, link.ChassisId, x.Name, link.Name));
        }

        Dictionary<TopologyItem, List<TopologyItem>> Adjacency()
        {
            var map = items.ToDictionary(x => x, x => new List<TopologyItem>());
            foreach (var item in items)
            foreach (var link in item.Links)
            {
                var neighbor = FindNeighbor(link);
                if (neighbor == null || neighbor == item)
                    continue;
                if (!map[item].Contains(neighbor))
                    map[item].Add(neighbor);
                if (!map[neighbor].Contains(item))
                    map[neighbor].Add(item);
            }
            return map;
        }

        void ApplyAutomaticLayout(double width)
        {
            if (items.Count == 0)
                return;
            var layout = SelectedLayout();
            var nodeSizes = items.ToDictionary(item => item, NodeSize);
            ApplyAutomaticLayoutCore(width, layout, nodeSizes, CancellationToken.None);
            StatusText.Text =
                "Layout: "
                + ((LayoutBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Automatic");
        }

        void ApplyAutomaticLayoutCore(
            double width,
            string layout,
            IReadOnlyDictionary<TopologyItem, Size> nodeSizes,
            CancellationToken cancellationToken)
        {
            if (items.Count == 0)
                return;
            var map = Adjacency();
            switch (layout)
            {
                case "Orthogonal":
                    LayoutOrthogonal(width, map);
                    break;
                case "Radial":
                    LayoutRadial(width, map);
                    break;
                case "Tree":
                    LayoutTree(width, map);
                    break;
                case "Matrix":
                    LayoutMatrix(width, map);
                    break;
                default:
                    LayoutForce(width, map, nodeSizes, cancellationToken);
                    break;
            }
            ReduceEdgesThroughNodes(map, nodeSizes, cancellationToken);
            CenterLayoutHorizontally(width, nodeSizes);
        }

        void CenterLayoutHorizontally(double width, IReadOnlyDictionary<TopologyItem, Size> nodeSizes)
        {
            if (items.Count == 0)
                return;
            var minX = items.Min(item => item.X);
            var maxX = items.Max(item => item.X + nodeSizes[item].Width);
            var contentWidth = Math.Max(1, maxX - minX);
            var desiredLeft = Math.Max(30, (width - contentWidth) / 2);
            var shift = desiredLeft - minX;
            if (Math.Abs(shift) < .5)
                return;
            foreach (var item in items)
                item.X += shift;
        }

        void LayoutForce(
            double width,
            Dictionary<TopologyItem, List<TopologyItem>> map,
            IReadOnlyDictionary<TopologyItem, Size> nodeSizes,
            CancellationToken cancellationToken)
        {
            var totalCount = items.Count;
            // Large discoveries are commonly dominated by APs, phones and other
            // one-link endpoints. Letting every leaf participate in the spring
            // model pulls the real switch backbone into a dense knot. Settle the
            // backbone first; its leaves are placed around the outside afterwards.
            var forceItems = items.Where(item => map[item].Count > 1).ToList();
            if (forceItems.Count < 2)
                forceItems = items.ToList();
            var count = forceItems.Count;
            // Grow large maps in both dimensions. Growing only the height made
            // overview layouts collapse into a narrow strip on the left.
            var viewportAspect = TopologyScrollViewer.ViewportWidth > 200
                && TopologyScrollViewer.ViewportHeight > 150
                    ? TopologyScrollViewer.ViewportWidth / TopologyScrollViewer.ViewportHeight
                    : width / 700d;
            // Shape the drawing like the actual topology viewport. Zoom-to-fit
            // can then use both dimensions instead of leaving a wide window with
            // an unnecessarily tall or narrow graph.
            var targetAspect = Math.Max(1.25, Math.Min(2.75, viewportAspect));
            var requiredArea = Math.Max(
                1100d * 700d,
                Math.Max(count * 320d * 190d, totalCount * 180d * 90d));
            var areaWidth = Math.Max(900, Math.Sqrt(requiredArea * targetAspect));
            var areaHeight = Math.Max(650, areaWidth / targetAspect);
            var cx = areaWidth / 2 + 30;
            var cy = areaHeight / 2 + 30;
            const double goldenAngle = 2.399963229728653;

            // Repeated sysLocation values act as soft geographic anchors. They
            // improve visual grouping without replacing the physical topology
            // represented by LLDP/SONMP/CDP links.
            var locationGroups = forceItems
                .Select(item => new { Item = item, Key = LayoutLocationKey(item.Location) })
                .Where(entry => entry.Key != null)
                .GroupBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.Select(entry => entry.Item).ToList())
                .Where(group => group.Count > 1)
                .OrderByDescending(group => group.Count)
                .ToList();
            var locationAnchors = new Dictionary<TopologyItem, Point>();
            var anchoredItems = new HashSet<TopologyItem>();
            for (var groupIndex = 0; groupIndex < locationGroups.Count; groupIndex++)
            {
                var group = locationGroups[groupIndex];
                var anchorAngle = groupIndex * goldenAngle;
                var anchorRadius = locationGroups.Count <= 1
                    ? 0
                    : Math.Sqrt((groupIndex + .5) / locationGroups.Count) * .32;
                var anchor = new Point(
                    cx + Math.Cos(anchorAngle) * areaWidth * anchorRadius,
                    cy + Math.Sin(anchorAngle) * areaHeight * anchorRadius
                );
                var memberRadius = Math.Min(190, 55 + Math.Sqrt(group.Count) * 22);
                for (var memberIndex = 0; memberIndex < group.Count; memberIndex++)
                {
                    var item = group[memberIndex];
                    var memberAngle = 2 * Math.PI * memberIndex / Math.Max(1, group.Count);
                    item.X = anchor.X + Math.Cos(memberAngle) * memberRadius - 95;
                    item.Y = anchor.Y + Math.Sin(memberAngle) * memberRadius - 38;
                    locationAnchors[item] = anchor;
                    anchoredItems.Add(item);
                }
            }

            var unanchored = forceItems.Where(item => !anchoredItems.Contains(item)).ToList();
            for (var i = 0; i < unanchored.Count; i++)
            {
                var angle = i * goldenAngle;
                var radius = Math.Sqrt((i + .5) / Math.Max(1d, unanchored.Count)) * .43;
                unanchored[i].X = cx + Math.Cos(angle) * areaWidth * radius - 95;
                unanchored[i].Y = cy + Math.Sin(angle) * areaHeight * radius - 38;
            }
            var ideal = Math.Max(230, Math.Sqrt(areaWidth * areaHeight / Math.Max(1, count)));
            // A full force pass is O(n^2). Large discoveries can contain hundreds
            // of LLDP-only endpoints, so use fewer settling passes as the graph
            // grows. This preserves the force-directed character without doing
            // tens of millions of calculations on every redraw.
            var forceIterations = count <= 40 ? 150 : count <= 90 ? 125 : count <= 180 ? 85 : count <= 350 ? 52 : 30;
            for (var iteration = 0; iteration < forceIterations; iteration++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var forces = forceItems.ToDictionary(x => x, x => new Vector());
                for (var i = 0; i < count; i++)
                for (var j = i + 1; j < count; j++)
                {
                    var a = forceItems[i];
                    var b = forceItems[j];
                    var dx = (a.X - b.X);
                    var dy = (a.Y - b.Y);
                    var distance = Math.Max(20, Math.Sqrt(dx * dx + dy * dy));
                    var force = ideal * ideal / distance;
                    var vector = new Vector(dx / distance * force, dy / distance * force);
                    forces[a] += vector;
                    forces[b] -= vector;
                }
                foreach (var a in forceItems)
                foreach (
                    var b in map[a]
                        .Where(x =>
                            forces.ContainsKey(x)
                            && string.Compare(a.Name, x.Name, StringComparison.OrdinalIgnoreCase) < 0
                        )
                )
                {
                    var dx = b.X - a.X;
                    var dy = b.Y - a.Y;
                    var distance = Math.Max(20, Math.Sqrt(dx * dx + dy * dy));
                    var force = distance * distance / ideal;
                    var vector = new Vector(dx / distance * force, dy / distance * force);
                    forces[a] += vector;
                    forces[b] -= vector;
                }
                foreach (var pair in locationAnchors)
                {
                    var size = nodeSizes[pair.Key];
                    var dx = pair.Value.X - (pair.Key.X + size.Width / 2);
                    var dy = pair.Value.Y - (pair.Key.Y + size.Height / 2);
                    forces[pair.Key] += new Vector(dx * .45, dy * .45);
                }
                var temperature = Math.Max(2, 28 * (1 - iteration / (double)forceIterations));
                foreach (var item in forceItems)
                {
                    var f = forces[item];
                    var magnitude = Math.Max(1, f.Length);
                    item.X = Math.Max(
                        25,
                        Math.Min(
                            areaWidth - 215,
                            item.X + f.X / magnitude * Math.Min(temperature, magnitude * .02)
                        )
                    );
                    item.Y = Math.Max(
                        30,
                        Math.Min(
                            areaHeight - 110,
                            item.Y + f.Y / magnitude * Math.Min(temperature, magnitude * .02)
                        )
                    );
                }
            }

            ReduceEdgeCrossings(map, nodeSizes, cancellationToken, coreOnly: forceItems.Count < totalCount);
            ArrangeLeafNodes(map, nodeSizes);

            // The force model treats nodes as points. Run a final collision pass
            // using their real visual dimensions so switch faceplates, captions
            // and port labels retain a readable gap in the default layout.
            count = totalCount;
            var collisionPasses = count <= 40 ? 40 : count <= 120 ? 24 : count <= 250 ? 14 : count <= 500 ? 8 : 4;
            for (var pass = 0; pass < collisionPasses; pass++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var moved = false;
                for (var i = 0; i < count; i++)
                for (var j = i + 1; j < count; j++)
                {
                    var a = items[i];
                    var b = items[j];
                    var aSize = nodeSizes[a];
                    var bSize = nodeSizes[b];
                    var acx = a.X + aSize.Width / 2;
                    var acy = a.Y + aSize.Height / 2;
                    var bcx = b.X + bSize.Width / 2;
                    var bcy = b.Y + bSize.Height / 2;
                    var dx = bcx - acx;
                    var dy = bcy - acy;
                    // Parallel links can carry several local/remote port labels.
                    // Reserve enough whitespace for those labels instead of only
                    // preventing the node bodies themselves from overlapping.
                    var requiredX = (aSize.Width + bSize.Width) / 2 + 110;
                    var requiredY = (aSize.Height + bSize.Height) / 2 + 76;
                    var overlapX = requiredX - Math.Abs(dx);
                    var overlapY = requiredY - Math.Abs(dy);
                    if (overlapX <= 0 || overlapY <= 0)
                        continue;

                    moved = true;
                    if (overlapX < overlapY)
                    {
                        var shift = overlapX / 2 + 1;
                        var direction = dx >= 0 ? 1 : -1;
                        a.X -= direction * shift;
                        b.X += direction * shift;
                    }
                    else
                    {
                        var shift = overlapY / 2 + 1;
                        var direction = dy >= 0 ? 1 : -1;
                        a.Y -= direction * shift;
                        b.Y += direction * shift;
                    }
                }
                if (!moved)
                    break;
            }

            var minX = items.Min(x => x.X);
            var minY = items.Min(x => x.Y);
            if (minX < 30 || minY < 30)
            {
                var shiftX = minX < 30 ? 30 - minX : 0;
                var shiftY = minY < 30 ? 30 - minY : 0;
                foreach (var item in items)
                {
                    item.X += shiftX;
                    item.Y += shiftY;
                }
            }
        }

        void ReduceEdgeCrossings(
            Dictionary<TopologyItem, List<TopologyItem>> map,
            IReadOnlyDictionary<TopologyItem, Size> nodeSizes,
            CancellationToken cancellationToken,
            bool coreOnly = false)
        {
            var order = items
                .Select((item, index) => new { item, index })
                .ToDictionary(entry => entry.item, entry => entry.index);
            var edges = map
                .SelectMany(pair => pair.Value
                    .Where(neighbor =>
                        order[pair.Key] < order[neighbor]
                        && (!coreOnly || (map[pair.Key].Count > 1 && map[neighbor].Count > 1)))
                    .Select(neighbor => (A: pair.Key, B: neighbor)))
                .ToList();
            // Exact crossing evaluation is intentionally limited to medium-sized
            // maps. Very large maps still receive the leaf-aware placement below,
            // while avoiding an expensive edge-pair pass on the UI thread.
            if (edges.Count > 700)
                return;
            var movable = items
                .Where(item => map[item].Count > 1)
                .OrderByDescending(item => map[item].Count)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .Take(90)
                .ToList();
            if (edges.Count < 2 || movable.Count < 2)
                return;

            var crossingsBefore = CountEdgeCrossings(edges, edges, nodeSizes);
            var acceptedSwaps = 0;
            var crossingPasses = edges.Count <= 160 ? 5 : edges.Count <= 350 ? 3 : 2;
            for (var pass = 0; pass < crossingPasses; pass++)
            {
                var improved = false;
                for (var first = 0; first < movable.Count; first++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var a = movable[first];
                    for (var second = first + 1; second < movable.Count; second++)
                    {
                        var b = movable[second];
                        var lowerDegree = Math.Min(map[a].Count, map[b].Count);
                        if (Math.Abs(map[a].Count - map[b].Count) > Math.Max(2, lowerDegree / 2))
                            continue;
                        var affected = edges
                            .Where(edge => edge.A == a || edge.B == a || edge.A == b || edge.B == b)
                            .ToList();
                        var before = CountEdgeCrossings(affected, edges, nodeSizes);
                        var aCenter = NodeCenter(a, nodeSizes);
                        var bCenter = NodeCenter(b, nodeSizes);
                        a.X = bCenter.X - nodeSizes[a].Width / 2;
                        a.Y = bCenter.Y - nodeSizes[a].Height / 2;
                        b.X = aCenter.X - nodeSizes[b].Width / 2;
                        b.Y = aCenter.Y - nodeSizes[b].Height / 2;
                        var after = CountEdgeCrossings(affected, edges, nodeSizes);
                        if (after < before)
                        {
                            improved = true;
                            acceptedSwaps++;
                        }
                        else
                        {
                            a.X = aCenter.X - nodeSizes[a].Width / 2;
                            a.Y = aCenter.Y - nodeSizes[a].Height / 2;
                            b.X = bCenter.X - nodeSizes[b].Width / 2;
                            b.Y = bCenter.Y - nodeSizes[b].Height / 2;
                        }
                    }
                }
                if (!improved)
                    break;
            }
            var crossingsAfter = CountEdgeCrossings(edges, edges, nodeSizes);
            SnmpTopologyDiscoveryService.AppendRelatedLog(
                "layout-crossings",
                $"Crossing reduction completed. Edges={edges.Count}; Before={crossingsBefore / 2}; After={crossingsAfter / 2}; Swaps={acceptedSwaps}."
            );
        }

        void ArrangeLeafNodes(
            Dictionary<TopologyItem, List<TopologyItem>> map,
            IReadOnlyDictionary<TopologyItem, Size> nodeSizes)
        {
            var core = items.Where(item => map[item].Count > 1).ToList();
            if (core.Count == 0)
                return;
            var coreCenter = new Point(
                core.Average(item => NodeCenter(item, nodeSizes).X),
                core.Average(item => NodeCenter(item, nodeSizes).Y));
            var parents = core
                .Select(parent => new
                {
                    Parent = parent,
                    Leaves = map[parent]
                        .Where(neighbor => map[neighbor].Count == 1)
                        .OrderBy(neighbor => neighbor.Name, StringComparer.OrdinalIgnoreCase)
                        .ToList(),
                })
                .Where(entry => entry.Leaves.Count > 0)
                .OrderBy(entry => Math.Atan2(
                    NodeCenter(entry.Parent, nodeSizes).Y - coreCenter.Y,
                    NodeCenter(entry.Parent, nodeSizes).X - coreCenter.X))
                .ToList();

            for (var parentIndex = 0; parentIndex < parents.Count; parentIndex++)
            {
                var parent = parents[parentIndex].Parent;
                var leaves = parents[parentIndex].Leaves;
                var parentCenter = NodeCenter(parent, nodeSizes);
                var dx = parentCenter.X - coreCenter.X;
                var dy = parentCenter.Y - coreCenter.Y;
                var outwardAngle = Math.Abs(dx) + Math.Abs(dy) < 1
                    ? parentIndex * 2 * Math.PI / Math.Max(1, parents.Count)
                    : Math.Atan2(dy, dx);
                var placed = 0;
                var ring = 0;
                while (placed < leaves.Count)
                {
                    var radius = 175 + ring * 125;
                    const double arc = 2.25;
                    var capacity = Math.Max(3, (int)Math.Floor(radius * arc / 105));
                    var count = Math.Min(capacity, leaves.Count - placed);
                    for (var index = 0; index < count; index++)
                    {
                        var leaf = leaves[placed + index];
                        var offset = count == 1
                            ? 0
                            : -arc / 2 + arc * index / (count - 1d);
                        var angle = outwardAngle + offset;
                        var size = nodeSizes[leaf];
                        leaf.X = parentCenter.X + Math.Cos(angle) * radius - size.Width / 2;
                        leaf.Y = parentCenter.Y + Math.Sin(angle) * radius - size.Height / 2;
                    }
                    placed += count;
                    ring++;
                }
            }
        }

        void ReduceEdgesThroughNodes(
            Dictionary<TopologyItem, List<TopologyItem>> map,
            IReadOnlyDictionary<TopologyItem, Size> nodeSizes,
            CancellationToken cancellationToken)
        {
            var order = items
                .Select((item, index) => new { item, index })
                .ToDictionary(entry => entry.item, entry => entry.index);
            var edges = map
                .SelectMany(pair => pair.Value
                    .Where(neighbor => order[pair.Key] < order[neighbor])
                    .Select(neighbor => (A: pair.Key, B: neighbor)))
                .ToList();
            if (edges.Count == 0 || items.Count < 3)
                return;

            var before = CountEdgeNodeObstructions(edges, nodeSizes);
            if (before == 0)
                return;

            // Straight topology links are easiest to follow when they do not run
            // through an unrelated device. Move only actual blockers and score
            // both sides of the link so dense maps can choose the freer side.
            var passes = items.Count <= 120 ? 4 : items.Count <= 350 ? 3 : 2;
            var movedNodes = 0;
            for (var pass = 0; pass < passes; pass++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var improved = false;
                var blockers = items
                    .Select(item => new
                    {
                        Item = item,
                        Count = CountObstructionsForNode(item, item.X, item.Y, edges, nodeSizes),
                    })
                    .Where(entry => entry.Count > 0)
                    .OrderByDescending(entry => entry.Count)
                    .ThenByDescending(entry => map[entry.Item].Count)
                    .Take(items.Count <= 350 ? 180 : 100)
                    .ToList();

                foreach (var blocker in blockers)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var item = blocker.Item;
                    var originalX = item.X;
                    var originalY = item.Y;
                    var bestX = originalX;
                    var bestY = originalY;
                    var bestScore = EdgeNodePlacementScore(item, originalX, originalY, edges, nodeSizes);
                    var size = nodeSizes[item];
                    var step = Math.Max(65, Math.Max(size.Width, size.Height) * .62 + 24);
                    for (var ring = 1; ring <= 2; ring++)
                    for (var direction = 0; direction < 12; direction++)
                    {
                        var angle = direction * Math.PI / 6;
                        var candidateX = Math.Max(25, originalX + Math.Cos(angle) * step * ring);
                        var candidateY = Math.Max(30, originalY + Math.Sin(angle) * step * ring);
                        var score = EdgeNodePlacementScore(item, candidateX, candidateY, edges, nodeSizes);
                        if (score + .01 >= bestScore)
                            continue;
                        bestScore = score;
                        bestX = candidateX;
                        bestY = candidateY;
                    }

                    if (Math.Abs(bestX - originalX) < .5 && Math.Abs(bestY - originalY) < .5)
                        continue;
                    item.X = bestX;
                    item.Y = bestY;
                    movedNodes++;
                    improved = true;
                }
                if (!improved)
                    break;
            }

            var after = CountEdgeNodeObstructions(edges, nodeSizes);
            SnmpTopologyDiscoveryService.AppendRelatedLog(
                "layout-edge-node-clearance",
                $"Edge/node clearance completed. Edges={edges.Count}; Before={before}; After={after}; Moves={movedNodes}."
            );
        }

        double EdgeNodePlacementScore(
            TopologyItem item,
            double candidateX,
            double candidateY,
            IReadOnlyCollection<(TopologyItem A, TopologyItem B)> edges,
            IReadOnlyDictionary<TopologyItem, Size> nodeSizes)
        {
            var obstructionCount = CountObstructionsForNode(item, candidateX, candidateY, edges, nodeSizes);
            var candidateBounds = InflatedNodeBounds(item, candidateX, candidateY, nodeSizes, 12);
            var overlapCount = items.Count(other =>
                other != item
                && candidateBounds.IntersectsWith(InflatedNodeBounds(other, other.X, other.Y, nodeSizes, 8)));
            var displacement = Math.Abs(candidateX - item.X) + Math.Abs(candidateY - item.Y);
            return obstructionCount * 10000d + overlapCount * 3000d + displacement * .05;
        }

        int CountObstructionsForNode(
            TopologyItem item,
            double candidateX,
            double candidateY,
            IReadOnlyCollection<(TopologyItem A, TopologyItem B)> edges,
            IReadOnlyDictionary<TopologyItem, Size> nodeSizes)
        {
            var count = 0;
            var itemBounds = InflatedNodeBounds(item, candidateX, candidateY, nodeSizes, 14);
            var itemCenter = new Point(
                candidateX + nodeSizes[item].Width / 2,
                candidateY + nodeSizes[item].Height / 2);
            foreach (var edge in edges)
            {
                if (edge.A != item && edge.B != item)
                {
                    if (SegmentIntersectsRect(
                        NodeCenter(edge.A, nodeSizes),
                        NodeCenter(edge.B, nodeSizes),
                        itemBounds))
                        count++;
                    continue;
                }

                var otherEndpoint = edge.A == item ? edge.B : edge.A;
                var otherCenter = NodeCenter(otherEndpoint, nodeSizes);
                foreach (var other in items)
                {
                    if (other == item || other == otherEndpoint)
                        continue;
                    if (SegmentIntersectsRect(
                        itemCenter,
                        otherCenter,
                        InflatedNodeBounds(other, other.X, other.Y, nodeSizes, 14)))
                        count++;
                }
            }
            return count;
        }

        int CountEdgeNodeObstructions(
            IReadOnlyCollection<(TopologyItem A, TopologyItem B)> edges,
            IReadOnlyDictionary<TopologyItem, Size> nodeSizes)
        {
            var count = 0;
            foreach (var edge in edges)
            {
                var start = NodeCenter(edge.A, nodeSizes);
                var end = NodeCenter(edge.B, nodeSizes);
                foreach (var item in items)
                {
                    if (item == edge.A || item == edge.B)
                        continue;
                    if (SegmentIntersectsRect(
                        start,
                        end,
                        InflatedNodeBounds(item, item.X, item.Y, nodeSizes, 14)))
                        count++;
                }
            }
            return count;
        }

        static Rect InflatedNodeBounds(
            TopologyItem item,
            double x,
            double y,
            IReadOnlyDictionary<TopologyItem, Size> nodeSizes,
            double padding)
        {
            var size = nodeSizes[item];
            return new Rect(
                x - padding,
                y - padding,
                size.Width + padding * 2,
                size.Height + padding * 2);
        }

        static bool SegmentIntersectsRect(Point start, Point end, Rect rect)
        {
            if (rect.Contains(start) || rect.Contains(end))
                return true;
            var dx = end.X - start.X;
            var dy = end.Y - start.Y;
            var t0 = 0d;
            var t1 = 1d;

            static bool Clip(double p, double q, ref double minimum, ref double maximum)
            {
                if (Math.Abs(p) < .000001)
                    return q >= 0;
                var ratio = q / p;
                if (p < 0)
                {
                    if (ratio > maximum)
                        return false;
                    if (ratio > minimum)
                        minimum = ratio;
                }
                else
                {
                    if (ratio < minimum)
                        return false;
                    if (ratio < maximum)
                        maximum = ratio;
                }
                return true;
            }

            return Clip(-dx, start.X - rect.Left, ref t0, ref t1)
                && Clip(dx, rect.Right - start.X, ref t0, ref t1)
                && Clip(-dy, start.Y - rect.Top, ref t0, ref t1)
                && Clip(dy, rect.Bottom - start.Y, ref t0, ref t1)
                && t1 >= t0;
        }

        static Point NodeCenter(
            TopologyItem item,
            IReadOnlyDictionary<TopologyItem, Size> nodeSizes) =>
            new(item.X + nodeSizes[item].Width / 2, item.Y + nodeSizes[item].Height / 2);

        static int CountEdgeCrossings(
            IReadOnlyCollection<(TopologyItem A, TopologyItem B)> candidates,
            IReadOnlyCollection<(TopologyItem A, TopologyItem B)> edges,
            IReadOnlyDictionary<TopologyItem, Size> nodeSizes)
        {
            var count = 0;
            foreach (var first in candidates)
            foreach (var second in edges)
            {
                if (first.A == second.A || first.A == second.B
                    || first.B == second.A || first.B == second.B)
                    continue;
                if (SegmentsCross(
                    NodeCenter(first.A, nodeSizes),
                    NodeCenter(first.B, nodeSizes),
                    NodeCenter(second.A, nodeSizes),
                    NodeCenter(second.B, nodeSizes)))
                    count++;
            }
            return count;
        }

        static bool SegmentsCross(Point a, Point b, Point c, Point d)
        {
            static double Side(Point p, Point q, Point r) =>
                (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
            var abC = Side(a, b, c);
            var abD = Side(a, b, d);
            var cdA = Side(c, d, a);
            var cdB = Side(c, d, b);
            const double epsilon = .01;
            return ((abC > epsilon && abD < -epsilon) || (abC < -epsilon && abD > epsilon))
                && ((cdA > epsilon && cdB < -epsilon) || (cdA < -epsilon && cdB > epsilon));
        }

        static string LayoutLocationKey(string location)
        {
            if (string.IsNullOrWhiteSpace(location))
                return null;
            var normalized = string.Join(
                " ",
                location.Trim().Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
            );
            return normalized.Equals("unknown", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("not available", StringComparison.OrdinalIgnoreCase)
                || normalized == "-"
                || normalized == "\u2014"
                    ? null
                    : normalized;
        }

        List<List<TopologyItem>> Levels(Dictionary<TopologyItem, List<TopologyItem>> map)
        {
            var levels = new List<List<TopologyItem>>();
            var remaining = new HashSet<TopologyItem>(items);
            while (remaining.Count > 0)
            {
                var root = remaining
                    .OrderByDescending(x => map[x].Count)
                    .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    .First();
                var queue = new Queue<(TopologyItem Node, int Level)>();
                queue.Enqueue((root, 0));
                remaining.Remove(root);
                while (queue.Count > 0)
                {
                    var current = queue.Dequeue();
                    while (levels.Count <= current.Level)
                        levels.Add(new List<TopologyItem>());
                    levels[current.Level].Add(current.Node);
                    foreach (
                        var neighbor in map[current.Node]
                            .Where(remaining.Contains)
                            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    )
                    {
                        remaining.Remove(neighbor);
                        queue.Enqueue((neighbor, current.Level + 1));
                    }
                }
            }
            return levels;
        }

        void LayoutOrthogonal(double width, Dictionary<TopologyItem, List<TopologyItem>> map)
        {
            var levels = Levels(map);
            var columnWidth = Math.Max(240, (width - 80) / Math.Max(1, levels.Count));
            for (var column = 0; column < levels.Count; column++)
            for (var row = 0; row < levels[column].Count; row++)
            {
                levels[column][row].X = 30 + column * columnWidth;
                levels[column][row].Y = 35 + row * 125;
            }
        }

        void LayoutRadial(double width, Dictionary<TopologyItem, List<TopologyItem>> map)
        {
            var levels = Levels(map);
            var cx = Math.Max(500, width / 2) - 95;
            var cy = Math.Max(360, levels.Count * 125);
            if (levels.Count > 0 && levels[0].Count > 0)
            {
                levels[0][0].X = cx;
                levels[0][0].Y = cy;
            }
            for (var level = 1; level < levels.Count; level++)
            {
                var ring = levels[level];
                var radius = level * 190;
                for (var i = 0; i < ring.Count; i++)
                {
                    var angle = -Math.PI / 2 + 2 * Math.PI * i / ring.Count;
                    ring[i].X = cx + Math.Cos(angle) * radius;
                    ring[i].Y = cy + Math.Sin(angle) * radius;
                }
            }
        }

        void LayoutTree(double width, Dictionary<TopologyItem, List<TopologyItem>> map)
        {
            var levels = Levels(map);
            for (var level = 0; level < levels.Count; level++)
            {
                var row = levels[level];
                var spacing = Math.Max(220, (width - 80) / Math.Max(1, row.Count));
                var total = (row.Count - 1) * spacing;
                var start = Math.Max(25, (width - total) / 2 - 95);
                for (var i = 0; i < row.Count; i++)
                {
                    row[i].X = start + i * spacing;
                    row[i].Y = 35 + level * 155;
                }
            }
        }

        void LayoutMatrix(double width, Dictionary<TopologyItem, List<TopologyItem>> map)
        {
            var ordered = items
                .OrderByDescending(x => map[x].Count)
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var columns = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(ordered.Count)));
            var cellWidth = Math.Max(220, (width - 70) / columns);
            for (var i = 0; i < ordered.Count; i++)
            {
                ordered[i].X = 25 + (i % columns) * cellWidth;
                ordered[i].Y = 35 + (i / columns) * 120;
            }
        }

        void DrawDiscoveredLink(
            TopologyItem item,
            TopologyItem neighbor,
            HashSet<string> drawn,
            string localPort,
            string remotePort,
            string mltName = null,
            int? mltId = null,
            string speed = null,
            string duplex = null,
            string admin = null,
            string operational = null,
            string autoSense = null,
            string poeStatus = null,
            string technology = null,
            string discoverySource = null,
            string tunnelName = null,
            string tunnelType = null,
            int? tunnelVlan = null,
            int? tunnelMtu = null,
            bool? tunnelIpsec = null
        )
        {
            if (neighbor == null || neighbor == item)
                return;
            var reciprocalCandidates = (neighbor.Links ?? new List<SnmpNeighborLink>())
                .Where(link =>
                    (
                    (!string.IsNullOrWhiteSpace(item.Host)
                        && string.Equals(link.Address, item.Host, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(item.FabricExtendSourceAddress)
                        && string.Equals(link.Address, item.FabricExtendSourceAddress, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(item.Name)
                        && string.Equals(link.Name, item.Name, StringComparison.OrdinalIgnoreCase))
                    ))
                .ToList();
            var reciprocal = reciprocalCandidates.FirstOrDefault(link =>
                (string.Equals(technology, "FabricExtend", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(link.LinkTechnology, "FabricExtend", StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrWhiteSpace(remotePort)
                    || string.IsNullOrWhiteSpace(link.LocalPort)
                    || SameTopologyPort(link.LocalPort, remotePort))
                && (string.Equals(technology, "FabricExtend", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(link.LinkTechnology, "FabricExtend", StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrWhiteSpace(localPort)
                    || string.IsNullOrWhiteSpace(link.RemotePort)
                    || SameTopologyPort(link.RemotePort, localPort)));
            if (reciprocal == null)
            {
                // Some devices advertise the same physical port differently in
                // LLDP and CDP (for example 25 versus A1). A match in either
                // direction is enough when it identifies one reciprocal link.
                var partialMatches = reciprocalCandidates
                    .Where(link =>
                        (!string.IsNullOrWhiteSpace(remotePort)
                            && !string.IsNullOrWhiteSpace(link.LocalPort)
                            && SameTopologyPort(link.LocalPort, remotePort))
                        || (!string.IsNullOrWhiteSpace(localPort)
                            && !string.IsNullOrWhiteSpace(link.RemotePort)
                            && SameTopologyPort(link.RemotePort, localPort)))
                    .ToList();
                reciprocal = partialMatches.Count == 1
                    ? partialMatches[0]
                    : reciprocalCandidates.Count == 1
                        ? reciprocalCandidates[0]
                        : null;
            }
            if (string.Equals(technology, "FabricExtend", StringComparison.OrdinalIgnoreCase)
                && (reciprocal == null
                    || !string.Equals(reciprocal.LinkTechnology, "FabricExtend", StringComparison.OrdinalIgnoreCase)))
            {
                // Fabric Extend uses tunnel endpoint addresses instead of the
                // normal management address. On some releases only one side
                // exposes a usable source address. If there is exactly one
                // logical tunnel to this topology neighbor, it is the reciprocal
                // endpoint and its logical-interface name is the correct label.
                var logicalTunnels = (neighbor.Links ?? new List<SnmpNeighborLink>())
                    .Where(link => string.Equals(link.LinkTechnology, "FabricExtend", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                var matchingTunnel = logicalTunnels.FirstOrDefault(link =>
                    (!string.IsNullOrWhiteSpace(item.FabricExtendSourceAddress)
                        && string.Equals(link.Address, item.FabricExtendSourceAddress, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(item.Host)
                        && string.Equals(link.Address, item.Host, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(item.Name)
                        && string.Equals(link.Name, item.Name, StringComparison.OrdinalIgnoreCase)));
                reciprocal = matchingTunnel ?? (logicalTunnels.Count == 1 ? logicalTunnels[0] : reciprocal);
            }
            if (reciprocal != null)
            {
                if (string.Equals(technology, "FabricExtend", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(reciprocal.LinkTechnology, "FabricExtend", StringComparison.OrdinalIgnoreCase))
                {
                    technology = "FabricExtend";
                    localPort = string.IsNullOrWhiteSpace(tunnelName) ? localPort : tunnelName;
                    remotePort = !string.IsNullOrWhiteSpace(reciprocal.TunnelName)
                        ? reciprocal.TunnelName
                        : reciprocal.LocalPort;
                }
                else if (!string.IsNullOrWhiteSpace(reciprocal.LocalPort))
                {
                    // The far end may advertise only its numeric ifIndex as our
                    // remote-port ID. Its own IF-MIB-enriched observation has the
                    // canonical label (for example 49 -> 1/A1), which is what the
                    // topology must show at that endpoint.
                    remotePort = reciprocal.LocalPort;
                }
                bool HasFabricState(string value) =>
                    !string.IsNullOrWhiteSpace(value)
                    && (value.IndexOf("NNI", StringComparison.OrdinalIgnoreCase) >= 0
                        || value.IndexOf("IS-IS", StringComparison.OrdinalIgnoreCase) >= 0
                        || value.IndexOf("ISIS", StringComparison.OrdinalIgnoreCase) >= 0
                        || value.IndexOf("Fabric Attach", StringComparison.OrdinalIgnoreCase) >= 0
                        || value.IndexOf("FA ", StringComparison.OrdinalIgnoreCase) >= 0);
                if (string.IsNullOrWhiteSpace(autoSense)
                    || (!HasFabricState(autoSense) && HasFabricState(reciprocal.AutoSenseStatus)))
                    autoSense = reciprocal.AutoSenseStatus;
                if (
                    string.IsNullOrWhiteSpace(technology)
                    || string.Equals(technology, "LLDP", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(technology, "SONMP", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(technology, "CDP", StringComparison.OrdinalIgnoreCase)
                )
                {
                    if (
                        string.Equals(reciprocal.LinkTechnology, "FabricConnect", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(reciprocal.LinkTechnology, "FabricAttach", StringComparison.OrdinalIgnoreCase)
                    )
                        technology = reciprocal.LinkTechnology;
                }
                speed ??= reciprocal.Speed;
                duplex ??= reciprocal.Duplex;
                admin ??= reciprocal.AdminStatus;
                operational ??= reciprocal.OperationalStatus;
                poeStatus ??= reciprocal.PoeStatus;
                discoverySource = string.Join(
                    ", ",
                    (discoverySource ?? "")
                        .Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .Concat((reciprocal.DiscoverySource ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                        .Select(value => value.Trim())
                        .Where(value => value.Length > 0)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                );
            }
            var a = string.IsNullOrWhiteSpace(item.Host) ? item.Name : item.Host;
            var b = string.IsNullOrWhiteSpace(neighbor.Host) ? neighbor.Name : neighbor.Host;
            var forward = string.Compare(a, b, StringComparison.OrdinalIgnoreCase) < 0;
            var pair = forward ? a + "|" + b : b + "|" + a;
            var keyRemotePort = reciprocal != null
                && !string.Equals(technology, "FabricExtend", StringComparison.OrdinalIgnoreCase)
                ? reciprocal.LocalPort
                : remotePort;
            var ports = string.Equals(technology, "FabricExtend", StringComparison.OrdinalIgnoreCase)
                ? "FABRIC-EXTEND"
                : forward
                ? NormalizeTopologyPort(localPort) + "|" + NormalizeTopologyPort(keyRemotePort)
                : NormalizeTopologyPort(keyRemotePort) + "|" + NormalizeTopologyPort(localPort);
            var key = pair + "|" + ports;
            if (drawn.Add(key))
                DrawLink(
                    item,
                    neighbor,
                    LinkKind(item, neighbor, autoSense, technology),
                    localPort,
                    remotePort,
                    mltName,
                    mltId,
                    speed,
                    duplex,
                    admin,
                    operational,
                    autoSense,
                    poeStatus,
                    discoverySource,
                    tunnelName,
                    tunnelType,
                    tunnelVlan,
                    tunnelMtu,
                    tunnelIpsec
                );
        }

        static bool SameTopologyPort(string left, string right) =>
            string.Equals(
                NormalizeTopologyPort(left),
                NormalizeTopologyPort(right),
                StringComparison.OrdinalIgnoreCase
            );

        static string NormalizeTopologyPort(string value)
        {
            var text = (value ?? "").Trim();
            if (text.Length == 0) return "";
            var match = System.Text.RegularExpressions.Regex.Match(
                text,
                @"(?<!\d)(\d+)\s*[/.:]\s*(\d+)(?:\s*[/.:]\s*(\d+))?(?!\d)"
            );
            if (match.Success)
                return match.Groups[3].Success
                    ? $"{match.Groups[1].Value}/{match.Groups[2].Value}/{match.Groups[3].Value}"
                    : $"{match.Groups[1].Value}/{match.Groups[2].Value}";
            match = System.Text.RegularExpressions.Regex.Match(
                text,
                @"slot\s*(\d+)\D+port\s*(\d+)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase
            );
            return match.Success ? $"{match.Groups[1].Value}/{match.Groups[2].Value}" : text;
        }

        string LinkKind(TopologyItem a, TopologyItem b, string autoSense, string technology = null)
        {
            if (string.Equals(technology, "FabricExtend", StringComparison.OrdinalIgnoreCase))
                return "FabricExtend";
            if (string.Equals(technology, "FabricAttach", StringComparison.OrdinalIgnoreCase))
                return "FabricAttach";
            if (string.Equals(technology, "FabricConnect", StringComparison.OrdinalIgnoreCase))
                return "FabricConnect";
            var state = autoSense ?? "";
            if (
                state.IndexOf("FA ", StringComparison.OrdinalIgnoreCase) >= 0
                || state.IndexOf("Fabric Attach", StringComparison.OrdinalIgnoreCase)
                    >= 0
            )
                return "FabricAttach";
            if (
                state.IndexOf("NNI", StringComparison.OrdinalIgnoreCase) >= 0
                || state.IndexOf("IS-IS", StringComparison.OrdinalIgnoreCase) >= 0
                || state.IndexOf("ISIS", StringComparison.OrdinalIgnoreCase) >= 0
            )
                return "FabricConnect";
            // Device families alone do not determine the link mode. Two FabricEngine
            // devices can use an ordinary Ethernet/LLDP connection, and endpoint text
            // inherited from discovery must never turn links to firewalls or servers
            // into Fabric Connect links. Only explicit per-port state is authoritative.
            return "LLDP";
        }

        bool ShowLinkSpeeds() => LinkDisplayModeToggle?.IsChecked != true;

        int EstimatedTopologyLinkCount()
        {
            var directedLinks = items.Sum(item => item.Links?.Count ?? 0);
            return Math.Max(linkVisuals.Count, (directedLinks + 1) / 2);
        }

        int VisibleTopologyDeviceCount() => items.Count(IsDeviceTypeVisible);

        int EstimatedVisibleTopologyLinkCount()
        {
            var directedLinks = 0;
            foreach (var item in items.Where(IsDeviceTypeVisible))
            foreach (var link in item.Links ?? new List<SnmpNeighborLink>())
            {
                var neighbor = FindNeighbor(link);
                if (neighbor != null && IsDeviceTypeVisible(neighbor))
                    directedLinks++;
            }
            return (directedLinks + 1) / 2;
        }

        bool ShouldUseOptimizedTopologyRendering() =>
            VisibleTopologyDeviceCount() >= topologyLargeModeThreshold
            || EstimatedVisibleTopologyLinkCount() >= topologyLargeModeThreshold * 2;

        // Draw() refreshes this cached decision before creating any visuals. Keep
        // this lookup constant-time because it is used for every node and link.
        bool LargeTopologyMode() => optimizedTopologyRendering;

        bool AnimationsEnabled() => AnimationToggle?.IsChecked != false && !LargeTopologyMode();

        string NormalizedSpeed(string speed) =>
            string.IsNullOrWhiteSpace(speed) ? "Unknown" : speed.Trim();

        Color SpeedColor(string speed)
        {
            var value = NormalizedSpeed(speed).ToUpperInvariant();
            if (value.Contains("400 G")) return Color.FromRgb(236, 72, 153);
            if (value.Contains("200 G")) return Color.FromRgb(217, 70, 239);
            if (value.Contains("100 G")) return Color.FromRgb(168, 85, 247);
            if (value.Contains("50 G")) return Color.FromRgb(124, 58, 237);
            if (value.Contains("40 G")) return Color.FromRgb(99, 102, 241);
            if (value.Contains("25 G")) return Color.FromRgb(59, 130, 246);
            if (value.Contains("10 G")) return Color.FromRgb(6, 182, 212);
            if (value.Contains("5 G")) return Color.FromRgb(20, 184, 166);
            if (value.Contains("2.5 G")) return Color.FromRgb(16, 185, 129);
            if (value.Contains("1 G")) return Color.FromRgb(34, 197, 94);
            if (value.Contains("100 M")) return Color.FromRgb(234, 179, 8);
            if (value.Contains("10 M")) return Color.FromRgb(249, 115, 22);
            return Color.FromRgb(148, 163, 184);
        }

        Color LinkColor(string kind, string speed) =>
            ShowLinkSpeeds() ? SpeedColor(speed)
            : kind == "FabricExtend" ? Color.FromRgb(249, 115, 22)
            : kind == "FabricConnect" ? Color.FromRgb(190, 46, 255)
            : kind == "FabricAttach" ? Color.FromRgb(45, 216, 255)
            : Color.FromRgb(62, 139, 255);

        double LinkThickness(string kind) =>
            ShowLinkSpeeds() ? 4
            : kind == "FabricExtend" ? 3.5
            : kind == "FabricConnect" ? 4.5
            : 4;

        static bool LinkStatusIsDown(string admin, string operational)
        {
            static bool IsDownValue(string value) =>
                !string.IsNullOrWhiteSpace(value)
                && (value.IndexOf("down", StringComparison.OrdinalIgnoreCase) >= 0
                    || value.IndexOf("disabled", StringComparison.OrdinalIgnoreCase) >= 0
                    || value.IndexOf("inactive", StringComparison.OrdinalIgnoreCase) >= 0
                    || value.IndexOf("not active", StringComparison.OrdinalIgnoreCase) >= 0
                    || value.IndexOf("not present", StringComparison.OrdinalIgnoreCase) >= 0);
            return IsDownValue(admin) || IsDownValue(operational);
        }

        static string FormatLinkStatus(string admin, string operational)
        {
            admin = admin?.Trim();
            operational = operational?.Trim();
            if (string.IsNullOrWhiteSpace(admin))
                return string.IsNullOrWhiteSpace(operational) ? "\u2014" : operational;
            if (string.IsNullOrWhiteSpace(operational))
                return admin;

            // Logical links can repeat the administrative state as the first
            // part of their operational value ("Configured / Down").
            if (operational.Equals(admin, StringComparison.OrdinalIgnoreCase)
                || operational.StartsWith(admin + " / ", StringComparison.OrdinalIgnoreCase))
                return operational;
            return admin + " / " + operational;
        }

        static string EffectiveLinkStatus(LinkVisual visual)
        {
            return visual?.PollingDown == true
                ? "Down"
                : FormatLinkStatus(visual?.AdminStatus, visual?.OperationalStatus);
        }

        void UpdatePolledLinkVisuals(TopologyItem freshlyPolledItem = null, DateTime? polledAt = null)
        {
            var pollingEnabled = pollingToggle?.IsChecked == true;
            var changed = false;
            foreach (var visual in linkVisuals)
            {
                if (!pollingEnabled)
                    visual.DownSince = null;
                var down = pollingEnabled
                    && !visual.A.PollingExcluded
                    && !visual.B.PollingExcluded
                    && (PolledPortIsDown(visual.A, visual.LocalPort)
                        || PolledPortIsDown(visual.B, visual.RemotePort));
                var hasFreshResult = pollingEnabled && freshlyPolledItem != null
                    && (ReferenceEquals(visual.A, freshlyPolledItem) || ReferenceEquals(visual.B, freshlyPolledItem));
                if (hasFreshResult)
                {
                    var checkedAt = polledAt ?? DateTime.Now;
                    visual.LastPolled = checkedAt;
                    if (down)
                        visual.DownSince ??= checkedAt;
                    else
                    {
                        visual.LastSuccessfulPoll = checkedAt;
                        visual.DownSince = null;
                    }
                }
                if (visual.PollingDown == down)
                    continue;
                visual.PollingDown = down;
                changed = true;
                // The tooltip content is created lazily. Reset any content that may
                // still be open/cached so its next opening reflects the live poll.
                if (visual.Line != null)
                    visual.Line.ToolTip = "";
                if (visual.HitLine != null)
                    visual.HitLine.ToolTip = "";
                if (down)
                    ApplyDownLinkAppearance(visual);
                else
                    RestoreLinkAppearance(visual);
            }
            if (changed)
                UpdateLinkLegend();
        }

        bool PolledPortIsDown(TopologyItem item, string port)
        {
            if (item == null || string.IsNullOrWhiteSpace(port)
                || !polledInterfaceStates.TryGetValue(item, out var states)
                || !states.TryGetValue(port.Trim(), out var status))
                return false;
            return string.Equals(status, "Down", StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, "Lower layer down", StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, "Not present", StringComparison.OrdinalIgnoreCase);
        }

        void ApplyDownLinkAppearance(LinkVisual visual)
        {
            var color = Color.FromRgb(239, 68, 68);
            visual.Line.BeginAnimation(UIElement.OpacityProperty, null);
            visual.Line.Stroke = new SolidColorBrush(color);
            visual.Line.StrokeThickness = Math.Max(4, LinkThickness(visual.Kind));
            visual.Line.StrokeDashCap = PenLineCap.Round;
            visual.Line.StrokeDashArray = new DoubleCollection { .1, 2.5 };
            visual.Line.Opacity = 1;
            visual.Line.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = color,
                BlurRadius = 8,
                ShadowDepth = 0,
                Opacity = .55,
            };
            if (visual.PoeBolt != null)
                visual.PoeBolt.Visibility = Visibility.Collapsed;
        }

        void RestoreLinkAppearance(LinkVisual visual)
        {
            var reportedDown = LinkStatusIsDown(visual.AdminStatus, visual.OperationalStatus);
            var color = reportedDown
                ? Color.FromRgb(239, 68, 68)
                : LinkColor(visual.Kind, visual.Speed);
            visual.Line.BeginAnimation(UIElement.OpacityProperty, null);
            visual.Line.Stroke = new SolidColorBrush(color);
            visual.Line.StrokeThickness = LinkThickness(visual.Kind);
            var configuredButDown = LinkStatusIsDown(
                visual.AdminStatus,
                visual.OperationalStatus
            );
            visual.Line.StrokeDashCap = configuredButDown ? PenLineCap.Round : PenLineCap.Flat;
            visual.Line.StrokeDashArray = configuredButDown
                ? new DoubleCollection { .1, 2.5 }
                : null;
            visual.Line.Opacity = .95;
            visual.Line.Effect = null;
            if (!configuredButDown && !ShowLinkSpeeds() && visual.Kind != "LLDP" && !LargeTopologyMode())
            {
                visual.Line.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = color,
                    BlurRadius = 13,
                    ShadowDepth = 0,
                    Opacity = .95,
                };
                if (AnimationsEnabled())
                    visual.Line.BeginAnimation(
                        UIElement.OpacityProperty,
                        new DoubleAnimation(
                            .38,
                            1,
                            TimeSpan.FromSeconds(
                                visual.Kind == "FabricExtend" ? 1.6
                                : visual.Kind == "FabricConnect" ? 1.35
                                : 1.05)
                        )
                        {
                            AutoReverse = true,
                            RepeatBehavior = RepeatBehavior.Forever,
                        });
            }
            if (visual.PoeBolt != null)
                visual.PoeBolt.Visibility = Visibility.Visible;
        }

        void DrawLink(
            TopologyItem a,
            TopologyItem b,
            string kind,
            string localPort,
            string remotePort,
            string mltName = null,
            int? mltId = null,
            string speed = null,
            string duplex = null,
            string admin = null,
            string operational = null,
            string autoSense = null,
            string poeStatus = null,
            string discoverySource = null,
            string tunnelName = null,
            string tunnelType = null,
            int? tunnelVlan = null,
            int? tunnelMtu = null,
            bool? tunnelIpsec = null
        )
        {
            var configuredButDown = LinkStatusIsDown(admin, operational);
            var color = configuredButDown
                ? Color.FromRgb(239, 68, 68)
                : LinkColor(kind, speed);
            var line = new Line
            {
                Stroke = new SolidColorBrush(color),
                StrokeThickness = LinkThickness(kind),
                Opacity = .95,
                IsHitTestVisible = true,
                ToolTip = "",
            };
            var hitLine = new Line
            {
                Stroke = Brushes.Transparent,
                StrokeThickness = Math.Max(14, LinkThickness(kind) + 9),
                IsHitTestVisible = true,
                ToolTip = "",
            };
            LinkVisual linkVisual = null;
            void PopulateLinkToolTip(FrameworkElement target, ToolTipEventArgs args)
            {
                if (!IsDeviceTypeVisible(a) || !IsDeviceTypeVisible(b))
                {
                    args.Handled = true;
                    return;
                }
                target.ToolTip = LinkToolTip(
                    a, b, kind, localPort, remotePort, mltName, mltId, speed, duplex,
                    admin, operational, autoSense, poeStatus, discoverySource,
                    tunnelName, tunnelType, tunnelVlan, tunnelMtu, tunnelIpsec,
                    linkVisual?.PollingDown == true,
                    linkVisual?.DownSince,
                    linkVisual?.LastSuccessfulPoll
                );
            }
            line.ToolTipOpening += (_, args) => PopulateLinkToolTip(line, args);
            hitLine.ToolTipOpening += (_, args) => PopulateLinkToolTip(hitLine, args);
            if (configuredButDown)
            {
                line.StrokeDashCap = PenLineCap.Round;
                line.StrokeDashArray = new DoubleCollection { .1, 2.5 };
            }
            // Active logical Fabric Extend links are solid. Only an actually
            // down physical or logical link is rendered red and dotted.
            if (!configuredButDown && !ShowLinkSpeeds() && kind != "LLDP" && !LargeTopologyMode())
            {
                line.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = color,
                    BlurRadius = 13,
                    ShadowDepth = 0,
                    Opacity = .95,
                };
                if (AnimationsEnabled())
                    line.BeginAnimation(
                        OpacityProperty,
                        new DoubleAnimation(
                            .38,
                            1,
                            TimeSpan.FromSeconds(kind == "FabricExtend" ? 1.6 : kind == "FabricConnect" ? 1.35 : 1.05)
                        )
                        {
                            AutoReverse = true,
                            RepeatBehavior = RepeatBehavior.Forever,
                        }
                    );
            }
            Panel.SetZIndex(hitLine, 0);
            Panel.SetZIndex(line, 1);
            TopologyCanvas.Children.Add(hitLine);
            TopologyCanvas.Children.Add(line);
            TextBlock aPort = null,
                bPort = null;
            if (LinkSpeedBox.IsChecked == true)
            {
                aPort = AddPortLabel(localPort);
                bPort = AddPortLabel(remotePort);
            }
            FrameworkElement poeBolt = null;
            // In speed view the line color must communicate only negotiated speed;
            // hide the animated PoE overlay to keep that view unambiguous.
            if (
                !ShowLinkSpeeds()
                && !configuredButDown
                && string.Equals(poeStatus, "Delivering power", StringComparison.OrdinalIgnoreCase)
            )
            {
                poeBolt = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M 6,0 L 0,8 L 4,8 L 2,14 L 10,5 L 6,5 Z"),
                    Fill = new SolidColorBrush(Color.FromRgb(255, 197, 61)),
                    Width = 10,
                    Height = 14,
                    Stretch = Stretch.Fill,
                    IsHitTestVisible = false,
                    Effect = new System.Windows.Media.Effects.DropShadowEffect
                    {
                        Color = Color.FromRgb(255, 179, 0),
                        BlurRadius = 6,
                        ShadowDepth = 0,
                        Opacity = .9,
                    },
                };
                poeBolt.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                // Link lines use z-index 1 and their transparent hit targets use
                // z-index 0. Keep the PoE marker visibly above every crossing or
                // parallel link, while port labels (z-index 30) remain readable.
                Panel.SetZIndex(poeBolt, 20);
                TopologyCanvas.Children.Add(poeBolt);
            }
            var forward = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase) <= 0;
            var first = forward ? a.Name : b.Name;
            var second = forward ? b.Name : a.Name;
            var pairKey = first + "|" + second;
            parallelLinkCounts.TryGetValue(pairKey, out var parallelIndex);
            parallelLinkCounts[pairKey] = parallelIndex + 1;
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var length = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            var px = Math.Abs(-dy / length);
            var py = Math.Abs(dx / length);
            var labelWidth = Math.Max(aPort?.DesiredSize.Width ?? 0, bPort?.DesiredSize.Width ?? 0);
            var labelHeight = Math.Max(
                aPort?.DesiredSize.Height ?? 0,
                bPort?.DesiredSize.Height ?? 0
            );
            var requiredSpacing = Math.Max(18, px * labelWidth + py * labelHeight + 8);
            var offset = kind == "FabricExtend" ? -18
                : parallelIndex == 0 ? 0
                : parallelIndex == 1 ? requiredSpacing / 2
                : (parallelIndex % 2 == 0 ? -1 : 1)
                    * (requiredSpacing / 2 + (parallelIndex - 1) * requiredSpacing);
            linkVisual = new LinkVisual
                {
                    A = a,
                    B = b,
                    Line = line,
                    HitLine = hitLine,
                    APort = aPort,
                    BPort = bPort,
                    PoeBolt = poeBolt,
                    ParallelOffset = offset,
                    MltId = mltId,
                    Kind = kind,
                    Speed = speed,
                    LocalPort = localPort,
                    RemotePort = remotePort,
                    Duplex = duplex,
                    AdminStatus = admin,
                    OperationalStatus = operational,
                    DiscoverySource = discoverySource,
                };
            linkVisuals.Add(linkVisual);
            UpdateLinkVisual(linkVisual);
        }

        void BuildMltIndicators()
        {
            foreach (var visual in linkVisuals)
                visual.Line.StrokeThickness = LinkThickness(visual.Kind);
            var groups = linkVisuals
                .Where(v => v.MltId.HasValue)
                .GroupBy(
                    v =>
                        (
                            string.Compare(
                                v.A.Host,
                                v.B.Host,
                                StringComparison.OrdinalIgnoreCase
                            ) <= 0
                                ? v.A.Host + "|" + v.B.Host
                                : v.B.Host + "|" + v.A.Host
                        )
                        + "|MLT:"
                        + v.MltId.Value
                        + "|SPEED:"
                        + NormalizedSpeed(v.Speed),
                    StringComparer.OrdinalIgnoreCase
                )
                .Select(x => x.ToList())
                .Where(x => x.Count >= 2)
                .ToList();
            var allBundledLinks = new HashSet<LinkVisual>(groups.SelectMany(x => x));
            // Recalculate bundle labels from a clean collision map. The links can
            // stay compact while labels that would overlap move farther outward.
            occupiedPortLabelBounds.Clear();
            foreach (var group in groups)
            {
                var sample = group[0];
                var visuals = group;
                const double attachmentLaneSpacing = 12d;
                for (var i = 0; i < visuals.Count; i++)
                {
                    // Place an MLT on consecutive lanes ending at the centre lane.
                    // This leaves the next outer lane available for a standalone
                    // parallel link and prevents clamping both onto the same edge.
                    visuals[i].ParallelOffset =
                        (i - (visuals.Count - 1)) * attachmentLaneSpacing;
                    UpdateLinkVisual(visuals[i]);
                }
                var nonMembers = linkVisuals
                    .Where(v =>
                        !allBundledLinks.Contains(v)
                        && ((ReferenceEquals(v.A, sample.A) && ReferenceEquals(v.B, sample.B))
                            || (ReferenceEquals(v.A, sample.B) && ReferenceEquals(v.B, sample.A)))
                    )
                    .ToList();
                // Keep non-members visibly outside the MLT oval, but close to the
                // bundle.  The previous +30 px pushed an ordinary link much too
                // far away from its device and the other ports.
                var outsideOffset = attachmentLaneSpacing;
                for (var i = 0; i < nonMembers.Count; i++)
                {
                    nonMembers[i].ParallelOffset =
                        outsideOffset + i * attachmentLaneSpacing;
                    UpdateLinkVisual(nonMembers[i]);
                }
                var outline = new Border
                {
                    Width = 30,
                    Height = 22,
                    CornerRadius = new CornerRadius(11),
                    Background = Brushes.Transparent,
                    BorderBrush = (Brush)FindResource("AccentBrush"),
                    BorderThickness = new Thickness(1.5),
                    IsHitTestVisible = false,
                    Opacity = 1,
                    RenderTransformOrigin = new Point(.5, .5),
                    ToolTip = "MLT " + sample.MltId.Value + " link bundle",
                };
                Panel.SetZIndex(outline, 4);
                TopologyCanvas.Children.Add(outline);
                var indicator = new MltVisual
                {
                    A = sample.A,
                    B = sample.B,
                    Links = visuals,
                    Outline = outline,
                };
                mltVisuals.Add(indicator);
                UpdateMltVisual(indicator);
            }
            BuildVistIndicators();
            BuildAreaIndicators();
            BuildManualGroupIndicators();
        }

        void BuildManualGroupIndicators()
        {
            manualGroupVisuals.Clear();
            foreach (var group in items.Where(item => !string.IsNullOrWhiteSpace(item.ManualGroupId))
                         .GroupBy(item => item.ManualGroupId, StringComparer.OrdinalIgnoreCase))
            {
                var nodes = group.ToList();
                if (nodes.Count == 0) continue;
                var groupName = nodes.Select(node => node.ManualGroupName)
                    .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? "Group";
                var headerText = new TextBlock
                {
                    Text = groupName,
                    Foreground = (Brush)FindResource("AccentBrush"),
                    FontWeight = FontWeights.Bold,
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var headerPanel = new StackPanel { Orientation = Orientation.Horizontal };
                var collapseButton = new Button
                {
                    Content = new TextBlock
                    {
                        Text = nodes.Any(node => node.ManualGroupCollapsed) ? "\uE76C" : "\uE70D",
                        FontFamily = new FontFamily("Segoe MDL2 Assets"),
                        FontSize = 10,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    Foreground = (Brush)FindResource("AccentBrush"),
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0),
                    Width = 22,
                    Height = 22,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Cursor = Cursors.Hand,
                    ToolTip = nodes.Any(node => node.ManualGroupCollapsed) ? "Expand group" : "Collapse group",
                };
                collapseButton.Click += (_, e) =>
                {
                    ToggleManualGroup(nodes[0]);
                    e.Handled = true;
                };
                headerPanel.Children.Add(collapseButton);
                headerPanel.Children.Add(headerText);
                var header = new Border
                {
                    Background = (Brush)FindResource("SurfaceBrush"),
                    BorderBrush = (Brush)FindResource("AccentBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(9, 4, 10, 4),
                    Child = headerPanel,
                    Cursor = Cursors.SizeAll,
                    ToolTip = "Click to expand or collapse; drag to move the complete device group",
                };
                header.ContextMenu = ManualGroupMenu(nodes[0]);
                var outline = new Border
                {
                    CornerRadius = new CornerRadius(16), Background = Brushes.Transparent,
                    BorderBrush = (Brush)FindResource("AccentBrush"), BorderThickness = new Thickness(1.5),
                    IsHitTestVisible = false, Opacity = .9,
                };
                Panel.SetZIndex(outline, -3);
                Panel.SetZIndex(header, 120);
                TopologyCanvas.Children.Add(outline);
                TopologyCanvas.Children.Add(header);
                var visual = new ManualGroupVisual
                {
                    Nodes = nodes,
                    Outline = outline,
                    Header = header,
                    HeaderText = headerText,
                };
                header.PreviewMouseLeftButtonDown += (_, e) => ManualGroupHeader_MouseDown(visual, e);
                header.PreviewMouseMove += (_, e) => ManualGroupHeader_MouseMove(visual, e);
                header.PreviewMouseLeftButtonUp += (_, e) => ManualGroupHeader_MouseUp(visual, e);
                manualGroupVisuals.Add(visual);
                UpdateManualGroupVisual(visual);
            }
        }

        void ManualGroupHeader_MouseDown(ManualGroupVisual visual, MouseButtonEventArgs e)
        {
            if (visual?.Nodes == null || visual.Nodes.Count == 0) return;
            if (IsInsideLegendInteractiveElement(e.OriginalSource as DependencyObject)) return;
            draggedManualGroup = visual;
            manualGroupDragStart = e.GetPosition(TopologyCanvas);
            manualGroupStartPositions.Clear();
            foreach (var node in visual.Nodes) manualGroupStartPositions[node] = new Point(node.X, node.Y);
            manualGroupMoved = false;
            selectedTopologyItems.Clear();
            foreach (var node in visual.Nodes) selectedTopologyItems.Add(node);
            UpdateNodeSelectionVisuals();
            visual.Header.CaptureMouse();
            e.Handled = true;
        }

        void TopologyMiniViewport_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || topologyMiniMapCanvas == null)
                return;

            draggingTopologyMiniViewport = true;
            topologyMiniViewportDragStart = e.GetPosition(topologyMiniMapCanvas);
            topologyMiniViewportDragLeft = Math.Max(0, Canvas.GetLeft(topologyMiniViewport));
            topologyMiniViewportDragTop = Math.Max(0, Canvas.GetTop(topologyMiniViewport));
            topologyMiniMapCanvas.CaptureMouse();
            e.Handled = true;
        }

        void TopologyMiniMap_MouseMove(object sender, MouseEventArgs e)
        {
            if (!draggingTopologyMiniViewport
                || e.LeftButton != MouseButtonState.Pressed
                || topologyMiniViewport == null
                || topologyMiniMapCanvas == null)
                return;

            var point = e.GetPosition(topologyMiniMapCanvas);
            var left = Math.Max(0, Math.Min(
                topologyMiniMapCanvas.Width - topologyMiniViewport.Width,
                topologyMiniViewportDragLeft + point.X - topologyMiniViewportDragStart.X));
            var top = Math.Max(0, Math.Min(
                topologyMiniMapCanvas.Height - topologyMiniViewport.Height,
                topologyMiniViewportDragTop + point.Y - topologyMiniViewportDragStart.Y));
            ScrollTopologyFromMiniViewport(left, top);
            e.Handled = true;
        }

        void ScrollTopologyFromMiniViewport(double left, double top)
        {
            var bounds = TopologyContentBounds();
            var scale = Math.Max(.01, TopologyScale?.ScaleX ?? 1);
            var worldLeft = bounds.Left + left / Math.Max(1, topologyMiniMapCanvas.Width) * bounds.Width;
            var worldTop = bounds.Top + top / Math.Max(1, topologyMiniMapCanvas.Height) * bounds.Height;
            TopologyScrollViewer.ScrollToHorizontalOffset(Math.Max(0, worldLeft * scale));
            TopologyScrollViewer.ScrollToVerticalOffset(Math.Max(0, worldTop * scale));
        }

        void TopologyMiniMap_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!draggingTopologyMiniViewport)
                return;
            draggingTopologyMiniViewport = false;
            topologyMiniMapCanvas.ReleaseMouseCapture();
            e.Handled = true;
        }

        void TopologyMiniMap_LostMouseCapture(object sender, MouseEventArgs e) =>
            draggingTopologyMiniViewport = false;

        void ManualGroupHeader_MouseMove(ManualGroupVisual visual, MouseEventArgs e)
        {
            if (!ReferenceEquals(draggedManualGroup, visual) || e.LeftButton != MouseButtonState.Pressed) return;
            var point = e.GetPosition(TopologyCanvas);
            var dx = point.X - manualGroupDragStart.X;
            var dy = point.Y - manualGroupDragStart.Y;
            if (!manualGroupMoved && Math.Abs(dx) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(dy) < SystemParameters.MinimumVerticalDragDistance) return;
            manualGroupMoved = true;
            dx = Math.Max(2 - manualGroupStartPositions.Values.Min(position => position.X), dx);
            dy = Math.Max(2 - manualGroupStartPositions.Values.Min(position => position.Y), dy);
            foreach (var pair in manualGroupStartPositions)
            {
                var size = NodeSize(pair.Key);
                var x = Math.Max(2, pair.Value.X + dx);
                var y = Math.Max(2, pair.Value.Y + dy);
                TopologyCanvas.Width = Math.Max(TopologyCanvas.Width, x + size.Width + 80);
                TopologyCanvas.Height = Math.Max(TopologyCanvas.Height, y + size.Height + 80);
                pair.Key.X = x;
                pair.Key.Y = y;
                if (nodeVisuals.TryGetValue(pair.Key, out var nodeVisual))
                {
                    Canvas.SetLeft(nodeVisual, x);
                    Canvas.SetTop(nodeVisual, y);
                }
            }
            UpdateLinkVisualsFor(new HashSet<TopologyItem>(manualGroupStartPositions.Keys));
            UpdateTopologyMiniMapViewport();
            e.Handled = true;
        }

        void ManualGroupHeader_MouseUp(ManualGroupVisual visual, MouseButtonEventArgs e)
        {
            if (!ReferenceEquals(draggedManualGroup, visual)) return;
            visual.Header.ReleaseMouseCapture();
            var moved = manualGroupMoved;
            var groupNodes = new HashSet<TopologyItem>(manualGroupStartPositions.Keys);
            if (moved && GroupOverlapsExternalNode(groupNodes))
            {
                foreach (var pair in manualGroupStartPositions)
                {
                    pair.Key.X = pair.Value.X;
                    pair.Key.Y = pair.Value.Y;
                    if (nodeVisuals.TryGetValue(pair.Key, out var nodeVisual))
                    {
                        Canvas.SetLeft(nodeVisual, pair.Value.X);
                        Canvas.SetTop(nodeVisual, pair.Value.Y);
                    }
                }
            }
            draggedManualGroup = null;
            manualGroupMoved = false;
            manualGroupStartPositions.Clear();
            if (!moved) ToggleManualGroup(visual.Nodes[0]);
            else
            {
                UpdateLinkVisuals();
                RefreshTopologyMiniMapSnapshot();
            }
            e.Handled = true;
        }

        bool GroupOverlapsExternalNode(HashSet<TopologyItem> groupNodes) => groupNodes.Any(groupNode =>
        {
            var size = NodeSize(groupNode);
            var bounds = new Rect(groupNode.X + 3, groupNode.Y + 3, Math.Max(1, size.Width - 6), Math.Max(1, size.Height - 6));
            return items.Where(item => !groupNodes.Contains(item) && nodeVisuals.TryGetValue(item, out var visual) && visual.Visibility == Visibility.Visible)
                .Any(item => bounds.IntersectsWith(NodeBounds(item)));
        });

        void UpdateManualGroupVisual(ManualGroupVisual visual)
        {
            if (visual?.Nodes == null || visual.Nodes.Count == 0) return;
            var visibleNodes = visual.Nodes
                .Where(node => !nodeVisuals.TryGetValue(node, out var nodeVisual)
                    || nodeVisual.Visibility == Visibility.Visible)
                .ToList();
            if (visibleNodes.Count == 0)
                visibleNodes.Add(visual.Nodes[0]);
            var left = visibleNodes.Min(node => node.X) - 18;
            var top = visibleNodes.Min(node => node.Y) - 22;
            var right = visibleNodes.Max(node => node.X + NodeSize(node).Width) + 18;
            var bottom = visibleNodes.Max(node => node.Y + NodeSize(node).Height) + 18;
            Canvas.SetLeft(visual.Outline, left); Canvas.SetTop(visual.Outline, top);
            visual.Outline.Width = right - left; visual.Outline.Height = bottom - top;
            Canvas.SetLeft(visual.Header, left + 12);
            Canvas.SetTop(visual.Header, top - 13);
            var hidden = visual.Nodes.Count - visibleNodes.Count;
            var name = visual.Nodes.Select(node => node.ManualGroupName)
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "Group";
            visual.HeaderText.Text = hidden > 0 ? $"{name}  \u00B7  {hidden} hidden" : name;
        }

        (bool Up, string Local, string Peer, int? Vlan, int? Isid) VistInfo(TopologyItem item)
        {
            var device = discoveredDevices.FirstOrDefault(x =>
                string.Equals(x.Address, item.Host, StringComparison.OrdinalIgnoreCase)
            );
            return (
                item.VirtualIstUp || device?.VirtualIstUp == true,
                item.VirtualIstLocalIp ?? device?.VirtualIstLocalIp,
                item.VirtualIstPeerIp ?? device?.VirtualIstPeerIp,
                item.VirtualIstVlanId ?? device?.VirtualIstVlanId,
                item.VirtualIstIsid ?? device?.VirtualIstIsid
            );
        }

        void BuildVistIndicators()
        {
            vistVisuals.Clear();
            var vistBrush = new SolidColorBrush(Color.FromRgb(14, 165, 233));
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                var info = VistInfo(item);
                if (string.IsNullOrWhiteSpace(info.Peer) || info.Peer == "0.0.0.0")
                    continue;
                var peer = FindVistPeer(item, info);
                if (peer == null || peer == item)
                    continue;
                var key =
                    string.Compare(item.Host, peer.Host, StringComparison.OrdinalIgnoreCase) < 0
                        ? item.Host + "|" + peer.Host
                        : peer.Host + "|" + item.Host;
                if (!done.Add(key))
                    continue;
                var badge = new TextBlock
                {
                    Text = "vIST",
                    Foreground = vistBrush,
                    Background = (Brush)FindResource("SurfaceBrush"),
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    Padding = new Thickness(8, 2, 8, 2),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Top,
                    RenderTransform = new TranslateTransform(0, -11),
                };
                var dottedOutline = new Rectangle
                {
                    RadiusX = 20,
                    RadiusY = 20,
                    Fill = Brushes.Transparent,
                    Stroke = vistBrush,
                    StrokeThickness = 2,
                    StrokeDashArray = new DoubleCollection { .1, 2.2 },
                    StrokeDashCap = PenLineCap.Round,
                    IsHitTestVisible = false,
                    Opacity = .88,
                };
                var outline = new Grid
                {
                    Background = Brushes.Transparent,
                    IsHitTestVisible = false,
                    Opacity = .88,
                    ToolTip =
                        "Virtual IST cluster \u00B7 "
                        + (info.Up ? "Up" : "Down")
                        + (info.Vlan.HasValue ? " \u00B7 VLAN " + info.Vlan : "")
                        + (info.Isid.HasValue ? " \u00B7 I-SID " + info.Isid : ""),
                };
                outline.Children.Add(dottedOutline);
                outline.Children.Add(badge);
                Panel.SetZIndex(outline, -2);
                TopologyCanvas.Children.Add(outline);
                var visual = new VistVisual
                {
                    A = item,
                    B = peer,
                    Outline = outline,
                };
                vistVisuals.Add(visual);
                UpdateVistVisual(visual);
            }
        }

        TopologyItem FindVistPeer(
            TopologyItem item,
            (bool Up, string Local, string Peer, int? Vlan, int? Isid) info
        )
        {
            bool HasVist(TopologyItem node)
            {
                var candidate = VistInfo(node);
                return !string.IsNullOrWhiteSpace(candidate.Peer)
                    && candidate.Peer != "0.0.0.0"
                    && candidate.Vlan.HasValue
                    && candidate.Isid.HasValue;
            }

            bool SameIdentity(TopologyItem node)
            {
                var candidate = VistInfo(node);
                return info.Vlan.HasValue
                    && candidate.Vlan.HasValue
                    && info.Vlan.Value == candidate.Vlan.Value
                    && info.Isid.HasValue
                    && candidate.Isid.HasValue
                    && info.Isid.Value == candidate.Isid.Value;
            }

            bool PeerAddressesMatch(TopologyItem node)
            {
                var candidate = VistInfo(node);
                var forward = string.Equals(info.Peer, candidate.Local, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(info.Peer, node.Host, StringComparison.OrdinalIgnoreCase);
                var reverse = string.Equals(candidate.Peer, info.Local, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(candidate.Peer, item.Host, StringComparison.OrdinalIgnoreCase);
                return forward && reverse;
            }

            var peer = items.FirstOrDefault(x =>
                x != item && HasVist(x) && SameIdentity(x) && PeerAddressesMatch(x));
            if (peer != null)
                return peer;
            return null;
        }

        void UpdateVistVisual(VistVisual visual)
        {
            var aSize = NodeSize(visual.A);
            var bSize = NodeSize(visual.B);
            var left = Math.Min(visual.A.X, visual.B.X) - 18;
            var top = Math.Min(visual.A.Y, visual.B.Y) - 18;
            var right = Math.Max(visual.A.X + aSize.Width, visual.B.X + bSize.Width) + 18;
            var bottom = Math.Max(visual.A.Y + aSize.Height, visual.B.Y + bSize.Height) + 18;
            Canvas.SetLeft(visual.Outline, left);
            Canvas.SetTop(visual.Outline, top);
            visual.Outline.Width = right - left;
            visual.Outline.Height = bottom - top;
        }

        string AreaOf(TopologyItem item) =>
            item.IsisArea
            ?? discoveredDevices
                .FirstOrDefault(x =>
                    string.Equals(x.Address, item.Host, StringComparison.OrdinalIgnoreCase)
                )
                ?.IsisArea;

        IEnumerable<string> AreasOf(TopologyItem item)
        {
            var discovered = discoveredDevices.FirstOrDefault(x =>
                string.Equals(x.Address, item.Host, StringComparison.OrdinalIgnoreCase));
            IEnumerable<string> areas = new[] { AreaOf(item) };
            var showRemoteAreas = RemoteAreaToggle?.IsChecked
                ?? AppSettings.Load().TopologyShowRemoteAreaFrames;
            if (showRemoteAreas)
                areas = areas
                    .Concat(item.IsisRemoteAreas ?? new List<string>())
                    .Concat(discovered?.IsisRemoteAreas ?? new List<string>());
            return areas
                .Where(area => !string.IsNullOrWhiteSpace(area))
                .Distinct(StringComparer.OrdinalIgnoreCase);
        }

        Color AreaColor(string area)
        {
            var palette = new[]
            {
                Color.FromRgb(168, 85, 247),
                Color.FromRgb(236, 72, 153),
                Color.FromRgb(34, 197, 94),
                Color.FromRgb(249, 115, 22),
                Color.FromRgb(20, 184, 166),
                Color.FromRgb(99, 102, 241),
            };
            unchecked
            {
                var hash = 17;
                foreach (var character in area ?? "")
                    hash = hash * 31 + char.ToUpperInvariant(character);
                return palette[(hash & int.MaxValue) % palette.Length];
            }
        }

        bool IsAreaCapable(TopologyItem item)
        {
            var type = (item.Type ?? "") + " " + (item.Software ?? "");
            return type.IndexOf("SwitchEngine", StringComparison.OrdinalIgnoreCase) < 0
                && type.IndexOf("EXOS", StringComparison.OrdinalIgnoreCase) < 0;
        }

        void BuildAreaIndicators()
        {
            areaVisuals.Clear();
            var areaCapableItems = items.Where(IsAreaCapable).ToList();
            var hasRemoteAreas = areaCapableItems.Any(item =>
            {
                var discovered = discoveredDevices.FirstOrDefault(x =>
                    string.Equals(x.Address, item.Host, StringComparison.OrdinalIgnoreCase));
                return (item.IsisRemoteAreas?.Any(x => !string.IsNullOrWhiteSpace(x)) ?? false)
                    || (discovered?.IsisRemoteAreas?.Any(x => !string.IsNullOrWhiteSpace(x)) ?? false);
            });
            var knownAreaCount = areaCapableItems
                .SelectMany(item =>
                {
                    var discovered = discoveredDevices.FirstOrDefault(x =>
                        string.Equals(x.Address, item.Host, StringComparison.OrdinalIgnoreCase));
                    return new[] { AreaOf(item) }
                        .Concat(item.IsisRemoteAreas ?? new List<string>())
                        .Concat(discovered?.IsisRemoteAreas ?? new List<string>());
                })
                .Where(area => !string.IsNullOrWhiteSpace(area))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();
            var groups = items
                .SelectMany(x => AreasOf(x).Select(area => new { Node = x, Area = area }))
                .Where(x => IsAreaCapable(x.Node) && !string.IsNullOrWhiteSpace(x.Area))
                .GroupBy(x => x.Area, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (AreaLabelModePanel != null)
                AreaLabelModePanel.Visibility = knownAreaCount > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (RemoteAreaPanel != null)
                RemoteAreaPanel.Visibility = hasRemoteAreas ? Visibility.Visible : Visibility.Collapsed;
            if (groups.Count <= 1)
                return;
            foreach (var group in groups)
            {
                var nodes = group.Select(x => x.Node).ToList();
                var areaBrush = new SolidColorBrush(AreaColor(group.Key));
                var label = new TextBlock
                {
                    Text = AreaDisplayLabel(group.Key),
                    Foreground = areaBrush,
                    Background = (Brush)FindResource("SurfaceBrush"),
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Padding = new Thickness(9, 2, 9, 2),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    RenderTransform = new TranslateTransform(12, -11),
                };
                var outline = new Border
                {
                    CornerRadius = new CornerRadius(18),
                    Background = Brushes.Transparent,
                    BorderBrush = areaBrush,
                    BorderThickness = new Thickness(1.5),
                    Opacity = .7,
                    IsHitTestVisible = false,
                    Child = label,
                    ToolTip = AreaToolTip(group.Key),
                };
                Panel.SetZIndex(outline, -4);
                TopologyCanvas.Children.Add(outline);
                var visual = new AreaVisual { Nodes = nodes, Outline = outline };
                areaVisuals.Add(visual);
                UpdateAreaVisual(visual);
            }
        }

        string AreaNameFor(string area)
        {
            if (string.IsNullOrWhiteSpace(area))
                return null;
            foreach (var item in items ?? new List<TopologyItem>())
            {
                if (item.IsisAreaNames != null && item.IsisAreaNames.TryGetValue(area, out var mapped) && !string.IsNullOrWhiteSpace(mapped))
                    return mapped.Trim();
                if (string.Equals(item.IsisArea, area, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(item.IsisAreaName))
                    return item.IsisAreaName.Trim();
            }
            foreach (var device in discoveredDevices ?? new List<SnmpDiscoveredDevice>())
            {
                if (device.IsisAreaNames != null && device.IsisAreaNames.TryGetValue(area, out var mapped) && !string.IsNullOrWhiteSpace(mapped))
                    return mapped.Trim();
                if (string.Equals(device.IsisArea, area, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(device.IsisAreaName))
                    return device.IsisAreaName.Trim();
            }
            return null;
        }

        string AreaDisplayLabel(string area)
        {
            var mode = AreaLabelModeToggle?.IsChecked == true
                ? "Name"
                : "Id";
            var name = AreaNameFor(area);
            return string.Equals(mode, "Name", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(name)
                ? name
                : area;
        }

        string AreaToolTip(string area)
        {
            var name = AreaNameFor(area);
            return string.IsNullOrWhiteSpace(name)
                ? "IS-IS / SPBM area " + area
                : $"IS-IS / SPBM area {name} ({area})";
        }

        void AreaLabelModeToggle_Click(object sender, RoutedEventArgs e)
        {
            var configured = AppSettings.Load();
            configured.TopologyAreaLabelMode = AreaLabelModeToggle?.IsChecked == true ? "Name" : "Id";
            configured.Save();
            if (IsLoaded && items?.Count > 0)
                Draw(true);
        }

        void RemoteAreaToggle_Click(object sender, RoutedEventArgs e)
        {
            var configured = AppSettings.Load();
            configured.TopologyShowRemoteAreaFrames = RemoteAreaToggle?.IsChecked == true;
            configured.Save();
            if (IsLoaded && items?.Count > 0)
                Draw(true);
        }

        void UpdateAreaVisual(AreaVisual visual)
        {
            if (visual.Nodes.Count == 0)
                return;
            var left = visual.Nodes.Min(x => x.X) - 30;
            var top = visual.Nodes.Min(x => x.Y) - 30;
            var right = visual.Nodes.Max(x => x.X + NodeSize(x).Width) + 30;
            var bottom = visual.Nodes.Max(x => x.Y + NodeSize(x).Height) + 30;
            Canvas.SetLeft(visual.Outline, left);
            Canvas.SetTop(visual.Outline, top);
            visual.Outline.Width = right - left;
            visual.Outline.Height = bottom - top;
        }

        void UpdateMltVisual(MltVisual visual)
        {
            var links = visual.Links?.Where(x => x.Line != null).ToList();
            if (links == null || links.Count == 0)
                return;
            var cx = links.Average(x => (x.Line.X1 + x.Line.X2) / 2);
            var cy = links.Average(x => (x.Line.Y1 + x.Line.Y2) / 2);
            var sample = links[0].Line;
            Canvas.SetLeft(visual.Outline, cx - visual.Outline.Width / 2);
            Canvas.SetTop(visual.Outline, cy - visual.Outline.Height / 2);
            visual.Outline.RenderTransform = new RotateTransform(
                Math.Atan2(sample.Y2 - sample.Y1, sample.X2 - sample.X1) * 180 / Math.PI
            );
        }

        void UpdateLinkLegend()
        {
            if (LinkLegendItems == null)
                return;
            LinkLegendItems.Children.Clear();
            var kinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var speeds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            foreach (var link in item.Links)
            {
                var neighbor = FindNeighbor(link);
                if (neighbor == null || neighbor == item)
                    continue;
                kinds.Add(LinkKind(item, neighbor, link.AutoSenseStatus, link.LinkTechnology));
                speeds.Add(NormalizedSpeed(link.Speed));
            }
            if (ShowLinkSpeeds())
            {
                foreach (var speed in speeds.OrderByDescending(SpeedRank).ThenBy(x => x))
                    AddLegendItem(speed, SpeedColor(speed));
            }
            else
            {
                if (kinds.Contains("LLDP"))
                    AddLegendItem("Standard", Color.FromRgb(62, 139, 255));
                if (kinds.Contains("FabricConnect"))
                    AddLegendItem("IS-IS NNI", Color.FromRgb(190, 46, 255));
                if (kinds.Contains("FabricAttach"))
                    AddLegendItem("Fabric Attach", Color.FromRgb(45, 216, 255));
                if (kinds.Contains("FabricExtend"))
                    AddLegendItem("Fabric Extend", Color.FromRgb(249, 115, 22));
            }
            if (linkVisuals.Any(link => link.PollingDown || LinkStatusIsDown(link.AdminStatus, link.OperationalStatus)))
                AddLegendItem("Link down", Color.FromRgb(239, 68, 68), dashed: true);
            var visibleAreas = items
                .Where(IsAreaCapable)
                .SelectMany(AreasOf)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x)
                .ToList();
            if (vistVisuals.Count > 0 || visibleAreas.Count > 1 || items.Any(x => x.IsisAreaBoundary))
            {
                LinkLegendItems.Children.Add(new Border
                {
                    Width = 1,
                    Height = 20,
                    Background = (Brush)FindResource("BorderBrush"),
                    Margin = new Thickness(1, 0, 12, 0),
                });
                if (vistVisuals.Count > 0)
                    AddLegendItem("vIST", Color.FromRgb(14, 165, 233), oval: true);
                if (visibleAreas.Count > 1)
                    foreach (var area in visibleAreas)
                        AddLegendItem("Area " + area, AreaColor(area), oval: true);
                if (items.Any(x => x.IsisAreaBoundary))
                    AddLegendItem("Area boundary", Color.FromRgb(250, 204, 21), oval: true);
            }
            if (pollingToggle?.IsChecked == true)
            {
                LinkLegendItems.Children.Add(new Border
                {
                    Width = 1,
                    Height = 20,
                    Background = (Brush)FindResource("BorderBrush"),
                    Margin = new Thickness(1, 0, 12, 0),
                });
                LinkLegendItems.Children.Add(new TextBlock
                {
                    Text = "DEVICE STATUS",
                    Style = (Style)FindResource("Caption"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 12, 0),
                });
                AddStatusLegendItem("Not checked", Color.FromRgb(126, 135, 151));
                AddStatusLegendItem("Online", Color.FromRgb(45, 210, 94));
                AddStatusLegendItem("Ping only", Color.FromRgb(245, 158, 11));
                AddStatusLegendItem("SNMP only", Color.FromRgb(234, 190, 32));
                AddStatusLegendItem("Offline", Color.FromRgb(239, 68, 68));
            }
            LinkLegend.Visibility =
                LinkLegendItems.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!legendSizeCustomized && LinkLegendItems.Children.Count > 0)
                FitDefaultLinkLegendToSingleRow();
        }

        void FitDefaultLinkLegendToSingleRow()
        {
            if (LinkLegendScrollViewer.Visibility != Visibility.Visible)
                return;

            // Prefer a single row. If the available viewport is narrower than
            // the legend content, allow wrapping and grow the default height so
            // every generated entry remains visible after a discovery.
            LinkLegendItems.ClearValue(FrameworkElement.WidthProperty);
            LinkLegendItems.Measure(new Size(double.PositiveInfinity, 24));
            var availableWidth = TopologyScrollViewer?.ActualWidth > 100
                ? TopologyScrollViewer.ActualWidth - 40
                : Math.Max(LinkLegend.MinWidth, ActualWidth - 40);
            if (!double.IsFinite(availableWidth) || availableWidth < LinkLegend.MinWidth)
                availableWidth = 1500;
            var desiredWidth = LinkLegendItems.DesiredSize.Width + 40;
            LinkLegend.Width = Math.Clamp(desiredWidth, LinkLegend.MinWidth, availableWidth);
            FitDefaultLinkLegendHeight(Math.Max(1, LinkLegend.Width - 40));
            Dispatcher.BeginInvoke(new Action(() =>
            {
                UpdateLinkLegendWrapWidth();
                var width = LinkLegendScrollViewer.ViewportWidth;
                if (!double.IsFinite(width) || width <= 1)
                    width = LinkLegendScrollViewer.ActualWidth;
                if (double.IsFinite(width) && width > 1)
                    FitDefaultLinkLegendHeight(Math.Max(1, width - 2));
            }), DispatcherPriority.Loaded);
        }

        void FitDefaultLinkLegendHeight(double contentWidth)
        {
            if (legendSizeCustomized || LinkLegendScrollViewer.Visibility != Visibility.Visible)
                return;

            LinkLegendItems.Width = contentWidth;
            LinkLegendItems.Measure(new Size(contentWidth, double.PositiveInfinity));
            const double legendChromeHeight = 50;
            var desiredHeight = Math.Max(
                LegendExpandedMinHeight,
                Math.Ceiling(LinkLegendItems.DesiredSize.Height) + legendChromeHeight);
            var availableHeight = TopologyScrollViewer?.ActualHeight > 100
                ? TopologyScrollViewer.ActualHeight - 40
                : desiredHeight;
            if (!double.IsFinite(availableHeight) || availableHeight < LegendExpandedMinHeight)
                availableHeight = desiredHeight;
            LinkLegend.Height = Math.Min(desiredHeight, availableHeight);
            legendExpandedHeight = LinkLegend.Height;
        }

        void LinkLegendScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateLinkLegendWrapWidth();
        }

        void UpdateLinkLegendWrapWidth()
        {
            if (LinkLegendItems == null || LinkLegendScrollViewer == null)
                return;

            var width = LinkLegendScrollViewer.ViewportWidth;
            if (!double.IsFinite(width) || width <= 1)
                width = LinkLegendScrollViewer.ActualWidth;
            if (double.IsFinite(width) && width > 1)
                LinkLegendItems.Width = Math.Max(1, width - 2);
        }

        double SpeedRank(string speed)
        {
            var text = NormalizedSpeed(speed).ToUpperInvariant();
            var number = new string(text.TakeWhile(x => char.IsDigit(x) || x == '.').ToArray());
            if (!double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)) return -1;
            return text.Contains("G") ? value * 1000 : value;
        }

        void UpdateVistToolTips()
        {
            foreach (
                var node in TopologyCanvas
                    .Children.OfType<Border>()
                    .Where(x => x.Tag is TopologyItem)
            )
            {
                var item = (TopologyItem)node.Tag;
                var info = VistInfo(item);
                if (node.ToolTip is StackPanel existingRoot)
                    foreach (var duplicate in existingRoot.Children
                        .OfType<Border>()
                        .Where(x => Equals(x.Tag, "VirtualIstTooltipCard"))
                        .ToList())
                        existingRoot.Children.Remove(duplicate);
                if (string.IsNullOrWhiteSpace(info.Peer) || info.Peer == "0.0.0.0")
                    continue;
                if (node.ToolTip is not StackPanel root)
                    continue;
                var card = new Border
                {
                    Tag = "VirtualIstTooltipCard",
                    Background = (Brush)FindResource("ElevatedBrush"),
                    BorderBrush = (Brush)FindResource("AccentBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 7, 0, 0),
                };
                var panel = new StackPanel();
                panel.Children.Add(
                    new TextBlock
                    {
                        Text = "VIRTUAL IST",
                        Foreground = (Brush)FindResource("AccentBrush"),
                        FontSize = 9,
                        FontWeight = FontWeights.Bold,
                    }
                );
                panel.Children.Add(new TextBlock
                {
                    Text = "Status: " + (info.Up ? "Up" : "Down") + "  |  Peer: " + info.Peer,
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 3, 0, 0),
                });
                if (info.Vlan.HasValue || info.Isid.HasValue)
                    panel.Children.Add(new TextBlock
                    {
                        Text = "VLAN-ID:I-SID  "
                            + (info.Vlan?.ToString() ?? "\u2014")
                            + ":"
                            + (info.Isid?.ToString() ?? "\u2014"),
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold,
                        Margin = new Thickness(0, 2, 0, 0),
                    });
                card.Child = panel;
                root.Children.Add(card);
            }
        }

        void AddLegendItem(string text, Color color, bool bolt = false, bool oval = false, bool dashed = false)
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 16, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            FrameworkElement mark;
            if (bolt)
                mark = new TextBlock
                {
                    Text = "\u26A1",
                    Foreground = new SolidColorBrush(color),
                    FontSize = 15,
                    FontWeight = FontWeights.Bold,
                    Width = 20,
                    TextAlignment = TextAlignment.Center,
                };
            else if (oval)
                mark = new Border
                {
                    Width = 24,
                    Height = 11,
                    CornerRadius = new CornerRadius(6),
                    BorderBrush = new SolidColorBrush(color),
                    BorderThickness = new Thickness(1.5),
                    Margin = new Thickness(0, 0, 7, 0),
                };
            else if (dashed)
                mark = new Line
                {
                    Width = 25,
                    Height = 8,
                    X1 = 0,
                    X2 = 25,
                    Y1 = 4,
                    Y2 = 4,
                    Stroke = new SolidColorBrush(color),
                    StrokeThickness = 3,
                    StrokeDashArray = new DoubleCollection { 3, 2 },
                    Margin = new Thickness(0, 0, 7, 0),
                };
            else
                mark = new Border
                {
                    Width = 25,
                    Height = 4,
                    CornerRadius = new CornerRadius(2),
                    Background = new SolidColorBrush(color),
                    Margin = new Thickness(0, 0, 7, 0),
                };
            row.Children.Add(mark);
            row.Children.Add(
                new TextBlock
                {
                    Text = text,
                    VerticalAlignment = VerticalAlignment.Center,
                    FontSize = 11,
                }
            );
            LinkLegendItems.Children.Add(row);
        }

        void AddStatusLegendItem(string text, Color color)
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            row.Children.Add(new Border
            {
                Width = 9,
                Height = 9,
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(color),
                Margin = new Thickness(0, 0, 6, 0),
            });
            row.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
            });
            LinkLegendItems.Children.Add(row);
        }

        TextBlock AddPortLabel(string port)
        {
            if (string.IsNullOrWhiteSpace(port))
                return null;
            var label = AddText(port, 0, 0, 10, (Brush)FindResource("TextBrush"));
            var labelBackground = ((Brush)FindResource("ElevatedBrush")).Clone();
            labelBackground.Opacity = .86;
            label.Background = labelBackground;
            label.Padding = new Thickness(3, 1, 3, 1);
            label.FontWeight = FontWeights.SemiBold;
            label.IsHitTestVisible = false;
            Panel.SetZIndex(label, 30);
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return label;
        }

        void UpdateLinkVisuals()
        {
            occupiedPortLabelBounds.Clear();
            foreach (var visual in linkVisuals)
                UpdateLinkVisual(visual);
            foreach (var visual in mltVisuals)
                UpdateMltVisual(visual);
            foreach (var visual in vistVisuals)
                UpdateVistVisual(visual);
            foreach (var visual in areaVisuals)
                UpdateAreaVisual(visual);
            foreach (var visual in manualGroupVisuals)
                UpdateManualGroupVisual(visual);
            UpdateCollapsedGroupVisuals();
        }

        void UpdateLinkVisualsFor(ISet<TopologyItem> movedItems, bool fastDrag = false)
        {
            if (movedItems == null || movedItems.Count == 0)
                return;
            if (!fastDrag) occupiedPortLabelBounds.Clear();
            foreach (var visual in linkVisuals.Where(link => movedItems.Contains(link.A) || movedItems.Contains(link.B)))
                UpdateLinkVisual(visual, fastDrag);
            if (fastDrag)
            {
                // Structural frames, group outlines and bundle indicators are
                // finalized on mouse-up. Rebuilding them while the pointer moves
                // is considerably more expensive than moving the node and links.
                foreach (var visual in collapsedGroupVisuals.Where(group => movedItems.Contains(group.Parent)))
                    UpdateCollapsedGroupVisual(visual);
                return;
            }
            foreach (var visual in mltVisuals.Where(bundle => bundle.Links.Any(link => movedItems.Contains(link.A) || movedItems.Contains(link.B))))
                UpdateMltVisual(visual);
            foreach (var visual in vistVisuals.Where(cluster => movedItems.Contains(cluster.A) || movedItems.Contains(cluster.B)))
                UpdateVistVisual(visual);
            foreach (var visual in areaVisuals.Where(area => area.Nodes.Any(movedItems.Contains)))
                UpdateAreaVisual(visual);
            foreach (var visual in manualGroupVisuals.Where(group => group.Nodes.Any(movedItems.Contains)))
                UpdateManualGroupVisual(visual);
            UpdateCollapsedGroupVisuals();
        }

        void UpdateLinkVisual(LinkVisual visual, bool fastDrag = false)
        {
            var aBounds = ConnectionRect(visual.A);
            var bBounds = ConnectionRect(visual.B);
            var aNodeBounds = NodeBounds(visual.A);
            var bNodeBounds = NodeBounds(visual.B);
            var aHalfWidth = aBounds.Width / 2;
            var aHalfHeight = aBounds.Height / 2;
            var bHalfWidth = bBounds.Width / 2;
            var bHalfHeight = bBounds.Height / 2;
            double acx = aBounds.X + aHalfWidth,
                acy = aBounds.Y + aHalfHeight,
                bcx = bBounds.X + bHalfWidth,
                bcy = bBounds.Y + bHalfHeight;
            var dx = bcx - acx;
            var dy = bcy - acy;
            var length = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            var ux = dx / length;
            var uy = dy / length;
            var px = -uy;
            var py = ux;
            // Avoid scanning every topology link for every affected link while a
            // node is dragged. The exact centered parallel-lane geometry is
            // restored by the full update on mouse-up.
            var pairOffsets = fastDrag
                ? null
                : linkVisuals
                    .Where(link =>
                        (ReferenceEquals(link.A, visual.A) && ReferenceEquals(link.B, visual.B))
                        || (ReferenceEquals(link.A, visual.B) && ReferenceEquals(link.B, visual.A)))
                    .Select(link => link.ParallelOffset)
                    .ToList();
            var endpointOffset = TopologyParallelLinkLayout.EndpointOffset(
                visual.ParallelOffset,
                pairOffsets,
                px,
                py,
                aHalfWidth,
                aHalfHeight,
                bHalfWidth,
                bHalfHeight);
            (double X, double Y) ClampedOffset(double halfWidth, double halfHeight)
            {
                var ox = px * endpointOffset;
                var oy = py * endpointOffset;
                var scale = 1d;
                if (Math.Abs(ox) > .001) scale = Math.Min(scale, halfWidth * .86 / Math.Abs(ox));
                if (Math.Abs(oy) > .001) scale = Math.Min(scale, halfHeight * .86 / Math.Abs(oy));
                return (ox * scale, oy * scale);
            }
            double BoundaryDistance(double vx, double vy, double halfWidth, double halfHeight, double ox, double oy)
            {
                double tx = double.PositiveInfinity, ty = double.PositiveInfinity;
                if (vx > .0001) tx = (halfWidth - ox) / vx;
                else if (vx < -.0001) tx = (-halfWidth - ox) / vx;
                if (vy > .0001) ty = (halfHeight - oy) / vy;
                else if (vy < -.0001) ty = (-halfHeight - oy) / vy;
                return Math.Min(tx, ty);
            }
            var ao = ClampedOffset(aHalfWidth, aHalfHeight);
            var bo = ClampedOffset(bHalfWidth, bHalfHeight);
            var aEdgeDistance = BoundaryDistance(ux, uy, aHalfWidth, aHalfHeight, ao.X, ao.Y);
            var bEdgeDistance = BoundaryDistance(-ux, -uy, bHalfWidth, bHalfHeight, bo.X, bo.Y);
            var x1 = acx + ao.X + ux * aEdgeDistance;
            var y1 = acy + ao.Y + uy * aEdgeDistance;
            var x2 = bcx + bo.X - ux * bEdgeDistance;
            var y2 = bcy + bo.Y - uy * bEdgeDistance;
            visual.Line.X1 = x1;
            visual.Line.Y1 = y1;
            visual.Line.X2 = x2;
            visual.Line.Y2 = y2;
            if (visual.HitLine != null)
            {
                visual.HitLine.X1 = x1;
                visual.HitLine.Y1 = y1;
                visual.HitLine.X2 = x2;
                visual.HitLine.Y2 = y2;
            }
            var visibleLinkLength = Math.Max(1, Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1)));
            if (visual.APort != null)
            {
                if (fastDrag) PositionPortLabelDuringDrag(visual.APort, x1, y1, (x2 - x1) / visibleLinkLength, (y2 - y1) / visibleLinkLength);
                else PositionPortLabel(visual.APort, x1, y1, (x2 - x1) / visibleLinkLength, (y2 - y1) / visibleLinkLength, aNodeBounds, visibleLinkLength);
            }
            if (visual.BPort != null)
            {
                if (fastDrag) PositionPortLabelDuringDrag(visual.BPort, x2, y2, (x1 - x2) / visibleLinkLength, (y1 - y2) / visibleLinkLength);
                else PositionPortLabel(visual.BPort, x2, y2, (x1 - x2) / visibleLinkLength, (y1 - y2) / visibleLinkLength, bNodeBounds, visibleLinkLength);
            }
            if (visual.PoeBolt != null)
            {
                var startX = x1 + (x2 - x1) * .1 - visual.PoeBolt.DesiredSize.Width / 2;
                var endX = x1 + (x2 - x1) * .9 - visual.PoeBolt.DesiredSize.Width / 2;
                var startY = y1 + (y2 - y1) * .1 - visual.PoeBolt.DesiredSize.Height / 2;
                var endY = y1 + (y2 - y1) * .9 - visual.PoeBolt.DesiredSize.Height / 2;
                if (fastDrag)
                {
                    Canvas.SetLeft(visual.PoeBolt, (startX + endX) / 2);
                    Canvas.SetTop(visual.PoeBolt, (startY + endY) / 2);
                }
                else
                {
                    visual.PoeBolt.BeginAnimation(Canvas.LeftProperty, null);
                    visual.PoeBolt.BeginAnimation(Canvas.TopProperty, null);
                    if (AnimationsEnabled())
                    {
                        visual.PoeBolt.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(startX, endX, TimeSpan.FromSeconds(1.8)) { RepeatBehavior = RepeatBehavior.Forever });
                        visual.PoeBolt.BeginAnimation(Canvas.TopProperty, new DoubleAnimation(startY, endY, TimeSpan.FromSeconds(1.8)) { RepeatBehavior = RepeatBehavior.Forever });
                    }
                    else
                    {
                        Canvas.SetLeft(visual.PoeBolt, (startX + endX) / 2);
                        Canvas.SetTop(visual.PoeBolt, (startY + endY) / 2);
                    }
                }
            }
        }

        static void PositionPortLabelDuringDrag(TextBlock label, double anchorX, double anchorY, double directionX, double directionY)
        {
            const double distance = 9;
            Canvas.SetLeft(label, anchorX + directionX * distance - label.DesiredSize.Width / 2);
            Canvas.SetTop(label, anchorY + directionY * distance - label.DesiredSize.Height / 2);
        }

        void PositionPortLabel(
            TextBlock label,
            double anchorX,
            double anchorY,
            double directionX,
            double directionY,
            Rect nodeBounds,
            double linkLength
        )
        {
            if (linkVisuals.Count == 1 && ReferenceEquals(label, linkVisuals[0].APort))
                occupiedPortLabelBounds.Clear();
            // Keep port captions clear of the complete node card, especially the
            // device name above compact switch faceplates. A little extra room is
            // needed because glyph overhang and display scaling extend beyond the
            // measured TextBlock rectangle.
            var blockedNodeBounds = items.Select(NodeBounds).Select(bounds =>
            {
                bounds.Inflate(12, 10);
                return bounds;
            }).ToList();
            var candidate = TopologyPortLabelLayout.Place(new Point(anchorX, anchorY), new Vector(directionX, directionY), label.DesiredSize, nodeBounds, linkLength, blockedNodeBounds, occupiedPortLabelBounds);
            var left = candidate.Left;
            var top = candidate.Top;
            var occupied = candidate; occupied.Inflate(3, 2);
            Canvas.SetLeft(label, left);
            Canvas.SetTop(label, top);
            occupiedPortLabelBounds.Add(occupied);
        }

        Border CreateFirewallTopologySurface(TopologyItem item, Brush accent, out Border statusIndicator)
        {
            var darkTheme = IsDarkTopologyTheme();
            var chassisColor = darkTheme ? Color.FromRgb(15, 19, 28) : Color.FromRgb(235, 240, 248);
            var slotBorderColor = darkTheme ? Color.FromRgb(189, 199, 215) : Color.FromRgb(93, 107, 128);
            var surface = new Border
            {
                Width = 132,
                Height = 27,
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(chassisColor),
                BorderBrush = accent,
                BorderThickness = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Center,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = accent is SolidColorBrush solid ? solid.Color : Color.FromRgb(112, 45, 187),
                    BlurRadius = 9,
                    ShadowDepth = 0,
                    Opacity = .4,
                },
            };
            var hardware = new Grid { Margin = new Thickness(2) };
            hardware.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(25) });
            hardware.ColumnDefinitions.Add(new ColumnDefinition());
            hardware.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(23) });

            var shieldBay = new Border
            {
                Background = accent,
                CornerRadius = new CornerRadius(3),
                Margin = new Thickness(0, 0, 3, 0),
            };
            var shieldCanvas = new Canvas { Width = 16, Height = 19 };
            shieldCanvas.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M8,1 L14,3.5 L14,9 C14,13.5 11.3,16.7 8,19 C4.7,16.7 2,13.5 2,9 L2,3.5 Z"),
                Stroke = Brushes.White,
                StrokeThickness = 1.3,
                Fill = Brushes.Transparent,
                StrokeLineJoin = PenLineJoin.Round,
            });
            shieldCanvas.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M5,9 L7.2,11.2 L11.5,6.8"),
                Stroke = Brushes.White,
                StrokeThickness = 1.4,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
            });
            shieldBay.Child = shieldCanvas;
            hardware.Children.Add(shieldBay);

            var filters = new UniformGrid
            {
                Columns = 3,
                Rows = 3,
                Margin = new Thickness(4, 2, 5, 2),
            };
            for (var index = 0; index < 9; index++)
                filters.Children.Add(new Border
                {
                    Margin = new Thickness(1),
                    CornerRadius = new CornerRadius(1),
                    Background = new SolidColorBrush(index % 2 == 0
                        ? Color.FromRgb(225, 72, 104)
                        : Color.FromRgb(111, 122, 142)),
                });
            Grid.SetColumn(filters, 1);
            hardware.Children.Add(filters);

            var ports = new StackPanel
            {
                Margin = new Thickness(2, 1, 0, 1),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ports.Children.Add(new Border
            {
                Height = 7,
                CornerRadius = new CornerRadius(1),
                BorderBrush = new SolidColorBrush(slotBorderColor),
                BorderThickness = new Thickness(1),
                ToolTip = "WAN",
            });
            ports.Children.Add(new Border
            {
                Height = 7,
                Margin = new Thickness(0, 2, 0, 0),
                CornerRadius = new CornerRadius(1),
                BorderBrush = new SolidColorBrush(slotBorderColor),
                BorderThickness = new Thickness(1),
                ToolTip = "LAN",
            });
            Grid.SetColumn(ports, 2);
            hardware.Children.Add(ports);

            statusIndicator = new Border
            {
                Width = 7,
                Height = 7,
                CornerRadius = new CornerRadius(4),
                Background = PollingBrush(item),
                BorderBrush = new SolidColorBrush(chassisColor),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(3, 2, 0, 0),
                ToolTip = PollingStatusText(item),
            };
            Panel.SetZIndex(statusIndicator, 5);
            hardware.Children.Add(statusIndicator);
            surface.Child = hardware;
            return surface;
        }

        bool IsDarkTopologyTheme()
        {
            var brush = TryFindResource("WindowBrush") as SolidColorBrush;
            if (brush == null)
                return AppSettings.Load().DarkMode;
            var color = brush.Color;
            return color.R * 0.2126 + color.G * 0.7152 + color.B * 0.0722 < 140;
        }

        void DrawNode(TopologyItem item)
        {
            if (
                nodeVisuals.Count > 0
                && !TopologyCanvas.Children.Contains(nodeVisuals.Values.First())
            )
                nodeVisuals.Clear();
            var size = NodeSize(item);
            var style = SelectedNodeStyle();
            var kind = TopologyDeviceIconKind(item);
            var accent = (Brush)FindResource("AccentBrush");
            var selection = (Brush)FindResource("SelectionBrush");
            var border = new Border
            {
                Width = size.Width,
                Height = size.Height,
                Background = Brushes.Transparent,
                Tag = item,
                ContextMenu = NodeMenu(item),
                ToolTip = "",
                Cursor = Cursors.SizeAll,
            };
            border.ToolTipOpening += (_, __) =>
            {
                if (border.ToolTip is string)
                    border.ToolTip = NodeToolTip(item);
            };
            ToolTipService.SetShowDuration(border, 60000);
            if (style == "A")
            {
                border.CornerRadius = new CornerRadius(14);
                border.Background = (Brush)FindResource("ElevatedBrush");
                border.BorderBrush = (Brush)FindResource("BorderBrush");
                border.BorderThickness = new Thickness(1);
                border.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 12,
                    ShadowDepth = 3,
                    Opacity = .2,
                };
                var panel = new Grid { Margin = new Thickness(12, 11, 12, 11) };
                panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });
                panel.ColumnDefinitions.Add(new ColumnDefinition());
                var iconSurface = new Border
                {
                    Width = 44,
                    Height = 44,
                    CornerRadius = new CornerRadius(12),
                    Background = selection,
                };
                iconSurface.Child = new DeviceTreeIcon
                {
                    Kind = kind,
                    Accent = accent,
                    Width = 27,
                    Height = 27,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var text = new StackPanel
                {
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                text.Children.Add(
                    new TextBlock
                    {
                        Text = item.Name,
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 13,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    }
                );
                text.Children.Add(
                    new TextBlock
                    {
                        Text = item.Host,
                        Foreground = (Brush)FindResource("SecondaryBrush"),
                        FontSize = 10,
                        Margin = new Thickness(0, 2, 0, 0),
                    }
                );
                text.Children.Add(
                    new TextBlock
                    {
                        Text = kind,
                        Foreground = accent,
                        FontSize = 9,
                        FontWeight = FontWeights.SemiBold,
                    }
                );
                Grid.SetColumn(text, 1);
                panel.Children.Add(iconSurface);
                panel.Children.Add(text);
                border.Child = panel;
            }
            else if (style == "B")
            {
                var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var shape = new Border
                {
                    Width = 94,
                    Height = 52,
                    CornerRadius = new CornerRadius(12, 12, 7, 7),
                    Background = selection,
                    BorderBrush = accent,
                    BorderThickness = new Thickness(2),
                    Effect = new System.Windows.Media.Effects.DropShadowEffect
                    {
                        Color = ((SolidColorBrush)accent).Color,
                        BlurRadius = 12,
                        ShadowDepth = 0,
                        Opacity = .35,
                    },
                };
                shape.Child = new DeviceTreeIcon
                {
                    Kind = kind,
                    Accent = accent,
                    Width = 34,
                    Height = 34,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                panel.Children.Add(shape);
                panel.Children.Add(
                    new TextBlock
                    {
                        Text = item.Name,
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 12,
                        TextAlignment = TextAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = 185,
                        Margin = new Thickness(0, 3, 0, 0),
                    }
                );
                panel.Children.Add(
                    new TextBlock
                    {
                        Text = item.Host + "  \u00B7  " + kind,
                        Foreground = (Brush)FindResource("SecondaryBrush"),
                        FontSize = 9,
                        TextAlignment = TextAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = 185,
                    }
                );
                border.Child = panel;
            }
            else if (style == "C")
            {
                border.CornerRadius = new CornerRadius(9);
                border.Background = (Brush)FindResource("ElevatedBrush");
                border.BorderBrush = (Brush)FindResource("BorderBrush");
                border.BorderThickness = new Thickness(1);
                border.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 9,
                    ShadowDepth = 2,
                    Opacity = .18,
                };
                var panel = new Grid();
                panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
                panel.ColumnDefinitions.Add(new ColumnDefinition());
                panel.Children.Add(
                    new Border { Background = accent, CornerRadius = new CornerRadius(9, 0, 0, 9) }
                );
                var iconSurface = new Border
                {
                    Width = 36,
                    Height = 36,
                    CornerRadius = new CornerRadius(8),
                    Background = selection,
                };
                iconSurface.Child = new DeviceTreeIcon
                {
                    Kind = kind,
                    Accent = accent,
                    Width = 22,
                    Height = 22,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(iconSurface, 1);
                panel.Children.Add(iconSurface);
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(
                    new TextBlock
                    {
                        Text = item.Name,
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 12,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    }
                );
                text.Children.Add(
                    new TextBlock
                    {
                        Text = item.Host + "  \u00B7  " + kind,
                        Foreground = (Brush)FindResource("SecondaryBrush"),
                        FontSize = 9,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    }
                );
                Grid.SetColumn(text, 2);
                panel.Children.Add(text);
                border.Child = panel;
            }
            else if (style == "D")
            {
                border.CornerRadius = new CornerRadius(8);
                border.Background = (Brush)FindResource("ElevatedBrush");
                border.BorderBrush = (Brush)FindResource("SecondaryBrush");
                border.BorderThickness = new Thickness(2);
                border.Padding = new Thickness(10, 8, 10, 8);
                border.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 10,
                    ShadowDepth = 3,
                    Opacity = .24,
                };
                var panel = new StackPanel();
                var head = new DockPanel();
                head.Children.Add(
                    new TextBlock
                    {
                        Text = item.Name,
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 12,
                    }
                );
                var host = new TextBlock
                {
                    Text = item.Host,
                    Foreground = (Brush)FindResource("SecondaryBrush"),
                    FontSize = 9,
                    HorizontalAlignment = HorizontalAlignment.Right,
                };
                DockPanel.SetDock(host, Dock.Right);
                head.Children.Add(host);
                panel.Children.Add(head);
                var ports = new UniformGrid
                {
                    Columns = 12,
                    Rows = 2,
                    Margin = new Thickness(0, 10, 0, 0),
                };
                for (var p = 0; p < 24; p++)
                    ports.Children.Add(
                        new Border
                        {
                            Height = 8,
                            Margin = new Thickness(1),
                            CornerRadius = new CornerRadius(1),
                            Background = p % 4 == 0 ? accent : (Brush)FindResource("BorderBrush"),
                        }
                    );
                panel.Children.Add(ports);
                border.Child = panel;
            }
            else if (style == "E")
            {
                var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var symbol = new Grid { Width = 74, Height = 62 };
                var hex = new Polygon
                {
                    Points = new PointCollection
                    {
                        new(18, 2),
                        new(56, 2),
                        new(73, 31),
                        new(56, 60),
                        new(18, 60),
                        new(1, 31),
                    },
                    Fill = selection,
                    Stroke = accent,
                    StrokeThickness = 2,
                    Effect = new System.Windows.Media.Effects.DropShadowEffect
                    {
                        Color = ((SolidColorBrush)accent).Color,
                        BlurRadius = 9,
                        ShadowDepth = 2,
                        Opacity = .28,
                    },
                };
                symbol.Children.Add(hex);
                symbol.Children.Add(
                    new DeviceTreeIcon
                    {
                        Kind = kind,
                        Accent = accent,
                        Width = 30,
                        Height = 30,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    }
                );
                panel.Children.Add(symbol);
                panel.Children.Add(
                    new TextBlock
                    {
                        Text = item.Name,
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 11,
                        TextAlignment = TextAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = 148,
                        Margin = new Thickness(0, 2, 0, 0),
                    }
                );
                panel.Children.Add(
                    new Border
                    {
                        Background = selection,
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(7, 1, 7, 1),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Child = new TextBlock
                        {
                            Text = item.Host,
                            Foreground = accent,
                            FontSize = 9,
                        },
                    }
                );
                border.Child = panel;
            }
            else if (style == "F")
            {
                var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var iconSurface = new Border
                {
                    Width = 52,
                    Height = 52,
                    CornerRadius = new CornerRadius(15),
                    Background = selection,
                    BorderBrush = accent,
                    BorderThickness = new Thickness(2),
                    Effect = new System.Windows.Media.Effects.DropShadowEffect
                    {
                        Color = ((SolidColorBrush)accent).Color,
                        BlurRadius = 10,
                        ShadowDepth = 0,
                        Opacity = .3,
                    },
                };
                iconSurface.Child = new DeviceTreeIcon
                {
                    Kind = kind,
                    Accent = accent,
                    Width = 31,
                    Height = 31,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                panel.Children.Add(iconSurface);
                panel.Children.Add(
                    new TextBlock
                    {
                        Text = item.Name,
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 10,
                        TextAlignment = TextAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = 110,
                        Margin = new Thickness(0, 4, 0, 0),
                    }
                );
                border.Child = panel;
            }
            else if (style == "G")
            {
                border.CornerRadius = new CornerRadius(12);
                border.Background = (Brush)FindResource("ElevatedBrush");
                border.BorderBrush = (Brush)FindResource("BorderBrush");
                border.BorderThickness = new Thickness(1);
                border.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 12,
                    ShadowDepth = 3,
                    Opacity = .22,
                };
                var panel = new Grid();
                panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
                panel.ColumnDefinitions.Add(new ColumnDefinition());
                var front = new UniformGrid
                {
                    Columns = 5,
                    Rows = 3,
                    Margin = new Thickness(12),
                    Background = new SolidColorBrush(Color.FromRgb(24, 29, 40)),
                };
                for (var p = 0; p < 15; p++)
                    front.Children.Add(
                        new Border
                        {
                            Width = 7,
                            Height = 5,
                            Margin = new Thickness(2),
                            CornerRadius = new CornerRadius(1),
                            Background =
                                p % 3 == 0
                                    ? accent
                                    : new SolidColorBrush(Color.FromRgb(43, 211, 225)),
                        }
                    );
                panel.Children.Add(front);
                var text = new StackPanel
                {
                    Margin = new Thickness(12, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                text.Children.Add(
                    new TextBlock
                    {
                        Text = item.Name,
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 12,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    }
                );
                text.Children.Add(
                    new TextBlock
                    {
                        Text = item.Host,
                        Foreground = (Brush)FindResource("SecondaryBrush"),
                        FontSize = 10,
                    }
                );
                text.Children.Add(
                    new TextBlock
                    {
                        Text = kind,
                        Foreground = accent,
                        FontSize = 9,
                    }
                );
                Grid.SetColumn(text, 1);
                panel.Children.Add(text);
                border.Child = panel;
            }
            else if (style == "H")
            {
                border.CornerRadius = new CornerRadius(size.Width / 2);
                border.Background = selection;
                border.BorderBrush = accent;
                border.BorderThickness = new Thickness(2);
                border.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = ((SolidColorBrush)accent).Color,
                    BlurRadius = 14,
                    ShadowDepth = 0,
                    Opacity = .35,
                };
                var panel = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                panel.Children.Add(
                    new DeviceTreeIcon
                    {
                        Kind = kind,
                        Accent = accent,
                        Width = 34,
                        Height = 34,
                        HorizontalAlignment = HorizontalAlignment.Center,
                    }
                );
                panel.Children.Add(
                    new TextBlock
                    {
                        Text = item.Name,
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 10,
                        TextAlignment = TextAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = 106,
                        Margin = new Thickness(0, 4, 0, 0),
                    }
                );
                panel.Children.Add(
                    new TextBlock
                    {
                        Text = item.Host,
                        Foreground = (Brush)FindResource("SecondaryBrush"),
                        FontSize = 8,
                        TextAlignment = TextAlignment.Center,
                    }
                );
                border.Child = panel;
            }
            else if (style == "I")
            {
                border.CornerRadius = new CornerRadius(10, 22, 22, 10);
                border.Background = (Brush)FindResource("ElevatedBrush");
                border.BorderBrush = (Brush)FindResource("BorderBrush");
                border.BorderThickness = new Thickness(1);
                border.Padding = new Thickness(10);
                border.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 11,
                    ShadowDepth = 3,
                    Opacity = .2,
                };
                var panel = new Grid();
                panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
                panel.ColumnDefinitions.Add(new ColumnDefinition());
                panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
                var iconSurface = new Border
                {
                    Width = 50,
                    Height = 50,
                    CornerRadius = new CornerRadius(8),
                    Background = selection,
                };
                iconSurface.Child = new DeviceTreeIcon
                {
                    Kind = kind,
                    Accent = accent,
                    Width = 30,
                    Height = 30,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                panel.Children.Add(iconSurface);
                var text = new StackPanel
                {
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                text.Children.Add(
                    new TextBlock
                    {
                        Text = item.Name,
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 12,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    }
                );
                text.Children.Add(
                    new TextBlock
                    {
                        Text = item.Host,
                        Foreground = (Brush)FindResource("SecondaryBrush"),
                        FontSize = 9,
                    }
                );
                text.Children.Add(
                    new TextBlock
                    {
                        Text = kind,
                        Foreground = accent,
                        FontSize = 9,
                    }
                );
                Grid.SetColumn(text, 1);
                panel.Children.Add(text);
                var status = new Border
                {
                    Width = 6,
                    Height = 42,
                    CornerRadius = new CornerRadius(5),
                    Background = new SolidColorBrush(Color.FromRgb(34, 197, 94)),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(status, 2);
                panel.Children.Add(status);
                border.Child = panel;
            }
            else if (style == "J")
            {
                border.CornerRadius = new CornerRadius(28);
                border.Background = (Brush)FindResource("ElevatedBrush");
                border.BorderBrush = (Brush)FindResource("BorderBrush");
                border.BorderThickness = new Thickness(1);
                border.Padding = new Thickness(7, 5, 12, 5);
                border.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 8,
                    ShadowDepth = 2,
                    Opacity = .18,
                };
                var panel = new Grid();
                panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
                panel.ColumnDefinitions.Add(new ColumnDefinition());
                var iconSurface = new Border
                {
                    Width = 42,
                    Height = 42,
                    CornerRadius = new CornerRadius(21),
                    Background = selection,
                };
                iconSurface.Child = new DeviceTreeIcon
                {
                    Kind = kind,
                    Accent = accent,
                    Width = 23,
                    Height = 23,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                panel.Children.Add(iconSurface);
                var text = new StackPanel
                {
                    Margin = new Thickness(7, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                text.Children.Add(
                    new TextBlock
                    {
                        Text = item.Name,
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 11,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    }
                );
                text.Children.Add(
                    new TextBlock
                    {
                        Text = item.Host,
                        Foreground = (Brush)FindResource("SecondaryBrush"),
                        FontSize = 8,
                    }
                );
                Grid.SetColumn(text, 1);
                panel.Children.Add(text);
                border.Child = panel;
            }
            else if (style == "K")
            {
                var panel = new Grid();
                var shield = new Polygon
                {
                    Points = new PointCollection
                    {
                        new(12, 2),
                        new(132, 2),
                        new(142, 15),
                        new(132, 82),
                        new(72, 108),
                        new(12, 82),
                        new(2, 15),
                    },
                    Fill = (Brush)FindResource("ElevatedBrush"),
                    Stroke = accent,
                    StrokeThickness = 2,
                    Effect = new System.Windows.Media.Effects.DropShadowEffect
                    {
                        Color = ((SolidColorBrush)accent).Color,
                        BlurRadius = 10,
                        ShadowDepth = 2,
                        Opacity = .3,
                    },
                };
                panel.Children.Add(shield);
                var content = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 5, 8, 18),
                };
                content.Children.Add(
                    new DeviceTreeIcon
                    {
                        Kind = kind,
                        Accent = accent,
                        Width = 28,
                        Height = 28,
                        HorizontalAlignment = HorizontalAlignment.Center,
                    }
                );
                content.Children.Add(
                    new TextBlock
                    {
                        Text = item.Name,
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 10,
                        TextAlignment = TextAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = 125,
                        Margin = new Thickness(0, 3, 0, 0),
                    }
                );
                content.Children.Add(
                    new TextBlock
                    {
                        Text = item.Host,
                        Foreground = (Brush)FindResource("SecondaryBrush"),
                        FontSize = 8,
                        TextAlignment = TextAlignment.Center,
                    }
                );
                panel.Children.Add(content);
                border.Child = panel;
            }
            else if (style == "L")
            {
                var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var disc = new Border
                {
                    Width = 92,
                    Height = 92,
                    CornerRadius = new CornerRadius(46),
                    Background = (Brush)FindResource("ElevatedBrush"),
                    BorderBrush = (Brush)FindResource("BorderBrush"),
                    BorderThickness = new Thickness(1),
                    Effect = new System.Windows.Media.Effects.DropShadowEffect
                    {
                        Color = Colors.Black,
                        BlurRadius = 13,
                        ShadowDepth = 5,
                        Opacity = .24,
                    },
                };
                disc.Child = new DeviceTreeIcon
                {
                    Kind = kind,
                    Accent = accent,
                    Width = 42,
                    Height = 42,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                panel.Children.Add(disc);
                panel.Children.Add(
                    new Border
                    {
                        Background = (Brush)FindResource("ElevatedBrush"),
                        BorderBrush = (Brush)FindResource("BorderBrush"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(9, 2, 9, 2),
                        Margin = new Thickness(0, -8, 0, 0),
                        Child = new TextBlock
                        {
                            Text = item.Name,
                            FontWeight = FontWeights.SemiBold,
                            FontSize = 9,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            MaxWidth = 112,
                        },
                    }
                );
                border.Child = panel;
            }
            else if (style == "M")
            {
                border.CornerRadius = new CornerRadius(12);
                border.Background = new SolidColorBrush(Color.FromRgb(20, 25, 35));
                border.BorderBrush = (Brush)FindResource("BorderBrush");
                border.BorderThickness = new Thickness(1);
                border.Padding = new Thickness(12, 9, 12, 9);
                border.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 12,
                    ShadowDepth = 3,
                    Opacity = .28,
                };
                var panel = new StackPanel();
                var head = new DockPanel();
                var icon = new DeviceTreeIcon
                {
                    Kind = kind,
                    Accent = accent,
                    Width = 21,
                    Height = 21,
                    Margin = new Thickness(0, 0, 8, 0),
                };
                head.Children.Add(icon);
                head.Children.Add(
                    new TextBlock
                    {
                        Text = item.Name,
                        Foreground = Brushes.White,
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 11,
                    }
                );
                var host = new TextBlock
                {
                    Text = item.Host,
                    Foreground = new SolidColorBrush(Color.FromRgb(181, 191, 208)),
                    FontSize = 9,
                };
                DockPanel.SetDock(host, Dock.Right);
                head.Children.Add(host);
                panel.Children.Add(head);
                var ports = new UniformGrid { Columns = 12, Margin = new Thickness(0, 11, 0, 0) };
                for (var p = 0; p < 12; p++)
                    ports.Children.Add(
                        new Border
                        {
                            Height = 10,
                            Margin = new Thickness(1),
                            CornerRadius = new CornerRadius(1),
                            Background =
                                p % 4 == 0
                                    ? accent
                                    : new SolidColorBrush(Color.FromRgb(71, 85, 105)),
                        }
                    );
                panel.Children.Add(ports);
                border.Child = panel;
            }
            else if (style == "N")
            {
                var panel = new Grid { Margin = new Thickness(8, 12, 8, 5) };
                panel.Children.Add(
                    new Border
                    {
                        Margin = new Thickness(18, -10, 18, 10),
                        CornerRadius = new CornerRadius(12),
                        Background = (Brush)FindResource("BorderBrush"),
                        Opacity = .65,
                    }
                );
                panel.Children.Add(
                    new Border
                    {
                        Margin = new Thickness(9, -5, 9, 5),
                        CornerRadius = new CornerRadius(12),
                        Background = (Brush)FindResource("ElevatedBrush"),
                        BorderBrush = (Brush)FindResource("BorderBrush"),
                        BorderThickness = new Thickness(1),
                    }
                );
                var card = new Grid
                {
                    Background = (Brush)FindResource("ElevatedBrush"),
                    Margin = new Thickness(0),
                };
                card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
                card.ColumnDefinitions.Add(new ColumnDefinition());
                var iconSurface = new Border
                {
                    Width = 44,
                    Height = 44,
                    CornerRadius = new CornerRadius(10),
                    Background = selection,
                    Margin = new Thickness(7),
                };
                iconSurface.Child = new DeviceTreeIcon
                {
                    Kind = kind,
                    Accent = accent,
                    Width = 26,
                    Height = 26,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                card.Children.Add(iconSurface);
                var text = new StackPanel
                {
                    Margin = new Thickness(8, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                text.Children.Add(
                    new TextBlock
                    {
                        Text = item.Name,
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 11,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    }
                );
                text.Children.Add(
                    new TextBlock
                    {
                        Text = item.Host,
                        Foreground = (Brush)FindResource("SecondaryBrush"),
                        FontSize = 9,
                    }
                );
                text.Children.Add(
                    new TextBlock
                    {
                        Text = "Cluster / stack",
                        Foreground = accent,
                        FontSize = 8,
                    }
                );
                Grid.SetColumn(text, 1);
                card.Children.Add(text);
                panel.Children.Add(card);
                border.Child = panel;
            }
            else
            {
                var code = DeviceFaceplateCode(item);
                var panel = new StackPanel();
                panel.Children.Add(
                    new TextBlock
                    {
                        Text = NodeLabel(item),
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 10,
                        TextAlignment = TextAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = 130,
                        Height = 16,
                        Margin = new Thickness(0, 0, 0, 3),
                    }
                );
                if (!IsSwitchNode(item))
                {
                    var firewall = string.Equals(kind, "Firewall", StringComparison.OrdinalIgnoreCase);
                    if (firewall)
                    {
                        var firewallSurface = CreateFirewallTopologySurface(item, accent, out var firewallStatus);
                        pollingIndicators[item] = firewallStatus;
                        panel.Children.Add(firewallSurface);
                        border.Child = panel;
                    }
                    else
                    {
                    var iconSurface = new Border
                    {
                        Width = 38,
                        Height = 38,
                        CornerRadius = new CornerRadius(11),
                        Background = selection,
                        BorderBrush = accent,
                        BorderThickness = new Thickness(2),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Effect = new System.Windows.Media.Effects.DropShadowEffect
                        {
                            Color = ((SolidColorBrush)accent).Color,
                            BlurRadius = 8,
                            ShadowDepth = 0,
                            Opacity = .3,
                        },
                    };
                    var iconHost = new Grid();
                    iconHost.Children.Add(new DeviceTreeIcon
                    {
                        Kind = kind,
                        Accent = accent,
                        Width = 24,
                        Height = 24,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    });
                    var iconStatus = new Border
                    {
                        Width = 8,
                        Height = 8,
                        CornerRadius = new CornerRadius(4),
                        Background = PollingBrush(item),
                        BorderBrush = (Brush)FindResource("SurfaceBrush"),
                        BorderThickness = new Thickness(1.25),
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Bottom,
                        Margin = new Thickness(0, 0, 2, 2),
                        ToolTip = PollingStatusText(item),
                    };
                    Panel.SetZIndex(iconStatus, 5);
                    iconHost.Children.Add(iconStatus);
                    iconSurface.Child = iconHost;
                    pollingIndicators[item] = iconStatus;
                    panel.Children.Add(iconSurface);
                    border.Child = panel;
                    }
                }
                else
                {
                    if (LargeTopologyMode())
                    {
                        var compactChassis = CreateCompactSwitchTopologySurface(item, accent, out var compactStatus);
                        pollingIndicators[item] = compactStatus;
                        panel.Children.Add(compactChassis);
                        border.Child = panel;
                    }
                    else
                    {
                    var darkTheme = IsDarkTopologyTheme();
                    var chassisColor = darkTheme ? Color.FromRgb(15, 19, 28) : Color.FromRgb(235, 240, 248);
                    var portColor = darkTheme ? Color.FromRgb(10, 13, 19) : Color.FromRgb(210, 219, 232);
                    var moduleColor = darkTheme ? Color.FromRgb(12, 16, 24) : Color.FromRgb(222, 229, 239);
                    var slotBorderColor = darkTheme ? Color.FromRgb(167, 177, 195) : Color.FromRgb(87, 101, 122);
                    var chassis = new Border
                    {
                        Height = 27,
                        CornerRadius = new CornerRadius(5),
                        Background = new SolidColorBrush(chassisColor),
                        BorderBrush = accent,
                        BorderThickness = new Thickness(2),
                        Effect = new System.Windows.Media.Effects.DropShadowEffect
                        {
                            Color = ((SolidColorBrush)accent).Color,
                            BlurRadius = 9,
                            ShadowDepth = 0,
                            Opacity = .45,
                        },
                    };
                    var hardware = new Grid { Margin = new Thickness(2) };
                    hardware.ColumnDefinitions.Add(
                        new ColumnDefinition { Width = new GridLength(20) }
                    );
                    hardware.ColumnDefinitions.Add(
                        new ColumnDefinition { Width = new GridLength(62) }
                    );
                    hardware.ColumnDefinitions.Add(new ColumnDefinition());
                    var familyBay = new Border
                    {
                        CornerRadius = new CornerRadius(2),
                        Background = accent,
                    };
                    var familyStack = new StackPanel
                    {
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    var faceplateStatus = new Border
                    {
                        Width = 5,
                        Height = 5,
                        CornerRadius = new CornerRadius(3),
                        Background = PollingBrush(item),
                        Margin = new Thickness(0, 0, 0, 2),
                        ToolTip = PollingStatusText(item),
                    };
                    familyStack.Children.Add(faceplateStatus);
                    pollingIndicators[item] = faceplateStatus;
                    if (code == "SW")
                        familyStack.Children.Add(
                            new DeviceTreeIcon
                            {
                                Kind = kind,
                                Accent = Brushes.White,
                                Width = 13,
                                Height = 13,
                                HorizontalAlignment = HorizontalAlignment.Center,
                            }
                        );
                    else
                        familyStack.Children.Add(
                            new TextBlock
                            {
                                Text = code,
                                Foreground = Brushes.White,
                                FontSize = 8,
                                FontWeight = FontWeights.Bold,
                                HorizontalAlignment = HorizontalAlignment.Center,
                            }
                        );
                    familyBay.Child = familyStack;
                    hardware.Children.Add(familyBay);
                    var ports = new UniformGrid
                    {
                        Columns = 6,
                        Rows = 2,
                        Margin = new Thickness(5, 5, 5, 5),
                    };
                    for (var p = 0; p < 12; p++)
                        ports.Children.Add(
                            new Border
                            {
                                Margin = new Thickness(1),
                                Background = new SolidColorBrush(portColor),
                                BorderBrush = new SolidColorBrush(slotBorderColor),
                                BorderThickness = new Thickness(1),
                            }
                        );
                    Grid.SetColumn(ports, 1);
                    hardware.Children.Add(ports);
                    var modules = new Grid { Margin = new Thickness(1, 5, 0, 5) };
                    modules.ColumnDefinitions.Add(new ColumnDefinition());
                    modules.ColumnDefinitions.Add(new ColumnDefinition());
                    modules.ColumnDefinitions.Add(
                        new ColumnDefinition { Width = new GridLength(24) }
                    );
                    for (var m = 0; m < 3; m++)
                    {
                        var module = new Border
                        {
                            Margin = new Thickness(2, 0, 2, 0),
                            Background = new SolidColorBrush(moduleColor),
                            BorderBrush = new SolidColorBrush(slotBorderColor),
                            BorderThickness = new Thickness(1),
                        };
                        Grid.SetColumn(module, m);
                        modules.Children.Add(module);
                    }
                    Grid.SetColumn(modules, 2);
                    hardware.Children.Add(modules);
                    chassis.Child = hardware;
                    panel.Children.Add(chassis);
                    border.Child = panel;
                    }
                }
            }
            if (item.IsisAreaBoundary)
                ApplyIsisBoundaryVisual(border);
            if (!pollingIndicators.ContainsKey(item))
                AttachPollingIndicator(border, item);
            AttachPollingDisplay(border, item);
            border.PreviewMouseLeftButtonDown += Node_MouseDown;
            border.PreviewMouseRightButtonDown += Node_RightMouseDown;
            border.PreviewMouseMove += Node_MouseMove;
            border.PreviewMouseLeftButtonUp += Node_MouseUp;
            Canvas.SetLeft(border, item.X);
            Canvas.SetTop(border, item.Y);
            if (LargeTopologyMode())
                border.Effect = null;
            TopologyCanvas.Children.Add(border);
            nodeVisuals[item] = border;
            ApplyNodeSelectionVisual(border, item);
        }

        Border CreateCompactSwitchTopologySurface(
            TopologyItem item,
            Brush accent,
            out Border status)
        {
            var darkTheme = IsDarkTopologyTheme();
            var chassis = new Border
            {
                Height = 27,
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(darkTheme
                    ? Color.FromRgb(15, 19, 28)
                    : Color.FromRgb(235, 240, 248)),
                BorderBrush = accent,
                BorderThickness = new Thickness(1.5),
            };
            var content = new Grid { Margin = new Thickness(5, 2, 5, 2) };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            content.ColumnDefinitions.Add(new ColumnDefinition());
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            status = new Border
            {
                Width = 6,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = PollingBrush(item),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = PollingStatusText(item),
            };
            content.Children.Add(status);
            var switchIcon = new DeviceTreeIcon
            {
                // Large topologies deliberately use one neutral switch symbol.
                // Product family (FE, SE, VOSS, Summit, etc.) remains available
                // in the tooltip but does not alter the compact node surface.
                Kind = "Switch",
                Accent = accent,
                Width = 54,
                Height = 13,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(switchIcon, 1);
            content.Children.Add(switchIcon);
            chassis.Child = content;
            return chassis;
        }

        void AttachPollingDisplay(Border node, TopologyItem item)
        {
            var content = node.Child;
            node.Child = null;
            var host = new Grid { Tag = "PollingDisplayHost" };
            if (content != null)
                host.Children.Add(content);
            var halo = new Border
            {
                Margin = new Thickness(0),
                CornerRadius = new CornerRadius(7),
                BorderBrush = PollingBrush(item),
                BorderThickness = new Thickness(2.5),
                IsHitTestVisible = false,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = ((SolidColorBrush)PollingBrush(item)).Color,
                    BlurRadius = 7,
                    ShadowDepth = 0,
                    Opacity = .45,
                },
            };
            var symbolText = new TextBlock
            {
                Text = PollingSymbol(item),
                Foreground = Brushes.White,
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var symbol = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(8),
                Background = PollingBrush(item),
                BorderBrush = (Brush)FindResource("SurfaceBrush"),
                BorderThickness = new Thickness(1.25),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(-5, -5, 0, 0),
                IsHitTestVisible = false,
                Child = symbolText,
            };
            var labelText = new TextBlock
            {
                Text = PollingCompactStatus(item),
                Foreground = PollingLabelForeground(item),
                FontSize = 9,
                FontWeight = FontWeights.SemiBold,
            };
            var label = new Border
            {
                Background = PollingBrush(item),
                BorderBrush = (Brush)FindResource("SurfaceBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 2, 6, 2),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -17, -4, 0),
                IsHitTestVisible = false,
                Child = labelText,
            };
            Panel.SetZIndex(halo, 30);
            Panel.SetZIndex(symbol, 31);
            Panel.SetZIndex(label, 31);
            host.Children.Add(halo);
            host.Children.Add(symbol);
            host.Children.Add(label);
            node.Child = host;
            pollingHalos[item] = halo;
            pollingSymbols[item] = symbol;
            pollingSymbolTexts[item] = symbolText;
            pollingLabels[item] = label;
            pollingLabelTexts[item] = labelText;
            UpdatePollingDisplayVisibility(item);
        }

        string PollingSymbol(TopologyItem item)
        {
            if (!item.LastPolled.HasValue)
                return "\u2026";
            if (item.PingReachable == true && item.SnmpReachable == true)
                return "\u2713";
            if (item.PingReachable == true)
                return "!";
            if (item.SnmpReachable == true)
                return "S";
            return item.ConsecutivePollFailures >= 2 ? "\u00D7" : "?";
        }

        string PollingCompactStatus(TopologyItem item)
        {
            if (!item.LastPolled.HasValue)
                return "Not checked";
            if (item.PingReachable == true && item.SnmpReachable == true)
                return "Online";
            if (item.PingReachable == true)
                return "Ping only";
            if (item.SnmpReachable == true)
                return "SNMP only";
            return item.ConsecutivePollFailures >= 2 ? "Offline" : "Checking";
        }

        void UpdatePollingDisplayVisibility(TopologyItem item)
        {
            var pollingEnabled = pollingToggle?.IsChecked == true && !item.PollingExcluded;
            var mode = PollingDisplayMode();
            if (pollingIndicators.TryGetValue(item, out var dot))
                dot.Visibility = pollingEnabled && mode == "Dot" ? Visibility.Visible : Visibility.Collapsed;
            if (pollingHalos.TryGetValue(item, out var halo))
                halo.Visibility = pollingEnabled && mode == "Halo" ? Visibility.Visible : Visibility.Collapsed;
            if (pollingSymbols.TryGetValue(item, out var symbol))
                symbol.Visibility = pollingEnabled && mode == "Halo" ? Visibility.Visible : Visibility.Collapsed;
            if (pollingLabels.TryGetValue(item, out var label))
                label.Visibility = pollingEnabled && mode == "Label" ? Visibility.Visible : Visibility.Collapsed;
        }

        void ApplyIsisBoundaryVisual(Border node)
        {
            var content = node.Child;
            node.Child = null;
            var color = Color.FromRgb(250, 204, 21);
            var host = new Grid { Tag = "IsisAreaBoundaryHost" };
            if (content != null)
                host.Children.Add(content);
            var outline = new Border
            {
                Tag = "IsisAreaBoundaryOutline",
                Margin = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                BorderBrush = new SolidColorBrush(color),
                BorderThickness = new Thickness(2),
                IsHitTestVisible = false,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = color,
                    BlurRadius = 7,
                    ShadowDepth = 0,
                    Opacity = .55,
                },
            };
            var badge = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(66, 52, 8)),
                BorderBrush = new SolidColorBrush(color),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(4, 1, 4, 1),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -5, -5, 0),
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = "AB",
                    Foreground = Brushes.White,
                    FontSize = 8,
                    FontWeight = FontWeights.Bold,
                },
            };
            Panel.SetZIndex(outline, 20);
            Panel.SetZIndex(badge, 21);
            host.Children.Add(outline);
            host.Children.Add(badge);
            node.Child = host;
        }

        void AttachPollingIndicator(Border node, TopologyItem item)
        {
            var content = node.Child;
            node.Child = null;
            var host = new Grid();
            if (content != null)
                host.Children.Add(content);
            var indicator = new Border
            {
                Width = 9,
                Height = 9,
                CornerRadius = new CornerRadius(5),
                Background = PollingBrush(item),
                BorderBrush = (Brush)FindResource("SurfaceBrush"),
                BorderThickness = new Thickness(1.5),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(2),
                ToolTip = PollingStatusText(item),
            };
            Panel.SetZIndex(indicator, 5);
            host.Children.Add(indicator);
            node.Child = host;
            pollingIndicators[item] = indicator;
        }

        Brush PollingBrush(TopologyItem item)
        {
            if (!item.PingReachable.HasValue || !item.SnmpReachable.HasValue)
                return new SolidColorBrush(Color.FromRgb(126, 135, 151));
            if (item.PingReachable == true && item.SnmpReachable == true)
                return new SolidColorBrush(Color.FromRgb(45, 210, 94));
            if (item.PingReachable == true)
                return new SolidColorBrush(Color.FromRgb(245, 158, 11));
            if (item.SnmpReachable == true)
                return new SolidColorBrush(Color.FromRgb(234, 190, 32));
            return item.ConsecutivePollFailures >= 2
                ? new SolidColorBrush(Color.FromRgb(239, 68, 68))
                : new SolidColorBrush(Color.FromRgb(126, 135, 151));
        }

        Brush PollingLabelForeground(TopologyItem item)
        {
            // Online, Ping-only and SNMP-only use deliberately bright status
            // surfaces. A dark foreground provides substantially better
            // contrast in both application themes than white text does.
            if (item.PingReachable == true || item.SnmpReachable == true)
                return new SolidColorBrush(Color.FromRgb(15, 23, 42));
            return Brushes.White;
        }

        string PollingStatusText(TopologyItem item)
        {
            if (item.PollingExcluded)
                return "Excluded from device polling";
            if (!item.LastPolled.HasValue)
                return "Status not checked";
            var ping = item.PingReachable == true ? "reachable" : "unreachable";
            var snmp = item.SnmpReachable == true ? "reachable" : "unreachable";
            var history = PollingHistoryText(item);
            return $"Ping: {ping}\nSNMP: {snmp}\nLast check: {item.LastPolled:HH:mm:ss}"
                + (string.IsNullOrWhiteSpace(history) ? "" : "\n" + history);
        }

        static string PollingHistoryText(TopologyItem item)
        {
            if (item == null)
                return "";
            if (item.ConsecutivePollFailures >= 2 && item.PingReachable != true && item.SnmpReachable != true)
            {
                var since = item.OfflineSince ?? item.LastPolled;
                var text = since.HasValue ? $"Offline since: {since:yyyy-MM-dd HH:mm:ss}" : "Offline";
                if (item.LastSuccessfulPoll.HasValue)
                    text += $"\nLast successful: {item.LastSuccessfulPoll:yyyy-MM-dd HH:mm:ss}";
                return text;
            }
            return item.LastSuccessfulPoll.HasValue
                ? $"Last successful: {item.LastSuccessfulPoll:yyyy-MM-dd HH:mm:ss}"
                : "";
        }

        void UpdatePollingIndicator(TopologyItem item)
        {
            var brush = PollingBrush(item);
            if (pollingIndicators.TryGetValue(item, out var indicator))
            {
                indicator.Background = brush;
                indicator.ToolTip = PollingStatusText(item);
            }
            if (pollingHalos.TryGetValue(item, out var halo))
            {
                halo.BorderBrush = brush;
                if (halo.Effect is System.Windows.Media.Effects.DropShadowEffect glow
                    && brush is SolidColorBrush solid)
                    glow.Color = solid.Color;
            }
            if (pollingSymbols.TryGetValue(item, out var symbol))
                symbol.Background = brush;
            if (pollingSymbolTexts.TryGetValue(item, out var symbolText))
                symbolText.Text = PollingSymbol(item);
            if (pollingLabels.TryGetValue(item, out var label))
                label.Background = brush;
            if (pollingLabelTexts.TryGetValue(item, out var labelText))
            {
                labelText.Text = PollingCompactStatus(item);
                labelText.Foreground = PollingLabelForeground(item);
            }
            UpdatePollingDisplayVisibility(item);
            if (pollingTooltipDots.TryGetValue(item, out var dot))
                dot.Background = brush;
            if (pollingTooltipTexts.TryGetValue(item, out var text))
                text.Text = PollingHeaderDetail(item);
            if (pollingHeaderBadges.TryGetValue(item, out var badge))
            {
                badge.Background = brush;
                badge.ToolTip = PollingStatusText(item);
            }
            if (pollingHeaderBadgeTexts.TryGetValue(item, out var badgeText))
            {
                badgeText.Text = PollingOverallStatus(item);
                badgeText.Foreground = PollingLabelForeground(item);
            }
            UpdatePollingOfflineVisual(item);
        }

        void UpdatePollingOfflineVisual(TopologyItem item)
        {
            if (!nodeVisuals.TryGetValue(item, out var node))
                return;
            var offline = pollingToggle?.IsChecked == true
                && PollingOverallStatus(item) == "Offline";
            if (SelectedNodeStyle() == "O" && node.Child is Grid host)
            {
                var outline = host.Children.OfType<Rectangle>()
                    .FirstOrDefault(x => Equals(x.Tag, "PollingOfflineOutline"));
                if (outline == null)
                {
                    outline = new Rectangle
                    {
                        Tag = "PollingOfflineOutline",
                        Margin = new Thickness(.5),
                        RadiusX = 7,
                        RadiusY = 7,
                        Stroke = new SolidColorBrush(Color.FromRgb(239, 68, 68)),
                        StrokeThickness = 2.5,
                        IsHitTestVisible = false,
                        Visibility = Visibility.Collapsed,
                        Effect = new System.Windows.Media.Effects.DropShadowEffect
                        {
                            Color = Color.FromRgb(239, 68, 68),
                            BlurRadius = 9,
                            ShadowDepth = 0,
                            Opacity = .55,
                        },
                    };
                    host.Children.Add(outline);
                }
                outline.Visibility = offline ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        string PollingOverallStatus(TopologyItem item)
        {
            if (item.PollingExcluded)
                return "Not checked";
            if (!item.LastPolled.HasValue)
                return "Not checked";
            if (item.PingReachable == true && item.SnmpReachable == true)
                return "Online";
            if (item.PingReachable == true)
                return "Ping only";
            if (item.SnmpReachable == true)
                return "SNMP only";
            return item.ConsecutivePollFailures >= 2 ? "Offline" : "Checking";
        }

        string PollingStatusDetail(TopologyItem item)
        {
            if (!item.LastPolled.HasValue)
                return "Not checked \u00B7 Enable device polling to retrieve status";
            var overall = item.PingReachable == true && item.SnmpReachable == true
                ? "Online"
                : item.PingReachable == true
                    ? "Ping reachable \u00B7 SNMP unavailable"
                    : item.SnmpReachable == true
                        ? "SNMP reachable \u00B7 Ping unavailable"
                        : item.ConsecutivePollFailures >= 2
                            ? "Offline"
                            : "Unreachable \u00B7 awaiting confirmation";
            var ping = item.PingReachable == true ? "reachable" : "unreachable";
            var snmp = item.SnmpReachable == true ? "reachable" : "unreachable";
            var failures = item.ConsecutivePollFailures > 0
                ? $" \u00B7 Failures: {item.ConsecutivePollFailures}"
                : "";
            var history = PollingHistoryText(item);
            return $"{overall}\nPing: {ping} \u00B7 SNMP: {snmp}\nLast check: {item.LastPolled:yyyy-MM-dd HH:mm:ss}{failures}"
                + (string.IsNullOrWhiteSpace(history) ? "" : "\n" + history);
        }

        string PollingHeaderDetail(TopologyItem item)
        {
            if (!item.LastPolled.HasValue)
                return "Waiting for first check";
            var ping = item.PingReachable == true ? "Ping reachable" : "Ping unavailable";
            var snmp = item.SnmpReachable == true ? "SNMP reachable" : "SNMP unavailable";
            var failures = item.ConsecutivePollFailures > 0
                ? $" · {item.ConsecutivePollFailures} failure(s)"
                : "";
            var detail = $"{ping} · {snmp}\nChecked {item.LastPolled:yyyy-MM-dd HH:mm:ss}{failures}";
            if (item.LastSuccessfulPoll.HasValue
                && item.LastSuccessfulPoll.Value != item.LastPolled.Value)
                detail += $"\nLast successful {item.LastSuccessfulPoll:yyyy-MM-dd HH:mm:ss}";
            return detail;
        }

        object NodeToolTip(TopologyItem i)
        {
            var root = new StackPanel { Width = 440 };
            var header = new Grid { Margin = new Thickness(3, 1, 3, 8) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var iconSurface = new Border
            {
                Width = 40,
                Height = 40,
                CornerRadius = new CornerRadius(10),
                Background = (Brush)FindResource("SelectionBrush"),
            };
            iconSurface.Child = new DeviceTreeIcon
            {
                Kind = TopologyDeviceIconKind(i),
                Accent = (Brush)FindResource("AccentBrush"),
                Width = 22,
                Height = 22,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var title = new StackPanel
            {
                Margin = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            title.Children.Add(
                new TextBlock
                {
                    Text = i.Name,
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                }
            );
            title.Children.Add(
                new TextBlock
                {
                    Text = i.SnmpReadable ? "SNMP device" : "LLDP neighbor information",
                    Foreground = (Brush)FindResource("SecondaryBrush"),
                    FontSize = 10,
                    Margin = new Thickness(0, 3, 0, 0),
                }
            );
            Grid.SetColumn(title, 1);
            var statusBadgeText = new TextBlock
            {
                Text = PollingOverallStatus(i),
                Foreground = PollingLabelForeground(i),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var statusBadge = new Border
            {
                Background = PollingBrush(i),
                BorderBrush = PollingLabelForeground(i),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(11, 5, 11, 5),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = PollingStatusText(i),
                Child = statusBadgeText,
                Visibility = pollingToggle?.IsChecked == true && !i.PollingExcluded
                    ? Visibility.Visible
                    : Visibility.Collapsed,
            };
            var headerStatusText = new TextBlock
            {
                Text = PollingHeaderDetail(i),
                Foreground = (Brush)FindResource("SecondaryBrush"),
                FontSize = 9,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Right,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 205,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
            };
            var headerStatus = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = pollingToggle?.IsChecked == true && !i.PollingExcluded
                    ? Visibility.Visible
                    : Visibility.Collapsed,
            };
            headerStatus.Children.Add(headerStatusText);
            headerStatus.Children.Add(statusBadge);
            Grid.SetColumn(headerStatus, 2);
            header.Children.Add(iconSurface);
            header.Children.Add(title);
            header.Children.Add(headerStatus);
            pollingHeaderBadges[i] = statusBadge;
            pollingHeaderBadgeTexts[i] = statusBadgeText;
            pollingTooltipTexts[i] = headerStatusText;
            pollingTooltipDetails[i] = headerStatus;
            root.Children.Add(header);
            root.Children.Add(new Border
            {
                Height = 1,
                Background = (Brush)FindResource("BorderBrush"),
                Margin = new Thickness(3, 0, 3, 8),
            });
            var details = new WrapPanel { Margin = new Thickness(0) };
            if (HasNodeDetailValue(i.Host))
                details.Children.Add(NodeDetailCard("IP ADDRESS", i.Host, "\uE968"));
            if (HasNodeDetailValue(i.Type))
                details.Children.Add(NodeDetailCard("DEVICE TYPE", i.Type, "\uE950"));
            if (HasNodeDetailValue(i.Software))
                details.Children.Add(NodeDetailCard("SOFTWARE", i.Software, "\uE943"));
            if (HasNodeDetailValue(i.Uptime))
                details.Children.Add(NodeDetailCard(
                    "SYSTEM UPTIME",
                    UptimeFormatter.Format(i.Uptime),
                    "\uE823"));
            if (HasNodeDetailValue(i.Location))
                details.Children.Add(NodeDetailCard("LOCATION", i.Location, "\uE707"));
            var showIsisDetails = IsFabricEngineOrVossNode(i);
            if (showIsisDetails && !i.IsisAreaBoundary && i.IsisAdjacencyCount.HasValue)
                details.Children.Add(NodeDetailCard(
                    "IS-IS ADJACENCIES",
                    i.IsisAdjacencyCount.Value.ToString(),
                    "\uE8EF"));
            var discoveredNode = discoveredDevices.FirstOrDefault(device =>
                string.Equals(device.Address, i.Host, StringComparison.OrdinalIgnoreCase)
                || string.Equals(device.Name, i.Name, StringComparison.OrdinalIgnoreCase));
            if (showIsisDetails && i.IsisAreaBoundary)
            {
                var boundaryValue = string.IsNullOrWhiteSpace(i.IsisAreaBoundaryRole)
                    ? "Operational boundary node"
                    : i.IsisAreaBoundaryRole;
                if (!string.IsNullOrWhiteSpace(i.IsisArea))
                    boundaryValue += "  |  Area " + i.IsisArea;
                details.Children.Add(NodeDetailCard(
                    "IS-IS AREA BOUNDARY",
                    boundaryValue,
                    "\uE7F8"));

                var adjacencyParts = new List<string>();
                if (i.IsisHomeAdjacencyCount.HasValue)
                    adjacencyParts.Add("Home " + i.IsisHomeAdjacencyCount.Value);
                if (i.IsisRemoteAdjacencyCount.HasValue)
                    adjacencyParts.Add("Remote " + i.IsisRemoteAdjacencyCount.Value);
                if (adjacencyParts.Count > 0)
                    details.Children.Add(NodeDetailCard(
                        "IS-IS ADJACENCIES",
                        string.Join("  |  ", adjacencyParts),
                        "\uE8EF"));

                var remoteAreas = (i.IsisRemoteAreas ?? new List<string>())
                    .Concat(discoveredNode?.IsisRemoteAreas ?? new List<string>())
                    .Where(area => !string.IsNullOrWhiteSpace(area))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(area => area, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (remoteAreas.Count > 0)
                    details.Children.Add(NodeDetailCard(
                        remoteAreas.Count == 1 ? "REMOTE AREA" : "REMOTE AREAS",
                        string.Join(", ", remoteAreas),
                        "\uE774"));

                var remoteInterfaces = (discoveredNode?.IsisAdjacencies
                        ?? new List<SnmpIsisAdjacencyInfo>())
                    .Where(adjacency => string.Equals(
                        adjacency.Scope,
                        "Remote",
                        StringComparison.OrdinalIgnoreCase))
                    .Select(adjacency => adjacency.LocalPort)
                    .Where(port => !string.IsNullOrWhiteSpace(port) && port != "\u2014")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(port => port, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (remoteInterfaces.Count > 0)
                    details.Children.Add(NodeDetailCard(
                        "REMOTE INTERFACES",
                        string.Join(", ", remoteInterfaces),
                        "\uE968"));
            }
            if (details.Children.Count > 0)
                root.Children.Add(details);
            if (i.VirtualIstUp
                || !string.IsNullOrWhiteSpace(i.VirtualIstPeerIp)
                || !string.IsNullOrWhiteSpace(i.VirtualIstLocalIp)
                || i.VirtualIstVlanId.HasValue
                || i.VirtualIstIsid.HasValue)
            {
                root.Children.Add(VirtualIstDetailCard(i));
            }
            return root;
        }

        Border VirtualIstDetailCard(TopologyItem item)
        {
            var card = new Border
            {
                Background = (Brush)FindResource("ElevatedBrush"),
                BorderBrush = (Brush)FindResource("BorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(2),
                Width = 436,
            };
            var content = new StackPanel();
            var heading = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            heading.ColumnDefinitions.Add(new ColumnDefinition());
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var caption = new StackPanel { Orientation = Orientation.Horizontal };
            caption.Children.Add(new TextBlock
            {
                Text = "\uE968",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                Foreground = (Brush)FindResource("AccentBrush"),
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            });
            caption.Children.Add(new TextBlock
            {
                Text = "VIRTUAL IST",
                Foreground = (Brush)FindResource("SecondaryBrush"),
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
            });
            var state = new Border
            {
                Background = item.VirtualIstUp
                    ? new SolidColorBrush(Color.FromArgb(38, 34, 197, 94))
                    : (Brush)FindResource("SelectionBrush"),
                BorderBrush = item.VirtualIstUp
                    ? new SolidColorBrush(Color.FromRgb(34, 197, 94))
                    : (Brush)FindResource("BorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 2, 8, 2),
                Child = new TextBlock
                {
                    Text = item.VirtualIstUp ? "Up" : "Detected",
                    Foreground = item.VirtualIstUp
                        ? new SolidColorBrush(Color.FromRgb(34, 197, 94))
                        : (Brush)FindResource("TextBrush"),
                    FontSize = 9,
                    FontWeight = FontWeights.SemiBold,
                },
            };
            Grid.SetColumn(state, 1);
            heading.Children.Add(caption);
            heading.Children.Add(state);
            content.Children.Add(heading);

            var values = new List<(string Label, string Value)>();
            if (HasNodeDetailValue(item.VirtualIstLocalIp))
                values.Add(("LOCAL", item.VirtualIstLocalIp));
            if (HasNodeDetailValue(item.VirtualIstPeerIp))
                values.Add(("PEER", item.VirtualIstPeerIp));
            if (item.VirtualIstVlanId.HasValue)
                values.Add(("VLAN", item.VirtualIstVlanId.Value.ToString()));
            if (item.VirtualIstIsid.HasValue)
                values.Add(("I-SID", item.VirtualIstIsid.Value.ToString()));
            if (values.Count > 0)
            {
                var valueGrid = new Grid();
                for (var index = 0; index < values.Count; index++)
                {
                    valueGrid.ColumnDefinitions.Add(new ColumnDefinition());
                    var valuePanel = new StackPanel
                    {
                        Margin = new Thickness(index == 0 ? 0 : 8, 0, 6, 0),
                    };
                    valuePanel.Children.Add(new TextBlock
                    {
                        Text = values[index].Label,
                        Foreground = (Brush)FindResource("SecondaryBrush"),
                        FontSize = 8,
                        FontWeight = FontWeights.Bold,
                    });
                    valuePanel.Children.Add(new TextBlock
                    {
                        Text = values[index].Value,
                        FontSize = 10,
                        FontWeight = FontWeights.SemiBold,
                        Margin = new Thickness(0, 1, 0, 0),
                    });
                    Grid.SetColumn(valuePanel, index);
                    valueGrid.Children.Add(valuePanel);
                    if (index > 0)
                    {
                        var divider = new Border
                        {
                            Width = 1,
                            Background = (Brush)FindResource("BorderBrush"),
                            HorizontalAlignment = HorizontalAlignment.Left,
                        };
                        Grid.SetColumn(divider, index);
                        valueGrid.Children.Add(divider);
                    }
                }
                content.Children.Add(valueGrid);
            }
            card.Child = content;
            return card;
        }

        static bool HasNodeDetailValue(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            var normalized = value.Trim();
            return normalized != "\u2014"
                && !string.Equals(normalized, "Unknown", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(normalized, "Not available", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(normalized, "N/A", StringComparison.OrdinalIgnoreCase);
        }

        Border NodeDetailCard(string caption, string value, string glyph, double width = 216)
        {
            var card = new Border
            {
                Background = (Brush)FindResource("ElevatedBrush"),
                BorderBrush = (Brush)FindResource("BorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 7, 9, 7),
                Margin = new Thickness(2),
                Width = width,
                MinHeight = 58,
            };
            var layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            layout.ColumnDefinitions.Add(new ColumnDefinition());
            layout.Children.Add(new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                Foreground = (Brush)FindResource("AccentBrush"),
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
            var divider = new Border { Background = (Brush)FindResource("BorderBrush") };
            Grid.SetColumn(divider, 1);
            layout.Children.Add(divider);
            var panel = new StackPanel
            {
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            panel.Children.Add(
                new TextBlock
                {
                    Text = caption,
                    Foreground = (Brush)FindResource("SecondaryBrush"),
                    FontSize = 8,
                    FontWeight = FontWeights.Bold,
                }
            );
            panel.Children.Add(
                new TextBlock
                {
                    Text = value,
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0),
                    MaxHeight = 48,
                }
            );
            Grid.SetColumn(panel, 2);
            layout.Children.Add(panel);
            card.Child = layout;
            return card;
        }

        void ApplyNodeSelectionVisual(Border border, TopologyItem item)
        {
            var selectedNow = selectedTopologyItems.Contains(item);
            border.RenderTransformOrigin = new Point(.5, .5);
            if (border.Child is not Grid host || !Equals(host.Tag, "SelectionHost"))
            {
                var content = border.Child;
                border.Child = null;
                host = new Grid { Tag = "SelectionHost" };
                host.Children.Add(content);
                var accent = (Brush)FindResource("AccentBrush");
                var fill = Brushes.Transparent;
                if (accent is SolidColorBrush accentColor)
                {
                    var color = accentColor.Color;
                    fill = new SolidColorBrush(Color.FromArgb(
                        IsDarkTopologyTheme() ? (byte)52 : (byte)30,
                        color.R,
                        color.G,
                        color.B
                    ));
                }
                host.Children.Add(
                    new Rectangle
                    {
                        Tag = "SelectionOutline",
                        Margin = new Thickness(.75),
                        RadiusX = SelectedNodeStyle() == "O" ? 7 : 11,
                        RadiusY = SelectedNodeStyle() == "O" ? 7 : 11,
                        Fill = fill,
                        Stroke = accent,
                        StrokeThickness = IsDarkTopologyTheme() ? 2.5 : 2,
                        StrokeDashArray = new DoubleCollection { 3, 2 },
                        Effect = new System.Windows.Media.Effects.DropShadowEffect
                        {
                            Color = accent is SolidColorBrush solid ? solid.Color : Colors.DodgerBlue,
                            BlurRadius = 7,
                            ShadowDepth = 0,
                            Opacity = IsDarkTopologyTheme() ? .75 : .35,
                        },
                        IsHitTestVisible = false,
                        Visibility = Visibility.Collapsed,
                    }
                );
                border.Child = host;
            }
            var outline = host
                .Children.OfType<Rectangle>()
                .First(x => Equals(x.Tag, "SelectionOutline"));
            outline.Visibility = selectedNow ? Visibility.Visible : Visibility.Collapsed;
            border.RenderTransform = SelectedNodeStyle() != "O" && selectedNow
                    ? new ScaleTransform(1.06, 1.06)
                    : Transform.Identity;
            Panel.SetZIndex(border, selectedNow ? 40 : 10);
        }

        void UpdateNodeSelectionVisuals()
        {
            foreach (var pair in nodeVisuals)
                ApplyNodeSelectionVisual(pair.Value, pair.Key);
            UpdateSearchResultsControls();
        }

        void Node_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not Border border || border.Tag is not TopologyItem item)
                return;
            var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (ctrl)
            {
                if (!selectedTopologyItems.Add(item))
                    selectedTopologyItems.Remove(item);
                UpdateNodeSelectionVisuals();
                e.Handled = true;
                return;
            }
            if (!selectedTopologyItems.Contains(item))
            {
                selectedTopologyItems.Clear();
                selectedTopologyItems.Add(item);
                UpdateNodeSelectionVisuals();
            }
            draggedNode = border;
            draggedItem = item;
            nodeDragStart = e.GetPosition(TopologyCanvas);
            dragStartPositions.Clear();
            foreach (var selectedItem in selectedTopologyItems)
                dragStartPositions[selectedItem] = new Point(selectedItem.X, selectedItem.Y);
            border.CaptureMouse();
            e.Handled = true;
        }

        void Node_RightMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not Border border || border.Tag is not TopologyItem item)
                return;

            // A right-click inside an existing multi-selection operates on the
            // complete selection. Right-clicking an unselected node starts a new
            // single selection, matching Windows Explorer behaviour.
            if (!selectedTopologyItems.Contains(item))
            {
                selectedTopologyItems.Clear();
                selectedTopologyItems.Add(item);
                UpdateNodeSelectionVisuals();
            }
        }

        void Node_MouseMove(object sender, MouseEventArgs e)
        {
            if (
                draggedNode == null
                || draggedItem == null
                || e.LeftButton != MouseButtonState.Pressed
            )
                return;
            var point = e.GetPosition(TopologyCanvas);
            var dx = point.X - nodeDragStart.X;
            var dy = point.Y - nodeDragStart.Y;
            var moving = dragStartPositions.Keys.ToList();
            if (moving.Count == 0)
                return;
            // Clamp the selection as one unit. Clamping every node separately can
            // compress a multi-selection and made nodes appear to stop before the
            // actual top edge of the topology canvas.
            dx = Math.Max(2 - moving.Min(item => dragStartPositions[item].X), dx);
            dy = Math.Max(2 - moving.Min(item => dragStartPositions[item].Y), dy);
            foreach (var item in moving)
            {
                var size = NodeSize(item);
                var desiredX = Math.Max(2, dragStartPositions[item].X + dx);
                var desiredY = Math.Max(2, dragStartPositions[item].Y + dy);
                TopologyCanvas.Width = Math.Max(TopologyCanvas.Width, desiredX + size.Width + 80);
                TopologyCanvas.Height = Math.Max(TopologyCanvas.Height, desiredY + size.Height + 80);
            }
            foreach (var item in moving)
            {
                var size = NodeSize(item);
                item.X = Math.Max(2, Math.Min(
                    TopologyCanvas.Width - size.Width - 2,
                    dragStartPositions[item].X + dx));
                item.Y = Math.Max(2, Math.Min(
                    TopologyCanvas.Height - size.Height - 2,
                    dragStartPositions[item].Y + dy));
            }
            QueueDragVisualUpdate(moving);
            e.Handled = true;
        }

        void QueueDragVisualUpdate(IEnumerable<TopologyItem> moving)
        {
            foreach (var item in moving) pendingDragVisualItems.Add(item);
            if (dragVisualUpdateScheduled) return;
            dragVisualUpdateScheduled = true;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, new Action(() =>
            {
                dragVisualUpdateScheduled = false;
                if (draggedNode == null || pendingDragVisualItems.Count == 0)
                {
                    pendingDragVisualItems.Clear();
                    return;
                }
                var moved = new HashSet<TopologyItem>(pendingDragVisualItems);
                pendingDragVisualItems.Clear();
                ApplyNodeVisualPositions(moved);
                UpdateLinkVisualsFor(moved, true);
            }));
        }

        void ApplyNodeVisualPositions(IEnumerable<TopologyItem> movedItems)
        {
            foreach (var item in movedItems)
                if (nodeVisuals.TryGetValue(item, out var visual))
                {
                    Canvas.SetLeft(visual, item.X);
                    Canvas.SetTop(visual, item.Y);
                }
        }

        void Node_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (draggedNode == null)
                return;
            var overlapsAnotherNode = selectedTopologyItems.Any(selected =>
            {
                var selectedSize = NodeSize(selected);
                var selectedBounds = new Rect(
                    selected.X + 3,
                    selected.Y + 3,
                    Math.Max(1, selectedSize.Width - 6),
                    Math.Max(1, selectedSize.Height - 6)
                );
                return items
                    .Where(item => !selectedTopologyItems.Contains(item)
                        && nodeVisuals.TryGetValue(item, out var visual)
                        && visual.Visibility == Visibility.Visible)
                    .Any(item => selectedBounds.IntersectsWith(NodeBounds(item)));
            });
            if (overlapsAnotherNode)
            {
                foreach (var pair in dragStartPositions)
                {
                    pair.Key.X = pair.Value.X;
                    pair.Key.Y = pair.Value.Y;
                    if (nodeVisuals.TryGetValue(pair.Key, out var visual))
                    {
                        Canvas.SetLeft(visual, pair.Value.X);
                        Canvas.SetTop(visual, pair.Value.Y);
                    }
                }
            }
            ApplyNodeVisualPositions(dragStartPositions.Keys);
            draggedNode.ReleaseMouseCapture();
            draggedNode = null;
            draggedItem = null;
            dragStartPositions.Clear();
            pendingDragVisualItems.Clear();
            UpdateLinkVisuals();
            UpdateTopologyMiniMapViewport();
            RefreshTopologyMiniMapSnapshot();
            e.Handled = true;
        }

        void Canvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource != TopologyCanvas)
                return;
            selectionStart = e.GetPosition(TopologyCanvas);
            drawingSelection = true;
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
                selectedTopologyItems.Clear();
            selectionRectangle = new Border
            {
                BorderBrush = (Brush)FindResource("AccentBrush"),
                BorderThickness = new Thickness(1),
                Background = (Brush)FindResource("SelectionBrush"),
                Opacity = .55,
                IsHitTestVisible = false,
            };
            Panel.SetZIndex(selectionRectangle, 100);
            Canvas.SetLeft(selectionRectangle, selectionStart.X);
            Canvas.SetTop(selectionRectangle, selectionStart.Y);
            TopologyCanvas.Children.Add(selectionRectangle);
            TopologyCanvas.CaptureMouse();
            UpdateNodeSelectionVisuals();
            e.Handled = true;
        }

        void Canvas_MouseMove(object sender, MouseEventArgs e)
        {
            if (panningTopology)
            {
                if (e.RightButton != MouseButtonState.Pressed)
                {
                    StopTopologyPanning();
                    return;
                }

                var panPoint = e.GetPosition(TopologyScrollViewer);
                TopologyScrollViewer.ScrollToHorizontalOffset(
                    Math.Max(0, topologyPanHorizontalStart - (panPoint.X - topologyPanStart.X))
                );
                TopologyScrollViewer.ScrollToVerticalOffset(
                    Math.Max(0, topologyPanVerticalStart - (panPoint.Y - topologyPanStart.Y))
                );
                UpdateTopologyMiniMapViewport();
                e.Handled = true;
                return;
            }

            if (
                !drawingSelection
                || selectionRectangle == null
                || e.LeftButton != MouseButtonState.Pressed
            )
                return;
            var point = e.GetPosition(TopologyCanvas);
            var left = Math.Min(selectionStart.X, point.X);
            var top = Math.Min(selectionStart.Y, point.Y);
            Canvas.SetLeft(selectionRectangle, left);
            Canvas.SetTop(selectionRectangle, top);
            selectionRectangle.Width = Math.Abs(point.X - selectionStart.X);
            selectionRectangle.Height = Math.Abs(point.Y - selectionStart.Y);
        }

        void Canvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!drawingSelection || selectionRectangle == null)
                return;
            var selectionBounds = new Rect(
                Canvas.GetLeft(selectionRectangle),
                Canvas.GetTop(selectionRectangle),
                selectionRectangle.Width,
                selectionRectangle.Height
            );
            TopologyCanvas.Children.Remove(selectionRectangle);
            selectionRectangle = null;
            drawingSelection = false;
            TopologyCanvas.ReleaseMouseCapture();
            foreach (var item in items)
            {
                var size = NodeSize(item);
                if (
                    selectionBounds.IntersectsWith(
                        new Rect(item.X, item.Y, size.Width, size.Height)
                    )
                )
                    selectedTopologyItems.Add(item);
            }
            UpdateNodeSelectionVisuals();
            e.Handled = true;
        }

        ContextMenu NodeMenu(TopologyItem i)
        {
            var menu = new ContextMenu();
            menu.Opened += (_, __) => PopulateNodeMenu(menu, i);
            return menu;
        }

        void PopulateNodeMenu(ContextMenu menu, TopologyItem anchor)
        {
            menu.Items.Clear();
            var targets = SelectedActionItems(anchor);
            if (targets.Count > 1)
            {
                menu.Items.Add(new MenuItem
                {
                    Header = targets.Count + " devices selected",
                    IsEnabled = false,
                });
                menu.Items.Add(new Separator());
            }
            var actionBarStart = menu.Items.Count;
            AddNodeToolStrip(menu, anchor, targets);
            if (menu.Items.Count > actionBarStart) menu.Items.Add(new Separator());
            AddNodeToolsMenu(menu, anchor, targets);
            RelaySetupIntegration.UpdateMenu(menu, ActionNode(anchor), this, targets.Count != 1);
            AddMenu(menu, "Assign SSH profile", "\uE8D7", anchor, AssignSshProfileSelectedNodes);
            AddMenu(menu, "Add to NetOps", "\uE710", anchor, ImportSelectedNodes);
            if (targets.Count > 1)
                AddMenu(menu, "Create device group\u2026", "\uE902", anchor, CreateManualGroup);
            var existingGroups = items
                .Where(item => !string.IsNullOrWhiteSpace(item.ManualGroupId))
                .GroupBy(item => item.ManualGroupId, StringComparer.OrdinalIgnoreCase)
                .Select(group => new
                {
                    Id = group.Key,
                    Name = group.Select(item => item.ManualGroupName)
                        .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? "Group",
                })
                .OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (targets.Count > 0 && existingGroups.Count > 0)
            {
                var addToGroup = new MenuItem
                {
                    Header = "Add to device group",
                    Icon = new TextBlock
                    {
                        Text = "\uE8B7",
                        FontFamily = new FontFamily("Segoe MDL2 Assets"),
                        Foreground = (Brush)FindResource("AccentBrush"),
                    },
                };
                foreach (var group in existingGroups)
                {
                    var groupItem = new MenuItem { Header = group.Name };
                    groupItem.Click += (_, __) =>
                        AddSelectedToManualGroup(anchor, group.Id, group.Name);
                    addToGroup.Items.Add(groupItem);
                }
                menu.Items.Add(addToGroup);
            }
            if (targets.Any(target => !string.IsNullOrWhiteSpace(target.ManualGroupId)))
                AddMenu(menu, "Remove from device group", "\uE711", anchor, RemoveFromManualGroup);
            var pinnedActions = LoadDeviceActionBarActions();
            if (!pinnedActions.Contains("Refresh"))
            {
                var rediscover = AddMenu(
                    menu,
                    targets.Count > 1 ? $"Rediscover {targets.Count} devices" : "Rediscover device",
                    "\uE72C",
                    anchor,
                    RediscoverSelectedNodes);
                rediscover.IsEnabled = targets.Count > 0;
            }
            if (!pinnedActions.Contains("DeviceDetails") && targets.Count == 1)
                AddMenu(menu, "Device details", "\uE946", anchor, DetailsNode);
            menu.Items.Add(new Separator());
            var allExcluded = targets.Count > 0 && targets.All(target => target.PollingExcluded);
            AddMenu(
                menu,
                allExcluded
                    ? (targets.Count > 1 ? "Include devices in polling" : "Include in polling")
                    : (targets.Count > 1 ? "Exclude devices from polling" : "Exclude from polling"),
                allExcluded ? "\uE73E" : "\uE711",
                anchor,
                TogglePollingForSelectedNodes);
            menu.Items.Add(PollingIntervalMenu(anchor, targets));
            AddMenu(menu, "Hide node", "\uED1A", anchor, HideSelectedNodes);
        }

        void AddNodeToolStrip(ContextMenu menu, TopologyItem anchor, IReadOnlyCollection<TopologyItem> targets)
        {
            // Compensate for the icon gutter that WPF reserves for MenuItem headers.
            // This keeps the topology action strip aligned with the session-tree menu.
            var strip = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(-24, 0, 0, 0),
            };
            var pinned = LoadDeviceActionBarActions();
            if (pinned.Contains("Terminal")) AddNodeToolButton(strip, menu, anchor, "\uE768", "Open terminal", LaunchSelectedNodes, targets.Count > 0);
            if (pinned.Contains("Ping")) AddNodeToolButton(strip, menu, anchor, "\uE95E", "Ping", PingSelectedNodes, targets.Count > 0);
            if (pinned.Contains("Traceroute")) AddNodeToolButton(strip, menu, anchor, "\uE8F1", "Traceroute", TracerouteSelectedNodes, targets.Count > 0);
            if (pinned.Contains("Web")) AddNodeToolButton(strip, menu, anchor, "\uE774", "Open web interface", WebSelectedNodes, targets.Count > 0);
            if (pinned.Contains("SnmpCheck")) AddNodeToolButton(strip, menu, anchor, "\uE968", "SNMP Check", OpenTopologySnmpCheck, targets.Count == 1 && !string.IsNullOrWhiteSpace(ActionNode(anchor).SnmpProfileId));
            if (pinned.Contains("FindMac")) AddNodeToolButton(strip, menu, anchor, "$FindMac", "Find MAC", item => OpenTopologyFind(item, false), targets.Count > 0);
            if (pinned.Contains("FindIp")) AddNodeToolButton(strip, menu, anchor, "$FindIp", "Find IP", item => OpenTopologyFind(item, true), targets.Count > 0);
            if (pinned.Contains("FileTransfer")) AddNodeToolButton(strip, menu, anchor, "\uE8B7", "File Transfer", TransferSelectedNodes, targets.Count > 0);
            if (pinned.Contains("SoftwareUpdate") && targets.Any(IsSoftwareUpdateTarget))
                AddNodeToolButton(strip, menu, anchor, "\uE896", "Software Update", SoftwareUpdateSelectedNodes, true);
            if (pinned.Contains("CommandRunner")) AddNodeToolButton(strip, menu, anchor, "\uE756", "Command Runner", OpenTopologyCommandRunner, targets.Count > 0);
            if (pinned.Contains("SaveReboot") && targets.Any(IsSoftwareUpdateTarget)) AddNodeToolButton(strip, menu, anchor, "\uE777", "Save & Reboot", SaveRebootSelectedNodes, true);
            if (pinned.Contains("Refresh")) AddNodeToolButton(strip, menu, anchor, "\uE72C", "Refresh device information", RediscoverSelectedNodes, targets.Count > 0);
            if (pinned.Contains("DeviceDetails")) AddNodeToolButton(strip, menu, anchor, "\uE946", "Device details", DetailsNode, targets.Count == 1);
            if (strip.Children.Count > 0) menu.Items.Add(new MenuItem
            {
                Header = strip,
                Padding = new Thickness(4),
                StaysOpenOnClick = true,
            });
        }

        static HashSet<string> LoadDeviceActionBarActions() =>
            (AppSettings.Load().DeviceActionBarActions ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

        void AddNodeToolsMenu(ContextMenu contextMenu, TopologyItem anchor, IReadOnlyCollection<TopologyItem> targets)
        {
            var pinned = LoadDeviceActionBarActions();
            var tools = TopologyToolMenu("Tools", "\uE90F");
            var monitoring = TopologyToolMenu("Monitoring", "\uE95E");
            AddTopologyTool(monitoring, pinned, "Ping", "Ping", "\uE95E", anchor, PingSelectedNodes, targets.Count > 0);
            AddTopologyTool(monitoring, pinned, "Traceroute", "Traceroute", "\uE8F1", anchor, TracerouteSelectedNodes, targets.Count > 0);
            AddVisibleGroup(tools, monitoring);

            var discovery = TopologyToolMenu("Discovery & diagnostics", "\uE721");
            AddTopologyTool(discovery, pinned, "SnmpCheck", "SNMP Check", "\uE968", anchor, OpenTopologySnmpCheck, targets.Count == 1 && !string.IsNullOrWhiteSpace(ActionNode(anchor).SnmpProfileId));
            AddTopologyTool(discovery, pinned, "SnmpMibBrowser", "SNMP MIB Browser\u2026", "\uE9D9", anchor, OpenTopologyMibBrowser, targets.Count > 0);
            AddTopologyTool(discovery, pinned, "FindMac", "Find MAC…", "$FindMac", anchor, item => OpenTopologyFind(item, false), targets.Count > 0);
            AddTopologyTool(discovery, pinned, "FindIp", "Find IP…", "$FindIp", anchor, item => OpenTopologyFind(item, true), targets.Count > 0);
            AddVisibleGroup(tools, discovery);

            var access = TopologyToolMenu("Access & configuration", "\uE756");
            AddTopologyTool(access, pinned, "Terminal", "Terminal", "\uE768", anchor, LaunchSelectedNodes, targets.Count > 0);
            AddTopologyTool(access, pinned, "Web", "Web", "\uE774", anchor, WebSelectedNodes, targets.Count > 0);
            AddTopologyTool(access, pinned, "CommandRunner", "Command Runner…", "\uE756", anchor, OpenTopologyCommandRunner, targets.Count > 0);
            AddTopologyTool(access, pinned, "SoftwareUpdate", "Software Update…", "\uE896", anchor, SoftwareUpdateSelectedNodes, targets.Any(IsSoftwareUpdateTarget));
            AddTopologyTool(access, pinned, "SaveReboot", "Save & Reboot…", "\uE777", anchor, SaveRebootSelectedNodes, targets.Any(IsSoftwareUpdateTarget));
            AddVisibleGroup(tools, access);

            AddTopologyTool(tools, pinned, "FileTransfer", "File Transfer", "\uE8B7", anchor, TransferSelectedNodes, targets.Count > 0);
            if (tools.Items.Count > 0) contextMenu.Items.Add(tools);
        }

        MenuItem TopologyToolMenu(string header, string glyph) => new()
        {
            Header = header,
            Icon = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), Foreground = (Brush)FindResource("AccentBrush") },
        };

        static void AddVisibleGroup(MenuItem parent, MenuItem group)
        {
            if (group.Items.Count > 0) parent.Items.Add(group);
        }

        void AddTopologyTool(MenuItem parent, HashSet<string> pinned, string setting, string header, string glyph, TopologyItem anchor, Action<TopologyItem> action, bool enabled)
        {
            if (pinned.Contains(setting)) return;
            var item = new MenuItem
            {
                Header = header,
                IsEnabled = enabled,
                Icon = ToolIcon(glyph),
            };
            item.Click += (_, __) => action(anchor);
            parent.Items.Add(item);
        }

        void AddNodeToolButton(
            Panel strip,
            ContextMenu menu,
            TopologyItem anchor,
            string glyph,
            string tooltip,
            Action<TopologyItem> action,
            bool enabled)
        {
            var button = new Button
            {
                Width = 34,
                Height = 32,
                Padding = new Thickness(0),
                Margin = new Thickness(1),
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                ToolTip = tooltip,
                IsEnabled = enabled,
                Content = ToolIcon(glyph, 17),
            };
            button.Click += (_, __) =>
            {
                menu.IsOpen = false;
                action(anchor);
            };
            strip.Children.Add(button);
        }

        FrameworkElement ToolIcon(string glyph, double size = 16)
        {
            if (glyph is "$FindMac" or "$FindIp")
                return new Image
                {
                    Source = (ImageSource)FindResource(glyph == "$FindMac" ? "FindMacToolIcon" : "FindIpToolIcon"),
                    Width = size,
                    Height = size,
                };
            return new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = size,
                Foreground = (Brush)FindResource("AccentBrush"),
            };
        }

        MenuItem PollingIntervalMenu(TopologyItem anchor, IReadOnlyCollection<TopologyItem> targets)
        {
            var menu = new MenuItem { Header = "Polling interval" };
            menu.Icon = new TextBlock
            {
                Text = "\uE823",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
            };
            var options = new (string Label, int? Minutes)[]
            {
                ("Use global interval", null),
                ("1 minute", 1), ("2 minutes", 2), ("5 minutes", 5),
                ("10 minutes", 10), ("15 minutes", 15), ("30 minutes", 30), ("60 minutes", 60),
            };
            foreach (var option in options)
            {
                var item = new MenuItem
                {
                    Header = option.Label,
                    IsCheckable = true,
                    IsChecked = targets.Count > 0 && targets.All(target => target.PollingIntervalMinutes == option.Minutes),
                };
                item.Click += (_, __) => SetPollingIntervalForSelectedNodes(anchor, option.Minutes);
                menu.Items.Add(item);
            }
            return menu;
        }

        void TogglePollingForSelectedNodes(TopologyItem anchor)
        {
            var targets = SelectedActionItems(anchor);
            if (targets.Count == 0)
                return;

            var exclude = !targets.All(target => target.PollingExcluded);
            var sessionHints = SessionProfileHintStore.Load();
            var savedSessions = 0;
            foreach (var target in targets)
            {
                target.PollingExcluded = exclude;
                target.PingReachable = null;
                target.SnmpReachable = null;
                target.LastPolled = null;
                target.OfflineSince = null;
                target.ConsecutivePollFailures = 0;
                lastStablePollingStatus.Remove(target);
                polledInterfaceStates.Remove(target);
                UpdatePollingIndicator(target);
                if (sessionHints.RememberTopologyPolling(PollingPreferenceDevice(target), !exclude, target.PollingIntervalMinutes))
                    savedSessions++;
            }
            UpdatePollingTooltipVisibility();
            UpdatePolledLinkVisuals();
            UpdateLinkLegend();
            StatusText.Text = targets.Count == 1
                ? $"{targets[0].Name} {(exclude ? "excluded from" : "included in")} device polling."
                : $"{targets.Count} devices {(exclude ? "excluded from" : "included in")} device polling.";
            if (savedSessions > 0)
                StatusText.Text += $" Saved to {savedSessions} matching session(s).";
            if (pollingToggle?.IsChecked == true)
                RestartPollingImmediately();
        }

        void SetPollingIntervalForSelectedNodes(TopologyItem anchor, int? intervalMinutes)
        {
            var targets = SelectedActionItems(anchor);
            if (targets.Count == 0)
                return;

            var sessionHints = SessionProfileHintStore.Load();
            var savedSessions = 0;
            foreach (var target in targets)
            {
                target.PollingIntervalMinutes = intervalMinutes;
                target.LastPolled = null;
                if (sessionHints.RememberTopologyPolling(PollingPreferenceDevice(target), !target.PollingExcluded, intervalMinutes))
                    savedSessions++;
            }
            var intervalText = intervalMinutes.HasValue ? intervalMinutes.Value + " min" : "global";
            StatusText.Text = $"Polling interval set to {intervalText} for {targets.Count} device(s).";
            if (savedSessions > 0)
                StatusText.Text += $" Saved to {savedSessions} matching session(s).";
            if (pollingToggle?.IsChecked == true)
                RestartPollingImmediately();
        }

        List<TopologyItem> SelectedActionItems(TopologyItem anchor)
        {
            if (anchor != null && selectedTopologyItems.Contains(anchor))
            {
                var selected = items
                    .Where(item => selectedTopologyItems.Contains(item) && IsDeviceTypeVisible(item))
                    .ToList();
                if (selected.Count > 0)
                    return selected;
            }
            return anchor == null ? new List<TopologyItem>() : new List<TopologyItem> { anchor };
        }

        void CreateManualGroup(TopologyItem anchor)
        {
            var targets = SelectedActionItems(anchor);
            if (targets.Count < 2) return;
            var prompt = new TextPromptWindow("Create device group", "Group name") { Owner = this };
            if (prompt.ShowDialog() != true || string.IsNullOrWhiteSpace(prompt.Value)) return;
            var id = Guid.NewGuid().ToString("N");
            foreach (var target in targets)
            {
                target.ManualGroupId = id;
                target.ManualGroupName = prompt.Value;
                target.ManualGroupCollapsed = false;
            }
            Draw(true);
            StatusText.Text = targets.Count + " devices grouped as " + prompt.Value + ".";
        }

        void AddSelectedToManualGroup(TopologyItem anchor, string groupId, string groupName)
        {
            var targets = SelectedActionItems(anchor);
            if (targets.Count == 0 || string.IsNullOrWhiteSpace(groupId)) return;
            var collapsed = items.Any(item =>
                string.Equals(item.ManualGroupId, groupId, StringComparison.OrdinalIgnoreCase)
                && item.ManualGroupCollapsed);
            foreach (var target in targets)
            {
                target.ManualGroupId = groupId;
                target.ManualGroupName = groupName;
                target.ManualGroupCollapsed = collapsed;
            }
            Draw(true);
            StatusText.Text = targets.Count + " device(s) added to " + groupName + ".";
        }

        void RemoveFromManualGroup(TopologyItem anchor)
        {
            var targets = SelectedActionItems(anchor);
            foreach (var target in targets)
            {
                target.ManualGroupId = null;
                target.ManualGroupName = null;
                target.ManualGroupCollapsed = false;
            }
            Draw(true);
            StatusText.Text = targets.Count + " devices removed from their group.";
        }

        async void ToggleManualGroup(TopologyItem anchor)
        {
            if (anchor == null || string.IsNullOrWhiteSpace(anchor.ManualGroupId)) return;
            var members = items.Where(item => string.Equals(
                item.ManualGroupId,
                anchor.ManualGroupId,
                StringComparison.OrdinalIgnoreCase)).ToList();
            if (members.Count == 0) return;
            var collapse = !members.Any(member => member.ManualGroupCollapsed);
            foreach (var member in members)
                member.ManualGroupCollapsed = collapse;
            await RefreshTopologyWithProgressAsync(() => Draw(true));
            StatusText.Text = (collapse ? "Collapsed " : "Expanded ")
                + (anchor.ManualGroupName ?? "device group") + ".";
        }

        ContextMenu ManualGroupMenu(TopologyItem anchor)
        {
            var menu = new ContextMenu();
            var collapsed = anchor != null && anchor.ManualGroupCollapsed;
            var toggle = new MenuItem
            {
                Header = collapsed ? "Expand group" : "Collapse group",
                Icon = new TextBlock
                {
                    Text = collapsed ? "\uE70D" : "\uE76C",
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                },
            };
            toggle.Click += (_, __) => ToggleManualGroup(anchor);
            menu.Items.Add(toggle);
            var rename = new MenuItem { Header = "Rename group" };
            rename.Click += (_, __) => RenameManualGroup(anchor);
            menu.Items.Add(rename);
            menu.Items.Add(new Separator());
            var dissolve = new MenuItem { Header = "Dissolve group" };
            dissolve.Click += (_, __) => DissolveManualGroup(anchor);
            menu.Items.Add(dissolve);
            return menu;
        }

        void RenameManualGroup(TopologyItem anchor)
        {
            if (anchor == null || string.IsNullOrWhiteSpace(anchor.ManualGroupId)) return;
            var prompt = new TextPromptWindow("Rename device group", "Group name")
            {
                Owner = this,
            };
            if (prompt.ShowDialog() != true || string.IsNullOrWhiteSpace(prompt.Value)) return;
            foreach (var member in items.Where(item => string.Equals(
                item.ManualGroupId,
                anchor.ManualGroupId,
                StringComparison.OrdinalIgnoreCase)))
                member.ManualGroupName = prompt.Value.Trim();
            Draw(true);
            StatusText.Text = "Device group renamed to " + prompt.Value.Trim() + ".";
        }

        void DissolveManualGroup(TopologyItem anchor)
        {
            if (anchor == null || string.IsNullOrWhiteSpace(anchor.ManualGroupId)) return;
            var groupId = anchor.ManualGroupId;
            var count = 0;
            foreach (var member in items.Where(item => string.Equals(
                item.ManualGroupId,
                groupId,
                StringComparison.OrdinalIgnoreCase)).ToList())
            {
                member.ManualGroupId = null;
                member.ManualGroupName = null;
                member.ManualGroupCollapsed = false;
                count++;
            }
            Draw(true);
            StatusText.Text = "Device group dissolved; " + count + " device(s) remain in the topology.";
        }

        void HideNode(TopologyItem item)
        {
            RememberCustomHidden(item);
            SaveCustomHiddenDeviceKeys();
            selectedTopologyItems.Remove(item);
            Draw(true);
        }

        MenuItem AddMenu(
            ContextMenu menu,
            string text,
            string glyph,
            TopologyItem item,
            Action<TopologyItem> action
        )
        {
            var entry = new MenuItem
            {
                Header = text,
                Tag = item,
                Icon = new TextBlock
                {
                    Text = glyph,
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    Foreground = (Brush)FindResource("AccentBrush"),
                    FontSize = 14,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            entry.Click += (_, __) => action(item);
            menu.Items.Add(entry);
            return entry;
        }

        SessionNode ActionNode(TopologyItem i)
        {
            if (i == null)
                return new SessionNode();
            if (actionNodeCache.TryGetValue(i, out var cached))
                return cached;
            var capabilities = i.LldpCapabilities ?? "";
            var node = new SessionNode
            {
                Name = i.Name,
                Host = i.Host,
                Port = 22,
                Protocol = 1,
                SwitchType = i.Type,
                SoftwareVersion = i.Software,
                SysUptime = i.Uptime,
                SysLocation = i.Location,
            };
            // Loading the complete session tree performs file IO and password/profile
            // migration checks.  Node sizing, link routing and label collision detection
            // call ActionNode many times, so loading it per call made even a nine-node
            // saved topology block the UI for nearly a minute.
            topologySessionHints ??= SessionProfileHintStore.Load();
            var lookupDevice = FindDiscoveredDevice(i) ?? new SnmpDiscoveredDevice
            {
                Address = i.Host,
                Name = i.Name,
            };
            var knownSession = topologySessionHints.FindAnySession(lookupDevice);
            node.TransientCredentials = ResolveAssignedTopologyCredentials(FindDiscoveredDevice(i));
            if (knownSession != null)
            {
                node.FilePath = knownSession.FilePath;
                node.Port = knownSession.Port;
                node.Protocol = knownSession.Protocol;
                node.SnmpProfileId = knownSession.SnmpProfileId;
                node.ConnectionRoute = knownSession.ConnectionRoute;
                node.HttpsPort = knownSession.HttpsPort;
                node.WebProtocol = knownSession.WebProtocol;
                if (!string.IsNullOrWhiteSpace(knownSession.SwitchType)) node.SwitchType = knownSession.SwitchType;
                if (!string.IsNullOrWhiteSpace(knownSession.SoftwareVersion)) node.SoftwareVersion = knownSession.SoftwareVersion;
            }
            else
                // File transfer uses FilePath as the tab identity. A stable synthetic
                // identity keeps different topology-only devices in separate tabs.
                node.FilePath = "topology:" + NetworkAddress.NormalizeHost(i.Host);
            // Explicit device descriptions always take precedence over generic
            // LLDP capabilities. Many APs, phones and firewalls also advertise a
            // bridge or router capability and must not become switch icons.
            var text = string.Join(" ", i.Name ?? "", i.Type ?? "", i.Software ?? "")
                .ToLowerInvariant();
            if (text.Contains("fortigate") || text.Contains("fortinet"))
                node.DeviceIcon = "Firewall";
            else if (
                (capabilities.Contains("Station Only", StringComparison.OrdinalIgnoreCase)
                    || capabilities.Equals("Station", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("linux mint") || text.Contains(" ubuntu ")
                    || text.Contains(" endpoint"))
                && !text.Contains("access point")
                && !text.Contains("wireless")
                && !text.Contains("aerohive")
            )
                node.DeviceIcon = "Endpoint";
            else if (
                text.Contains("access point")
                || text.Contains("wireless")
                || text.Contains("aerohive")
                || text.Contains(" wap")
                || capabilities.Contains("WLAN Access Point", StringComparison.OrdinalIgnoreCase)
                || System.Text.RegularExpressions.Regex.IsMatch(
                    text,
                    @"(^|[^a-z0-9])ap[-_ ]?\d+([^a-z0-9]|$)"
                )
            )
                node.DeviceIcon = "AccessPoint";
            else if (
                text.Contains("phone")
                || text.Contains("telephone")
                || text.Contains("voip")
                || capabilities.Contains("Telephone", StringComparison.OrdinalIgnoreCase)
            )
                node.DeviceIcon = "Phone";
            else if (
                LooksLikeSwitch(i)
                || (capabilities.Contains("Bridge", StringComparison.OrdinalIgnoreCase)
                    && capabilities.Contains("Router", StringComparison.OrdinalIgnoreCase))
            )
                node.DeviceIcon = "Switch";
            actionNodeCache[i] = node;
            return node;
        }

        void InvalidateTopologySessionHints()
        {
            topologySessionHints = null;
            actionNodeCache.Clear();
        }

        SnmpDiscoveredDevice FindDiscoveredDevice(TopologyItem item) =>
            discoveredDevices.FirstOrDefault(candidate =>
                DeviceIdentityKeys(candidate).Intersect(DeviceIdentityKeys(item), StringComparer.OrdinalIgnoreCase).Any());

        SnmpDiscoveredDevice PollingPreferenceDevice(TopologyItem item) =>
            FindDiscoveredDevice(item) ?? new SnmpDiscoveredDevice
            {
                Address = item?.Host,
                Name = item?.Name,
                Description = item?.Type,
            };

        void ApplySessionPollingPreferences()
        {
            var hints = SessionProfileHintStore.Load();
            foreach (var item in items)
            {
                var session = hints.FindAnySession(PollingPreferenceDevice(item));
                if (session == null)
                    continue;
                item.PollingExcluded = !session.TopologyPollingEnabled;
                item.PollingIntervalMinutes = session.EffectiveTopologyPollingIntervalMinutes;
            }
        }

        bool AssignSshProfileNode(TopologyItem item)
        {
            var device = FindDiscoveredDevice(item);
            if (device == null)
            {
                ModernMessageWindow.ShowMessage(this, "Assign SSH profile", "The selected topology node has no discovery device record.", ModernMessageKind.Warning);
                return false;
            }
            var dialog = new SshProfileAssignmentWindow(
                item.Name,
                item.Host,
                device.MatchedSshProfileId,
                device.DirectSshUsername,
                device.EncryptedDirectSshPassword) { Owner = this };
            if (dialog.ShowDialog() != true)
                return false;
            ApplySshAssignment(device, dialog);
            StatusText.Text = dialog.UsesDirectCredentials
                ? "Direct SSH credentials assigned to " + item.Name
                : "SSH profile " + dialog.SelectedProfile.Name + " assigned to " + item.Name;
            return true;
        }

        static void ApplySshAssignment(
            SnmpDiscoveredDevice device,
            SshProfileAssignmentWindow dialog)
        {
            if (dialog.UsesDirectCredentials)
            {
                device.MatchedSshProfileId = null;
                device.MatchedSshProfileName = "Direct credentials";
                device.DirectSshUsername = dialog.DirectUsername;
                device.EncryptedDirectSshPassword = ProfileRepository.EncryptPassword(dialog.DirectPassword);
                device.HasKnownSessionCredentials = true;
                return;
            }

            device.MatchedSshProfileId = dialog.SelectedProfile.Id;
            device.MatchedSshProfileName = dialog.SelectedProfile.Name;
            device.DirectSshUsername = string.Empty;
            device.EncryptedDirectSshPassword = string.Empty;
            device.HasKnownSessionCredentials = false;
        }

        void AssignSshProfileSelectedNodes(TopologyItem anchor)
        {
            var targets = SelectedActionItems(anchor);
            if (targets.Count == 1)
            {
                AssignSshProfileNode(targets[0]);
                return;
            }
            var devices = targets
                .Select(item => discoveredDevices.FirstOrDefault(candidate =>
                    string.Equals(candidate.Address, item.Host, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(candidate.Name, item.Name, StringComparison.OrdinalIgnoreCase)))
                .Where(device => device != null)
                .Distinct()
                .ToList();
            if (devices.Count == 0)
            {
                ModernMessageWindow.ShowMessage(this, "Assign SSH profile", "None of the selected nodes has a discovery device record.", ModernMessageKind.Warning);
                return;
            }
            var initialProfile = devices.Select(device => device.MatchedSshProfileId).Distinct().Count() == 1
                ? devices[0].MatchedSshProfileId
                : null;
            var dialog = new SshProfileAssignmentWindow(
                devices.Count + " selected devices",
                string.Join(", ", targets.Select(item => item.Host).Where(host => !string.IsNullOrWhiteSpace(host)).Take(3)),
                initialProfile) { Owner = this };
            if (dialog.ShowDialog() != true)
                return;
            foreach (var device in devices)
                ApplySshAssignment(device, dialog);
            StatusText.Text = dialog.UsesDirectCredentials
                ? "Direct SSH credentials assigned to " + devices.Count + " devices"
                : "SSH profile " + dialog.SelectedProfile.Name + " assigned to " + devices.Count + " devices";
        }

        void OpenTopologyFind(TopologyItem anchor, bool findIp)
        {
            var targets = SelectedActionItems(anchor).Select(ActionNode)
                .Where(node => node != null && (node.Protocol == 0 || node.Protocol == 1) && !string.IsNullOrWhiteSpace(node.Host))
                .Distinct().ToList();
            var available = items.Select(ActionNode)
                .Where(node => node != null && (node.Protocol == 0 || node.Protocol == 1) && !string.IsNullOrWhiteSpace(node.Host))
                .GroupBy(node => string.IsNullOrWhiteSpace(node.FilePath) ? node.Host + ":" + node.Port : node.FilePath, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First()).ToList();
            var window = new FindMacWindow(targets, available, null, findIp);
            window.Show();
            window.Activate();
        }

        void OpenTopologyCommandRunner(TopologyItem anchor)
        {
            var targets = SelectedActionItems(anchor).Select(ActionNode)
                .Where(node => node != null && (node.Protocol == 0 || node.Protocol == 1) && !string.IsNullOrWhiteSpace(node.Host))
                .Distinct().ToList();
            if (targets.Count == 0) return;
            var window = new CommandRunnerWindow(targets);
            window.Show();
            window.Activate();
        }

        void OpenTopologySnmpCheck(TopologyItem anchor)
        {
            var target = SelectedActionItems(anchor).Count == 1 ? ActionNode(anchor) : null;
            if (target == null || string.IsNullOrWhiteSpace(target.SnmpProfileId)) return;
            var routeId = target.ConnectionRoute;
            if (string.IsNullOrWhiteSpace(routeId) || string.Equals(routeId, "Default", StringComparison.OrdinalIgnoreCase))
            {
                try { routeId = RelayRouteResolver.Resolve(target.Host, target.FilePath)?.Id ?? "Default"; }
                catch { routeId = "Default"; }
            }
            var window = new SnmpCheckerWindow(target.Host, target.SnmpProfileId, routeId);
            window.Show();
            window.Activate();
        }

        void OpenTopologyMibBrowser(TopologyItem anchor)
        {
            try
            {
                SnmpMibBrowserLauncher.Launch(ActionNode(anchor)?.Host);
            }
            catch (Exception ex)
            {
                ModernMessageWindow.ShowMessage(this, "SNMP MIB Browser", ex.Message, ModernMessageKind.Warning);
            }
        }

        void SaveRebootSelectedNodes(TopologyItem anchor)
        {
            var targets = SelectedActionItems(anchor).Where(IsSoftwareUpdateTarget).Select(ActionNode)
                .Where(node => node != null && (node.Protocol == 0 || node.Protocol == 1) && !string.IsNullOrWhiteSpace(node.Host))
                .Distinct().ToList();
            if (targets.Count == 0) return;
            var preview = string.Join(Environment.NewLine, targets.Take(8).Select(node => "• " + node.Name + " (" + node.Host + ")"));
            if (targets.Count > 8) preview += Environment.NewLine + $"• … and {targets.Count - 8} more device(s)";
            if (!ModernMessageWindow.Confirm(this, "Confirm Save & Reboot",
                $"This will save the running configuration and immediately reboot {targets.Count} selected device(s).\nThe ping monitor and command execution will start only after you confirm this action.\n\n{preview}\n\nDo you really want to continue?",
                "Save & Reboot", ModernMessageKind.Question)) return;
            PingMonitorWindow.ShowSaveRebootTargets(this, targets);
        }

        void PingNode(TopologyItem i) =>
            PingMonitorWindow.ShowTargets(this, new[] { ActionNode(i) });

        void PingSelectedNodes(TopologyItem anchor) =>
            PingMonitorWindow.ShowTargets(
                this,
                SelectedActionItems(anchor)
                    .Where(item => !string.IsNullOrWhiteSpace(item.Host))
                    .Select(ActionNode)
                    .ToList()
            );

        void TracerouteSelectedNodes(TopologyItem anchor) =>
            PingMonitorWindow.ShowTracerouteTargets(
                this,
                SelectedActionItems(anchor)
                    .Where(item => !string.IsNullOrWhiteSpace(item.Host))
                    .Select(ActionNode)
                    .ToList()
            );

        (string Scheme, int Port) WebSettings(TopologyItem item)
        {
            var session = SessionProfileHintStore.Load().FindAnySession(FindDiscoveredDevice(item));
            var scheme = string.Equals(session?.WebProtocol, "http", StringComparison.OrdinalIgnoreCase) ? "http" : "https";
            var defaultPort = scheme == "http" ? 80 : 443;
            var configuredPort = session?.HttpsPort ?? defaultPort;
            return (scheme, configuredPort is >= 1 and <= 65535 ? configuredPort : defaultPort);
        }

        async void WebNode(TopologyItem i)
        {
            try
            {
                var settings = WebSettings(i);
                var defaultPort = settings.Scheme == "http" ? 80 : 443;
                var endpoint = await RelayTcpBridge.ResolveAsync(i.Host, settings.Port, null, default); var portSuffix = endpoint.Port == defaultPort ? "" : ":" + endpoint.Port;
                System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo(settings.Scheme + "://" + NetworkAddress.HostForUri(endpoint.Host) + portSuffix)
                    {
                        UseShellExecute = true,
                    }
                );
            }
            catch (Exception ex)
            {
                ModernMessageWindow.ShowMessage(this, "HTTP / HTTPS", ex.Message, ModernMessageKind.Error);
            }
        }

        void WebSelectedNodes(TopologyItem anchor)
        {
            foreach (var item in SelectedActionItems(anchor).Where(item => !string.IsNullOrWhiteSpace(item.Host)))
                WebNode(item);
        }

        ResolvedSessionCredentials ResolveTransferCredentials(TopologyItem item)
        {
            if (item == null)
                return null;

            topologySessionHints ??= SessionProfileHintStore.Load();
            var device = FindDiscoveredDevice(item);
            var lookupDevice = device ?? new SnmpDiscoveredDevice
            {
                Address = item.Host,
                Name = item.Name,
            };
            var knownSession = topologySessionHints.FindSession(lookupDevice);
            var knownCredentials = SessionCredentialResolver.Resolve(knownSession);
            if (knownCredentials != null
                && !string.IsNullOrWhiteSpace(knownCredentials.User)
                && !string.IsNullOrEmpty(knownCredentials.Password))
                return knownCredentials;

            return ResolveAssignedTopologyCredentials(device);
        }

        static ResolvedSessionCredentials ResolveAssignedTopologyCredentials(SnmpDiscoveredDevice device)
        {
            if (device == null)
                return null;
            if (!string.IsNullOrWhiteSpace(device.DirectSshUsername))
            {
                var directPassword = ProfileRepository.DecryptPassword(device.EncryptedDirectSshPassword);
                if (!string.IsNullOrEmpty(directPassword))
                    return new ResolvedSessionCredentials
                    {
                        User = device.DirectSshUsername,
                        Password = directPassword,
                        SourceName = "Direct topology credentials",
                    };
            }
            if (device.MatchedSshProfileId.HasValue)
            {
                var profile = ProfileRepository.Load()
                    .FirstOrDefault(candidate => candidate.Id == device.MatchedSshProfileId.Value);
                if (profile != null)
                {
                    var password = ProfileRepository.DecryptPassword(profile.EncryptedPassword);
                    if (!string.IsNullOrWhiteSpace(profile.User) && !string.IsNullOrEmpty(password))
                        return new ResolvedSessionCredentials
                        {
                            User = profile.User,
                            Password = password,
                            SourceName = "SSH profile " + profile.Name,
                        };
                }
            }
            return null;
        }

        void TransferNode(TopologyItem item)
        {
            var credentials = ResolveTransferCredentials(item);
            if (credentials == null)
            {
                ModernMessageWindow.ShowMessage(
                    this,
                    "File Transfer",
                    "No usable username and password were found for " + item.Name + ".",
                    ModernMessageKind.Warning);
                return;
            }
            ScpFileTransferWindow.ShowDirectConnection(this, ActionNode(item), credentials);
        }

        void TransferSelectedNodes(TopologyItem anchor)
        {
            var missing = new List<string>();
            foreach (var item in SelectedActionItems(anchor)
                .Where(candidate => !string.IsNullOrWhiteSpace(candidate.Host)))
            {
                var credentials = ResolveTransferCredentials(item);
                if (credentials == null)
                {
                    missing.Add(item.Name);
                    continue;
                }
                ScpFileTransferWindow.ShowDirectConnection(this, ActionNode(item), credentials);
            }
            if (missing.Count > 0)
                ModernMessageWindow.ShowMessage(
                    this,
                    "File Transfer",
                    "No usable username and password were found for: " + string.Join(", ", missing) + ".",
                    ModernMessageKind.Warning);
        }

        bool IsSoftwareUpdateTarget(TopologyItem item) =>
            item != null
            && !string.IsNullOrWhiteSpace(item.Host)
            && string.Equals(DeviceFaceplateCode(item), "FE", StringComparison.OrdinalIgnoreCase);

        void SoftwareUpdateSelectedNodes(TopologyItem anchor)
        {
            var targets = SelectedActionItems(anchor)
                .Where(IsSoftwareUpdateTarget)
                .Select(ActionNode)
                .Where(node => node != null && node.Protocol == 1 && !string.IsNullOrWhiteSpace(node.Host))
                .Distinct()
                .ToList();
            if (targets.Count == 0)
            {
                ModernMessageWindow.ShowMessage(this, "Software Update", "Software Update supports Fabric Engine and VSP switches.", ModernMessageKind.Warning);
                return;
            }
            var updateWindow = new SoftwareUpdateWindow(targets);
            updateWindow.Show();
            updateWindow.Activate();
        }

        void ImportSelectedNodes(TopologyItem anchor)
        {
            var targets = SelectedActionItems(anchor);
            var devices = discoveredDevices
                .Where(device => targets.Any(item =>
                    string.Equals(item.Host, device.Address, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.Name, device.Name, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (devices.Count == 0)
            {
                ModernMessageWindow.ShowMessage(this, "Add to NetOps", "None of the selected nodes has a discovery device record.", ModernMessageKind.Warning);
                return;
            }
            ShowImport(devices);
        }

        void HideSelectedNodes(TopologyItem anchor)
        {
            foreach (var item in SelectedActionItems(anchor))
                RememberCustomHidden(item);
            SaveCustomHiddenDeviceKeys();
            selectedTopologyItems.RemoveWhere(IsCustomHidden);
            Draw(true);
        }

        async void LaunchNode(TopologyItem i)
        {
            var error = await LaunchNodeAsync(i);
            if (!string.IsNullOrWhiteSpace(error))
                ModernMessageWindow.ShowMessage(this, "Terminal", error, ModernMessageKind.Information);
        }

        async void LaunchSelectedNodes(TopologyItem anchor)
        {
            var targets = SelectedActionItems(anchor)
                .Where(item => !string.IsNullOrWhiteSpace(item.Host))
                .ToList();
            var errors = new List<string>();
            foreach (var item in targets)
            {
                var error = await LaunchNodeAsync(item);
                if (!string.IsNullOrWhiteSpace(error))
                    errors.Add(error);
                await Task.Delay(250);
            }
            if (errors.Count > 0)
                ModernMessageWindow.ShowMessage(
                    this,
                    "Terminal",
                    string.Join(Environment.NewLine, errors.Take(8))
                        + (errors.Count > 8 ? Environment.NewLine + $"\u2026and {errors.Count - 8} more" : ""),
                    ModernMessageKind.Information
                );
        }

        async Task<string> LaunchNodeAsync(TopologyItem i)
        {
            var device = FindDiscoveredDevice(i);
            var lookupDevice = device ?? new SnmpDiscoveredDevice
            {
                Address = i.Host,
                Name = i.Name,
            };
            var sessionHints = SessionProfileHintStore.Load();
            var knownSession = sessionHints.FindSession(lookupDevice);
            var matchedSession = knownSession ?? sessionHints.FindAnySession(lookupDevice);
            var knownCredentials = SessionCredentialResolver.Resolve(knownSession);
            var assignedCredentials = ResolveAssignedTopologyCredentials(device);
            var credentials = knownCredentials ?? assignedCredentials;
            if (credentials == null || string.IsNullOrWhiteSpace(credentials.User))
            {
                if (!AssignSshProfileNode(i))
                    return i.Name + ": terminal launch cancelled because no SSH credentials are assigned.";
                device = FindDiscoveredDevice(i);
                credentials = ResolveAssignedTopologyCredentials(device);
                if (credentials == null)
                    return i.Name + " has no usable SSH credentials.";
            }
            try
            {
                if (!await AcliSetupCoordinator.EnsureInstalledAsync(this))
                    return "ACLI Terminal is not available.";
                var user = credentials.User;
                var password = credentials.Password;
                var credentialSource = credentials.SourceName;
                var login = string.IsNullOrWhiteSpace(user)
                    ? ""
                    : "-l " + AcliProcessArguments.SshLogin(user, password) + " ";
                var endpoint = await RelayTcpBridge.ResolveAsync(i.Host, matchedSession?.Port > 0 ? matchedSession.Port : 22, matchedSession?.FilePath, default); var remoteCommand = login + endpoint.Host + " " + endpoint.Port;
                // Topology launches follow the same containing-window precedence as the
                // session tree: session override first, otherwise the shared ACLI default.
                var windowName = string.IsNullOrWhiteSpace(matchedSession?.ContainingWindow)
                    ? "ACLI"
                    : matchedSession.ContainingWindow.Trim();
                if (AppSettings.Load().TerminalEngine == "Integrated")
                    IntegratedTerminalService.Open(windowName, i.Name, remoteCommand, i.Host, string.Join(" ", i.Type, i.Software));
                else
                    AcliProcessArguments.StartConsoleZ(windowName, i.Name, remoteCommand);
                StatusText.Text = "Launched " + i.Name + " with " + credentialSource;
                return null;
            }
            catch (Exception ex)
            {
                return i.Name + ": " + ex.Message;
            }
        }

        void DetailsNode(TopologyItem item)
        {
            var source = FindDiscoveredDevice(item);
            var current = DeviceDetailsSnapshot(item, source);
            var session = SessionProfileHintStore.Load().FindAnySession(current);
            ApplyManagedSessionToDeviceDetails(current, session);
            var dialog = new TopologyDeviceDetailsWindow(
                current,
                () => RefreshDeviceDetailsAsync(item),
                pollingStatusProvider: () => DevicePollingStatus(item));
            dialog.Show();
        }

        static void ApplyManagedSessionToDeviceDetails(
            SnmpDiscoveredDevice details,
            SessionNode session)
        {
            if (details == null || session == null)
                return;
            if (!string.IsNullOrWhiteSpace(session.Host))
            {
                if (!string.IsNullOrWhiteSpace(details.Address)
                    && !string.Equals(details.Address, session.Host, StringComparison.OrdinalIgnoreCase)
                    && !(details.ManagementAddressAliases ?? new List<string>()).Contains(
                        details.Address,
                        StringComparer.OrdinalIgnoreCase))
                    details.ManagementAddressAliases.Add(details.Address);
                details.Address = session.Host;
            }
            if (!string.IsNullOrWhiteSpace(session.SnmpProfileId))
            {
                details.MatchedSnmpProfileId = session.SnmpProfileId;
                details.MatchedSnmpProfileName = SnmpProfileRepository.Load()
                    .FirstOrDefault(profile => string.Equals(
                        profile.Id,
                        session.SnmpProfileId,
                        StringComparison.OrdinalIgnoreCase))?.Name
                    ?? details.MatchedSnmpProfileName;
            }
        }

        DevicePollingStatusInfo DevicePollingStatus(TopologyItem item)
        {
            if (pollingToggle?.IsChecked != true || item?.LastPolled == null)
                return null;
            var overall = PollingOverallStatus(item);
            return new DevicePollingStatusInfo
            {
                Status = overall,
                IsOnline = overall == "Online" ? true : overall == "Offline" ? false : null,
                Detail = PollingHistoryText(item),
            };
        }

        static SnmpDiscoveredDevice DeviceDetailsSnapshot(TopologyItem item, SnmpDiscoveredDevice source)
        {
            string Prefer(string primary, string fallback) => string.IsNullOrWhiteSpace(primary) ? fallback : primary;
            return new SnmpDiscoveredDevice
            {
                Address = item.Host,
                Name = Prefer(item.Name, source?.Name),
                Description = Prefer(item.Type, source?.Description),
                SoftwareVersion = Prefer(item.Software, source?.SoftwareVersion),
                Location = Prefer(item.Location, source?.Location),
                Uptime = Prefer(item.Uptime, source?.Uptime),
                LldpCapabilities = Prefer(item.LldpCapabilities, source?.LldpCapabilities),
                LldpChassisId = Prefer(item.LldpChassisId, source?.LldpChassisId),
                MatchedSnmpProfileName = source?.MatchedSnmpProfileName,
                MatchedSshProfileId = source?.MatchedSshProfileId,
                MatchedSshProfileName = source?.MatchedSshProfileName,
                DirectSshUsername = source?.DirectSshUsername,
                EncryptedDirectSshPassword = source?.EncryptedDirectSshPassword,
                HasKnownSessionCredentials = source?.HasKnownSessionCredentials == true,
                SnmpReadable = source?.SnmpReadable ?? item.SnmpReadable,
                IsisArea = item.IsisArea,
                IsisAreaName = item.IsisAreaName,
                IsisAreaNames = item.IsisAreaNames != null
                    ? new Dictionary<string, string>(item.IsisAreaNames, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                IsisRemoteAreas = item.IsisRemoteAreas?.ToList() ?? new List<string>(),
                IsisAreaBoundary = item.IsisAreaBoundary,
                IsisAreaBoundaryRole = item.IsisAreaBoundaryRole,
                IsisAdjacencyCount = item.IsisAdjacencyCount,
                IsisHomeAdjacencyCount = item.IsisHomeAdjacencyCount,
                IsisRemoteAdjacencyCount = item.IsisRemoteAdjacencyCount,
                VirtualIstUp = item.VirtualIstUp,
                VirtualIstPeerIp = item.VirtualIstPeerIp,
                VirtualIstLocalIp = item.VirtualIstLocalIp,
                VirtualIstVlanId = item.VirtualIstVlanId,
                VirtualIstIsid = item.VirtualIstIsid,
                FabricExtendSourceAddress = item.FabricExtendSourceAddress,
                LldpNeighbors = source?.LldpNeighbors ?? item.Neighbors ?? new List<string>(),
                LldpNeighborAddresses = source?.LldpNeighborAddresses ?? item.NeighborAddresses ?? new List<string>(),
                LldpLinks = source?.LldpLinks?.Count > 0 ? source.LldpLinks : item.Links ?? new List<SnmpNeighborLink>(),
                Interfaces = source?.Interfaces ?? new List<SnmpInterfaceInfo>(),
                MltGroups = source?.MltGroups ?? new List<SnmpMltGroup>(),
                IsisAdjacencies = source?.IsisAdjacencies ?? new List<SnmpIsisAdjacencyInfo>(),
                FabricAttachAssignments = source?.FabricAttachAssignments ?? new List<SnmpFabricAttachAssignment>(),
                FabricAttachElements = source?.FabricAttachElements ?? new List<SnmpFabricAttachElement>(),
                ForwardingDatabase = source?.ForwardingDatabase ?? new List<SnmpForwardingEntry>(),
                ForwardingDatabaseRead = source?.ForwardingDatabaseRead == true,
            };
        }

        async Task<SnmpDiscoveredDevice> RefreshDeviceDetailsAsync(TopologyItem item)
        {
            var assignmentHints = SessionProfileHintStore.Load();
            var lookup = FindDiscoveredDevice(item) ?? new SnmpDiscoveredDevice
            {
                Address = item.Host,
                Name = item.Name,
                Description = item.Type
            };
            var session = assignmentHints.FindAnySession(lookup);
            var target = string.IsNullOrWhiteSpace(session?.Host) ? item.Host : session.Host;
            var profiles = SnmpProfileSelection.ForDiscovery(SnmpProfileRepository.Load(), assignmentHints.SnmpProfileIds);
            if (profiles.Count == 0)
                throw new InvalidOperationException("No SNMP discovery profile is enabled.");
            var progress = new Progress<string>(message => StatusText.Text = message);
            // An explicitly selected topology route is authoritative. Only an
            // inherited/default topology falls back to the concrete session path.
            // This keeps details on the same relay even when the host also exists
            // in another folder with a different route.
            using var route = !string.IsNullOrWhiteSpace(topologyConnectionRoute)
                && !topologyConnectionRoute.Equals("Default", StringComparison.OrdinalIgnoreCase)
                    ? RelayOperationContext.ForRoute(topologyConnectionRoute)
                    : session != null
                        ? RelayOperationContext.ForHost(target, session.FilePath)
                        : RelayOperationContext.ForRoute("Default");
            var result = await Task.Run(() => SnmpTopologyDiscoveryService.DiscoverAsync(
                SnmpTopologyDiscoveryService.ParseTargets(target), profiles, progress, CancellationToken.None, 0, null, assignmentHints.SnmpProfileIds, excludedAddresses: null, includeForwardingDatabase: true));
            var refreshed = result.FirstOrDefault(x =>
                string.Equals(x.Address, target, StringComparison.OrdinalIgnoreCase)
                || (x.ManagementAddressAliases ?? new List<string>()).Contains(
                    target,
                    StringComparer.OrdinalIgnoreCase));
            if (refreshed == null)
                throw new InvalidOperationException(
                    item.Name + " did not answer the SNMP request at " + target + ".");
            StatusText.Text = item.Name + " device details refreshed";
            // A details refresh may return a restricted SNMP view (for example
            // counters instead of sysDescr/IS-IS data). It enriches the dialog,
            // but must never reclassify the node or create topology areas.
            var details = DeviceDetailsSnapshot(item, refreshed);
            ApplyManagedSessionToDeviceDetails(details, session);
            return details;
        }

        async void RediscoverSelectedNodes(TopologyItem anchor)
        {
            var targets = SelectedActionItems(anchor).Distinct().ToList();
            var successful = 0;
            foreach (var target in targets)
            {
                if (await RediscoverNodeAsync(target))
                    successful++;
            }

            if (targets.Count > 1)
                StatusText.Text = $"Rediscovery completed: {successful} of {targets.Count} devices successful";
        }

        void PreserveRequestedTopologySeeds(
            List<SnmpDiscoveredDevice> current,
            IEnumerable<SnmpDiscoveredDevice> previous,
            IEnumerable<System.Net.IPAddress> requestedTargets)
        {
            var targets = (requestedTargets ?? Enumerable.Empty<System.Net.IPAddress>())
                .Select(address => address.ToString())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (targets.Count == 0)
                return;

            var previousDevices = (previous ?? Enumerable.Empty<SnmpDiscoveredDevice>()).ToList();
            var sessionHints = SessionProfileHintStore.Load();
            foreach (var target in targets)
            {
                if (current.Any(device =>
                    string.Equals(device.Address, target, StringComparison.OrdinalIgnoreCase)
                    || (device.ManagementAddressAliases ?? new List<string>()).Contains(
                        target,
                        StringComparer.OrdinalIgnoreCase)))
                    continue;

                var retained = previousDevices.FirstOrDefault(device =>
                    string.Equals(device.Address, target, StringComparison.OrdinalIgnoreCase)
                    || (device.ManagementAddressAliases ?? new List<string>()).Contains(
                        target,
                        StringComparer.OrdinalIgnoreCase));
                var lookup = retained ?? new SnmpDiscoveredDevice
                {
                    Address = target,
                    Name = target,
                    Description = "Unknown device"
                };
                var session = sessionHints.FindAnySession(lookup);

                // Do not turn a range scan into hundreds of anonymous nodes. A
                // non-responsive seed is retained when it was already known, when
                // it maps to a NetOps session, or when it was the single explicit
                // target requested by the user.
                if (retained == null && session == null && targets.Count != 1)
                    continue;

                var fallback = retained ?? new SnmpDiscoveredDevice
                {
                    Address = target,
                    Name = string.IsNullOrWhiteSpace(session?.Name) ? target : session.Name,
                    Description = string.IsNullOrWhiteSpace(session?.SwitchType)
                        ? "Unknown device"
                        : session.SwitchType,
                    SoftwareVersion = session?.SoftwareVersion ?? string.Empty,
                    Location = session?.SysLocation ?? string.Empty,
                    Uptime = session?.SysUptime ?? string.Empty,
                    MatchedSnmpProfileId = session?.SnmpProfileId,
                    MatchedSshProfileId = session != null && session.ProfileId > 0
                        ? session.ProfileId
                        : session?.DiscoverySshProfileId
                };
                fallback.SnmpReadable = false;
                if (session != null)
                {
                    var credentials = SessionCredentialResolver.Resolve(session);
                    fallback.HasKnownSessionCredentials = credentials != null
                        && !string.IsNullOrWhiteSpace(credentials.User);
                }
                current.Add(fallback);
                SnmpTopologyDiscoveryService.AppendRelatedLog(
                    "seed-fallback",
                    $"Requested seed retained without SNMP response: Target={target}; Name={fallback.Name}; "
                        + $"Source={(retained != null ? "previous topology" : session != null ? "NetOps session" : "explicit seed")}");
            }
        }

        async Task<bool> RediscoverNodeAsync(TopologyItem item)
        {
            if (string.IsNullOrWhiteSpace(item.Host))
            {
                ModernMessageWindow.ShowMessage(this, "Rediscover device", "The selected device has no usable management address.", ModernMessageKind.Warning);
                return false;
            }
            var previous = discoveredDevices.FirstOrDefault(device => DeviceIdentifiesItem(device, item));
            var lookup = previous ?? new SnmpDiscoveredDevice { Address = item.Host, Name = item.Name };
            var preferredProfileId = SessionProfileHintStore.Load().FindAnySession(lookup)?.SnmpProfileId;
            if (string.IsNullOrWhiteSpace(preferredProfileId)) preferredProfileId = previous?.MatchedSnmpProfileId;
            var allProfiles = SnmpProfileRepository.Load();
            var profiles = allProfiles.Where(x => x.UseForDiscovery).ToList();
            var assignedProfile = allProfiles.FirstOrDefault(profile =>
                !string.IsNullOrWhiteSpace(preferredProfileId)
                && string.Equals(profile.Id, preferredProfileId, StringComparison.OrdinalIgnoreCase));
            if (assignedProfile != null
                && profiles.All(profile => !string.Equals(profile.Id, assignedProfile.Id, StringComparison.OrdinalIgnoreCase)))
                profiles.Insert(0, assignedProfile);
            if (profiles.Count == 0)
            {
                ModernMessageWindow.ShowMessage(this, "Rediscover device", "Select at least one SNMP discovery profile first.", ModernMessageKind.Warning);
                return false;
            }

            discoveryCancellation?.Cancel();
            discoveryCancellation = new CancellationTokenSource();
            DiscoveryProgressOverlay.Visibility = Visibility.Visible;
            StartDiscoveryElapsed();
            discoveryStatisticsFinalized = false;
            DiscoveryPhaseText.Text = "Rediscovering " + item.Name;
            DiscoveryDetailText.Text = "Reading SNMP, link and device information from " + item.Host + "\u2026";
            try
            {
                IReadOnlyDictionary<string, string> preferredProfiles = null;
                if (!string.IsNullOrWhiteSpace(preferredProfileId))
                {
                    preferredProfiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        [NetworkAddress.NormalizeHost(item.Host)] = preferredProfileId
                    };
                }
                var progress = new Progress<string>(message => DiscoveryDetailText.Text = message);
                var result = await Task.Run(
                    () => SnmpTopologyDiscoveryService.DiscoverAsync(
                        SnmpTopologyDiscoveryService.ParseTargets(item.Host),
                        profiles,
                        progress,
                        discoveryCancellation.Token,
                        0,
                        null,
                        preferredProfiles),
                    discoveryCancellation.Token);
                var refreshed = FindDiscoveredDevice(result, item);
                if (refreshed == null)
                {
                    // A device which does not answer SNMP can still be a perfectly
                    // valid topology node. Re-read the SNMP-capable devices that
                    // advertised it and rebuild the LLDP/SONMP/CDP fallback instead
                    // of treating the target as missing.
                    var sourceAddresses = discoveredDevices
                        .Where(device => device.SnmpReadable
                            && !string.IsNullOrWhiteSpace(device.Address)
                            && (device.LldpLinks ?? new List<SnmpNeighborLink>()).Any(link =>
                                LinkIdentifiesItem(link, item)))
                        .Select(device => device.Address)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Select(address => System.Net.IPAddress.TryParse(address, out var parsed) ? parsed : null)
                        .Where(address => address != null)
                        .ToList();
                    if (sourceAddresses.Count > 0)
                    {
                        DiscoveryDetailText.Text =
                            $"{item.Name} did not answer SNMP. Reading {sourceAddresses.Count} known neighbor source(s)...";
                        var neighborResult = await Task.Run(
                            () => SnmpTopologyDiscoveryService.DiscoverAsync(
                                sourceAddresses,
                                profiles,
                                progress,
                                discoveryCancellation.Token,
                                0),
                            discoveryCancellation.Token);
                        foreach (var neighbor in neighborResult)
                            if (!result.Any(candidate => DeviceIdentityKeys(candidate)
                                .Intersect(DeviceIdentityKeys(neighbor), StringComparer.OrdinalIgnoreCase).Any()))
                                result.Add(neighbor);
                        refreshed = FindDiscoveredDevice(result, item);
                    }
                }
                if (refreshed == null)
                {
                    var retained = discoveredDevices.FirstOrDefault(device => DeviceIdentifiesItem(device, item));
                    if (retained != null)
                    {
                        StatusText.Text = item.Name + " retained as a topology-only device (no SNMP response)";
                        ModernMessageWindow.ShowMessage(
                            this,
                            "Rediscover device",
                            item.Name + " did not answer SNMP and no reporting neighbor could refresh it. "
                                + "The existing topology node was retained.",
                            ModernMessageKind.Information);
                        return true;
                    }
                    ModernMessageWindow.ShowMessage(
                        this,
                        "Rediscover device",
                        item.Name + " did not answer SNMP and was not reported by a known LLDP, SONMP or CDP neighbor.",
                        ModernMessageKind.Warning);
                    return false;
                }
                if (previous != null)
                    PreserveFallbackMetadata(previous, refreshed);
                if (previous?.MatchedSshProfileId.HasValue == true)
                {
                    refreshed.MatchedSshProfileId = previous.MatchedSshProfileId;
                    refreshed.MatchedSshProfileName = previous.MatchedSshProfileName;
                }
                if (!string.IsNullOrWhiteSpace(previous?.DirectSshUsername))
                {
                    refreshed.DirectSshUsername = previous.DirectSshUsername;
                    refreshed.EncryptedDirectSshPassword = previous.EncryptedDirectSshPassword;
                    refreshed.MatchedSshProfileName = "Direct credentials";
                    refreshed.HasKnownSessionCredentials = true;
                }
                var matchingSession = SessionProfileHintStore.Load().FindSession(refreshed);
                var matchingCredentials = SessionCredentialResolver.Resolve(matchingSession);
                if (matchingCredentials != null && !string.IsNullOrWhiteSpace(matchingCredentials.User))
                {
                    refreshed.HasKnownSessionCredentials = true;
                    refreshed.MatchedSshProfileName ??= matchingCredentials.SourceName;
                }
                else if (AppSettings.Load().TopologySshMatching && refreshed.SnmpReadable)
                    await Task.Run(() => SshProfileMatcher.MatchAsync(new List<SnmpDiscoveredDevice> { refreshed }, progress, discoveryCancellation.Token), discoveryCancellation.Token);
                if (string.IsNullOrWhiteSpace(refreshed.MatchedSnmpProfileId)
                    && !string.IsNullOrWhiteSpace(previous?.MatchedSnmpProfileId))
                    refreshed.MatchedSnmpProfileId = previous.MatchedSnmpProfileId;

                MergeRediscoveredDevices(result, item);
                Draw(true);
                var added = items.Count(topologyItem => result.Any(device => DeviceIdentifiesItem(device, topologyItem))) - 1;
                StatusText.Text = item.Name + " rediscovered successfully"
                    + (added > 0 ? $" · {added} neighbor(s) updated or added" : string.Empty);
                return true;
            }
            catch (OperationCanceledException)
            {
                StatusText.Text = "Rediscovery cancelled";
                return false;
            }
            catch (Exception ex)
            {
                ModernMessageWindow.ShowMessage(this, "Rediscover device", ex.Message, ModernMessageKind.Error);
                return false;
            }
            finally
            {
                StopDiscoveryElapsed();
                DiscoveryProgressOverlay.Visibility = Visibility.Collapsed;
            }
        }

        static SnmpDiscoveredDevice FindDiscoveredDevice(
            IEnumerable<SnmpDiscoveredDevice> devices,
            TopologyItem item)
        {
            return devices?.FirstOrDefault(device => DeviceIdentifiesItem(device, item));
        }

        static bool DeviceIdentifiesItem(SnmpDiscoveredDevice device, TopologyItem item)
        {
            if (device == null || item == null)
                return false;
            if (!string.IsNullOrWhiteSpace(device.LldpChassisId)
                && !string.IsNullOrWhiteSpace(item.LldpChassisId))
                return LldpNeighborIdentity.ChassisIdsCompatible(
                    device.LldpChassisId, item.LldpChassisId, device.Name, item.Name);
            return (!string.IsNullOrWhiteSpace(item.Host)
                    && (string.Equals(device.Address, item.Host, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(device.FabricExtendSourceAddress, item.Host, StringComparison.OrdinalIgnoreCase)
                        || (device.ManagementAddressAliases ?? new List<string>()).Contains(
                            item.Host,
                            StringComparer.OrdinalIgnoreCase)))
                || (!string.IsNullOrWhiteSpace(item.Name)
                    && string.Equals(device.Name, item.Name, StringComparison.OrdinalIgnoreCase)
                    && LldpNeighborIdentity.ChassisIdsCompatible(
                        device.LldpChassisId, item.LldpChassisId, device.Name, item.Name));
        }

        static bool LinkIdentifiesItem(SnmpNeighborLink link, TopologyItem item)
        {
            if (link == null || item == null)
                return false;
            if (!string.IsNullOrWhiteSpace(link.ChassisId)
                && !string.IsNullOrWhiteSpace(item.LldpChassisId))
                return LldpNeighborIdentity.ChassisIdsCompatible(
                    link.ChassisId, item.LldpChassisId, link.Name, item.Name);
            return (!string.IsNullOrWhiteSpace(item.Host)
                    && string.Equals(link.Address, item.Host, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(item.Name)
                    && string.Equals(link.Name, item.Name, StringComparison.OrdinalIgnoreCase)
                    && LldpNeighborIdentity.ChassisIdsCompatible(
                        link.ChassisId, item.LldpChassisId, link.Name, item.Name));
        }

        void ImportNode(TopologyItem i)
        {
            var device = discoveredDevices.FirstOrDefault(x => x.Address == i.Host);
            if (device != null)
                ShowImport(new[] { device });
        }

        void AddToNetOps_Click(object s, RoutedEventArgs e) => ShowImport(discoveredDevices);

        void ShowImport(IEnumerable<SnmpDiscoveredDevice> devices)
        {
            var dialog = new DiscoveredDeviceImportWindow(devices) { Owner = this };
            if (dialog.ShowDialog() == true)
                StatusText.Text = dialog.ImportedCount + " device(s) added to NetOps Workspace";
        }

        TextBlock AddText(string text, double x, double y, double size, Brush brush = null)
        {
            var t = new TextBlock
            {
                Text = text,
                FontSize = size,
                Foreground = brush ?? (Brush)FindResource("SecondaryBrush"),
            };
            Canvas.SetLeft(t, x);
            Canvas.SetTop(t, y);
            TopologyCanvas.Children.Add(t);
            return t;
        }

        void Profiles_Click(object s, RoutedEventArgs e)
        {
            var d = new SnmpProfileManagerWindow { Owner = this };
            d.ShowDialog();
            ProfileStatusText.Text =
                SnmpProfileRepository.Load().Count(x => x.UseForDiscovery)
                + " SNMP profiles selected";
        }

        void OpenDiscoveryLog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var path = SnmpTopologyDiscoveryService.DiscoveryLogPath;
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                if (!File.Exists(path))
                    File.WriteAllText(
                        path,
                        $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} Discovery log created. No discovery run has been logged yet.{Environment.NewLine}"
                    );
                System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }
                );
            }
            catch (Exception ex)
            {
                ModernMessageWindow.ShowMessage(
                    this,
                    "Discovery log",
                    "The discovery log could not be opened.\n\n" + ex.Message,
                    ModernMessageKind.Error
                );
            }
        }

        async void RefreshLayout_Click(object s, RoutedEventArgs e) =>
            await RefreshTopologyWithProgressAsync(() => Draw());

        async void LayoutBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded && string.IsNullOrWhiteSpace(branchLayoutOverride))
            {
                var saved = AppSettings.Load();
                saved.TopologyLayout = SelectedLayout();
                saved.Save();
            }
            if (IsLoaded && items.Count > 0)
            {
                await RefreshTopologyWithProgressAsync(() =>
                {
                    if (expandedGroupParent != null)
                    {
                        ApplyGroupedBranchLayout();
                        Draw(true);
                    }
                    else
                        Draw();
                });
            }
        }

        void MergeRediscoveredDevices(IEnumerable<SnmpDiscoveredDevice> rediscovered, TopologyItem anchor)
        {
            var offset = 0;
            foreach (var incoming in rediscovered ?? Enumerable.Empty<SnmpDiscoveredDevice>())
            {
                var existingDevice = discoveredDevices.FirstOrDefault(candidate =>
                    DeviceIdentityKeys(candidate).Intersect(DeviceIdentityKeys(incoming), StringComparer.OrdinalIgnoreCase).Any());
                if (existingDevice != null && !ReferenceEquals(existingDevice, incoming))
                    PreserveFallbackMetadata(existingDevice, incoming);
                if (existingDevice != null)
                    discoveredDevices[discoveredDevices.IndexOf(existingDevice)] = incoming;
                else
                    discoveredDevices.Add(incoming);

                var topologyItem = items.FirstOrDefault(candidate => DeviceIdentifiesItem(incoming, candidate));
                if (topologyItem == null)
                {
                    topologyItem = new TopologyItem
                    {
                        X = anchor.X + 190 + (offset % 3) * 34,
                        Y = anchor.Y + (offset / 3) * 100
                    };
                    items.Add(topologyItem);
                    offset++;
                }
                ApplyDiscoveredDevice(topologyItem, incoming);
            }
        }

        static void ApplyDiscoveredDevice(TopologyItem item, SnmpDiscoveredDevice device)
        {
            item.Name = string.IsNullOrWhiteSpace(device.Name) ? device.Address : device.Name;
            item.Host = device.Address;
            device.Description = SessionMetadataRefreshService.PreferredDeviceType(item.Type, device.Description);
            item.Type = device.Description;
            item.Software = device.SoftwareVersion;
            item.Location = device.Location;
            item.Uptime = device.Uptime;
            item.LldpCapabilities = device.LldpCapabilities;
            item.LldpChassisId = device.LldpChassisId;
            item.SnmpReadable = device.SnmpReadable;
            item.IsisArea = device.IsisArea;
            item.IsisAreaName = device.IsisAreaName;
            item.IsisAreaNames = device.IsisAreaNames != null
                ? new Dictionary<string, string>(device.IsisAreaNames, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            item.IsisRemoteAreas = device.IsisRemoteAreas?.ToList() ?? new List<string>();
            item.IsisAreaBoundary = device.IsisAreaBoundary;
            item.IsisAreaBoundaryRole = device.IsisAreaBoundaryRole;
            item.IsisAdjacencyCount = device.IsisAdjacencyCount;
            item.IsisHomeAdjacencyCount = device.IsisHomeAdjacencyCount;
            item.IsisRemoteAdjacencyCount = device.IsisRemoteAdjacencyCount;
            item.VirtualIstUp = device.VirtualIstUp;
            item.VirtualIstPeerIp = device.VirtualIstPeerIp;
            item.VirtualIstLocalIp = device.VirtualIstLocalIp;
            item.VirtualIstVlanId = device.VirtualIstVlanId;
            item.VirtualIstIsid = device.VirtualIstIsid;
            item.FabricExtendSourceAddress = device.FabricExtendSourceAddress;
            item.Neighbors = device.LldpNeighbors ?? new List<string>();
            item.NeighborAddresses = device.LldpNeighborAddresses ?? new List<string>();
            item.Links = device.LldpLinks ?? new List<SnmpNeighborLink>();
        }

        async void NodeStyleBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded && items.Count > 0)
                await RefreshTopologyWithProgressAsync(() => Draw(true));
        }

        async void NodeLabelToggle_Click(object sender, RoutedEventArgs e)
        {
            var saved = AppSettings.Load();
            saved.TopologyNodeLabel = NodeLabelToggle?.IsChecked == true ? "Name" : "IP";
            saved.Save();
            if (IsLoaded && items.Count > 0)
                await RefreshTopologyWithProgressAsync(() => Draw(true));
        }

        async void LinkSpeed_Click(object s, RoutedEventArgs e)
        {
            var saved = AppSettings.Load();
            saved.TopologyShowPortLabels = LinkSpeedBox?.IsChecked == true;
            saved.Save();
            if (IsLoaded && items.Count > 0)
                await RefreshTopologyWithProgressAsync(() => Draw(true));
        }

        async void LinkDisplayMode_Click(object sender, RoutedEventArgs e)
        {
            var saved = AppSettings.Load();
            saved.TopologyLinkColorMode = LinkDisplayModeToggle?.IsChecked == true ? "Type" : "Speed";
            saved.Save();
            if (IsLoaded && items.Count > 0)
                await RefreshTopologyWithProgressAsync(() => Draw(true));
            else
                UpdateLinkLegend();
        }

        async void AnimationToggle_Click(object sender, RoutedEventArgs e)
        {
            var saved = AppSettings.Load();
            saved.TopologyAnimations = AnimationToggle?.IsChecked == true;
            saved.Save();
            if (IsLoaded && items.Count > 0)
                await RefreshTopologyWithProgressAsync(() => Draw(true));
        }

        async void NodeGroupingToggle_Click(object sender, RoutedEventArgs e)
        {
            var saved = AppSettings.Load();
            saved.TopologyGroupLargeBranches = NodeGroupingToggle?.IsChecked == true;
            saved.Save();
            if (expandedGroupParent != null)
                ExitGroupedBranch();
            if (IsLoaded && items.Count > 0)
                await RefreshTopologyWithProgressAsync(() => Draw(true));
        }

        void ApplyManualGroupCollapse()
        {
            foreach (var group in items
                .Where(item => !string.IsNullOrWhiteSpace(item.ManualGroupId))
                .GroupBy(item => item.ManualGroupId, StringComparer.OrdinalIgnoreCase))
            {
                var members = group.ToList();
                if (members.Count == 0 || !members.Any(member => member.ManualGroupCollapsed))
                    continue;

                var memberSet = new HashSet<TopologyItem>(members);
                // A collapsed manual group is represented by exactly one device.
                // Previously every member with an external connection remained
                // visible, which meant that groups in real network topologies often
                // appeared not to collapse at all.
                var representative = members
                    .OrderBy(member => member.X)
                    .ThenBy(member => member.Y)
                    .First();

                foreach (var member in members.Where(member => !ReferenceEquals(member, representative)))
                {
                    if (nodeVisuals.TryGetValue(member, out var visual))
                        visual.Visibility = Visibility.Collapsed;
                }
                foreach (var link in linkVisuals)
                {
                    var hiddenEndpoint =
                        (memberSet.Contains(link.A) && !ReferenceEquals(link.A, representative))
                        || (memberSet.Contains(link.B) && !ReferenceEquals(link.B, representative));
                    if (hiddenEndpoint)
                        SetLinkVisibility(link, false);
                }
            }

            foreach (var visual in manualGroupVisuals)
                UpdateManualGroupVisual(visual);
            UpdateStructuralOverlayVisibility();
        }

        void ApplyNodeGrouping()
        {
            if (NodeGroupingToggle?.IsChecked != true || linkVisuals.Count == 0)
                return;

            var neighbors = items.ToDictionary(
                item => item,
                _ => new HashSet<TopologyItem>()
            );
            foreach (var link in linkVisuals.Where(link => link.A != null && link.B != null))
            {
                neighbors[link.A].Add(link.B);
                neighbors[link.B].Add(link.A);
            }

            if (expandedGroupParent != null && neighbors.ContainsKey(expandedGroupParent))
            {
                var visible = new HashSet<TopologyItem>(expandedGroupChildren) { expandedGroupParent };
                // A vIST cluster is one logical unit. If one member belongs to
                // the current drill-down view, keep its peer visible as well.
                foreach (var member in visible.Where(HasVirtualIstPeer).ToList())
                {
                    var peer = FindVirtualIstPeer(member);
                    if (peer != null)
                        visible.Add(peer);
                }
                foreach (var pair in nodeVisuals)
                    pair.Value.Visibility = visible.Contains(pair.Key) ? Visibility.Visible : Visibility.Collapsed;
                foreach (var link in linkVisuals)
                {
                    var show = visible.Contains(link.A) && visible.Contains(link.B);
                    SetLinkVisibility(link, show);
                }
                UpdateStructuralOverlayVisibility();
                var back = new Button
                {
                    Content = "\u2039  Back to topology",
                    Padding = new Thickness(12, 7, 12, 7),
                    Tag = "TopologyGroupNavigation",
                };
                back.Click += async (_, __) =>
                {
                    ExitGroupedBranch();
                    await RefreshTopologyWithProgressAsync(() => Draw(true));
                };
                Canvas.SetLeft(back, 18);
                Canvas.SetTop(back, 18);
                Panel.SetZIndex(back, 150);
                TopologyCanvas.Children.Add(back);
                back.Visibility = Visibility.Collapsed;
                if (groupBackButton != null)
                    groupBackButton.Visibility = Visibility.Visible;
                return;
            }

            var groupedChildren = new HashSet<TopologyItem>();
            var parentsByNeighborCount = items
                .Select(parent => new
                {
                    Parent = parent,
                    Children = neighbors[parent]
                        .Where(IsDeviceTypeVisible)
                        .Where(child => !HasVirtualIstPeer(child))
                        .Where(child => neighbors[child].Count == 1)
                        .ToList()
                })
                .OrderByDescending(entry => entry.Children.Count)
                .ToList();
            foreach (var entry in parentsByNeighborCount)
            {
                var parent = entry.Parent;
                if (groupedChildren.Contains(parent))
                    continue;
                var leaves = entry.Children
                    .Where(child => !groupedChildren.Contains(child))
                    .ToList();
                if (leaves.Count <= topologyGroupThreshold)
                    continue;

                foreach (var child in leaves)
                {
                    groupedChildren.Add(child);
                    if (nodeVisuals.TryGetValue(child, out var childVisual))
                        childVisual.Visibility = Visibility.Collapsed;
                }
                // Once the threshold is reached the value is a trigger, not a
                // size limit: all eligible direct neighbours belong to the group.
                // Hide every link incident to a grouped node so no lines remain
                // attached to an invisible child in the main topology.
                var leafSet = new HashSet<TopologyItem>(leaves);
                foreach (var link in linkVisuals.Where(link =>
                    leafSet.Contains(link.A) || leafSet.Contains(link.B)))
                    SetLinkVisibility(link, false);

                DrawCollapsedGroup(parent, leaves);
            }
            UpdateStructuralOverlayVisibility();
        }

        void UpdateStructuralOverlayVisibility()
        {
            bool NodeIsVisible(TopologyItem node) =>
                node != null
                && nodeVisuals.TryGetValue(node, out var visual)
                && visual.Visibility == Visibility.Visible;

            foreach (var area in areaVisuals)
                area.Outline.Visibility = area.Nodes.Any(NodeIsVisible)
                    ? Visibility.Visible
                    : Visibility.Collapsed;

            foreach (var group in manualGroupVisuals)
            {
                var visibility = group.Nodes.Any(NodeIsVisible)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                group.Outline.Visibility = visibility;
                if (group.Header != null)
                    group.Header.Visibility = visibility;
            }

            foreach (var vist in vistVisuals)
                vist.Outline.Visibility = NodeIsVisible(vist.A) && NodeIsVisible(vist.B)
                    ? Visibility.Visible
                    : Visibility.Collapsed;

            foreach (var mlt in mltVisuals)
                mlt.Outline.Visibility = mlt.Links.Any(link =>
                    link.Line != null && link.Line.Visibility == Visibility.Visible)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }

        static bool HasVirtualIstPeer(TopologyItem item) =>
            item != null
            && !string.IsNullOrWhiteSpace(item.VirtualIstPeerIp)
            && item.VirtualIstVlanId.HasValue
            && item.VirtualIstIsid.HasValue;

        TopologyItem FindVirtualIstPeer(TopologyItem item)
        {
            if (!HasVirtualIstPeer(item))
                return null;

            return items.FirstOrDefault(candidate =>
            {
                if (candidate == item || !HasVirtualIstPeer(candidate))
                    return false;
                if (candidate.VirtualIstVlanId != item.VirtualIstVlanId
                    || candidate.VirtualIstIsid != item.VirtualIstIsid)
                    return false;

                var forward = string.Equals(item.VirtualIstPeerIp, candidate.VirtualIstLocalIp, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.VirtualIstPeerIp, candidate.Host, StringComparison.OrdinalIgnoreCase);
                var reverse = string.Equals(candidate.VirtualIstPeerIp, item.VirtualIstLocalIp, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(candidate.VirtualIstPeerIp, item.Host, StringComparison.OrdinalIgnoreCase);
                return forward && reverse;
            });
        }

        static void SetLinkVisibility(LinkVisual link, bool visible)
        {
            var state = visible ? Visibility.Visible : Visibility.Collapsed;
            if (link.Line != null) link.Line.Visibility = state;
            if (link.APort != null) link.APort.Visibility = state;
            if (link.BPort != null) link.BPort.Visibility = state;
            if (link.PoeBolt != null) link.PoeBolt.Visibility = state;
        }

        void DrawCollapsedGroup(TopologyItem parent, IReadOnlyCollection<TopologyItem> children)
        {
            var parentSize = NodeSize(parent);
            var averageX = children.Average(child => child.X);
            var averageY = children.Average(child => child.Y);
            var defaultPosition = new Point(Math.Max(12, averageX), Math.Max(12, averageY));
            var position = collapsedGroupPositions.TryGetValue(parent, out var storedPosition)
                ? storedPosition
                : defaultPosition;
            var left = position.X;
            var top = position.Y;
            var width = 176d;
            var height = 68d;
            var line = new Line
            {
                X1 = parent.X + parentSize.Width / 2,
                Y1 = parent.Y + parentSize.Height / 2,
                X2 = left + width / 2,
                Y2 = top + height / 2,
                Stroke = (Brush)FindResource("AccentBrush"),
                StrokeThickness = 3,
                Opacity = .72,
            };
            Panel.SetZIndex(line, 2);
            TopologyCanvas.Children.Add(line);

            var countText = new TextBlock
            {
                Text = children.Count + " devices",
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("TextBrush"),
            };
            var detailText = new TextBlock
            {
                Text = LocalizationService.Text("Open device group details") + "  \u203A",
                Margin = new Thickness(0, 5, 0, 0),
                Foreground = (Brush)FindResource("AccentBrush"),
            };
            var panel = new StackPanel { Margin = new Thickness(14, 10, 14, 10) };
            panel.Children.Add(countText);
            panel.Children.Add(detailText);
            var group = new Border
            {
                Width = width,
                Height = height,
                CornerRadius = new CornerRadius(13),
                Background = (Brush)FindResource("ElevatedBrush"),
                BorderBrush = (Brush)FindResource("AccentBrush"),
                BorderThickness = new Thickness(1.5),
                Child = panel,
                Cursor = Cursors.Hand,
                ToolTip = CollapsedGroupToolTip(parent, children),
            };
            ToolTipService.SetShowDuration(group, 60000);
            var groupVisual = new CollapsedGroupVisual
            {
                Parent = parent,
                Children = children.ToList(),
                Group = group,
                Line = line,
                X = left,
                Y = top,
            };
            group.PreviewMouseLeftButtonDown += (_, e) =>
            {
                draggedCollapsedGroup = groupVisual;
                collapsedGroupDragStart = e.GetPosition(TopologyCanvas);
                collapsedGroupPositionStart = new Point(groupVisual.X, groupVisual.Y);
                collapsedGroupMoved = false;
                group.CaptureMouse();
                e.Handled = true;
            };
            group.PreviewMouseMove += (_, e) =>
            {
                if (!ReferenceEquals(draggedCollapsedGroup, groupVisual)
                    || e.LeftButton != MouseButtonState.Pressed)
                    return;
                var current = e.GetPosition(TopologyCanvas);
                var dx = current.X - collapsedGroupDragStart.X;
                var dy = current.Y - collapsedGroupDragStart.Y;
                if (Math.Abs(dx) > 2 || Math.Abs(dy) > 2)
                    collapsedGroupMoved = true;
                var desiredX = Math.Max(8, collapsedGroupPositionStart.X + dx);
                var desiredY = Math.Max(8, collapsedGroupPositionStart.Y + dy);
                TopologyCanvas.Width = Math.Max(TopologyCanvas.Width, desiredX + width + 80);
                TopologyCanvas.Height = Math.Max(TopologyCanvas.Height, desiredY + height + 80);
                groupVisual.X = Math.Max(8, Math.Min(TopologyCanvas.Width - width - 8, collapsedGroupPositionStart.X + dx));
                groupVisual.Y = Math.Max(8, Math.Min(TopologyCanvas.Height - height - 8, collapsedGroupPositionStart.Y + dy));
                Canvas.SetLeft(group, groupVisual.X);
                Canvas.SetTop(group, groupVisual.Y);
                collapsedGroupPositions[parent] = new Point(groupVisual.X, groupVisual.Y);
                UpdateCollapsedGroupVisual(groupVisual);
                UpdateTopologyMiniMapViewport();
                e.Handled = true;
            };
            group.PreviewMouseLeftButtonUp += async (_, e) =>
            {
                if (!ReferenceEquals(draggedCollapsedGroup, groupVisual))
                    return;
                group.ReleaseMouseCapture();
                draggedCollapsedGroup = null;
                if (!collapsedGroupMoved)
                {
                    if (string.Equals(AppSettings.Load().TopologyDeviceGroupOpenMode, "Window", StringComparison.OrdinalIgnoreCase))
                    {
                        var window = new TopologyDiscoveryWindow(parent, children, discoveredDevices, topologyConnectionRoute) { Owner = this };
                        window.Show();
                    }
                    else
                    {
                        EnterGroupedBranch(parent, children);
                        await RefreshTopologyWithProgressAsync(() => Draw(true));
                    }
                }
                else
                {
                    RefreshTopologyMiniMapSnapshot();
                    UpdateTopologyMiniMapViewport();
                }
                e.Handled = true;
            };
            Canvas.SetLeft(group, left);
            Canvas.SetTop(group, top);
            Panel.SetZIndex(group, 110);
            TopologyCanvas.Children.Add(group);
            collapsedGroupVisuals.Add(groupVisual);
            collapsedGroupPositions[parent] = new Point(left, top);
        }

        object CollapsedGroupToolTip(TopologyItem parent, IReadOnlyCollection<TopologyItem> children)
        {
            var root = new StackPanel { Width = 310 };
            var header = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
            header.ColumnDefinitions.Add(new ColumnDefinition());
            var iconSurface = new Border
            {
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(10),
                Background = (Brush)FindResource("SelectionBrush"),
                Child = new TextBlock
                {
                    Text = "\uE8FD",
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    Foreground = (Brush)FindResource("AccentBrush"),
                    FontSize = 18,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var heading = new StackPanel
            {
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            heading.Children.Add(new TextBlock
            {
                Text = children.Count + " grouped devices",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
            });
            heading.Children.Add(new TextBlock
            {
                Text = "Connected to " + parent.Name,
                Foreground = (Brush)FindResource("SecondaryBrush"),
                FontSize = 10,
                Margin = new Thickness(0, 2, 0, 0),
            });
            Grid.SetColumn(heading, 1);
            header.Children.Add(iconSurface);
            header.Children.Add(heading);
            root.Children.Add(header);

            var summary = new Border
            {
                Background = (Brush)FindResource("ElevatedBrush"),
                BorderBrush = (Brush)FindResource("BorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(11, 9, 11, 9),
            };
            var summaryPanel = new StackPanel();
            summaryPanel.Children.Add(new TextBlock
            {
                Text = "DEVICE TYPES",
                Foreground = (Brush)FindResource("SecondaryBrush"),
                FontSize = 9,
                FontWeight = FontWeights.Bold,
            });
            var typeSummary = children
                .GroupBy(DeviceFilterKind, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.Key switch
                {
                    "AccessPoint" => $"{group.Count()} access point{(group.Count() == 1 ? "" : "s")}",
                    "Firewall" => $"{group.Count()} firewall{(group.Count() == 1 ? "" : "s")}",
                    "Switch" => $"{group.Count()} switch{(group.Count() == 1 ? "" : "es")}",
                    "Phone" => $"{group.Count()} phone{(group.Count() == 1 ? "" : "s")}",
                    "Server" => $"{group.Count()} server{(group.Count() == 1 ? "" : "s")}",
                    "Unknown" => $"{group.Count()} unknown",
                    _ => $"{group.Count()} endpoint{(group.Count() == 1 ? "" : "s")}",
                });
            summaryPanel.Children.Add(new TextBlock
            {
                Text = string.Join("  \u00B7  ", typeSummary),
                Margin = new Thickness(0, 5, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                FontWeight = FontWeights.SemiBold,
            });
            summary.Child = summaryPanel;
            root.Children.Add(summary);
            root.Children.Add(new TextBlock
            {
                Text = LocalizationService.Text("Click to open device group details") + " \u00B7 " + LocalizationService.Text("Drag to reposition"),
                Foreground = (Brush)FindResource("AccentBrush"),
                FontSize = 10,
                Margin = new Thickness(2, 9, 0, 0),
            });
            return root;
        }

        void UpdateCollapsedGroupVisuals()
        {
            foreach (var visual in collapsedGroupVisuals)
                UpdateCollapsedGroupVisual(visual);
        }

        void UpdateCollapsedGroupVisual(CollapsedGroupVisual visual)
        {
            if (visual?.Parent == null || visual.Line == null || visual.Group == null)
                return;
            var parentSize = NodeSize(visual.Parent);
            visual.Line.X1 = visual.Parent.X + parentSize.Width / 2;
            visual.Line.Y1 = visual.Parent.Y + parentSize.Height / 2;
            visual.Line.X2 = visual.X + visual.Group.Width / 2;
            visual.Line.Y2 = visual.Y + visual.Group.Height / 2;
        }

        void EnterGroupedBranch(TopologyItem parent, IEnumerable<TopologyItem> children)
        {
            groupOverviewPositions = items.ToDictionary(
                item => item,
                item => new Point(item.X, item.Y)
            );
            expandedGroupParent = parent;
            expandedGroupChildren = children.Distinct().ToList();
            ApplyGroupedBranchLayout();
        }

        void ExitGroupedBranch()
        {
            if (groupOverviewPositions != null)
                foreach (var pair in groupOverviewPositions)
                {
                    pair.Key.X = pair.Value.X;
                    pair.Key.Y = pair.Value.Y;
                }
            groupOverviewPositions = null;
            expandedGroupParent = null;
            expandedGroupChildren.Clear();
            if (groupBackButton != null)
                groupBackButton.Visibility = Visibility.Collapsed;
        }

        void ApplyGroupedBranchLayout()
        {
            if (expandedGroupParent == null || expandedGroupChildren.Count == 0)
                return;
            var children = expandedGroupChildren;
            var layout = SelectedLayout();
            var width = Math.Max(1050, TopologyScrollViewer?.ViewportWidth ?? 1050);
            var centerX = Math.Max(420, width / 2);
            const double centerY = 330;

            if (layout == "Tree")
            {
                expandedGroupParent.X = centerX - NodeSize(expandedGroupParent).Width / 2;
                expandedGroupParent.Y = 55;
                PlaceInGrid(children, 110, 230, 6, 175, 105);
            }
            else if (layout == "Orthogonal")
            {
                expandedGroupParent.X = 75;
                expandedGroupParent.Y = centerY - NodeSize(expandedGroupParent).Height / 2;
                PlaceInGrid(children, 360, 105, 5, 175, 105);
            }
            else if (layout == "Matrix")
            {
                var matrix = new List<TopologyItem> { expandedGroupParent };
                matrix.AddRange(children);
                PlaceInGrid(matrix, 105, 90, 6, 175, 105);
            }
            else
            {
                expandedGroupParent.X = centerX - NodeSize(expandedGroupParent).Width / 2;
                expandedGroupParent.Y = centerY - NodeSize(expandedGroupParent).Height / 2;
                var firstRing = Math.Min(12, children.Count);
                PlaceOnRing(children.Take(firstRing), centerX, centerY, layout == "Radial" ? 230 : 210, 0);
                if (children.Count > firstRing)
                    PlaceOnRing(children.Skip(firstRing), centerX, centerY, layout == "Radial" ? 390 : 365, Math.PI / 12);
            }
        }

        static void PlaceInGrid(
            IReadOnlyList<TopologyItem> nodes,
            double startX,
            double startY,
            int columns,
            double horizontalGap,
            double verticalGap
        )
        {
            for (var index = 0; index < nodes.Count; index++)
            {
                nodes[index].X = startX + index % columns * horizontalGap;
                nodes[index].Y = startY + index / columns * verticalGap;
            }
        }

        static void PlaceOnRing(
            IEnumerable<TopologyItem> source,
            double centerX,
            double centerY,
            double radius,
            double angleOffset
        )
        {
            var nodes = source.ToList();
            for (var index = 0; index < nodes.Count; index++)
            {
                var angle = angleOffset + Math.PI * 2 * index / Math.Max(1, nodes.Count);
                nodes[index].X = centerX + Math.Cos(angle) * radius - 66;
                nodes[index].Y = centerY + Math.Sin(angle) * radius - 24;
            }
        }

        void LinkLegendToggle_Click(object sender, RoutedEventArgs e)
        {
            var collapse = LinkLegendScrollViewer.Visibility == Visibility.Visible;
            if (collapse)
            {
                legendExpandedHeight = Math.Max(LegendExpandedMinHeight, LinkLegend.ActualHeight);
                LinkLegendScrollViewer.Visibility = Visibility.Collapsed;
                LinkLegendResizeThumb.Visibility = Visibility.Collapsed;
                LinkLegend.Height = 52;
            }
            else
            {
                LinkLegendScrollViewer.Visibility = Visibility.Visible;
                LinkLegendResizeThumb.Visibility = Visibility.Visible;
                LinkLegend.Height = Math.Max(LegendExpandedMinHeight, legendExpandedHeight);
            }
            LinkLegendToggle.Content = new TextBlock
            {
                Text = collapse ? "\uE70E" : "\uE70D",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 9,
            };
            e.Handled = true;
        }

        void LinkLegendReset_Click(object sender, RoutedEventArgs e)
        {
            ResetLinkLegend();
            e.Handled = true;
        }

        void LinkLegendResizeThumb_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            ResetLinkLegend();
            e.Handled = true;
        }

        void ResetLinkLegend()
        {
            legendSizeCustomized = false;
            LinkLegendTranslate.X = 0;
            LinkLegendTranslate.Y = 0;
            LinkLegendScrollViewer.Visibility = Visibility.Visible;
            LinkLegendResizeThumb.Visibility = Visibility.Visible;
            FitDefaultLinkLegendToSingleRow();
            LinkLegendToggle.Content = new TextBlock
            {
                Text = "\uE70D",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 9,
            };
        }

        void LinkLegend_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (IsInsideLegendInteractiveElement(e.OriginalSource as DependencyObject))
                return;
            draggingLegend = true;
            legendDragStart = e.GetPosition(this);
            legendStartX = LinkLegendTranslate.X;
            legendStartY = LinkLegendTranslate.Y;
            LinkLegend.CaptureMouse();
            e.Handled = true;
        }

        void LinkLegend_MouseMove(object sender, MouseEventArgs e)
        {
            if (!draggingLegend || e.LeftButton != MouseButtonState.Pressed)
                return;
            var point = e.GetPosition(this);
            LinkLegendTranslate.X = legendStartX + point.X - legendDragStart.X;
            LinkLegendTranslate.Y = legendStartY + point.Y - legendDragStart.Y;
            e.Handled = true;
        }

        void LinkLegend_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!draggingLegend)
                return;
            draggingLegend = false;
            LinkLegend.ReleaseMouseCapture();
            e.Handled = true;
        }

        void LinkLegendResizeThumb_DragStarted(object sender, DragStartedEventArgs e)
        {
            draggingLegend = false;
            LinkLegend.ReleaseMouseCapture();
            LinkLegend.Width = Math.Max(LinkLegend.MinWidth, LinkLegend.ActualWidth);
            LinkLegend.Height = Math.Max(LegendExpandedMinHeight, LinkLegend.ActualHeight);
            legendSizeCustomized = true;
            e.Handled = true;
        }

        void LinkLegendResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            var availableWidth = Math.Max(LinkLegend.MinWidth, TopologyScrollViewer.ActualWidth - 40);
            const double minimumExpandedHeight = LegendExpandedMinHeight;
            var availableHeight = Math.Max(minimumExpandedHeight, TopologyScrollViewer.ActualHeight - 40);
            var oldHeight = LinkLegend.Height;
            LinkLegend.Width = Math.Clamp(LinkLegend.Width + e.HorizontalChange, LinkLegend.MinWidth, availableWidth);
            LinkLegend.Height = Math.Clamp(LinkLegend.Height + e.VerticalChange, minimumExpandedHeight, availableHeight);
            // The legend is bottom-aligned. Move it by the applied height delta so
            // the lower-right resize grip follows the pointer instead of appearing
            // to resize in the opposite vertical direction.
            LinkLegendTranslate.Y += LinkLegend.Height - oldHeight;
            legendExpandedHeight = LinkLegend.Height;
            UpdateLinkLegendWrapWidth();
            e.Handled = true;
        }

        void LinkLegendResizeThumb_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            e.Handled = true;
        }

        static bool IsInsideLegendInteractiveElement(DependencyObject source)
        {
            for (
                var current = source;
                current != null;
                current = VisualTreeHelper.GetParent(current)
            )
                if (current is Button or Thumb or ScrollBar)
                    return true;
            return false;
        }

        bool updatingZoom;

        void SetZoom(double value)
        {
            if (TopologyScale == null)
                return;
            value = Math.Max(.10, Math.Min(2.5, value));
            TopologyScale.ScaleX = value;
            TopologyScale.ScaleY = value;
            if (ZoomValueText != null)
                ZoomValueText.Text = Math.Round(value * 100) + "%";
            if (ZoomSlider != null && !updatingZoom)
            {
                updatingZoom = true;
                ZoomSlider.Value = value * 100;
                updatingZoom = false;
            }
            UpdateTopologyContentAlignment();
            UpdateAdaptiveDetailVisibility();
        }

        void UpdateTopologyContentAlignment()
        {
            if (TopologyCanvas == null || TopologyScrollViewer == null || TopologyScale == null)
                return;

            // Center a compact or portrait-shaped topology after Fit. Switch
            // back to left alignment when horizontal scrolling is required.
            var scaledWidth = Math.Max(0, TopologyCanvas.Width * TopologyScale.ScaleX);
            TopologyScrollViewer.HorizontalContentAlignment =
                scaledWidth + 1 < TopologyScrollViewer.ViewportWidth
                    ? HorizontalAlignment.Center
                    : HorizontalAlignment.Left;
            TopologyScrollViewer.VerticalContentAlignment = VerticalAlignment.Top;
        }

        void UpdateAdaptiveDetailVisibility()
        {
            if (TopologyScale == null)
                return;
            // Port labels are not readable at overview zoom levels and account for
            // up to two extra WPF text elements per link. Keep them available as
            // soon as the user zooms into a large map.
            var showPortLabels = LinkSpeedBox?.IsChecked == true
                && (!LargeTopologyMode() || TopologyScale.ScaleX >= .60);
            foreach (var visual in linkVisuals)
            {
                var visible = showPortLabels && visual.Line.Visibility == Visibility.Visible;
                if (visual.APort != null)
                    visual.APort.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                if (visual.BPort != null)
                    visual.BPort.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        void ZoomSlider_ValueChanged(object s, RoutedPropertyChangedEventArgs<double> e)
        {
            if (updatingZoom || TopologyScale == null)
                return;
            SetZoom(e.NewValue / 100.0);
        }

        void ZoomIn_Click(object s, RoutedEventArgs e) => SetZoom(TopologyScale.ScaleX + .1);

        void ZoomOut_Click(object s, RoutedEventArgs e) => SetZoom(TopologyScale.ScaleX - .1);

        Rect TopologyFitViewport()
        {
            const double viewportPadding = 9;
            const double overlayClearance = 8;
            var viewport = new Rect(
                viewportPadding,
                viewportPadding,
                Math.Max(1, TopologyScrollViewer.ViewportWidth - viewportPadding * 2),
                Math.Max(1, TopologyScrollViewer.ViewportHeight - viewportPadding * 2)
            );

            var overlays = new List<Rect>();
            AddTopologyFitOverlay(LinkLegend, overlays, viewport, overlayClearance);
            AddTopologyFitOverlay(topologyMiniMap, overlays, viewport, overlayClearance);
            if (overlays.Count == 0)
                return viewport;

            // The legend can be moved by the user. Build all rectangles delimited
            // by the viewport and the current overlay edges, then use the region
            // that permits the largest topology scale without covering an overlay.
            var xEdges = new List<double> { viewport.Left, viewport.Right };
            var yEdges = new List<double> { viewport.Top, viewport.Bottom };
            foreach (var overlay in overlays)
            {
                xEdges.Add(Math.Max(viewport.Left, overlay.Left));
                xEdges.Add(Math.Min(viewport.Right, overlay.Right));
                yEdges.Add(Math.Max(viewport.Top, overlay.Top));
                yEdges.Add(Math.Min(viewport.Bottom, overlay.Bottom));
            }
            xEdges = xEdges.Distinct().OrderBy(value => value).ToList();
            yEdges = yEdges.Distinct().OrderBy(value => value).ToList();

            var contentBounds = TopologyContentBounds();
            var best = new Rect();
            var bestScale = 0d;
            var bestArea = 0d;
            for (var leftIndex = 0; leftIndex < xEdges.Count - 1; leftIndex++)
            for (var rightIndex = leftIndex + 1; rightIndex < xEdges.Count; rightIndex++)
            for (var topIndex = 0; topIndex < yEdges.Count - 1; topIndex++)
            for (var bottomIndex = topIndex + 1; bottomIndex < yEdges.Count; bottomIndex++)
            {
                var candidate = new Rect(
                    xEdges[leftIndex],
                    yEdges[topIndex],
                    xEdges[rightIndex] - xEdges[leftIndex],
                    yEdges[bottomIndex] - yEdges[topIndex]
                );
                if (candidate.Width < 100 || candidate.Height < 100)
                    continue;
                if (overlays.Any(overlay =>
                    candidate.Left < overlay.Right
                    && candidate.Right > overlay.Left
                    && candidate.Top < overlay.Bottom
                    && candidate.Bottom > overlay.Top))
                    continue;

                var scale = Math.Min(
                    candidate.Width / Math.Max(1, contentBounds.Width),
                    candidate.Height / Math.Max(1, contentBounds.Height)
                );
                var area = candidate.Width * candidate.Height;
                if (scale > bestScale + .0001 || Math.Abs(scale - bestScale) < .0001 && area > bestArea)
                {
                    best = candidate;
                    bestScale = scale;
                    bestArea = area;
                }
            }
            return bestScale > 0 ? best : viewport;
        }

        void AddTopologyFitOverlay(
            FrameworkElement overlay,
            ICollection<Rect> overlays,
            Rect viewport,
            double clearance
        )
        {
            if (overlay == null || !overlay.IsVisible || overlay.ActualWidth <= 0 || overlay.ActualHeight <= 0)
                return;
            try
            {
                var position = overlay.TranslatePoint(new Point(0, 0), TopologyScrollViewer);
                var bounds = new Rect(position, new Size(overlay.ActualWidth, overlay.ActualHeight));
                bounds.Inflate(clearance, clearance);
                bounds.Intersect(viewport);
                if (!bounds.IsEmpty && bounds.Width > 0 && bounds.Height > 0)
                    overlays.Add(bounds);
            }
            catch (InvalidOperationException)
            {
                // The overlay can briefly be disconnected while the window is
                // changing its visual tree. The next Fit operation will include it.
            }
        }

        void ZoomFit_Click(object s, RoutedEventArgs e)
        {
            if (TopologyCanvas.Width <= 0 || TopologyCanvas.Height <= 0 || items.Count == 0)
                return;
            var bounds = TopologyContentBounds();
            var fitViewport = TopologyFitViewport();
            var availableWidth = Math.Max(100, fitViewport.Width);
            var availableHeight = Math.Max(100, fitViewport.Height);
            var zoom = Math.Min(availableWidth / Math.Max(1, bounds.Width), availableHeight / Math.Max(1, bounds.Height));
            SetZoom(zoom);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var horizontal = (bounds.Left + bounds.Width / 2) * TopologyScale.ScaleX
                    - (fitViewport.Left + fitViewport.Width / 2);
                var vertical = (bounds.Top + bounds.Height / 2) * TopologyScale.ScaleY
                    - (fitViewport.Top + fitViewport.Height / 2);
                TopologyScrollViewer.ScrollToHorizontalOffset(Math.Max(0, horizontal));
                TopologyScrollViewer.ScrollToVerticalOffset(Math.Max(0, vertical));
                UpdateTopologyMiniMapViewport();
            }), DispatcherPriority.Loaded);
        }

        void FitTopologyAfterDiscovery()
        {
            Dispatcher.BeginInvoke(
                new Action(() => ZoomFit_Click(this, new RoutedEventArgs())),
                System.Windows.Threading.DispatcherPriority.Loaded
            );
        }

        void TopologyScrollViewer_MouseWheel(object s, MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
                return;
            var pointer = e.GetPosition(TopologyScrollViewer);
            var oldZoom = Math.Max(.01, TopologyScale.ScaleX);
            var worldX = (TopologyScrollViewer.HorizontalOffset + pointer.X) / oldZoom;
            var worldY = (TopologyScrollViewer.VerticalOffset + pointer.Y) / oldZoom;
            var newZoom = Math.Max(.10, Math.Min(2.5, oldZoom + (e.Delta > 0 ? .1 : -.1)));
            if (Math.Abs(newZoom - oldZoom) < .001)
                return;

            SetZoom(newZoom);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                TopologyScrollViewer.ScrollToHorizontalOffset(Math.Max(0, worldX * newZoom - pointer.X));
                TopologyScrollViewer.ScrollToVerticalOffset(Math.Max(0, worldY * newZoom - pointer.Y));
                UpdateTopologyMiniMapViewport();
            }), DispatcherPriority.Loaded);
            e.Handled = true;
        }

        void SearchBox_TextChanged(object s, TextChangedEventArgs e)
        {
            if (!IsLoaded)
                return;
            var q = SearchBox.Text.Trim();
            bool Matches(TopologyItem i) =>
                string.IsNullOrEmpty(q)
                || (
                    i.Name + " " + i.Host + " " + i.Type + " " + i.Software + " " + i.Location
                ).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;

            currentSearchMatches.Clear();
            if (!string.IsNullOrEmpty(q))
            {
                currentSearchMatches.AddRange(items.Where(item =>
                    Matches(item)
                    && IsDeviceTypeVisible(item)
                    && nodeVisuals.TryGetValue(item, out var visual)
                    && visual.Visibility == Visibility.Visible));
            }
            selectedTopologyItems.RemoveWhere(item =>
                !string.IsNullOrEmpty(q)
                && !currentSearchMatches.Contains(item));
            UpdateSearchResultsControls();

            // Restore the visibility determined by filters/grouping before the
            // current search applies its temporary overlay filtering. This also
            // makes a vIST frame reappear immediately when the search is cleared
            // or changed to one of its members.
            UpdateStructuralOverlayVisibility();
            foreach (
                var b in TopologyCanvas.Children.OfType<Border>().Where(x => x.Tag is TopologyItem)
            )
            {
                var i = (TopologyItem)b.Tag;
                b.Opacity = Matches(i) ? 1 : .15;
            }
            foreach (var visual in linkVisuals)
            {
                var active = Matches(visual.A) && Matches(visual.B);
                visual.Line.Stroke = active
                    ? LinkBrush(visual)
                    : new SolidColorBrush(Color.FromRgb(145, 151, 162));
                visual.Line.Opacity = active ? .95 : .24;
                if (visual.APort != null)
                    visual.APort.Opacity = active ? 1 : .3;
                if (visual.BPort != null)
                    visual.BPort.Opacity = active ? 1 : .3;
                if (visual.PoeBolt != null)
                    visual.PoeBolt.Opacity = active ? 1 : .2;
            }
            foreach (var visual in mltVisuals)
            {
                var active = Matches(visual.A) && Matches(visual.B);
                visual.Outline.BorderBrush = active
                    ? (Brush)FindResource("AccentBrush")
                    : new SolidColorBrush(Color.FromRgb(145, 151, 162));
                visual.Outline.Opacity = active ? 1 : .25;
            }
            foreach (var visual in vistVisuals)
            {
                if (visual.Outline.Visibility != Visibility.Visible)
                    continue;

                // A vIST cluster remains useful context when either member is a
                // search result. Frames whose two members do not match are hidden
                // instead of remaining as unrelated full-colour overlays.
                var hasMatchingMember = Matches(visual.A) || Matches(visual.B);
                visual.Outline.Visibility = !string.IsNullOrEmpty(q) && !hasMatchingMember
                    ? Visibility.Collapsed
                    : Visibility.Visible;
                visual.Outline.Opacity = .88;
            }
        }

        Brush LinkBrush(LinkVisual visual)
        {
            var link = visual.A.Links.FirstOrDefault(l =>
                (
                    !string.IsNullOrWhiteSpace(l.Address)
                    && string.Equals(l.Address, visual.B.Host, StringComparison.OrdinalIgnoreCase)
                ) || string.Equals(l.Name, visual.B.Name, StringComparison.OrdinalIgnoreCase)
            );
            var kind = LinkKind(visual.A, visual.B, link?.AutoSenseStatus);
            return new SolidColorBrush(LinkColor(kind, link?.Speed ?? visual.Speed));
        }

        void SaveTopology_Click(object s, RoutedEventArgs e)
        {
            var initialDirectory = TopologyFileDialogDefaults.SaveDirectory(
                AppSettings.Load().DefaultTopologyPath);
            var d = new SaveFileDialog
            {
                Filter = "Topology JSON|*.json",
                FileName = "topology.json",
                InitialDirectory = initialDirectory,
            };
            if (d.ShowDialog(this) == true)
            {
                var file = new TopologyFile
                {
                    Layout = SelectedLayout(),
                    ConnectionRoute = topologyConnectionRoute,
                    AutomaticDeviceGrouping = NodeGroupingToggle?.IsChecked == true,
                    DeviceGroupThreshold = topologyGroupThreshold,
                    VisibleDeviceTypes = visibleDeviceTypes
                        .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                        .ToList(),
                    HiddenDeviceKeys = items
                        .Where(IsCustomHidden)
                        .Select(CustomHiddenDeviceKey)
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                        .ToList(),
                    ExcludedIpRanges = topologyExcludedIpRanges,
                    Seeds = SeedEntries(DiscoveryTargetBox.Text),
                    Items = items,
                    Devices = discoveredDevices,
                };
                File.WriteAllText(
                    d.FileName,
                    JsonSerializer.Serialize(
                        file,
                        new JsonSerializerOptions { WriteIndented = true }
                    )
                );
                RememberTopologyPath(d.FileName);
                StatusText.Text = "Topology saved: " + System.IO.Path.GetFileName(d.FileName);
            }
        }

        void ExportDrawIo_Click(object sender, RoutedEventArgs e)
        {
            var visibleItems = items
                .Where(IsDeviceTypeVisible)
                .Where(item => !nodeVisuals.TryGetValue(item, out var visual)
                    || visual.Visibility == Visibility.Visible)
                .ToList();
            if (items.Count == 0)
            {
                MessageBox.Show(
                    this,
                    "There is no topology to export.",
                    "Export Draw.io",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var hiddenNodeCount = items.Count - visibleItems.Count;
            var hiddenLinkCount = linkVisuals.Count(link =>
                link.Line != null && link.Line.Visibility != Visibility.Visible);
            var filteredView = hiddenNodeCount > 0 || hiddenLinkCount > 0;
            var visibleOnly = false;
            if (filteredView)
            {
                var choice = ModernMessageWindow.Choose(
                    this,
                    "Export Draw.io topology",
                    "The current topology view has active filters, hidden devices or collapsed groups.\n\n"
                        + $"Visible devices: {visibleItems.Count} of {items.Count}\n"
                        + $"Hidden links: {hiddenLinkCount}\n\n"
                        + "Choose whether the filter should be applied to the exported diagram.",
                    "Filtered view",
                    "Complete topology",
                    ModernMessageKind.Question);
                if (!choice.HasValue)
                    return;
                visibleOnly = choice.Value;
            }

            if (visibleOnly && visibleItems.Count == 0)
            {
                MessageBox.Show(
                    this,
                    "The current filtered view contains no visible devices.",
                    "Export Draw.io",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var initialDirectory = TopologyFileDialogDefaults.SaveDirectory(
                AppSettings.Load().DefaultTopologyPath);
            var dialog = new SaveFileDialog
            {
                Filter = "Draw.io topology|*.drawio",
                FileName = "topology.drawio",
                DefaultExt = ".drawio",
                AddExtension = true,
                InitialDirectory = initialDirectory,
            };
            if (dialog.ShowDialog(this) != true)
                return;

            try
            {
                WriteDrawIoTopology(
                    dialog.FileName,
                    visibleOnly ? visibleItems : items,
                    visibleOnly);
                StatusText.Text = "Draw.io topology exported: "
                    + System.IO.Path.GetFileName(dialog.FileName);
                if (ModernMessageWindow.Confirm(
                    this,
                    "Open Draw.io topology?",
                    "The Draw.io topology was created successfully.\n\n"
                        + dialog.FileName
                        + "\n\nDo you want to open the file now?",
                    "Open file",
                    ModernMessageKind.Question))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
                    }
                    catch (Exception openException)
                    {
                        ModernMessageWindow.ShowMessage(
                            this,
                            "Open Draw.io topology",
                            "The file was saved, but Windows could not open it with the configured application.\n\n" + openException.Message,
                            ModernMessageKind.Warning);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "The Draw.io diagram could not be exported.\n\n" + ex.Message,
                    "Export Draw.io",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        void WriteDrawIoTopology(
            string path,
            IReadOnlyCollection<TopologyItem> exportedItems,
            bool visibleOnly)
        {
            var exportedSet = new HashSet<TopologyItem>(exportedItems);
            var exportedManualGroups = exportedItems
                .Where(item => !string.IsNullOrWhiteSpace(item.ManualGroupId))
                .GroupBy(item => item.ManualGroupId, StringComparer.OrdinalIgnoreCase)
                .Select((group, index) =>
                {
                    var nodes = group.ToList();
                    return new DrawIoManualGroup
                    {
                        Id = "manual-group-" + (index + 1),
                        SourceId = group.Key,
                        Name = nodes.Select(node => node.ManualGroupName)
                            .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? "Device group",
                        Collapsed = nodes.Any(node => node.ManualGroupCollapsed),
                        Nodes = nodes,
                        // Include the switch captions above and location text below.
                        Left = nodes.Min(node => node.X) - 24,
                        Top = nodes.Min(node => node.Y) - 86,
                        Right = nodes.Max(node => node.X + (IsSwitchNode(node) ? 176d : Math.Max(170, NodeSize(node).Width))) + 24,
                        Bottom = nodes.Max(node => node.Y + (IsSwitchNode(node) ? 36d : Math.Max(70, NodeSize(node).Height)) + 40) + 24,
                    };
                })
                .ToList();
            var manualGroupByItem = exportedManualGroups
                .SelectMany(group => group.Nodes.Select(node => new { node, group }))
                .ToDictionary(entry => entry.node, entry => entry.group);
            var exportedGroups = visibleOnly
                ? collapsedGroupVisuals
                    .Where(group => group.Parent != null
                        && exportedSet.Contains(group.Parent)
                        && group.Group?.Visibility == Visibility.Visible)
                    .ToList()
                : new List<CollapsedGroupVisual>();
            var exportedLinks = linkVisuals
                .Where(link => link.A != null
                    && link.B != null
                    && exportedSet.Contains(link.A)
                    && exportedSet.Contains(link.B)
                    && (!visibleOnly
                        || link.Line == null
                        || link.Line.Visibility == Visibility.Visible))
                .ToList();
            var minX = Math.Min(
                Math.Min(
                    exportedItems.Min(item => item.X),
                    exportedManualGroups.Count > 0 ? exportedManualGroups.Min(group => group.Left) : double.MaxValue),
                exportedGroups.Count > 0 ? exportedGroups.Min(group => group.X) : double.MaxValue);
            var minY = Math.Min(
                Math.Min(
                    exportedItems.Min(item => item.Y),
                    exportedManualGroups.Count > 0 ? exportedManualGroups.Min(group => group.Top) : double.MaxValue),
                exportedGroups.Count > 0 ? exportedGroups.Min(group => group.Y) : double.MaxValue);
            const double margin = 50;
            var ids = exportedItems
                .Select((item, index) => new { item, id = "node-" + (index + 1) })
                .ToDictionary(entry => entry.item, entry => entry.id);

            var root = new XElement("root",
                new XElement("mxCell", new XAttribute("id", "0")),
                new XElement("mxCell",
                    new XAttribute("id", "1"),
                    new XAttribute("parent", "0")));

            foreach (var group in exportedManualGroups)
            {
                root.Add(new XElement("mxCell",
                    new XAttribute("id", group.Id),
                    new XAttribute("value", "<b>" + DrawIoHtml(group.Name) + "</b>"),
                    new XAttribute("style", "swimlane;html=1;rounded=1;arcSize=12;startSize=34;horizontal=1;"
                        + "container=1;collapsible=1;recursiveResize=0;connectable=0;whiteSpace=wrap;"
                        + "strokeWidth=2;dashed=1;dashPattern=6 4;strokeColor=#a855f7;fillColor=#faf5ff;"
                        + "swimlaneFillColor=#f3e8ff;fontFamily=Segoe UI;fontSize=13;fontStyle=1;fontColor=#6b21a8;"
                        + "align=left;spacingLeft=12;verticalAlign=middle;"),
                    new XAttribute("vertex", "1"),
                    new XAttribute("parent", "1"),
                    new XAttribute("netopsGroupType", "ManualDeviceGroup"),
                    new XAttribute("netopsGroupId", XmlTextSanitizer.Sanitize(group.SourceId)),
                    new XAttribute("netopsGroupName", XmlTextSanitizer.Sanitize(group.Name)),
                    new XAttribute("netopsGroupCollapsed", group.Collapsed),
                    new XAttribute("netopsDeviceCount", group.Nodes.Count),
                    new XElement("mxGeometry",
                        new XAttribute("x", Math.Round(group.Left - minX + margin, 2)),
                        new XAttribute("y", Math.Round(group.Top - minY + margin, 2)),
                        new XAttribute("width", Math.Round(group.Right - group.Left, 2)),
                        new XAttribute("height", Math.Round(group.Bottom - group.Top, 2)),
                        new XAttribute("as", "geometry"))));
            }

            foreach (var item in exportedItems)
            {
                var size = NodeSize(item);
                var offline = item.OfflineSince.HasValue
                    || (item.PingReachable == false && item.SnmpReachable == false);
                var switchNode = IsSwitchNode(item);
                var firewallNode = string.Equals(
                    DeviceFilterKind(item),
                    "Firewall",
                    StringComparison.OrdinalIgnoreCase);
                var faceplateNode = switchNode || firewallNode;
                var stroke = offline ? "#ef4444" : faceplateNode ? "#7c3aed" : "#64748b";
                var title = DrawIoHtml(item.Name ?? item.Host ?? "Device");
                var details = new[] { item.Host, item.Type, item.Location }
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Select(DrawIoHtml)
                    .ToList();
                var label = "<b>" + title + "</b>"
                    + (details.Count == 0
                        ? ""
                        : "<br><font color=\"#64748b\">" + string.Join("<br>", details) + "</font>");
                var style = faceplateNode
                    ? "whiteSpace=wrap;html=1;rounded=0;strokeColor=none;fillColor=none;shadow=0;connectable=1;"
                    : "whiteSpace=wrap;html=1;rounded=0;"
                        + "strokeColor=none;fillColor=none;shadow=0;align=left;verticalAlign=middle;spacing=8;spacingLeft=58;"
                        + "fontFamily=Segoe UI;fontSize=12;fontColor=#0f172a;connectable=1;";
                // Match the wide switch faceplate used by the interactive topology.
                // Keeping the height unchanged avoids making the device look bulky,
                // while the larger width gives ports and expansion bays room to breathe.
                var nodeWidth = faceplateNode ? 176d : Math.Max(170, size.Width);
                var nodeHeight = faceplateNode ? 36d : Math.Max(70, size.Height);
                var manualGroup = manualGroupByItem.TryGetValue(item, out var itemGroup) ? itemGroup : null;
                var nodeParent = manualGroup?.Id ?? "1";
                var nodeX = manualGroup == null ? item.X - minX + margin : item.X - manualGroup.Left;
                var nodeY = manualGroup == null ? item.Y - minY + margin : item.Y - manualGroup.Top;
                root.Add(new XElement("mxCell",
                    new XAttribute("id", ids[item]),
                    new XAttribute("value", faceplateNode ? "" : label),
                    new XAttribute("style", style),
                    new XAttribute("vertex", "1"),
                    new XAttribute("parent", nodeParent),
                    new XAttribute("netopsName", XmlTextSanitizer.Sanitize(item.Name)),
                    new XAttribute("netopsHost", XmlTextSanitizer.Sanitize(item.Host)),
                    new XAttribute("netopsType", XmlTextSanitizer.Sanitize(item.Type)),
                    new XElement("mxGeometry",
                        new XAttribute("x", Math.Round(nodeX, 2)),
                        new XAttribute("y", Math.Round(nodeY, 2)),
                        new XAttribute("width", Math.Round(nodeWidth, 2)),
                        new XAttribute("height", Math.Round(nodeHeight, 2)),
                        new XAttribute("as", "geometry"))));
                if (faceplateNode)
                {
                    var switchLabelLeft = Math.Round((nodeWidth - 170) / 2, 2);
                    var switchTopLabel = "<b>" + title + "</b>"
                        + (string.IsNullOrWhiteSpace(item.Host)
                            ? ""
                            : "<br><font color=\"#64748b\">" + DrawIoHtml(item.Host) + "</font>");
                    root.Add(new XElement("mxCell",
                        new XAttribute("id", ids[item] + "-label-top"),
                        new XAttribute("value", switchTopLabel),
                        new XAttribute("style", "whiteSpace=wrap;html=1;rounded=0;strokeColor=none;fillColor=none;shadow=0;"
                            + "align=center;verticalAlign=bottom;fontFamily=Segoe UI;fontSize=12;fontColor=#0f172a;"
                            + "connectable=0;resizable=1;movable=0;"),
                        new XAttribute("vertex", "1"),
                        new XAttribute("parent", ids[item]),
                        new XElement("mxGeometry",
                            new XAttribute("x", switchLabelLeft),
                            new XAttribute("y", -42),
                            new XAttribute("width", 170),
                            new XAttribute("height", 36),
                            new XAttribute("as", "geometry"))));
                    if (!string.IsNullOrWhiteSpace(item.Location))
                    {
                        root.Add(new XElement("mxCell",
                            new XAttribute("id", ids[item] + "-label-location"),
                            new XAttribute("value", DrawIoHtml(item.Location)),
                            new XAttribute("style", "whiteSpace=wrap;html=1;rounded=0;strokeColor=none;fillColor=none;shadow=0;"
                                + "align=center;verticalAlign=top;fontFamily=Segoe UI;fontSize=11;fontColor=#64748b;"
                                + "connectable=0;resizable=1;movable=0;"),
                            new XAttribute("vertex", "1"),
                            new XAttribute("parent", ids[item]),
                            new XElement("mxGeometry",
                                new XAttribute("x", switchLabelLeft),
                                new XAttribute("y", nodeHeight + 5),
                                new XAttribute("width", 170),
                                new XAttribute("height", 28),
                                new XAttribute("as", "geometry"))));
                    }
                }
                AddDrawIoDeviceIcon(root, item, ids[item], nodeWidth, nodeHeight, stroke);
            }

            var groupIds = new Dictionary<CollapsedGroupVisual, string>();
            for (var index = 0; index < exportedGroups.Count; index++)
            {
                var group = exportedGroups[index];
                var groupId = "auto-group-" + (index + 1);
                groupIds[group] = groupId;
                var count = group.Children?.Count ?? 0;
                var label = "<b>" + count + " devices</b>"
                    + "<br><font color=\"#7c3aed\">Auto-grouped devices</font>";
                root.Add(new XElement("mxCell",
                    new XAttribute("id", groupId),
                    new XAttribute("value", label),
                    new XAttribute("style", "rounded=1;whiteSpace=wrap;html=1;arcSize=18;strokeWidth=2;dashed=1;dashPattern=5 3;shadow=1;align=left;verticalAlign=middle;spacingLeft=14;fontFamily=Segoe UI;fontSize=13;fontColor=#0f172a;strokeColor=#a855f7;fillColor=#f5f3ff;"),
                    new XAttribute("vertex", "1"),
                    new XAttribute("parent", "1"),
                    new XAttribute("netopsGroupType", "AutomaticDeviceGroup"),
                    new XAttribute("netopsDeviceCount", count),
                    new XElement("mxGeometry",
                        new XAttribute("x", Math.Round(group.X - minX + margin, 2)),
                        new XAttribute("y", Math.Round(group.Y - minY + margin, 2)),
                        new XAttribute("width", 176),
                        new XAttribute("height", 68),
                        new XAttribute("as", "geometry"))));
            }

            for (var index = 0; index < exportedLinks.Count; index++)
            {
                var link = exportedLinks[index];
                var edgeId = "edge-" + (index + 1);
                var lineColor = link.Line?.Stroke is SolidColorBrush brush
                    ? DrawIoColor(brush.Color)
                    : DrawIoColor(LinkColor(link.Kind, link.Speed));
                var isDown = link.PollingDown
                    || LinkStatusIsDown(link.AdminStatus, link.OperationalStatus);
                var edgeLabelParts = new[] { link.Kind, link.Speed }
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Select(DrawIoHtml);
                var edgeLabel = string.Join(" \u00B7 ", edgeLabelParts);
                var edgeStyle = "endArrow=none;startArrow=none;html=1;rounded=0;"
                    + "strokeWidth=" + Math.Max(2, LinkThickness(link.Kind)).ToString(System.Globalization.CultureInfo.InvariantCulture) + ";"
                    + "strokeColor=" + (isDown ? "#ef4444" : lineColor) + ";"
                    + (isDown ? "dashed=1;dashPattern=2 3;" : "");
                root.Add(new XElement("mxCell",
                    new XAttribute("id", edgeId),
                    new XAttribute("value", edgeLabel),
                    new XAttribute("style", edgeStyle),
                    new XAttribute("edge", "1"),
                    new XAttribute("parent", "1"),
                    new XAttribute("source", ids[link.A]),
                    new XAttribute("target", ids[link.B]),
                    new XAttribute("netopsKind", XmlTextSanitizer.Sanitize(link.Kind)),
                    new XElement("mxGeometry",
                        new XAttribute("relative", "1"),
                        new XAttribute("as", "geometry"))));

                AddDrawIoPortLabel(root, edgeId + "-source-port", edgeId, link.LocalPort, -0.82);
                AddDrawIoPortLabel(root, edgeId + "-target-port", edgeId, link.RemotePort, 0.82);
            }

            for (var index = 0; index < exportedGroups.Count; index++)
            {
                var group = exportedGroups[index];
                root.Add(new XElement("mxCell",
                    new XAttribute("id", "auto-group-edge-" + (index + 1)),
                    new XAttribute("value", ""),
                    new XAttribute("style", "endArrow=none;startArrow=none;html=1;rounded=0;strokeWidth=3;strokeColor=#a855f7;opacity=75;"),
                    new XAttribute("edge", "1"),
                    new XAttribute("parent", "1"),
                    new XAttribute("source", ids[group.Parent]),
                    new XAttribute("target", groupIds[group]),
                    new XElement("mxGeometry",
                        new XAttribute("relative", "1"),
                        new XAttribute("as", "geometry"))));
            }

            var maxRight = exportedItems.Max(item => item.X - minX + margin + Math.Max(IsSwitchNode(item) ? 190 : 170, NodeSize(item).Width));
            var maxBottom = exportedItems.Max(item => item.Y - minY + margin + Math.Max(70, NodeSize(item).Height));
            if (exportedManualGroups.Count > 0)
            {
                maxRight = Math.Max(maxRight, exportedManualGroups.Max(group => group.Right - minX + margin));
                maxBottom = Math.Max(maxBottom, exportedManualGroups.Max(group => group.Bottom - minY + margin));
            }
            if (exportedGroups.Count > 0)
            {
                maxRight = Math.Max(maxRight, exportedGroups.Max(group => group.X - minX + margin + 176));
                maxBottom = Math.Max(maxBottom, exportedGroups.Max(group => group.Y - minY + margin + 68));
            }
            var graphModel = new XElement("mxGraphModel",
                new XAttribute("dx", 1280),
                new XAttribute("dy", 720),
                new XAttribute("grid", "1"),
                new XAttribute("gridSize", "10"),
                new XAttribute("guides", "1"),
                new XAttribute("tooltips", "1"),
                new XAttribute("connect", "1"),
                new XAttribute("arrows", "1"),
                new XAttribute("fold", "1"),
                new XAttribute("page", "1"),
                new XAttribute("pageScale", "1"),
                new XAttribute("pageWidth", Math.Ceiling(Math.Max(1169, maxRight + margin))),
                new XAttribute("pageHeight", Math.Ceiling(Math.Max(827, maxBottom + margin))),
                new XAttribute("math", "0"),
                new XAttribute("shadow", "0"),
                root);
            var document = new XDocument(
                new XDeclaration("1.0", "UTF-8", null),
                new XElement("mxfile",
                    new XAttribute("host", "NetOps Workspace"),
                    // Explicitly mark the embedded mxGraphModel as plain XML.
                    // Some diagrams.net deployments enable compressed pages by
                    // default and otherwise try to decode this child as Base64.
                    new XAttribute("compressed", "false"),
                    new XAttribute("modified", DateTime.UtcNow.ToString("O")),
                    new XAttribute("agent", "NetOps Workspace 3.3.0.17"),
                    new XAttribute("version", "24.7.17"),
                    new XElement("diagram",
                        new XAttribute("id", Guid.NewGuid().ToString("N")),
                        new XAttribute("name", "Topology"),
                        graphModel)));
            // draw.io Desktop rejects otherwise valid, uncompressed diagrams when the
            // XML declaration is preceded by an UTF-8 BOM. XDocument.Save(string)
            // emits that BOM, so write explicitly as BOM-free UTF-8 instead.
            var writerSettings = new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                Indent = true,
                OmitXmlDeclaration = false,
                NewLineChars = Environment.NewLine,
            };
            using (var writer = XmlWriter.Create(path, writerSettings))
                document.Save(writer);
        }

        static void AddDrawIoPortLabel(
            XElement root,
            string id,
            string edgeId,
            string port,
            double position)
        {
            if (string.IsNullOrWhiteSpace(port))
                return;
            root.Add(new XElement("mxCell",
                new XAttribute("id", id),
                new XAttribute("value", DrawIoHtml(port)),
                new XAttribute("style", "edgeLabel;html=1;align=center;verticalAlign=middle;resizable=0;points=[];fontFamily=Segoe UI;fontSize=11;fontStyle=1;fontColor=#0f172a;labelBackgroundColor=#ffffff;"),
                new XAttribute("vertex", "1"),
                new XAttribute("connectable", "0"),
                new XAttribute("parent", edgeId),
                new XElement("mxGeometry",
                    new XAttribute("x", position.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    new XAttribute("relative", "1"),
                    new XAttribute("as", "geometry"),
                    new XElement("mxPoint",
                        new XAttribute("y", "-14"),
                        new XAttribute("as", "offset")))));
        }

        void AddDrawIoDeviceIcon(
            XElement root,
            TopologyItem item,
            string parentId,
            double nodeWidth,
            double nodeHeight,
            string accentColor)
        {
            var iconId = parentId + "-icon";
            if (IsSwitchNode(item))
            {
                const double iconWidth = 176;
                const double iconHeight = 36;
                var iconLeft = Math.Round((nodeWidth - iconWidth) / 2, 2);
                var iconTop = Math.Round((nodeHeight - iconHeight) / 2, 2);
                var faceplateCode = DeviceFaceplateCode(item);
                root.Add(new XElement("mxCell",
                    new XAttribute("id", iconId),
                    new XAttribute("value", ""),
                    new XAttribute("style", "rounded=1;arcSize=12;html=1;pointerEvents=1;movable=1;resizable=1;connectable=0;"
                        + "fillColor=#111827;strokeColor=" + accentColor + ";strokeWidth=2;"),
                    new XAttribute("vertex", "1"),
                    new XAttribute("parent", parentId),
                    new XAttribute("netopsIconKind", "Switch"),
                    new XElement("mxGeometry",
                        new XAttribute("x", iconLeft),
                        new XAttribute("y", iconTop),
                        new XAttribute("width", iconWidth),
                        new XAttribute("height", iconHeight),
                        new XAttribute("as", "geometry"))));

                root.Add(new XElement("mxCell",
                    new XAttribute("id", iconId + "-badge"),
                    new XAttribute("value", faceplateCode == "SW" ? "" : faceplateCode),
                    new XAttribute("style", "rounded=1;arcSize=12;html=1;align=center;verticalAlign=middle;"
                        + "fontFamily=Segoe UI;fontSize=6;fontStyle=1;fontColor=#ffffff;"
                        + "fillColor=" + accentColor + ";strokeColor=none;connectable=0;resizable=0;movable=0;"),
                    new XAttribute("vertex", "1"),
                    // Keep every faceplate part directly below the device node. draw.io
                    // Desktop rejects a second nested vertex level as "Invalid file data".
                    new XAttribute("parent", parentId),
                    new XElement("mxGeometry",
                        new XAttribute("x", iconLeft + 3),
                        new XAttribute("y", iconTop + 3),
                        new XAttribute("width", 27),
                        new XAttribute("height", 30),
                        new XAttribute("as", "geometry"))));

                // Generic switches use the same small switch pictogram as the
                // live topology instead of a textual "SW" badge.
                if (faceplateCode == "SW")
                {
                    root.Add(new XElement("mxCell",
                        new XAttribute("id", iconId + "-badge-switch"),
                        new XAttribute("value", ""),
                        new XAttribute("style", "rounded=1;arcSize=18;html=1;fillColor=none;strokeColor=#ffffff;strokeWidth=1;connectable=0;resizable=0;movable=0;"),
                        new XAttribute("vertex", "1"),
                        new XAttribute("parent", parentId),
                        new XElement("mxGeometry",
                            new XAttribute("x", iconLeft + 8),
                            new XAttribute("y", iconTop + 13),
                            new XAttribute("width", 17),
                            new XAttribute("height", 11),
                            new XAttribute("as", "geometry"))));
                    root.Add(new XElement("mxCell",
                        new XAttribute("id", iconId + "-badge-switch-line"),
                        new XAttribute("value", ""),
                        new XAttribute("style", "rounded=1;html=1;fillColor=#ffffff;strokeColor=none;connectable=0;resizable=0;movable=0;"),
                        new XAttribute("vertex", "1"),
                        new XAttribute("parent", parentId),
                        new XElement("mxGeometry",
                            new XAttribute("x", iconLeft + 11),
                            new XAttribute("y", iconTop + 9),
                            new XAttribute("width", 11),
                            new XAttribute("height", 2),
                            new XAttribute("as", "geometry"))));
                    for (var badgePort = 0; badgePort < 5; badgePort++)
                    {
                        root.Add(new XElement("mxCell",
                            new XAttribute("id", iconId + "-badge-port-" + (badgePort + 1)),
                            new XAttribute("value", ""),
                            new XAttribute("style", "rounded=1;html=1;fillColor=#ffffff;strokeColor=none;connectable=0;resizable=0;movable=0;"),
                            new XAttribute("vertex", "1"),
                            new XAttribute("parent", parentId),
                            new XElement("mxGeometry",
                                new XAttribute("x", iconLeft + 10 + badgePort * 3),
                                new XAttribute("y", iconTop + 18),
                                new XAttribute("width", 2),
                                new XAttribute("height", 2),
                                new XAttribute("as", "geometry"))));
                    }
                }

                for (var port = 0; port < 12; port++)
                {
                    root.Add(new XElement("mxCell",
                        new XAttribute("id", iconId + "-port-" + (port + 1)),
                        new XAttribute("value", ""),
                        new XAttribute("style", "rounded=0;html=1;fillColor=#94a3b8;strokeColor=none;connectable=0;resizable=0;movable=0;"),
                        new XAttribute("vertex", "1"),
                        new XAttribute("parent", parentId),
                        new XElement("mxGeometry",
                            new XAttribute("x", iconLeft + 38 + (port % 6) * 11),
                            new XAttribute("y", iconTop + 8 + (port / 6) * 11),
                            new XAttribute("width", 8),
                            new XAttribute("height", 4),
                            new XAttribute("as", "geometry"))));
                }

                for (var module = 0; module < 3; module++)
                {
                    root.Add(new XElement("mxCell",
                        new XAttribute("id", iconId + "-module-" + (module + 1)),
                        new XAttribute("value", ""),
                        new XAttribute("style", "rounded=0;html=1;fillColor=none;strokeColor=#94a3b8;strokeWidth=1;connectable=0;resizable=0;movable=0;"),
                        new XAttribute("vertex", "1"),
                        new XAttribute("parent", parentId),
                        new XElement("mxGeometry",
                            new XAttribute("x", iconLeft + (module == 0 ? 122 : module == 1 ? 137 : 151)),
                            new XAttribute("y", iconTop + 8),
                            new XAttribute("width", module == 2 ? 20 : 10),
                            new XAttribute("height", 20),
                            new XAttribute("as", "geometry"))));
                }
                return;
            }

            if (string.Equals(DeviceFilterKind(item), "Firewall", StringComparison.OrdinalIgnoreCase))
            {
                AddDrawIoFirewallFaceplate(root, parentId, nodeWidth, nodeHeight, accentColor);
                return;
            }

            root.Add(new XElement("mxCell",
                new XAttribute("id", iconId),
                new XAttribute("value", ""),
                new XAttribute("style", "shape=" + DrawIoDeviceShape(item)
                    + ";html=1;aspect=fixed;pointerEvents=1;movable=1;resizable=1;connectable=0;"
                    + "fillColor=" + accentColor + ";strokeColor=" + accentColor + ";"),
                new XAttribute("vertex", "1"),
                new XAttribute("parent", parentId),
                new XAttribute("netopsIconKind", DeviceFilterKind(item)),
                new XElement("mxGeometry",
                    new XAttribute("x", 11),
                    new XAttribute("y", Math.Round((nodeHeight - 40) / 2, 2)),
                    new XAttribute("width", 40),
                    new XAttribute("height", 40),
                    new XAttribute("as", "geometry"))));
        }

        static void AddDrawIoFirewallFaceplate(
            XElement root,
            string parentId,
            double nodeWidth,
            double nodeHeight,
            string accentColor)
        {
            const double iconWidth = 132;
            const double iconHeight = 27;
            var left = Math.Round((nodeWidth - iconWidth) / 2, 2);
            var top = Math.Round((nodeHeight - iconHeight) / 2, 2);
            var prefix = parentId + "-firewall";

            root.Add(new XElement("mxCell",
                new XAttribute("id", prefix),
                new XAttribute("value", ""),
                new XAttribute("style", "rounded=1;arcSize=18;html=1;fillColor=#111827;strokeColor="
                    + accentColor + ";strokeWidth=2;connectable=0;resizable=1;movable=1;"),
                new XAttribute("vertex", "1"),
                new XAttribute("parent", parentId),
                new XAttribute("netopsIconKind", "Firewall"),
                new XElement("mxGeometry",
                    new XAttribute("x", left),
                    new XAttribute("y", top),
                    new XAttribute("width", iconWidth),
                    new XAttribute("height", iconHeight),
                    new XAttribute("as", "geometry"))));

            root.Add(new XElement("mxCell",
                new XAttribute("id", prefix + "-shield-bay"),
                new XAttribute("value", ""),
                new XAttribute("style", "rounded=1;arcSize=18;html=1;fillColor=" + accentColor
                    + ";strokeColor=none;connectable=0;resizable=0;movable=0;"),
                new XAttribute("vertex", "1"),
                new XAttribute("parent", parentId),
                new XElement("mxGeometry",
                    new XAttribute("x", left + 3),
                    new XAttribute("y", top + 3),
                    new XAttribute("width", 25),
                    new XAttribute("height", 21),
                    new XAttribute("as", "geometry"))));
            root.Add(new XElement("mxCell",
                new XAttribute("id", prefix + "-shield"),
                new XAttribute("value", ""),
                new XAttribute("style", "shape=mxgraph.basic.shield;html=1;fillColor=none;strokeColor=#ffffff;strokeWidth=1.2;connectable=0;resizable=0;movable=0;"),
                new XAttribute("vertex", "1"),
                new XAttribute("parent", parentId),
                new XElement("mxGeometry",
                    new XAttribute("x", left + 9),
                    new XAttribute("y", top + 5),
                    new XAttribute("width", 13),
                    new XAttribute("height", 17),
                    new XAttribute("as", "geometry"))));

            for (var filter = 0; filter < 9; filter++)
            {
                var row = filter / 3;
                var column = filter % 3;
                root.Add(new XElement("mxCell",
                    new XAttribute("id", prefix + "-filter-" + (filter + 1)),
                    new XAttribute("value", ""),
                    new XAttribute("style", "rounded=1;arcSize=25;html=1;fillColor="
                        + (filter % 2 == 0 ? "#e14868" : "#6f7a8e")
                        + ";strokeColor=none;connectable=0;resizable=0;movable=0;"),
                    new XAttribute("vertex", "1"),
                    new XAttribute("parent", parentId),
                    new XElement("mxGeometry",
                        new XAttribute("x", left + 37 + column * 13),
                        new XAttribute("y", top + 5 + row * 6),
                        new XAttribute("width", 10),
                        new XAttribute("height", 3),
                        new XAttribute("as", "geometry"))));
            }

            for (var port = 0; port < 2; port++)
                root.Add(new XElement("mxCell",
                    new XAttribute("id", prefix + "-port-" + (port + 1)),
                    new XAttribute("value", ""),
                    new XAttribute("style", "rounded=1;arcSize=15;html=1;fillColor=none;strokeColor=#94a3b8;strokeWidth=1;connectable=0;resizable=0;movable=0;"),
                    new XAttribute("vertex", "1"),
                    new XAttribute("parent", parentId),
                    new XElement("mxGeometry",
                        new XAttribute("x", left + 107),
                        new XAttribute("y", top + 5 + port * 10),
                        new XAttribute("width", 20),
                        new XAttribute("height", 7),
                        new XAttribute("as", "geometry"))));
        }

        string DrawIoDeviceShape(TopologyItem item)
        {
            var iconKind = TopologyDeviceIconKind(item);
            if (iconKind.Equals("Router", StringComparison.OrdinalIgnoreCase))
                return "mxgraph.networks.router";
            if (iconKind.Equals("Printer", StringComparison.OrdinalIgnoreCase))
                return "mxgraph.networks.printer";
            if (iconKind.Equals("Phone", StringComparison.OrdinalIgnoreCase))
                return "mxgraph.networks.phone_2";
            if (iconKind.Equals("Desktop", StringComparison.OrdinalIgnoreCase))
                return "mxgraph.networks.desktop_pc";
            if (iconKind.Equals("Laptop", StringComparison.OrdinalIgnoreCase)
                || iconKind.Equals("Endpoint", StringComparison.OrdinalIgnoreCase))
                return "mxgraph.networks.laptop";

            return DeviceFilterKind(item) switch
            {
                "Switch" => "mxgraph.rack.general.switches_1",
                "AccessPoint" => "mxgraph.networks.wireless_hub",
                "Firewall" => "mxgraph.networks.firewall",
                "Server" => "mxgraph.networks.server",
                "Phone" => "mxgraph.networks.phone_2",
                "Endpoint" => "mxgraph.networks.laptop",
                _ => "mxgraph.networks.pc",
            };
        }

        static string DrawIoHtml(string value) =>
            XmlTextSanitizer.Sanitize(value)
                .Replace("&", "&amp;", StringComparison.Ordinal)
                .Replace("<", "&lt;", StringComparison.Ordinal)
                .Replace(">", "&gt;", StringComparison.Ordinal);

        static string DrawIoColor(Color color) =>
            $"#{color.R:X2}{color.G:X2}{color.B:X2}";

        void DemoTopology_Click(object sender, RoutedEventArgs e)
        {
            SnmpNeighborLink Link(
                string name,
                string address,
                string local,
                string remote,
                string auto = null,
                string poe = null,
                int? mlt = null
            ) =>
                new()
                {
                    Name = name,
                    Address = address,
                    LocalPort = local,
                    RemotePort = remote,
                    AutoSenseStatus = auto,
                    PoeStatus = poe,
                    MltId = mlt,
                    MltName = mlt.HasValue ? "Demo MLT" : "",
                    Speed = "1 Gbps",
                    Duplex = "Full duplex",
                    AdminStatus = "Up",
                    OperationalStatus = "Up",
                };
            var core1 = new TopologyItem
            {
                Name = "Core-FE-01",
                Host = "10.10.0.11",
                Type = "7520-48Y-8C FabricEngine",
                Software = "VOSS 9.4.1",
                Location = "Datacenter A",
                IsisArea = "49.0001",
                IsisAreaBoundary = true,
                IsisAreaBoundaryRole = "Designated boundary",
                IsisAdjacencyCount = 7,
                IsisHomeAdjacencyCount = 4,
                IsisRemoteAdjacencyCount = 3,
                X = 410,
                Y = 265,
                VirtualIstUp = true,
                VirtualIstLocalIp = "172.16.40.1",
                VirtualIstPeerIp = "172.16.40.2",
                VirtualIstVlanId = 4000,
                VirtualIstIsid = 16400000,
            };
            var core2 = new TopologyItem
            {
                Name = "Core-FE-02",
                Host = "10.10.0.12",
                Type = "7520-48Y-8C FabricEngine",
                Software = "VOSS 9.4.1",
                Location = "Datacenter A",
                IsisArea = "49.0001",
                X = 680,
                Y = 265,
                VirtualIstUp = true,
                VirtualIstLocalIp = "172.16.40.2",
                VirtualIstPeerIp = "172.16.40.1",
                VirtualIstVlanId = 4000,
                VirtualIstIsid = 16400000,
            };
            var firewall = new TopologyItem
            {
                Name = "FW-Edge-01",
                Host = "10.10.0.1",
                Type = "FortiGate 400F",
                Software = "FortiOS 7.4.8",
                Location = "Datacenter A",
                X = 60,
                Y = 265,
            };
            var accessPoint = new TopologyItem
            {
                Name = "AP-Lobby-01",
                Host = "10.10.20.21",
                Type = "Wireless Access Point",
                Software = "WiNG 7.9",
                Location = "Lobby",
                X = 70,
                Y = 25,
            };
            var phone = new TopologyItem
            {
                Name = "Phone-Meeting-01",
                Host = "10.10.30.41",
                Type = "IP Phone",
                Software = "SIP 4.1",
                Location = "Meeting room",
                X = 70,
                Y = 500,
            };
            var server = new TopologyItem
            {
                Name = "XIQ-SE-01",
                Host = "10.10.0.20",
                Type = "Virtual ExtremeCloud IQ Site Engine",
                Software = "26.09",
                Location = "Datacenter A",
                X = 400,
                Y = 35,
            };
            var laptop = new TopologyItem
            {
                Name = "Admin-Laptop",
                Host = "10.10.40.50",
                Type = "Windows workstation",
                Software = "Windows 11",
                Location = "Operations",
                X = 700,
                Y = 35,
            };
            var accessSwitch = new TopologyItem
            {
                Name = "Access-X465-01",
                Host = "10.10.1.21",
                Type = "X465-48P SwitchEngine",
                Software = "EXOS 32.7",
                Location = "Floor 1",
                X = 990,
                Y = 265,
            };
            var accessSwitch2 = new TopologyItem
            {
                Name = "Access-5420-02",
                Host = "10.10.1.22",
                Type = "5420F-48P FabricEngine",
                Software = "VOSS 9.4.1",
                Location = "Floor 2",
                IsisArea = "49.0002",
                X = 1010,
                Y = 500,
            };
            var accessPoint2 = new TopologyItem
            {
                Name = "AP-Floor2-07",
                Host = "10.10.20.27",
                Type = "Wireless Access Point",
                Software = "WiNG 7.9",
                Location = "Floor 2",
                X = 300,
                Y = 500,
            };
            var phone2 = new TopologyItem
            {
                Name = "Phone-Reception-02",
                Host = "10.10.30.42",
                Type = "IP Phone",
                Software = "SIP 4.1",
                Location = "Reception",
                X = 540,
                Y = 500,
            };
            var nac = new TopologyItem
            {
                Name = "Control-NAC-01",
                Host = "10.10.0.30",
                Type = "Virtual Access Control Engine",
                Software = "26.09",
                Location = "Datacenter A",
                X = 780,
                Y = 500,
            };
            var analytics = new TopologyItem
            {
                Name = "Analytics-01",
                Host = "10.10.0.31",
                Type = "Extreme Analytics Server",
                Software = "26.09",
                Location = "Datacenter A",
                X = 970,
                Y = 35,
            };
            var branchFirewall = new TopologyItem
            {
                Name = "FG-Branch-01",
                Host = "10.20.0.1",
                Type = "FortiGate 60F",
                Software = "FortiOS 7.4.8",
                Location = "Branch office",
                X = 1260,
                Y = 265,
            };
            var area1Switch = new TopologyItem
            {
                Name = "Distribution-FE-03",
                Host = "10.10.1.23",
                Type = "5520-48W FabricEngine",
                Software = "VOSS 9.4.1",
                Location = "Floor 3",
                IsisArea = "49.0001",
                X = 1260,
                Y = 70,
            };
            var area2Switch = new TopologyItem
            {
                Name = "Branch-FE-04",
                Host = "10.20.1.24",
                Type = "5420M-48W FabricEngine",
                Software = "VOSS 9.4.1",
                Location = "Branch office",
                IsisArea = "49.0002",
                X = 1280,
                Y = 540,
            };
            var accessPoint3 = new TopologyItem
            {
                Name = "AP-Floor3-12",
                Host = "10.10.20.32",
                Type = "Extreme Wireless Access Point",
                Software = "WiNG 7.9",
                Location = "Floor 3",
                X = 1510,
                Y = 35,
            };
            var phone3 = new TopologyItem
            {
                Name = "Phone-Branch-03",
                Host = "10.20.30.43",
                Type = "IP Phone",
                Software = "SIP 4.1",
                Location = "Branch office",
                X = 1510,
                Y = 500,
            };
            var applicationServer = new TopologyItem
            {
                Name = "App-Server-02",
                Host = "10.10.0.42",
                Type = "Windows Server 2025",
                Software = "Windows Server 2025",
                Location = "Datacenter A",
                X = 1510,
                Y = 190,
            };
            var branchAccessPoint = new TopologyItem
            {
                Name = "AP-Branch-02",
                Host = "10.20.20.22",
                Type = "Wireless Access Point",
                Software = "WiNG 7.9",
                Location = "Branch office",
                X = 1510,
                Y = 650,
            };
            // A deliberately large access branch is part of the demo so the
            // compact group object and its drill-down view can be tested without
            // requiring a production network with many endpoints.
            var demoBranchNodes = new List<TopologyItem>();
            for (var index = 1; index <= 18; index++)
            {
                var kind = index % 3;
                var isAp = kind == 1;
                var isPhone = kind == 2;
                var node = new TopologyItem
                {
                    Name = isAp
                        ? $"AP-Floor3-{index:00}"
                        : isPhone
                            ? $"Phone-Floor3-{index:00}"
                            : $"Client-Floor3-{index:00}",
                    Host = $"10.10.60.{index + 20}",
                    Type = isAp
                        ? "Extreme Wireless Access Point"
                        : isPhone
                            ? "IP Phone"
                            : "Windows workstation",
                    Software = isAp ? "WiNG 7.9" : isPhone ? "SIP 4.1" : "Windows 11",
                    Location = $"Floor 3 / Zone {(char)('A' + ((index - 1) % 4))}",
                    Uptime = $"{index + 2} days {index % 12} hours",
                    SnmpReadable = isAp,
                    X = 1580 + ((index - 1) % 6) * 145,
                    Y = 285 + ((index - 1) / 6) * 105,
                };
                demoBranchNodes.Add(node);
                area1Switch.Links.Add(
                    Link(
                        node.Name,
                        node.Host,
                        $"1/{index + 10}",
                        isAp ? "eth0" : isPhone ? "LAN" : "Ethernet",
                        isAp || isPhone ? "Fabric Attach" : null,
                        isAp || isPhone ? "Delivering power" : null
                    )
                );
            }
            core1.Links.Add(
                Link(
                    core2.Name,
                    core2.Host,
                    "1/47",
                    "1/47",
                    "Enabled \u00B7 NNI MLT, IS-IS up",
                    null,
                    512
                )
            );
            core1.Links.Add(
                Link(
                    core2.Name,
                    core2.Host,
                    "1/48",
                    "1/48",
                    "Enabled \u00B7 NNI MLT, IS-IS up",
                    null,
                    512
                )
            );
            core1.Links.Add(Link(firewall.Name, firewall.Host, "1/1", "port1"));
            core1.Links.Add(
                Link(
                    accessPoint.Name,
                    accessPoint.Host,
                    "1/10",
                    "eth0",
                    "Fabric Attach",
                    "Delivering power"
                )
            );
            core1.Links.Add(
                Link(phone.Name, phone.Host, "1/11", "LAN", "Fabric Attach", "Delivering power")
            );
            core1.Links.Add(Link(server.Name, server.Host, "1/20", "ens192"));
            core2.Links.Add(Link(laptop.Name, laptop.Host, "1/15", "Ethernet"));
            core2.Links.Add(Link(accessSwitch.Name, accessSwitch.Host, "1/30", "1/49"));
            core2.Links.Add(Link(analytics.Name, analytics.Host, "1/21", "ens192"));
            accessSwitch.Links.Add(Link(accessSwitch2.Name, accessSwitch2.Host, "1/50", "1/50"));
            accessSwitch.Links.Add(Link(branchFirewall.Name, branchFirewall.Host, "1/48", "port1"));
            accessSwitch2.Links.Add(
                Link(
                    accessPoint2.Name,
                    accessPoint2.Host,
                    "1/7",
                    "eth0",
                    "Fabric Attach",
                    "Delivering power"
                )
            );
            accessSwitch2.Links.Add(
                Link(phone2.Name, phone2.Host, "1/8", "LAN", "Fabric Attach", "Delivering power")
            );
            accessSwitch2.Links.Add(Link(nac.Name, nac.Host, "1/20", "ens192"));
            core2.Links.Add(Link(area1Switch.Name, area1Switch.Host, "1/31", "1/49"));
            area1Switch.Links.Add(Link(accessPoint3.Name, accessPoint3.Host, "1/7", "eth0", "Fabric Attach", "Delivering power"));
            area1Switch.Links.Add(Link(applicationServer.Name, applicationServer.Host, "1/20", "Ethernet"));
            accessSwitch2.Links.Add(Link(area2Switch.Name, area2Switch.Host, "1/47", "1/47"));
            area2Switch.Links.Add(Link(phone3.Name, phone3.Host, "1/8", "LAN", "Fabric Attach", "Delivering power"));
            area2Switch.Links.Add(Link(branchAccessPoint.Name, branchAccessPoint.Host, "1/9", "eth0", "Fabric Attach", "Delivering power"));
            core1.FabricExtendSourceAddress = "172.30.0.1";
            area2Switch.FabricExtendSourceAddress = "172.30.0.2";
            core1.Links.Add(new SnmpNeighborLink
            {
                Name = area2Switch.Name,
                Address = area2Switch.FabricExtendSourceAddress,
                LocalPort = "ifIndex 6201",
                RemotePort = "ifIndex 6202",
                LinkTechnology = "FabricExtend",
                TunnelName = "Branch-FE",
                TunnelType = "Layer 2",
                TunnelVlan = 4048,
                TunnelMtu = 1950,
                TunnelIpsec = true,
                AdminStatus = "Active",
                OperationalStatus = "ISIS logical tunnel",
            });
            InvalidateTopologySessionHints();
            items = new List<TopologyItem>
            {
                core1,
                core2,
                firewall,
                accessPoint,
                phone,
                server,
                laptop,
                accessSwitch,
                accessSwitch2,
                accessPoint2,
                phone2,
                nac,
                analytics,
                branchFirewall,
                area1Switch,
                area2Switch,
                accessPoint3,
                phone3,
                applicationServer,
                branchAccessPoint,
            };
            items.AddRange(demoBranchNodes);
            discoveredDevices = items
                .Select(x => new SnmpDiscoveredDevice
                {
                    Address = x.Host,
                    Name = x.Name,
                    Description = x.Type,
                    SoftwareVersion = x.Software,
                    FabricExtendSourceAddress = x.FabricExtendSourceAddress,
                    Location = x.Location,
                    Uptime = x.Uptime,
                    LldpCapabilities = x.LldpCapabilities,
                    LldpChassisId = x.LldpChassisId,
                    IsisArea = x.IsisArea,
                    IsisAreaName = x.IsisAreaName,
                    IsisAreaNames = x.IsisAreaNames != null
                        ? new Dictionary<string, string>(x.IsisAreaNames, StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                    IsisRemoteAreas = x.IsisRemoteAreas?.ToList() ?? new List<string>(),
                    IsisAreaBoundary = x.IsisAreaBoundary,
                    IsisAreaBoundaryRole = x.IsisAreaBoundaryRole,
                    IsisAdjacencyCount = x.IsisAdjacencyCount,
                    IsisHomeAdjacencyCount = x.IsisHomeAdjacencyCount,
                    IsisRemoteAdjacencyCount = x.IsisRemoteAdjacencyCount,
                    LldpLinks = x.Links,
                    SnmpReadable = true,
                    VirtualIstUp = x.VirtualIstUp,
                    VirtualIstPeerIp = x.VirtualIstPeerIp,
                    VirtualIstLocalIp = x.VirtualIstLocalIp,
                    VirtualIstVlanId = x.VirtualIstVlanId,
                    VirtualIstIsid = x.VirtualIstIsid,
                })
                .ToList();
            Draw(true);
            RestartPollingImmediately();
            AddToNetOpsButton.IsEnabled = true;
            StatusText.Text =
                $"Demo topology \u00B7 {items.Count} devices \u00B7 large 20-device access group \u00B7 2 IS-IS/SPBM areas \u00B7 vIST, MLT, Fabric Connect, Fabric Attach and PoE";
        }

        async void LoadTopology_Click(object s, RoutedEventArgs e)
        {
            var d = new OpenFileDialog { Filter = "Topology JSON|*.json|All files|*.*" };
            if (d.ShowDialog(this) != true)
                return;
            await LoadTopologyFromFileAsync(d.FileName, true);
        }

        async Task LoadDefaultTopologyAsync()
        {
            if (items.Count > 0)
                return;
            var settings = AppSettings.Load();
            if (!settings.TopologyLoadDefaultOnOpen)
                return;
            var path = settings.DefaultTopologyPath;
            if (string.IsNullOrWhiteSpace(path))
                return;
            if (!File.Exists(path))
            {
                StatusText.Text = "Default topology not found: " + System.IO.Path.GetFileName(path);
                return;
            }
            await LoadTopologyFromFileAsync(path, false);
        }

        async Task LoadTopologyFromFileAsync(string fileName, bool showErrors)
        {
            TopologyRefreshTitle.Text = LocalizationService.Language switch
            {
                "de" => "Topologie wird geladen",
                "fr" => "Chargement de la topologie",
                "es" => "Cargando topología",
                _ => "Loading topology",
            };
            TopologyRefreshDetail.Text = LocalizationService.Language switch
            {
                "de" => "Topologiedatei wird gelesen…",
                "fr" => "Lecture du fichier de topologie…",
                "es" => "Leyendo el archivo de topología…",
                _ => "Reading the topology file…",
            };
            TopologyRefreshProgressBar.Value = 10;
            TopologyRefreshOverlay.Visibility = Visibility.Visible;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                StatusText.Text = "Loading topology\u2026";
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
                var json = await File.ReadAllTextAsync(fileName);
                TopologyRefreshProgressBar.Value = 30;
                var parsed = await Task.Run(() => ParseTopologyJson(json));
                TopologyRefreshProgressBar.Value = 50;
                var file = parsed.File;
                var loadedItems = parsed.Items;
                topologyConnectionRoute = file?.ConnectionRoute ?? "Default";
                topologyExcludedIpRanges = file?.ExcludedIpRanges ?? AppSettings.Load().TopologyDiscoveryExcludedIpRanges ?? "";
                SelectConnectionRoute(topologyConnectionRoute);
                if (file?.AutomaticDeviceGrouping.HasValue == true)
                    NodeGroupingToggle.IsChecked = file.AutomaticDeviceGrouping.Value;
                if (file?.DeviceGroupThreshold is >= 3)
                    topologyGroupThreshold = file.DeviceGroupThreshold.Value;
                if (file?.VisibleDeviceTypes != null)
                {
                    visibleDeviceTypes.Clear();
                    foreach (var deviceType in file.VisibleDeviceTypes
                        .Where(value => !string.IsNullOrWhiteSpace(value)))
                        visibleDeviceTypes.Add(deviceType.Trim());
                }
                if (file?.HiddenDeviceKeys != null)
                {
                    customHiddenDeviceKeys.Clear();
                    foreach (var key in file.HiddenDeviceKeys
                        .Where(value => !string.IsNullOrWhiteSpace(value)))
                        customHiddenDeviceKeys.Add(key.Trim());
                }
                NodeGroupingToggle.ToolTip = GroupingThresholdToolTip(topologyGroupThreshold);
                RelayRouteResolver.RegisterExplicitRoute(topologyConnectionRoute, loadedItems?.Select(item => item.Host) ?? Enumerable.Empty<string>());
                if (loadedItems == null || loadedItems.Count == 0)
                    throw new InvalidDataException("The file does not contain topology nodes.");
                InvalidateTopologySessionHints();
                items = new List<TopologyItem>();
                if (!string.IsNullOrWhiteSpace(file?.Layout))
                {
                    var option = LayoutBox
                        .Items.OfType<ComboBoxItem>()
                        .FirstOrDefault(x =>
                            string.Equals(
                                x.Tag?.ToString(),
                                file.Layout,
                                StringComparison.OrdinalIgnoreCase
                            )
                        );
                    if (option != null)
                        LayoutBox.SelectedItem = option;
                }
                if (file?.Seeds != null && file.Seeds.Count > 0)
                    DiscoveryTargetBox.Text = string.Join(", ", file.Seeds);
                items = loadedItems;
                discoveredDevices =
                    file?.Devices
                    ?? items
                        .Select(x => new SnmpDiscoveredDevice
                        {
                            Address = x.Host,
                            Name = x.Name,
                            Description = x.Type,
                            SoftwareVersion = x.Software,
                            Location = x.Location,
                            Uptime = x.Uptime,
                            LldpCapabilities = x.LldpCapabilities,
                            LldpChassisId = x.LldpChassisId,
                            SnmpReadable = x.SnmpReadable,
                            IsisArea = x.IsisArea,
                            IsisAreaName = x.IsisAreaName,
                            IsisAreaNames = x.IsisAreaNames != null
                                ? new Dictionary<string, string>(x.IsisAreaNames, StringComparer.OrdinalIgnoreCase)
                                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                            IsisRemoteAreas = x.IsisRemoteAreas?.ToList() ?? new List<string>(),
                            IsisAreaBoundary = x.IsisAreaBoundary,
                            IsisAreaBoundaryRole = x.IsisAreaBoundaryRole,
                            IsisAdjacencyCount = x.IsisAdjacencyCount,
                            IsisHomeAdjacencyCount = x.IsisHomeAdjacencyCount,
                            IsisRemoteAdjacencyCount = x.IsisRemoteAdjacencyCount,
                            VirtualIstUp = x.VirtualIstUp,
                            VirtualIstPeerIp = x.VirtualIstPeerIp,
                            VirtualIstLocalIp = x.VirtualIstLocalIp,
                            VirtualIstVlanId = x.VirtualIstVlanId,
                            VirtualIstIsid = x.VirtualIstIsid,
                            FabricExtendSourceAddress = x.FabricExtendSourceAddress,
                            LldpNeighbors = x.Neighbors ?? new(),
                            LldpNeighborAddresses = x.NeighborAddresses ?? new(),
                            LldpLinks = x.Links ?? new(),
                        })
                        .ToList();
                ApplySessionPollingPreferences();
                foreach (var device in discoveredDevices.Where(device =>
                    !string.IsNullOrWhiteSpace(device.DirectSshUsername)))
                {
                    // This runtime-only flag is not serialized. Restore it so a
                    // loaded topology reuses its protected direct credentials.
                    device.HasKnownSessionCredentials = true;
                    device.MatchedSshProfileName = "Direct credentials";
                }
                ReconcileLoadedRemoteAreaLinks();
                TopologyRefreshDetail.Text = LocalizationService.Language switch
                {
                    "de" => "Darstellung und Layout werden aufgebaut…",
                    "fr" => "Création de l’affichage et de la disposition…",
                    "es" => "Creando la vista y el diseño…",
                    _ => "Building the view and layout…",
                };
                TopologyRefreshProgressBar.Value = 75;
                StatusText.Text = "Rendering optimized topology\u2026";
                await Dispatcher.Yield(DispatcherPriority.Render);
                SnmpTopologyDiscoveryService.AppendRelatedLog(
                    "render",
                    $"Saved topology rendering started. Devices={items.Count}; EstimatedLinks={EstimatedTopologyLinkCount()}; Optimized={ShouldUseOptimizedTopologyRendering()}");
                Draw(true);
                SnmpTopologyDiscoveryService.AppendRelatedLog(
                    "render",
                    $"Saved topology rendering completed. Devices={items.Count}; RenderedLinks={linkVisuals.Count}");
                TopologyRefreshProgressBar.Value = 100;
                RestartPollingImmediately();
                AddToNetOpsButton.IsEnabled = items.Count > 0;
                RememberTopologyPath(fileName);
                if (unloadTopologyButton != null)
                    unloadTopologyButton.IsEnabled = true;
                StatusText.Text =
                    items.Count + " devices loaded from " + System.IO.Path.GetFileName(fileName);
            }
            catch (Exception ex)
            {
                StatusText.Text = "The default topology could not be loaded.";
                if (showErrors)
                    ModernMessageWindow.ShowMessage(
                        this,
                        "Load topology",
                        "The topology could not be loaded:" + Environment.NewLine + ex.Message,
                        ModernMessageKind.Error
                    );
            }
            finally
            {
                TopologyRefreshOverlay.Visibility = Visibility.Collapsed;
                TopologyRefreshProgressBar.Value = 0;
                Mouse.OverrideCursor = null;
            }
        }

        void ReconcileLoadedRemoteAreaLinks()
        {
            if (items == null || discoveredDevices == null)
                return;

            SnmpDiscoveredDevice FindDevice(string host, string name) => discoveredDevices.FirstOrDefault(device =>
                (!string.IsNullOrWhiteSpace(host) &&
                    (string.Equals(device.Address, host, StringComparison.OrdinalIgnoreCase) ||
                     (device.ManagementAddressAliases ?? new List<string>()).Contains(host, StringComparer.OrdinalIgnoreCase))) ||
                (!string.IsNullOrWhiteSpace(name) &&
                    string.Equals(device.Name, name, StringComparison.OrdinalIgnoreCase)));

            TopologyItem FindItem(string host, string name) => items.FirstOrDefault(item =>
                (!string.IsNullOrWhiteSpace(host) &&
                    string.Equals(item.Host, host, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(name) &&
                    string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)));

            foreach (var item in items)
            {
                var device = FindDevice(item.Host, item.Name);
                if (device == null || string.IsNullOrWhiteSpace(device.IsisArea))
                    continue;

                device.IsisAdjacencies ??= new List<SnmpIsisAdjacencyInfo>();
                device.IsisRemoteAreas ??= new List<string>();

                foreach (var link in (item.Links ?? new List<SnmpNeighborLink>())
                    .Where(link => !string.Equals(link.LinkTechnology, "FabricExtend", StringComparison.OrdinalIgnoreCase)))
                {
                    var peerItem = FindItem(link.Address, link.Name);
                    var peer = FindDevice(peerItem?.Host ?? link.Address, peerItem?.Name ?? link.Name);
                    if (peer == null || string.IsNullOrWhiteSpace(peer.IsisArea) ||
                        string.Equals(device.IsisArea, peer.IsisArea, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var hasRemoteAreaEvidence = device.IsisRemoteAreas.Contains(peer.IsisArea, StringComparer.OrdinalIgnoreCase) ||
                        device.IsisAdjacencies.Any(adjacency =>
                            string.Equals(adjacency.Scope, "Remote", StringComparison.OrdinalIgnoreCase) &&
                            (string.Equals(adjacency.LocalPort, link.LocalPort, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(adjacency.Neighbor, peer.Name, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(adjacency.Neighbor, peer.Address, StringComparison.OrdinalIgnoreCase)));
                    if (!hasRemoteAreaEvidence)
                        continue;

                    link.LinkTechnology = "FabricConnect";
                    var evidence = "Remote IS-IS area " + peer.IsisArea;
                    if (string.IsNullOrWhiteSpace(link.AutoSenseStatus))
                        link.AutoSenseStatus = evidence;
                    else if (link.AutoSenseStatus.IndexOf(evidence, StringComparison.OrdinalIgnoreCase) < 0)
                        link.AutoSenseStatus += " \u00B7 " + evidence;

                    if (!device.IsisRemoteAreas.Contains(peer.IsisArea, StringComparer.OrdinalIgnoreCase))
                        device.IsisRemoteAreas.Add(peer.IsisArea);
                    if (!device.IsisAdjacencies.Any(adjacency =>
                        string.Equals(adjacency.Scope, "Remote", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(adjacency.LocalPort, link.LocalPort, StringComparison.OrdinalIgnoreCase) &&
                        (string.Equals(adjacency.Neighbor, peer.Name, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(adjacency.Neighbor, peer.Address, StringComparison.OrdinalIgnoreCase))))
                    {
                        device.IsisAdjacencies.Add(new SnmpIsisAdjacencyInfo
                        {
                            Scope = "Remote",
                            LocalPort = link.LocalPort,
                            Neighbor = peer.Name ?? peer.Address,
                            State = "Up",
                            Active = "Yes",
                            Path = "Active",
                        });
                    }
                }

                device.IsisHomeAdjacencyCount = device.IsisAdjacencies.Count(adjacency =>
                    string.Equals(adjacency.Scope, "Home", StringComparison.OrdinalIgnoreCase));
                device.IsisRemoteAdjacencyCount = device.IsisAdjacencies.Count(adjacency =>
                    string.Equals(adjacency.Scope, "Remote", StringComparison.OrdinalIgnoreCase));
                device.IsisAdjacencyCount = device.IsisAdjacencies.Count;
                device.IsisAreaBoundary = device.IsisRemoteAdjacencyCount > 0 || device.IsisRemoteAreas.Count > 0;
                if (device.IsisAreaBoundary && string.IsNullOrWhiteSpace(device.IsisAreaBoundaryRole))
                    device.IsisAreaBoundaryRole = "Designated boundary";

                item.IsisRemoteAreas = device.IsisRemoteAreas.ToList();
                item.IsisAreaName = device.IsisAreaName;
                item.IsisAreaNames = device.IsisAreaNames != null
                    ? new Dictionary<string, string>(device.IsisAreaNames, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                item.IsisAreaBoundary = device.IsisAreaBoundary;
                item.IsisAreaBoundaryRole = device.IsisAreaBoundaryRole;
                item.IsisAdjacencyCount = device.IsisAdjacencyCount;
                item.IsisHomeAdjacencyCount = device.IsisHomeAdjacencyCount;
                item.IsisRemoteAdjacencyCount = device.IsisRemoteAdjacencyCount;
            }
        }

        static List<string> SeedEntries(string text) =>
            (text ?? "")
                .Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(seed => seed.Trim())
                .Where(seed => seed.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

        void Canvas_RightClick(object s, MouseButtonEventArgs e)
        {
            // Node and link interactions keep their own right-click behaviour.
            // Panning starts only on the genuinely empty canvas background.
            if (e.OriginalSource != TopologyCanvas)
                return;

            panningTopology = true;
            topologyPanStart = e.GetPosition(TopologyScrollViewer);
            topologyPanHorizontalStart = TopologyScrollViewer.HorizontalOffset;
            topologyPanVerticalStart = TopologyScrollViewer.VerticalOffset;
            TopologyCanvas.Cursor = Cursors.ScrollAll;
            TopologyCanvas.CaptureMouse();
            e.Handled = true;
        }

        void Canvas_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!panningTopology)
                return;

            StopTopologyPanning();
            e.Handled = true;
        }

        void StopTopologyPanning()
        {
            if (!panningTopology)
                return;

            panningTopology = false;
            TopologyCanvas.Cursor = Cursors.Arrow;
            if (TopologyCanvas.IsMouseCaptured)
                TopologyCanvas.ReleaseMouseCapture();
        }

        object LinkToolTip(
            TopologyItem local,
            TopologyItem remote,
            string kind,
            string localPort,
            string remotePort,
            string mltName,
            int? mltId,
            string speed,
            string duplex,
            string admin,
            string operational,
            string autoSense,
            string poeStatus,
            string discoverySource,
            string tunnelName,
            string tunnelType,
            int? tunnelVlan,
            int? tunnelMtu,
            bool? tunnelIpsec,
            bool pollingDown,
            DateTime? downSince,
            DateTime? lastSuccessfulPoll
        )
        {
            var instanceObservations = new List<(bool Boundary, string Scope, string State)>();
            if (kind == "FabricConnect")
            {
                foreach (var endpoint in new[] { (Item: local, Port: localPort), (Item: remote, Port: remotePort) })
                {
                    var source = FindDiscoveredDevice(endpoint.Item);
                    if (source == null) continue;
                    instanceObservations.AddRange((source.IsisAdjacencies ?? new List<SnmpIsisAdjacencyInfo>())
                        .Where(adjacency => SameTopologyPort(adjacency.LocalPort, endpoint.Port))
                        .Select(adjacency => (source.IsisAreaBoundary, adjacency.Scope, adjacency.State)));
                }
            }

            var summaryRows = TopologyNniSummary.Build(
                kind,
                FormatLinkStatus(admin, operational),
                pollingDown,
                instanceObservations).ToList();
            var primarySummary = summaryRows.FirstOrDefault();
            var primaryType = string.IsNullOrWhiteSpace(primarySummary.Type) ? kind : primarySummary.Type;
            var primaryStatus = string.IsNullOrWhiteSpace(primarySummary.Status)
                || primarySummary.Status.Trim() == "\u2014"
                || string.Equals(primarySummary.Status.Trim(), "Unknown", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : primarySummary.Status;
            var statusDown = pollingDown || (!string.IsNullOrWhiteSpace(primaryStatus)
                && primaryStatus.Contains("down", StringComparison.OrdinalIgnoreCase));
            var statusColor = statusDown
                ? Color.FromRgb(239, 68, 68)
                : Color.FromRgb(34, 197, 94);
            var statusBrush = new SolidColorBrush(statusColor);

            var root = new StackPanel { Width = 440 };
            var header = new Grid { Margin = new Thickness(3, 1, 3, 8) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(new TextBlock
            {
                Text = "LINK DETAILS",
                Foreground = (Brush)FindResource("TextBrush"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            });
            if (!string.IsNullOrWhiteSpace(primaryStatus))
            {
                var badgeContent = new StackPanel { Orientation = Orientation.Horizontal };
                badgeContent.Children.Add(new Ellipse
                {
                    Width = 7,
                    Height = 7,
                    Fill = statusBrush,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                });
                badgeContent.Children.Add(new TextBlock
                {
                    Text = primaryStatus,
                    Foreground = statusBrush,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                });
                var statusBadge = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(28, statusColor.R, statusColor.G, statusColor.B)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(100, statusColor.R, statusColor.G, statusColor.B)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(15),
                    Padding = new Thickness(10, 4, 10, 4),
                    Child = badgeContent,
                };
                Grid.SetColumn(statusBadge, 1);
                header.Children.Add(statusBadge);
            }
            root.Children.Add(header);
            root.Children.Add(new Border
            {
                Height = 1,
                Background = (Brush)FindResource("BorderBrush"),
                Margin = new Thickness(3, 0, 3, 10),
            });

            Border EndpointCard(TopologyItem item, string port)
            {
                var content = new Grid();
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var iconSurface = new Border
                {
                    Width = 32,
                    Height = 32,
                    CornerRadius = new CornerRadius(8),
                    Background = (Brush)FindResource("SelectionBrush"),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new DeviceTreeIcon
                    {
                        Kind = ActionNode(item)?.DeviceIconKind ?? "Switch",
                        Accent = (Brush)FindResource("AccentBrush"),
                        Width = 20,
                        Height = 20,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                };
                content.Children.Add(iconSurface);
                var endpointText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                endpointText.Children.Add(new TextBlock
                {
                    Text = item?.Name ?? string.Empty,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                if (!string.IsNullOrWhiteSpace(port))
                {
                    var portBadge = new Border
                    {
                        BorderBrush = (Brush)FindResource("AccentBrush"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(7),
                        Padding = new Thickness(6, 1, 6, 1),
                        Margin = new Thickness(0, 3, 0, 0),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Child = new TextBlock
                        {
                            Text = port,
                            FontFamily = new FontFamily("Consolas"),
                            FontSize = 10,
                            FontWeight = FontWeights.SemiBold,
                        },
                    };
                    endpointText.Children.Add(portBadge);
                }
                Grid.SetColumn(endpointText, 1);
                content.Children.Add(endpointText);
                return new Border
                {
                    Background = (Brush)FindResource("ElevatedBrush"),
                    BorderBrush = (Brush)FindResource("BorderBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(8, 6, 8, 6),
                    MinHeight = 58,
                    Child = content,
                };
            }

            var relationship = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            relationship.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(156) });
            relationship.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) });
            relationship.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(156) });
            var localCard = EndpointCard(local, localPort);
            relationship.Children.Add(localCard);
            var linkCenter = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
            };
            if (!string.IsNullOrWhiteSpace(primaryType))
                linkCenter.Children.Add(new TextBlock
                {
                    Text = primaryType,
                    Foreground = (Brush)FindResource("AccentBrush"),
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                });
            var connectorBrush = (Brush)FindResource("AccentBrush");
            var connector = new Canvas
            {
                Width = 112,
                Height = 22,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 5, 0, 0),
            };
            connector.Children.Add(new Line
            {
                X1 = 8,
                Y1 = 11,
                X2 = 104,
                Y2 = 11,
                Stroke = connectorBrush,
                StrokeThickness = 2,
            });
            connector.Children.Add(new Polyline
            {
                Points = new PointCollection { new Point(15, 4), new Point(8, 11), new Point(15, 18) },
                Stroke = connectorBrush,
                StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
            });
            connector.Children.Add(new Polyline
            {
                Points = new PointCollection { new Point(97, 4), new Point(104, 11), new Point(97, 18) },
                Stroke = connectorBrush,
                StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
            });
            linkCenter.Children.Add(connector);
            Grid.SetColumn(linkCenter, 1);
            relationship.Children.Add(linkCenter);
            var remoteCard = EndpointCard(remote, remotePort);
            Grid.SetColumn(remoteCard, 2);
            relationship.Children.Add(remoteCard);
            root.Children.Add(relationship);

            var details = new Grid { Margin = new Thickness(-2, 0, -2, -2) };
            details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            static bool HasLinkValue(string value) =>
                !string.IsNullOrWhiteSpace(value)
                && !string.Equals(value.Trim(), "Not assigned", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(value.Trim(), "Not available", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(value.Trim(), "Unknown", StringComparison.OrdinalIgnoreCase)
                && value.Trim() != "\u2014";
            void AddDetailAt(int row, int column, string caption, string value, string glyph = null, Brush valueBrush = null)
            {
                if (!HasLinkValue(value)) return;
                while (details.RowDefinitions.Count <= row)
                    details.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var card = LinkDetailCard(caption, value, glyph, valueBrush);
                Grid.SetRow(card, row);
                Grid.SetColumn(card, column);
                details.Children.Add(card);
            }
            var extraDetailIndex = 0;
            void AddExtraDetail(string caption, string value, string glyph = null, Brush valueBrush = null)
            {
                if (!HasLinkValue(value)) return;
                var index = extraDetailIndex++;
                AddDetailAt(3 + index / 2, index % 2, caption, value, glyph, valueBrush);
            }

            var formattedDiscovery = string.IsNullOrWhiteSpace(discoverySource)
                ? (kind == "FabricExtend" ? "Fabric Extend" : null)
                : SnmpTopologyDiscoveryService.FormatDiscoverySources(discoverySource);
            AddDetailAt(0, 0, "DISCOVERED VIA", formattedDiscovery, "\uE968");
            foreach (var row in summaryRows.Skip(1))
                AddExtraDetail(row.Type?.ToUpperInvariant(), row.Status, "\uE8EF");
            if (pollingDown)
            {
                if (downSince.HasValue)
                    AddExtraDetail("DOWN SINCE", downSince.Value.ToString("yyyy-MM-dd HH:mm:ss"), "\uE783");
                if (lastSuccessfulPoll.HasValue)
                    AddExtraDetail("LAST SUCCESSFUL", lastSuccessfulPoll.Value.ToString("yyyy-MM-dd HH:mm:ss"), "\uE73E");
            }
            if (kind == "FabricExtend")
            {
                AddDetailAt(0, 1, "TUNNEL", tunnelName, "\uE8F1");
                AddDetailAt(1, 0, "TUNNEL TYPE", tunnelType, "\uE774");
                AddDetailAt(1, 1, "PRIMARY VLAN", tunnelVlan?.ToString(), "\uE8EC");
                AddDetailAt(2, 0, "TUNNEL MTU", tunnelMtu?.ToString(), "\uE9D9");
                AddDetailAt(2, 1, "IPSEC", tunnelIpsec.HasValue ? (tunnelIpsec.Value ? "Enabled" : "Disabled") : null, "\uE72E");
            }
            else
            {
                var performance = new List<string>();
                if (HasLinkValue(speed)) performance.Add(speed.Trim());
                if (HasLinkValue(duplex)) performance.Add(duplex.Trim());
                AddDetailAt(0, 1, "SPEED / DUPLEX", string.Join("  |  ", performance), "\uE9D9");
                var poeBrush = !string.IsNullOrWhiteSpace(poeStatus)
                    && poeStatus.Contains("power", StringComparison.OrdinalIgnoreCase)
                    ? new SolidColorBrush(Color.FromRgb(34, 197, 94))
                    : null;
                AddDetailAt(1, 0, "AUTO-SENSE", autoSense, "\uE713");
                AddDetailAt(1, 1, "POE", poeStatus, "\uE945", poeBrush);
                if (mltId.HasValue)
                {
                    var mltLabel = string.IsNullOrWhiteSpace(mltName)
                        ? "MLT " + mltId
                        : mltName + " (" + mltId + ")";
                    var capacity = MltCapacitySummary(local, remote, mltId.Value);
                    AddDetailAt(
                        2,
                        0,
                        "MLT",
                        string.IsNullOrWhiteSpace(capacity)
                            ? mltLabel
                            : mltLabel + "\n" + capacity,
                        "\uE71B");
                }
            }
            if (details.Children.Count > 0)
                root.Children.Add(details);
            return root;
        }

        string MltCapacitySummary(TopologyItem local, TopologyItem remote, int mltId)
        {
            var candidates = new List<(int Members, int KnownSpeeds, double Mbps)>();
            foreach (var endpoint in new[] { local, remote })
            {
                var device = FindDiscoveredDevice(endpoint);
                var group = device?.MltGroups?.FirstOrDefault(item => item.Id == mltId);
                if (group == null || group.Ports == null || group.Ports.Count == 0)
                    continue;
                var speeds = (device.Interfaces ?? new List<SnmpInterfaceInfo>())
                    .Where(item => group.Ports.Contains(item.Index))
                    .Select(item => ParseLinkSpeedMbps(item.Speed))
                    .Where(value => value.HasValue)
                    .Select(value => value.Value)
                    .ToList();
                candidates.Add((group.Ports.Count, speeds.Count, speeds.Sum()));
            }

            if (candidates.Count == 0)
            {
                var observed = linkVisuals
                    .Where(link => link.MltId == mltId
                        && ((ReferenceEquals(link.A, local) && ReferenceEquals(link.B, remote))
                            || (ReferenceEquals(link.A, remote) && ReferenceEquals(link.B, local))))
                    .ToList();
                var observedSpeeds = observed
                    .Select(link => ParseLinkSpeedMbps(link.Speed))
                    .Where(value => value.HasValue)
                    .Select(value => value.Value)
                    .ToList();
                if (observed.Count > 0)
                    candidates.Add((observed.Count, observedSpeeds.Count, observedSpeeds.Sum()));
            }

            var best = candidates
                .OrderByDescending(candidate => candidate.KnownSpeeds)
                .ThenByDescending(candidate => candidate.Members)
                .FirstOrDefault();
            if (best.Members <= 0 || best.KnownSpeeds <= 0 || best.Mbps <= 0)
                return null;
            var capacity = FormatAggregateSpeed(best.Mbps);
            return best.KnownSpeeds == best.Members
                ? $"{best.Members} member{(best.Members == 1 ? "" : "s")} · {capacity} total"
                : $"{best.KnownSpeeds} of {best.Members} member speeds · {capacity} known";
        }

        static double? ParseLinkSpeedMbps(string speed)
        {
            if (string.IsNullOrWhiteSpace(speed)) return null;
            var match = System.Text.RegularExpressions.Regex.Match(
                speed.Trim(),
                @"(?<value>\d+(?:[\.,]\d+)?)\s*(?<unit>[TGMK])(?:bps|bit/s|b/s|bit|b)?",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!match.Success
                || !double.TryParse(
                    match.Groups["value"].Value.Replace(',', '.'),
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var value))
                return null;
            return match.Groups["unit"].Value.ToUpperInvariant() switch
            {
                "T" => value * 1_000_000d,
                "G" => value * 1_000d,
                "M" => value,
                "K" => value / 1_000d,
                _ => null,
            };
        }

        static string FormatAggregateSpeed(double mbps)
        {
            if (mbps >= 1_000_000d)
                return (mbps / 1_000_000d).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " Tbps";
            if (mbps >= 1_000d)
                return (mbps / 1_000d).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " Gbps";
            return mbps.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " Mbps";
        }

        FrameworkElement LinkDetailCard(string caption, string value, string glyph, Brush valueBrush = null)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = string.IsNullOrWhiteSpace(glyph) ? new GridLength(0) : new GridLength(30) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = string.IsNullOrWhiteSpace(glyph) ? new GridLength(0) : new GridLength(1) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (!string.IsNullOrWhiteSpace(glyph))
                grid.Children.Add(new TextBlock
                {
                    Text = glyph,
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 16,
                    Foreground = valueBrush ?? (Brush)FindResource("AccentBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                });
            if (!string.IsNullOrWhiteSpace(glyph))
            {
                var divider = new Border
                {
                    Width = 1,
                    Background = (Brush)FindResource("BorderBrush"),
                    Margin = new Thickness(0, 2, 0, 2),
                };
                Grid.SetColumn(divider, 1);
                grid.Children.Add(divider);
            }
            var text = new StackPanel();
            text.Children.Add(new TextBlock
            {
                Text = caption,
                Foreground = (Brush)FindResource("SecondaryBrush"),
                FontSize = 8,
                FontWeight = FontWeights.Bold,
            });
            text.Children.Add(new TextBlock
            {
                Text = value,
                Foreground = valueBrush ?? (Brush)FindResource("TextBrush"),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 2, 0, 0),
                TextWrapping = TextWrapping.Wrap,
            });
            Grid.SetColumn(text, 2);
            text.Margin = new Thickness(8, 0, 0, 0);
            grid.Children.Add(text);
            return new Border
            {
                Width = 216,
                MinHeight = 56,
                Margin = new Thickness(2),
                Background = (Brush)FindResource("ElevatedBrush"),
                BorderBrush = (Brush)FindResource("BorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(8, 6, 8, 6),
                Child = grid,
            };
        }

        static IEnumerable<string> DeviceIdentityKeys(TopologyItem item)
        {
            if (item == null)
                yield break;
            if (!string.IsNullOrWhiteSpace(item.Host))
                yield return "address:" + NormalizeIdentity(item.Host);
            if (!string.IsNullOrWhiteSpace(item.Name))
                yield return "name:" + NormalizeIdentity(item.Name);
        }

        static IEnumerable<string> DeviceIdentityKeys(SnmpDiscoveredDevice device)
        {
            if (device == null)
                yield break;
            if (!string.IsNullOrWhiteSpace(device.Address))
                yield return "address:" + NormalizeIdentity(device.Address);
            foreach (var alias in device.ManagementAddressAliases ?? new List<string>())
                if (!string.IsNullOrWhiteSpace(alias))
                    yield return "address:" + NormalizeIdentity(alias);
            if (!string.IsNullOrWhiteSpace(device.Name))
                yield return "name:" + NormalizeIdentity(device.Name);
        }

        static string NormalizeIdentity(string value) =>
            (value ?? "").Trim().Trim('[', ']').TrimEnd('.').ToLowerInvariant();

        Dictionary<string, Point> CaptureTopologyPositions()
        {
            var result = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
                foreach (var key in DeviceIdentityKeys(item))
                    result.TryAdd(key, new Point(item.X, item.Y));

            foreach (var device in discoveredDevices)
            {
                var oldItem = items.FirstOrDefault(item =>
                    DeviceIdentityKeys(item).Intersect(DeviceIdentityKeys(device), StringComparer.OrdinalIgnoreCase).Any());
                if (oldItem == null)
                    continue;
                foreach (var key in DeviceIdentityKeys(device))
                    result.TryAdd(key, new Point(oldItem.X, oldItem.Y));
            }
            return result;
        }

        Dictionary<string, ManualGroupState> CaptureManualGroups()
        {
            var result = new Dictionary<string, ManualGroupState>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items.Where(item => !string.IsNullOrWhiteSpace(item.ManualGroupId)))
            {
                var state = new ManualGroupState(
                    item.ManualGroupId,
                    string.IsNullOrWhiteSpace(item.ManualGroupName) ? "Group" : item.ManualGroupName,
                    item.ManualGroupCollapsed);
                foreach (var key in DeviceIdentityKeys(item))
                    result.TryAdd(key, state);

                var discovered = discoveredDevices.FirstOrDefault(device =>
                    DeviceIdentityKeys(item).Intersect(DeviceIdentityKeys(device), StringComparer.OrdinalIgnoreCase).Any());
                if (discovered != null)
                    foreach (var key in DeviceIdentityKeys(discovered))
                        result.TryAdd(key, state);
            }
            return result;
        }

        int RestoreManualGroups(IReadOnlyDictionary<string, ManualGroupState> previousGroups)
        {
            if (previousGroups == null || previousGroups.Count == 0)
                return 0;

            var restored = 0;
            foreach (var item in items)
            {
                if (!TryFindValue(DeviceIdentityKeys(item), previousGroups, out var group))
                    continue;
                item.ManualGroupId = group.Id;
                item.ManualGroupName = group.Name;
                item.ManualGroupCollapsed = group.Collapsed;
                restored++;
            }
            if (restored > 0)
                SnmpTopologyDiscoveryService.AppendRelatedLog(
                    "manual-groups",
                    $"Restored manual device-group membership for {restored} rediscovered device(s). Groups={items.Where(item => !string.IsNullOrWhiteSpace(item.ManualGroupId)).Select(item => item.ManualGroupId).Distinct(StringComparer.OrdinalIgnoreCase).Count()}.");
            return restored;
        }

        HashSet<string> CapturePollingExclusions()
        {
            return items
                .Where(item => item.PollingExcluded)
                .SelectMany(DeviceIdentityKeys)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        static bool IsPollingExcluded(
            SnmpDiscoveredDevice device,
            ISet<string> excludedKeys)
        {
            return excludedKeys != null
                && DeviceIdentityKeys(device).Any(excludedKeys.Contains);
        }

        static Dictionary<string, (int Id, string Name)> CaptureSshAssignments(
            IEnumerable<SnmpDiscoveredDevice> devices)
        {
            var result = new Dictionary<string, (int Id, string Name)>(StringComparer.OrdinalIgnoreCase);
            foreach (var device in devices.Where(device => device?.MatchedSshProfileId.HasValue == true))
                foreach (var key in DeviceIdentityKeys(device))
                    result.TryAdd(key, (device.MatchedSshProfileId.Value, device.MatchedSshProfileName));
            return result;
        }

        static bool TryFindValue<T>(
            IEnumerable<string> keys,
            IReadOnlyDictionary<string, T> values,
            out T value)
        {
            foreach (var key in keys)
                if (values.TryGetValue(key, out value))
                    return true;
            value = default;
            return false;
        }

        void SeparateNewNodesFromPreservedNodes(
            IEnumerable<TopologyItem> newItems,
            IEnumerable<TopologyItem> preservedItems)
        {
            var occupied = preservedItems
                .Select(item => new Rect(new Point(item.X, item.Y), NodeSize(item)))
                .ToList();
            foreach (var item in newItems)
            {
                var size = NodeSize(item);
                var attempts = 0;
                var candidate = new Rect(new Point(item.X, item.Y), size);
                while (occupied.Any(rect => rect.IntersectsWith(candidate)) && attempts++ < 30)
                {
                    item.X += 36;
                    item.Y += attempts % 4 == 0 ? 48 : 18;
                    candidate = new Rect(new Point(item.X, item.Y), size);
                }
                occupied.Add(candidate);
            }
        }

        static IEnumerable<string> FabricExtendPeerNames(SnmpNeighborLink link)
        {
            if (link == null) yield break;
            if (!string.IsNullOrWhiteSpace(link.Name)) yield return link.Name.Trim();
            if (!string.IsNullOrWhiteSpace(link.TunnelName))
            {
                var tunnel = link.TunnelName.Trim();
                yield return tunnel;
                if (tunnel.StartsWith("FE-", StringComparison.OrdinalIgnoreCase) && tunnel.Length > 3)
                    yield return tunnel.Substring(3);
            }
        }

        static bool SameDiscoveredLink(SnmpNeighborLink left, SnmpNeighborLink right)
        {
            if (left == null || right == null) return false;
            return string.Equals(left.LocalPort, right.LocalPort, StringComparison.OrdinalIgnoreCase)
                && string.Equals(left.RemotePort, right.RemotePort, StringComparison.OrdinalIgnoreCase)
                && string.Equals(left.Name, right.Name, StringComparison.OrdinalIgnoreCase)
                && string.Equals(left.Address, right.Address, StringComparison.OrdinalIgnoreCase)
                && LldpNeighborIdentity.ChassisIdsCompatible(
                    left.ChassisId, right.ChassisId, left.Name, right.Name)
                && string.Equals(left.LinkTechnology, right.LinkTechnology, StringComparison.OrdinalIgnoreCase)
                && string.Equals(left.TunnelName, right.TunnelName, StringComparison.OrdinalIgnoreCase);
        }

        static void PreserveFallbackMetadata(
            SnmpDiscoveredDevice fallback,
            SnmpDiscoveredDevice enriched)
        {
            if (fallback == null || enriched == null) return;
            enriched.Description = SessionMetadataRefreshService.PreferredDeviceType(
                fallback.Description,
                enriched.Description);
            if (string.IsNullOrWhiteSpace(enriched.SoftwareVersion)) enriched.SoftwareVersion = fallback.SoftwareVersion;
            if (string.IsNullOrWhiteSpace(enriched.Location)) enriched.Location = fallback.Location;
            if (string.IsNullOrWhiteSpace(enriched.LldpCapabilities)) enriched.LldpCapabilities = fallback.LldpCapabilities;
            if (string.IsNullOrWhiteSpace(enriched.LldpChassisId)) enriched.LldpChassisId = fallback.LldpChassisId;
            if (string.IsNullOrWhiteSpace(enriched.FabricExtendSourceAddress))
                enriched.FabricExtendSourceAddress = fallback.FabricExtendSourceAddress;
            if (string.IsNullOrWhiteSpace(enriched.IsisArea)) enriched.IsisArea = fallback.IsisArea;
            if (string.IsNullOrWhiteSpace(enriched.IsisAreaName)) enriched.IsisAreaName = fallback.IsisAreaName;
            foreach (var areaName in fallback.IsisAreaNames ?? new Dictionary<string, string>())
                if (!(enriched.IsisAreaNames ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase))
                    .ContainsKey(areaName.Key))
                    enriched.IsisAreaNames[areaName.Key] = areaName.Value;
            foreach (var area in fallback.IsisRemoteAreas ?? new List<string>())
                if (!(enriched.IsisRemoteAreas ??= new List<string>()).Contains(area, StringComparer.OrdinalIgnoreCase))
                    enriched.IsisRemoteAreas.Add(area);
            if (!enriched.IsisAdjacencyCount.HasValue) enriched.IsisAdjacencyCount = fallback.IsisAdjacencyCount;
            if (!enriched.IsisHomeAdjacencyCount.HasValue) enriched.IsisHomeAdjacencyCount = fallback.IsisHomeAdjacencyCount;
            if (!enriched.IsisRemoteAdjacencyCount.HasValue) enriched.IsisRemoteAdjacencyCount = fallback.IsisRemoteAdjacencyCount;
            if (!enriched.IsisAreaBoundary && fallback.IsisAreaBoundary)
            {
                enriched.IsisAreaBoundary = true;
                enriched.IsisAreaBoundaryRole = fallback.IsisAreaBoundaryRole;
            }
            if ((enriched.IsisAdjacencies?.Count ?? 0) == 0 && (fallback.IsisAdjacencies?.Count ?? 0) > 0)
                enriched.IsisAdjacencies = fallback.IsisAdjacencies.ToList();
            var enrichedHasVist = enriched.VirtualIstUp
                || !string.IsNullOrWhiteSpace(enriched.VirtualIstPeerIp)
                || !string.IsNullOrWhiteSpace(enriched.VirtualIstLocalIp)
                || enriched.VirtualIstVlanId.HasValue
                || enriched.VirtualIstIsid.HasValue;
            if (!enrichedHasVist)
            {
                enriched.VirtualIstUp = fallback.VirtualIstUp;
                enriched.VirtualIstPeerIp = fallback.VirtualIstPeerIp;
                enriched.VirtualIstLocalIp = fallback.VirtualIstLocalIp;
                enriched.VirtualIstVlanId = fallback.VirtualIstVlanId;
                enriched.VirtualIstIsid = fallback.VirtualIstIsid;
            }
            if (!enriched.MatchedSshProfileId.HasValue) enriched.MatchedSshProfileId = fallback.MatchedSshProfileId;
            if (string.IsNullOrWhiteSpace(enriched.MatchedSshProfileName))
                enriched.MatchedSshProfileName = fallback.MatchedSshProfileName;
            if (string.IsNullOrWhiteSpace(enriched.DirectSshUsername))
                enriched.DirectSshUsername = fallback.DirectSshUsername;
            if (string.IsNullOrWhiteSpace(enriched.EncryptedDirectSshPassword))
                enriched.EncryptedDirectSshPassword = fallback.EncryptedDirectSshPassword;
            enriched.HasKnownSessionCredentials |= fallback.HasKnownSessionCredentials;

            foreach (var alias in (fallback.ManagementAddressAliases ?? new List<string>())
                .Concat(new[] { fallback.Address })
                .Where(value => !string.IsNullOrWhiteSpace(value)))
                if (!string.Equals(alias, enriched.Address, StringComparison.OrdinalIgnoreCase)
                    && !enriched.ManagementAddressAliases.Contains(alias, StringComparer.OrdinalIgnoreCase))
                    enriched.ManagementAddressAliases.Add(alias);

            foreach (var link in fallback.LldpLinks ?? new List<SnmpNeighborLink>())
                if (!(enriched.LldpLinks ??= new List<SnmpNeighborLink>())
                    .Any(candidate => SameDiscoveredLink(candidate, link)))
                    enriched.LldpLinks.Add(link);
        }

        async Task EnrichKnownSessionPeersAsync(
            List<SnmpDiscoveredDevice> devices,
            IList<SnmpProfile> profiles,
            SessionProfileHintStore hints,
            IProgress<string> progress,
            CancellationToken token,
            string connectionRoute)
        {
            // Neighbour protocols can expose only a name or a topology-facing
            // address. Resolve unresolved neighbours against existing NetOps
            // sessions, then query their known management address. This also
            // enriches the far end of a Fabric Extend-discovered branch.
            for (var round = 0; round < 3; round++)
            {
                var knownHosts = devices
                    .Where(device => device.SnmpReadable)
                    .SelectMany(device => new[] { device.Address, device.FabricExtendSourceAddress })
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Select(NetworkAddress.NormalizeHost)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var fabricExtendEndpoints = devices
                    .SelectMany(device => device.LldpLinks ?? new List<SnmpNeighborLink>())
                    .Where(link => string.Equals(link.LinkTechnology, "FabricExtend", StringComparison.OrdinalIgnoreCase))
                    .Select(link => NetworkAddress.NormalizeHost(link.Address))
                    .Where(address => !string.IsNullOrWhiteSpace(address))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var unresolvedNames = devices
                    .Where(device => !device.SnmpReadable && !string.IsNullOrWhiteSpace(device.Name))
                    .Select(device => device.Name.Trim())
                    .Concat(devices
                        .SelectMany(device => device.LldpLinks ?? new List<SnmpNeighborLink>())
                        .Where(link => string.Equals(link.LinkTechnology, "FabricExtend", StringComparison.OrdinalIgnoreCase))
                        .SelectMany(FabricExtendPeerNames));
                var peerTargets = unresolvedNames
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(name => hints.HostsByName.TryGetValue(name, out var host) ? host : null)
                    .Select(NetworkAddress.NormalizeHost)
                    .Where(host => !string.IsNullOrWhiteSpace(host)
                        && !knownHosts.Contains(host)
                        && !fabricExtendEndpoints.Contains(host))
                    .Select(host => System.Net.IPAddress.TryParse(host, out var address) ? address : null)
                    .Where(address => address != null)
                    .Distinct()
                    .ToList();
                if (peerTargets.Count == 0) break;

                progress?.Report($"Resolving {peerTargets.Count} known neighbour(s) from saved sessions\u2026");
                var additions = await SnmpTopologyDiscoveryService.DiscoverAsync(
                    peerTargets,
                    profiles,
                    progress,
                    token,
                    0,
                    DiscoveryExcludedClasses(),
                    hints.SnmpProfileIds,
                    connectionRoute);
                var addedSnmpDevice = false;
                foreach (var addition in additions)
                {
                    var index = devices.FindIndex(existing =>
                        (!string.IsNullOrWhiteSpace(addition.Address)
                            && string.Equals(existing.Address, addition.Address, StringComparison.OrdinalIgnoreCase))
                        || (!string.IsNullOrWhiteSpace(addition.Name)
                            && string.Equals(existing.Name, addition.Name, StringComparison.OrdinalIgnoreCase)));
                    if (index < 0)
                    {
                        devices.Add(addition);
                        addedSnmpDevice |= addition.SnmpReadable;
                    }
                    else if (addition.SnmpReadable && !devices[index].SnmpReadable)
                    {
                        PreserveFallbackMetadata(devices[index], addition);
                        devices[index] = addition;
                        addedSnmpDevice = true;
                    }
                }
                if (!addedSnmpDevice) break;
            }
        }

        async Task DiscoverWithProgressAsync()
        {
            var targets = SnmpTopologyDiscoveryService.ParseTargets(DiscoveryTargetBox.Text);
            var excludedAddresses = DiscoveryExcludedAddresses();
            targets = targets.Where(target => !excludedAddresses.Contains(target.ToString())).ToList();
            if (targets.Count == 0)
            {
                ModernMessageWindow.ShowMessage(
                    this,
                    "Topology Discovery",
                    "Enter at least one IP address, IP range or CIDR network. You can combine all formats with commas. CIDR discovery is limited to /22 or smaller networks.",
                    ModernMessageKind.Information
                );
                return;
            }
            var sessionProfileHints = SessionProfileHintStore.Load();
            var profiles = SnmpProfileSelection.ForDiscovery(SnmpProfileRepository.Load(), sessionProfileHints.SnmpProfileIds);
            if (profiles.Count == 0)
            {
                ModernMessageWindow.ShowMessage(
                    this,
                    "Topology Discovery",
                    "Select at least one SNMP profile for discovery.",
                    ModernMessageKind.Warning
                );
                return;
            }
            DiscoverButton.IsEnabled = false;
            AddToNetOpsButton.IsEnabled = false;
            discoveryCancellation?.Cancel();
            discoveryCancellation = new CancellationTokenSource();
            StatusText.Text = "Discovering " + targets.Count + " seed target(s)\u2026";
            ProfileStatusText.Text = profiles.Count + " SNMP profiles selected";
            DiscoveryProgressOverlay.Visibility = Visibility.Visible;
            StartDiscoveryElapsed();
            var previousDevices = discoveredDevices.ToList();
            var previousPositions = CaptureTopologyPositions();
            var previousPollingExclusions = CapturePollingExclusions();
            var previousManualGroups = CaptureManualGroups();
            var previousSshAssignments = CaptureSshAssignments(discoveredDevices);
            var selectedRoute = SelectedConnectionRoute();
            var discoveryRoute = selectedRoute;
            IDisposable routeScope = null;
            var discoveryCompletedSuccessfully = false;

            var preferredSshProfiles = new Dictionary<string, int>(sessionProfileHints.SshProfileIds, StringComparer.OrdinalIgnoreCase);
            foreach (var previous in previousSshAssignments)
                if (previous.Value.Id > 0) preferredSshProfiles[previous.Key] = previous.Value.Id;
            DiscoveryPhaseText.Text = "Discovering devices and LLDP neighbors";
            DiscoveryDetailText.Text = "Preparing " + targets.Count + " seed target(s)\u2026";
            if (discoveryStatsText != null)
                discoveryStatsText.Text = "0 devices found \u00B7 0 SNMP \u00B7 0 LLDP only";
            try
            {
                if (string.Equals(selectedRoute, "Default", StringComparison.OrdinalIgnoreCase))
                    discoveryRoute = RelayRouteResolver.Resolve(targets.FirstOrDefault()?.ToString())?.Id ?? "Direct";
                topologyConnectionRoute = discoveryRoute;
                if (!string.Equals(discoveryRoute, "Direct", StringComparison.OrdinalIgnoreCase))
                    RelayRouteResolver.RegisterExplicitRoute(discoveryRoute, targets.Select(target => target.ToString()));
                routeScope = RelayOperationContext.ForRoute(discoveryRoute);
                using var progress = new CoalescingDispatcherProgress(Dispatcher, x =>
                {
                    if (UpdateDiscoveryStatistics(x))
                        return;
                    StatusText.Text = x;
                    DiscoveryDetailText.Text = x;
                });
                // Keep all SNMP continuations away from the WPF synchronization
                // context. Some library calls are synchronous internally.
                discoveredDevices = await Task.Run(
                    () => SnmpTopologyDiscoveryService.DiscoverAsync(
                        targets,
                        profiles,
                        progress,
                        discoveryCancellation.Token,
                        AppSettings.Load().TopologyDiscoveryMaxDepth is var configuredDepth && configuredDepth > 0
                            ? configuredDepth
                            : int.MaxValue,
                        DiscoveryExcludedClasses(),
                        sessionProfileHints.SnmpProfileIds,
                        discoveryRoute,
                        excludedAddresses
                    ),
                    discoveryCancellation.Token
                );
                await Task.Run(
                    () => EnrichKnownSessionPeersAsync(
                        discoveredDevices,
                        profiles,
                        sessionProfileHints,
                        progress,
                        discoveryCancellation.Token,
                        discoveryRoute),
                    discoveryCancellation.Token);
                if (!string.Equals(discoveryRoute, "Direct", StringComparison.OrdinalIgnoreCase))
                    RelayRouteResolver.RegisterExplicitRoute(discoveryRoute, discoveredDevices.Select(device => device.Address));
                // A nested Fabric Extend peer lookup can finish with its own
                // FINALSTATS (including zero devices). From this point onward the
                // aggregate result is authoritative and late nested progress must
                // not replace it while SSH profile matching is displayed.
                discoveryStatisticsFinalized = true;
                if (discoveryStatsText != null)
                    discoveryStatsText.Text = $"{discoveredDevices.Count} devices found \u00B7 {discoveredDevices.Count(device => device.SnmpReadable)} SNMP \u00B7 {discoveredDevices.Count(device => !device.SnmpReadable)} LLDP only \u00B7 {discoveredDevices.Sum(device => device.LldpLinks?.Count ?? 0)} links";
                PreserveRequestedTopologySeeds(discoveredDevices, previousDevices, targets);
                foreach (var device in discoveredDevices)
                {
                    var previous = previousDevices.FirstOrDefault(candidate =>
                        DeviceIdentityKeys(candidate)
                            .Intersect(DeviceIdentityKeys(device), StringComparer.OrdinalIgnoreCase)
                            .Any());
                    if (previous != null)
                    {
                        PreserveFallbackMetadata(previous, device);
                        device.Description = SessionMetadataRefreshService.PreferredDeviceType(
                            previous.Description,
                            device.Description);
                        if (string.IsNullOrWhiteSpace(device.SoftwareVersion))
                            device.SoftwareVersion = previous.SoftwareVersion;
                        if (string.IsNullOrWhiteSpace(device.Location))
                            device.Location = previous.Location;
                        if (string.IsNullOrWhiteSpace(device.Uptime))
                            device.Uptime = previous.Uptime;
                    }
                    var knownSession = sessionProfileHints.FindAnySession(device);
                    if (knownSession != null)
                    {
                        device.Description = SessionMetadataRefreshService.PreferredDeviceType(
                            knownSession.SwitchType,
                            device.Description);
                        if (string.IsNullOrWhiteSpace(device.SoftwareVersion))
                            device.SoftwareVersion = knownSession.SoftwareVersion;
                    }
                    if (!string.IsNullOrWhiteSpace(previous?.DirectSshUsername))
                    {
                        device.DirectSshUsername = previous.DirectSshUsername;
                        device.EncryptedDirectSshPassword = previous.EncryptedDirectSshPassword;
                        device.MatchedSshProfileName = "Direct credentials";
                        device.HasKnownSessionCredentials = true;
                    }
                }
                var loadedSshProfiles = ProfileRepository.Load()
                    .Where(profile => profile.Id > 0)
                    .ToList();
                var duplicateSshProfileIds = loadedSshProfiles
                    .GroupBy(profile => profile.Id)
                    .Where(group => group.Count() > 1)
                    .Select(group => group.Key)
                    .ToList();
                if (duplicateSshProfileIds.Count > 0)
                    SnmpTopologyDiscoveryService.AppendRelatedLog(
                        "ssh-profile-duplicates",
                        "Duplicate CLI profile IDs were ignored while matching known sessions: "
                        + string.Join(", ", duplicateSshProfileIds));
                var availableSshProfiles = loadedSshProfiles
                    .GroupBy(profile => profile.Id)
                    .ToDictionary(
                        group => group.Key,
                        group => group
                            .OrderByDescending(profile => !string.IsNullOrWhiteSpace(profile.User))
                            .ThenByDescending(profile => !string.IsNullOrWhiteSpace(profile.EncryptedPassword))
                            .ThenBy(profile => profile.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                            .First());
                foreach (var device in discoveredDevices)
                {
                    if (device.MatchedSshProfileId.HasValue) continue;
                    var hintKeys = new[] { device.Address, device.Name }
                        .Concat(device.ManagementAddressAliases ?? new List<string>())
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                        .Select(value => NetworkAddress.NormalizeHost(value.Trim()))
                        .Distinct(StringComparer.OrdinalIgnoreCase);
                    if (!TryFindValue(hintKeys, sessionProfileHints.SshProfileIds, out var profileId)
                        || !availableSshProfiles.TryGetValue(profileId, out var profile))
                        continue;
                    device.MatchedSshProfileId = profile.Id;
                    device.MatchedSshProfileName = profile.Name;
                    SnmpTopologyDiscoveryService.AppendRelatedLog(
                        "ssh-session-hint",
                        $"Known session SSH profile assigned without retesting: Target={device.Address}; Name={device.Name}; Profile={profile.Name}");
                }
                foreach (var device in discoveredDevices)
                {
                    var session = sessionProfileHints.FindSession(device);
                    var credentials = SessionCredentialResolver.Resolve(session);
                    if (credentials == null || string.IsNullOrWhiteSpace(credentials.User)) continue;
                    device.HasKnownSessionCredentials = true;
                    device.MatchedSshProfileName ??= credentials.SourceName;
                    SnmpTopologyDiscoveryService.AppendRelatedLog(
                        "ssh-session-credentials",
                        $"Known session credentials assigned without retesting: Target={device.Address}; Name={device.Name}; Source={credentials.SourceName}");
                }
            if (AppSettings.Load().TopologySshMatching)
                {
                    var snmpDevices = discoveredDevices.Where(device => device.SnmpReadable).ToList();
                    DiscoveryPhaseText.Text = "Matching SSH profiles";
                    DiscoveryDetailText.Text =
                        "Testing saved SSH profiles against " + snmpDevices.Count + " SNMP-readable devices\u2026";
                    await Task.Run(
                        () => SshProfileMatcher.MatchAsync(
                            snmpDevices,
                            progress,
                            discoveryCancellation.Token,
                            preferredSshProfiles
                        ),
                        discoveryCancellation.Token
                    );
                }
                else
                {
                    SnmpTopologyDiscoveryService.AppendRelatedLog(
                        "ssh-disabled",
                        "SSH profile matching skipped because it is disabled in Topology Discovery."
                    );
                    DiscoveryPhaseText.Text = "SSH profile matching skipped";
                    DiscoveryDetailText.Text = "Building topology without testing SSH credentials\u2026";
                }
                foreach (var device in discoveredDevices)
                {
                    if (device.MatchedSshProfileId.HasValue) continue;
                    if (!TryFindValue(DeviceIdentityKeys(device), previousSshAssignments, out var assignment))
                        continue;
                    device.MatchedSshProfileId = assignment.Id;
                    device.MatchedSshProfileName = assignment.Name;
                }
                sessionProfileHints.Remember(discoveredDevices);
                DiscoveryPhaseText.Text = "Building topology";
                await Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Render);
                DiscoveryDetailText.Text = "Drawing devices and discovered links\u2026";
                InvalidateTopologySessionHints();
                items = discoveredDevices
                    .Select(x => new TopologyItem
                    {
                        Name = x.Name,
                        Host = x.Address,
                        Type = x.Description,
                        Software = x.SoftwareVersion,
                        Location = x.Location,
                        Uptime = x.Uptime,
                        LldpCapabilities = x.LldpCapabilities,
                        LldpChassisId = x.LldpChassisId,
                        SnmpReadable = x.SnmpReadable,
                        IsisArea = x.IsisArea,
                        IsisAreaName = x.IsisAreaName,
                        IsisAreaNames = x.IsisAreaNames != null
                            ? new Dictionary<string, string>(x.IsisAreaNames, StringComparer.OrdinalIgnoreCase)
                            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                        IsisRemoteAreas = x.IsisRemoteAreas?.ToList() ?? new List<string>(),
                        IsisAreaBoundary = x.IsisAreaBoundary,
                        IsisAreaBoundaryRole = x.IsisAreaBoundaryRole,
                        IsisAdjacencyCount = x.IsisAdjacencyCount,
                        IsisHomeAdjacencyCount = x.IsisHomeAdjacencyCount,
                        IsisRemoteAdjacencyCount = x.IsisRemoteAdjacencyCount,
                        VirtualIstUp = x.VirtualIstUp,
                        VirtualIstPeerIp = x.VirtualIstPeerIp,
                        VirtualIstLocalIp = x.VirtualIstLocalIp,
                        VirtualIstVlanId = x.VirtualIstVlanId,
                        VirtualIstIsid = x.VirtualIstIsid,
                        FabricExtendSourceAddress = x.FabricExtendSourceAddress,
                        PollingExcluded = IsPollingExcluded(x, previousPollingExclusions),
                        Neighbors = x.LldpNeighbors,
                        NeighborAddresses = x.LldpNeighborAddresses,
                        Links = x.LldpLinks,
                    })
                    .ToList();
                var restoredManualGroupMembers = RestoreManualGroups(previousManualGroups);
                ApplySessionPollingPreferences();
                var layoutWidth = Math.Max(1100, ActualWidth - 70);
                var selectedLayout = SelectedLayout();
                var nodeSizes = items.ToDictionary(item => item, NodeSize);
                DiscoveryPhaseText.Text = "Arranging topology";
                DiscoveryDetailText.Text =
                    $"Calculating optimized device positions for {items.Count} devices\u2026";
                await Dispatcher.Yield(DispatcherPriority.Render);
                ApplyAutomaticLayoutCore(
                    layoutWidth,
                    selectedLayout,
                    nodeSizes,
                    discoveryCancellation.Token);
                if (previousPositions.Count > 0)
                {
                    var retainedPositions = new Dictionary<TopologyItem, Point>();
                    foreach (var item in items)
                        if (TryFindValue(DeviceIdentityKeys(item), previousPositions, out var position))
                            retainedPositions[item] = position;

                    foreach (var pair in retainedPositions)
                    {
                        pair.Key.X = pair.Value.X;
                        pair.Key.Y = pair.Value.Y;
                    }
                    SeparateNewNodesFromPreservedNodes(
                        items.Where(item => !retainedPositions.ContainsKey(item)),
                        retainedPositions.Keys
                    );
                }
                DiscoveryPhaseText.Text = "Rendering topology";
                DiscoveryDetailText.Text = ShouldUseOptimizedTopologyRendering()
                    ? "Rendering a large topology in optimized mode\u2026"
                    : "Drawing devices and discovered links\u2026";
                await Dispatcher.Yield(DispatcherPriority.Render);
                SnmpTopologyDiscoveryService.AppendRelatedLog(
                    "render",
                    $"Discovery topology rendering started. Devices={items.Count}; EstimatedLinks={EstimatedTopologyLinkCount()}; Optimized={ShouldUseOptimizedTopologyRendering()}");
                Draw(true);
                SnmpTopologyDiscoveryService.AppendRelatedLog(
                    "render",
                    $"Discovery topology rendering completed. Devices={items.Count}; RenderedLinks={linkVisuals.Count}");
                FitTopologyAfterDiscovery();
                RestartPollingImmediately();
                var links = linkVisuals.Count;
                var matched = discoveredDevices.Count(x => x.MatchedSshProfileId.HasValue);
                StatusText.Text =
                    items.Count
                    + " devices \u00B7 "
                    + links
                    + " LLDP links \u00B7 "
                    + matched
                    + " SSH profiles matched"
                    + (restoredManualGroupMembers > 0
                        ? " · " + restoredManualGroupMembers + " grouped devices restored"
                        : string.Empty);
                discoveryCompletedSuccessfully = true;
                AddToNetOpsButton.IsEnabled = items.Count > 0;
                if (items.Count == 0)
                    ModernMessageWindow.ShowMessage(
                        this,
                        "Topology Discovery",
                        "No SNMP devices answered. Check the target range, UDP port 161, firewall rules and the selected profiles.",
                        ModernMessageKind.Information
                    );
            }
            catch (OperationCanceledException)
            {
                StatusText.Text = "Discovery cancelled";
            }
            catch (Exception ex)
            {
                StatusText.Text = "Discovery failed";
                DiscoveryPhaseText.Text = "Topology discovery failed";
                DiscoveryDetailText.Text = ex.Message;
                SnmpTopologyDiscoveryService.AppendRelatedLog(
                    "discovery-error",
                    $"Topology discovery failed. Route={discoveryRoute}; Category={ex.GetType().Name}; Message={ex.Message.Replace(Environment.NewLine, " ")}");
                ModernMessageWindow.ShowMessage(
                    this,
                    "Topology Discovery",
                    ex.Message,
                    ModernMessageKind.Error
                );
            }
            finally
            {
                routeScope?.Dispose();
                StopDiscoveryElapsed();
                if (discoveryCompletedSuccessfully)
                    ShowLastDiscoveryElapsed();
                DiscoveryProgressOverlay.Visibility = Visibility.Collapsed;
                DiscoverButton.IsEnabled = true;
            }
        }

        static ISet<string> DiscoveryExcludedClasses() =>
            new HashSet<string>(
                (AppSettings.Load().TopologyDiscoveryExcludedDeviceTypes ?? "")
                    .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(value => value.Trim()),
                StringComparer.OrdinalIgnoreCase
            );

        ISet<string> DiscoveryExcludedAddresses() =>
            new HashSet<string>(
                SnmpTopologyDiscoveryService.ParseTargets(topologyExcludedIpRanges)
                    .Select(address => address.ToString()),
                StringComparer.OrdinalIgnoreCase
            );

        void CancelDiscovery_Click(object sender, RoutedEventArgs e)
        {
            DiscoveryPhaseText.Text = "Cancelling discovery\u2026";
            DiscoveryDetailText.Text = "Waiting for active network requests to stop.";
            discoveryCancellation?.Cancel();
        }
    }
}

