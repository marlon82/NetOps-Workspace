using ACLISessionManager.Wpf.Services;
using NetOps.Relay.Protocol;
using Microsoft.Win32;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ACLISessionManager.Wpf
{
    public partial class RelayImageManagerWindow : Window
    {
        private readonly ObservableCollection<RelayStoredImage> images = new();
        private readonly ObservableCollection<RelayImageUploadRow> uploads = new();
        private CancellationTokenSource uploadCancellation;
        private bool uploadRunning;

        public RelayImageManagerWindow(RelayProfile preferred = null)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            ImagesGrid.ItemsSource = images;
            QueueGrid.ItemsSource = uploads;
            SourceInitialized += (_, __) => { ThemeWindowManager.Apply(this); TaskbarWindowIdentity.Set(this, "NetOps.Workspace.RelayImages"); };
            WindowPlacementStore.Attach(this, "NetOps.Workspace.RelayImages");
            Closing += Window_Closing;
            LoadProfiles(preferred);
            Loaded += async (_, __) => await ReloadAsync();
        }

        public static void ShowIndependent(RelayProfile preferred = null)
        {
            var existing = Application.Current.Windows.OfType<RelayImageManagerWindow>().FirstOrDefault();
            if (existing != null)
            {
                existing.SelectRelay(preferred);
                if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
                existing.Activate();
                return;
            }
            new RelayImageManagerWindow(preferred) { Owner = null, ShowInTaskbar = true }.Show();
        }

        private RelayProfile SelectedRelay => RelayBox.SelectedItem as RelayProfile;
        private void LoadProfiles(RelayProfile preferred)
        {
            var profiles = RelayProfileRepository.Load();
            if (preferred != null)
            {
                var storedIndex = profiles.FindIndex(profile => string.Equals(profile.Id, preferred.Id, StringComparison.OrdinalIgnoreCase));
                if (storedIndex >= 0) profiles[storedIndex] = preferred;
                else profiles.Insert(0, preferred);
            }
            RelayBox.ItemsSource = profiles;
            RelayBox.SelectedItem = profiles.FirstOrDefault(profile => string.Equals(profile.Id, preferred?.Id, StringComparison.OrdinalIgnoreCase))
                ?? profiles.FirstOrDefault(profile => profile.IsDefault) ?? profiles.FirstOrDefault();
            UpdateEnabledState();
        }
        private void SelectRelay(RelayProfile preferred)
        {
            if (preferred == null || uploadRunning) return;
            LoadProfiles(preferred);
        }
        private void UpdateEnabledState()
        {
            RelayBox.IsEnabled = !uploadRunning;
            AddButton.IsEnabled = SelectedRelay != null && !uploadRunning;
            RefreshButton.IsEnabled = SelectedRelay != null && !uploadRunning;
            RemoveButton.IsEnabled = SelectedRelay != null && !uploadRunning;
            CancelButton.Visibility = uploadRunning ? Visibility.Visible : Visibility.Collapsed;
        }
        private async void RelayBox_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (IsLoaded && !uploadRunning) await ReloadAsync(); UpdateEnabledState(); }
        private async void Refresh_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

        private async Task ReloadAsync()
        {
            var relay = SelectedRelay;
            images.Clear();
            if (relay == null) { RelayStatusText.Text = "No Relay profile is configured."; SummaryText.Text = ""; return; }
            try
            {
                relay.Validate();
                RelayStatusText.Text = "Loading images from " + relay.Name + "…";
                using var client = new NetOpsRelayClient(relay);
                var values = await client.ImagesAsync(default);
                foreach (var image in values) images.Add(image);
                SummaryText.Text = images.Count == 0 ? "No images are currently stored for this NetOps client." : $"{images.Count} image(s), {images.Sum(image => image.Size):N0} bytes in total";
                RelayStatusText.Text = relay.Name + " · " + relay.ApiUrl;
            }
            catch (Exception ex) { RelayStatusText.Text = "Images could not be loaded: " + ex.Message; }
        }

        private async void Add_Click(object sender, RoutedEventArgs e)
        {
            var relay = SelectedRelay;
            if (relay == null || uploadRunning) return;
            var dialog = new OpenFileDialog { Title = "Add software images to the Relay", Filter = "Software images (*.voss;*.tgz)|*.voss;*.tgz", CheckFileExists = true, Multiselect = true };
            if (dialog.ShowDialog(this) != true) return;
            uploads.Clear();
            foreach (var path in dialog.FileNames) uploads.Add(new RelayImageUploadRow(path));
            uploadCancellation = new CancellationTokenSource();
            uploadRunning = true; UpdateEnabledState();
            try
            {
                using var client = new NetOpsRelayClient(relay);
                foreach (var row in uploads)
                {
                    uploadCancellation.Token.ThrowIfCancellationRequested();
                    row.Start(); StatusText.Text = "Uploading " + row.FileName + "…";
                    await client.UploadImageAsync(row.Path, progress => Dispatcher.BeginInvoke(new Action(() => row.Report(progress))), uploadCancellation.Token);
                    row.Complete();
                }
                StatusText.Text = "Upload completed successfully.";
                await ReloadAsync();
            }
            catch (OperationCanceledException) { uploads.Where(row => !row.IsComplete).ToList().ForEach(row => row.Cancel()); StatusText.Text = "Upload cancelled."; }
            catch (Exception ex) { uploads.FirstOrDefault(row => row.IsActive)?.Fail(ex.Message); StatusText.Text = "Upload failed: " + ex.Message; }
            finally { uploadRunning = false; uploadCancellation?.Dispose(); uploadCancellation = null; UpdateEnabledState(); }
        }

        private async void Remove_Click(object sender, RoutedEventArgs e)
        {
            var relay = SelectedRelay; var selected = ImagesGrid.SelectedItems.Cast<RelayStoredImage>().ToArray();
            if (relay == null || selected.Length == 0 || uploadRunning) return;
            if (!ModernMessageWindow.Confirm(this, "Remove Relay images", $"Remove {selected.Length} selected image(s) from the Relay?", "Remove", ModernMessageKind.Warning)) return;
            try { using var client = new NetOpsRelayClient(relay); foreach (var image in selected) await client.DeleteImageAsync(image.Sha256, default); await ReloadAsync(); }
            catch (Exception ex) { StatusText.Text = "Images could not be removed: " + ex.Message; }
        }
        private void Cancel_Click(object sender, RoutedEventArgs e) => uploadCancellation?.Cancel();
        private void Close_Click(object sender, RoutedEventArgs e) => Close();
        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!uploadRunning) return;
            if (!ModernMessageWindow.Confirm(this, "Upload in progress", "Cancel the current Relay image upload and close this window?", "Cancel upload", ModernMessageKind.Warning)) { e.Cancel = true; return; }
            uploadCancellation?.Cancel();
        }
    }

    public sealed class RelayImageUploadRow : INotifyPropertyChanged
    {
        private readonly Stopwatch watch = new();
        private bool terminal;
        private int percent; private string status = "Queued", transferred = "—", speed = "—", remaining = "—";
        public RelayImageUploadRow(string path) { Path = path; FileName = System.IO.Path.GetFileName(path); }
        public string Path { get; } public string FileName { get; }
        public int Percent { get => percent; private set { percent = value; Changed(); } }
        public string Status { get => status; private set { status = value; Changed(); } }
        public string Transferred { get => transferred; private set { transferred = value; Changed(); } }
        public string Speed { get => speed; private set { speed = value; Changed(); } }
        public string Remaining { get => remaining; private set { remaining = value; Changed(); } }
        public bool IsActive => Status is "Hashing" or "Uploading"; public bool IsComplete => Status is "Completed" or "Already stored";
        public void Start() { watch.Restart(); Status = "Hashing"; }
        public void Report(RelayProgress value)
        {
            // Dispatcher-queued progress can arrive after the operation has finished.
            // Never let such a callback overwrite a terminal row state.
            if (terminal) return;
            Percent = Math.Clamp(value.Percent, 0, 100); Status = value.Stage == "hashing" ? "Hashing" : value.Reused ? "Already stored" : "Uploading";
            Transferred = $"{FormatBytes(value.BytesTransferred)} / {FormatBytes(value.TotalBytes)}";
            var seconds = Math.Max(.001, watch.Elapsed.TotalSeconds); var bytesPerSecond = value.BytesTransferred / seconds;
            Speed = value.BytesTransferred > 0 ? FormatBytes((long)bytesPerSecond) + "/s" : "—";
            Remaining = bytesPerSecond > 0 && value.TotalBytes > value.BytesTransferred ? TimeSpan.FromSeconds((value.TotalBytes - value.BytesTransferred) / bytesPerSecond).ToString(@"hh\:mm\:ss") : "—";
        }
        public void Complete() { terminal = true; Percent = 100; if (Status != "Already stored") Status = "Completed"; Remaining = "00:00:00"; watch.Stop(); }
        public void Cancel() { terminal = true; Status = "Cancelled"; Remaining = "—"; watch.Stop(); }
        public void Fail(string message) { terminal = true; Status = "Failed"; Remaining = message; watch.Stop(); }
        private static string FormatBytes(long value) => value >= 1024L * 1024 * 1024 ? $"{value / (1024d * 1024 * 1024):0.00} GB" : value >= 1024L * 1024 ? $"{value / (1024d * 1024):0.00} MB" : value >= 1024 ? $"{value / 1024d:0.0} KB" : value + " B";
        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
