using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using ACLISessionManager.Wpf.Services;

namespace ACLISessionManager.Wpf
{
    public partial class TerminalWorkspaceWindow
    {
        private void UpdateTrafficLoggingUi()
        {
            if (TrafficLogButton == null) return;
            TrafficLogButton.IsEnabled = activeTab != null;
            TrafficLogButton.Content = LocalizationService.Text("Output & log") + (activeTab?.View.TrafficLogError != null ? " · " + LocalizationService.Text("Log error") : activeTab?.View.IsTrafficRecording == true || activeTab?.View.IsVtDiagnosticRecording == true ? " · " + LocalizationService.Text("Recording") : "") + " ▾";
            ToggleTrafficLogItem.Header = LocalizationService.Text(activeTab?.View.IsTrafficRecording == true ? "Stop logging" : "Start logging");
            ToggleTrafficLogItem.IsEnabled = activeTab != null;
            TrafficRecordingIcon.Text = activeTab?.View.IsTrafficRecording == true ? "\uE71A" : "\uE768";
            TrafficLogButton.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, activeTab?.View.TrafficLogError != null ? "PingTimeoutTextBrush" : activeTab?.View.IsTrafficRecording == true ? "AccentBrush" : "TextBrush");
            TrafficLogButton.ToolTip = activeTab?.View.TrafficLogError != null ? LocalizationService.Text(activeTab.View.TrafficLogError) : activeTab?.View.TrafficLogPath;
            OpenTrafficLogButton.IsEnabled = activeTab?.View.TrafficLogPath != null;
            OpenTrafficLogFolderItem.IsEnabled = activeTab?.View.TrafficLogPath != null;
            OpenVtDiagnosticLogButton.Visibility = OpenVtDiagnosticLogFolderItem.Visibility = activeTab?.View.VtDiagnosticLogPath != null ? Visibility.Visible : Visibility.Collapsed;
            OpenVtDiagnosticLogButton.IsEnabled = OpenVtDiagnosticLogFolderItem.IsEnabled = activeTab?.View.VtDiagnosticLogPath != null;
        }
        private void ShowTrafficLogMenu_Click(object sender, RoutedEventArgs e) { UpdateTrafficLoggingUi(); TrafficLogButton.ContextMenu.PlacementTarget = TrafficLogButton; TrafficLogButton.ContextMenu.IsOpen = true; }
        private async void ToggleTrafficLog_Click(object sender, RoutedEventArgs e)
        {
            var view = activeTab?.View; if (view == null) return;
            TrafficLogButton.IsEnabled = false;
            try { await view.SetTrafficLoggingAsync(!view.IsTrafficRecording); }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Terminal logging"), LocalizationService.Text(ex.Message), ModernMessageKind.Error); }
            finally { UpdateTrafficLoggingUi(); }
        }
        private void OpenTrafficLog_Click(object sender, RoutedEventArgs e)
        {
            var path = activeTab?.View.TrafficLogPath;
            try { if (path != null && File.Exists(path)) Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { path }, UseShellExecute = false }); }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Terminal logging"), ex.Message, ModernMessageKind.Error); }
        }
        private void OpenTrafficLogFolder_Click(object sender, RoutedEventArgs e)
        {
            var path = activeTab?.View.TrafficLogPath;
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                var folder = Path.GetDirectoryName(path);
                if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = "/select,\"" + path + "\"", UseShellExecute = false });
                else if (Directory.Exists(folder)) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = false });
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Terminal logging"), ex.Message, ModernMessageKind.Error); }
        }
        private void OpenVtDiagnosticLog_Click(object sender, RoutedEventArgs e)
        {
            var path = activeTab?.View.VtDiagnosticLogPath;
            try { if (path != null && File.Exists(path)) Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { path }, UseShellExecute = false }); }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Terminal logging"), ex.Message, ModernMessageKind.Error); }
        }
        private void OpenVtDiagnosticLogFolder_Click(object sender, RoutedEventArgs e)
        {
            var path = activeTab?.View.VtDiagnosticLogPath;
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                var folder = Path.GetDirectoryName(path);
                if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = "/select,\"" + path + "\"", UseShellExecute = false });
                else if (Directory.Exists(folder)) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = false });
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Terminal logging"), ex.Message, ModernMessageKind.Error); }
        }
        private void TrafficLogSettings_Click(object sender, RoutedEventArgs e) => SettingsWindow.OpenNormal(window => window.SelectTerminalLoggingTab(), UpdateTrafficLoggingUi);
    }
}
