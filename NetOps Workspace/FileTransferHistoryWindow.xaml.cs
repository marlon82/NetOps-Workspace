using ACLISessionManager.Wpf.Services;
using System;
using System.Collections.ObjectModel;
using System.Windows;

namespace ACLISessionManager.Wpf
{
    public partial class FileTransferHistoryWindow : Window
    {
        private readonly ObservableCollection<FileTransferHistoryEntry> entries;
        private readonly Action clearHistory;

        internal FileTransferHistoryWindow(ObservableCollection<FileTransferHistoryEntry> entries, Action clearHistory)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            this.entries = entries;
            this.clearHistory = clearHistory;
            DataContext = entries;
            SourceInitialized += (_, __) =>
            {
                ThemeWindowManager.Apply(this);
                TaskbarWindowIdentity.Set(this, "ACLI.SessionManager.ScpTransfer.History");
                WindowPlacementStore.Attach(this);
            };
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            if (entries.Count == 0) return;
            if (!ModernMessageWindow.Confirm(this, "Clear File Transfer history?", "All saved successful, failed and canceled transfer entries will be removed.", "Clear", ModernMessageKind.Warning)) return;
            clearHistory();
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
