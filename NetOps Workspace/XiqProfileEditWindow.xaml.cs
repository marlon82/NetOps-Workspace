using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NetOps.Workspace
{
    public partial class XiqProfileEditWindow : Window
    {
        private readonly XiqProfile profile;

        public XiqProfileEditWindow(XiqProfile value)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            profile = value;
            if (string.IsNullOrWhiteSpace(value.IP))
            {
                Title = "New XIQ-SE profile";
                ProfileHeading.Text = "New XIQ-SE profile";
            }
            ProfileName.Text = value.DisplayName;
            Ip.Text = value.IP;
            User.Text = value.User;
            Pass.Password = value.Password;
            AcceptSelfSignedCertificate.IsChecked = value.AcceptSelfSignedCertificate;
            Folder.Text = value.Path;
            SelectConnectionRoute(value.ConnectionRoute);
            UseSession.IsChecked = value.SessionCreds;
            SessionUser.Text = value.SessionUser;
            SessionPass.Password = value.SessionPassword;
            ImportProfiles.IsChecked = value.ImportProfiles;
            SelectOverride(ClearSessionsMode, value.ClearSessionsBeforeSync);
            SelectOverride(IgnoreFamiliesMode, value.IgnoreDeviceFamilies);
            IgnoredFamilies.Text = value.IgnoredDeviceFamilies ?? string.Empty;
            UpdateIgnoredFamiliesPanel();
            UpdateSessionPanel();
            UpdateRouteBadge();
        }

        private void SelectConnectionRoute(string route)
        {
            var selectedRoute = string.IsNullOrWhiteSpace(route) ? "Default" : route;
            var choices = RelayRouteResolver.Choices(selectedRoute);
            ConnectionRouteBox.ItemsSource = choices;
            ConnectionRouteBox.SelectedItem = choices.FirstOrDefault(choice => string.Equals(choice.Id, selectedRoute, StringComparison.OrdinalIgnoreCase)) ?? choices.FirstOrDefault();
        }

        private void ConnectionRouteBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (RouteStatus != null) UpdateRouteBadge();
        }

        private void UpdateRouteBadge()
        {
            var route = (ConnectionRouteBox.SelectedItem as RelayRouteChoice)?.Id ?? "Default";
            var relay = RelayRouteResolver.ResolveRoute(route);
            RouteStatus.Text = relay == null ? "Direct connection" : "Relay: " + relay.Name;
        }

        private void UseSession_Changed(object sender, RoutedEventArgs e) => UpdateSessionPanel();
        private void UpdateSessionPanel() { if (SessionPanel != null) SessionPanel.IsEnabled = UseSession.IsChecked == true; }
        private static void SelectOverride(ComboBox box, bool? value)
        {
            var tag = !value.HasValue ? "Inherit" : value.Value ? "Enabled" : "Disabled";
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(item => string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase));
        }
        private static bool? OverrideValue(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag?.ToString() switch { "Enabled" => true, "Disabled" => false, _ => null };
        private void IgnoreFamiliesMode_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateIgnoredFamiliesPanel();
        private void UpdateIgnoredFamiliesPanel() { if (IgnoredFamiliesPanel != null) IgnoredFamiliesPanel.IsEnabled = OverrideValue(IgnoreFamiliesMode) != false; }

        private XiqProfile BuildProfile()
        {
            return new XiqProfile
            {
                Name = string.IsNullOrWhiteSpace(ProfileName.Text) ? Ip.Text.Trim() : ProfileName.Text.Trim(),
                IP = Ip.Text.Trim(),
                User = User.Text,
                Password = Pass.Password,
                AcceptSelfSignedCertificate = AcceptSelfSignedCertificate.IsChecked == true,
                Path = Folder.Text,
                ConnectionRoute = (ConnectionRouteBox.SelectedItem as RelayRouteChoice)?.Id ?? "Default",
                SessionCreds = UseSession.IsChecked == true,
                SessionUser = SessionUser.Text,
                SessionPassword = SessionPass.Password,
                ImportProfiles = ImportProfiles.IsChecked == true,
                ClearSessionsBeforeSync = OverrideValue(ClearSessionsMode),
                IgnoreDeviceFamilies = OverrideValue(IgnoreFamiliesMode),
                IgnoredDeviceFamilies = IgnoredFamilies.Text?.Trim(),
                LastSyncUtc = profile.LastSyncUtc
            };
        }

        private async void Test_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(Ip.Text) || string.IsNullOrWhiteSpace(User.Text) || string.IsNullOrWhiteSpace(Pass.Password))
            {
                SetStatus("Missing information", "Server, username and password are required.", false);
                return;
            }
            TestButton.IsEnabled = false;
            TestProgress.Visibility = Visibility.Visible;
            Cursor = Cursors.Wait;
            SetStatus("Testing connection", "Contacting XIQ-SE through the selected route...", true);
            try
            {
                var progress = new Progress<string>(message => StatusText.Text = message);
                await XiqImportService.TestConnectionAsync(BuildProfile(), progress);
                SetStatus("Connection verified", "XIQ-SE answered successfully through the selected route.", true);
            }
            catch (Exception ex) { SetStatus("Connection failed", ex.Message, false); }
            finally { TestButton.IsEnabled = true; TestProgress.Visibility = Visibility.Collapsed; Cursor = Cursors.Arrow; }
        }

        private void SetStatus(string title, string text, bool success)
        {
            StatusTitle.Text = title;
            StatusText.Text = text;
            StatusIcon.Text = success ? "✓" : "!";
            StatusIcon.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(success ? "#44D17A" : "#F05B67"));
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(Ip.Text)) { SetStatus("Missing information", "Server / IP is required.", false); return; }
            var updated = BuildProfile();
            var credentialError = XiqProfileValidation.SeparateSessionCredentialsError(updated);
            if (credentialError != null)
            {
                SetStatus("Missing session credentials", credentialError, false);
                SessionUser.Focus();
                return;
            }
            profile.IP = updated.IP;
            profile.Name = updated.Name;
            profile.User = updated.User;
            profile.Password = updated.Password;
            profile.AcceptSelfSignedCertificate = updated.AcceptSelfSignedCertificate;
            profile.Path = updated.Path;
            profile.ConnectionRoute = updated.ConnectionRoute;
            profile.SessionCreds = updated.SessionCreds;
            profile.SessionUser = updated.SessionUser;
            profile.SessionPassword = updated.SessionPassword;
            profile.ImportProfiles = updated.ImportProfiles;
            profile.ClearSessionsBeforeSync = updated.ClearSessionsBeforeSync;
            profile.IgnoreDeviceFamilies = updated.IgnoreDeviceFamilies;
            profile.IgnoredDeviceFamilies = updated.IgnoredDeviceFamilies;
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}
