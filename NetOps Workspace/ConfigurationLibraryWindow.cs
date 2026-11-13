using Microsoft.Win32;
using NetOps.Workspace.Services;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace NetOps.Workspace
{
    internal sealed class ConfigurationLibraryWindow : Window
    {
        private readonly string kind;
        private readonly Action<PlanningLibraryEntry> useEntry;
        private PlanningLibraryEntry draft;
        private readonly ObservableCollection<PlanningLibraryEntry> entries;
        private readonly ListBox list = new ListBox { MinWidth = 260 };
        private readonly TextBox name = new TextBox { Margin = new Thickness(0, 0, 0, 8) };
        private readonly TextBox category = new TextBox { Margin = new Thickness(0, 0, 0, 8) };
        private readonly TextBox content = new TextBox { AcceptsReturn = true, AcceptsTab = true, FontFamily = new System.Windows.Media.FontFamily("Consolas"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        private PlanningLibraryEntry selected;

        internal ConfigurationLibraryWindow(string kind, Action<PlanningLibraryEntry> useEntry = null, PlanningLibraryEntry draft = null)
        {
            this.kind = kind;
            this.useEntry = useEntry;
            entries = new ObservableCollection<PlanningLibraryEntry>(PlanningLibraryRepository.Load(kind));
            Title = kind == "Snippet" ? "Configuration Snippet Library" : "Generator Presets";
            Width = 980; Height = 690; MinWidth = 760; MinHeight = 520; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (System.Windows.Media.Brush)Application.Current.FindResource("WindowBrush"); Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("TextBrush");
            ThemeWindowManager.Prepare(this);
            list.ItemsSource = entries; list.DisplayMemberPath = "Name"; list.SelectionChanged += (_, __) => Select(list.SelectedItem as PlanningLibraryEntry);
            Content = Build();
            this.draft = draft;
            if (draft != null) { name.Text = draft.Name; category.Text = draft.Category; content.Text = draft.Content; }
            Loaded += (_, __) => { LocalizationService.Apply(this); if (draft == null && entries.Count > 0) list.SelectedIndex = 0; else if (draft != null) name.Focus(); };
        }

        private UIElement Build()
        {
            var root = new Grid { Margin = new Thickness(18) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            heading.Children.Add(new TextBlock { Text = Title, FontSize = 22, FontWeight = FontWeights.SemiBold });
            heading.Children.Add(new TextBlock { Text = kind == "Snippet" ? "Small reusable command blocks. Inserted at the current cursor position without replacing the template." : "Complete Generator states: command template, all variable data and output options.", Margin = new Thickness(0, 4, 0, 0), Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("SecondaryBrush") });
            root.Children.Add(heading);
            var body = new Grid(); Grid.SetRow(body, 1); body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) }); body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); body.ColumnDefinitions.Add(new ColumnDefinition()); root.Children.Add(body);
            var left = new DockPanel(); Grid.SetColumn(left, 0); body.Children.Add(left);
            var leftButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) }; DockPanel.SetDock(leftButtons, Dock.Bottom);
            leftButtons.Children.Add(Button("New", (_, __) => New())); leftButtons.Children.Add(Button("Import", Import)); leftButtons.Children.Add(Button("Delete", Delete)); left.Children.Add(leftButtons); left.Children.Add(list);
            var editor = new Grid(); Grid.SetColumn(editor, 2); body.Children.Add(editor); editor.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); editor.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); editor.RowDefinitions.Add(new RowDefinition());
            editor.Children.Add(Labeled(kind == "Snippet" ? "SNIPPET NAME" : "PRESET NAME", name)); Grid.SetRow(category, 1); editor.Children.Add(Labeled(kind == "Snippet" ? "CATEGORY" : "DEVICE FAMILY / PURPOSE", category, 1)); Grid.SetRow(content, 2); editor.Children.Add(content);
            var footer = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false }; Grid.SetRow(footer, 2); root.Children.Add(footer);
            var close = Button("Close", (_, __) => Close()); DockPanel.SetDock(close, Dock.Right); footer.Children.Add(close);
            var save = Button("Save", Save); save.Style = (Style)FindResource("PrimaryButton"); footer.Children.Add(save);
            footer.Children.Add(Button("Export", Export));
            footer.Children.Add(Button(useEntry != null ? (kind == "Snippet" ? "Insert at cursor" : "Load complete preset") : (kind == "Snippet" ? "Copy snippet" : "Open in Generator"), Use));
            return root;
        }

        private static FrameworkElement Labeled(string label, Control control, int row = 0)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) }; Grid.SetRow(panel, row);
            panel.Children.Add(new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) }); panel.Children.Add(control); return panel;
        }
        private Button Button(string text, RoutedEventHandler action) { var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 7, 12, 7) }; button.Click += action; return button; }
        private void Select(PlanningLibraryEntry entry) { selected = entry; draft = null; name.Text = entry?.Name ?? ""; category.Text = entry?.Category ?? ""; content.Text = entry?.Content ?? ""; }
        private void New() { list.SelectedItem = null; selected = null; draft = null; name.Text = ""; category.Text = ""; content.Text = ""; name.Focus(); }
        private void Save(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(name.Text)) { ModernMessageWindow.ShowMessage(this, Title, "Please enter a name.", ModernMessageKind.Warning); return; }
            if (selected == null) { selected = draft ?? new PlanningLibraryEntry { Kind = kind }; entries.Add(selected); draft = null; }
            selected.Name = name.Text.Trim(); selected.Category = category.Text.Trim(); selected.Content = content.Text ?? ""; selected.UpdatedUtc = DateTime.UtcNow;
            PlanningLibraryRepository.Save(kind, entries); list.Items.Refresh(); list.SelectedItem = selected;
        }
        private void Delete(object sender, RoutedEventArgs e) { if (selected == null) return; entries.Remove(selected); PlanningLibraryRepository.Save(kind, entries); New(); }
        private void Import(object sender, RoutedEventArgs e) { var dialog = new OpenFileDialog { Filter = "Configuration files (*.txt;*.cfg;*.conf)|*.txt;*.cfg;*.conf|All files (*.*)|*.*" }; if (dialog.ShowDialog(this) == true) { New(); name.Text = Path.GetFileNameWithoutExtension(dialog.FileName); category.Text = dialog.FileName; content.Text = File.ReadAllText(dialog.FileName); } }
        private void Export(object sender, RoutedEventArgs e) { var dialog = new SaveFileDialog { FileName = Safe(name.Text) + ".cfg", Filter = "Configuration file (*.cfg)|*.cfg|Text file (*.txt)|*.txt" }; if (dialog.ShowDialog(this) == true) File.WriteAllText(dialog.FileName, content.Text ?? "", new UTF8Encoding(false)); }
        private void Use(object sender, RoutedEventArgs e)
        {
            var entry = selected ?? new PlanningLibraryEntry { Kind = kind, Name = name.Text, Category = category.Text, Content = content.Text };
            entry.Content = content.Text ?? string.Empty;
            if (useEntry != null) { useEntry(entry); Close(); return; }
            if (kind == "Snippet") { if (!string.IsNullOrEmpty(entry.Content)) Clipboard.SetText(entry.Content); return; }
            var generator = new ConfigurationGeneratorWindow { Owner = this }; generator.ApplyTemplate(entry); generator.ShowDialog();
        }
        private static string Safe(string value) { foreach (var c in Path.GetInvalidFileNameChars()) value = value.Replace(c, '_'); return string.IsNullOrWhiteSpace(value) ? "configuration" : value.Trim(); }
    }
}
