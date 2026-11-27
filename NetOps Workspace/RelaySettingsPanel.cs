using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NetOps.Workspace.Models;
using NetOps.Workspace.Services;

namespace NetOps.Workspace
{
    internal sealed class RelaySettingsPanel : ScrollViewer
    {
        private readonly List<RelayProfile> profiles = RelayProfileRepository.Load();
        private readonly ComboBox selector = new ComboBox();
        private readonly TextBox name = new TextBox(), url = new TextBox(), fingerprint = new TextBox(), certificate = new TextBox(), parallel = new TextBox(), targetNetworks = new TextBox(), tcpPorts = new TextBox(), udpPorts = new TextBox(), xiqSePorts = new TextBox(), retentionValue = new TextBox();
        private readonly ComboBox retentionUnit = new ComboBox();
        private readonly PasswordBox password = new PasswordBox();
        private readonly CheckBox standard = new CheckBox { Content = LocalizationService.Text("Use as default") }, directFirst = new CheckBox { Content = LocalizationService.Text("TCP: try direct connection, then relay") };
        private readonly StackPanel status = new StackPanel();
        private readonly Border statusCard = new Border { Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(14), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed };
        private readonly List<Button> relayDependentButtons = new List<Button>();
        private RelayProfile selected;
        private Button testConnectionButton;
        private CancellationTokenSource connectionTestCancellation;
        private const double InputHeight = 32;
        public RelaySettingsPanel()
        {
            // The selected tab uses white text for its accent-coloured header.
            // Its content must resolve the theme's body colours independently.
            SetResourceReference(ForegroundProperty, "TextBrush");
            SetResourceReference(BackgroundProperty, "SurfaceBrush");
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 12;
            FontWeight = FontWeights.Normal;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            ConfigureInput(selector);
            ConfigureInput(name);
            ConfigureInput(url);
            ConfigureInput(fingerprint);
            ConfigureInput(certificate);
            ConfigureInput(password);
            ConfigureInput(parallel);
            ConfigureInput(targetNetworks);
            ConfigureInput(tcpPorts);
            ConfigureInput(udpPorts);
            ConfigureInput(xiqSePorts);
            ConfigureInput(retentionValue);
            ConfigureInput(retentionUnit);
            retentionUnit.ItemsSource = new[]
            {
                LocalizationService.Text("Minutes"),
                LocalizationService.Text("Hours"),
                LocalizationService.Text("Days"),
                LocalizationService.Text("Weeks")
            };
            retentionUnit.SelectedIndex = 2;
            // Keep a little tolerance at the bottom. WPF rounds the TabControl viewport to
            // device pixels and could otherwise show a scrollbar for a one-pixel overflow.
            var panel = new StackPanel { Margin = new Thickness(20, 12, 14, 8), MaxWidth = 1480, HorizontalAlignment = HorizontalAlignment.Stretch };
            var heading = new TextBlock { Tag = "RelayHeading", Text = LocalizationService.Text("NetOps Relays") };
            heading.SetResourceReference(FrameworkElement.StyleProperty, "Caption");
            panel.Children.Add(heading);
            var introduction = new TextBlock { Text = LocalizationService.Text("Mutual TLS authentication. Relay certificates and device profiles are kept separate."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
            introduction.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            panel.Children.Add(introduction);
            panel.Children.Add(selector);
            selector.SelectionChanged += (_, __) =>
            {
                LoadSelected();
                QueueAutomaticConnectionTest();
            };
            var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 10) };
            var create = AddButton(actions, LocalizationService.Text("New"), () => { var p = new RelayProfile(); profiles.Add(p); Refresh(p); });
            SetButtonContent(create, "\uE710", LocalizationService.Text("New"));
            var installWindows = AddButton(actions, "Install Windows Relay…", () =>
            {
                RelayWizardWindowManager.Show(
                    "windows:install",
                    Window.GetWindow(this),
                    () => new WindowsRelaySetupWindow(),
                    wizard =>
                    {
                        if (wizard.InstalledProfile == null) return;
                        profiles.Clear(); profiles.AddRange(RelayProfileRepository.Load());
                        Refresh(profiles.FirstOrDefault(item => item.Id == wizard.InstalledProfile.Id) ?? profiles.FirstOrDefault());
                    });
            });
            SetButtonContent(installWindows, "\uE896", "Install Windows Relay…");
            var importRelay = AddButton(actions, "Import Relay package...", () =>
            {
                var dialog = new RelayTransferWindow { Owner = Window.GetWindow(this) };
                dialog.ShowDialog();
                if (dialog.ImportedProfile != null)
                {
                    profiles.Clear(); profiles.AddRange(RelayProfileRepository.Load());
                    Refresh(profiles.FirstOrDefault(item => item.Id == dialog.ImportedProfile.Id) ?? profiles.FirstOrDefault());
                    ShowMessage(dialog.ConnectionTestSucceeded
                        ? "Relay profile and certificate imported. Connection test successful."
                        : "Relay profile and certificate imported. The connection test still needs attention.", dialog.ConnectionTestSucceeded);
                }
            });
            SetButtonContent(importRelay, "\uE8B5", "Import Relay package...");
            var exportRelay = AddButton(actions, "Export Relay package...", () =>
            {
                try
                {
                    var value = ReadForm(); value.Validate();
                    new RelayTransferWindow(value) { Owner = Window.GetWindow(this) }.ShowDialog();
                }
                catch (Exception ex) { ShowMessage(ex.Message, false); }
            });
            relayDependentButtons.Add(exportRelay);
            SetButtonContent(exportRelay, "\uEDE1", "Export Relay package...");
            var delete = AddButton(actions, LocalizationService.Text("Delete"), () => { if (selected == null) return; profiles.Remove(selected); RelayProfileRepository.Save(profiles); Refresh(profiles.FirstOrDefault()); ShowMessage(LocalizationService.Text("Relay deleted. Assigned routes must be selected again explicitly.")); });
            relayDependentButtons.Add(delete);
            SetButtonContent(delete, "\uE74D", LocalizationService.Text("Delete"));
            var save = AddButton(actions, LocalizationService.Text("Save relay"), () => { try { SaveSelected(); ShowMessage(LocalizationService.Text("Relay saved."), true); } catch (Exception ex) { ShowMessage(ex.Message, false); } });
            relayDependentButtons.Add(save);
            SetButtonContent(save, "\uE74E", LocalizationService.Text("Save relay"), false);
            save.ToolTip = LocalizationService.Text("Save relay");
            save.Tag = "RelaySave";
            save.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
            panel.Children.Add(actions);
            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(500) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 650 });
            var fields = new StackPanel();
            var profileHeading = new TextBlock { Text = LocalizationService.Text("RELAY PROFILE"), Margin = new Thickness(0, 0, 0, 8) };
            profileHeading.SetResourceReference(FrameworkElement.StyleProperty, "Caption");
            fields.Children.Add(profileHeading);
            Field(fields, "Name", name); Field(fields, LocalizationService.Text("Relay API (HTTPS)"), url);
            Field(fields, LocalizationService.Text("Server certificate SHA-256 fingerprint"), fingerprint);
            Field(fields, LocalizationService.Text("Client certificate (.pfx)"), certificate);
            var browse = new Button { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 5, 0, 0), Padding = new Thickness(11, 5, 11, 5), MinHeight = 32 };
            SetButtonContent(browse, "\uE8B7", LocalizationService.Text("Choose certificate..."));
            browse.Click += (_, __) => { var dialog = new Microsoft.Win32.OpenFileDialog { Filter = LocalizationService.Text("Client certificate") + "|*.pfx;*.p12" }; if (dialog.ShowDialog() == true) certificate.Text = dialog.FileName; };
            fields.Children.Add(browse); Field(fields, LocalizationService.Text("PFX password"), password);
            Field(fields, LocalizationService.Text("Maximum parallel connections (1-64)"), parallel);
            var options = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            var divider = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 10) };
            divider.SetResourceReference(Border.BackgroundProperty, "BorderBrush");
            options.Children.Add(divider);
            var optionsHeading = new TextBlock { Text = LocalizationService.Text("NETOPS ROUTING OPTIONS"), Margin = new Thickness(0, 0, 0, 8) };
            optionsHeading.SetResourceReference(FrameworkElement.StyleProperty, "Caption");
            options.Children.Add(optionsHeading);
            standard.Margin = new Thickness(0, 0, 0, 5);
            directFirst.Margin = new Thickness(0, 0, 0, 5);
            options.Children.Add(standard); options.Children.Add(directFirst);
            fields.Children.Add(options);
            var profileCard = new Border { Tag = "RelayProfile", Padding = new Thickness(14), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = fields };
            profileCard.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush");
            profileCard.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            body.Children.Add(profileCard);

            var relayPane = new StackPanel { Tag = "RelayRemotePane" };
            var management = new StackPanel();
            var managementHeading = new TextBlock { Text = LocalizationService.Text("RELAY MANAGEMENT"), Margin = new Thickness(0, 0, 0, 8) };
            managementHeading.SetResourceReference(FrameworkElement.StyleProperty, "Caption");
            management.Children.Add(managementHeading);
            var footer = new Grid { Tag = "RelayActions", HorizontalAlignment = HorizontalAlignment.Stretch };
            for (var column = 0; column < 3; column++) footer.ColumnDefinitions.Add(new ColumnDefinition());
            footer.RowDefinitions.Add(new RowDefinition());
            footer.RowDefinitions.Add(new RowDefinition());
            var test = new Button { Tag = "RelayTest", Margin = new Thickness(0, 0, 5, 5), MinWidth = 0, Height = 62 };
            testConnectionButton = test;
            relayDependentButtons.Add(test);
            SetManagementButtonContent(test, "\uE71B", LocalizationService.Text("Test connection"));
            test.SetResourceReference(FrameworkElement.StyleProperty, "CommandButton");
            StyleManagementButton(test);
            test.Click += async (_, __) => await StartConnectionTestAsync();
            footer.Children.Add(test);
            var download = new Button { Margin = new Thickness(5, 0, 5, 5), MinWidth = 0, Height = 62 };
            relayDependentButtons.Add(download);
            SetManagementButtonContent(download, "\uE896", LocalizationService.Text("Download diagnostics"));
            download.SetResourceReference(FrameworkElement.StyleProperty, "CommandButton");
            StyleManagementButton(download);
            download.Click += async (_, __) =>
            {
                download.IsEnabled = false;
                try { var path = await DownloadDiagnosticsAsync(true); if (!string.IsNullOrWhiteSpace(path)) ShowMessage(LocalizationService.Text("Relay diagnostics downloaded to:") + "\n" + path, true); }
                catch (Exception ex) { ShowMessage(LocalizationService.Text("Diagnostics download failed. Update the relay if it does not support diagnostic downloads.") + "\n" + ex.Message, false); }
                finally { download.IsEnabled = selected != null; }
            };
            Grid.SetColumn(download, 1); footer.Children.Add(download);
            var openDiagnostics = new Button { Tag = "RelayOpenDiagnostics", Margin = new Thickness(5, 0, 0, 5), MinWidth = 0, Height = 62 };
            relayDependentButtons.Add(openDiagnostics);
            SetManagementButtonContent(openDiagnostics, "\uE8A5", LocalizationService.Text("Open log"));
            openDiagnostics.SetResourceReference(FrameworkElement.StyleProperty, "CommandButton");
            StyleManagementButton(openDiagnostics);
            openDiagnostics.Click += async (_, __) =>
            {
                openDiagnostics.IsEnabled = false;
                try { var path = await DownloadDiagnosticsAsync(false); if (!string.IsNullOrWhiteSpace(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
                catch (Exception ex) { ShowMessage(LocalizationService.Text("Diagnostics download failed. Update the relay if it does not support diagnostic downloads.") + "\n" + ex.Message, false); }
                finally { openDiagnostics.IsEnabled = selected != null; }
            };
            Grid.SetColumn(openDiagnostics, 2); footer.Children.Add(openDiagnostics);
            var images = new Button { Tag = "RelayImages", ToolTip = LocalizationService.Text("Show images stored on the Relay"), Margin = new Thickness(0, 5, 5, 0), MinWidth = 0, Height = 62 };
            relayDependentButtons.Add(images);
            SetManagementButtonContent(images, "\uE8B9", LocalizationService.Text("Manage images"));
            images.SetResourceReference(FrameworkElement.StyleProperty, "CommandButton");
            StyleManagementButton(images);
            images.Click += async (_, __) =>
            {
                images.IsEnabled = false;
                try { await ShowRelayImagesAsync(); }
                catch (Exception ex) { ShowMessage(LocalizationService.Text("The stored Relay images could not be loaded. Update the Relay if image listing is not supported.") + "\n" + ex.Message, false); }
                finally { images.IsEnabled = selected != null; }
            };
            Grid.SetColumn(images, 0); Grid.SetRow(images, 1); footer.Children.Add(images);
            var update = new Button { Tag = "RelayUpdate", Margin = new Thickness(5, 5, 5, 0), MinWidth = 0, Height = 62 };
            relayDependentButtons.Add(update);
            SetManagementButtonContent(update, "\uE895", LocalizationService.Text("Update relay"));
            update.SetResourceReference(FrameworkElement.StyleProperty, "CommandButton");
            StyleManagementButton(update);
            update.Click += async (_, __) => await UpdateRelayAsync(update);
            Grid.SetColumn(update, 1); Grid.SetRow(update, 1); footer.Children.Add(update);
            var restart = new Button { Tag = "RelayRestart", ToolTip = LocalizationService.Text("Restart the Relay service and wait until it is available again"), Margin = new Thickness(5, 5, 0, 0), MinWidth = 0, Height = 62 };
            relayDependentButtons.Add(restart);
            SetManagementButtonContent(restart, "\uE7E8", LocalizationService.Text("Restart relay"));
            restart.SetResourceReference(FrameworkElement.StyleProperty, "CommandButton");
            StyleManagementButton(restart);
            restart.Click += async (_, __) => await RestartRelayAsync(restart);
            Grid.SetColumn(restart, 2); Grid.SetRow(restart, 1); footer.Children.Add(restart);
            management.Children.Add(footer);
            var openWebProxyLog = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 12, 0, 0),
                Padding = new Thickness(12, 6, 12, 6),
                MinHeight = 32
            };
            SetButtonContent(openWebProxyLog, "\uE8A5", LocalizationService.Text("Open web proxy log"));
            openWebProxyLog.SetResourceReference(FrameworkElement.StyleProperty, "CommandButton");
            openWebProxyLog.Click += (_, __) => OpenWebProxyLog();
            management.Children.Add(openWebProxyLog);
            var managementCard = new Border { Tag = "RelayManagement", Padding = new Thickness(14), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = management };
            managementCard.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush");
            managementCard.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            relayPane.Children.Add(managementCard);

            statusCard.Child = status;
            statusCard.Tag = "RelayConnectionOutput";
            statusCard.Margin = new Thickness(0, 10, 0, 10);
            statusCard.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush");
            statusCard.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            relayPane.Children.Add(statusCard);

            var remoteSettings = new StackPanel();
            var configurationHeading = new TextBlock { Text = LocalizationService.Text("RELAY CONFIGURATION"), Margin = new Thickness(0, 0, 0, 9) };
            configurationHeading.SetResourceReference(FrameworkElement.StyleProperty, "Caption");
            remoteSettings.Children.Add(configurationHeading);
            var networksHeading = new TextBlock { Text = LocalizationService.Text("ALLOWED TARGET NETWORKS"), Margin = new Thickness(0, 0, 0, 6) };
            networksHeading.SetResourceReference(FrameworkElement.StyleProperty, "Caption");
            remoteSettings.Children.Add(networksHeading);
            var networksRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            networksRow.ColumnDefinitions.Add(new ColumnDefinition());
            networksRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            targetNetworks.ToolTip = LocalizationService.Text("Comma, semicolon or line separated CIDR networks, for example 10.255.0.0/16");
            networksRow.Children.Add(targetNetworks);
            var applyNetworks = new Button { Content = LocalizationService.Text("Apply CIDR networks"), Margin = new Thickness(10, 0, 0, 0), MinWidth = 145 };
            relayDependentButtons.Add(applyNetworks);
            applyNetworks.SetResourceReference(FrameworkElement.StyleProperty, "CommandButton");
            applyNetworks.Click += async (_, __) =>
            {
                applyNetworks.IsEnabled = false;
                try
                {
                    var networks = ParseTargetNetworks();
                    var candidate = ReadForm(); candidate.Validate();
                    using var client = new NetOpsRelayClient(candidate);
                    await client.SetTargetNetworksAsync(networks, default);
                    var info = await client.CapabilitiesAsync(default);
                    ShowConnectionInfo(info,
                        string.IsNullOrWhiteSpace(info.RelayVersion) ? LocalizationService.Text("not reported") : info.RelayVersion,
                        string.IsNullOrWhiteSpace(info.OperatingSystem) ? LocalizationService.Text("not reported") : info.OperatingSystem);
                }
                catch (Exception ex) { ShowMessage(LocalizationService.Text("Target CIDR networks could not be updated. Update the Relay if this setting is not supported.") + "\n" + ex.Message, false); }
                finally { applyNetworks.IsEnabled = selected != null; }
            };
            Grid.SetColumn(applyNetworks, 1); networksRow.Children.Add(applyNetworks);
            remoteSettings.Children.Add(networksRow);
            var networksHelp = new TextBlock { Text = LocalizationService.Text("Only targets in these CIDR networks can be reached through this Relay. At least one network is required."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };
            networksHelp.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            remoteSettings.Children.Add(networksHelp);
            var portsHeading = new TextBlock { Text = LocalizationService.Text("ALLOWED SERVICE PORTS"), Margin = new Thickness(0, 9, 0, 6) };
            portsHeading.SetResourceReference(FrameworkElement.StyleProperty, "Caption");
            remoteSettings.Children.Add(portsHeading);
            var portsRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            for (var column = 0; column < 3; column++) portsRow.ColumnDefinitions.Add(new ColumnDefinition());
            portsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            void AddPortField(string label, TextBox field, int column)
            {
                var panel = new StackPanel { Margin = new Thickness(column == 0 ? 0 : 8, 0, 0, 0) };
                var caption = new TextBlock { Text = LocalizationService.Text(label), Margin = new Thickness(0, 0, 0, 4) };
                caption.SetResourceReference(FrameworkElement.StyleProperty, "Caption");
                panel.Children.Add(caption); panel.Children.Add(field);
                Grid.SetColumn(panel, column); portsRow.Children.Add(panel);
            }
            AddPortField("TCP PORTS", tcpPorts, 0);
            AddPortField("UDP PORTS", udpPorts, 1);
            AddPortField("XIQ-SE API PORTS", xiqSePorts, 2);
            tcpPorts.ToolTip = udpPorts.ToolTip = xiqSePorts.ToolTip = LocalizationService.Text("Comma, semicolon or space separated ports between 1 and 65535");
            var applyPorts = new Button { Content = LocalizationService.Text("Apply ports"), Margin = new Thickness(10, 18, 0, 0), MinWidth = 120, Height = InputHeight };
            relayDependentButtons.Add(applyPorts);
            applyPorts.SetResourceReference(FrameworkElement.StyleProperty, "CommandButton");
            applyPorts.Click += async (_, __) =>
            {
                applyPorts.IsEnabled = false;
                try
                {
                    var candidate = ReadForm(); candidate.Validate();
                    using var client = new NetOpsRelayClient(candidate);
                    await client.SetPortsAsync(ParsePorts(tcpPorts.Text, "TCP"), ParsePorts(udpPorts.Text, "UDP"), ParsePorts(xiqSePorts.Text, "XIQ-SE"), default);
                    var info = await client.CapabilitiesAsync(default);
                    ShowConnectionInfo(info,
                        string.IsNullOrWhiteSpace(info.RelayVersion) ? LocalizationService.Text("not reported") : info.RelayVersion,
                        string.IsNullOrWhiteSpace(info.OperatingSystem) ? LocalizationService.Text("not reported") : info.OperatingSystem);
                    ShowMessage(LocalizationService.Text("Allowed Relay ports were updated and are active immediately."), true);
                }
                catch (Exception ex) { ShowMessage(LocalizationService.Text("Allowed ports could not be updated. Update the Relay to version 0.1.30 or newer first.") + "\n" + ex.Message, false); }
                finally { applyPorts.IsEnabled = selected != null; }
            };
            Grid.SetColumn(applyPorts, 3); portsRow.Children.Add(applyPorts);
            remoteSettings.Children.Add(portsRow);
            var portsHelp = new TextBlock { Text = LocalizationService.Text("Only listed destination ports can be reached through this Relay. Changes are logged, stored on the Relay and apply immediately."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };
            portsHelp.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            remoteSettings.Children.Add(portsHelp);
            var configurationDivider = new Border { Height = 1, Margin = new Thickness(0, 9, 0, 9) };
            configurationDivider.SetResourceReference(Border.BackgroundProperty, "BorderBrush");
            remoteSettings.Children.Add(configurationDivider);
            var retentionHeading = new TextBlock { Text = LocalizationService.Text("IMAGE RETENTION"), Margin = new Thickness(0, 0, 0, 6) };
            retentionHeading.SetResourceReference(FrameworkElement.StyleProperty, "Caption");
            remoteSettings.Children.Add(retentionHeading);
            var retentionRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            retentionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            retentionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(125) });
            retentionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            retentionRow.ColumnDefinitions.Add(new ColumnDefinition());
            retentionValue.ToolTip = LocalizationService.Text("Retention before an unused image is deleted from the Relay (maximum 3650 days)");
            retentionRow.Children.Add(CreateNumericUpDown(retentionValue));
            retentionUnit.Margin = new Thickness(8, 0, 12, 0);
            Grid.SetColumn(retentionUnit, 1); retentionRow.Children.Add(retentionUnit);
            var applyRetention = new Button { Content = LocalizationService.Text("Apply retention"), HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 125, MinHeight = 32, Padding = new Thickness(12, 5, 12, 5) };
            relayDependentButtons.Add(applyRetention);
            applyRetention.SetResourceReference(FrameworkElement.StyleProperty, "CommandButton");
            applyRetention.Click += async (_, __) =>
            {
                applyRetention.IsEnabled = false;
                try
                {
                    var minutes = ParseRetentionMinutes();
                    var candidate = ReadForm(); candidate.Validate();
                    using var client = new NetOpsRelayClient(candidate);
                    await client.SetRetentionAsync(minutes, default);
                    var info = await client.CapabilitiesAsync(default);
                    ShowConnectionInfo(info,
                        string.IsNullOrWhiteSpace(info.RelayVersion) ? LocalizationService.Text("not reported") : info.RelayVersion,
                        string.IsNullOrWhiteSpace(info.OperatingSystem) ? LocalizationService.Text("not reported") : info.OperatingSystem);
                }
                catch (Exception ex) { ShowMessage(LocalizationService.Text("Retention could not be updated. Update the Relay if this setting is not supported.") + "\n" + ex.Message, false); }
                finally { applyRetention.IsEnabled = selected != null; }
            };
            Grid.SetColumn(applyRetention, 2); retentionRow.Children.Add(applyRetention);
            remoteSettings.Children.Add(retentionRow);
            var explanation = new TextBlock { Text = LocalizationService.Text("Image retention is controlled centrally by the Relay. NetOps releases images after use; only the Relay deletes them after the configured period."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 6) };
            explanation.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            remoteSettings.Children.Add(explanation);
            var remoteSettingsCard = new Border { Tag = "RelayRemoteSettings", Padding = new Thickness(14), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = remoteSettings };
            remoteSettingsCard.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush");
            remoteSettingsCard.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            relayPane.Children.Add(remoteSettingsCard);
            Grid.SetColumn(relayPane, 2); body.Children.Add(relayPane);
            panel.Children.Add(body); Content = panel;
            Refresh(profiles.FirstOrDefault());
            Loaded += (_, __) =>
            {
                RelayProfileRepository.Changed -= ProfilesChanged;
                RelayProfileRepository.Changed += ProfilesChanged;
                ProfilesChanged();
                QueueAutomaticConnectionTest();
            };
            IsVisibleChanged += (_, args) =>
            {
                if (args.NewValue is true) QueueAutomaticConnectionTest();
                else CancelConnectionTest();
            };
            Unloaded += (_, __) =>
            {
                RelayProfileRepository.Changed -= ProfilesChanged;
                CancelConnectionTest();
            };
        }
        private void ProfilesChanged() => Dispatcher.BeginInvoke(new Action(() => { var id = selected?.Id; profiles.Clear(); profiles.AddRange(RelayProfileRepository.Load()); Refresh(profiles.FirstOrDefault(p => p.Id == id) ?? profiles.FirstOrDefault()); }));
        private static string FeatureLabel(string feature) => LocalizationService.Text(feature switch {
            "tcp-tunnel" => "TCP tunnel", "ssh" => "SSH", "sftp" => "SFTP", "snmp-get" => "SNMP GET", "snmp-walk" => "SNMP WALK",
            "topology-discovery" => "Topology discovery", "topology-polling" => "Topology polling", "ping" => "Ping", "traceroute-probes" => "Traceroute probes",
            "tcp-probe" => "TCP probes", "udp-probe" => "UDP probes", "image-staging" => "Image staging", "image-distribution" => "Image distribution", "image-listing" => "Stored image list", "retention-settings" => "Retention settings", "target-network-settings" => "Target network settings", "allowed-port-settings" => "Allowed port settings", "xiq-se-sync" => "XIQ-SE sync", "diagnostics-log" => "Diagnostics download", "remote-update" => "Remote update", "remote-restart" => "Remote restart", _ => feature });
        private void ShowMessage(string message, bool? success = null)
        {
            status.Children.Clear(); statusCard.Visibility = Visibility.Visible;
            var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap };
            text.SetResourceReference(TextBlock.ForegroundProperty, success == false ? "PingTimeoutTextBrush" : success == true ? "PingOnlineTextBrush" : "TextBrush");
            status.Children.Add(text);
        }
        private void ShowProgress(string message, int? percent = null)
        {
            status.Children.Clear(); statusCard.Visibility = Visibility.Visible;
            status.Children.Add(new TextBlock
            {
                Text = percent.HasValue ? $"{message}  {percent.Value}%" : message,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 9),
            });
            var bar = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = percent.GetValueOrDefault(),
                IsIndeterminate = !percent.HasValue,
                Height = 7,
            };
            status.Children.Add(bar);
        }
        private void ShowConnectionInfo(NetOps.Relay.Protocol.RelayCapabilities info, string version, string operatingSystem, RelayUpdateCheck updateCheck = null)
        {
            SetRetentionText(info.RetentionMinutes);
            targetNetworks.Text = info.TargetNetworks != null ? string.Join(", ", info.TargetNetworks) : string.Empty;
            tcpPorts.Text = info.TcpPorts != null && info.TcpPorts.Length > 0 ? string.Join(", ", info.TcpPorts) : tcpPorts.Text;
            udpPorts.Text = info.UdpPorts != null && info.UdpPorts.Length > 0 ? string.Join(", ", info.UdpPorts) : udpPorts.Text;
            xiqSePorts.Text = info.XiqSeApiPorts != null && info.XiqSeApiPorts.Length > 0 ? string.Join(", ", info.XiqSeApiPorts) : xiqSePorts.Text;
            status.Children.Clear(); statusCard.Visibility = Visibility.Visible;
            var statusHeading = new TextBlock { Text = LocalizationService.Text("CONNECTION STATUS"), Margin = new Thickness(0, 0, 0, 10) };
            statusHeading.SetResourceReference(FrameworkElement.StyleProperty, "Caption"); status.Children.Add(statusHeading);
            var header = new TextBlock { Text = "●  " + LocalizationService.Text("Connected"), FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 0, 0, 12) };
            header.SetResourceReference(TextBlock.ForegroundProperty, "PingOnlineTextBrush"); status.Children.Add(header);
            var information = new Grid();
            information.ColumnDefinitions.Add(new ColumnDefinition());
            information.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            information.ColumnDefinitions.Add(new ColumnDefinition());
            var connectionDetails = new StackPanel();
            var storageDetails = new StackPanel();
            AddInfoRow(connectionDetails, LocalizationService.Text("Relay version"), version);
            if (updateCheck != null)
                AddInfoRow(connectionDetails, LocalizationService.Text("Update status"), updateCheck.Text, updateCheck.ForegroundResource);
            AddInfoRow(connectionDetails, LocalizationService.Text("Operating system"), operatingSystem);
            AddInfoRow(connectionDetails, LocalizationService.Text("Relay API port"), info.ApiPort > 0 ? info.ApiPort.ToString() : LocalizationService.Text("not reported (legacy relay; update recommended)"));
            AddInfoRow(connectionDetails, LocalizationService.Text("Allowed target CIDR networks"),
                info.TargetNetworks != null && info.TargetNetworks.Length > 0
                    ? string.Join(", ", info.TargetNetworks)
                    : LocalizationService.Text("not reported (legacy relay; update recommended)"));
            AddInfoRow(connectionDetails, LocalizationService.Text("Allowed client CIDR networks"),
                info.ClientNetworks != null && info.ClientNetworks.Length > 0
                    ? string.Join(", ", info.ClientNetworks)
                    : LocalizationService.Text("No IP restriction"));
            AddInfoRow(connectionDetails, LocalizationService.Text("Allowed TCP ports"), info.TcpPorts?.Length > 0 ? string.Join(", ", info.TcpPorts) : LocalizationService.Text("not reported (legacy relay; update recommended)"));
            AddInfoRow(connectionDetails, LocalizationService.Text("Allowed UDP ports"), info.UdpPorts?.Length > 0 ? string.Join(", ", info.UdpPorts) : LocalizationService.Text("not reported (legacy relay; update recommended)"));
            AddInfoRow(connectionDetails, LocalizationService.Text("Allowed XIQ-SE ports"), info.XiqSeApiPorts?.Length > 0 ? string.Join(", ", info.XiqSeApiPorts) : LocalizationService.Text("not reported (legacy relay; update recommended)"));
            AddInfoRow(storageDetails, LocalizationService.Text("Storage"), info.ImageDirectory);
            AddInfoRow(storageDetails, LocalizationService.Text("Storage limit"), $"{info.MaxStorageBytes:N0} {LocalizationService.Text("bytes")}");
            AddInfoRow(storageDetails, LocalizationService.Text("Retention"), FormatRetention(info.RetentionMinutes));
            AddInfoRow(storageDetails, LocalizationService.Text("Parallel connections"), info.MaxParallelConnections.ToString());
            information.Children.Add(connectionDetails); Grid.SetColumn(storageDetails, 2); information.Children.Add(storageDetails);
            status.Children.Add(information);
            var featureHeading = new TextBlock { Text = LocalizationService.Text("SUPPORTED FUNCTIONS"), Margin = new Thickness(0, 12, 0, 4) };
            featureHeading.SetResourceReference(FrameworkElement.StyleProperty, "Caption"); status.Children.Add(featureHeading);
            var features = new TextBlock { Text = string.Join("  •  ", info.Features.Select(FeatureLabel)), TextWrapping = TextWrapping.Wrap };
            features.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush"); status.Children.Add(features);
        }
        private int ParseRetentionMinutes()
        {
            var text = retentionValue.Text?.Trim();
            if ((!double.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value) &&
                 !double.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value)) || value <= 0)
                throw new InvalidOperationException(LocalizationService.Text("Enter an image retention between one minute and 3650 days."));
            var factor = retentionUnit.SelectedIndex switch
            {
                0 => 1d,
                1 => 60d,
                2 => 1440d,
                3 => 10080d,
                _ => 1440d
            };
            var minutes = value * factor;
            if (minutes < 1d || minutes > 3650d * 1440d || minutes > int.MaxValue)
                throw new InvalidOperationException(LocalizationService.Text("Enter an image retention between one minute and 3650 days."));
            return checked((int)Math.Round(minutes, MidpointRounding.AwayFromZero));
        }
        private static int[] ParsePorts(string text, string kind)
        {
            var values = (text ?? string.Empty)
                .Split(new[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(value => int.TryParse(value.Trim(), out var port) && port is >= 1 and <= 65535
                    ? port
                    : throw new InvalidOperationException(LocalizationService.Text("Enter valid ports between 1 and 65535 for ") + kind + "."))
                .Distinct()
                .OrderBy(port => port)
                .ToArray();
            if (values.Length == 0) throw new InvalidOperationException(LocalizationService.Text("Enter at least one allowed port for ") + kind + ".");
            return values;
        }

        private string[] ParseTargetNetworks()
        {
            var networks = (targetNetworks.Text ?? string.Empty)
                .Split(new[] { ',', ';', '\r', '\n', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (networks.Length == 0)
                throw new InvalidOperationException(LocalizationService.Text("Enter at least one target network in CIDR notation."));
            foreach (var network in networks)
            {
                var parts = network.Split('/');
                if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out var address) || !int.TryParse(parts[1], out var prefix) || prefix < 0 || prefix > address.GetAddressBytes().Length * 8)
                    throw new InvalidOperationException(string.Format(LocalizationService.Text("Invalid CIDR network: {0}"), network));
            }
            return networks;
        }
        private void SetRetentionText(int minutes)
        {
            if (minutes <= 0)
            {
                retentionValue.Text = string.Empty;
                retentionUnit.SelectedIndex = 2;
                return;
            }
            if (minutes % 10080 == 0)
            {
                retentionValue.Text = (minutes / 10080d).ToString("0.###", CultureInfo.CurrentCulture);
                retentionUnit.SelectedIndex = 3;
            }
            else if (minutes % 1440 == 0)
            {
                retentionValue.Text = (minutes / 1440d).ToString("0.###", CultureInfo.CurrentCulture);
                retentionUnit.SelectedIndex = 2;
            }
            else if (minutes % 60 == 0)
            {
                retentionValue.Text = (minutes / 60d).ToString("0.###", CultureInfo.CurrentCulture);
                retentionUnit.SelectedIndex = 1;
            }
            else
            {
                retentionValue.Text = minutes.ToString(CultureInfo.CurrentCulture);
                retentionUnit.SelectedIndex = 0;
            }
        }
        private static string FormatRetention(int minutes)
        {
            if (minutes <= 0) return LocalizationService.Text("not reported");
            if (minutes % 1440 == 0) return $"{minutes / 1440:N0} {LocalizationService.Text("days")}";
            if (minutes % 60 == 0) return $"{minutes / 60:N0} {LocalizationService.Text("hours")}";
            return $"{minutes:N0} min";
        }
        private static void AddInfoRow(Panel target, string label, string value, string foregroundResource = "SecondaryBrush")
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(205) }); row.ColumnDefinitions.Add(new ColumnDefinition());
            var caption = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(0, 0, 10, 0) }; var content = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap };
            content.SetResourceReference(TextBlock.ForegroundProperty, foregroundResource); Grid.SetColumn(content, 1); row.Children.Add(caption); row.Children.Add(content); target.Children.Add(row);
        }

        private void QueueAutomaticConnectionTest()
        {
            if (!IsLoaded || !IsVisible || selected == null) return;
            _ = StartConnectionTestAsync(TimeSpan.FromMilliseconds(175));
        }

        private void CancelConnectionTest()
        {
            var cancellation = connectionTestCancellation;
            connectionTestCancellation = null;
            cancellation?.Cancel();
            cancellation?.Dispose();
        }

        private async Task StartConnectionTestAsync(TimeSpan? delay = null)
        {
            CancelConnectionTest();
            if (selected == null) return;

            var cancellation = new CancellationTokenSource();
            connectionTestCancellation = cancellation;
            var token = cancellation.Token;
            var profileId = selected.Id;
            testConnectionButton.IsEnabled = false;
            try
            {
                if (delay.GetValueOrDefault() > TimeSpan.Zero)
                    await Task.Delay(delay.Value, token);

                var candidate = ReadForm();
                candidate.Validate();
                ShowProgress(LocalizationService.Text("Testing the relay connection…"));
                using var client = new NetOpsRelayClient(candidate);
                var info = await client.CapabilitiesAsync(token);
                token.ThrowIfCancellationRequested();
                if (selected?.Id != profileId) return;

                var version = string.IsNullOrWhiteSpace(info.RelayVersion)
                    ? LocalizationService.Text("not reported (legacy relay; update recommended)")
                    : info.RelayVersion;
                var operatingSystem = string.IsNullOrWhiteSpace(info.OperatingSystem)
                    ? LocalizationService.Text("not reported (legacy relay; update recommended)")
                    : info.OperatingSystem;
                ShowConnectionInfo(info, version, operatingSystem,
                    new RelayUpdateCheck(LocalizationService.Text("Checking GitHub for Relay updates…"), "SecondaryBrush"));

                var updateCheck = await CheckRelayUpdateAsync(info, token);
                token.ThrowIfCancellationRequested();
                if (selected?.Id == profileId)
                    ShowConnectionInfo(info, version, operatingSystem, updateCheck);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested && selected?.Id == profileId)
                    ShowMessage(LocalizationService.Text("Connection failed: ") + ex.Message, false);
            }
            finally
            {
                if (ReferenceEquals(connectionTestCancellation, cancellation))
                {
                    connectionTestCancellation = null;
                    cancellation.Dispose();
                    testConnectionButton.IsEnabled = selected != null;
                }
            }
        }

        private static async Task<RelayUpdateCheck> CheckRelayUpdateAsync(NetOps.Relay.Protocol.RelayCapabilities info, CancellationToken token)
        {
            try
            {
                var platform = (info.OperatingSystem ?? string.Empty).Contains("Windows", StringComparison.OrdinalIgnoreCase)
                    ? RelayInstallerPlatform.WindowsX64
                    : RelayInstallerPlatform.LinuxX64;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                var latest = await RelayInstallerDownloadService.FindLatestAsync(timeout.Token, platform);
                var installedText = (info.RelayVersion ?? string.Empty).Trim().TrimStart('v', 'V');
                if (Version.TryParse(installedText, out var installed))
                {
                    return latest.Version > installed
                        ? new RelayUpdateCheck($"{LocalizationService.Text("Update available")}: {latest.Version}", "AccentBrush")
                        : new RelayUpdateCheck($"{LocalizationService.Text("No update available")} ({latest.Version})", "PingOnlineTextBrush");
                }
                return new RelayUpdateCheck($"{LocalizationService.Text("Latest GitHub version")}: {latest.Version}", "SecondaryBrush");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                return new RelayUpdateCheck(LocalizationService.Text("GitHub update check unavailable"), "SecondaryBrush");
            }
        }

        private sealed class RelayUpdateCheck
        {
            public RelayUpdateCheck(string text, string foregroundResource)
            {
                Text = text;
                ForegroundResource = foregroundResource;
            }

            public string Text { get; }
            public string ForegroundResource { get; }
        }

        private async Task<string> DownloadDiagnosticsAsync(bool promptForDestination)
        {
            var candidate = ReadForm();
            candidate.Validate();
            using var client = new NetOpsRelayClient(candidate);
            var contents = await client.DiagnosticsAsync(default);
            var safeName = string.Concat((candidate.Name ?? "Relay").Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
            var fileName = $"NetOpsRelay-{safeName}-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.log";
            string path;
            if (promptForDestination)
            {
                var dialog = new Microsoft.Win32.SaveFileDialog { Filter = LocalizationService.Text("Text files") + "|*.log;*.txt", FileName = fileName, DefaultExt = ".log" };
                if (dialog.ShowDialog() != true) return null;
                path = dialog.FileName;
            }
            else
            {
                var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetOps Workspace", "RelayDiagnostics");
                Directory.CreateDirectory(directory);
                path = Path.Combine(directory, fileName);
            }
            File.WriteAllText(path, contents);
            return path;
        }

        private async Task ShowRelayImagesAsync()
        {
            var candidate = ReadForm();
            candidate.Validate();
#if !RELAY_VERIFICATION
            RelayImageManagerWindow.ShowIndependent(candidate);
#endif
            await Task.CompletedTask;
            return;
#if false
            var stored = new ObservableCollection<NetOps.Relay.Protocol.RelayStoredImage>();

            var grid = new DataGrid
            {
                AutoGenerateColumns = false,
                IsReadOnly = true,
                CanUserAddRows = false,
                CanUserDeleteRows = false,
                CanUserReorderColumns = true,
                CanUserResizeColumns = true,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                ItemsSource = stored,
                SelectionMode = DataGridSelectionMode.Extended,
                Margin = new Thickness(0, 10, 0, 12),
            };
            grid.Columns.Add(new DataGridTextColumn { Header = LocalizationService.Text("File name"), Binding = new System.Windows.Data.Binding(nameof(NetOps.Relay.Protocol.RelayStoredImage.FileName)), Width = new DataGridLength(220), MinWidth = 150 });
            grid.Columns.Add(new DataGridTextColumn { Header = LocalizationService.Text("Family"), Binding = new System.Windows.Data.Binding(nameof(NetOps.Relay.Protocol.RelayStoredImage.Platform)), Width = new DataGridLength(105), MinWidth = 85 });
            grid.Columns.Add(new DataGridTextColumn { Header = LocalizationService.Text("Version"), Binding = new System.Windows.Data.Binding(nameof(NetOps.Relay.Protocol.RelayStoredImage.Version)), Width = new DataGridLength(110), MinWidth = 90 });
            grid.Columns.Add(new DataGridTextColumn { Header = LocalizationService.Text("Release status"), Binding = new System.Windows.Data.Binding(nameof(NetOps.Relay.Protocol.RelayStoredImage.ReleaseStatus)), Width = new DataGridLength(115), MinWidth = 100 });
            grid.Columns.Add(new DataGridTextColumn { Header = "SHA-256", Binding = new System.Windows.Data.Binding(nameof(NetOps.Relay.Protocol.RelayStoredImage.Sha256)), Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 280 });
            grid.Columns.Add(new DataGridTextColumn { Header = LocalizationService.Text("Size"), Binding = new System.Windows.Data.Binding(nameof(NetOps.Relay.Protocol.RelayStoredImage.Size)) { StringFormat = "{0:N0} bytes" }, Width = new DataGridLength(125) });
            grid.Columns.Add(new DataGridTextColumn { Header = LocalizationService.Text("Last used (UTC)"), Binding = new System.Windows.Data.Binding(nameof(NetOps.Relay.Protocol.RelayStoredImage.LastUsedUtc)) { StringFormat = "{0:yyyy-MM-dd HH:mm:ss}" }, Width = new DataGridLength(165) });
            grid.Columns.Add(new DataGridTextColumn { Header = LocalizationService.Text("Expires (UTC)"), Binding = new System.Windows.Data.Binding(nameof(NetOps.Relay.Protocol.RelayStoredImage.ExpiresUtc)) { StringFormat = "{0:yyyy-MM-dd HH:mm:ss}" }, Width = new DataGridLength(165) });
            grid.Columns.Add(new DataGridCheckBoxColumn { Header = LocalizationService.Text("In use"), Binding = new System.Windows.Data.Binding(nameof(NetOps.Relay.Protocol.RelayStoredImage.InUse)), Width = new DataGridLength(70) });

            var add = new Button { Content = LocalizationService.Text("Add images..."), MinWidth = 125, Margin = new Thickness(0, 0, 8, 0) };
            var remove = new Button { Content = LocalizationService.Text("Remove selected"), MinWidth = 130, Margin = new Thickness(0, 0, 8, 0) };
            var refresh = new Button { Content = LocalizationService.Text("Refresh"), MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
            var close = new Button { Content = LocalizationService.Text("Close"), MinWidth = 90 };
            foreach (var button in new[] { add, remove, refresh, close }) button.SetResourceReference(FrameworkElement.StyleProperty, "CommandButton");
            var panel = new DockPanel { Margin = new Thickness(18) };
            var heading = new TextBlock { Text = LocalizationService.Text("Images stored on the Relay"), FontSize = 20, FontWeight = FontWeights.SemiBold };
            DockPanel.SetDock(heading, Dock.Top); panel.Children.Add(heading);
            var summary = new TextBlock { Margin = new Thickness(0, 6, 0, 0) };
            summary.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush"); DockPanel.SetDock(summary, Dock.Top); panel.Children.Add(summary);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(add); buttons.Children.Add(remove); buttons.Children.Add(refresh); buttons.Children.Add(close);
            DockPanel.SetDock(buttons, Dock.Bottom); panel.Children.Add(buttons); panel.Children.Add(grid);
            var window = new Window { Title = LocalizationService.Text("Manage Relay images"), Width = 1420, Height = 560, MinWidth = 980, MinHeight = 400, Content = panel, Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
            window.SetResourceReference(Window.BackgroundProperty, "SurfaceBrush");
            window.SetResourceReference(Window.ForegroundProperty, "TextBrush");
            ThemeWindowManager.Prepare(window);
            async Task ReloadAsync()
            {
                using var client = new NetOpsRelayClient(candidate);
                var values = await client.ImagesAsync(default);
                stored.Clear(); foreach (var image in values) stored.Add(image);
                summary.Text = stored.Count == 0 ? LocalizationService.Text("No images are currently stored for this NetOps client.") : string.Format(LocalizationService.Text("{0} image(s), {1:N0} bytes in total"), stored.Count, stored.Sum(image => image.Size));
            }
            add.Click += async (_, __) =>
            {
                var dialog = new Microsoft.Win32.OpenFileDialog { Title = LocalizationService.Text("Add software images to the Relay"), Filter = "Software images (*.voss;*.tgz)|*.voss;*.tgz", CheckFileExists = true, Multiselect = true };
                if (dialog.ShowDialog(window) != true) return;
                add.IsEnabled = remove.IsEnabled = refresh.IsEnabled = false;
                try
                {
                    using var client = new NetOpsRelayClient(candidate);
                    for (var index = 0; index < dialog.FileNames.Length; index++)
                    {
                        var path = dialog.FileNames[index];
                        summary.Text = string.Format(LocalizationService.Text("Adding {0} ({1} of {2})..."), Path.GetFileName(path), index + 1, dialog.FileNames.Length);
                        await client.UploadImageAsync(path, progress => Dispatcher.Invoke(() => summary.Text = $"{LocalizationService.Text("Adding")} {Path.GetFileName(path)} · {progress.Percent}%"), default);
                    }
                    await ReloadAsync();
                }
                catch (Exception ex) { summary.Text = LocalizationService.Text("Images could not be added: ") + ex.Message; }
                finally { add.IsEnabled = remove.IsEnabled = refresh.IsEnabled = true; }
            };
            remove.Click += async (_, __) =>
            {
                var selectedImages = grid.SelectedItems.Cast<NetOps.Relay.Protocol.RelayStoredImage>().ToArray();
                if (selectedImages.Length == 0) return;
                if (MessageBox.Show(window, string.Format(LocalizationService.Text("Remove {0} selected image(s) from the Relay?"), selectedImages.Length), LocalizationService.Text("Remove Relay images"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                add.IsEnabled = remove.IsEnabled = refresh.IsEnabled = false;
                try { using var client = new NetOpsRelayClient(candidate); foreach (var image in selectedImages) await client.DeleteImageAsync(image.Sha256, default); await ReloadAsync(); }
                catch (Exception ex) { summary.Text = LocalizationService.Text("Images could not be removed: ") + ex.Message; }
                finally { add.IsEnabled = remove.IsEnabled = refresh.IsEnabled = true; }
            };
            refresh.Click += async (_, __) => { try { await ReloadAsync(); } catch (Exception ex) { summary.Text = ex.Message; } };
            close.Click += (_, __) => window.Close();
            await ReloadAsync();
            window.ShowDialog();
#endif
        }

        private async Task RestartRelayAsync(Button restart)
        {
            restart.IsEnabled = false;
            try
            {
                var candidate = ReadForm();
                candidate.Validate();
                NetOps.Relay.Protocol.RelayCapabilities current;
                using (var client = new NetOpsRelayClient(candidate)) current = await client.CapabilitiesAsync(default);
                if (current?.Features?.Contains("remote-restart", StringComparer.OrdinalIgnoreCase) != true)
                {
                    ShowMessage(LocalizationService.Text("This Relay version does not support remote restart. Update the Relay to version 0.1.25 or newer first."), false);
                    return;
                }

                var owner = Window.GetWindow(this);
                if (MessageBox.Show(owner,
                        LocalizationService.Text("Restart the selected Relay service now? Active Relay operations and tunnels will be interrupted."),
                        LocalizationService.Text("Restart Relay"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;

                ShowProgress(LocalizationService.Text("Restarting Relay service..."));
                using (var client = new NetOpsRelayClient(candidate)) await client.RestartAsync(default);

                await Task.Delay(TimeSpan.FromSeconds(2));
                Exception lastError = null;
                for (var attempt = 1; attempt <= 30; attempt++)
                {
                    ShowProgress(string.Format(LocalizationService.Text("Waiting for Relay to become available ({0}/30)..."), attempt));
                    try
                    {
                        using var client = new NetOpsRelayClient(candidate);
                        var info = await client.CapabilitiesAsync(default);
                        ShowConnectionInfo(info,
                            string.IsNullOrWhiteSpace(info.RelayVersion) ? LocalizationService.Text("not reported (legacy relay; update recommended)") : info.RelayVersion,
                            string.IsNullOrWhiteSpace(info.OperatingSystem) ? LocalizationService.Text("not reported (legacy relay; update recommended)") : info.OperatingSystem);
                        return;
                    }
                    catch (Exception ex)
                    {
                        lastError = ex;
                        await Task.Delay(TimeSpan.FromSeconds(2));
                    }
                }
                throw new TimeoutException(LocalizationService.Text("The Relay restart was accepted, but the service did not become available again in time.") + (lastError == null ? string.Empty : " " + lastError.Message));
            }
            catch (Exception ex)
            {
                ShowMessage(LocalizationService.Text("Relay restart failed: ") + ex.Message, false);
            }
            finally
            {
                restart.IsEnabled = true;
            }
        }

        private async Task UpdateRelayAsync(Button update)
        {
            update.IsEnabled = false;
            try
            {
                var candidate = ReadForm();
                candidate.Validate();
                ShowProgress(LocalizationService.Text("Checking Relay platform and version..."));
                NetOps.Relay.Protocol.RelayCapabilities capabilities;
                using (var client = new NetOpsRelayClient(candidate))
                    capabilities = await client.CapabilitiesAsync(default);

                if (!Uri.TryCreate(candidate.ApiUrl, UriKind.Absolute, out var endpoint))
                    throw new InvalidOperationException(LocalizationService.Text("Check the Relay API address."));

                var operatingSystem = capabilities?.OperatingSystem ?? string.Empty;
                var isWindows = operatingSystem.Contains("Windows", StringComparison.OrdinalIgnoreCase);
                if (string.IsNullOrWhiteSpace(operatingSystem))
                {
                    var answer = MessageBox.Show(Window.GetWindow(this),
                        LocalizationService.Text("This older Relay does not report its operating system. Select Yes for Windows or No for Linux."),
                        LocalizationService.Text("Select Relay operating system"),
                        MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                    if (answer == MessageBoxResult.Cancel) return;
                    isWindows = answer == MessageBoxResult.Yes;
                }

                if (isWindows)
                {
                    var localRelay = await IsLocalHostAsync(endpoint.Host);
                    RelayWizardWindowManager.Show(
                        "windows:update:" + (string.IsNullOrWhiteSpace(candidate.Id) ? endpoint.Host : candidate.Id),
                        Window.GetWindow(this),
                        () => new WindowsRelayUpdateWindow(candidate, capabilities, localRelay),
                        wizard =>
                        {
                            var result = wizard.ResultCapabilities ?? capabilities;
                            ShowConnectionInfo(result,
                                string.IsNullOrWhiteSpace(result?.RelayVersion) ? LocalizationService.Text("not reported") : result.RelayVersion,
                                string.IsNullOrWhiteSpace(result?.OperatingSystem) ? LocalizationService.Text("not reported") : result.OperatingSystem);
                        });
                    return;
                }

                var node = await FindLinuxRelaySessionAsync(endpoint.Host, candidate.Name);
                RelayWizardWindowManager.Show(
                    "linux:update:" + (string.IsNullOrWhiteSpace(candidate.Id) ? endpoint.Host : candidate.Id),
                    Window.GetWindow(this),
                    () => new RelaySetupWindow(node, true),
                    wizard => { _ = RefreshRelayCapabilitiesAfterWizardAsync(candidate); });
            }
            catch (Exception ex)
            {
                ShowMessage(LocalizationService.Text("Relay update could not be started: ") + ex.Message, false);
            }
            finally { update.IsEnabled = true; }
        }

        private async Task RefreshRelayCapabilitiesAfterWizardAsync(RelayProfile candidate)
        {
            try
            {
                using var refreshedClient = new NetOpsRelayClient(candidate);
                var refreshed = await refreshedClient.CapabilitiesAsync(default);
                ShowConnectionInfo(refreshed,
                    string.IsNullOrWhiteSpace(refreshed.RelayVersion) ? LocalizationService.Text("not reported") : refreshed.RelayVersion,
                    string.IsNullOrWhiteSpace(refreshed.OperatingSystem) ? LocalizationService.Text("not reported") : refreshed.OperatingSystem);
            }
            catch (Exception ex)
            {
                ShowMessage(LocalizationService.Text("Relay update completed, but its status could not be refreshed: ") + ex.Message, false);
            }
        }

        private static async Task<NetOps.Relay.Protocol.RelayCapabilities> WaitForRelayVersionAsync(RelayProfile profile, string expectedVersion, TimeSpan timeout)
        {
            var expires = DateTime.UtcNow + timeout;
            Exception lastError = null;
            while (DateTime.UtcNow < expires)
            {
                try
                {
                    using var client = new NetOpsRelayClient(profile);
                    var capabilities = await client.CapabilitiesAsync(default);
                    if (string.Equals(capabilities?.RelayVersion, expectedVersion, StringComparison.OrdinalIgnoreCase)) return capabilities;
                }
                catch (Exception ex) { lastError = ex; }
                await Task.Delay(TimeSpan.FromSeconds(2));
            }
            throw new TimeoutException(LocalizationService.Text("The Windows Relay update was uploaded, but the updated service did not become available in time.") + (lastError == null ? "" : " " + lastError.Message));
        }

        private static async Task<SessionNode> FindLinuxRelaySessionAsync(string host, string relayName)
        {
            var normalized = NetworkAddress.NormalizeHost(host);
            var nodes = await Task.Run(() => new SessionRepository().Load());
            var matching = Flatten(nodes).FirstOrDefault(node => RelaySetupService.Supports(node)
                && string.Equals(NetworkAddress.NormalizeHost(node.Host), normalized, StringComparison.OrdinalIgnoreCase));
            return matching ?? new SessionNode
            {
                Name = string.IsNullOrWhiteSpace(relayName) ? host : relayName,
                Host = host,
                Port = 22,
                Protocol = 1,
                SwitchType = RelaySetupService.DeviceType,
            };
        }

        private static IEnumerable<SessionNode> Flatten(IEnumerable<SessionNode> nodes)
        {
            foreach (var node in nodes ?? Enumerable.Empty<SessionNode>())
            {
                yield return node;
                foreach (var child in Flatten(node.Children)) yield return child;
            }
        }

        private static async Task<bool> IsLocalHostAsync(string host)
        {
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
            IPAddress[] remote;
            try { remote = await Dns.GetHostAddressesAsync(host); }
            catch { return false; }
            var local = NetworkInterface.GetAllNetworkInterfaces()
                .SelectMany(network => network.GetIPProperties().UnicastAddresses)
                .Select(address => address.Address)
                .Append(IPAddress.Loopback)
                .Append(IPAddress.IPv6Loopback)
                .ToHashSet();
            return remote.Any(address => IPAddress.IsLoopback(address) || local.Contains(address));
        }
        private void OpenWebProxyLog()
        {
            try
            {
                var path = NetOpsDataPath.Combine("relay-web-proxy.log");
                var folder = Path.GetDirectoryName(path);
                Directory.CreateDirectory(folder);
                if (File.Exists(path))
                {
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                    return;
                }

                Process.Start(new ProcessStartInfo("explorer.exe", folder) { UseShellExecute = true });
                ShowMessage(LocalizationService.Text("The web proxy log does not exist yet. Its folder has been opened. The file is created after a Relay web proxy error or an upstream HTTP 5xx response.") + "\n\n" + path, false);
            }
            catch (Exception ex)
            {
                ShowMessage(LocalizationService.Text("The web proxy log could not be opened.") + "\n" + ex.Message, false);
            }
        }
        private static void SetButtonContent(Button button, string icon, string label, bool accentIcon = true)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var glyph = new TextBlock { Text = icon, FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
            if (accentIcon) glyph.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            content.Children.Add(glyph);
            content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold });
            button.Content = content;
        }
        private static void SetManagementButtonContent(Button button, string icon, string label)
        {
            var content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var glyph = new TextBlock { Text = icon, FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
            glyph.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            content.Children.Add(glyph);
            content.Children.Add(new TextBlock { Text = label, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, FontWeight = FontWeights.SemiBold });
            button.Content = content;
        }
        private static void StyleManagementButton(Button button)
        {
            button.SetResourceReference(FrameworkElement.StyleProperty, "RelayManagementButton");
        }
        private static Border CreateNumericUpDown(TextBox input)
        {
            input.BorderThickness = new Thickness(0);
            input.Background = Brushes.Transparent;
            input.Padding = new Thickness(9, 4, 4, 4);
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition());
            Grid.SetRowSpan(input, 2);
            grid.Children.Add(input);
            var increase = CreateSpinnerButton("\uE70E", 1);
            var decrease = CreateSpinnerButton("\uE70D", -1);
            void ChangeValue(int delta)
            {
                var text = input.Text?.Trim();
                if (!double.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value) &&
                    !double.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value)) value = 0;
                input.Text = Math.Max(1, Math.Round(value + delta, 3)).ToString("0.###", CultureInfo.CurrentCulture);
            }
            increase.Click += (_, __) => ChangeValue(1);
            decrease.Click += (_, __) => ChangeValue(-1);
            Grid.SetColumn(increase, 1); grid.Children.Add(increase);
            Grid.SetColumn(decrease, 1); Grid.SetRow(decrease, 1); grid.Children.Add(decrease);
            var border = new Border { Height = InputHeight, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = grid };
            border.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush");
            border.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            return border;
        }
        private static Button CreateSpinnerButton(string glyph, int direction)
        {
            var button = new Button
            {
                Content = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 8 },
                Padding = new Thickness(0),
                Margin = new Thickness(0),
                MinWidth = 0,
                MinHeight = 0,
                BorderThickness = new Thickness(1, direction > 0 ? 0 : 1, 0, 0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            button.SetResourceReference(FrameworkElement.StyleProperty, "NumericSpinnerButton");
            return button;
        }
        private static void ConfigureInput(Control control)
        {
            control.Height = InputHeight;
            control.Padding = new Thickness(10, 4, 10, 4);
            control.VerticalContentAlignment = VerticalAlignment.Center;
            control.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        private static void Field(Panel panel, string label, Control field) { var caption = new TextBlock { Text = LocalizationService.Text(label), Margin = new Thickness(0, 7, 0, 3) }; caption.SetResourceReference(FrameworkElement.StyleProperty, "Caption"); panel.Children.Add(caption); panel.Children.Add(field); }
        private static Button AddButton(Panel panel, string label, Action action) { var b = new Button { Content = LocalizationService.Text(label), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 5, 12, 5), MinHeight = 34 }; b.Click += (_, __) => action(); panel.Children.Add(b); return b; }
        private void Refresh(RelayProfile value) { selector.ItemsSource = null; selector.ItemsSource = profiles; selector.SelectedItem = value; LoadSelected(); }
        private void LoadSelected()
        {
            selected = selector.SelectedItem as RelayProfile;
            foreach (var button in relayDependentButtons) button.IsEnabled = selected != null;
            name.Text = selected?.Name ?? ""; url.Text = selected?.ApiUrl ?? ""; fingerprint.Text = selected?.ServerCertificateSha256 ?? "";
            certificate.Text = selected?.ClientCertificatePath ?? ""; password.Password = selected?.ClientCertificatePassword ?? "";
            parallel.Text = (selected?.MaxParallelConnections ?? 8).ToString(); standard.IsChecked = selected?.IsDefault ?? false; directFirst.IsChecked = selected?.TryDirectFirst ?? false;
            targetNetworks.Text = string.Empty;
            retentionValue.Text = string.Empty;
            retentionUnit.SelectedIndex = 2;
        }
        private RelayProfile ReadForm() => new RelayProfile { Id = selected?.Id ?? throw new InvalidOperationException(LocalizationService.Text("Create a relay first.")), Name = name.Text.Trim(), ApiUrl = url.Text.Trim().TrimEnd('/'), ServerCertificateSha256 = fingerprint.Text.Trim(), ClientCertificatePath = certificate.Text.Trim(), ClientCertificatePassword = password.Password, MaxParallelConnections = int.TryParse(parallel.Text, out var n) ? n : 0, IsDefault = standard.IsChecked == true, TryDirectFirst = directFirst.IsChecked == true, RetainImages = true };
        private void SaveSelected()
        {
            var value = ReadForm(); value.Validate();
            var staged = profiles.Select(p => p.Id == value.Id ? value : new RelayProfile { Id = p.Id, Name = p.Name, ApiUrl = p.ApiUrl, ServerCertificateSha256 = p.ServerCertificateSha256, ClientCertificatePath = p.ClientCertificatePath, ClientCertificatePassword = p.ClientCertificatePassword, MaxParallelConnections = p.MaxParallelConnections, IsDefault = value.IsDefault ? false : p.IsDefault, TryDirectFirst = p.TryDirectFirst, RetainImages = p.RetainImages }).ToList();
            RelayProfileRepository.Save(staged); profiles.Clear(); profiles.AddRange(staged); RelayTcpBridge.CloseAll(); Refresh(value);
        }
    }
}
