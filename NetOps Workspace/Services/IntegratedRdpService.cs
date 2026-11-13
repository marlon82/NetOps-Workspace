using System;
using System.Windows;

namespace ACLISessionManager.Wpf.Services
{
    internal static class IntegratedRdpService
    {
        private static RdpWorkspaceWindow window;
        internal static int ActiveSessionCount => window?.ActiveSessionCount ?? 0;

        public static bool TryOpen(string name, string host, int port, string user, string password, string resolution, out string error)
        {
            error = null;
            try
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    if (window == null)
                    {
                        window = new RdpWorkspaceWindow();
                        window.Closed += (_, __) => window = null;
                    }
                    window.AddSession(name, host, port, user, password, resolution);
                    if (!window.IsVisible) window.Show();
                    if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                    window.Activate();
                });
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetBaseException().Message;
                return false;
            }
        }

        public static string MstscArguments(string host, int port, string resolution)
        {
            var arguments = "/v:" + NetworkAddress.Endpoint(host, port);
            if (string.Equals(resolution, "Fullscreen", StringComparison.OrdinalIgnoreCase)) return arguments + " /f";

            var parts = (resolution ?? "").Split('x', StringSplitOptions.TrimEntries);
            if (parts.Length == 2 &&
                int.TryParse(parts[0], out var width) && width >= 200 &&
                int.TryParse(parts[1], out var height) && height >= 200)
                return arguments + $" /w:{width} /h:{height}";

            return arguments;
        }
    }
}
