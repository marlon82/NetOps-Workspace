using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Linq;
using System.Text;

namespace NetOps.Workspace.Services
{
    public static class IntegratedTerminalService
    {
        // Win32::Console::ANSI predates Windows' native VT support and applies a
        // Windows-to-DOS character mapping by default. That mapping corrupts UTF-8
        // received from Linux (especially emoji) before ConPTY can forward it. The
        // integrated terminal already provides native VT processing, so shadow the
        // legacy module with a deliberately empty compatibility module.
        private const string AnsiPassthroughModule = "package Win32::Console::ANSI;\nour $VERSION = 'NetOps-ConPTY';\n1;\n";
        private static readonly Dictionary<string, TerminalWorkspaceWindow> windows = new Dictionary<string, TerminalWorkspaceWindow>(StringComparer.OrdinalIgnoreCase);
        public static IReadOnlyList<string> OpenWindowNames => windows.Where(item => item.Value != null && item.Value.IsLoaded).Select(item => item.Key).ToList();
        internal static int ActiveSessionCount => windows.Values.Where(window => window != null && window.IsLoaded).Sum(window => window.ActiveSessionCount);
        internal static string AcliFolder => AcliInstallationService.FindFolder();
        public static void Open(string groupName, string title, string acliArguments, string logIdentity = null, string deviceDescription = null)
        {
            // "Integrated" is the stable user-facing name. Its implementation is
            // now the raw ConPTY host with ACLI as the connection process.
            NativeTerminalService.OpenAcli(groupName, title, acliArguments, logIdentity, deviceDescription);
        }

        internal static void OpenRaw(string groupName, string title, string command, string workingDirectory, string logIdentity = null, string deviceDescription = null)
        {
            var windowName = string.IsNullOrWhiteSpace(groupName) ? "ACLI" : groupName.Trim();
            Application.Current.Dispatcher.Invoke(() =>
            {
                if (!windows.TryGetValue(windowName, out var window) || !window.IsLoaded) { window = new TerminalWorkspaceWindow(windowName); windows[windowName] = window; }
                window.AddSession(title, command, workingDirectory, logIdentity, deviceDescription, rawTerminal: true);
            });
        }

        private static string EnsureAnsiPassthroughShim()
        {
            try
            {
                var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetOps Workspace", "Runtime", "PerlShims");
                var moduleFolder = Path.Combine(root, "Win32", "Console");
                var modulePath = Path.Combine(moduleFolder, "ANSI.pm");
                Directory.CreateDirectory(moduleFolder);
                if (!File.Exists(modulePath) || !string.Equals(File.ReadAllText(modulePath), AnsiPassthroughModule, StringComparison.Ordinal))
                    File.WriteAllText(modulePath, AnsiPassthroughModule, new UTF8Encoding(false));
                return root;
            }
            catch
            {
                // A read-only profile must not prevent a terminal from opening. In
                // that exceptional case ACLI falls back to its original module.
                return null;
            }
        }

        internal static void WorkspaceClosed(string name, TerminalWorkspaceWindow value) { if (windows.TryGetValue(name, out var current) && ReferenceEquals(current, value)) windows.Remove(name); }

        internal static bool TryRenameWorkspace(string oldName, string newName, TerminalWorkspaceWindow value, out string error)
        {
            newName = newName?.Trim();
            if (string.IsNullOrWhiteSpace(newName))
            {
                error = LocalizationService.Language switch
                {
                    "de" => "Der Fenstername darf nicht leer sein.",
                    "fr" => "Le nom de la fenêtre ne peut pas être vide.",
                    "es" => "El nombre de la ventana no puede estar vacío.",
                    _ => "The window name cannot be empty."
                };
                return false;
            }
            if (string.Equals(oldName, newName, StringComparison.Ordinal))
            {
                error = null;
                return true;
            }
            if (windows.TryGetValue(newName, out var existing) && existing != null && existing.IsLoaded && !ReferenceEquals(existing, value))
            {
                error = LocalizationService.Language switch
                {
                    "de" => $"Ein Integrated-Terminal-Fenster mit dem Namen '{newName}' ist bereits geöffnet.",
                    "fr" => $"Une fenêtre de terminal intégré nommée « {newName} » est déjà ouverte.",
                    "es" => $"Ya hay una ventana de terminal integrado llamada '{newName}' abierta.",
                    _ => $"An Integrated Terminal window named '{newName}' is already open."
                };
                return false;
            }
            if (windows.TryGetValue(oldName, out var current) && ReferenceEquals(current, value))
                windows.Remove(oldName);
            windows[newName] = value;
            error = null;
            return true;
        }
    }
}
