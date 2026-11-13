using ACLISessionManager.Wpf.Services;
using System;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace ACLISessionManager.Wpf
{
    public static class ThemeWindowManager
    {
        private sealed class PreparedMarker { }
        private static readonly ConditionalWeakTable<Window, PreparedMarker> Prepared = new();
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref uint v, int s);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        const uint SwpNoSize = 0x0001;
        const uint SwpNoMove = 0x0002;
        const uint SwpNoZOrder = 0x0004;
        const uint SwpNoActivate = 0x0010;
        const uint SwpFrameChanged = 0x0020;

        /// <summary>
        /// Prepares a window before Show/ShowDialog creates its first visible frame.
        /// Call this directly after InitializeComponent in every window constructor.
        /// </summary>
        public static void Prepare(Window w)
        {
            if (w == null) return;
            if (Prepared.TryGetValue(w, out _)) return;
            Prepared.Add(w, new PreparedMarker());

            // Placement and client-area resources do not require an HWND and must
            // be assigned before Show/ShowDialog to avoid a visible position jump
            // or a white first frame.
            WindowPlacementStore.Attach(w);
            AdaptiveWindowSizing.Apply(w);
            w.SetResourceReference(Control.BackgroundProperty, "WindowBrush");
            w.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            w.SourceInitialized += (_, __) => ApplyNativeChrome(w);

            // Also support callers that prepare an already initialized window.
            if (new WindowInteropHelper(w).Handle != IntPtr.Zero)
                ApplyNativeChrome(w);
        }

        public static void Apply(Window w)
        {
            if (w == null) return;
            Prepare(w);
            w.SetResourceReference(Control.BackgroundProperty, "WindowBrush");
            w.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            ApplyNativeChrome(w);
        }

        private static void ApplyNativeChrome(Window w)
        {
            // Tool windows with a dedicated taskbar identity keep their own icon.
            // In particular, the integrated terminal must not inherit the main
            // NetOps Workspace icon when it is opened from topology discovery.
            if (w is not TerminalWorkspaceWindow
                && w is not PingMonitorWindow
                && w is not PortMonitorWindow
                && w is not RdpWorkspaceWindow
                && w is not TopologyDiscoveryWindow
                && w is not ScpFileTransferWindow
                && w is not CommandRunnerWindow
                && w is not BulkDownloadProgressWindow
                && w is not SnmpMibBrowser.MainWindow)
                AccentWindowIconService.Apply(w);
            var handle = new WindowInteropHelper(w).Handle;
            if (handle == IntPtr.Zero) return;
            var dark = Application.Current.Resources.MergedDictionaries[0].Source.OriginalString.Contains("Dark", StringComparison.OrdinalIgnoreCase);
            var value = dark ? 1 : 0;
            var result = DwmSetWindowAttribute(handle, 20, ref value, sizeof(int));
            if (result != 0) DwmSetWindowAttribute(handle, 19, ref value, sizeof(int));
            var caption = dark ? ColorRef(ResourceColor("WindowColor", Color.FromRgb(17, 19, 24))) : 0xFFFFFFFFu;
            var text = dark ? ColorRef(ResourceColor("TextBrush", Color.FromRgb(242, 244, 248))) : 0xFFFFFFFFu;
            DwmSetWindowAttribute(handle, 35, ref caption, sizeof(uint));
            DwmSetWindowAttribute(handle, 36, ref text, sizeof(uint));
            // Windows 10 and Windows Server 2019 can defer repainting the
            // non-client frame after DWMWA_USE_IMMERSIVE_DARK_MODE is changed.
            // Recalculate the frame immediately so the title bar never remains
            // white while the window body has already switched to the dark theme.
            SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0,
                SwpNoSize | SwpNoMove | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
            DwmFlush();
        }

        static Color ResourceColor(string key, Color fallback)
        {
            var value = Application.Current.TryFindResource(key);
            return value is Color color ? color : value is SolidColorBrush brush ? brush.Color : fallback;
        }

        static uint ColorRef(Color color) => (uint)(color.R | (color.G << 8) | (color.B << 16));

        public static void ApplyAll()
        {
            foreach (Window w in Application.Current.Windows)
            {
                Apply(w);

                if (w is SnmpMibBrowser.MainWindow mibBrowser)
                    mibBrowser.RefreshHostThemeResources();

                // The integrated MIB browser owns its text and localization. Its MIB tree can
                // contain tens of thousands of explicit TreeViewItems, so running the generic
                // NetOps localization walker here makes a simple theme change block the UI (and
                // can exhaust the process on especially large MIB libraries). DynamicResource
                // bindings still update the complete browser when the application theme changes.
                if (w is not SnmpMibBrowser.MainWindow)
                    LocalizationService.Apply(w);

                if (w is TerminalWorkspaceWindow terminal) terminal.RefreshTerminalThemes();
                if (w is TopologyDiscoveryWindow topology) topology.RefreshTopologyTheme();
            }
        }
    }
}
