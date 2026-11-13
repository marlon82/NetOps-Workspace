using ACLISessionManager.Wpf.Services;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Media;
using System.Windows.Threading;

namespace ACLISessionManager.Wpf
{
    public partial class RdpWorkspaceWindow : Window
    {
        private bool forceClose;
        internal int ActiveSessionCount => Sessions?.Items.OfType<TabItem>().Select(item => item.Tag as RdpSessionView).Count(view => view?.IsConnected == true) ?? 0;

        public RdpWorkspaceWindow()
        {
            SourceInitialized += (_, __) =>
            {
                ThemeWindowManager.Apply(this);
                TaskbarWindowIdentity.Set(this, "NetOps.Workspace.Rdp");
            };
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            Closing += Window_Closing;
        }

        public void AddSession(string name, string host, int port, string user, string password, string resolution)
        {
            ApplyWindowSize(resolution);
            var view = new RdpSessionView(host, port, user, password, resolution);
            var tab = new TabItem { Content = view, Header = CreateHeader(name, view), Tag = view };
            Sessions.Items.Add(tab);
            Sessions.SelectedItem = tab;
            QueueInitialConnect(tab, view);
            UpdateStatus();
        }

        private void QueueInitialConnect(TabItem tab, RdpSessionView view)
        {
            void QueueAfterLayout()
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
                {
                    if (!Sessions.Items.Contains(tab)) return;
                    try
                    {
                        // AddSession can be called before the workspace is shown.
                        // Measure the real WindowsFormsHost client area only after
                        // WPF has completed its first arrange/render pass.
                        UpdateLayout();
                        view.UpdateLayout();
                        view.SetInitialViewportFromActualSize();
                        view.Connect();
                        UpdateStatus();
                    }
                    catch (Exception ex)
                    {
                        Sessions.Items.Remove(tab);
                        view.Dispose();
                        ShowError(ex);
                        UpdateStatus();
                    }
                }));
            }

            if (IsLoaded) QueueAfterLayout();
            else
            {
                RoutedEventHandler loaded = null;
                loaded = (_, __) => { Loaded -= loaded; QueueAfterLayout(); };
                Loaded += loaded;
            }
        }

        private void ApplyWindowSize(string resolution)
        {
            if (string.Equals(resolution, "Fullscreen", StringComparison.OrdinalIgnoreCase))
            {
                WindowState = WindowState.Maximized;
                return;
            }
            var parts = (resolution ?? string.Empty).Split('x', StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || !int.TryParse(parts[0], out var width) || !int.TryParse(parts[1], out var height)) return;
            WindowState = WindowState.Normal;
            var dpi = VisualTreeHelper.GetDpi(this);
            Width = Math.Min(SystemParameters.WorkArea.Width, Math.Max(MinWidth, width / Math.Max(0.1, dpi.DpiScaleX)));
            Height = Math.Min(SystemParameters.WorkArea.Height, Math.Max(MinHeight, height / Math.Max(0.1, dpi.DpiScaleY)));
        }

        private object CreateHeader(string name, RdpSessionView view)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(name) ? view.Host : name, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            var close = new Button { Content = "×", FontSize = 15, Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(8, 0, -4, 0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), ToolTip = LocalizationService.Text("Close this RDP session") };
            close.Click += (_, e) => { CloseSession(view); e.Handled = true; };
            panel.Children.Add(close);
            return panel;
        }

        private void CloseSession(RdpSessionView view)
        {
            var tab = Sessions.Items.OfType<TabItem>().FirstOrDefault(item => ReferenceEquals(item.Tag, view));
            if (tab == null) return;
            if (view.IsConnected && !ModernMessageWindow.Confirm(this, LocalizationService.Text("Close RDP session"), LocalizationService.Text("This RDP session is still active. Do you really want to close it?"), LocalizationService.Text("Close"), ModernMessageKind.Warning)) return;
            view.Dispose();
            Sessions.Items.Remove(tab);
            UpdateStatus();
        }

        private RdpSessionView Current => (Sessions.SelectedItem as TabItem)?.Tag as RdpSessionView;
        private void Reconnect_Click(object sender, RoutedEventArgs e) { try { Current?.Reconnect(); } catch (Exception ex) { ShowError(ex); } UpdateStatus(); }
        private void Disconnect_Click(object sender, RoutedEventArgs e) { Current?.Disconnect(); UpdateStatus(); }
        private void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        private void Sessions_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateStatus();
        private void UpdateStatus() => StatusText.Text = Sessions.Items.Count == 0 ? LocalizationService.Text("No RDP sessions") : LocalizationService.Format("RdpWorkspaceStatus", Sessions.Items.Count, Current?.Host ?? "—");
        private void ShowError(Exception ex) => ModernMessageWindow.ShowMessage(this, LocalizationService.Text("RDP connection failed"), ex.GetBaseException().Message, ModernMessageKind.Error);

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!forceClose && !ApplicationLifetimeService.IsShuttingDown && AppSettings.Load().ConfirmCloseActiveTerminals && Sessions.Items.OfType<TabItem>().Select(item => item.Tag as RdpSessionView).Any(view => view?.IsConnected == true))
            {
                if (!ModernMessageWindow.Confirm(this, LocalizationService.Text("Close RDP window"), LocalizationService.Text("Active RDP sessions are still open. Do you really want to close the window?"), LocalizationService.Text("Close"), ModernMessageKind.Warning)) { e.Cancel = true; return; }
            }
            forceClose = true;
            foreach (var view in Sessions.Items.OfType<TabItem>().Select(item => item.Tag as RdpSessionView).Where(view => view != null).ToList()) view.Dispose();
        }
    }

    internal sealed class RdpSessionView : UserControl, IDisposable
    {
        private readonly RdpActiveXHost control;
        private readonly string user, password, resolution;
        private readonly DispatcherTimer resizeTimer;
        private bool connected;
        private int lastDesktopWidth, lastDesktopHeight;
        private int resizeRetryCount;
        private int initialViewportWidth, initialViewportHeight;
        private bool initialDisplaySyncPending;
        public string Host { get; }
        public int Port { get; }
        public bool IsConnected
        {
            get
            {
                try { return Convert.ToInt32(control.Client.Connected) != 0; }
                catch { return connected; }
            }
        }

        public RdpSessionView(string host, int port, string user, string password, string resolution)
        {
            Host = host; Port = port > 0 ? port : 3389; this.user = user ?? ""; this.password = password ?? ""; this.resolution = resolution ?? "";
            control = new RdpActiveXHost { Dock = System.Windows.Forms.DockStyle.Fill };
            var formsHost = new WindowsFormsHost { Child = control };
            Content = formsHost;
            resizeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            resizeTimer.Tick += (_, __) => { resizeTimer.Stop(); ApplyDynamicResolution(); };
            SizeChanged += (_, __) => ScheduleDynamicResolution();
            Loaded += (_, __) => ScheduleDynamicResolution();
        }

        public void Connect()
        {
            control.EnsureCreated();
            dynamic client = control.Client;
            client.Server = Host;
            client.UserName = user;
            client.ColorDepth = 32;
            Try(() => client.AdvancedSettings2.RDPPort = Port);
            Try(() => client.AdvancedSettings2.ClearTextPassword = password);
            Try(() => client.AdvancedSettings2.SmartSizing = true);
            Try(() => client.AdvancedSettings2.RedirectClipboard = true);
            Try(() => client.AdvancedSettings7.EnableCredSspSupport = true);
            Try(() => client.AdvancedSettings7.AuthenticationLevel = 2);
            ApplyResolution(client);
            client.Connect();
            connected = true;
            initialDisplaySyncPending = true;
            ScheduleDynamicResolution();
        }

        private void ApplyResolution(dynamic client)
        {
            if (initialViewportWidth >= 200 && initialViewportHeight >= 150)
            {
                Try(() => client.DesktopWidth = initialViewportWidth);
                Try(() => client.DesktopHeight = initialViewportHeight);
                lastDesktopWidth = initialViewportWidth;
                lastDesktopHeight = initialViewportHeight;
                return;
            }
            // Never use the window-size preference as the remote desktop size.
            // Loaded/SizeChanged supplies the exact viewport immediately after
            // the control has been arranged.
            Try(() => client.DesktopWidth = 800);
            Try(() => client.DesktopHeight = 600);
            lastDesktopWidth = 800;
            lastDesktopHeight = 600;
        }

        public void SetInitialViewportSize(int width, int height)
        {
            initialViewportWidth = Math.Max(200, width);
            initialViewportHeight = Math.Max(150, height);
        }

        public void SetInitialViewportFromActualSize()
        {
            UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(this);
            var width = ActualWidth >= 200 ? ActualWidth : RenderSize.Width;
            var height = ActualHeight >= 150 ? ActualHeight : RenderSize.Height;
            SetInitialViewportSize(
                (int)Math.Floor(Math.Max(200, width) * dpi.DpiScaleX),
                (int)Math.Floor(Math.Max(150, height) * dpi.DpiScaleY));
        }

        private void ScheduleDynamicResolution()
        {
            resizeRetryCount = 0;
            resizeTimer.Stop();
            resizeTimer.Start();
        }

        private void ApplyDynamicResolution()
        {
            if (ActualWidth < 200 || ActualHeight < 150) return;
            var dpi = VisualTreeHelper.GetDpi(this);
            var width = Math.Max(200, (int)Math.Floor(ActualWidth * dpi.DpiScaleX));
            var height = Math.Max(150, (int)Math.Floor(ActualHeight * dpi.DpiScaleY));
            var physicalWidth = (uint)Math.Max(1, Math.Round(width / dpi.PixelsPerInchX * 25.4));
            var physicalHeight = (uint)Math.Max(1, Math.Round(height / dpi.PixelsPerInchY * 25.4));
            if (!initialDisplaySyncPending && width == lastDesktopWidth && height == lastDesktopHeight) return;
            dynamic client = control.Client;
            if (!IsConnected)
            {
                Try(() => client.DesktopWidth = width);
                Try(() => client.DesktopHeight = height);
                if (connected && resizeRetryCount++ < 12) resizeTimer.Start();
                return;
            }
            resizeRetryCount = 0;
            var updated = false;
            try
            {
                client.UpdateSessionDisplaySettings((uint)width, (uint)height, physicalWidth, physicalHeight, 0u, 100u, 100u);
                updated = true;
            }
            catch
            {
                try { client.Reconnect((uint)width, (uint)height); updated = true; }
                catch { Try(() => client.AdvancedSettings2.SmartSizing = true); }
            }
            if (updated)
            {
                lastDesktopWidth = width;
                lastDesktopHeight = height;
                initialDisplaySyncPending = false;
                resizeRetryCount = 0;
            }
            else if (initialDisplaySyncPending && resizeRetryCount++ < 12)
                resizeTimer.Start();
        }

        public void Reconnect() { Disconnect(); Connect(); }
        public void Disconnect() { try { if (IsConnected) control.Client.Disconnect(); } catch { } connected = false; initialDisplaySyncPending = false; }
        public void Dispose() { resizeTimer.Stop(); Disconnect(); control.Dispose(); }
        private static void Try(Action action) { try { action(); } catch { } }
    }

    internal sealed class RdpActiveXHost : System.Windows.Forms.AxHost
    {
        public RdpActiveXHost() : base(ResolveClassId()) { }
        public dynamic Client => GetOcx();
        public void EnsureCreated() { if (!IsHandleCreated) CreateControl(); }

        private static string ResolveClassId()
        {
            foreach (var progId in new[] { "MsTscAx.MsTscAx.12", "MsTscAx.MsTscAx.11", "MsTscAx.MsTscAx.10", "MsTscAx.MsTscAx.9", "MsTscAx.MsTscAx.8", "MsTscAx.MsTscAx" })
            {
                var type = Type.GetTypeFromProgID(progId, false);
                if (type != null) return type.GUID.ToString("B");
            }
            throw new NotSupportedException(LocalizationService.Text("The Microsoft Remote Desktop control is not installed on this Windows system."));
        }
    }
}
