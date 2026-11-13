using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ACLISessionManager.Wpf
{
    public partial class SnmpCheckerWindow : Window
    {
        readonly List<SnmpProfile> profiles = new();
        CancellationTokenSource cancellation;

        public SnmpCheckerWindow(string initialTarget = null, string initialProfileId = null, string initialRouteId = null)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            SourceInitialized += (_, __) =>
            {
                ThemeWindowManager.Apply(this);
                TaskbarWindowIdentity.Set(this, "NetOps.Workspace.SnmpChecker");
            };
            Loaded += (_, __) =>
            {
                LocalizationService.Apply(this);
                ReloadProfiles(initialProfileId);
                ReloadConnectionRoutes(initialRouteId);
                UpdateCredentialUi();
                if (!string.IsNullOrWhiteSpace(initialTarget)) HostBox.Text = initialTarget;
                HostBox.Focus();
            };
            Closed += (_, __) => cancellation?.Cancel();
        }

        void ReloadConnectionRoutes(string preferredId = null)
        {
            preferredId = string.IsNullOrWhiteSpace(preferredId) ? "Default" : preferredId;
            var choices = RelayRouteResolver.Choices(preferredId);
            ConnectionRouteBox.ItemsSource = choices;
            ConnectionRouteBox.SelectedItem = choices.FirstOrDefault(choice =>
                string.Equals(choice.Id, preferredId, StringComparison.OrdinalIgnoreCase))
                ?? choices.FirstOrDefault(choice => string.Equals(choice.Id, "Default", StringComparison.OrdinalIgnoreCase))
                ?? choices.FirstOrDefault();
        }

        void ReloadProfiles(string preferredId = null)
        {
            preferredId ??= (ProfileBox.SelectedItem as SnmpProfile)?.Id;
            profiles.Clear();
            profiles.AddRange(SnmpProfileRepository.Load().OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase));
            ProfileBox.ItemsSource = null;
            ProfileBox.ItemsSource = profiles;
            ProfileBox.SelectedItem = profiles.FirstOrDefault(x => x.Id == preferredId)
                ?? profiles.FirstOrDefault(x => x.UseForDiscovery)
                ?? profiles.FirstOrDefault();
        }

        async void Check_Click(object sender, RoutedEventArgs e) => await RunCheckAsync();

        async Task RunCheckAsync()
        {
            if (string.IsNullOrWhiteSpace(HostBox.Text))
            {
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Check input"), LocalizationService.Text("Enter a host name or IP address."), ModernMessageKind.Warning);
                return;
            }
            if (!int.TryParse(PortBox.Text, out var port) || port < 1 || port > 65535)
            {
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Check input"), LocalizationService.Text("Enter a valid UDP port between 1 and 65535."), ModernMessageKind.Warning);
                return;
            }
            var profile = ResolveProfile();
            if (profile == null) return;
            var oid = OidBox.SelectedItem is ComboBoxItem selectedOid
                && selectedOid.Tag is string selectedValue
                ? selectedValue
                : (OidBox.Text ?? "").Trim().TrimStart('.');
            if (string.IsNullOrWhiteSpace(oid) || oid.Split('.').Any(x => !int.TryParse(x, out _)))
            {
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Check input"), LocalizationService.Text("Enter a numeric OID, for example 1.3.6.1.2.1.1.1.0."), ModernMessageKind.Warning);
                return;
            }

            var timeoutSeconds = double.Parse(((ComboBoxItem)TimeoutBox.SelectedItem).Tag.ToString(), System.Globalization.CultureInfo.InvariantCulture);
            var retries = int.Parse(((ComboBoxItem)RetriesBox.SelectedItem).Content.ToString());
            cancellation?.Cancel();
            cancellation = new CancellationTokenSource();
            SetRunning(true);
            StatusText.Text = LocalizationService.Text("Checking...");
            ResultBox.Text = string.Format(LocalizationService.Text("Sending an SNMP GET request to {0}:{1}..."), HostBox.Text.Trim(), port);
            StatusDot.Fill = FindResource("AccentBrush") as Brush;
            DurationText.Text = "";
            DetailsPanel.Visibility = Visibility.Collapsed;

            try
            {
                using var route = RelayOperationContext.ForRoute(
                    (ConnectionRouteBox.SelectedItem as RelayRouteChoice)?.Id ?? "Default");
                var result = await SnmpTopologyDiscoveryService.CheckAsync(
                    HostBox.Text.Trim(), port, profile, oid, TimeSpan.FromSeconds(timeoutSeconds), retries, cancellation.Token);
                ShowResult(result);
            }
            catch (OperationCanceledException)
            {
                StatusText.Text = LocalizationService.Text("Cancelled");
                ResultBox.Text = LocalizationService.Text("The SNMP check was cancelled.");
                StatusDot.Fill = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            }
            catch (Exception ex)
            {
                StatusText.Text = LocalizationService.Text("SNMP request failed");
                ResultBox.Text = ex.GetBaseException().Message;
                StatusDot.Fill = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            }
            finally { SetRunning(false); }
        }

        void ShowResult(SnmpCheckResult result)
        {
            DetailsPanel.Visibility = Visibility.Visible;
            DestinationText.Text = $"{result.TargetAddress}:{result.Port}";
            ProfileText.Text = $"{result.ProfileName} · {result.Version}";
            AttemptsText.Text = result.Attempts.ToString();
            DurationText.Text = result.DurationMilliseconds + " ms";
            if (result.Success)
            {
                StatusText.Text = LocalizationService.Text("SNMP response received");
                StatusDot.Fill = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                ResultBox.Text = $"{result.Oid} = {result.Value}\r\n\r\n{LocalizationService.Text("Data type")}: {result.ValueType}";
            }
            else
            {
                StatusText.Text = LocalizationService.Text("SNMP request failed");
                StatusDot.Fill = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                ResultBox.Text = result.Error;
            }
        }

        void SetRunning(bool running)
        {
            Progress.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            CheckButton.IsEnabled = !running;
            HostBox.IsEnabled = PortBox.IsEnabled = ProfileBox.IsEnabled = CredentialSourceBox.IsEnabled = OidBox.IsEnabled = TimeoutBox.IsEnabled = RetriesBox.IsEnabled = ConnectionRouteBox.IsEnabled = !running;
            ManualCredentialsPanel.IsEnabled = !running;
            CancelButton.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        }

        void Cancel_Click(object sender, RoutedEventArgs e) => cancellation?.Cancel();
        void HostBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; _ = RunCheckAsync(); } }
        void ManageProfiles_Click(object sender, RoutedEventArgs e)
        {
            if (ProfileBox.SelectedItem is not SnmpProfile selected || !ProfileSelectionEditor.EditSnmp(this, selected)) return;
            ReloadProfiles(selected.Id);
        }

        void CredentialSourceBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateCredentialUi();
        void ManualVersionBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateCredentialUi();
        void ManualSecurityBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateCredentialUi();

        void UpdateCredentialUi()
        {
            if (!IsInitialized) return;

            var manual = SelectedTag(CredentialSourceBox) == "manual";
            StoredProfilePanel.Visibility = manual ? Visibility.Collapsed : Visibility.Visible;
            ManualCredentialsPanel.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;

            var version3 = SelectedTag(ManualVersionBox) == "SNMPv3";
            ManualCommunityPanel.Visibility = version3 ? Visibility.Collapsed : Visibility.Visible;
            ManualUserPanel.Visibility = version3 ? Visibility.Visible : Visibility.Collapsed;
            ManualSecurityPanel.Visibility = version3 ? Visibility.Visible : Visibility.Collapsed;

            var security = SelectedTag(ManualSecurityBox) ?? "noAuthNoPriv";
            var authentication = version3 && security != "noAuthNoPriv";
            var privacy = version3 && security == "authPriv";
            ManualAuthProtocolPanel.Visibility = authentication ? Visibility.Visible : Visibility.Collapsed;
            ManualAuthPasswordPanel.Visibility = authentication ? Visibility.Visible : Visibility.Collapsed;
            ManualPrivacyPanel.Visibility = privacy ? Visibility.Visible : Visibility.Collapsed;
        }

        SnmpProfile ResolveProfile()
        {
            if (SelectedTag(CredentialSourceBox) != "manual")
            {
                if (ProfileBox.SelectedItem is SnmpProfile storedProfile) return storedProfile;
                ShowCredentialWarning("Create or select an SNMP profile first.");
                return null;
            }

            var version = SelectedTag(ManualVersionBox) ?? "SNMPv2c";
            if (version != "SNMPv3")
            {
                if (string.IsNullOrWhiteSpace(ManualCommunityBox.Password))
                {
                    ShowCredentialWarning("Enter an SNMP community.");
                    ManualCommunityBox.Focus();
                    return null;
                }

                return new SnmpProfile
                {
                    Id = "manual-" + Guid.NewGuid().ToString("N"),
                    Name = "Manual credentials",
                    Version = version,
                    Community = ManualCommunityBox.Password,
                    SecurityLevel = "community",
                    UseForDiscovery = false,
                };
            }

            var userName = ManualUserBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(userName))
            {
                ShowCredentialWarning("Enter an SNMPv3 user name.");
                ManualUserBox.Focus();
                return null;
            }

            var securityLevel = SelectedTag(ManualSecurityBox) ?? "noAuthNoPriv";
            if (securityLevel != "noAuthNoPriv" && string.IsNullOrWhiteSpace(ManualAuthPasswordBox.Password))
            {
                ShowCredentialWarning("Enter the authentication passphrase.");
                ManualAuthPasswordBox.Focus();
                return null;
            }
            if (securityLevel == "authPriv" && string.IsNullOrWhiteSpace(ManualPrivacyPasswordBox.Password))
            {
                ShowCredentialWarning("Enter the privacy passphrase.");
                ManualPrivacyPasswordBox.Focus();
                return null;
            }

            return new SnmpProfile
            {
                Id = "manual-" + Guid.NewGuid().ToString("N"),
                Name = "Manual credentials",
                Version = "SNMPv3",
                UserName = userName,
                SecurityLevel = securityLevel,
                AuthenticationProtocol = SelectedContent(ManualAuthProtocolBox) ?? "SHA-256",
                AuthenticationPassword = ManualAuthPasswordBox.Password,
                PrivacyProtocol = SelectedContent(ManualPrivacyProtocolBox) ?? "AES-128",
                PrivacyPassword = ManualPrivacyPasswordBox.Password,
                UseForDiscovery = false,
            };
        }

        void ShowCredentialWarning(string message) =>
            ModernMessageWindow.ShowMessage(this, LocalizationService.Text("SNMP Checker"), LocalizationService.Text(message), ModernMessageKind.Warning);

        static string SelectedTag(ComboBox box) => (box?.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        static string SelectedContent(ComboBox box) => (box?.SelectedItem as ComboBoxItem)?.Content?.ToString();
    }
}
