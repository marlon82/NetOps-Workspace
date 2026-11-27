using Microsoft.Win32;
using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace NetOps.Workspace
{
    internal sealed class PythonScriptManagerWindow : Window
    {
        private readonly List<SessionNode> sessions;
        private readonly ObservableCollection<PythonScriptManifest> scripts = new();
        private readonly ListBox list = new ListBox { DisplayMemberPath = "DisplayName", MinWidth = 260, SelectionMode = SelectionMode.Extended };
        private readonly TextBox name = new TextBox(), version = new TextBox(), description = new TextBox { AcceptsReturn = true, Height = 90, TextWrapping = TextWrapping.Wrap };
        private readonly CheckBox multiple = new CheckBox { Content = "Allow multiple selected sessions", IsChecked = true }, credentials = new CheckBox { Content = "Request username and password access" }, automaticPreRun = new CheckBox { Content = "Run pre-run automatically when opening the Run dialog" };
        private readonly TextBlock runtime = new TextBlock { TextWrapping = TextWrapping.Wrap }, selection = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly ProgressBar progress = new ProgressBar { Height = 6, Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed };
        private PythonScriptManifest selected;
        private Button saveDetailsButton;
        private Button importButton, exampleButton, cloneButton, editButton, deleteButton, runButton;
        private bool selectingScript;
        private CancellationTokenSource installation;

        internal PythonScriptManagerWindow(IEnumerable<SessionNode> sessions)
        {
            this.sessions = (sessions ?? Array.Empty<SessionNode>()).Where(node => node != null && !node.IsFolder).Distinct().ToList();
            Title = "Python Script Manager"; Width = 1120; Height = 760; MinWidth = 860; MinHeight = 600; WindowStartupLocation = WindowStartupLocation.CenterOwner; PythonWindowIcon.Apply(this);
            Background = (Brush)Application.Current.FindResource("WindowBrush"); Foreground = (Brush)Application.Current.FindResource("TextBrush"); ThemeWindowManager.Prepare(this); Content = Build();
            progress.Style = (Style)Application.Current.FindResource("AccentProgressBar");
            list.ItemsSource = scripts; list.SelectionChanged += (_, __) => { Select(list.SelectedItem as PythonScriptManifest); UpdateSelectionActionState(); };
            list.ContextMenu = BuildLibraryContextMenu();
            list.PreviewMouseRightButtonDown += SelectRightClickedScript;
            list.PreviewKeyDown += (_, e) => { if (e.Key == Key.Delete) { Delete(list, new RoutedEventArgs()); e.Handled = true; } };
            name.TextChanged += DetailsChanged; version.TextChanged += DetailsChanged; description.TextChanged += DetailsChanged;
            multiple.Checked += DetailsChanged; multiple.Unchecked += DetailsChanged; credentials.Checked += DetailsChanged; credentials.Unchecked += DetailsChanged;
            automaticPreRun.Checked += DetailsChanged; automaticPreRun.Unchecked += DetailsChanged;
            Loaded += (_, __) => Reload(); Closed += (_, __) => installation?.Cancel();
        }

        private UIElement Build()
        {
            var root = new Grid { Margin = new Thickness(22) }; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var heading = new Grid { Margin = new Thickness(0, 0, 0, 18) }; heading.ColumnDefinitions.Add(new ColumnDefinition()); heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var title = new StackPanel(); title.Children.Add(new TextBlock { Text = "Python Script Manager", FontSize = 28, FontWeight = FontWeights.SemiBold }); title.Children.Add(new TextBlock { Text = "Build and run trusted automation with secure NetOps session context.", Foreground = Secondary(), Margin = new Thickness(0, 5, 0, 0) }); heading.Children.Add(title);
            var selectionBadge = new Button { Padding = new Thickness(12, 6, 12, 6), VerticalAlignment = VerticalAlignment.Center, Content = selection, ToolTip = "Show the sessions supplied to scripts" }; selectionBadge.SetResourceReference(System.Windows.Controls.Button.StyleProperty, "CommandButton"); selectionBadge.Click += ShowSuppliedSessions; Grid.SetColumn(selectionBadge, 1); heading.Children.Add(selectionBadge); root.Children.Add(heading);
            var body = new Grid(); Grid.SetRow(body, 1); body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) }); body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) }); body.ColumnDefinitions.Add(new ColumnDefinition()); root.Children.Add(body);

            var library = new Grid(); library.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); library.RowDefinitions.Add(new RowDefinition()); library.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            library.Children.Add(SectionHeader("SCRIPT LIBRARY", "Imported and generated Python automation")); list.Margin = new Thickness(0, 12, 0, 12); Grid.SetRow(list, 1); library.Children.Add(list);
            var libraryButtons = new UniformGrid { Columns = 2, Margin = new Thickness(0, 2, 0, 0) };
            var importButton = LibraryButton("＋  Import", Import); importButton.SetResourceReference(StyleProperty, "PrimaryButton"); libraryButtons.Children.Add(importButton);
            this.importButton = importButton;
            exampleButton = LibraryButton("Example", Example); libraryButtons.Children.Add(exampleButton);
            cloneButton = LibraryButton("Clone", Clone); libraryButtons.Children.Add(cloneButton);
            editButton = LibraryButton("View / Edit", EditScript); libraryButtons.Children.Add(editButton);
            deleteButton = LibraryButton("Delete", Delete); deleteButton.Foreground = new SolidColorBrush(Color.FromRgb(229, 91, 101)); libraryButtons.Children.Add(deleteButton);
            Grid.SetRow(libraryButtons, 2); library.Children.Add(libraryButtons); body.Children.Add(Card(library));

            var editor = new StackPanel(); editor.Children.Add(SectionHeader("SCRIPT DETAILS", "Identity, version, permissions and execution behavior"));
            var identity = new Grid { Margin = new Thickness(0, 14, 0, 0) }; identity.ColumnDefinitions.Add(new ColumnDefinition()); identity.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            var namePanel = new StackPanel { Margin = new Thickness(0, 0, 12, 0) }; namePanel.Children.Add(Label("SCRIPT NAME", false)); namePanel.Children.Add(name); identity.Children.Add(namePanel);
            var versionPanel = new StackPanel(); versionPanel.Children.Add(Label("VERSION", false)); versionPanel.Children.Add(version); Grid.SetColumn(versionPanel, 1); identity.Children.Add(versionPanel); editor.Children.Add(identity);
            editor.Children.Add(Label("DESCRIPTION")); editor.Children.Add(description);
            var permissions = new Border { Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(12), CornerRadius = new CornerRadius(8) }; permissions.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush"); var permissionStack = new StackPanel(); permissionStack.Children.Add(multiple); permissionStack.Children.Add(credentials); permissionStack.Children.Add(automaticPreRun); permissions.Child = permissionStack; editor.Children.Add(permissions);
            saveDetailsButton = Button("Save details", Save); saveDetailsButton.Style = (Style)FindResource("PrimaryButton"); saveDetailsButton.IsEnabled = false; saveDetailsButton.HorizontalAlignment = HorizontalAlignment.Left; saveDetailsButton.Margin = new Thickness(0, 12, 0, 0); editor.Children.Add(saveDetailsButton);
            var detailCard = Card(editor); Grid.SetColumn(detailCard, 2); body.Children.Add(detailCard);

            var runtimePanel = new StackPanel(); runtimePanel.Children.Add(SectionHeader("PYTHON RUNTIME", "Interpreter and secure shared values used for NetOps automation")); runtime.Margin = new Thickness(0, 12, 0, 8); runtimePanel.Children.Add(runtime); runtimePanel.Children.Add(progress); var runtimeButtons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) }; runtimeButtons.Children.Add(Button("Install Python Runtime", Install)); runtimeButtons.Children.Add(Button("Select python.exe", SelectPython)); runtimeButtons.Children.Add(Button("Global Secrets", OpenSecrets)); runtimeButtons.Children.Add(Button("Open scripts folder", OpenFolder)); runtimePanel.Children.Add(runtimeButtons);
            var runtimeCard = Card(runtimePanel); runtimeCard.Margin = new Thickness(0, 16, 0, 0); editor.Children.Add(runtimeCard);

            var footer = new DockPanel { Margin = new Thickness(0, 18, 0, 0), LastChildFill = false }; Grid.SetRow(footer, 2); root.Children.Add(footer); runButton = Button("▶  Run selected script", Run); runButton.Style = (Style)FindResource("PrimaryButton"); runButton.Padding = new Thickness(18, 9, 18, 9); footer.Children.Add(runButton); footer.Children.Add(Button("Help", Help)); var close = Button("Close", (_, __) => Close()); DockPanel.SetDock(close, Dock.Right); footer.Children.Add(close); return root;
        }
        private Brush Secondary() => (Brush)Application.Current.FindResource("SecondaryBrush");
        private ContextMenu BuildLibraryContextMenu()
        {
            var menu = new ContextMenu { MinWidth = 190 };
            menu.Items.Add(ContextAction("▶  Run script", Run, true));
            menu.Items.Add(ContextAction("View / Edit", EditScript, true));
            menu.Items.Add(ContextAction("Clone", Clone, true));
            menu.Items.Add(new Separator());
            menu.Items.Add(ContextAction("＋  Import scripts", Import));
            menu.Items.Add(ContextAction("Create example", Example));
            menu.Items.Add(new Separator());
            var delete = ContextAction("Delete", Delete, true);
            delete.Foreground = new SolidColorBrush(Color.FromRgb(229, 91, 101));
            menu.Items.Add(delete);
            menu.Opened += (_, __) =>
            {
                var multipleSelected = list.SelectedItems.Count > 1;
                foreach (var item in menu.Items.OfType<MenuItem>())
                    item.IsEnabled = !multipleSelected && (!(item.Tag is true) || selected != null);
                delete.IsEnabled = list.SelectedItems.Count > 0;
                delete.Header = list.SelectedItems.Count > 1 ? $"Delete selected ({list.SelectedItems.Count})" : "Delete";
            };
            return menu;
        }
        private static MenuItem ContextAction(string header, RoutedEventHandler handler, bool requiresSelection = false)
        {
            var item = new MenuItem { Header = header, Tag = requiresSelection };
            item.Click += handler;
            return item;
        }
        private void SelectRightClickedScript(object sender, MouseButtonEventArgs e)
        {
            DependencyObject current = e.OriginalSource as DependencyObject;
            while (current != null && current is not ListBoxItem)
                current = VisualTreeHelper.GetParent(current);
            if (current is ListBoxItem item)
            {
                item.IsSelected = true;
                item.Focus();
            }
        }
        private void UpdateSelectionActionState()
        {
            var count = list.SelectedItems.Count;
            var multipleSelected = count > 1;
            if (importButton != null) importButton.IsEnabled = !multipleSelected;
            if (exampleButton != null) exampleButton.IsEnabled = !multipleSelected;
            if (cloneButton != null) cloneButton.IsEnabled = count == 1;
            if (editButton != null) editButton.IsEnabled = count == 1;
            if (deleteButton != null) deleteButton.IsEnabled = count > 0;
            if (runButton != null) runButton.IsEnabled = count == 1;
            if (saveDetailsButton != null && multipleSelected) saveDetailsButton.IsEnabled = false;
        }
        private void ShowSuppliedSessions(object sender, RoutedEventArgs e)
        {
            if (sender is not Button anchor) return;
            var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom, MinWidth = 310, MaxHeight = 440 };
            var heading = new MenuItem { Header = sessions.Count == 0 ? "No sessions supplied" : $"Sessions supplied ({sessions.Count})", IsHitTestVisible = false, FontWeight = FontWeights.SemiBold };
            menu.Items.Add(heading);
            if (sessions.Count > 0) menu.Items.Add(new Separator());
            foreach (var session in sessions)
            {
                var row = new StackPanel { Margin = new Thickness(2, 3, 8, 3) };
                row.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(session.Name) ? session.Host : session.Name, FontWeight = FontWeights.SemiBold });
                row.Children.Add(new TextBlock { Text = session.Host ?? "", FontSize = 11, Foreground = Secondary() });
                menu.Items.Add(new MenuItem { Header = row, IsHitTestVisible = false });
            }
            menu.IsOpen = true;
        }
        private static TextBlock Label(string text, bool topMargin = true) => new TextBlock { Text = text, FontSize = 10, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, topMargin ? 14 : 0, 0, 5) };
        private Border Card(UIElement content) { var card = new Border { Padding = new Thickness(16), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = content }; card.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush"); card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush"); return card; }
        private StackPanel SectionHeader(string title, string subtitle) { var panel = new StackPanel(); panel.Children.Add(new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentBrush") }); panel.Children.Add(new TextBlock { Text = subtitle, FontSize = 12, Foreground = Secondary(), Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap }); return panel; }
        private Button Button(string text, RoutedEventHandler handler) { var b = new Button { Content = text, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 8, 6) }; b.SetResourceReference(StyleProperty, "CommandButton"); b.Click += handler; return b; }
        private Button LibraryButton(string text, RoutedEventHandler handler) { var button = Button(text, handler); button.Height = 38; button.Margin = new Thickness(0, 0, 8, 8); button.HorizontalContentAlignment = HorizontalAlignment.Center; return button; }
        private void Reload()
        {
            scripts.Clear(); foreach (var item in PythonScriptService.LoadScripts()) scripts.Add(item); if (scripts.Count > 0) list.SelectedIndex = 0;
            var python = PythonScriptService.ResolvePython(); runtime.Text = python == null ? "Not installed. Install the Python runtime or select an existing Python executable." : "Ready: " + python;
            selection.Text = sessions.Count == 0 ? "No Sessions-tree selection. Scripts can still be managed, but running requires at least one session." : $"Sessions supplied to scripts: {sessions.Count}";
            selection.Foreground = sessions.Count == 0 ? Brushes.Orange : (Brush)Application.Current.FindResource("AccentBrush");
        }
        private void Select(PythonScriptManifest item) { selectingScript = true; selected = item; name.Text = item?.Name ?? ""; version.Text = item?.Version ?? "1.0.0"; description.Text = item?.Description ?? ""; multiple.IsChecked = item?.SupportsMultipleSessions ?? true; credentials.IsChecked = item?.RequiresCredentials ?? false; automaticPreRun.IsEnabled = item?.PreRun != null; automaticPreRun.IsChecked = item?.PreRun?.RunAutomatically == true; selectingScript = false; UpdateSaveDetailsState(); }
        private void Save(object sender, RoutedEventArgs e) { if (selected == null) return; selected.Name = string.IsNullOrWhiteSpace(name.Text) ? Path.GetFileNameWithoutExtension(selected.ScriptFile) : name.Text.Trim(); selected.Version = NormalizeVersion(version.Text); selectingScript = true; version.Text = selected.Version; selectingScript = false; selected.Description = description.Text?.Trim() ?? ""; selected.SupportsMultipleSessions = multiple.IsChecked == true; selected.RequiresCredentials = credentials.IsChecked == true; if (selected.PreRun != null) selected.PreRun.RunAutomatically = automaticPreRun.IsChecked == true; PythonScriptService.SaveManifest(selected); list.Items.Refresh(); UpdateSaveDetailsState(); }
        private void DetailsChanged(object sender, RoutedEventArgs e) { if (!selectingScript) UpdateSaveDetailsState(); }
        private void UpdateSaveDetailsState()
        {
            if (saveDetailsButton == null) return;
            saveDetailsButton.IsEnabled = list.SelectedItems.Count == 1 && selected != null
                && (!string.Equals(name.Text?.Trim(), selected.Name, StringComparison.Ordinal)
                    || !string.Equals((version.Text ?? "").Trim(), selected.Version ?? "1.0.0", StringComparison.Ordinal)
                    || !string.Equals(description.Text?.Trim(), selected.Description ?? "", StringComparison.Ordinal)
                    || multiple.IsChecked == true != selected.SupportsMultipleSessions
                    || credentials.IsChecked == true != selected.RequiresCredentials
                    || selected.PreRun != null && automaticPreRun.IsChecked == true != selected.PreRun.RunAutomatically);
        }
        private void Import(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = "Python scripts (*.py)|*.py", Multiselect = true, Title = "Import Python scripts" };
            if (dialog.ShowDialog(this) != true) return;
            Directory.CreateDirectory(PythonScriptService.ScriptsFolder);
            string lastTarget = null;
            var importedTargets = new List<string>();
            foreach (var source in dialog.FileNames)
            {
                if (string.Equals(Path.GetFileName(source), "netops_site_engine.py", StringComparison.OrdinalIgnoreCase)) continue;
                var target = Unique(Path.Combine(PythonScriptService.ScriptsFolder, Path.GetFileName(source)));
                File.Copy(source, target); lastTarget = target; importedTargets.Add(target);
                var sourceManifest = Path.ChangeExtension(source, ".netops-script.json");
                if (File.Exists(sourceManifest)) File.Copy(sourceManifest, Path.ChangeExtension(target, ".netops-script.json"), true);
                var helper = Path.Combine(Path.GetDirectoryName(source), "netops_site_engine.py");
                if (File.Exists(helper)) File.Copy(helper, Path.Combine(PythonScriptService.ScriptsFolder, "netops_site_engine.py"), true);
            }
            Reload();
            foreach (var target in scripts.Where(item => importedTargets.Any(path => string.Equals(item.ScriptFile, path, StringComparison.OrdinalIgnoreCase))).ToList())
                EnsureUniqueImportedVersion(target);
            list.Items.Refresh();
            if (lastTarget != null) list.SelectedItem = scripts.FirstOrDefault(item => string.Equals(item.ScriptFile, lastTarget, StringComparison.OrdinalIgnoreCase));
        }

        private void EnsureUniqueImportedVersion(PythonScriptManifest imported)
        {
            var peers = scripts.Where(item => !ReferenceEquals(item, imported) && string.Equals(item.Name, imported.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            imported.Version = NormalizeVersion(imported.Version);
            while (peers.Any(item => string.Equals(NormalizeVersion(item.Version), imported.Version, StringComparison.OrdinalIgnoreCase)))
                imported.Version = IncrementPatch(imported.Version);
            PythonScriptService.SaveManifest(imported);
        }

        private static string NormalizeVersion(string value)
        {
            var text = (value ?? "").Trim().TrimStart('v', 'V');
            return Version.TryParse(text, out var parsed) ? $"{parsed.Major}.{parsed.Minor}.{Math.Max(0, parsed.Build)}" : "1.0.0";
        }

        private static string IncrementPatch(string value)
        {
            var parsed = Version.TryParse(NormalizeVersion(value), out var versionValue) ? versionValue : new Version(1, 0, 0);
            return $"{parsed.Major}.{parsed.Minor}.{Math.Max(0, parsed.Build) + 1}";
        }
        private void Example(object sender, RoutedEventArgs e)
        {
            try
            {
            Directory.CreateDirectory(PythonScriptService.ScriptsFolder); var file = Unique(Path.Combine(PythonScriptService.ScriptsFolder, "netops_complete_example.py"));
            const string code = """
import json
import sys
import threading
from pathlib import Path

from netops_cli import NetOpsCli, NetOpsCliError
from netops_tftp import NetOpsTftpServer, NetOpsTftpError


context = json.load(sys.stdin)
parameters = context.get("parameters", {})
sessions = context.get("sessions", [])


if context.get("phase") == "preRun":
    # Pre-run receives parameters and non-secret session metadata, but no
    # device credentials. It must print exactly one JSON response object.
    choices = [
        ("session", "Session data and global secret reference"),
        ("run", "CLI: run one command"),
        ("run_many", "CLI: run multiple commands"),
        ("interactive", "CLI: interactive command"),
        ("sftp_upload", "SFTP: upload file"),
        ("sftp_download", "SFTP: download file"),
        ("scp_upload", "SCP: upload file"),
        ("scp_download", "SCP: download file"),
        ("tftp", "TFTP: start temporary server"),
    ]
    print(json.dumps({
        "message": "Loaded all NetOps scripting examples.",
        "parameters": {
            "action": {
                "choices": [{"value": value, "label": label} for value, label in choices],
                "value": "session",
            }
        },
    }))
    raise SystemExit(0)


action = parameters.get("action", "session")
command = parameters.get("command", "show version").strip()
local_path = Path(parameters.get("local_path", "")).expanduser()
remote_path = parameters.get("remote_path", "/intflash/shared/netops-example.txt").strip()
global_secret = parameters.get("global_secret", "")
use_enable = parameters.get("enable", "Disable").lower() == "enable"


def progress(transferred, total, percent):
    print(f"Transfer: {percent}% ({transferred}/{total} bytes)", flush=True)


def show_session(session):
    # All currently supplied NetOps session fields. Use .get() so future API
    # additions remain backward compatible.
    fields = (
        "name", "host", "port", "protocol", "deviceType",
        "softwareVersion", "location", "connectionRoute",
        "connectionRouteName", "routedThroughRelay", "connectHost",
        "connectPort", "username",
    )
    print(f"\n--- {session.get('name')} ---")
    for field in fields:
        print(f"{field}: {session.get(field)}")
    print(f"password supplied: {bool(session.get('password'))}")
    # Never print the secret value. This verifies the manifest link only.
    print(f"global secret supplied: {bool(global_secret)}")


print(f"Context API: {context.get('apiVersion')} | Selected sessions: {len(sessions)}")

try:
    if action == "tftp":
        root = local_path if str(local_path) else Path.home() / "Downloads" / "NetOps-TFTP"
        root.mkdir(parents=True, exist_ok=True)
        completed = threading.Event()

        def tftp_event(event):
            print(f"TFTP {event['operation']}: {event['file']} {event['status']}", flush=True)
            if event["operation"] in ("upload", "download"):
                completed.set()

        # The with block calls start() and stop(). For manual lifetime control,
        # call server.start(), server.wait(timeout) and server.stop().
        with NetOpsTftpServer(
            root,
            host=parameters.get("tftp_host", "0.0.0.0"),
            port=int(parameters.get("tftp_port", "69")),
            allow_download=True,
            allow_upload=True,
            overwrite=True,
            on_event=tftp_event,
        ) as server:
            print(f"TFTP root: {root} | address: {server.address}")
            if not completed.wait(timeout=30):
                print("No TFTP transfer received during the 30-second example window.")
        raise SystemExit(0)

    for session in sessions:
        show_session(session)
        if action == "session":
            continue

        # NetOpsCli automatically uses connectHost/connectPort, including an
        # explicit, inherited or default NetOps Relay route.
        with NetOpsCli(session, connect_timeout=20, command_timeout=30) as cli:
            if use_enable:
                cli.enable(password=parameters.get("enable_password") or None)

            if action == "run":
                print(cli.run(command))
            elif action == "run_many":
                commands = [item.strip() for item in command.split(";") if item.strip()]
                for result in cli.run_many(commands, stop_on_error=True):
                    print(f"\n$ {result['command']}\n{result['output']}")
            elif action == "interactive":
                responses = [item for item in parameters.get("responses", "").split(";")]
                print(cli.run_interactive(command, responses, timeout=30))
            elif action == "sftp_upload":
                print(cli.upload(local_path, remote_path, progress=progress, create_directories=True))
            elif action == "sftp_download":
                print(cli.download(remote_path, local_path, progress=progress, create_directories=True))
            elif action == "scp_upload":
                print(cli.scp_upload(local_path, remote_path, progress=progress))
            elif action == "scp_download":
                print(cli.scp_download(remote_path, local_path, progress=progress, create_directories=True))
            else:
                raise ValueError(f"Unknown example action: {action}")
except (NetOpsCliError, NetOpsTftpError, ValueError, OSError) as error:
    print(f"Example failed: {error}", file=sys.stderr, flush=True)
    raise SystemExit(1)
""";
            File.WriteAllText(file, code, new UTF8Encoding(false));
            PythonScriptService.SaveManifest(new PythonScriptManifest
            {
                Name = "Complete NetOps scripting example", Description = "Reference for session data, global secrets, pre-run choices, CLI, interactive commands, SFTP, SCP and TFTP. Create the global secret NETOPS_EXAMPLE_SECRET before running.",
                ScriptFile = file, SupportsMultipleSessions = true, RequiresCredentials = true,
                PreRun = new PythonScriptPreRun { ButtonLabel = "Load example actions", Description = "Populates the action list through the script pre-run API." },
                Parameters = new List<PythonScriptParameter>
                {
                    new PythonScriptParameter { Name = "action", Label = "Example action", Description = "Click Load example actions first.", Required = true, DynamicChoices = true },
                    new PythonScriptParameter { Name = "command", Label = "CLI command(s)", Description = "For run_many, separate commands with semicolons.", DefaultValue = "show version" },
                    new PythonScriptParameter { Name = "responses", Label = "Interactive responses", Description = "Semicolon-separated prompt responses.", DefaultValue = "" },
                    new PythonScriptParameter { Name = "enable", Label = "Enter enable mode", DefaultValue = "Disable", Choices = new List<string> { "Disable", "Enable" } },
                    new PythonScriptParameter { Name = "enable_password", Label = "Enable password", Description = "Optional, entered securely for this run.", Secret = true },
                    new PythonScriptParameter { Name = "local_path", Label = "Local path / TFTP root", Description = "Source, destination or TFTP root depending on the selected action.", DefaultValue = @"C:\Temp\netops-example.txt" },
                    new PythonScriptParameter { Name = "remote_path", Label = "Remote path", DefaultValue = "/intflash/shared/netops-example.txt" },
                    new PythonScriptParameter { Name = "tftp_host", Label = "TFTP listen address", DefaultValue = "0.0.0.0" },
                    new PythonScriptParameter { Name = "tftp_port", Label = "TFTP UDP port", DefaultValue = "69" },
                    new PythonScriptParameter { Name = "global_secret", Label = "Example global secret", Description = "Resolved from Global Secrets and delivered through stdin. The example never prints its value.", Required = true, Secret = true, GlobalSecret = "NETOPS_EXAMPLE_SECRET" }
                }
            }); Reload(); list.SelectedItem = scripts.FirstOrDefault(item => string.Equals(item.ScriptFile, file, StringComparison.OrdinalIgnoreCase)); list.ScrollIntoView(list.SelectedItem);
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Example script could not be created", ex.Message, ModernMessageKind.Error); }
        }
        private void Clone(object sender, RoutedEventArgs e)
        {
            if (selected == null) { ModernMessageWindow.ShowMessage(this, Title, "Select a script first.", ModernMessageKind.Warning); return; }
            try
            {
                Directory.CreateDirectory(PythonScriptService.ScriptsFolder);
                var target = Unique(Path.Combine(PythonScriptService.ScriptsFolder, Path.GetFileNameWithoutExtension(selected.ScriptFile) + "-copy.py"));
                File.Copy(selected.ScriptFile, target);
                var clone = JsonConvert.DeserializeObject<PythonScriptManifest>(JsonConvert.SerializeObject(selected)) ?? new PythonScriptManifest();
                clone.ScriptFile = target;
                clone.Name = selected.Name + " (Copy)";
                clone.Version = NormalizeVersion(selected.Version);
                PythonScriptService.SaveManifest(clone);
                Reload();
                list.SelectedItem = scripts.FirstOrDefault(item => string.Equals(item.ScriptFile, target, StringComparison.OrdinalIgnoreCase));
                if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Python script could not be cloned", ex.Message, ModernMessageKind.Error); }
        }
        private void Delete(object sender, RoutedEventArgs e)
        {
            var selectedScripts = list.SelectedItems.OfType<PythonScriptManifest>().Distinct().ToList();
            if (selectedScripts.Count == 0 && selected != null) selectedScripts.Add(selected);
            if (selectedScripts.Count == 0) return;
            var message = selectedScripts.Count == 1
                ? "Delete " + selectedScripts[0].Name + " from the NetOps Scripts folder?"
                : "Delete the " + selectedScripts.Count + " selected Python scripts from the NetOps Scripts folder?\n\n" + string.Join("\n", selectedScripts.Select(item => "• " + item.DisplayName));
            if (!ModernMessageWindow.Confirm(this, selectedScripts.Count == 1 ? "Delete Python script" : "Delete Python scripts", message, "Delete")) return;
            try
            {
                foreach (var script in selectedScripts)
                {
                    File.Delete(script.ScriptFile);
                    var manifest = Path.ChangeExtension(script.ScriptFile, ".netops-script.json");
                    if (File.Exists(manifest)) File.Delete(manifest);
                }
                Reload();
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, Title, ex.Message, ModernMessageKind.Error); }
        }
        private void EditScript(object sender, RoutedEventArgs e) { if (selected == null) { ModernMessageWindow.ShowMessage(this, Title, "Select a script first.", ModernMessageKind.Warning); return; } var file = selected.ScriptFile; new PythonScriptEditorWindow(selected) { Owner = this }.ShowDialog(); Reload(); list.SelectedItem = scripts.FirstOrDefault(item => string.Equals(item.ScriptFile, file, StringComparison.OrdinalIgnoreCase)); }
        private async void Install(object sender, RoutedEventArgs e)
        {
            if (!ModernMessageWindow.Confirm(this, "Install Python Runtime", $"Download the official Python {PythonScriptService.RuntimeVersion} 64-bit embeddable runtime from python.org?\n\nIt is stored separately under the NetOps application data folder.", "Install")) return;
            installation = new CancellationTokenSource(); progress.Visibility = Visibility.Visible; progress.Value = 0;
            try { await PythonScriptService.InstallRuntimeAsync(new Progress<int>(value => progress.Value = value), installation.Token); var settings = AppSettings.Load(); settings.PythonExecutablePath = ""; settings.Save(); Reload(); ModernMessageWindow.ShowMessage(this, Title, "The Python Runtime was installed successfully.", ModernMessageKind.Information); }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Python runtime installation failed", ex.Message, ModernMessageKind.Error); }
            finally { installation.Dispose(); installation = null; progress.Visibility = Visibility.Collapsed; }
        }
        private void SelectPython(object sender, RoutedEventArgs e) { var dialog = new OpenFileDialog { Filter = "Python executable (python.exe)|python.exe|Executable files (*.exe)|*.exe" }; if (dialog.ShowDialog(this) != true) return; var settings = AppSettings.Load(); settings.PythonExecutablePath = dialog.FileName; settings.Save(); Reload(); }
        private void OpenFolder(object sender, RoutedEventArgs e) { Directory.CreateDirectory(PythonScriptService.ScriptsFolder); Process.Start(new ProcessStartInfo(PythonScriptService.ScriptsFolder) { UseShellExecute = true }); }
        private void OpenSecrets(object sender, RoutedEventArgs e) => new ScriptSecretsWindow { Owner = this }.ShowDialog();
        private void Run(object sender, RoutedEventArgs e) { if (selected == null) { ModernMessageWindow.ShowMessage(this, Title, "Select a script.", ModernMessageKind.Warning); return; } if (sessions.Count == 0) { ModernMessageWindow.ShowMessage(this, Title, "Select one or more sessions in the Sessions tree, then open Python Scripts from the context menu.", ModernMessageKind.Warning); return; } new PythonScriptRunWindow(selected, sessions) { Owner = this }.Show(); }
        private void Help(object sender, RoutedEventArgs e) => new PythonScriptHelpWindow { Owner = this }.ShowDialog();
        private static string Unique(string path) { var folder = Path.GetDirectoryName(path); var name = Path.GetFileNameWithoutExtension(path); var extension = Path.GetExtension(path); var result = path; var index = 2; while (File.Exists(result)) result = Path.Combine(folder, name + "-" + index++ + extension); return result; }
    }
}
