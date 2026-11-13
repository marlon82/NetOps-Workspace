using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ACLISessionManager.Wpf
{
    public partial class SnmpAccessTestWindow : Window
    {
        readonly IReadOnlyList<string> initialTargets;
        readonly List<SnmpProfile> profiles = new();
        CancellationTokenSource cancellation;
        bool running;

        public ObservableCollection<string> TargetPreview { get; } = new();
        public ObservableCollection<SnmpAccessTestRow> Results { get; } = new();

        public SnmpAccessTestWindow(IEnumerable<string> targets = null)
        {
            initialTargets = (targets ?? Array.Empty<string>())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            DataContext = this;
            SourceInitialized += (_, __) =>
            {
                ThemeWindowManager.Apply(this);
                TaskbarWindowIdentity.Set(this, "NetOps.Workspace.SnmpAccessTest");
            };
            Loaded += (_, __) =>
            {
                LocalizationService.Apply(this);
                LoadRoutes();
                ReloadProfiles();
                TargetsBox.Text = initialTargets.Count > 0
                    ? string.Join(Environment.NewLine, initialTargets)
                    : string.Empty;
                UpdateCredentialUi();
                UpdateTargetPreview();
                TargetsBox.Focus();
            };
            Closed += (_, __) => cancellation?.Cancel();
        }

        void LoadRoutes()
        {
            var routes = RelayRouteResolver.Choices("Default");
            ConnectionRouteBox.ItemsSource = routes;
            ConnectionRouteBox.SelectedItem = routes.FirstOrDefault(route => route.Id == "Default") ?? routes.FirstOrDefault();
        }

        void ReloadProfiles(string preferredId = null)
        {
            preferredId ??= (ProfileBox.SelectedItem as SnmpProfile)?.Id;
            profiles.Clear();
            profiles.AddRange(SnmpProfileRepository.Load().OrderBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase));
            ProfileBox.ItemsSource = null;
            ProfileBox.ItemsSource = profiles;
            ProfileBox.SelectedItem = profiles.FirstOrDefault(profile => string.Equals(profile.Id, preferredId, StringComparison.OrdinalIgnoreCase))
                ?? profiles.FirstOrDefault(profile => profile.UseForDiscovery)
                ?? profiles.FirstOrDefault();
        }

        void TargetsBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateTargetPreview();

        void UpdateTargetPreview()
        {
            if (TargetCountText == null) return;
            TargetPlaceholderText.Visibility = string.IsNullOrWhiteSpace(TargetsBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
            TargetPreview.Clear();
            try
            {
                var targets = SnmpTargetParser.Parse(TargetsBox.Text);
                TargetCountText.Text = $"{targets.Count:N0} resolved target{(targets.Count == 1 ? string.Empty : "s")}";
                foreach (var target in targets.Take(6)) TargetPreview.Add(target);
                if (targets.Count > 6) TargetPreview.Add($"+{targets.Count - 6:N0} more");
                TargetValidationText.Text = targets.Count == 0 ? "Enter at least one target." : "Targets are valid and duplicates are removed.";
                TargetValidationText.Foreground = FindResource("SecondaryBrush") as Brush;
            }
            catch (FormatException ex)
            {
                TargetCountText.Text = "Invalid target expression";
                TargetValidationText.Text = ex.Message;
                TargetValidationText.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            }
        }

        void CredentialsToggle_Click(object sender, RoutedEventArgs e)
        {
            var expanded = CredentialsToggle.IsChecked == true;
            CredentialsBody.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            CredentialsChevron.Text = expanded ? "\uE70E" : "\uE70D";
        }

        void VersionToggle_Click(object sender, RoutedEventArgs e)
        {
            var useV3 = ReferenceEquals(sender, V3Toggle);
            V3Toggle.IsChecked = useV3;
            V1V2Toggle.IsChecked = !useV3;
            UpdateCredentialUi();
        }

        void SecurityBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateCredentialUi();
        void CredentialField_Changed(object sender, RoutedEventArgs e) => UpdateCredentialSummary();
        void CredentialSourceBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateCredentialUi();
        void ProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateCredentialSummary();

        void ManageProfiles_Click(object sender, RoutedEventArgs e)
        {
            if (ProfileBox.SelectedItem is not SnmpProfile selected || !ProfileSelectionEditor.EditSnmp(this, selected)) return;
            ReloadProfiles(selected.Id);
            UpdateCredentialSummary();
        }

        void UpdateCredentialUi()
        {
            if (!IsInitialized) return;
            var useStoredProfile = SelectedTag(CredentialSourceBox) == "profile";
            var useV3 = V3Toggle.IsChecked == true;
            StoredProfilePanel.Visibility = useStoredProfile ? Visibility.Visible : Visibility.Collapsed;
            VersionSelectionPanel.Visibility = useStoredProfile ? Visibility.Collapsed : Visibility.Visible;
            V1V2ProtocolPanel.Visibility = !useStoredProfile && !useV3 ? Visibility.Visible : Visibility.Collapsed;
            CommunityPanel.Visibility = !useStoredProfile && !useV3 ? Visibility.Visible : Visibility.Collapsed;
            V3UserPanel.Visibility = !useStoredProfile && useV3 ? Visibility.Visible : Visibility.Collapsed;
            V3SecurityPanel.Visibility = !useStoredProfile && useV3 ? Visibility.Visible : Visibility.Collapsed;
            var security = SelectedContent(SecurityBox) ?? "authPriv";
            var authentication = !useStoredProfile && useV3 && security != "noAuthNoPriv";
            var privacy = !useStoredProfile && useV3 && security == "authPriv";
            V3AuthPanel.Visibility = authentication ? Visibility.Visible : Visibility.Collapsed;
            PrivacyProtocolPanel.Visibility = privacy ? Visibility.Visible : Visibility.Collapsed;
            PrivacyPasswordPanel.Visibility = privacy ? Visibility.Visible : Visibility.Collapsed;
            UpdateCredentialSummary();
        }

        void UpdateCredentialSummary()
        {
            if (!IsInitialized || CredentialSummaryText == null || CommunityBox == null || UserBox == null) return;
            if (SelectedTag(CredentialSourceBox) == "profile")
            {
                CredentialSummaryText.Text = ProfileBox.SelectedItem is SnmpProfile profile
                    ? $"Saved profile · {profile.Name} · {profile.Version}"
                    : "Saved profile · Select a profile";
                return;
            }
            if (V3Toggle.IsChecked == true)
            {
                var security = SelectedContent(SecurityBox) ?? "authPriv";
                CredentialSummaryText.Text = $"SNMP v3 · {security} · {(string.IsNullOrWhiteSpace(UserBox.Text) ? "Username required" : UserBox.Text.Trim())}";
            }
            else
            {
                var version = SelectedTag(VersionBox) == "SNMPv1" ? "SNMP v1" : "SNMP v2c";
                CredentialSummaryText.Text = $"{version} · {(CommunityBox.SecurePassword.Length > 0 ? "Community configured" : "Community required")}";
            }
        }

        async void Start_Click(object sender, RoutedEventArgs e) => await RunAsync();

        async Task RunAsync()
        {
            IReadOnlyList<string> targets;
            try { targets = SnmpTargetParser.Parse(TargetsBox.Text); }
            catch (FormatException ex)
            {
                ModernMessageWindow.ShowMessage(this, "SNMP Access Test", ex.Message, ModernMessageKind.Warning);
                TargetsBox.Focus();
                return;
            }
            if (targets.Count == 0)
            {
                ModernMessageWindow.ShowMessage(this, "SNMP Access Test", "Enter at least one IP address or range.", ModernMessageKind.Warning);
                TargetsBox.Focus();
                return;
            }
            if (!int.TryParse(PortBox.Text, out var port) || port is < 1 or > 65535)
            {
                ModernMessageWindow.ShowMessage(this, "SNMP Access Test", "Enter a valid UDP port between 1 and 65535.", ModernMessageKind.Warning);
                PortBox.Focus();
                return;
            }
            var profile = ResolveProfile();
            if (profile == null) return;
            var oid = OidBox.SelectedItem is ComboBoxItem selectedOid && selectedOid.Tag is string taggedOid
                ? taggedOid
                : (OidBox.Text ?? string.Empty).Trim().TrimStart('.');
            if (string.IsNullOrWhiteSpace(oid) || oid.Split('.').Any(part => !int.TryParse(part, out _)))
            {
                ModernMessageWindow.ShowMessage(this, "SNMP Access Test", "Enter a numeric OID, for example 1.3.6.1.2.1.1.1.0.", ModernMessageKind.Warning);
                OidBox.Focus();
                return;
            }

            var timeout = TimeSpan.FromSeconds(double.Parse(SelectedTag(TimeoutBox) ?? "2", System.Globalization.CultureInfo.InvariantCulture));
            var retries = int.Parse(SelectedContent(RetriesBox) ?? "1");
            var parallel = int.Parse(SelectedContent(ParallelBox) ?? "16");
            var routeId = (ConnectionRouteBox.SelectedItem as RelayRouteChoice)?.Id ?? "Default";

            cancellation?.Cancel();
            cancellation = new CancellationTokenSource();
            Results.Clear();
            foreach (var target in targets) Results.Add(new SnmpAccessTestRow(target));
            CredentialsToggle.IsChecked = false;
            CredentialsToggle_Click(CredentialsToggle, new RoutedEventArgs());
            SetRunning(true);
            OverallProgress.Maximum = targets.Count;
            OverallProgress.Value = 0;
            StatusText.Text = $"Testing {targets.Count:N0} target{(targets.Count == 1 ? string.Empty : "s")} with {profile.Version}…";
            var completed = 0;
            using var limiter = new SemaphoreSlim(parallel, parallel);
            try
            {
                using var route = RelayOperationContext.ForRoute(routeId);
                var operations = Results.Select(row => TestTargetAsync(row, port, profile, oid, timeout, retries, limiter, cancellation.Token,
                    () =>
                    {
                        completed++;
                        OverallProgress.Value = completed;
                        UpdateResultSummary(completed, targets.Count);
                    })).ToArray();
                await Task.WhenAll(operations);
                var successful = Results.Count(row => row.Succeeded);
                var timeouts = Results.Count(row => row.Status == "Timeout");
                var failed = Results.Count(row => row.IsComplete && !row.Succeeded && row.Status != "Timeout");
                StatusText.Text = "Test completed.";
            }
            catch (OperationCanceledException)
            {
                foreach (var row in Results.Where(row => row.Status is "Waiting" or "Testing")) row.SetCancelled();
                StatusText.Text = "SNMP access test stopped by the user.";
            }
            finally
            {
                SetRunning(false);
                UpdateResultSummary(Results.Count(row => row.Status is not "Waiting" and not "Testing"), Results.Count);
            }
        }

        async Task TestTargetAsync(SnmpAccessTestRow row, int port, SnmpProfile profile, string oid, TimeSpan timeout, int retries,
            SemaphoreSlim limiter, CancellationToken token, Action completed)
        {
            await limiter.WaitAsync(token);
            try
            {
                row.SetTesting();
                var result = await SnmpTopologyDiscoveryService.CheckAsync(row.Target, port, profile, oid, timeout, retries, token);
                row.Apply(result);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { row.SetCancelled(); throw; }
            catch (Exception ex) { row.SetFailure(ex.GetBaseException().Message); }
            finally
            {
                limiter.Release();
                completed();
            }
        }

        SnmpProfile ResolveProfile()
        {
            if (SelectedTag(CredentialSourceBox) == "profile")
            {
                if (ProfileBox.SelectedItem is SnmpProfile storedProfile) return storedProfile;
                ModernMessageWindow.ShowMessage(this, "SNMP Access Test", "Create or select an SNMP profile first.", ModernMessageKind.Warning);
                ExpandCredentials();
                ProfileBox.Focus();
                return null;
            }

            if (V3Toggle.IsChecked != true)
            {
                if (CommunityBox.SecurePassword.Length == 0)
                {
                    ModernMessageWindow.ShowMessage(this, "SNMP Access Test", "Enter an SNMP community.", ModernMessageKind.Warning);
                    ExpandCredentials();
                    CommunityBox.Focus();
                    return null;
                }
                return new SnmpProfile
                {
                    Id = "access-test-" + Guid.NewGuid().ToString("N"),
                    Name = "SNMP Access Test",
                    Version = SelectedTag(VersionBox) ?? "SNMPv2c",
                    Community = CommunityBox.Password,
                    SecurityLevel = "community",
                    UseForDiscovery = false
                };
            }

            var user = UserBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(user))
            {
                ModernMessageWindow.ShowMessage(this, "SNMP Access Test", "Enter an SNMPv3 user name.", ModernMessageKind.Warning);
                ExpandCredentials();
                UserBox.Focus();
                return null;
            }
            var security = SelectedContent(SecurityBox) ?? "authPriv";
            if (security != "noAuthNoPriv" && AuthPasswordBox.SecurePassword.Length == 0)
            {
                ModernMessageWindow.ShowMessage(this, "SNMP Access Test", "Enter the SNMPv3 authentication passphrase.", ModernMessageKind.Warning);
                ExpandCredentials();
                AuthPasswordBox.Focus();
                return null;
            }
            if (security == "authPriv" && PrivacyPasswordBox.SecurePassword.Length == 0)
            {
                ModernMessageWindow.ShowMessage(this, "SNMP Access Test", "Enter the SNMPv3 privacy passphrase.", ModernMessageKind.Warning);
                ExpandCredentials();
                PrivacyPasswordBox.Focus();
                return null;
            }
            return new SnmpProfile
            {
                Id = "access-test-" + Guid.NewGuid().ToString("N"),
                Name = "SNMP Access Test",
                Version = "SNMPv3",
                UserName = user,
                SecurityLevel = security,
                AuthenticationProtocol = SelectedContent(AuthProtocolBox) ?? "SHA-256",
                AuthenticationPassword = AuthPasswordBox.Password,
                PrivacyProtocol = SelectedContent(PrivacyProtocolBox) ?? "AES-128",
                PrivacyPassword = PrivacyPasswordBox.Password,
                UseForDiscovery = false
            };
        }

        void ExpandCredentials()
        {
            CredentialsToggle.IsChecked = true;
            CredentialsToggle_Click(CredentialsToggle, new RoutedEventArgs());
        }

        void UpdateResultSummary(int completed, int total)
        {
            var successful = Results.Count(row => row.Succeeded);
            var timeouts = Results.Count(row => row.Status == "Timeout");
            var failed = Results.Count(row => row.IsComplete && !row.Succeeded && row.Status is not "Timeout" and not "Cancelled");
            ResultSummaryText.Text = running
                ? $"{completed:N0} / {total:N0} tested · {successful:N0} successful · {timeouts:N0} timeout · {failed:N0} failed"
                : total == 0 ? "Ready" : $"{successful:N0} successful · {timeouts:N0} timeout · {failed:N0} failed";
            FooterSuccessText.Text = $"{successful:N0} successful";
            FooterTimeoutText.Text = $"{timeouts:N0} timeout";
            FooterFailureText.Text = $"{failed:N0} failed";
            FooterResultsPanel.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void SetRunning(bool value)
        {
            running = value;
            TargetsBox.IsEnabled = !value;
            CredentialsBody.IsEnabled = !value;
            StartButton.IsEnabled = !value;
            CancelButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            OverallProgress.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            ExportButton.IsEnabled = !value && Results.Count > 0;
        }

        void Cancel_Click(object sender, RoutedEventArgs e) => cancellation?.Cancel();

        void Export_Click(object sender, RoutedEventArgs e)
        {
            if (Results.Count == 0) return;
            var dialog = new SaveFileDialog { Title = "Export SNMP access test", Filter = "CSV file (*.csv)|*.csv", FileName = $"snmp-access-test-{DateTime.Now:yyyyMMdd-HHmmss}.csv" };
            if (dialog.ShowDialog(this) != true) return;
            var lines = new[] { "IP address,Status,Response,Latency,Details,Attempts" }
                .Concat(Results.Select(row => string.Join(",", Csv(row.Target), Csv(row.Status), Csv(row.Response), Csv(row.Latency), Csv(row.Details), Csv(row.Attempts))));
            File.WriteAllLines(dialog.FileName, lines, new UTF8Encoding(true));
        }

        static string Csv(string value) => $"\"{(value ?? string.Empty).Replace("\"", "\"\"")}\"";
        static string SelectedTag(ComboBox box) => (box?.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        static string SelectedContent(ComboBox box) => (box?.SelectedItem as ComboBoxItem)?.Content?.ToString();
    }

    public sealed class SnmpAccessTestRow : INotifyPropertyChanged
    {
        static readonly Brush WaitingBrush = Frozen(Color.FromRgb(148, 163, 184));
        static readonly Brush RunningBrush = Frozen(Color.FromRgb(168, 100, 232));
        static readonly Brush SuccessBrush = Frozen(Color.FromRgb(34, 197, 94));
        static readonly Brush WarningBrush = Frozen(Color.FromRgb(245, 158, 11));
        static readonly Brush ErrorBrush = Frozen(Color.FromRgb(239, 68, 68));
        string status = "Waiting", response = "—", latency = "—", details = "Queued", attempts = "—";
        Brush statusBrush = WaitingBrush;

        public SnmpAccessTestRow(string target) { Target = target; }
        public string Target { get; }
        public string Status { get => status; private set { status = value; Notify(); } }
        public string Response { get => response; private set { response = value; Notify(); } }
        public string Latency { get => latency; private set { latency = value; Notify(); } }
        public string Details { get => details; private set { details = value; Notify(); } }
        public string Attempts { get => attempts; private set { attempts = value; Notify(); } }
        public Brush StatusBrush { get => statusBrush; private set { statusBrush = value; Notify(); } }
        public bool Succeeded => Status == "Responded";
        public bool IsComplete => Status is not "Waiting" and not "Testing";

        public void SetTesting() { Status = "Testing"; Details = "Sending SNMP GET request"; StatusBrush = RunningBrush; }
        public void SetCancelled() { Status = "Cancelled"; Details = "Test stopped"; StatusBrush = WaitingBrush; }
        public void SetFailure(string error) { ApplyFailure(error, "—", "—"); }

        public void Apply(SnmpCheckResult result)
        {
            Latency = result.DurationMilliseconds + " ms";
            Attempts = result.Attempts.ToString();
            if (result.Success)
            {
                Status = "Responded";
                StatusBrush = SuccessBrush;
                Response = string.IsNullOrWhiteSpace(result.Value) ? "(empty value)" : result.Value;
                Details = $"{result.Version} · {result.Oid} · {result.ValueType}";
                return;
            }
            ApplyFailure(result.Error, Latency, Attempts);
        }

        void ApplyFailure(string error, string measuredLatency, string attemptCount)
        {
            var message = string.IsNullOrWhiteSpace(error) ? "No valid SNMP response was received." : error.Trim();
            var lower = message.ToLowerInvariant();
            if (lower.Contains("timed out") || lower.Contains("timeout") || lower.Contains("no response"))
            {
                Status = "Timeout";
                StatusBrush = WarningBrush;
            }
            else if (lower.Contains("authentication") || lower.Contains("user name") || lower.Contains("digest") || lower.Contains("decrypt") || lower.Contains("security level"))
            {
                Status = "Authentication failed";
                StatusBrush = ErrorBrush;
            }
            else
            {
                Status = "Failed";
                StatusBrush = ErrorBrush;
            }
            Response = "—";
            Latency = measuredLatency;
            Attempts = attemptCount;
            Details = message;
        }

        static Brush Frozen(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }
        public event PropertyChangedEventHandler PropertyChanged;
        void Notify([CallerMemberName] string property = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }
}
