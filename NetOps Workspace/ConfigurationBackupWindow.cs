using Microsoft.Win32;
using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NetOps.Workspace
{
    internal sealed class ConfigurationBackupWindow : Window
    {
        private readonly List<SessionNode> sessions;
        private readonly ObservableCollection<PlanningLibraryEntry> snapshots;
        private readonly ComboBox devices = new ComboBox { DisplayMemberPath = "Name", MinWidth = 240 };
        private readonly TextBox command = new TextBox { MinWidth = 210, ToolTip = "Command sent after enable. You can edit it before capturing." };
        private readonly ListBox list = new ListBox { SelectionMode = SelectionMode.Extended, DisplayMemberPath = "Name", MinWidth = 300 };
        private readonly TextBox preview = new TextBox { IsReadOnly = true, AcceptsReturn = true, FontFamily = new FontFamily("Consolas"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly TextBlock status = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock selectionInfo = new TextBlock { Margin = new Thickness(0, 5, 0, 0), FontWeight = FontWeights.SemiBold };
        private readonly Button captureButton;
        private readonly Button captureAllButton;
        private CancellationTokenSource cancellation;

        internal ConfigurationBackupWindow(IEnumerable<SessionNode> sessions)
        {
            this.sessions = (sessions ?? Array.Empty<SessionNode>()).Where(node => node != null && !node.IsFolder && node.Protocol == 1).Distinct().ToList();
            snapshots = new ObservableCollection<PlanningLibraryEntry>(PlanningLibraryRepository.Load("Backup").OrderByDescending(item => item.UpdatedUtc));
            Title = "Configuration Backup"; Width = 1100; Height = 740; MinWidth = 820; MinHeight = 560; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (Brush)Application.Current.FindResource("WindowBrush"); Foreground = (Brush)Application.Current.FindResource("TextBrush"); ThemeWindowManager.Prepare(this);
            captureButton = Button("Capture selected device", CaptureSelected);
            captureAllButton = Button("Capture all selected sessions", CaptureAll);
            Content = Build(); devices.ItemsSource = this.sessions;
            devices.SelectionChanged += (_, __) => { if (devices.SelectedItem is SessionNode node) command.Text = ConfigurationBackupService.SuggestedCommand(node); };
            if (this.sessions.Count > 0) devices.SelectedIndex = 0;
            list.ItemsSource = snapshots; list.SelectionChanged += (_, __) => preview.Text = (list.SelectedItem as PlanningLibraryEntry)?.Content ?? string.Empty;
            Loaded += (_, __) => { if (snapshots.Count > 0) list.SelectedIndex = 0; UpdateState(); };
            Closed += (_, __) => cancellation?.Cancel();
        }

        private UIElement Build()
        {
            var root = new Grid { Margin = new Thickness(18) }; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 14) }; heading.Children.Add(new TextBlock { Text = "Configuration Backup", FontSize = 22, FontWeight = FontWeights.SemiBold }); heading.Children.Add(new TextBlock { Text = "Select SSH sessions in the Sessions tree, then open this tool to capture their running configurations.", Foreground = (Brush)Application.Current.FindResource("SecondaryBrush"), Margin = new Thickness(0, 4, 0, 0) }); heading.Children.Add(selectionInfo); root.Children.Add(heading);
            var capture = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) }; Grid.SetRow(capture, 1); capture.Children.Add(Label("SELECTED SESSION")); capture.Children.Add(devices); capture.Children.Add(Label("COMMAND TO SEND")); capture.Children.Add(command); capture.Children.Add(captureButton); capture.Children.Add(captureAllButton); root.Children.Add(capture);
            var body = new Grid(); Grid.SetRow(body, 2); body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) }); body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) }); body.ColumnDefinitions.Add(new ColumnDefinition()); root.Children.Add(body); body.Children.Add(list); Grid.SetColumn(preview, 2); body.Children.Add(preview);
            var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false }; Grid.SetRow(footer, 3); root.Children.Add(footer); footer.Children.Add(Button("Import file", Import)); footer.Children.Add(Button("Export", Export)); footer.Children.Add(Button("Compare two", Compare)); footer.Children.Add(Button("Delete", Delete)); footer.Children.Add(status); var close = Button("Close", (_, __) => Close()); DockPanel.SetDock(close, Dock.Right); footer.Children.Add(close); return root;
        }
        private static TextBlock Label(string text) => new TextBlock { Text = text, FontSize = 10, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 6, 0) };
        private Button Button(string text, RoutedEventHandler handler) { var b = new Button { Content = text, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(8, 0, 0, 0) }; b.Click += handler; return b; }
        private async void CaptureSelected(object sender, RoutedEventArgs e) { if (devices.SelectedItem is SessionNode node) await Capture(new[] { node }); }
        private async void CaptureAll(object sender, RoutedEventArgs e) { await Capture(sessions); }
        private async System.Threading.Tasks.Task Capture(IEnumerable<SessionNode> targets)
        {
            var items = targets.ToList(); if (items.Count == 0) { ModernMessageWindow.ShowMessage(this, Title, "Select at least one SSH session in the main window before opening Configuration Backup.", ModernMessageKind.Warning); return; }
            cancellation = new CancellationTokenSource(); captureButton.IsEnabled = false;
            try
            {
                var done = 0;
                foreach (var node in items)
                {
                    status.Text = $"Capturing {node.Name} ({done + 1}/{items.Count})...";
                    try
                    {
                        var requested = items.Count == 1 ? command.Text : ConfigurationBackupService.SuggestedCommand(node);
                        var output = await ConfigurationBackupService.CaptureAsync(node, requested, cancellation.Token);
                        var entry = new PlanningLibraryEntry { Kind = "Backup", Name = node.Name + "  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), Category = node.Host + " | " + requested, Content = output, UpdatedUtc = DateTime.UtcNow };
                        snapshots.Insert(0, entry);
                    }
                    catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Backup failed: " + node.Name, ex.Message, ModernMessageKind.Error); }
                    done++;
                }
                PlanningLibraryRepository.Save("Backup", snapshots); status.Text = $"Captured {done} device(s)."; if (snapshots.Count > 0) list.SelectedIndex = 0;
            }
            finally { cancellation.Dispose(); cancellation = null; UpdateState(); }
        }
        private void Import(object sender, RoutedEventArgs e) { var d = new OpenFileDialog { Filter = "Configuration files (*.cfg;*.conf;*.txt)|*.cfg;*.conf;*.txt|All files (*.*)|*.*" }; if (d.ShowDialog(this) != true) return; var entry = new PlanningLibraryEntry { Kind = "Backup", Name = Path.GetFileNameWithoutExtension(d.FileName) + "  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), Category = d.FileName, Content = File.ReadAllText(d.FileName), UpdatedUtc = DateTime.UtcNow }; snapshots.Insert(0, entry); PlanningLibraryRepository.Save("Backup", snapshots); list.SelectedItem = entry; }
        private void Export(object sender, RoutedEventArgs e) { if (list.SelectedItem is not PlanningLibraryEntry entry) return; var d = new SaveFileDialog { FileName = Safe(entry.Name) + ".cfg", Filter = "Configuration file (*.cfg)|*.cfg|Text file (*.txt)|*.txt" }; if (d.ShowDialog(this) == true) File.WriteAllText(d.FileName, entry.Content ?? string.Empty, new UTF8Encoding(false)); }
        private void Compare(object sender, RoutedEventArgs e) { var selected = list.SelectedItems.Cast<PlanningLibraryEntry>().Take(2).ToList(); if (selected.Count != 2) { ModernMessageWindow.ShowMessage(this, Title, "Select exactly two snapshots to compare.", ModernMessageKind.Information); return; } new ConfigurationCompareWindow(selected[1].Content, selected[0].Content) { Owner = this }.ShowDialog(); }
        private void Delete(object sender, RoutedEventArgs e) { foreach (var entry in list.SelectedItems.Cast<PlanningLibraryEntry>().ToList()) snapshots.Remove(entry); PlanningLibraryRepository.Save("Backup", snapshots); preview.Clear(); UpdateState(); }
        private void UpdateState()
        {
            var ready = sessions.Count > 0 && cancellation == null;
            captureButton.IsEnabled = ready; captureAllButton.IsEnabled = ready; devices.IsEnabled = sessions.Count > 0; command.IsEnabled = sessions.Count > 0;
            captureAllButton.Visibility = sessions.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            selectionInfo.Text = sessions.Count == 0
                ? "No SSH session selected — return to the Sessions tree, select a device, then open Configuration Backup from its context menu."
                : sessions.Count == 1 ? $"Selected in Sessions: {sessions[0].Name} ({sessions[0].Host})" : $"Selected in Sessions: {sessions.Count} SSH devices";
            selectionInfo.Foreground = sessions.Count == 0 ? Brushes.Orange : (Brush)Application.Current.FindResource("AccentBrush");
            status.Text = sessions.Count == 0 ? "Existing snapshots can still be viewed, imported and compared." : "Ready to capture.";
        }
        private static string Safe(string value) { foreach (var c in Path.GetInvalidFileNameChars()) value = value.Replace(c, '_'); return value; }
    }
}
