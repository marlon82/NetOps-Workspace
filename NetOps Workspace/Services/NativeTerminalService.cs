using System;
using System.IO;

namespace NetOps.Workspace.Services
{
    /// <summary>
    /// Hosts ACLI directly in ConPTY while keeping NetOps terminal interpretation
    /// disabled. ACLI owns connection/login; the terminal remains raw.
    /// </summary>
    internal static class NativeTerminalService
    {
        internal static void OpenAcli(string groupName, string title, string acliArguments, string logIdentity = null, string deviceDescription = null)
        {
            AcliSocketPreflight.EnsureAvailableMappings();
            try
            {
                AcliIniService.ApplyLoginTimeout(AppSettings.Load().AcliLoginTimeoutSeconds);
                AcliIniService.ApplyIntegratedInteractiveSessionPolicy();
            }
            catch { /* A read-only external ACLI configuration must not block launch. */ }

            var folder = AcliInstallationService.FindFolder();
            if (string.IsNullOrWhiteSpace(folder))
                throw new FileNotFoundException("ACLI Terminal was not found. Install lgastevens/ACLI-terminal or configure ACLIDIR.");
            var perl = Path.Combine(folder, "Perl", "bin", "perl.exe");
            var script = Path.Combine(folder, "acli.pl");
            if (!File.Exists(perl) || !File.Exists(script))
                throw new FileNotFoundException("ACLI Terminal was not found. Install lgastevens/ACLI-terminal or configure ACLIDIR.");

            var command = AcliProcessArguments.Quote(perl) + " " + AcliProcessArguments.Quote(script)
                + (string.IsNullOrWhiteSpace(acliArguments) ? string.Empty : " " + acliArguments);
            IntegratedTerminalService.OpenRaw(groupName, title, command, folder, logIdentity, deviceDescription);
        }

        internal static void OpenSerial(string groupName, string title, string port, int baud) =>
            OpenAcli(groupName, title, "-n serial:" + port + "@" + baud, port);
    }
}
