using ACLISessionManager.Wpf.Services;
using Microsoft.Win32;
using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ACLISessionManager.Wpf
{
    internal sealed class WindowsRelaySetupWindow : Window
    {
        readonly CancellationTokenSource stop = new();
        readonly StackPanel content = new();
        readonly RadioButton localMode = new() { Content = "Install on this Windows computer", GroupName = "WindowsRelayInstallMode", IsChecked = true };
        readonly RadioButton remoteMode = new() { Content = "Install on another Windows computer through WinRM", GroupName = "WindowsRelayInstallMode" };
        readonly TextBox installer = new(), profileName = new() { Text = "Windows Relay" }, remoteHost = new(), certificateHost = new();
        readonly TextBox targetNetworks = new(), clientNetworks = new(), apiPort = new() { Text = "7443" }, remoteUser = new(), winRmPort = new() { Text = "5985" };
        readonly PasswordBox pfxPassword = new(), pfxRepeat = new(), remotePassword = new();
        readonly CheckBox currentCredentials = new() { Content = "Use my current Windows credentials", IsChecked = true };
        readonly CheckBox winRmSsl = new() { Content = "Use WinRM over HTTPS" };
        readonly TextBlock heading = new() { FontSize = 24, FontWeight = FontWeights.SemiBold };
        readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
        readonly ProgressBar progress = new() { Height = 8, IsIndeterminate = true, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 14, 0, 0) };
        readonly Button back = new() { Content = "Back" }, next = new() { Content = "Next" }, cancel = new() { Content = "Cancel" };
        int page;
        bool busy;
        bool complete;
        bool connectionTestSucceeded;
        RelayInstallerRelease release;

        public RelayProfile InstalledProfile { get; private set; }

        public WindowsRelaySetupWindow()
        {
            Title = "Install Windows Relay";
            Width = 800; Height = 780; MinWidth = 690; MinHeight = 620;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; Topmost = false;
            SetResourceReference(BackgroundProperty, "WindowBrush"); SetResourceReference(ForegroundProperty, "TextBrush");
            ThemeWindowManager.Prepare(this);

            var root = new DockPanel { Margin = new Thickness(24) };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            foreach (var button in new[] { back, next, cancel }) { button.MinWidth = 92; button.Padding = new Thickness(14, 7, 14, 7); button.Margin = new Thickness(8, 0, 0, 0); actions.Children.Add(button); }
            next.SetResourceReference(StyleProperty, "PrimaryButton");
            DockPanel.SetDock(actions, Dock.Bottom); root.Children.Add(actions);
            var body = new StackPanel(); body.Children.Add(heading); body.Children.Add(content); body.Children.Add(progress); body.Children.Add(status);
            root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = root;

            localMode.Checked += (_, __) => { if (IsLoaded && page == 0) Render(); };
            remoteMode.Checked += (_, __) => { if (IsLoaded && page == 0) Render(); };
            currentCredentials.Checked += (_, __) => UpdateCredentialControls(); currentCredentials.Unchecked += (_, __) => UpdateCredentialControls();
            winRmSsl.Checked += (_, __) => { if (winRmPort.Text == "5985") winRmPort.Text = "5986"; };
            winRmSsl.Unchecked += (_, __) => { if (winRmPort.Text == "5986") winRmPort.Text = "5985"; };
            back.Click += (_, __) => { if (page > 0) page--; status.Text = string.Empty; Render(); };
            next.Click += async (_, __) => await NextAsync();
            cancel.Click += (_, __) => Close();
            Closing += (_, args) => { if (busy) args.Cancel = true; else stop.Cancel(); };
            Closed += (_, __) => stop.Dispose();
            Loaded += (_, __) => Render();
        }

        void Render()
        {
            content.Children.Clear();
            back.IsEnabled = page > 0 && !complete;
            next.Visibility = complete ? Visibility.Collapsed : Visibility.Visible;
            cancel.Content = complete ? "Close" : "Cancel";
            if (complete) { RenderComplete(); return; }
            if (page == 0) RenderConfiguration(); else RenderReview();
        }

        void RenderConfiguration()
        {
            heading.Text = "1. Windows Relay configuration";
            content.Children.Add(Note("The wizard installs the Windows service, creates the certificates and firewall rule, then saves and tests the Relay profile in NetOps."));
            var mode = Card("INSTALLATION TARGET"); mode.Children.Add(localMode); localMode.Margin = new Thickness(0, 4, 0, 8); mode.Children.Add(remoteMode);
            if (remoteMode.IsChecked == true)
            {
                var remote = Card("WINDOWS REMOTE MANAGEMENT (WINRM)");
                AddField(remote, "Computer name or IP", remoteHost);
                var row = new Grid(); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) }); row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
                var sslPanel = new StackPanel(); sslPanel.Children.Add(winRmSsl); row.Children.Add(sslPanel); Grid.SetColumn(winRmPort, 2); row.Children.Add(winRmPort); remote.Children.Add(row);
                remote.Children.Add(currentCredentials); currentCredentials.Margin = new Thickness(0, 10, 0, 4);
                AddField(remote, "Administrator user (DOMAIN\\user or computer\\user)", remoteUser);
                AddField(remote, "Administrator password", remotePassword);
                UpdateCredentialControls();
            }
            var relay = Card("RELAY SETTINGS");
            AddField(relay, "Relay profile name", profileName); AddField(relay, "Allowed target CIDR networks", targetNetworks);
            targetNetworks.ToolTip = "Example: 10.0.0.0/8, 192.168.50.0/24";
            AddField(relay, "Allowed NetOps client CIDRs (optional)", clientNetworks);
            AddField(relay, "Certificate DNS name or IP (optional; detected automatically when empty)", certificateHost);
            AddField(relay, "Relay API port", apiPort); AddField(relay, "New client-PFX password", pfxPassword); AddField(relay, "Repeat client-PFX password", pfxRepeat);
            var package = Card("INSTALLER"); AddField(package, "Windows Relay installer", installer);
            var buttons = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
            var browse = Button("Browse…"); browse.Click += (_, __) => BrowseInstaller();
            var download = Button("Download latest verified installer"); download.Margin = new Thickness(8, 0, 0, 0); download.Click += async (_, __) => await DownloadInstallerAsync(download, browse);
            buttons.Children.Add(browse); buttons.Children.Add(download); package.Children.Add(buttons);
            next.Content = "Next";
        }

        void RenderReview()
        {
            heading.Text = "2. Review and install";
            var review = Card("INSTALLATION SUMMARY");
            AddResult(review, "Mode", remoteMode.IsChecked == true ? "Remote installation through WinRM" : "Local installation with UAC elevation");
            if (remoteMode.IsChecked == true) { AddResult(review, "Windows computer", remoteHost.Text); AddResult(review, "WinRM", (winRmSsl.IsChecked == true ? "HTTPS" : "HTTP") + " · TCP " + winRmPort.Text); }
            AddResult(review, "Relay profile", profileName.Text); AddResult(review, "Target networks", targetNetworks.Text); AddResult(review, "Client networks", string.IsNullOrWhiteSpace(clientNetworks.Text) ? "All clients allowed by the host firewall" : clientNetworks.Text);
            AddResult(review, "Relay API", "TCP " + apiPort.Text); AddResult(review, "Installer", installer.Text);
            content.Children.Add(Note("The client certificate and Relay profile are saved before the final connection test. A DNS, routing or firewall problem can therefore be corrected without reinstalling the Relay."));
            next.Content = "Install Relay";
        }

        void RenderComplete()
        {
            heading.Text = connectionTestSucceeded ? "Windows Relay installation completed" : "Windows Relay installation finished with a warning";
            var result = Card("RESULT");
            if (InstalledProfile != null)
            {
                AddResult(result, "Relay profile", InstalledProfile.Name);
                AddResult(result, "Relay API", InstalledProfile.ApiUrl);
                AddResult(result, "Connection test", connectionTestSucceeded ? "Successful (mutual TLS)" : "Failed - profile retained for retry");
            }
        }

        async Task NextAsync()
        {
            if (page == 0)
            {
                try { CreateRequest().Validate(); page = 1; status.Text = string.Empty; Render(); }
                catch (Exception ex) { status.Text = ex.Message; }
                return;
            }
            await InstallAsync();
        }

        WindowsRelaySetupRequest CreateRequest()
        {
            if (pfxPassword.Password != pfxRepeat.Password) throw new ArgumentException("The PFX passwords do not match.");
            if (!int.TryParse(apiPort.Text, out var relayPort)) relayPort = 0;
            if (!int.TryParse(winRmPort.Text, out var remotePort)) remotePort = 0;
            return new WindowsRelaySetupRequest
            {
                Mode = remoteMode.IsChecked == true ? WindowsRelayInstallMode.RemoteWinRm : WindowsRelayInstallMode.Local,
                Installer = installer.Text.Trim(), Name = profileName.Text.Trim(), TargetHost = remoteHost.Text.Trim(), CertificateHost = certificateHost.Text.Trim(),
                TargetNetworks = targetNetworks.Text, ClientNetworks = clientNetworks.Text, ApiPort = relayPort, PfxPassword = pfxPassword.Password,
                UseCurrentWindowsCredentials = currentCredentials.IsChecked == true, RemoteUser = remoteUser.Text.Trim(), RemotePassword = remotePassword.Password,
                WinRmUseSsl = winRmSsl.IsChecked == true, WinRmPort = remotePort
            };
        }

        async Task InstallAsync()
        {
            WindowsRelaySetupRequest request;
            try { request = CreateRequest(); request.Validate(); }
            catch (Exception ex) { status.Text = ex.Message; return; }
            try
            {
                busy = true; progress.Visibility = Visibility.Visible; back.IsEnabled = next.IsEnabled = cancel.IsEnabled = false;
                var reporter = new Progress<string>(message => status.Text = message);
                InstalledProfile = await WindowsRelaySetupService.InstallAsync(request, reporter, stop.Token);
                connectionTestSucceeded = true; complete = true; status.Text = "The Windows Relay was installed and the profile is ready for use.";
            }
            catch (RelayConnectionTestException ex)
            {
                InstalledProfile = ex.Profile; complete = true;
                status.Text = "The Relay was installed and its profile was saved, but the connection test failed. Correct DNS, routing or firewall access and repeat the test under Settings > Relays.\n\n" + ex.InnerException?.Message;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex) { status.Text = ex.Message; }
            finally
            {
                busy = false; progress.Visibility = Visibility.Collapsed; cancel.IsEnabled = true;
                if (!complete) { back.IsEnabled = true; next.IsEnabled = true; } Render();
            }
        }

        async Task DownloadInstallerAsync(Button download, Button browse)
        {
            try
            {
                download.IsEnabled = browse.IsEnabled = next.IsEnabled = false; progress.Visibility = Visibility.Visible; status.Text = "Looking for the latest Windows Relay installer…";
                release = await RelayInstallerDownloadService.FindLatestAsync(stop.Token, RelayInstallerPlatform.WindowsX64);
                var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                var dialog = new SaveFileDialog { FileName = release.FileName, DefaultExt = ".exe", Filter = "NetOps Relay for Windows (*.exe)|*.exe", InitialDirectory = Directory.Exists(downloads) ? downloads : null };
                if (dialog.ShowDialog(this) != true) return;
                var progressValue = new Progress<int>(value => { progress.IsIndeterminate = false; progress.Value = value; });
                await RelayInstallerDownloadService.DownloadAsync(release, dialog.FileName, stop.Token, progressValue);
                installer.Text = dialog.FileName; status.Text = "The verified Windows Relay installer is ready.";
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { status.Text = "Relay installer download failed: " + ex.Message; }
            finally { progress.IsIndeterminate = true; progress.Visibility = Visibility.Collapsed; download.IsEnabled = browse.IsEnabled = next.IsEnabled = true; }
        }

        void BrowseInstaller() { var dialog = new OpenFileDialog { Filter = "NetOps Relay for Windows (*.exe)|*.exe", CheckFileExists = true }; if (dialog.ShowDialog(this) == true) installer.Text = dialog.FileName; }
        void UpdateCredentialControls() { remoteUser.IsEnabled = remotePassword.IsEnabled = currentCredentials.IsChecked != true; }
        StackPanel Card(string title) { var panel = new StackPanel(); panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) }); var border = new Border { Child = panel, Padding = new Thickness(14), CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), Margin = new Thickness(0, 14, 0, 0) }; border.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush"); border.SetResourceReference(Border.BorderBrushProperty, "BorderBrush"); content.Children.Add(border); return panel; }
        static TextBlock Note(string text) { var value = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 9, 0, 2) }; value.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush"); return value; }
        static Button Button(string text) { var button = new Button { Content = text, Padding = new Thickness(12, 6, 12, 6) }; button.SetResourceReference(StyleProperty, "CommandButton"); return button; }
        static void AddField(Panel panel, string label, Control control) { panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 7, 0, 3) }); control.MinHeight = 34; control.VerticalContentAlignment = VerticalAlignment.Center; panel.Children.Add(control); }
        static void AddResult(Panel panel, string label, string value) { var row = new Grid { Margin = new Thickness(0, 4, 0, 4) }; row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) }); row.ColumnDefinitions.Add(new ColumnDefinition()); row.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold }); var text = new TextBlock { Text = value ?? string.Empty, TextWrapping = TextWrapping.Wrap }; Grid.SetColumn(text, 1); row.Children.Add(text); panel.Children.Add(row); }
    }
}
