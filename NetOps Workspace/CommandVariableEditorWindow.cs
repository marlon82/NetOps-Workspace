using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace ACLISessionManager.Wpf
{
    internal sealed class CommandRunnerTemplateDocument
    {
        public int Version { get; set; } = 1;
        public string Name { get; set; }
        public string Commands { get; set; }
        public bool UseVariables { get; set; } = true;
        public List<CommandRunnerVariableDefinition> Variables { get; set; } = new();
        public Dictionary<string, Dictionary<string, string>> DeviceValues { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    internal sealed class CommandRunnerVariableDefinition
    {
        public string Name { get; set; }
        public string Scope { get; set; } = "Per device";
        public string DefaultValue { get; set; } = string.Empty;
        public bool Required { get; set; } = true;

        public CommandRunnerVariableDefinition Clone() => new()
        {
            Name = Name,
            Scope = Scope,
            DefaultValue = DefaultValue,
            Required = Required
        };
    }

    internal sealed class CommandRunnerVariableAssignment
    {
        public string Variable { get; set; }
        public string Device { get; set; }
        public string DeviceKey { get; set; }
        public string Value { get; set; }
    }

    internal static class CommandVariableResolver
    {
        internal static readonly Regex PlaceholderRegex = new(@"\{\{\s*([A-Za-z_][A-Za-z0-9_.-]*)\s*\}\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        internal static readonly HashSet<string> BuiltInNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "device.name", "device.ip", "device.type", "device.location", "folder.name"
        };

        public static string[] Resolve(string commands, CommandRunnerDevice device,
            IEnumerable<CommandRunnerVariableDefinition> definitions,
            IReadOnlyDictionary<string, Dictionary<string, string>> deviceValues,
            bool enabled, out List<string> missing)
        {
            var missingValues = new List<string>();
            missing = missingValues;
            var source = (commands ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            if (!enabled)
                return source.Split('\n').Select(line => line.TrimEnd()).Where(line => !string.IsNullOrWhiteSpace(line)).ToArray();

            var definitionList = (definitions ?? Array.Empty<CommandRunnerVariableDefinition>()).ToList();
            var values = BuiltIns(device);
            foreach (var definition in definitionList.Where(value => value != null && !string.IsNullOrWhiteSpace(value.Name)))
            {
                var name = definition.Name.Trim();
                var resolved = definition.DefaultValue ?? string.Empty;
                if (!string.Equals(definition.Scope, "Shared", StringComparison.OrdinalIgnoreCase))
                {
                    var map = deviceValues?.FirstOrDefault(pair => string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
                    if (map != null)
                    {
                        resolved = map.FirstOrDefault(pair => string.Equals(pair.Key, device.VariableKey, StringComparison.OrdinalIgnoreCase)).Value
                            ?? map.FirstOrDefault(pair => string.Equals(pair.Key, device.Host, StringComparison.OrdinalIgnoreCase)).Value
                            ?? resolved;
                    }
                }
                values[name] = resolved;
                if (definition.Required && string.IsNullOrWhiteSpace(resolved)) missingValues.Add(name);
            }

            var result = PlaceholderRegex.Replace(source, match =>
            {
                var name = match.Groups[1].Value;
                if (values.TryGetValue(name, out var value) && !string.IsNullOrEmpty(value)) return value;
                if (!missingValues.Contains(name, StringComparer.OrdinalIgnoreCase)) missingValues.Add(name);
                return match.Value;
            });
            return result.Split('\n').Select(line => line.TrimEnd()).Where(line => !string.IsNullOrWhiteSpace(line)).ToArray();
        }

        static Dictionary<string, string> BuiltIns(CommandRunnerDevice device)
        {
            var folder = string.Empty;
            try
            {
                var directory = Path.GetDirectoryName(device.Session.FilePath ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(directory)) folder = new DirectoryInfo(directory).Name;
            }
            catch { }
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["device.name"] = device.Name ?? string.Empty,
                ["device.ip"] = device.Host ?? string.Empty,
                ["device.type"] = device.Session.SwitchType ?? string.Empty,
                ["device.location"] = device.Session.SysLocation ?? string.Empty,
                ["folder.name"] = folder
            };
        }
    }

    internal sealed class CommandVariableEditorWindow : Window
    {
        readonly string commands;
        readonly IReadOnlyList<CommandRunnerDevice> devices;
        readonly DataGrid definitionsGrid;
        readonly DataGrid assignmentsGrid;
        readonly ComboBox previewDevice;
        readonly TextBox previewBox;
        readonly TextBlock previewStatus;
        readonly ObservableCollection<CommandRunnerVariableDefinition> definitions = new();
        readonly ObservableCollection<CommandRunnerVariableAssignment> assignments = new();
        Dictionary<string, Dictionary<string, string>> values;

        public List<CommandRunnerVariableDefinition> ResultDefinitions { get; private set; }
        public Dictionary<string, Dictionary<string, string>> ResultValues { get; private set; }

        public CommandVariableEditorWindow(string commandText, IReadOnlyList<CommandRunnerDevice> commandDevices,
            IEnumerable<CommandRunnerVariableDefinition> existingDefinitions,
            IReadOnlyDictionary<string, Dictionary<string, string>> existingValues)
        {
            commands = commandText ?? string.Empty;
            devices = commandDevices ?? Array.Empty<CommandRunnerDevice>();
            values = CloneValues(existingValues);
            foreach (var item in existingDefinitions ?? Array.Empty<CommandRunnerVariableDefinition>())
                if (item != null && !string.IsNullOrWhiteSpace(item.Name)) definitions.Add(item.Clone());
            DiscoverVariables();

            Title = "Command template variables";
            Width = 1040; Height = 700; MinWidth = 820; MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SetResourceReference(BackgroundProperty, "BackgroundBrush");
            SetResourceReference(ForegroundProperty, "TextBrush");
            ThemeWindowManager.Prepare(this);
            SourceInitialized += (_, __) => ThemeWindowManager.Apply(this);

            var root = new Grid { Margin = new Thickness(20) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            heading.Children.Add(new TextBlock { Text = "Template variables", FontSize = 25, FontWeight = FontWeights.SemiBold });
            var subtitle = new TextBlock { Text = "Define shared defaults and values resolved separately for every device.", Margin = new Thickness(0, 4, 0, 0) };
            subtitle.SetResourceReference(ForegroundProperty, "SecondaryBrush");
            heading.Children.Add(subtitle); root.Children.Add(heading);

            var tabs = new TabControl(); Grid.SetRow(tabs, 1); root.Children.Add(tabs);
            var variablesTab = new TabItem { Header = "Variables" };
            var variablesRoot = new Grid { Margin = new Thickness(10) };
            variablesRoot.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0.46, GridUnitType.Star) });
            variablesRoot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            variablesRoot.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0.54, GridUnitType.Star) });
            variablesRoot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            definitionsGrid = BuildDefinitionsGrid();
            variablesRoot.Children.Add(definitionsGrid);
            var assignmentHeading = new Grid { Margin = new Thickness(0, 10, 0, 7) };
            assignmentHeading.Children.Add(new TextBlock { Text = "DEVICE VALUES", FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            var refresh = new Button { Content = "Refresh assignments", HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(10, 5, 10, 5) };
            refresh.SetResourceReference(StyleProperty, "CommandButton"); refresh.Click += (_, __) => RebuildAssignments(true);
            assignmentHeading.Children.Add(refresh); Grid.SetRow(assignmentHeading, 1); variablesRoot.Children.Add(assignmentHeading);
            assignmentsGrid = BuildAssignmentsGrid(); Grid.SetRow(assignmentsGrid, 2); variablesRoot.Children.Add(assignmentsGrid);
            var builtIns = new TextBlock
            {
                Text = "Built in: {{device.name}} · {{device.ip}} · {{device.type}} · {{device.location}} · {{folder.name}}",
                Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap
            };
            builtIns.SetResourceReference(ForegroundProperty, "SecondaryBrush"); Grid.SetRow(builtIns, 3); variablesRoot.Children.Add(builtIns);
            variablesTab.Content = variablesRoot; tabs.Items.Add(variablesTab);

            var previewTab = new TabItem { Header = "Resolved preview" };
            var previewRoot = new Grid { Margin = new Thickness(10) };
            previewRoot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            previewRoot.RowDefinitions.Add(new RowDefinition());
            var previewHeader = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            previewHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            previewHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            previewHeader.ColumnDefinitions.Add(new ColumnDefinition());
            previewHeader.Children.Add(new TextBlock { Text = "Preview for", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 9, 0) });
            previewDevice = new ComboBox { DisplayMemberPath = "SelectionName", ItemsSource = devices, Height = 32, Margin = new Thickness(0, 0, 12, 0) };
            previewDevice.SelectionChanged += (_, __) => UpdatePreview(); Grid.SetColumn(previewDevice, 1); previewHeader.Children.Add(previewDevice);
            previewStatus = new TextBlock { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(previewStatus, 2); previewHeader.Children.Add(previewStatus); previewRoot.Children.Add(previewHeader);
            previewBox = new TextBox { IsReadOnly = true, AcceptsReturn = true, FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 13, Padding = new Thickness(12), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(previewBox, 1); previewRoot.Children.Add(previewBox); previewTab.Content = previewRoot; tabs.Items.Add(previewTab);
            previewTab.GotFocus += (_, __) => { CaptureValues(); UpdatePreview(); };

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var cancel = new Button { Content = "Cancel", MinWidth = 90, Padding = new Thickness(12, 7, 12, 7) }; cancel.Click += (_, __) => { DialogResult = false; Close(); };
            var apply = new Button { Content = "Apply variables", MinWidth = 125, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(8, 0, 0, 0) };
            apply.SetResourceReference(StyleProperty, "PrimaryButton"); apply.Click += Apply_Click;
            buttons.Children.Add(cancel); buttons.Children.Add(apply); Grid.SetRow(buttons, 2); root.Children.Add(buttons);
            Content = root;

            RebuildAssignments(false);
            if (devices.Count > 0) previewDevice.SelectedIndex = 0;
        }

        DataGrid BuildDefinitionsGrid()
        {
            var grid = BaseGrid(definitions);
            grid.Columns.Add(new DataGridTextColumn { Header = "Variable", Binding = new Binding(nameof(CommandRunnerVariableDefinition.Name)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = new DataGridLength(1.25, DataGridLengthUnitType.Star) });
            grid.Columns.Add(new DataGridComboBoxColumn { Header = "Scope", SelectedItemBinding = new Binding(nameof(CommandRunnerVariableDefinition.Scope)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, ItemsSource = new[] { "Shared", "Per device" }, Width = 140 });
            grid.Columns.Add(new DataGridTextColumn { Header = "Default / shared value", Binding = new Binding(nameof(CommandRunnerVariableDefinition.DefaultValue)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
            grid.Columns.Add(new DataGridCheckBoxColumn { Header = "Required", Binding = new Binding(nameof(CommandRunnerVariableDefinition.Required)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 90 });
            grid.CellEditEnding += (_, __) => Dispatcher.BeginInvoke(new Action(() => RebuildAssignments(true)));
            return grid;
        }

        DataGrid BuildAssignmentsGrid()
        {
            var grid = BaseGrid(assignments); grid.CanUserAddRows = false; grid.CanUserDeleteRows = false;
            grid.Columns.Add(new DataGridTextColumn { Header = "Variable", Binding = new Binding(nameof(CommandRunnerVariableAssignment.Variable)), IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            grid.Columns.Add(new DataGridTextColumn { Header = "Device", Binding = new Binding(nameof(CommandRunnerVariableAssignment.Device)), IsReadOnly = true, Width = new DataGridLength(1.4, DataGridLengthUnitType.Star) });
            grid.Columns.Add(new DataGridTextColumn { Header = "Value", Binding = new Binding(nameof(CommandRunnerVariableAssignment.Value)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
            return grid;
        }

        static DataGrid BaseGrid(object source) => new()
        {
            ItemsSource = source as System.Collections.IEnumerable,
            AutoGenerateColumns = false,
            CanUserAddRows = true,
            CanUserDeleteRows = true,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            SelectionUnit = DataGridSelectionUnit.FullRow
        };

        void DiscoverVariables()
        {
            var names = CommandVariableResolver.PlaceholderRegex.Matches(commands).Select(match => match.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var name in names)
                if (!CommandVariableResolver.BuiltInNames.Contains(name) && !definitions.Any(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
                    definitions.Add(new CommandRunnerVariableDefinition { Name = name, Scope = "Per device", Required = true });
        }

        void RebuildAssignments(bool preserveGrid)
        {
            if (preserveGrid) CaptureValues();
            definitionsGrid?.CommitEdit(DataGridEditingUnit.Cell, true);
            definitionsGrid?.CommitEdit(DataGridEditingUnit.Row, true);
            var prior = assignments.ToDictionary(item => item.Variable + "\0" + item.DeviceKey, item => item.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);
            assignments.Clear();
            foreach (var definition in definitions.Where(item => item != null && !string.IsNullOrWhiteSpace(item.Name)))
            {
                var name = definition.Name.Trim();
                if (string.Equals(definition.Scope, "Shared", StringComparison.OrdinalIgnoreCase))
                {
                    assignments.Add(new CommandRunnerVariableAssignment { Variable = name, Device = "All devices", DeviceKey = "*", Value = definition.DefaultValue ?? string.Empty });
                    continue;
                }
                foreach (var device in devices)
                {
                    var stored = values.TryGetValue(name, out var map) && map.TryGetValue(device.VariableKey, out var value) ? value : definition.DefaultValue;
                    if (prior.TryGetValue(name + "\0" + device.VariableKey, out var current)) stored = current;
                    assignments.Add(new CommandRunnerVariableAssignment { Variable = name, Device = device.Name + " · " + device.Host, DeviceKey = device.VariableKey, Value = stored ?? string.Empty });
                }
            }
        }

        void CaptureValues()
        {
            assignmentsGrid?.CommitEdit(DataGridEditingUnit.Cell, true);
            assignmentsGrid?.CommitEdit(DataGridEditingUnit.Row, true);
            var captured = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var assignment in assignments.Where(item => item != null && item.DeviceKey != "*"))
            {
                if (!captured.TryGetValue(assignment.Variable, out var map)) captured[assignment.Variable] = map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                map[assignment.DeviceKey] = assignment.Value ?? string.Empty;
            }
            foreach (var pair in values)
                if (!captured.ContainsKey(pair.Key)) captured[pair.Key] = new Dictionary<string, string>(pair.Value, StringComparer.OrdinalIgnoreCase);
            values = captured;
            foreach (var shared in assignments.Where(item => item.DeviceKey == "*"))
            {
                var definition = definitions.FirstOrDefault(item => string.Equals(item.Name, shared.Variable, StringComparison.OrdinalIgnoreCase));
                if (definition != null) definition.DefaultValue = shared.Value ?? string.Empty;
            }
        }

        void UpdatePreview()
        {
            if (previewDevice?.SelectedItem is not CommandRunnerDevice device) return;
            CaptureValues();
            var resolved = CommandVariableResolver.Resolve(commands, device, definitions, values, true, out var missing);
            previewBox.Text = string.Join(Environment.NewLine, resolved);
            previewStatus.Text = missing.Count == 0 ? "All variables resolved" : "Missing: " + string.Join(", ", missing.Distinct(StringComparer.OrdinalIgnoreCase));
            previewStatus.Foreground = missing.Count == 0
                ? TryFindResource("AccentBrush") as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.MediumPurple
                : System.Windows.Media.Brushes.OrangeRed;
        }

        void Apply_Click(object sender, RoutedEventArgs e)
        {
            definitionsGrid.CommitEdit(DataGridEditingUnit.Cell, true); definitionsGrid.CommitEdit(DataGridEditingUnit.Row, true);
            CaptureValues();
            var invalid = definitions.FirstOrDefault(item => string.IsNullOrWhiteSpace(item?.Name) || !Regex.IsMatch(item.Name.Trim(), @"^[A-Za-z_][A-Za-z0-9_.-]*$"));
            if (invalid != null)
            {
                ModernMessageWindow.ShowMessage(this, "Template variables", "Variable names may contain letters, numbers, dots, hyphens and underscores and must start with a letter or underscore.", ModernMessageKind.Warning);
                return;
            }
            var duplicate = definitions.GroupBy(item => item.Name.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1);
            if (duplicate != null)
            {
                ModernMessageWindow.ShowMessage(this, "Template variables", "The variable '" + duplicate.Key + "' is defined more than once.", ModernMessageKind.Warning);
                return;
            }
            ResultDefinitions = definitions.Select(item => item.Clone()).ToList();
            ResultValues = CloneValues(values);
            DialogResult = true; Close();
        }

        static Dictionary<string, Dictionary<string, string>> CloneValues(IReadOnlyDictionary<string, Dictionary<string, string>> source)
        {
            var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            if (source == null) return result;
            foreach (var pair in source)
                result[pair.Key] = pair.Value == null ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : new Dictionary<string, string>(pair.Value, StringComparer.OrdinalIgnoreCase);
            return result;
        }
    }
}
