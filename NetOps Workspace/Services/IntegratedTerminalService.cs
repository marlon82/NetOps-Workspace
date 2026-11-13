using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Linq;
using System.Text;

namespace ACLISessionManager.Wpf.Services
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
            AcliSocketPreflight.EnsureAvailableMappings();
            // ConPTY only hosts the terminal. The initial-login timer belongs to
            // ACLI and must be applied before its process is started.
            try { AcliIniService.ApplyLoginTimeout(AppSettings.Load().AcliLoginTimeoutSeconds); }
            catch { /* Do not block terminal launch when an external INI is read-only. */ }
            var acliFolder = AcliInstallationService.FindFolder();
            if (string.IsNullOrWhiteSpace(acliFolder)) throw new FileNotFoundException("ACLI Terminal was not found. Install lgastevens/ACLI-terminal or configure ACLIDIR.");
            var perl = Path.Combine(acliFolder, "Perl", "bin", "perl.exe"); var script = Path.Combine(acliFolder, "acli.pl");
            if (!File.Exists(perl) || !File.Exists(script)) throw new FileNotFoundException("ACLI Terminal was not found. Install lgastevens/ACLI-terminal or configure ACLIDIR.");
            var shimFolder = EnsureAnsiPassthroughShim();
            var includeArgument = string.IsNullOrWhiteSpace(shimFolder) ? "" : " -I" + AcliProcessArguments.Quote(shimFolder);
            var command = AcliProcessArguments.Quote(perl) + includeArgument + " " + AcliProcessArguments.Quote(script) + (string.IsNullOrWhiteSpace(acliArguments) ? "" : " " + acliArguments);
            var windowName = string.IsNullOrWhiteSpace(groupName) ? "ACLI" : groupName.Trim();
            Application.Current.Dispatcher.Invoke(() =>
            {
                if (!windows.TryGetValue(windowName, out var window) || !window.IsLoaded) { window = new TerminalWorkspaceWindow(windowName); windows[windowName] = window; }
                // ACLI and some of its socket/list/tie support expect the installation
                // directory to be the process working directory. User-specific settings
                // are still discovered through the user's profile by ACLI itself.
                window.AddSession(title, command, acliFolder, logIdentity, deviceDescription);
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
    }
}
