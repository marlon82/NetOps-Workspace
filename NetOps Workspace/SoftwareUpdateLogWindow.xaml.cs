using Microsoft.Win32;
using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ACLISessionManager.Wpf
{
    internal partial class SoftwareUpdateLogWindow : Window
    {
        private readonly SoftwareUpdateDevice device;
        private bool followOutput = true;
        private bool suppressScrollTracking;
        private bool followScrollPending;
        private bool focusLogAfterFollow;

        public SoftwareUpdateLogWindow(SoftwareUpdateDevice device)
        {
            this.device = device ?? throw new ArgumentNullException(nameof(device));
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            DataContext = device;
            SourceInitialized += (_, __) => ApplyWindowIdentity();
            ContentRendered += (_, __) => ApplyWindowIdentity();
        }

        private void ApplyWindowIdentity()
        {
            ThemeWindowManager.Apply(this);
            TaskbarWindowIdentity.Set(this, "NetOps.Workspace.SoftwareUpdate");
        }

        private void LogBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!followOutput) return;
            ScheduleScrollToLatest(false);
        }

        private void LogBox_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (suppressScrollTracking || e.VerticalChange == 0) return;
            var viewer = e.OriginalSource as ScrollViewer ?? e.Source as ScrollViewer;
            if (viewer == null) return;
            var atBottom = viewer.VerticalOffset >= Math.Max(0, viewer.ScrollableHeight - 2);
            followOutput = atBottom;
            FollowOutputButton.Visibility = atBottom ? Visibility.Collapsed : Visibility.Visible;
        }

        private void FollowOutput_Click(object sender, RoutedEventArgs e)
        {
            followOutput = true;
            FollowOutputButton.Visibility = Visibility.Collapsed;
            ScheduleScrollToLatest(true);
        }

        private void ScheduleScrollToLatest(bool focusLog)
        {
            focusLogAfterFollow |= focusLog;
            if (followScrollPending) return;
            followScrollPending = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!followOutput)
                {
                    followScrollPending = false;
                    focusLogAfterFollow = false;
                    return;
                }

                suppressScrollTracking = true;
                PositionCaretAtEnd();
                LogBox.ScrollToEnd();
                if (focusLogAfterFollow)
                {
                    LogBox.Focus();
                    PositionCaretAtEnd();
                }

                // Text binding, focus and ScrollViewer extent changes are applied in
                // separate WPF layout passes. Scroll once more afterwards so the old
                // caret/selection can never bring the oldest log row back into view.
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (followOutput)
                    {
                        PositionCaretAtEnd();
                        LogBox.ScrollToEnd();
                    }
                    suppressScrollTracking = false;
                    followScrollPending = false;
                    focusLogAfterFollow = false;
                }), DispatcherPriority.ContextIdle);
            }), DispatcherPriority.Loaded);
        }

        private void PositionCaretAtEnd()
        {
            var end = LogBox.Text?.Length ?? 0;
            LogBox.CaretIndex = end;
            LogBox.SelectionLength = 0;
        }

        private void Copy_Click(object sender, RoutedEventArgs e)
        {
            var text = device.LogText ?? string.Empty;
            for (var attempt = 0; attempt < 6; attempt++)
            {
                try { Clipboard.SetText(text); return; }
                catch when (attempt < 5) { Thread.Sleep(80); }
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save software update details",
                Filter = "Log files (*.log)|*.log|Text files (*.txt)|*.txt",
                FileName = $"software-update-{Sanitize(device.Name)}-{DateTime.Now:yyyyMMdd-HHmmss}.log"
            };
            if (dialog.ShowDialog(this) == true) File.WriteAllText(dialog.FileName, device.LogText ?? string.Empty);
        }

        private static string Sanitize(string value)
        {
            foreach (var character in Path.GetInvalidFileNameChars()) value = (value ?? "device").Replace(character, '_');
            return string.IsNullOrWhiteSpace(value) ? "device" : value;
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
