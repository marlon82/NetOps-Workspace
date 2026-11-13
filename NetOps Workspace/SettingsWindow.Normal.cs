using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ACLISessionManager.Wpf
{
    public partial class SettingsWindow
    {
        [DllImport("user32.dll")]
        private static extern bool EnableWindow(IntPtr windowHandle, bool enable);

        private bool normalWindow;
        public bool Saved { get; private set; }
        public static void OpenNormal(Action<SettingsWindow> select, Action saved)
        {
            var existing = Application.Current.Windows.OfType<SettingsWindow>().FirstOrDefault();
            if (existing != null) { select?.Invoke(existing); existing.Closed += (_, __) => { if (existing.Saved) saved?.Invoke(); }; if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal; KeepWorkspaceWindowsInteractive(); existing.Activate(); return; }
            var window = new SettingsWindow { normalWindow = true, Topmost = false, ShowInTaskbar = true, WindowStartupLocation = WindowStartupLocation.CenterScreen };
            // Settings are a modeless application window. In particular, they must
            // never become the owner/modal parent of a terminal or RDP workspace:
            // hosted/native controls can otherwise remain visibly open while their
            // top-level window is disabled by the native window manager.
            window.Owner = null;
            select?.Invoke(window);
            window.Closed += (_, __) => { if (window.Saved) saved?.Invoke(); };
            window.SourceInitialized += (_, __) => KeepWorkspaceWindowsInteractive();
            window.Activated += (_, __) => KeepWorkspaceWindowsInteractive();
            window.Show();
            KeepWorkspaceWindowsInteractive();
        }

        private static void KeepWorkspaceWindowsInteractive()
        {
            foreach (var workspaceWindow in Application.Current.Windows.OfType<Window>()
                         .Where(window => string.Equals(window.GetType().Name, "RdpWorkspaceWindow", StringComparison.Ordinal)
                                       || string.Equals(window.GetType().Name, "TerminalWorkspaceWindow", StringComparison.Ordinal)))
            {
                // Settings are modeless. Keep both WPF input and the underlying native
                // workspace window enabled so an already running terminal/RDP session
                // remains fully interactive while settings are open.
                workspaceWindow.IsEnabled = true;
                var handle = new WindowInteropHelper(workspaceWindow).Handle;
                if (handle != IntPtr.Zero)
                    EnableWindow(handle, true);
            }
        }
    }
}
