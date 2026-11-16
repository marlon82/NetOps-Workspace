using Microsoft.Win32;
using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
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
using System.Windows.Media;

namespace NetOps.Workspace
{
    internal sealed class PythonScriptManagerWindow : Window
    {
        private readonly List<SessionNode> sessions;
        private readonly ObservableCollection<PythonScriptManifest> scripts = new();
        private readonly ListBox list = new ListBox { DisplayMemberPath = "Name", MinWidth = 260 };
        private readonly TextBox name = new TextBox(), description = new TextBox { AcceptsReturn = true, Height = 90, TextWrapping = TextWrapping.Wrap };
        private readonly CheckBox multiple = new CheckBox { Content = "Allow multiple selected sessions", IsChecked = true }, credentials = new CheckBox { Content = "Request username and password access" };
        private readonly TextBlock runtime = new TextBlock { TextWrapping = TextWrapping.Wrap }, selection = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly ProgressBar progress = new ProgressBar { Height = 6, Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed };
        private PythonScriptManifest selected;
        private CancellationTokenSource installation;

        internal PythonScriptManagerWindow(IEnumerable<SessionNode> sessions)
        {
            this.sessions = (sessions ?? Array.Empty<SessionNode>()).Where(node => node != null && !node.IsFolder).Distinct().ToList();
            Title = "Python Script Manager"; Width = 1120; Height = 760; MinWidth = 860; MinHeight = 600; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (Brush)Application.Current.FindResource("WindowBrush"); Foreground = (Brush)Application.Current.FindResource("TextBrush"); ThemeWindowManager.Prepare(this); Content = Build();
            progress.Style = (Style)Application.Current.FindResource("AccentProgressBar");
            list.ItemsSource = scripts; list.SelectionChanged += (_, __) => Select(list.SelectedItem as PythonScriptManifest);
            Loaded += (_, __) => Reload(); Closed += (_, __) => installation?.Cancel();
        }

        private UIElement Build()
        {
            var root = new Grid { Margin = new Thickness(22) }; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var heading = new Grid { Margin = new Thickness(0, 0, 0, 18) }; heading.ColumnDefinitions.Add(new ColumnDefinition()); heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var title = new StackPanel(); title.Children.Add(new TextBlock { Text = "Python Script Manager", FontSize = 28, FontWeight = FontWeights.SemiBold }); title.Children.Add(new TextBlock { Text = "Build and run trusted automation with secure NetOps session context.", Foreground = Secondary(), Margin = new Thickness(0, 5, 0, 0) }); heading.Children.Add(title);
            var selectionBadge = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 6, 12, 6), VerticalAlignment = VerticalAlignment.Center }; selectionBadge.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush"); selectionBadge.SetResourceReference(Border.BorderBrushProperty, "BorderBrush"); selectionBadge.BorderThickness = new Thickness(1); selectionBadge.Child = selection; Grid.SetColumn(selectionBadge, 1); heading.Children.Add(selectionBadge); root.Children.Add(heading);
            var body = new Grid(); Grid.SetRow(body, 1); body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) }); body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) }); body.ColumnDefinitions.Add(new ColumnDefinition()); root.Children.Add(body);

            var library = new Grid(); library.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); library.RowDefinitions.Add(new RowDefinition()); library.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            library.Children.Add(SectionHeader("SCRIPT LIBRARY", "Imported and generated Python automation")); list.Margin = new Thickness(0, 12, 0, 12); Grid.SetRow(list, 1); library.Children.Add(list);
            var libraryButtons = new WrapPanel(); libraryButtons.Children.Add(Button("＋  Import", Import)); libraryButtons.Children.Add(Button("Example", Example)); libraryButtons.Children.Add(Button("View / Edit", EditScript)); libraryButtons.Children.Add(Button("Delete", Delete)); Grid.SetRow(libraryButtons, 2); library.Children.Add(libraryButtons); body.Children.Add(Card(library));

            var editor = new StackPanel(); editor.Children.Add(SectionHeader("SCRIPT DETAILS", "Identity, permissions and execution behavior")); editor.Children.Add(Label("SCRIPT NAME")); editor.Children.Add(name); editor.Children.Add(Label("DESCRIPTION")); editor.Children.Add(description);
            var permissions = new Border { Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(12), CornerRadius = new CornerRadius(8) }; permissions.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush"); var permissionStack = new StackPanel(); permissionStack.Children.Add(multiple); permissionStack.Children.Add(credentials); permissions.Child = permissionStack; editor.Children.Add(permissions);
            var save = Button("Save details", Save); save.HorizontalAlignment = HorizontalAlignment.Left; save.Margin = new Thickness(0, 12, 0, 0); editor.Children.Add(save);
            var detailCard = Card(editor); Grid.SetColumn(detailCard, 2); body.Children.Add(detailCard);

            var runtimePanel = new StackPanel(); runtimePanel.Children.Add(SectionHeader("PYTHON RUNTIME", "Interpreter used for NetOps automation")); runtime.Margin = new Thickness(0, 12, 0, 8); runtimePanel.Children.Add(runtime); runtimePanel.Children.Add(progress); var runtimeButtons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) }; runtimeButtons.Children.Add(Button("Install Python Runtime", Install)); runtimeButtons.Children.Add(Button("Select python.exe", SelectPython)); runtimeButtons.Children.Add(Button("Open scripts folder", OpenFolder)); runtimePanel.Children.Add(runtimeButtons);
            var runtimeCard = Card(runtimePanel); runtimeCard.Margin = new Thickness(0, 16, 0, 0); editor.Children.Add(runtimeCard);

            var footer = new DockPanel { Margin = new Thickness(0, 18, 0, 0), LastChildFill = false }; Grid.SetRow(footer, 2); root.Children.Add(footer); var run = Button("▶  Run selected script", Run); run.Style = (Style)FindResource("PrimaryButton"); run.Padding = new Thickness(18, 9, 18, 9); footer.Children.Add(run); footer.Children.Add(Button("Help", Help)); var close = Button("Close", (_, __) => Close()); DockPanel.SetDock(close, Dock.Right); footer.Children.Add(close); return root;
        }
        private Brush Secondary() => (Brush)Application.Current.FindResource("SecondaryBrush");
        private static TextBlock Label(string text) => new TextBlock { Text = text, FontSize = 10, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 5) };
        private Border Card(UIElement content) { var card = new Border { Padding = new Thickness(16), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = content }; card.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush"); card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush"); return card; }
        private StackPanel SectionHeader(string title, string subtitle) { var panel = new StackPanel(); panel.Children.Add(new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentBrush") }); panel.Children.Add(new TextBlock { Text = subtitle, FontSize = 12, Foreground = Secondary(), Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap }); return panel; }
        private Button Button(string text, RoutedEventHandler handler) { var b = new Button { Content = text, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 8, 6) }; b.SetResourceReference(StyleProperty, "CommandButton"); b.Click += handler; return b; }
        private void Reload()
        {
            scripts.Clear(); foreach (var item in PythonScriptService.LoadScripts()) scripts.Add(item); if (scripts.Count > 0) list.SelectedIndex = 0;
            var python = PythonScriptService.ResolvePython(); runtime.Text = python == null ? "Not installed. Install the Python runtime or select an existing Python executable." : "Ready: " + python;
            selection.Text = sessions.Count == 0 ? "No Sessions-tree selection. Scripts can still be managed, but running requires at least one session." : $"Sessions supplied to scripts: {sessions.Count}";
            selection.Foreground = sessions.Count == 0 ? Brushes.Orange : (Brush)Application.Current.FindResource("AccentBrush");
        }
        private void Select(PythonScriptManifest item) { selected = item; name.Text = item?.Name ?? ""; description.Text = item?.Description ?? ""; multiple.IsChecked = item?.SupportsMultipleSessions ?? true; credentials.IsChecked = item?.RequiresCredentials ?? false; }
        private void Save(object sender, RoutedEventArgs e) { if (selected == null) return; selected.Name = string.IsNullOrWhiteSpace(name.Text) ? Path.GetFileNameWithoutExtension(selected.ScriptFile) : name.Text.Trim(); selected.Description = description.Text?.Trim() ?? ""; selected.SupportsMultipleSessions = multiple.IsChecked == true; selected.RequiresCredentials = credentials.IsChecked == true; PythonScriptService.SaveManifest(selected); list.Items.Refresh(); }
        private void Import(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = "Python scripts (*.py)|*.py", Multiselect = true, Title = "Import Python scripts" };
            if (dialog.ShowDialog(this) != true) return;
            Directory.CreateDirectory(PythonScriptService.ScriptsFolder);
            string lastTarget = null;
            foreach (var source in dialog.FileNames)
            {
                if (string.Equals(Path.GetFileName(source), "netops_site_engine.py", StringComparison.OrdinalIgnoreCase)) continue;
                var target = Unique(Path.Combine(PythonScriptService.ScriptsFolder, Path.GetFileName(source)));
                File.Copy(source, target); lastTarget = target;
                var sourceManifest = Path.ChangeExtension(source, ".netops-script.json");
                if (File.Exists(sourceManifest)) File.Copy(sourceManifest, Path.ChangeExtension(target, ".netops-script.json"), true);
                var helper = Path.Combine(Path.GetDirectoryName(source), "netops_site_engine.py");
                if (File.Exists(helper)) File.Copy(helper, Path.Combine(PythonScriptService.ScriptsFolder, "netops_site_engine.py"), true);
            }
            Reload();
            if (lastTarget != null) list.SelectedItem = scripts.FirstOrDefault(item => string.Equals(item.ScriptFile, lastTarget, StringComparison.OrdinalIgnoreCase));
        }
        private void Example(object sender, RoutedEventArgs e)
        {
            try
            {
            Directory.CreateDirectory(PythonScriptService.ScriptsFolder); var file = Unique(Path.Combine(PythonScriptService.ScriptsFolder, "netops_cli_example.py"));
            const string code = """
import json
import sys

from netops_cli import NetOpsCli, NetOpsCliError


context = json.load(sys.stdin)
parameters = context.get("parameters", {})
sessions = context.get("sessions", [])
command = parameters.get("command", "show version").strip()
use_enable = parameters.get("enable", "Disable").lower() == "enable"

print(f"Context API: {context.get('apiVersion')} | Selected sessions: {len(sessions)}")

for session in sessions:
    # Session inventory and effective connection route supplied by NetOps.
    print(f"\n--- {session.get('name')} ---")
    print(f"Device: {session.get('host')}:{session.get('port')} ({session.get('protocol')})")
    print(f"Type/version: {session.get('deviceType')} | {session.get('softwareVersion')}")
    print(f"Location: {session.get('location')}")
    print(f"Route: {session.get('connectionRouteName')} | Relay active: {session.get('routedThroughRelay')}")

    if not command:
        print("No command configured; session data only.")
        continue

    try:
        # NetOpsCli automatically uses connectHost/connectPort and therefore
        # honors an explicit, inherited or default NetOps Relay route.
        with NetOpsCli(session, connect_timeout=20, command_timeout=30) as cli:
            if use_enable:
                cli.enable()
            output = cli.run(command)
            print(f"Command: {command}\n{output}", flush=True)

            # File transfer is available on the same routed connection:
            # cli.upload(r"C:\\Temp\\file.cfg", "/intflash/shared/file.cfg")
            # cli.download("/intflash/shared/file.cfg", r"C:\\Temp\\file.cfg")
            # For devices without SFTP: cli.scp_upload(...) / cli.scp_download(...)
    except (NetOpsCliError, ValueError) as error:
        print(f"{session.get('name')}: {error}", file=sys.stderr, flush=True)
        raise SystemExit(1)
""";
            File.WriteAllText(file, code, new UTF8Encoding(false));
            PythonScriptService.SaveManifest(new PythonScriptManifest
            {
                Name = "NetOps CLI and session data example", Description = "Shows all important session fields and optionally runs a read-only SSH command through the effective Connection Route.",
                ScriptFile = file, SupportsMultipleSessions = true, RequiresCredentials = true,
                Parameters = new List<PythonScriptParameter>
                {
                    new PythonScriptParameter { Name = "command", Label = "CLI command", Description = "Leave empty to display session data without sending a command.", DefaultValue = "show version" },
                    new PythonScriptParameter { Name = "enable", Label = "Enter enable mode", DefaultValue = "Disable", Choices = new List<string> { "Disable", "Enable" } }
                }
            }); Reload(); list.SelectedItem = scripts.FirstOrDefault(item => string.Equals(item.ScriptFile, file, StringComparison.OrdinalIgnoreCase)); list.ScrollIntoView(list.SelectedItem);
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Example script could not be created", ex.Message, ModernMessageKind.Error); }
        }
        private void Delete(object sender, RoutedEventArgs e) { if (selected == null || !ModernMessageWindow.Confirm(this, "Delete Python script", "Delete " + selected.Name + " from the NetOps Scripts folder?", "Delete")) return; try { File.Delete(selected.ScriptFile); var manifest = Path.ChangeExtension(selected.ScriptFile, ".netops-script.json"); if (File.Exists(manifest)) File.Delete(manifest); Reload(); } catch (Exception ex) { ModernMessageWindow.ShowMessage(this, Title, ex.Message, ModernMessageKind.Error); } }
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
        private void Run(object sender, RoutedEventArgs e) { if (selected == null) { ModernMessageWindow.ShowMessage(this, Title, "Select a script.", ModernMessageKind.Warning); return; } if (sessions.Count == 0) { ModernMessageWindow.ShowMessage(this, Title, "Select one or more sessions in the Sessions tree, then open Python Scripts from the context menu.", ModernMessageKind.Warning); return; } new PythonScriptRunWindow(selected, sessions) { Owner = this }.ShowDialog(); }
        private void Help(object sender, RoutedEventArgs e) => new PythonScriptHelpWindow { Owner = this }.ShowDialog();
        private static string Unique(string path) { var folder = Path.GetDirectoryName(path); var name = Path.GetFileNameWithoutExtension(path); var extension = Path.GetExtension(path); var result = path; var index = 2; while (File.Exists(result)) result = Path.Combine(folder, name + "-" + index++ + extension); return result; }
    }
}
