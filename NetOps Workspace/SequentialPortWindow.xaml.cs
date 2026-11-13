using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace ACLISessionManager.Wpf
{
    public partial class SequentialPortWindow : Window
    {
        private readonly ObservableCollection<SequentialPortRow> rows = new ObservableCollection<SequentialPortRow>();
        public int StartPort { get; private set; }

        public SequentialPortWindow(IReadOnlyList<SessionNode> sessions)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            for (var index = 0; index < sessions.Count; index++) rows.Add(new SequentialPortRow { Order = index + 1, Name = sessions[index].Name, CurrentPort = sessions[index].Port });
            PreviewGrid.ItemsSource = rows;
            UpdatePreview();
        }

        private void StartPort_TextChanged(object sender, TextChangedEventArgs e) => UpdatePreview();

        private void UpdatePreview()
        {
            // TextChanged fires while InitializeComponent is still constructing the
            // visual tree. Do not access controls that have not been created yet.
            if (rows == null || StartPortBox == null || ApplyButton == null || ValidationText == null || RangeText == null || PreviewGrid == null) return;
            var valid = int.TryParse(StartPortBox.Text, out var start) && start >= 1 && start + rows.Count - 1 <= 65535;
            ApplyButton.IsEnabled = valid;
            ValidationText.Text = valid ? "" : LocalizationService.Format("SequentialPortInvalid", 65535 - rows.Count + 1);
            if (!valid) { RangeText.Text = ""; return; }
            StartPort = start;
            for (var index = 0; index < rows.Count; index++) rows[index].NewPort = start + index;
            PreviewGrid.Items.Refresh();
            RangeText.Text = LocalizationService.Format("SequentialPortRange", rows.Count, start, start + rows.Count - 1);
        }

        private void Apply_Click(object sender, RoutedEventArgs e) { UpdatePreview(); if (ApplyButton.IsEnabled) DialogResult = true; }
        private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    }

    public sealed class SequentialPortRow
    {
        public int Order { get; set; }
        public string Name { get; set; }
        public int CurrentPort { get; set; }
        public int NewPort { get; set; }
    }
}
