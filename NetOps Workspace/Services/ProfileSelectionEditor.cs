using ACLISessionManager.Wpf.Models;
using System;
using System.Linq;
using System.Windows;

namespace ACLISessionManager.Wpf.Services
{
    /// <summary>
    /// Opens the existing profile editors from profile selection controls and
    /// persists the edited profile in its matching repository.
    /// </summary>
    public static class ProfileSelectionEditor
    {
        public static bool EditSsh(Window owner, ConnectionProfile profile)
        {
            if (profile == null || profile.Id == 0) return false;
            if (new ProfileEditWindow(profile) { Owner = owner }.ShowDialog() != true) return false;

            var profiles = ProfileRepository.Load().Where(item => item.Id != 0).ToList();
            var index = profiles.FindIndex(item => item.Id == profile.Id);
            if (index >= 0) profiles[index] = profile; else profiles.Add(profile);
            ProfileRepository.Save(profiles);
            return true;
        }

        public static bool EditSnmp(Window owner, SnmpProfile profile)
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.Id)) return false;
            var clone = Clone(profile);
            var editor = new SnmpProfileEditWindow(clone) { Owner = owner };
            if (editor.ShowDialog() != true) return false;

            var profiles = SnmpProfileRepository.Load();
            var index = profiles.FindIndex(item => string.Equals(item.Id, profile.Id, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) profiles[index] = editor.Profile; else profiles.Add(editor.Profile);
            SnmpProfileRepository.Save(profiles);
            return true;
        }

        public static bool EditXiq(Window owner, XiqProfile profile)
        {
            if (profile == null) return false;
            var oldIp = profile.IP;
            var oldPath = profile.Path;
            var oldName = profile.Name;
            if (new XiqProfileEditWindow(profile) { Owner = owner }.ShowDialog() != true) return false;

            var profiles = XiqProfileRepository.Load();
            var index = profiles.FindIndex(item =>
                string.Equals(item.IP, oldIp, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(item.Path ?? "", oldPath ?? "", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(item.Name ?? "", oldName ?? "", StringComparison.OrdinalIgnoreCase));
            if (index >= 0) profiles[index] = profile; else profiles.Add(profile);
            XiqProfileRepository.Save(profiles);
            return true;
        }

        public static bool EditFabricNavigator(Window owner, FabricNavigatorProfile profile)
        {
            if (profile == null) return false;
            var oldServer = profile.Server;
            var oldPath = profile.Path;
            if (new FabricNavigatorProfileEditWindow(profile) { Owner = owner }.ShowDialog() != true) return false;

            var profiles = FabricNavigatorProfileRepository.Load();
            var index = profiles.FindIndex(item =>
                string.Equals(item.Server, oldServer, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(item.Path ?? "", oldPath ?? "", StringComparison.OrdinalIgnoreCase));
            if (index >= 0) profiles[index] = profile; else profiles.Add(profile);
            FabricNavigatorProfileRepository.Save(profiles);
            return true;
        }

        private static SnmpProfile Clone(SnmpProfile profile) => new SnmpProfile
        {
            Id = profile.Id,
            Name = profile.Name,
            Version = profile.Version,
            Community = profile.Community,
            UserName = profile.UserName,
            SecurityLevel = profile.SecurityLevel,
            AuthenticationProtocol = profile.AuthenticationProtocol,
            AuthenticationPassword = profile.AuthenticationPassword,
            PrivacyProtocol = profile.PrivacyProtocol,
            PrivacyPassword = profile.PrivacyPassword,
            SynchronizationSource = profile.SynchronizationSource,
            SynchronizationId = profile.SynchronizationId,
            UseForDiscovery = profile.UseForDiscovery
        };
    }
}
