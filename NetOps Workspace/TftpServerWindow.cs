using Microsoft.Win32;
using NetOps.Workspace.Services;
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace NetOps.Workspace
{
    internal sealed class TftpServerWindow : Window
    {
        readonly TftpServerService server = new(); readonly ObservableCollection<TftpLogEntry> entries = new(); readonly ObservableCollection<TftpFileEntry> files = new();
        readonly TextBox folder = new(), port = new() { Text = "69", MinWidth = 100 }; readonly ComboBox address = new();
        readonly DataGrid fileGrid = new() { IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column };
        readonly Button refreshInterfaces = new() { Content = "Refresh interfaces", Padding = new Thickness(12, 7, 12, 7) };
        readonly Button start = new() { Content = "▶  Start TFTP server", Padding = new Thickness(16, 9, 16, 9) }, stop = new() { Content = "■  Stop TFTP server", Padding = new Thickness(16, 9, 16, 9), Visibility = Visibility.Collapsed };
        readonly TextBlock status = new() { Text = "TFTP server is stopped", FontWeight = FontWeights.SemiBold };
        readonly TextBlock statusDetails = new() { Text = "Configure the listener and select Start.", FontSize = 11, Margin = new Thickness(0, 2, 0, 0) };
        readonly TextBlock statusDot = new() { Text = "●", Foreground = Brushes.Gray, Margin = new Thickness(0, 0, 7, 0) };
        public TftpServerWindow()
        {
            Title = "TFTP Server"; Width = 1080; Height = 720; MinWidth = 780; MinHeight = 540; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (Brush)Application.Current.FindResource("WindowBrush"); Foreground = (Brush)Application.Current.FindResource("TextBrush"); ThemeWindowManager.Prepare(this);
            folder.Text = Path.Combine(ApplicationDataPath.Root, "TftpRoot"); RefreshInterfaces();
            Content = Build(); server.Log += item => Dispatcher.BeginInvoke(() => UpdateEntry(item)); Loaded += (_, __) => RefreshFiles(); Closed += async (_, __) => await server.DisposeAsync();
        }
        UIElement Build()
        {
            var root = new Grid { Margin = new Thickness(22) }; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition());
            var head = new Grid { Margin = new Thickness(0, 0, 0, 18) }; head.ColumnDefinitions.Add(new ColumnDefinition()); head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); var titles = new StackPanel(); titles.Children.Add(new TextBlock { Text = "TFTP Server", FontSize = 28, FontWeight = FontWeights.SemiBold }); titles.Children.Add(new TextBlock { Text = "Securely serve firmware and configuration files to network devices.", Foreground = Secondary(), Margin = new Thickness(0, 5, 0, 0) }); head.Children.Add(titles);
            var badge = new Border { CornerRadius = new CornerRadius(15), Padding = new Thickness(14, 9, 14, 9), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, MinWidth = 260 }; badge.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush"); badge.SetResourceReference(Border.BorderBrushProperty, "BorderBrush"); var badgeContent = new StackPanel { Orientation = Orientation.Horizontal }; badgeContent.Children.Add(statusDot); var statusText = new StackPanel(); statusText.Children.Add(status); statusDetails.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush"); statusText.Children.Add(statusDetails); badgeContent.Children.Add(statusText); badge.Child = badgeContent; Grid.SetColumn(badge, 1); head.Children.Add(badge); root.Children.Add(head);

            var configuration = new Grid(); configuration.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) }); configuration.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); configuration.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) }); configuration.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); configuration.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(.55, GridUnitType.Star) }); configuration.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); configuration.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var folderPanel = Field("TFTP ROOT FOLDER", "All client paths are restricted to this folder.", folder); configuration.Children.Add(folderPanel); var browse = Command("Browse…", Browse); browse.Margin = new Thickness(0, 8, 0, 0); folderPanel.Children.Add(browse);
            var addressPanel = Field("LISTEN ADDRESS", "Choose whether other devices can reach this server.", address);
            refreshInterfaces.SetResourceReference(StyleProperty, "CommandButton"); refreshInterfaces.Margin = new Thickness(0, 8, 0, 0); refreshInterfaces.HorizontalAlignment = HorizontalAlignment.Left; refreshInterfaces.Click += (_, __) => RefreshInterfaces(); addressPanel.Children.Add(refreshInterfaces);
            Grid.SetColumn(addressPanel, 2); configuration.Children.Add(addressPanel);
            var portPanel = Field("UDP PORT", "Standard TFTP uses port 69.", port); Grid.SetColumn(portPanel, 4); configuration.Children.Add(portPanel);
            var configCard = Card(configuration); Grid.SetRow(configCard, 1); configCard.Margin = new Thickness(0, 0, 0, 16); root.Children.Add(configCard);

            var activity = new Grid(); activity.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); activity.RowDefinitions.Add(new RowDefinition());
            var activityHead = new DockPanel { Margin = new Thickness(0, 0, 0, 12), LastChildFill = false }; var activityTitle = new StackPanel(); activityTitle.Children.Add(new TextBlock { Text = "TRANSFER ACTIVITY", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentBrush") }); activityTitle.Children.Add(new TextBlock { Text = "Uploads, downloads and protocol errors", Foreground = Secondary(), Margin = new Thickness(0, 3, 0, 0) }); DockPanel.SetDock(activityTitle, Dock.Left); activityHead.Children.Add(activityTitle);
            var activityActions = new StackPanel { Orientation = Orientation.Horizontal }; var clear = Command("Clear", (_, __) => entries.Clear()); var open = Command("Open root folder", OpenFolder); activityActions.Children.Add(clear); activityActions.Children.Add(open); DockPanel.SetDock(activityActions, Dock.Right); activityHead.Children.Add(activityActions); activity.Children.Add(activityHead);
            var grid = new DataGrid { ItemsSource = entries, IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column }; grid.Columns.Add(new DataGridTextColumn { Header = "TIME", Binding = new Binding("Time") { StringFormat = "HH:mm:ss" }, Width = 90 }); grid.Columns.Add(new DataGridTextColumn { Header = "CLIENT", Binding = new Binding("Client"), Width = 180 }); grid.Columns.Add(new DataGridTextColumn { Header = "OPERATION", Binding = new Binding("Operation"), Width = 110 }); grid.Columns.Add(new DataGridTextColumn { Header = "FILE", Binding = new Binding("File"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) }); grid.Columns.Add(ProgressColumn()); grid.Columns.Add(new DataGridTextColumn { Header = "STATUS", Binding = new Binding("Status"), Width = 130 }); Grid.SetRow(grid, 1); activity.Children.Add(grid);
            var tabs = new TabControl(); tabs.Items.Add(new TabItem { Header = "Transfer activity", Content = activity }); tabs.Items.Add(new TabItem { Header = "Files", Content = BuildFilesView() });
            var activityCard = Card(tabs); Grid.SetRow(activityCard, 2); root.Children.Add(activityCard);
            start.SetResourceReference(StyleProperty, "PrimaryButton"); stop.SetResourceReference(StyleProperty, "PrimaryButton"); start.Click += Start; stop.Click += Stop; var controls = new Grid { VerticalAlignment = VerticalAlignment.Bottom }; controls.Children.Add(start); controls.Children.Add(stop); Grid.SetColumn(controls, 6); configuration.Children.Add(controls); return root;
        }
        Brush Secondary() => (Brush)Application.Current.FindResource("SecondaryBrush");
        UIElement BuildFilesView()
        {
            var view = new Grid { Margin = new Thickness(0, 12, 0, 0) }; view.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); view.RowDefinitions.Add(new RowDefinition());
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12), LastChildFill = true };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; actions.Children.Add(Command("Refresh", (_, __) => RefreshFiles())); actions.Children.Add(Command("Copy filename", (_, __) => CopySelectedFile(false))); actions.Children.Add(Command("Copy TFTP path", (_, __) => CopySelectedFile(true))); DockPanel.SetDock(actions, Dock.Right); header.Children.Add(actions);
            var description = new StackPanel(); description.Children.Add(new TextBlock { Text = "FILES IN TFTP ROOT", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentBrush") }); description.Children.Add(new TextBlock { Text = "Copy a file name or its relative path for use on a TFTP client.", Foreground = Secondary(), Margin = new Thickness(0, 3, 0, 0) }); header.Children.Add(description); view.Children.Add(header);
            fileGrid.ItemsSource = files; fileGrid.SelectionMode = DataGridSelectionMode.Single; fileGrid.MouseDoubleClick += (_, __) => CopySelectedFile(true);
            fileGrid.Columns.Add(new DataGridTextColumn { Header = "FILE NAME", Binding = new Binding(nameof(TftpFileEntry.Name)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) }); fileGrid.Columns.Add(new DataGridTextColumn { Header = "TFTP PATH", Binding = new Binding(nameof(TftpFileEntry.RelativePath)), Width = new DataGridLength(1.6, DataGridLengthUnitType.Star) }); fileGrid.Columns.Add(new DataGridTextColumn { Header = "SIZE", Binding = new Binding(nameof(TftpFileEntry.SizeText)), Width = 100 }); fileGrid.Columns.Add(new DataGridTextColumn { Header = "MODIFIED", Binding = new Binding(nameof(TftpFileEntry.Modified)) { StringFormat = "yyyy-MM-dd HH:mm" }, Width = 145 });
            Grid.SetRow(fileGrid, 1); view.Children.Add(fileGrid); return view;
        }
        void RefreshFiles()
        {
            files.Clear(); if (!Directory.Exists(folder.Text)) return;
            try
            {
                var rootPath = Path.GetFullPath(folder.Text);
                foreach (var path in Directory.EnumerateFiles(rootPath, "*", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
                {
                    var info = new FileInfo(path); var relative = Path.GetRelativePath(rootPath, path).Replace('\\', '/'); files.Add(new TftpFileEntry(info.Name, relative, info.Length, info.LastWriteTime));
                }
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "TFTP files", ex.Message, ModernMessageKind.Error); }
        }
        void CopySelectedFile(bool relativePath)
        {
            if (fileGrid.SelectedItem is TftpFileEntry selected) Clipboard.SetText(relativePath ? selected.RelativePath : selected.Name);
        }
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
        async void Start(object sender, RoutedEventArgs e) { try { if (!int.TryParse(port.Text, out var number)) throw new InvalidDataException("Enter a valid UDP port."); var option = address.SelectedItem as ListenAddressOption; var ip = option?.Address ?? IPAddress.Any; await server.StartAsync(folder.Text, ip, number); start.Visibility = Visibility.Collapsed; stop.Visibility = Visibility.Visible; folder.IsEnabled = port.IsEnabled = address.IsEnabled = refreshInterfaces.IsEnabled = false; status.Text = "TFTP server is running"; statusDetails.Text = $"{ip}:{number}  •  {folder.Text}"; statusDot.Foreground = (Brush)FindResource("AccentBrush"); } catch (Exception ex) { ModernMessageWindow.ShowMessage(this, Title, ex.Message, ModernMessageKind.Error); } }
        async void Stop(object sender, RoutedEventArgs e) { stop.IsEnabled = false; await server.StopAsync(); stop.IsEnabled = true; stop.Visibility = Visibility.Collapsed; start.Visibility = Visibility.Visible; folder.IsEnabled = port.IsEnabled = address.IsEnabled = refreshInterfaces.IsEnabled = true; status.Text = "TFTP server is stopped"; statusDetails.Text = "Configure the listener and select Start."; statusDot.Foreground = Brushes.Gray; }
        void RefreshInterfaces()
        {
            var selected = (address.SelectedItem as ListenAddressOption)?.Address;
            address.Items.Clear();
            address.Items.Add(new ListenAddressOption(IPAddress.Any, "0.0.0.0 (all IPv4 interfaces)"));
            address.Items.Add(new ListenAddressOption(IPAddress.Loopback, "127.0.0.1 (local only)"));
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    address.Items.Add(new ListenAddressOption(unicast.Address, $"{unicast.Address} ({adapter.Name})"));
                }
            }
            address.SelectedItem = address.Items.Cast<ListenAddressOption>().FirstOrDefault(item => item.Address.Equals(selected)) ?? address.Items[0];
        }
        void Browse(object sender, RoutedEventArgs e) { using var dialog = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = folder.Text, Description = "Select the TFTP root folder" }; if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK) { folder.Text = dialog.SelectedPath; RefreshFiles(); } }
        void OpenFolder(object sender, RoutedEventArgs e) { Directory.CreateDirectory(folder.Text); Process.Start(new ProcessStartInfo(folder.Text) { UseShellExecute = true }); }
    }

    internal sealed record ListenAddressOption(IPAddress Address, string Label)
    {
        public override string ToString() => Label;
    }

    internal sealed record TftpFileEntry(string Name, string RelativePath, long Size, DateTime Modified)
    {
        public string SizeText => Size >= 1024 * 1024 ? $"{Size / 1024d / 1024d:0.##} MB" : Size >= 1024 ? $"{Size / 1024d:0.##} KB" : $"{Size} B";
    }

}
