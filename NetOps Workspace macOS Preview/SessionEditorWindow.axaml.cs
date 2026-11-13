using Avalonia.Controls;
using Avalonia.Interactivity;
using NetOpsWorkspace.MacPreview.Models;

namespace NetOpsWorkspace.MacPreview;

public partial class SessionEditorWindow : Window
{
    private readonly SessionNode original;
    public SessionNode Result { get; private set; }
    public string RelativeFolder => FolderBox.Text?.Trim() ?? "";

    public SessionEditorWindow() : this(null, "") { }

    public SessionEditorWindow(SessionNode? session = null, string relativeFolder = "")
    {
        InitializeComponent();
        original = session?.Copy() ?? new SessionNode();
        Result = original.Copy();
        TitleText.Text = session == null ? "New session" : "Edit session";
        NameBox.Text = original.Name; HostBox.Text = original.Host; PortBox.Value = original.Port;
        ProtocolBox.SelectedIndex = original.Protocol switch { 0 => 1, 3 => 2, 2 or 4 => 3, _ => 0 };
        UsernameBox.Text = original.Username; WebSchemeBox.SelectedIndex = original.UseHttps ? 0 : 1; WebPortBox.Value = original.HttpsPort;
        DeviceTypeBox.Text = original.DeviceType; SnmpBox.Text = original.SnmpProfileId; VersionBox.Text = original.Version;
        UptimeBox.Text = original.Uptime; LocationBox.Text = original.Location; FolderBox.Text = relativeFolder == "." ? "" : relativeFolder;
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text) || string.IsNullOrWhiteSpace(HostBox.Text)) { ValidationText.Text = "Name and host are required."; return; }
        Result = new SessionNode
        {
            Name = NameBox.Text.Trim(), Host = HostBox.Text.Trim(), Port = (int)(PortBox.Value ?? 22),
            Protocol = ProtocolBox.SelectedIndex switch { 1 => 0, 2 => 3, 3 => 2, _ => 1 }, Username = UsernameBox.Text?.Trim() ?? "",
            UseHttps = WebSchemeBox.SelectedIndex == 0, HttpsPort = (int)(WebPortBox.Value ?? 443),
            DeviceType = DeviceTypeBox.Text?.Trim() ?? "", SnmpProfileId = SnmpBox.Text?.Trim() ?? "",
            Version = VersionBox.Text?.Trim() ?? "", Uptime = UptimeBox.Text?.Trim() ?? "", Location = LocationBox.Text?.Trim() ?? ""
        };
        Close(true);
    }
    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
