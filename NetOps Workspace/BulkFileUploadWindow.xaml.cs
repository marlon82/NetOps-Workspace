using ACLISessionManager.Wpf.Services;
using Microsoft.Win32;
using System.IO;
using System.Windows;

namespace ACLISessionManager.Wpf
{
    public partial class BulkFileUploadWindow : Window
    {
        public BulkUploadRequest Request { get; private set; }

        public BulkFileUploadWindow()
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            SourceInitialized += (_, __) => ThemeWindowManager.Apply(this);
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = LocalizationService.Text("Select file to upload"),
                CheckFileExists = true,
                Multiselect = false,
                Filter = "All files (*.*)|*.*"
            };
            if (dialog.ShowDialog(this) == true) LocalFileBox.Text = dialog.FileName;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Upload_Click(object sender, RoutedEventArgs e)
        {
            if (!File.Exists(LocalFileBox.Text))
            {
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("File Transfer"), LocalizationService.Text("Select a local file."), ModernMessageKind.Warning);
                return;
            }

            var destination = (DestinationPathBox.Text ?? string.Empty).Trim().Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(destination))
            {
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("File Transfer"), LocalizationService.Text("Enter a destination folder on the devices."), ModernMessageKind.Warning);
                return;
            }

            Request = new BulkUploadRequest(LocalFileBox.Text, destination);
            DialogResult = true;
            Close();
        }
    }

    public sealed record BulkUploadRequest(string LocalFile, string DestinationPath);
}
