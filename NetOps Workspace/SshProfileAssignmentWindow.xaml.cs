using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ACLISessionManager.Wpf
{
    public partial class SshProfileAssignmentWindow : Window
    {
        public ConnectionProfile SelectedProfile => ProfileBox.SelectedItem as ConnectionProfile;
        public bool UsesDirectCredentials => DirectModeButton.IsChecked == true;
        public string DirectUsername => UsernameBox.Text?.Trim() ?? string.Empty;
        public string DirectPassword => DirectPasswordBox.Password ?? string.Empty;

        public SshProfileAssignmentWindow(
            string deviceName,
            string host,
            int? currentProfileId,
            string directUsername = null,
            string encryptedDirectPassword = null)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            SourceInitialized += (_, __) => ThemeWindowManager.Apply(this);
            DeviceText.Text = string.IsNullOrWhiteSpace(host) ? deviceName : deviceName + "  ·  " + host;
            var profiles = ProfileRepository.Load()
                .Where(profile => profile.Id > 0 && !string.IsNullOrWhiteSpace(profile.User))
                .OrderBy(profile => profile.Name, System.StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            ProfileBox.ItemsSource = profiles;
            ProfileBox.SelectedItem = profiles.FirstOrDefault(profile => profile.Id == currentProfileId) ?? profiles.FirstOrDefault();
            UsernameBox.Text = directUsername ?? string.Empty;
            DirectPasswordBox.Password = ProfileRepository.DecryptPassword(encryptedDirectPassword ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(directUsername) || (currentProfileId == null && profiles.Count == 0))
                DirectModeButton.IsChecked = true;
            UpdateCredentialMode();
        }

        void CredentialMode_Changed(object sender, RoutedEventArgs e)
        {
            if (ProfilePanel != null && DirectCredentialsPanel != null)
                UpdateCredentialMode();
        }

        void ProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (EditProfileButton != null) EditProfileButton.IsEnabled = SelectedProfile != null;
        }

        void EditProfile_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedProfile is not ConnectionProfile selected || !ProfileSelectionEditor.EditSsh(this, selected)) return;
            var profiles = ProfileRepository.Load().Where(profile => profile.Id > 0 && !string.IsNullOrWhiteSpace(profile.User)).OrderBy(profile => profile.Name, System.StringComparer.CurrentCultureIgnoreCase).ToList();
            ProfileBox.ItemsSource = profiles;
            ProfileBox.SelectedItem = profiles.FirstOrDefault(profile => profile.Id == selected.Id) ?? profiles.FirstOrDefault();
        }

        void UpdateCredentialMode()
        {
            var direct = UsesDirectCredentials;
            ProfilePanel.Visibility = direct ? Visibility.Collapsed : Visibility.Visible;
            DirectCredentialsPanel.Visibility = direct ? Visibility.Visible : Visibility.Collapsed;
        }

        void Assign_Click(object sender, RoutedEventArgs e)
        {
            if (UsesDirectCredentials)
            {
                if (string.IsNullOrWhiteSpace(DirectUsername) || string.IsNullOrEmpty(DirectPassword))
                {
                    ModernMessageWindow.ShowMessage(this, "Assign SSH credentials", "Enter a username and password.", ModernMessageKind.Warning);
                    return;
                }
            }
            else if (SelectedProfile == null)
            {
                ModernMessageWindow.ShowMessage(this, "Assign SSH profile", "No usable SSH profile is available.", ModernMessageKind.Warning);
                return;
            }
            DialogResult = true;
        }

        void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}
