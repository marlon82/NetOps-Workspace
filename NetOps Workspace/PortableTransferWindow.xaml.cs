using ACLISessionManager.Wpf.Services;
using Microsoft.Win32;
using System;
using System.Windows;

namespace ACLISessionManager.Wpf
{
    public partial class PortableTransferWindow : Window
    {
        private readonly bool import;
        public PortableTransferWindow(bool importMode) { InitializeComponent(); ThemeWindowManager.Prepare(this); import = importMode; if (import) { Title = LocalizationService.Text("Secure import"); Heading.Text = LocalizationService.Text("Secure import"); Subtitle.Text = LocalizationService.Text("Import sessions and credentials from an encrypted ACLI package."); ConfirmPanel.Visibility = Visibility.Collapsed; ActionButton.Content = LocalizationService.Text("Import package"); } }
        private void Browse_Click(object sender, RoutedEventArgs e) { if (import) { var dialog = new OpenFileDialog { Filter = "ACLI secure transfer (*.acliexport)|*.acliexport|All files (*.*)|*.*" }; if (dialog.ShowDialog(this) == true) FileBox.Text = dialog.FileName; } else { var dialog = new SaveFileDialog { Filter = "ACLI secure transfer (*.acliexport)|*.acliexport", DefaultExt = ".acliexport", FileName = "ACLI-secure-transfer-" + DateTime.Now.ToString("yyyyMMdd") }; if (dialog.ShowDialog(this) == true) FileBox.Text = dialog.FileName; } }
        private void Action_Click(object sender, RoutedEventArgs e) { Status.Text = ""; if (string.IsNullOrWhiteSpace(FileBox.Text)) { Status.Text = LocalizationService.Format("TransferRequiredFile"); return; } if (PasswordBox.Password.Length < 10) { Status.Text = LocalizationService.Format("TransferPasswordLength"); return; } if (!import && PasswordBox.Password != ConfirmBox.Password) { Status.Text = LocalizationService.Format("PasswordsMismatch"); return; } try { ActionButton.IsEnabled = false; var result = import ? PortableTransferService.Import(FileBox.Text, PasswordBox.Password) : PortableTransferService.Export(FileBox.Text, PasswordBox.Password); var backup = string.IsNullOrEmpty(result.BackupFile) ? "" : LocalizationService.Format("BackupSuffix", result.BackupFile); var message = LocalizationService.Format("TransferSummary", LocalizationService.Text(import ? "Import completed." : "Secure package created."), result.Sessions, result.Profiles, result.XiqProfiles, backup); new UpdateDialogWindow(LocalizationService.Text(import ? "Import completed" : "Export completed"), LocalizationService.Text(import ? "Data protected for this Windows user" : "Encrypted transfer package created"), message, false) { Owner = this }.ShowDialog(); DialogResult = true; } catch (Exception ex) { Status.Text = ex.Message; ActionButton.IsEnabled = true; } }
        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}
