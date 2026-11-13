using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;

namespace ACLISessionManager.Wpf
{
    internal static class RelaySetupIntegration
    {
        public static void UpdateMenu(ContextMenu menu, SessionNode node, Window owner, bool multiple = false)
        {
            foreach (var old in menu.Items.OfType<MenuItem>().Where(item => Equals(item.Tag, "NetOpsRelaySetup")).ToList()) menu.Items.Remove(old);
            if (multiple || !RelayFeatureAccess.IsUnlocked || !RelaySetupService.Supports(node)) return;
            var update = RelayProfileRepository.Load().Any(profile =>
                System.Uri.TryCreate(profile.ApiUrl, System.UriKind.Absolute, out var endpoint)
                && string.Equals(NetworkAddress.NormalizeHost(endpoint.Host), NetworkAddress.NormalizeHost(node.Host), System.StringComparison.OrdinalIgnoreCase));
            var entry = new MenuItem { Header = LocalizationService.Text(update ? "Update NetOps Relay…" : "Set up NetOps Relay…"), Tag = "NetOpsRelaySetup" };
            entry.Icon = new TextBlock { Text = update ? "\uE895" : "\uE896", FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets") };
            entry.Click += (_, __) =>
            {
                if (!RelayFeatureAccess.IsUnlocked || !RelaySetupService.Supports(node)) return;
                var host = NetworkAddress.NormalizeHost(node.Host);
                RelayWizardWindowManager.Show(
                    "linux:" + host + ":" + (update ? "update" : "install"),
                    owner,
                    () => new RelaySetupWindow(node, update));
            };
            menu.Items.Add(entry);
        }
    }
}
