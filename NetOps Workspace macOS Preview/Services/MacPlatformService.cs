using System.Diagnostics;
using NetOpsWorkspace.MacPreview.Models;

namespace NetOpsWorkspace.MacPreview.Services;

public static class MacPlatformService
{
    public static string DefaultDataRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NetOps Workspace");
    public static string DefaultSessionRoot => Path.Combine(DefaultDataRoot, "Sessions");

    public static void OpenUrl(string url) => Start("open", url);
    public static void OpenFolder(string path) => Start("open", path);
    public static void Ping(string host) => OpenTerminal($"ping {Shell(host)}");
    public static void FileTransfer(SessionNode node) => OpenTerminal($"sftp -P {node.Port} {SshTarget(node)}");
    public static void Launch(SessionNode node)
    {
        if (node.Protocol == 0) OpenTerminal($"telnet {Shell(node.Host)} {node.Port}");
        else if (node.Protocol == 3) OpenUrl($"rdp://full%20address=s:{Uri.EscapeDataString(node.Host)}:{node.Port}");
        else OpenTerminal($"ssh -p {node.Port} {SshTarget(node)}");
    }

    public static void OpenTerminal(string command)
    {
        var escaped = command.Replace("\\", "\\\\").Replace("\"", "\\\"");
        Start("osascript", "-e", $"tell application \"Terminal\" to do script \"{escaped}\"");
    }

    private static string Shell(string value) => "'" + (value ?? "").Replace("'", "'\\''") + "'";
    private static string SshTarget(SessionNode node) => Shell(string.IsNullOrWhiteSpace(node.Username) ? node.Host : node.Username.Trim() + "@" + node.Host);
    private static void Start(string file, params string[] arguments)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        Process.Start(start);
    }
}
