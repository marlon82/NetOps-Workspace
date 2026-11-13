using System.Windows;

namespace ACLISessionManager.Wpf
{
    public partial class UpdateDialogWindow : Window
    {
        public UpdateDialogWindow(string heading, string subtitle, string message, bool offersReleasePage)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            HeadingText.Text = heading;
            SubtitleText.Text = subtitle;
            MessageText.Text = message;
            SecondaryButton.Visibility = offersReleasePage ? Visibility.Visible : Visibility.Collapsed;
            PrimaryButton.Content = Services.LocalizationService.Text(offersReleasePage ? "Download and install" : "Close");
            IconText.Text = offersReleasePage ? "\uE895" : "\uE73E";
            if (offersReleasePage) { Width = 650; Height = 570; }
        }

        private void Primary_Click(object sender, RoutedEventArgs e) { DialogResult = true; }
        private void Secondary_Click(object sender, RoutedEventArgs e) { DialogResult = false; }
    }
}
