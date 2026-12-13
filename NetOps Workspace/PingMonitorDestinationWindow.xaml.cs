using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;

namespace NetOps.Workspace
{
    public partial class PingMonitorDestinationWindow : Window
    {
        private sealed class DestinationChoice
        {
            public string Glyph { get; init; }
            public string Title { get; init; }
            public string Details { get; init; }
            public PingMonitorWindow Window { get; init; }
        }

        public PingMonitorWindow SelectedMonitor => (DestinationList.SelectedItem as DestinationChoice)?.Window;
        public bool CreateNew => DestinationList.SelectedItem is DestinationChoice choice && choice.Window == null;

        public PingMonitorDestinationWindow(IReadOnlyList<PingMonitorWindow> monitors, int pendingTargetCount)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            IntroText.Text = pendingTargetCount == 1
                ? "Choose where the new ping target should be started."
                : $"Choose where the {pendingTargetCount} new ping targets should be started.";

            var choices = monitors.Select((monitor, index) => new DestinationChoice
            {
                Glyph = "\uE95E",
                Title = monitor.HasCustomMonitorName ? monitor.MonitorDisplayName : $"Ping Monitor {index + 1}",
                Details = monitor.DestinationDescription,
                Window = monitor
            }).ToList();
            choices.Add(new DestinationChoice
            {
                Glyph = "\uE710",
                Title = "New Ping Monitor window",
                Details = "Open the targets in a separate window."
            });
            DestinationList.ItemsSource = choices;
            DestinationList.SelectedIndex = 0;
            Loaded += (_, __) => DestinationList.Focus();
        }

        private void Confirm_Click(object sender, RoutedEventArgs e)
        {
            if (DestinationList.SelectedItem == null) return;
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
        private void DestinationList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Confirm_Click(sender, e);
    }
}
