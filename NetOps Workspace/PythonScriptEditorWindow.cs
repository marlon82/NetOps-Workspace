using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Highlighting;
using NetOps.Workspace.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NetOps.Workspace
{
    internal sealed class PythonScriptEditorWindow : Window
    {
        private readonly PythonScriptManifest script;
        private readonly TextEditor editor = new TextEditor { FontFamily = new FontFamily("Consolas"), FontSize = 14, ShowLineNumbers = true, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly Dictionary<PythonScriptParameter, Control> parameterControls = new();
        private readonly Dictionary<PythonScriptParameter, string> originalDefaults = new();
        private readonly TextBlock position = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        private readonly TabItem runDefaultsTab = new TabItem { Header = "Run defaults" };
        private readonly Border searchBar = new Border { Visibility = Visibility.Collapsed, Padding = new Thickness(8), BorderThickness = new Thickness(0, 0, 0, 1) };
        private readonly TextBox searchText = new TextBox { Width = 220, Height = 30, VerticalContentAlignment = VerticalAlignment.Center };
        private readonly TextBlock replaceLabel = new TextBlock { Text = "Replace", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0), Visibility = Visibility.Collapsed };
        private readonly TextBox replaceText = new TextBox { Width = 220, Height = 30, VerticalContentAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        private readonly CheckBox matchCase = new CheckBox { Content = "Match case", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
        private readonly StackPanel replaceActions = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
        private readonly Button saveButton; private string original = string.Empty;

        internal PythonScriptEditorWindow(PythonScriptManifest script)
        {
            this.script = script; Title = "Python Script Editor — " + script.Name; Width = 1080; Height = 780; MinWidth = 760; MinHeight = 520; WindowStartupLocation = WindowStartupLocation.CenterOwner; PythonWindowIcon.Apply(this);
            Background = (Brush)Application.Current.FindResource("WindowBrush"); Foreground = (Brush)Application.Current.FindResource("TextBrush"); ThemeWindowManager.Prepare(this);
            editor.SyntaxHighlighting = null; editor.TextArea.TextView.LineTransformers.Add(new PythonSyntaxColorizer()); editor.Background = Application.Current.TryFindResource("ElevatedBrush") as Brush ?? Brushes.White; editor.Foreground = Application.Current.TryFindResource("TextBrush") as Brush ?? Brushes.Black;
            saveButton = Button("Save", (_, __) => Save()); saveButton.Style = (Style)FindResource("PrimaryButton"); Content = Build();
            Loaded += (_, __) => LoadContent(); editor.TextChanged += (_, __) => UpdateDirty(); editor.TextArea.Caret.PositionChanged += (_, __) => UpdatePosition(); Closing += OnClosing;
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (_, __) => Save())); InputBindings.Add(new KeyBinding(ApplicationCommands.Save, Key.S, ModifierKeys.Control));
            PreviewKeyDown += EditorWindow_PreviewKeyDown;
        }

        private UIElement Build()
        {
            var root = new Grid { Margin = new Thickness(18) }; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) }; header.Children.Add(new TextBlock { Text = script.Name, FontSize = 22, FontWeight = FontWeights.SemiBold }); header.Children.Add(new TextBlock { Text = script.ScriptFile, TextWrapping = TextWrapping.Wrap, Foreground = Secondary() }); root.Children.Add(header);
            var tabs = new TabControl(); Grid.SetRow(tabs, 1); root.Children.Add(tabs); tabs.Items.Add(new TabItem { Header = "Python code", Content = BuildCodeEditor() }); runDefaultsTab.Content = BuildParameters(); tabs.Items.Add(runDefaultsTab);
            var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false }; Grid.SetRow(footer, 2); footer.Children.Add(saveButton); footer.Children.Add(position); var close = Button("Close", (_, __) => Close()); DockPanel.SetDock(close, Dock.Right); footer.Children.Add(close); root.Children.Add(footer); return root;
        }

        private UIElement BuildCodeEditor()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition());
            searchBar.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            searchBar.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            var tools = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            tools.Children.Add(new TextBlock { Text = "Find", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            tools.Children.Add(searchText);
            tools.Children.Add(replaceLabel);
            tools.Children.Add(replaceText);
            tools.Children.Add(matchCase);
            tools.Children.Add(Button("Previous", (_, __) => Find(false)));
            tools.Children.Add(Button("Next", (_, __) => Find(true)));
            replaceActions.Children.Add(Button("Replace", (_, __) => ReplaceCurrent()));
            replaceActions.Children.Add(Button("Replace all", (_, __) => ReplaceAll()));
            tools.Children.Add(replaceActions);
            tools.Children.Add(Button("Close", (_, __) => HideSearch()));
            searchText.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Find(!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); e.Handled = true; } };
            replaceText.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ReplaceCurrent(); e.Handled = true; } };
            searchBar.Child = tools; grid.Children.Add(searchBar);
            Grid.SetRow(editor, 1); grid.Children.Add(editor);
            return grid;
        }

        private void EditorWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F) { ShowSearch(false); e.Handled = true; }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.H) { ShowSearch(true); e.Handled = true; }
            else if (e.Key == Key.F3) { Find(!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); e.Handled = true; }
            else if (e.Key == Key.Escape && searchBar.Visibility == Visibility.Visible) { HideSearch(); e.Handled = true; }
        }

        private void ShowSearch(bool showReplace)
        {
            searchBar.Visibility = Visibility.Visible;
            replaceLabel.Visibility = showReplace ? Visibility.Visible : Visibility.Collapsed;
            replaceText.Visibility = showReplace ? Visibility.Visible : Visibility.Collapsed;
            replaceActions.Visibility = showReplace ? Visibility.Visible : Visibility.Collapsed;
            if (!string.IsNullOrEmpty(editor.SelectedText)) searchText.Text = editor.SelectedText;
            searchText.Focus(); searchText.SelectAll();
        }

        private void HideSearch() { searchBar.Visibility = Visibility.Collapsed; editor.Focus(); }

        private StringComparison SearchComparison => matchCase.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        private bool Find(bool forward)
        {
            var needle = searchText.Text;
            if (string.IsNullOrEmpty(needle)) return false;
            var text = editor.Text;
            var index = forward
                ? text.IndexOf(needle, Math.Min(editor.SelectionStart + editor.SelectionLength, text.Length), SearchComparison)
                : text.LastIndexOf(needle, Math.Max(0, editor.SelectionStart - 1), SearchComparison);
            if (index < 0) index = forward ? text.IndexOf(needle, SearchComparison) : text.LastIndexOf(needle, SearchComparison);
            if (index < 0) return false;
            editor.Select(index, needle.Length); editor.TextArea.Caret.Offset = index + needle.Length; editor.ScrollToLine(editor.Document.GetLineByOffset(index).LineNumber); editor.Focus();
            return true;
        }

        private void ReplaceCurrent()
        {
            var needle = searchText.Text;
            if (string.IsNullOrEmpty(needle)) return;
            if (!string.Equals(editor.SelectedText, needle, SearchComparison) && !Find(true)) return;
            var start = editor.SelectionStart;
            editor.Document.Replace(start, editor.SelectionLength, replaceText.Text ?? string.Empty);
            editor.Select(start, (replaceText.Text ?? string.Empty).Length);
            Find(true);
        }

        private void ReplaceAll()
        {
            var needle = searchText.Text;
            if (string.IsNullOrEmpty(needle)) return;
            var offsets = new List<int>();
            for (var offset = 0; offset <= editor.Text.Length - needle.Length;)
            {
                var found = editor.Text.IndexOf(needle, offset, SearchComparison);
                if (found < 0) break;
                offsets.Add(found); offset = found + needle.Length;
            }
            for (var index = offsets.Count - 1; index >= 0; index--) editor.Document.Replace(offsets[index], needle.Length, replaceText.Text ?? string.Empty);
            position.Text = offsets.Count + " occurrence(s) replaced   ·   Ctrl+S to save";
        }

        private UIElement BuildParameters()
        {
            var panel = new StackPanel { Margin = new Thickness(14) };
            panel.Children.Add(new TextBlock { Text = "Default values shown in the Run dialog", FontSize = 18, FontWeight = FontWeights.SemiBold });
            panel.Children.Add(new TextBlock { Text = "These values come from the script manifest, not from constants inside the Python file.", Foreground = Secondary(), Margin = new Thickness(0, 3, 0, 18) });
            var configure = Button("Configure fields…", ConfigureDefaults); configure.HorizontalAlignment = HorizontalAlignment.Left; configure.Margin = new Thickness(0, 0, 0, 16); panel.Children.Add(configure);
            if (script.Parameters.Count == 0) panel.Children.Add(new TextBlock { Text = "This script defines no Run parameters.", Foreground = Secondary() });
            foreach (var parameter in script.Parameters)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 12) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                label.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(parameter.Label) ? parameter.Name : parameter.Label, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                if (!string.IsNullOrWhiteSpace(parameter.Description)) label.Children.Add(new TextBlock { Text = parameter.Description, Foreground = Secondary(), TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 3, 0, 0) });
                row.Children.Add(label);
                if (parameter.Secret)
                {
                    var secret = new Border { Height = 40, Padding = new Thickness(12, 0, 12, 0), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
                    secret.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush"); secret.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
                    secret.Child = new TextBlock { Text = string.IsNullOrWhiteSpace(parameter.GlobalSecret) ? "Entered securely for each run · not stored" : "Global secret: " + parameter.GlobalSecret, Foreground = Secondary(), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                    Grid.SetColumn(secret, 2); row.Children.Add(secret); panel.Children.Add(row); continue;
                }
                Control control;
                if (parameter.Choices?.Count > 0)
                {
                    var combo = new ComboBox { ItemsSource = parameter.Choices, SelectedItem = parameter.Choices.Contains(parameter.DefaultValue) ? parameter.DefaultValue : parameter.Choices.FirstOrDefault(), Height = 40, Padding = new Thickness(10, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
                    combo.SelectionChanged += (_, __) => UpdateDirty(); control = combo;
                }
                else { var text = new TextBox { Text = parameter.DefaultValue ?? "", Height = 40, Padding = new Thickness(10, 0, 10, 0), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center }; text.TextChanged += (_, __) => UpdateDirty(); control = text; }
                parameterControls[parameter] = control; Grid.SetColumn(control, 2); row.Children.Add(control); panel.Children.Add(row);
            }
            return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        private Brush Secondary() => (Brush)Application.Current.FindResource("SecondaryBrush");
        private Button Button(string text, RoutedEventHandler handler) { var button = new Button { Content = text, Padding = new Thickness(13, 7, 13, 7), Margin = new Thickness(0, 0, 8, 0) }; button.Click += handler; return button; }
        private void ConfigureDefaults(object sender, RoutedEventArgs e) { if (new PythonRunDefaultsEditorWindow(script) { Owner = this }.ShowDialog() == true) { parameterControls.Clear(); originalDefaults.Clear(); runDefaultsTab.Content = BuildParameters(); foreach (var parameter in script.Parameters) originalDefaults[parameter] = parameter.DefaultValue ?? ""; UpdateDirty(); } }
        private void LoadContent() { original = File.ReadAllText(script.ScriptFile); editor.Text = original; foreach (var parameter in script.Parameters) originalDefaults[parameter] = parameter.DefaultValue ?? ""; editor.Focus(); editor.CaretOffset = 0; UpdateDirty(); UpdatePosition(); }
        private bool Save()
        {
            try { File.WriteAllText(script.ScriptFile, editor.Text, new UTF8Encoding(false)); foreach (var item in parameterControls) item.Key.DefaultValue = Value(item.Value); PythonScriptService.SaveManifest(script); original = editor.Text; foreach (var parameter in script.Parameters) originalDefaults[parameter] = parameter.DefaultValue ?? ""; UpdateDirty(); return true; }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Script could not be saved", ex.Message, ModernMessageKind.Error); return false; }
        }
        private static string Value(Control control) => control switch { ComboBox combo => combo.SelectedItem?.ToString() ?? "", TextBox text => text.Text, _ => "" };
        private bool IsDirty() => editor.Text != original || parameterControls.Any(item => Value(item.Value) != (originalDefaults.TryGetValue(item.Key, out var value) ? value : item.Key.DefaultValue ?? ""));
        private void UpdateDirty() { var dirty = IsDirty(); saveButton.IsEnabled = dirty; Title = "Python Script Editor" + (dirty ? " *" : "") + " — " + script.Name; }
        private void UpdatePosition() { position.Text = $"Line {editor.TextArea.Caret.Line}, Column {editor.TextArea.Caret.Column}   ·   Ctrl+S to save"; }
        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e) { if (!IsDirty()) return; if (ModernMessageWindow.Confirm(this, "Unsaved script changes", "Save code and Run defaults before closing?", "Save and close")) e.Cancel = !Save(); else if (!ModernMessageWindow.Confirm(this, "Discard script changes?", "Close the editor and discard all unsaved changes?", "Discard")) e.Cancel = true; }
    }
}
