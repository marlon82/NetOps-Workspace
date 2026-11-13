using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace NetOps.Workspace
{
    internal sealed class ConfigurationCompareWindow : Window
    {
        private readonly TextBox left = Editor(), right = Editor();
        private readonly RichTextBox result = new RichTextBox { IsReadOnly = true, FontFamily = new FontFamily("Consolas"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        internal ConfigurationCompareWindow()
        {
            Title = "Configuration Compare"; Width = 1180; Height = 760; MinWidth = 820; MinHeight = 560; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (Brush)Application.Current.FindResource("WindowBrush"); Foreground = (Brush)Application.Current.FindResource("TextBrush"); ThemeWindowManager.Prepare(this); Content = Build();
        }
        internal ConfigurationCompareWindow(string baseConfiguration, string changedConfiguration) : this()
        {
            left.Text = baseConfiguration ?? string.Empty; right.Text = changedConfiguration ?? string.Empty;
            Loaded += (_, __) => Compare();
        }
        private UIElement Build()
        {
            var root = new Grid { Margin = new Thickness(18) }; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.Children.Add(new TextBlock { Text = "Configuration Compare", FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
            var inputs = new Grid(); Grid.SetRow(inputs, 1); inputs.ColumnDefinitions.Add(new ColumnDefinition()); inputs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) }); inputs.ColumnDefinitions.Add(new ColumnDefinition()); root.Children.Add(inputs);
            inputs.Children.Add(Pane("BASE CONFIGURATION", left)); var p = Pane("CHANGED CONFIGURATION", right); Grid.SetColumn(p, 2); inputs.Children.Add(p);
            Grid.SetRow(result, 2); result.Margin = new Thickness(0, 12, 0, 0); root.Children.Add(result);
            var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false }; Grid.SetRow(footer, 3); root.Children.Add(footer);
            footer.Children.Add(Button("Load base...", (_, __) => Load(left))); footer.Children.Add(Button("Load changed...", (_, __) => Load(right))); var compare = Button("Compare", (_, __) => Compare()); compare.Style = (Style)FindResource("PrimaryButton"); footer.Children.Add(compare); var close = Button("Close", (_, __) => Close()); DockPanel.SetDock(close, Dock.Right); footer.Children.Add(close); return root;
        }
        private static TextBox Editor() => new TextBox { AcceptsReturn = true, AcceptsTab = true, FontFamily = new FontFamily("Consolas"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        private static FrameworkElement Pane(string title, TextBox editor) { var grid = new Grid(); grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); grid.RowDefinitions.Add(new RowDefinition()); grid.Children.Add(new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 5) }); Grid.SetRow(editor, 1); grid.Children.Add(editor); return grid; }
        private Button Button(string text, RoutedEventHandler handler) { var b = new Button { Content = text, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 8, 0) }; b.Click += handler; return b; }
        private void Load(TextBox target) { var d = new OpenFileDialog { Filter = "Configuration files (*.txt;*.cfg;*.conf)|*.txt;*.cfg;*.conf|All files (*.*)|*.*" }; if (d.ShowDialog(this) == true) target.Text = File.ReadAllText(d.FileName); }
        private void Compare()
        {
            var a = Lines(left.Text); var b = Lines(right.Text); var changes = Diff(a, b); var document = new FlowDocument { FontFamily = new FontFamily("Consolas"), FontSize = 12 };
            foreach (var change in changes) { var paragraph = new Paragraph { Margin = new Thickness(0) }; paragraph.Inlines.Add(new Run(change.prefix + " " + change.text) { Foreground = change.prefix == "+" ? Brushes.LimeGreen : change.prefix == "-" ? Brushes.OrangeRed : (Brush)Application.Current.FindResource("TextBrush") }); document.Blocks.Add(paragraph); }
            result.Document = document;
        }
        private static string[] Lines(string value) => (value ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        private static List<(string prefix, string text)> Diff(string[] a, string[] b)
        {
            var n = a.Length; var m = b.Length; var lcs = new int[n + 1, m + 1];
            for (var i = n - 1; i >= 0; i--) for (var j = m - 1; j >= 0; j--) lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            var output = new List<(string, string)>(); var x = 0; var y = 0;
            while (x < n && y < m) { if (a[x] == b[y]) { output.Add((" ", a[x++])); y++; } else if (lcs[x + 1, y] >= lcs[x, y + 1]) output.Add(("-", a[x++])); else output.Add(("+", b[y++])); }
            while (x < n) output.Add(("-", a[x++])); while (y < m) output.Add(("+", b[y++])); return output;
        }
    }
}
