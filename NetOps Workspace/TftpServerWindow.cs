using Microsoft.Win32;
using NetOps.Workspace.Services;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NetOps.Workspace
{
    internal sealed class TftpServerWindow : Window
    {
        readonly TftpServerService server = new(); readonly ObservableCollection<TftpLogEntry> entries = new();
        readonly TextBox folder = new(), port = new() { Text = "69", Width = 80 }; readonly ComboBox address = new() { Width = 170 };
        readonly Button start = new() { Content = "Start server", Padding = new Thickness(14, 8, 14, 8) }, stop = new() { Content = "Stop", Padding = new Thickness(14, 8, 14, 8), IsEnabled = false };
        readonly TextBlock status = new() { Text = "Stopped" };
        public TftpServerWindow()
        {
            Title = "TFTP Server"; Width = 900; Height = 620; MinWidth = 680; MinHeight = 460; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (Brush)Application.Current.FindResource("WindowBrush"); Foreground = (Brush)Application.Current.FindResource("TextBrush"); ThemeWindowManager.Prepare(this);
            folder.Text = Path.Combine(ApplicationDataPath.Root, "TftpRoot"); address.Items.Add("0.0.0.0 (all IPv4 interfaces)"); address.Items.Add("127.0.0.1 (local only)"); address.SelectedIndex = 0;
            Content = Build(); server.Log += item => Dispatcher.Invoke(() => entries.Insert(0, item)); Closed += async (_, __) => await server.DisposeAsync();
        }
        UIElement Build()
        {
            var root = new Grid { Margin = new Thickness(20) }; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition());
            var head = new StackPanel { Margin = new Thickness(0, 0, 0, 16) }; head.Children.Add(new TextBlock { Text = "TFTP Server", FontSize = 25, FontWeight = FontWeights.SemiBold }); head.Children.Add(new TextBlock { Text = "Serve files to network devices and receive uploads in a protected root folder.", Foreground = (Brush)Application.Current.FindResource("SecondaryBrush") }); root.Children.Add(head);
            var settings = new Grid { Margin = new Thickness(0, 0, 0, 14) }; settings.ColumnDefinitions.Add(new ColumnDefinition()); settings.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); settings.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); settings.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            folder.Margin = new Thickness(0, 0, 8, 0); settings.Children.Add(folder); var browse = new Button { Content = "Browse…", Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 14, 0) }; browse.Click += Browse; Grid.SetColumn(browse, 1); settings.Children.Add(browse);
            address.Margin = new Thickness(0, 0, 8, 0); Grid.SetColumn(address, 2); settings.Children.Add(address); Grid.SetColumn(port, 3); settings.Children.Add(port); Grid.SetRow(settings, 1); root.Children.Add(settings);
            var panel = new DockPanel(); Grid.SetRow(panel, 2); var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) }; start.Click += Start; stop.Click += Stop; buttons.Children.Add(start); buttons.Children.Add(stop); buttons.Children.Add(status); DockPanel.SetDock(buttons, Dock.Top); panel.Children.Add(buttons);
            var grid = new DataGrid { ItemsSource = entries, IsReadOnly = true, AutoGenerateColumns = false }; grid.Columns.Add(new DataGridTextColumn { Header = "TIME", Binding = new System.Windows.Data.Binding("Time") { StringFormat = "HH:mm:ss" }, Width = 90 }); grid.Columns.Add(new DataGridTextColumn { Header = "CLIENT", Binding = new System.Windows.Data.Binding("Client"), Width = 170 }); grid.Columns.Add(new DataGridTextColumn { Header = "OPERATION", Binding = new System.Windows.Data.Binding("Operation"), Width = 100 }); grid.Columns.Add(new DataGridTextColumn { Header = "FILE", Binding = new System.Windows.Data.Binding("File"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) }); grid.Columns.Add(new DataGridTextColumn { Header = "STATUS", Binding = new System.Windows.Data.Binding("Status"), Width = 180 }); panel.Children.Add(grid); root.Children.Add(panel); return root;
        }
        async void Start(object sender, RoutedEventArgs e) { try { if (!int.TryParse(port.Text, out var number)) throw new InvalidDataException("Enter a valid UDP port."); var ip = address.SelectedIndex == 1 ? IPAddress.Loopback : IPAddress.Any; await server.StartAsync(folder.Text, ip, number); start.IsEnabled = false; stop.IsEnabled = true; folder.IsEnabled = port.IsEnabled = address.IsEnabled = false; status.Text = "Running on UDP " + number; } catch (Exception ex) { ModernMessageWindow.ShowMessage(this, Title, ex.Message, ModernMessageKind.Error); } }
        async void Stop(object sender, RoutedEventArgs e) { await server.StopAsync(); start.IsEnabled = true; stop.IsEnabled = false; folder.IsEnabled = port.IsEnabled = address.IsEnabled = true; status.Text = "Stopped"; }
        void Browse(object sender, RoutedEventArgs e) { using var dialog = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = folder.Text, Description = "Select the TFTP root folder" }; if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK) folder.Text = dialog.SelectedPath; }
    }
}
