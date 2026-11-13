using ACLISessionManager.Wpf.Services;
using Microsoft.Win32;
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace ACLISessionManager.Wpf
{
    public partial class MobaXtermImportWindow : Window
    {
        public MobaXtermImportWindow()
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            Source.Text = MobaXtermImportService.FindDefaultSource();
            RefreshPreview();
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = LocalizationService.Text("Select a MobaXterm configuration or session export"),
                Filter = "MobaXterm sessions (*.mxtsessions;*.moba;MobaXterm.ini)|*.mxtsessions;*.moba;MobaXterm.ini|INI files (*.ini)|*.ini|All files (*.*)|*.*",
                CheckFileExists = true
            };
            if (File.Exists(Source.Text)) dialog.InitialDirectory = Path.GetDirectoryName(Source.Text);
            if (dialog.ShowDialog(this) == true) Source.Text = dialog.FileName;
        }

        private void Source_Changed(object sender, TextChangedEventArgs e) => RefreshPreview();

        private void RefreshPreview()
        {
            if (Preview == null || ImportButton == null) return;
            try
            {
                var sessions = MobaXtermImportService.Parse(Source.Text, out var unsupported, out var invalid);
                Preview.Text = LocalizationService.Format("MobaPreview", sessions.Count, unsupported, invalid);
                ImportButton.IsEnabled = sessions.Count > 0;
            }
            catch (Exception exception)
            {
                Preview.Text = LocalizationService.Format("MobaReadFailed", exception.Message);
                ImportButton.IsEnabled = false;
            }
        }

        private void Import_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var result = MobaXtermImportService.Import(Source.Text, Root.Text);
                Status.Text = LocalizationService.Format("MobaImportSummary", result.Imported, result.SkippedUnsupported, result.SkippedInvalid);
                if (result.Imported > 0) DialogResult = true;
            }
            catch (Exception exception)
            {
                Status.Text = LocalizationService.Format("MobaImportFailed", exception.Message);
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}
