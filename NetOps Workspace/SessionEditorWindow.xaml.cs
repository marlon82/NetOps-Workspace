using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace NetOps.Workspace
{
    public partial class SessionEditorWindow : Window
    {
        private readonly SessionNode current, parent;
        private readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private bool loading;

        public SessionEditorWindow(SessionNode session, SessionNode target, bool clone = false)
        {
            InitializeComponent(); ThemeWindowManager.Prepare(this); current = clone ? null : session; parent = clone && session != null ? new SessionNode { IsFolder = true, FilePath = Path.GetDirectoryName(session.FilePath) } : target; loading = true;
            var profiles = ProfileRepository.Load(); ProfileBox.ItemsSource = profiles;
            var snmpProfiles = new[] { new SnmpProfile { Id = "", Name = "No profile" } }.Concat(SnmpProfileRepository.Load()).ToList(); SnmpProfileBox.ItemsSource = snmpProfiles;
            DeviceIconBox.SelectedIndex = 0;
            ContainingWindowBox.ItemsSource = new[] { "" }.Concat(new[] { "ACLI" }).Concat((AppSettings.Load().ContainingWindows ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var profileId = 0;
            if (session != null)
            {
                Heading.Text = clone ? "Clone session" : "Edit session";
                foreach (var line in File.ReadAllLines(session.FilePath, Encoding.Default)) { var separator = line.IndexOf('='); if (separator > 0) values[line.Substring(0, separator)] = line.Substring(separator + 1); }
                // A clone reads all connection data from the original INI, but must
                // keep the unique copy name prepared by the caller. Otherwise the
                // stored "name" value from the original silently replaces it.
                NameBox.Text = clone ? session.Name : Get("name", session.Name); DeviceTypeBox.Text = Get("switchtype", session.SwitchType); HostBox.Text = Get("host", session.Host); PortBox.Text = Get("port", session.Port.ToString()); SelectWebProtocol(Get("webprotocol", session.WebProtocol)); HttpsPortBox.Text = Get("httpsport", session.HttpsPort.ToString()); SelectProtocol(Get("prot", session.Protocol.ToString()));
                int.TryParse(Get("profile", "0"), out profileId); SocketsBox.Text = Get("sockets", ""); InteractiveBox.IsChecked = Get("interactive", "True").Equals("True", StringComparison.OrdinalIgnoreCase);
                ContainingWindowBox.Text = Get("containingwindow", session.ContainingWindow ?? "");
                SelectDeviceIcon(Get("deviceicon", session.DeviceIcon ?? "Automatic"));
                if (profileId == 0) { UserBox.Text = Get("username", ""); PassBox.Password = ProfileRepository.DecryptPassword(Get("password", "")); }
            }
            ProfileBox.SelectedItem = profiles.FirstOrDefault(profile => profile.Id == profileId) ?? profiles.First();
            var snmpProfileId = Get("snmpprofileid", session?.SnmpProfileId ?? "");
            SnmpProfileBox.SelectedItem = snmpProfiles.FirstOrDefault(profile => string.Equals(profile.Id, snmpProfileId, StringComparison.OrdinalIgnoreCase)) ?? snmpProfiles[0];
            TopologyPollingBox.IsChecked = !Get("topologypollingenabled", (session?.TopologyPollingEnabled ?? true).ToString()).Equals("False", StringComparison.OrdinalIgnoreCase);
            SelectTopologyPollingInterval(Get("topologypollingintervalminutes", session?.TopologyPollingIntervalMinutes?.ToString() ?? ""));
            InitializeSessionRelayRoute();
            ApplyTopologyPollingState();
            ApplyProfile(ProfileBox.SelectedItem as ConnectionProfile, false); loading = false;
            ApplyProtocolState();
        }

        private string Get(string key, string defaultValue) => values.TryGetValue(key, out var value) ? value : defaultValue;
        private void SelectDeviceIcon(string icon)
        {
            DeviceIconBox.SelectedItem = DeviceIconBox.Items.OfType<ComboBoxItem>().FirstOrDefault(item =>
                string.Equals(item.Tag?.ToString(), icon, StringComparison.OrdinalIgnoreCase)) ?? DeviceIconBox.Items[0];
        }
        private void SelectProtocol(string protocol) { ProtocolBox.SelectedIndex = protocol == "0" ? 1 : protocol == "3" ? 2 : protocol == "2" || protocol == "4" ? 3 : 0; }
        private void SelectWebProtocol(string protocol) { WebProtocolBox.SelectedIndex = string.Equals(protocol, "http", StringComparison.OrdinalIgnoreCase) ? 1 : 0; }
        private string WebProtocol => WebProtocolBox.SelectedIndex == 1 ? "http" : "https";
        private int? TopologyPollingInterval
        {
            get
            {
                var value = (TopologyPollingIntervalBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
                return int.TryParse(value, out var minutes) && minutes > 0 ? minutes : null;
            }
        }
        private void SelectTopologyPollingInterval(string value)
        {
            TopologyPollingIntervalBox.SelectedItem = TopologyPollingIntervalBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(item => string.Equals(item.Tag?.ToString() ?? "", value ?? "", StringComparison.OrdinalIgnoreCase))
                ?? TopologyPollingIntervalBox.Items[0];
        }
        private void TopologyPolling_Changed(object sender, RoutedEventArgs e) => ApplyTopologyPollingState();
        private void ApplyTopologyPollingState()
        {
            if (TopologyPollingIntervalBox != null) TopologyPollingIntervalBox.IsEnabled = TopologyPollingBox?.IsChecked == true;
        }
        private void WebProtocol_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (loading || HttpsPortBox == null) return;
            if (WebProtocolBox.SelectedIndex == 1 && HttpsPortBox.Text == "443") HttpsPortBox.Text = "80";
            else if (WebProtocolBox.SelectedIndex == 0 && HttpsPortBox.Text == "80") HttpsPortBox.Text = "443";
        }
        private string Protocol => ProtocolBox.SelectedIndex == 1 ? "0" : ProtocolBox.SelectedIndex == 2 ? "3" : ProtocolBox.SelectedIndex == 3 ? "4" : "1";
        private void Protocol_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (loading || PortBox == null) return;
            PortBox.Text = ProtocolBox.SelectedIndex == 1 ? "23" : ProtocolBox.SelectedIndex == 2 ? "3389" : ProtocolBox.SelectedIndex == 3 ? "7000" : "22";
            ApplyProtocolState();
        }
        private void ApplyProtocolState()
        {
            if (ProtocolBox == null || SshProfilePanel == null || SnmpProfilePanel == null || SessionBehaviorSection == null) return;
            var isRdp = ProtocolBox.SelectedIndex == 2;
            SshProfilePanel.IsEnabled = !isRdp;
            SnmpProfilePanel.IsEnabled = !isRdp;
            SessionBehaviorSection.Visibility = isRdp ? Visibility.Collapsed : Visibility.Visible;
            if (!isRdp) return;

            var wasLoading = loading;
            loading = true;
            if (ProfileBox.Items.Count > 0) ProfileBox.SelectedIndex = 0;
            if (SnmpProfileBox.Items.Count > 0) SnmpProfileBox.SelectedIndex = 0;
            loading = wasLoading;
            ApplyProfile(ProfileBox.SelectedItem as ConnectionProfile, false);
        }
        private void Profile_Changed(object sender, SelectionChangedEventArgs e) { if (!loading) ApplyProfile(ProfileBox.SelectedItem as ConnectionProfile, true); }
        private void SnmpProfile_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (EditSnmpProfileButton != null) EditSnmpProfileButton.IsEnabled = SnmpProfileBox.SelectedItem is SnmpProfile profile && !string.IsNullOrWhiteSpace(profile.Id);
        }
        private void ApplyProfile(ConnectionProfile profile, bool clearNoProfile)
        {
            if (profile == null || UserBox == null || PassBox == null) return;
            if (EditSshProfileButton != null) EditSshProfileButton.IsEnabled = profile.Id != 0;
            var editable = profile.Id == 0;
            UserBox.IsReadOnly = !editable; PassBox.IsHitTestVisible = editable; PassBox.Focusable = editable;
            if (!editable) { UserBox.Text = profile.User; PassBox.Password = ProfileRepository.DecryptPassword(profile.EncryptedPassword); }
            else if (clearNoProfile) { UserBox.Clear(); PassBox.Clear(); }
        }

        private void EditSshProfile_Click(object sender, RoutedEventArgs e)
        {
            if (ProfileBox.SelectedItem is not ConnectionProfile selected || !ProfileSelectionEditor.EditSsh(this, selected)) return;
            var profiles = ProfileRepository.Load();
            ProfileBox.ItemsSource = profiles;
            ProfileBox.SelectedItem = profiles.FirstOrDefault(profile => profile.Id == selected.Id) ?? profiles.FirstOrDefault();
            ApplyProfile(ProfileBox.SelectedItem as ConnectionProfile, false);
        }

        private void EditSnmpProfile_Click(object sender, RoutedEventArgs e)
        {
            if (SnmpProfileBox.SelectedItem is not SnmpProfile selected || !ProfileSelectionEditor.EditSnmp(this, selected)) return;
            var profiles = new[] { new SnmpProfile { Id = "", Name = "No profile" } }.Concat(SnmpProfileRepository.Load()).ToList();
            SnmpProfileBox.ItemsSource = profiles;
            SnmpProfileBox.SelectedItem = profiles.FirstOrDefault(profile => string.Equals(profile.Id, selected.Id, StringComparison.OrdinalIgnoreCase)) ?? profiles[0];
        }
        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(NameBox.Text) || string.IsNullOrWhiteSpace(HostBox.Text)) return;
            if (!int.TryParse(HttpsPortBox.Text, out var httpsPort) || httpsPort is < 1 or > 65535)
            {
                ModernMessageWindow.ShowMessage(this, "Web port", "Enter a Web port between 1 and 65535.", ModernMessageKind.Warning);
                HttpsPortBox.Focus(); HttpsPortBox.SelectAll(); return;
            }
            var root = NetOpsDataPath.Combine("Sessions");
            var folder = current != null ? Path.GetDirectoryName(current.FilePath) : parent == null ? root : parent.IsFolder ? parent.FilePath : Path.GetDirectoryName(parent.FilePath);
            Directory.CreateDirectory(folder); var file = current?.FilePath ?? Path.Combine(folder, Safe(NameBox.Text) + ".ini"); var profile = ProfileBox.SelectedItem as ConnectionProfile;
            if (current == null && File.Exists(file))
            {
                ModernMessageWindow.ShowMessage(this, "Session already exists", "A session with this name already exists in the selected folder. Choose a different name to avoid overwriting it.", ModernMessageKind.Warning);
                NameBox.Focus(); NameBox.SelectAll(); return;
            }
            var deviceIcon = (DeviceIconBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Automatic";
            var isRdp = ProtocolBox.SelectedIndex == 2;
            var snmpProfile = SnmpProfileBox.SelectedItem as SnmpProfile;
            File.WriteAllLines(file, new[] { "connectionroute=" + (RelayFeatureAccess.IsUnlocked ? (RelayRouteBox.SelectedItem as RelayRouteChoice)?.Id ?? "Default" : Get("connectionroute", "Default")), "name=" + NameBox.Text, "host=" + NetworkAddress.NormalizeHost(HostBox.Text), "port=" + PortBox.Text, "httpsport=" + httpsPort, "webprotocol=" + WebProtocol, "prot=" + Protocol, "profile=" + (isRdp ? 0 : profile?.Id ?? 0), "snmpprofileid=" + (isRdp ? "" : snmpProfile?.Id ?? ""), "discoverysshprofileid=" + Get("discoverysshprofileid", ""), "topologypollingenabled=" + (!isRdp && TopologyPollingBox.IsChecked == true), "topologypollingintervalminutes=" + (isRdp ? "" : TopologyPollingInterval?.ToString() ?? ""), "username=" + (isRdp || profile?.Id == 0 ? UserBox.Text : ""), "password=" + (isRdp || profile?.Id == 0 ? ProfileRepository.EncryptPassword(PassBox.Password) : ""), "interactive=" + (!isRdp && InteractiveBox.IsChecked == true), "sockets=" + (isRdp ? "" : SocketsBox.Text), "containingwindow=" + ContainingWindowBox.Text.Trim(), "terminalserver=" + Get("terminalserver", ""), "switchtype=" + DeviceTypeBox.Text, "deviceicon=" + deviceIcon, "softwareversion=" + Get("softwareversion", ""), "sysuptime=" + Get("sysuptime", ""), "syslocation=" + Get("syslocation", "") }, Encoding.Default);
            DialogResult = true;
        }
        private static string Safe(string value) { foreach (var character in Path.GetInvalidFileNameChars()) value = value.Replace(character, '_'); return value; }
        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
        private void RelayInfo_Click(object sender, RoutedEventArgs e) => new RelayHelpWindow { Owner = this }.ShowDialog();
    }
}
