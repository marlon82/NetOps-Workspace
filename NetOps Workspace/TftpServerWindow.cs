using Microsoft.Win32;
using NetOps.Workspace.Services;
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace NetOps.Workspace
{
    internal sealed class TftpServerWindow : Window
    {
        readonly TftpServerService server = new(); readonly ObservableCollection<TftpLogEntry> entries = new();
        readonly TextBox folder = new(), port = new() { Text = "69", MinWidth = 100 }; readonly ComboBox address = new();
        readonly Button start = new() { Content = "▶  Start server", Padding = new Thickness(16, 9, 16, 9) }, stop = new() { Content = "■  Stop", Padding = new Thickness(16, 9, 16, 9), IsEnabled = false };
        readonly TextBlock status = new() { Text = "Stopped", FontWeight = FontWeights.SemiBold };
        readonly TextBlock statusDot = new() { Text = "●", Foreground = Brushes.Gray, Margin = new Thickness(0, 0, 7, 0) };
        public TftpServerWindow()
        {
            Title = "TFTP Server"; Width = 1080; Height = 720; MinWidth = 780; MinHeight = 540; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (Brush)Application.Current.FindResource("WindowBrush"); Foreground = (Brush)Application.Current.FindResource("TextBrush"); ThemeWindowManager.Prepare(this);
            folder.Text = Path.Combine(ApplicationDataPath.Root, "TftpRoot"); address.Items.Add("0.0.0.0 (all IPv4 interfaces)"); address.Items.Add("127.0.0.1 (local only)"); address.SelectedIndex = 0;
            Content = Build(); server.Log += item => Dispatcher.BeginInvoke(() => UpdateEntry(item)); Closed += async (_, __) => await server.DisposeAsync();
        }
        UIElement Build()
        {
            var root = new Grid { Margin = new Thickness(22) }; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition());
            var head = new Grid { Margin = new Thickness(0, 0, 0, 18) }; head.ColumnDefinitions.Add(new ColumnDefinition()); head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); var titles = new StackPanel(); titles.Children.Add(new TextBlock { Text = "TFTP Server", FontSize = 28, FontWeight = FontWeights.SemiBold }); titles.Children.Add(new TextBlock { Text = "Securely serve firmware and configuration files to network devices.", Foreground = Secondary(), Margin = new Thickness(0, 5, 0, 0) }); head.Children.Add(titles);
            var badge = new Border { CornerRadius = new CornerRadius(15), Padding = new Thickness(12, 7, 12, 7), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center }; badge.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush"); badge.SetResourceReference(Border.BorderBrushProperty, "BorderBrush"); var badgeContent = new StackPanel { Orientation = Orientation.Horizontal }; badgeContent.Children.Add(statusDot); badgeContent.Children.Add(status); badge.Child = badgeContent; Grid.SetColumn(badge, 1); head.Children.Add(badge); root.Children.Add(head);

            var configuration = new Grid(); configuration.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) }); configuration.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); configuration.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) }); configuration.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); configuration.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(.55, GridUnitType.Star) }); configuration.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); configuration.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var folderPanel = Field("TFTP ROOT FOLDER", "All client paths are restricted to this folder.", folder); configuration.Children.Add(folderPanel); var browse = Command("Browse…", Browse); browse.Margin = new Thickness(0, 8, 0, 0); folderPanel.Children.Add(browse);
            var addressPanel = Field("LISTEN ADDRESS", "Choose whether other devices can reach this server.", address); Grid.SetColumn(addressPanel, 2); configuration.Children.Add(addressPanel);
            var portPanel = Field("UDP PORT", "Standard TFTP uses port 69.", port); Grid.SetColumn(portPanel, 4); configuration.Children.Add(portPanel);
            var configCard = Card(configuration); Grid.SetRow(configCard, 1); configCard.Margin = new Thickness(0, 0, 0, 16); root.Children.Add(configCard);

            var activity = new Grid(); activity.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); activity.RowDefinitions.Add(new RowDefinition());
            var activityHead = new DockPanel { Margin = new Thickness(0, 0, 0, 12), LastChildFill = false }; var activityTitle = new StackPanel(); activityTitle.Children.Add(new TextBlock { Text = "TRANSFER ACTIVITY", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentBrush") }); activityTitle.Children.Add(new TextBlock { Text = "Uploads, downloads and protocol errors", Foreground = Secondary(), Margin = new Thickness(0, 3, 0, 0) }); DockPanel.SetDock(activityTitle, Dock.Left); activityHead.Children.Add(activityTitle);
            var activityActions = new StackPanel { Orientation = Orientation.Horizontal }; var clear = Command("Clear", (_, __) => entries.Clear()); var open = Command("Open root folder", OpenFolder); activityActions.Children.Add(clear); activityActions.Children.Add(open); DockPanel.SetDock(activityActions, Dock.Right); activityHead.Children.Add(activityActions); activity.Children.Add(activityHead);
            var grid = new DataGrid { ItemsSource = entries, IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column }; grid.Columns.Add(new DataGridTextColumn { Header = "TIME", Binding = new Binding("Time") { StringFormat = "HH:mm:ss" }, Width = 90 }); grid.Columns.Add(new DataGridTextColumn { Header = "CLIENT", Binding = new Binding("Client"), Width = 180 }); grid.Columns.Add(new DataGridTextColumn { Header = "OPERATION", Binding = new Binding("Operation"), Width = 110 }); grid.Columns.Add(new DataGridTextColumn { Header = "FILE", Binding = new Binding("File"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) }); grid.Columns.Add(ProgressColumn()); grid.Columns.Add(new DataGridTextColumn { Header = "STATUS", Binding = new Binding("Status"), Width = 130 }); Grid.SetRow(grid, 1); activity.Children.Add(grid); var activityCard = Card(activity); Grid.SetRow(activityCard, 2); root.Children.Add(activityCard);
            start.SetResourceReference(StyleProperty, "PrimaryButton"); stop.SetResourceReference(StyleProperty, "CommandButton"); start.Click += Start; stop.Click += Stop; var controls = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom }; start.Margin = new Thickness(0, 0, 0, 7); controls.Children.Add(start); controls.Children.Add(stop); Grid.SetColumn(controls, 6); configuration.Children.Add(controls); return root;
        }
        Brush Secondary() => (Brush)Application.Current.FindResource("SecondaryBrush");
        void UpdateEntry(TftpLogEntry item)
        {
            for (var index = 0; index < entries.Count; index++)
                if (entries[index].TransferId == item.TransferId) { entries[index] = item; return; }
            entries.Insert(0, item);
        }
        DataGridTemplateColumn ProgressColumn()
        {
            var template = new DataTemplate();
            var panel = new FrameworkElementFactory(typeof(Grid));
            var bar = new FrameworkElementFactory(typeof(ProgressBar));
            bar.SetValue(FrameworkElement.HeightProperty, 8d); bar.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Bottom);
            bar.SetBinding(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new Binding("ProgressPercent") { Mode = BindingMode.OneWay });
            bar.SetBinding(ProgressBar.IsIndeterminateProperty, new Binding("IsIndeterminate") { Mode = BindingMode.OneWay });
            var text = new FrameworkElementFactory(typeof(TextBlock)); text.SetBinding(TextBlock.TextProperty, new Binding("ProgressText") { Mode = BindingMode.OneWay }); text.SetValue(TextBlock.MarginProperty, new Thickness(0, 0, 0, 9));
            panel.AppendChild(bar); panel.AppendChild(text); template.VisualTree = panel;
            return new DataGridTemplateColumn { Header = "PROGRESS", CellTemplate = template, Width = 210 };
        }
        Border Card(UIElement child) { var card = new Border { Padding = new Thickness(16), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = child }; card.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush"); card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush"); return card; }
        StackPanel Field(string title, string hint, Control control) { var panel = new StackPanel(); panel.Children.Add(new TextBlock { Text = title, FontSize = 10, FontWeight = FontWeights.SemiBold }); panel.Children.Add(new TextBlock { Text = hint, Foreground = Secondary(), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 8) }); panel.Children.Add(control); return panel; }
        Button Command(string text, RoutedEventHandler handler) { var button = new Button { Content = text, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 8, 0) }; button.SetResourceReference(StyleProperty, "CommandButton"); button.Click += handler; return button; }
        async void Start(object sender, RoutedEventArgs e) { try { if (!int.TryParse(port.Text, out var number)) throw new InvalidDataException("Enter a valid UDP port."); var ip = address.SelectedIndex == 1 ? IPAddress.Loopback : IPAddress.Any; await server.StartAsync(folder.Text, ip, number); start.IsEnabled = false; stop.IsEnabled = true; folder.IsEnabled = port.IsEnabled = address.IsEnabled = false; status.Text = "Running · UDP " + number; statusDot.Foreground = (Brush)FindResource("AccentBrush"); } catch (Exception ex) { ModernMessageWindow.ShowMessage(this, Title, ex.Message, ModernMessageKind.Error); } }
        async void Stop(object sender, RoutedEventArgs e) { await server.StopAsync(); start.IsEnabled = true; stop.IsEnabled = false; folder.IsEnabled = port.IsEnabled = address.IsEnabled = true; status.Text = "Stopped"; statusDot.Foreground = Brushes.Gray; }
        void Browse(object sender, RoutedEventArgs e) { using var dialog = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = folder.Text, Description = "Select the TFTP root folder" }; if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK) folder.Text = dialog.SelectedPath; }
        void OpenFolder(object sender, RoutedEventArgs e) { Directory.CreateDirectory(folder.Text); Process.Start(new ProcessStartInfo(folder.Text) { UseShellExecute = true }); }
    }

}
