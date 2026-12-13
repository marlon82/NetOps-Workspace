using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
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
using System.Windows.Interop;
using System.Windows.Threading;
using Newtonsoft.Json;

namespace NetOps.Workspace
{
    public sealed class RouteLatencyGraph : FrameworkElement
    {
        public static readonly DependencyProperty MeasurementsProperty=DependencyProperty.Register(nameof(Measurements),typeof(IReadOnlyList<long?>),typeof(RouteLatencyGraph),new FrameworkPropertyMetadata(null,FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty YellowThresholdProperty=DependencyProperty.Register(nameof(YellowThreshold),typeof(int),typeof(RouteLatencyGraph),new FrameworkPropertyMetadata(50,FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty OrangeThresholdProperty=DependencyProperty.Register(nameof(OrangeThreshold),typeof(int),typeof(RouteLatencyGraph),new FrameworkPropertyMetadata(100,FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty RedThresholdProperty=DependencyProperty.Register(nameof(RedThreshold),typeof(int),typeof(RouteLatencyGraph),new FrameworkPropertyMetadata(200,FrameworkPropertyMetadataOptions.AffectsRender));
        public IReadOnlyList<long?> Measurements { get=>(IReadOnlyList<long?>)GetValue(MeasurementsProperty);set=>SetValue(MeasurementsProperty,value); }public int YellowThreshold { get=>(int)GetValue(YellowThresholdProperty);set=>SetValue(YellowThresholdProperty,value); }public int OrangeThreshold { get=>(int)GetValue(OrangeThresholdProperty);set=>SetValue(OrangeThresholdProperty,value); }public int RedThreshold { get=>(int)GetValue(RedThresholdProperty);set=>SetValue(RedThresholdProperty,value); }
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);var values=Measurements??Array.Empty<long?>();if(values.Count==0)return;var valid=values.Where(value=>value.HasValue).Select(value=>value.Value).ToList();var max=Math.Max(10,valid.Count==0?10:valid.Max()*1.15);var width=Math.Max(1,ActualWidth-8);var height=Math.Max(1,ActualHeight-6);var grid=new Pen(new SolidColorBrush(Color.FromArgb(45,100,120,145)),1);dc.DrawLine(grid,new Point(4,3+height),new Point(4+width,3+height));Point? previous=null;
            long? previousValue=null;for(var index=0;index<values.Count;index++){var x=4+(values.Count==1?width/2:index*width/(values.Count-1));if(!values[index].HasValue){dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(226,85,85)),null,new Point(x,3+height),2.5,2.5);previous=null;previousValue=null;continue;}var value=values[index].Value;var y=3+height-value/max*height;var point=new Point(x,y);var brush=ColorFor(value);if(previous.HasValue)dc.DrawLine(new Pen(SegmentBrush(previousValue??value,value),1.8),previous.Value,point);dc.DrawEllipse(brush,null,point,2.2,2.2);previous=point;previousValue=value;}
        }
        private Brush ColorFor(long value)=>new SolidColorBrush(LatencyColor(value));
        private Brush SegmentBrush(long from,long to)=>new LinearGradientBrush(LatencyColor(from),LatencyColor(to),new Point(0,0),new Point(1,0));
        private Color LatencyColor(long value)
        {
            var blue=Color.FromRgb(59,140,255);var yellow=Color.FromRgb(244,197,66);var orange=Color.FromRgb(242,140,40);var red=Color.FromRgb(226,85,85);
            if(value<YellowThreshold)return blue;if(value<OrangeThreshold)return Blend(yellow,orange,(double)(value-YellowThreshold)/Math.Max(1,OrangeThreshold-YellowThreshold));if(value<RedThreshold)return Blend(orange,red,(double)(value-OrangeThreshold)/Math.Max(1,RedThreshold-OrangeThreshold));return red;
        }
        private static Color Blend(Color from,Color to,double amount){amount=Math.Max(0,Math.Min(1,amount));return Color.FromRgb((byte)(from.R+(to.R-from.R)*amount),(byte)(from.G+(to.G-from.G)*amount),(byte)(from.B+(to.B-from.B)*amount));}
    }
    public partial class PingMonitorWindow : Window
    {
        private readonly ObservableCollection<PingTarget> targets = new();
        private readonly ICollectionView targetView;
        private int intervalMilliseconds = 1000;
        private int timeoutMilliseconds;
        private int payloadSize = 32;
        private bool dontFragment;
        private int tracerouteRefreshSeconds = 60;
        private int rangeSeconds = 3600;
        private bool pauseAll;
        private bool fitAll;
        private bool graphDragging;
        private double graphDragStartX;
        private double graphDragStartOffset;
        private DateTime? graphViewEndUtc;
        private bool graphDragMoved;
        private bool graphZoomSelecting;
        private DateTime? graphZoomFromUtc;
        private DateTime? graphZoomToUtc;
        private DateTime? graphZoomSelectionStartUtc;
        private DateTime? graphZoomSelectionCurrentUtc;
        private DateTime? graphHoverUtc;
        private static readonly object GraphCursorMarker=new();
        private StreamWriter recordingWriter;
        private string recordingFile;
        private readonly Dictionary<PingTarget,int> recordedSamples=new();
        private int yellowLatencyMs = 50;
        private int orangeLatencyMs = 100;
        private int redLatencyMs = 200;
        private readonly object pendingRefreshGate = new();
        private readonly HashSet<PingTarget> pendingRefreshTargets = new();
        private readonly HashSet<string> shownCapacityWarnings = new(StringComparer.Ordinal);
        private readonly DispatcherTimer uiRefreshTimer;
        private readonly ComboBoxItem customGraphRangeItem;
        private string monitorName = "Ping Monitor";

        internal string MonitorDisplayName => monitorName;
        internal bool HasCustomMonitorName => !string.Equals(monitorName, "Ping Monitor", StringComparison.Ordinal);

        internal string DestinationDescription
        {
            get
            {
                if (targets.Count == 0) return "Empty window";
                var names = string.Join(", ", targets.Take(3).Select(target => target.Name));
                if (targets.Count > 3) names += $" and {targets.Count - 3} more";
                return targets.Count == 1 ? $"1 target · {names}" : $"{targets.Count} targets · {names}";
            }
        }

        public static void ShowTargets(Window owner, IEnumerable<SessionNode> nodes)
        {
            CreateWindow(owner, nodes);
        }

        public static void ShowSaveRebootTargets(Window owner, IEnumerable<SessionNode> nodes)
        {
            var window=CreateWindow(owner, nodes);
            if (window == null) return;
            SelectByTag(window.RangeBox, "300");
            window.rangeSeconds = 300;
            window.graphViewEndUtc = null;
            window.fitAll = true;
            window.ApplyViewMode();
            window.UpdateGraphPosition();
            window.RedrawAll();
        }

        public static void ShowTracerouteTargets(Window owner, IEnumerable<SessionNode> nodes)
        {
            var targetNodes = nodes.Where(node => node != null && !node.IsFolder && !string.IsNullOrWhiteSpace(node.Host)).ToList();
            var window=CreateWindow(owner, targetNodes);
            if (window == null) return;
            foreach (var node in targetNodes)
            {
                var target = window.targets.FirstOrDefault(candidate =>
                    (!string.IsNullOrWhiteSpace(node.FilePath) && string.Equals(candidate.SessionPath, node.FilePath, StringComparison.OrdinalIgnoreCase))
                    || string.Equals(candidate.Host, node.Host, StringComparison.OrdinalIgnoreCase));
                if (target == null) continue;
                target.RouteExpanded = true;
                target.NotifyAll();
                _ = target.TraceAsync();
            }
        }

        public static void ShowWindow(Window owner)
        {
            var window=new PingMonitorWindow();window.Show();window.Activate();
        }

        private static PingMonitorWindow CreateWindow(Window owner, IEnumerable<SessionNode> nodes)
        {
            var targetNodes=(nodes??Enumerable.Empty<SessionNode>()).Where(node=>node!=null&&!node.IsFolder&&!string.IsNullOrWhiteSpace(node.Host)).ToList();
            var monitors=Application.Current.Windows.OfType<PingMonitorWindow>().Where(window=>window.IsVisible).ToList();
            PingMonitorWindow window;
            if(monitors.Count==0)
            {
                window=new PingMonitorWindow();
                window.Show();
            }
            else
            {
                var dialog=new PingMonitorDestinationWindow(monitors,targetNodes.Count);
                if(owner!=null&&owner.IsVisible&&owner!=dialog)dialog.Owner=owner;
                if(dialog.ShowDialog()!=true)return null;
                window=dialog.CreateNew?new PingMonitorWindow():dialog.SelectedMonitor;
                if(window==null)return null;
                if(dialog.CreateNew)window.Show();
            }
            foreach(var node in targetNodes)
                window.AddTarget(node.Host,node.Name,node.DeviceIconKind,node.FilePath);
            window.ShowCapacityWarningIfNeeded();window.Activate();return window;
        }

        public PingMonitorWindow()
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            ConnectionRouteBox.ItemsSource=RelayRouteResolver.Choices();ConnectionRouteBox.SelectedIndex=0;
            targetView=CollectionViewSource.GetDefaultView(targets);
            PrepareIntervalChoices();
            customGraphRangeItem=new ComboBoxItem{Content="Custom",Tag="Custom",Visibility=Visibility.Collapsed};RangeBox.Items.Add(customGraphRangeItem);
            var settings=Services.AppSettings.Load();intervalMilliseconds=Math.Max(100,settings.PingIntervalMilliseconds);timeoutMilliseconds=settings.PingTimeoutMilliseconds;payloadSize=Math.Max(0,Math.Min(65500,settings.PingPayloadSize));dontFragment=settings.PingDontFragment;tracerouteRefreshSeconds=Math.Max(30,settings.PingTracerouteRefreshSeconds);SelectByTag(IntervalBox,intervalMilliseconds.ToString());SelectByTag(RangeBox,settings.PingGraphSeconds.ToString());fitAll=string.Equals(settings.PingViewMode,"FitAll",StringComparison.OrdinalIgnoreCase);yellowLatencyMs=Math.Max(1,settings.PingYellowLatencyMs);orangeLatencyMs=Math.Max(yellowLatencyMs+1,settings.PingOrangeLatencyMs);redLatencyMs=Math.Max(orangeLatencyMs+1,settings.PingRedLatencyMs);SelectByTag(LatencyProfileBox,settings.PingLatencyProfile);
            SourceInitialized += (_, __) => { ThemeWindowManager.Apply(this); TaskbarWindowIdentity.Set(this, "NetOps.Workspace.PingMonitor"); };
            PingItems.ItemsSource = targetView;
            uiRefreshTimer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(250)};
            uiRefreshTimer.Tick+=(_,__)=>FlushPendingTargetUpdates();
            uiRefreshTimer.Start();
            Loaded += (_, __) => {ApplyViewMode();UpdateGraphPosition();};
            Closed += (_, __) => { uiRefreshTimer.Stop();StopRecording();foreach (var target in targets) target.Stop(); };
        }
        private static void SelectByTag(ComboBox box,string value){foreach(ComboBoxItem item in box.Items)if(string.Equals(item.Tag?.ToString(),value,StringComparison.OrdinalIgnoreCase)){box.SelectedItem=item;return;}}
        private void PrepareIntervalChoices(){foreach(var item in IntervalBox.Items.OfType<ComboBoxItem>().ToList())if(int.TryParse(item.Tag?.ToString(),out var seconds))item.Tag=(seconds*1000).ToString();IntervalBox.Items.Insert(0,new ComboBoxItem{Content=Services.LocalizationService.Text("500 ms (High speed)"),Tag="500"});IntervalBox.Items.Insert(0,new ComboBoxItem{Content=Services.LocalizationService.Text("250 ms (High speed)"),Tag="250"});IntervalBox.Items.Insert(0,new ComboBoxItem{Content=Services.LocalizationService.Text("100 ms (High speed)"),Tag="100"});}

        private void AddTarget(string host, string name = null, string deviceIconKind = null, string sessionPath = null, string connectionRoute = "Default")
        {
            host = (host ?? "").Trim(); if (host.Length == 0) return;
            connectionRoute=string.IsNullOrWhiteSpace(connectionRoute)?"Default":connectionRoute;
            var existing = targets.FirstOrDefault(t => string.Equals(t.Host, host, StringComparison.OrdinalIgnoreCase) && t.SessionPath == sessionPath && string.Equals(t.ConnectionRoute,connectionRoute,StringComparison.OrdinalIgnoreCase));
            if (existing != null) { existing.IsPaused = false; existing.ApplyDeviceIcon(deviceIconKind); return; }
            var target = new PingTarget(host, string.IsNullOrWhiteSpace(name) ? host : name, () => intervalMilliseconds, () => timeoutMilliseconds, () => payloadSize, () => dontFragment, () => tracerouteRefreshSeconds, RefreshTarget, deviceIconKind, sessionPath, connectionRoute);
            target.IsCompact=fitAll;targets.Add(target); target.Start(); _ = target.ResolveAsync(); _ = target.TraceAsync(); RefreshSummary();UpdateFitLayout();
            Dispatcher.BeginInvoke(new Action(()=>{target.NotifyAll();Redraw(target);}),DispatcherPriority.Loaded);
        }

        private void AddPing_Click(object sender, RoutedEventArgs e)
        {
            if (!TryExpandTargetInput(HostBox.Text, out var hosts, out var error))
            {
                ModernMessageWindow.ShowMessage(this, "Ping Monitor", error, ModernMessageKind.Warning);
                HostBox.Focus();
                return;
            }
            var route=(ConnectionRouteBox.SelectedItem as RelayRouteChoice)?.Id??"Default";
            foreach (var host in hosts) AddTarget(host, connectionRoute:route);
            SetHostBoxPrefix(PreferredIpv4Prefix(hosts.LastOrDefault()));
            HostBox.Focus();
            ShowCapacityWarningIfNeeded();
        }
        private void RenameMonitor_Click(object sender, RoutedEventArgs e)
        {
            var prompt = new TextPromptWindow("Rename Ping Monitor", "Name", monitorName) { Owner = this };
            if (prompt.ShowDialog() != true || string.IsNullOrWhiteSpace(prompt.Value)) return;
            monitorName = prompt.Value;
            MonitorNameText.Text = monitorName;
            Title = monitorName;
        }
        private void AddClipboardTargets_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var text = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
                HostBox.Text = (text ?? string.Empty).Replace("\r\n", ",").Replace('\r', ',').Replace('\n', ',').Replace(';', ',').Replace('\t', ',');
                AddPing_Click(sender, e);
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Ping Monitor", ex.Message, ModernMessageKind.Warning); }
        }
        private void HostBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) AddPing_Click(sender, e); }
        private void HostBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(HostBox.Text))
                SetHostBoxPrefix(PreferredIpv4Prefix());
        }

        private void SetHostBoxPrefix(string prefix)
        {
            HostBox.Text = prefix ?? string.Empty;
            HostBox.CaretIndex = HostBox.Text.Length;
            HostBox.SelectionLength = 0;
        }

        private string PreferredIpv4Prefix(string preferredHost = null) =>
            Ipv4Prefix(preferredHost)
            ?? targets.Reverse().Select(target => Ipv4Prefix(target.Host)).FirstOrDefault(prefix => prefix != null);

        public static string Ipv4Prefix(string host)
        {
            var normalized = NetworkAddress.NormalizeHost(host);
            if (!IPAddress.TryParse(normalized, out var address)
                || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                return null;
            var bytes = address.GetAddressBytes();
            return $"{bytes[0]}.{bytes[1]}.{bytes[2]}.";
        }

        internal static bool TryExpandTargetInput(string input, out List<string> hosts, out string error)
        {
            hosts = new List<string>();
            error = string.Empty;
            var tokens=(input??string.Empty).Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            if(tokens.Length==0){error="Enter a host name or IP address.";return false;}
            string prefix=null;
            foreach(var token in tokens)
            {
                var value=NormalizePingTargetToken(token);
                if(value.Length==0)continue;
                if(!value.Contains('.')&&prefix!=null)value=prefix+value;
                var dash=value.LastIndexOf('-');
                if(dash>value.LastIndexOf('.'))
                {
                    var startText=value[..dash];var endText=value[(dash+1)..];
                    if(!IPAddress.TryParse(startText,out var start)||start.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork
                        ||!int.TryParse(endText,out var endOctet)||endOctet<0||endOctet>255)
                    {error=$"Invalid IP range: {token}";return false;}
                    var bytes=start.GetAddressBytes();var startOctet=bytes[3];
                    if(endOctet<startOctet){error=$"The end of {token} must be greater than or equal to its start.";return false;}
                    prefix=$"{bytes[0]}.{bytes[1]}.{bytes[2]}.";
                    for(var octet=startOctet;octet<=endOctet;octet++)hosts.Add(prefix+octet);
                }
                else
                {
                    var normalized=NetworkAddress.NormalizeHost(value);
                    if(IPAddress.TryParse(normalized,out var address))
                    {
                        if(address.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork)
                        {error=$"Only IPv4 ranges are supported: {token}";return false;}
                        var bytes=address.GetAddressBytes();prefix=$"{bytes[0]}.{bytes[1]}.{bytes[2]}.";
                        hosts.Add(normalized);
                    }
                    else if(Uri.CheckHostName(normalized)==UriHostNameType.Dns)hosts.Add(normalized);
                    else {error=$"Invalid host name or IP address: {token}";return false;}
                }
                if(hosts.Count>15){error="A maximum of 15 IP addresses can be added at once.";return false;}
            }
            hosts=hosts.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if(hosts.Count==0){error="Enter at least one valid host or IP address.";return false;}
            return true;
        }
        internal static string NormalizePingTargetToken(string token)
        {
            var value=(token??string.Empty).Trim().Trim('"','\'');
            if(value.StartsWith("[",StringComparison.Ordinal))
            {
                var separator=value.IndexOf("](",StringComparison.Ordinal);
                if(separator>1&&value.EndsWith(")",StringComparison.Ordinal))
                {
                    var label=value.Substring(1,separator-1).Trim();
                    var destination=value.Substring(separator+2,value.Length-separator-3).Trim();
                    value=(IPAddress.TryParse(label,out _)||label.Contains('.'))&&Uri.CheckHostName(label)!=UriHostNameType.Unknown?label:destination;
                }
            }
            if(Uri.TryCreate(value,UriKind.Absolute,out var uri)
                && (uri.Scheme.Equals(Uri.UriSchemeHttp,StringComparison.OrdinalIgnoreCase)
                    ||uri.Scheme.Equals(Uri.UriSchemeHttps,StringComparison.OrdinalIgnoreCase)))
                value=uri.DnsSafeHost;
            return NetworkAddress.NormalizeHost(value.Trim().TrimEnd('/'));
        }
        private void IntervalBox_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (IntervalBox?.SelectedItem is ComboBoxItem i && int.TryParse(i.Tag?.ToString(), out var value)){intervalMilliseconds = Math.Max(100,value);ShowCapacityWarningIfNeeded();} }
        private void RangeBox_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (RangeBox?.SelectedItem is ComboBoxItem i && int.TryParse(i.Tag?.ToString(), out var value)) { rangeSeconds = value;graphViewEndUtc=null;graphZoomFromUtc=null;graphZoomToUtc=null;SetGraphZoomRangeDisplay(false);UpdateGraphPosition(); RedrawAll(); } }
        private void LatencyProfileBox_SelectionChanged(object sender,SelectionChangedEventArgs e)
        {
            if(LatencyProfileBox?.SelectedItem is not ComboBoxItem item)return;var profile=item.Tag?.ToString()??"LAN";var settings=Services.AppSettings.Load();if(profile=="LAN"){yellowLatencyMs=50;orangeLatencyMs=100;redLatencyMs=200;}else if(profile=="WAN"){yellowLatencyMs=100;orangeLatencyMs=250;redLatencyMs=500;}else{yellowLatencyMs=Math.Max(1,settings.PingYellowLatencyMs);orangeLatencyMs=Math.Max(yellowLatencyMs+1,settings.PingOrangeLatencyMs);redLatencyMs=Math.Max(orangeLatencyMs+1,settings.PingRedLatencyMs);}settings.PingLatencyProfile=profile;settings.PingYellowLatencyMs=yellowLatencyMs;settings.PingOrangeLatencyMs=orangeLatencyMs;settings.PingRedLatencyMs=redLatencyMs;settings.Save();UpdateLatencyStatus(profile);RedrawAll();
        }
        private void UpdateLatencyStatus(string profile){if(YellowLatencyStatusText==null)return;YellowLatencyStatusText.Text=yellowLatencyMs+" ms";OrangeLatencyStatusText.Text=orangeLatencyMs+" ms";RedLatencyStatusText.Text=redLatencyMs+" ms";}
        private void PauseAll_Click(object sender, RoutedEventArgs e) { pauseAll = !pauseAll; foreach (var t in targets) t.IsPaused = pauseAll; PauseAllIcon.Text = pauseAll ? "\uE768" : "\uE769"; PauseAllText.Text = pauseAll ? "Resume all" : "Pause all"; RefreshSummary(); }
        private void ClearHistory_Click(object sender,RoutedEventArgs e){foreach(var target in targets){target.ClearHistory();if(recordingWriter!=null)recordedSamples[target]=0;}RedrawAll();RefreshSummary();}
        private void OpenPingSettings_Click(object sender,RoutedEventArgs e)
        {
            SettingsWindow.OpenNormal(dialog => dialog.SelectPingTab(), () => {
            var settings=Services.AppSettings.Load();intervalMilliseconds=Math.Max(100,settings.PingIntervalMilliseconds);timeoutMilliseconds=settings.PingTimeoutMilliseconds;payloadSize=Math.Max(0,Math.Min(65500,settings.PingPayloadSize));dontFragment=settings.PingDontFragment;tracerouteRefreshSeconds=Math.Max(30,settings.PingTracerouteRefreshSeconds);SelectByTag(IntervalBox,intervalMilliseconds.ToString());SelectByTag(RangeBox,settings.PingGraphSeconds.ToString());yellowLatencyMs=Math.Max(1,settings.PingYellowLatencyMs);orangeLatencyMs=Math.Max(yellowLatencyMs+1,settings.PingOrangeLatencyMs);redLatencyMs=Math.Max(orangeLatencyMs+1,settings.PingRedLatencyMs);SelectByTag(LatencyProfileBox,settings.PingLatencyProfile);fitAll=string.Equals(settings.PingViewMode,"FitAll",StringComparison.OrdinalIgnoreCase);foreach(var target in targets)target.NotifyAll();ApplyViewMode();UpdateLatencyStatus(settings.PingLatencyProfile);RedrawAll();
            });
        }
        private void ViewMode_Click(object sender, RoutedEventArgs e){fitAll=!fitAll;ApplyViewMode();}
        private void Record_Click(object sender,RoutedEventArgs e)
        {
            if(recordingWriter!=null){StopRecording();return;}
            var dialog=new Microsoft.Win32.SaveFileDialog{Title=Services.LocalizationService.Text("Save ping recording"),Filter="CSV files (*.csv)|*.csv|All files (*.*)|*.*",DefaultExt=".csv",AddExtension=true,FileName="PingMonitor_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".csv"};
            if(dialog.ShowDialog(this)!=true)return;
            try
            {
                recordingFile=dialog.FileName;recordingWriter=new StreamWriter(recordingFile,false,new UTF8Encoding(true)){AutoFlush=true};recordingWriter.WriteLine("Timestamp,Device,Target,Resolved address,Status,Latency ms");recordedSamples.Clear();foreach(var target in targets)recordedSamples[target]=target.Snapshot().Count;UpdateRecordingUi(true);
            }
            catch(Exception ex){StopRecording();ModernMessageWindow.ShowMessage(this,Services.LocalizationService.Text("Ping recording"),ex.Message,ModernMessageKind.Error);}
        }
        private void PingDataMenu_Click(object sender,RoutedEventArgs e)
        {
            if(sender is not Button button||button.ContextMenu==null)return;
            button.ContextMenu.PlacementTarget=button;button.ContextMenu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;button.ContextMenu.IsOpen=true;
        }
        private void SaveTargets_Click(object sender,RoutedEventArgs e)
        {
            var dialog=new Microsoft.Win32.SaveFileDialog{Title=Services.LocalizationService.Text("Save ping target list"),Filter="Ping target lists (*.pingtargets.json)|*.pingtargets.json|JSON files (*.json)|*.json",DefaultExt=".pingtargets.json",AddExtension=true,FileName="PingTargets_"+DateTime.Now.ToString("yyyyMMdd")+".pingtargets.json"};
            if(dialog.ShowDialog(this)!=true)return;
            try
            {
                var items=targets.Select(target=>new SavedPingTarget{Host=target.Host,Name=target.Name,DeviceIconKind=target.DeviceIconKind,ConnectionRoute=target.ConnectionRoute,ShowInFitAll=target.ShowInFitAll}).ToList();
                File.WriteAllText(dialog.FileName,JsonConvert.SerializeObject(items,Formatting.Indented),new UTF8Encoding(true));
                ModernMessageWindow.ShowMessage(this,Services.LocalizationService.Text("Ping targets saved"),Services.LocalizationService.Format("PingTargetsSaved",items.Count,dialog.FileName),ModernMessageKind.Information);
            }
            catch(Exception ex){ModernMessageWindow.ShowMessage(this,Services.LocalizationService.Text("Save ping target list"),ex.Message,ModernMessageKind.Error);}
        }
        private void LoadTargets_Click(object sender,RoutedEventArgs e)
        {
            var dialog=new Microsoft.Win32.OpenFileDialog{Title=Services.LocalizationService.Text("Load ping target list"),Filter="Ping target lists (*.pingtargets.json;*.json)|*.pingtargets.json;*.json|All files (*.*)|*.*",CheckFileExists=true,Multiselect=false};
            if(dialog.ShowDialog(this)!=true)return;
            try
            {
                var items=JsonConvert.DeserializeObject<List<SavedPingTarget>>(File.ReadAllText(dialog.FileName,Encoding.UTF8))??new List<SavedPingTarget>();var before=targets.Count;
                foreach(var item in items.Where(item=>!string.IsNullOrWhiteSpace(item.Host))){AddTarget(item.Host,item.Name,item.DeviceIconKind,connectionRoute:item.ConnectionRoute);var loaded=targets.FirstOrDefault(target=>string.Equals(target.Host,item.Host,StringComparison.OrdinalIgnoreCase)&&string.Equals(target.ConnectionRoute,item.ConnectionRoute??"Default",StringComparison.OrdinalIgnoreCase));if(loaded!=null)loaded.ShowInFitAll=item.ShowInFitAll;}
                targetView.Refresh();UpdateFitLayout();ShowCapacityWarningIfNeeded();
                ModernMessageWindow.ShowMessage(this,Services.LocalizationService.Text("Ping targets loaded"),Services.LocalizationService.Format("PingTargetsLoaded",targets.Count-before,targets.Count),ModernMessageKind.Information);
            }
            catch(Exception ex){ModernMessageWindow.ShowMessage(this,Services.LocalizationService.Text("Load ping target list"),ex.Message,ModernMessageKind.Error);}
        }
        private void LoadRecording_Click(object sender,RoutedEventArgs e)
        {
            var dialog=new Microsoft.Win32.OpenFileDialog{Title=Services.LocalizationService.Text("Open ping recording"),Filter="CSV files (*.csv)|*.csv|All files (*.*)|*.*",CheckFileExists=true,Multiselect=false};
            if(dialog.ShowDialog(this)!=true)return;
            if(targets.Count>0&&!ModernMessageWindow.Confirm(this,Services.LocalizationService.Text("Open ping recording?"),Services.LocalizationService.Text("The active ping targets will be stopped and replaced by the recorded targets."),Services.LocalizationService.Text("Open recording"),ModernMessageKind.Question))return;
            try
            {
                var rows=File.ReadLines(dialog.FileName,Encoding.UTF8).Skip(1).Select(ParseCsvLine).Where(columns=>columns.Count>=6).Select(columns=>new RecordedPingRow{Timestamp=DateTime.TryParse(columns[0],out var time)?time.ToUniversalTime():DateTime.MinValue,Name=columns[1],Host=columns[2],Resolved=columns[3],Milliseconds=long.TryParse(columns[5],out var ms)?ms:(long?)null}).Where(row=>row.Timestamp!=DateTime.MinValue&&!string.IsNullOrWhiteSpace(row.Host)).ToList();
                foreach(var target in targets)target.Stop();targets.Clear();recordedSamples.Clear();
                foreach(var group in rows.GroupBy(row=>row.Host,StringComparer.OrdinalIgnoreCase))
                {
                    var first=group.First();var target=new PingTarget(first.Host,string.IsNullOrWhiteSpace(first.Name)?first.Host:first.Name,()=>intervalMilliseconds,()=>timeoutMilliseconds,()=>payloadSize,()=>dontFragment,()=>tracerouteRefreshSeconds,RefreshTarget);target.LoadRecording(group.Select(row=>new PingSample{Time=row.Timestamp,Milliseconds=row.Milliseconds}),first.Resolved);targets.Add(target);
                }
                var newest=rows.Select(row=>row.Timestamp).DefaultIfEmpty(DateTime.UtcNow).Max();graphViewEndUtc=newest<DateTime.UtcNow.AddSeconds(-1)?newest:(DateTime?)null;targetView.Refresh();ApplyViewMode();RefreshSummary();UpdateGraphPosition();RedrawAll();
            }
            catch(Exception ex){ModernMessageWindow.ShowMessage(this,Services.LocalizationService.Text("Open ping recording"),ex.Message,ModernMessageKind.Error);}
        }
        private static List<string> ParseCsvLine(string line)
        {
            var values=new List<string>();var value=new StringBuilder();var quoted=false;
            for(var index=0;index<(line?.Length??0);index++){var character=line[index];if(character=='\"'){if(quoted&&index+1<line.Length&&line[index+1]=='\"'){value.Append('\"');index++;}else quoted=!quoted;}else if(character==','&&!quoted){values.Add(value.ToString());value.Clear();}else value.Append(character);}values.Add(value.ToString());return values;
        }
        private void StopRecording(){try{recordingWriter?.Dispose();}catch{}recordingWriter=null;recordedSamples.Clear();UpdateRecordingUi(false);}
        private void UpdateRecordingUi(bool active)
        {
            if(RecordText==null)return;RecordText.Text=Services.LocalizationService.Text(active?"Stop recording":"Record");RecordIcon.Text=active?"\uE71A":"\uE7C8";RecordingStatusText.Text=active?Services.LocalizationService.Text("Recording to CSV"):"";RecordButton.ToolTip=active?recordingFile:Services.LocalizationService.Text("Write future ping measurements to a CSV file");
        }
        private void RecordNewSamples(PingTarget target)
        {
            if(recordingWriter==null)return;var samples=target.Snapshot();var start=recordedSamples.TryGetValue(target,out var count)&&count<=samples.Count?count:0;for(var index=start;index<samples.Count;index++){var sample=samples[index];recordingWriter.WriteLine(string.Join(",",Csv(sample.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff")),Csv(target.Name),Csv(target.Host),Csv(target.ResolvedText),Csv(sample.Milliseconds.HasValue?target.Status.ToString():PingState.Timeout.ToString()),sample.Milliseconds?.ToString(System.Globalization.CultureInfo.InvariantCulture)??""));}recordedSamples[target]=samples.Count;
        }
        private static string Csv(string value)=>"\""+(value??string.Empty).Replace("\"","\"\"")+"\"";
        private void ApplyViewMode(){PingScrollViewer.VerticalScrollBarVisibility=fitAll?ScrollBarVisibility.Disabled:ScrollBarVisibility.Auto;ViewModeIcon.Text=fitAll?"\uE8A7":"\uE73F";ViewModeText.Text=fitAll?"Scrollable":"Fit all";ViewModeButton.ToolTip=fitAll?"Use the scrollable detailed view":"Fit all ping graphs into the window";if(fitAll)foreach(var target in targets){target.RouteExpanded=false;target.NotifyAll();}targetView.Filter=fitAll?item=>item is PingTarget target&&target.ShowInFitAll:null;targetView.Refresh();PingItems.ItemsPanel=(ItemsPanelTemplate)FindResource(fitAll?"PingFitPanel":"PingScrollablePanel");if(fitAll)PingScrollViewer.ScrollToTop();UpdateFitLayout();Dispatcher.BeginInvoke(new Action(()=>{if(fitAll)PingScrollViewer.ScrollToTop();}),System.Windows.Threading.DispatcherPriority.Loaded);}
        private void PingScrollViewer_SizeChanged(object sender,SizeChangedEventArgs e){if(fitAll)UpdateFitLayout();}
        private void UpdateFitLayout(){var count=Math.Max(1,fitAll?targets.Count(target=>target.ShowInFitAll):targets.Count);var available=Math.Max(80,PingScrollViewer.ActualHeight-30);PingItems.Height=fitAll?available:double.NaN;var cardHeight=available/count;var showMetrics=fitAll&&cardHeight>=135&&PingScrollViewer.ActualWidth>=760;var chart=Math.Max(28,cardHeight-34);foreach(var target in targets){target.IsCompact=fitAll;target.ShowMetricsInCompact=showMetrics;target.ChartHeight=fitAll?chart:112;target.NotifyAll();}Dispatcher.BeginInvoke(new Action(RedrawAll),System.Windows.Threading.DispatcherPriority.Loaded);}
        private void PauseOne_Click(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.Tag is PingTarget t) { t.IsPaused = !t.IsPaused; RefreshTarget(t); } }
        private void RestartOne_Click(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.Tag is PingTarget t) { t.Restart();if(recordingWriter!=null)recordedSamples[t]=0; RefreshTarget(t); } }
        private void CloseOne_Click(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.Tag is PingTarget t) { t.Stop(); targets.Remove(t); RefreshSummary();UpdateFitLayout(); } }
        private void ToggleFitVisibility_Click(object sender,RoutedEventArgs e){if((sender as FrameworkElement)?.Tag is not PingTarget target)return;target.ShowInFitAll=!target.ShowInFitAll;target.NotifyAll();if(fitAll)targetView.Refresh();UpdateFitLayout();}
        private async void ToggleRoute_Click(object sender,RoutedEventArgs e)
        {
            if((sender as FrameworkElement)?.Tag is not PingTarget target)return;target.RouteExpanded=!target.RouteExpanded;target.NotifyAll();if(target.RouteExpanded&&target.RouteHops.Count==0)await target.TraceAsync();
        }
        private async void RunTraceroute_Click(object sender,RoutedEventArgs e){if((sender as FrameworkElement)?.Tag is PingTarget target)await target.TraceAsync();}
        private void RouteLive_Click(object sender,RoutedEventArgs e){if((sender as FrameworkElement)?.Tag is PingTarget target)target.ReturnToLiveRoute();}
        private void RouteTimeBadge_Click(object sender,MouseButtonEventArgs e){if((sender as FrameworkElement)?.Tag is PingTarget target&&target.IsViewingHistoricalRoute){target.ReturnToLiveRoute();e.Handled=true;}}
        private void Chart_Loaded(object sender, RoutedEventArgs e) { if (sender is Canvas c) DrawChart(c, c.Tag as PingTarget); }
        private void Chart_SizeChanged(object sender, SizeChangedEventArgs e) { if (sender is Canvas c) DrawChart(c, c.Tag as PingTarget); }
        private void Chart_MouseLeftButtonDown(object sender,MouseButtonEventArgs e){if(sender is not Canvas canvas||rangeSeconds<=0)return;ClearSynchronizedCursor();graphDragging=true;graphDragMoved=false;graphZoomSelecting=(Keyboard.Modifiers&ModifierKeys.Shift)==ModifierKeys.Shift;graphDragStartX=e.GetPosition(canvas).X;graphDragStartOffset=CurrentGraphOffset();if(graphZoomSelecting){graphZoomSelectionStartUtc=GraphTimeAt(canvas,canvas.Tag as PingTarget,e.GetPosition(canvas));graphZoomSelectionCurrentUtc=graphZoomSelectionStartUtc;}Mouse.Capture(canvas,CaptureMode.SubTree);e.Handled=true;}
        private void Chart_MouseMove(object sender,MouseEventArgs e)
        {
            if(sender is not Canvas canvas)return;
            if(!graphDragging||e.LeftButton!=MouseButtonState.Pressed){UpdateSynchronizedCursor(canvas,e.GetPosition(canvas));return;}
            if(rangeSeconds<=0)return;var width=Math.Max(1,canvas.ActualWidth-50);var delta=e.GetPosition(canvas).X-graphDragStartX;if(!graphDragMoved&&Math.Abs(delta)<SystemParameters.MinimumHorizontalDragDistance)return;graphDragMoved=true;if(graphZoomSelecting){graphZoomSelectionCurrentUtc=GraphTimeAt(canvas,canvas.Tag as PingTarget,e.GetPosition(canvas));RedrawAll();e.Handled=true;return;}var requested=Math.Max(0,Math.Min(MaxGraphOffset(),graphDragStartOffset+delta/width*rangeSeconds));graphViewEndUtc=requested<1?null:DateTime.UtcNow.AddSeconds(-requested);UpdateGraphPosition();RedrawAll();e.Handled=true;
        }
        private async void Chart_MouseLeftButtonUp(object sender,MouseButtonEventArgs e)
        {
            if(!graphDragging)return;
            // Releasing capture raises LostMouseCapture synchronously. Preserve
            // the completed selection before that handler clears drag state.
            var applyZoom=graphZoomSelecting&&graphDragMoved&&graphZoomSelectionStartUtc.HasValue&&graphZoomSelectionCurrentUtc.HasValue;
            var zoomStart=graphZoomSelectionStartUtc;
            var zoomEnd=graphZoomSelectionCurrentUtc;
            graphDragging=false;
            if(sender is Canvas canvas)
            {
                var position=e.GetPosition(canvas);
                UpdateSynchronizedCursor(canvas,position);
                if(applyZoom)
                {
                    graphZoomFromUtc=zoomStart.Value<zoomEnd.Value?zoomStart:zoomEnd;
                    graphZoomToUtc=zoomStart.Value>zoomEnd.Value?zoomStart:zoomEnd;
                    if((graphZoomToUtc.Value-graphZoomFromUtc.Value).TotalSeconds<1){graphZoomFromUtc=null;graphZoomToUtc=null;}
                    graphViewEndUtc=null;
                    SetGraphZoomRangeDisplay(graphZoomFromUtc.HasValue&&graphZoomToUtc.HasValue);
                }
                else if(!graphDragMoved&&canvas.Tag is PingTarget target)
                {
                    var selectedUtc=GraphTimeAt(canvas,target,position);
                    target.RouteExpanded=true;
                    if(!target.ShowRouteAt(selectedUtc))await target.TraceAsync();
                    target.NotifyAll();
                }
                canvas.ReleaseMouseCapture();
            }
            graphZoomSelecting=false;graphZoomSelectionStartUtc=null;graphZoomSelectionCurrentUtc=null;UpdateGraphPosition();RedrawAll();
            e.Handled=true;
        }
        private void Chart_MouseLeave(object sender,MouseEventArgs e){if(!graphDragging)ClearSynchronizedCursor();}
        private void Chart_LostMouseCapture(object sender,MouseEventArgs e){graphDragging=false;graphZoomSelecting=false;graphZoomSelectionStartUtc=null;graphZoomSelectionCurrentUtc=null;}
        private void GraphPosition_Click(object sender,MouseButtonEventArgs e){graphViewEndUtc=null;graphZoomFromUtc=null;graphZoomToUtc=null;graphDragging=false;graphZoomSelecting=false;Mouse.Capture(null);SetGraphZoomRangeDisplay(false);UpdateGraphPosition();RedrawAll();e.Handled=true;}
        private void SetGraphZoomRangeDisplay(bool zoomed)
        {
            if(customGraphRangeItem==null||RangeBox==null)return;
            if(zoomed){customGraphRangeItem.Visibility=Visibility.Visible;RangeBox.SelectedItem=customGraphRangeItem;return;}
            if(ReferenceEquals(RangeBox.SelectedItem,customGraphRangeItem))SelectByTag(RangeBox,rangeSeconds.ToString());
            customGraphRangeItem.Visibility=Visibility.Collapsed;
        }
        private DateTime GraphTimeAt(Canvas canvas,PingTarget target,Point position)
        {
            const double left=42,right=8;var plotWidth=Math.Max(1,canvas.ActualWidth-left-right);
            var window=VisibleWindow(target);var now=window.To;var from=window.From;
            var ratio=Math.Max(0,Math.Min(1,(position.X-left)/plotWidth));
            return from.AddSeconds((now-from).TotalSeconds*ratio);
        }
        private double MaxGraphOffset(){var earliest=targets.SelectMany(target=>target.Snapshot()).Select(sample=>sample.Time).DefaultIfEmpty(DateTime.UtcNow).Min();return Math.Max(0,(DateTime.UtcNow-earliest).TotalSeconds);}
        private double CurrentGraphOffset()=>graphViewEndUtc.HasValue?Math.Max(0,(DateTime.UtcNow-graphViewEndUtc.Value).TotalSeconds):0;
        private void UpdateGraphPosition(){if(GraphPositionText==null)return;if(graphZoomFromUtc.HasValue&&graphZoomToUtc.HasValue){GraphPositionText.Text=$"Zoom: {graphZoomFromUtc.Value.ToLocalTime():HH:mm:ss} – {graphZoomToUtc.Value.ToLocalTime():HH:mm:ss}";return;}var offset=CurrentGraphOffset();GraphPositionText.Text=offset<1?Services.LocalizationService.Text("Live"):string.Format(Services.LocalizationService.Text("History: {0} ago"),FormatHistoryOffset(offset));}
        private static string FormatHistoryOffset(double seconds){var span=TimeSpan.FromSeconds(seconds);return span.TotalHours>=1?span.ToString(@"h\:mm\:ss"):span.ToString(@"m\:ss");}
        private void RefreshTarget(PingTarget target)
        {
            if(target==null)return;
            lock(pendingRefreshGate)pendingRefreshTargets.Add(target);
        }
        private void FlushPendingTargetUpdates()
        {
            PingTarget[] pending;
            lock(pendingRefreshGate){if(pendingRefreshTargets.Count==0)return;pending=pendingRefreshTargets.ToArray();pendingRefreshTargets.Clear();}
            foreach(var target in pending.Where(target=>targets.Contains(target))){RecordNewSamples(target);ApplyStatisticsWindow(target);target.NotifyAll();if(Redraw(target)==0&&(!fitAll||target.ShowInFitAll))Dispatcher.BeginInvoke(new Action(()=>Redraw(target)),DispatcherPriority.Loaded);}
            RefreshSummary();UpdateGraphPosition();LastUpdateText.Text="Last update: "+DateTime.Now.ToString("HH:mm:ss");
        }
        private void ShowCapacityWarningIfNeeded()
        {
            if(!IsLoaded||targets.Count==0)return;
            var recommendedLimit=intervalMilliseconds<=100?10:intervalMilliseconds<=250?20:intervalMilliseconds<=500?35:intervalMilliseconds<=1000?75:intervalMilliseconds<=2000?125:intervalMilliseconds<5000?175:250;
            if(targets.Count<=recommendedLimit)return;
            var warningKey=intervalMilliseconds+":"+recommendedLimit;
            if(!shownCapacityWarnings.Add(warningKey))return;
            var intervalText=(intervalMilliseconds/1000d).ToString("0.###",System.Globalization.CultureInfo.CurrentCulture);ModernMessageWindow.ShowMessage(this,Services.LocalizationService.Text("High ping monitor load"),Services.LocalizationService.Format("PingCapacityWarning",targets.Count,intervalText,recommendedLimit),ModernMessageKind.Warning);
        }
        private void RedrawAll() { foreach (var t in targets) { ApplyStatisticsWindow(t); Redraw(t); } }
        private int Redraw(PingTarget target) { var count=0;foreach (var canvas in FindVisualChildren<Canvas>(PingItems).Where(c => ReferenceEquals(c.Tag, target))){DrawChart(canvas,target);count++;}return count; }
        private (DateTime From,DateTime To) VisibleWindow(PingTarget target)
        {
            if(graphZoomFromUtc.HasValue&&graphZoomToUtc.HasValue)return(graphZoomFromUtc.Value,graphZoomToUtc.Value);
            var liveNow=DateTime.UtcNow;
            var to=rangeSeconds==0?liveNow:(graphViewEndUtc??liveNow);
            var from=rangeSeconds==0?target.StartedAt:to.AddSeconds(-rangeSeconds);
            return(from,to);
        }
        private void ApplyStatisticsWindow(PingTarget target){var window=VisibleWindow(target);target.SetStatisticsWindow(window.From,window.To);}
        private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject { if (root == null) yield break; for (var i=0;i<VisualTreeHelper.GetChildrenCount(root);i++) { var child=VisualTreeHelper.GetChild(root,i); if(child is T typed) yield return typed; foreach(var nested in FindVisualChildren<T>(child)) yield return nested; } }

        private void DrawChart(Canvas canvas, PingTarget target)
        {
            canvas.Children.Clear(); if (target == null || canvas.ActualWidth < 20) return;
            var visibleWindow=VisibleWindow(target);var now=visibleWindow.To;var from=visibleWindow.From;var samples=target.SnapshotRange(from,now);
            var width=canvas.ActualWidth; var height=canvas.ActualHeight; const double left=42, right=8, top=8, bottom=20; var plotWidth=Math.Max(1,width-left-right);var plotHeight=Math.Max(1,height-top-bottom);var gridBrush=new SolidColorBrush(Color.FromArgb(55,100,120,145));var minorTimeGridBrush=new SolidColorBrush(Color.FromArgb(24,100,120,145));var quarterTimeGridBrush=new SolidColorBrush(Color.FromArgb(44,100,120,145));var majorTimeGridBrush=new SolidColorBrush(Color.FromArgb(88,100,120,145)); var labelBrush=(Brush)FindResource("SecondaryBrush");var lineBrush=(Brush)FindResource("AccentBrush");
            var highest=0L;foreach(var sample in samples)if(sample.Milliseconds.HasValue&&sample.Milliseconds.Value>highest)highest=sample.Milliseconds.Value;var max=Math.Max(10,highest==0?10:Math.Ceiling(highest*1.15));
            for(int i=0;i<=2;i++){var y=top+plotHeight*i/2;canvas.Children.Add(new Line{X1=left,X2=left+plotWidth,Y1=y,Y2=y,Stroke=gridBrush,StrokeThickness=1});AddLabel(canvas,Math.Round(max*(2-i)/2)+" ms",2,y-7,labelBrush);}
            var span=Math.Max(1,(now-from).TotalSeconds);foreach(var tick in GraphTimeGridTicks(from,now)){var x=left+Math.Max(0,Math.Min(plotWidth,(tick.Time-from).TotalSeconds/span*plotWidth));var tickBrush=tick.Level==2?majorTimeGridBrush:tick.Level==1?quarterTimeGridBrush:minorTimeGridBrush;canvas.Children.Add(new Line{X1=x,X2=x,Y1=top,Y2=top+plotHeight,Stroke=tickBrush,StrokeThickness=tick.Level==2?1.35:tick.Level==1?1:.65});if(tick.ShowLabel){var time=tick.Time.ToLocalTime();AddCenteredLabel(canvas,time.ToString(span>=86400?"dd.MM HH:mm":span<=120?"HH:mm:ss":"HH:mm"),x,top+plotHeight+3,labelBrush,left,left+plotWidth);}}
            if(samples.Count==0){if(graphHoverUtc.HasValue)DrawGraphCursor(canvas,target,graphHoverUtc.Value,from,now,max);return;}var renderSamples=DownsampleSamples(samples,Math.Max(160,(int)Math.Ceiling(plotWidth*1.5)));Point? previousSuccess=null;long? previousSuccessValue=null;Polyline timeoutLine=null;var missingSincePreviousSuccess=false;
            foreach(var sample in renderSamples)
            {
                var x=left+Math.Max(0,Math.Min(plotWidth,(sample.Time-from).TotalSeconds/span*plotWidth));
                if(!sample.Milliseconds.HasValue)
                {
                    var y=top+plotHeight;if(timeoutLine==null){timeoutLine=new Polyline{Stroke=Brushes.IndianRed,StrokeThickness=2};canvas.Children.Add(timeoutLine);}timeoutLine.Points.Add(new Point(x,y));canvas.Children.Add(new Ellipse{Width=5,Height=5,Fill=Brushes.IndianRed,Margin=new Thickness(x-2.5,y-2.5,0,0),ToolTip="Timeout"});missingSincePreviousSuccess=true;continue;
                }
                timeoutLine=null;var sy=top+plotHeight-(sample.Milliseconds.Value/max*plotHeight);var point=new Point(x,sy);var sampleBrush=LatencyBrush(sample.Milliseconds.Value,lineBrush);
                if(previousSuccess.HasValue)canvas.Children.Add(new Line{X1=previousSuccess.Value.X,Y1=previousSuccess.Value.Y,X2=point.X,Y2=point.Y,Stroke=missingSincePreviousSuccess?labelBrush:LatencySegmentBrush(previousSuccessValue??sample.Milliseconds.Value,sample.Milliseconds.Value,lineBrush),StrokeThickness=missingSincePreviousSuccess?1.25:2,StrokeDashArray=missingSincePreviousSuccess?new DoubleCollection{3,3}:null,Opacity=missingSincePreviousSuccess?0.75:1});
                if(sample.Milliseconds.Value>=yellowLatencyMs)canvas.Children.Add(new Ellipse{Width=6,Height=6,Fill=sampleBrush,Stroke=sampleBrush,Margin=new Thickness(x-3,sy-3,0,0),ToolTip=sample.Milliseconds.Value+" ms"});
                previousSuccess=point;previousSuccessValue=sample.Milliseconds.Value;missingSincePreviousSuccess=false;
            }
            if(graphHoverUtc.HasValue)DrawGraphCursor(canvas,target,graphHoverUtc.Value,from,now,max);
            if(graphZoomSelecting&&graphZoomSelectionStartUtc.HasValue&&graphZoomSelectionCurrentUtc.HasValue){var selectionFrom=graphZoomSelectionStartUtc.Value<graphZoomSelectionCurrentUtc.Value?graphZoomSelectionStartUtc.Value:graphZoomSelectionCurrentUtc.Value;var selectionTo=graphZoomSelectionStartUtc.Value>graphZoomSelectionCurrentUtc.Value?graphZoomSelectionStartUtc.Value:graphZoomSelectionCurrentUtc.Value;var x1=left+Math.Max(0,Math.Min(plotWidth,(selectionFrom-from).TotalSeconds/span*plotWidth));var x2=left+Math.Max(0,Math.Min(plotWidth,(selectionTo-from).TotalSeconds/span*plotWidth));canvas.Children.Add(new Rectangle{Width=Math.Max(1,x2-x1),Height=plotHeight,Fill=new SolidColorBrush(Color.FromArgb(45,130,80,220)),Stroke=(Brush)FindResource("AccentBrush"),StrokeThickness=1,Margin=new Thickness(x1,top,0,0),IsHitTestVisible=false});}
        }
        internal static IEnumerable<DateTime> GraphTimeTicks(DateTime fromUtc,DateTime toUtc)
        {
            var span=Math.Max(1,(toUtc-fromUtc).TotalSeconds);
            var stepSeconds=span<=90?15:span<=300?60:span<=900?120:span<=2700?300:span<=7200?900:span<=21600?3600:span<=43200?7200:span<=86400?14400:86400;
            var fromLocal=fromUtc.ToLocalTime();var toLocal=toUtc.ToLocalTime();var stepTicks=TimeSpan.FromSeconds(stepSeconds).Ticks;
            var firstTicks=((fromLocal.Ticks+stepTicks-1)/stepTicks)*stepTicks;
            for(var ticks=firstTicks;ticks<=toLocal.Ticks;ticks+=stepTicks)yield return new DateTime(ticks,DateTimeKind.Local).ToUniversalTime();
        }
        private static IEnumerable<(DateTime Time,int Level,bool ShowLabel)> GraphTimeGridTicks(DateTime fromUtc,DateTime toUtc)
        {
            var span=Math.Max(1,(toUtc-fromUtc).TotalSeconds);
            var stepSeconds=span<=120?5:span<=300?15:span<=900?30:span<=2700?60:span<=7200?300:span<=21600?900:span<=43200?1800:span<=86400?3600:14400;
            var labelSeconds=span<=120?15:span<=300?60:span<=900?120:span<=2700?300:span<=7200?900:span<=21600?3600:span<=43200?7200:span<=86400?14400:86400;
            var majorSeconds=span<=300?60:labelSeconds;
            var fromLocal=fromUtc.ToLocalTime();var toLocal=toUtc.ToLocalTime();var stepTicks=TimeSpan.FromSeconds(stepSeconds).Ticks;var labelTicks=TimeSpan.FromSeconds(labelSeconds).Ticks;var majorTicks=TimeSpan.FromSeconds(majorSeconds).Ticks;
            var firstTicks=((fromLocal.Ticks+stepTicks-1)/stepTicks)*stepTicks;
            for(var ticks=firstTicks;ticks<=toLocal.Ticks;ticks+=stepTicks)
            {
                var level=ticks%majorTicks==0?2:(span<=120&&ticks%TimeSpan.FromSeconds(15).Ticks==0?1:0);
                yield return (new DateTime(ticks,DateTimeKind.Local).ToUniversalTime(),level,ticks%labelTicks==0);
            }
        }
        private static List<PingSample> DownsampleSamples(IReadOnlyList<PingSample> source,int maxPoints)
        {
            if(source.Count<=maxPoints)return source as List<PingSample>??source.ToList();
            var result=new List<PingSample>(maxPoints);var bucketCount=Math.Max(1,maxPoints/4);var bucketSize=(double)source.Count/bucketCount;
            for(var bucket=0;bucket<bucketCount;bucket++)
            {
                var start=Math.Min(source.Count-1,(int)Math.Floor(bucket*bucketSize));var end=Math.Min(source.Count,(int)Math.Ceiling((bucket+1)*bucketSize));if(end<=start)continue;
                PingSample minimum=null,maximum=null,firstTimeout=null;for(var index=start;index<end;index++){var sample=source[index];if(!sample.Milliseconds.HasValue){firstTimeout??=sample;continue;}if(minimum==null||sample.Milliseconds.Value<minimum.Milliseconds.Value)minimum=sample;if(maximum==null||sample.Milliseconds.Value>maximum.Milliseconds.Value)maximum=sample;}
                foreach(var sample in new[]{source[start],minimum,maximum,firstTimeout,source[end-1]}.Where(value=>value!=null).Distinct().OrderBy(value=>value.Time)){if(result.Count==0||!ReferenceEquals(result[^1],sample))result.Add(sample);}
            }
            return result;
        }
        private void UpdateSynchronizedCursor(Canvas source,Point position)
        {
            if(source.Tag is not PingTarget sourceTarget||source.ActualWidth<55)return;const double left=42,right=8;var plotWidth=Math.Max(1,source.ActualWidth-left-right);if(position.X<left||position.X>left+plotWidth){ClearSynchronizedCursor();return;}var sourceWindow=VisibleWindow(sourceTarget);graphHoverUtc=sourceWindow.From.AddSeconds((sourceWindow.To-sourceWindow.From).TotalSeconds*(position.X-left)/plotWidth);foreach(var canvas in FindVisualChildren<Canvas>(PingItems).Where(value=>value.Tag is PingTarget)){var target=(PingTarget)canvas.Tag;var targetWindow=VisibleWindow(target);var visible=target.SnapshotRange(targetWindow.From,targetWindow.To);long highest=0;foreach(var sample in visible)if(sample.Milliseconds.HasValue&&sample.Milliseconds.Value>highest)highest=sample.Milliseconds.Value;var max=Math.Max(10,Math.Ceiling(highest*1.15));DrawGraphCursor(canvas,target,graphHoverUtc.Value,targetWindow.From,targetWindow.To,max);}
        }
        private void ClearSynchronizedCursor(){graphHoverUtc=null;foreach(var canvas in FindVisualChildren<Canvas>(PingItems))RemoveGraphCursor(canvas);}
        private static void RemoveGraphCursor(Canvas canvas){for(var index=canvas.Children.Count-1;index>=0;index--)if(canvas.Children[index] is FrameworkElement element&&ReferenceEquals(element.Tag,GraphCursorMarker))canvas.Children.RemoveAt(index);}
        private void DrawGraphCursor(Canvas canvas,PingTarget target,DateTime selectedUtc,DateTime from,DateTime now,double max)
        {
            RemoveGraphCursor(canvas);if(selectedUtc<from||selectedUtc>now||canvas.ActualWidth<55)return;var width=canvas.ActualWidth;var height=canvas.ActualHeight;const double left=42,right=8,top=8,bottom=20;var plotWidth=Math.Max(1,width-left-right);var plotHeight=Math.Max(1,height-top-bottom);var span=Math.Max(1,(now-from).TotalSeconds);var x=left+(selectedUtc-from).TotalSeconds/span*plotWidth;var cursorBrush=(Brush)FindResource("TextBrush");canvas.Children.Add(new Line{X1=x,X2=x,Y1=top,Y2=top+plotHeight,Stroke=cursorBrush,StrokeThickness=1.25,StrokeDashArray=new DoubleCollection{4,3},Opacity=.9,IsHitTestVisible=false,Tag=GraphCursorMarker});
            var samples=target.Snapshot();var closest=samples.OrderBy(sample=>Math.Abs((sample.Time-selectedUtc).Ticks)).FirstOrDefault();var tolerance=TimeSpan.FromMilliseconds(Math.Max(intervalMilliseconds*1.6,200));var hasSample=closest!=null&&Math.Abs((closest.Time-selectedUtc).Ticks)<=tolerance.Ticks;var valueText=hasSample?(closest.Milliseconds.HasValue?closest.Milliseconds.Value+" ms":"Timeout"):"—";var label=new Border{Background=(Brush)FindResource("SurfaceBrush"),BorderBrush=(Brush)FindResource("BorderBrush"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(4),Padding=new Thickness(5,2,5,2),IsHitTestVisible=false,Tag=GraphCursorMarker,Child=new TextBlock{Text=selectedUtc.ToLocalTime().ToString("HH:mm:ss.fff")+"  ·  "+valueText,Foreground=cursorBrush,FontSize=10,FontWeight=FontWeights.SemiBold}};label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));Canvas.SetLeft(label,Math.Max(left,Math.Min(left+plotWidth-label.DesiredSize.Width,x-label.DesiredSize.Width/2)));Canvas.SetTop(label,top+2);canvas.Children.Add(label);
            if(hasSample&&closest.Milliseconds.HasValue){var sampleX=left+(closest.Time-from).TotalSeconds/span*plotWidth;var sampleY=top+plotHeight-closest.Milliseconds.Value/max*plotHeight;var pointBrush=LatencyBrush(closest.Milliseconds.Value,(Brush)FindResource("AccentBrush"));canvas.Children.Add(new Ellipse{Width=8,Height=8,Fill=pointBrush,Stroke=(Brush)FindResource("SurfaceBrush"),StrokeThickness=2,Margin=new Thickness(sampleX-4,sampleY-4,0,0),IsHitTestVisible=false,Tag=GraphCursorMarker});}
        }
        private Brush LatencyBrush(long milliseconds,Brush normalBrush)=>new SolidColorBrush(LatencyColor(milliseconds,normalBrush));
        private Brush LatencySegmentBrush(long from,long to,Brush normalBrush)=>new LinearGradientBrush(LatencyColor(from,normalBrush),LatencyColor(to,normalBrush),new Point(0,0),new Point(1,0));
        private Color LatencyColor(long milliseconds,Brush normalBrush)
        {
            var blue=(normalBrush as SolidColorBrush)?.Color??Color.FromRgb(59,140,255);var yellow=Color.FromRgb(244,197,66);var orange=Color.FromRgb(242,140,40);var red=Color.FromRgb(226,85,85);
            if(milliseconds<yellowLatencyMs)return blue;if(milliseconds<orangeLatencyMs)return BlendColor(yellow,orange,(double)(milliseconds-yellowLatencyMs)/Math.Max(1,orangeLatencyMs-yellowLatencyMs));if(milliseconds<redLatencyMs)return BlendColor(orange,red,(double)(milliseconds-orangeLatencyMs)/Math.Max(1,redLatencyMs-orangeLatencyMs));return red;
        }
        private static Color BlendColor(Color from,Color to,double amount){amount=Math.Max(0,Math.Min(1,amount));return Color.FromRgb((byte)(from.R+(to.R-from.R)*amount),(byte)(from.G+(to.G-from.G)*amount),(byte)(from.B+(to.B-from.B)*amount));}
        private static void AddLabel(Canvas canvas,string text,double left,double top,Brush brush){var label=new TextBlock{Text=text,Foreground=brush,FontSize=9};Canvas.SetLeft(label,left);Canvas.SetTop(label,top);canvas.Children.Add(label);}
        private static void AddCenteredLabel(Canvas canvas,string text,double center,double top,Brush brush,double minimumLeft,double maximumRight){var label=new TextBlock{Text=text,Foreground=brush,FontSize=9};label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));Canvas.SetLeft(label,Math.Max(minimumLeft,Math.Min(maximumRight-label.DesiredSize.Width,center-label.DesiredSize.Width/2)));Canvas.SetTop(label,top);canvas.Children.Add(label);}
        private void RefreshSummary(){var online=targets.Count(t=>t.Status==PingState.Online);var unstable=targets.Count(t=>t.Status==PingState.Unstable);var timeout=targets.Count(t=>t.Status==PingState.Timeout);ActiveSummaryText.Text=$"{targets.Count} active";OnlineSummaryText.Text=$"{online} online";UnstableSummaryText.Text=$"{unstable} unstable";TimeoutSummaryText.Text=$"{timeout} timeout";}
    }

    public enum PingState { Waiting, Online, Unstable, Timeout, Paused }
    public sealed class SavedPingTarget { public string Host { get; set; } public string Name { get; set; } public string DeviceIconKind { get; set; } public string ConnectionRoute { get; set; }="Default"; public bool ShowInFitAll { get; set; }=true; }
    internal sealed class RecordedPingRow { public DateTime Timestamp { get; set; } public string Name { get; set; } public string Host { get; set; } public string Resolved { get; set; } public long? Milliseconds { get; set; } }
    public sealed class PingSample { public DateTime Time { get; init; } public long? Milliseconds { get; init; } }
    public sealed class RouteSnapshot { public DateTime Time { get; init; } public IReadOnlyList<RouteHop> Hops { get; init; }=Array.Empty<RouteHop>(); public int? PathMtu { get; init; } public int ProbeCount { get; init; } public int LostCount { get; init; } public int ChangeCount { get; init; } }
    public sealed class RouteHop : INotifyPropertyChanged
    {
        public int Hop { get; init; }
        private string hostName;public string HostName { get=>hostName;set{hostName=value;PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(null));} }
        public string Address { get; init; }
        public IReadOnlyList<long?> Measurements { get; init; }=Array.Empty<long?>();
        public IReadOnlyList<long?> HistoryMeasurements { get; init; }=Array.Empty<long?>();
        public bool Reached { get; init; }
        public bool Unreachable { get; init; }
        public bool Changed { get; init; }
        public string PreviousAddress { get; init; }
        private int? pathMtu;public int? PathMtu { get=>pathMtu;set{pathMtu=value;PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(PathMtuText)));} }public string PathMtuText=>PathMtu?.ToString()??"—";
        public int YellowThreshold { get; init; }=50;public int OrangeThreshold { get; init; }=100;public int RedThreshold { get; init; }=200;
        private List<long> Values=>Measurements.Where(value=>value.HasValue).Select(value=>value.Value).ToList();
        public string HostAddress { get { if(string.IsNullOrWhiteSpace(Address))return Services.LocalizationService.Text("Request timed out");var current=string.IsNullOrWhiteSpace(HostName)||string.Equals(HostName,Address,StringComparison.OrdinalIgnoreCase)?Address:HostName+Environment.NewLine+Address;return Changed&&!string.IsNullOrWhiteSpace(PreviousAddress)?current+Environment.NewLine+string.Format(Services.LocalizationService.Text("Previously: {0}"),PreviousAddress):current;} }
        public string AverageText=>Values.Count==0?"—":Math.Round(Values.Average())+" ms";
        public string MinimumText=>Values.Count==0?"—":Values.Min()+" ms";
        public string MaximumText=>Values.Count==0?"—":Values.Max()+" ms";
        public string LossText=>$"{Measurements.Count(value=>!value.HasValue)*100.0/Math.Max(1,Measurements.Count):0}%";
        public string HistoryText=>Values.Count==0?"···":string.Join("  ",Measurements.Select(value=>value.HasValue?Spark(value.Value,Values.Max()):"×"));
        public string StatusText=>Services.LocalizationService.Text(Unreachable?"Destination unreachable":Changed?"Changed":Reached?"Reached":Values.Count==0?"No reply":"Routed");
        public string StatusGlyph=>Unreachable||Changed?"\uE7BA":Reached?"\uE73E":Values.Count==0?"\uE7BA":"\uE8AB";
        public Brush StatusBrush=>new SolidColorBrush(Unreachable?Color.FromRgb(226,85,85):Changed?Color.FromRgb(244,163,64):Reached?Color.FromRgb(67,213,107):Values.Count==0?Color.FromRgb(242,140,40):Color.FromRgb(79,160,255));
        private static string Spark(long value,long max){const string bars="▁▂▃▄▅▆▇█";return bars[(int)Math.Min(bars.Length-1,Math.Round(value/(double)Math.Max(1,max)*(bars.Length-1)))].ToString();}
        public event PropertyChangedEventHandler PropertyChanged;
    }
    public sealed class PingTarget : INotifyPropertyChanged
    {
        private CancellationTokenSource resolutionCancellation;
        private readonly Func<int> interval; private readonly Func<int> timeout; private readonly Func<int> payloadSize; private readonly Func<bool> dontFragment; private readonly Func<int> traceRefreshSeconds; private readonly Action<PingTarget> changed; private CancellationTokenSource cancellation; private CancellationTokenSource traceCancellation; private readonly List<PingSample> samples=new();private readonly Dictionary<int,List<long?>> routeHistory=new();private readonly List<RouteSnapshot> routeSnapshots=new();private readonly Dictionary<string,(DateTime CheckedUtc,int? Mtu)> pathMtuCache=new(StringComparer.OrdinalIgnoreCase); private readonly object gate=new(); private bool paused;private bool tracing;private DateTime? lastTraceUtc;private DateTime? displayedTraceUtc;private DateTime statisticsFromUtc=DateTime.MinValue;private DateTime statisticsToUtc=DateTime.MaxValue;private int? pathMtu;private bool viewingHistoricalRoute;private bool autoTraceRefresh=true;private int routeProbeCount;private int routeLostCount;private int routeChangeCount;private byte[] pingPayload=Array.Empty<byte>();
        public string Host { get; } public string Name { get; } public DateTime StartedAt { get; private set; }=DateTime.UtcNow; public PingState Status { get; private set; }=PingState.Waiting; public bool IsStopped { get; private set; } public string ResolvedText { get; private set; } public string DeviceIconKind { get; private set; }="Laptop"; private bool hasSessionDeviceIcon; public bool IsCompact { get; set; } public bool ShowMetricsInCompact { get; set; } public double ChartHeight { get; set; }=112;public bool ShowInFitAll { get; set; }=true;public string FitVisibilityIconKind=>ShowInFitAll?"EyeOpen":"EyeClosed";
        public ObservableCollection<RouteHop> RouteHops { get; }=new();public bool RouteExpanded { get; set; }public string RouteChevron=>RouteExpanded?"\uE70D":"\uE76C";public bool IsTraceIdle=>!tracing;public bool IsViewingHistoricalRoute=>viewingHistoricalRoute;public string BackToLiveText=>Services.LocalizationService.Language switch{"de"=>"Zur Live-Ansicht","fr"=>"Retour au direct","es"=>"Volver a directo",_=>"Back to live"};public string TraceButtonText=>Services.LocalizationService.Text(tracing?"Tracing…":"Run traceroute");public string HopSummary=>LocalizedFormat("{0} hops",RouteHops.Count(hop=>!hop.Unreachable))+(pathMtu.HasValue?$" · MTU {pathMtu.Value}":" · MTU —");public string DestinationSummary { get { var reached=RouteHops.LastOrDefault(hop=>hop.Reached);return LocalizedFormat("{0} destination",reached?.AverageText??"—");} }public string RouteLossSummary=>LocalizedFormat("{0}% loss",(routeLostCount*100.0/Math.Max(1,routeProbeCount)).ToString("0.#"));public string LastTraceSummary=>displayedTraceUtc.HasValue?(viewingHistoricalRoute?LocalizedFormat("Route at {0}",displayedTraceUtc.Value.ToLocalTime().ToString("HH:mm:ss")):LocalizedFormat("Last run {0}",displayedTraceUtc.Value.ToLocalTime().ToString("HH:mm:ss"))):Services.LocalizationService.Text("Not run yet");public string RouteChangeSummary=>routeChangeCount==0?Services.LocalizationService.Text("Route unchanged"):LocalizedFormat("{0} hop changes",routeChangeCount);public string TraceRefreshIntervalText { get { var seconds=Math.Max(30,traceRefreshSeconds());return seconds<60?$"({seconds} sec)":$"({seconds/60} min)";} }public bool AutoTraceRefresh { get=>autoTraceRefresh;set{autoTraceRefresh=value;NotifyAll();} }
        public bool HasRouteChanges=>routeChangeCount>0;
        private static string LocalizedFormat(string key,params object[] values)=>string.Format(Services.LocalizationService.Text(key),values);
        public bool IsPaused { get=>paused; set { paused=value; Status=value?PingState.Paused:PingState.Waiting; changed(this); } }
        public string SessionPath { get; } public string ConnectionRoute { get; } public PingTarget(string host,string name,Func<int> interval,Func<int> timeout,Func<int> payloadSize,Func<bool> dontFragment,Func<int> traceRefreshSeconds,Action<PingTarget> changed,string deviceIconKind=null,string sessionPath=null,string connectionRoute="Default"){SessionPath=sessionPath;ConnectionRoute=string.IsNullOrWhiteSpace(connectionRoute)?"Default":connectionRoute;Host=host;Name=name;ResolvedText=host;ApplyDeviceIcon(deviceIconKind);if(!hasSessionDeviceIcon&&IPAddress.TryParse(host,out var initialIp))DeviceIconKind=IsPublic(initialIp)?"Internet":"Laptop";this.interval=interval;this.timeout=timeout;this.payloadSize=payloadSize;this.dontFragment=dontFragment;this.traceRefreshSeconds=traceRefreshSeconds;this.changed=changed;}
        public void ApplyDeviceIcon(string kind){if(string.IsNullOrWhiteSpace(kind))return;DeviceIconKind=kind;hasSessionDeviceIcon=true;NotifyAll();}
        private IDisposable OpenRouteScope()=>string.IsNullOrWhiteSpace(SessionPath)?RelayOperationContext.ForRoute(ConnectionRoute):RelayOperationContext.ForHost(Host,SessionPath);
        public Task ResolveAsync()
        {
            resolutionCancellation?.Cancel();
            resolutionCancellation=new CancellationTokenSource();
            return ResolveWithRetriesAsync(resolutionCancellation.Token);
        }
        private async Task ResolveWithRetriesAsync(CancellationToken token)
        {
            try
            {
                var started=DateTime.UtcNow;
                if(await TryResolveOnceAsync(token))return;
                foreach(var retryAt in new[]{TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(15),TimeSpan.FromSeconds(60)})
                {
                    var remaining=retryAt-(DateTime.UtcNow-started);
                    if(remaining>TimeSpan.Zero)await Task.Delay(remaining,token);
                    if(await TryResolveOnceAsync(token))return;
                }
                while(!token.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromMinutes(5),token);
                    if(await TryResolveOnceAsync(token))return;
                }
            }
            catch(OperationCanceledException){}
        }
        private async Task<bool> TryResolveOnceAsync(CancellationToken token)
        {
            try
            {
                using var relayScope=OpenRouteScope();
                string address=null,hostName=null;IPAddress resolved=null;
                var reverseLookup=IPAddress.TryParse(Host,out var ip);
                if(reverseLookup)
                {
                    resolved=ip;address=ip.ToString();
                    try{hostName=(await Dns.GetHostEntryAsync(ip)).HostName;}catch{}
                }
                else
                {
                    var addresses=await RelayNetworkProbe.ResolveAddressesAsync(Host,token);
                    resolved=addresses.FirstOrDefault(a=>a.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork)??addresses.FirstOrDefault();
                    address=resolved?.ToString();hostName=Host;
                }
                token.ThrowIfCancellationRequested();
                if(!hasSessionDeviceIcon)DeviceIconKind=resolved!=null&&IsPublic(resolved)?"Internet":"Laptop";
                var duplicateName=string.Equals(hostName,Name,StringComparison.OrdinalIgnoreCase)||string.Equals(hostName,Host,StringComparison.OrdinalIgnoreCase);
                ResolvedText=string.IsNullOrWhiteSpace(address)?Host:(string.IsNullOrWhiteSpace(hostName)||duplicateName||string.Equals(hostName,address,StringComparison.OrdinalIgnoreCase)?address:hostName+"  ·  "+address);
                NotifyAll();changed(this);
                return resolved!=null&&(!reverseLookup||!string.IsNullOrWhiteSpace(hostName));
            }
            catch(OperationCanceledException){throw;}
            catch
            {
                ResolvedText=string.Equals(Name,Host,StringComparison.OrdinalIgnoreCase)?"unresolved":Host+"  ·  unresolved";
                NotifyAll();changed(this);return false;
            }
        }
        private static bool IsPublic(IPAddress address){if(IPAddress.IsLoopback(address))return false;if(address.AddressFamily==System.Net.Sockets.AddressFamily.InterNetworkV6)return !(address.IsIPv6LinkLocal||address.IsIPv6SiteLocal||address.IsIPv6UniqueLocal);var b=address.GetAddressBytes();return !(b[0]==10||b[0]==127||(b[0]==169&&b[1]==254)||(b[0]==172&&b[1]>=16&&b[1]<=31)||(b[0]==192&&b[1]==168)||(b[0]==100&&b[1]>=64&&b[1]<=127));}
        public string StatusText=>Status.ToString();public string PauseGlyph=>IsPaused?"\uE768":"\uE769"; public string CurrentText { get { var visible=StatisticsSamples();var current=visible.LastOrDefault(sample=>sample.Milliseconds.HasValue)?.Milliseconds;return current.HasValue?current+" ms":"—"; } } public string LastReplyText=>LastValue.HasValue?"Last reply: "+LastValue+" ms":"Last reply: —";
        private long? LastValue { get { lock(gate)return samples.LastOrDefault(s=>s.Milliseconds.HasValue)?.Milliseconds; } }
        private List<PingSample> StatisticsSamples(){lock(gate)return samples.Where(sample=>sample.Time>=statisticsFromUtc&&sample.Time<=statisticsToUtc).ToList();}
        private List<long> Values { get { return StatisticsSamples().Where(s=>s.Milliseconds.HasValue).Select(s=>s.Milliseconds.Value).ToList(); } }
        public string AverageText { get { var v=Values;return v.Count>0?Math.Round(v.Average())+" ms":"—"; } } public string MinimumText { get { var v=Values;return v.Count>0?v.Min()+" ms":"—"; } } public string MaximumText { get { var v=Values;return v.Count>0?v.Max()+" ms":"—"; } }
        public string LossText { get { var visible=StatisticsSamples();if(visible.Count==0)return "0 (0%)";var lost=visible.Count(s=>!s.Milliseconds.HasValue);return $"{lost} ({lost*100.0/visible.Count:0.0}%)"; } }
        public void SetStatisticsWindow(DateTime fromUtc,DateTime toUtc){statisticsFromUtc=fromUtc;statisticsToUtc=toUtc;PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(CurrentText)));PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(AverageText)));PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(MinimumText)));PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(MaximumText)));PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(LossText)));}
        public void Start(){cancellation=new CancellationTokenSource();_=RunAsync(cancellation.Token);} public void Stop(){IsStopped=true;cancellation?.Cancel();traceCancellation?.Cancel();resolutionCancellation?.Cancel();}
        public void Restart(){cancellation?.Cancel();traceCancellation?.Cancel();resolutionCancellation?.Cancel();lock(gate)samples.Clear();StartedAt=DateTime.UtcNow;IsStopped=false;paused=false;Status=PingState.Waiting;Start();_=ResolveAsync();}
        public void ClearHistory(){lock(gate){samples.Clear();routeSnapshots.Clear();routeHistory.Clear();pathMtuCache.Clear();}RouteHops.Clear();lastTraceUtc=displayedTraceUtc=null;pathMtu=null;viewingHistoricalRoute=false;routeProbeCount=routeLostCount=routeChangeCount=0;StartedAt=DateTime.UtcNow;if(!paused)Status=PingState.Waiting;NotifyAll();changed(this);}
        public void LoadRecording(IEnumerable<PingSample> recorded,string resolved)
        {
            var loaded=(recorded??Enumerable.Empty<PingSample>()).OrderBy(sample=>sample.Time).ToList();lock(gate){samples.Clear();samples.AddRange(loaded);}StartedAt=loaded.Count>0?loaded[0].Time:DateTime.UtcNow;ResolvedText=string.IsNullOrWhiteSpace(resolved)?Host:resolved;paused=true;Status=PingState.Paused;IsStopped=false;NotifyAll();
        }
        public bool ShowRouteAt(DateTime selectedUtc)
        {
            RouteSnapshot snapshot;
            lock(gate)
            {
                snapshot=routeSnapshots.Where(item=>item.Time<=selectedUtc).OrderByDescending(item=>item.Time).FirstOrDefault()
                    ??routeSnapshots.OrderBy(item=>item.Time).FirstOrDefault();
            }
            if(snapshot==null)return false;
            RouteHops.Clear();foreach(var hop in snapshot.Hops)RouteHops.Add(CloneHop(hop));
            pathMtu=snapshot.PathMtu;routeProbeCount=snapshot.ProbeCount;routeLostCount=snapshot.LostCount;routeChangeCount=snapshot.ChangeCount;
            displayedTraceUtc=snapshot.Time;viewingHistoricalRoute=true;NotifyAll();return true;
        }
        public void ReturnToLiveRoute()
        {
            RouteSnapshot snapshot;lock(gate)snapshot=routeSnapshots.OrderByDescending(item=>item.Time).FirstOrDefault();
            if(snapshot!=null){RouteHops.Clear();foreach(var hop in snapshot.Hops)RouteHops.Add(CloneHop(hop));pathMtu=snapshot.PathMtu;routeProbeCount=snapshot.ProbeCount;routeLostCount=snapshot.LostCount;routeChangeCount=snapshot.ChangeCount;displayedTraceUtc=snapshot.Time;}
            viewingHistoricalRoute=false;NotifyAll();
        }
        private static RouteHop CloneHop(RouteHop hop)=>new(){Hop=hop.Hop,HostName=hop.HostName,Address=hop.Address,Measurements=hop.Measurements.ToArray(),HistoryMeasurements=hop.HistoryMeasurements.ToArray(),Reached=hop.Reached,Unreachable=hop.Unreachable,Changed=hop.Changed,PreviousAddress=hop.PreviousAddress,PathMtu=hop.PathMtu,YellowThreshold=hop.YellowThreshold,OrangeThreshold=hop.OrangeThreshold,RedThreshold=hop.RedThreshold};
        private void StoreRouteSnapshot(DateTime time)
        {
            var snapshot=new RouteSnapshot{Time=time,Hops=RouteHops.Select(CloneHop).ToArray(),PathMtu=pathMtu,ProbeCount=routeProbeCount,LostCount=routeLostCount,ChangeCount=routeChangeCount};
            lock(gate){routeSnapshots.Add(snapshot);if(routeSnapshots.Count>2000)routeSnapshots.RemoveRange(0,routeSnapshots.Count-2000);}
        }
        public async Task TraceAsync()
        {
            if(tracing)return;using var relayScope=OpenRouteScope();tracing=true;traceCancellation?.Cancel();traceCancellation=new CancellationTokenSource();var token=traceCancellation.Token;
            IReadOnlyList<RouteHop> baseline;lock(gate)baseline=routeSnapshots.LastOrDefault()?.Hops??RouteHops.ToList();
            var previous=baseline.Where(hop=>!string.IsNullOrWhiteSpace(hop.Address)&&hop.Address!="0.0.0.0"&&hop.Address!="::").ToDictionary(hop=>hop.Hop,hop=>hop.Address);RouteHops.Clear();routeProbeCount=routeLostCount=routeChangeCount=0;viewingHistoricalRoute=false;NotifyAll();
            try
            {
                var addresses=await RelayNetworkProbe.ResolveAddressesAsync(Host,token);var destination=addresses.FirstOrDefault(address=>address.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork)??addresses.FirstOrDefault();if(destination==null)return;var payload=Encoding.ASCII.GetBytes("NetOps Workspace traceroute");var thresholds=Services.AppSettings.Load();
                var consecutiveEmptyHops=0;
                for(var ttl=1;ttl<=30&&!token.IsCancellationRequested;ttl++)
                {
                    var probes=Enumerable.Range(0,3).Select(_=>ProbeHopAsync(destination,ttl,payload,token)).ToArray();var results=await Task.WhenAll(probes);var address=results.Select(result=>result.Address).FirstOrDefault(value=>value!=null&&!value.Equals(IPAddress.Any)&&!value.Equals(IPAddress.IPv6Any));var addressText=address?.ToString();var values=results.Select(result=>result.Milliseconds).ToArray();routeProbeCount+=values.Length;routeLostCount+=results.Count(result=>result.Address==null||result.Address.Equals(IPAddress.Any)||result.Address.Equals(IPAddress.IPv6Any));var reached=results.Any(result=>result.Reached);var unreachable=results.Any(result=>result.Unreachable);previous.TryGetValue(ttl,out var oldAddress);var changedHop=!string.IsNullOrWhiteSpace(addressText)&&!string.IsNullOrWhiteSpace(oldAddress)&&!string.Equals(oldAddress,addressText,StringComparison.OrdinalIgnoreCase);if(changedHop)routeChangeCount++;
                    if(!routeHistory.TryGetValue(ttl,out var history)||changedHop){history=new List<long?>();routeHistory[ttl]=history;}var answeredValues=values.Where(value=>value.HasValue).Select(value=>value.Value).ToList();history.Add(answeredValues.Count==0?null:(long?)Math.Round(answeredValues.Average()));if(history.Count>60)history.RemoveRange(0,history.Count-60);
                    var hop=new RouteHop{Hop=ttl,Address=addressText,PreviousAddress=oldAddress,Changed=changedHop,Measurements=values,HistoryMeasurements=history.ToArray(),Reached=reached,Unreachable=unreachable,YellowThreshold=thresholds.PingYellowLatencyMs,OrangeThreshold=thresholds.PingOrangeLatencyMs,RedThreshold=thresholds.PingRedLatencyMs};RouteHops.Add(hop);if(address!=null)_=ResolveHopNameAsync(hop,address,token);NotifyAll();if(reached||unreachable)break;
                    consecutiveEmptyHops=string.IsNullOrWhiteSpace(addressText)?consecutiveEmptyHops+1:0;if(consecutiveEmptyHops>=3)break;
                }
                await PopulateHopMtusAsync(token);pathMtu=RouteHops.LastOrDefault(hop=>hop.Reached)?.PathMtu??RouteHops.LastOrDefault()?.PathMtu;lastTraceUtc=DateTime.UtcNow;displayedTraceUtc=lastTraceUtc;viewingHistoricalRoute=false;StoreRouteSnapshot(lastTraceUtc.Value);
            }
            catch(OperationCanceledException){}
            catch(Exception ex){RouteHops.Add(new RouteHop{Hop=Math.Max(1,RouteHops.Count+1),HostName="Traceroute failed: "+ex.Message,Measurements=new long?[]{null,null,null}});}
            finally{tracing=false;NotifyAll();}
        }
        private static async Task ResolveHopNameAsync(RouteHop hop,IPAddress address,CancellationToken token){try{var lookup=await Dns.GetHostEntryAsync(address.ToString(),System.Net.Sockets.AddressFamily.Unspecified,token);hop.HostName=lookup.HostName;}catch{}}
        private static async Task<(IPAddress Address,long? Milliseconds,bool Reached,bool Unreachable)> ProbeHopAsync(IPAddress destination,int ttl,byte[] payload,CancellationToken token)
        {
            try
            {
                // PingReply.RoundtripTime is commonly zero for TTL-expired ICMP
                // replies on Windows. Those replies are the normal source of
                // traceroute hop information, so measure the complete probe as a
                // fallback instead of displaying every intermediate hop as 0 ms.
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                var reply=await RelayNetworkProbe.PingAsync(destination,TimeSpan.FromSeconds(1),payload,new PingOptions(ttl,true),token);
                var measuredMilliseconds = Math.Max(
                    1L,
                    (long)Math.Ceiling(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds)
                );
                var unreachable=IsTerminalUnreachable(reply.Status);var address=reply.Address;if(address!=null&&(address.Equals(IPAddress.Any)||address.Equals(IPAddress.IPv6Any)))address=null;var answered=address!=null&&(reply.Status==IPStatus.Success||reply.Status==IPStatus.TtlExpired||unreachable);var roundtripMilliseconds=reply.RoundtripTime>0?reply.RoundtripTime:measuredMilliseconds;return(address,answered?roundtripMilliseconds:null,reply.Status==IPStatus.Success,unreachable);
            }
            catch{return(null,null,false,false);}
        }
        private static async Task<int?> DiscoverPathMtuAsync(IPAddress destination,CancellationToken token)
        {
            if(destination.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork)return null;
            const int ipAndIcmpHeaders=28,minimumMtu=576,maximumMtu=9000;var low=minimumMtu-ipAndIcmpHeaders;var high=maximumMtu-ipAndIcmpHeaders;var best=-1;
            try
            {
                var reachable=await RelayNetworkProbe.PingAsync(destination,TimeSpan.FromMilliseconds(450),Array.Empty<byte>(),new PingOptions(128,true),token);
                if(reachable.Status!=IPStatus.Success)return null;
            }
            catch(OperationCanceledException){throw;}
            catch{return null;}
            while(low<=high&&!token.IsCancellationRequested)
            {
                var size=low+(high-low)/2;
                try
                {
                    var reply=await RelayNetworkProbe.PingAsync(destination,TimeSpan.FromMilliseconds(650),new byte[size],new PingOptions(128,true),token);
                    if(reply.Status==IPStatus.Success){best=size;low=size+1;}else high=size-1;
                }
                catch(OperationCanceledException){throw;}
                catch{high=size-1;}
            }
            var mtu=best+ipAndIcmpHeaders;return mtu>=minimumMtu?mtu:null;
        }
        private async Task PopulateHopMtusAsync(CancellationToken token)
        {
            var addresses=RouteHops.Select(hop=>hop.Address).Where(value=>IPAddress.TryParse(value,out var parsed)&&parsed.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            using var limiter=new SemaphoreSlim(4);var results=new Dictionary<string,int?>(StringComparer.OrdinalIgnoreCase);var resultsGate=new object();
            var tasks=addresses.Select(async addressText=>
            {
                int? mtu;lock(gate){mtu=pathMtuCache.TryGetValue(addressText,out var cached)&&DateTime.UtcNow-cached.CheckedUtc<TimeSpan.FromMinutes(5)?cached.Mtu:null;}
                var hasFreshCache=false;lock(gate)hasFreshCache=pathMtuCache.TryGetValue(addressText,out var cachedCheck)&&DateTime.UtcNow-cachedCheck.CheckedUtc<TimeSpan.FromMinutes(5);
                if(!hasFreshCache)
                {
                    await limiter.WaitAsync(token);try{mtu=await DiscoverPathMtuAsync(IPAddress.Parse(addressText),token);}finally{limiter.Release();}
                    lock(gate)pathMtuCache[addressText]=(DateTime.UtcNow,mtu);
                }
                lock(resultsGate)results[addressText]=mtu;
            }).ToArray();
            await Task.WhenAll(tasks);
            foreach(var hop in RouteHops)if(!string.IsNullOrWhiteSpace(hop.Address)&&results.TryGetValue(hop.Address,out var mtu))hop.PathMtu=mtu;
        }
        private static bool IsTerminalUnreachable(IPStatus status)=>status==IPStatus.DestinationHostUnreachable||status==IPStatus.DestinationNetworkUnreachable||status==IPStatus.DestinationPortUnreachable||status==IPStatus.DestinationProtocolUnreachable||status==IPStatus.DestinationProhibited||status==IPStatus.DestinationScopeMismatch||status==IPStatus.BadRoute;
        private async Task RunAsync(CancellationToken token)
        {
            while(!token.IsCancellationRequested)
            {
                using var relayScope=OpenRouteScope();var cycleStarted=DateTime.UtcNow;var requestedInterval=Math.Max(100,interval());
                if(!paused)
                {
                    long? value=null;try{var configuredTimeout=timeout?.Invoke()??0;var effectiveTimeout=configuredTimeout>0?configuredTimeout:(requestedInterval<=500?requestedInterval:Math.Max(500,Math.Min(3000,requestedInterval)));var requestedPayloadSize=Math.Max(0,Math.Min(65500,payloadSize?.Invoke()??32));if(pingPayload.Length!=requestedPayloadSize)pingPayload=new byte[requestedPayloadSize];var reply=await RelayNetworkProbe.PingAsync(Host,TimeSpan.FromMilliseconds(effectiveTimeout),pingPayload,new PingOptions(128,dontFragment?.Invoke()??false),token);if(reply.Status==IPStatus.Success)value=reply.RoundtripTime;}catch{}
                    lock(gate){samples.Add(new PingSample{Time=DateTime.UtcNow,Milliseconds=value});if(samples.Count>105000)samples.RemoveRange(0,samples.Count-100000);var recent=samples.TakeLast(10).ToList();var losses=recent.Count(s=>!s.Milliseconds.HasValue);Status=value.HasValue?(losses>=2?PingState.Unstable:PingState.Online):PingState.Timeout;}changed(this);if(autoTraceRefresh&&RouteExpanded&&!tracing&&(!lastTraceUtc.HasValue||(DateTime.UtcNow-lastTraceUtc.Value)>TimeSpan.FromSeconds(Math.Max(30,traceRefreshSeconds()))))_=TraceAsync();
                }
                var remaining=TimeSpan.FromMilliseconds(requestedInterval)-(DateTime.UtcNow-cycleStarted);if(remaining<TimeSpan.FromMilliseconds(1))remaining=TimeSpan.FromMilliseconds(1);try{await Task.Delay(remaining,token);}catch(TaskCanceledException){break;}
            }
        }
        public List<PingSample> Snapshot(){lock(gate)return samples.ToList();}public List<PingSample> SnapshotRange(DateTime from,DateTime to){lock(gate){var start=samples.BinarySearch(new PingSample{Time=from},PingSampleTimeComparer.Instance);if(start<0)start=~start;var result=new List<PingSample>(Math.Max(0,samples.Count-start));for(var index=start;index<samples.Count&&samples[index].Time<=to;index++)result.Add(samples[index]);return result;}} public event PropertyChangedEventHandler PropertyChanged; public void NotifyAll()=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(null));
    }
    internal sealed class PingSampleTimeComparer:IComparer<PingSample>{public static readonly PingSampleTimeComparer Instance=new();public int Compare(PingSample x,PingSample y)=>x.Time.CompareTo(y.Time);}
}
