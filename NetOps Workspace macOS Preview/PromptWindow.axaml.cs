using Avalonia.Controls;
using Avalonia.Interactivity;

namespace NetOpsWorkspace.MacPreview;
public partial class PromptWindow : Window
{
    public string Value => ValueBox.Text?.Trim() ?? "";
    public PromptWindow() : this("Input") { }
    public PromptWindow(string title, string value = "") { InitializeComponent(); PromptTitle.Text = title; ValueBox.Text = value; }
    private void Ok_Click(object? sender, RoutedEventArgs e) => Close(!string.IsNullOrWhiteSpace(Value));
    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
