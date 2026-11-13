using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using System;
using System.Linq;
using System.Windows;

namespace ACLISessionManager.Wpf
{
    public partial class FabricNavigatorProfileEditWindow : Window
    {
        readonly FabricNavigatorProfile profile;
        public FabricNavigatorProfileEditWindow(FabricNavigatorProfile value)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            profile = value;
            ServerBox.Text = value.Server;
            TokenBox.Password = value.Token ?? "";
            FolderBox.Text = value.Path;
            AllowUntrustedBox.IsChecked = value.AllowUntrustedCertificate;
            var route = string.IsNullOrWhiteSpace(value.ConnectionRoute) ? "Default" : value.ConnectionRoute;
            var choices = RelayRouteResolver.Choices(route);
            ConnectionRouteBox.ItemsSource = choices;
            ConnectionRouteBox.SelectedItem = choices.FirstOrDefault(item => string.Equals(item.Id, route, StringComparison.OrdinalIgnoreCase)) ?? choices.FirstOrDefault();
        }
        void Save_Click(object s, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(ServerBox.Text) || string.IsNullOrWhiteSpace(TokenBox.Password) || string.IsNullOrWhiteSpace(FolderBox.Text))
            {
                ModernMessageWindow.ShowMessage(this, "FabricNavigator profile", "Server, API token and sync folder are required.", ModernMessageKind.Warning);
                return;
            }
            profile.Server = ServerBox.Text.Trim();
            profile.Token = TokenBox.Password;
            profile.Path = FolderBox.Text.Trim();
            profile.ConnectionRoute = (ConnectionRouteBox.SelectedItem as RelayRouteChoice)?.Id ?? "Default";
            profile.AllowUntrustedCertificate = AllowUntrustedBox.IsChecked == true;
            DialogResult = true;
        }
        void Cancel_Click(object s, RoutedEventArgs e) => Close();
    }
}
