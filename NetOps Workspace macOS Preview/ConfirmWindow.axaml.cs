using Avalonia.Controls;
using Avalonia.Interactivity;
namespace NetOpsWorkspace.MacPreview;
public partial class ConfirmWindow : Window
{
    public ConfirmWindow() : this("Confirm", "Continue?") { }
    public ConfirmWindow(string title, string message) { InitializeComponent(); ConfirmTitle.Text = title; ConfirmMessage.Text = message; }
    private void Confirm_Click(object? sender, RoutedEventArgs e) => Close(true);
    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
