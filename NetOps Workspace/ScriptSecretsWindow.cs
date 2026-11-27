using NetOps.Workspace.Services;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NetOps.Workspace
{
    internal sealed class ScriptSecretsWindow : Window
    {
        private readonly ObservableCollection<ScriptSecret> secrets = new();
        private readonly ListBox list = new() { DisplayMemberPath = "Name", MinWidth = 250 };
        private readonly TextBox name = new() { Height = 40, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center };
        private readonly TextBox description = new() { Height = 40, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center };
        private readonly PasswordBox value = new() { Height = 40, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center };
        private readonly TextBlock state = new() { TextWrapping = TextWrapping.Wrap };
        private ScriptSecret selected;

        internal ScriptSecretsWindow()
        {
            Title = "Global Script Secrets"; Width = 850; Height = 560; MinWidth = 700; MinHeight = 460; WindowStartupLocation = WindowStartupLocation.CenterOwner; PythonWindowIcon.Apply(this);
            Background = (Brush)Application.Current.FindResource("WindowBrush"); Foreground = (Brush)Application.Current.FindResource("TextBrush"); ThemeWindowManager.Prepare(this);
            list.ItemsSource = secrets; list.SelectionChanged += (_, __) => Select(list.SelectedItem as ScriptSecret); Content = Build(); Loaded += (_, __) => Reload();
        }

        private UIElement Build()
        {
            var root = new Grid { Margin = new Thickness(22) }; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
            header.Children.Add(new TextBlock { Text = "Global Script Secrets", FontSize = 27, FontWeight = FontWeights.SemiBold });
            header.Children.Add(new TextBlock { Text = "Store tokens, passwords and API secrets once and reference them from trusted Python scripts.", Foreground = Secondary(), Margin = new Thickness(0, 4, 0, 0) }); root.Children.Add(header);
            var body = new Grid(); body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) }); body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) }); body.ColumnDefinitions.Add(new ColumnDefinition()); Grid.SetRow(body, 1); root.Children.Add(body);
            var left = new Grid(); left.RowDefinitions.Add(new RowDefinition()); left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); left.Children.Add(list);
            var leftButtons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) }; leftButtons.Children.Add(Button("New", New)); leftButtons.Children.Add(Button("Delete", Delete)); Grid.SetRow(leftButtons, 1); left.Children.Add(leftButtons); body.Children.Add(Card(left));
            var form = new StackPanel(); form.Children.Add(Label("SECRET NAME")); form.Children.Add(name); form.Children.Add(new TextBlock { Text = "Used by manifests, for example SYMBOLON_API_TOKEN.", Foreground = Secondary(), FontSize = 11, Margin = new Thickness(0, 4, 0, 4) }); form.Children.Add(Label("DESCRIPTION")); form.Children.Add(description); form.Children.Add(Label("SECRET VALUE")); form.Children.Add(value); form.Children.Add(new TextBlock { Text = "The value is encrypted with Windows DPAPI for the current user and is never written to a script manifest.", Foreground = Secondary(), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
            var save = Button("Save secret", Save); save.HorizontalAlignment = HorizontalAlignment.Left; save.Margin = new Thickness(0, 16, 0, 0); save.SetResourceReference(StyleProperty, "PrimaryButton"); form.Children.Add(save); state.Margin = new Thickness(0, 12, 0, 0); state.Foreground = Secondary(); form.Children.Add(state);
            var right = Card(form); Grid.SetColumn(right, 2); body.Children.Add(right);
            var footer = new DockPanel { Margin = new Thickness(0, 16, 0, 0) }; var close = Button("Close", (_, __) => Close()); DockPanel.SetDock(close, Dock.Right); footer.Children.Add(close); Grid.SetRow(footer, 2); root.Children.Add(footer); return root;
        }

        private void Reload() { secrets.Clear(); foreach (var item in ScriptSecretRepository.Load()) secrets.Add(item); if (secrets.Count > 0) list.SelectedIndex = 0; else New(null, null); }
        private void Select(ScriptSecret item) { selected = item; name.Text = item?.Name ?? ""; description.Text = item?.Description ?? ""; value.Password = item?.Value ?? ""; state.Text = item == null ? "Create a new global secret." : "Stored securely. The value is shown only as masked input."; }
        private void New(object sender, RoutedEventArgs e) { list.SelectedItem = null; Select(null); name.Focus(); }
        private void Save(object sender, RoutedEventArgs e)
        {
            try
            {
                var normalized = ScriptSecretRepository.NormalizeName(name.Text);
                var collision = secrets.FirstOrDefault(item => !ReferenceEquals(item, selected) && string.Equals(item.Name, normalized, StringComparison.OrdinalIgnoreCase));
                if (collision != null) throw new InvalidOperationException("A secret with this name already exists.");
                if (selected == null) { selected = new ScriptSecret(); secrets.Add(selected); }
                selected.Name = normalized; selected.Description = description.Text?.Trim() ?? ""; selected.Value = value.Password ?? ""; ScriptSecretRepository.Save(secrets); list.Items.Refresh(); list.SelectedItem = selected; state.Text = "Secret saved.";
            }
            catch (Exception error) { ModernMessageWindow.ShowMessage(this, Title, error.Message, ModernMessageKind.Error); }
        }
        private void Delete(object sender, RoutedEventArgs e) { if (selected == null || !ModernMessageWindow.Confirm(this, "Delete global secret", "Delete " + selected.Name + "? Scripts referencing it will no longer run until another value is configured.", "Delete")) return; secrets.Remove(selected); ScriptSecretRepository.Save(secrets); if (secrets.Count > 0) list.SelectedIndex = 0; else New(null, null); }
        private Brush Secondary() => (Brush)Application.Current.FindResource("SecondaryBrush");
        private static TextBlock Label(string text) => new() { Text = text, FontSize = 10, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 5) };
        private Border Card(UIElement content) { var card = new Border { Padding = new Thickness(15), CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1), Child = content }; card.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush"); card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush"); return card; }
        private Button Button(string text, RoutedEventHandler handler) { var button = new Button { Content = text, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 8, 0) }; button.SetResourceReference(StyleProperty, "CommandButton"); button.Click += handler; return button; }
    }
}
