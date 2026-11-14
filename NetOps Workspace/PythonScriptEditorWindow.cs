using NetOps.Workspace.Services;
using System;
using System.IO;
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
        private readonly TextBox editor = new TextBox
        {
            AcceptsReturn = true, AcceptsTab = true, FontFamily = new FontFamily("Consolas"), FontSize = 14,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            TextWrapping = TextWrapping.NoWrap, SpellCheck = { IsEnabled = false }
        };
        private readonly TextBlock position = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        private readonly Button saveButton;
        private string original = string.Empty;

        internal PythonScriptEditorWindow(PythonScriptManifest script)
        {
            this.script = script; Title = "Python Script Editor — " + script.Name; Width = 1050; Height = 760; MinWidth = 720; MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = (Brush)Application.Current.FindResource("WindowBrush"); Foreground = (Brush)Application.Current.FindResource("TextBrush"); ThemeWindowManager.Prepare(this);
            saveButton = Button("Save", (_, __) => Save()); saveButton.Style = (Style)FindResource("PrimaryButton"); Content = Build();
            Loaded += (_, __) => LoadScript(); editor.TextChanged += (_, __) => { UpdateDirty(); UpdatePosition(); }; editor.SelectionChanged += (_, __) => UpdatePosition(); Closing += OnClosing;
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (_, __) => Save())); InputBindings.Add(new KeyBinding(ApplicationCommands.Save, Key.S, ModifierKeys.Control));
        }

        private UIElement Build()
        {
            var root = new Grid { Margin = new Thickness(18) }; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            header.Children.Add(new TextBlock { Text = script.Name, FontSize = 22, FontWeight = FontWeights.SemiBold });
            header.Children.Add(new TextBlock { Text = script.ScriptFile, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.FindResource("SecondaryBrush") }); root.Children.Add(header);
            Grid.SetRow(editor, 1); root.Children.Add(editor);
            var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false }; Grid.SetRow(footer, 2); footer.Children.Add(saveButton); footer.Children.Add(position);
            var close = Button("Close", (_, __) => Close()); DockPanel.SetDock(close, Dock.Right); footer.Children.Add(close); root.Children.Add(footer); return root;
        }

        private Button Button(string text, RoutedEventHandler handler) { var button = new Button { Content = text, Padding = new Thickness(13, 7, 13, 7), Margin = new Thickness(0, 0, 8, 0) }; button.Click += handler; return button; }
        private void LoadScript() { original = File.ReadAllText(script.ScriptFile); editor.Text = original; editor.Focus(); editor.CaretIndex = 0; UpdateDirty(); }
        private void Save()
        {
            try { File.WriteAllText(script.ScriptFile, editor.Text, new UTF8Encoding(false)); original = editor.Text; UpdateDirty(); }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Script could not be saved", ex.Message, ModernMessageKind.Error); }
        }
        private void UpdateDirty() { var dirty = editor.Text != original; saveButton.IsEnabled = dirty; Title = "Python Script Editor" + (dirty ? " *" : "") + " — " + script.Name; }
        private void UpdatePosition() { var line = editor.GetLineIndexFromCharacterIndex(editor.CaretIndex); var start = line >= 0 ? editor.GetCharacterIndexFromLineIndex(line) : 0; position.Text = $"Line {line + 1}, Column {editor.CaretIndex - start + 1}   ·   Ctrl+S to save"; }
        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (editor.Text == original) return;
            if (ModernMessageWindow.Confirm(this, "Unsaved script changes", "Save the changes before closing the editor?", "Save and close")) Save();
            else if (!ModernMessageWindow.Confirm(this, "Discard script changes?", "Close the editor and discard all unsaved changes?", "Discard")) e.Cancel = true;
        }
    }
}
