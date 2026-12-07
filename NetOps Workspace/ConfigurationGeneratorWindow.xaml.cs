using NetOps.Workspace.Services;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NetOps.Workspace
{
    public partial class ConfigurationGeneratorWindow : Window
    {
        private readonly ObservableCollection<VariableColumn> columns = new ObservableCollection<VariableColumn>();

        public ConfigurationGeneratorWindow()
        {
            InitializeComponent();
            ApplyConfigurationGeneratorIcon();
            ThemeWindowManager.Prepare(this);
            SourceInitialized += (_, __) => { ThemeWindowManager.Apply(this); TaskbarWindowIdentity.Set(this, "NetOps.Workspace.ConfigurationGenerator"); };
            VariableColumns.ItemsSource = columns;
            columns.Add(new VariableColumn(1, string.Join(Environment.NewLine, Enumerable.Range(1, 7))));
            Loaded += (_, __) => LocalizationService.Apply(this);
        }

        private void ApplyConfigurationGeneratorIcon()
        {
            // Use the exact Segoe MDL2 glyph shown beside Configuration Generator
            // in the main menu. A DrawingImage is also converted by
            // TaskbarWindowIdentity into the dedicated Shell/taskbar icon.
            var typeface = new Typeface(new FontFamily("Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            if (!typeface.TryGetGlyphTypeface(out var glyphTypeface)
                || !glyphTypeface.CharacterToGlyphMap.TryGetValue('\uE943', out var glyphIndex)) return;
            var geometry = glyphTypeface.GetGlyphOutline(glyphIndex, 64, 64);
            var brush = TryFindResource("AccentBrush") as Brush ?? Brushes.MediumPurple;
            Icon = new DrawingImage(new GeometryDrawing(brush, null, geometry));
        }

        internal ConfigurationGeneratorWindow(string template) : this() => SetTemplateText(template);

        internal void SetTemplateText(string template) => TemplateBox.Text = template ?? string.Empty;

        internal void ApplyTemplate(PlanningLibraryEntry entry)
        {
            if (entry == null) return;
            TemplateBox.Text = entry.Content ?? string.Empty;
            if (entry.VariableColumns?.Count > 0)
            {
                columns.Clear();
                for (var index = 0; index < entry.VariableColumns.Count; index++) columns.Add(new VariableColumn(index + 1, entry.VariableColumns[index]));
            }
            AppendLineBreaksBox.IsChecked = entry.AppendLineBreaks;
            WriteToFileBox.IsChecked = entry.WriteToFile;
            SplitFilesBox.IsChecked = entry.SplitFiles;
            FileExtensionBox.Text = string.IsNullOrWhiteSpace(entry.FileExtension) ? "txt" : entry.FileExtension;
        }

        private PlanningLibraryEntry CaptureTemplate() => new PlanningLibraryEntry
        {
            Kind = "Template", Content = TemplateBox.Text ?? string.Empty,
            VariableColumns = columns.Select(column => column.Text).ToList(),
            AppendLineBreaks = AppendLineBreaksBox.IsChecked == true,
            WriteToFile = WriteToFileBox.IsChecked == true,
            SplitFiles = SplitFilesBox.IsChecked == true,
            FileExtension = FileExtensionBox.Text ?? "txt"
        };

        private void InsertSnippet_Click(object sender, RoutedEventArgs e) =>
            new ConfigurationLibraryWindow("Snippet", entry =>
            {
                var insertion = entry.Content ?? string.Empty;
                TemplateBox.SelectedText = insertion + (insertion.EndsWith(Environment.NewLine, StringComparison.Ordinal) ? string.Empty : Environment.NewLine);
                TemplateBox.Focus();
            }) { Owner = this }.ShowDialog();

        private void LoadTemplate_Click(object sender, RoutedEventArgs e) =>
            new ConfigurationLibraryWindow("Template", ApplyTemplate) { Owner = this }.ShowDialog();

        private void SaveTemplate_Click(object sender, RoutedEventArgs e) =>
            new ConfigurationLibraryWindow("Template", null, CaptureTemplate()) { Owner = this }.ShowDialog();

        private void AddColumn_Click(object sender, RoutedEventArgs e) => columns.Add(new VariableColumn(columns.Count + 1, string.Empty));
        private void RemoveColumn_Click(object sender, RoutedEventArgs e) { if (columns.Count > 1) columns.RemoveAt(columns.Count - 1); Renumber(); }
        private void ClearData_Click(object sender, RoutedEventArgs e) { columns.Clear(); columns.Add(new VariableColumn(1, string.Empty)); }
        private void ClearTemplate_Click(object sender, RoutedEventArgs e) => TemplateBox.Clear();
        private void ClearOutput_Click(object sender, RoutedEventArgs e) => OutputBox.Clear();
        private void CopyOutput_Click(object sender, RoutedEventArgs e) { if (!string.IsNullOrEmpty(OutputBox.Text)) Clipboard.SetText(OutputBox.Text); }

        private void ConvertCommaValues_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: VariableColumn column })
                column.Text = ConfigurationGeneratorEngine.CommaSeparatedToLines(column.Text);
        }

        private void CleanVariableValues_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: VariableColumn column })
                column.Text = ConfigurationGeneratorEngine.RemoveTabsAndTrailingWhitespace(column.Text);
        }

        private void ImportTemplate_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = "Text files (*.txt;*.cfg)|*.txt;*.cfg|All files (*.*)|*.*" };
            if (dialog.ShowDialog(this) == true) TemplateBox.Text = File.ReadAllText(dialog.FileName);
        }

        private void ExportTemplate_Click(object sender, RoutedEventArgs e) => SaveText(TemplateBox.Text, "command-template.txt");
        private void SaveOutput_Click(object sender, RoutedEventArgs e) => SaveText(OutputBox.Text, "generated-config.txt");

        private void ImportData_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = "Semicolon separated files (*.txt;*.csv)|*.txt;*.csv|All files (*.*)|*.*" };
            if (dialog.ShowDialog(this) != true) return;
            var imported = ConfigurationGeneratorEngine.ImportSemicolon(File.ReadAllText(dialog.FileName));
            columns.Clear();
            for (var index = 0; index < imported.Count; index++) columns.Add(new VariableColumn(index + 1, string.Join(Environment.NewLine, imported[index])));
        }

        private void ExportData_Click(object sender, RoutedEventArgs e) => SaveText(ConfigurationGeneratorEngine.ExportSemicolon(ColumnValues()), "config-data.csv", "CSV file (*.csv)|*.csv|Text file (*.txt)|*.txt");

        private void Generate_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var values = ColumnValues();
                var rows = ConfigurationGeneratorEngine.GenerateRows(TemplateBox.Text, values, AppendLineBreaksBox.IsChecked == true);
                OutputBox.Text = string.Concat(rows);
                if (WriteToFileBox.IsChecked != true) return;
                if (SplitFilesBox.IsChecked == true) WriteSplitFiles(rows, values);
                else SaveText(OutputBox.Text, "generated-config." + Extension());
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Configuration Generator"), ex.Message, ModernMessageKind.Error); }
        }

        private void WriteSplitFiles(IReadOnlyList<string> rows, IReadOnlyList<IReadOnlyList<string>> values)
        {
            using var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = LocalizationService.Text("Choose output folder") };
            if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            for (var row = 0; row < rows.Count; row++)
            {
                var suggested = values.Count > 0 && row < values[0].Count ? values[0][row] : string.Empty;
                var name = SafeFileName(string.IsNullOrWhiteSpace(suggested) ? $"config-{row + 1:000}" : suggested);
                File.WriteAllText(Path.Combine(dialog.SelectedPath, name + "." + Extension()), rows[row], new UTF8Encoding(false));
            }
        }

        private void SaveText(string text, string fileName, string filter = "Text file (*.txt)|*.txt|All files (*.*)|*.*")
        {
            var dialog = new SaveFileDialog { FileName = fileName, Filter = filter, AddExtension = true };
            if (dialog.ShowDialog(this) == true) File.WriteAllText(dialog.FileName, text ?? string.Empty, new UTF8Encoding(false));
        }

        private IReadOnlyList<IReadOnlyList<string>> ColumnValues() => columns.Select(column => (IReadOnlyList<string>)ConfigurationGeneratorEngine.SplitLines(column.Text)).ToList();
        private string Extension() { var value = (FileExtensionBox.Text ?? "txt").Trim().TrimStart('.'); return string.IsNullOrWhiteSpace(value) ? "txt" : SafeFileName(value); }
        private static string SafeFileName(string value) { foreach (var character in Path.GetInvalidFileNameChars()) value = value.Replace(character, '_'); return value.Trim().TrimEnd('.'); }
        private void Renumber() { for (var index = 0; index < columns.Count; index++) columns[index].Number = index + 1; }

        private sealed class VariableColumn : INotifyPropertyChanged
        {
            private int number;
            private string text;
            internal VariableColumn(int number, string text) { this.number = number; this.text = text ?? string.Empty; }
            public int Number { get => number; set { number = value; Changed(); Changed(nameof(Placeholder)); } }
            public string Placeholder => "%" + Number;
            public string Text { get => text; set { text = value ?? string.Empty; Changed(); Changed(nameof(LineSummary)); } }
            public string LineSummary => LocalizationService.Format("LineCount", ConfigurationGeneratorEngine.SplitLines(Text).Length);
            public event PropertyChangedEventHandler PropertyChanged;
            private void Changed([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
