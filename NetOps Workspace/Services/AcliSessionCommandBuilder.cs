using System;

namespace NetOps.Workspace.Services
{
    internal static class AcliSessionCommandBuilder
    {
        public static string Build(
            int protocol,
            bool interactive,
            string user,
            string password,
            string sockets,
            string host,
            int port,
            bool usesTerminalServerLookup = false,
            string terminalServer = null)
        {
            var terminalSession = protocol == 2 || protocol == 4;
            var mode = terminalSession ? "-nt " : interactive ? "" : "-n ";
            var target = usesTerminalServerLookup ? "trmsrv:" + (terminalServer ?? string.Empty) : host ?? string.Empty;

            if (protocol == 1)
            {
                if (string.IsNullOrWhiteSpace(user))
                    throw new InvalidOperationException("The selected SSH profile does not contain a username. Edit the SSH profile and enter a username before connecting.");

                target = "-l " + AcliProcessArguments.SshLogin(user, password) + " " + target;
            }
            else if (protocol == 0 && !string.IsNullOrWhiteSpace(user))
            {
                target = AcliProcessArguments.TelnetTarget(user, password, target);
            }

            var socketArguments = terminalSession || string.IsNullOrWhiteSpace(sockets)
                ? string.Empty
                : "-s \"" + sockets.Replace("\"", "\\\"") + "\" ";
            var portArgument = !usesTerminalServerLookup && port > 0 ? " " + port : string.Empty;
            return mode + socketArguments + target + portArgument;
        }
    }
}
