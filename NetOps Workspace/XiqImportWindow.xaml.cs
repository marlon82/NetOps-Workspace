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
    public partial class XiqImportWindow : Window
    {
        public XiqImportWindow() : this(null) { }

        public XiqImportWindow(XiqProfile preferred)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            var settings = AppSettings.Load();
            SaveProfile.IsChecked = settings.SaveXiqCredentials;
            SyncSnmpCredentials.IsChecked = settings.XiqSyncSnmpCredentials;
            ClearSessions.IsChecked = settings.XiqClearSessions;
            PreservePreferences.IsChecked = settings.XiqPreserveSessionPreferences;
            ImportProfiles.IsChecked = true;

            ReloadProfiles(preferred?.IP);
            if (Profiles.SelectedItem == null) SelectConnectionRoute(preferred?.ConnectionRoute);
            UpdateSessionPanel();
        }

        private void ReloadProfiles(string selectedIp = null)
        {
            var profiles = XiqProfileRepository.Load()
                .OrderBy(profile => profile.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            Profiles.ItemsSource = profiles;
            Profiles.SelectedItem = string.IsNullOrWhiteSpace(selectedIp)
                ? profiles.FirstOrDefault()
                : profiles.FirstOrDefault(item => string.Equals(item.IP, selectedIp, StringComparison.OrdinalIgnoreCase))
                    ?? profiles.FirstOrDefault();
            if (EditProfileButton != null) EditProfileButton.IsEnabled = Profiles.SelectedItem is XiqProfile;
            if (DeleteProfileButton != null) DeleteProfileButton.IsEnabled = Profiles.SelectedItem is XiqProfile;
        }

        private void Profiles_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (EditProfileButton != null) EditProfileButton.IsEnabled = Profiles.SelectedItem is XiqProfile;
            if (DeleteProfileButton != null) DeleteProfileButton.IsEnabled = Profiles.SelectedItem is XiqProfile;
            if (!(Profiles.SelectedItem is XiqProfile profile) || Server == null) return;
            ProfileName.Text = profile.DisplayName;
            Server.Text = profile.IP;
            User.Text = profile.User;
            Pass.Password = profile.Password;
            AcceptSelfSignedCertificate.IsChecked = profile.AcceptSelfSignedCertificate;
            Folder.Text = profile.Path;
            SelectConnectionRoute(profile.ConnectionRoute);
            SessionCreds.IsChecked = profile.SessionCreds;
            SessionUser.Text = profile.SessionUser;
            SessionPass.Password = profile.SessionPassword;
            ImportProfiles.IsChecked = profile.ImportProfiles;
            SetStatus("Ready to import", "Profile loaded. Test the selected route or start the import.", true);
        }

        private void NewProfile_Click(object sender, RoutedEventArgs e)
        {
            var profile = new XiqProfile
            {
                ImportProfiles = true,
                ConnectionRoute = "Default"
            };
            var dialog = new XiqProfileEditWindow(profile) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            var profiles = XiqProfileRepository.Load();
            profiles.RemoveAll(item => string.Equals(item.IP, profile.IP, StringComparison.OrdinalIgnoreCase));
            profiles.Add(profile);
            XiqProfileRepository.Save(profiles);
            ReloadProfiles(profile.IP);
            SetStatus("Profile created", profile.DisplayName + " is ready to import.", true);
        }

        private void EditProfile_Click(object sender, RoutedEventArgs e)
        {
            if (!(Profiles.SelectedItem is XiqProfile selectedProfile)) return;
            var originalIp = selectedProfile.IP;
            var dialog = new XiqProfileEditWindow(selectedProfile) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            var profiles = XiqProfileRepository.Load();
            profiles.RemoveAll(item => string.Equals(item.IP, originalIp, StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.IP, selectedProfile.IP, StringComparison.OrdinalIgnoreCase));
            profiles.Add(selectedProfile);
            XiqProfileRepository.Save(profiles);
            ReloadProfiles(selectedProfile.IP);
            SetStatus("Profile updated", selectedProfile.DisplayName + " is ready to import.", true);
        }

        private void DeleteProfile_Click(object sender, RoutedEventArgs e)
        {
            if (!(Profiles.SelectedItem is XiqProfile selectedProfile)) return;
            if (!ModernMessageWindow.Confirm(
                    this,
                    "Delete XIQ-SE profile",
                    "Delete profile " + selectedProfile.DisplayName + "?",
                    "Delete",
                    ModernMessageKind.Warning)) return;
            var profiles = XiqProfileRepository.Load();
            profiles.RemoveAll(item => string.Equals(item.IP, selectedProfile.IP, StringComparison.OrdinalIgnoreCase));
            XiqProfileRepository.Save(profiles);
            ReloadProfiles();
            if (Profiles.SelectedItem == null)
                SetStatus("No profile selected", "Create a profile or enter connection details.", false);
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
            if (Status == null) return;
            SetStatus("Ready to test", RouteDescription(), true);
        }

        private string RouteDescription()
        {
            var route = (ConnectionRouteBox.SelectedItem as RelayRouteChoice)?.Id ?? "Default";
            var relay = RelayRouteResolver.ResolveRoute(route);
            return relay == null ? "The XIQ-SE API will be contacted directly." : "The XIQ-SE API will be contacted through relay " + relay.Name + ".";
        }

        private void SessionCreds_Changed(object sender, RoutedEventArgs e) => UpdateSessionPanel();

        private void UpdateSessionPanel()
        {
            if (SessionPanel != null) SessionPanel.IsEnabled = SessionCreds.IsChecked == true;
        }

        private XiqProfile BuildProfile()
        {
            return new XiqProfile
            {
                Name = string.IsNullOrWhiteSpace(ProfileName.Text) ? Server.Text.Trim() : ProfileName.Text.Trim(),
                IP = Server.Text.Trim(),
                User = User.Text,
                Password = Pass.Password,
                AcceptSelfSignedCertificate = AcceptSelfSignedCertificate.IsChecked == true,
                Path = Folder.Text.Trim(),
                ConnectionRoute = (ConnectionRouteBox.SelectedItem as RelayRouteChoice)?.Id ?? "Default",
                SessionCreds = SessionCreds.IsChecked == true,
                SessionUser = SessionUser.Text,
                SessionPassword = SessionPass.Password,
                ImportProfiles = ImportProfiles.IsChecked == true,
                ClearSessionsBeforeSync = (Profiles.SelectedItem as XiqProfile)?.ClearSessionsBeforeSync,
                IgnoreDeviceFamilies = (Profiles.SelectedItem as XiqProfile)?.IgnoreDeviceFamilies,
                IgnoredDeviceFamilies = (Profiles.SelectedItem as XiqProfile)?.IgnoredDeviceFamilies,
                LastSyncUtc = (Profiles.SelectedItem as XiqProfile)?.LastSyncUtc
            };
        }

        private bool ValidateInput(bool requireFolder = true)
        {
            if (string.IsNullOrWhiteSpace(Server.Text) || string.IsNullOrWhiteSpace(User.Text) || string.IsNullOrWhiteSpace(Pass.Password) || (requireFolder && string.IsNullOrWhiteSpace(Folder.Text)))
            {
                SetStatus("Missing information", "Server, username, password" + (requireFolder ? " and import folder are required." : " are required."), false);
                return false;
            }
            return true;
        }

        private async void Test_Click(object sender, RoutedEventArgs e)
        {
            if (!ValidateInput(false)) return;
            SetBusy(true, "Testing connection", RouteDescription());
            try
            {
                var progress = new Progress<string>(message => Status.Text = message);
                await XiqImportService.TestConnectionAsync(BuildProfile(), progress);
                SetStatus("Connection verified", "XIQ-SE answered successfully through the selected route.", true);
            }
            catch (Exception ex)
            {
                SetStatus("Connection failed", ex.Message, false);
            }
            finally { SetBusy(false); }
        }

        private async void Import_Click(object sender, RoutedEventArgs e)
        {
            if (!ValidateInput()) return;
            var profile = BuildProfile();
            try
            {
                var settings = AppSettings.Load();
                settings.SaveXiqCredentials = SaveProfile.IsChecked == true;
                settings.XiqSyncSnmpCredentials = SyncSnmpCredentials.IsChecked == true;
                settings.XiqClearSessions = ClearSessions.IsChecked == true;
                settings.XiqPreserveSessionPreferences = PreservePreferences.IsChecked == true;
                settings.Save();

                if (SaveProfile.IsChecked == true) SaveOrUpdateProfile(profile);
                SetBusy(true, "Importing devices", "Connecting to XIQ-SE...");
                var progress = new Progress<string>(message => Status.Text = message);
                var result = await XiqImportService.ImportAsync(profile, progress);
                if (SaveProfile.IsChecked == true)
                {
                    profile.LastSyncUtc = DateTime.UtcNow;
                    SaveOrUpdateProfile(profile);
                }
                SetStatus("Import completed", ResultText(result.Imported, result.Skipped), true);
                DialogResult = true;
            }
            catch (Exception ex)
            {
                SetStatus("Import failed", ex.Message, false);
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Import XIQ-SE"), ex.Message, ModernMessageKind.Error);
            }
            finally { SetBusy(false); }
        }

        private static void SaveOrUpdateProfile(XiqProfile profile)
        {
            var profiles = XiqProfileRepository.Load();
            var old = profiles.FirstOrDefault(item => string.Equals(item.IP, profile.IP, StringComparison.OrdinalIgnoreCase));
            if (old != null) profiles.Remove(old);
            profiles.Add(profile);
            XiqProfileRepository.Save(profiles);
        }

        private void SetBusy(bool busy, string title = null, string text = null)
        {
            ImportButton.IsEnabled = !busy;
            TestButton.IsEnabled = !busy;
            ImportProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            Cursor = busy ? Cursors.Wait : Cursors.Arrow;
            if (title != null) StatusTitle.Text = title;
            if (text != null) Status.Text = text;
        }

        private void SetStatus(string title, string text, bool success)
        {
            StatusTitle.Text = title;
            Status.Text = text;
            StatusIcon.Text = success ? "✓" : "!";
            StatusIcon.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(success ? "#44D17A" : "#F05B67"));
        }

        private static string ResultText(int imported, int skipped) => imported + " sessions imported" + (skipped > 0 ? ", " + skipped + " skipped." : ".");
        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}
