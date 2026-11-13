using System.Windows;

namespace ACLISessionManager.Wpf
{
    public partial class MigrationProgressWindow : Window
    {
        private bool allowClose;
        private System.Action cancelAction;
        public MigrationProgressWindow() { InitializeComponent(); ThemeWindowManager.Prepare(this); Closing += (_, e) => { if (!allowClose) e.Cancel = true; }; }
        public MigrationProgressWindow(string title, string heading, string description) : this() { Title = title; HeadingText.Text = heading; DescriptionText.Text = description; }
        public void UpdateStatus(string value) { StatusText.Text = value; }
        public void EnableCancellation(System.Action action) { cancelAction = action; CancelButton.Visibility = Visibility.Visible; }
        private void Cancel_Click(object sender, RoutedEventArgs e) { if (cancelAction == null || !CancelButton.IsEnabled) return; CancelButton.IsEnabled = false; StatusText.Text = Services.LocalizationService.Format("Cancelling"); cancelAction(); }
        public void CloseWhenComplete() { allowClose = true; Close(); }
    }
}
