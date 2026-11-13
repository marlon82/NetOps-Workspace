using System;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;
using MibProfile = SnmpMibBrowser.SnmpProfile;

namespace ACLISessionManager.Wpf.Services
{
    public static class SnmpMibBrowserLauncher
    {
        public static Window Launch(string target = null)
        {
            SnmpMibBrowser.WindowHostIntegration.PrepareWindow = ThemeWindowManager.Prepare;
            var settings = AppSettings.Load();
            var profiles = SnmpProfileRepository.Load()
                .Where(profile => !string.IsNullOrWhiteSpace(profile.Name))
                .Select(profile => new MibProfile
                {
                    Name = profile.Name.Trim(),
                    Port = 161,
                    Timeout = Math.Clamp(settings.MibBrowserTimeoutMilliseconds, 100, 120000),
                    Version = NormalizeVersion(profile.Version),
                    Community = profile.Community ?? string.Empty,
                    User = profile.UserName ?? string.Empty,
                    AuthType = UsesAuthentication(profile.SecurityLevel) ? NormalizeAuthentication(profile.AuthenticationProtocol) : "Keine",
                    AuthPassword = profile.AuthenticationPassword ?? string.Empty,
                    PrivacyType = UsesPrivacy(profile.SecurityLevel) ? NormalizePrivacy(profile.PrivacyProtocol) : "Keine",
                    PrivacyPassword = profile.PrivacyPassword ?? string.Empty,
                    Context = string.Empty
                })
                .ToList();

            var mibIcon = BitmapFrame.Create(new Uri("pack://application:,,,/Resources/snmp-mib-browser.ico", UriKind.Absolute));
            var window = new SnmpMibBrowser.MainWindow(
                target,
                profiles,
                LocalizationService.Language ?? "en",
                settings.DarkMode,
                settings.MibBrowserLoadFolderOnStart ? settings.MibBrowserMibFolder : string.Empty,
                settings.MibBrowserTimeoutMilliseconds)
            {
                ShowInTaskbar = true,
                Topmost = false,
                Owner = null,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Icon = mibIcon
            };
            window.SourceInitialized += (_, __) =>
            {
                window.Icon = mibIcon;
                window.Topmost = false;
                TaskbarWindowIdentity.Set(window, "NetOps.Workspace.SnmpMibBrowser");
            };
            ThemeWindowManager.Apply(window);
            window.Show();
            return window;
        }

        private static string NormalizeVersion(string value) =>
            (value ?? string.Empty).Contains("3", StringComparison.OrdinalIgnoreCase) ? "v3" :
            (value ?? string.Empty).Contains("1", StringComparison.OrdinalIgnoreCase) ? "v1" : "v2c";

        private static bool UsesAuthentication(string securityLevel) =>
            !(securityLevel ?? string.Empty).Contains("noAuth", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(securityLevel, "community", StringComparison.OrdinalIgnoreCase);

        private static bool UsesPrivacy(string securityLevel) =>
            string.Equals((securityLevel ?? string.Empty).Trim(), "authPriv", StringComparison.OrdinalIgnoreCase);

        private static string NormalizeAuthentication(string value) => (value ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "MD5" => "MD5",
            "SHA" or "SHA1" or "SHA-1" => "SHA-1",
            "SHA256" or "SHA-256" or "SHA2-256" or "SHA-2-256" => "SHA-256",
            "SHA384" or "SHA-384" or "SHA2-384" or "SHA-2-384" => "SHA-384",
            "SHA512" or "SHA-512" or "SHA2-512" or "SHA-2-512" => "SHA-512",
            _ => "Keine"
        };

        private static string NormalizePrivacy(string value) => (value ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "DES" => "DES",
            "AES" or "AES128" or "AES-128" => "AES-128",
            "AES192" or "AES-192" => "AES-192",
            "AES256" or "AES-256" => "AES-256",
            _ => "Keine"
        };
    }
}
