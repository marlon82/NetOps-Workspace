using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using NetOpsWorkspace.MacPreview.Models;
using NetOpsWorkspace.MacPreview.Services;
using System.Collections.ObjectModel;

namespace NetOpsWorkspace.MacPreview;

public partial class MainWindow : Window
{
    private SessionRepository repository;
    private SessionNode? selected;
    public ObservableCollection<SessionNode> RootNodes { get; } = new();

    public MainWindow()
    {
        InitializeComponent(); DataContext = this;
        Directory.CreateDirectory(MacPlatformService.DefaultSessionRoot);
        repository = new SessionRepository(LoadConfiguredRoot()); LoadSessions();
    }

    private string ConfigFile => Path.Combine(MacPlatformService.DefaultDataRoot, "session-root.txt");
    private string LoadConfiguredRoot() { try { if (File.Exists(ConfigFile)) { var path = File.ReadAllText(ConfigFile).Trim(); if (Directory.Exists(path)) return path; } } catch { } return MacPlatformService.DefaultSessionRoot; }
    private void LoadSessions()
    {
        var previous = selected?.FilePath; var nodes = repository.Load(SearchBox?.Text);
        RootNodes.Clear(); foreach (var node in nodes) RootNodes.Add(node);
        var all = Flatten(RootNodes).ToList(); selected = all.FirstOrDefault(n => string.Equals(n.FilePath, previous, StringComparison.OrdinalIgnoreCase));
        var sessions = all.Count(n => !n.IsFolder); OverviewSessionCount.Text = sessions.ToString(); OverviewFolderCount.Text = all.Count(n => n.IsFolder).ToString(); CountText.Text = $"{sessions} devices"; StatusText.Text = repository.Root; ShowNode(selected);
    }
    private static IEnumerable<SessionNode> Flatten(IEnumerable<SessionNode> nodes) { foreach (var node in nodes) { yield return node; foreach (var child in Flatten(node.Children)) yield return child; } }
    private static IEnumerable<SessionNode> Sessions(SessionNode folder) => Flatten(folder.Children).Where(node => !node.IsFolder);
    private string RelativeFolder(SessionNode? node)
    {
        var folder = node?.IsFolder == true ? node.FilePath : Path.GetDirectoryName(node?.FilePath ?? "") ?? repository.Root;
        var relative = Path.GetRelativePath(repository.Root, folder); return relative == "." ? "" : relative;
    }
    private void ShowNode(SessionNode? node)
    {
        OverviewPanel.IsVisible = node == null; DevicePanel.IsVisible = node?.IsFolder == false; FolderPanel.IsVisible = node?.IsFolder == true;
        if (node == null) { HeroTitle.Text = "Infrastructure inventory"; HeroSubtitle.Text = "Create a session or choose an existing item."; return; }
        HeroTitle.Text = node.Name;
        if (node.IsFolder) { var sessions = Sessions(node).OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); var folders = Flatten(node.Children).Count(item => item.IsFolder); HeroSubtitle.Text = $"Recursive contents · {sessions.Count} sessions · {folders} folders"; FolderSummary.Text = $"{sessions.Count} sessions"; FolderSessions.ItemsSource = sessions; }
        else { HeroSubtitle.Text = "Ready to connect to this device."; HostValue.Text = $"{node.Host}:{node.Port}"; ProtocolValue.Text = node.ProtocolName; DeviceTypeValue.Text = Empty(node.DeviceType); VersionValue.Text = Empty(node.Version); LocationValue.Text = Empty(node.Location); UptimeValue.Text = Empty(node.Uptime); }
    }
    private static string Empty(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value;
    private IReadOnlyList<SessionNode> Targets()
    {
        if (FolderSessions.IsVisible && FolderSessions.SelectedItems is { Count: > 0 } items) return items.Cast<SessionNode>().ToList();
        if (selected?.IsFolder == true) return Sessions(selected).ToList(); return selected == null ? [] : [selected];
    }

    private void SessionTree_SelectionChanged(object? sender, SelectionChangedEventArgs e) { selected = SessionTree.SelectedItem as SessionNode; ShowNode(selected); }
    private void Search_TextChanged(object? sender, TextChangedEventArgs e) => LoadSessions();
    private void ClearSearch_Click(object? sender, RoutedEventArgs e) => SearchBox.Text = "";
    private void Refresh_Click(object? sender, RoutedEventArgs e) => LoadSessions();
    private void OpenData_Click(object? sender, RoutedEventArgs e) => MacPlatformService.OpenFolder(repository.Root);
    private async void ChooseFolder_Click(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Choose the NetOps Workspace sessions folder", AllowMultiple = false }); var path = folders.FirstOrDefault()?.Path.LocalPath; if (string.IsNullOrWhiteSpace(path)) return;
        Directory.CreateDirectory(MacPlatformService.DefaultDataRoot); File.WriteAllText(ConfigFile, path); repository = new SessionRepository(path); selected = null; LoadSessions();
    }
    private async void NewSession_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new SessionEditorWindow(null, RelativeFolder(selected)); if (await dialog.ShowDialog<bool>(this)) { repository.Save(dialog.Result, dialog.RelativeFolder); LoadSessions(); StatusText.Text = $"Session '{dialog.Result.Name}' created."; }
    }
    private async void NewFolder_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new PromptWindow("New folder"); if (await dialog.ShowDialog<bool>(this)) { repository.CreateFolder(RelativeFolder(selected), dialog.Value); LoadSessions(); StatusText.Text = $"Folder '{dialog.Value}' created."; }
    }
    private async void Edit_Click(object? sender, RoutedEventArgs e)
    {
        if (selected == null || selected.IsFolder) { StatusText.Text = "Select one session to edit."; return; }
        var original = selected.FilePath; var dialog = new SessionEditorWindow(selected, RelativeFolder(selected)); if (await dialog.ShowDialog<bool>(this)) { repository.Save(dialog.Result, dialog.RelativeFolder, original); selected = dialog.Result; LoadSessions(); StatusText.Text = $"Session '{dialog.Result.Name}' saved."; }
    }
    private void Clone_Click(object? sender, RoutedEventArgs e)
    {
        if (selected == null || selected.IsFolder) { StatusText.Text = "Select one session to clone."; return; } var clone = repository.Clone(selected); LoadSessions(); StatusText.Text = $"Session cloned as '{clone.Name}'.";
    }
    private async void Delete_Click(object? sender, RoutedEventArgs e)
    {
        if (selected == null) { StatusText.Text = "Select a session or folder to delete."; return; }
        var message = selected.IsFolder ? $"Delete folder '{selected.Name}' and all contained sessions?" : $"Delete session '{selected.Name}'?";
        if (await new ConfirmWindow("Delete item?", message).ShowDialog<bool>(this)) { repository.Delete(selected); selected = null; LoadSessions(); StatusText.Text = "Item deleted."; }
    }
    private void Launch_Click(object? sender, RoutedEventArgs e) { foreach (var node in Targets()) MacPlatformService.Launch(node); }
    private void Ping_Click(object? sender, RoutedEventArgs e) { foreach (var node in Targets()) MacPlatformService.Ping(node.Host); }
    private void Web_Click(object? sender, RoutedEventArgs e) { foreach (var node in Targets()) { var scheme = node.UseHttps ? "https" : "http"; var defaultPort = node.UseHttps ? 443 : 80; MacPlatformService.OpenUrl($"{scheme}://{node.Host}{(node.HttpsPort == defaultPort ? "" : ":" + node.HttpsPort)}"); } }
    private void Transfer_Click(object? sender, RoutedEventArgs e) { foreach (var node in Targets().Where(node => node.Protocol == 1)) MacPlatformService.FileTransfer(node); }
    private void Tools_Click(object? sender, RoutedEventArgs e) => new NetworkToolsWindow().Show(this);
    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "Import NetOps session package", AllowMultiple = false, FileTypeFilter = [new FilePickerFileType("NetOps JSON") { Patterns = ["*.json"] }] }); var file = files.FirstOrDefault()?.Path.LocalPath; if (string.IsNullOrWhiteSpace(file)) return;
        try { var count = repository.ImportJson(file); LoadSessions(); StatusText.Text = $"Imported {count} sessions."; } catch (Exception ex) { StatusText.Text = "Import failed: " + ex.Message; }
    }
    private async void Export_Click(object? sender, RoutedEventArgs e)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new() { Title = "Export sessions", SuggestedFileName = "NetOps-sessions.json", FileTypeChoices = [new FilePickerFileType("JSON package") { Patterns = ["*.json"] }, new FilePickerFileType("CSV inventory") { Patterns = ["*.csv"] }] }); var path = file?.Path.LocalPath; if (string.IsNullOrWhiteSpace(path)) return;
        try { if (Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase)) repository.ExportCsv(path); else repository.ExportJson(path); StatusText.Text = "Session inventory exported."; } catch (Exception ex) { StatusText.Text = "Export failed: " + ex.Message; }
    }
}
