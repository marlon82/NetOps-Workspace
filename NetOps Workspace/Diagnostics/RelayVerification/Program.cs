using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Windows;
using ACLISessionManager.Wpf;
using ACLISessionManager.Wpf.Services;
using NetOps.Relay;
using NetOps.Relay.Protocol;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using Lextm.SharpSnmpLib.Security;

internal static class Program
{
    private static int checks;
    private static void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); checks++; Console.WriteLine("PASS " + name); }
    private static IEnumerable<T> LogicalDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        if (root == null) yield break;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var nested in LogicalDescendants<T>(child)) yield return nested;
        }
    }
    private static async Task Reject(Func<Task> action, string name) { try { await action(); } catch { Check(true, name); return; } throw new Exception("FAIL: " + name); }
    [STAThread] public static void Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--replay-vttrace") { Console.Write(TerminalTraceReplay.Run(args[1])); return; }
        if (args.Length == 1 && args[0] == "--terminal-buffer-only") { TerminalBufferVerification.Run(Check); Console.WriteLine($"VERIFIED {checks} assertions"); return; }
        if (args.Length == 1 && args[0] == "--xiq-session-identity-only") { VerifyXiqSessionIdentity(); Console.WriteLine($"VERIFIED {checks} assertions"); return; }
        if (args.Length == 1 && args[0] == "--terminal-log-echo") { TerminalLogVerification.EchoChild(); return; }
        if (args.Length == 1 && args[0].StartsWith("--expect-")) { Environment.ExitCode = RelayFeatureAccess.IsUnlocked == (args[0] == "--expect-unlocked") ? 0 : 1; return; }
        if (args.Length == 1 && args[0] == "--relay-transfer-only") { try { RunRelayTransferOnly(); Console.WriteLine($"VERIFIED {checks} assertions"); } catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; } return; }
        try { RunAsync(args).GetAwaiter().GetResult(); Console.WriteLine($"VERIFIED {checks} assertions"); }
        catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
        finally { RelayTcpBridge.CloseAll(); }
    }

    private static void VerifyXiqSessionIdentity()
    {
        Check(XiqSessionIdentity.FileName("Access-01", "10.0.0.1", false) == "Access-01.ini",
            "XIQ-SE keeps the established filename for an unambiguous device name");
        Check(XiqSessionIdentity.FileName("Access-01", "10.0.0.1", true) == "Access-01 [10.0.0.1].ini"
            && XiqSessionIdentity.FileName("Access-01", "10.0.0.2", true) == "Access-01 [10.0.0.2].ini",
            "XIQ-SE gives equal device names distinct address-qualified session files");
    }

    private static void RunRelayTransferOnly()
    {
        var root = ApplicationDataPath.Root; Directory.CreateDirectory(root);
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=relay-transfer-test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        var pfxPassword = "relay-pfx-test-password";
        var pfxFile = Path.Combine(root, "relay-transfer-source.pfx");
        File.WriteAllBytes(pfxFile, certificate.Export(X509ContentType.Pfx, pfxPassword));
        var profile = new RelayProfile { Name = "Portable Relay", ApiUrl = "https://relay.example.test:7443", ServerCertificateSha256 = certificate.GetCertHashString(HashAlgorithmName.SHA256), ClientCertificatePath = pfxFile, ClientCertificatePassword = pfxPassword, MaxParallelConnections = 13, TryDirectFirst = true, RetainImages = true, IsDefault = true };
        var package = Path.Combine(root, "portable-relay.netopsrelay");
        RelayTransferService.Export(package, "1234567890", profile);
        Check(File.Exists(package) && !Encoding.UTF8.GetString(File.ReadAllBytes(package)).Contains(pfxPassword), "relay package encrypts the profile and PFX password with a ten-character transport password");
        var preview = RelayTransferService.Preview(package, "1234567890");
        Check(preview.Name == profile.Name && preview.ApiUrl == profile.ApiUrl, "relay package can be authenticated and previewed before import");
        try { RelayTransferService.Preview(package, "incorrect-password"); throw new Exception("FAIL: wrong Relay package password was accepted"); }
        catch (CryptographicException) { Check(true, "wrong Relay package password is rejected before import"); }
        RelayProfileRepository.Save(Array.Empty<RelayProfile>());
        var imported = RelayTransferService.Import(package, "1234567890", false).Profile;
        Check(imported.Name == profile.Name && imported.ApiUrl == profile.ApiUrl && imported.MaxParallelConnections == 13 && imported.TryDirectFirst && imported.RetainImages && File.Exists(imported.ClientCertificatePath), "relay import restores all profile settings and the client PFX");
        using var importedCertificate = X509CertificateLoader.LoadPkcs12FromFile(imported.ClientCertificatePath, imported.ClientCertificatePassword, X509KeyStorageFlags.EphemeralKeySet);
        Check(importedCertificate.HasPrivateKey, "imported Relay client certificate retains its private key");
        try { RelayTransferService.Import(package, "1234567890", false); throw new Exception("FAIL: duplicate Relay API was silently overwritten"); }
        catch (RelayImportConflictException) { Check(true, "existing Relay API requires explicit replacement confirmation"); }
        var oldCertificatePath = imported.ClientCertificatePath;
        var replacement = RelayTransferService.Import(package, "1234567890", true).Profile;
        Check(replacement.Id == imported.Id && File.Exists(replacement.ClientCertificatePath) && !File.Exists(oldCertificatePath), "confirmed replacement preserves route assignments and removes the superseded managed PFX");
    }
    private static async Task RunAsync(string[] args)
    {
        TerminalBufferVerification.Run(Check);
        Check(DeviceModelNormalizer.Canonicalize("5320-48P-FabricEngine") == "5320-48P"
            && DeviceModelNormalizer.Canonicalize("5420M-16MW-32P-4YE-FabricEngine") == "5420M-16MW-32P"
            && DeviceModelNormalizer.Canonicalize("5520-24X-FabricEngine") == "5520-24X-FabricEngine",
            "Fabric Engine aliases use one canonical inventory model");
        Check(DeviceModelNormalizer.FromSnmp("unhelpful", "1.3.6.1.4.1.1916.2.485") == "5320-48P-8XE-FabricEngine"
            && DeviceModelNormalizer.FromSnmp("unhelpful", ".1.3.6.1.4.1.1916.2.471") == "5420M-16MW-32P"
            && DeviceModelNormalizer.FromSnmp("unhelpful", "1.3.6.1.4.1.1916.2.443") == "5520-24X-FabricEngine"
            && DeviceModelNormalizer.FromSnmp("unhelpful", "1.3.6.1.4.1.1916.2.457") == "5420M-16MW-32P-4YE-SwitchEngine"
            && DeviceModelNormalizer.FromSnmp("unhelpful", "1.3.6.1.4.1.1916.2.53") == "Summit 200-24",
            "Extreme sysObjectID identifies a readable hardware model from the complete catalog");
        Check(DeviceModelNormalizer.FromSnmp("unhelpful", "1.3.6.1.4.1.2272.203") == "VSP 4850GTS-PWR+"
            && DeviceModelNormalizer.FromSnmp("unhelpful", ".1.3.6.1.4.1.2272.207") == "VSP 4450GTX-HT-PWR+"
            && DeviceModelNormalizer.FromSnmp("unhelpful", "1.3.6.1.4.1.2272.280887558") == "Accelar 8006"
            && DeviceModelNormalizer.FromSnmp("unhelpful", "1.3.6.1.4.1.2272.1") == "unhelpful",
            "Rapid-City sysObjectID identifies products but not the management branch");
        Check(DeviceModelNormalizer.PreferSpecific("5420F-48P-4XE-FabricEngine", "Switch") == "5420F-48P-4XE-FabricEngine"
            && DeviceModelNormalizer.PreferSpecific("Switch", "5420F-48P-4XE-FabricEngine") == "5420F-48P-4XE-FabricEngine"
            && DeviceModelNormalizer.PreferSpecific("5520-24X-FabricEngine", "5520-24X") == "5520-24X-FabricEngine"
            && DeviceModelNormalizer.PreferSpecific("Unknown device", "Switch") == "Switch",
            "metadata refresh preserves a precise model over a generic device class");
        Check(LldpNeighborIdentity.NormalizeChassisId("40-5b-7f-58-80-f0") == "40:5B:7F:58:80:F0",
            "LLDP chassis MAC is normalized consistently");
        Check(LldpNeighborIdentity.ChassisIdsCompatible(
                "40:5B:7F:58:80:F0", "40:5B:7F:58:80:F3",
                "Broadcom Adv. Quad 25Gb", "Broadcom Adv. Quad 25Gb")
            && !LldpNeighborIdentity.ChassisIdsCompatible(
                "40:5B:7F:58:80:F0", "40:5B:7F:71:8D:60",
                "Broadcom Adv. Quad 25Gb", "Broadcom Adv. Quad 25Gb"),
            "Broadcom quad-port MACs form two distinct physical devices");
        Check(!LldpNeighborIdentity.ChassisIdsCompatible(
                "00:11:22:33:44:00", "00:11:22:33:44:01", "ordinary switch", "ordinary switch"),
            "ordinary LLDP chassis MACs remain exact identities");
        Check(TopologyInterfaceIdentity.MatchesIfIndexAlias("25", "A1", 25)
            && TopologyInterfaceIdentity.MatchesIfIndexAlias("ifIndex 26", "A2", 26)
            && !TopologyInterfaceIdentity.MatchesIfIndexAlias("25", "A2", 26),
            "LLDP numeric local ports merge with CDP IF-MIB aliases only on the same ifIndex");
        var topologyDefaultDirectory = Path.GetFullPath(Path.GetTempPath())
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        Check(string.Equals(
                TopologyFileDialogDefaults.SaveDirectory(
                    Path.Combine(topologyDefaultDirectory, "HomeScheid.topology.json")),
                topologyDefaultDirectory,
                StringComparison.OrdinalIgnoreCase),
            "topology save dialog uses configured default topology directory");
        Check(TopologyFileDialogDefaults.SaveDirectory(
                Path.Combine(topologyDefaultDirectory, Guid.NewGuid().ToString("N"), "missing.topology.json")) == null,
            "topology save dialog ignores a missing configured directory");
        var folderCatalogRoot = Path.Combine(Path.GetTempPath(), "netops-folder-catalog-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(folderCatalogRoot, "Berlin", "Access"));
            Directory.CreateDirectory(Path.Combine(folderCatalogRoot, "Frankfurt"));
            var listedFolders = SessionFolderCatalog.RelativeFolders(folderCatalogRoot);
            Check(listedFolders.Contains("Berlin") && listedFolders.Contains(Path.Combine("Berlin", "Access")) && listedFolders.Contains("Frankfurt"), "topology import lists existing and nested session folders");
            var createdFolder = SessionFolderCatalog.CreateUnique(folderCatalogRoot, "Topology Discovery");
            var secondFolder = SessionFolderCatalog.CreateUnique(folderCatalogRoot, "Topology Discovery");
            Check(Directory.Exists(createdFolder) && Path.GetFileName(secondFolder) == "Topology Discovery 2", "topology import creates and selects a unique destination folder");
            var rejectedTraversal = false;
            try { SessionFolderCatalog.CreateUnique(folderCatalogRoot, ".."); } catch (ArgumentException) { rejectedTraversal = true; }
            Check(rejectedTraversal, "topology import rejects an unsafe destination folder name");
        }
        finally
        {
            if (Directory.Exists(folderCatalogRoot)) Directory.Delete(folderCatalogRoot, true);
        }
        var dualNni = TopologyNniSummary.Build("FabricConnect", "Up", false, new[] { (true, "Home", "Up"), (true, "Remote", "Up"), (false, "Home", "Up") });
        Check(dualNni.Count == 2 && dualNni[0].Type == "IS-IS NNI Home" && dualNni[1].Type == "IS-IS NNI Remote" && dualNni.All(row => row.Status == "Up"), "BN Home and Remote instances appear once each with their own states");
        var remoteOnly = TopologyNniSummary.Build("FabricConnect", "Up", false, new[] { (true, "Remote", "Up"), (false, "Home", "Up") });
        Check(remoteOnly.Count == 1 && remoteOnly[0].Type == "IS-IS NNI Remote", "ordinary peer Home data does not invent a BN Home instance");
        var ordinaryNni = TopologyNniSummary.Build("FabricConnect", "Up", false, new[] { (false, "Home", "Up"), (false, "Home", "Up") });
        Check(ordinaryNni.Count == 1 && ordinaryNni[0].Type == "IS-IS NNI", "ordinary NNI endpoints stay a generic NNI row");
        var duplicateNni = TopologyNniSummary.Build("FabricConnect", "Up", false, new[] { (true, "Home", "Up"), (true, "Home", "Up") });
        Check(duplicateNni.Count == 1, "duplicate BN reports do not duplicate summary rows");
        var unknownNni = TopologyNniSummary.Build("FabricConnect", "Up", false, new[] { (true, "Remote", "") });
        Check(unknownNni.Single().Status == "Unknown", "physical port Up does not invent an unknown instance state");
        Check(TopologyNniSummary.Build("FabricConnect", "Up", true, new[] { (true, "Home", "Up"), (true, "Remote", "Up") }).All(row => row.Status == "Down"), "failed polling overrides stale instance Up states");
        Check(TopologyNniSummary.Build("LLDP", "Down", false, new[] { (true, "Remote", "Up") }).Single() == new TopologyNniSummary.Row("LLDP", "Down"), "other link types keep their own status");
        var faceplate = new Rect(300, 300, 200, 80);
        var labelAnchor = new Point(400, 325);
        var labelSize = new Size(28, 16);
        var blockedFaceplate = faceplate; blockedFaceplate.Inflate(5, 5);
        foreach (var direction in new[] { new Vector(-1, -1), new Vector(0, -1), new Vector(1, -1), new Vector(1, 0), new Vector(1, 1), new Vector(0, 1), new Vector(-1, 1), new Vector(-1, 0) })
        {
            var near = TopologyPortLabelLayout.Place(labelAnchor, direction, labelSize, faceplate, 400, new[] { blockedFaceplate }, Array.Empty<Rect>());
            var far = TopologyPortLabelLayout.Place(labelAnchor, direction, labelSize, faceplate, 1600, new[] { blockedFaceplate }, Array.Empty<Rect>());
            Check(!near.IntersectsWith(blockedFaceplate) && near == far, "port label remains at its own endpoint as link stretches " + direction);
            var crowded = TopologyPortLabelLayout.Place(labelAnchor, direction, labelSize, faceplate, 1600, new[] { blockedFaceplate }, new[] { new Rect(-2000, -2000, 5000, 5000) });
            Check(crowded == near, "label collision fallback cannot send port towards remote device " + direction);
        }
        var northwest = new Vector(-1, -1);
        var firstLabel = TopologyPortLabelLayout.Place(labelAnchor, northwest, labelSize, faceplate, 800, new[] { blockedFaceplate }, Array.Empty<Rect>());
        var nextLabel = TopologyPortLabelLayout.Place(labelAnchor, northwest, labelSize, faceplate, 800, new[] { blockedFaceplate }, new[] { firstLabel });
        Check(nextLabel != firstLabel && !nextLabel.IntersectsWith(firstLabel) && (nextLabel.Location - firstLabel.Location).Length < 60, "crowded northwest port label uses nearby lateral space");
        var horizontalPairLanes = new[] { -36d, -24d, -12d, 0d, 12d };
        var horizontalEndpointLanes = horizontalPairLanes
            .Select(offset => TopologyParallelLinkLayout.EndpointOffset(offset, horizontalPairLanes, 0, 1, 66, 13.5, 66, 13.5))
            .ToArray();
        Check(horizontalEndpointLanes.Zip(horizontalEndpointLanes.Skip(1), (left, right) => right - left).All(distance => distance > 4)
            && horizontalEndpointLanes.First() >= -13.5 * .82 - .001
            && horizontalEndpointLanes.Last() <= 13.5 * .82 + .001,
            "horizontal parallel links keep distinct proportional lanes inside the device face");
        var verticalEndpointLanes = new[] { -18d, 0d, 18d }
            .Select(offset => TopologyParallelLinkLayout.EndpointOffset(offset, new[] { -18d, 0d, 18d }, 1, 0, 66, 13.5, 66, 13.5))
            .ToArray();
        Check(verticalEndpointLanes.SequenceEqual(new[] { -18d, 0d, 18d }),
            "vertical parallel links retain their full horizontal lane spacing");
        var testApplication = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var callbacks = 0;
        SettingsWindow.OpenNormal(null, () => callbacks++);
        var normalSettings = testApplication.Windows.OfType<SettingsWindow>().Single();
        Check(normalSettings.Owner == null && !normalSettings.Topmost && normalSettings.IsVisible, "settings open as an unowned normal modeless window");
        SettingsWindow.OpenNormal(null, () => callbacks++);
        Check(testApplication.Windows.OfType<SettingsWindow>().Count() == 1, "settings window is reused instead of opening duplicate editors");
        normalSettings.SaveForVerification();
        Check(callbacks == 2, "all invoking windows refresh after modeless settings are saved");
        var themeHost = new System.Windows.Controls.Grid { Width = 760, Height = 650 };
        var palette = new ResourceDictionary { Source = new Uri(Path.Combine(AppContext.BaseDirectory, "Themes", "Light.xaml")) };
        themeHost.Resources.MergedDictionaries.Add(palette);
        themeHost.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(Path.Combine(AppContext.BaseDirectory, "Themes", "Controls.xaml")) });
        var themedPanel = new RelaySettingsPanel();
        var tabs = new System.Windows.Controls.TabControl();
        tabs.Items.Add(new System.Windows.Controls.TabItem { Header = "RELAYS", Foreground = System.Windows.Media.Brushes.White, Content = themedPanel, IsSelected = true });
        themeHost.Children.Add(tabs);
        foreach (var theme in new[] { "Light", "Dark", "Light" })
        {
            palette.Source = new Uri(Path.Combine(AppContext.BaseDirectory, "Themes", theme + ".xaml"));
            themeHost.Measure(new Size(760, 650)); themeHost.Arrange(new Rect(0, 0, 760, 650)); themeHost.UpdateLayout();
            var expectedText = (System.Windows.Media.SolidColorBrush)themeHost.FindResource("TextBrush");
            var expectedSecondary = (System.Windows.Media.SolidColorBrush)themeHost.FindResource("SecondaryBrush");
            var topLevelText = ((System.Windows.Controls.StackPanel)themedPanel.Content).Children.OfType<System.Windows.Controls.TextBlock>().ToList();
            var heading = topLevelText.Single(text => string.Equals(text.Tag?.ToString(), "RelayHeading", StringComparison.Ordinal));
            var introduction = topLevelText.Single(text => text.Text == LocalizationService.Text("Mutual TLS authentication. Relay certificates and device profiles are kept separate."));
            Check(((System.Windows.Media.SolidColorBrush)heading.Foreground).Color == expectedSecondary.Color
                && ((System.Windows.Media.SolidColorBrush)introduction.Foreground).Color == expectedSecondary.Color
                && themedPanel.Foreground == expectedText
                && themedPanel.Background == themeHost.FindResource("SurfaceBrush"),
                "relay labels use body colours under white selected-tab header in " + theme);
        }
        var relayInputs = LogicalDescendants<System.Windows.Controls.Control>(themedPanel)
            .Where(control => control is System.Windows.Controls.TextBox
                or System.Windows.Controls.PasswordBox
                or System.Windows.Controls.ComboBox)
            .ToList();
        Check(relayInputs.Count == 9
            && relayInputs.All(control => control.Height == 40
                && control.Padding == new Thickness(12, 8, 12, 8)
                && control.VerticalContentAlignment == VerticalAlignment.Center),
            "relay combo, text and password fields use one size");
        var relayFooter = LogicalDescendants<System.Windows.Controls.Grid>(themedPanel)
            .Single(panel => string.Equals(panel.Tag?.ToString(), "RelayActions", StringComparison.Ordinal));
        Check(relayFooter.ColumnDefinitions.Count == 6
                && LogicalDescendants<System.Windows.Controls.Button>(relayFooter).Count() == 6,
            "all remote relay actions are present");
        Check(relayFooter.HorizontalAlignment == HorizontalAlignment.Stretch,
            "all relay actions remain visible in the relay action row");
        var relayOptions = LogicalDescendants<System.Windows.Controls.Border>(themedPanel)
            .Single(border => string.Equals(border.Tag?.ToString(), "RelayOptions", StringComparison.Ordinal));
        Check(System.Windows.Controls.Grid.GetColumn(relayOptions) == 0,
            "local NetOps relay options remain with the saved profile fields");
        var relayRemotePane = LogicalDescendants<System.Windows.Controls.StackPanel>(themedPanel)
            .Single(panel => string.Equals(panel.Tag?.ToString(), "RelayRemotePane", StringComparison.Ordinal));
        Check(relayRemotePane.Children.OfType<System.Windows.Controls.Border>().Select(border => border.Tag?.ToString()).SequenceEqual(new[] { "RelayConnectionOutput", "RelayRemoteSettings" }),
            "relay target networks and retention appear below the connection output");
        Check(themedPanel.FontFamily.Source == "Segoe UI"
            && themedPanel.FontSize == 12
            && themedPanel.FontWeight == FontWeights.Normal,
            "relay body typography matches the settings pages instead of the selected tab header");
        var generatorColumns = new List<IReadOnlyList<string>>
        {
            new[] { "10", "20" }, new[] { "Users", "Voice" }, new[] { "192.0.2.1", "192.0.2.2" }, new[] { "24", "25" }
        };
        var generatedRows = ConfigurationGeneratorEngine.GenerateRows("vlan %1 name %2\nisid %1+10000\nip %3/%4\nseq %5++A%", generatorColumns, true);
        Check(generatedRows.Count == 2
            && generatedRows[0].Contains("vlan 10 name Users") && generatedRows[0].Contains("isid 10010") && generatedRows[0].Contains("seq 5")
            && generatedRows[1].Contains("vlan 20 name Voice") && generatedRows[1].Contains("isid 10020") && generatedRows[1].Contains("seq 6")
            && ConfigurationGeneratorEngine.ImportSemicolon("a;b\nc;d")[1][1] == "d"
            && ConfigurationGeneratorEngine.ExportSemicolon(generatorColumns).StartsWith("10;Users;192.0.2.1;24")
            && ConfigurationGeneratorEngine.SplitLines(ConfigurationGeneratorEngine.CommaSeparatedToLines("alpha, beta,gamma\ndelta")).SequenceEqual(new[] { "alpha", "beta", "gamma", "delta" }),
            "configuration generator renders placeholders, counters, arithmetic, CSV data and comma-separated column values");
        Check(MultiCommandModePolicy.Next(false, 0, MultiCommandModeAction.OpenSelector)
            && !MultiCommandModePolicy.Next(true, 0, MultiCommandModeAction.FinalizeSelection)
            && MultiCommandModePolicy.Next(true, 1, MultiCommandModeAction.FinalizeSelection),
            "multi-command remains available while choosing and disables after the last session is removed");
        var relayHeading = LogicalDescendants<System.Windows.Controls.TextBlock>(themedPanel)
            .Single(text => string.Equals(text.Tag?.ToString(), "RelayHeading", StringComparison.Ordinal));
        Check(ReferenceEquals(relayHeading.Style, themedPanel.FindResource("Caption"))
            && relayHeading.FontSize == 11
            && relayHeading.FontWeight == FontWeights.Bold,
            "relay heading uses the compact settings section style");
        var relaySave = LogicalDescendants<System.Windows.Controls.Button>(themedPanel)
            .Single(button => string.Equals(button.Tag?.ToString(), "RelaySave", StringComparison.Ordinal));
        var relayTest = LogicalDescendants<System.Windows.Controls.Button>(themedPanel)
            .Single(button => string.Equals(button.Tag?.ToString(), "RelayTest", StringComparison.Ordinal));
        Check(ReferenceEquals(relaySave.Style, themedPanel.FindResource("PrimaryButton"))
            && ReferenceEquals(relayTest.Style, themedPanel.FindResource("CommandButton"))
            && !Equals(relayTest.Background, relayOptions.Background),
            "relay actions remain visibly distinct from the options card");
        foreach (var lang in new[] { "en", "de", "fr", "es" })
        {
            LocalizationService.SetLanguage(lang);
            Check(LocalizationService.Canonical(LocalizationService.Text("Save relay")) == "Save relay" && (lang == "en" || LocalizationService.Text("Save relay") != "Save relay"), "relay catalog round trip " + lang);
            var panel = new RelaySettingsPanel();
            var content = panel.Content as System.Windows.Controls.StackPanel;
            Check(content.Children.OfType<System.Windows.Controls.TextBlock>().Any(t => t.Text == LocalizationService.Text("Mutual TLS authentication. Relay certificates and device profiles are kept separate.")), "dynamic relay panel follows language " + lang);
            Check(RelayRouteResolver.Choices("Default")[0].Label == LocalizationService.Text("Default / inherit"), "route selector follows language " + lang);
        }
        LocalizationService.SetLanguage("en");
        var root = ApplicationDataPath.Root; Directory.CreateDirectory(root);
        var assignedSnmpFile = Path.Combine(root, "assigned-snmp.ini");
        File.WriteAllText(assignedSnmpFile, "name=Managed switch\nsnmpprofileid=snmp-v3\n");
        Check(!SessionSnmpAssignment.RememberIfUnassigned(assignedSnmpFile, "public") && File.ReadAllText(assignedSnmpFile).Contains("snmpprofileid=snmp-v3"), "discovery cannot overwrite assigned SNMPv3 with Public");
        File.WriteAllText(assignedSnmpFile, "name=Managed switch\n SNMPPROFILEID = manually-changed-v3\n");
        Check(!SessionSnmpAssignment.RememberIfUnassigned(assignedSnmpFile, "public") && File.ReadAllText(assignedSnmpFile).Contains("manually-changed-v3"), "assignment protection reads current disk state including case and whitespace");
        File.WriteAllText(assignedSnmpFile, "snmpprofileid=\n");
        Check(SessionSnmpAssignment.RememberIfUnassigned(assignedSnmpFile, "discovered") && !SessionSnmpAssignment.RememberIfUnassigned(assignedSnmpFile, "public"), "discovery can fill an unassigned session but cannot subsequently replace it");
        var publicSnmp = new ACLISessionManager.Wpf.Models.SnmpProfile { Id = "public", UseForDiscovery = true };
        var assignedV3 = new ACLISessionManager.Wpf.Models.SnmpProfile { Id = "v3", UseForDiscovery = false, Version = "SNMPv3" };
        var selectedSnmp = SnmpProfileSelection.ForDiscovery(new[] { publicSnmp, assignedV3 }, new Dictionary<string, string> { ["127.0.0.1"] = "v3" });
        Check(selectedSnmp.Contains(assignedV3), "assigned v3 is available even when excluded from general discovery");
        Check(SnmpProfileSelection.ForTarget(selectedSnmp, "v3").SequenceEqual(new[] { assignedV3 }), "assigned target uses only its v3 profile without Public fallback");
        Check(SnmpProfileSelection.ForTarget(selectedSnmp, null).SequenceEqual(new[] { publicSnmp }), "unknown targets only try profiles enabled for discovery");
        Check(SnmpProfileSelection.ForTarget(selectedSnmp, "missing").Count == 0, "missing assigned profile does not silently downgrade to Public");
        using var serverKey = RSA.Create(2048); using var clientKey = RSA.Create(2048);
        var serverRequest = new CertificateRequest("CN=localhost", serverKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder(); san.AddDnsName("localhost"); serverRequest.CertificateExtensions.Add(san.Build());
        serverRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
        using var serverCert = serverRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        var clientRequest = new CertificateRequest("CN=NetOps-test-client", clientKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        clientRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.2") }, false));
        using var clientCert = clientRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        var pfx = Path.Combine(root, "client.pfx"); File.WriteAllBytes(pfx, clientCert.Export(X509ContentType.Pfx, "test-only-pfx-password"));
        var crt = Path.Combine(root, "server.crt"); var key = Path.Combine(root, "server.key"); File.WriteAllText(crt, serverCert.ExportCertificatePem()); File.WriteAllText(key, serverKey.ExportPkcs8PrivateKeyPem());
        int apiPort = FreePort(); var echo = new TcpListener(IPAddress.Loopback, 0); echo.Start(); int echoPort = ((IPEndPoint)echo.LocalEndpoint).Port;
        var profile = new RelayProfile { Name = "Verification", ApiUrl = "https://localhost:" + apiPort, ServerCertificateSha256 = serverCert.GetCertHashString(HashAlgorithmName.SHA256), ClientCertificatePath = pfx, ClientCertificatePassword = "test-only-pfx-password", IsDefault = true };
        Check(RelayFeatureAccess.IsUnlocked && RelayFeatureAccess.IsConfigured, "relay feature is available without an unlock password");
        var settings = new SettingsWindow(); var editor = new SessionEditorWindow("Default"); var folder = new FolderSettingsWindow("Berlin", null, null);
        Check(CheckChildActivation(root, true), "relay availability survives an actual process restart");
        Check(CheckChildActivation(Path.Combine(root, "new-computer"), true), "relay is available on a fresh computer without activation");
        Check(settings.RelayTabCount == 1 && editor.RouteVisible && folder.Height == 405, "relay controls are visible by default");
        RelayProfileRepository.Save(new[] { profile });
        Check(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(root, "relays.secure"))).Contains("test-only-pfx-password"), "relay secrets are protected at rest");
        async Task WizardChecksAsync()
        {
        var wizardDevice = new ACLISessionManager.Wpf.Models.SessionNode { Name = "Wizard server", Host = "127.0.0.1", SwitchType = RelaySetupService.DeviceType };
        Check(RelaySetupService.Supports(wizardDevice) && !RelaySetupService.Supports(new ACLISessionManager.Wpf.Models.SessionNode { SwitchType = "Virtual ExtremeCloud IQ Site Engine" }) && !RelaySetupService.Supports(new ACLISessionManager.Wpf.Models.SessionNode { SwitchType = RelaySetupService.DeviceType, IsFolder = true }), "wizard eligibility requires the exact NMS-V type and a device");
        var wizardMenu = new System.Windows.Controls.ContextMenu();
        RelaySetupIntegration.UpdateMenu(wizardMenu, wizardDevice, settings);
        Check(wizardMenu.Items.Count == 1, "eligible unlocked device receives wizard action");
        RelaySetupIntegration.UpdateMenu(wizardMenu, wizardDevice, settings, true);
        Check(wizardMenu.Items.Count == 0, "multiple selection hides wizard action");
        foreach (var language in new[] { "en", "de", "fr", "es" })
        {
            LocalizationService.SetLanguage(language);
            var wizard = new RelaySetupWindow(wizardDevice);
            Check(wizard.Title == LocalizationService.Text("Set up NetOps Relay…") && !wizard.Topmost, "wizard respects language and normal z-order " + language); wizard.Close();
        }
        LocalizationService.SetLanguage("en");
        var windowsUpdateWizard = new WindowsRelayUpdateWindow(profile,
            new NetOps.Relay.Protocol.RelayCapabilities { RelayVersion = "0.1.23", OperatingSystem = "Windows 11" }, false);
        try
        {
            Check(windowsUpdateWizard.Title == LocalizationService.Text("Windows Relay update")
                && LogicalDescendants<System.Windows.Controls.Button>(windowsUpdateWizard).Any(button => Equals(button.Tag, "WindowsRelayInstallerDownload"))
                && LogicalDescendants<System.Windows.Controls.TextBlock>(windowsUpdateWizard).Any(text => text.Text == "0.1.23"),
                "Windows relay update uses a dedicated wizard with installed version and installer download");
        }
        finally { windowsUpdateWizard.Close(); }
        var windowsInstallerFile = Path.Combine(root, "test-windows-relay-installer.exe"); File.WriteAllBytes(windowsInstallerFile, new byte[] { 77, 90, 0, 0 });
        var localWindowsRequest = new WindowsRelaySetupRequest
        {
            Mode = WindowsRelayInstallMode.Local, Installer = windowsInstallerFile, Name = "Windows Relay", TargetNetworks = "10.0.0.0/8,2001:db8::/32",
            ClientNetworks = "192.0.2.0/24", ApiPort = 7443, PfxPassword = "test-only-pfx-password", WinRmPort = 5985
        };
        Check(localWindowsRequest.Validate().Targets.Length == 2, "Windows relay wizard validates local IPv4 and IPv6 target networks");
        var remoteWindowsRequest = new WindowsRelaySetupRequest
        {
            Mode = WindowsRelayInstallMode.RemoteWinRm, Installer = windowsInstallerFile, Name = "Remote Windows Relay", TargetHost = "relay.example.test",
            TargetNetworks = "10.0.0.0/8", ApiPort = 7443, PfxPassword = "test-only-pfx-password", UseCurrentWindowsCredentials = false,
            RemoteUser = "EXAMPLE\\relay-admin", RemotePassword = "temporary-admin-password", WinRmPort = 5986, WinRmUseSsl = true
        };
        Check(remoteWindowsRequest.Validate().Targets.Length == 1, "Windows relay wizard validates remote WinRM settings without persisting administrator credentials");
        var windowsSetupWizard = new WindowsRelaySetupWindow();
        try
        {
            Check(windowsSetupWizard.Title == "Install Windows Relay" && !windowsSetupWizard.Topmost, "Windows relay first-install wizard uses normal window ownership and z-order");
        }
        finally { windowsSetupWizard.Close(); }
        using (var releases = JsonDocument.Parse("""[{"draft":false,"assets":[{"name":"NetOpsRelay-0.1.6-linux-x64.run","browser_download_url":"https://github.com/marlon82/NetOps-Workspace/releases/download/v60/NetOpsRelay-0.1.6-linux-x64.run","digest":"sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}]},{"draft":false,"assets":[{"name":"NetOpsRelay-0.1.7-linux-x64.run","browser_download_url":"https://github.com/marlon82/NetOps-Workspace/releases/download/v61/NetOpsRelay-0.1.7-linux-x64.run","digest":"sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}]},{"draft":true,"assets":[{"name":"NetOpsRelay-9.9.9-linux-x64.run","browser_download_url":"https://github.com/marlon82/NetOps-Workspace/releases/download/draft/NetOpsRelay-9.9.9-linux-x64.run","digest":"sha256:cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc"}]}]"""))
        {
            var latest = RelayInstallerDownloadService.SelectLatest(releases.RootElement);
            Check(latest?.Version == new Version(0, 1, 7) && latest.Sha256.Length == 64, "wizard selects latest published Linux relay installer with SHA-256 digest");
        }
        var installerFile = Path.Combine(root, "test-installer.run"); File.WriteAllText(installerFile, "#!/usr/bin/env bash\n# controlled test payload\n");
        bool SkipsSsh(RelaySetupWindow window)
        {
            var panel = (System.Windows.Controls.StackPanel)((System.Windows.Controls.ScrollViewer)((System.Windows.Controls.DockPanel)window.Content).Children.OfType<System.Windows.Controls.ScrollViewer>().Single()).Content;
            return panel.Children.OfType<System.Windows.Controls.TextBlock>().First().Text == "1. Relay configuration";
        }
        var credentialSession = Path.Combine(root, "wizard-credentials.ini");
        File.WriteAllText(credentialSession, "username=root\npassword=" + ProfileRepository.EncryptPassword("test-only-session-password") + "\n");
        wizardDevice.FilePath = credentialSession;
        using (var directWizard = new WindowCloser(new RelaySetupWindow(wizardDevice)))
        {
            Check(SkipsSsh(directWizard.Window), "wizard skips SSH prompt for credentials stored directly in session");
            Check(LogicalDescendants<System.Windows.Controls.Button>(directWizard.Window).Any(button => Equals(button.Tag, "RelayInstallerDownload")), "install and update wizard offers latest relay installer download");
        }
        ProfileRepository.Save(new[] { new ACLISessionManager.Wpf.Models.ConnectionProfile { Id = 4321, Name = "Controlled SSH profile", User = "root", EncryptedPassword = ProfileRepository.EncryptPassword("test-only-profile-password") } });
        File.WriteAllText(credentialSession, "profile=4321\n");
        using (var profileWizard = new WindowCloser(new RelaySetupWindow(wizardDevice))) Check(SkipsSsh(profileWizard.Window), "wizard resolves profile from session file even when topology object has no profile ID");
        File.WriteAllText(credentialSession, "profile=9999\n"); wizardDevice.ProfileId = 4321;
        using (var missingWizard = new WindowCloser(new RelaySetupWindow(wizardDevice))) Check(!SkipsSsh(missingWizard.Window), "missing assigned profile does not silently use stale object credentials");
        wizardDevice.FilePath = null; wizardDevice.ProfileId = 0;
        RelaySetupRequest SetupRequest(string cidrs = "10.0.0.0/8,2001:db8::/32", string password = "test-only-pfx-password") => new RelaySetupRequest { Device = wizardDevice, Installer = installerFile, Networks = cidrs, PfxPassword = password, Name = "Wizard profile" };
        Check(SetupRequest().Validate().Length == 2, "wizard accepts multiple IPv4 and IPv6 CIDRs");
        await Reject(() => { SetupRequest("10.0.0.0/999; touch /tmp/not-allowed").Validate(); return Task.CompletedTask; }, "wizard rejects invalid CIDR and shell payload before SSH");
        await Reject(() => { SetupRequest(password: "short").Validate(); return Task.CompletedTask; }, "wizard rejects short PFX password before SSH");
        Check(RelaySetupService.Quote("a'b;$HOME") == "'a'\"'\"'b;$HOME'", "remote arguments are shell quoted");
        using var fake = new FakeRelaySetupTransport(installerFile, clientCert, serverCert);
        bool verified = false;
        var wizardProfile = await RelaySetupService.InstallAsync(SetupRequest(), fake, null, default, (candidate, _) => { verified = File.Exists(candidate.ClientCertificatePath) && candidate.ServerCertificateSha256 == profile.ServerCertificateSha256 && candidate.ApiUrl == "https://127.0.0.1:7443"; return Task.CompletedTask; });
        Check(verified && RelayProfileRepository.Load().Any(p => p.Id == wizardProfile.Id), "wizard retrieves certificate and pin, saves profile then tests connection");
        Check(fake.Uploaded && fake.InputWasCorrect && fake.Cleaned && fake.Commands.All(c => !c.Contains("test-only-pfx-password")), "installer is uploaded, password sent via stdin, temporary directory removed");
        var initialProfiles = RelayProfileRepository.Load().Count;
        using var testFailure = new FakeRelaySetupTransport(installerFile, clientCert, serverCert);
        await Reject(() => RelaySetupService.InstallAsync(SetupRequest(), testFailure, null, default, (_, _) => throw new IOException("controlled connection-test failure")), "wizard reports failed final connection test");
        var retainedProfile = RelayProfileRepository.Load().Single(p => p.ApiUrl == "https://127.0.0.1:7443");
        Check(testFailure.Cleaned && RelayProfileRepository.Load().Count == initialProfiles && File.Exists(retainedProfile.ClientCertificatePath), "failed connection test retains recoverable profile and local certificate");
        using var badHash = new FakeRelaySetupTransport(installerFile, clientCert, serverCert) { BadHash = true };
        await Reject(() => RelaySetupService.InstallAsync(SetupRequest(), badHash, null, default), "wizard rejects changed installer before executing it");
        Check(badHash.Cleaned && !badHash.Commands.Any(c => c.Contains("--pfx-password-stdin")), "hash mismatch cleans staging without executing installer");
        using var unsafePath = new FakeRelaySetupTransport(installerFile, clientCert, serverCert) { Temporary = "/" };
        await Reject(() => RelaySetupService.InstallAsync(SetupRequest(), unsafePath, null, default), "wizard rejects unsafe remote staging path");
        Check(!unsafePath.Commands.Any(c => c.StartsWith("rm -rf")), "unsafe staging path is never passed to recursive removal");
        using var existingRelay = new FakeRelaySetupTransport(installerFile, clientCert, serverCert) { ExistingConfig = "{\"Relay\":{\"ApiPort\":7443,\"TargetNetworks\":[\"192.0.2.0/24\"]}}" };
        await Reject(() => RelaySetupService.InstallAsync(SetupRequest(), existingRelay, null, default), "wizard protects existing relay configuration with different CIDRs");
        Check(!existingRelay.Uploaded, "existing configuration mismatch is detected before upload");
        using var recoveryRelay = new FakeRelaySetupTransport(installerFile, clientCert, serverCert) { ExistingConfig = "{\"Relay\":{\"ApiPort\":7443,\"TargetNetworks\":[\"10.0.0.0/8\",\"2001:db8::/32\"]}}" };
        await RelaySetupService.InstallAsync(SetupRequest(), recoveryRelay, null, default, (_, _) => Task.CompletedTask);
        Check(!recoveryRelay.Uploaded && !recoveryRelay.Commands.Any(command => command.Contains("--pfx-password-stdin")), "matching existing relay is recovered without rerunning the installer");
        using var updateRelay = new FakeRelaySetupTransport(installerFile, clientCert, serverCert) { ExistingConfig = "{\"Relay\":{\"ApiPort\":7443,\"TargetNetworks\":[\"192.0.2.0/24\"]}}" };
        var updateRequest = SetupRequest("");
        updateRequest = new RelaySetupRequest { Device = updateRequest.Device, Installer = updateRequest.Installer, Networks = "", PfxPassword = updateRequest.PfxPassword, Name = updateRequest.Name, ApiPort = 7443, UpdateExisting = true };
        await RelaySetupService.InstallAsync(updateRequest, updateRelay, null, default, (_, _) => Task.CompletedTask);
        Check(updateRelay.Uploaded && updateRelay.Commands.Any(command => command.Contains("--targets '192.0.2.0/24'")), "wizard update preserves existing target networks and installs new relay binary");
        var readinessAttempts = 0;
        await RelaySetupService.WaitForReadyAsync(_ => { if (++readinessAttempts < 3) throw new HttpRequestException(HttpRequestError.ConnectionError, "controlled startup delay"); return Task.CompletedTask; }, default);
        Check(readinessAttempts == 3, "wizard waits for API startup after systemd reports active");
        readinessAttempts = 0;
        await Reject(() => RelaySetupService.WaitForReadyAsync(_ => { readinessAttempts++; throw new HttpRequestException(HttpRequestError.SecureConnectionError, "controlled TLS failure"); }, default), "wizard does not retry a TLS verification failure");
        Check(readinessAttempts == 1, "TLS errors fail immediately without bypassing certificate validation");
        RelayProfileRepository.Save(new[] { profile });
        }
        WizardChecksAsync().GetAwaiter().GetResult();
        var sessionRoot = Path.Combine(root, "ACLISessionManager", "Sessions"); var site = Path.Combine(sessionRoot, "Berlin"); var nested = Path.Combine(site, "Rack1"); Directory.CreateDirectory(nested);
        var session = Path.Combine(nested, "switch.ini"); File.WriteAllText(session, "name=Switch\nhost=127.0.0.1\nconnectionroute=Default\n");
        FolderSettingsRepository.Save(site, new FolderSettings { ConnectionRoute = profile.Id, TopologyPollingIntervalMinutes = 5 });
        Check(RelayRouteResolver.Resolve("127.0.0.1", session)?.Id == profile.Id, "session inherits nearest folder relay");
        var relayFolderNode = new ACLISessionManager.Wpf.Models.SessionNode { Name = "Berlin", FilePath = site, IsFolder = true };
        var inheritedRelayNode = new ACLISessionManager.Wpf.Models.SessionNode { Name = "Switch", Host = "127.0.0.1", FilePath = session };
        Check(relayFolderNode.UsesRelay && inheritedRelayNode.UsesRelay && relayFolderNode.RelayBadgeText == "RELAY", "tree badges show folder relay and inherited device route");
        FolderSettingsRepository.Save(nested, new FolderSettings { ConnectionRoute = "Direct" });
        Check(RelayRouteResolver.Resolve("127.0.0.1", session) == null, "nearest folder Direct overrides parent relay");
        File.WriteAllText(session, "name=Switch\nhost=127.0.0.1\nconnectionroute=" + profile.Id + "\n");
        Check(RelayRouteResolver.Resolve("127.0.0.1", session)?.Id == profile.Id, "session relay overrides folder Direct");
        var bulkRouteFolder = Path.Combine(sessionRoot, "Bulk route display");
        var bulkRouteNested = Path.Combine(bulkRouteFolder, "Nested");
        Directory.CreateDirectory(bulkRouteNested);
        File.WriteAllText(Path.Combine(bulkRouteFolder, "one.ini"), "name=One\nhost=127.0.0.2\nconnectionroute=" + profile.Id + "\n");
        File.WriteAllText(Path.Combine(bulkRouteNested, "two.ini"), "name=Two\nhost=127.0.0.3\nconnectionroute=" + profile.Id + "\n");
        var bulkRouteNode = new SessionRepository(sessionRoot).Load().Single(node => node.Name == "Bulk route display");
        Check(bulkRouteNode.UsesRelay && bulkRouteNode.Children.Single(node => node.Name == "Nested").UsesRelay,
            "folder and subfolder badges reflect a relay shared by all bulk-edited sessions");
        FolderSettingsRepository.Save(bulkRouteFolder, new FolderSettings { ConnectionRoute = "Direct" });
        bulkRouteNode = new SessionRepository(sessionRoot).Load().Single(node => node.Name == "Bulk route display");
        Check(!bulkRouteNode.UsesRelay, "explicit Direct folder route is not replaced by descendant relay aggregation");
        var capture = SessionSyncPreferenceStore.Capture(sessionRoot);
        var preserved = capture.Restore(session, new[] { "host=127.0.0.1" }, null, "127.0.0.1");
        Check(preserved.Contains("connectionroute=" + profile.Id), "import synchronization preserves route");
        File.Delete(Path.Combine(site, "__FolderData__.ini")); capture.RestoreFolderRoutes();
        Check(FolderSettingsRepository.Load(site).ConnectionRoute == profile.Id, "import synchronization restores inherited folder route");
        RelayFeatureAccess.Lock();
        Check(CheckChildActivation(root, true), "legacy lock calls do not disable relay access");
        Check(settings.RelayTabCount == 1 && editor.RouteVisible && folder.Height == 405 && RelayRouteResolver.Resolve("127.0.0.1", session)?.Id == profile.Id, "relay controls and stored routes remain available");
        settings.Close(); editor.Close(); folder.Close();
        var policy = new RelayPolicy(new RelayOptions { RegisteredClientCertificateSha256 = new[] { clientCert.GetCertHashString(HashAlgorithmName.SHA256) }, TargetNetworks = new[] { "10.20.0.0/16", "2001:db8::/32" } });
        Check(RelayPolicy.Contains("10.20.0.0/16", IPAddress.Parse("10.20.42.9")) && !RelayPolicy.Contains("10.20.0.0/16", IPAddress.Parse("10.21.0.1")) && RelayPolicy.Contains("2001:db8::/32", IPAddress.Parse("2001:db8::1234")), "IPv4 and IPv6 target CIDRs enforced");
        await Reject(() => { policy.RequireAddress(IPAddress.Loopback); return Task.CompletedTask; }, "outside target network rejected");
        var unitImageOptions = new RelayOptions { ImageDirectory = Path.Combine(root, "unit-images"), MaxImageBytes = 64, MaxStorageBytes = 64, RetentionMinutes = 1 };
        if (Directory.Exists(unitImageOptions.ImageDirectory)) Directory.Delete(unitImageOptions.ImageDirectory, true);
        var imageDiagnostics = new RelayDiagnosticsLog(unitImageOptions);
        var imageStore = new RelayImageStore(unitImageOptions, imageDiagnostics);
        var data = Encoding.ASCII.GetBytes("verified image data"); var digest = Convert.ToHexString(SHA256.HashData(data)); var owner = clientCert.GetCertHashString(HashAlgorithmName.SHA256);
        await imageStore.StoreAsync(owner, digest, data.Length, "image.voss", new MemoryStream(data), default);
        using (var lease = await imageStore.AcquireAsync(owner, digest, default)) await Reject(() => imageStore.DeleteAsync(owner, digest, default), "in-use image cannot be deleted");
        await Reject(() => imageStore.StoreAsync(owner, new string('0', 64), data.Length, "image.voss", new MemoryStream(data), default), "wrong image SHA-256 rejected");
        await Reject(() => imageStore.StoreAsync(owner, digest, 100, "image.voss", new MemoryStream(data), default), "oversized image rejected");
        var retainedImagePath = Directory.EnumerateFiles(unitImageOptions.ImageDirectory, digest, SearchOption.AllDirectories).Single();
        File.SetLastWriteTimeUtc(retainedImagePath, DateTime.UtcNow.AddMinutes(-2));
        await imageStore.CleanupAsync(default);
        var cleanupLog = imageDiagnostics.Read();
        Check(!File.Exists(retainedImagePath)
            && cleanupLog.Contains("action=image_retention_cleanup")
            && cleanupLog.Contains("fileName=image.voss")
            && cleanupLog.Contains("sha256=" + digest)
            && cleanupLog.Contains("sizeBytes=" + data.Length)
            && cleanupLog.Contains("path="),
            "expired image cleanup records filename, hash, size, timestamps and path");
        Check(!Directory.EnumerateFiles(Path.Combine(root, "unit-images"), "*.part", SearchOption.AllDirectories).Any(), "failed uploads leave no partial files");

        var closedPort = FreePort();
        using var process = new Process { StartInfo = new ProcessStartInfo("dotnet", "\"" + Path.GetFullPath(args[0]) + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = root } };
        void Env(string k, string v) => process.StartInfo.Environment["Relay__" + k] = v;
        Env("ApiPort", apiPort.ToString()); Env("CertificatePath", crt); Env("PrivateKeyPath", key); Env("ImageDirectory", Path.Combine(root, "service-images")); Env("RegisteredClientCertificateSha256__0", owner); Env("TargetNetworks__0", "127.0.0.1/32"); Env("TcpPorts__0", echoPort.ToString()); Env("MaxImageBytes", "1024"); Env("MaxStorageBytes", "4096"); Env("ClientIpAllowlist__0", "127.0.0.1/32");
        Env("ClientIpAllowlist__1", "::1/128"); Env("TcpPorts__1", closedPort.ToString());
        using var snmpAgent = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var snmpPort = ((IPEndPoint)snmpAgent.Client.LocalEndPoint).Port;
        Env("UdpPorts__0", snmpPort.ToString()); Env("UdpPorts__1", "161");
        process.Start(); var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var echoStop = new CancellationTokenSource();
        var snmpTask = Task.Run(async () =>
        {
            try
            {
                while (!echoStop.IsCancellationRequested)
                {
                    var packet = await snmpAgent.ReceiveAsync(echoStop.Token);
                    var request = MessageFactory.ParseMessages(packet.Buffer, new UserRegistry()).First();
                    var oid = request.Variables()[0].Id.ToString();
                    const string scalar = "1.3.6.1.2.1.1.5.0";
                    var variable = request.TypeCode() == SnmpType.GetRequestPdu || oid == "1.3.6.1.2.1.1.5"
                        ? new Variable(new ObjectIdentifier(scalar), new OctetString("verification-switch"))
                        : new Variable(new ObjectIdentifier(oid), new EndOfMibView());
                    var reply = new ResponseMessage(request.RequestId(), VersionCode.V2, request.Community(), ErrorCode.NoError, 0, new List<Variable> { variable });
                    await snmpAgent.SendAsync(reply.ToBytes(), packet.RemoteEndPoint, echoStop.Token);
                }
            }
            catch (OperationCanceledException) { }
        });
        var echoTask = Task.Run(async () => { try { while (!echoStop.IsCancellationRequested) { var tcp = await echo.AcceptTcpClientAsync(echoStop.Token); _ = Task.Run(async () => { using (tcp) { var stream = tcp.GetStream(); var buffer = new byte[65536]; int count; try { while ((count = await stream.ReadAsync(buffer, echoStop.Token)) > 0) await stream.WriteAsync(buffer.AsMemory(0, count), echoStop.Token); } catch (OperationCanceledException) { } } }); } } catch (OperationCanceledException) { } });
        try
        {
            using var client = new NetOpsRelayClient(profile);
            RelayCapabilities capabilities = null; Exception lastFailure = null;
            for (int i = 0; i < 50; i++) { try { capabilities = await client.CapabilitiesAsync(default); break; } catch (Exception ex) { lastFailure = ex; if (process.HasExited) throw new Exception("Relay exited: " + await stderr); await Task.Delay(100); } }
            if (capabilities == null) throw new Exception("Capabilities failed", lastFailure);
            Check(capabilities?.ProtocolVersion == 1 && capabilities.Features.Contains("topology-discovery"), "mutual TLS capabilities round trip");
            Check(capabilities?.RelayVersion == "0.1.25", "capabilities report the active relay software version");
            Check(capabilities.Features.Contains("retention-settings"), "capabilities advertise retention settings");
            Check(capabilities.Features.Contains("target-network-settings"), "capabilities advertise target network settings");
            Check(capabilities.Features.Contains("remote-restart"), "capabilities advertise secured remote restart");
            var retention = await client.SetRetentionAsync(30 * 24 * 60, default);
            capabilities = await client.CapabilitiesAsync(default);
            Check(retention.RetentionMinutes == 30 * 24 * 60 && capabilities.RetentionMinutes == 30 * 24 * 60, "retention can be changed immediately through the secured API");
            var targetSettings = await client.SetTargetNetworksAsync(new[] { "127.0.0.1/32", "127.0.0.1/32" }, default);
            capabilities = await client.CapabilitiesAsync(default);
            Check(targetSettings.TargetNetworks.SequenceEqual(new[] { "127.0.0.1/32" })
                && capabilities.TargetNetworks.SequenceEqual(new[] { "127.0.0.1/32" }),
                "target CIDR networks are validated, deduplicated and applied immediately through the secured API");
            var persistedOptions = new RelayOptions { ImageDirectory = Path.Combine(root, "service-images") };
            RelayRuntimeSettingsStore.Apply(persistedOptions);
            Check(persistedOptions.RetentionMinutes == 30 * 24 * 60, "retention survives relay restarts and updates");
            Check(persistedOptions.TargetNetworks.SequenceEqual(new[] { "127.0.0.1/32" }), "target CIDR networks survive relay restarts and updates");
            using (var anonymous = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true })) await Reject(async () => { var response = await anonymous.GetAsync(profile.ApiUrl + "/v1/capabilities"); response.EnsureSuccessStatusCode(); }, "API rejects missing client certificate");
            var wrongPin = new RelayProfile { ApiUrl = profile.ApiUrl, ClientCertificatePath = pfx, ClientCertificatePassword = profile.ClientCertificatePassword, ServerCertificateSha256 = new string('0', 64) };
            using var untrusted = new NetOpsRelayClient(wrongPin);
            await Reject(() => untrusted.CapabilitiesAsync(default), "wrong server certificate pin rejected");
            foreach (var sample in new[] { (SocketError.HostUnreachable, "target_unreachable"), (SocketError.NetworkUnreachable, "target_unreachable"), (SocketError.ConnectionRefused, "connection_refused"), (SocketError.TimedOut, "connect_timeout"), (SocketError.ConnectionReset, "connect_failed") })
                Check(RelayConnectionFailure.FromSocket(sample.Item1).Code == sample.Item2, "safe socket diagnosis " + sample.Item1);
            using (var diagnosticsTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
            {
                foreach (var language in new[] { "en", "de", "fr", "es" })
                {
                    LocalizationService.SetLanguage(language);
                    try { using var unexpected = await client.OpenTcpAsync("netops-test.invalid", echoPort, diagnosticsTimeout.Token); throw new Exception("DNS failure expected"); }
                    catch (IOException ex) { Check(ex.Message.Contains(LocalizationService.Text("DNS resolution on the relay failed. Check the target hostname and the relay DNS configuration.")) && ex.Message.Contains("netops-test.invalid") && ex.Message.Contains(profile.Name), "DNS failure reaches UI with relay and target in " + language); }
                    try { using var unexpected = await client.OpenTcpAsync("127.0.0.1", closedPort, diagnosticsTimeout.Token); throw new Exception("Connection refusal expected"); }
                    catch (IOException ex) { Check(ex.Message.Contains(LocalizationService.Text("The target refused the TCP connection. Check the session port and whether SSH or Telnet is enabled.")) && ex.Message.Contains(closedPort.ToString()), "TCP refusal reaches UI in " + language); }
                }
                LocalizationService.SetLanguage("en");
                try { using var unexpected = await client.OpenTcpAsync("192.0.2.1", echoPort, diagnosticsTimeout.Token); throw new Exception("Policy denial expected"); }
                catch (IOException ex) { Check(ex.Message.Contains("target network", StringComparison.OrdinalIgnoreCase), "policy rejection has distinct actionable message"); }
            }
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using (var socket = await client.OpenTcpAsync("127.0.0.1", echoPort, timeout.Token))
            {
                await socket.SendAsync(data, WebSocketMessageType.Binary, true, timeout.Token); var buffer = new byte[256]; var reply = await socket.ReceiveAsync(buffer, timeout.Token); Check(buffer.AsSpan(0, reply.Count).SequenceEqual(data), "WebSocket TCP tunnel preserves bytes");
            }
            var endpoint = await RelayTcpBridge.ResolveAsync("127.0.0.1", echoPort, session, timeout.Token);
            using (var tcp = new TcpClient()) { await tcp.ConnectAsync(endpoint.Host, endpoint.Port, timeout.Token); var stream = tcp.GetStream(); await stream.WriteAsync(data, timeout.Token); var buffer = new byte[data.Length]; await stream.ReadExactlyAsync(buffer, timeout.Token); Check(buffer.SequenceEqual(data), "Windows loopback bridge end-to-end"); }
            await Reject(async () => { using var denied = await client.OpenTcpAsync("192.0.2.1", echoPort, timeout.Token); }, "target allowlist enforced by running API");
            await Reject(async () => { using var denied = await client.OpenTcpAsync("127.0.0.1", 65000, timeout.Token); }, "port allowlist enforced by running API");
            var image = Path.Combine(root, "image.voss"); File.WriteAllBytes(image, data); var stored = await client.UploadImageAsync(image, timeout.Token); Check(stored.Size == data.Length && stored.Sha256 == digest, "HTTPS image staging verifies size and hash"); var reused = await client.UploadImageAsync(image, timeout.Token); Check(reused.AlreadyPresent && reused.Sha256 == digest, "verified relay image cache skips duplicate upload"); await client.DeleteImageAsync(stored.Sha256, timeout.Token);
            var snmp = await client.PostAsync<System.Text.Json.JsonElement>("snmp/check", new SnmpOperation { Target = "127.0.0.1", Profiles = new() { new ACLISessionManager.Wpf.Models.SnmpProfile { Version = "SNMPv2c", Community = "test" } }, TimeoutMilliseconds = 100, Retries = 0 }, timeout.Token);
            Check(snmp.GetProperty("success").GetBoolean() == false, "relay SNMP timeout returns structured result");
            var snmpRequest = new SnmpOperation { Target = "127.0.0.1", Port = snmpPort, Profiles = new() { new ACLISessionManager.Wpf.Models.SnmpProfile { Version = "SNMPv2c", Community = "test" } }, Oid = "1.3.6.1.2.1.1.5.0", TimeoutMilliseconds = 1000 };
            var answer = await client.PostAsync<System.Text.Json.JsonElement>("snmp/check", snmpRequest, timeout.Token);
            Check(answer.GetProperty("success").GetBoolean() && answer.GetProperty("value").GetString() == "verification-switch", "SNMP GET reaches local agent through relay");
            snmpRequest.Oid = "1.3.6.1.2.1.1.5";
            var walked = await client.PostAsync<List<SnmpWalkValue>>("snmp/walk", snmpRequest, timeout.Token);
            Check(walked.Count == 1 && walked[0].Value == "verification-switch", "SNMP WALK reaches local agent through relay");
            var portCheck = await client.PostAsync<NetworkProbeResult>("tcp-probe", new NetworkProbeOperation { Target = "127.0.0.1", Port = echoPort }, timeout.Token);
            Check(portCheck.Success, "remote TCP monitor probe succeeds");
            var pingCheck = await client.PostAsync<NetworkProbeResult>("ping", new NetworkProbeOperation { Target = "127.0.0.1", TimeoutMilliseconds = 1000 }, timeout.Token);
            Check(pingCheck.Success, "remote ping probe succeeds");
            await TerminalLogVerification.RunAsync(root, Check);
            Check(RelayFeatureAccess.Unlock("any-value"), "relay access does not depend on a feature password");
        }
        finally
        {
            RelayTcpBridge.CloseAll(); echoStop.Cancel(); echo.Stop(); await echoTask; await snmpTask;
            if (!process.HasExited) { process.Kill(true); await process.WaitForExitAsync(); }
            var audit = await stdout;
            Check(!audit.Contains("test-only-pfx-password") && !audit.Contains("verification-access-password") && !audit.Contains("Community"), "audit logs contain no test passwords or SNMP credentials");
            File.WriteAllText(Path.Combine(root, "relay-audit.log"), audit);
        }
    }
    private static int FreePort() { var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); var port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop(); return port; }
    private static bool CheckChildActivation(string root, bool expected, string activationRoot = null)
    {
        var start = new ProcessStartInfo("dotnet", "\"" + typeof(Program).Assembly.Location + "\" " + (expected ? "--expect-unlocked" : "--expect-locked")) { UseShellExecute = false, CreateNoWindow = true };
        start.Environment["NETOPS_RELAY_TEST_ROOT"] = root;
        if (activationRoot != null) start.Environment["NETOPS_RELAY_TEST_ACTIVATION_ROOT"] = activationRoot;
        using var process = Process.Start(start); process.WaitForExit(); return process.ExitCode == 0;
    }
}
