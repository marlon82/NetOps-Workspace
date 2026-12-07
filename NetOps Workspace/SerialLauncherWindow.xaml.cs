using NetOps.Workspace.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.Ports;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace NetOps.Workspace
{
    public sealed class SerialPortInfo
    {
        public string Port { get; set; }
        public string Name { get; set; }
        public string Type { get; set; }
        public string Manufacturer { get; set; }
        public string Details => string.Join("  •  ", new[] { Type, Manufacturer }.Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    public partial class SerialLauncherWindow : Window
    {
        private static List<SerialPortInfo> cachedPorts;
        private static DateTime cacheTime;
        private static readonly SemaphoreSlim discoveryGate = new SemaphoreSlim(1, 1);
        private bool loading;
        private readonly string containingWindow;

        public SerialLauncherWindow() : this(null)
        {
        }

        public SerialLauncherWindow(string containingWindow)
        {
            this.containingWindow = containingWindow;
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            SourceInitialized += (_, __) => { ThemeWindowManager.Apply(this); TaskbarWindowIdentity.Set(this, "NetOps.Workspace.SerialLauncher"); };
            var configuredBaud = AppSettings.Load().SerialBaudRate?.Trim();
            if (string.Equals(configuredBaud, "9600", StringComparison.Ordinal))
                Baud9600.IsChecked = true;
            else if (!string.IsNullOrWhiteSpace(configuredBaud)
                && !string.Equals(configuredBaud, "115200", StringComparison.Ordinal))
            {
                BaudOther.IsChecked = true;
                Baud.Text = configuredBaud;
            }
            else
                Baud115200.IsChecked = true;
            Loaded += async (_, __) => await LoadPortsAsync(false);
        }

        private async Task LoadPortsAsync(bool forceRefresh)
        {
            if (loading) return;
            loading = true; LoadingPanel.Visibility = Visibility.Visible; RefreshButton.IsEnabled = false; LaunchButton.IsEnabled = false;
            try
            {
                var ports = await GetPortsAsync(forceRefresh);
                Ports.ItemsSource = ports; if (ports.Count > 0) Ports.SelectedIndex = 0;
            }
            finally { LoadingPanel.Visibility = Visibility.Collapsed; RefreshButton.IsEnabled = true; LaunchButton.IsEnabled = Ports.Items.Count > 0; loading = false; }
        }

        public static async Task PreloadAsync()
        {
            try { await GetPortsAsync(false); }
            catch { }
        }

        private static async Task<List<SerialPortInfo>> GetPortsAsync(bool forceRefresh)
        {
            await discoveryGate.WaitAsync();
            try
            {
                if (!forceRefresh && cachedPorts != null && DateTime.UtcNow - cacheTime < TimeSpan.FromMinutes(2)) return cachedPorts.Select(Copy).ToList();
                var ports = await Task.Run(DetectPorts); cachedPorts = ports.Select(Copy).ToList(); cacheTime = DateTime.UtcNow; return ports;
            }
            finally { discoveryGate.Release(); }
        }

        private static List<SerialPortInfo> DetectPorts()
        {
            var names = SerialPort.GetPortNames().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var details = new Dictionary<string, SerialPortInfo>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT DeviceID, Name, Description, Manufacturer FROM Win32_SerialPort"))
                using (var devices = searcher.Get()) foreach (ManagementObject device in devices)
                {
                    var port = Convert.ToString(device["DeviceID"]); if (string.IsNullOrWhiteSpace(port)) continue;
                    var name = Convert.ToString(device["Name"]); var description = Convert.ToString(device["Description"]);
                    details[port] = new SerialPortInfo { Port = port.ToUpperInvariant(), Name = string.IsNullOrWhiteSpace(name) ? port : name, Type = string.IsNullOrWhiteSpace(description) ? "Serial port" : description, Manufacturer = Convert.ToString(device["Manufacturer"]) };
                }
            }
            catch { }
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Name, Description, Manufacturer, PNPClass, Service FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'") )
                using (var devices = searcher.Get()) foreach (ManagementObject device in devices)
                {
                    var deviceName = Convert.ToString(device["Name"]);
                    var match = Regex.Match(deviceName ?? "", @"\((COM\d+)\)", RegexOptions.IgnoreCase);
                    if (!match.Success) continue;
                    var port = match.Groups[1].Value.ToUpperInvariant();
                    if (!names.Contains(port, StringComparer.OrdinalIgnoreCase)) names.Add(port);
                    var description = Convert.ToString(device["Description"]);
                    var deviceClass = Convert.ToString(device["PNPClass"]);
                    var service = Convert.ToString(device["Service"]);
                    var type = new[] { description, deviceClass, service }
                        .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "Serial port";
                    var manufacturer = Convert.ToString(device["Manufacturer"]);
                    if (!details.TryGetValue(port, out var current))
                    {
                        details[port] = new SerialPortInfo { Port = port, Name = deviceName, Type = type, Manufacturer = manufacturer };
                    }
                    else
                    {
                        if (!string.IsNullOrWhiteSpace(deviceName)) current.Name = deviceName;
                        if (string.IsNullOrWhiteSpace(current.Type) || current.Type == "Serial port") current.Type = type;
                        if (string.IsNullOrWhiteSpace(current.Manufacturer)) current.Manufacturer = manufacturer;
                    }
                }
            }
            catch { }
            return names.OrderBy(PortNumber).ThenBy(value => value).Select(port => details.TryGetValue(port, out var item) ? item : new SerialPortInfo { Port = port, Name = "Serial port " + port, Type = "Serial port" }).ToList();
        }

        private static SerialPortInfo Copy(SerialPortInfo value) => new SerialPortInfo { Port = value.Port, Name = value.Name, Type = value.Type, Manufacturer = value.Manufacturer };
        private static int PortNumber(string value) => int.TryParse(Regex.Match(value ?? "", @"\d+").Value, out var number) ? number : int.MaxValue;
        private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadPortsAsync(true);
        private async void Launch_Click(object sender, RoutedEventArgs e)
        {
            var port = (Ports.SelectedItem as SerialPortInfo)?.Port; if (string.IsNullOrWhiteSpace(port)) return;
            var baud = Baud115200.IsChecked == true
                ? "115200"
                : Baud9600.IsChecked == true
                    ? "9600"
                    : Baud.Text?.Trim();
            if (!int.TryParse(baud, out var baudValue) || baudValue <= 0) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Serial Port Launcher"), LocalizationService.Format("ValidBaud"), ModernMessageKind.Warning); return; }
            var engine = AppSettings.Load().TerminalEngine;
            if (!await AcliSetupCoordinator.EnsureInstalledAsync(this)) return;
            var targetWindow = string.IsNullOrWhiteSpace(containingWindow) ? "ACLI Serial" : containingWindow;
            try { if (engine == "Integrated") IntegratedTerminalService.Open(targetWindow, port, "-n serial:" + port + "@" + baud, port); else AcliProcessArguments.StartConsoleZ(targetWindow, port, "-n serial:" + port + "@" + baud); Close(); }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Serial Port Launcher"), ex.Message, ModernMessageKind.Error); }
        }
        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}
