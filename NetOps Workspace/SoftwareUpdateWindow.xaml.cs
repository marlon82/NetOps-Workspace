using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using Microsoft.Win32;
using Renci.SshNet;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Formats.Tar;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NetOps.Relay.Protocol;

namespace ACLISessionManager.Wpf
{
    public partial class SoftwareUpdateWindow : Window
    {
        private readonly ObservableCollection<SoftwareUpdateDevice> devices;
        private CancellationTokenSource cancellation;
        private bool running;
        private RelaySoftwareImageBatch relayImageBatch;
        private readonly List<SoftwareUpdateImage> images = new();

        public SoftwareUpdateWindow(IEnumerable<SessionNode> targets)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            devices = new ObservableCollection<SoftwareUpdateDevice>((targets ?? Enumerable.Empty<SessionNode>())
                .Where(n => n != null && !n.IsFolder && n.Protocol == 1 && !string.IsNullOrWhiteSpace(n.Host))
                .Distinct().Select(n => new SoftwareUpdateDevice(n)));
            DevicesGrid.ItemsSource = devices;
            DeviceSummaryText.Text = BuildFamilySummary();
            SourceInitialized += (_, __) => ApplyWindowIdentity();
            ContentRendered += (_, __) => ApplyWindowIdentity();
            Closing += SoftwareUpdateWindow_Closing;
            ValidateImage();
        }

        private void ApplyWindowIdentity()
        {
            ThemeWindowManager.Apply(this);
            TaskbarWindowIdentity.Set(this, "NetOps.Workspace.SoftwareUpdate");
        }

        private string BuildFamilySummary()
        {
            var groups = devices.GroupBy(d => d.Family).OrderBy(g => g.Key)
                .Select(g => $"{g.Key}: {g.Count()}");
            return $"{devices.Count} device(s) · {string.Join(" · ", groups)}";
        }

        private async void Browse_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Select Fabric Engine / VSP software images",
                Filter = "Software images (*.voss;*.tgz)|*.voss;*.tgz|VOSS images (*.voss)|*.voss|Archives (*.tgz)|*.tgz",
                CheckFileExists = true,
                Multiselect = true
            };
            if (dialog.ShowDialog(this) != true) return;

            StartButton.IsEnabled = false;
            ValidationTitle.Text = "Reading software images";
            ValidationText.Text = "Release metadata and device families are being detected.";
            ValidationIcon.Text = "\uE895";
            try
            {
                var loaded = await Task.WhenAll(dialog.FileNames.Select(async path =>
                {
                    var metadata = await Task.Run(() => SoftwareImageMetadataReader.Read(path));
                    var families = metadata.DetectedFamilies.Count > 0
                        ? metadata.DetectedFamilies
                        : SoftwareFamilyDetector.DetectFamiliesFromImage(path);
                    return new SoftwareUpdateImage(path, metadata, families);
                }));
                images.Clear();
                images.AddRange(loaded);
                ImagePathBox.Text = string.Join("; ", images.Select(image => image.FileName));
                ImagePathBox.ToolTip = string.Join(Environment.NewLine, images.Select(image => image.Path));
            }
            catch (Exception ex)
            {
                images.Clear();
                ImagePathBox.Text = string.Empty;
                ValidationTitle.Text = "Software images could not be read";
                ValidationText.Text = ex.Message;
                ValidationIcon.Text = "\uEA39";
            }
            ValidateImage();
        }

        private async void BrowseRelay_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var routes = devices.Select(device => RelayRouteResolver.Resolve(device.Node.Host, device.Node.FilePath)).ToList();
                var relay = routes.FirstOrDefault();
                if (relay == null || routes.Any(route => route == null || !string.Equals(route.Id, relay.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    ModernMessageWindow.ShowMessage(this, "Relay images", "All selected devices must use the same Relay before a stored image can be selected.", ModernMessageKind.Warning);
                    return;
                }
                IReadOnlyList<RelayStoredImage> available;
                using (var client = new NetOpsRelayClient(relay)) available = await client.ImagesAsync(default);
                var named = available.Where(image => !string.IsNullOrWhiteSpace(image.FileName)).ToList();
                if (named.Count == 0)
                {
                    ModernMessageWindow.ShowMessage(this, "Relay images", "No selectable images with file-name metadata are stored on this Relay. Add an image in Settings > Relays > Images first.", ModernMessageKind.Information);
                    return;
                }
                var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Extended, ItemsSource = named, Margin = new Thickness(0, 12, 0, 14) };
                grid.Columns.Add(new DataGridTextColumn { Header = "File name", Binding = new System.Windows.Data.Binding(nameof(RelayStoredImage.FileName)), Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 220 });
                grid.Columns.Add(new DataGridTextColumn { Header = "Family", Binding = new System.Windows.Data.Binding(nameof(RelayStoredImage.Platform)), Width = new DataGridLength(105), MinWidth = 85 });
                grid.Columns.Add(new DataGridTextColumn { Header = "Version", Binding = new System.Windows.Data.Binding(nameof(RelayStoredImage.Version)), Width = new DataGridLength(110), MinWidth = 90 });
                grid.Columns.Add(new DataGridTextColumn { Header = "Release status", Binding = new System.Windows.Data.Binding(nameof(RelayStoredImage.ReleaseStatus)), Width = new DataGridLength(115), MinWidth = 100 });
                grid.Columns.Add(new DataGridTextColumn { Header = "Size", Binding = new System.Windows.Data.Binding(nameof(RelayStoredImage.Size)) { StringFormat = "{0:N0} bytes" }, Width = new DataGridLength(130) });
                grid.Columns.Add(new DataGridTextColumn { Header = "SHA-256", Binding = new System.Windows.Data.Binding(nameof(RelayStoredImage.Sha256)), Width = new DataGridLength(330) });
                var use = new Button { Content = "Use selected images", MinWidth = 150, IsDefault = true };
                var cancel = new Button { Content = "Cancel", MinWidth = 90, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
                use.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton"); cancel.SetResourceReference(FrameworkElement.StyleProperty, "CommandButton");
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                buttons.Children.Add(use); buttons.Children.Add(cancel);
                var panel = new DockPanel { Margin = new Thickness(18) };
                var heading = new TextBlock { Text = $"Images stored on {relay.Name}", FontSize = 20, FontWeight = FontWeights.SemiBold };
                DockPanel.SetDock(heading, Dock.Top); panel.Children.Add(heading); DockPanel.SetDock(buttons, Dock.Bottom); panel.Children.Add(buttons); panel.Children.Add(grid);
                var dialog = new Window { Title = "Select Relay images", Width = 1240, Height = 500, MinWidth = 900, MinHeight = 360, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Content = panel };
                dialog.SetResourceReference(Window.BackgroundProperty, "SurfaceBrush"); dialog.SetResourceReference(Window.ForegroundProperty, "TextBrush");
                ThemeWindowManager.Prepare(dialog);
                use.Click += (_, __) => { if (grid.SelectedItems.Count > 0) dialog.DialogResult = true; };
                if (dialog.ShowDialog() != true) return;
                images.Clear();
                images.AddRange(grid.SelectedItems.Cast<RelayStoredImage>().Select(image => new SoftwareUpdateImage(relay, image)));
                ImagePathBox.Text = string.Join("; ", images.Select(image => image.FileName));
                ImagePathBox.ToolTip = $"Stored on Relay {relay.Name}";
                ValidateImage();
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Relay images", ex.Message, ModernMessageKind.Error); }
        }

        private void ValidateImage()
        {
            if (StartButton == null || ValidationTitle == null) return;
            foreach (var device in devices) device.ClearAssignedImage();

            if (images.Count == 0)
            {
                ReleaseMetadataText.Visibility = Visibility.Collapsed;
                ValidationTitle.Text = "Select one or more software images";
                ValidationText.Text = "Provide one matching .voss or .tgz image for every selected device family.";
                ValidationIcon.Text = "\uE946";
                StartButton.IsEnabled = false;
                DevicesGrid?.Items.Refresh();
                return;
            }

            ReleaseMetadataText.Text = string.Join(Environment.NewLine, images.Select(image =>
            {
                var release = image.Metadata.IsReadable ? image.Metadata.Label : "metadata not available";
                var platform = string.IsNullOrWhiteSpace(image.Metadata.Platform) ? "unknown platform" : "platform " + image.Metadata.Platform;
                var releaseStatus = string.IsNullOrWhiteSpace(image.Metadata.ReleaseStatus) ? "" : " | status " + image.Metadata.ReleaseStatus;
                var family = image.Families.Count == 0 ? "family not recognized" : "family " + string.Join(", ", image.Families);
                return $"{image.FileName}: Release {release} | {platform}{releaseStatus} | {family}";
            }));
            ReleaseMetadataText.Visibility = Visibility.Visible;

            var missing = new List<SoftwareUpdateDevice>();
            var ambiguous = new List<(SoftwareUpdateDevice Device, List<SoftwareUpdateImage> Images)>();
            foreach (var device in devices)
            {
                var matches = images.Where(image => SoftwareFamilyDetector.IsCompatible(device.Family, image.Families) == ImageCompatibility.Compatible).ToList();
                if (matches.Count == 1)
                {
                    device.AssignImage(matches[0]);
                    device.Compatibility = ImageCompatibility.Compatible;
                }
                else if (matches.Count == 0)
                {
                    device.Compatibility = ImageCompatibility.Conflict;
                    missing.Add(device);
                }
                else
                {
                    device.Compatibility = ImageCompatibility.Conflict;
                    ambiguous.Add((device, matches));
                }
            }
            DevicesGrid?.Items.Refresh();

            if (ambiguous.Count > 0)
            {
                ValidationTitle.Text = "Multiple matching images";
                ValidationText.Text = string.Join(Environment.NewLine, ambiguous.Select(item =>
                    $"{item.Device.Name} ({item.Device.Family}): {string.Join(", ", item.Images.Select(image => image.FileName))}"));
                ValidationIcon.Text = "\uEA39";
                StartButton.IsEnabled = false;
                return;
            }
            if (missing.Count > 0)
            {
                ValidationTitle.Text = "Missing image for device family";
                ValidationText.Text = $"Select a compatible image for: {string.Join(", ", missing.Select(device => device.Family).Distinct(StringComparer.OrdinalIgnoreCase))}.";
                ValidationIcon.Text = "\uEA39";
                StartButton.IsEnabled = false;
                return;
            }

            ValidationTitle.Text = "Images assigned to all devices";
            ValidationText.Text = $"{images.Count} image(s) assigned across {devices.Select(device => device.Family).Distinct(StringComparer.OrdinalIgnoreCase).Count()} device family/families.";
            ValidationIcon.Text = "\uE73E";
            StartButton.IsEnabled = devices.Count > 0;
        }

        private async void Start_Click(object sender, RoutedEventArgs e)
        {
            if (running) return;
            ValidateImage();
            if (devices.Count == 0 || devices.Any(device => device.AssignedImage == null || !device.AssignedImage.IsRelayStored && !File.Exists(device.AssignedImage.Path)))
            {
                ModernMessageWindow.ShowMessage(this, "Software Update", "A compatible software image must be assigned to every selected device before the update can start.", ModernMessageKind.Warning);
                return;
            }
            if (images.Any(image => image.IsRelayStored) && UploadToggle.IsChecked != true)
            {
                ModernMessageWindow.ShowMessage(this, "Software Update", "Keep step 1 enabled when using a stored Relay image. This step transfers the existing image from the Relay to the device; it does not upload it to the Relay again.", ModernMessageKind.Warning);
                return;
            }
            if (CleanupToggle.IsChecked == true && UploadToggle.IsChecked != true)
            {
                ModernMessageWindow.ShowMessage(this, "Software Update", "Keep step 1 Upload enabled when Cleanup is selected. Cleanup removes existing images with the selected file extension before the replacement image is transferred.", ModernMessageKind.Warning);
                return;
            }

            foreach (var device in devices)
            {
                device.IsRunning = false;
                device.Status = "Ready";
            }
            running = true;
            cancellation = new CancellationTokenSource();
            StartButton.IsEnabled = false;
            ParallelDevicesBox.IsEnabled = false;
            CancelButton.Content = "Stop";
            RefreshOverallProgress();
            var options = new SoftwareUpdateOptions(CleanupToggle.IsChecked == true, UploadToggle.IsChecked == true, AddToggle.IsChecked == true, ActivateToggle.IsChecked == true, FullTechToggle.IsChecked == true, RebootToggle.IsChecked == true);
            var parallelism = int.TryParse((ParallelDevicesBox.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var selectedParallelism)
                ? Math.Clamp(selectedParallelism, 1, Math.Max(1, devices.Count))
                : 1;
            var completed = 0;
            await using var imageBatch = new RelaySoftwareImageBatch(); relayImageBatch = imageBatch;
            try
            {
                using var gate = new SemaphoreSlim(parallelism);
                var updateTasks = devices.Select(async device =>
                {
                    await gate.WaitAsync(cancellation.Token);
                    try
                    {
                        device.IsRunning = true;
                        SetDeviceStatus(device, "Preparing update…");
                        try
                        {
                            var selectedImage = device.AssignedImage;
                            if (selectedImage == null || !selectedImage.IsRelayStored && !File.Exists(selectedImage.Path))
                                throw new InvalidOperationException($"The assigned image for {device.Name} is no longer available.");
                            var path = selectedImage.Path;
                            var imageMetadata = selectedImage.Metadata;

                            device.ClearLog();
                            device.AppendLog("INFO", $"Update started for {device.Name} ({device.Host})");
                            device.AppendLog("INFO", selectedImage.IsRelayStored
                                ? $"Image: {selectedImage.FileName} ({selectedImage.StoredImage.Size:N0} bytes), stored on Relay {selectedImage.Relay.Name}"
                                : $"Image: {path} ({new FileInfo(path).Length:N0} bytes)");
                            device.AppendLog("INFO", $"Detected release: {(imageMetadata.IsReadable ? imageMetadata.Label : "not available")}; platform: {(string.IsNullOrWhiteSpace(imageMetadata.Platform) ? "not available" : imageMetadata.Platform)}; family: {device.Family}");
                            device.AppendLog("INFO", $"Target software: {ResolveTargetSoftware(selectedImage, imageMetadata)}");
                            device.AppendLog("INFO", $"Requested steps: cleanup={options.Cleanup}; upload={options.Upload}; add={options.Add}; activate={options.Activate}; fulltech={options.CreateFullTech}; save/reboot={options.Reboot}");
                            var alreadyInstalled = await Task.Run(() => UpdateDevice(device, selectedImage, options, imageMetadata, cancellation.Token));
                            if (alreadyInstalled)
                            {
                                SetDeviceStatus(device, "Completed - target software already installed");
                            }
                            else
                            {
                                SetDeviceStatus(device, "Refreshing device information");
                                await RefreshMetadataAfterUpdateAsync(device, cancellation.Token);
                                SetDeviceStatus(device, "Completed");
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            SetDeviceStatus(device, "Cancelled");
                            throw;
                        }
                        catch (Exception ex)
                        {
                            device.AppendLog("ERROR", ex.ToString());
                            SetDeviceStatus(device, "Failed · " + FirstLine(ex.Message));
                        }
                    }
                    finally
                    {
                        device.AppendLog("INFO", "Final status: " + device.Status);
                        device.IsRunning = false;
                        SoftwareUpdateLogWriter.Append(device);
                        gate.Release();
                        var done = Interlocked.Increment(ref completed);
                        Dispatcher.Invoke(() => UpdateOverall(done, devices.Count));
                    }
                }).ToArray();
                await Task.WhenAll(updateTasks);
                var failures = devices.Count(d => d.Status.StartsWith("Failed", StringComparison.OrdinalIgnoreCase));
                OverallStatusText.Text = failures == 0 ? "All device updates completed." : $"Completed with {failures} failure(s).";
                ModernMessageWindow.ShowMessage(this, "Software Update", failures == 0 ? "All selected devices completed the requested update steps." : $"{devices.Count - failures} device(s) completed; {failures} failed. Review the status column for details.", failures == 0 ? ModernMessageKind.Information : ModernMessageKind.Warning);
            }
            catch (OperationCanceledException)
            {
                foreach (var device in devices.Where(device => !IsTerminalStatus(device.Status)))
                {
                    device.IsRunning = false;
                    device.Status = "Cancelled";
                }

                // A cancelled run is no longer an active/completed progress operation. Keeping the
                // number of already processed devices here made a stopped three-device run appear
                // to remain at e.g. 33 percent indefinitely.
                OverallProgress.Value = 0;
                OverallPercentText.Text = "Cancelled";
                OverallStatusText.Text = "Update stopped by user.";
            }
            finally
            {
                running = false;
                CancelButton.Content = "Close";
                CancelButton.IsEnabled = true;
                ParallelDevicesBox.IsEnabled = true;
                ValidateImage();
            }
        }

        static async Task RefreshMetadataAfterUpdateAsync(SoftwareUpdateDevice device, CancellationToken token)
        {
            try
            {
                device.AppendLog("INFO", "Refreshing device metadata after the successful software update.");
                var refreshed = await SessionMetadataRefreshService.RefreshHostAsync(
                    device.Host,
                    device.Node?.SnmpProfileId,
                    token,
                    device.Node?.FilePath);
                if (refreshed == null)
                {
                    device.AppendLog("WARN", "The update completed, but device metadata could not be refreshed through SNMP.");
                    return;
                }

                SessionMetadataRefreshService.ApplyDeviceMetadata(device.Node, refreshed);
                device.AppendLog("INFO", $"Device metadata refreshed: software={refreshed.SoftwareVersion}; location={refreshed.Location}; uptime={refreshed.Uptime}");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // A metadata refresh is supplementary and must not turn an otherwise
                // successful software update into a failed update.
                device.AppendLog("WARN", $"The update completed, but refreshing device metadata failed: {ex.Message}");
            }
        }

        private bool UpdateDevice(SoftwareUpdateDevice device, SoftwareUpdateImage image, SoftwareUpdateOptions options, SoftwareImageMetadata metadata, CancellationToken token)
        {
            var localPath = image.Path;
            var credentials = SessionCredentialResolver.Resolve(device.Node);
            if (credentials == null || string.IsNullOrWhiteSpace(credentials.User) || string.IsNullOrWhiteSpace(credentials.Password)) throw new InvalidOperationException("No usable SSH credentials found");
            var relay = RelayRouteResolver.Resolve(device.Node.Host, device.Node.FilePath);
            var endpoint = ResolveSoftwareUpdateEndpoint(device, relay, token);
            var usingRelay = relay != null && endpoint.Host == "127.0.0.1";
            var host = endpoint.Host;
            var port = endpoint.Port;
            device.AppendLog("INFO", $"Resolved connection: {host}:{port}; user={credentials.User}; password=<hidden>");
            PasswordConnectionInfo CreateConnection() => new PasswordConnectionInfo(host, port, credentials.User, credentials.Password) { Timeout = TimeSpan.FromSeconds(20) };
            string remotePath = "/intflash/shared/" + image.FileName;
            var targetSoftware = ResolveTargetSoftware(image, metadata);
            device.TargetSoftware = targetSoftware;

            var installedReleases = CheckAndCleanupInstalledReleases(device, CreateConnection, credentials.Password, targetSoftware, options.Cleanup, token);
            var primaryReleases = installedReleases.Where(release => release.IsPrimary).Select(release => release.Name).ToArray();
            if (primaryReleases.Length > 0)
                device.InstalledSoftware = string.Join(", ", primaryReleases);

            if (primaryReleases.Any(release => SoftwareReleaseNamesEqual(release, targetSoftware)))
            {
                device.AppendLog("INFO", $"Target release {targetSoftware} is already installed as the Primary Release. No upload, activation or reboot is required.");
                return true;
            }

            if (usingRelay)
            {
                endpoint = RelayTcpBridge.Reopen(device.Node.Host, device.Node.Port > 0 ? device.Node.Port : 22, device.Node.FilePath);
                host = endpoint.Host;
                port = endpoint.Port;
                device.AppendLog("RELAY", $"Refreshed Relay connection after software pre-check: {host}:{port}");
            }

            if (options.Cleanup)
            {
                CleanupExistingImagesAndReleases(device, image.FileName, CreateConnection, credentials.Password, token);
                if (usingRelay)
                {
                    endpoint = RelayTcpBridge.Reopen(device.Node.Host, device.Node.Port > 0 ? device.Node.Port : 22, device.Node.FilePath);
                    host = endpoint.Host;
                    port = endpoint.Port;
                    device.AppendLog("RELAY", $"Refreshed Relay connection after Cleanup: {host}:{port}");
                }
            }

            if (options.Upload && usingRelay)
            {
                device.AppendLog("INFO", $"Relay distribution target: {device.Node.Host}:{(device.Node.Port > 0 ? device.Node.Port : 22)}");
                var hostKeySha256 = ReadHostKeySha256(CreateConnection(), token);
                device.AppendLog("INFO", "Verified device SSH host key: " + hostKeySha256);
                var relayStageStarted = false;
                var relayStageFinished = false;
                var lastRelayStageBucket = 0;
                var relayDistributionStarted = false;
                var relayDistributionFinished = false;
                var lastRelayDistributionBucket = 0;
                var relayImageSize = image.IsRelayStored
                    ? Math.Max(0L, image.StoredImage?.Size ?? 0L)
                    : Math.Max(0L, new FileInfo(localPath).Length);
                void HandleDistributionProgress(RelayProgress progress)
                {
                    if (progress.Stage == "cached")
                    {
                        SetDeviceStatus(device, LocalizationService.Text("Image already present on relay; reusing verified copy"));
                        device.AppendLog("RELAY", $"Using stored Relay image ({progress.TotalBytes:N0} bytes); no upload to the Relay is required.");
                        return;
                    }
                    if (progress.Stage == "fallback")
                    {
                        device.AppendLog("RELAY", $"The preferred target directory is unavailable; continuing with {progress.RemotePath}.");
                        return;
                    }
                    if (progress.Stage is not ("upload" or "uploaded")) return;

                    if (!relayDistributionStarted)
                    {
                        relayDistributionStarted = true;
                        var targetPath = string.IsNullOrWhiteSpace(progress.RemotePath)
                            ? "/intflash/shared/" + image.FileName
                            : progress.RemotePath;
                        device.AppendLog("RELAY", $"Transferring {image.FileName} from Relay {relay.Name} to {device.Node.Host}:{(device.Node.Port > 0 ? device.Node.Port : 22)} via SFTP ({relayImageSize:N0} bytes; target {targetPath}).");
                        device.AppendLog("RELAY", "Device transfer progress (dots represent 2%; numbers mark each 10%):");
                    }

                    var percent = Math.Clamp(progress.Percent, 0, 100);
                    var bucket = percent / 2;
                    if (bucket > lastRelayDistributionBucket)
                    {
                        var markers = new StringBuilder();
                        for (var current = lastRelayDistributionBucket + 1; current <= bucket; current++)
                        {
                            var markerPercent = current * 2;
                            markers.Append(markerPercent % 10 == 0 ? markerPercent.ToString() : ".");
                        }
                        device.AppendProgress(markers.ToString());
                        lastRelayDistributionBucket = bucket;
                    }
                    SetDeviceStatus(device, $"1. {LocalizationService.Text("Distributing image from Relay")} · {percent}%");

                    if (progress.Stage == "uploaded" && !relayDistributionFinished)
                    {
                        relayDistributionFinished = true;
                        device.AppendProgress(Environment.NewLine);
                        device.AppendLog("RELAY", $"Device transfer completed and size verified ({relayImageSize:N0} bytes; target {progress.RemotePath}).");
                    }
                }
                if (image.IsRelayStored && !string.Equals(image.Relay.Id, relay.Id, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The selected image is stored on a different Relay than the device route.");
                remotePath = (image.IsRelayStored
                    ? relayImageBatch.DistributeStoredAsync(relay, device.Node, image.StoredImage, credentials.User, credentials.Password, hostKeySha256,
                        HandleDistributionProgress, token)
                    : relayImageBatch.DistributeAsync(relay, device.Node, localPath, credentials.User, credentials.Password, hostKeySha256,
                    progress =>
                    {
                        if (progress.Stage == "hashing")
                        {
                            SetDeviceStatus(device, LocalizationService.Text("Calculating image SHA-256..."));
                            return;
                        }
                        if (progress.Stage == "cached")
                        {
                            if (relayStageStarted && !relayStageFinished) device.AppendProgress(Environment.NewLine);
                            relayStageFinished = true;
                            SetDeviceStatus(device, LocalizationService.Text("Image already present on relay; reusing verified copy"));
                            device.AppendLog("RELAY", $"Verified image already present on relay; upload skipped ({progress.TotalBytes:N0} bytes).");
                            return;
                        }
                        if (progress.Stage == "shared-staging")
                        {
                            SetDeviceStatus(device, progress.Percent > 0
                                ? $"{LocalizationService.Text("Waiting for the shared Relay image upload")} · {progress.Percent}%"
                                : LocalizationService.Text("Waiting for another device to finish the shared Relay image upload..."));
                            return;
                        }
                        if (progress.Stage is "staging" or "staged")
                        {
                            if (!relayStageStarted)
                            {
                                relayStageStarted = true;
                                device.AppendLog("RELAY", "Staging image on relay (dots represent 2%; numbers mark each 10%):");
                            }
                            var bucket = Math.Clamp(progress.Percent, 0, 100) / 2;
                            if (bucket > lastRelayStageBucket)
                            {
                                var markers = new StringBuilder();
                                for (var current = lastRelayStageBucket + 1; current <= bucket; current++)
                                {
                                    var markerPercent = current * 2;
                                    markers.Append(markerPercent % 10 == 0 ? markerPercent.ToString() : ".");
                                }
                                device.AppendProgress(markers.ToString());
                                lastRelayStageBucket = bucket;
                            }
                            SetDeviceStatus(device, $"{LocalizationService.Text("Staging image on relay")} · {progress.Percent}%");
                            if (progress.Stage == "staged" && !relayStageFinished)
                            {
                                relayStageFinished = true;
                                device.AppendProgress(Environment.NewLine);
                                device.AppendLog("RELAY", $"Image staged and SHA-256 verified ({progress.TotalBytes:N0} bytes).");
                            }
                            return;
                        }
                        HandleDistributionProgress(progress);
                    }, token)).GetAwaiter().GetResult();
                device.AppendLog("INFO", "Verified image distributed by relay to " + remotePath);
            }
            if (options.Upload && !usingRelay)
            {
                if (image.IsRelayStored) throw new InvalidOperationException("A stored Relay image can only be used by devices routed through that Relay.");
                SetDeviceStatus(device, "1. Connecting for upload…");
                device.AppendLog("INFO", $"Connecting SFTP to {host}:{port}");
                using var sftp = new SftpClient(CreateConnection());
                sftp.Connect();
                device.AppendLog("INFO", "SFTP connected");
                token.ThrowIfCancellationRequested();
                if (!sftp.Exists("/intflash/shared"))
                {
                    remotePath = "/intflash/" + Path.GetFileName(localPath);
                    device.AppendLog("INFO", "/intflash/shared is unavailable; using /intflash");
                }
                SetDeviceStatus(device, "1. Uploading to " + (remotePath.StartsWith("/intflash/shared/", StringComparison.Ordinal) ? "/intflash/shared" : "/intflash"));
                device.AppendLog("INFO", $"Uploading {localPath} to {remotePath}");
                using var input = File.OpenRead(localPath);
                var length = Math.Max(1L, input.Length);
                var lastUploadDotBucket = 0;
                device.AppendLog("UPLOAD", "Progress (dots represent 2%; numbers mark each 10%):");
                // UploadFile is synchronous and has no CancellationToken overload. Closing the
                // SFTP client interrupts a blocked transfer; the progress callback catches Stop
                // between packets without waiting for the complete image.
                using var abortRegistration = token.Register(() =>
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try { sftp.Dispose(); } catch { }
                    }));
                try
                {
                    sftp.UploadFile(input, remotePath, true, sent =>
                    {
                        token.ThrowIfCancellationRequested();
                        var percent = Math.Min(100, (int)(sent * 100UL / (ulong)length));
                        SetDeviceStatus(device, $"1. Uploading · {percent}%");
                        var bucket = percent / 2;
                        if (bucket > lastUploadDotBucket)
                        {
                            var progressText = new StringBuilder();
                            for (var currentBucket = lastUploadDotBucket + 1; currentBucket <= bucket; currentBucket++)
                            {
                                var markerPercent = currentBucket * 2;
                                progressText.Append(markerPercent % 10 == 0 ? markerPercent.ToString() : ".");
                            }
                            device.AppendProgress(progressText.ToString());
                            lastUploadDotBucket = bucket;
                        }
                    });
                }
                catch (Exception) when (token.IsCancellationRequested)
                {
                    throw new OperationCanceledException("The software image upload was stopped by the user.", token);
                }
                device.AppendProgress(Environment.NewLine);
                device.AppendLog("INFO", $"Upload completed: {input.Length:N0} bytes");
                sftp.Disconnect();
            }

            if (!options.Add && !options.Activate && !options.CreateFullTech && !options.Reboot) return false;
            SetDeviceStatus(device, "Opening SSH command channel…");
            SshClient ssh = new SshClient(CreateConnection());
            try
            {
                ssh.Connect();
            }
            catch (Exception ex) when (usingRelay && IsConnectionRefused(ex))
            {
                ssh.Dispose();
                device.AppendLog("INFO", "The local Relay tunnel expired while the image was being distributed; opening a fresh tunnel and retrying SSH once.");
                endpoint = RelayTcpBridge.Reopen(device.Node.Host, device.Node.Port > 0 ? device.Node.Port : 22, device.Node.FilePath);
                host = endpoint.Host;
                port = endpoint.Port;
                device.AppendLog("INFO", $"Refreshed Relay connection: {host}:{port}");
                ssh = new SshClient(CreateConnection());
                try { ssh.Connect(); }
                catch { ssh.Dispose(); throw; }
            }
            catch { ssh.Dispose(); throw; }
            using (ssh)
            {
            device.AppendLog("INFO", "SSH command channel connected");
            using var shell = ssh.CreateShellStream("netops-software-update", 140, 50, 1600, 900, 65536);
            EnsurePrivilegedPrompt(device, shell, credentials.Password, token);
            var softwareName = metadata.IsReadable && !string.IsNullOrWhiteSpace(metadata.Label)
                ? metadata.Label
                : Path.GetFileNameWithoutExtension(image.FileName);
            if (options.Add)
            {
                SetDeviceStatus(device, "2. Adding software…");
                var output = Execute(device, shell, "software add " + remotePath, TimeSpan.FromMinutes(30), token);
                ThrowOnCliError(output, "software add");
                softwareName = ParseSoftwareName(output, softwareName);
            }
            if (options.Activate)
            {
                SetDeviceStatus(device, "3. Activating " + softwareName + "…");
                var output = Execute(device, shell, "software activate " + softwareName, TimeSpan.FromMinutes(15), token);
                ThrowOnCliError(output, "software activate");
            }
            if (options.CreateFullTech)
            {
                var fullTechName = $"fulltech_{DateTime.Now:yyyyMMdd_HHmmss}.txt";
                var fullTechPath = "/intflash/shared/" + fullTechName;
                SetDeviceStatus(device, "4. Creating Fulltech...");
                device.AppendLog("INFO", $"Creating Fulltech file: {fullTechPath}");
                ThrowOnCliError(Execute(device, shell, "configure terminal", TimeSpan.FromMinutes(1), token), "configure terminal");
                ThrowOnCliError(Execute(device, shell, $"show fulltech file \"{fullTechPath}\"", TimeSpan.FromMinutes(30), token), "show fulltech file");
                device.AppendLog("INFO", $"Fulltech created: {fullTechPath}");
                ThrowOnCliError(Execute(device, shell, "end", TimeSpan.FromMinutes(1), token), "end");
            }
            if (options.Reboot)
            {
                SetDeviceStatus(device, "5. Saving configuration…");
                ThrowOnCliError(Execute(device, shell, "save config", TimeSpan.FromMinutes(3), token), "save config");
                SetDeviceStatus(device, "5. Requesting reboot…");
                Execute(device, shell, "reset -y", TimeSpan.FromSeconds(12), token, allowDisconnect: true);
                try { ssh.Disconnect(); } catch { }
                WaitForDeviceAfterReboot(device, device.Node.Host, token);
                return false;
            }
            try { ssh.Disconnect(); } catch { }
            }
            return false;
        }

        private void CleanupExistingImagesAndReleases(SoftwareUpdateDevice device, string imageFileName, Func<PasswordConnectionInfo> createConnection, string password, CancellationToken token)
        {
            var extension = Path.GetExtension(imageFileName)?.Trim();
            if (string.IsNullOrWhiteSpace(extension) || !Regex.IsMatch(extension, @"^\.[A-Za-z0-9]{1,12}$"))
                throw new InvalidOperationException("Cleanup cannot determine a safe image extension from the selected image.");

            SetDeviceStatus(device, $"0. Cleanup - searching for *{extension}");
            device.AppendLog("CLEANUP", $"Searching /intflash/*{extension} and /intflash/shared/*{extension} via SSH/SFTP.");
            using var sftp = new SftpClient(createConnection());
            sftp.Connect();
            var matches = new List<string>();
            foreach (var directory in new[] { "/intflash", "/intflash/shared" })
            {
                token.ThrowIfCancellationRequested();
                if (!sftp.Exists(directory))
                {
                    device.AppendLog("CLEANUP", $"Directory not available: {directory}");
                    continue;
                }

                foreach (var entry in sftp.ListDirectory(directory))
                {
                    token.ThrowIfCancellationRequested();
                    if (!entry.IsRegularFile || !string.Equals(Path.GetExtension(entry.Name), extension, StringComparison.OrdinalIgnoreCase)) continue;
                    matches.Add(entry.FullName);
                }
            }

            if (matches.Count == 0)
            {
                device.AppendLog("CLEANUP", $"No existing *{extension} images were found.");
            }
            else
            {
                device.AppendLog("CLEANUP", $"Found {matches.Count} matching image file(s).");
                foreach (var path in matches.Distinct(StringComparer.Ordinal))
                {
                    token.ThrowIfCancellationRequested();
                    device.AppendLog("CLEANUP", "Deleting " + path);
                    sftp.DeleteFile(path);
                    device.AppendLog("CLEANUP", "Deleted " + path);
                }
            }
            sftp.Disconnect();
        }

        private IReadOnlyList<InstalledSoftwareRelease> CheckAndCleanupInstalledReleases(SoftwareUpdateDevice device, Func<PasswordConnectionInfo> createConnection, string password, string targetSoftware, bool performCleanup, CancellationToken token)
        {
            var category = performCleanup ? "CLEANUP" : "PRECHECK";
            SetDeviceStatus(device, "0. Checking installed software");
            device.AppendLog(category, "Running 'show soft' to detect the installed Primary Release before transferring the image.");
            using var ssh = new SshClient(createConnection());
            ssh.Connect();
            using var shell = ssh.CreateShellStream("netops-software-cleanup", 140, 50, 1600, 900, 65536);
            EnsurePrivilegedPrompt(device, shell, password, token);
            var output = Execute(device, shell, "show soft", TimeSpan.FromMinutes(2), token);
            ThrowOnCliError(output, "show soft");

            var releases = SoftwareReleaseCleanupPolicy.Parse(output);
            if (releases.Count == 0)
            {
                device.AppendLog("WARN", "The installed software release could not be parsed from 'show soft'; the update will continue.");
                try { ssh.Disconnect(); } catch { }
                return releases;
            }

            foreach (var release in releases)
            {
                var roles = new List<string>();
                if (release.IsPrimary) roles.Add("Primary");
                if (release.IsBackup) roles.Add("Backup");
                if (release.IsNextBoot) roles.Add("Next Boot");
                device.AppendLog(category, $"Installed release: {release.Name} ({(roles.Count == 0 ? "unassigned" : string.Join(", ", roles))}).");
            }

            if (releases.Any(release => release.IsPrimary && SoftwareReleaseNamesEqual(release.Name, targetSoftware)))
            {
                try { ssh.Disconnect(); } catch { }
                return releases;
            }

            if (!performCleanup)
            {
                try { ssh.Disconnect(); } catch { }
                return releases;
            }

            var pending = releases.Where(release => release.IsNextBoot).ToArray();
            if (pending.Length > 0)
            {
                var names = string.Join(", ", pending.Select(release => release.Name));
                device.AppendLog("CLEANUP", $"Update stopped: pending Next Boot Release detected ({names}). Complete or cancel the previous software update on the switch first.");
                throw new InvalidOperationException($"Cleanup stopped: Next Boot Release {names} is still pending from a previous update.");
            }

            if (!releases.Any(release => release.IsPrimary))
                throw new InvalidOperationException("Cleanup was stopped because no Primary Release was identified in the 'show soft' output.");

            var maximumReleases = SoftwareReleaseCleanupPolicy.MaximumReleases(device.Family);
            device.AppendLog("CLEANUP", $"Release capacity for family {device.Family}: {maximumReleases}; currently installed: {releases.Count}.");
            if (releases.Count < maximumReleases)
            {
                device.AppendLog("CLEANUP", "Release capacity is available; no installed release must be removed.");
                try { ssh.Disconnect(); } catch { }
                return releases;
            }

            var removable = releases.Where(release => !release.IsPrimary && !release.IsBackup).ToArray();
            if (removable.Length == 0)
            {
                device.AppendLog("CLEANUP", "The release limit is reached, but every installed release is protected as Primary or Backup. No release was removed.");
                try { ssh.Disconnect(); } catch { }
                return releases;
            }

            foreach (var release in removable)
            {
                token.ThrowIfCancellationRequested();
                if (!Regex.IsMatch(release.Name, @"^[A-Za-z0-9][A-Za-z0-9._-]*$"))
                    throw new InvalidOperationException($"Cleanup refused the unsafe release name returned by the device: {release.Name}");
                SetDeviceStatus(device, "0. Cleanup - removing release " + release.Name);
                device.AppendLog("CLEANUP", "Removing unused release: " + release.Name);
                var removeOutput = Execute(device, shell, "software remove " + release.Name, TimeSpan.FromMinutes(15), token);
                ThrowOnCliError(removeOutput, "software remove " + release.Name);
                if (!Regex.IsMatch(removeOutput ?? string.Empty, @"(?im)\brelease\s+\S+\s+removed\s+successfully\b"))
                    throw new InvalidOperationException($"Cleanup could not verify that release {release.Name} was removed successfully.");
                device.AppendLog("CLEANUP", "Removed unused release: " + release.Name);
            }
            try { ssh.Disconnect(); } catch { }
            return releases;
        }

        private static string ResolveTargetSoftware(SoftwareUpdateImage image, SoftwareImageMetadata metadata)
        {
            if (metadata?.IsReadable == true && !string.IsNullOrWhiteSpace(metadata.Label) &&
                !string.Equals(metadata.Label, "Unknown", StringComparison.OrdinalIgnoreCase))
                return metadata.Label.Trim();
            return Path.GetFileNameWithoutExtension(image?.FileName ?? string.Empty).Trim();
        }

        private static bool SoftwareReleaseNamesEqual(string installed, string target)
        {
            static string Normalize(string value) => Regex.Replace((value ?? string.Empty).Trim(), @"\s+", string.Empty);
            return !string.IsNullOrWhiteSpace(installed) && !string.IsNullOrWhiteSpace(target) &&
                   string.Equals(Normalize(installed), Normalize(target), StringComparison.OrdinalIgnoreCase);
        }


        private RoutedEndpoint ResolveSoftwareUpdateEndpoint(SoftwareUpdateDevice device, RelayProfile relay, CancellationToken token)
        {
            var targetPort = device.Node.Port > 0 ? device.Node.Port : 22;
            if (relay == null)
                return RelayTcpBridge.Resolve(device.Node.Host, targetPort, device.Node.FilePath);

            const int maximumAttempts = 4;
            Exception lastError = null;
            for (var attempt = 1; attempt <= maximumAttempts; attempt++)
            {
                token.ThrowIfCancellationRequested();
                SetDeviceStatus(device, $"1. Connecting to SSH through Relay · attempt {attempt}/{maximumAttempts}");
                device.AppendLog("RELAY", $"Checking SSH reachability for {device.Node.Host}:{targetPort} (attempt {attempt}/{maximumAttempts}).");
                try
                {
                    return (attempt == 1
                        ? RelayTcpBridge.ResolveAsync(device.Node.Host, targetPort, device.Node.FilePath, token)
                        : RelayTcpBridge.ReopenAsync(device.Node.Host, targetPort, device.Node.FilePath, token))
                        .GetAwaiter().GetResult();
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (IsTransientRelaySshFailure(ex) && attempt < maximumAttempts)
                {
                    lastError = ex;
                    device.AppendLog("RELAY", "SSH is not ready through the Relay yet. Retrying in 5 seconds.");
                    Task.Delay(TimeSpan.FromSeconds(5), token).GetAwaiter().GetResult();
                }
            }

            throw lastError ?? new IOException($"The Relay could not reach {device.Node.Host}:{targetPort}.");
        }

        private static bool IsTransientRelaySshFailure(Exception error)
        {
            for (var current = error; current != null; current = current.InnerException)
            {
                if (current is TimeoutException or System.Net.WebSockets.WebSocketException)
                    return true;
                if (current is System.Net.Sockets.SocketException socket
                    && socket.SocketErrorCode is System.Net.Sockets.SocketError.TimedOut
                        or System.Net.Sockets.SocketError.ConnectionRefused
                        or System.Net.Sockets.SocketError.HostUnreachable
                        or System.Net.Sockets.SocketError.NetworkUnreachable)
                    return true;
                if (current.Message.Contains("timed out", StringComparison.OrdinalIgnoreCase)
                    || current.Message.Contains("connection refused", StringComparison.OrdinalIgnoreCase)
                    || current.Message.Contains("actively refused", StringComparison.OrdinalIgnoreCase)
                    || current.Message.Contains("unreachable", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool IsConnectionRefused(Exception error)
        {
            for (var current = error; current != null; current = current.InnerException)
            {
                if (current is System.Net.Sockets.SocketException socket
                    && socket.SocketErrorCode == System.Net.Sockets.SocketError.ConnectionRefused)
                    return true;

                if (current.GetType().FullName == "Renci.SshNet.SocketException"
                    && current.Message.Contains("actively refused", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string ReadHostKeySha256(ConnectionInfo connection, CancellationToken token)
        {
            string fingerprint = null;
            using var probe = new SshClient(connection);
            probe.HostKeyReceived += (_, key) =>
            {
                fingerprint = NormalizeSshHostKeySha256(key.FingerPrintSHA256);
                key.CanTrust = !string.IsNullOrWhiteSpace(fingerprint);
            };
            using var registration = token.Register(() => probe.Dispose());
            probe.Connect();
            try
            {
                if (string.IsNullOrWhiteSpace(fingerprint))
                    throw new InvalidDataException("The device did not provide a valid SHA-256 SSH host key.");
                return fingerprint;
            }
            finally { try { probe.Disconnect(); } catch { } }
        }

        private static string NormalizeSshHostKeySha256(string fingerprint)
        {
            var value = fingerprint?.Trim();
            if (string.IsNullOrWhiteSpace(value)) return null;
            if (value.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase)) value = value[7..];
            if (value.Length is < 43 or > 44 || value.Any(character => !char.IsLetterOrDigit(character) && character is not '+' and not '/' and not '=')) return null;
            return "SHA256:" + value.TrimEnd('=');
        }

        private void WaitForDeviceAfterReboot(SoftwareUpdateDevice device, string host, CancellationToken token)
        {
            // Keep the exact route of the updated session for the complete reboot
            // check. A host can exist in more than one folder with different routes;
            // resolving by host alone would either ping locally or report a conflict.
            using var route = RelayOperationContext.ForHost(host, device.Node.FilePath);
            var offlineTimeout = TimeSpan.FromMinutes(5);
            var onlineTimeout = TimeSpan.FromMinutes(20);
            var pollInterval = TimeSpan.FromSeconds(2);

            SetDeviceStatus(device, "6. Waiting for device to restart...");
            device.AppendLog("PING", $"Waiting up to {offlineTimeout.TotalMinutes:0} minutes for {host} to stop responding.");
            var watch = Stopwatch.StartNew();
            var offlineObserved = false;
            var nextProgressMarkerSeconds = 10;
            while (watch.Elapsed < offlineTimeout)
            {
                token.ThrowIfCancellationRequested();
                if (!IsPingReachable(host))
                {
                    offlineObserved = true;
                    device.AppendProgress(Environment.NewLine);
                    device.AppendLog("PING", $"Device stopped responding after {watch.Elapsed:hh\\:mm\\:ss}.");
                    break;
                }

                device.AppendProgress(".");
                Task.Delay(pollInterval, token).GetAwaiter().GetResult();
                AppendPingWaitTimeMarker(device, watch.Elapsed, ref nextProgressMarkerSeconds);
            }

            if (!offlineObserved)
            {
                device.AppendProgress(Environment.NewLine);
                throw new TimeoutException($"The reboot was requested, but {host} did not stop responding within {offlineTimeout.TotalMinutes:0} minutes.");
            }

            SetDeviceStatus(device, "6. Waiting for device to come online...");
            device.AppendLog("PING", $"Waiting up to {onlineTimeout.TotalMinutes:0} minutes for {host} to respond again.");
            watch.Restart();
            nextProgressMarkerSeconds = 10;
            while (watch.Elapsed < onlineTimeout)
            {
                token.ThrowIfCancellationRequested();
                if (IsPingReachable(host))
                {
                    device.AppendProgress(Environment.NewLine);
                    device.AppendLog("PING", $"Device is reachable again after {watch.Elapsed:hh\\:mm\\:ss}.");
                    SetDeviceStatus(device, "6. Device reachable again");
                    return;
                }

                device.AppendProgress(".");
                Task.Delay(pollInterval, token).GetAwaiter().GetResult();
                AppendPingWaitTimeMarker(device, watch.Elapsed, ref nextProgressMarkerSeconds);
            }

            device.AppendProgress(Environment.NewLine);
            throw new TimeoutException($"{host} did not become reachable within {onlineTimeout.TotalMinutes:0} minutes after the reboot.");
        }

        private static void AppendPingWaitTimeMarker(SoftwareUpdateDevice device, TimeSpan elapsed, ref int nextMarkerSeconds)
        {
            while (elapsed.TotalSeconds >= nextMarkerSeconds)
            {
                device.AppendProgress(nextMarkerSeconds.ToString());
                nextMarkerSeconds += 10;
            }
        }

        private static bool IsPingReachable(string host)
        {
            try
            {
                return RelayNetworkProbe.PingAsync(host, 1500).GetAwaiter().GetResult()?.Status == IPStatus.Success;
            }
            catch
            {
                return false;
            }
        }

        private string Execute(SoftwareUpdateDevice device, ShellStream shell, string command, TimeSpan timeout, CancellationToken token, bool allowDisconnect = false)
        {
            device.AppendLog("SEND", command);
            shell.WriteLine(command);
            var buffer = new StringBuilder();
            var watch = Stopwatch.StartNew();
            var lastData = Stopwatch.StartNew();
            var backupRemovalConfirmed = false;
            var existingReleaseSkipConfirmed = false;
            var signatureCheckSeen = false;
            var nextSignatureStatus = TimeSpan.Zero;
            while (watch.Elapsed < timeout)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if (shell.DataAvailable)
                    {
                        var received = shell.Read();
                        buffer.Append(received);
                        device.AppendRawOutput(received);
                        lastData.Restart();

                        if (command.TrimStart().StartsWith("software add ", StringComparison.OrdinalIgnoreCase)
                            && buffer.ToString().Contains("Checking signature", StringComparison.OrdinalIgnoreCase))
                        {
                            signatureCheckSeen = true;
                            if (watch.Elapsed >= nextSignatureStatus)
                            {
                                SetDeviceStatus(device, $"2. Verifying and installing software on the device · {watch.Elapsed:mm\\:ss}");
                                nextSignatureStatus = watch.Elapsed.Add(TimeSpan.FromSeconds(10));
                            }
                        }

                        // FabricEngine uses both "The backup image ..." and
                        // "The image (<release>) ..." for this software-add prompt.
                        if (!backupRemovalConfirmed && IsBackupImageRemovalPrompt(command, buffer.ToString()))
                        {
                            backupRemovalConfirmed = true;
                            device.AppendLog("INFO", "The switch requires removal of the existing image before the new image can be added.");
                            device.AppendLog("SEND", "y (confirm removal of existing image)");
                            shell.WriteLine("y");
                            lastData.Restart();
                        }

                        if (!existingReleaseSkipConfirmed && IsExistingReleaseReAddPrompt(command, buffer.ToString()))
                        {
                            existingReleaseSkipConfirmed = true;
                            device.AppendLog("INFO", "The software release already exists on the switch. Skipping re-add and using the installed release.");
                            device.AppendLog("SEND", "n (keep existing release and skip re-add)");
                            shell.WriteLine("n");
                            lastData.Restart();
                        }

                    }
                    else if (lastData.Elapsed > TimeSpan.FromSeconds(1) && IsSoftwareAddComplete(command, buffer.ToString())) break;
                    else if (lastData.Elapsed > TimeSpan.FromMilliseconds(450) && HasCliPrompt(buffer.ToString())) break;
                    else if (allowDisconnect && lastData.Elapsed > TimeSpan.FromSeconds(2) && buffer.Length > command.Length) break;
                    else if (signatureCheckSeen && watch.Elapsed >= nextSignatureStatus)
                    {
                        SetDeviceStatus(device, $"2. Verifying and installing software on the device · {watch.Elapsed:mm\\:ss}");
                        nextSignatureStatus = watch.Elapsed.Add(TimeSpan.FromSeconds(10));
                    }
                }
                catch when (allowDisconnect) { break; }
                Thread.Sleep(100);
            }
            if (watch.Elapsed >= timeout)
            {
                var tail = CleanForMessage(buffer.ToString(), 500);
                device.AppendLog("TIMEOUT", $"Command did not return a recognized CLI prompt within {timeout}. Last output: {tail}");
                throw new TimeoutException(command + " did not finish before the timeout. Last switch output: " + tail);
            }
            device.AppendLog("INFO", $"Command completed after {watch.Elapsed:hh\\:mm\\:ss}");
            return buffer.ToString();
        }

        private static bool IsBackupImageRemovalPrompt(string command, string output)
        {
            if (string.IsNullOrWhiteSpace(command) ||
                !command.TrimStart().StartsWith("software add ", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(output))
                return false;

            var tail = output.Substring(Math.Max(0, output.Length - 1200));
            return Regex.IsMatch(
                tail,
                @"(?is)(?:the\s+)?(?:backup\s+)?image(?:\s*\([^\r\n)]*\))?.*?needs\s+to\s+be\s+removed.*?enough\s+space.*?do\s+you\s+want\s+to\s+remove\s+it\s+now\s*\?.*?(?:\(\s*y\s*/\s*n\s*\)|\[\s*y\s*/\s*n\s*\])\s*\??\s*$");
        }

        private static bool IsExistingReleaseReAddPrompt(string command, string output)
        {
            if (string.IsNullOrWhiteSpace(command) ||
                !command.TrimStart().StartsWith("software add ", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(output))
                return false;

            var tail = output.Substring(Math.Max(0, output.Length - 1200));
            return Regex.IsMatch(
                tail,
                @"(?is)version\s+.+?already\s+exists\s+in\s+/intflash/release/\s*\.?.*?do\s+you\s+want\s+to\s+re-add\s+it\s*\?.*?(?:\(\s*y\s*/\s*n\s*\)|\[\s*y\s*/\s*n\s*\])\s*\??\s*$");
        }

        private static bool HasCliPrompt(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            var tail = text.Substring(Math.Max(0, text.Length - 600));
            return Regex.IsMatch(tail, @"(?m)^[^\r\n]{0,180}[#>]%?\s*$");
        }

        private static bool IsSoftwareAddComplete(string command, string output)
        {
            if (string.IsNullOrWhiteSpace(command)
                || !command.TrimStart().StartsWith("software add ", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(output)) return false;
            var tail = output.Substring(Math.Max(0, output.Length - 2400));
            return Regex.IsMatch(tail,
                @"(?im)(?:extraction\s+of\s+(?:file\s+)?\S+\s+to\s+/intflash/release/\S+\s+successful|software\s+(?:add|installation).*?success(?:ful|fully)|(?:image|release).*?successfully\s+(?:added|installed))");
        }

        private static void Drain(ShellStream shell, TimeSpan wait, CancellationToken token)
        {
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < wait) { token.ThrowIfCancellationRequested(); if (shell.DataAvailable) shell.Read(); Thread.Sleep(50); }
        }

        private static void EnsurePrivilegedPrompt(SoftwareUpdateDevice device, ShellStream shell, string password, CancellationToken token)
        {
            var initial = ReadUntilQuiet(device, shell, TimeSpan.FromSeconds(4), token);
            if (!Regex.IsMatch(initial, @"(?m)>\s*$")) return;

            device.AppendLog("SEND", "enable");
            shell.WriteLine("enable");
            var response = ReadUntilQuiet(device, shell, TimeSpan.FromSeconds(5), token);
            if (Regex.IsMatch(response, @"(?i)password\s*[:>]\s*$"))
            {
                device.AppendLog("SEND", "<enable password hidden>");
                shell.WriteLine(password ?? string.Empty);
                response += ReadUntilQuiet(device, shell, TimeSpan.FromSeconds(5), token);
            }
            if (!Regex.IsMatch(response, @"(?m)#%?\s*$"))
                throw new InvalidOperationException("Could not enter privileged CLI mode before the software update.");
        }

        private static string ReadUntilQuiet(SoftwareUpdateDevice device, ShellStream shell, TimeSpan timeout, CancellationToken token)
        {
            var result = new StringBuilder();
            var watch = Stopwatch.StartNew();
            var lastData = Stopwatch.StartNew();
            while (watch.Elapsed < timeout)
            {
                token.ThrowIfCancellationRequested();
                if (shell.DataAvailable)
                {
                    var received = shell.Read();
                    result.Append(received);
                    device.AppendRawOutput(received);
                    lastData.Restart();
                }
                else if (result.Length > 0 && lastData.Elapsed > TimeSpan.FromMilliseconds(500)) break;
                Thread.Sleep(50);
            }
            return result.ToString();
        }

        private static string CleanForMessage(string value, int maximumLength)
        {
            var clean = Regex.Replace(value ?? string.Empty, @"\x1B(?:[@-Z\\-_]|\[[0-?]*[ -/]*[@-~])", string.Empty)
                .Replace("\r", " ").Replace("\n", " ").Trim();
            clean = Regex.Replace(clean, @"\s+", " ");
            return clean.Length <= maximumLength ? clean : clean.Substring(clean.Length - maximumLength);
        }

        private static void ThrowOnCliError(string output, string step)
        {
            const string errorPattern = @"(?im)(error|failed|invalid|not found|does not exist|incompatible|insufficient space|does(?:n['’]?t| not) have enough (?:flash )?space|no space left|unable to|cannot|can not|has not yet been committed)";
            if (!Regex.IsMatch(output ?? "", errorPattern)) return;

            var errorLine = Regex.Match(
                output ?? string.Empty,
                @"(?im)^.*(?:error|failed|invalid|not found|does not exist|incompatible|insufficient space|does(?:n['’]?t| not) have enough (?:flash )?space|no space left|unable to|cannot|can not|has not yet been committed).*$").Value;
            throw new InvalidOperationException(step + ": " + FirstLine(errorLine));
        }

        private static string ParseSoftwareName(string output, string fallback)
        {
            var patterns = new[]
            {
                @"(?im)Version\s+(?<n>[A-Za-z0-9][A-Za-z0-9._-]+)\s+already\s+exists\s+in\s+/intflash/release/",
                @"(?im)Extraction\s+of\s+(?<n>[A-Za-z0-9][A-Za-z0-9._-]+)\s+to\s+/intflash/release/",
                @"(?im)Extracting\s+software\s+version\s+(?<n>[A-Za-z0-9][A-Za-z0-9._-]+)\s+from\s+",
                @"(?im)/intflash/release/(?<n>[A-Za-z0-9][A-Za-z0-9._-]+)\s+successful",
                "(?im)software\\s+name\\s*[:=]\\s*[\"']?(?<n>[A-Za-z0-9._-]+)",
                "(?im)(?:added|installed|unpacked)\\s+(?:software\\s+)?[\"']?(?<n>[A-Za-z0-9][A-Za-z0-9._-]+)",
                @"(?im)activate\s+(?<n>[A-Za-z0-9][A-Za-z0-9._-]+)"
            };
            foreach (var pattern in patterns) { var match = Regex.Match(output ?? "", pattern); if (match.Success) return match.Groups["n"].Value.Trim('"', '\''); }
            return fallback;
        }

        private void SetDeviceStatus(SoftwareUpdateDevice device, string status)
        {
            void Apply()
            {
                device.Status = status;
                RefreshOverallProgress();
            }
            if (Dispatcher.CheckAccess()) Apply(); else Dispatcher.Invoke(Apply);
        }

        private void Details_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not SoftwareUpdateDevice device) return;
            var window = new SoftwareUpdateLogWindow(device) { Owner = this, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            window.Show();
            window.Activate();
        }

        private void UpdateOverall(int complete, int total)
        {
            var percent = total == 0 ? 0 : complete * 100 / total;
            OverallProgress.Value = percent;
            OverallPercentText.Text = percent + "%";
            RefreshOverallProgress(complete, total);
        }

        private void RefreshOverallProgress(int? completedOverride = null, int? totalOverride = null)
        {
            if (OverallStatusText == null || OverallProgress == null || OverallPercentText == null) return;

            var total = totalOverride ?? devices.Count;
            var completed = completedOverride ?? devices.Count(device => IsTerminalStatus(device.Status));
            var active = devices.Count(device => device.IsRunning && !IsTerminalStatus(device.Status));
            var waiting = Math.Max(0, total - completed - active);
            var percent = total == 0 ? 0 : completed * 100 / total;

            OverallProgress.Value = percent;
            OverallPercentText.Text = percent + "%";
            OverallStatusText.Text = active > 0
                ? $"{active} update(s) running · {completed} of {total} completed"
                : waiting > 0
                    ? $"{waiting} device(s) waiting · {completed} of {total} completed"
                    : $"{completed} of {total} completed";
        }

        private static bool IsTerminalStatus(string status)
        {
            return status?.StartsWith("Completed", StringComparison.OrdinalIgnoreCase) == true
                || status?.StartsWith("Failed", StringComparison.OrdinalIgnoreCase) == true
                || status?.StartsWith("Cancelled", StringComparison.OrdinalIgnoreCase) == true;
        }
        private static string FirstLine(string text) => (text ?? "Unknown error").Replace("\r", "").Split('\n').FirstOrDefault(line => !string.IsNullOrWhiteSpace(line))?.Trim() ?? "Unknown error";
        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            if (!running)
            {
                Close();
                return;
            }

            if (cancellation?.IsCancellationRequested == true)
            {
                ModernMessageWindow.ShowMessage(this, "Software Update", "The stop request is already being processed. The active transfer is being closed.", ModernMessageKind.Information);
                return;
            }

            CancelButton.Content = "Stopping...";
            CancelButton.IsEnabled = false;
            OverallPercentText.Text = "Stopping";
            OverallStatusText.Text = "Stop requested. Cancelling active transfers...";
            foreach (var device in devices.Where(device => device.IsRunning && !IsTerminalStatus(device.Status)))
            {
                device.AppendLog("INFO", "Stop requested by user. Cancelling the active operation.");
                SetDeviceStatus(device, "Stopping...");
            }

            cancellation?.Cancel();
            ModernMessageWindow.ShowMessage(this, "Software Update", "Stop requested. Active uploads and update operations are being cancelled. Closing a current network transfer can take a few seconds.", ModernMessageKind.Information);
        }
        private void SoftwareUpdateWindow_Closing(object sender, CancelEventArgs e) { if (!running) return; e.Cancel = true; cancellation?.Cancel(); }
    }

    internal sealed class SoftwareUpdateDevice : INotifyPropertyChanged
    {
        private readonly object logSync = new();
        private readonly StringBuilder log = new();
        private string status = "Ready";
        private bool isRunning;
        private string statusTitle = "Ready";
        private string statusDetail = "Waiting to start";
        private string statusVisualState = "Ready";
        private string installedSoftware;
        private string targetSoftware;
        private int statusStep;
        private IReadOnlyList<SoftwareUpdateStepIndicator> stepIndicators;
        public SoftwareUpdateDevice(SessionNode node)
        {
            Node = node;
            Family = SoftwareFamilyDetector.DetectDeviceFamily(node);
            installedSoftware = string.IsNullOrWhiteSpace(node.SoftwareVersion) ? "—" : node.SoftwareVersion;
            targetSoftware = "—";
            statusStep = -1;
            stepIndicators = BuildStepIndicators(-1, "Ready");
        }
        public SessionNode Node { get; }
        public string Name => Node.Name;
        public string Host => Node.Host;
        public string DeviceType => string.IsNullOrWhiteSpace(Node.SwitchType) ? "Not specified" : Node.SwitchType;
        public string Family { get; }
        public string AssignedImagePath { get; private set; }
        public SoftwareUpdateImage AssignedImage { get; private set; }
        public string ImageName => AssignedImage?.FileName ?? "No matching image";
        public string InstalledSoftware { get => installedSoftware; set { installedSoftware = string.IsNullOrWhiteSpace(value) ? "—" : value; Notify(nameof(InstalledSoftware)); } }
        public string TargetSoftware { get => targetSoftware; set { targetSoftware = string.IsNullOrWhiteSpace(value) ? "—" : value; Notify(nameof(TargetSoftware)); } }
        public ImageCompatibility Compatibility { get; set; }
        public string Status
        {
            get => status;
            set
            {
                status = value ?? string.Empty;
                UpdateStatusVisuals(status);
                Notify(nameof(Status));
            }
        }
        public string StatusTitle { get => statusTitle; private set { statusTitle = value; Notify(nameof(StatusTitle)); } }
        public string StatusDetail { get => statusDetail; private set { statusDetail = value; Notify(nameof(StatusDetail)); } }
        public string StatusVisualState { get => statusVisualState; private set { statusVisualState = value; Notify(nameof(StatusVisualState)); } }
        public int StatusStep { get => statusStep; private set { statusStep = value; Notify(nameof(StatusStep)); } }
        public string StatusSortKey => $"{StatusStep:D2}|{StatusVisualState}|{StatusTitle}";
        public IReadOnlyList<SoftwareUpdateStepIndicator> StepIndicators { get => stepIndicators; private set { stepIndicators = value; Notify(nameof(StepIndicators)); } }
        public bool IsRunning { get => isRunning; set { isRunning = value; Notify(nameof(IsRunning)); } }
        public string LogText { get { lock (logSync) return log.ToString(); } }

        public void AssignImage(SoftwareUpdateImage image)
        {
            AssignedImage = image;
            AssignedImagePath = image?.Path ?? string.Empty;
            Notify(nameof(AssignedImage));
            Notify(nameof(AssignedImagePath));
            Notify(nameof(ImageName));
            TargetSoftware = image == null
                ? "—"
                : image.Metadata?.IsReadable == true && !string.IsNullOrWhiteSpace(image.Metadata.Label) && !string.Equals(image.Metadata.Label, "Unknown", StringComparison.OrdinalIgnoreCase)
                    ? image.Metadata.Label
                    : System.IO.Path.GetFileNameWithoutExtension(image.FileName);
        }

        public void ClearAssignedImage()
        {
            AssignedImage = null;
            AssignedImagePath = string.Empty;
            Notify(nameof(AssignedImage));
            Notify(nameof(AssignedImagePath));
            Notify(nameof(ImageName));
            TargetSoftware = "—";
        }

        private void UpdateStatusVisuals(string value)
        {
            var text = (value ?? string.Empty).Trim();
            var match = Regex.Match(text, @"^(?<step>[0-6])\.\s*(?<title>.*)$");
            var step = match.Success && int.TryParse(match.Groups["step"].Value, out var parsedStep) ? parsedStep : StatusStep;
            var title = match.Success ? match.Groups["title"].Value.Trim() : text;
            title = title.TrimEnd('.', '…');

            if (text.StartsWith("Completed", StringComparison.OrdinalIgnoreCase))
            {
                StatusStep = 6;
                StatusVisualState = "Success";
                StatusTitle = "Completed";
                StatusDetail = text.Contains("already installed", StringComparison.OrdinalIgnoreCase)
                    ? "Target software is already the active Primary Release"
                    : "6. Device reachable · update successful";
            }
            else if (text.StartsWith("Failed", StringComparison.OrdinalIgnoreCase))
            {
                StatusStep = Math.Max(0, step);
                StatusVisualState = "Failed";
                StatusTitle = $"Failed at step {StatusStep}";
                StatusDetail = text.Replace("Failed ·", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
            }
            else if (text.StartsWith("Cancelled", StringComparison.OrdinalIgnoreCase))
            {
                StatusVisualState = "Cancelled";
                StatusTitle = "Cancelled";
                StatusDetail = "Update was cancelled";
            }
            else if (text.Equals("Ready", StringComparison.OrdinalIgnoreCase))
            {
                StatusStep = -1;
                StatusVisualState = "Ready";
                StatusTitle = "Ready";
                StatusDetail = "Waiting to start";
            }
            else
            {
                StatusStep = Math.Max(0, step);
                var waiting = text.Contains("Waiting", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("restart", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("come online", StringComparison.OrdinalIgnoreCase);
                StatusVisualState = waiting ? "Waiting" : "Active";
                StatusTitle = match.Success ? $"{StatusStep}. {title}" : title;
                StatusDetail = DescribeStep(StatusStep, text);
            }

            StepIndicators = BuildStepIndicators(StatusStep, StatusVisualState);
            Notify(nameof(StatusSortKey));
        }

        private static string DescribeStep(int step, string statusText)
        {
            if (statusText.Contains("reachable again", StringComparison.OrdinalIgnoreCase)) return "Device responded to ping again";
            if (statusText.Contains("Waiting", StringComparison.OrdinalIgnoreCase)) return "Reboot requested · monitoring ping";
            if (statusText.Contains("SSH", StringComparison.OrdinalIgnoreCase)) return "Opening device command channel";
            return step switch
            {
                0 => "Checking and removing obsolete images and releases",
                1 => "Transferring software image",
                2 => "Installing image on device",
                3 => "Selecting the new software release",
                4 => "Creating diagnostic Fulltech file",
                5 => "Saving configuration and requesting restart",
                6 => "Monitoring and verifying device restart",
                _ => statusText
            };
        }

        private static IReadOnlyList<SoftwareUpdateStepIndicator> BuildStepIndicators(int currentStep, string visualState)
        {
            var indicators = new List<SoftwareUpdateStepIndicator>(7);
            for (var step = 0; step <= 6; step++)
            {
                var state = "Pending";
                if (visualState == "Success" || step < currentStep) state = "Complete";
                else if (step == currentStep)
                    state = visualState == "Failed" ? "Failed" : visualState == "Waiting" ? "Waiting" : visualState == "Active" ? "Current" : "Pending";
                indicators.Add(new SoftwareUpdateStepIndicator(state));
            }
            return indicators;
        }

        public void ClearLog()
        {
            lock (logSync) log.Clear();
            Notify(nameof(LogText));
        }

        public void AppendLog(string category, string message)
        {
            lock (logSync)
                log.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(" [").Append(category).Append("] ").AppendLine(message ?? string.Empty);
            Notify(nameof(LogText));
        }

        public void AppendRawOutput(string output)
        {
            if (string.IsNullOrEmpty(output)) return;
            lock (logSync)
            {
                log.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).AppendLine(" [RECV]");
                log.Append(output);
                if (!output.EndsWith("\n", StringComparison.Ordinal)) log.AppendLine();
            }
            Notify(nameof(LogText));
        }

        public void AppendProgress(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            lock (logSync) log.Append(text);
            Notify(nameof(LogText));
        }

        private void Notify(string propertyName)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess()) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            else dispatcher.BeginInvoke(new Action(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName))));
        }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    internal sealed class SoftwareUpdateStepIndicator
    {
        public SoftwareUpdateStepIndicator(string state) => State = state;
        public string State { get; }
    }

    internal sealed class SoftwareUpdateImage
    {
        public SoftwareUpdateImage(string path, SoftwareImageMetadata metadata, IReadOnlyList<string> families)
        {
            Path = path ?? string.Empty;
            Metadata = metadata ?? SoftwareImageMetadata.Empty;
            Families = families ?? Array.Empty<string>();
        }

        public SoftwareUpdateImage(RelayProfile relay, RelayStoredImage image)
        {
            Relay = relay ?? throw new ArgumentNullException(nameof(relay));
            StoredImage = image ?? throw new ArgumentNullException(nameof(image));
            Path = $"relay://{relay.Id}/{image.Sha256}";
            var supportedModels = image.Chassis ?? Array.Empty<string>();
            var metadataFamilies = SoftwareFamilyDetector.DetectFamiliesFromText(
                string.Join(" ", new[] { image.Platform }.Concat(supportedModels)));
            var hasMetadata = image.HasDistributionInfo ||
                              !string.IsNullOrWhiteSpace(image.Label) ||
                              !string.IsNullOrWhiteSpace(image.Platform) ||
                              supportedModels.Length > 0;
            Metadata = hasMetadata
                ? new SoftwareImageMetadata(
                    string.IsNullOrWhiteSpace(image.Label) ? "Unknown" : image.Label,
                    image.Platform ?? string.Empty,
                    image.Version ?? string.Empty,
                    image.Build ?? string.Empty,
                    image.ReleaseStatus ?? string.Empty,
                    supportedModels,
                    metadataFamilies,
                    true)
                : SoftwareImageMetadata.Empty;
            Families = metadataFamilies.Count > 0
                ? metadataFamilies
                : SoftwareFamilyDetector.DetectFamiliesFromImage(image.FileName);
        }

        public string Path { get; }
        public string FileName => IsRelayStored ? StoredImage.FileName : System.IO.Path.GetFileName(Path);
        public SoftwareImageMetadata Metadata { get; }
        public IReadOnlyList<string> Families { get; }
        public RelayProfile Relay { get; }
        public RelayStoredImage StoredImage { get; }
        public bool IsRelayStored => StoredImage != null;
    }

    internal static class SoftwareUpdateLogWriter
    {
        private static readonly object Sync = new();

        public static void Append(SoftwareUpdateDevice device)
        {
            try
            {
                var folder = NetOpsDataPath.Root;
                Directory.CreateDirectory(folder);
                var path = Path.Combine(folder, "software-update.log");
                var header = Environment.NewLine + new string('=', 96) + Environment.NewLine
                    + $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} | {device.Name} | {device.Host} | {device.Status}" + Environment.NewLine
                    + new string('=', 96) + Environment.NewLine;
                lock (Sync) File.AppendAllText(path, header + device.LogText, Encoding.UTF8);
            }
            catch
            {
                // Diagnostic logging must never hide the actual device update result.
            }
        }
    }

    internal enum ImageCompatibility { Unknown, Compatible, Conflict }
    internal sealed record SoftwareUpdateOptions(bool Cleanup, bool Upload, bool Add, bool Activate, bool CreateFullTech, bool Reboot);

    public sealed record SoftwareImageMetadata(
        string Label,
        string Platform,
        string Version,
        string Build,
        string ReleaseStatus,
        IReadOnlyList<string> SupportedModels,
        IReadOnlyList<string> DetectedFamilies,
        bool IsReadable)
    {
        public static SoftwareImageMetadata Empty { get; } = new("", "", "", "", "", Array.Empty<string>(), Array.Empty<string>(), false);
    }

    public static class SoftwareImageMetadataReader
    {
        public static SoftwareImageMetadata Read(string path)
        {
            var inferred = InferFromFileName(path);
            try
            {
                using var file = File.OpenRead(path);
                var gzipOffset = FindGzipOffset(file);
                if (gzipOffset < 0) return inferred;
                file.Position = gzipOffset;
                using var gzip = new GZipStream(file, CompressionMode.Decompress, leaveOpen: false);
                using var tar = new TarReader(gzip, leaveOpen: false);
                TarEntry entry;
                while ((entry = tar.GetNextEntry()) != null)
                {
                    if (!string.Equals(Path.GetFileName(entry.Name), "distribution.info", StringComparison.OrdinalIgnoreCase) || entry.DataStream == null) continue;
                    using var reader = new StreamReader(entry.DataStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);
                    return Merge(ParseDistributionInfo(reader.ReadToEnd()), inferred);
                }
            }
            catch
            {
                // The filename-based compatibility check remains available for legacy packages.
            }
            return inferred;
        }

        private static SoftwareImageMetadata InferFromFileName(string path)
        {
            var fileName = Path.GetFileNameWithoutExtension(path ?? string.Empty);
            var match = Regex.Match(fileName,
                @"(?i)^(?:VOSS[-_]?)?(?<platform>\d{4})[._-](?<release>\d[A-Za-z0-9._-]*)$");
            if (!match.Success) return SoftwareImageMetadata.Empty;

            var platform = match.Groups["platform"].Value;
            var release = match.Groups["release"].Value;
            var families = SoftwareFamilyDetector.DetectFamiliesFromText(platform);
            return new SoftwareImageMetadata(release, platform, release, "", "", Array.Empty<string>(), families, true);
        }

        private static SoftwareImageMetadata Merge(SoftwareImageMetadata embedded, SoftwareImageMetadata inferred)
        {
            static bool Missing(string value) => string.IsNullOrWhiteSpace(value) ||
                                                  string.Equals(value, "Unknown", StringComparison.OrdinalIgnoreCase);
            var families = embedded.DetectedFamilies.Count > 0 ? embedded.DetectedFamilies : inferred.DetectedFamilies;
            return new SoftwareImageMetadata(
                Missing(embedded.Label) ? inferred.Label : embedded.Label,
                Missing(embedded.Platform) ? inferred.Platform : embedded.Platform,
                Missing(embedded.Version) ? inferred.Version : embedded.Version,
                Missing(embedded.Build) ? inferred.Build : embedded.Build,
                embedded.ReleaseStatus,
                embedded.SupportedModels,
                families,
                embedded.IsReadable || inferred.IsReadable);
        }

        private static long FindGzipOffset(Stream stream)
        {
            var length = (int)Math.Min(8192, stream.Length);
            var header = new byte[length];
            var read = stream.Read(header, 0, header.Length);
            for (var index = 0; index + 2 < read; index++)
                if (header[index] == 0x1f && header[index + 1] == 0x8b && header[index + 2] == 0x08)
                    return index;
            return -1;
        }

        private static SoftwareImageMetadata ParseDistributionInfo(string text)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rawLine in (text ?? "").Replace("\r", "").Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                var equals = line.IndexOf('=');
                if (equals <= 0) continue;
                values[line[..equals].Trim()] = line[(equals + 1)..].Trim().Trim('"', '\'');
            }

            values.TryGetValue("LABEL", out var label);
            values.TryGetValue("PLATFORM", out var platform);
            values.TryGetValue("VERSION", out var version);
            values.TryGetValue("BUILD", out var build);
            values.TryGetValue("RELEASESTATUS", out var releaseStatus);
            values.TryGetValue("CHASSIS", out var chassis);
            values.TryGetValue("POEPSE", out var poePse);
            if (string.IsNullOrWhiteSpace(label)) label = string.Join(".", new[] { version, build }.Where(value => !string.IsNullOrWhiteSpace(value)));
            var familyText = string.Join(" ", platform ?? "", chassis ?? "", poePse ?? "", text ?? "");
            var families = SoftwareFamilyDetector.DetectFamiliesFromText(familyText);
            var supportedModels = (chassis ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return new SoftwareImageMetadata(label ?? "Unknown", platform ?? "", version ?? "", build ?? "", releaseStatus ?? "", supportedModels, families, true);
        }
    }

    internal static class SoftwareFamilyDetector
    {
        private static readonly string[] Families =
        {
            "4220", "5320", "5420", "5520", "5720", "7400", "7520", "7720",
            "VSP-4900", "VSP-7200", "VSP-7400", "VSP-8200", "VSP-8400", "VSP-8600"
        };
        public static string DetectDeviceFamily(SessionNode node)
        {
            var text = string.Join(" ", node?.SwitchType ?? "", node?.SoftwareVersion ?? "", node?.Name ?? "");
            foreach (var family in Families)
            {
                var number = family.StartsWith("VSP-", StringComparison.OrdinalIgnoreCase) ? family.Substring(4) : family;
                if (Regex.IsMatch(text, $@"(?i)(?:VSP[- ]*)?{Regex.Escape(number)}(?=[A-Z0-9-]*\b|$)")) return family.StartsWith("VSP-") ? family : number;
            }
            var match = Regex.Match(text, @"(?i)\b(VSP[- ]?\d{4}|\d{4})[A-Z0-9-]*\b");
            return match.Success ? match.Groups[1].Value.ToUpperInvariant().Replace("VSP ", "VSP-") : "Unknown";
        }
        public static IReadOnlyList<string> DetectFamiliesFromImage(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return Array.Empty<string>();
            return DetectFamiliesFromText(Path.GetFileName(path));
        }
        public static IReadOnlyList<string> DetectFamiliesFromText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return Array.Empty<string>();
            return Families.Where(f => Regex.IsMatch(text, $@"(?i)(?<!\d){Regex.Escape(f.StartsWith("VSP-") ? f.Substring(4) : f)}(?!\d)")).Distinct().ToList();
        }
        public static ImageCompatibility IsCompatible(string family, IReadOnlyList<string> imageFamilies)
        {
            if (imageFamilies == null || imageFamilies.Count == 0 || string.IsNullOrWhiteSpace(family) || family == "Unknown") return ImageCompatibility.Unknown;
            var number = family.StartsWith("VSP-", StringComparison.OrdinalIgnoreCase) ? family.Substring(4) : family;
            return imageFamilies.Any(f => f.EndsWith(number, StringComparison.OrdinalIgnoreCase)) ? ImageCompatibility.Compatible : ImageCompatibility.Conflict;
        }
    }
}
