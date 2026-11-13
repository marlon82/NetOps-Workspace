using NetOps.Workspace.Models;
using Renci.SshNet;
using System;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NetOps.Workspace.Services
{
    internal static class ConfigurationBackupService
    {
        internal static string SuggestedCommand(SessionNode session)
        {
            var type = ((session?.SwitchType ?? string.Empty) + " " + (session?.SoftwareVersion ?? string.Empty)).ToLowerInvariant();
            return type.Contains("exos") || type.Contains("switchengine") || Regex.IsMatch(type, @"\bx\d{3,4}\b")
                ? "show configuration"
                : "show running-config";
        }

        private static string PagingCommand(SessionNode session)
        {
            var type = ((session?.SwitchType ?? string.Empty) + " " + (session?.SoftwareVersion ?? string.Empty)).ToLowerInvariant();
            return type.Contains("exos") || type.Contains("switchengine") || Regex.IsMatch(type, @"\bx\d{3,4}\b")
                ? "disable clipaging"
                : "terminal more disable";
        }

        internal static async Task<string> CaptureAsync(SessionNode session, string requestedCommand, CancellationToken token)
        {
            if (session == null || session.IsFolder || session.Protocol != 1) throw new InvalidOperationException("Configuration Backup requires an SSH session.");
            var credentials = SessionCredentialResolver.Resolve(session);
            if (credentials == null || string.IsNullOrWhiteSpace(credentials.User)) throw new InvalidOperationException("No usable SSH credentials were found for this session.");
            var command = string.IsNullOrWhiteSpace(requestedCommand) ? SuggestedCommand(session) : requestedCommand.Trim();
            var port = session.Port is >= 1 and <= 65535 ? session.Port : 22;
            var endpoint = await RelayTcpBridge.ResolveAsync(session.Host, port, session.FilePath, token);
            return await Task.Run(() =>
            {
                var connection = new PasswordConnectionInfo(endpoint.Host, endpoint.Port, credentials.User, credentials.Password ?? string.Empty) { Timeout = TimeSpan.FromSeconds(25) };
                using var ssh = new SshClient(connection);
                using var abort = token.Register(() => { try { ssh.Dispose(); } catch { } });
                ssh.Connect();
                using var shell = ssh.CreateShellStream("netops-config-backup", 220, 60, 2400, 1400, 1024 * 1024);
                ReadUntilQuiet(shell, TimeSpan.FromSeconds(5), token);
                shell.WriteLine("enable"); shell.Flush();
                var enableOutput = ReadUntilQuiet(shell, TimeSpan.FromSeconds(5), token);
                if (Regex.IsMatch(enableOutput ?? string.Empty, @"(?im)password\s*[:>]\s*$"))
                {
                    shell.WriteLine(credentials.Password ?? string.Empty); shell.Flush();
                    ReadUntilQuiet(shell, TimeSpan.FromSeconds(5), token);
                }
                shell.WriteLine(PagingCommand(session)); shell.Flush();
                ReadUntilQuiet(shell, TimeSpan.FromSeconds(5), token);
                shell.WriteLine(command); shell.Flush();
                var output = ReadUntilQuiet(shell, TimeSpan.FromMinutes(5), token);
                try { ssh.Disconnect(); } catch { }
                output = Regex.Replace(output, "\\x1B(?:[@-Z\\-_]|\\[[0-?]*[ -/]*[@-~])", string.Empty).Replace("\0", string.Empty);
                if (string.IsNullOrWhiteSpace(output)) throw new InvalidOperationException("The device returned no configuration output.");
                return output.Trim() + Environment.NewLine;
            }, token);
        }

        private static string ReadUntilQuiet(ShellStream shell, TimeSpan timeout, CancellationToken token)
        {
            var result = new StringBuilder(); var started = DateTime.UtcNow; var lastData = started;
            while (DateTime.UtcNow - started < timeout)
            {
                token.ThrowIfCancellationRequested();
                var received = false;
                while (shell.DataAvailable) { var value = shell.Read(); if (!string.IsNullOrEmpty(value)) { result.Append(value); received = true; } }
                if (received) lastData = DateTime.UtcNow;
                if (result.Length > 0 && DateTime.UtcNow - lastData > TimeSpan.FromSeconds(2)) break;
                Thread.Sleep(80);
            }
            return result.ToString();
        }
    }
}
