using Microsoft.Win32;
using ACLISessionManager.Wpf.Services;
using System;
using System.IO;
using System.Windows;

namespace ACLISessionManager.Wpf
{
    public partial class BulkFileDownloadWindow:Window
    {
        public BulkDownloadRequest Request{get;private set;}
        public BulkFileDownloadWindow()
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            TargetFolderBox.Text=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads","ACLI File Transfer");
            SourceInitialized+=(_,__)=>ThemeWindowManager.Apply(this);
            UpdateConfigOptions();
        }
        private void ConfigsBox_Changed(object sender,RoutedEventArgs e)=>UpdateConfigOptions();
        private void UpdateConfigOptions(){if(FabricEngineConfigOptions!=null)FabricEngineConfigOptions.IsEnabled=ConfigsBox?.IsChecked==true;}
        private void Browse_Click(object sender,RoutedEventArgs e){var dialog=new OpenFolderDialog{Title="Select download folder",InitialDirectory=TargetFolderBox.Text,Multiselect=false};if(dialog.ShowDialog(this)==true)TargetFolderBox.Text=dialog.FolderName;}
        private void Cancel_Click(object sender,RoutedEventArgs e){DialogResult=false;Close();}
        private void Download_Click(object sender,RoutedEventArgs e)
        {
            if(LogsBox.IsChecked!=true&&ConfigsBox.IsChecked!=true&&HiddenBox.IsChecked!=true&&FullTechBox.IsChecked!=true){ModernMessageWindow.ShowMessage(this,"File Transfer","Select at least one file category.",ModernMessageKind.Warning);return;}
            if(string.IsNullOrWhiteSpace(TargetFolderBox.Text)){ModernMessageWindow.ShowMessage(this,"File Transfer","Select a target folder.",ModernMessageKind.Warning);return;}
            Request=new BulkDownloadRequest(TargetFolderBox.Text,LogsBox.IsChecked==true,ConfigsBox.IsChecked==true,HiddenBox.IsChecked==true,FullTechBox.IsChecked==true,ArchiveBox.IsChecked==true,SaveConfigBox.IsChecked==true,BackupConfigBox.IsChecked==true);DialogResult=true;Close();
        }
    }
    public sealed record BulkDownloadRequest(string TargetFolder,bool Logs,bool Configs,bool HiddenFiles,bool FullTech,bool CreateArchive,bool SaveConfig,bool BackupConfig);
    public sealed record BulkDownloadDeviceResult(string Device,bool Success,System.Collections.Generic.IReadOnlyList<string> Failures);
}
