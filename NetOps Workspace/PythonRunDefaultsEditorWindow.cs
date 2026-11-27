using NetOps.Workspace.Services;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace NetOps.Workspace
{
    internal sealed class PythonRunDefaultsEditorWindow : Window
    {
        sealed class Row
        {
            public string Name { get; set; } = "parameter";
            public string Label { get; set; } = "Parameter";
            public string Description { get; set; } = "";
            public string DefaultValue { get; set; } = "";
            public string SessionDefault { get; set; } = "";
            public bool Required { get; set; }
            public bool Secret { get; set; }
            public string GlobalSecret { get; set; } = "";
            public bool DynamicChoices { get; set; }
            public string Choices { get; set; } = "";
        }

        readonly PythonScriptManifest script;
        readonly ObservableCollection<Row> rows = new();
        readonly ObservableCollection<string> globalSecretNames = new();
        readonly DataGrid grid = new() { AutoGenerateColumns = false, CanUserAddRows = false, SelectionMode = DataGridSelectionMode.Single };

        internal PythonRunDefaultsEditorWindow(PythonScriptManifest script)
        {
            this.script = script; Title = "Configure Run Defaults — " + script.Name; Width = 1180; Height = 680; MinWidth = 900; MinHeight = 500; WindowStartupLocation = WindowStartupLocation.CenterOwner; PythonWindowIcon.Apply(this);
            Background = (Brush)Application.Current.FindResource("WindowBrush"); Foreground = (Brush)Application.Current.FindResource("TextBrush"); ThemeWindowManager.Prepare(this);
            globalSecretNames.Add("");
            foreach (var secretName in ScriptSecretRepository.Load().Select(item => item.Name)) globalSecretNames.Add(secretName);
            foreach (var parameter in script.Parameters)
            {
                if (!string.IsNullOrWhiteSpace(parameter.GlobalSecret) && !globalSecretNames.Contains(parameter.GlobalSecret, StringComparer.OrdinalIgnoreCase)) globalSecretNames.Add(parameter.GlobalSecret);
                rows.Add(new Row { Name = parameter.Name, Label = parameter.Label, Description = parameter.Description, DefaultValue = parameter.Secret ? "" : parameter.DefaultValue, SessionDefault = parameter.SessionDefault, Required = parameter.Required, Secret = parameter.Secret, GlobalSecret = parameter.GlobalSecret, DynamicChoices = parameter.DynamicChoices, Choices = string.Join(", ", parameter.Choices ?? new()) });
            }
            grid.ItemsSource = rows; ConfigureColumns(); Content = Build();
        }

        UIElement Build()
        {
            var root = new Grid { Margin = new Thickness(20) }; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 16) }; header.Children.Add(new TextBlock { Text = "Run defaults editor", FontSize = 26, FontWeight = FontWeights.SemiBold }); header.Children.Add(new TextBlock { Text = "Define the fields displayed before this script runs.", Foreground = Secondary(), Margin = new Thickness(0, 4, 0, 0) }); root.Children.Add(header);
            var card = new Border { Padding = new Thickness(12), CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1) }; card.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush"); card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush"); Grid.SetRow(card, 1); root.Children.Add(card);
            var body = new Grid(); body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); body.RowDefinitions.Add(new RowDefinition()); card.Child = body;
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) }; tools.Children.Add(Button("＋ Add field", Add)); tools.Children.Add(Button("Delete", Delete)); tools.Children.Add(Button("↑ Up", Up)); tools.Children.Add(Button("↓ Down", Down)); tools.Children.Add(new TextBlock { Text = "Global Secret references a name from the encrypted Global Secrets store.", Foreground = Secondary(), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) }); body.Children.Add(tools); Grid.SetRow(grid, 1); body.Children.Add(grid);
            var footer = new DockPanel { Margin = new Thickness(0, 16, 0, 0), LastChildFill = false }; Grid.SetRow(footer, 2); root.Children.Add(footer); var save = Button("Save configuration", Save); save.SetResourceReference(StyleProperty, "PrimaryButton"); footer.Children.Add(save); var cancel = Button("Cancel", (_, __) => Close()); DockPanel.SetDock(cancel, Dock.Right); footer.Children.Add(cancel); return root;
        }

        void ConfigureColumns()
        {
            grid.Columns.Add(TextColumn("NAME", nameof(Row.Name), 145));
            grid.Columns.Add(TextColumn("LABEL", nameof(Row.Label), 180));
            grid.Columns.Add(TextColumn("DESCRIPTION", nameof(Row.Description), new DataGridLength(1, DataGridLengthUnitType.Star)));
            grid.Columns.Add(TextColumn("DEFAULT", nameof(Row.DefaultValue), 150));
            grid.Columns.Add(new DataGridComboBoxColumn { Header = "SESSION DEFAULT", ItemsSource = new[] { "", "name", "host" }, SelectedItemBinding = new Binding(nameof(Row.SessionDefault)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 125 });
            grid.Columns.Add(new DataGridCheckBoxColumn { Header = "REQUIRED", Binding = new Binding(nameof(Row.Required)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 82 });
            grid.Columns.Add(new DataGridCheckBoxColumn { Header = "SECRET", Binding = new Binding(nameof(Row.Secret)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 70 });
            grid.Columns.Add(new DataGridComboBoxColumn { Header = "GLOBAL SECRET", ItemsSource = globalSecretNames, SelectedItemBinding = new Binding(nameof(Row.GlobalSecret)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 165 });
            grid.Columns.Add(new DataGridCheckBoxColumn { Header = "DYNAMIC", Binding = new Binding(nameof(Row.DynamicChoices)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 78 });
            grid.Columns.Add(TextColumn("CHOICES", nameof(Row.Choices), 190));
        }

        static DataGridTextColumn TextColumn(string header, string property, DataGridLength width) => new() { Header = header, Binding = new Binding(property) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = width };
        Brush Secondary() => (Brush)Application.Current.FindResource("SecondaryBrush");
        Button Button(string text, RoutedEventHandler handler) { var button = new Button { Content = text, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 8, 0) }; button.SetResourceReference(StyleProperty, "CommandButton"); button.Click += handler; return button; }
        void Add(object sender, RoutedEventArgs e) { var row = new Row(); var index = 1; while (rows.Any(item => item.Name == row.Name)) row.Name = "parameter_" + ++index; rows.Add(row); grid.SelectedItem = row; grid.ScrollIntoView(row); }
        void Delete(object sender, RoutedEventArgs e) { if (grid.SelectedItem is Row row) rows.Remove(row); }
        void Up(object sender, RoutedEventArgs e) { Move(-1); }
        void Down(object sender, RoutedEventArgs e) { Move(1); }
        void Move(int offset) { if (grid.SelectedItem is not Row row) return; var current = rows.IndexOf(row); var target = current + offset; if (target < 0 || target >= rows.Count) return; rows.Move(current, target); grid.SelectedItem = row; }
        void Save(object sender, RoutedEventArgs e)
        {
            grid.CommitEdit(DataGridEditingUnit.Cell, true); grid.CommitEdit(DataGridEditingUnit.Row, true);
            foreach (var row in rows)
            {
                row.Name = (row.Name ?? "").Trim(); row.Label = (row.Label ?? "").Trim();
                if (!Regex.IsMatch(row.Name, "^[A-Za-z_][A-Za-z0-9_]*$")) { ModernMessageWindow.ShowMessage(this, Title, "Invalid parameter name: " + row.Name + "\n\nUse letters, numbers and underscores; the first character cannot be a number.", ModernMessageKind.Warning); return; }
            }
            var duplicate = rows.GroupBy(row => row.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1);
            if (duplicate != null) { ModernMessageWindow.ShowMessage(this, Title, "Duplicate parameter name: " + duplicate.Key, ModernMessageKind.Warning); return; }
            script.Parameters = rows.Select(row => new PythonScriptParameter { Name = row.Name, Label = string.IsNullOrWhiteSpace(row.Label) ? row.Name : row.Label, Description = (row.Description ?? "").Trim(), DefaultValue = row.Secret ? "" : row.DefaultValue ?? "", SessionDefault = (row.SessionDefault ?? "").Trim().ToLowerInvariant(), Required = row.Required, Secret = row.Secret || !string.IsNullOrWhiteSpace(row.GlobalSecret), GlobalSecret = (row.GlobalSecret ?? "").Trim(), DynamicChoices = row.DynamicChoices, Choices = (row.Choices ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList() }).ToList();
            PythonScriptService.SaveManifest(script); DialogResult = true;
        }
    }
}
