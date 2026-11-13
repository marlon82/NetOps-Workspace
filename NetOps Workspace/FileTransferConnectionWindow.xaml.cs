using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using System;
using System.Windows;
using System.Windows.Input;

namespace ACLISessionManager.Wpf
{
    public partial class FileTransferConnectionWindow : Window
    {
        public SessionNode Session { get; private set; }
        internal ResolvedSessionCredentials Credentials { get; private set; }

        public FileTransferConnectionWindow()
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            SourceInitialized += (_,__) => ThemeWindowManager.Apply(this);
            Loaded += (_,__) => { LocalizationService.Apply(this); HostBox.Focus(); };
            PreviewKeyDown += (_,e) => { if(e.Key==Key.Escape)Close(); };
        }

        private void Connect_Click(object sender,RoutedEventArgs e)
        {
            var host=(HostBox.Text??string.Empty).Trim();
            var user=(UserBox.Text??string.Empty).Trim();
            if(string.IsNullOrWhiteSpace(host)||string.IsNullOrWhiteSpace(user)||string.IsNullOrEmpty(PasswordBox.Password))
            {
                ModernMessageWindow.ShowMessage(this,LocalizationService.Text("File Transfer"),LocalizationService.Text("Enter host, username and password."),ModernMessageKind.Warning);
                return;
            }
            if(!int.TryParse(PortBox.Text,out var port)||port<1||port>65535)
            {
                ModernMessageWindow.ShowMessage(this,LocalizationService.Text("File Transfer"),LocalizationService.Text("Enter a valid TCP port between 1 and 65535."),ModernMessageKind.Warning);
                PortBox.Focus();return;
            }
            var key=$"direct://{user}@{host}:{port}/{Guid.NewGuid():N}";
            Session=new SessionNode{Name=host,Host=host,Port=port,Protocol=1,FilePath=key};
            Credentials=new ResolvedSessionCredentials{User=user,Password=PasswordBox.Password,SourceName="Direct connection"};
            DialogResult=true;
        }

        private void Cancel_Click(object sender,RoutedEventArgs e)=>Close();
    }
}
