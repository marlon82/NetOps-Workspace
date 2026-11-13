using System.Windows;
using System.Windows.Media;

namespace SnmpMibBrowser;

public enum MibMessageKind { Information, Warning, Error, Question }

public partial class MibMessageWindow : Window
{
    private readonly bool _confirmation;

    private MibMessageWindow(string heading, string message, string subtitle, MibMessageKind kind,
        bool confirmation, string acceptText, string cancelText)
    {
        _confirmation = confirmation;
        InitializeComponent();
        WindowHostIntegration.Prepare(this);
        Title = heading;
        HeadingText.Text = heading;
        MessageText.Text = message;
        SubtitleText.Text = subtitle;
        AcceptButton.Content = acceptText;
        CancelButton.Content = cancelText;
        CancelButton.Visibility = confirmation ? Visibility.Visible : Visibility.Collapsed;

        switch (kind)
        {
            case MibMessageKind.Error:
                IconText.Text = "\uEA39";
                IconText.Foreground = new SolidColorBrush(Color.FromRgb(230, 90, 79));
                break;
            case MibMessageKind.Warning:
                IconText.Text = "\uE7BA";
                IconText.Foreground = new SolidColorBrush(Color.FromRgb(240, 170, 55));
                break;
            case MibMessageKind.Question:
                IconText.Text = "\uE897";
                break;
            default:
                IconText.Text = "\uE946";
                break;
        }
    }

    public static void ShowError(Window owner, string heading, string message, string subtitle, string closeText)
    {
        var dialog = new MibMessageWindow(heading, message, subtitle, MibMessageKind.Error, false, closeText, "");
        SetOwner(dialog, owner);
        dialog.ShowDialog();
    }

    public static bool Confirm(Window owner, string heading, string message, string subtitle,
        string acceptText, string cancelText, MibMessageKind kind = MibMessageKind.Warning)
    {
        var dialog = new MibMessageWindow(heading, message, subtitle, kind, true, acceptText, cancelText);
        SetOwner(dialog, owner);
        return dialog.ShowDialog() == true;
    }

    private static void SetOwner(Window dialog, Window owner)
    {
        if (owner?.IsVisible == true) dialog.Owner = owner;
        else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        if (_confirmation) DialogResult = true;
        else Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
