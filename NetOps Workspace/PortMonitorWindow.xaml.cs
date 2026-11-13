using ACLISessionManager.Wpf.Services;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ACLISessionManager.Wpf
{
    public sealed class PortLatencyGraph : FrameworkElement
    {
        public static readonly DependencyProperty SamplesProperty = DependencyProperty.Register(nameof(Samples), typeof(IReadOnlyList<PortCheckSample>), typeof(PortLatencyGraph), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(nameof(Accent), typeof(Brush), typeof(PortLatencyGraph), new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));
        public IReadOnlyList<PortCheckSample> Samples { get => (IReadOnlyList<PortCheckSample>)GetValue(SamplesProperty); set => SetValue(SamplesProperty, value); }
        public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            var samples = Samples ?? Array.Empty<PortCheckSample>();
            var width = Math.Max(1, ActualWidth - 10); var height = Math.Max(1, ActualHeight - 18);
            var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(45, 105, 120, 145)), 1);
            dc.DrawLine(gridPen, new Point(5, 4 + height), new Point(5 + width, 4 + height));
            if (samples.Count == 0) return;
            var max = Math.Max(10, samples.Where(s => s.Success && s.Milliseconds.HasValue).Select(s => s.Milliseconds.Value).DefaultIfEmpty(10).Max() * 1.2);
            Point? previous = null;
            Point? previousFailure = null;
            for (var index = 0; index < samples.Count; index++)
            {
                var sample = samples[index]; var x = 5 + (samples.Count == 1 ? width : index * width / Math.Max(1, samples.Count - 1));
                if (!sample.Success || !sample.Milliseconds.HasValue)
                {
                    var failureBrush = sample.Outcome == PortCheckOutcome.NoResponse ? Brushes.DarkOrange : Brushes.IndianRed;
                    var failurePoint = new Point(x, 4 + height);
                    if (previousFailure.HasValue)
                        dc.DrawLine(new Pen(failureBrush, 1.8), previousFailure.Value, failurePoint);
                    dc.DrawEllipse(failureBrush, null, failurePoint, 2.5, 2.5);
                    previousFailure = failurePoint;
                    previous = null;
                    continue;
                }
                previousFailure = null;
                var y = 4 + height - sample.Milliseconds.Value / max * height; var point = new Point(x, y);
                if (previous.HasValue) dc.DrawLine(new Pen(Accent ?? Brushes.DodgerBlue, 1.8), previous.Value, point);
                dc.DrawEllipse(Accent ?? Brushes.DodgerBlue, null, point, 2.1, 2.1); previous = point;
            }
        }
    }

    public partial class PortMonitorWindow : Window
    {
        private static PortMonitorWindow current;
        private readonly ObservableCollection<PortMonitorTarget> targets = new();
        private readonly ICollectionView targetView;
        private readonly object pendingGate = new();
        private readonly HashSet<PortMonitorTarget> pending = new();
        private readonly DispatcherTimer refreshTimer;
        private int intervalMilliseconds = 1000;
        private int rangeSeconds = 3600;
        private bool fitAll;
        private DateTime? graphHoverUtc;
        private static readonly object GraphCursorMarker = new();
        private bool pauseAll;
        private StreamWriter recordingWriter;
        private string recordingFile;
        private readonly Dictionary<PortMonitorTarget, DateTime> recorded = new();

        public static void ShowWindow(Window owner)
        {
            if (current == null || !current.IsLoaded) { current = new PortMonitorWindow(); current.Show(); }
            if (current.WindowState == WindowState.Minimized) current.WindowState = WindowState.Normal;
            current.Activate();
        }

        public PortMonitorWindow()
        {
            InitializeComponent();ThemeWindowManager.Prepare(this);ConnectionRouteBox.ItemsSource=RelayRouteResolver.Choices();ConnectionRouteBox.SelectedIndex=0;targetView=CollectionViewSource.GetDefaultView(targets);TargetItems.ItemsSource = targetView;
            var settings=AppSettings.Load();intervalMilliseconds=Math.Max(250,settings.PortMonitorIntervalMilliseconds);rangeSeconds=Math.Max(0,settings.PortMonitorGraphSeconds);fitAll=string.Equals(settings.PortMonitorViewMode,"FitAll",StringComparison.OrdinalIgnoreCase);SelectByTag(IntervalBox,intervalMilliseconds.ToString());SelectByTag(RangeBox,rangeSeconds.ToString());
            SourceInitialized += (_, __) => { ThemeWindowManager.Apply(this); TaskbarWindowIdentity.Set(this, "NetOps.Workspace.PortMonitor"); };
            refreshTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
            refreshTimer.Tick += (_, __) => FlushUpdates(); refreshTimer.Start();
            Closed += (_, __) => { refreshTimer.Stop(); StopRecording(); foreach (var target in targets) target.Stop(); current = null; };
            Loaded+=(_,__)=>ApplyViewMode();UpdateSummary();
        }

        private static void SelectByTag(ComboBox box,string value){foreach(var item in box.Items.OfType<ComboBoxItem>())if(string.Equals(item.Tag?.ToString(),value,StringComparison.OrdinalIgnoreCase)){box.SelectedItem=item;return;}if(box.Items.Count>0)box.SelectedIndex=0;}

        private void Input_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) AddEndpoint_Click(sender, e); }
        private void AddEndpoint_Click(object sender, RoutedEventArgs e)
        {
            var host = NetworkAddress.NormalizeHost(HostBox.Text); if (string.IsNullOrWhiteSpace(host)) { HostBox.Focus(); return; }
            if (!int.TryParse(PortBox.Text, out var port) || port < 1 || port > 65535) { ModernMessageWindow.ShowMessage(this, "Port Monitor", "Enter a valid port between 1 and 65535.", ModernMessageKind.Warning); PortBox.Focus(); return; }
            var protocol = ((ProtocolBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "TCP").ToUpperInvariant();
            AddTarget(host, port, protocol, null, (ConnectionRouteBox.SelectedItem as RelayRouteChoice)?.Id ?? "Default"); HostBox.Clear(); PortBox.Clear(); HostBox.Focus();
        }
        private void AddTarget(string host, int port, string protocol, string name = null, string connectionRoute = "Default")
        {
            connectionRoute=string.IsNullOrWhiteSpace(connectionRoute)?"Default":connectionRoute;
            var existing = targets.FirstOrDefault(t => t.Port == port && t.Protocol == protocol && string.Equals(t.Host, host, StringComparison.OrdinalIgnoreCase) && string.Equals(t.ConnectionRoute,connectionRoute,StringComparison.OrdinalIgnoreCase));
            if (existing != null) { existing.IsPaused = false; existing.NotifyAll(); return; }
            var target = new PortMonitorTarget(host, port, protocol, name, connectionRoute, () => intervalMilliseconds, QueueUpdate);target.IsCompact=fitAll;targets.Add(target); target.Start(); UpdateSummary();UpdateFitLayout();
        }
        private void IntervalBox_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (IntervalBox?.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out var value)) intervalMilliseconds = Math.Max(250, value); }
        private void RangeBox_SelectionChanged(object sender,SelectionChangedEventArgs e){if(RangeBox?.SelectedItem is ComboBoxItem item&&int.TryParse(item.Tag?.ToString(),out var value)){rangeSeconds=Math.Max(0,value);RedrawAll();}}
        private void ViewMode_Click(object sender,RoutedEventArgs e){fitAll=!fitAll;ApplyViewMode();}
        private void ApplyViewMode(){TargetScrollViewer.VerticalScrollBarVisibility=fitAll?ScrollBarVisibility.Disabled:ScrollBarVisibility.Auto;ViewModeIcon.Text=fitAll?"\uE8A7":"\uE73F";ViewModeText.Text=fitAll?"Scrollable":"Fit all";ViewModeButton.ToolTip=fitAll?"Use the scrollable detailed view":"Fit all endpoint graphs into the window";targetView.Filter=fitAll?item=>item is PortMonitorTarget target&&target.ShowInFitAll:null;targetView.Refresh();TargetItems.ItemsPanel=(ItemsPanelTemplate)FindResource(fitAll?"PortFitPanel":"PortScrollablePanel");UpdateFitLayout();}
        private void TargetScrollViewer_SizeChanged(object sender,SizeChangedEventArgs e){if(fitAll)UpdateFitLayout();}
        private void UpdateFitLayout(){var count=Math.Max(1,fitAll?targets.Count(target=>target.ShowInFitAll):targets.Count);var available=Math.Max(80,TargetScrollViewer.ActualHeight-30);TargetItems.Height=fitAll?available:double.NaN;var cardHeight=available/count;var showMetrics=fitAll&&cardHeight>=135&&TargetScrollViewer.ActualWidth>=780;var chart=Math.Max(28,cardHeight-65);foreach(var target in targets){target.IsCompact=fitAll;target.ShowMetricsInCompact=showMetrics;target.ChartHeight=fitAll?chart:112;target.NotifyAll();}Dispatcher.BeginInvoke(new Action(RedrawAll),DispatcherPriority.Loaded);}
        private void ToggleFitVisibility_Click(object sender,RoutedEventArgs e){if((sender as FrameworkElement)?.Tag is not PortMonitorTarget target)return;target.ShowInFitAll=!target.ShowInFitAll;target.NotifyAll();if(fitAll)targetView.Refresh();UpdateFitLayout();}
        private void PauseAll_Click(object sender, RoutedEventArgs e) { pauseAll = !pauseAll; foreach (var target in targets) { target.IsPaused = pauseAll; target.NotifyAll(); } PauseAllIcon.Text = pauseAll ? "\uE768" : "\uE769"; PauseAllText.Text = pauseAll ? "Resume all" : "Pause all"; UpdateSummary(); }
        private void PauseOne_Click(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.Tag is PortMonitorTarget target) { target.IsPaused = !target.IsPaused; target.NotifyAll(); UpdateSummary(); } }
        private void RestartOne_Click(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.Tag is PortMonitorTarget target) { target.Restart(); QueueUpdate(target); } }
        private void RemoveOne_Click(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.Tag is PortMonitorTarget target) { target.Stop(); targets.Remove(target); UpdateSummary();UpdateFitLayout(); } }
        private void QueueUpdate(PortMonitorTarget target) { lock (pendingGate) pending.Add(target); }
        private void FlushUpdates()
        {
            PortMonitorTarget[] updates; lock (pendingGate) { updates = pending.ToArray(); pending.Clear(); }
            foreach (var target in updates.Where(targets.Contains)) { target.NotifyAll(); WriteLatestSample(target);Redraw(target); }
            if (updates.Length > 0) { LastUpdateText.Text = "Last update: " + DateTime.Now.ToString("HH:mm:ss"); UpdateSummary(); }
        }
        private void UpdateSummary()
        {
            var active = targets.Count(t => !t.IsPaused); var open = targets.Count(t => t.IsSuccess); var failed = targets.Count(t => t.IsFailure); var unknown = targets.Count(t => t.Outcome == PortCheckOutcome.NoResponse);
            SummaryText.Text = $"{active} active  ·  {open} reachable  ·  {failed} failed  ·  {unknown} UDP unknown";
        }

        private void Chart_Loaded(object sender,RoutedEventArgs e){if(sender is Canvas canvas)DrawChart(canvas,canvas.Tag as PortMonitorTarget);}
        private void Chart_SizeChanged(object sender,SizeChangedEventArgs e){if(sender is Canvas canvas)DrawChart(canvas,canvas.Tag as PortMonitorTarget);}
        private void Chart_MouseMove(object sender,MouseEventArgs e){if(sender is not Canvas canvas||canvas.Tag is not PortMonitorTarget target||canvas.ActualWidth<55)return;const double left=42,right=8;var plotWidth=Math.Max(1,canvas.ActualWidth-left-right);var x=e.GetPosition(canvas).X;if(x<left||x>left+plotWidth){ClearSynchronizedCursor();return;}var now=DateTime.UtcNow;var from=rangeSeconds==0?target.StartedAt:now.AddSeconds(-rangeSeconds);graphHoverUtc=from.AddSeconds((now-from).TotalSeconds*(x-left)/plotWidth);RedrawAll();}
        private void Chart_MouseLeave(object sender,MouseEventArgs e){ClearSynchronizedCursor();}
        private void ClearSynchronizedCursor(){graphHoverUtc=null;RedrawAll();}
        private void RedrawAll(){foreach(var target in targets)Redraw(target);}
        private int Redraw(PortMonitorTarget target){var count=0;foreach(var canvas in FindVisualChildren<Canvas>(TargetItems).Where(canvas=>ReferenceEquals(canvas.Tag,target))){DrawChart(canvas,target);count++;}return count;}
        private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T:DependencyObject{if(root==null)yield break;for(var i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=VisualTreeHelper.GetChild(root,i);if(child is T typed)yield return typed;foreach(var nested in FindVisualChildren<T>(child))yield return nested;}}
        private void DrawChart(Canvas canvas,PortMonitorTarget target)
        {
            canvas.Children.Clear();if(target==null||canvas.ActualWidth<20)return;var now=DateTime.UtcNow;var from=rangeSeconds==0?target.StartedAt:now.AddSeconds(-rangeSeconds);var samples=target.Snapshot().Where(sample=>sample.Time>=from&&sample.Time<=now).ToList();var width=canvas.ActualWidth;var height=canvas.ActualHeight;const double left=42,right=8,top=8,bottom=20;var plotWidth=Math.Max(1,width-left-right);var plotHeight=Math.Max(1,height-top-bottom);var gridBrush=new SolidColorBrush(Color.FromArgb(55,100,120,145));var labelBrush=(Brush)FindResource("SecondaryBrush");var lineBrush=(Brush)FindResource("AccentBrush");var valid=samples.Where(sample=>sample.Success&&sample.Milliseconds.HasValue).Select(sample=>sample.Milliseconds.Value).ToList();var max=Math.Max(10,valid.Count==0?10:Math.Ceiling(valid.Max()*1.15));
            for(var index=0;index<=2;index++){var y=top+plotHeight*index/2;canvas.Children.Add(new Line{X1=left,X2=left+plotWidth,Y1=y,Y2=y,Stroke=gridBrush,StrokeThickness=1});AddLabel(canvas,Math.Round(max*(2-index)/2)+" ms",2,y-7,labelBrush);}
            var span=Math.Max(1,(now-from).TotalSeconds);for(var index=0;index<=4;index++){var x=left+plotWidth*index/4;canvas.Children.Add(new Line{X1=x,X2=x,Y1=top,Y2=top+plotHeight,Stroke=gridBrush,StrokeThickness=1});var time=from.AddSeconds(span*index/4).ToLocalTime();AddLabel(canvas,time.ToString(span>=86400?"dd.MM HH:mm":"HH:mm:ss"),Math.Max(left,x-25),top+plotHeight+3,labelBrush);}
            Point? previous=null;Point? previousFailure=null;foreach(var sample in samples){var x=left+Math.Max(0,Math.Min(plotWidth,(sample.Time-from).TotalSeconds/span*plotWidth));if(!sample.Success||!sample.Milliseconds.HasValue){var brush=sample.Outcome==PortCheckOutcome.NoResponse?Brushes.DarkOrange:Brushes.IndianRed;var failurePoint=new Point(x,top+plotHeight);if(previousFailure.HasValue)canvas.Children.Add(new Line{X1=previousFailure.Value.X,Y1=previousFailure.Value.Y,X2=failurePoint.X,Y2=failurePoint.Y,Stroke=brush,StrokeThickness=1.8});canvas.Children.Add(new Ellipse{Width=5,Height=5,Fill=brush,Margin=new Thickness(x-2.5,top+plotHeight-2.5,0,0)});previousFailure=failurePoint;previous=null;continue;}previousFailure=null;var y=top+plotHeight-sample.Milliseconds.Value/max*plotHeight;var point=new Point(x,y);if(previous.HasValue)canvas.Children.Add(new Line{X1=previous.Value.X,Y1=previous.Value.Y,X2=x,Y2=y,Stroke=lineBrush,StrokeThickness=1.8});canvas.Children.Add(new Ellipse{Width=4.2,Height=4.2,Fill=lineBrush,Margin=new Thickness(x-2.1,y-2.1,0,0)});previous=point;}
            if(graphHoverUtc.HasValue&&graphHoverUtc.Value>=from&&graphHoverUtc.Value<=now){var x=left+(graphHoverUtc.Value-from).TotalSeconds/span*plotWidth;var cursor=(Brush)FindResource("TextBrush");canvas.Children.Add(new Line{X1=x,X2=x,Y1=top,Y2=top+plotHeight,Stroke=cursor,StrokeThickness=1.25,StrokeDashArray=new DoubleCollection{4,3},Opacity=.9});var closest=samples.OrderBy(sample=>Math.Abs((sample.Time-graphHoverUtc.Value).Ticks)).FirstOrDefault();var tolerance=TimeSpan.FromMilliseconds(Math.Max(intervalMilliseconds*1.6,400));var has=closest!=null&&Math.Abs((closest.Time-graphHoverUtc.Value).Ticks)<=tolerance.Ticks;var value=has?(closest.Success&&closest.Milliseconds.HasValue?closest.Milliseconds+" ms":closest.Outcome.ToString()):"—";var label=new Border{Background=(Brush)FindResource("SurfaceBrush"),BorderBrush=(Brush)FindResource("BorderBrush"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(4),Padding=new Thickness(5,2,5,2),Child=new TextBlock{Text=graphHoverUtc.Value.ToLocalTime().ToString("HH:mm:ss.fff")+"  ·  "+value,Foreground=cursor,FontSize=10,FontWeight=FontWeights.SemiBold}};label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));Canvas.SetLeft(label,Math.Max(left,Math.Min(left+plotWidth-label.DesiredSize.Width,x-label.DesiredSize.Width/2)));Canvas.SetTop(label,top+2);canvas.Children.Add(label);}
        }
        private static void AddLabel(Canvas canvas,string text,double left,double top,Brush brush){var label=new TextBlock{Text=text,Foreground=brush,FontSize=9};Canvas.SetLeft(label,left);Canvas.SetTop(label,top);canvas.Children.Add(label);}

        private void Files_Click(object sender, RoutedEventArgs e) { if (FilesButton.ContextMenu == null) return; FilesButton.ContextMenu.PlacementTarget = FilesButton; FilesButton.ContextMenu.IsOpen = true; }
        private void SaveTargets_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { Title = "Save endpoint list", Filter = "Port Monitor lists (*.porttargets.json)|*.porttargets.json|JSON files (*.json)|*.json", FileName = "PortTargets_" + DateTime.Now.ToString("yyyyMMdd") + ".porttargets.json", AddExtension = true };
            if (dialog.ShowDialog(this) != true) return;
            try { File.WriteAllText(dialog.FileName, JsonConvert.SerializeObject(targets.Select(t => new SavedPortTarget { Host = t.Host, Port = t.Port, Protocol = t.Protocol, Name = t.Name, ConnectionRoute=t.ConnectionRoute, ShowInFitAll=t.ShowInFitAll }).ToList(), Formatting.Indented), new UTF8Encoding(true)); }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Save endpoint list", ex.Message, ModernMessageKind.Error); }
        }
        private void LoadTargets_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Load endpoint list", Filter = "Port Monitor lists (*.porttargets.json;*.json)|*.porttargets.json;*.json|All files (*.*)|*.*", CheckFileExists = true };
            if (dialog.ShowDialog(this) != true) return;
            try { foreach (var item in JsonConvert.DeserializeObject<List<SavedPortTarget>>(File.ReadAllText(dialog.FileName, Encoding.UTF8)) ?? new List<SavedPortTarget>()) if (!string.IsNullOrWhiteSpace(item.Host) && item.Port is > 0 and <= 65535){AddTarget(item.Host,item.Port,item.Protocol?.ToUpperInvariant()=="UDP"?"UDP":"TCP",item.Name,item.ConnectionRoute);var loaded=targets.FirstOrDefault(target=>target.Port==item.Port&&target.Protocol==(item.Protocol?.ToUpperInvariant()=="UDP"?"UDP":"TCP")&&string.Equals(target.Host,item.Host,StringComparison.OrdinalIgnoreCase)&&string.Equals(target.ConnectionRoute,item.ConnectionRoute??"Default",StringComparison.OrdinalIgnoreCase));if(loaded!=null)loaded.ShowInFitAll=item.ShowInFitAll;}targetView.Refresh();UpdateFitLayout(); }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Load endpoint list", ex.Message, ModernMessageKind.Error); }
        }
        private void Record_Click(object sender, RoutedEventArgs e)
        {
            if (recordingWriter != null) { StopRecording(); return; }
            var dialog = new Microsoft.Win32.SaveFileDialog { Title = "Save Port Monitor recording", Filter = "CSV files (*.csv)|*.csv", FileName = "PortMonitor_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv", AddExtension = true };
            if (dialog.ShowDialog(this) != true) return;
            try { recordingFile = dialog.FileName; recordingWriter = new StreamWriter(recordingFile, false, new UTF8Encoding(true)) { AutoFlush = true }; recordingWriter.WriteLine("Timestamp,Name,Host,Resolved address,Protocol,Port,Status,Latency ms"); recorded.Clear(); RecordText.Text = "Stop"; RecordIcon.Text = "\uE71A"; RecordingStatusText.Text = "Recording to CSV"; }
            catch (Exception ex) { StopRecording(); ModernMessageWindow.ShowMessage(this, "Port Monitor recording", ex.Message, ModernMessageKind.Error); }
        }
        private void WriteLatestSample(PortMonitorTarget target)
        {
            if (recordingWriter == null) return; var sample = target.LatestSample; if (sample == null || (recorded.TryGetValue(target, out var last) && sample.Time <= last)) return;
            recordingWriter.WriteLine(string.Join(",", Csv(sample.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff")), Csv(target.Name), Csv(target.Host), Csv(target.ResolvedText), target.Protocol, target.Port, Csv(target.StatusText), sample.Milliseconds?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "")); recorded[target] = sample.Time;
        }
        private static string Csv(string value) => "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";
        private void StopRecording() { try { recordingWriter?.Dispose(); } catch { } recordingWriter = null; recorded.Clear(); if (RecordText != null) { RecordText.Text = "Record"; RecordIcon.Text = "\uE7C8"; RecordingStatusText.Text = ""; } }
        private sealed class SavedPortTarget { public string Host { get; set; } public int Port { get; set; } public string Protocol { get; set; } public string Name { get; set; } public string ConnectionRoute { get; set; }="Default"; public bool ShowInFitAll { get; set; }=true; }
    }

    public enum PortCheckOutcome { Waiting, Open, Refused, Timeout, NoResponse, Error }
    public sealed class PortCheckSample
    {
        public DateTime Time { get; set; } public long? Milliseconds { get; set; } public PortCheckOutcome Outcome { get; set; } public bool Success => Outcome == PortCheckOutcome.Open;
    }
    public sealed class PortMonitorTarget : INotifyPropertyChanged
    {
        private readonly Func<int> intervalProvider; private readonly Action<PortMonitorTarget> changed; private readonly List<PortCheckSample> samples = new(); private readonly object sampleGate = new(); private CancellationTokenSource cancellation; private IPAddress resolvedAddress;
        public string Host { get; } public int Port { get; } public string Protocol { get; } public string Name { get; } public string ConnectionRoute { get; } public DateTime StartedAt { get; private set; }=DateTime.UtcNow; public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"{Host}:{Port}" : $"{Name} · {Host}:{Port}"; public string ResolvedText { get; private set; } = "Resolving address..."; public PortCheckOutcome Outcome { get; private set; } = PortCheckOutcome.Waiting; public bool IsPaused { get; set; } public bool IsCompact { get; set; } public bool ShowMetricsInCompact { get; set; } public double ChartHeight { get; set; }=112; public bool ShowInFitAll { get; set; }=true; public string FitVisibilityIconKind=>ShowInFitAll?"EyeOpen":"EyeClosed";
        public bool IsSuccess => Outcome == PortCheckOutcome.Open; public bool IsFailure => Outcome is PortCheckOutcome.Refused or PortCheckOutcome.Timeout or PortCheckOutcome.Error; public bool IsUnknown => Outcome == PortCheckOutcome.NoResponse;
        public string StatusText => IsPaused ? "Paused" : Outcome switch { PortCheckOutcome.Open => Protocol == "UDP" ? "Response" : "Open", PortCheckOutcome.Refused => "Refused", PortCheckOutcome.Timeout => "Timeout", PortCheckOutcome.NoResponse => "No response / unknown", PortCheckOutcome.Error => "Error", _ => "Checking" };
        public string PauseGlyph => IsPaused ? "\uE768" : "\uE769";
        public PortCheckSample LatestSample { get { lock (sampleGate) return samples.LastOrDefault(); } }
        public IReadOnlyList<PortCheckSample> GraphSamples { get { lock (sampleGate) return samples.TakeLast(240).Select(s => new PortCheckSample { Time = s.Time, Milliseconds = s.Milliseconds, Outcome = s.Outcome }).ToArray(); } }
        public IReadOnlyList<PortCheckSample> Snapshot(){lock(sampleGate)return samples.Select(s=>new PortCheckSample{Time=s.Time,Milliseconds=s.Milliseconds,Outcome=s.Outcome}).ToArray();}
        private IEnumerable<long> SuccessfulValues { get { lock (sampleGate) return samples.Where(s => s.Success && s.Milliseconds.HasValue).Select(s => s.Milliseconds.Value).ToArray(); } }
        public string CurrentText => LatestSample?.Success == true ? LatestSample.Milliseconds + " ms" : "—"; public string AverageText => SuccessfulValues.Any() ? Math.Round(SuccessfulValues.Average()) + " ms" : "—"; public string MinimumText => SuccessfulValues.Any() ? SuccessfulValues.Min() + " ms" : "—"; public string MaximumText => SuccessfulValues.Any() ? SuccessfulValues.Max() + " ms" : "—";
        public string FailureText { get { lock (sampleGate) { if (samples.Count == 0) return "—"; var count = samples.Count(s => !s.Success); return $"{count} ({count * 100d / samples.Count:0.0}%)"; } } }
        public string LastResultText => LatestSample == null ? "Waiting for first check" : $"Last check: {LatestSample.Time.ToLocalTime():HH:mm:ss}";
        public event PropertyChangedEventHandler PropertyChanged;
        public PortMonitorTarget(string host, int port, string protocol, string name, string connectionRoute, Func<int> intervalProvider, Action<PortMonitorTarget> changedCallback) { Host = host; Port = port; Protocol = protocol; Name = name; ConnectionRoute=string.IsNullOrWhiteSpace(connectionRoute)?"Default":connectionRoute; this.intervalProvider = intervalProvider; changed = changedCallback; }
        public void Start() { cancellation = new CancellationTokenSource(); _ = Task.Run(() => RunAsync(cancellation.Token)); }
        public void Stop() { try { cancellation?.Cancel(); } catch { } }
        public void Restart() { lock (sampleGate) samples.Clear();StartedAt=DateTime.UtcNow; Outcome = PortCheckOutcome.Waiting; IsPaused = false; NotifyAll(); changed(this); }
        private async Task RunAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                if (!IsPaused) { try { await CheckAsync(token); } catch (OperationCanceledException) when (token.IsCancellationRequested) { break; } catch { AddSample(null, PortCheckOutcome.Error); } }
                try { await Task.Delay(Math.Max(250, intervalProvider()), token); } catch (OperationCanceledException) { break; }
            }
        }
        private async Task ResolveAsync(CancellationToken token)
        {
            if (resolvedAddress != null) return;
            if (IPAddress.TryParse(Host, out var direct)) resolvedAddress = direct; else resolvedAddress = (await Dns.GetHostAddressesAsync(Host, token)).FirstOrDefault(address => address.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6);
            ResolvedText = resolvedAddress == null ? "Address could not be resolved" : resolvedAddress.ToString();
        }
        private async Task CheckAsync(CancellationToken token)
        {
            using var routeScope=RelayOperationContext.ForRoute(ConnectionRoute);
            var remote = await RelayNetworkProbe.RemotePortAsync(Host, Port, Protocol == "UDP", Protocol == "UDP" ? CreateUdpProbe(Port) : null, 2000, token);
            if (remote != null) { ResolvedText = remote.Address ?? "Relay"; AddSample(remote.Success ? remote.RoundtripTime : null, remote.Success ? PortCheckOutcome.Open : Protocol == "UDP" ? PortCheckOutcome.NoResponse : PortCheckOutcome.Timeout); return; }
            try { await ResolveAsync(token); } catch (SocketException) { AddSample(null, PortCheckOutcome.Error); return; }
            if (resolvedAddress == null) { AddSample(null, PortCheckOutcome.Error); return; }
            if (Protocol == "UDP") await CheckUdpAsync(token); else await CheckTcpAsync(token);
        }
        private async Task CheckTcpAsync(CancellationToken token)
        {
            var watch = Stopwatch.StartNew(); using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(2000);
            try { using var client = new TcpClient(resolvedAddress.AddressFamily); await client.ConnectAsync(resolvedAddress, Port, timeout.Token); watch.Stop(); AddSample(watch.ElapsedMilliseconds, PortCheckOutcome.Open); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { AddSample(null, PortCheckOutcome.Timeout); }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused) { AddSample(null, PortCheckOutcome.Refused); }
            catch (SocketException) { AddSample(null, PortCheckOutcome.Error); }
        }
        private async Task CheckUdpAsync(CancellationToken token)
        {
            var watch = Stopwatch.StartNew(); using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(1500);
            try { using var client = new UdpClient(resolvedAddress.AddressFamily); client.Connect(resolvedAddress, Port); var payload = CreateUdpProbe(Port); await client.SendAsync(payload, timeout.Token); await client.ReceiveAsync(timeout.Token); watch.Stop(); AddSample(watch.ElapsedMilliseconds, PortCheckOutcome.Open); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { AddSample(null, PortCheckOutcome.NoResponse); }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionRefused) { AddSample(null, PortCheckOutcome.Refused); }
            catch (SocketException) { AddSample(null, PortCheckOutcome.Error); }
        }
        private static byte[] CreateUdpProbe(int port)
        {
            if (port == 123) { var ntp = new byte[48]; ntp[0] = 0x1B; return ntp; }
            if (port == 53) return new byte[] { 0x12, 0x34, 0x01, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01 };
            return new byte[] { 0x00 };
        }
        private void AddSample(long? milliseconds, PortCheckOutcome outcome) { Outcome = outcome; lock (sampleGate) { samples.Add(new PortCheckSample { Time = DateTime.UtcNow, Milliseconds = milliseconds, Outcome = outcome }); if (samples.Count > 5000) samples.RemoveRange(0, 1000); } changed(this); }
        public void NotifyAll() { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty)); }
    }
}
