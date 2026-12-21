using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NetOps.Workspace.Services;

namespace NetOps.Workspace;

internal sealed class SshFileServerWindow : Window
{
    private const string RuntimeUrl = "https://github.com/drakkan/sftpgo/releases/download/v2.8.0/sftpgo_v2.8.0_windows_portable.zip";
    private const string RuntimeSha256 = "D093D592827998E4A09A5F4040D267839C3D9433E5A2586E485E288862388ADC";
    private static readonly string Runtime = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetOps Workspace", "Runtime", "SFTPGo");
    private static readonly string Executable = Path.Combine(Runtime, "sftpgo.exe");

    private readonly ComboBox address = new();
    private readonly TextBox port = new() { Text = "2222" };
    private readonly TextBox root = new();
    private readonly TextBox user = new() { Text = "netops" };
    private readonly TextBox minutes = new() { Text = "30" };
    private readonly ComboBox access = new() { ItemsSource = new[] { "Download", "Upload", "Upload and download" }, SelectedIndex = 0 };
    private readonly ComboBox mode = new() { ItemsSource = new[] { "SFTP and SCP", "SFTP only" }, SelectedIndex = 0 };
    private readonly PasswordBox password = new();
    private readonly ListBox files = new() { MinHeight = 160 };
    private readonly TextBlock status = new() { Text = "SSH file server is stopped", FontWeight = FontWeights.SemiBold };
    private readonly TextBlock statusDetails = new() { Text = "Configure the listener and select Start.", FontSize = 11, Margin = new Thickness(0, 2, 0, 0) };
    private readonly TextBlock runtimeStatus = new() { FontSize = 11 };
    private readonly ProgressBar runtimeProgress = new() { Height = 7, Margin = new Thickness(0, 9, 0, 0), Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed };
    private readonly System.Windows.Shapes.Ellipse statusDot = new() { Width = 9, Height = 9, Fill = Brushes.Gray, Margin = new Thickness(0, 0, 9, 0) };
    private readonly Button install = new() { Content = "Install SSH File Server Runtime" };
    private readonly Button start = new() { Content = "▶  Start SSH file server" };
    private readonly Button stop = new() { Content = "■  Stop SSH file server", Visibility = Visibility.Collapsed };
    private readonly Button refreshInterfaces = new() { Content = "Refresh interfaces" };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Process server;
    private DateTime deadline;
    private string secretFile;

    public SshFileServerWindow()
    {
        Title = "SSH File Server";
        Width = 980;
        Height = 780;
        MinWidth = 760;
        MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "WindowBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");
        ThemeWindowManager.Prepare(this);
        root.Text = Path.Combine(ApplicationDataPath.Root, "SshFileServerRoot");
        Directory.CreateDirectory(root.Text);
        RefreshInterfaces();
        Content = BuildContent();
        RefreshFiles();
        UpdateRuntimeStatus();
        timer.Tick += (_, _) => CheckServer();
        Closed += (_, _) => StopServer();
    }

    private UIElement BuildContent()
    {
        var content = new StackPanel { Margin = new Thickness(24) };
        var scroll = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        var header = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        titles.Children.Add(new TextBlock { Text = "SSH File Server", FontSize = 28, FontWeight = FontWeights.SemiBold });
        titles.Children.Add(SecondaryText("Temporarily share files with network devices over SFTP or SCP.", 5));
        header.Children.Add(titles);
        var badgeContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        badgeContent.Children.Add(statusDot);
        var badgeText = new StackPanel();
        badgeText.Children.Add(status);
        statusDetails.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        badgeText.Children.Add(statusDetails);
        badgeContent.Children.Add(badgeText);
        var badge = Card(badgeContent, new Thickness(14, 9, 14, 9));
        badge.MinWidth = 285;
        Grid.SetColumn(badge, 1);
        header.Children.Add(badge);
        content.Children.Add(header);

        var settings = new Grid();
        settings.ColumnDefinitions.Add(new ColumnDefinition());
        settings.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        settings.ColumnDefinitions.Add(new ColumnDefinition());
        settings.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        settings.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        settings.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var listenPanel = Field("LISTEN ADDRESS", "Choose the local IPv4 interface used by clients.", address);
        refreshInterfaces.SetResourceReference(StyleProperty, "CommandButton");
        refreshInterfaces.HorizontalAlignment = HorizontalAlignment.Left;
        refreshInterfaces.Margin = new Thickness(0, 8, 0, 0);
        refreshInterfaces.Click += (_, _) => RefreshInterfaces();
        listenPanel.Children.Add(refreshInterfaces);
        settings.Children.Add(listenPanel);
        var portPanel = Field("TCP PORT", "Port 2222 avoids conflicts with the local SSH service.", port);
        Grid.SetColumn(portPanel, 2);
        settings.Children.Add(portPanel);

        var folderPanel = Field("SHARED FOLDER", "Clients are restricted to this folder.", root);
        var choose = Command("Choose folder…", ChooseFolder);
        choose.HorizontalAlignment = HorizontalAlignment.Left;
        choose.Margin = new Thickness(0, 8, 0, 0);
        folderPanel.Children.Add(choose);
        Grid.SetRow(folderPanel, 1);
        settings.Children.Add(folderPanel);
        var account = new Grid();
        account.ColumnDefinitions.Add(new ColumnDefinition());
        account.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        account.ColumnDefinitions.Add(new ColumnDefinition());
        account.Children.Add(Field("USERNAME", "Temporary account name.", user));
        var passwordPanel = Field("TEMPORARY PASSWORD", "At least eight characters; never stored.", password);
        Grid.SetColumn(passwordPanel, 2);
        account.Children.Add(passwordPanel);
        Grid.SetColumn(account, 2);
        Grid.SetRow(account, 1);
        settings.Children.Add(account);

        var transfer = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        transfer.ColumnDefinitions.Add(new ColumnDefinition());
        transfer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        transfer.ColumnDefinitions.Add(new ColumnDefinition());
        transfer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        transfer.ColumnDefinitions.Add(new ColumnDefinition());
        transfer.Children.Add(Field("PROTOCOL", "SCP can be enabled in addition to SFTP.", mode));
        var accessPanel = Field("ACCESS", "Restrict permitted file operations.", access);
        Grid.SetColumn(accessPanel, 2);
        transfer.Children.Add(accessPanel);
        var timeoutPanel = Field("AUTO-STOP", "Minutes; use 0 for manual stop.", minutes);
        Grid.SetColumn(timeoutPanel, 4);
        transfer.Children.Add(timeoutPanel);
        Grid.SetRow(transfer, 2);
        Grid.SetColumnSpan(transfer, 3);
        settings.Children.Add(transfer);
        content.Children.Add(Card(settings, new Thickness(18)));

        var runtime = new Grid { Margin = new Thickness(0, 16, 0, 16) };
        runtime.ColumnDefinitions.Add(new ColumnDefinition());
        runtime.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var runtimeText = new StackPanel();
        runtimeText.Children.Add(new TextBlock { Text = "SSH FILE SERVER RUNTIME", FontSize = 11, FontWeight = FontWeights.SemiBold });
        runtimeStatus.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        runtimeStatus.Margin = new Thickness(0, 4, 0, 0);
        runtimeText.Children.Add(runtimeStatus);
        runtimeText.Children.Add(runtimeProgress);
        runtime.Children.Add(runtimeText);
        install.SetResourceReference(StyleProperty, "CommandButton");
        install.Padding = new Thickness(14, 8, 14, 8);
        install.Click += async (_, _) => await InstallAsync();
        Grid.SetColumn(install, 1);
        runtime.Children.Add(install);
        content.Children.Add(Card(runtime, new Thickness(18)));

        var filesHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var fileActions = new StackPanel { Orientation = Orientation.Horizontal };
        fileActions.Children.Add(Command("Refresh", (_, _) => RefreshFiles()));
        fileActions.Children.Add(Command("Copy filename", (_, _) => CopyFilename()));
        DockPanel.SetDock(fileActions, Dock.Right);
        filesHeader.Children.Add(fileActions);
        var filesTitle = new StackPanel();
        filesTitle.Children.Add(new TextBlock { Text = "SHARED FILES", FontSize = 11, FontWeight = FontWeights.SemiBold });
        filesTitle.Children.Add(SecondaryText("Files currently available in the shared folder.", 3));
        filesHeader.Children.Add(filesTitle);
        var filesPanel = new Grid();
        filesPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        filesPanel.RowDefinitions.Add(new RowDefinition());
        filesPanel.Children.Add(filesHeader);
        Grid.SetRow(files, 1);
        filesPanel.Children.Add(files);
        content.Children.Add(Card(filesPanel, new Thickness(18)));

        var footer = new DockPanel { Margin = new Thickness(0, 18, 0, 0) };
        var close = Command("Close", (_, _) => Close());
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        var controls = new Grid();
        start.SetResourceReference(StyleProperty, "PrimaryButton");
        stop.SetResourceReference(StyleProperty, "PrimaryButton");
        start.Padding = stop.Padding = new Thickness(16, 9, 16, 9);
        start.Click += (_, _) => StartServer();
        stop.Click += (_, _) => StopServer();
        controls.Children.Add(start);
        controls.Children.Add(stop);
        footer.Children.Add(controls);
        content.Children.Add(footer);
        return scroll;
    }

    private async Task InstallAsync()
    {
        if (File.Exists(Executable)) { UpdateRuntimeStatus(); return; }
        install.IsEnabled = false;
        runtimeStatus.Text = "Preparing SFTPGo 2.8.0 download…";
        runtimeProgress.Visibility = Visibility.Visible;
        runtimeProgress.IsIndeterminate = true;
        runtimeProgress.Value = 0;
        var temp = Path.Combine(Runtime, Guid.NewGuid() + ".tmp");
        try
        {
            using var http = new HttpClient();
            using var response = await http.GetAsync(RuntimeUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength;
            runtimeProgress.IsIndeterminate = !total.HasValue || total.Value <= 0;
            using var download = new MemoryStream(total is > 0 and <= int.MaxValue ? (int)total.Value : 0);
            await using (var source = await response.Content.ReadAsStreamAsync())
            {
                var buffer = new byte[128 * 1024];
                long received = 0;
                var shownPercent = -1;
                while (true)
                {
                    var read = await source.ReadAsync(buffer);
                    if (read == 0) break;
                    await download.WriteAsync(buffer.AsMemory(0, read));
                    received += read;
                    if (total is > 0)
                    {
                        var percent = (int)Math.Min(100, received * 100 / total.Value);
                        if (percent != shownPercent)
                        {
                            shownPercent = percent;
                            runtimeProgress.Value = percent;
                            runtimeStatus.Text = $"Downloading SFTPGo 2.8.0…  {percent}%  ({FormatBytes(received)} of {FormatBytes(total.Value)})";
                        }
                    }
                    else runtimeStatus.Text = $"Downloading SFTPGo 2.8.0…  {FormatBytes(received)}";
                }
            }
            var data = download.ToArray();
            runtimeProgress.IsIndeterminate = true;
            runtimeStatus.Text = "Verifying downloaded runtime…";
            if (!Convert.ToHexString(SHA256.HashData(data)).Equals(RuntimeSha256, StringComparison.Ordinal))
                throw new IOException("The downloaded runtime failed checksum verification.");
            using var archive = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
            // The archive also contains x86 and ARM64 executables. The file in the
            // archive root is the x64 build required by the NetOps win-x64 package.
            var entry = archive.GetEntry("sftpgo.exe") ?? throw new IOException("The x64 runtime was not found in the downloaded package.");
            Directory.CreateDirectory(Runtime);
            entry.ExtractToFile(temp, true);
            File.Move(temp, Executable, true);
            UpdateRuntimeStatus();
        }
        catch (Exception ex)
        {
            runtimeStatus.Text = "Installation failed.";
            ModernMessageWindow.ShowMessage(this, "Install SSH File Server Runtime", ex.Message, ModernMessageKind.Error);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            runtimeProgress.IsIndeterminate = false;
            runtimeProgress.Visibility = Visibility.Collapsed;
            install.IsEnabled = !File.Exists(Executable);
        }
    }

    private void StartServer()
    {
        try
        {
            if (server != null) return;
            if (!File.Exists(Executable)) throw new IOException("Install the SSH File Server Runtime first.");
            if (!Directory.Exists(root.Text)) throw new DirectoryNotFoundException("Choose an existing shared folder.");
            if (!int.TryParse(port.Text, out var portNumber) || portNumber is < 1 or > 65535) throw new ArgumentException("Enter a valid TCP port.");
            if (!int.TryParse(minutes.Text, out var duration) || duration is < 0 or > 10080) throw new ArgumentException("Enter an auto-stop value between 0 and 10080 minutes.");
            if (string.IsNullOrWhiteSpace(user.Text)) throw new ArgumentException("Enter a username.");
            if (password.Password.Length < 8) throw new ArgumentException("The temporary password must contain at least eight characters.");
            var shared = Path.GetFullPath(root.Text);
            var relative = Path.GetRelativePath(Runtime, shared);
            if (!relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !Path.IsPathRooted(relative))
                throw new IOException("Choose a shared folder outside the runtime directory.");
            secretFile = Path.Combine(Runtime, Guid.NewGuid() + ".pwd");
            File.WriteAllText(secretFile, password.Password);
            var process = new ProcessStartInfo(Executable) { WorkingDirectory = Runtime, UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in new[] { "portable", "--directory", shared, "--sftpd-port", portNumber.ToString(), "--username", user.Text.Trim(), "--password-file", secretFile, "--permissions", new[] { "list,download", "list,upload", "list,upload,download" }[access.SelectedIndex] })
                process.ArgumentList.Add(argument);
            if (mode.SelectedIndex == 1) { process.ArgumentList.Add("--ssh-commands"); process.ArgumentList.Add(string.Empty); }
            process.Environment["SFTPGO_SFTPD__BINDINGS__0__ADDRESS"] = ((ListenAddressOption)address.SelectedItem).Address.ToString();
            server = Process.Start(process) ?? throw new IOException("The SSH file server process could not be started.");
            deadline = duration == 0 ? DateTime.MaxValue : DateTime.UtcNow.AddMinutes(duration);
            timer.Start();
            SetRunningState(true, $"{address.SelectedItem}:{portNumber}  •  {shared}");
        }
        catch (Exception ex)
        {
            StopServer();
            ModernMessageWindow.ShowMessage(this, "Start SSH File Server", ex.Message, ModernMessageKind.Error);
        }
    }

    private void StopServer()
    {
        timer.Stop();
        try
        {
            if (server != null)
            {
                if (!server.HasExited) { server.Kill(true); server.WaitForExit(3000); }
                server.Dispose();
            }
        }
        catch { }
        finally
        {
            server = null;
            try { if (!string.IsNullOrWhiteSpace(secretFile) && File.Exists(secretFile)) File.Delete(secretFile); } catch { }
            secretFile = null;
            password.Clear();
            SetRunningState(false, "Configure the listener and select Start.");
        }
    }

    private void CheckServer()
    {
        if (server?.HasExited == true) { StopServer(); statusDetails.Text = "The server process stopped unexpectedly."; }
        else if (DateTime.UtcNow >= deadline) StopServer();
    }

    private void SetRunningState(bool running, string details)
    {
        start.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        stop.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        address.IsEnabled = port.IsEnabled = root.IsEnabled = user.IsEnabled = password.IsEnabled = minutes.IsEnabled = access.IsEnabled = mode.IsEnabled = refreshInterfaces.IsEnabled = !running;
        install.IsEnabled = !running && !File.Exists(Executable);
        status.Text = running ? "SSH file server is running" : "SSH file server is stopped";
        statusDetails.Text = details;
        statusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, running ? "AccentBrush" : "SecondaryBrush");
    }

    private void RefreshInterfaces()
    {
        var selected = (address.SelectedItem as ListenAddressOption)?.Address;
        address.Items.Clear();
        address.Items.Add(new ListenAddressOption(IPAddress.Any, "0.0.0.0 (all IPv4 interfaces)"));
        address.Items.Add(new ListenAddressOption(IPAddress.Loopback, "127.0.0.1 (local only)"));
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces().Where(item => item.OperationalStatus == OperationalStatus.Up && item.NetworkInterfaceType != NetworkInterfaceType.Loopback))
            foreach (var item in adapter.GetIPProperties().UnicastAddresses.Where(item => item.Address.AddressFamily == AddressFamily.InterNetwork))
                address.Items.Add(new ListenAddressOption(item.Address, $"{item.Address} ({adapter.Name})"));
        address.SelectedItem = address.Items.Cast<ListenAddressOption>().FirstOrDefault(item => item.Address.Equals(selected)) ?? address.Items[0];
    }

    private void ChooseFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = root.Text, Title = "Select the SSH file server root folder" };
        if (dialog.ShowDialog(this) == true) { root.Text = dialog.FolderName; RefreshFiles(); }
    }

    private void RefreshFiles()
    {
        try { files.ItemsSource = Directory.Exists(root.Text) ? Directory.EnumerateFiles(root.Text).Select(Path.GetFileName).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList() : null; }
        catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Shared files", ex.Message, ModernMessageKind.Error); }
    }

    private void CopyFilename()
    {
        if (files.SelectedItem is string name) Clipboard.SetText(name);
    }

    private void UpdateRuntimeStatus()
    {
        var installed = File.Exists(Executable);
        runtimeStatus.Text = installed ? "Ready • SFTPGo 2.8.0 x64 is installed." : "Not installed • Downloaded securely from the official SFTPGo release when requested.";
        install.Content = installed ? "Runtime installed" : "Install SSH File Server Runtime";
        install.IsEnabled = !installed;
    }

    private static string FormatBytes(long bytes) => bytes >= 1024 * 1024
        ? $"{bytes / 1024d / 1024d:0.0} MB"
        : bytes >= 1024 ? $"{bytes / 1024d:0.0} KB" : $"{bytes} B";

    private Border Card(UIElement child, Thickness padding)
    {
        var card = new Border { Child = child, Padding = padding, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        return card;
    }

    private StackPanel Field(string title, string hint, Control control)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 10, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(SecondaryText(hint, 3, 8));
        panel.Children.Add(control);
        return panel;
    }

    private TextBlock SecondaryText(string text, double top, double bottom = 0)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, bottom) };
        block.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        return block;
    }

    private Button Command(string text, RoutedEventHandler handler)
    {
        var button = new Button { Content = text, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 8, 0) };
        button.SetResourceReference(StyleProperty, "CommandButton");
        button.Click += handler;
        return button;
    }
}
