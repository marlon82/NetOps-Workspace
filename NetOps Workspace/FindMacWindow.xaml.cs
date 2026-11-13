using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using Microsoft.Win32;
using Renci.SshNet;
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Line = System.Windows.Shapes.Line;

namespace ACLISessionManager.Wpf
{
    public partial class FindMacWindow : Window
    {
        readonly List<SessionNode> initialSessions;
        readonly List<SessionNode> availableSessions;
        readonly List<SessionNode> selectedScopes;
        readonly MainWindow sessionMenuHost;
        readonly bool findIpMode;
        readonly string currentFolder;
        readonly CancellationTokenSource lifetime = new();
        CancellationTokenSource searchCancellation;
        bool running;
        FindMacDevice selectedOutputDevice;
        readonly Stopwatch searchElapsed = new();
        readonly DispatcherTimer searchElapsedTimer;
        string overallStatus = "Ready";
        string normalizedMac = string.Empty;
        string searchedIp = string.Empty;
        readonly ConcurrentDictionary<string, IpNodeAliasEvidence> ipEvidence = new(StringComparer.OrdinalIgnoreCase);
        readonly ConcurrentDictionary<string, List<NetOps.Relay.Protocol.SnmpWalkValue>> sessionSnmpCache = new(StringComparer.OrdinalIgnoreCase);
        readonly ConcurrentDictionary<string, Dictionary<string, List<NetOps.Relay.Protocol.SnmpWalkValue>>> sessionSnmpMacIndexes = new(StringComparer.OrdinalIgnoreCase);
        readonly ConcurrentDictionary<string, string> sessionCliCache = new(StringComparer.OrdinalIgnoreCase);
        readonly ConcurrentDictionary<string, Dictionary<string, List<string>>> sessionCliMacIndexes = new(StringComparer.OrdinalIgnoreCase);
        readonly ConcurrentDictionary<string, int> searchDeviceSnmpCacheHits = new(StringComparer.OrdinalIgnoreCase);
        volatile bool reuseSnmpData = true;
        int searchCacheHits;
        int searchCliCacheHits;
        const string MacTokenPattern = @"(?i)(?:[0-9a-f]{2}[:-]){5}[0-9a-f]{2}|[0-9a-f]{4}(?:[.-][0-9a-f]{4}){2}|(?<![0-9a-f])[0-9a-f]{6}-[0-9a-f]{6}(?![0-9a-f])|(?<![0-9a-f])[0-9a-f]{12}(?![0-9a-f])";

        public ObservableCollection<FindMacDevice> Devices { get; } = new();
        public ObservableCollection<SessionSelectionTreeNode> DeviceTreeRoots { get; } = new();
        public ObservableCollection<FindMacMatch> Matches { get; } = new();

        public FindMacWindow(IEnumerable<SessionNode> selectedSessions, IEnumerable<SessionNode> allSessions, MainWindow sessionMenuHost = null, bool findIpMode = false, IEnumerable<SessionNode> selectedScopes = null)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            DataContext = this;
            searchElapsedTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            searchElapsedTimer.Tick += (_, __) => RenderOverallStatus();
            this.sessionMenuHost = sessionMenuHost;
            this.findIpMode = findIpMode;
            EndpointIpColumn.Visibility = findIpMode ? Visibility.Collapsed : Visibility.Visible;
            Icon = FindResource(findIpMode ? "FindIpToolIcon" : "FindMacToolIcon") as ImageSource;
            HeaderToolIcon.Source = Icon;
            if (findIpMode)
            {
                Title = "Find IP";
                HeaderTitleText.Text = "Find IP";
                HeaderSubtitleText.Text = "Locate an IP address across selected network switches";
                AddressLabelText.Text = "IP ADDRESS";
                MacAddressBox.ToolTip = "Example: 192.168.0.25";
            }
            initialSessions = UniqueEligible(selectedSessions).ToList();
            availableSessions = UniqueEligible(allSessions).ToList();
            this.selectedScopes = (selectedScopes ?? Array.Empty<SessionNode>()).Where(item => item != null).Distinct().ToList();
            if (availableSessions.Count == 0) availableSessions = initialSessions.ToList();
            currentFolder = initialSessions.Select(item => Path.GetDirectoryName(item.FilePath)).FirstOrDefault(path => !string.IsNullOrWhiteSpace(path)) ?? string.Empty;
            SourceInitialized += (_, __) =>
            {
                // Apply native title-bar colours before the first visible frame.
                // On older Windows builds waiting until Loaded can leave a white
                // caption visible while the device tree is being populated.
                ThemeWindowManager.Apply(this);
                TaskbarWindowIdentity.Set(this, findIpMode ? "NetOps.Workspace.FindIp" : "NetOps.Workspace.FindMac");
            };
            Loaded += (_, __) => { ThemeWindowManager.Apply(this); RefreshDevices(); MacAddressBox.Focus(); };
            Closed += (_, __) => { searchElapsedTimer.Stop(); lifetime.Cancel(); searchCancellation?.Cancel(); };
        }

        static IEnumerable<SessionNode> UniqueEligible(IEnumerable<SessionNode> sessions) => (sessions ?? Array.Empty<SessionNode>())
            .Where(item => item != null && !item.IsFolder && (item.Protocol == 0 || item.Protocol == 1) && !string.IsNullOrWhiteSpace(item.Host))
            .GroupBy(item => !string.IsNullOrWhiteSpace(item.FilePath) ? item.FilePath : item.Host + ":" + item.Port, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First());

        void ScopeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsInitialized) return;
            RefreshDevices();
        }

        void RefreshDevices()
        {
            var scope = (ScopeBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Selected";
            var family = (FamilyBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "All";
            IEnumerable<SessionNode> source = scope switch
            {
                "All" or "Custom" => availableSessions,
                "Folder" => availableSessions.Where(item => string.Equals(Path.GetDirectoryName(item.FilePath), currentFolder, StringComparison.OrdinalIgnoreCase)),
                "Recursive" => availableSessions.Where(item => IsUnderFolder(item.FilePath, currentFolder)),
                _ => initialSessions
            };
            source = source.Where(item => MatchesFamily(item, family));
            var old = Devices.ToDictionary(item => item.Key, StringComparer.OrdinalIgnoreCase);
            Devices.Clear();
            foreach (var session in source.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var key = DeviceKey(session);
                var device = old.TryGetValue(key, out var existing) ? existing : new FindMacDevice(session);
                device.IsSelected = existing != null
                    ? existing.IsSelected
                    : scope != "Custom" && !DefaultExcludeFromFind(session);
                if (existing == null) device.ApplyInitialSelectionState();
                Devices.Add(device);
            }
            RebuildDeviceTree(scope);
            DeviceCountText.Text = $"{Devices.Count(item => item.IsSelected)} / {Devices.Count}";
            UpdateControls();
        }

        static bool IsUnderFolder(string path, string folder)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(folder)) return false;
            var parent = Path.GetDirectoryName(path) ?? string.Empty;
            return parent.Equals(folder, StringComparison.OrdinalIgnoreCase) || parent.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        static string DeviceKey(SessionNode item) => !string.IsNullOrWhiteSpace(item.FilePath) ? item.FilePath : item.Host + ":" + item.Port;

        static bool DefaultExcludeFromFind(SessionNode session)
        {
            var deviceType = string.Join(" ", session?.SwitchType ?? string.Empty, session?.SoftwareVersion ?? string.Empty).ToUpperInvariant();
            return ContainsAny(deviceType,
                "VIRTUAL ACCESS CONTROL ENGINE IA-V",
                "VIRTUAL APPLICATION ANALYTICS ENGINE PV-V",
                "VIRTUAL EXTREMECLOUD IQ - SITE ENGINE NMS-V",
                "VIRTUAL EXTREMECLOUD IQ SITE ENGINE NMS-V",
                "NETSNMP");
        }

        static bool MatchesFamily(SessionNode session, string family)
        {
            if (family == "All") return true;
            var value = ((session.SwitchType ?? string.Empty) + " " + (session.SoftwareVersion ?? string.Empty)).ToUpperInvariant();
            var voss = ContainsAny(value, "FABRICENGINE", "FABRIC ENGINE", "VOSS", "VSP-");
            var exos = ContainsAny(value, "SWITCHENGINE", "SWITCH ENGINE", "EXOS", "SUMMIT", " X4", " X6");
            var cisco = ContainsAny(value, "CISCO", "CATALYST", "NEXUS");
            var aruba = ContainsAny(value, "ARUBA", "PROCURVE", "HP ", "HPE ", "COMWARE");
            return family switch { "VOSS" => voss, "EXOS" => exos, "Cisco" => cisco, "Aruba" => aruba, "Other" => !voss && !exos && !cisco && !aruba, _ => true };
        }

        static bool ContainsAny(string value, params string[] values) => values.Any(value.Contains);

        void RebuildDeviceTree(string scope)
        {
            DeviceTreeRoots.Clear();
            var roots = SessionSelectionTreeBuilder.Build(Devices, selectedScopes, scope == "Selected", scope == "All" || scope == "Custom" ? "All devices" : "Selected devices");
            foreach (var root in roots)
                DeviceTreeRoots.Add(root);
        }

        void DeviceCheck_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is SessionSelectionTreeNode node)
                node.SetSelected(node.IsChecked != true);
            DeviceCountText.Text = $"{Devices.Count(item => item.IsSelected)} / {Devices.Count}";
            UpdateControls();
        }

        void MacAddressBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateControls();

        void ReuseSnmpData_Changed(object sender, RoutedEventArgs e)
        {
            reuseSnmpData = ReuseSnmpDataBox?.IsChecked == true;
            if (!reuseSnmpData)
            {
                sessionSnmpCache.Clear();
                sessionSnmpMacIndexes.Clear();
                sessionCliCache.Clear();
                sessionCliMacIndexes.Clear();
            }
        }

        void UpdateControls()
        {
            StartButton.IsEnabled = !running && IsValidSearchAddress(MacAddressBox.Text) && Devices.Any(item => item.IsSelected);
            StopButton.IsEnabled = running;
            ScopeBox.IsEnabled = FamilyBox.IsEnabled = ParallelBox.IsEnabled = !running;
            if (ReuseSnmpDataBox != null) ReuseSnmpDataBox.IsEnabled = !running;
        }

        async void Start_Click(object sender, RoutedEventArgs e)
        {
            if (running) return;
            searchedIp = findIpMode ? MacAddressBox.Text.Trim() : string.Empty;
            normalizedMac = findIpMode ? string.Empty : NormalizeMac(MacAddressBox.Text);
            if (!IsValidSearchAddress(MacAddressBox.Text))
            {
                ModernMessageWindow.ShowMessage(this, findIpMode ? "Find IP" : "Find MAC", findIpMode ? "Enter a valid IPv4 address." : "Enter a complete 12-digit MAC address.", ModernMessageKind.Warning);
                return;
            }
            var selected = Devices.Where(item => item.IsSelected).ToList();
            if (selected.Count == 0) return;
            running = true;
            searchCacheHits = 0;
            searchCliCacheHits = 0;
            searchDeviceSnmpCacheHits.Clear();
            searchElapsed.Restart();
            searchElapsedTimer.Start();
            OverallProgress.Visibility = Visibility.Visible;
            searchCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            Matches.Clear();
            ipEvidence.Clear();
            RenderConnectionPath();
            foreach (var device in Devices) device.Reset();
            OverallProgress.Value = 0;
            if (findIpMode)
            {
                SetOverallStatus($"Resolving {searchedIp} to a MAC address using NodeAlias and ARP information…");
                UpdateControls();
                try { normalizedMac = await ResolveMacForIpAsync(selected, UseRouteBox.IsChecked == true, searchCancellation.Token); }
                catch (OperationCanceledException)
                {
                    SetOverallStatus("Search stopped by the user.");
                    FinishSearch();
                    return;
                }
                if (normalizedMac.Length != 12)
                {
                    SetOverallStatus($"IP address {searchedIp} was not found in NodeAlias or ARP/neighbor information.");
                    FinishSearch();
                    return;
                }
                SetOverallStatus($"Resolved {searchedIp} to {FormatMac(normalizedMac)}. Searching the forwarding path…");
                OverallProgress.Value = 0;
            }
            SetOverallStatus($"Searching for {SearchDisplay()} on {selected.Count} switch{(selected.Count == 1 ? string.Empty : "es")}… Results appear automatically as devices respond.");
            UpdateControls();
            var maximum = int.TryParse((ParallelBox.SelectedItem as ComboBoxItem)?.Content?.ToString(), out var count) ? count : 8;
            var useRoute = UseRouteBox.IsChecked == true;
            var stopAtFirstEdge = StopAtEdgeBox.IsChecked == true;
            using var semaphore = new SemaphoreSlim(maximum, maximum);
            var completed = 0;
            var foundLocation = 0;
            try
            {
                var tasks = selected.Select(async device =>
                {
                    await semaphore.WaitAsync(searchCancellation.Token);
                    try
                    {
                        if (stopAtFirstEdge && Volatile.Read(ref foundLocation) != 0) { device.Skip(); return; }
                        var hits = await SearchDeviceAsync(device, useRoute, searchCancellation.Token);
                        await Dispatcher.InvokeAsync(() =>
                        {
                            foreach (var hit in hits) Matches.Add(hit);
                            if (hits.Any(hit => hit.IsLikelyLocation)) Interlocked.Exchange(ref foundLocation, 1);
                        });
                    }
                    catch (OperationCanceledException) { device.Stop(); }
                    catch (Exception ex) { device.Fail(ex.Message); device.Append("[ERROR] " + ex.Message + Environment.NewLine); }
                    finally
                    {
                        semaphore.Release();
                        var done = Interlocked.Increment(ref completed);
                        await Dispatcher.InvokeAsync(() =>
                        {
                            OverallProgress.Value = done * 100d / selected.Count;
                            var locations = Matches.Count(item => item.IsLikelyLocation);
                            var active = selected.Where(item => item.Status == "Searching").Select(item => item.Name).Take(3).ToList();
                            var activeText = active.Count == 0 ? string.Empty : " · Currently checking: " + string.Join(", ", active);
                            SetOverallStatus($"Searching for {SearchDisplay()} · {done} of {selected.Count} checked · {locations} likely location(s){activeText}");
                            RenderConnectionPath();
                            RefreshSelectedDevice();
                        });
                    }
                }).ToList();
                await Task.WhenAll(tasks);
                var deduplicated = Matches
                    .GroupBy(item => string.Join("|", item.Host.Trim(), item.Port.Trim()), StringComparer.OrdinalIgnoreCase)
                    .Select(group => group
                        .OrderByDescending(item => item.IsLikelyLocation)
                        .ThenByDescending(item => !string.IsNullOrWhiteSpace(item.Vlan) && item.Vlan != "—")
                        .First())
                    .ToList();
                var ordered = ReconcileLikelyLocations(deduplicated)
                    .OrderByDescending(item => item.IsLikelyLocation)
                    .ThenBy(item => item.Device, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
                if (!findIpMode)
                {
                    var likelyLocation = ordered.FirstOrDefault(item => item.IsLikelyLocation);
                    if (likelyLocation != null)
                    {
                        SetOverallStatus($"Most likely location found on {likelyLocation.Device}. Looking up the client IP through NodeAlias…");
                        var endpointIp = await ResolveIpForMacOnLikelyLocationAsync(likelyLocation, useRoute, searchCancellation.Token);
                        if (!string.IsNullOrWhiteSpace(endpointIp))
                        {
                            ordered = ordered.Select(item => ReferenceEquals(item, likelyLocation)
                                ? item.WithEndpointIp(endpointIp)
                                : item).ToList();
                        }
                    }
                }
                Matches.Clear();
                foreach (var item in ordered) Matches.Add(item);
                foreach (var device in selected)
                {
                    var deviceMatches = ordered.Where(item => ReferenceEquals(item.Source, device)).ToList();
                    device.Complete(deviceMatches.Count, deviceMatches.Any(item => item.IsLikelyLocation));
                }
                RenderConnectionPath();
                if (SaveLogsBox.IsChecked == true) SaveAutomaticLogs(selected);
                var locationCount = Matches.Count(item => item.IsLikelyLocation);
                var cacheParts = new List<string>();
                if (searchCacheHits > 0) cacheParts.Add($"{searchCacheHits} SNMP table(s)");
                if (searchCliCacheHits > 0) cacheParts.Add($"{searchCliCacheHits} CLI output(s)");
                var cacheSummary = cacheParts.Count > 0 ? " | Cache reused: " + string.Join(", ", cacheParts) : string.Empty;
                SetOverallStatus($"Search completed{(findIpMode ? $" | {searchedIp} = {FormatMac(normalizedMac)}" : string.Empty)} | {selected.Count} switches checked | {locationCount} likely location(s) | {Matches.Count - locationCount} transit match(es){cacheSummary}");
            }
            catch (OperationCanceledException) { SetOverallStatus("Search stopped by the user."); }
            finally
            {
                FinishSearch();
            }
        }

        void FinishSearch()
        {
            running = false;
            searchElapsedTimer.Stop();
            searchElapsed.Stop();
            RenderOverallStatus();
            OverallProgress.Visibility = Visibility.Collapsed;
            searchCancellation?.Dispose();
            searchCancellation = null;
            UpdateControls();
            RenderConnectionPath();
            RefreshSelectedDevice();
        }

        bool IsValidSearchAddress(string value) => findIpMode
            ? IPAddress.TryParse((value ?? string.Empty).Trim(), out var address) && address.AddressFamily == AddressFamily.InterNetwork
            : NormalizeMac(value).Length == 12;

        async Task<string> ResolveMacForIpAsync(IReadOnlyList<FindMacDevice> devices, bool useRoute, CancellationToken token)
        {
            async Task<string[]> RunPhaseAsync(
                IReadOnlyList<FindMacDevice> phaseDevices,
                Func<FindMacDevice, bool, CancellationToken, Task<string>> resolver,
                string phaseLabel)
            {
                using var semaphore = new SemaphoreSlim(8, 8);
                var completed = 0;
                var resolved = 0;
                var activeDevices = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                OverallProgress.Value = 0;
                return await Task.WhenAll(phaseDevices.Select(async device =>
                {
                    await semaphore.WaitAsync(token);
                    activeDevices[device.Key] = device.Name;
                    await Dispatcher.InvokeAsync(() => UpdatePhaseStatus(completed, resolved));
                    string result = string.Empty;
                    try
                    {
                        result = await resolver(device, useRoute, token);
                        if (result.Length == 12) Interlocked.Increment(ref resolved);
                        return result;
                    }
                    catch (OperationCanceledException)
                    {
                        device.Stop();
                        throw;
                    }
                    catch (Exception ex)
                    {
                        device.Fail(ex.Message);
                        device.Append($"[ERROR] {ex.Message}{Environment.NewLine}");
                        return string.Empty;
                    }
                    finally
                    {
                        activeDevices.TryRemove(device.Key, out _);
                        semaphore.Release();
                        var done = Interlocked.Increment(ref completed);
                        await Dispatcher.InvokeAsync(() =>
                        {
                            OverallProgress.Value = phaseDevices.Count == 0 ? 0 : done * 100d / phaseDevices.Count;
                            UpdatePhaseStatus(done, Volatile.Read(ref resolved));
                            RefreshSelectedDevice();
                        });
                    }
                }));

                void UpdatePhaseStatus(int done, int matches)
                {
                    var active = activeDevices.Values.OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).Take(3).ToList();
                    var activeText = active.Count == 0 ? string.Empty : " · Currently checking: " + string.Join(", ", active);
                    SetOverallStatus($"{phaseLabel} · {done} of {phaseDevices.Count} checked · {matches} match(es){activeText}");
                }
            }

            string BestResolution(IReadOnlyList<FindMacDevice> phaseDevices, IReadOnlyList<string> values)
            {
                var nodeAliasValues = values
                    .Select((value, index) => (Value: value, Device: phaseDevices[index]))
                    .Where(item => item.Value.Length == 12
                        && ipEvidence.TryGetValue(item.Device.Key, out var evidence)
                        && string.Equals(evidence.Mac, item.Value, StringComparison.OrdinalIgnoreCase))
                    .Select(item => item.Value)
                    .ToList();
                var preferred = nodeAliasValues.Count > 0 ? nodeAliasValues : values.Where(value => value.Length == 12).ToList();
                return preferred
                .GroupBy(value => value, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(group => group.Count())
                .Select(group => group.Key)
                .FirstOrDefault() ?? string.Empty;
            }

            foreach (var device in devices) device.BeginIpResolution();
            SetOverallStatus($"Resolving {searchedIp} through SNMP NodeAlias and ARP/neighbor tables…");
            var snmpResolutions = await RunPhaseAsync(
                devices,
                ResolveMacForIpUsingSnmpAsync,
                $"Searching for {searchedIp} through SNMP NodeAlias / ARP");
            var snmpResult = BestResolution(devices, snmpResolutions);
            if (snmpResult.Length == 12)
            {
                for (var index = 0; index < devices.Count; index++)
                {
                    devices[index].CompleteIpResolution(snmpResolutions[index].Length == 12);
                    devices[index].Append($"[RESOLUTION] SNMP phase found the IP; CLI fallback was not required.{Environment.NewLine}");
                }
                return snmpResult;
            }

            var cliDevices = devices
                .Where(device => !device.IpSnmpResponded
                    && (IsFabricEngine(device.Session) || IsSwitchEngine(device.Session)))
                .ToList();
            foreach (var device in devices.Where(device => device.IpSnmpResponded))
            {
                device.Append($"[RESOLUTION] SNMP answered successfully, but {searchedIp} was not present. CLI fallback is not required.{Environment.NewLine}");
                device.CompleteIpResolution(false);
            }
            if (cliDevices.Count == 0)
            {
                foreach (var device in devices.Where(device => !device.IpSnmpResponded)) device.CompleteIpResolution(false);
                return string.Empty;
            }

            SetOverallStatus($"SNMP was unavailable on {cliDevices.Count} supported switch{(cliDevices.Count == 1 ? string.Empty : "es")}. Trying the CLI fallback…");
            foreach (var device in cliDevices) device.BeginIpCliFallback();
            var cliResolutions = await RunPhaseAsync(
                cliDevices,
                ResolveMacForIpUsingCliAsync,
                $"Searching for {searchedIp} through CLI fallback");
            var cliResult = BestResolution(cliDevices, cliResolutions);
            for (var index = 0; index < cliDevices.Count; index++)
                cliDevices[index].CompleteIpResolution(cliResolutions[index].Length == 12);
            foreach (var device in devices.Except(cliDevices)) device.CompleteIpResolution(false);
            return cliResult;
        }

        async Task<string> ResolveMacForIpUsingSnmpAsync(FindMacDevice device, bool useRoute, CancellationToken token)
        {
            const string nodeAliasMac = "1.3.6.1.4.1.2272.1.234.1.1.2.1.1";
            const string nodeAliasIpv4 = "1.3.6.1.4.1.2272.1.234.1.1.2.1.14";
            const string nodeAliasVlan = "1.3.6.1.4.1.2272.1.234.1.1.2.1.3";
            const string nodeAliasIfIndex = "1.3.6.1.4.1.2272.1.234.1.1.2.1.4";
            const string nodeAliasHostname = "1.3.6.1.4.1.2272.1.234.1.1.2.1.5";
            const string nodeAliasLastLearned = "1.3.6.1.4.1.2272.1.234.1.1.2.1.12";
            const string nodeAliasProtocolMac = "1.3.6.1.4.1.2272.1.234.1.1.3.1.1";
            const string nodeAliasProtocolVlan = "1.3.6.1.4.1.2272.1.234.1.1.3.1.3";
            const string nodeAliasProtocolIfIndex = "1.3.6.1.4.1.2272.1.234.1.1.3.1.4";
            const string nodeAliasProtocolValue = "1.3.6.1.4.1.2272.1.234.1.1.3.1.6";
            const string nodeAliasProtocolLastLearned = "1.3.6.1.4.1.2272.1.234.1.1.3.1.7";
            const string nodeAliasDhcpMac = "1.3.6.1.4.1.2272.1.234.1.1.4.1.1";
            const string nodeAliasDhcpVlan = "1.3.6.1.4.1.2272.1.234.1.1.4.1.3";
            const string nodeAliasDhcpIfIndex = "1.3.6.1.4.1.2272.1.234.1.1.4.1.4";
            const string nodeAliasDhcpIpv4 = "1.3.6.1.4.1.2272.1.234.1.1.4.1.5";
            const string ipNetToMediaPhysAddress = "1.3.6.1.2.1.4.22.1.2";
            const string ipNetToPhysicalPhysAddress = "1.3.6.1.2.1.4.35.1.4";
            device.Append($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] Resolve IP {searchedIp} on {device.Name} ({device.Host}){Environment.NewLine}");
            var profiles = SnmpProfileSelection.ForTarget(SnmpProfileRepository.Load(), device.Session.SnmpProfileId);
            if (profiles.Count == 0)
                device.Append($"[SNMP] No assigned or discovery-enabled SNMP profile is available.{Environment.NewLine}");
            var relay = useRoute ? RelayRouteResolver.Resolve(device.Session.Host, device.Session.FilePath) : null;
            device.Append($"[ROUTE] {(relay == null ? "Direct connection" : "Relay " + relay.Name)}{Environment.NewLine}");
            foreach (var profile in profiles)
            {
                device.Append($"[SNMP] Resolving {searchedIp} with profile {profile.Name}.{Environment.NewLine}");
                if (IsFabricEngine(device.Session))
                {
                    var ipRows = await WalkIpAsync(device, relay, profile, nodeAliasIpv4, "NodeAlias IPv4", token);
                    var macRows = ToInstanceStringMap(await WalkIpAsync(device, relay, profile, nodeAliasMac, "NodeAlias MAC", token), nodeAliasMac);
                    var vlanRows = ToInstanceIntMap(await WalkIpAsync(device, relay, profile, nodeAliasVlan, "NodeAlias VLAN", token), nodeAliasVlan);
                    var interfaceRows = ToInstanceIntMap(await WalkIpAsync(device, relay, profile, nodeAliasIfIndex, "NodeAlias interface", token), nodeAliasIfIndex);
                    var hostnameRows = ToInstanceStringMap(await WalkIpAsync(device, relay, profile, nodeAliasHostname, "NodeAlias hostname", token), nodeAliasHostname);
                    var lastLearnedRows = ToInstanceStringMap(await WalkIpAsync(device, relay, profile, nodeAliasLastLearned, "NodeAlias last learned", token), nodeAliasLastLearned);
                    var interfaceNames = ToStringMap(await WalkIpAsync(device, relay, profile, "1.3.6.1.2.1.31.1.1.1.1", "interface names", token), "1.3.6.1.2.1.31.1.1.1.1");

                    bool TryResolveIndexedMac(IReadOnlyDictionary<string, string> values, string instance, string rowOid, string columnRoot, out string mac)
                    {
                        if (values.TryGetValue(instance, out var value) && TryNormalizeSnmpMac(value, out mac)) return true;
                        return TryMacFromOidInstance(rowOid, columnRoot, out mac);
                    }

                    string HostnameForMac(string wantedMac)
                    {
                        foreach (var entry in hostnameRows)
                            if (TryMacFromInstanceKey(entry.Key, out var indexedMac)
                                && string.Equals(indexedMac, wantedMac, StringComparison.OrdinalIgnoreCase))
                                return entry.Value;
                        return null;
                    }

                    var matchingIpRows = ipRows
                        .Where(row => SnmpIpEquals(row.Value, searchedIp))
                        .Select(row => (Row: row, Instance: OidInstanceKey(row.Oid, nodeAliasIpv4)))
                        .OrderByDescending(item => lastLearnedRows.TryGetValue(item.Instance, out var learned) ? NodeAliasLearnedSortKey(learned) : long.MinValue)
                        .ToList();
                    foreach (var item in matchingIpRows)
                    {
                        var row = item.Row;
                        var instance = item.Instance;
                        if (TryResolveIndexedMac(macRows, instance, row.Oid, nodeAliasIpv4, out var mac))
                        {
                            vlanRows.TryGetValue(instance, out var vlan);
                            if (vlan <= 0 && TryVlanFromNodeAliasClientInstance(instance, out var indexedVlan))
                            {
                                vlan = indexedVlan;
                                device.Append($"[SNMP] NodeAlias VLAN {vlan} derived from the matching client-table index.{Environment.NewLine}");
                            }
                            interfaceRows.TryGetValue(instance, out var ifIndex);
                            hostnameRows.TryGetValue(instance, out var hostname);
                            hostname ??= HostnameForMac(mac);
                            var port = interfaceNames.TryGetValue(ifIndex, out var interfaceName) ? interfaceName.Trim() : ifIndex > 0 ? ifIndex.ToString() : "—";
                            ipEvidence[device.Key] = new IpNodeAliasEvidence(mac, port, vlan > 0 ? vlan.ToString() : "—", hostname);
                            var learnedText = lastLearnedRows.TryGetValue(instance, out var learned) ? $" | Last learned {learned}" : string.Empty;
                            device.Append($"[NODEALIAS] {searchedIp} = {FormatMac(mac, ':')} | VLAN {(vlan > 0 ? vlan : 0)} | Port {port}{(string.IsNullOrWhiteSpace(hostname) ? string.Empty : " | " + hostname)}{learnedText}.{Environment.NewLine}");
                            return mac;
                        }
                    }

                    // Some Fabric Engine releases expose Last IP Address in the
                    // protocol-info table even when rcNodeAliasClientEntryIpv4Addr
                    // is empty. Keep the lookup entirely on SNMP before considering CLI.
                    var protocolValues = await WalkIpAsync(device, relay, profile, nodeAliasProtocolValue, "NodeAlias protocol values", token);
                    var protocolMacs = ToInstanceStringMap(await WalkIpAsync(device, relay, profile, nodeAliasProtocolMac, "NodeAlias protocol MAC", token), nodeAliasProtocolMac);
                    var protocolVlans = ToInstanceIntMap(await WalkIpAsync(device, relay, profile, nodeAliasProtocolVlan, "NodeAlias protocol VLAN", token), nodeAliasProtocolVlan);
                    var protocolInterfaces = ToInstanceIntMap(await WalkIpAsync(device, relay, profile, nodeAliasProtocolIfIndex, "NodeAlias protocol interface", token), nodeAliasProtocolIfIndex);
                    var protocolLastLearned = ToInstanceStringMap(await WalkIpAsync(device, relay, profile, nodeAliasProtocolLastLearned, "NodeAlias protocol last learned", token), nodeAliasProtocolLastLearned);
                    foreach (var row in protocolValues.Where(row => SnmpIpEquals(row.Value, searchedIp))
                        .OrderByDescending(row =>
                        {
                            var key = OidInstanceKey(row.Oid, nodeAliasProtocolValue);
                            return protocolLastLearned.TryGetValue(key, out var learned) ? NodeAliasLearnedSortKey(learned) : long.MinValue;
                        }))
                    {
                        var instance = OidInstanceKey(row.Oid, nodeAliasProtocolValue);
                        if (!TryResolveIndexedMac(protocolMacs, instance, row.Oid, nodeAliasProtocolValue, out var mac)) continue;
                        protocolVlans.TryGetValue(instance, out var vlan);
                        protocolInterfaces.TryGetValue(instance, out var ifIndex);
                        var port = interfaceNames.TryGetValue(ifIndex, out var interfaceName) ? interfaceName.Trim() : ifIndex > 0 ? ifIndex.ToString() : "—";
                        var hostname = HostnameForMac(mac);
                        ipEvidence[device.Key] = new IpNodeAliasEvidence(mac, port, vlan > 0 ? vlan.ToString() : "—", hostname);
                        device.Append($"[NODEALIAS PROTOCOL] {searchedIp} = {FormatMac(mac, ':')} | VLAN {(vlan > 0 ? vlan : 0)} | Port {port}.{Environment.NewLine}");
                        return mac;
                    }

                    var dhcpIps = await WalkIpAsync(device, relay, profile, nodeAliasDhcpIpv4, "NodeAlias DHCP IPv4", token);
                    var dhcpMacs = ToInstanceStringMap(await WalkIpAsync(device, relay, profile, nodeAliasDhcpMac, "NodeAlias DHCP MAC", token), nodeAliasDhcpMac);
                    var dhcpVlans = ToInstanceIntMap(await WalkIpAsync(device, relay, profile, nodeAliasDhcpVlan, "NodeAlias DHCP VLAN", token), nodeAliasDhcpVlan);
                    var dhcpInterfaces = ToInstanceIntMap(await WalkIpAsync(device, relay, profile, nodeAliasDhcpIfIndex, "NodeAlias DHCP interface", token), nodeAliasDhcpIfIndex);
                    foreach (var row in dhcpIps.Where(row => SnmpIpEquals(row.Value, searchedIp)))
                    {
                        var instance = OidInstanceKey(row.Oid, nodeAliasDhcpIpv4);
                        if (!TryResolveIndexedMac(dhcpMacs, instance, row.Oid, nodeAliasDhcpIpv4, out var mac)) continue;
                        dhcpVlans.TryGetValue(instance, out var vlan);
                        dhcpInterfaces.TryGetValue(instance, out var ifIndex);
                        var port = interfaceNames.TryGetValue(ifIndex, out var interfaceName) ? interfaceName.Trim() : ifIndex > 0 ? ifIndex.ToString() : "—";
                        var hostname = HostnameForMac(mac);
                        ipEvidence[device.Key] = new IpNodeAliasEvidence(mac, port, vlan > 0 ? vlan.ToString() : "—", hostname);
                        device.Append($"[NODEALIAS DHCP] {searchedIp} = {FormatMac(mac, ':')} | VLAN {(vlan > 0 ? vlan : 0)} | Port {port}.{Environment.NewLine}");
                        return mac;
                    }
                }
                foreach (var root in new[] { ipNetToMediaPhysAddress, ipNetToPhysicalPhysAddress })
                {
                    var rows = await WalkIpAsync(device, relay, profile, root, root == ipNetToMediaPhysAddress ? "IPv4 ARP" : "IP neighbor", token);
                    foreach (var row in rows.Where(row => OidContainsIpv4Instance(row.Oid, root, searchedIp)))
                        if (TryNormalizeSnmpMac(row.Value, out var mac))
                        {
                            device.Append($"[ARP] {searchedIp} = {FormatMac(mac, ':')}.{Environment.NewLine}");
                            return mac;
                        }
                }
            }
            return string.Empty;
        }

        async Task<string> ResolveMacForIpUsingCliAsync(FindMacDevice device, bool useRoute, CancellationToken token)
        {
            if (IsFabricEngine(device.Session) || IsSwitchEngine(device.Session))
            {
                try
                {
                    var command = IsFabricEngine(device.Session)
                        ? "show nodealias client-info hostname"
                        : $"show nodealias ip {searchedIp}";
                    device.Append($"[FALLBACK] SNMP was unavailable for this device; querying NodeAlias through the device CLI.{Environment.NewLine}");
                    device.Append($"[SEND] {command}{Environment.NewLine}");
                    var output = await Task.Run(() => ExecuteCommandWithSessionCache(device, command, useRoute, token), token);
                    foreach (var line in output.Replace("\r\n", "\n").Split('\n').Where(line => line.Contains(searchedIp, StringComparison.OrdinalIgnoreCase)))
                    {
                        var match = Regex.Match(line, MacTokenPattern);
                        if (match.Success && TryNormalizeSnmpMac(match.Value, out var mac))
                        {
                            var columns = Regex.Split(line.Trim(), @"\s+");
                            var macIndex = Array.FindIndex(columns, item => NormalizeMac(item).Length == 12);
                            var port = IsFabricEngine(device.Session) && macIndex >= 0 && columns.Length > macIndex + 3
                                ? NormalizePort(columns[macIndex + 3])
                                : columns.FirstOrDefault() ?? "—";
                            var vlanIndex = IsFabricEngine(device.Session) ? macIndex + 2 : macIndex + 4;
                            var vlan = vlanIndex >= 0 && columns.Length > vlanIndex && int.TryParse(columns[vlanIndex], out var parsedVlan) && parsedVlan is >= 1 and <= 4094
                                    ? parsedVlan.ToString()
                                    : "—";
                            ipEvidence[device.Key] = new IpNodeAliasEvidence(mac, port, vlan, null);
                            device.Append($"[NODEALIAS CLI] {searchedIp} = {FormatMac(mac, ':')}.{Environment.NewLine}");
                            return mac;
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { device.Append($"[NODEALIAS CLI] Unavailable: {ex.Message}{Environment.NewLine}"); }
            }
            return string.Empty;
        }

        async Task<List<NetOps.Relay.Protocol.SnmpWalkValue>> WalkIpAsync(
            FindMacDevice device,
            RelayProfile relay,
            SnmpProfile profile,
            string oid,
            string label,
            CancellationToken token)
        {
            try
            {
                var rows = await WalkWithSessionCacheAsync(device.Host, profile, oid, relay, token, device, label);
                device.MarkIpSnmpResponded();
                device.Append($"[SNMP] {label}: {rows.Count} row(s).{Environment.NewLine}");
                return rows;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                device.Append($"[SNMP] {label} failed: {ex.Message}{Environment.NewLine}");
                return new List<NetOps.Relay.Protocol.SnmpWalkValue>();
            }
        }

        async Task<List<NetOps.Relay.Protocol.SnmpWalkValue>> WalkWithSessionCacheAsync(
            string host,
            SnmpProfile profile,
            string oid,
            RelayProfile relay,
            CancellationToken token,
            FindMacDevice logDevice = null,
            string label = null)
        {
            var key = SnmpCacheKey(host, profile, oid, relay);
            if (reuseSnmpData && sessionSnmpCache.TryGetValue(key, out var cached))
            {
                Interlocked.Increment(ref searchCacheHits);
                if (logDevice != null) searchDeviceSnmpCacheHits.AddOrUpdate(logDevice.Key, 1, (_, count) => count + 1);
                return cached;
            }

            var rows = await SnmpTopologyDiscoveryService.WalkAsync(host, 161, profile, oid, relay, token);
            var snapshot = rows?.ToList() ?? new List<NetOps.Relay.Protocol.SnmpWalkValue>();
            if (reuseSnmpData) sessionSnmpCache[key] = snapshot;
            return snapshot;
        }

        static string SnmpCacheKey(string host, SnmpProfile profile, string oid, RelayProfile relay)
        {
            var profileKey = string.IsNullOrWhiteSpace(profile?.Id) ? profile?.Name ?? "default" : profile.Id;
            return string.Join("|", NetworkAddress.NormalizeHost(host), profileKey, relay?.Id ?? "Direct", oid);
        }

        List<NetOps.Relay.Protocol.SnmpWalkValue> RowsForMac(
            string host,
            SnmpProfile profile,
            string oid,
            RelayProfile relay,
            List<NetOps.Relay.Protocol.SnmpWalkValue> rows,
            string mac)
        {
            if (!reuseSnmpData)
                return rows.Where(row => OidEndsWithMac(row.Oid, oid, mac, out _)).ToList();

            var cacheKey = SnmpCacheKey(host, profile, oid, relay);
            var index = sessionSnmpMacIndexes.GetOrAdd(cacheKey, _ =>
            {
                var result = new Dictionary<string, List<NetOps.Relay.Protocol.SnmpWalkValue>>(StringComparer.OrdinalIgnoreCase);
                foreach (var row in rows)
                {
                    var suffix = OidSuffix(row.Oid, oid);
                    if (suffix.Length < 6 || suffix.TakeLast(6).Any(value => value is < 0 or > 255)) continue;
                    var rowMac = string.Concat(suffix.TakeLast(6).Select(value => value.ToString("X2")));
                    if (!result.TryGetValue(rowMac, out var matches)) result[rowMac] = matches = new List<NetOps.Relay.Protocol.SnmpWalkValue>();
                    matches.Add(row);
                }
                return result;
            });
            return index.TryGetValue(mac, out var matches) ? matches : new List<NetOps.Relay.Protocol.SnmpWalkValue>();
        }

        static bool SnmpIpEquals(string value, string expected)
        {
            var match = Regex.Match(value ?? string.Empty, @"(?<!\d)(?:\d{1,3}\.){3}\d{1,3}(?!\d)");
            if (string.Equals(match.Success ? match.Value : (value ?? string.Empty).Trim().Trim('"'), expected, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!IPAddress.TryParse(expected, out var expectedAddress)) return false;
            var expectedBytes = expectedAddress.GetAddressBytes();
            var hexBytes = Regex.Matches(value ?? string.Empty, @"(?i)(?:0x)?([0-9a-f]{2})(?=$|[^0-9a-f])")
                .Select(item => byte.Parse(item.Groups[1].Value, System.Globalization.NumberStyles.HexNumber))
                .ToArray();
            return hexBytes.Length == 4 && hexBytes.SequenceEqual(expectedBytes);
        }

        static bool TryMacFromOidInstance(string oid, string root, out string mac) =>
            TryMacFromInstanceNumbers(OidSuffix(oid, root), out mac);

        static bool TryMacFromInstanceKey(string instance, out string mac)
        {
            var numbers = (instance ?? string.Empty).Split('.', StringSplitOptions.RemoveEmptyEntries)
                .Select(value => int.TryParse(value, out var parsed) ? parsed : -1)
                .ToArray();
            return TryMacFromInstanceNumbers(numbers, out mac);
        }

        static bool TryMacFromInstanceNumbers(IReadOnlyList<int> numbers, out string mac)
        {
            mac = string.Empty;
            if (numbers == null || numbers.Count < 6) return false;
            var start = numbers.Count >= 7 && numbers[0] == 6 ? 1 : 0;
            if (start + 6 > numbers.Count || numbers.Skip(start).Take(6).Any(value => value is < 0 or > 255)) return false;
            mac = string.Concat(numbers.Skip(start).Take(6).Select(value => value.ToString("X2")));
            return mac.Length == 12;
        }

        static bool TryVlanFromNodeAliasClientInstance(string instance, out int vlan)
        {
            vlan = 0;
            var numbers = (instance ?? string.Empty).Split('.', StringSplitOptions.RemoveEmptyEntries)
                .Select(value => int.TryParse(value, out var parsed) ? parsed : -1)
                .ToArray();
            if (numbers.Length < 8) return false;
            var macStart = numbers[0] == 6 ? 1 : 0;
            if (macStart + 6 >= numbers.Length) return false;
            // The client-table index ends in the service VLAN. Do not scan all
            // index components: an I-SID or another numeric component must never
            // be mistaken for a VLAN when the actual VLAN is zero or unavailable.
            var indexedVlan = numbers[^1];
            if (indexedVlan is < 1 or > 4094) return false;
            vlan = indexedVlan;
            return true;
        }

        static long NodeAliasLearnedSortKey(string value)
        {
            var text = (value ?? string.Empty).Trim().Trim('"');
            if (DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var timestamp))
                return timestamp.UtcTicks;
            if (TryInteger(text, out var numeric)) return numeric;
            var digits = Regex.Replace(text, @"\D", string.Empty);
            return long.TryParse(digits, out var compact) ? compact : long.MinValue;
        }

        async Task<string> ResolveIpForMacOnLikelyLocationAsync(FindMacMatch likelyLocation, bool useRoute, CancellationToken token)
        {
            const string nodeAliasMac = "1.3.6.1.4.1.2272.1.234.1.1.2.1.1";
            const string nodeAliasIpv4 = "1.3.6.1.4.1.2272.1.234.1.1.2.1.14";
            const string nodeAliasLastLearned = "1.3.6.1.4.1.2272.1.234.1.1.2.1.12";
            const string nodeAliasProtocolMac = "1.3.6.1.4.1.2272.1.234.1.1.3.1.1";
            const string nodeAliasProtocolValue = "1.3.6.1.4.1.2272.1.234.1.1.3.1.6";
            const string nodeAliasProtocolLastLearned = "1.3.6.1.4.1.2272.1.234.1.1.3.1.7";
            const string nodeAliasDhcpMac = "1.3.6.1.4.1.2272.1.234.1.1.4.1.1";
            const string nodeAliasDhcpIpv4 = "1.3.6.1.4.1.2272.1.234.1.1.4.1.5";

            var device = likelyLocation.Source;
            if (device == null || (!IsFabricEngine(device.Session) && !IsSwitchEngine(device.Session))) return string.Empty;
            device.Append($"[NODEALIAS LOOKUP] Resolving client IP for {FormatMac(normalizedMac, ':')} on the most likely switch.{Environment.NewLine}");

            if (IsFabricEngine(device.Session))
            {
                var relay = useRoute ? RelayRouteResolver.Resolve(device.Session.Host, device.Session.FilePath) : null;
                var profiles = SnmpProfileSelection.ForTarget(SnmpProfileRepository.Load(), device.Session.SnmpProfileId);
                foreach (var profile in profiles)
                {
                    var candidates = new List<(string Ip, long Learned)>();

                    async Task AddCandidatesAsync(string ipRoot, string macRoot, string learnedRoot, string label)
                    {
                        var ipRows = await WalkIpAsync(device, relay, profile, ipRoot, label + " IPv4", token);
                        var macRows = ToInstanceStringMap(await WalkIpAsync(device, relay, profile, macRoot, label + " MAC", token), macRoot);
                        var learnedRows = string.IsNullOrWhiteSpace(learnedRoot)
                            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                            : ToInstanceStringMap(await WalkIpAsync(device, relay, profile, learnedRoot, label + " last learned", token), learnedRoot);
                        foreach (var row in ipRows)
                        {
                            var instance = OidInstanceKey(row.Oid, ipRoot);
                            var rowMac = string.Empty;
                            var hasMac = macRows.TryGetValue(instance, out var rawMac) && TryNormalizeSnmpMac(rawMac, out rowMac);
                            if (!hasMac) hasMac = TryMacFromOidInstance(row.Oid, ipRoot, out rowMac);
                            if (!hasMac || !string.Equals(rowMac, normalizedMac, StringComparison.OrdinalIgnoreCase)
                                || !TryParseSnmpIpv4(row.Value, out var ip)) continue;
                            var learned = learnedRows.TryGetValue(instance, out var learnedValue)
                                ? NodeAliasLearnedSortKey(learnedValue)
                                : long.MinValue;
                            candidates.Add((ip, learned));
                        }
                    }

                    await AddCandidatesAsync(nodeAliasIpv4, nodeAliasMac, nodeAliasLastLearned, "NodeAlias client");
                    await AddCandidatesAsync(nodeAliasProtocolValue, nodeAliasProtocolMac, nodeAliasProtocolLastLearned, "NodeAlias protocol");
                    await AddCandidatesAsync(nodeAliasDhcpIpv4, nodeAliasDhcpMac, null, "NodeAlias DHCP");
                    var best = candidates
                        .OrderByDescending(item => item.Learned)
                        .Select(item => item.Ip)
                        .FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(best))
                    {
                        device.Append($"[NODEALIAS LOOKUP] {FormatMac(normalizedMac, ':')} = {best} (newest usable entry).{Environment.NewLine}");
                        return best;
                    }
                    if (device.IpSnmpResponded)
                    {
                        device.Append($"[NODEALIAS LOOKUP] SNMP answered, but no usable IPv4 address was stored for this MAC. CLI fallback is not required.{Environment.NewLine}");
                        return string.Empty;
                    }
                }
            }

            try
            {
                var command = IsFabricEngine(device.Session)
                    ? "show nodealias client-info hostname"
                    : $"show nodealias mac {FormatMac(normalizedMac, ':')}";
                device.Append($"[NODEALIAS LOOKUP] SNMP was unavailable; trying CLI command: {command}{Environment.NewLine}");
                var output = await Task.Run(() => ExecuteCommandWithSessionCache(device, command, useRoute, token), token);
                var ips = output.Replace("\r\n", "\n").Split('\n')
                    .Where(line => LineContainsMac(line, normalizedMac))
                    .SelectMany(line => Regex.Matches(line, @"(?<!\d)(?:\d{1,3}\.){3}\d{1,3}(?!\d)").Select(match => match.Value))
                    .Where(ip => IPAddress.TryParse(ip, out var parsed)
                        && parsed.AddressFamily == AddressFamily.InterNetwork
                        && !IPAddress.Any.Equals(parsed))
                    .ToList();
                var best = ips.LastOrDefault();
                if (!string.IsNullOrWhiteSpace(best))
                {
                    device.Append($"[NODEALIAS LOOKUP] {FormatMac(normalizedMac, ':')} = {best}.{Environment.NewLine}");
                    return best;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                device.Append($"[NODEALIAS LOOKUP] Unavailable: {ex.Message}{Environment.NewLine}");
            }
            return string.Empty;
        }

        static bool TryParseSnmpIpv4(string value, out string ip)
        {
            ip = string.Empty;
            var match = Regex.Match(value ?? string.Empty, @"(?<!\d)(?:\d{1,3}\.){3}\d{1,3}(?!\d)");
            if (match.Success && IPAddress.TryParse(match.Value, out var parsed)
                && parsed.AddressFamily == AddressFamily.InterNetwork && !IPAddress.Any.Equals(parsed))
            {
                ip = parsed.ToString();
                return true;
            }
            var bytes = Regex.Matches(value ?? string.Empty, @"(?i)(?:0x)?([0-9a-f]{2})(?=$|[^0-9a-f])")
                .Select(item => byte.Parse(item.Groups[1].Value, System.Globalization.NumberStyles.HexNumber))
                .ToArray();
            if (bytes.Length != 4 || bytes.All(item => item == 0)) return false;
            ip = new IPAddress(bytes).ToString();
            return true;
        }

        static bool OidContainsIpv4Instance(string oid, string root, string ip)
        {
            if (!IPAddress.TryParse(ip, out var address)) return false;
            var suffix = OidSuffix(oid, root);
            var octets = address.GetAddressBytes().Select(value => (int)value).ToArray();
            return suffix.Length >= 4 && suffix.Skip(suffix.Length - 4).SequenceEqual(octets);
        }

        static bool TryNormalizeSnmpMac(string value, out string mac)
        {
            var prefixedBytes = Regex.Matches(value ?? string.Empty, @"(?i)0x([0-9a-f]{2})");
            if (prefixedBytes.Count == 6)
            {
                mac = string.Concat(prefixedBytes.Select(match => match.Groups[1].Value)).ToUpperInvariant();
                return true;
            }
            var formatted = Regex.Match(value ?? string.Empty, @"(?i)(?:[0-9a-f]{2}[:-]){5}[0-9a-f]{2}|[0-9a-f]{4}(?:\.[0-9a-f]{4}){2}");
            if (formatted.Success)
            {
                mac = NormalizeMac(formatted.Value);
                return mac.Length == 12;
            }
            mac = NormalizeMac(value);
            if (mac.Length > 12) mac = mac.Substring(mac.Length - 12);
            return mac.Length == 12;
        }

        static IReadOnlyList<FindMacMatch> ReconcileLikelyLocations(IReadOnlyList<FindMacMatch> matches)
        {
            var candidates = matches.Where(item => item.IsLikelyLocation).ToList();
            if (candidates.Count <= 1) return matches;

            static string CanonicalDevice(string value)
            {
                var name = (value ?? string.Empty).Trim().TrimEnd('.');
                var dot = name.IndexOf('.');
                return (dot > 0 ? name[..dot] : name).ToUpperInvariant();
            }

            static string ReferencedNeighbor(FindMacMatch item)
            {
                var reason = item.Reason ?? string.Empty;
                var lldp = Regex.Match(reason, @"(?i)^LLDP neighbor\s+(.+?)\s+on\s+.+$");
                if (lldp.Success) return lldp.Groups[1].Value.Trim();
                var cli = Regex.Match(reason, @"(?i)^Learned toward\s+(.+?)$");
                return cli.Success ? cli.Groups[1].Value.Trim() : null;
            }

            var graph = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in matches)
            {
                var source = CanonicalDevice(item.Device);
                var target = CanonicalDevice(ReferencedNeighbor(item));
                if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target) || source == target) continue;
                if (!graph.TryGetValue(source, out var targets)) graph[source] = targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                targets.Add(target);
            }

            (int ReachableSources, int LongestDistance) Reachability(string target)
            {
                var sourceCount = 0;
                var longest = 0;
                foreach (var source in graph.Keys)
                {
                    var queue = new Queue<(string Name, int Distance)>();
                    var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { source };
                    queue.Enqueue((source, 0));
                    var reached = false;
                    while (queue.Count > 0 && !reached)
                    {
                        var current = queue.Dequeue();
                        if (!graph.TryGetValue(current.Name, out var next)) continue;
                        foreach (var neighbor in next)
                        {
                            if (!visited.Add(neighbor)) continue;
                            var distance = current.Distance + 1;
                            if (string.Equals(neighbor, target, StringComparison.OrdinalIgnoreCase))
                            {
                                sourceCount++;
                                longest = Math.Max(longest, distance);
                                reached = true;
                                break;
                            }
                            queue.Enqueue((neighbor, distance));
                        }
                    }
                }
                return (sourceCount, longest);
            }

            int CandidateScore(FindMacMatch item)
            {
                var reachability = Reachability(CanonicalDevice(item.Device));
                var score = reachability.ReachableSources * 1000 + reachability.LongestDistance * 100;
                // For Find IP, NodeAlias identifies the actual learned client port.
                // ARP/neighbor data only proves which device routes the subnet and
                // must never outrank an available NodeAlias attachment point.
                if (item.HasNodeAliasEvidence) score += 100000;
                if (!string.IsNullOrWhiteSpace(item.AttachmentName)) score += 10000;
                if (IsAggregatePort(item.Port)) score -= 2000;
                if (int.TryParse(item.Port, out var numericPort) && numericPort >= 512) score -= 300;
                if (Regex.IsMatch(item.Port ?? string.Empty, @"(?i)(?:GigabitEthernet|Ethernet|Gi|Te|Fa)?\d+/\d+")) score += 40;
                if (Regex.IsMatch(item.Device ?? string.Empty, @"(?i)(?:ACCESS|ACCS|EDGE)")) score += 60;
                if (Regex.IsMatch(item.Device ?? string.Empty, @"(?i)(?:CORE|DIST(?:RIBUTION)?)")) score -= 60;
                return score;
            }

            var winner = candidates
                .OrderByDescending(CandidateScore)
                .ThenBy(item => item.Device, StringComparer.CurrentCultureIgnoreCase)
                .First();
            return matches.Select(item => !item.IsLikelyLocation || ReferenceEquals(item, winner)
                ? item
                : new FindMacMatch(
                    item.Device,
                    item.Host,
                    item.Vlan,
                    item.Port,
                    "Transit / uplink",
                    $"MAC also learned on {item.Port}; {winner.Device} is the more likely downstream attachment point",
                    item.RawLine,
                    false,
                    item.Source,
                    item.PeerPort,
                    item.AttachmentName,
                    item.AttachmentKind,
                    item.EndpointIp,
                    item.HasNodeAliasEvidence,
                    item.AttachmentIsSearchedEndpoint)).ToList();
        }

        static IReadOnlyList<FindMacMatch> OrderConnectionPath(IReadOnlyList<FindMacMatch> matches)
        {
            if (matches.Count <= 1) return matches;
            var location = matches.FirstOrDefault(item => item.IsLikelyLocation);
            if (location == null) return matches;

            static string CanonicalDevice(string value)
            {
                var name = (value ?? string.Empty).Trim().TrimEnd('.');
                var dot = name.IndexOf('.');
                return (dot > 0 ? name[..dot] : name).ToUpperInvariant();
            }

            static string ReferencedNeighbor(FindMacMatch item)
            {
                var reason = item.Reason ?? string.Empty;
                var lldp = Regex.Match(reason, @"(?i)^LLDP neighbor\s+(.+?)\s+on\s+.+$");
                if (lldp.Success) return lldp.Groups[1].Value.Trim();
                var cli = Regex.Match(reason, @"(?i)^Learned toward\s+(.+?)$");
                return cli.Success ? cli.Groups[1].Value.Trim() : null;
            }

            static int UplinkScore(FindMacMatch item)
            {
                var score = item.Reason?.StartsWith("LLDP neighbor ", StringComparison.OrdinalIgnoreCase) == true ? 100 : 0;
                if (!string.IsNullOrWhiteSpace(item.PeerPort)) score += 30;
                if (IsAggregatePort(item.Port)) score -= 20;
                return score;
            }

            var path = new List<FindMacMatch> { location };
            var used = new HashSet<FindMacMatch> { location };
            var current = CanonicalDevice(location.Device);
            while (!string.IsNullOrWhiteSpace(current))
            {
                var upstream = matches
                    .Where(item => !used.Contains(item)
                        && string.Equals(CanonicalDevice(ReferencedNeighbor(item)), current, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(UplinkScore)
                    .ThenBy(item => item.Device, StringComparer.CurrentCultureIgnoreCase)
                    .FirstOrDefault();
                if (upstream == null) break;
                path.Add(upstream);
                used.Add(upstream);
                current = CanonicalDevice(upstream.Device);
            }
            return path;
        }

        async Task<List<FindMacMatch>> SearchDeviceAsync(FindMacDevice device, bool useRoute, CancellationToken token)
        {
            device.Begin();
            device.Append($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] Find MAC {FormatMac(normalizedMac, ':')} on {device.Name} ({device.Host}){Environment.NewLine}");
            var relay = useRoute ? RelayRouteResolver.Resolve(device.Session.Host, device.Session.FilePath) : null;
            device.Append($"[ROUTE] {(relay == null ? "Direct connection" : "Relay " + relay.Name)}{Environment.NewLine}");
            IpNodeAliasEvidence resolvedNodeAliasEvidence = null;
            var hasResolvedNodeAliasEvidence = findIpMode
                && ipEvidence.TryGetValue(device.Key, out resolvedNodeAliasEvidence)
                && string.Equals(resolvedNodeAliasEvidence.Mac, normalizedMac, StringComparison.OrdinalIgnoreCase);
            List<FindMacMatch> results;
            try
            {
                results = await SearchDeviceWithSnmpAsync(device, useRoute, token);
                if (results.Any(item => item.IsLikelyLocation) && IsErsFamily(device.Session))
                {
                    device.Append($"[VERIFY] ERS forwarding entries can expose a physical trunk member through the standard bridge table. Verifying the attachment with the device CLI.{Environment.NewLine}");
                    try
                    {
                        var cliResults = await Task.Run(() => SearchDeviceWithCli(device, useRoute, token), token);
                        if (cliResults.Count > 0)
                        {
                            results = cliResults;
                            device.Append($"[VERIFY] CLI forwarding-table result replaced the ambiguous ERS bridge-port mapping.{Environment.NewLine}");
                        }
                        else device.Append($"[VERIFY] CLI returned no matching row; retaining the SNMP result.{Environment.NewLine}");
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        device.Append($"[VERIFY] CLI verification unavailable: {ex.Message}{Environment.NewLine}");
                    }
                }
                if (results.Count == 0 && hasResolvedNodeAliasEvidence)
                {
                    device.Append($"[SNMP] NodeAlias already resolved {searchedIp} to port {resolvedNodeAliasEvidence.Port}; CLI forwarding-table fallback is not required.{Environment.NewLine}");
                }
                else if (results.Count == 0)
                {
                    device.Append($"[FALLBACK] SNMP returned no MAC match; searching with the device CLI.{Environment.NewLine}");
                    try
                    {
                        results = await Task.Run(() => SearchDeviceWithCli(device, useRoute, token), token);
                        if (results.Count == 0) device.Append($"[FALLBACK] MAC not present in the CLI forwarding-table output either.{Environment.NewLine}");
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        device.Append($"[FALLBACK] CLI search unavailable: {ex.Message}{Environment.NewLine}");
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                device.Append($"[SNMP] Unavailable: {ex.Message}{Environment.NewLine}");
                device.Append($"[FALLBACK] Searching with the device CLI.{Environment.NewLine}");
                results = await Task.Run(() => SearchDeviceWithCli(device, useRoute, token), token);
            }
            if (hasResolvedNodeAliasEvidence)
            {
                var evidence = resolvedNodeAliasEvidence;
                var existing = results.FirstOrDefault(item => item.IsLikelyLocation && PortNamesEqual(item.Port, evidence.Port));
                var reason = $"NodeAlias learned {searchedIp}{(string.IsNullOrWhiteSpace(evidence.Hostname) ? string.Empty : " (" + evidence.Hostname + ")")} locally on {evidence.Port}";
                if (existing == null)
                {
                    results.Add(new FindMacMatch(device.Name, device.Host, evidence.Vlan, evidence.Port, "Most likely location", reason, reason, true, device, hasNodeAliasEvidence: true));
                    device.Append($"[NODEALIAS MATCH] VLAN {evidence.Vlan} | Port {evidence.Port} | Most likely location | {reason}{Environment.NewLine}");
                }
                else
                {
                    var index = results.IndexOf(existing);
                    results[index] = existing.WithNodeAliasEvidence(evidence.Vlan, reason);
                    device.Append($"[NODEALIAS MATCH] VLAN {evidence.Vlan} | Port {evidence.Port} | Most likely location | {reason}{Environment.NewLine}");
                }
            }
            if (searchDeviceSnmpCacheHits.TryGetValue(device.Key, out var cachedTables) && cachedTables > 0)
                device.Append($"[CACHE] Reused {cachedTables} indexed SNMP table(s) for this switch.{Environment.NewLine}");
            device.Complete(results.Count, results.Any(item => item.IsLikelyLocation));
            return results;
        }

        async Task<List<FindMacMatch>> SearchDeviceWithSnmpAsync(FindMacDevice device, bool useRoute, CancellationToken token)
        {
            const string qBridgeFdbPort = "1.3.6.1.2.1.17.7.1.2.2.1.2";
            const string qBridgeFdbId = "1.3.6.1.2.1.17.7.1.4.2.1.3";
            const string bridgeFdbPort = "1.3.6.1.2.1.17.4.3.1.2";
            const string bridgePortIfIndex = "1.3.6.1.2.1.17.1.4.1.2";
            const string ifName = "1.3.6.1.2.1.31.1.1.1.1";
            const string ifAlias = "1.3.6.1.2.1.31.1.1.1.18";
            const string ifDescr = "1.3.6.1.2.1.2.2.1.2";
            const string mltName = "1.3.6.1.4.1.2272.1.17.10.1.2";
            const string mltIfIndex = "1.3.6.1.4.1.2272.1.17.10.1.11";
            const string fabricExtendIfIndex = "1.3.6.1.4.1.2272.1.63.26.1.2";
            const string fabricExtendName = "1.3.6.1.4.1.2272.1.63.26.1.8";
            const string lldpLocalPortId = "1.0.8802.1.1.2.1.3.7.1.3";
            const string lldpLocalPortDesc = "1.0.8802.1.1.2.1.3.7.1.4";
            const string lldpRemoteChassisId = "1.0.8802.1.1.2.1.4.1.1.5";
            const string lldpRemotePortId = "1.0.8802.1.1.2.1.4.1.1.7";
            const string lldpRemotePortDesc = "1.0.8802.1.1.2.1.4.1.1.8";
            const string lldpRemoteSysName = "1.0.8802.1.1.2.1.4.1.1.9";
            const string lldpRemoteSysDesc = "1.0.8802.1.1.2.1.4.1.1.10";
            const string lldpRemoteSysCapSupported = "1.0.8802.1.1.2.1.4.1.1.11";
            const string lldpRemoteSysCapEnabled = "1.0.8802.1.1.2.1.4.1.1.12";
            const string tpFdbTable = "1.3.6.1.4.1.2272.1.14.20";
            const string tpFdbStatus = "1.3.6.1.4.1.2272.1.14.20.1.3";
            const string tpFdbPort = "1.3.6.1.4.1.2272.1.14.20.1.4";
            const string tpFdbCvid = "1.3.6.1.4.1.2272.1.14.20.1.9";
            const string isidFdbTable = "1.3.6.1.4.1.2272.1.14.23";
            const string isidFdbStatus = "1.3.6.1.4.1.2272.1.14.23.1.3";
            const string isidFdbPort = "1.3.6.1.4.1.2272.1.14.23.1.4";
            const string isidFdbRemoteSysName = "1.3.6.1.4.1.2272.1.14.23.1.8";
            const string isidFdbCvid = "1.3.6.1.4.1.2272.1.14.23.1.9";

            var profiles = SnmpProfileSelection.ForTarget(SnmpProfileRepository.Load(), device.Session.SnmpProfileId);
            if (profiles.Count == 0) throw new InvalidOperationException("No SNMP profile is assigned or enabled for discovery.");
            var relay = useRoute ? RelayRouteResolver.Resolve(device.Session.Host, device.Session.FilePath) : null;
            Exception lastError = null;
            foreach (var profile in profiles)
            {
                try
                {
                    device.Append($"[SNMP] Querying UDP 161 with profile {profile.Name}.{Environment.NewLine}");
                    device.Append($"[SNMP] Querying standard Bridge/Q-BRIDGE forwarding tables.{Environment.NewLine}");
                    var qRows = await SafeWalk(device, profile, qBridgeFdbPort, relay, token);
                    var legacyRows = await SafeWalk(device, profile, bridgeFdbPort, relay, token);
                    var qMatches = RowsForMac(device.Host, profile, qBridgeFdbPort, relay, qRows, normalizedMac);
                    var legacyMatches = RowsForMac(device.Host, profile, bridgeFdbPort, relay, legacyRows, normalizedMac);
                    device.Append($"[SNMP] Standard FDB rows: Q-BRIDGE={qRows.Count}, BRIDGE={legacyRows.Count}; MAC matches={qMatches.Count + legacyMatches.Count}.{Environment.NewLine}");
                    var matches = new List<(int PortIndex, int? FdbId, int? Vlan, bool DirectIfIndex, string RemoteName)>();
                    foreach (var row in qMatches)
                    {
                        if (TryInteger(row.Value, out var bridgePort) && OidEndsWithMac(row.Oid, qBridgeFdbPort, normalizedMac, out var prefix))
                            matches.Add((bridgePort, prefix.LastOrDefault(), null, false, null));
                    }
                    foreach (var row in legacyMatches)
                        if (TryInteger(row.Value, out var bridgePort)) matches.Add((bridgePort, null, null, false, null));

                    if (IsFabricEngine(device.Session))
                    {
                        // rcBridgeTpFdbAddress and rcBridgeIsidFdbAddress are INDEX objects on
                        // Fabric Engine and are not readable as standalone columns. Walk a
                        // readable column instead; its instance suffix still contains VLAN/I-SID
                        // followed by the six MAC octets.
                        device.Append($"[SNMP] Querying Fabric Engine local forwarding table {tpFdbTable}.{Environment.NewLine}");
                    var tpStatusRows = await SafeWalk(device, profile, tpFdbStatus, relay, token);
                        var matchingTpRows = RowsForMac(device.Host, profile, tpFdbStatus, relay, tpStatusRows, normalizedMac);
                        if (matchingTpRows.Count > 0)
                        {
                    var tpPorts = ToInstanceIntMap(await SafeWalk(device, profile, tpFdbPort, relay, token), tpFdbPort);
                    var tpVlans = ToInstanceIntMap(await SafeWalk(device, profile, tpFdbCvid, relay, token), tpFdbCvid);
                            foreach (var statusRow in matchingTpRows)
                            {
                                var instance = OidInstanceKey(statusRow.Oid, tpFdbStatus);
                                if (string.IsNullOrWhiteSpace(instance) || !tpPorts.TryGetValue(instance, out var ifIndex) || ifIndex <= 0) continue;
                                tpVlans.TryGetValue(instance, out var cvid);
                                var index = OidSuffix(statusRow.Oid, tpFdbStatus);
                                var indexedVlan = index.Length > 6 ? index[index.Length - 7] : 0;
                                var vlan = cvid > 0 ? cvid : indexedVlan;
                                matches.Add((ifIndex, null, vlan > 0 ? vlan : null, true, null));
                            }
                        }
                        device.Append($"[SNMP] Fabric Engine local FDB rows={tpStatusRows.Count}; MAC matches={matchingTpRows.Count}.{Environment.NewLine}");

                        device.Append($"[SNMP] Querying Fabric Engine I-SID forwarding table {isidFdbTable}.{Environment.NewLine}");
                    var isidStatusRows = await SafeWalk(device, profile, isidFdbStatus, relay, token);
                        var matchingIsidRows = RowsForMac(device.Host, profile, isidFdbStatus, relay, isidStatusRows, normalizedMac);
                        if (matchingIsidRows.Count > 0)
                        {
                    var isidPorts = ToInstanceIntMap(await SafeWalk(device, profile, isidFdbPort, relay, token), isidFdbPort);
                    var isidVlans = ToInstanceIntMap(await SafeWalk(device, profile, isidFdbCvid, relay, token), isidFdbCvid);
                    var isidRemoteNames = ToInstanceStringMap(await SafeWalk(device, profile, isidFdbRemoteSysName, relay, token), isidFdbRemoteSysName);
                            foreach (var addressRow in matchingIsidRows)
                            {
                                var instance = OidInstanceKey(addressRow.Oid, isidFdbStatus);
                                if (string.IsNullOrWhiteSpace(instance) || !isidPorts.TryGetValue(instance, out var ifIndex) || ifIndex <= 0) continue;
                                isidVlans.TryGetValue(instance, out var cvid);
                                isidRemoteNames.TryGetValue(instance, out var remoteName);
                                matches.Add((ifIndex, null, cvid > 0 ? cvid : null, true, remoteName));
                            }
                        }
                        device.Append($"[SNMP] Fabric Engine I-SID FDB rows={isidStatusRows.Count}; MAC matches={matchingIsidRows.Count}.{Environment.NewLine}");
                    }

                    if (matches.Count == 0)
                    {
                        device.Append($"[SNMP] MAC not present in the forwarding database.{Environment.NewLine}");
                        return new List<FindMacMatch>();
                    }

                    var bridgeMap = ToIntMap(await WalkWithSessionCacheAsync(device.Host, profile, bridgePortIfIndex, relay, token, device, "bridge port mapping"), bridgePortIfIndex);
                    var names = ToStringMap(await WalkWithSessionCacheAsync(device.Host, profile, ifName, relay, token, device, "interface names"), ifName);
                    var descriptions = ToStringMap(await SafeWalk(device, profile, ifDescr, relay, token), ifDescr);
                    var aliases = ToStringMap(await SafeWalk(device, profile, ifAlias, relay, token), ifAlias);
                    static bool IsReadableInterfaceName(string value) => !string.IsNullOrWhiteSpace(value)
                        && !Regex.IsMatch(value.Trim(), @"^(?:\d+|(?:noSuch|NULL).*)$", RegexOptions.IgnoreCase);
                    foreach (var description in descriptions)
                        if ((!names.TryGetValue(description.Key, out var current) || !IsReadableInterfaceName(current))
                            && IsReadableInterfaceName(description.Value))
                            names[description.Key] = description.Value.Trim();
                    foreach (var alias in aliases)
                        if ((!names.TryGetValue(alias.Key, out var current) || !IsReadableInterfaceName(current))
                            && IsReadableInterfaceName(alias.Value))
                            names[alias.Key] = alias.Value.Trim();
                    var logicalMltNames = ToInstanceStringMap(await SafeWalk(device, profile, mltName, relay, token), mltName);
                    var logicalMltIndexes = ToInstanceIntMap(await SafeWalk(device, profile, mltIfIndex, relay, token), mltIfIndex);
                    var resolvedMltInterfaces = 0;
                    foreach (var logicalMlt in logicalMltIndexes)
                    {
                        if (logicalMlt.Value <= 0) continue;
                        logicalMltNames.TryGetValue(logicalMlt.Key, out var configuredName);
                        var rowId = logicalMlt.Key.Split('.').LastOrDefault() ?? logicalMlt.Key;
                        var label = string.IsNullOrWhiteSpace(configuredName)
                            ? $"MLT {rowId}"
                            : Regex.IsMatch(configuredName, @"(?i)\bS?MLT\b")
                                ? configuredName.Trim()
                                : $"MLT {rowId} ({configuredName.Trim()})";
                        names[logicalMlt.Value] = label;
                        resolvedMltInterfaces++;
                    }
                    if (resolvedMltInterfaces > 0)
                        device.Append($"[SNMP] Resolved {resolvedMltInterfaces} Fabric Engine MLT/SMLT logical interface name(s).{Environment.NewLine}");
                    var logicalFabricExtendNames = ToInstanceStringMap(await SafeWalk(device, profile, fabricExtendName, relay, token), fabricExtendName);
                    var logicalFabricExtendIndexes = ToInstanceIntMap(await SafeWalk(device, profile, fabricExtendIfIndex, relay, token), fabricExtendIfIndex);
                    var resolvedFabricExtendInterfaces = 0;
                    foreach (var logicalInterface in logicalFabricExtendIndexes)
                    {
                        if (logicalInterface.Value <= 0) continue;
                        logicalFabricExtendNames.TryGetValue(logicalInterface.Key, out var configuredName);
                        var rowId = logicalInterface.Key.Split('.').LastOrDefault() ?? logicalInterface.Key;
                        names[logicalInterface.Value] = IsReadableInterfaceName(configuredName)
                            ? configuredName.Trim()
                            : $"Fabric Extend {rowId}";
                        resolvedFabricExtendInterfaces++;
                    }
                    if (resolvedFabricExtendInterfaces > 0)
                        device.Append($"[SNMP] Resolved {resolvedFabricExtendInterfaces} Fabric Extend logical interface name(s).{Environment.NewLine}");
                    var fdbToVlan = (await SafeWalk(device, profile, qBridgeFdbId, relay, token))
                        .Select(row => (Row: row, Vlan: LastOidNumber(row.Oid, qBridgeFdbId)))
                        .Where(item => item.Vlan.HasValue && TryInteger(item.Row.Value, out _))
                        .GroupBy(item => ParseInteger(item.Row.Value))
                        .ToDictionary(group => group.Key, group => group.First().Vlan.Value);
                    var lldpIds = ToStringMap(await SafeWalk(device, profile, lldpLocalPortId, relay, token), lldpLocalPortId);
                    var lldpDesc = ToStringMap(await SafeWalk(device, profile, lldpLocalPortDesc, relay, token), lldpLocalPortDesc);
                    var remoteNames = await SafeWalk(device, profile, lldpRemoteSysName, relay, token);
                    var remoteChassisIds = ToInstanceStringMap(await SafeWalk(device, profile, lldpRemoteChassisId, relay, token), lldpRemoteChassisId);
                    var remotePortIds = ToInstanceStringMap(await SafeWalk(device, profile, lldpRemotePortId, relay, token), lldpRemotePortId);
                    var remotePortDescriptions = ToInstanceStringMap(await SafeWalk(device, profile, lldpRemotePortDesc, relay, token), lldpRemotePortDesc);
                    var remoteSystemDescriptions = ToInstanceStringMap(await SafeWalk(device, profile, lldpRemoteSysDesc, relay, token), lldpRemoteSysDesc);
                    var remoteCapabilitiesSupported = ToInstanceStringMap(await SafeWalk(device, profile, lldpRemoteSysCapSupported, relay, token), lldpRemoteSysCapSupported);
                    var remoteCapabilitiesEnabled = ToInstanceStringMap(await SafeWalk(device, profile, lldpRemoteSysCapEnabled, relay, token), lldpRemoteSysCapEnabled);

                    var results = new List<FindMacMatch>();
                    foreach (var match in matches.Distinct())
                    {
                        var ifIndex = match.DirectIfIndex
                            ? match.PortIndex
                            : bridgeMap.TryGetValue(match.PortIndex, out var mapped) ? mapped : match.PortIndex;
                        var port = names.TryGetValue(ifIndex, out var resolvedName) && IsReadableInterfaceName(resolvedName)
                            ? resolvedName.Trim()
                            : IsFabricEngine(device.Session) ? $"Internal ID {ifIndex}" : ifIndex.ToString();
                        var localLldpNumber = lldpIds.Concat(lldpDesc)
                            .Where(pair => PortNamesEqual(pair.Value, port))
                            .Select(pair => (int?)pair.Key).FirstOrDefault();
                        var remoteRow = localLldpNumber.HasValue
                            ? remoteNames.FirstOrDefault(row => LldpRemoteUsesLocalPort(row.Oid, lldpRemoteSysName, localLldpNumber.Value))
                            : null;
                        var lldpNeighbor = remoteRow?.Value?.Trim();
                        string peerPort = null;
                        string remoteDescription = null;
                        string remoteSupported = null;
                        string remoteEnabled = null;
                        string remoteChassisId = null;
                        string remotePortIdentity = null;
                        if (remoteRow != null)
                        {
                            var remoteInstance = OidInstanceKey(remoteRow.Oid, lldpRemoteSysName);
                            remoteChassisIds.TryGetValue(remoteInstance, out remoteChassisId);
                            remotePortIds.TryGetValue(remoteInstance, out remotePortIdentity);
                            peerPort = remotePortIdentity;
                            if (string.IsNullOrWhiteSpace(peerPort))
                                remotePortDescriptions.TryGetValue(remoteInstance, out peerPort);
                            peerPort = NormalizePort(peerPort);
                            if (peerPort == "—") peerPort = null;
                            remoteSystemDescriptions.TryGetValue(remoteInstance, out remoteDescription);
                            remoteCapabilitiesSupported.TryGetValue(remoteInstance, out remoteSupported);
                            remoteCapabilitiesEnabled.TryGetValue(remoteInstance, out remoteEnabled);
                        }
                        var neighbor = !string.IsNullOrWhiteSpace(match.RemoteName) ? match.RemoteName.Trim() : lldpNeighbor;
                        var aggregate = IsAggregatePort(port);
                        var switchNeighbor = IsSearchSwitchNeighbor(device, neighbor)
                            || IsLldpNetworkDevice(neighbor, remoteDescription, remoteSupported, remoteEnabled);
                        var transit = aggregate || switchNeighbor;
                        var vlan = match.Vlan.HasValue && match.Vlan.Value > 0
                            ? match.Vlan.Value.ToString()
                            : match.FdbId.HasValue && fdbToVlan.TryGetValue(match.FdbId.Value, out var resolvedVlan)
                                ? resolvedVlan.ToString()
                                : "—";
                        var result = transit ? "Transit / uplink" : "Most likely location";
                        var reason = switchNeighbor
                            ? $"LLDP neighbor {neighbor} on {port}"
                            : !string.IsNullOrWhiteSpace(neighbor)
                                ? $"MAC learned toward endpoint {neighbor} on {port}"
                            : aggregate ? $"Aggregated port {port}" : $"MAC learned locally on {port}";
                        var detail = $"[MATCH] VLAN {vlan} | Port {port} | {result} | {reason}";
                        device.Append(detail + Environment.NewLine);
                        var attachmentName = !switchNeighbor && !string.IsNullOrWhiteSpace(neighbor) ? neighbor.Trim() : null;
                        var attachmentKind = attachmentName == null
                            ? null
                            : ClassifyLldpAttachment(attachmentName, remoteDescription, remoteSupported, remoteEnabled);
                        var attachmentIsSearchedEndpoint = attachmentName != null
                            && new[] { remoteChassisId, remotePortIdentity }
                                .Any(value => TryNormalizeSnmpMac(value, out var identityMac)
                                    && string.Equals(identityMac, normalizedMac, StringComparison.OrdinalIgnoreCase));
                        results.Add(new FindMacMatch(device.Name, device.Host, vlan, port, result, reason, detail, !transit, device, peerPort, attachmentName, attachmentKind,
                            attachmentIsSearchedEndpoint: attachmentIsSearchedEndpoint));
                    }
                    return results
                        .GroupBy(item => item.Port.Trim(), StringComparer.OrdinalIgnoreCase)
                        .Select(group => group
                            .OrderByDescending(item => item.IsLikelyLocation)
                            .ThenByDescending(item => !string.IsNullOrWhiteSpace(item.Vlan) && item.Vlan != "—")
                            .First())
                        .ToList();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    lastError = ex;
                    device.Append($"[SNMP] Profile {profile.Name} failed: {ex.Message}{Environment.NewLine}");
                }
            }
            throw lastError ?? new InvalidOperationException("The SNMP query failed.");
        }

        List<FindMacMatch> SearchDeviceWithCli(FindMacDevice device, bool useRoute, CancellationToken token)
        {
            var command = CommandFor(device.Session);
            device.Append("[SEND] " + command + Environment.NewLine);
            var wasCached = reuseSnmpData && sessionCliCache.ContainsKey(CliCacheKey(device.Session, command, useRoute));
            var output = ExecuteCommandWithSessionCache(device, command, useRoute, token);
            var matchingLines = CliLinesForMac(device.Session, command, useRoute, output, normalizedMac);
            if (wasCached)
                device.Append(matchingLines.Count == 0
                    ? $"[CACHE RESULT] MAC not present in the cached CLI table.{Environment.NewLine}"
                    : "[CACHE RESULT] " + string.Join(Environment.NewLine + "[CACHE RESULT] ", matchingLines) + Environment.NewLine);
            else
                device.Append(output + (output.EndsWith(Environment.NewLine, StringComparison.Ordinal) ? string.Empty : Environment.NewLine));
            return matchingLines
                .Select(line => ParseMatch(device, line)).ToList();
        }

        string ExecuteCommandWithSessionCache(FindMacDevice device, string command, bool useRoute, CancellationToken token)
        {
            var session = device.Session;
            var key = CliCacheKey(session, command, useRoute);
            if (reuseSnmpData && sessionCliCache.TryGetValue(key, out var cached))
            {
                Interlocked.Increment(ref searchCliCacheHits);
                device.Append($"[CACHE] Reusing CLI fallback output for '{command}'.{Environment.NewLine}");
                return cached;
            }

            var output = ExecuteCommand(session, command, useRoute, token);
            if (reuseSnmpData) sessionCliCache[key] = output ?? string.Empty;
            return output ?? string.Empty;
        }

        static string CliCacheKey(SessionNode session, string command, bool useRoute) => string.Join("|",
            NetworkAddress.NormalizeHost(session.Host),
            session.Port,
            session.Protocol,
            useRoute ? session.FilePath ?? "ConfiguredRoute" : "Direct",
            (command ?? string.Empty).Trim());

        List<string> CliLinesForMac(SessionNode session, string command, bool useRoute, string output, string mac)
        {
            if (!reuseSnmpData)
                return (output ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
                    .Where(line => LineContainsMac(line, mac)).ToList();

            var cacheKey = CliCacheKey(session, command, useRoute);
            var index = sessionCliMacIndexes.GetOrAdd(cacheKey, _ =>
            {
                var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in (output ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                {
                    foreach (Match match in Regex.Matches(line, MacTokenPattern))
                    {
                        var rowMac = NormalizeMac(match.Value);
                        if (rowMac.Length != 12) continue;
                        if (!result.TryGetValue(rowMac, out var matches)) result[rowMac] = matches = new List<string>();
                        matches.Add(line);
                    }
                }
                return result;
            });
            return index.TryGetValue(mac, out var lines) ? lines : new List<string>();
        }

        async Task<List<NetOps.Relay.Protocol.SnmpWalkValue>> SafeWalk(FindMacDevice device, SnmpProfile profile, string oid, RelayProfile relay, CancellationToken token)
        {
            try { return await WalkWithSessionCacheAsync(device.Host, profile, oid, relay, token, device); }
            catch (OperationCanceledException) { throw; }
            catch { return new List<NetOps.Relay.Protocol.SnmpWalkValue>(); }
        }

        static Dictionary<int, int> ToIntMap(IEnumerable<NetOps.Relay.Protocol.SnmpWalkValue> rows, string root) =>
            rows.Select(row => (Index: LastOidNumber(row.Oid, root), Value: TryInteger(row.Value, out var value) ? (int?)value : null))
                .Where(item => item.Index.HasValue && item.Value.HasValue)
                .GroupBy(item => item.Index.Value)
                .ToDictionary(group => group.Key, group => group.First().Value.Value);

        static Dictionary<int, string> ToStringMap(IEnumerable<NetOps.Relay.Protocol.SnmpWalkValue> rows, string root) =>
            rows.Select(row => (Index: LastOidNumber(row.Oid, root), row.Value))
                .Where(item => item.Index.HasValue && !string.IsNullOrWhiteSpace(item.Value))
                .GroupBy(item => item.Index.Value)
                .ToDictionary(group => group.Key, group => group.First().Value);

        static Dictionary<string, int> ToInstanceIntMap(IEnumerable<NetOps.Relay.Protocol.SnmpWalkValue> rows, string root) =>
            rows.Where(row => IsOidBelow(row.Oid, root) && TryInteger(row.Value, out _))
                .Select(row => (Instance: OidInstanceKey(row.Oid, root), Value: ParseInteger(row.Value)))
                .Where(item => !string.IsNullOrWhiteSpace(item.Instance))
                .GroupBy(item => item.Instance, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First().Value, StringComparer.Ordinal);

        static Dictionary<string, string> ToInstanceStringMap(IEnumerable<NetOps.Relay.Protocol.SnmpWalkValue> rows, string root) =>
            rows.Where(row => IsOidBelow(row.Oid, root) && !string.IsNullOrWhiteSpace(row.Value))
                .Select(row => (Instance: OidInstanceKey(row.Oid, root), row.Value))
                .Where(item => !string.IsNullOrWhiteSpace(item.Instance))
                .GroupBy(item => item.Instance, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First().Value, StringComparer.Ordinal);

        static bool IsOidBelow(string oid, string root)
        {
            var normalized = (oid ?? string.Empty).Trim().TrimStart('.');
            var normalizedRoot = (root ?? string.Empty).Trim().TrimStart('.');
            return normalized.StartsWith(normalizedRoot + ".", StringComparison.Ordinal);
        }

        static string OidInstanceKey(string oid, string root) => string.Join(".", OidSuffix(oid, root));

        static int? LastOidNumber(string oid, string root)
        {
            var suffix = OidSuffix(oid, root);
            return suffix.Length > 0 && int.TryParse(suffix[^1].ToString(), out var value) ? value : null;
        }

        static bool OidEndsWithMac(string oid, string root, string mac, out int[] prefix)
        {
            prefix = Array.Empty<int>();
            var suffix = OidSuffix(oid, root);
            if (suffix.Length < 6 || mac.Length != 12) return false;
            var expected = Enumerable.Range(0, 6).Select(index => Convert.ToInt32(mac.Substring(index * 2, 2), 16)).ToArray();
            if (!suffix.TakeLast(6).SequenceEqual(expected)) return false;
            prefix = suffix.Take(suffix.Length - 6).ToArray();
            return true;
        }

        static int[] OidSuffix(string oid, string root)
        {
            var normalized = (oid ?? string.Empty).Trim().TrimStart('.');
            var normalizedRoot = (root ?? string.Empty).Trim().TrimStart('.');
            if (!normalized.StartsWith(normalizedRoot + ".", StringComparison.Ordinal)) return Array.Empty<int>();
            return normalized[(normalizedRoot.Length + 1)..].Split('.')
                .Select(value => int.TryParse(value, out var parsed) ? (int?)parsed : null)
                .Where(value => value.HasValue).Select(value => value.Value).ToArray();
        }

        static bool TryInteger(string value, out int result)
        {
            var match = Regex.Match(value ?? string.Empty, @"-?\d+");
            return int.TryParse(match.Value, out result);
        }

        static int ParseInteger(string value) => TryInteger(value, out var parsed) ? parsed : 0;

        static bool PortNamesEqual(string left, string right)
        {
            static string Canonical(string value) => Regex.Replace(value ?? string.Empty, @"(?i)^(?:port-|port\s+|ethernet\s*)", string.Empty).Trim();
            return string.Equals(Canonical(left), Canonical(right), StringComparison.OrdinalIgnoreCase);
        }

        bool IsSearchSwitchNeighbor(FindMacDevice current, string neighbor)
        {
            if (string.IsNullOrWhiteSpace(neighbor)) return false;
            static string Canonical(string value) => (value ?? string.Empty).Trim().TrimEnd('.').Split('.')[0];
            var candidate = Canonical(neighbor);
            return Devices.Any(device => !ReferenceEquals(device, current)
                && string.Equals(Canonical(device.Name), candidate, StringComparison.OrdinalIgnoreCase));
        }

        static bool IsLldpNetworkDevice(string name, string description, string supportedCapabilities, string enabledCapabilities)
        {
            if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(description)
                && string.IsNullOrWhiteSpace(supportedCapabilities) && string.IsNullOrWhiteSpace(enabledCapabilities))
                return false;

            // Wireless APs and real endpoints can advertise bridging capabilities as well.
            // Keep their dedicated endpoint classification before evaluating bridge/router evidence.
            var attachmentKind = ClassifyLldpAttachment(name, description, supportedCapabilities, enabledCapabilities);
            if (attachmentKind is "AccessPoint" or "Server" or "Phone") return false;

            var identity = string.Join(" ", name ?? string.Empty, description ?? string.Empty).ToUpperInvariant();
            if (Regex.IsMatch(identity,
                @"(?:^|[-_.\s])(?:SW|SWITCH|CORE|DIST|DISTRIBUTION|ACCS|ACCESS|EDGE)(?:[-_.\s]|$)|\b(?:FABRIC\s*ENGINE|VOSS|SWITCH\s*ENGINE|EXOS|VSP[- ]?\d|ERS[- ]?\d|ROUTER|NETWORK\s+SWITCH)\b"))
                return true;

            var capabilities = string.Join(" ", supportedCapabilities ?? string.Empty, enabledCapabilities ?? string.Empty);
            if (Regex.IsMatch(capabilities, @"(?i)\b(?:bridge|router)\b")) return true;

            // LLDP-MIB capability bit strings are commonly rendered as hex bytes.
            // In the first octet, 0x20 is Bridge and 0x08 is Router.
            var firstHexByte = Regex.Match(capabilities, @"(?i)(?:0x)?([0-9a-f]{2})(?:[\s:-]|$)");
            return firstHexByte.Success
                && byte.TryParse(firstHexByte.Groups[1].Value, System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out var capabilityByte)
                && (capabilityByte & 0x28) != 0;
        }

        static string ClassifyLldpAttachment(string name, string description, string supportedCapabilities, string enabledCapabilities)
        {
            var evidence = string.Join(" ", name ?? string.Empty, description ?? string.Empty,
                supportedCapabilities ?? string.Empty, enabledCapabilities ?? string.Empty).ToUpperInvariant();
            if (Regex.IsMatch(evidence, @"\b(?:WIRELESS|WLAN)\s*(?:ACCESS\s*)?POINT\b|\bACCESS\s*POINT\b|\bWAP[-_ ]?\d|(?:^|[^A-Z0-9])AP[-_]\w"))
                return "AccessPoint";
            if (Regex.IsMatch(evidence, @"\b(?:SERVER|NIC|NETWORK\s+ADAPTER|ETHERNET\s+ADAPTER|SFP\d*\s+ADAPTER|OCP\d*|BCM\d+|PROLIANT|POWEREDGE|VMWARE|ESXI|HYPER[- ]?V)\b"))
                return "Server";
            if (Regex.IsMatch(evidence, @"\b(?:TELEPHONE|PHONE|VOIP)\b"))
                return "Phone";
            return "Endpoint";
        }

        static bool LldpRemoteUsesLocalPort(string oid, string root, int localPort)
        {
            var suffix = OidSuffix(oid, root);
            return suffix.Length >= 3 && suffix[^2] == localPort;
        }

        static string CommandFor(SessionNode session)
        {
            var identity = ((session.SwitchType ?? string.Empty) + " " + (session.SoftwareVersion ?? string.Empty)).ToUpperInvariant();
            if (IsFabricEngine(session)) return "show vlan mac-address-entry";
            if (IsErsFamily(session)) return "show mac-address-table";
            if (ContainsAny(identity, "SWITCHENGINE", "SWITCH ENGINE", "EXOS", "SUMMIT")) return "show fdb";
            if (ContainsAny(identity, "ARUBA", "PROCURVE", "HP ", "HPE ")) return "show mac-address";
            if (ContainsAny(identity, "COMWARE")) return "display mac-address";
            return "show mac address-table";
        }

        static bool IsFabricEngine(SessionNode session)
        {
            var identity = ((session?.SwitchType ?? string.Empty) + " " + (session?.SoftwareVersion ?? string.Empty)).ToUpperInvariant();
            return ContainsAny(identity, "FABRICENGINE", "FABRIC ENGINE", "VOSS", "VSP-");
        }

        static bool IsSwitchEngine(SessionNode session)
        {
            var identity = ((session?.SwitchType ?? string.Empty) + " " + (session?.SoftwareVersion ?? string.Empty)).ToUpperInvariant();
            return ContainsAny(identity, "SWITCHENGINE", "SWITCH ENGINE", "EXOS", "SUMMIT");
        }

        static bool IsErsFamily(SessionNode session)
        {
            var identity = ((session?.SwitchType ?? string.Empty) + " " + (session?.SoftwareVersion ?? string.Empty)).ToUpperInvariant();
            return Regex.IsMatch(identity, @"(?:^|[^A-Z0-9])ERS[- ]?\d", RegexOptions.CultureInvariant)
                || ContainsAny(identity, "ERS 4", "ERS-4", "ERS 5", "ERS-5", "BAYSTACK");
        }

        static bool IsAggregatePort(string port) => Regex.IsMatch(port ?? string.Empty,
            @"(?i)^(?:S?MLT|LAG|Trk|Trunk|Po|Port-channel)\s*:?[ ]*\d+");

        FindMacMatch ParseMatch(FindMacDevice device, string line)
        {
            var compact = Regex.Replace(line.Trim(), @"\s+", " ");
            var macMatch = Regex.Match(compact, MacTokenPattern);
            var vlanSource = macMatch.Success ? compact[(macMatch.Index + macMatch.Length)..] : compact;
            var vlan = Regex.Match(vlanSource, @"^\s*(\d{1,4})\b").Groups[1].Value;
            var candidates = Regex.Matches(compact, @"(?ix)(?<![\w-])(?:u:|Port-)?\d+(?:/\d+){1,2}(?![\w/])|\b(?:Eth|Ethernet|Gi|GigabitEthernet|Te|TenGigabitEthernet|Fa|FastEthernet)\s*\d[\w/.-]*|\b(?:S?MLT|LAG|Trk|Trunk|Po|Port-channel)\s*:?\s*\d+\b")
                .Select(match => match.Value).ToList();
            var port = NormalizePort(candidates.LastOrDefault());
            var trunk = IsAggregatePort(port) || Regex.IsMatch(compact, @"(?i)\b(trunk|uplink|lag|mlt)\b");
            var neighbor = FindKnownNeighbor(device.Session, Regex.Replace(compact, MacTokenPattern, " "));
            var isTransit = trunk || neighbor != null;
            var result = isTransit ? "Transit / uplink" : "Most likely location";
            var reason = neighbor != null
                ? $"Learned toward {neighbor.Name}"
                : trunk
                    ? "Learned on an aggregated or trunk port"
                    : $"Learned locally on {port}";
            return new FindMacMatch(device.Name, device.Host, string.IsNullOrWhiteSpace(vlan) ? "—" : vlan, port, result, reason, compact, !isTransit, device);
        }

        SessionNode FindKnownNeighbor(SessionNode current, string line)
        {
            return availableSessions
                .Where(item => !ReferenceEquals(item, current) && !string.IsNullOrWhiteSpace(item.Name))
                .OrderByDescending(item => item.Name.Length)
                .FirstOrDefault(item => Regex.IsMatch(line, @"(?<![\w.-])" + Regex.Escape(item.Name) + @"(?![\w.-])", RegexOptions.IgnoreCase));
        }

        static string NormalizePort(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "—";
            var normalized = Regex.Replace(value.Trim(), @"(?i)^(?:u:|Port-)", string.Empty);
            return Regex.Replace(normalized, @"(?i)^(Trunk|Trk|S?MLT|LAG|Port-channel)\s*:\s*(\d+)$", "$1 $2");
        }

        string ExecuteCommand(SessionNode session, string command, bool useRoute, CancellationToken token)
        {
            var credentials = SessionCredentialResolver.Resolve(session) ?? throw new InvalidOperationException("No usable credentials were found for this session.");
            var targetPort = session.Port is >= 1 and <= 65535 ? session.Port : session.Protocol == 0 ? 23 : 22;
            var endpointHost = session.Host;
            var endpointPort = targetPort;
            if (useRoute)
            {
                var routed = RelayTcpBridge.ResolveAsync(session.Host, targetPort, session.FilePath, token).GetAwaiter().GetResult();
                endpointHost = routed.Host;
                endpointPort = routed.Port;
            }
            if (session.Protocol == 0) return ExecuteTelnet(endpointHost, endpointPort, credentials.User, credentials.Password ?? string.Empty, command, token);
            var connection = new PasswordConnectionInfo(endpointHost, endpointPort, credentials.User, credentials.Password ?? string.Empty) { Timeout = TimeSpan.FromSeconds(25) };
            using var ssh = new SshClient(connection);
            using var abort = token.Register(() => { try { ssh.Dispose(); } catch { } });
            ssh.Connect();
            using var shell = ssh.CreateShellStream("netops-find-mac", 180, 60, 2000, 1200, 65536);
            ReadSsh(shell, TimeSpan.FromSeconds(4), token);
            shell.WriteLine(command); shell.Flush();
            var result = ReadSsh(shell, TimeSpan.FromMinutes(3), token);
            try { ssh.Disconnect(); } catch { }
            return CleanOutput(result);
        }

        static string ExecuteTelnet(string host, int port, string user, string password, string command, CancellationToken token)
        {
            using var client = new TcpClient();
            client.ConnectAsync(host, port, token).AsTask().Wait(token);
            using var stream = client.GetStream();
            var greeting = ReadTelnet(stream, TimeSpan.FromSeconds(5), token);
            if (Regex.IsMatch(greeting, @"(?i)(login|user\s*name|username)\s*[:>]\s*$")) { WriteLine(stream, user); greeting = ReadTelnet(stream, TimeSpan.FromSeconds(4), token); }
            if (Regex.IsMatch(greeting, @"(?i)password\s*[:>]\s*$")) { WriteLine(stream, password); ReadTelnet(stream, TimeSpan.FromSeconds(5), token); }
            WriteLine(stream, command);
            return CleanOutput(ReadTelnet(stream, TimeSpan.FromMinutes(3), token));
        }

        static string ReadSsh(ShellStream shell, TimeSpan maximum, CancellationToken token)
        {
            var result = new StringBuilder(); var watch = Stopwatch.StartNew(); var quiet = Stopwatch.StartNew(); var received = false;
            while (watch.Elapsed < maximum)
            {
                token.ThrowIfCancellationRequested();
                if (shell.DataAvailable)
                {
                    var chunk = shell.Read(); if (string.IsNullOrEmpty(chunk)) continue;
                    result.Append(chunk); received = true; quiet.Restart();
                    if (IsPager(result)) { shell.Write(" "); shell.Flush(); quiet.Restart(); }
                }
                else { if (received && quiet.ElapsedMilliseconds >= 1000) break; Thread.Sleep(40); }
            }
            return result.ToString();
        }

        static string ReadTelnet(NetworkStream stream, TimeSpan maximum, CancellationToken token)
        {
            var result = new StringBuilder(); var buffer = new byte[8192]; var watch = Stopwatch.StartNew(); var quiet = Stopwatch.StartNew(); var received = false;
            while (watch.Elapsed < maximum)
            {
                token.ThrowIfCancellationRequested();
                if (stream.DataAvailable)
                {
                    var count = stream.Read(buffer, 0, buffer.Length); if (count <= 0) break;
                    result.Append(Encoding.UTF8.GetString(buffer, 0, count)); received = true; quiet.Restart();
                    if (IsPager(result)) { stream.WriteByte(32); stream.Flush(); quiet.Restart(); }
                }
                else { if (received && quiet.ElapsedMilliseconds >= 1000) break; Thread.Sleep(40); }
            }
            return result.ToString();
        }

        static void WriteLine(NetworkStream stream, string value)
        {
            var bytes = Encoding.UTF8.GetBytes((value ?? string.Empty) + "\r\n"); stream.Write(bytes, 0, bytes.Length); stream.Flush();
        }

        static bool IsPager(StringBuilder value)
        {
            var tail = value.Length < 512 ? value.ToString() : value.ToString(value.Length - 512, 512);
            tail = Regex.Replace(tail, @"\x1B\[[0-?]*[ -/]*[@-~]", string.Empty).TrimEnd();
            return Regex.IsMatch(tail, @"(?i)(--\s*more\s*--.*|next\s+page\s*:\s*space.*|press\s+(?:any\s+key|space)\s+to\s+continue.*)$");
        }

        static string CleanOutput(string value)
        {
            value = Regex.Replace(value ?? string.Empty, @"\x1B\[[0-?]*[ -/]*[@-~]", string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
            value = Regex.Replace(value, @"(?im)^.*?(--\s*more\s*--.*|next\s+page\s*:\s*space.*|press\s+(?:any\s+key|space)\s+to\s+continue.*)$", string.Empty);
            return value.Replace("\n", Environment.NewLine);
        }

        static bool LineContainsMac(string line, string expected)
        {
            foreach (Match match in Regex.Matches(line ?? string.Empty, MacTokenPattern))
                if (NormalizeMac(match.Value) == expected) return true;
            return false;
        }

        static string NormalizeMac(string value) => new string((value ?? string.Empty).Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
        static string FormatMac(string value, char separator) => value.Length == 12 ? string.Join(separator, Enumerable.Range(0, 6).Select(index => value.Substring(index * 2, 2))) : value;
        string SearchDisplay() => findIpMode && !string.IsNullOrWhiteSpace(searchedIp) ? searchedIp : FormatMac(normalizedMac);

        void SetOverallStatus(string value)
        {
            overallStatus = value ?? string.Empty;
            RenderOverallStatus();
        }

        void RenderOverallStatus()
        {
            if (OverallStatusText == null) return;
            var showElapsed = running || searchElapsed.Elapsed > TimeSpan.Zero;
            var elapsed = searchElapsed.Elapsed.ToString(@"hh\:mm\:ss");
            OverallStatusText.Text = showElapsed
                ? $"{overallStatus} · Elapsed {elapsed}"
                : overallStatus;
        }

        void Stop_Click(object sender, RoutedEventArgs e) { StopButton.IsEnabled = false; SetOverallStatus("Stopping search…"); searchCancellation?.Cancel(); }
        void FitPath_Click(object sender, RoutedEventArgs e) => RenderConnectionPath(true);

        void RenderConnectionPath(bool fit = false)
        {
            if (PathCanvas == null) return;
            PathCanvas.Children.Clear();
            var uniqueMatches = Matches
                .GroupBy(item => string.Join("|", item.Host.Trim(), item.Port.Trim()), StringComparer.OrdinalIgnoreCase)
                .Select(group => group
                    .OrderByDescending(item => item.IsLikelyLocation)
                    .ThenByDescending(item => !string.IsNullOrWhiteSpace(item.Vlan) && item.Vlan != "—")
                    .First())
                .OrderByDescending(item => item.IsLikelyLocation)
                .ThenBy(item => item.Device, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            var matches = uniqueMatches.Count(item => item.IsLikelyLocation) == 1
                ? OrderConnectionPath(uniqueMatches).ToList()
                : uniqueMatches;
            if (matches.Count == 0)
            {
                var empty = new TextBlock
                {
                    Text = running
                        ? $"Searching for {SearchDisplay()}…\nThe connection path will appear here as soon as a matching switch responds."
                        : "Matches are shown here as a device and port path.",
                    Foreground = FindBrush(running ? "TextBrush" : "SecondaryBrush", Brushes.Gray),
                    FontSize = 12,
                    LineHeight = 20,
                };
                Canvas.SetLeft(empty, 22); Canvas.SetTop(empty, 50); PathCanvas.Children.Add(empty);
                PathCanvas.Width = 900; PathCanvas.Height = 130;
                return;
            }

            const double nodeWidth = 160;
            const double nodeHeight = 88;
            const double gap = 72;
            const double top = 12;
            const double pathY = top + 39;
            var mergedEndpoint = matches.FirstOrDefault(item => item.IsLikelyLocation
                && item.AttachmentIsSearchedEndpoint
                && !string.IsNullOrWhiteSpace(item.AttachmentName));
            var attachment = matches.FirstOrDefault(item => item.IsLikelyLocation
                && !item.AttachmentIsSearchedEndpoint
                && !string.IsNullOrWhiteSpace(item.AttachmentName));
            var hasAttachment = attachment != null;
            var count = matches.Count + 1 + (hasAttachment ? 1 : 0);
            var available = Math.Max(760, PathCanvas.ActualWidth);
            var spacing = fit && count > 1 ? Math.Max(42, (available - 44 - nodeWidth * count) / (count - 1)) : gap;
            PathCanvas.Width = Math.Max(available, 44 + count * nodeWidth + (count - 1) * spacing);
            PathCanvas.Height = 130;

            var accent = FindBrush("AccentBrush", new SolidColorBrush(Color.FromRgb(166, 100, 220)));
            var secondary = FindBrush("SecondaryBrush", Brushes.Gray);
            var border = FindBrush("BorderBrush", Brushes.DimGray);
            var surface = FindBrush("SurfaceBrush", new SolidColorBrush(Color.FromRgb(34, 38, 48)));
            var foreground = FindBrush("TextBrush", Brushes.White);
            var resolvedEndpointIp = !findIpMode
                ? matches.FirstOrDefault(item => item.IsLikelyLocation && !string.IsNullOrWhiteSpace(item.EndpointIp))?.EndpointIp
                : null;
            AddPathNode(22, top, nodeWidth, nodeHeight,
                !string.IsNullOrWhiteSpace(mergedEndpoint?.AttachmentName) ? mergedEndpoint.AttachmentName : SearchDisplay(),
                !string.IsNullOrWhiteSpace(resolvedEndpointIp) ? resolvedEndpointIp
                    : mergedEndpoint != null ? SearchDisplay()
                    : findIpMode && normalizedMac.Length == 12 ? FormatMac(normalizedMac)
                    : findIpMode ? "Searched IP" : "Searched MAC",
                "Endpoint", accent, surface, foreground, secondary, true,
                iconKind: mergedEndpoint?.AttachmentKind);
            if (hasAttachment)
            {
                var attachmentX = 22 + nodeWidth + spacing;
                var attachmentAccent = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                var attachmentKind = string.IsNullOrWhiteSpace(attachment.AttachmentKind) ? "Endpoint" : attachment.AttachmentKind;
                if (string.Equals(attachmentKind, "AccessPoint", StringComparison.OrdinalIgnoreCase))
                    AddPathWave(22 + nodeWidth / 2 + 19, pathY, attachmentX + nodeWidth / 2 - 19, pathY, attachmentAccent);
                else
                    AddPathLine(22 + nodeWidth / 2 + 19, pathY, attachmentX + nodeWidth / 2 - 19, pathY, attachmentAccent, null, null, null, foreground, surface);
                var attachmentSubtitle = attachmentKind switch
                {
                    "AccessPoint" => "Wireless access point",
                    "Server" => "Server / LLDP endpoint",
                    "Phone" => "VoIP endpoint",
                    _ => "LLDP endpoint",
                };
                var attachmentBadge = attachmentKind == "AccessPoint" ? "Wi-Fi" : attachmentKind;
                AddPathNode(attachmentX, top, nodeWidth, nodeHeight, attachment.AttachmentName, attachmentSubtitle, attachmentBadge, accent, surface, foreground, secondary,
                    accessPoint: attachmentKind == "AccessPoint", iconKind: attachmentKind);
            }
            for (var index = 0; index < matches.Count; index++)
            {
                var item = matches[index];
                var nodeOffset = index + 1 + (hasAttachment ? 1 : 0);
                var x = 22 + nodeOffset * (nodeWidth + spacing);
                var itemAccent = item.IsLikelyLocation ? new SolidColorBrush(Color.FromRgb(34, 197, 94)) : accent;
                var previousX = 22 + (nodeOffset - 1) * (nodeWidth + spacing);
                var previousIconHalfWidth = index == 0 ? 19d : 66d;
                const double switchIconHalfWidth = 66d;
                AddPathLine(previousX + nodeWidth / 2 + previousIconHalfWidth, pathY,
                    x + nodeWidth / 2 - switchIconHalfWidth, pathY,
                    itemAccent,
                    index > 0 || hasAttachment ? item.PeerPort : null,
                    item.Port,
                    index == 0 ? item.Vlan : null,
                    foreground,
                    surface);
                AddPathNode(x, top, nodeWidth, nodeHeight, item.Device, item.Host, item.IsLikelyLocation ? "Most likely location" : "Transit / uplink", itemAccent, surface, foreground, secondary, session: item.Source?.Session);
            }
        }

        Brush FindBrush(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

        void AddPathNode(double x, double y, double width, double height, string title, string subtitle, string badge, Brush accent, Brush surface, Brush foreground, Brush secondary, bool endpoint = false, bool accessPoint = false, SessionNode session = null, string iconKind = null)
        {
            var panel = new StackPanel { Width = width, Height = height, HorizontalAlignment = HorizontalAlignment.Center };
            panel.Children.Add(new TextBlock
            {
                Text = title,
                Height = 17,
                FontWeight = FontWeights.SemiBold,
                Foreground = foreground,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = width,
            });
            panel.Children.Add(CreatePathIcon(endpoint, accessPoint, accent, foreground, surface, iconKind));
            panel.Children.Add(new TextBlock { Text = subtitle, Height = 14, FontSize = 10, Foreground = secondary, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            panel.Children.Add(new TextBlock { Text = badge, Height = 14, FontSize = 10, Foreground = accent, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var node = new Border { Width = width, Height = height, Background = Brushes.Transparent, Child = panel };
            if (session != null && !session.IsFolder && !string.IsNullOrWhiteSpace(session.FilePath) && File.Exists(session.FilePath))
            {
                node.Cursor = System.Windows.Input.Cursors.Hand;
                node.ToolTip = "Right-click for session actions";
                node.PreviewMouseRightButtonDown += (_, e) =>
                {
                    sessionMenuHost?.OpenSessionContextMenu(session, node);
                    e.Handled = true;
                };
            }
            Canvas.SetLeft(node, x); Canvas.SetTop(node, y); Panel.SetZIndex(node, 2); PathCanvas.Children.Add(node);
        }

        static UIElement CreatePathIcon(bool endpoint, bool accessPoint, Brush accent, Brush foreground, Brush surface, string iconKind = null)
        {
            var host = new Grid { Width = 142, Height = 40, HorizontalAlignment = HorizontalAlignment.Center };
            if (endpoint || accessPoint || !string.IsNullOrWhiteSpace(iconKind))
            {
                var kind = accessPoint ? "AccessPoint" : !string.IsNullOrWhiteSpace(iconKind) ? iconKind : endpoint ? "Laptop" : iconKind;
                host.Children.Add(new Border
                {
                    Width = 38,
                    Height = 38,
                    CornerRadius = new CornerRadius(10),
                    Background = surface,
                    BorderBrush = accent,
                    BorderThickness = new Thickness(2),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = new DeviceTreeIcon { Kind = kind, Accent = accent, Width = 25, Height = 25 },
                });
            }
            else
            {
                var lightTheme = surface is SolidColorBrush surfaceColor
                    && surfaceColor.Color.R + surfaceColor.Color.G + surfaceColor.Color.B > 500;
                var chassisColor = lightTheme ? Color.FromRgb(235, 240, 248) : Color.FromRgb(15, 19, 28);
                var portColor = lightTheme ? Color.FromRgb(210, 219, 232) : Color.FromRgb(10, 13, 19);
                var moduleColor = lightTheme ? Color.FromRgb(222, 229, 239) : Color.FromRgb(12, 16, 24);
                var slotBorderColor = lightTheme ? Color.FromRgb(87, 101, 122) : Color.FromRgb(167, 177, 195);
                var chassis = new Border
                {
                    Width = 132,
                    Height = 27,
                    CornerRadius = new CornerRadius(5),
                    Background = new SolidColorBrush(chassisColor),
                    BorderBrush = accent,
                    BorderThickness = new Thickness(2),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Effect = new System.Windows.Media.Effects.DropShadowEffect
                    {
                        Color = accent is SolidColorBrush solid ? solid.Color : Color.FromRgb(166, 100, 220),
                        BlurRadius = 8,
                        ShadowDepth = 0,
                        Opacity = .4,
                    },
                };
                var hardware = new Grid { Margin = new Thickness(2) };
                hardware.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
                hardware.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
                hardware.ColumnDefinitions.Add(new ColumnDefinition());
                hardware.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(2),
                    Background = accent,
                    Child = new TextBlock { Text = "FE", Foreground = Brushes.White, FontSize = 8, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                });
                var ports = new UniformGrid { Columns = 6, Rows = 2, Margin = new Thickness(5) };
                for (var index = 0; index < 12; index++)
                    ports.Children.Add(new Border { Margin = new Thickness(1), Background = new SolidColorBrush(portColor), BorderBrush = new SolidColorBrush(slotBorderColor), BorderThickness = new Thickness(1) });
                Grid.SetColumn(ports, 1); hardware.Children.Add(ports);
                var modules = new UniformGrid { Columns = 3, Margin = new Thickness(2, 5, 1, 5) };
                for (var index = 0; index < 3; index++)
                    modules.Children.Add(new Border { Margin = new Thickness(2, 0, 1, 0), Background = new SolidColorBrush(moduleColor), BorderBrush = new SolidColorBrush(slotBorderColor), BorderThickness = new Thickness(1) });
                Grid.SetColumn(modules, 2); hardware.Children.Add(modules);
                chassis.Child = hardware;
                host.Children.Add(chassis);
            }
            return host;
        }

        void AddPathWave(double x1, double y1, double x2, double y2, Brush accent)
        {
            var available = Math.Max(100, x2 - x1);
            var startX = x1 + Math.Max(16, available * .11);
            var step = Math.Max(24, available * .18);
            var centerY = y1;
            PathFigure RadioArc(double baseX, double radiusX, double radiusY)
            {
                var figure = new PathFigure { StartPoint = new Point(baseX, centerY - radiusY), IsClosed = false };
                figure.Segments.Add(new ArcSegment(new Point(baseX, centerY + radiusY), new Size(radiusX, radiusY), 0, false, SweepDirection.Clockwise, true));
                return figure;
            }
            var geometry = new PathGeometry(new[]
            {
                RadioArc(startX, 6, 5),
                RadioArc(startX + step, 11, 9),
                RadioArc(startX + step * 2, 17, 14),
                RadioArc(startX + step * 3, 24, 20),
            });
            PathCanvas.Children.Add(new System.Windows.Shapes.Path
            {
                Data = geometry,
                Stroke = accent,
                StrokeThickness = 4,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
            });
        }

        void AddPathLine(double x1, double y1, double x2, double y2, Brush accent, string leftPort, string rightPort, string vlan, Brush foreground, Brush surface)
        {
            var line = new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = accent, StrokeThickness = 3 };
            PathCanvas.Children.Add(line);
            Border Label(string text) => new()
            {
                Background = surface,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 2, 5, 2),
                Child = new TextBlock { Text = text, Foreground = foreground, FontSize = 10, FontWeight = FontWeights.SemiBold },
            };
            if (!string.IsNullOrWhiteSpace(vlan) && vlan != "—")
            {
                var vlanLabel = Label("VLAN " + vlan);
                vlanLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(vlanLabel, (x1 + x2 - vlanLabel.DesiredSize.Width) / 2);
                Canvas.SetTop(vlanLabel, y1 - 34);
                Panel.SetZIndex(vlanLabel, 3); PathCanvas.Children.Add(vlanLabel);
            }
            if (!string.IsNullOrWhiteSpace(leftPort))
            {
                var leftLabel = Label(leftPort);
                leftLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(leftLabel, x1 + 5); Canvas.SetTop(leftLabel, y1 - 17);
                Panel.SetZIndex(leftLabel, 3); PathCanvas.Children.Add(leftLabel);
            }
            if (!string.IsNullOrWhiteSpace(rightPort))
            {
                var rightLabel = Label(rightPort);
                rightLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(rightLabel, x2 - rightLabel.DesiredSize.Width - 5); Canvas.SetTop(rightLabel, y1 - 17);
                Panel.SetZIndex(rightLabel, 3); PathCanvas.Children.Add(rightLabel);
            }
        }

        static string FormatMac(string value)
        {
            var hex = Regex.Replace(value ?? string.Empty, "[^0-9A-Fa-f]", string.Empty).ToUpperInvariant();
            return hex.Length == 12 ? string.Join(":", Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2))) : value;
        }
        void DevicesList_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            selectedOutputDevice = (e.NewValue as SessionSelectionTreeNode)?.Item as FindMacDevice;
            RefreshSelectedDevice();
        }
        void MatchesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (MatchesGrid.SelectedItem is FindMacMatch match) { selectedOutputDevice = match.Source; RefreshSelectedDevice(); }
        }
        void RefreshSelectedDevice()
        {
            if (selectedOutputDevice is not FindMacDevice device)
            {
                OutputBox.Text = string.Empty; OutputHeaderText.Text = "COMMAND OUTPUT";
                OutputSection.Visibility = Visibility.Collapsed; OutputToggle.IsChecked = false;
                return;
            }
            OutputHeaderText.Text = "COMMAND OUTPUT · " + device.Name;
            OutputBox.Text = device.Log;
            var hasOutput = !string.IsNullOrWhiteSpace(device.Log);
            OutputSection.Visibility = hasOutput ? Visibility.Visible : Visibility.Collapsed;
            if (!hasOutput) OutputToggle.IsChecked = false;
            if (hasOutput && OutputToggle.IsChecked == true) OutputBox.ScrollToEnd();
        }

        void OutputToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (OutputBox == null || OutputToggle == null) return;
            OutputBox.Visibility = OutputToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            if (OutputBox.Visibility == Visibility.Visible) OutputBox.ScrollToEnd();
        }

        void SaveAutomaticLogs(IEnumerable<FindMacDevice> devices)
        {
            try
            {
                var folder = Path.Combine(AppSettings.Load().TerminalLogDirectory, findIpMode ? "Find IP" : "Find MAC", DateTime.Now.ToString("yyyy"), DateTime.Now.ToString("MM"), DateTime.Now.ToString("dd"));
                Directory.CreateDirectory(folder);
                foreach (var device in devices) File.WriteAllText(Path.Combine(folder, Safe(device.Name) + "_" + Safe(device.Host) + "_" + DateTime.Now.ToString("HH-mm-ss") + ".log"), device.Log, new UTF8Encoding(false));
            }
            catch { }
        }
        static string Safe(string value) { foreach (var invalid in Path.GetInvalidFileNameChars()) value = (value ?? string.Empty).Replace(invalid, '_'); return value; }
        void SaveLog_Click(object sender, RoutedEventArgs e)
        {
            if (selectedOutputDevice is not FindMacDevice device) return;
            var dialog = new SaveFileDialog { Filter = "Log files (*.log)|*.log|Text files (*.txt)|*.txt", FileName = Safe(device.Name) + (findIpMode ? "_find-ip.log" : "_find-mac.log") };
            if (dialog.ShowDialog(this) == true) File.WriteAllText(dialog.FileName, device.Log, new UTF8Encoding(false));
        }
        void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            if (Matches.Count == 0) return;
            var dialog = new SaveFileDialog { Filter = "CSV files (*.csv)|*.csv", FileName = (findIpMode ? "find-ip_" : "find-mac_") + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv" };
            if (dialog.ShowDialog(this) != true) return;
            static string Csv(string value) => "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";
            var header = findIpMode ? "Device,IP,VLAN,Port,Result,Reason,Raw line" : "Device,IP,VLAN,Port,Client IP,Result,Reason,Raw line";
            var rows = Matches.Select(item => findIpMode
                ? string.Join(",", Csv(item.Device), Csv(item.Host), Csv(item.Vlan), Csv(item.Port), Csv(item.Result), Csv(item.Reason), Csv(item.RawLine))
                : string.Join(",", Csv(item.Device), Csv(item.Host), Csv(item.Vlan), Csv(item.Port), Csv(item.EndpointIp), Csv(item.Result), Csv(item.Reason), Csv(item.RawLine)));
            File.WriteAllLines(dialog.FileName, new[] { header }.Concat(rows), new UTF8Encoding(true));
        }
        void ExportDiagnostics_Click(object sender, RoutedEventArgs e)
        {
            var toolName = findIpMode ? "Find IP" : "Find MAC";
            var dialog = new SaveFileDialog
            {
                Title = $"Save {toolName} diagnostics",
                Filter = "ZIP archives (*.zip)|*.zip",
                FileName = (findIpMode ? "find-ip-diagnostics_" : "find-mac-diagnostics_") + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".zip"
            };
            if (dialog.ShowDialog(this) != true) return;

            try
            {
                if (File.Exists(dialog.FileName)) File.Delete(dialog.FileName);
                using var archive = ZipFile.Open(dialog.FileName, ZipArchiveMode.Create);
                var encoding = new UTF8Encoding(false);
                void AddText(string path, string content)
                {
                    var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
                    using var writer = new StreamWriter(entry.Open(), encoding);
                    writer.Write(content ?? string.Empty);
                }
                static string Csv(string value) => "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";

                var summary = new StringBuilder()
                    .AppendLine($"{toolName} diagnostic package")
                    .AppendLine($"Created: {DateTimeOffset.Now:O}")
                    .AppendLine($"NetOps version: {typeof(FindMacWindow).Assembly.GetName().Version}")
                    .AppendLine($"Operating system: {Environment.OSVersion}")
                    .AppendLine($"Search value: {SearchDisplay()}")
                    .AppendLine($"Status: {overallStatus}")
                    .AppendLine($"Search running: {running}")
                    .AppendLine($"Elapsed: {searchElapsed.Elapsed:hh\\:mm\\:ss}")
                    .AppendLine($"Configured route enabled: {UseRouteBox.IsChecked == true}")
                    .AppendLine($"Stop after likely location: {StopAtEdgeBox.IsChecked == true}")
                    .AppendLine($"Parallel switches: {(ParallelBox.SelectedItem as ComboBoxItem)?.Content}")
                    .AppendLine($"Devices: {Devices.Count} total, {Devices.Count(item => item.IsSelected)} selected")
                    .AppendLine($"Matches: {Matches.Count} total, {Matches.Count(item => item.IsLikelyLocation)} likely location(s)");
                AddText("summary.txt", summary.ToString());

                var deviceRows = Devices.Select(device => string.Join(",",
                    Csv(device.Name), Csv(device.Host), Csv(device.Session.SwitchType), Csv(device.Session.SoftwareVersion),
                    Csv(device.Session.FilePath), Csv(device.IsSelected.ToString()), Csv(device.Status), Csv(device.Detail)));
                AddText("devices.csv", string.Join(Environment.NewLine,
                    new[] { "Device,IP,Device type,Software,Session file,Selected,Status,Detail" }.Concat(deviceRows)));

                var matchHeader = findIpMode
                    ? "Device,IP,VLAN,Port,Result,Reason,Raw line"
                    : "Device,IP,VLAN,Port,Client IP,Result,Reason,Raw line";
                var matchRows = Matches.Select(item => findIpMode
                    ? string.Join(",", Csv(item.Device), Csv(item.Host), Csv(item.Vlan), Csv(item.Port), Csv(item.Result), Csv(item.Reason), Csv(item.RawLine))
                    : string.Join(",", Csv(item.Device), Csv(item.Host), Csv(item.Vlan), Csv(item.Port), Csv(item.EndpointIp), Csv(item.Result), Csv(item.Reason), Csv(item.RawLine)));
                AddText("matches.csv", string.Join(Environment.NewLine, new[] { matchHeader }.Concat(matchRows)));

                var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var device in Devices)
                {
                    var baseName = Safe(device.Name) + "_" + Safe(device.Host);
                    var name = baseName;
                    for (var suffix = 2; !usedNames.Add(name); suffix++) name = baseName + "_" + suffix;
                    AddText("device-logs/" + name + ".log", device.Log);
                }

                ModernMessageWindow.ShowMessage(this, toolName, $"Diagnostic package saved successfully.\n\n{dialog.FileName}", ModernMessageKind.Information);
            }
            catch (Exception ex)
            {
                ModernMessageWindow.ShowMessage(this, toolName, "The diagnostic package could not be created.\n\n" + ex.Message, ModernMessageKind.Error);
            }
        }
        void CopyResult_Click(object sender, RoutedEventArgs e)
        {
            if (MatchesGrid.SelectedItem is FindMacMatch match)
                Clipboard.SetText(findIpMode
                    ? $"{match.Device}\t{match.Host}\t{match.Vlan}\t{match.Port}\t{match.Result}\t{match.Reason}"
                    : $"{match.Device}\t{match.Host}\t{match.Vlan}\t{match.Port}\t{match.EndpointIp}\t{match.Result}\t{match.Reason}");
        }
    }

    sealed record IpNodeAliasEvidence(string Mac, string Port, string Vlan, string Hostname);

    public sealed class FindMacDevice : ISessionSelectionItem
    {
        string status = "Ready", detail = "Waiting", log = string.Empty; bool selected = true, ipSnmpResponded;
        public FindMacDevice(SessionNode session) { Session = session; }
        public SessionNode Session { get; }
        public string Key => !string.IsNullOrWhiteSpace(Session.FilePath) ? Session.FilePath : Session.Host + ":" + Session.Port;
        public string Name => string.IsNullOrWhiteSpace(Session.Name) ? Session.Host : Session.Name;
        public string Host => Session.Host;
        public string SelectionName => Name;
        public string SelectionSubtitle => Host;
        public string SelectionStatus => Status;
        public string SelectionDetail => Detail;
        public bool IsSelected { get => selected; set { selected = value; Notify(); } }
        public bool IpSnmpResponded => ipSnmpResponded;
        public string Status { get => status; private set { status = value; Notify(); } }
        public string Detail { get => detail; private set { detail = value; Notify(); } }
        public string Log => log;
        public void Reset() { Status = IsSelected ? "Queued" : "Excluded"; Detail = IsSelected ? "Waiting" : string.Empty; log = string.Empty; ipSnmpResponded = false; Notify(nameof(Log)); Notify(nameof(IpSnmpResponded)); }
        public void ApplyInitialSelectionState() { Status = IsSelected ? "Ready" : "Excluded"; Detail = IsSelected ? "Waiting" : string.Empty; }
        public void MarkIpSnmpResponded() { if (ipSnmpResponded) return; ipSnmpResponded = true; Notify(nameof(IpSnmpResponded)); }
        public void BeginIpResolution() { Status = "Resolving IP"; Detail = "NodeAlias / ARP"; }
        public void BeginIpCliFallback() { Status = "Resolving IP"; Detail = "CLI fallback"; }
        public void CompleteIpResolution(bool found) { Status = found ? "IP resolved" : "Completed"; Detail = found ? "MAC address found" : "IP not found"; }
        public void Begin() { Status = "Searching"; Detail = "Reading MAC table"; }
        public void Complete(int hits, bool hasLikelyLocation)
        {
            Status = hasLikelyLocation ? "Most likely" : hits > 0 ? "Transit match" : "Completed";
            Detail = hits > 0 ? $"{hits} hit(s)" : "Not found";
        }
        public void Fail(string message) { Status = "Failed"; Detail = message; }
        public void Stop() { Status = "Stopped"; Detail = "Cancelled"; }
        public void Skip() { Status = "Skipped"; Detail = "Edge match found"; }
        public void Append(string value) { log += value; Notify(nameof(Log)); }
        public event PropertyChangedEventHandler PropertyChanged;
        void Notify([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public sealed class FindMacMatch
    {
        public FindMacMatch(string device, string host, string vlan, string port, string result, string reason, string rawLine, bool isLikelyLocation, FindMacDevice source, string peerPort = null, string attachmentName = null, string attachmentKind = null, string endpointIp = null, bool hasNodeAliasEvidence = false, bool attachmentIsSearchedEndpoint = false)
        { Device = device; Host = host; Vlan = vlan; Port = port; Result = result; Reason = reason; RawLine = rawLine; IsLikelyLocation = isLikelyLocation; Source = source; PeerPort = peerPort; AttachmentName = attachmentName; AttachmentKind = attachmentKind; EndpointIp = endpointIp; HasNodeAliasEvidence = hasNodeAliasEvidence; AttachmentIsSearchedEndpoint = attachmentIsSearchedEndpoint; }
        public string Device { get; }
        public string Host { get; }
        public string Vlan { get; }
        public string Port { get; }
        public string Result { get; }
        public string Reason { get; }
        public string RawLine { get; }
        public bool IsLikelyLocation { get; }
        public string PeerPort { get; }
        public string AttachmentName { get; }
        public string AttachmentKind { get; }
        public string EndpointIp { get; }
        public bool HasNodeAliasEvidence { get; }
        public bool AttachmentIsSearchedEndpoint { get; }
        public FindMacDevice Source { get; }
        public FindMacMatch WithEndpointIp(string endpointIp) => new(Device, Host, Vlan, Port, Result, Reason, RawLine, IsLikelyLocation, Source, PeerPort, AttachmentName, AttachmentKind, endpointIp, HasNodeAliasEvidence, AttachmentIsSearchedEndpoint);
        public FindMacMatch WithNodeAliasEvidence(string vlan, string reason) => new(Device, Host,
            string.IsNullOrWhiteSpace(vlan) || vlan == "—" ? Vlan : vlan,
            Port, Result, reason, reason, IsLikelyLocation, Source, PeerPort, AttachmentName, AttachmentKind, EndpointIp, true, AttachmentIsSearchedEndpoint);
    }
}
