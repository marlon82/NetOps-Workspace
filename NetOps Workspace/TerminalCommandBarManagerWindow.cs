using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NetOps.Workspace
{
    internal sealed class TerminalCommandBarManagerWindow : Window
    {
        readonly ObservableCollection<TerminalCommandBar> bars = new();
        readonly ListBox list = new(); readonly TextBox name = new(), patterns = new();
        TerminalCommandBar editing; bool changing;

        public TerminalCommandBarManagerWindow()
        {
            Title = "Manage terminal button bars"; Width = 760; Height = 480; MinWidth = 650; MinHeight = 420; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (Brush)Application.Current.FindResource("WindowBrush"); Foreground = (Brush)Application.Current.FindResource("TextBrush"); ThemeWindowManager.Prepare(this);
            foreach (var bar in TerminalCommandButtonStore.LoadBars()) bars.Add(bar);
            Content = Build(); list.ItemsSource = bars; list.SelectionChanged += SelectionChanged; list.SelectedIndex = 0;
        }

        UIElement Build()
        {
            var root = new Grid { Margin = new Thickness(22) }; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 18) }; heading.Children.Add(new TextBlock { Text = "Terminal button bars", FontSize = 27, FontWeight = FontWeights.SemiBold }); heading.Children.Add(new TextBlock { Text = "Create command sets and optionally select them automatically for matching devices.", Foreground = Secondary(), Margin = new Thickness(0, 4, 0, 0) }); root.Children.Add(heading);
            var content = new Grid(); content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) }); content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) }); content.ColumnDefinitions.Add(new ColumnDefinition()); Grid.SetRow(content, 1); root.Children.Add(content);
            list.DisplayMemberPath = nameof(TerminalCommandBar.Name); content.Children.Add(list);
            var editor = Card(); Grid.SetColumn(editor, 2); content.Children.Add(editor);
            var panel = new StackPanel(); editor.Child = panel;
            panel.Children.Add(Label("BUTTON BAR NAME")); name.Margin = new Thickness(0, 7, 0, 18); panel.Children.Add(name);
            panel.Children.Add(Label("AUTOMATIC DEVICE MATCH")); panel.Children.Add(new TextBlock { Text = "Optional comma-separated terms matched against the device type or session name. Example: FabricEngine, VOSS", Foreground = Secondary(), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 8) }); patterns.AcceptsReturn = true; patterns.Height = 82; patterns.TextWrapping = TextWrapping.Wrap; panel.Children.Add(patterns);
            panel.Children.Add(new TextBlock { Text = "Leave this field empty when the bar should only be selected manually. The first matching bar is used when the active terminal changes.", Foreground = Secondary(), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 9, 0, 0) });
            var footer = new DockPanel { Margin = new Thickness(0, 16, 0, 0) }; Grid.SetRow(footer, 2); root.Children.Add(footer);
            var left = new StackPanel { Orientation = Orientation.Horizontal }; left.Children.Add(Button("New", New)); left.Children.Add(Button("Delete", Delete)); left.Children.Add(Button("Save", Save)); footer.Children.Add(left);
            var close = Button("Close", Close); close.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(close, Dock.Right); footer.Children.Add(close); return root;
        }

        Border Card() { var value = new Border { Padding = new Thickness(18), CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1) }; value.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush"); value.SetResourceReference(Border.BorderBrushProperty, "BorderBrush"); return value; }
        TextBlock Label(string text) => new() { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold };
        Brush Secondary() => (Brush)Application.Current.FindResource("SecondaryBrush");
        Button Button(string text, RoutedEventHandler click) { var value = new Button { Content = text, Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 7, 0) }; value.SetResourceReference(StyleProperty, text == "Save" ? "PrimaryButton" : "CommandButton"); value.Click += click; return value; }
        void SelectionChanged(object sender, SelectionChangedEventArgs e) { if (changing) return; StoreFields(); editing = list.SelectedItem as TerminalCommandBar; LoadFields(); }
        void LoadFields() { changing = true; name.Text = editing?.Name ?? ""; patterns.Text = editing?.DevicePatterns ?? ""; changing = false; }
        void StoreFields() { if (editing == null) return; editing.Name = string.IsNullOrWhiteSpace(name.Text) ? "Button bar" : name.Text.Trim(); editing.DevicePatterns = patterns.Text?.Trim() ?? ""; list.Items.Refresh(); }
        void Persist() { StoreFields(); TerminalCommandButtonStore.SaveBars(bars); }
        void New(object sender, RoutedEventArgs e) { StoreFields(); var bar = new TerminalCommandBar { Name = "New button bar" }; bars.Add(bar); list.SelectedItem = bar; name.SelectAll(); name.Focus(); }
        void Delete(object sender, RoutedEventArgs e) { if (editing == null || bars.Count <= 1) return; if (!ModernMessageWindow.Confirm(this, "Delete button bar?", $"Delete '{editing.Name}' and its {editing.Buttons.Count} command button(s)?", "Delete", ModernMessageKind.Warning)) return; var index = list.SelectedIndex; bars.Remove(editing); editing = null; list.SelectedIndex = Math.Min(index, bars.Count - 1); }
        void Save(object sender, RoutedEventArgs e) { Persist(); }
        void Close(object sender, RoutedEventArgs e) { Persist(); DialogResult = true; }
    }
}
