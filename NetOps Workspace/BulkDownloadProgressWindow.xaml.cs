using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace ACLISessionManager.Wpf
{
    public partial class BulkDownloadProgressWindow : Window, INotifyPropertyChanged
    {
        private readonly IReadOnlyList<SessionNode> sessions;
        private readonly BulkDownloadRequest request;
        private readonly bool autoStart;
        private readonly ObservableCollection<ScpTransferItem> transfers = new();
        private readonly CancellationTokenSource cancellation = new();
        private BulkDownloadDeviceViewModel selectedDevice;
        private bool started;
        private bool finished;

        public ObservableCollection<BulkDownloadDeviceViewModel> Devices { get; } = new();
        public ObservableCollection<string> LogEntries { get; } = new();
        public int DeviceCount => Devices.Count;
        public string TargetFolder => request.TargetFolder;
        public BulkDownloadDeviceViewModel SelectedDevice { get => selectedDevice; set { selectedDevice = value; Notify(); NotifySelection(); } }
        public string SummaryText => LocalizationService.Format("BulkDownloadSummary", Devices.Count, CompletedFileCount, TotalFileCount);
        public string OverallProgressText => OverallProgress.ToString("0") + "%";
        public string CompletedFilesText => LocalizationService.Format("BulkDownloadFilesCompleted", CompletedFileCount, TotalFileCount);
        public string TransferredText => TotalBytes > 0 ? ScpWorkspace.FormatSize(TransferredBytes) + " " + LocalizationService.Text("of") + " " + ScpWorkspace.FormatSize(TotalBytes) : LocalizationService.Text("Preparing downloads");
        public string RemainingText => finished ? LocalizationService.Text("Download finished") : Devices.Any(device => device.IsActive) ? LocalizationService.Text("Downloads in progress") : LocalizationService.Text("Waiting");
        public string SelectedStepsHeading => LocalizationService.Text("STEPS FOR") + " " + (SelectedDevice?.Name ?? "");
        public string SelectedFilesHeading => LocalizationService.Text("ACTIONS AND FILES FOR") + " " + (SelectedDevice?.Name ?? "");
        public Visibility EmptyFilesVisibility => SelectedDevice == null || SelectedDevice.Files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        public int CompletedFileCount => Devices.Sum(device => device.CompletedFiles);
        public int TotalFileCount => Devices.Sum(device => device.Files.Count);
        public long TotalBytes => Devices.Sum(device => device.TotalBytes);
        public long TransferredBytes => Devices.Sum(device => device.TransferredBytes);
        public double OverallProgress => Devices.Count == 0 ? 0 : Devices.Average(device => device.Progress);

        public BulkDownloadProgressWindow(IEnumerable<SessionNode> selectedSessions, BulkDownloadRequest downloadRequest, bool autoStart = true)
        {
            sessions = selectedSessions.Where(node => node != null && !node.IsFolder && node.Protocol == 1)
                .GroupBy(node => node.FilePath ?? node.Name, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToList();
            request = downloadRequest ?? throw new ArgumentNullException(nameof(downloadRequest));
            this.autoStart = autoStart;
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            DataContext = this;
            foreach (var session in sessions) Devices.Add(new BulkDownloadDeviceViewModel(session, request));
            SelectedDevice = Devices.FirstOrDefault();
            transfers.CollectionChanged += Transfers_CollectionChanged;
            SourceInitialized += (_, __) => { ThemeWindowManager.Apply(this); TaskbarWindowIdentity.Set(this, "ACLI.SessionManager.BulkDownload"); };
            Loaded += Window_Loaded;
            Closing += Window_Closing;
        }

        public static Task ShowAsync(Window owner, IEnumerable<SessionNode> sessions, BulkDownloadRequest request)
        {
            var window = new BulkDownloadProgressWindow(sessions, request) { Owner = owner };
            window.Show();
            window.Activate();
            return Task.CompletedTask;
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            LocalizationService.Apply(this);
            if (!autoStart) return;
            if (started) return;
            started = true;
            try { Directory.CreateDirectory(request.TargetFolder); }
            catch (Exception ex)
            {
                foreach (var device in Devices) device.Fail(ex.Message);
                finished = true; BackgroundButton.Visibility = Visibility.Collapsed; CancelButton.Content = LocalizationService.Text("Close");
                AddLog(ex.Message); RefreshSummary(); return;
            }
            AddLog(LocalizationService.Format("BulkDownloadStarted", Devices.Count));
            using var parallel = new SemaphoreSlim(2);
            var jobs = Devices.Select(async device =>
            {
                var entered = false;
                try { await parallel.WaitAsync(cancellation.Token); entered = true; await ProcessDeviceAsync(device, cancellation.Token); }
                catch (OperationCanceledException) { device.SetStage(BulkDownloadStage.Canceled); AddLog(device.Name + ": " + LocalizationService.Text("Canceled")); }
                catch (Exception ex) { device.Fail(ex.Message); AddLog(device.Name + ": " + ex.Message); }
                finally { if (entered) parallel.Release(); }
            }).ToList();
            try { await Task.WhenAll(jobs); } catch (OperationCanceledException) { }
            finished = true;
            BackgroundButton.Visibility = Visibility.Collapsed;
            CancelButton.IsEnabled = true;
            CancelButton.Content = LocalizationService.Text("Close");
            RefreshSummary();
            AddLog(LocalizationService.Text(cancellation.IsCancellationRequested ? "Download canceled" : "Download finished"));
        }

        private async Task ProcessDeviceAsync(BulkDownloadDeviceViewModel device, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            device.ActivateActivity("Preparing download");
            device.SetStage(BulkDownloadStage.Preparing);
            AddLog(device.Name + ": " + LocalizationService.Text("Preparing download"));
            Directory.CreateDirectory(Path.Combine(request.TargetFolder, SafeName(device.Name)));
            var credentials = SessionCredentialResolver.Resolve(device.Session);
            if (credentials == null || string.IsNullOrWhiteSpace(credentials.User) || string.IsNullOrEmpty(credentials.Password))
            {
                device.Fail(LocalizationService.Text("No usable username and password were found."));
                AddLog(device.Name + ": " + device.ErrorText);
                return;
            }

            device.ActivateActivity("Connecting via SFTP");
            device.SetStage(BulkDownloadStage.Connecting);
            AddLog(device.Name + ": " + LocalizationService.Text("Connecting via SFTP"));
            var workspace = new ScpWorkspace(device.Session, credentials, transfers);
            device.Attach(workspace);
            AddLog(device.Name + ": " + workspace.RouteText);
            try
            {
                await workspace.ConnectAsync(false);
                if (!workspace.IsConnected) { device.Fail(workspace.LastConnectionError ?? LocalizationService.Text("Connection failed")); AddLog(device.Name + ": " + device.ErrorText); return; }
                token.ThrowIfCancellationRequested();
                device.SetStage(BulkDownloadStage.Downloading);
                var result = await workspace.DownloadSelectedFilesAsync(request, token, (stage, detail) =>
                {
                    device.SetStage(stage);
                    if (!string.IsNullOrWhiteSpace(detail)) device.ActivateActivity(detail);
                    if (!string.IsNullOrWhiteSpace(detail)) AddLog(device.Name + ": " + detail);
                });
                if (token.IsCancellationRequested) device.SetStage(BulkDownloadStage.Canceled);
                else if (result.Success) { device.CompleteActivities(); device.SetStage(BulkDownloadStage.Completed); }
                else device.Fail(string.Join(Environment.NewLine, result.Failures));
            }
            finally { workspace.Dispose(); RefreshSummary(); }
        }

        private void Transfers_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.NewItems != null) foreach (ScpTransferItem item in e.NewItems)
            {
                var device = Devices.FirstOrDefault(value => ReferenceEquals(value.Workspace, item.Workspace));
                if (device == null) continue;
                device.Add(item);
                item.PropertyChanged += (_, __) => Dispatcher.BeginInvoke(new Action(() => { device.Refresh(); RefreshSummary(); }));
            }
            RefreshSummary();
        }

        private void AddLog(string message) => Dispatcher.BeginInvoke(new Action(() => LogEntries.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + message)));
        private void RefreshSummary() { Notify(nameof(SummaryText)); Notify(nameof(OverallProgressText)); Notify(nameof(CompletedFilesText)); Notify(nameof(TransferredText)); Notify(nameof(RemainingText)); Notify(nameof(OverallProgress)); Notify(nameof(EmptyFilesVisibility)); }
        private void NotifySelection() { Notify(nameof(SelectedStepsHeading)); Notify(nameof(SelectedFilesHeading)); Notify(nameof(EmptyFilesVisibility)); }
        private static string SafeName(string value) { foreach (var character in Path.GetInvalidFileNameChars()) value = value.Replace(character, '_'); return string.IsNullOrWhiteSpace(value) ? "device" : value; }

        private void OpenFolder_Click(object sender, RoutedEventArgs e) { try { Directory.CreateDirectory(request.TargetFolder); Process.Start(new ProcessStartInfo("explorer.exe", "\"" + request.TargetFolder + "\"") { UseShellExecute = true }); } catch { } }
        private void Background_Click(object sender, RoutedEventArgs e) { Owner = null; ShowInTaskbar = true; WindowState = WindowState.Minimized; }
        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            if (finished) { Close(); return; }
            cancellation.Cancel();
            foreach (var item in transfers.Where(item => item.IsActive || item.Status == "Queued")) item.Cancel();
            CancelButton.IsEnabled = false;
            CancelButton.Content = LocalizationService.Text("Canceling…");
        }
        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (finished || !autoStart) return;
            if (Application.Current?.MainWindow?.IsLoaded != true) { cancellation.Cancel(); foreach (var item in transfers.Where(item => item.IsActive || item.Status == "Queued")) item.Cancel(); return; }
            e.Cancel = true;
            WindowState = WindowState.Minimized;
        }
        public event PropertyChangedEventHandler PropertyChanged;
        private void Notify([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public sealed class BulkDownloadDeviceViewModel : INotifyPropertyChanged
    {
        private BulkDownloadStage stage = BulkDownloadStage.Queued;
        private BulkDownloadStage lastWorkStage = BulkDownloadStage.Preparing;
        private string errorText = "";
        public SessionNode Session { get; }
        public ScpWorkspace Workspace { get; private set; }
        public ObservableCollection<ScpTransferItem> Files { get; } = new();
        public ObservableCollection<BulkDownloadStepViewModel> Steps { get; }
        public ObservableCollection<BulkDownloadActivityViewModel> Activities { get; }
        public string Name => Session.Name;
        public string Host => Session.Host;
        public string ErrorText => errorText;
        public bool IsActive => stage is BulkDownloadStage.Preparing or BulkDownloadStage.Connecting or BulkDownloadStage.Downloading or BulkDownloadStage.Verifying or BulkDownloadStage.Finishing;
        public int CompletedFiles => Files.Count(item => item.Status == "Completed");
        public long TotalBytes => Files.Sum(item => Math.Max(0, item.TotalBytes));
        public long TransferredBytes => Files.Sum(item => (long)Math.Min(item.TransferredBytes, (ulong)long.MaxValue));
        public double Progress => stage == BulkDownloadStage.Completed ? 100 : stage == BulkDownloadStage.Queued ? 0 : Files.Count == 0 ? StageProgress(stage) : Files.Average(item => item.Status == "Completed" ? 100 : item.Status == "Queued" ? 0 : item.Progress);
        public string FileSummary => LocalizationService.Format("BulkDownloadDeviceFiles", CompletedFiles, Files.Count);
        public string StatusText => LocalizationService.Text(stage switch { BulkDownloadStage.Queued => "Queued", BulkDownloadStage.Preparing => "Preparing", BulkDownloadStage.Connecting => "Connecting", BulkDownloadStage.Downloading => "Downloading", BulkDownloadStage.Verifying => "Verifying", BulkDownloadStage.Finishing => "Finishing", BulkDownloadStage.Completed => "Completed", BulkDownloadStage.Canceled => "Canceled", _ => "Failed" }) + (stage == BulkDownloadStage.Downloading ? " · " + Progress.ToString("0") + "%" : "");
        public string StatusGlyph => stage == BulkDownloadStage.Completed ? "\uE73E" : stage == BulkDownloadStage.Failed ? "\uEA39" : stage == BulkDownloadStage.Canceled ? "\uE711" : IsActive ? "\uE895" : "\uE823";
        public Brush StatusBrush => stage == BulkDownloadStage.Completed ? new SolidColorBrush(Color.FromRgb(33, 217, 139)) : stage == BulkDownloadStage.Failed ? new SolidColorBrush(Color.FromRgb(238, 90, 106)) : stage == BulkDownloadStage.Queued ? new SolidColorBrush(Color.FromRgb(242, 188, 59)) : new SolidColorBrush(Color.FromRgb(126, 88, 220));

        public BulkDownloadDeviceViewModel(SessionNode session, BulkDownloadRequest request)
        {
            Session = session;
            Steps = new ObservableCollection<BulkDownloadStepViewModel>(new[]
            {
                new BulkDownloadStepViewModel("Preparing download", BulkDownloadStage.Preparing),
                new BulkDownloadStepViewModel("Connecting via SFTP", BulkDownloadStage.Connecting),
                new BulkDownloadStepViewModel("Downloading selected files", BulkDownloadStage.Downloading),
                new BulkDownloadStepViewModel("Verifying files", BulkDownloadStage.Verifying),
                new BulkDownloadStepViewModel("Finishing", BulkDownloadStage.Finishing)
            });
            Activities = new ObservableCollection<BulkDownloadActivityViewModel>(BuildActivities(request).Select(label => new BulkDownloadActivityViewModel(label)));
            UpdateSteps();
        }
        public void Attach(ScpWorkspace workspace) { Workspace = workspace; Notify(nameof(Workspace)); }
        public void Add(ScpTransferItem item) { if (item.Direction != "Command") Files.Add(item); Refresh(); }
        public void SetStage(BulkDownloadStage value) { if (value >= BulkDownloadStage.Preparing && value <= BulkDownloadStage.Finishing) lastWorkStage = value; stage = value; if (value == BulkDownloadStage.Canceled) SetActiveActivityState(BulkDownloadActivityState.Canceled); UpdateSteps(); Refresh(); }
        public void ActivateActivity(string label)
        {
            var activity = Activities.FirstOrDefault(item => string.Equals(item.LabelKey, label, StringComparison.OrdinalIgnoreCase));
            if (activity == null) return;
            foreach (var active in Activities.Where(item => item.State == BulkDownloadActivityState.Active && !ReferenceEquals(item, activity))) active.SetState(BulkDownloadActivityState.Completed);
            activity.SetState(BulkDownloadActivityState.Active);
        }
        public void CompleteActivities() { foreach (var item in Activities) item.SetState(BulkDownloadActivityState.Completed); }
        public void Fail(string message) { errorText = message ?? LocalizationService.Text("Unknown error"); stage = BulkDownloadStage.Failed; SetActiveActivityState(BulkDownloadActivityState.Failed); UpdateSteps(); Refresh(); Notify(nameof(ErrorText)); }
        public void Refresh() { Notify(nameof(CompletedFiles)); Notify(nameof(TotalBytes)); Notify(nameof(TransferredBytes)); Notify(nameof(Progress)); Notify(nameof(FileSummary)); Notify(nameof(StatusText)); Notify(nameof(StatusGlyph)); Notify(nameof(StatusBrush)); Notify(nameof(IsActive)); }
        private void UpdateSteps() { foreach (var step in Steps) step.Update(stage, lastWorkStage); }
        private void SetActiveActivityState(BulkDownloadActivityState value) { foreach (var item in Activities.Where(item => item.State == BulkDownloadActivityState.Active)) item.SetState(value); }
        private static IEnumerable<string> BuildActivities(BulkDownloadRequest request)
        {
            yield return "Preparing download";
            yield return "Connecting via SFTP";
            if (request.FullTech) yield return "Generating fulltech";
            if (request.Configs && request.SaveConfig) yield return "Saving current configuration";
            if (request.Configs && request.BackupConfig) yield return "Creating configuration archive";
            if (request.Logs || request.Configs || request.HiddenFiles)
            {
                yield return "Discovering selected files";
                yield return "Downloading selected files";
            }
            yield return "Verifying downloaded files";
            if (request.CreateArchive) yield return "Creating ZIP archive";
            yield return "Finishing";
        }
        private static double StageProgress(BulkDownloadStage value) => value switch { BulkDownloadStage.Preparing => 4, BulkDownloadStage.Connecting => 8, BulkDownloadStage.Downloading => 12, BulkDownloadStage.Verifying => 92, BulkDownloadStage.Finishing => 97, BulkDownloadStage.Completed => 100, _ => 0 };
        public event PropertyChangedEventHandler PropertyChanged;
        private void Notify([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public sealed class BulkDownloadStepViewModel : INotifyPropertyChanged
    {
        private BulkDownloadStepState state;
        public string LabelKey { get; }
        public string Label => LocalizationService.Text(LabelKey);
        public BulkDownloadStage Stage { get; }
        public string Glyph => state == BulkDownloadStepState.Completed ? "\uE73E" : state == BulkDownloadStepState.Active ? "\uE895" : state == BulkDownloadStepState.Failed ? "\uEA39" : "\uE823";
        public Brush Brush => state == BulkDownloadStepState.Completed ? new SolidColorBrush(Color.FromRgb(33, 217, 139)) : state == BulkDownloadStepState.Active ? new SolidColorBrush(Color.FromRgb(126, 88, 220)) : state == BulkDownloadStepState.Failed ? new SolidColorBrush(Color.FromRgb(238, 90, 106)) : new SolidColorBrush(Color.FromRgb(129, 144, 168));
        public FontWeight FontWeight => state == BulkDownloadStepState.Active ? FontWeights.SemiBold : FontWeights.Normal;
        public BulkDownloadStepViewModel(string label, BulkDownloadStage stage) { LabelKey = label; Stage = stage; }
        public void Update(BulkDownloadStage current, BulkDownloadStage lastWorkStage) { state = current == BulkDownloadStage.Completed || current > Stage && current < BulkDownloadStage.Failed ? BulkDownloadStepState.Completed : current == Stage ? BulkDownloadStepState.Active : current is BulkDownloadStage.Failed or BulkDownloadStage.Canceled ? Stage < lastWorkStage ? BulkDownloadStepState.Completed : Stage == lastWorkStage ? BulkDownloadStepState.Failed : BulkDownloadStepState.Pending : BulkDownloadStepState.Pending; Notify(null); }
        public event PropertyChangedEventHandler PropertyChanged;
        private void Notify([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public sealed class BulkDownloadActivityViewModel : INotifyPropertyChanged
    {
        private BulkDownloadActivityState state;
        public string LabelKey { get; }
        public string Label => LocalizationService.Text(LabelKey);
        public BulkDownloadActivityState State => state;
        public string StatusText => LocalizationService.Text(state switch { BulkDownloadActivityState.Active => "Running", BulkDownloadActivityState.Completed => "Completed", BulkDownloadActivityState.Failed => "Failed", BulkDownloadActivityState.Canceled => "Canceled", _ => "Queued" });
        public string Glyph => state switch { BulkDownloadActivityState.Active => "\uE895", BulkDownloadActivityState.Completed => "\uE73E", BulkDownloadActivityState.Failed => "\uEA39", BulkDownloadActivityState.Canceled => "\uE711", _ => "\uE823" };
        public Brush Brush => state switch { BulkDownloadActivityState.Active => new SolidColorBrush(Color.FromRgb(126, 88, 220)), BulkDownloadActivityState.Completed => new SolidColorBrush(Color.FromRgb(33, 217, 139)), BulkDownloadActivityState.Failed => new SolidColorBrush(Color.FromRgb(238, 90, 106)), BulkDownloadActivityState.Canceled => new SolidColorBrush(Color.FromRgb(238, 90, 106)), _ => new SolidColorBrush(Color.FromRgb(129, 144, 168)) };
        public Brush RowBackground => state == BulkDownloadActivityState.Active ? new SolidColorBrush(Color.FromArgb(42, 126, 88, 220)) : Brushes.Transparent;
        public FontWeight FontWeight => state == BulkDownloadActivityState.Active ? FontWeights.SemiBold : FontWeights.Normal;
        public BulkDownloadActivityViewModel(string labelKey) { LabelKey = labelKey; }
        public void SetState(BulkDownloadActivityState value) { state = value; Notify(null); }
        public event PropertyChangedEventHandler PropertyChanged;
        private void Notify([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public enum BulkDownloadStage { Queued, Preparing, Connecting, Downloading, Verifying, Finishing, Completed, Failed, Canceled }
    public enum BulkDownloadStepState { Pending, Active, Completed, Failed }
    public enum BulkDownloadActivityState { Queued, Active, Completed, Failed, Canceled }
}
