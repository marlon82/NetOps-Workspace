using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace NetOps.Workspace
{
    /// <summary>Session launch orchestration separated from tree and inventory UI behavior.</summary>
    public partial class MainWindow
    {
        private void Connect_Click(object sender, RoutedEventArgs e)
        {
            if (!selectedNodes.Any(node => !node.IsFolder) && (selected == null || selected.IsFolder))
            {
                StatusText.Text = LocalizationService.Format("SelectSession");
                return;
            }

            LaunchSelected(null);
        }

        private async void LaunchSelected(string containingWindow)
        {
            if (sessionLaunchRunning) return;
            var sessions = selectedNodes.Where(node => !node.IsFolder).ToList();
            if (sessions.Count == 0 && selected != null && !selected.IsFolder) sessions.Add(selected);
            if (sessions.Count == 0) return;

            if (sessions.Any(node => node.Protocol != 3) && !await AcliSetupCoordinator.EnsureInstalledAsync(this)) return;

            var orderedSessions = sessions.OrderBy(node => node.FilePath, StringComparer.OrdinalIgnoreCase).ToList();
            sessionLaunchRunning = true;
            try
            {
                for (var index = 0; index < orderedSessions.Count; index++)
                {
                    var windowName = ResolveContainingWindow(orderedSessions[index], containingWindow);
                    StatusText.Text = LocalizationService.Format("Launching", index + 1, orderedSessions.Count, windowName);
                    await LaunchSessionAsync(orderedSessions[index], windowName);

                    // ConsoleZ needs more startup time; integrated terminal tabs can be created quickly.
                    if (index < orderedSessions.Count - 1) await Task.Delay(AppSettings.Load().TerminalEngine == "Integrated" ? 150 : 1000);
                }
                var destinations = orderedSessions.Select(node => ResolveContainingWindow(node, containingWindow)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var destination = string.Join(", ", destinations);
                StatusText.Text = LocalizationService.Format(orderedSessions.Count == 1 ? "LaunchedOne" : "LaunchedMany", orderedSessions.Count == 1 ? new object[] { destination } : new object[] { orderedSessions.Count, destination });
            }
            finally
            {
                sessionLaunchRunning = false;
            }
        }

        private static string ResolveContainingWindow(SessionNode node, string explicitWindow)
        {
            if (!string.IsNullOrWhiteSpace(explicitWindow)) return explicitWindow.Trim();
            if (!string.IsNullOrWhiteSpace(node?.ContainingWindow)) return node.ContainingWindow.Trim();
            return "ACLI";
        }

        private async Task LaunchSessionAsync(SessionNode node, string containingWindow)
        {
            try
            {
                var values = File.ReadLines(node.FilePath, System.Text.Encoding.Default)
                    .Select(line => new { Line = line, Separator = line.IndexOf('=') }).Where(x => x.Separator > 0)
                    .GroupBy(x => x.Line.Substring(0, x.Separator), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(group => group.Key, group => group.Last().Line.Substring(group.Last().Separator + 1), StringComparer.OrdinalIgnoreCase);
                Func<string, string> value = key => values.TryGetValue(key, out var result) ? result : "";
                int.TryParse(value("profile"), out var profileId);
                var profile = ProfileRepository.Load().FirstOrDefault(item => item.Id == profileId);
                var user = profileId > 0 ? profile?.User ?? "" : value("username");
                var storedPassword = profileId > 0 ? profile?.EncryptedPassword : value("password");
                var password = ProfileRepository.DecryptPassword(storedPassword);
                if (profileId == 0 && !string.IsNullOrEmpty(password) && !string.IsNullOrEmpty(storedPassword) && !storedPassword.StartsWith("DPAPI1:", StringComparison.Ordinal))
                {
                    var lines = File.ReadAllLines(node.FilePath, System.Text.Encoding.Default);
                    for (var index = 0; index < lines.Length; index++) if (lines[index].StartsWith("password=", StringComparison.OrdinalIgnoreCase)) lines[index] = "password=" + ProfileRepository.EncryptPassword(password);
                    File.WriteAllLines(node.FilePath, lines, System.Text.Encoding.Default);
                }
                var interactive = !bool.TryParse(value("interactive"), out var parsedInteractive) || parsedInteractive;
                var sockets = value("sockets");

                var routedEndpoint = await RelayTcpBridge.ResolveAsync(node.Host, node.Port, node.FilePath, default);
                if (node.Protocol == 3)
                {
                    var rdpSettings = AppSettings.Load();
                    if (string.Equals(rdpSettings.RdpEngine, "Integrated", StringComparison.OrdinalIgnoreCase))
                    {
                        if (IntegratedRdpService.TryOpen(node.Name, routedEndpoint.Host, routedEndpoint.Port, user, password, rdpSettings.RdpResolution, out var rdpError))
                        {
                            StatusText.Text = LocalizationService.Format("LaunchedNamed", node.Name, "NetOps RDP");
                            return;
                        }
                        StatusText.Text = LocalizationService.Format("RdpFallback", rdpError);
                    }
                    ApplicationLifetimeService.Register(Process.Start("mstsc.exe", IntegratedRdpService.MstscArguments(routedEndpoint.Host, routedEndpoint.Port, rdpSettings.RdpResolution)), isActiveSession: true);
                    return;
                }

                var terminalServer = node.Protocol == 2 || node.Protocol == 4;
                var mode = terminalServer ? "-nt " : interactive ? "" : "-n ";
                var login = "";
                var usesTerminalServerLookup = terminalServer && !string.IsNullOrWhiteSpace(value("terminalserver"));
                if (usesTerminalServerLookup && RelayRouteResolver.Resolve(node.Host, node.FilePath) != null) throw new InvalidOperationException("Relay terminal-server connections require an explicit host and port.");
                var target = usesTerminalServerLookup ? "trmsrv:" + value("terminalserver") : routedEndpoint.Host;
                if (!string.IsNullOrWhiteSpace(user))
                {
                    if (node.Protocol == 1) login = "-l " + AcliProcessArguments.SshLogin(user, password) + " ";
                    else if (node.Protocol == 0) target = AcliProcessArguments.TelnetTarget(user, password, target);
                }
                var socketArguments = string.IsNullOrWhiteSpace(sockets) ? "" : "-s \"" + sockets.Replace("\"", "\\\"") + "\" ";
                var remoteCommand = mode + (terminalServer ? "" : login + socketArguments) + target + (!usesTerminalServerLookup && routedEndpoint.Port > 0 ? " " + routedEndpoint.Port : "");
                var windowName = string.IsNullOrWhiteSpace(containingWindow) ? "ACLI" : containingWindow;
                if (AppSettings.Load().TerminalEngine == "Integrated") IntegratedTerminalService.Open(windowName, node.Name, remoteCommand, node.Host, string.Join(" ", node.SwitchType, node.SoftwareVersion));
                else AcliProcessArguments.StartConsoleZ(windowName, node.Name, remoteCommand);
                StatusText.Text = LocalizationService.Format("LaunchedNamed", node.Name, windowName);
            }
            catch (Exception ex)
            {
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Launch"), LocalizationService.Format("SessionStartFailed", ex.Message), ModernMessageKind.Error);
            }
        }
    }
}
