using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace ACLISessionManager.Wpf
{
    public partial class IpSubnetScannerWindow : Window
    {
        readonly ObservableCollection<IpScanResult> results = new();
        CancellationTokenSource cancellation;

        public IpSubnetScannerWindow()
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            ConnectionRouteBox.ItemsSource = RelayRouteResolver.Choices();
            ConnectionRouteBox.SelectedIndex = 0;
            ResultsGrid.ItemsSource = results;
            SourceInitialized += (_, __) => { ThemeWindowManager.Apply(this); TaskbarWindowIdentity.Set(this, "NetOps.Workspace.IpScanner"); };
            Loaded += (_, __) => LocalizationService.Apply(this);
            Closed += (_, __) => cancellation?.Cancel();
        }

        void TargetBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) Scan_Click(sender, e); }

        async void Scan_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var targets = NetworkScanParser.ParseHosts(TargetBox.Text);
                if (targets.Count == 0) { TargetBox.Focus(); return; }
                var selectedRoute = (ConnectionRouteBox.SelectedItem as RelayRouteChoice)?.Id ?? "Default";
                using var routeScope = RelayOperationContext.ForRoute(selectedRoute);
                var usesRelay = RelayRouteResolver.ResolveRoute(selectedRoute) != null;
                results.Clear();
                cancellation?.Cancel();
                cancellation = new CancellationTokenSource();
                SetRunning(true);
                Progress.Maximum = targets.Count;
                Progress.Value = 0;

                var timeout = SelectedInt(TimeoutBox, 500);
                var concurrency = SelectedInt(ParallelBox, 64);
                var resolveDns = ResolveNamesBox.IsChecked == true;
                var useSnmp = UseSnmpBox.IsChecked == true;
                var snmpProfiles = useSnmp
                    ? SnmpProfileRepository.Load().Where(x => x != null && x.UseForDiscovery).ToList()
                    : new List<SnmpProfile>();
                using var gate = new SemaphoreSlim(concurrency);
                using var snmpGate = new SemaphoreSlim(Math.Min(12, Math.Max(2, concurrency / 4)));
                var completed = 0;
                var reachable = 0;
                var snmpResolved = 0;

                var tasks = targets.Select(async target =>
                {
                    await gate.WaitAsync(cancellation.Token);
                    try
                    {
                        var row = await ProbeAsync(target, timeout, resolveDns, snmpProfiles, snmpGate, cancellation.Token);
                        if (row.IsReachable) Interlocked.Increment(ref reachable);
                        if (row.SnmpResponding) Interlocked.Increment(ref snmpResolved);
                        await Dispatcher.InvokeAsync(() => results.Add(row));
                    }
                    finally
                    {
                        gate.Release();
                        var done = Interlocked.Increment(ref completed);
                        await Dispatcher.InvokeAsync(() =>
                        {
                            Progress.Value = done;
                            SummaryText.Text = $"{done} / {targets.Count} scanned · {reachable} reachable · {snmpResolved} SNMP";
                        });
                    }
                }).ToArray();
                await Task.WhenAll(tasks);

                // Read the Windows ARP cache once after all pings. Only directly
                // reachable IPv4 neighbours have an entry; routed targets remain blank.
                var macAddresses = usesRelay ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : await Task.Run(ReadArpCache, cancellation.Token);
                foreach (var row in results)
                {
                    if (macAddresses.TryGetValue(row.Address, out var macAddress))
                        row.MacAddress = macAddress;
                }
                ResultsGrid.Items.Refresh();
                ResultsGrid.Items.SortDescriptions.Clear();
                ResultsGrid.Items.SortDescriptions.Add(new System.ComponentModel.SortDescription(nameof(IpScanResult.SortKey), System.ComponentModel.ListSortDirection.Ascending));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "IP / Subnet Scanner", ex.Message, ModernMessageKind.Warning); }
            finally { SetRunning(false); }
        }

        static async Task<IpScanResult> ProbeAsync(string target, int timeout, bool resolveDns, IReadOnlyCollection<SnmpProfile> snmpProfiles, SemaphoreSlim snmpGate, CancellationToken token)
        {
            var row = new IpScanResult { Address = target, Status = "No response", SortKey = SortKey(target) };
            try
            {
                var reply = await RelayNetworkProbe.PingAsync(target, TimeSpan.FromMilliseconds(timeout), Array.Empty<byte>(), new PingOptions(64, true), token);
                if (reply.Status != IPStatus.Success) { row.Status = reply.Status.ToString(); return row; }
                row.Address = reply.Address?.ToString() ?? target;
                row.SortKey = SortKey(row.Address);
                row.Status = "Reachable";
                row.ResponseTime = reply.RoundtripTime + " ms";
                row.Ttl = reply.Options?.Ttl.ToString() ?? "—";
                row.IsReachable = true;

                if (resolveDns && reply.Address != null)
                {
                    try
                    {
                        row.HostName = (await Dns.GetHostEntryAsync(reply.Address.ToString(), token)).HostName;
                    }
                    catch { row.HostName = "—"; }
                }

                if (snmpProfiles.Count > 0)
                {
                    await snmpGate.WaitAsync(token);
                    try
                    {
                        var snmpTimeout = TimeSpan.FromMilliseconds(Math.Max(700, Math.Min(1800, timeout * 2)));
                        var identity = await SnmpTopologyDiscoveryService.ReadHostIdentityAsync(row.Address, snmpProfiles, snmpTimeout, token);
                        if (identity.Success)
                        {
                            row.SnmpResponding = true;
                            row.SnmpProfile = identity.ProfileName ?? "—";
                            row.SnmpSystemName = string.IsNullOrWhiteSpace(identity.SystemName) ? "—" : identity.SystemName;
                            row.Description = identity.Description ?? "—";
                            row.Location = identity.Location ?? "—";
                            row.Uptime = identity.Uptime ?? "—";
                        }
                    }
                    finally { snmpGate.Release(); }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { row.Status = "No response"; }
            return row;
        }

        void Cancel_Click(object sender, RoutedEventArgs e) => cancellation?.Cancel();

        static Dictionary<string, string> ReadArpCache()
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var process = Process.Start(new ProcessStartInfo
                {
                    FileName = "arp.exe",
                    Arguments = "-a",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                });
                if (process == null) return result;
                var output = process.StandardOutput.ReadToEnd();
                process.WaitForExit(3000);
                foreach (Match match in Regex.Matches(output,
                    @"(?im)^\s*(?<ip>(?:\d{1,3}\.){3}\d{1,3})\s+(?<mac>(?:[0-9a-f]{2}[-:]){5}[0-9a-f]{2})\b"))
                {
                    var mac = match.Groups["mac"].Value.Replace('-', ':').ToUpperInvariant();
                    if (mac == "00:00:00:00:00:00" || mac == "FF:FF:FF:FF:FF:FF") continue;
                    result[match.Groups["ip"].Value] = mac;
                }
            }
            catch { }
            return result;
        }
        void ReachableOnly_Changed(object sender, RoutedEventArgs e)
        {
            var view = CollectionViewSource.GetDefaultView(results);
            view.Filter = ReachableOnlyBox.IsChecked == true ? item => item is IpScanResult result && result.IsReachable : null;
            view.Refresh();
        }
        void SetRunning(bool value) { ScanButton.IsEnabled = !value; CancelButton.IsEnabled = value; Progress.Visibility = value ? Visibility.Visible : Visibility.Collapsed; if (!value) cancellation = null; }
        static int SelectedInt(ComboBox box, int fallback) { var item = box.SelectedItem as ComboBoxItem; return int.TryParse(item?.Tag?.ToString() ?? item?.Content?.ToString(), out var value) ? value : fallback; }
        void Export_Click(object sender, RoutedEventArgs e)
        {
            if (results.Count == 0) return;
            var dialog = new SaveFileDialog { Filter = "CSV files (*.csv)|*.csv", FileName = "IP-Subnet-Scan_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv" };
            if (dialog.ShowDialog(this) != true) return;
            File.WriteAllText(dialog.FileName,
                "IP Address;MAC Address;Host Name;SNMP sysName;Status;Response Time;TTL;SNMP Profile;Description;Location;Uptime\r\n" +
                string.Join("\r\n", results.Select(x => $"{Csv(x.Address)};{Csv(x.MacAddress)};{Csv(x.HostName)};{Csv(x.SnmpSystemName)};{Csv(x.Status)};{Csv(x.ResponseTime)};{Csv(x.Ttl)};{Csv(x.SnmpProfile)};{Csv(x.Description)};{Csv(x.Location)};{Csv(x.Uptime)}")),
                new UTF8Encoding(true));
        }
        static string Csv(string value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
        static string SortKey(string value) { if (IPAddress.TryParse(value, out var ip)) { var bytes = ip.GetAddressBytes(); return string.Join(".", bytes.Select(x => x.ToString("D3"))); } return value; }
    }

    public sealed class IpScanResult
    {
        public string Address { get; set; } = "";
        public string MacAddress { get; set; } = "—";
        public string HostName { get; set; } = "—";
        public string SnmpSystemName { get; set; } = "—";
        public string Status { get; set; } = "";
        public string ResponseTime { get; set; } = "—";
        public string Ttl { get; set; } = "—";
        public bool IsReachable { get; set; }
        public bool SnmpResponding { get; set; }
        public string SnmpProfile { get; set; } = "—";
        public string Description { get; set; } = "—";
        public string Location { get; set; } = "—";
        public string Uptime { get; set; } = "—";
        public string SortKey { get; set; } = "";
    }
}
