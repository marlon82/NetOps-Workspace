using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ACLISessionManager.Wpf.Services;

namespace ACLISessionManager.Wpf
{
    public partial class SettingsWindow
    {
        private TabItem relayTab;

        private void InitializeRelayControls() => UpdateRelayControls();

        private void UpdateRelayControls()
        {
            if (relayTab == null)
            {
                relayTab = new TabItem { Header = LocalizationService.Text("RELAYS"), Content = new RelaySettingsPanel() };
                SettingsTabs.Items.Add(relayTab);
            }
        }
    }

    public partial class SessionEditorWindow
    {
        private void InitializeSessionRelayRoute()
        {
            var route = Get("connectionroute", "Default");
            RelayRouteBox.ItemsSource = RelayRouteResolver.Choices(route);
            RelayRouteBox.SelectedItem = RelayRouteBox.Items.Cast<RelayRouteChoice>().FirstOrDefault(value => value.Id == route) ?? RelayRouteBox.Items[0];
            RelayRoutePanel.Visibility = Visibility.Visible;
        }
    }
}
