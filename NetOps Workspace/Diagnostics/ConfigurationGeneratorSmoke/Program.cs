using NetOps.Workspace;
using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var outputDirectory = args.Length > 0 ? args[0] : AppContext.BaseDirectory;
        Directory.CreateDirectory(outputDirectory);
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var palette = new ResourceDictionary { Source = new Uri(Path.Combine(AppContext.BaseDirectory, "Themes", "Light.xaml")) };
        application.Resources.MergedDictionaries.Add(palette);
        application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(Path.Combine(AppContext.BaseDirectory, "Themes", "Controls.xaml")) });

        var mainWindow = new MainWindow { ShowInTaskbar = false };
        var toolsButton = mainWindow.FindName("ToolsButton") as Button;
        var rootToolItems = toolsButton?.ContextMenu?.Items.OfType<MenuItem>().ToList() ?? new List<MenuItem>();
        var toolGroups = rootToolItems.Where(item => string.Equals(item.Tag?.ToString(), "ToolGroup", StringComparison.Ordinal)).ToList();
        Require(toolGroups.Count == 3
            && toolGroups.Select(group => group.Header?.ToString()).SequenceEqual(new[] { "Device Actions", "Analysis & diagnostics", "Configuration & planning" }),
            "tools menu uses the categorized Device Actions, Analysis & Diagnostics, and Configuration & Planning structure");
        var toolLeaves = toolGroups.SelectMany(group => group.Items.OfType<MenuItem>())
            .Concat(rootToolItems.Where(item => !string.Equals(item.Tag?.ToString(), "ToolGroup", StringComparison.Ordinal))).ToList();
        Require(toolLeaves.Any(item => string.Equals(item.Header?.ToString(), "Configuration Generator", StringComparison.Ordinal))
            && toolLeaves.Any(item => string.Equals(item.Header?.ToString(), "Topology Discovery", StringComparison.Ordinal))
            && toolLeaves.Any(item => string.Equals(item.Header?.ToString(), "File Transfer", StringComparison.Ordinal)),
            "categorized tools menu keeps configuration, analysis and device actions available");
        Require(toolGroups.All(group => group.Icon != null) && toolLeaves.All(item => item.Icon != null), "tool groups and every action retain their icons");
        var folderSessionsExportButton = mainWindow.FindName("FolderSessionsExportButton") as Button;
        var folderSessionsTablePanel = mainWindow.FindName("FolderSessionsTablePanel") as Grid;
        Require(folderSessionsExportButton != null && folderSessionsTablePanel != null
            && IsDescendantOf(folderSessionsExportButton, folderSessionsTablePanel),
            "folder session export action is attached directly to the session table panel");
        mainWindow.Close();

        var window = new ConfigurationGeneratorWindow { ShowInTaskbar = false };
        window.Show();
        foreach (var theme in new[] { "Light", "Dark" })
        {
            palette.Source = new Uri(Path.Combine(AppContext.BaseDirectory, "Themes", theme + ".xaml"));
            window.UpdateLayout();
            var textBoxes = Descendants<TextBox>(window).ToList();
            var commaButtons = Descendants<Button>(window).Where(button => string.Equals(button.Tag?.ToString(), "ConvertCommaValuesButton", StringComparison.Ordinal)).ToList();
            Require(textBoxes.Count >= 4, theme + " renders command, variable, extension and output text boxes");
            Require(commaButtons.Count == 1, theme + " renders one comma conversion button per variable column");
            Require(Equals(window.Background, window.FindResource("WindowBrush")), theme + " uses the NetOps window background");
            Require(textBoxes.All(box => Equals(box.Background, window.FindResource("ElevatedBrush"))), theme + " text boxes use the themed input background");
            Require(textBoxes.All(box => Equals(box.Foreground, window.FindResource("TextBrush"))), theme + " text boxes use readable themed text");
            Render(window, Path.Combine(outputDirectory, "ConfigurationGenerator-" + theme + ".png"));
        }
        var addColumnButton = Descendants<Button>(window).Single(button => string.Equals(button.Tag?.ToString(), "AddVariableColumnButton", StringComparison.Ordinal));
        addColumnButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        addColumnButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();
        var variableTextBoxes = Descendants<TextBox>(window).Where(box => string.Equals(box.Tag?.ToString(), "VariableDataTextBox", StringComparison.Ordinal)).ToList();
        var allCommaButtons = Descendants<Button>(window).Where(button => string.Equals(button.Tag?.ToString(), "ConvertCommaValuesButton", StringComparison.Ordinal)).ToList();
        Require(variableTextBoxes.Count == 3 && allCommaButtons.Count == 3, "every dynamically added variable column receives its own comma conversion button");
        variableTextBoxes[0].Text = "keep,this";
        variableTextBoxes[1].Text = "alpha, beta,gamma";
        variableTextBoxes[2].Text = "also,keep";
        allCommaButtons[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(variableTextBoxes[1].Text == string.Join(Environment.NewLine, "alpha", "beta", "gamma")
            && variableTextBoxes[0].Text == "keep,this" && variableTextBoxes[2].Text == "also,keep",
            "a variable column button converts only its corresponding data");
        window.Close();

        var taskbarIconVersion = typeof(MainWindow).Assembly.GetName().Version?.ToString(4) ?? "current";
        var taskbarIconFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetOps Workspace", "TaskbarIcons");
        foreach (var (tool, identity) in new (Window Tool, string Identity)[]
        {
            (new IpSubnetScannerWindow(), "NetOps.Workspace.IpScanner"),
            (new IpSubnetCalculatorWindow(), "NetOps.Workspace.SubnetCalculator"),
            (new PortScannerWindow(), "NetOps.Workspace.PortScanner"),
            (new SnmpCheckerWindow(), "NetOps.Workspace.SnmpChecker"),
            (new ConfigurationGeneratorWindow(), "NetOps.Workspace.ConfigurationGenerator"),
            (new TerminalServersWindow(), "NetOps.Workspace.TerminalServers"),
            (new SerialLauncherWindow(), "NetOps.Workspace.SerialLauncher"),
            (new RdpWorkspaceWindow(), "NetOps.Workspace.Rdp")
        })
        {
            Require(tool.Icon is DrawingImage drawingIcon && !drawingIcon.Drawing.Bounds.IsEmpty, tool.Title + " exposes its own taskbar icon");
            tool.Show();
            Require(tool.Icon is DrawingImage shownDrawingIcon && !shownDrawingIcon.Drawing.Bounds.IsEmpty,
                tool.Title + " keeps its dedicated icon after the window theme is applied");
            if (tool is RdpWorkspaceWindow)
                Require(tool.Owner == null && tool.ShowInTaskbar,
                    "NetOps RDP opens as an independent top-level taskbar window");
            var iconPath = Path.Combine(taskbarIconFolder, identity + "-" + taskbarIconVersion + ".ico");
            Require(File.Exists(iconPath) && new FileInfo(iconPath).Length > 22, tool.Title + " materializes a dedicated Shell taskbar icon");
            using (var shellIcon = new System.Drawing.Icon(iconPath))
                Require(shellIcon.Width > 0 && shellIcon.Height > 0, tool.Title + " taskbar ICO is valid and readable by Windows");
            tool.Close();
        }

        var independentOwner = new Window { ShowInTaskbar = false };
        independentOwner.Show();
        ModernMessageWindow.ShowMessage(independentOwner, "Tool status", "Completed");
        var statusMessage = application.Windows.OfType<ModernMessageWindow>()
            .Single(message => ReferenceEquals(message.Owner, independentOwner));
        Require(independentOwner.IsEnabled && statusMessage.IsVisible,
            "informational tool dialogs remain visible without disabling their tool or other NetOps windows");
        statusMessage.Close();
        independentOwner.Close();

        var sessions = new[]
        {
            new SessionNode { Name = "BVSI-FZ4DK5-CORE-1", Host = "10.20.30.41", Protocol = 1, FilePath = "device-1.ini" },
            new SessionNode { Name = "CmpB-C1", Host = "10.20.30.42", Protocol = 1, FilePath = "device-2.ini" },
            new SessionNode { Name = "CmpB-C2", Host = "10.20.30.43", Protocol = 1, FilePath = "device-3.ini" }
        };
        var softwareUpdate = new SoftwareUpdateWindow(sessions) { ShowInTaskbar = false };
        const string completedReleaseList = """
            9.4.1.0.GA                    (Backup Release)              (Signed Release)
            9.4.2.0.GA                    (Primary Release)             (Signed Release)
            """;
        var completedReleases = SoftwareReleaseCleanupPolicy.Parse(completedReleaseList);
        Require(completedReleases.Count == 2
            && completedReleases.Single(release => release.Name == "9.4.1.0.GA").IsBackup
            && completedReleases.Single(release => release.Name == "9.4.2.0.GA").IsPrimary,
            "software cleanup recognizes primary and backup releases");
        const string pendingReleaseList = """
            5420.9.5.0.0.B009.TRIALS      (Primary Release)             (Signed Release)
            5420.9.5.0.0int013            (Next Boot Release)           (Signed Release)
            """;
        Require(SoftwareReleaseCleanupPolicy.Parse(pendingReleaseList).Any(release => release.IsNextBoot),
            "software cleanup recognizes an unfinished Next Boot Release");
        Require(SoftwareReleaseCleanupPolicy.MaximumReleases("4220") == 2
            && SoftwareReleaseCleanupPolicy.MaximumReleases("5320") == 2
            && SoftwareReleaseCleanupPolicy.MaximumReleases("5420") == 2
            && SoftwareReleaseCleanupPolicy.MaximumReleases("5520") == 6,
            "software cleanup applies family-specific release limits");
        var currentVossMetadata = SoftwareImageMetadataReader.Read(@"C:\images\5420.9.5.0.0int013.voss");
        Require(currentVossMetadata.IsReadable
            && currentVossMetadata.Platform == "5420"
            && currentVossMetadata.Label == "9.5.0.0int013"
            && currentVossMetadata.DetectedFamilies.Contains("5420"),
            "software image metadata falls back to the current VOSS filename format");
        var currentVspMetadata = SoftwareImageMetadataReader.Read(@"C:\images\VOSS4900.9.5.0.0int013.tgz");
        Require(currentVspMetadata.IsReadable
            && currentVspMetadata.Platform == "4900"
            && currentVspMetadata.Label == "9.5.0.0int013"
            && currentVspMetadata.DetectedFamilies.Contains("VSP-4900"),
            "software image metadata recognizes the VSP filename format");
        var metadataProbePath = Environment.GetEnvironmentVariable("NETOPS_METADATA_TEST_IMAGE");
        if (File.Exists(metadataProbePath))
        {
            var archiveMetadata = SoftwareImageMetadataReader.Read(metadataProbePath);
            Require(archiveMetadata.IsReadable
                && archiveMetadata.Platform == "5320"
                && archiveMetadata.Label == "5320.9.5.0.0int013"
                && archiveMetadata.ReleaseStatus == "DEV"
                && archiveMetadata.SupportedModels.Contains("5320-16P-2MXT-2X-FabricEngine"),
                "software image metadata reads distribution.info from a real prefixed VOSS archive");
        }
        Require(softwareUpdate.Icon is DrawingImage softwareUpdateIcon && !softwareUpdateIcon.Drawing.Bounds.IsEmpty,
            "Software Update exposes its own taskbar icon");
        softwareUpdate.Show();
        var softwareUpdateIconPath = Path.Combine(taskbarIconFolder,
            "NetOps.Workspace.SoftwareUpdate-" + taskbarIconVersion + ".ico");
        Require(File.Exists(softwareUpdateIconPath) && new FileInfo(softwareUpdateIconPath).Length > 22,
            "Software Update materializes a dedicated Shell taskbar icon");
        softwareUpdate.Close();
        var request = new BulkDownloadRequest(Path.Combine(outputDirectory, "download-preview"), true, true, false, false, false, false, false);
        var download = new BulkDownloadProgressWindow(sessions, request, false) { ShowInTaskbar = false };
        download.Show();
        foreach (var theme in new[] { "Light", "Dark" })
        {
            palette.Source = new Uri(Path.Combine(AppContext.BaseDirectory, "Themes", theme + ".xaml"));
            download.UpdateLayout();
            Require(download.Devices.Count == 3, theme + " bulk download renders every selected device");
            Require(download.Devices.All(device => device.Activities.Count == 6), theme + " bulk download lists every planned action before transfer starts");
            Require(Descendants<ListBox>(download).Count() >= 2, theme + " bulk download renders device and file lists");
            Require(Equals(download.Background, download.FindResource("WindowBrush")), theme + " bulk download uses the NetOps window background");
            Render(download, Path.Combine(outputDirectory, "BulkDownloadProgress-" + theme + ".png"));
        }
        download.Close();
        var originalLanguage = LocalizationService.Language;
        foreach (var language in new[] { "en", "de", "fr", "es" })
        {
            LocalizationService.SetLanguage(language);
            Require(!LocalizationService.Format("BulkDownloadSummary", 3, 7, 16).Contains("BulkDownloadSummary"), language + " bulk download summary is localized");
            Require(LocalizationService.Text("Run in background") != null, language + " bulk download actions are localized");
        }
        LocalizationService.SetLanguage(originalLanguage);
        var deviceState = new BulkDownloadDeviceViewModel(sessions[0], request);
        deviceState.ActivateActivity("Preparing download");
        Require(deviceState.Activities[0].State == BulkDownloadActivityState.Active, "bulk download marks the current planned action as running");
        deviceState.ActivateActivity("Connecting via SFTP");
        Require(deviceState.Activities[0].State == BulkDownloadActivityState.Completed && deviceState.Activities[1].State == BulkDownloadActivityState.Active, "bulk download advances planned actions in order");
        deviceState.SetStage(BulkDownloadStage.Downloading);
        Require(deviceState.IsActive && deviceState.Progress > 0, "bulk download device exposes active progress before files are discovered");
        deviceState.SetStage(BulkDownloadStage.Completed);
        Require(!deviceState.IsActive && deviceState.Progress == 100, "bulk download device completes all workflow steps");

        foreach (var language in new[] { "en", "de", "fr", "es" })
        {
            LocalizationService.SetLanguage(language);
            var whatsNew = new WhatsNew32Window { ShowInTaskbar = false };
            whatsNew.Show();
            whatsNew.UpdateLayout();
            TextBlock WhatsNewText(string name) => whatsNew.FindName(name) as TextBlock
                ?? throw new InvalidOperationException("Missing What's New text element: " + name);
            var heading = WhatsNewText("Heading");
            var intro = WhatsNewText("Intro");
            Require(whatsNew.Title.Contains("3.2.3", StringComparison.Ordinal)
                && heading.Text.Contains("3.2.3", StringComparison.Ordinal)
                && !intro.Text.Contains("3.2.2", StringComparison.Ordinal),
                language + " What's New is limited to the current release");
            Require(!string.IsNullOrWhiteSpace(WhatsNewText("ToolWindowsTitle").Text)
                && !string.IsNullOrWhiteSpace(WhatsNewText("ToolIconsTitle").Text)
                && !string.IsNullOrWhiteSpace(WhatsNewText("TerminalTitle").Text),
                language + " What's New contains the 3.2.3 feature areas");
            Require(!string.Concat(heading.Text, intro.Text, WhatsNewText("ToolWindowsText").Text,
                    WhatsNewText("ToolIconsText").Text, WhatsNewText("TerminalText").Text).Contains('\uFFFD'),
                language + " What's New contains no replacement characters");
            Render(whatsNew, Path.Combine(outputDirectory, "WhatsNew-" + language + ".png"));
            whatsNew.Close();
        }
        LocalizationService.SetLanguage(originalLanguage);
        application.Shutdown();
    }

    private static void Render(Window window, string path)
    {
        var width = Math.Max(1, (int)Math.Ceiling(window.ActualWidth));
        var height = Math.Max(1, (int)Math.Ceiling(window.ActualHeight));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static bool IsDescendantOf(DependencyObject child, DependencyObject ancestor)
    {
        for (var current = child; current != null; current = VisualTreeHelper.GetParent(current))
            if (ReferenceEquals(current, ancestor)) return true;
        return false;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
        Console.WriteLine("PASS " + message);
    }
}
