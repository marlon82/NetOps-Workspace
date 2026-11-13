global using System.IO;
global using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

namespace ACLISessionManager.Wpf.Services
{
    internal static class ApplicationDataPath { public static string Root { get; } = Environment.GetEnvironmentVariable("NETOPS_RELAY_TEST_ROOT") ?? Path.Combine(Path.GetTempPath(), "NetOpsRelayVerification-" + Guid.NewGuid().ToString("N")); }
    internal static class RelayActivationStorage
    {
        public static string Root => Environment.GetEnvironmentVariable("NETOPS_RELAY_TEST_ACTIVATION_ROOT") ?? ApplicationDataPath.Root;
        public static System.Security.Cryptography.DataProtectionScope Scope => System.Security.Cryptography.DataProtectionScope.LocalMachine;
        public static void EnsureDirectory() => Directory.CreateDirectory(Root);
    }
    public sealed class AppSettings { public string Language => "en"; public string DataRoot => ApplicationDataPath.Root; public static AppSettings Load() => new AppSettings(); }

}
namespace ACLISessionManager.Wpf
{
    // Minimal dialog hosts exercising the production relay tab and route visibility integration.
    public partial class SettingsWindow : Window
    {
        public void SaveForVerification() { if (!normalWindow) throw new InvalidOperationException(); Saved = true; Close(); }
        internal TabControl SettingsTabs = new TabControl();
        public SettingsWindow()
        {
            var grid = new Grid(); var footer = new StackPanel(); Grid.SetRow(footer, 2); grid.Children.Add(SettingsTabs); grid.Children.Add(footer); Content = grid;
            InitializeRelayControls();
        }
        public int RelayTabCount => SettingsTabs.Items.Cast<TabItem>().Count(t => (string)t.Header == "RELAYS");
    }
    public partial class SessionEditorWindow : Window
    {
        internal StackPanel RelayRoutePanel = new StackPanel(); internal ComboBox RelayRouteBox = new ComboBox();
        private readonly string route;
        public SessionEditorWindow(string route) { this.route = route; RelayRoutePanel.Children.Add(RelayRouteBox); Content = RelayRoutePanel; InitializeSessionRelayRoute(); }
        private string Get(string key, string fallback) => key == "connectionroute" ? route : fallback;
        public bool RouteVisible => RelayRoutePanel.Visibility == Visibility.Visible;
    }
    internal enum ModernMessageKind { Information, Warning, Error, Question }
    internal static class ModernMessageWindow
    {
        public static void ShowMessage(Window owner, string title, string message, ModernMessageKind kind) => throw new Exception(message);
        public static bool Confirm(Window owner, string heading, string message, string acceptText = "Continue", ModernMessageKind kind = ModernMessageKind.Question) => false;
    }
    internal static class ThemeWindowManager
    {
        public static void Prepare(Window window) { }
        public static void Apply(Window window) { }
    }
}
