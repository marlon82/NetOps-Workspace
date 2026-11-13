using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using ACLISessionManager.Wpf;
using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;

internal static class Program
{
    private static readonly string LogPath = Path.Combine(Path.GetTempPath(), "netops-topology-load-smoke.log");
    private static void Log(string text)
    {
        File.AppendAllText(LogPath, DateTime.Now.ToString("O") + " " + text + Environment.NewLine);
        Console.WriteLine(text);
    }

    private static IEnumerable<T> LogicalDescendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        if (root == null) yield break;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var nested in LogicalDescendants<T>(child)) yield return nested;
        }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length != 1 && !(args.Length == 2 && args[0] == "--discover"))
            throw new ArgumentException("Pass one topology JSON path or --discover <seed>.");

        File.WriteAllText(LogPath, "");
        Log("APP_CREATE_BEGIN");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/NetOps Workspace;component/Themes/Light.xaml", UriKind.Relative)
        });
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/NetOps Workspace;component/Themes/Controls.xaml", UriKind.Relative)
        });
        Log("APP_RESOURCES_READY");
        app.Dispatcher.BeginInvoke(async () =>
        {
            var stopwatch = Stopwatch.StartNew();
            try
            {
                Log("WINDOW_CREATE_BEGIN");
                var window = new TopologyDiscoveryWindow();
                Log($"WINDOW_CREATE_END {stopwatch.ElapsedMilliseconds}ms");
                var statisticsMethod = typeof(TopologyDiscoveryWindow).GetMethod(
                    "UpdateDiscoveryStatistics",
                    BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException("UpdateDiscoveryStatistics");
                statisticsMethod.Invoke(window, new object[] { "STATS|5|4|17|0" });
                var discoveryDetail = (System.Windows.Controls.TextBlock)window.FindName("DiscoveryDetailText");
                var statusText = (System.Windows.Controls.TextBlock)window.FindName("StatusText");
                if (discoveryDetail.Text != "5 checked · 4 responding to SNMP · 0 queued"
                    || statusText.Text != discoveryDetail.Text)
                    throw new InvalidOperationException(
                        $"Discovery status contains an invalid separator. Detail={discoveryDetail.Text}; Status={statusText.Text}");
                Log("DISCOVERY_STATUS_SYMBOLS_OK " + discoveryDetail.Text);

                var linkToolTipMethod = typeof(TopologyDiscoveryWindow).GetMethod(
                    "LinkToolTip",
                    BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException("LinkToolTip");
                var linkArguments = new object[linkToolTipMethod.GetParameters().Length];
                linkArguments[0] = new TopologyDiscoveryWindow.TopologyItem { Name = "Left" };
                linkArguments[1] = new TopologyDiscoveryWindow.TopologyItem { Name = "Right" };
                linkArguments[2] = "LLDP";
                linkArguments[19] = false;
                var linkToolTip = (DependencyObject)linkToolTipMethod.Invoke(window, linkArguments);
                var linkTexts = LogicalDescendants<System.Windows.Controls.TextBlock>(linkToolTip)
                    .Select(text => text.Text ?? "")
                    .ToList();
                if (!linkTexts.Contains("Left  ↔  Right")
                    || !linkTexts.Contains("—   →   —")
                    || linkTexts.Any(text => text.Contains('Â') || text.Contains('â')))
                    throw new InvalidOperationException(
                        "Link details contain invalid symbols: " + string.Join(" | ", linkTexts));
                Log("LINK_DETAIL_SYMBOLS_OK");
                var physicalPortMethod = typeof(SnmpTopologyDiscoveryService).GetMethod(
                    "IsPhysicalPortName", BindingFlags.Static | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException("IsPhysicalPortName");
                var hpDescription = "HP J9727A 2920-24G-PoE+ Switch, revision WB.16.02.0012";
                bool IsPhysicalPort(string name) =>
                    (bool)physicalPortMethod.Invoke(null, new object[] { name, hpDescription });
                if (!Enumerable.Range(1, 24).All(port => IsPhysicalPort(port.ToString()))
                    || !IsPhysicalPort("A1")
                    || !IsPhysicalPort("A2")
                    || IsPhysicalPort("VLAN1000")
                    || IsPhysicalPort("Trk1")
                    || IsPhysicalPort("lo0"))
                    throw new InvalidOperationException("HP physical IF-MIB port filtering is incomplete.");
                Log("HP_PHYSICAL_PORTS_OK 1-24,A1,A2");
                var buildFrontPanelUnits = typeof(TopologyDeviceDetailsWindow).GetMethod(
                    "BuildFrontPanelUnits", BindingFlags.Static | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException("BuildFrontPanelUnits");
                var stackPorts = Enumerable.Range(1, 4)
                    .SelectMany(unit => Enumerable.Range(1, 4).Select(port =>
                        new TopologyDeviceDetailsWindow.PortView(new SnmpInterfaceInfo
                        {
                            Index = unit * 100 + port,
                            Name = $"{unit}/{port}",
                            AdminStatus = "Up",
                            OperationalStatus = "Up"
                        })))
                    .ToList();
                var stackUnits = ((IEnumerable)buildFrontPanelUnits.Invoke(null, new object[] { stackPorts }))
                    .Cast<TopologyDeviceDetailsWindow.FrontPanelUnitView>()
                    .ToList();
                if (stackUnits.Count != 4
                    || stackUnits.Select(unit => unit.Label).SequenceEqual(
                        new[] { "UNIT 1", "UNIT 2", "UNIT 3", "UNIT 4" }) == false
                    || stackUnits.Any(unit => unit.Ports.Count != 4)
                    || stackUnits.Any(unit =>
                        unit.Ports[0].Port != unit.Label.Split(' ')[1] + "/1"
                        || unit.Ports[1].Port != unit.Label.Split(' ')[1] + "/3"
                        || unit.Ports[2].Port != unit.Label.Split(' ')[1] + "/2"
                        || unit.Ports[3].Port != unit.Label.Split(' ')[1] + "/4"))
                    throw new InvalidOperationException("Stack units do not receive independent odd/even front-panel rows.");
                Log("STACK_FRONT_PANEL_OK units=4 rowsPerUnit=2");
                var hpUplinkPorts = Enumerable.Range(1, 48)
                    .Select(port => new TopologyDeviceDetailsWindow.PortView(new SnmpInterfaceInfo
                    {
                        Index = port,
                        Name = "1/" + port
                    }))
                    .Concat(new[]
                    {
                        new TopologyDeviceDetailsWindow.PortView(new SnmpInterfaceInfo { Index = 49, Name = "1/A1" }),
                        new TopologyDeviceDetailsWindow.PortView(new SnmpInterfaceInfo { Index = 50, Name = "1/A2" })
                    })
                    .ToList();
                var hpUplinkUnits = ((IEnumerable)buildFrontPanelUnits.Invoke(null, new object[] { hpUplinkPorts }))
                    .Cast<TopologyDeviceDetailsWindow.FrontPanelUnitView>()
                    .ToList();
                if (hpUplinkUnits.Count != 1
                    || !hpUplinkUnits[0].Ports.Any(port => port.Port == "1/A1")
                    || !hpUplinkUnits[0].Ports.Any(port => port.Port == "1/A2"))
                    throw new InvalidOperationException("Stack uplink ports A1/A2 are missing from the front panel.");
                Log("STACK_FRONT_PANEL_UPLINKS_OK 1/A1 1/A2");
                var canonicalInterfaceName = typeof(SnmpTopologyDiscoveryService).GetMethod(
                    "CanonicalInterfaceName", BindingFlags.Static | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException("CanonicalInterfaceName");
                var stackIfNames = new Dictionary<int, string>
                {
                    [97] = "2/45",
                    [101] = "2/A1",
                    [136] = "3/32",
                    [174] = "4/18"
                };
                foreach (var expected in stackIfNames)
                {
                    var canonical = (string)canonicalInterfaceName.Invoke(
                        null, new object[] { expected.Key.ToString(), expected.Key, stackIfNames });
                    if (canonical != expected.Value)
                        throw new InvalidOperationException(
                            $"ifIndex {expected.Key} was not rendered as IF-MIB name {expected.Value}.");
                }
                Log("STACK_LINK_PORT_NAMES_OK 97=2/45 101=2/A1 136=3/32 174=4/18");
                var groupingToolTip = typeof(TopologyDiscoveryWindow).GetMethod(
                    "GroupingThresholdToolTip", BindingFlags.Static | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException("GroupingThresholdToolTip");
                var thresholdTip = (string)groupingToolTip.Invoke(null, new object[] { 23 });
                if (!thresholdTip.Contains("23", StringComparison.Ordinal))
                    throw new InvalidOperationException("Automatic grouping tooltip does not use the current threshold.");
                Log("GROUPING_THRESHOLD_TOOLTIP_OK " + thresholdTip);
                if (PingMonitorWindow.Ipv4Prefix("172.28.232.150") != "172.28.232."
                    || PingMonitorWindow.Ipv4Prefix("switch.example.test") != null
                    || PingMonitorWindow.Ipv4Prefix("2001:db8::1") != null)
                    throw new InvalidOperationException("Ping Monitor IPv4 prefix completion is incorrect.");
                Log("PING_IPV4_PREFIX_OK 172.28.232.150 -> 172.28.232.");
                var method = typeof(TopologyDiscoveryWindow).GetMethod(
                    "LoadTopologyFromFileAsync",
                    BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException("LoadTopologyFromFileAsync");
                var topologyPath = args[^1];
                if (args.Length == 2)
                {
                    var seed = IPAddress.Parse(args[1]);
                    var profiles = SnmpProfileRepository.Load().Where(profile => profile.UseForDiscovery).ToList();
                    var settings = AppSettings.Load();
                    var excluded = (settings.TopologyDiscoveryExcludedDeviceTypes ?? "")
                        .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    Log($"DISCOVERY_BEGIN seed={seed} profiles={profiles.Count} maxDepth={settings.TopologyDiscoveryMaxDepth}");
                    var progress = new Progress<string>(value => Log("PROGRESS " + value));
                    var discovered = await SnmpTopologyDiscoveryService.DiscoverAsync(
                        new[] { seed }, profiles, progress, CancellationToken.None,
                        settings.TopologyDiscoveryMaxDepth > 0 ? settings.TopologyDiscoveryMaxDepth : int.MaxValue,
                        excluded);
                    Log($"DISCOVERY_END devices={discovered.Count} snmp={discovered.Count(device => device.SnmpReadable)} links={discovered.Sum(device => device.LldpLinks?.Count ?? 0)}");
                    var file = new TopologyDiscoveryWindow.TopologyFile
                    {
                        Seeds = new() { seed.ToString() },
                        Devices = discovered,
                        Items = discovered.Select((device, index) => new TopologyDiscoveryWindow.TopologyItem
                        {
                            X = 50 + (index % 4) * 260,
                            Y = 50 + (index / 4) * 170,
                            Name = device.Name,
                            Host = device.Address,
                            Type = device.Description,
                            Software = device.SoftwareVersion,
                            Location = device.Location,
                            Uptime = device.Uptime,
                            LldpCapabilities = device.LldpCapabilities,
                            SnmpReadable = device.SnmpReadable,
                            IsisArea = device.IsisArea,
                            IsisRemoteAreas = device.IsisRemoteAreas?.ToList() ?? new(),
                            IsisAreaBoundary = device.IsisAreaBoundary,
                            IsisAreaBoundaryRole = device.IsisAreaBoundaryRole,
                            IsisAdjacencyCount = device.IsisAdjacencyCount,
                            IsisHomeAdjacencyCount = device.IsisHomeAdjacencyCount,
                            IsisRemoteAdjacencyCount = device.IsisRemoteAdjacencyCount,
                            FabricExtendSourceAddress = device.FabricExtendSourceAddress,
                            VirtualIstUp = device.VirtualIstUp,
                            VirtualIstPeerIp = device.VirtualIstPeerIp,
                            VirtualIstLocalIp = device.VirtualIstLocalIp,
                            VirtualIstVlanId = device.VirtualIstVlanId,
                            VirtualIstIsid = device.VirtualIstIsid,
                            Neighbors = device.LldpNeighbors ?? new(),
                            NeighborAddresses = device.LldpNeighborAddresses ?? new(),
                            Links = device.LldpLinks ?? new()
                        }).ToList()
                    };
                    topologyPath = Path.Combine(Path.GetTempPath(), "netops-discovery-smoke.topology.json");
                    await File.WriteAllTextAsync(topologyPath, JsonSerializer.Serialize(file));
                }
                Log("LOAD_BEGIN " + topologyPath);
                var task = (Task)(method.Invoke(window, new object[] { topologyPath, true })
                    ?? throw new InvalidOperationException("Load returned null."));
                await task;
                Log($"LOAD_END {stopwatch.ElapsedMilliseconds}ms");
                var itemsField = typeof(TopologyDiscoveryWindow).GetField(
                    "items", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new MissingFieldException("items");
                var countTextField = typeof(TopologyDiscoveryWindow).GetField(
                    "deviceTypeFilterCountText", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new MissingFieldException("deviceTypeFilterCountText");
                var labelsField = typeof(TopologyDiscoveryWindow).GetField(
                    "deviceTypeFilterLabels", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new MissingFieldException("deviceTypeFilterLabels");
                var itemCount = ((ICollection)itemsField.GetValue(window)).Count;
                var countText = (System.Windows.Controls.TextBlock)countTextField.GetValue(window);
                var labels = (IDictionary)labelsField.GetValue(window);
                var categoryTotal = labels.Values.Cast<System.Windows.Controls.TextBlock>()
                    .Select(label => Regex.Match(label.Text ?? "", @"\((\d+)\)$"))
                    .Sum(match => match.Success ? int.Parse(match.Groups[1].Value) : -100000);
                if (!Regex.IsMatch(countText.Text ?? "", $@"\b{itemCount}\s+\S+")
                    || categoryTotal != itemCount)
                    throw new InvalidOperationException(
                        $"Device count display mismatch. Items={itemCount}; Header={countText.Text}; Categories={categoryTotal}");
                Log($"DEVICE_COUNTS_OK total={itemCount} categories={categoryTotal} header={countText.Text}");
                var items = ((IEnumerable)itemsField.GetValue(window))
                    .Cast<TopologyDiscoveryWindow.TopologyItem>()
                    .ToList();
                var nodeVisualsField = typeof(TopologyDiscoveryWindow).GetField(
                    "nodeVisuals", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new MissingFieldException("nodeVisuals");
                var nodeVisuals = (IDictionary)nodeVisualsField.GetValue(window);
                var hiddenItem = items.Last();
                var hiddenVisual = (FrameworkElement)nodeVisuals[hiddenItem];
                hiddenItem.X = 10000;
                hiddenItem.Y = 10000;
                hiddenVisual.Visibility = Visibility.Collapsed;
                var boundsMethod = typeof(TopologyDiscoveryWindow).GetMethod(
                    "TopologyContentBounds", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException("TopologyContentBounds");
                var visibleBounds = (Rect)boundsMethod.Invoke(window, null);
                if (visibleBounds.Right >= 10000 || visibleBounds.Bottom >= 10000)
                    throw new InvalidOperationException(
                        $"Hidden grouped node still affects minimap bounds: {visibleBounds}");
                Log("MINIMAP_VISIBLE_BOUNDS_OK " + visibleBounds);

                var sharedBroadcomName = "Broadcom Adv. Quad 25Gb Ethernet";
                var broadcomAChassis = "40:5b:7f:58:80:f0";
                var broadcomBChassis = "40:5b:7f:71:8d:60";
                var reciprocalAndChassisTopology = new TopologyDiscoveryWindow.TopologyFile
                {
                    Items = new()
                    {
                        new()
                        {
                            Name = "Core A", Host = "10.0.0.1", X = 50, Y = 50,
                            Links = new()
                            {
                                new() { Name = sharedBroadcomName, ChassisId = broadcomAChassis, LocalPort = "1/19", DiscoverySource = "LLDP", PoeStatus = "Delivering power" },
                                new() { Name = "Access", Address = "10.0.0.3", LocalPort = "1/1", RemotePort = "25", DiscoverySource = "LLDP" }
                            }
                        },
                        new()
                        {
                            Name = "Core B", Host = "10.0.0.2", X = 50, Y = 250,
                            Links = new()
                            {
                                new() { Name = sharedBroadcomName, ChassisId = broadcomBChassis, LocalPort = "1/19", DiscoverySource = "LLDP" }
                            }
                        },
                        new() { Name = sharedBroadcomName, Host = "lldp:broadcom-a", LldpChassisId = broadcomAChassis, X = 350, Y = 50 },
                        new() { Name = sharedBroadcomName, Host = "lldp:broadcom-b", LldpChassisId = broadcomBChassis, X = 350, Y = 250 },
                        new()
                        {
                            Name = "Access", Host = "10.0.0.3", X = 650, Y = 50,
                            Links = new()
                            {
                                new() { Name = "Core A", Address = "10.0.0.1", LocalPort = "A1", RemotePort = "1/1", DiscoverySource = "LLDP, CDP" }
                            }
                        }
                    }
                };
                var identityTestPath = Path.Combine(Path.GetTempPath(), "netops-topology-link-identity-smoke.topology.json");
                await File.WriteAllTextAsync(identityTestPath, JsonSerializer.Serialize(reciprocalAndChassisTopology));
                ((System.Windows.Controls.Primitives.ToggleButton)window.FindName("LinkDisplayModeToggle")).IsChecked = true;
                ((System.Windows.Controls.Primitives.ToggleButton)window.FindName("AnimationToggle")).IsChecked = false;
                var identityTask = (Task)(method.Invoke(window, new object[] { identityTestPath, true })
                    ?? throw new InvalidOperationException("Identity topology load returned null."));
                await identityTask;
                var linkVisualsField = typeof(TopologyDiscoveryWindow).GetField(
                    "linkVisuals", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new MissingFieldException("linkVisuals");
                var linkVisuals = ((IEnumerable)linkVisualsField.GetValue(window)).Cast<object>().ToList();
                if (linkVisuals.Count != 3)
                    throw new InvalidOperationException(
                        $"Reciprocal LLDP/CDP links were not collapsed. Expected=3; Actual={linkVisuals.Count}");
                var poeLink = linkVisuals.FirstOrDefault(visual =>
                    visual.GetType().GetProperty("PoeBolt")?.GetValue(visual) is System.Windows.Shapes.Path)
                    ?? throw new InvalidOperationException("PoE link did not render its vector bolt.");
                var poeLinkType = poeLink.GetType();
                var poeBolt = (System.Windows.Shapes.Path)poeLinkType.GetProperty("PoeBolt")?.GetValue(poeLink);
                var poeLine = (System.Windows.Shapes.Line)poeLinkType.GetProperty("Line")?.GetValue(poeLink);
                var boltCenterX = System.Windows.Controls.Canvas.GetLeft(poeBolt) + poeBolt.Width / 2;
                var boltCenterY = System.Windows.Controls.Canvas.GetTop(poeBolt) + poeBolt.Height / 2;
                if (Math.Abs(boltCenterX - (poeLine.X1 + poeLine.X2) / 2) > .01
                    || Math.Abs(boltCenterY - (poeLine.Y1 + poeLine.Y2) / 2) > .01)
                    throw new InvalidOperationException(
                        $"PoE bolt is not centered on its link. Bolt={boltCenterX},{boltCenterY}; "
                        + $"Link={(poeLine.X1 + poeLine.X2) / 2},{(poeLine.Y1 + poeLine.Y2) / 2}");
                Log("POE_BOLT_CENTERED_ON_LINK_OK");
                var accessLink = linkVisuals.FirstOrDefault(visual =>
                {
                    var type = visual.GetType();
                    var a = type.GetProperty("A")?.GetValue(visual) as TopologyDiscoveryWindow.TopologyItem;
                    var b = type.GetProperty("B")?.GetValue(visual) as TopologyDiscoveryWindow.TopologyItem;
                    return new[] { a?.Name, b?.Name }.Contains("Core A")
                        && new[] { a?.Name, b?.Name }.Contains("Access");
                }) ?? throw new InvalidOperationException("Core A to Access link was not rendered.");
                var accessLinkType = accessLink.GetType();
                var accessA = (TopologyDiscoveryWindow.TopologyItem)accessLinkType.GetProperty("A")?.GetValue(accessLink);
                var accessRemotePort = accessLinkType.GetProperty("RemotePort")?.GetValue(accessLink)?.ToString();
                var accessLocalPort = accessLinkType.GetProperty("LocalPort")?.GetValue(accessLink)?.ToString();
                var accessEndpointPort = string.Equals(accessA?.Name, "Access", StringComparison.Ordinal)
                    ? accessLocalPort
                    : accessRemotePort;
                if (!string.Equals(accessEndpointPort, "A1", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        $"Reciprocal canonical port was not rendered at the Access endpoint. Actual={accessEndpointPort}");
                Log("RECIPROCAL_PORT_LABEL_OK 25=A1");
                var broadcomEndpoints = linkVisuals
                    .SelectMany(visual => new[]
                    {
                        visual.GetType().GetProperty("A")?.GetValue(visual) as TopologyDiscoveryWindow.TopologyItem,
                        visual.GetType().GetProperty("B")?.GetValue(visual) as TopologyDiscoveryWindow.TopologyItem
                    })
                    .Where(item => item != null && string.Equals(item.Name, sharedBroadcomName, StringComparison.Ordinal))
                    .Select(item => item.LldpChassisId)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (broadcomEndpoints.Count != 2
                    || !broadcomEndpoints.Contains(broadcomAChassis, StringComparer.OrdinalIgnoreCase)
                    || !broadcomEndpoints.Contains(broadcomBChassis, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        "Equal-name Broadcom devices were not resolved by chassis ID: "
                        + string.Join(", ", broadcomEndpoints));
                Log("LINK_IDENTITY_OK rendered=3 broadcomDevices=2");
                window.Close();
            }
            catch (Exception ex)
            {
                Log("LOAD_ERROR " + ex);
                Environment.ExitCode = 1;
            }
            finally
            {
                app.Shutdown();
            }
        }, DispatcherPriority.ApplicationIdle);
        app.Run();
    }
}
