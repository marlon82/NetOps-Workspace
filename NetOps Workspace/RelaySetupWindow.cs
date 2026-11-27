using System;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using NetOps.Relay.Protocol;

namespace NetOps.Workspace
{
    internal sealed class RelaySetupWindow : Window
    {
        private readonly SessionNode device;
        private readonly StackPanel fields = new StackPanel();
        private readonly TextBox installer = new TextBox(), networks = new TextBox(), name = new TextBox(), user = new TextBox(), apiPort = new TextBox { Text = "7443" };
        private readonly PasswordBox sshPassword = new PasswordBox(), pfxPassword = new PasswordBox(), repeatPassword = new PasswordBox();
        private readonly TextBlock heading = new TextBlock { FontSize = 23, FontWeight = FontWeights.SemiBold }, status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock installedVersion = new TextBlock { Tag = "InstalledRelayVersion", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
        private readonly ProgressBar progress = new ProgressBar { Height = 8, Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 16, 0, 0) };
        private readonly Button next = new Button(), back = new Button(), cancel = new Button();
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private int page;
        private readonly int firstPage;
        private readonly string sessionProfileName;
        private readonly bool updateExisting;
        private readonly RelayProfile existingRelayProfile;
        private bool installedVersionLoaded;
        private bool busy, complete;
        private RelaySetupRequest request;
        public RelaySetupWindow(SessionNode device, bool updateExisting = false)
        {
            if (!RelayFeatureAccess.IsUnlocked || !RelaySetupService.Supports(device)) throw new InvalidOperationException(LocalizationService.Text("Relay setup is not available for this device."));
            this.device = device;
            this.updateExisting = updateExisting;
            Title = LocalizationService.Text(updateExisting ? "Update NetOps Relay…" : "Set up NetOps Relay…"); Width = 700; Height = 760; MinWidth = 600; MinHeight = 550; Topmost = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "WindowBrush"); SetResourceReference(ForegroundProperty, "TextBrush");
            ThemeWindowManager.Prepare(this);
            var layout = new DockPanel { Margin = new Thickness(24) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            back.Content = LocalizationService.Text("Back"); cancel.Content = LocalizationService.Text("Cancel");
            foreach (var button in new[] { back, next, cancel }) { button.Margin = new Thickness(8, 0, 0, 0); button.Padding = new Thickness(14, 8, 14, 8); buttons.Children.Add(button); }
            next.SetResourceReference(StyleProperty, "PrimaryButton"); DockPanel.SetDock(buttons, Dock.Bottom); layout.Children.Add(buttons);
            var content = new StackPanel(); content.Children.Add(heading); content.Children.Add(new TextBlock { Text = device.Name + " · " + device.Host, Margin = new Thickness(0, 6, 0, 14), TextWrapping = TextWrapping.Wrap });
            content.Children.Add(fields); content.Children.Add(progress); status.Margin = new Thickness(0, 10, 0, 0); content.Children.Add(status);
            layout.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); Content = layout;
            name.Text = device.Name + " Relay"; user.Text = "root";
            if (updateExisting)
            {
                existingRelayProfile = RelayProfileRepository.Load().FirstOrDefault(profile => Uri.TryCreate(profile.ApiUrl, UriKind.Absolute, out var endpoint)
                    && string.Equals(NetworkAddress.NormalizeHost(endpoint.Host), NetworkAddress.NormalizeHost(device.Host), StringComparison.OrdinalIgnoreCase));
                if (existingRelayProfile != null)
                {
                    name.Text = existingRelayProfile.Name;
                    if (Uri.TryCreate(existingRelayProfile.ApiUrl, UriKind.Absolute, out var endpoint)) apiPort.Text = endpoint.Port.ToString();
                    pfxPassword.Password = existingRelayProfile.ClientCertificatePassword ?? string.Empty;
                    repeatPassword.Password = existingRelayProfile.ClientCertificatePassword ?? string.Empty;
                }
                apiPort.IsEnabled = false;
            }
            var credentials = SessionCredentialResolver.Resolve(device);
            if (credentials == null && !System.IO.File.Exists(device.FilePath))
            {
                var profile = ProfileRepository.Load().FirstOrDefault(p => p.Id == (device.ProfileId > 0 ? device.ProfileId : device.DiscoverySshProfileId ?? 0));
                if (profile?.Id > 0) credentials = new ResolvedSessionCredentials { User = profile.User, Password = ProfileRepository.DecryptPassword(profile.EncryptedPassword), SourceName = profile.Name };
            }
            if (credentials != null) { user.Text = credentials.User ?? ""; sshPassword.Password = credentials.Password ?? ""; }
            if (!string.IsNullOrWhiteSpace(credentials?.User) && !string.IsNullOrEmpty(credentials.Password)) { firstPage = page = 1; sessionProfileName = credentials.SourceName; }
            back.Click += (_, __) => { page--; status.Text = ""; Render(); };
            next.Click += async (_, __) =>
            {
                if (complete) { Close(); return; }
                try
                {
                    if (page == 0)
                    {
                        if (string.IsNullOrWhiteSpace(user.Text) || string.IsNullOrEmpty(sshPassword.Password)) throw new ArgumentException(LocalizationService.Text("Enter the Linux SSH username and password."));
                        page = 1; Render();
                    }
                    else if (page == 1)
                    {
                        if (pfxPassword.Password != repeatPassword.Password) throw new ArgumentException(LocalizationService.Text("The PFX passwords do not match."));
                        request = new RelaySetupRequest { Device = device, Installer = installer.Text.Trim(), Networks = networks.Text, PfxPassword = pfxPassword.Password, Name = name.Text, ApiPort = int.TryParse(apiPort.Text, out var port) ? port : 0, UpdateExisting = updateExisting };
                        request.Validate(); page = 2; Render();
                    }
                    else
                    {
                        request.Validate();
                        busy = true; back.IsEnabled = next.IsEnabled = cancel.IsEnabled = false;
                        ShowProgress();
                        status.Text = LocalizationService.Text("Connecting to the Linux server…");
                        using var remote = await SshRelaySetupTransport.ConnectAsync(device, user.Text.Trim(), sshPassword.Password, pin => Dispatcher.Invoke(() =>
                            ModernMessageWindow.Confirm(
                                this,
                                LocalizationService.Text("Verify SSH host key"),
                                LocalizationService.Text("Verify this SSH host-key fingerprint against the Linux server before continuing.")
                                + "\n\n" + LocalizationService.Text("Server") + "\n" + device.Host
                                + "\n\n" + LocalizationService.Text("SHA-256 fingerprint") + "\n" + pin,
                                LocalizationService.Text("Trust and continue"),
                                ModernMessageKind.Question)), stop.Token);
                        var profile = await RelaySetupService.InstallAsync(request, remote,
                            new Progress<string>(message => { status.Text = message; ShowProgress(); }), stop.Token,
                            uploadProgress: new Progress<int>(SetProgress));
                        RelayCapabilities capabilities = null;
                        try { using var client = new NetOpsRelayClient(profile); capabilities = await client.CapabilitiesAsync(stop.Token); } catch { }
                        ShowCompletion(profile, capabilities);
                    }
                }
                catch (RelayConnectionTestException ex)
                {
                    ShowConnectionPending(ex.Profile, ex.InnerException?.Message ?? ex.Message);
                }
                catch (Exception ex)
                {
                    HideProgress();
                    status.Text = page < 2 ? ex.Message : LocalizationService.Text("Relay setup failed. Correct the cause and retry. If the Linux installation already exists with the same settings, the wizard will recover it without running the installer again.") + "\n\n" + ex.Message;
                }
                finally
                {
                    busy = false; next.IsEnabled = cancel.IsEnabled = true; back.IsEnabled = page > firstPage && !complete;
                    if (complete) { sshPassword.Clear(); pfxPassword.Clear(); repeatPassword.Clear(); request = null; }
                }
            };
            cancel.Click += (_, __) => Close();
            Closing += (_, args) => { if (busy) { args.Cancel = true; return; } stop.Cancel(); };
            Closed += (_, __) => { sshPassword.Clear(); pfxPassword.Clear(); repeatPassword.Clear(); request = null; stop.Dispose(); };
            Render();
            if (updateExisting) Loaded += async (_, __) => await LoadInstalledRelayVersionAsync();
        }
        private void Field(string label, Control control)
        {
            control.Height = 36;
            control.Padding = new Thickness(12, 7, 12, 7);
            control.FontSize = 13;
            control.VerticalContentAlignment = VerticalAlignment.Center;
            control.HorizontalAlignment = HorizontalAlignment.Stretch;
            fields.Children.Add(new TextBlock { Text = LocalizationService.Text(label), Margin = new Thickness(0, 12, 0, 4) });
            fields.Children.Add(control);
        }
        private void Note(string text) => fields.Children.Add(new TextBlock { Text = LocalizationService.Text(text), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 8) });
        private void Render()
        {
            fields.Children.Clear(); back.IsEnabled = page > firstPage; next.Content = LocalizationService.Text(page == 2 ? (updateExisting ? "Update relay" : "Install and configure relay") : "Next");
            heading.Text = firstPage == 1 ? LocalizationService.Text(page == 1 ? "1. Relay configuration" : "2. Review and install") : LocalizationService.Text(page == 0 ? "1. Linux SSH access" : page == 1 ? "2. Relay configuration" : "3. Review and install");
            if (firstPage == 1) fields.Children.Add(new TextBlock { Text = LocalizationService.Text("SSH access uses the session profile:") + " " + sessionProfileName, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) });
            if (page == 0)
            {
                Note("Use root or an account with passwordless sudo. The existing session route is used for SSH access. SSH credentials are used only for this setup.");
                Field("Linux SSH username", user); Field("Linux SSH password", sshPassword);
            }
            else if (page == 1)
            {
                if (updateExisting)
                {
                    if (string.IsNullOrWhiteSpace(installedVersion.Text))
                        installedVersion.Text = LocalizationService.Text("Currently installed Relay version") + ": " + LocalizationService.Text("Checking...");
                    fields.Children.Add(installedVersion);
                }
                Field("Linux relay installer (.run)", installer);
                var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
                var browse = new Button { Content = LocalizationService.Text("Browse…"), Margin = new Thickness(0, 0, 8, 0) };
                browse.Click += (_, __) => { var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "NetOps Relay (*.run)|*.run" }; if (dialog.ShowDialog(this) == true) installer.Text = dialog.FileName; };
                var download = new Button { Content = LocalizationService.Text("Download latest Relay installer"), Tag = "RelayInstallerDownload" };
                download.Click += async (_, __) => await DownloadInstallerAsync(download, browse);
                actions.Children.Add(browse); actions.Children.Add(download); fields.Children.Add(actions);
                Field("Relay name", name);
                if (!updateExisting) Field("Allowed target CIDR networks", networks);
                else Note("The existing target networks, API port, certificates and retention settings are preserved.");
                Field("Relay API port", apiPort);
                Field("PFX password", pfxPassword); Field("Repeat PFX password", repeatPassword);
                Note("The PFX password must contain at least 12 characters. It protects the client certificate and is separate from SSH and feature-unlock passwords. Existing installations keep their configuration and require their original PFX password.");
            }
            else
            {
                Note(updateExisting ? "The installer will update the Relay program and restart the service. Existing configuration, certificates and stored images are preserved." : "The installer will be uploaded and verified, then run with root privileges. Its client certificate and relay profile are stored privately on this computer before the connection test, so a firewall problem can be corrected without reinstalling the relay.");
                fields.Children.Add(new TextBlock { Text = request.Name + "\nhttps://" + NetworkAddress.HostForUri(device.Host) + ":" + request.ApiPort + "\n"
                    + (updateExisting ? LocalizationService.Text("Existing networks and certificates will be preserved.") : request.Networks) + "\n" + request.Installer, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) });
                Note("The session route and global default relay remain unchanged. TCP access to the relay API must be allowed by the server firewall.");
            }
        }

        private async System.Threading.Tasks.Task LoadInstalledRelayVersionAsync()
        {
            if (installedVersionLoaded) return;
            installedVersionLoaded = true;
            if (existingRelayProfile == null)
            {
                installedVersion.Text = LocalizationService.Text("Currently installed Relay version") + ": " + LocalizationService.Text("not available");
                return;
            }
            try
            {
                using var client = new NetOpsRelayClient(existingRelayProfile);
                var capabilities = await client.CapabilitiesAsync(stop.Token);
                installedVersion.Text = LocalizationService.Text("Currently installed Relay version") + ": "
                    + (string.IsNullOrWhiteSpace(capabilities?.RelayVersion) ? LocalizationService.Text("not reported") : capabilities.RelayVersion);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch
            {
                installedVersion.Text = LocalizationService.Text("Currently installed Relay version") + ": " + LocalizationService.Text("not available");
            }
        }

        private async System.Threading.Tasks.Task DownloadInstallerAsync(Button download, Button browse)
        {
            try
            {
                download.IsEnabled = browse.IsEnabled = next.IsEnabled = back.IsEnabled = false;
                ShowProgress(0);
                status.Text = LocalizationService.Text("Looking for the latest Relay installer...");
                var release = await RelayInstallerDownloadService.FindLatestAsync(stop.Token);
                var downloads = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                var dialog = new Microsoft.Win32.SaveFileDialog { FileName = release.FileName, DefaultExt = ".run", Filter = "NetOps Relay (*.run)|*.run", InitialDirectory = System.IO.Directory.Exists(downloads) ? downloads : null };
                if (dialog.ShowDialog(this) != true) { status.Text = ""; HideProgress(); return; }
                status.Text = string.Format(LocalizationService.Text("Downloading NetOps Relay {0}..."), release.Version);
                await RelayInstallerDownloadService.DownloadAsync(release, dialog.FileName, stop.Token, new Progress<int>(SetProgress));
                installer.Text = dialog.FileName;
                status.Text = string.Format(LocalizationService.Text("NetOps Relay {0} was downloaded, verified and selected."), release.Version);
                HideProgress();
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex) { HideProgress(); status.Text = LocalizationService.Text("Relay installer download failed: ") + ex.Message; }
            finally { download.IsEnabled = browse.IsEnabled = next.IsEnabled = true; back.IsEnabled = page > firstPage; }
        }

        private void ShowCompletion(RelayProfile profile, RelayCapabilities capabilities)
        {
            HideProgress();
            complete = true; next.Content = LocalizationService.Text("Close"); fields.Children.Clear();
            heading.Text = LocalizationService.Text(updateExisting ? "Relay update completed" : "Relay installation completed");
            var result = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            result.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
            result.ColumnDefinitions.Add(new ColumnDefinition());
            void Row(string label, string value)
            {
                result.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); var row = result.RowDefinitions.Count - 1;
                var left = new TextBlock { Text = LocalizationService.Text(label), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 5, 12, 5) };
                var right = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 5) };
                Grid.SetRow(left, row); Grid.SetRow(right, row); Grid.SetColumn(right, 1); result.Children.Add(left); result.Children.Add(right);
            }
            Row("Result", LocalizationService.Text(updateExisting ? "Updated successfully" : "Installed successfully"));
            Row("Relay version", string.IsNullOrWhiteSpace(capabilities?.RelayVersion) ? LocalizationService.Text("not reported") : capabilities.RelayVersion);
            Row("Relay profile", profile.Name); Row("Relay API", profile.ApiUrl);
            Row("Target networks", updateExisting ? LocalizationService.Text("Existing target networks preserved") : string.Join(", ", request.Validate()));
            Row("Client certificate", updateExisting ? LocalizationService.Text("Existing certificate configuration preserved") : LocalizationService.Text("Created, retrieved and stored securely"));
            Row("Connection test", LocalizationService.Text("Successful (mutual TLS)"));
            if (capabilities != null) { Row("Supported functions", string.Join(", ", capabilities.Features ?? Array.Empty<string>())); Row("Parallel connections", capabilities.MaxParallelConnections.ToString()); }
            fields.Children.Add(result);
            status.Text = LocalizationService.Text(updateExisting ? "Relay updated, connection tested and existing configuration preserved." : "Relay installed, connection tested and profile saved.");
        }

        private void ShowConnectionPending(RelayProfile profile, string error)
        {
            HideProgress();
            complete = true; next.Content = LocalizationService.Text("Close"); fields.Children.Clear();
            heading.Text = LocalizationService.Text("Relay installed – connection test pending");
            fields.Children.Add(new TextBlock
            {
                Text = string.Format(LocalizationService.Text("The relay is installed and the profile '{0}' was saved. Open TCP port {1} in the Linux firewall, then test the saved profile in NetOps settings. Do not run the installer again."), profile.Name, new Uri(profile.ApiUrl).Port),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 12, 0, 12)
            });
            fields.Children.Add(new TextBlock { Text = profile.ApiUrl, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
            fields.Children.Add(new TextBlock { Text = error, TextWrapping = TextWrapping.Wrap, Opacity = .8 });
            status.Text = LocalizationService.Text("Relay profile and certificates were saved. The connection test can be repeated after the firewall is corrected.");
        }
        private void ShowProgress(int? value = null)
        {
            progress.Visibility = Visibility.Visible;
            progress.IsIndeterminate = !value.HasValue;
            progress.Value = value.GetValueOrDefault();
        }
        private void SetProgress(int value) => ShowProgress(Math.Clamp(value, 0, 100));
        private void HideProgress() { progress.IsIndeterminate = false; progress.Visibility = Visibility.Collapsed; }
    }
}
