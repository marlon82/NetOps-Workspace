using System;
using System.Diagnostics;
using System.Text;

namespace ACLISessionManager.Wpf.Services
{
    internal static class AcliProcessArguments
    {
        // Quote one argument according to the Windows CommandLineToArgvW/CRT rules.
        // This preserves credentials containing ^, ', $, spaces, quotes or slashes.
        public static string Quote(string value)
        {
            value ??= "";
            var result = new StringBuilder("\"");
            var slashes = 0;
            foreach (var character in value)
            {
                if (character == '\\') { slashes++; continue; }
                if (character == '"')
                {
                    result.Append('\\', slashes * 2 + 1).Append('"'); slashes = 0; continue;
                }
                result.Append('\\', slashes).Append(character); slashes = 0;
            }
            result.Append('\\', slashes * 2).Append('"');
            return result.ToString();
        }

        public static string SshLogin(string user, string password)
            => Quote((user ?? "") + (string.IsNullOrEmpty(password) ? "" : ":" + AcliCredentialPassword(password)));

        public static string TelnetTarget(string user, string password, string host)
            => Quote((user ?? "") + (string.IsNullOrEmpty(password) ? "" : ":" + AcliCredentialPassword(password)) + "@" + (host ?? ""));

        private static string AcliCredentialPassword(string password)
        {
            // Match ACLI's own acligui.pl launch format: quote the complete
            // user:password token once. ConsoleZ consumes embedded double quotes,
            // therefore ACLI uses DEL as a transport escape and restores it later.
            return (password ?? "").Replace('"', '\x7f');
        }

        public static void StartConsoleZ(string windowName, string title, string acliCommand)
        {
            AcliSocketPreflight.EnsureAvailableMappings();
            var folder = AcliInstallationService.FindFolder();
            var console = string.IsNullOrWhiteSpace(folder) ? "console.exe" : System.IO.Path.Combine(folder, "Console.exe");
            // The compact embedded ACLI runtime intentionally excludes ConsoleZ.
            // Keep ConsoleZ compatibility for full/external ACLI installations, but
            // transparently use the integrated terminal for the embedded runtime.
            if (!System.IO.File.Exists(console))
            {
                IntegratedTerminalService.Open(windowName ?? "ACLI", title ?? "ACLI", acliCommand ?? "");
                return;
            }
            var start = new ProcessStartInfo(console) { UseShellExecute = false, WindowStyle = ProcessWindowStyle.Normal, WorkingDirectory = folder };
            start.ArgumentList.Add("reuse");
            start.ArgumentList.Add("-i"); start.ArgumentList.Add(windowName ?? "ACLI");
            start.ArgumentList.Add("-w"); start.ArgumentList.Add(windowName ?? "ACLI");
            start.ArgumentList.Add("-n"); start.ArgumentList.Add(title ?? "ACLI");
            start.ArgumentList.Add("-r"); start.ArgumentList.Add(acliCommand ?? "");
            ApplicationLifetimeService.Register(Process.Start(start), isActiveSession: true, isConsoleZ: true);
        }
    }
}
