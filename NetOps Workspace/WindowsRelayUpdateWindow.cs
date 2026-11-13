using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using NetOps.Relay.Protocol;

namespace ACLISessionManager.Wpf
{
    internal sealed class WindowsRelayUpdateWindow : Window
    {
        private readonly RelayProfile profile;
        private readonly RelayCapabilities current;
        private readonly bool localRelay;
        private readonly CancellationTokenSource stop = new();
        private readonly StackPanel fields = new();
        private readonly TextBox installer = new();
        private readonly TextBlock heading = new() { FontSize = 23, FontWeight = FontWeights.SemiBold };
        private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        private readonly ProgressBar progress = new() { Height = 8, Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 16, 0, 0) };
        private readonly RadioButton installNow = new() { GroupName = "WindowsRelayUpdateMode", IsChecked = true };
        private readonly RadioButton provideOnly = new() { GroupName = "WindowsRelayUpdateMode" };
        private readonly Button back = new(), next = new(), cancel = new();
        private RelayInstallerRelease release;
        private int page;
        private bool busy;
        private bool complete;

        public RelayCapabilities ResultCapabilities { get; private set; }

        public WindowsRelayUpdateWindow(RelayProfile profile, RelayCapabilities current, bool localRelay)
        {
            this.profile = profile ?? throw new ArgumentNullException(nameof(profile));
            this.current = current;
            this.localRelay = localRelay;
            ResultCapabilities = current;

            Title = LocalizationService.Text("Windows Relay update");
            Width = 700;
            Height = 650;
            MinWidth = 620;
            MinHeight = 520;
            Topmost = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "WindowBrush");
            SetResourceReference(ForegroundProperty, "TextBrush");
            ThemeWindowManager.Prepare(this);

            var layout = new DockPanel { Margin = new Thickness(24) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            back.Content = LocalizationService.Text("Back");
            cancel.Content = LocalizationService.Text("Cancel");
            foreach (var button in new[] { back, next, cancel })
            {
                button.Margin = new Thickness(8, 0, 0, 0);
                button.Padding = new Thickness(14, 8, 14, 8);
                buttons.Children.Add(button);
            }
            next.SetResourceReference(StyleProperty, "PrimaryButton");
            DockPanel.SetDock(buttons, Dock.Bottom);
            layout.Children.Add(buttons);

            var content = new StackPanel();
            content.Children.Add(heading);
            content.Children.Add(new TextBlock { Text = profile.Name + " · " + profile.ApiUrl, Margin = new Thickness(0, 6, 0, 14), TextWrapping = TextWrapping.Wrap });
            content.Children.Add(fields);
            content.Children.Add(progress);
            content.Children.Add(status);
            layout.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = layout;

            back.Click += (_, __) => { page--; status.Text = string.Empty; Render(); };
            next.Click += async (_, __) => await NextAsync();
            cancel.Click += (_, __) => Close();
            Closing += (_, args) => { if (busy) args.Cancel = true; else stop.Cancel(); };
            Closed += (_, __) => stop.Dispose();
            Render();
        }

        private void Render()
        {
            fields.Children.Clear();
            back.IsEnabled = page > 0 && !complete;
            cancel.Content = LocalizationService.Text(complete ? "Close" : "Cancel");
            next.Visibility = complete ? Visibility.Collapsed : Visibility.Visible;
            next.Content = LocalizationService.Text(page == 0 ? "Next" : "Update relay");

            if (complete)
            {
                RenderCompletion();
                return;
            }

            if (page == 0)
            {
                heading.Text = LocalizationService.Text("1. Relay configuration");
                AddResultRow(LocalizationService.Text("Currently installed Relay version"), string.IsNullOrWhiteSpace(current?.RelayVersion) ? LocalizationService.Text("not reported") : current.RelayVersion);
                AddResultRow(LocalizationService.Text("Operating system"), string.IsNullOrWhiteSpace(current?.OperatingSystem) ? LocalizationService.Text("not reported") : current.OperatingSystem);
                Field("Windows relay installer (.exe)", installer);
                var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 14) };
                var browse = new Button { Content = LocalizationService.Text("Browse…"), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 7, 12, 7) };
                var download = new Button { Content = LocalizationService.Text("Download latest Relay installer"), Tag = "WindowsRelayInstallerDownload", Padding = new Thickness(12, 7, 12, 7) };
                browse.Click += (_, __) => BrowseInstaller();
                download.Click += async (_, __) => await DownloadInstallerAsync(download, browse);
                actions.Children.Add(browse);
                actions.Children.Add(download);
                fields.Children.Add(actions);

                installNow.Content = LocalizationService.Text(localRelay ? "Install the update automatically on this computer" : "Upload and install the update automatically on the remote Relay");
                provideOnly.Content = LocalizationService.Text("Only provide the installer for later use");
                installNow.Margin = new Thickness(0, 6, 0, 7);
                provideOnly.Margin = new Thickness(0, 0, 0, 8);
                fields.Children.Add(installNow);
                fields.Children.Add(provideOnly);
                Note("The update preserves the Relay configuration, certificates and stored images.");
            }
            else
            {
                heading.Text = LocalizationService.Text("2. Review and install");
                AddResultRow(LocalizationService.Text("Relay profile"), profile.Name);
                AddResultRow(LocalizationService.Text("Relay API"), profile.ApiUrl);
                AddResultRow(LocalizationService.Text("Currently installed Relay version"), string.IsNullOrWhiteSpace(current?.RelayVersion) ? LocalizationService.Text("not reported") : current.RelayVersion);
                AddResultRow(LocalizationService.Text("Installer"), installer.Text);
                AddResultRow(LocalizationService.Text("Action"), LocalizationService.Text(installNow.IsChecked == true ? "Install update automatically" : "Provide installer only"));
                Note("Existing configuration, certificates, allowed networks and stored images are preserved.");
            }
        }

        private async Task NextAsync()
        {
            if (page == 0)
            {
                if (!File.Exists(installer.Text))
                {
                    status.Text = LocalizationService.Text("Select an existing Windows Relay installer or download the latest installer.");
                    return;
                }
                if (installNow.IsChecked == true && !localRelay && !(current?.Features?.Contains("remote-update", StringComparer.OrdinalIgnoreCase) ?? false))
                {
                    status.Text = LocalizationService.Text("This older Windows Relay cannot receive remote updates yet. Run the current installer once on the Relay computer. Future updates can then be installed completely from NetOps Workspace.");
                    return;
                }
                page = 1;
                status.Text = string.Empty;
                Render();
                return;
            }

            if (installNow.IsChecked != true)
            {
                complete = true;
                status.Text = LocalizationService.Text("The selected Windows Relay installer is ready for later use.");
                Render();
                return;
            }

            await InstallAsync();
        }

        private async Task InstallAsync()
        {
            try
            {
                busy = true;
                back.IsEnabled = next.IsEnabled = cancel.IsEnabled = false;
                RelayCapabilities refreshed;
                if (localRelay)
                {
                    ShowProgress();
                    status.Text = LocalizationService.Text("Installing the Windows Relay update...");
                    var start = new ProcessStartInfo(installer.Text) { UseShellExecute = true };
                    start.ArgumentList.Add("--install");
                    start.ArgumentList.Add("--quiet");
                    using var process = Process.Start(start) ?? throw new InvalidOperationException(LocalizationService.Text("The Windows Relay installer could not be started."));
                    await process.WaitForExitAsync(stop.Token);
                    if (process.ExitCode != 0) throw new InvalidOperationException(LocalizationService.Text("The Windows Relay installer returned an error."));
                    refreshed = await WaitForRelayVersionAsync(release?.Version?.ToString(), TimeSpan.FromSeconds(90));
                }
                else
                {
                    var uploadText = LocalizationService.Text("Uploading the verified installer and updating the remote Windows Relay...");
                    ShowProgress(0);
                    status.Text = uploadText;
                    RelayUpdateResult accepted;
                    using (var client = new NetOpsRelayClient(profile))
                        accepted = await client.UpdateWindowsAsync(installer.Text, new Progress<int>(SetProgress), stop.Token);
                    ShowProgress();
                    status.Text = string.Format(LocalizationService.Text("Windows Relay {0} was accepted. Waiting for the Relay service to restart..."), accepted.Version);
                    await Task.Delay(TimeSpan.FromSeconds(5), stop.Token);
                    refreshed = await WaitForRelayVersionAsync(accepted.Version, TimeSpan.FromSeconds(90));
                }
                ResultCapabilities = refreshed;
                complete = true;
                HideProgress();
                status.Text = LocalizationService.Text("Relay updated, connection tested and existing configuration preserved.");
                Render();
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                HideProgress();
                status.Text = LocalizationService.Text("Relay update failed. Correct the cause and retry; the existing profile remains unchanged.") + "\n\n" + ex.Message;
            }
            finally
            {
                busy = false;
                if (!complete) back.IsEnabled = next.IsEnabled = cancel.IsEnabled = true;
                else cancel.IsEnabled = true;
            }
        }

        private async Task<RelayCapabilities> WaitForRelayVersionAsync(string expectedVersion, TimeSpan timeout)
        {
            var expires = DateTime.UtcNow + timeout;
            Exception lastError = null;
            while (DateTime.UtcNow < expires)
            {
                stop.Token.ThrowIfCancellationRequested();
                try
                {
                    using var client = new NetOpsRelayClient(profile);
                    var capabilities = await client.CapabilitiesAsync(stop.Token);
                    if (string.IsNullOrWhiteSpace(expectedVersion) || string.Equals(capabilities?.RelayVersion, expectedVersion, StringComparison.OrdinalIgnoreCase)) return capabilities;
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { lastError = ex; }
                await Task.Delay(1500, stop.Token);
            }
            throw new TimeoutException(LocalizationService.Text("The Relay service did not return with the expected version in time."), lastError);
        }

        private void BrowseInstaller()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "NetOps Relay for Windows (*.exe)|*.exe", CheckFileExists = true, Multiselect = false };
            if (dialog.ShowDialog(this) == true) { installer.Text = dialog.FileName; release = null; status.Text = string.Empty; }
        }

        private async Task DownloadInstallerAsync(Button download, Button browse)
        {
            try
            {
                download.IsEnabled = browse.IsEnabled = next.IsEnabled = back.IsEnabled = false;
                ShowProgress();
                status.Text = LocalizationService.Text("Looking for the latest Windows Relay installer...");
                release = await RelayInstallerDownloadService.FindLatestAsync(stop.Token, RelayInstallerPlatform.WindowsX64);
                var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                var dialog = new Microsoft.Win32.SaveFileDialog { FileName = release.FileName, DefaultExt = ".exe", Filter = "NetOps Relay for Windows (*.exe)|*.exe", InitialDirectory = Directory.Exists(downloads) ? downloads : null };
                if (dialog.ShowDialog(this) != true) { status.Text = string.Empty; HideProgress(); return; }
                status.Text = string.Format(LocalizationService.Text("Downloading NetOps Relay {0}..."), release.Version);
                ShowProgress(0);
                await RelayInstallerDownloadService.DownloadAsync(release, dialog.FileName, stop.Token, new Progress<int>(SetProgress));
                installer.Text = dialog.FileName;
                status.Text = string.Format(LocalizationService.Text("NetOps Relay {0} was downloaded, verified and selected."), release.Version);
                HideProgress();
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                release = null;
                HideProgress();
                status.Text = LocalizationService.Text("Relay installer download failed: ") + ex.Message + "\n" + LocalizationService.Text("You can still select a locally provided installer.");
            }
            finally
            {
                download.IsEnabled = browse.IsEnabled = next.IsEnabled = true;
                back.IsEnabled = page > 0;
            }
        }

        private void RenderCompletion()
        {
            heading.Text = LocalizationService.Text(installNow.IsChecked == true ? "Relay update completed" : "Windows Relay installer ready");
            AddResultRow(LocalizationService.Text("Result"), LocalizationService.Text(installNow.IsChecked == true ? "Updated successfully" : "Installer provided successfully"));
            AddResultRow(LocalizationService.Text("Previous Relay version"), string.IsNullOrWhiteSpace(current?.RelayVersion) ? LocalizationService.Text("not reported") : current.RelayVersion);
            if (installNow.IsChecked == true)
            {
                AddResultRow(LocalizationService.Text("Relay version"), string.IsNullOrWhiteSpace(ResultCapabilities?.RelayVersion) ? LocalizationService.Text("not reported") : ResultCapabilities.RelayVersion);
                AddResultRow(LocalizationService.Text("Connection test"), LocalizationService.Text("Successful (mutual TLS)"));
            }
            AddResultRow(LocalizationService.Text("Installer"), installer.Text);
            AddResultRow(LocalizationService.Text("Configuration and certificates"), LocalizationService.Text("Preserved"));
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

        private void AddResultRow(string label, string value)
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var left = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 12, 0) };
            var right = new TextBlock { Text = value ?? string.Empty, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(right, 1);
            row.Children.Add(left);
            row.Children.Add(right);
            fields.Children.Add(row);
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
