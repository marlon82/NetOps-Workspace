using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ACLISessionManager.Wpf.Services;

namespace ACLISessionManager.Wpf
{
    public sealed class TopologyLinkEntry
    {
        public string Device { get; set; }
        public string LocalPort { get; set; }
        public string Neighbor { get; set; }
        public string RemotePort { get; set; }
        public string LinkType { get; set; }
        public string DiscoveredVia { get; set; }
        public string Speed { get; set; }
        public string Status { get; set; }
        public bool IsDown { get; set; }
        public string ToolTipText { get; set; }
        public Brush StatusBrush => IsDown
            ? new SolidColorBrush(Color.FromRgb(239, 68, 68))
            : new SolidColorBrush(Color.FromRgb(41, 201, 104));
        public Action<bool> SetHighlighted { get; set; }
    }

    public partial class TopologyLinksWindow : Window
    {
        TopologyLinkEntry highlighted;

        public TopologyLinksWindow(IReadOnlyList<TopologyLinkEntry> links)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            SourceInitialized += (_, __) => ThemeWindowManager.Apply(this);
            LinksGrid.ItemsSource = links;
            SummaryText.Text = links.Count + " discovered link(s) · Move the mouse over a row to highlight it in the topology.";
            Closed += (_, __) => ClearHighlight();
        }

        void Row_MouseEnter(object sender, MouseEventArgs e)
        {
            if (sender is not DataGridRow row || row.Item is not TopologyLinkEntry entry)
                return;
            ClearHighlight();
            highlighted = entry;
            highlighted.SetHighlighted?.Invoke(true);
        }

        void Row_MouseLeave(object sender, MouseEventArgs e)
        {
            if (sender is DataGridRow row && ReferenceEquals(row.Item, highlighted))
                ClearHighlight();
        }

        void LinksGrid_MouseLeave(object sender, MouseEventArgs e) => ClearHighlight();

        void ClearHighlight()
        {
            highlighted?.SetHighlighted?.Invoke(false);
            highlighted = null;
        }

        void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
