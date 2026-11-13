using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ACLISessionManager.Wpf
{
    public partial class BulkSessionEditWindow : Window
    {
        public bool ChangeProtocol => ChangeProtocolBox.IsChecked == true;
        public int Protocol => ProtocolBox.SelectedIndex == 1 ? 0 : ProtocolBox.SelectedIndex == 2 ? 3 : ProtocolBox.SelectedIndex == 3 ? 4 : 1;
        public bool ChangePort => ChangePortBox.IsChecked == true;
        public int Port { get; private set; }
        public bool ChangeHost => ChangeHostBox.IsChecked == true;
        public string Host => NetworkAddress.NormalizeHost(HostBox.Text);
        public bool ChangeDeviceType => ChangeDeviceTypeBox.IsChecked == true;
        public string DeviceType => DeviceTypeBox.Text;
        public bool ChangeInteractive => ChangeInteractiveBox.IsChecked == true;
        public bool Interactive => (InteractiveBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() != "false";
        public bool ChangeSockets => ChangeSocketsBox.IsChecked == true;
        public string Sockets => SocketsBox.Text;
        public bool ChangeContainingWindow => ChangeContainingWindowBox.IsChecked == true;
        public string ContainingWindow => ContainingWindowBox.Text.Trim();
        public bool ChangeConnectionRoute => ChangeConnectionRouteBox.IsChecked == true;
        public string ConnectionRoute => (ConnectionRouteBox.SelectedItem as RelayRouteChoice)?.Id ?? "Default";
        public string AuthenticationMode => (AuthenticationModeBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "keep";
        public ConnectionProfile SelectedProfile => ProfileBox.SelectedItem as ConnectionProfile;
        public string Username => UserBox.Text;
        public string Password => PasswordBox.Password;

        public BulkSessionEditWindow(IReadOnlyList<SessionNode> sessions)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            var profiles = ProfileRepository.Load().Where(profile => profile.Id != 0).ToList();
            ProfileBox.ItemsSource = profiles; if (profiles.Count > 0) ProfileBox.SelectedIndex = 0;
            var routeChoices = RelayRouteResolver.Choices("Default");
            ConnectionRouteBox.ItemsSource = routeChoices;
            ConnectionRouteBox.SelectedItem = routeChoices.FirstOrDefault(choice => choice.Id == "Default") ?? routeChoices.FirstOrDefault();
            ContainingWindowBox.ItemsSource = new[] { "" }.Concat(new[] { "ACLI" }).Concat((AppSettings.Load().ContainingWindows ?? "").Split(new[] { ';' }, System.StringSplitOptions.RemoveEmptyEntries)).Distinct(System.StringComparer.OrdinalIgnoreCase).ToList();
            SubtitleText.Text = LocalizationService.Format("BulkEditCount", sessions.Count);
            UpdateState();
        }

        private void Options_Changed(object sender, RoutedEventArgs e) => UpdateState();
        private void UpdateState()
        {
            if (ProtocolBox == null || PortBox == null || ChangeHostBox == null || HostBox == null || ChangeDeviceTypeBox == null || DeviceTypeBox == null || ChangeInteractiveBox == null || InteractiveBox == null || ChangeSocketsBox == null || SocketsBox == null || ChangeContainingWindowBox == null || ContainingWindowBox == null || ChangeConnectionRouteBox == null || ConnectionRouteBox == null || AuthenticationModeBox == null || ProfilePanel == null || CredentialsPanel == null || ApplyButton == null || ValidationText == null) return;
            ProtocolBox.IsEnabled = ChangeProtocol;
            PortBox.IsEnabled = ChangePort;
            HostBox.IsEnabled = ChangeHost;
            DeviceTypeBox.IsEnabled = ChangeDeviceType;
            InteractiveBox.IsEnabled = ChangeInteractive;
            SocketsBox.IsEnabled = ChangeSockets;
            ContainingWindowBox.IsEnabled = ChangeContainingWindow;
            ConnectionRouteBox.IsEnabled = ChangeConnectionRoute;
            ProfilePanel.IsEnabled = AuthenticationMode == "profile";
            CredentialsPanel.IsEnabled = AuthenticationMode == "direct";
            var validPort = !ChangePort || (int.TryParse(PortBox.Text, out var port) && port >= 1 && port <= 65535);
            var validHost = !ChangeHost || (!string.IsNullOrWhiteSpace(HostBox.Text) && HostBox.Text.IndexOfAny(new[] { '\r', '\n' }) < 0);
            var validProfile = AuthenticationMode != "profile" || SelectedProfile != null;
            Port = validPort && ChangePort ? int.Parse(PortBox.Text) : 0;
            ValidationText.Text = !validHost ? LocalizationService.Format("BulkHostRequired") : !validPort ? LocalizationService.Format("BulkPortInvalid") : !validProfile ? LocalizationService.Format("BulkProfileRequired") : "";
            ApplyButton.IsEnabled = validHost && validPort && validProfile && (ChangeProtocol || ChangeHost || ChangePort || ChangeDeviceType || ChangeInteractive || ChangeSockets || ChangeContainingWindow || ChangeConnectionRoute || AuthenticationMode != "keep");
        }

        private void Apply_Click(object sender, RoutedEventArgs e) { UpdateState(); if (ApplyButton.IsEnabled) DialogResult = true; }
        private void EditProfile_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedProfile is not ConnectionProfile selected || !ProfileSelectionEditor.EditSsh(this, selected)) return;
            var profiles = ProfileRepository.Load().Where(profile => profile.Id != 0).ToList();
            ProfileBox.ItemsSource = profiles;
            ProfileBox.SelectedItem = profiles.FirstOrDefault(profile => profile.Id == selected.Id) ?? profiles.FirstOrDefault();
        }
        private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    }
}
