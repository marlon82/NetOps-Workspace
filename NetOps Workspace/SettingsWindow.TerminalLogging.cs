using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using NetOps.Workspace.Services;

namespace NetOps.Workspace
{
    public partial class SettingsWindow
    {
        private StackPanel terminalLoggingPanel;
        private readonly CheckBox automaticTerminalLog = new CheckBox();
        private readonly CheckBox terminalVtDiagnosticLog = new CheckBox();
        private readonly TextBox terminalLogRoot = new TextBox(), terminalLogPattern = new TextBox();
        private readonly TextBlock terminalLogPreview = new TextBlock { TextWrapping = TextWrapping.Wrap };
        public static event Action TerminalLoggingSettingsChanged;
        public void SelectTerminalLoggingTab()
        {
            SettingsTabs.SelectedItem = TerminalTab;
            Dispatcher.BeginInvoke(new Action(() => terminalLoggingPanel?.BringIntoView()), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        private void InitializeTerminalLoggingControls()
        {
            var panel = terminalLoggingPanel = new StackPanel { Margin = new Thickness(0, 24, 0, 0) };
            panel.Children.Add(new TextBlock { Text = LocalizationService.Text("TERMINAL LOGGING"), Style = (Style)FindResource("Caption"), Margin = new Thickness(0, 0, 0, 12) });
            automaticTerminalLog.Style = (Style)FindResource("ModernToggleCheckBox");
            automaticTerminalLog.Content = LocalizationService.Text("Automatically log integrated terminal sessions"); automaticTerminalLog.IsChecked = settings.TerminalLoggingEnabled;
            terminalLogRoot.Text = settings.TerminalLogDirectory; terminalLogPattern.Text = settings.TerminalLogPattern;
            panel.Children.Add(automaticTerminalLog);
            terminalVtDiagnosticLog.Style = (Style)FindResource("ModernToggleCheckBox");
            terminalVtDiagnosticLog.Content = LocalizationService.Text("Record VT terminal diagnostics");
            terminalVtDiagnosticLog.IsChecked = settings.TerminalVtDiagnosticLoggingEnabled;
            terminalVtDiagnosticLog.Margin = new Thickness(0, 10, 0, 0);
            panel.Children.Add(terminalVtDiagnosticLog);
            panel.Children.Add(new TextBlock
            {
                Text = LocalizationService.Text("For troubleshooting only. Records received VT control sequences, terminal geometry, pager actions and cursor state in a separate .vttrace file. Keyboard input and passwords are not recorded. Device output can still contain sensitive information."),
                Foreground = (System.Windows.Media.Brush)FindResource("SecondaryBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(51, 5, 0, 0)
            });
            void Label(string text) => panel.Children.Add(new TextBlock { Text = LocalizationService.Text(text), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 18, 0, 6) });
            Label("Log directory"); panel.Children.Add(terminalLogRoot);
            var browse = new Button { Content = LocalizationService.Text("Browse…"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
            browse.Click += (_, __) => { var dialog = new Microsoft.Win32.OpenFolderDialog(); if (dialog.ShowDialog(this) == true) terminalLogRoot.Text = dialog.FolderName; }; panel.Children.Add(browse);
            Label("Subfolder and filename pattern"); panel.Children.Add(terminalLogPattern);
            var tokens = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (var token in new[] { "{SessionName}", "{IP}", "{Date}", "{Time}", "{DateTime}", "{SessionId}", "{WindowName}" })
            {
                var button = new Button { Content = token, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(8, 4, 8, 4) };
                button.Click += (_, __) => { var position = terminalLogPattern.SelectionStart; terminalLogPattern.SelectedText = token; terminalLogPattern.SelectionStart = position + token.Length; terminalLogPattern.Focus(); }; tokens.Children.Add(button);
            }
            panel.Children.Add(tokens);
            panel.Children.Add(new TextBlock { Text = LocalizationService.Text("Use backslashes for subfolders. Date formats are supported, for example {Date:yyyy}\\{Date:MM}\\{SessionName}_{Time:HH-mm-ss}.log. Existing files are never overwritten."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
            Label("Example path"); panel.Children.Add(terminalLogPreview);
            panel.Children.Add(new TextBlock { Text = LocalizationService.Text("Readable UTF-8 text logs contain terminal output and visible commands without control sequences. Raw keystrokes are not recorded. Recognized password prompts and common credential formats are masked. Other secrets printed by a device may remain visible. Folder and filename changes apply to new logs."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 18, 0, 0) });
            terminalLogRoot.TextChanged += (_, __) => UpdateTerminalLogPreview(); terminalLogPattern.TextChanged += (_, __) => UpdateTerminalLogPreview();
            TerminalSettingsPanel.Children.Add(panel); UpdateTerminalLogPreview();
        }
        private string PreviewTerminalLogPath() => TerminalTrafficLog.Expand(terminalLogRoot.Text.Trim(), terminalLogPattern.Text.Trim(), new TerminalLogContext("Core Switch", "192.0.2.10", "ACLI", DateTime.Now, "session-01"));
        private void UpdateTerminalLogPreview() { try { terminalLogPreview.Text = PreviewTerminalLogPath(); } catch (Exception ex) { terminalLogPreview.Text = LocalizationService.Text(ex.Message); } }
        private bool SaveTerminalLoggingSettings()
        {
            try { PreviewTerminalLogPath(); }
            catch (Exception ex) { SelectTerminalLoggingTab(); ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Terminal logging"), LocalizationService.Text(ex.Message), ModernMessageKind.Warning); return false; }
            settings.TerminalLoggingEnabled = automaticTerminalLog.IsChecked == true;
            settings.TerminalVtDiagnosticLoggingEnabled = terminalVtDiagnosticLog.IsChecked == true;
            settings.TerminalLogDirectory = terminalLogRoot.Text.Trim(); settings.TerminalLogPattern = terminalLogPattern.Text.Trim(); return true;
        }
    }
}
