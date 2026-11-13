using System.Windows;
using System.Windows.Media;

namespace ACLISessionManager.Wpf
{
    public enum ModernMessageKind { Information, Warning, Error, Question }

    public partial class ModernMessageWindow : Window
    {
        private readonly bool confirmation;

        private ModernMessageWindow(string heading, string message, ModernMessageKind kind, bool confirmation, string acceptText)
        {
            this.confirmation = confirmation;
            InitializeComponent(); ThemeWindowManager.Prepare(this); HeadingText.Text = Services.LocalizationService.Text(heading); MessageText.Text = Services.LocalizationService.Text(message); CancelButton.Visibility = confirmation ? Visibility.Visible : Visibility.Collapsed; AcceptButton.Content = Services.LocalizationService.Text(acceptText ?? (confirmation ? "Continue" : "OK")); CancelButton.Content = Services.LocalizationService.Text("Cancel");
            switch (kind)
            {
                case ModernMessageKind.Error: IconText.Text = "\uEA39"; IconText.Foreground = new SolidColorBrush(Color.FromRgb(230, 90, 79)); SubtitleText.Text = "An error occurred"; break;
                case ModernMessageKind.Warning: IconText.Text = "\uE7BA"; IconText.Foreground = new SolidColorBrush(Color.FromRgb(240, 170, 55)); SubtitleText.Text = "Please review before continuing"; break;
                case ModernMessageKind.Question: IconText.Text = "\uE897"; SubtitleText.Text = "Confirmation required"; break;
                default: IconText.Text = "\uE946"; SubtitleText.Text = "Information"; break;
            }
        }

        public static void ShowMessage(Window owner, string heading, string message, ModernMessageKind kind = ModernMessageKind.Information)
        {
            var dialog = new ModernMessageWindow(heading, message, kind, false, "Close"); SetOwner(dialog, owner); dialog.Show(); dialog.Activate();
        }
        public static bool Confirm(Window owner, string heading, string message, string acceptText = "Continue", ModernMessageKind kind = ModernMessageKind.Question)
        {
            var dialog = new ModernMessageWindow(heading, message, kind, true, acceptText); SetOwner(dialog, owner); return dialog.ShowOwnerScoped();
        }
        private static void SetOwner(Window dialog, Window owner) { if (owner != null && owner.IsVisible) dialog.Owner = owner; else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen; }
        private bool ShowOwnerScoped()
        {
            // Let WPF provide the modal owner handling. Manually setting the
            // owner window's IsEnabled property propagates the disabled state
            // into every child control and activates their disabled visuals.
            // Some session-tree styles use a light disabled background, which
            // caused the temporary light-theme flash behind this dialog.
            return ShowDialog() == true;
        }
        private void Accept_Click(object sender, RoutedEventArgs e)
        {
            if (confirmation)
                DialogResult = true;
            else
                Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            if (confirmation)
                DialogResult = false;
            else
                Close();
        }
    }
}
