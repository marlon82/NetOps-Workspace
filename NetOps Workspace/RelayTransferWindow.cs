using ACLISessionManager.Wpf.Services;
using Microsoft.Win32;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ACLISessionManager.Wpf
{
    internal sealed class RelayTransferWindow : Window
    {
        readonly bool import;
        readonly RelayProfile exportProfile;
        readonly TextBox file = new() { IsReadOnly = true };
        readonly PasswordBox password = new();
        readonly PasswordBox confirm = new();
        readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
        readonly ProgressBar progress = new() { IsIndeterminate = true, Height = 7, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0) };
        readonly Button action = new(), cancel = new() { Content = "Cancel" };
        bool busy;
        bool completed;

        public RelayProfile ImportedProfile { get; private set; }
        public bool ConnectionTestSucceeded { get; private set; }

        public RelayTransferWindow(RelayProfile profile = null)
        {
            import = profile == null;
            exportProfile = profile;
            Title = import ? "Import Relay package" : "Export Relay package";
            Width = 650; Height = import ? 490 : 535; MinWidth = 570; MinHeight = 430;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "WindowBrush");
            SetResourceReference(ForegroundProperty, "TextBrush");
            ThemeWindowManager.Prepare(this);
            SourceInitialized += (_, __) => ThemeWindowManager.Apply(this);
            Closing += (_, args) => { if (busy) args.Cancel = true; };

            var root = new Grid { Margin = new Thickness(26) };
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = import ? "Import Relay" : "Export Relay", FontSize = 26, FontWeight = FontWeights.SemiBold });
            var subtitle = new TextBlock
            {
                Text = import
                    ? "Import an encrypted Relay profile and its client certificate."
                    : "Create an encrypted package containing this Relay profile and its client certificate.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 18)
            };
            subtitle.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            body.Children.Add(subtitle);

            var card = new StackPanel();
            if (!import)
            {
                AddSummary(card, "Relay", exportProfile.Name);
                AddSummary(card, "Relay API", exportProfile.ApiUrl);
            }
            AddField(card, import ? "RELAY PACKAGE" : "SAVE PACKAGE AS", FileRow());
            AddField(card, "PACKAGE PASSWORD (AT LEAST 10 CHARACTERS)", password);
            if (!import) AddField(card, "CONFIRM PACKAGE PASSWORD", confirm);
            var border = new Border { Child = card, Padding = new Thickness(16), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10) };
            border.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush");
            border.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            body.Children.Add(border);
            body.Children.Add(progress);
            body.Children.Add(status);
            root.Children.Add(body);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            cancel.Padding = new Thickness(14, 7, 14, 7);
            cancel.Click += (_, __) => Close();
            action.Content = import ? "Import Relay" : "Export Relay";
            action.Padding = new Thickness(14, 7, 14, 7); action.Margin = new Thickness(8, 0, 0, 0);
            action.SetResourceReference(StyleProperty, "PrimaryButton");
            action.Click += async (_, __) => await ExecuteAsync();
            buttons.Children.Add(cancel); buttons.Children.Add(action);
            Grid.SetRow(buttons, 1); root.Children.Add(buttons);
            Content = root;
        }

        UIElement FileRow()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            file.Height = 36; file.Padding = new Thickness(10, 5, 10, 5); file.VerticalContentAlignment = VerticalAlignment.Center;
            grid.Children.Add(file);
            var browse = new Button { Content = "Browse...", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 6, 12, 6), MinWidth = 95 };
            browse.SetResourceReference(StyleProperty, "CommandButton");
            browse.Click += (_, __) => Browse();
            Grid.SetColumn(browse, 1); grid.Children.Add(browse);
            return grid;
        }

        void Browse()
        {
            if (import)
            {
                var dialog = new OpenFileDialog { Filter = "NetOps Relay package (*.netopsrelay)|*.netopsrelay|All files (*.*)|*.*", CheckFileExists = true };
                if (dialog.ShowDialog(this) == true) file.Text = dialog.FileName;
            }
            else
            {
                var safeName = string.Join("-", (exportProfile.Name ?? "Relay").Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
                var dialog = new SaveFileDialog { Filter = "NetOps Relay package (*.netopsrelay)|*.netopsrelay", DefaultExt = ".netopsrelay", AddExtension = true, FileName = safeName + "-" + DateTime.Now.ToString("yyyyMMdd") };
                if (dialog.ShowDialog(this) == true) file.Text = dialog.FileName;
            }
        }

        async Task ExecuteAsync()
        {
            if (completed) { Close(); return; }
            status.Text = string.Empty;
            // Capture every value owned by a WPF control before entering Task.Run.
            // Accessing TextBox.Text or PasswordBox.Password from the worker thread
            // throws "The calling thread cannot access this object...".
            var packagePath = file.Text;
            var packagePassword = password.Password;
            var confirmedPassword = confirm.Password;
            if (string.IsNullOrWhiteSpace(packagePath)) { status.Text = import ? "Select a Relay package to import." : "Select where the Relay package should be saved."; return; }
            if (packagePassword.Length < 10) { status.Text = "The package password must contain at least 10 characters."; return; }
            if (!import && packagePassword != confirmedPassword) { status.Text = "The passwords do not match."; return; }
            try
            {
                SetBusy(true);
                if (!import)
                {
                    status.Text = "Encrypting Relay profile and client certificate...";
                    await Task.Run(() => RelayTransferService.Export(packagePath, packagePassword, exportProfile));
                    status.Text = "The encrypted Relay package was created successfully.";
                    completed = true;
                    action.Content = "Close";
                    cancel.Visibility = Visibility.Collapsed;
                    action.IsEnabled = true;
                    return;
                }

                status.Text = "Validating and decrypting the Relay package...";
                var preview = await Task.Run(() => RelayTransferService.Preview(packagePath, packagePassword));
                var replace = false;
                if (preview.ReplacesExisting)
                {
                    SetBusy(false);
                    replace = ModernMessageWindow.Confirm(this, "Replace existing Relay profile?",
                        "A Relay profile for " + preview.ApiUrl + " already exists as " + preview.ExistingProfileName + ".\n\nReplace its settings and client certificate with the imported package?",
                        "Replace", ModernMessageKind.Warning);
                    if (!replace) { status.Text = "Import canceled. The existing Relay profile was not changed."; return; }
                    SetBusy(true);
                }
                status.Text = "Importing Relay profile and client certificate...";
                var result = await Task.Run(() => RelayTransferService.Import(packagePath, packagePassword, replace));
                ImportedProfile = result.Profile;
                status.Text = "Relay imported. Testing the mutual-TLS connection...";
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                    using var client = new NetOpsRelayClient(ImportedProfile);
                    await client.CapabilitiesAsync(timeout.Token);
                    ConnectionTestSucceeded = true;
                    status.Text = "Relay imported successfully. The mutual-TLS connection test succeeded.";
                }
                catch (Exception ex)
                {
                    status.Text = "Relay profile and certificate were imported, but the connection test failed. The profile was retained so DNS, routing or firewall access can be corrected.\n\n" + ex.Message;
                }
                completed = true;
                action.Content = "Close";
                cancel.Visibility = Visibility.Collapsed;
                action.IsEnabled = true;
            }
            catch (Exception ex) { status.Text = ex.Message; }
            finally { SetBusy(false); }
        }

        void SetBusy(bool value)
        {
            busy = value;
            progress.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            action.IsEnabled = cancel.IsEnabled = !value;
        }

        static void AddField(Panel panel, string label, UIElement field)
        {
            var caption = new TextBlock { Text = label, Margin = new Thickness(0, 10, 0, 4) };
            caption.SetResourceReference(StyleProperty, "Caption");
            panel.Children.Add(caption);
            if (field is Control control) { control.Height = 36; control.Padding = new Thickness(10, 5, 10, 5); control.VerticalContentAlignment = VerticalAlignment.Center; }
            panel.Children.Add(field);
        }

        static void AddSummary(Panel panel, string label, string value)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) }); row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold });
            var text = new TextBlock { Text = value ?? string.Empty, TextWrapping = TextWrapping.Wrap }; Grid.SetColumn(text, 1); row.Children.Add(text);
            panel.Children.Add(row);
        }
    }
}
