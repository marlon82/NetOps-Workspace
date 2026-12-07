using NetOps.Workspace.Services;
using NetOps.Workspace.Models;
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace NetOps.Workspace
{
    public partial class QuickLaunchWindow : Window
    {
        public QuickLaunchWindow() : this(null)
        {
        }

        public QuickLaunchWindow(string containingWindow)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            var settings = AppSettings.Load();
            KeepOpenBox.IsChecked = settings.KeepQuickLaunchOpen;
            TransparentBox.IsChecked = settings.DefaultMode == "Transparent";
            ProfileBox.ItemsSource = ProfileRepository.Load();
            ProfileBox.SelectedIndex = 0;
            ConnectionRouteBox.ItemsSource = RelayRouteResolver.Choices("Default");
            ConnectionRouteBox.SelectedIndex = 0;
            var configured = (settings.ContainingWindows ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            var running = Process.GetProcessesByName("Console").Select(process => { try { return process.MainWindowTitle; } catch { return ""; } }).Where(name => !string.IsNullOrWhiteSpace(name));
            ContainingWindowBox.ItemsSource = new[] { "Quicklaunch", "ACLI" }.Concat(configured).Concat(running).Concat(IntegratedTerminalService.OpenWindowNames).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name).ToList();
            var preferredWindow = string.IsNullOrWhiteSpace(containingWindow) ? "Quicklaunch" : containingWindow;
            ContainingWindowBox.SelectedItem = ContainingWindowBox.Items.Cast<string>().FirstOrDefault(name => name.Equals(preferredWindow, StringComparison.OrdinalIgnoreCase));
            ContainingWindowBox.Text = preferredWindow;
        }

        private string Protocol
        {
            get
            {
                var item = ProtocolBox?.SelectedItem as ComboBoxItem;
                return LocalizationService.Canonical(item?.Content?.ToString() ?? "SSH");
            }
        }
        private void ProtocolBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PortBox == null) return;
            var isRdp = Protocol == "RDP";
            PortBox.Text = Protocol == "Telnet" ? "23" : isRdp ? "3389" : Protocol == "Terminal server" ? "7000" : "22";
            if (ContainingWindowBox != null) ContainingWindowBox.IsEnabled = !isRdp;
            if (SocketsBox != null) SocketsBox.IsEnabled = !isRdp;
            if (SocketsPanel != null) SocketsPanel.Visibility = Protocol == "Terminal server" ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var profile = ProfileBox.SelectedItem as ConnectionProfile;
            if (profile == null || UserBox == null || PasswordBox == null) return;
            if (EditProfileButton != null) EditProfileButton.IsEnabled = profile.Id != 0;
            UserBox.Text = profile.Id == 0 ? "" : profile.User;
            PasswordBox.Password = profile.Id == 0 ? "" : ProfileRepository.DecryptPassword(profile.EncryptedPassword);
            UserBox.IsReadOnly = profile.Id != 0;
            PasswordBox.IsEnabled = profile.Id == 0;
        }

        private void EditProfile_Click(object sender, RoutedEventArgs e)
        {
            if (ProfileBox.SelectedItem is not ConnectionProfile selected || selected.Id == 0) return;
            if (!ProfileSelectionEditor.EditSsh(this, selected)) return;
            var profiles = ProfileRepository.Load();
            ProfileBox.ItemsSource = profiles;
            ProfileBox.SelectedItem = profiles.FirstOrDefault(item => item.Id == selected.Id) ?? profiles.FirstOrDefault();
        }

        private async void Connect_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(HostBox.Text)) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Quick connect"), LocalizationService.Format("EnterHost")); return; }
            try
            {
                var hosts = ExpandHosts(HostBox.Text);
                if (hosts.Count == 0) throw new InvalidOperationException(LocalizationService.Format("EnterHost"));
                if (hosts.Count > 20 && !ModernMessageWindow.Confirm(this, LocalizationService.Text("Quick connect"), LocalizationService.Format("QuickHostWarning", hosts.Count), LocalizationService.Text("Continue"), ModernMessageKind.Warning)) return;
                if (Protocol != "RDP" && !await AcliSetupCoordinator.EnsureInstalledAsync(this)) return;
                ConnectButton.IsEnabled = false;
                var windowName = ContainingWindowBox.SelectedItem as string ?? "Quicklaunch";
                for (var index = 0; index < hosts.Count; index++)
                {
                    await LaunchHostAsync(hosts[index], windowName);
                    if (index < hosts.Count - 1) await Task.Delay(1000);
                }
                if (KeepOpenBox.IsChecked != true) Close();
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Quick connect"), LocalizationService.Format("RuntimeStartFailed", ex.Message), ModernMessageKind.Error); }
            finally { if (IsLoaded) ConnectButton.IsEnabled = true; }
        }

        private async Task LaunchHostAsync(string host, string windowName)
        {
            var route = (ConnectionRouteBox.SelectedItem as RelayRouteChoice)?.Id ?? "Default";
            var endpoint = await RelayTcpBridge.ResolveRouteAsync(host, int.TryParse(PortBox.Text, out var relayPort) ? relayPort : Protocol == "RDP" ? 3389 : Protocol == "Telnet" ? 23 : 22, route, default);
            if (Protocol == "RDP")
            {
                var settings = AppSettings.Load();
                var port = int.TryParse(PortBox.Text, out var parsedPort) ? parsedPort : 3389;
                if (string.Equals(settings.RdpEngine, "Integrated", StringComparison.OrdinalIgnoreCase) &&
                    IntegratedRdpService.TryOpen(host, endpoint.Host, endpoint.Port, UserBox.Text, PasswordBox.Password, settings.RdpResolution, out _)) return;
                ApplicationLifetimeService.Register(Process.Start("mstsc.exe", IntegratedRdpService.MstscArguments(endpoint.Host, endpoint.Port, settings.RdpResolution)), isActiveSession: true);
                return;
            }
            var target = Protocol == "Telnet" && !string.IsNullOrWhiteSpace(UserBox.Text)
                ? AcliProcessArguments.TelnetTarget(UserBox.Text, PasswordBox.Password, endpoint.Host)
                : endpoint.Host;
            var login = Protocol == "SSH" && !string.IsNullOrWhiteSpace(UserBox.Text) ? "-l " + AcliProcessArguments.SshLogin(UserBox.Text, PasswordBox.Password) + " " : "";
            var sockets = string.IsNullOrWhiteSpace(SocketsBox.Text) ? "" : "-s " + AcliProcessArguments.Quote(SocketsBox.Text) + " ";
            var mode = Protocol == "Terminal server" ? "-nt " : TransparentBox.IsChecked == true ? "-n " : "";
            var remoteCommand = mode + login + sockets + target + " " + endpoint.Port;
            var engine = AppSettings.Load().TerminalEngine;
            if (string.Equals(engine, "Integrated", StringComparison.OrdinalIgnoreCase)) IntegratedTerminalService.Open(windowName, host, remoteCommand, host);
            else AcliProcessArguments.StartConsoleZ(windowName, host, remoteCommand);
        }

        private static List<string> ExpandHosts(string input)
        {
            const int maximumHosts = 512;
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string inheritedIpPrefix = null;
            foreach (var value in Regex.Split(input ?? "", @"[,;\r\n]+"))
            {
                var token = NetworkAddress.NormalizeHost(value.Trim()); if (token.Length == 0) continue;
                if (inheritedIpPrefix != null && Regex.IsMatch(token, @"^\d{1,3}$")) token = inheritedIpPrefix + token;
                var match = Regex.Match(token, @"^(?<prefix>.*?)(?<start>\d+)\s*-\s*(?<end>\d+)$");
                if (!match.Success)
                {
                    AddHost(result, seen, token, maximumHosts);
                    inheritedIpPrefix = IpPrefix(token) ?? inheritedIpPrefix;
                    continue;
                }
                var prefix = match.Groups["prefix"].Value;
                var startText = match.Groups["start"].Value; var endText = match.Groups["end"].Value;
                if (!int.TryParse(startText, out var start) || !int.TryParse(endText, out var end)) { AddHost(result, seen, token, maximumHosts); continue; }
                inheritedIpPrefix = Regex.IsMatch(prefix, @"^(?:\d{1,3}\.){1,3}$") ? prefix : null;
                var step = start <= end ? 1 : -1; var width = Math.Max(startText.Length, endText.Length);
                for (var number = start; ; number += step)
                {
                    AddHost(result, seen, prefix + number.ToString("D" + width), maximumHosts);
                    if (number == end) break;
                }
            }
            return result;
        }

        private static string IpPrefix(string host)
        {
            if (!Regex.IsMatch(host ?? "", @"^(?:\d{1,3}\.){3}\d{1,3}$")) return null;
            return host.Substring(0, host.LastIndexOf('.') + 1);
        }

        private static void AddHost(ICollection<string> result, ISet<string> seen, string host, int maximumHosts)
        {
            if (!seen.Add(host)) return;
            if (result.Count >= maximumHosts) throw new InvalidOperationException(LocalizationService.Format("TooManyQuickHosts", maximumHosts));
            result.Add(host);
        }
        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}
