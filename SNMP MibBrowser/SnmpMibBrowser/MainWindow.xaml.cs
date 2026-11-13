using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Data;
using System.IO;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Lextm.SharpSnmpLib;

namespace SnmpMibBrowser;

public partial class MainWindow : Window
{
    private const string DefaultTreeOid = "1.3.6.1.2.1.1.5";
    private readonly MibParser _parser = new();
    private readonly SnmpService _snmp = new();
    private readonly ObservableCollection<QueryResult> _results = [];
    private readonly Dictionary<string, TreeViewItem> _treeItemsByOid = new(StringComparer.Ordinal);
    private List<MibNode> _nodes = [];
    private List<MibNode> _searchMatches = [];
    private int _searchMatchIndex = -1;
    private CancellationTokenSource? _cts;
    private string _language = "de";
    private bool _dark;
    private bool _syncingConnectionControls;
    private int? _loadedMibFileCount;
    private int _currentTimeout = 3000;
    private string _currentOid = "1.3.6.1.2.1.1.1.0";
    private string _interfaceNameCacheKey = "";
    private Dictionary<string, string> _interfaceNameCache = new(StringComparer.Ordinal);
    private UserSettings _settings = new();
    private readonly string _settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SNMP-MibBrowser", "settings.json");
    private readonly bool _netOpsMode = true;

    public MainWindow(string? target, IEnumerable<SnmpProfile> profiles, string language, bool dark, string? mibFolder, int requestTimeout)
    {
        _language = string.Equals(language, "de", StringComparison.OrdinalIgnoreCase) ? "de" : "en";
        _dark = dark;
        _settings = new UserSettings
        {
            Language = _language,
            Dark = dark,
            MibFolder = mibFolder?.Trim() ?? "",
            Profiles = (profiles ?? []).Select(profile => new SnmpProfile
            {
                Name = profile.Name,
                Port = profile.Port,
                Timeout = Math.Clamp(requestTimeout, 100, 120000),
                Version = profile.Version,
                Community = profile.Community,
                User = profile.User,
                AuthType = profile.AuthType,
                AuthPassword = profile.AuthPassword,
                PrivacyType = profile.PrivacyType,
                PrivacyPassword = profile.PrivacyPassword,
                Context = profile.Context
            }).ToList()
        };
        _settings.SelectedProfile = _settings.Profiles.FirstOrDefault()?.Name ?? "";
        InitializeComponent();
        WindowHostIntegration.Prepare(this);
        RefreshHostThemeResources();
        ResultsGrid.ItemsSource = _results;
        RefreshProfiles();
        _nodes = StandardMibCatalog.Load().ToList();
        RebuildTree(_nodes, DefaultTreeOid);
        ApplyLanguage();
        UpdateMibStatus();
        if (_netOpsMode)
        {
            Title = "SNMP MIB Browser · NetOps Workspace";
            SettingsButton.Visibility = Visibility.Collapsed;
            UpdateButton.Visibility = Visibility.Collapsed;
            ThemeButton.Visibility = Visibility.Collapsed;
            LanguageButton.Visibility = Visibility.Collapsed;
        }
        Title = "SNMP MIB Browser · NetOps Workspace";
        if (!string.IsNullOrWhiteSpace(target))
        {
            HostBox.Text = target.Trim();
            ToolbarHostBox.Text = target.Trim();
        }
        Log(Tr("Anwendung gestartet.", "Application started."));
        PreviewKeyDown += MainWindow_PreviewKeyDown;
        Loaded += async (_, _) => await LoadDefaultMibFolderAsync();
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
            return;
        }
        if (e.Key != Key.F3 || _searchMatches.Count == 0) return;
        MoveSearchResult(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
        e.Handled = true;
    }

    private async void LoadMibs_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = Tr("MIB-Dateien auswählen", "Select MIB files"), Filter = Tr("MIB-Dateien|*.mib;*.my;*.txt;*.*|Alle Dateien|*.*", "MIB files|*.mib;*.my;*.txt;*.*|All files|*.*"), Multiselect = true };
        if (dialog.ShowDialog() == true) await LoadMibsAsync(dialog.FileNames);
    }

    private async void LoadMibFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Tr("MIB-Ordner auswählen", "Select MIB folder"), Multiselect = false };
        if (dialog.ShowDialog() == true)
        {
            var files = Directory.EnumerateFiles(dialog.FolderName, "*", SearchOption.AllDirectories)
                .Where(x => new[] { ".mib", ".my", ".txt", "" }.Contains(Path.GetExtension(x).ToLowerInvariant()));
            await LoadMibsAsync(files);
        }
    }

    private async Task LoadMibsAsync(IEnumerable<string> files)
    {
        var list = files.ToList();
        SetBusy(true, Tr($"0 von {list.Count:N0} MIB-Dateien geladen", $"0 of {list.Count:N0} MIB files loaded"));
        BusyBar.IsIndeterminate = false;
        BusyBar.Minimum = 0;
        BusyBar.Maximum = Math.Max(1, list.Count);
        BusyBar.Value = 0;
        try
        {
            IProgress<(int Loaded, int Total)> progress = new Progress<(int Loaded, int Total)>(value =>
            {
                BusyBar.Value = value.Loaded;
                StatusText.Text = Tr($"{value.Loaded:N0} von {value.Total:N0} MIB-Dateien geladen", $"{value.Loaded:N0} of {value.Total:N0} MIB files loaded");
            });
            var parsed = await Task.Run(() => _parser.ParseFiles(list, (loaded, total) => progress.Report((loaded, total))));
            var existingOids = _nodes.Select(x => x.Oid).ToHashSet(StringComparer.Ordinal);
            var accepted = parsed.Where(x => existingOids.Contains(x.Oid) || IsImportableOid(x.Oid)).ToList();
            var protectedCount = parsed.Count - accepted.Count;
            // Existing/built-in definitions win. This prevents imported standard MIBs
            // from replacing public catalog entries or appearing twice.
            _nodes = _nodes.Concat(accepted).Where(x => !string.IsNullOrWhiteSpace(x.Oid)).GroupBy(x => x.Oid).Select(x => x.First()).OrderBy(x => x.Oid).ToList();
            RebuildTree(_nodes, DefaultTreeOid);
            _loadedMibFileCount = list.Count;
            UpdateMibStatus();
            Log(Tr($"{accepted.Count:N0} MIB-Objekte geladen; {protectedCount:N0} öffentliche Definitionen zum Schutz des eingebauten Katalogs übersprungen.", $"{accepted.Count:N0} MIB objects loaded; {protectedCount:N0} public definitions skipped to protect the built-in catalog."));
        }
        catch (Exception ex) { ShowError(Tr("MIB-Dateien konnten nicht geladen werden", "MIB files could not be loaded"), ex); }
        finally
        {
            BusyBar.IsIndeterminate = true;
            BusyBar.Value = 0;
            SetBusy(false, Tr("Bereit", "Ready"));
        }
    }

    private static bool IsImportableOid(string oid) =>
        oid == "1.3.6.1.4.1" || oid.StartsWith("1.3.6.1.4.1.", StringComparison.Ordinal) ||
        oid == "1.3.6.1.3" || oid.StartsWith("1.3.6.1.3.", StringComparison.Ordinal);

    private void RebuildTree(IEnumerable<MibNode> nodes, string? focusOid = null)
    {
        MibTree.Items.Clear();
        _treeItemsByOid.Clear();
        var expandedByDefault = new HashSet<string> { "1", "1.3", "1.3.6", "1.3.6.1", "1.3.6.1.2", "1.3.6.1.2.1", "1.3.6.1.2.1.1" };
        var nodeList = nodes.ToList();
        // Resolve labels against the complete MIB catalog, not only the filtered
        // result set. Otherwise parents of a search result fall back to numeric arcs.
        var exact = _nodes.Concat(nodeList)
            .Where(x => !string.IsNullOrWhiteSpace(x.Oid))
            .GroupBy(x => x.Oid)
            .ToDictionary(x => x.Key, x => x.First());
        var allOids = new HashSet<string>();
        foreach (var node in nodeList)
        {
            var parts = node.Oid.Split('.');
            for (var i = 1; i <= parts.Length; i++) allOids.Add(string.Join('.', parts.Take(i)));
        }
        var labels = OidRootLabels();
        foreach (var oid in allOids
            .OrderBy(x => x.Count(c => c == '.'))
            .ThenBy(ParentOid, StringComparer.Ordinal)
            .ThenBy(x => labels.TryGetValue(x, out var canonical) ? canonical : exact.TryGetValue(x, out var node) ? node.Name : x.Split('.').Last(), StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(OidSortKey))
        {
            exact.TryGetValue(oid, out var node);
            // Canonical public-tree labels are immutable. Imported aliases may
            // enrich details, but cannot rename the standard OID hierarchy.
            var name = labels.TryGetValue(oid, out var canonical) ? canonical : node?.Name ?? oid.Split('.').Last();
            var model = node ?? new MibNode { Name = name, Oid = oid, Module = "OID tree", Description = "Struktureller OID-Knoten", DescriptionEnglish = "Structural OID node" };
            var expandsToFocus = !string.IsNullOrWhiteSpace(focusOid) &&
                (focusOid == oid || focusOid.StartsWith(oid + ".", StringComparison.Ordinal));
            var item = new TreeViewItem { Header = name, Tag = model, ToolTip = oid, IsExpanded = expandsToFocus || expandedByDefault.Contains(oid) };
            _treeItemsByOid[oid] = item;
            var cut = oid.LastIndexOf('.');
            if (cut > 0 && _treeItemsByOid.TryGetValue(oid[..cut], out var parent)) parent.Items.Add(item); else MibTree.Items.Add(item);
        }

        if (!string.IsNullOrWhiteSpace(focusOid)) RevealTreeItem(focusOid);
    }

    private static Dictionary<string, string> OidRootLabels() => new()
    {
        ["1"]="iso", ["1.0"]="standard", ["1.3"]="org", ["1.3.6"]="dod", ["1.3.6.1"]="internet",
        ["1.3.6.1.1"]="directory", ["1.3.6.1.2"]="mgmt", ["1.3.6.1.2.1"]="mib-2", ["1.3.6.1.2.1.10"]="transmission",
        ["1.3.6.1.2.1.2"]="interfaces", ["1.3.6.1.2.1.4"]="ip", ["1.3.6.1.2.1.6"]="tcp", ["1.3.6.1.2.1.7"]="udp",
        ["1.3.6.1.2.1.17"]="dot1dBridge", ["1.3.6.1.2.1.25"]="host", ["1.3.6.1.2.1.47"]="entityMIB",
        ["1.3.6.1.3"]="experimental", ["1.3.6.1.4"]="private", ["1.3.6.1.4.1"]="enterprises",
        ["1.0.8802"]="ieee", ["1.0.8802.1"]="standards", ["1.0.8802.1.1"]="ieee802dot1", ["1.0.8802.1.1.2"]="lldpMIB"
    };

    private static string OidSortKey(string oid) => string.Join('.', oid.Split('.').Select(x => int.Parse(x).ToString("D10")));
    private static string ParentOid(string oid)
    {
        var cut = oid.LastIndexOf('.');
        return cut > 0 ? oid[..cut] : string.Empty;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_nodes.Count == 0) return;
        var q = SearchBox.Text.Trim();
        if (string.IsNullOrEmpty(q))
        {
            _searchMatches = [];
            _searchMatchIndex = -1;
            SearchNavigationPanel.Visibility = Visibility.Collapsed;
            return;
        }

        var normalizedOid = q.TrimStart('.');
        if (IsNumericOid(normalizedOid))
        {
            // An entered OID may include a scalar or table index that has no MIB
            // node of its own. Select the most specific known object in that case.
            var match = _nodes
                .Where(x => normalizedOid == x.Oid || normalizedOid.StartsWith(x.Oid + ".", StringComparison.Ordinal))
                .OrderByDescending(x => x.Oid.Split('.').Length)
                .FirstOrDefault();
            _searchMatches = match == null ? [] : [match];
        }
        else
        {
            _searchMatches = _nodes
                .Where(x =>
                    x.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    x.Oid.Contains(normalizedOid, StringComparison.Ordinal) ||
                    x.Description.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    x.DescriptionEnglish.Contains(q, StringComparison.OrdinalIgnoreCase))
                .OrderBy(x => x.Name.Equals(q, StringComparison.OrdinalIgnoreCase) ? 0 :
                    x.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 1 : 2)
                .ThenBy(x => OidSortKey(x.Oid), StringComparer.Ordinal)
                .ToList();
        }

        _searchMatchIndex = _searchMatches.Count == 0 ? -1 : 0;
        SearchNavigationPanel.Visibility = Visibility.Visible;
        ShowCurrentSearchResult();
    }

    private void PreviousSearchResult_Click(object sender, RoutedEventArgs e) => MoveSearchResult(-1);
    private void NextSearchResult_Click(object sender, RoutedEventArgs e) => MoveSearchResult(1);

    private void MoveSearchResult(int direction)
    {
        if (_searchMatches.Count == 0) return;
        _searchMatchIndex = (_searchMatchIndex + direction + _searchMatches.Count) % _searchMatches.Count;
        ShowCurrentSearchResult();
    }

    private void ShowCurrentSearchResult()
    {
        var hasMatch = _searchMatchIndex >= 0 && _searchMatchIndex < _searchMatches.Count;
        SearchResultText.Text = hasMatch
            ? Tr($"{_searchMatchIndex + 1:N0} von {_searchMatches.Count:N0} Treffern", $"{_searchMatchIndex + 1:N0} of {_searchMatches.Count:N0} results")
            : Tr("Keine Treffer", "No results");
        PreviousSearchResultButton.IsEnabled = _searchMatches.Count > 1;
        NextSearchResultButton.IsEnabled = _searchMatches.Count > 1;
        if (hasMatch) RevealTreeItem(_searchMatches[_searchMatchIndex].Oid);
    }

    private void RevealTreeItem(string oid)
    {
        if (!_treeItemsByOid.TryGetValue(oid, out var focusedItem)) return;
        var current = oid;
        while (!string.IsNullOrEmpty(current))
        {
            if (_treeItemsByOid.TryGetValue(current, out var item)) item.IsExpanded = true;
            current = ParentOid(current);
        }
        focusedItem.IsSelected = true;
        // Expanding a deep MIB branch schedules several layout passes. Waiting
        // until the dispatcher is idle makes the final item position reliable.
        Dispatcher.BeginInvoke(() =>
        {
            MibTree.UpdateLayout();
            focusedItem.BringIntoView();
            MibTree.UpdateLayout();
            CenterTreeItem(focusedItem);
        }, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    private void CenterTreeItem(TreeViewItem item)
    {
        var scrollViewer = FindVisualChild<ScrollViewer>(MibTree);
        if (scrollViewer == null || item.ActualHeight <= 0) return;
        try
        {
            var position = item.TransformToAncestor(MibTree).Transform(new Point(0, 0));
            var targetOffset = scrollViewer.VerticalOffset + position.Y
                - ((scrollViewer.ViewportHeight - item.ActualHeight) / 2);
            scrollViewer.ScrollToVerticalOffset(Math.Max(0, targetOffset));
        }
        catch (InvalidOperationException)
        {
            item.BringIntoView();
        }
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match) return match;
            var nested = FindVisualChild<T>(child);
            if (nested != null) return nested;
        }
        return null;
    }

    private static bool IsNumericOid(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.Split('.').All(part => part.Length > 0 && part.All(char.IsDigit));
    private void ClearSearch_Click(object sender, RoutedEventArgs e) { SearchBox.Clear(); SearchBox.Focus(); }

    private async void MibTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is not TreeViewItem { Tag: MibNode n }) return;
        _currentOid = QueryOidForNode(n);
        SetOidBox.Text = QueryOidForNode(n);
        SetValueBox.Clear();
        HideSetSuccess();
        var description = _language == "en" && !string.IsNullOrWhiteSpace(n.DescriptionEnglish) ? n.DescriptionEnglish : n.Description;
        var options = string.IsNullOrWhiteSpace(n.EnumOptions)
            ? string.Empty
            : _language == "de" ? $"\r\n\r\nMögliche Werte:\r\n{n.EnumOptions}" : $"\r\n\r\nPossible values:\r\n{n.EnumOptions}";
        DetailsBox.Text = _language == "de"
            ? $"Name:         {n.Name}\r\nOID:          {n.Oid}\r\nModul:        {n.Module}\r\nSyntax:       {n.Syntax}\r\nZugriff:      {n.Access}\r\n\r\nBeschreibung:\r\n{description}{options}"
            : $"Name:         {n.Name}\r\nOID:          {n.Oid}\r\nModule:       {n.Module}\r\nSyntax:       {n.Syntax}\r\nAccess:       {n.Access}\r\n\r\nDescription:\r\n{description}{options}";

        if (IsLoaded && SetTab.IsSelected && IsScalar(n))
            await LoadCurrentSetValueAsync(n);
    }

    private async void DataTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, DataTabs) || !IsLoaded || !SetTab.IsSelected) return;
        if (SelectedMibNode() is { } node && IsScalar(node))
            await LoadCurrentSetValueAsync(node);
    }

    private async Task LoadCurrentSetValueAsync(MibNode node)
    {
        if (_cts != null) return;
        var oid = QueryOidForNode(node);
        SetOidBox.Text = oid;
        SetValueBox.Clear();
        _cts = new CancellationTokenSource();
        SetBusy(true, Tr("Aktueller OID-Wert wird gelesen…", "Reading current OID value…"));
        try
        {
            var answer = await _snmp.GetAsync(Options(), oid, false, _cts.Token);
            var variable = answer.FirstOrDefault();
            if (variable == null || !string.Equals(SetOidBox.Text.Trim(), oid, StringComparison.Ordinal)) return;
            if (variable.Data.TypeCode is SnmpType.NoSuchInstance or SnmpType.NoSuchObject or SnmpType.EndOfMibView)
            {
                StatusText.Text = Tr("Für diese OID ist kein aktueller Wert vorhanden.", "No current value is available for this OID.");
                return;
            }
            SetValueBox.Text = variable.Data.ToString();
            StatusText.Text = Tr("Aktueller Wert wurde geladen.", "Current value loaded.");
            Log(Tr($"Aktueller Wert für {oid} wurde geladen.", $"Current value for {oid} loaded."));
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = Tr("Abgebrochen", "Cancelled");
        }
        catch (Exception ex)
        {
            // An unavailable/read-protected object must not prevent manual SET use.
            StatusText.Text = Tr("Aktueller Wert ist nicht verfügbar.", "Current value is unavailable.");
            Log(Tr($"Aktueller Wert für {oid} nicht verfügbar: {ex.Message}", $"Current value for {oid} unavailable: {ex.Message}"));
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            SetBusy(false, StatusText.Text);
        }
    }

    private async void Get_Click(object sender, RoutedEventArgs e) => await ExecuteGetAsync();
    private async void HostBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter || _cts != null) return;
        e.Handled = true;
        const string sysDescrOid = "1.3.6.1.2.1.1.1.0";
        _currentOid = sysDescrOid;
        ResultsTab.IsSelected = true;
        await RunQueryAsync("GET", ct => _snmp.GetAsync(Options(), sysDescrOid, false, ct));
    }
    private async void GetNext_Click(object sender, RoutedEventArgs e) => await RunQueryAsync("GET NEXT", ct => _snmp.GetAsync(Options(), _currentOid, true, ct));
    private async void Walk_Click(object sender, RoutedEventArgs e) => await RunQueryAsync("WALK", ct => _snmp.WalkAsync(Options(), _currentOid, ct));
    private async void ApplySet_Click(object sender, RoutedEventArgs e)
    {
        HideSetSuccess();
        if (!MibMessageWindow.Confirm(this,
                Tr("SNMP SET bestätigen", "Confirm SNMP SET"),
                Tr("Der SET-Befehl verändert einen Wert auf dem Zielgerät. Fortfahren?", "The SET operation changes a value on the target device. Continue?"),
                Tr("Bitte vor dem Fortfahren prüfen", "Please review before continuing"),
                Tr("Wert schreiben", "Write value"),
                Tr("Abbrechen", "Cancel"))) return;
        var oid = SetOidBox.Text.Trim();
        var value = SetValueBox.Text;
        if (await RunQueryAsync("SET", ct => _snmp.SetAsync(Options(), oid, Selected(DataTypeBox), value, ct)))
            ShowSetSuccess(oid, value);
    }

    private void SetInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsInitialized) HideSetSuccess();
    }

    private void HideSetSuccess()
    {
        if (SetSuccessPanel != null) SetSuccessPanel.Visibility = Visibility.Collapsed;
    }

    private void ShowSetSuccess(string oid, string value)
    {
        SetSuccessTitle.Text = Tr("Wert erfolgreich geschrieben", "Value written successfully");
        SetSuccessMessage.Text = Tr($"OID {oid} wurde auf „{value}“ gesetzt.", $"OID {oid} was set to “{value}”.");
        SetSuccessPanel.Visibility = Visibility.Visible;
    }
    private async void Execute_Click(object sender, RoutedEventArgs e) => await ExecuteGetAsync();

    private async Task ExecuteGetAsync()
    {
        var oid = NormalizeGetOid(_currentOid);
        _currentOid = oid;
        await RunQueryAsync("GET", ct => _snmp.GetAsync(Options(), oid, false, ct));
    }

    private async void MibTree_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (MibTree.SelectedItem is not TreeViewItem { Tag: MibNode node }) return;
        _currentOid = QueryOidForNode(node);
        if (IsScalar(node)) await ExecuteGetAsync();
        else await RunQueryAsync("WALK", ct => _snmp.WalkAsync(Options(), node.Oid, ct));
        e.Handled = true;
    }

    private MibNode? SelectedMibNode() => (MibTree.SelectedItem as TreeViewItem)?.Tag as MibNode;
    private void MibTree_PreviewMouseRightButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        DependencyObject? current=e.OriginalSource as DependencyObject;
        while(current!=null && current is not TreeViewItem) current=VisualTreeHelper.GetParent(current);
        if(current is TreeViewItem item){item.IsSelected=true;item.Focus();}
    }
    private async void ContextGet_Click(object sender, RoutedEventArgs e) { if (SelectedMibNode() is { } n) { _currentOid=QueryOidForNode(n); await ExecuteGetAsync(); } }
    private async void ContextNext_Click(object sender, RoutedEventArgs e) { if (SelectedMibNode() is { } n) { _currentOid=n.Oid; await RunQueryAsync("GET NEXT",ct=>_snmp.GetAsync(Options(),n.Oid,true,ct)); } }
    private async void ContextWalk_Click(object sender, RoutedEventArgs e) { if (SelectedMibNode() is { } n) { _currentOid=n.Oid; await RunQueryAsync("WALK",ct=>_snmp.WalkAsync(Options(),n.Oid,ct)); } }
    private void ContextCopy_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedMibNode() is not { } node) return;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                // Explorer, remote sessions and clipboard managers can briefly
                // own the clipboard. Retry instead of surfacing CLIPBRD_E_CANT_OPEN.
                Clipboard.SetDataObject(node.Oid, true);
                StatusText.Text = Tr("OID wurde kopiert.", "OID copied.");
                return;
            }
            catch (COMException) when (attempt < 9)
            {
                System.Threading.Thread.Sleep(50);
            }
            catch (COMException)
            {
                break;
            }
        }
        StatusText.Text = Tr("Die Zwischenablage ist gerade belegt. Bitte erneut versuchen.", "The clipboard is busy. Please try again.");
    }
    private void ContextDetails_Click(object sender, RoutedEventArgs e) { if (SelectedMibNode()!=null) DetailsPanel.IsExpanded=true; }

    private string QueryOidForNode(MibNode node) => IsScalar(node) ? node.Oid + ".0" : node.Oid;

    private string NormalizeGetOid(string oid)
    {
        oid = oid.Trim().TrimStart('.');
        if (oid.EndsWith(".0", StringComparison.Ordinal)) return oid;
        var exact = _nodes.FirstOrDefault(n => n.Oid == oid);
        return exact != null && IsScalar(exact) ? oid + ".0" : oid;
    }

    private bool IsScalar(MibNode node)
    {
        if (!node.Access.StartsWith("read", StringComparison.OrdinalIgnoreCase)) return false;
        return !_nodes.Any(parent => node.Oid.StartsWith(parent.Oid + ".", StringComparison.Ordinal) && parent.Syntax.Contains("SEQUENCE", StringComparison.OrdinalIgnoreCase));
    }

    private async void LoadInterfaces_Click(object sender, RoutedEventArgs e)
    {
        var c = await LoadColumnsAsync("Interfaces", new[] { "1.3.6.1.2.1.2.2.1.2", "1.3.6.1.2.1.2.2.1.3", "1.3.6.1.2.1.2.2.1.4", "1.3.6.1.2.1.2.2.1.5", "1.3.6.1.2.1.2.2.1.6", "1.3.6.1.2.1.2.2.1.7", "1.3.6.1.2.1.2.2.1.8", "1.3.6.1.2.1.31.1.1.1.1", "1.3.6.1.2.1.31.1.1.1.15", "1.3.6.1.2.1.31.1.1.1.17" });
        if (c == null) return;
        var hasConnectorData = c[9].Count > 0;
        var rows = Keys(c).Where(k => hasConnectorData ? Val(c,9,k) == "1" : IsPhysicalInterfaceType(Val(c,1,k))).Select(k => new InterfaceRow(k,
            string.IsNullOrWhiteSpace(Val(c,7,k)) ? Val(c,0,k) : Val(c,7,k), InterfaceType(Val(c,1,k)), Val(c,2,k),
            FormatInterfaceSpeed(Val(c,3,k), Val(c,8,k)), Mac(c[4].GetValueOrDefault(k)), Status(Val(c,5,k)), Status(Val(c,6,k)))).ToList();
        InterfacesGrid.ItemsSource = rows;
        StatusText.Text = _language == "de" ? $"Interfaces: {rows.Count} physische Ports" : $"Interfaces: {rows.Count} physical ports";
    }

    private async void LoadIp_Click(object sender, RoutedEventArgs e)
    {
        var c = await LoadColumnsAsync("IP", new[] { "1.3.6.1.2.1.4.20.1.1", "1.3.6.1.2.1.4.20.1.2", "1.3.6.1.2.1.4.20.1.3", "1.3.6.1.2.1.4.20.1.4" });
        if (c == null) return;
        var interfaceNames = await LoadInterfaceNamesAsync();
        IpGrid.ItemsSource = Keys(c).Select(k => new IpAddressRow(Val(c,0,k), Val(c,1,k), ResolveInterfaceName(Val(c,1,k), interfaceNames), Val(c,2,k), BroadcastAddress(Val(c,0,k), Val(c,2,k)))).ToList();
    }

    private async void LoadRoutes_Click(object sender, RoutedEventArgs e)
    {
        var c = await LoadColumnsAsync("Routing", new[] { "1.3.6.1.2.1.4.21.1.1", "1.3.6.1.2.1.4.21.1.11", "1.3.6.1.2.1.4.21.1.7", "1.3.6.1.2.1.4.21.1.2", "1.3.6.1.2.1.4.21.1.3", "1.3.6.1.2.1.4.21.1.8", "1.3.6.1.2.1.4.21.1.9" });
        if (c == null) return;
        var interfaceNames = await LoadInterfaceNamesAsync();
        RoutesGrid.ItemsSource = Keys(c).Select(k => new RouteRow(Val(c,0,k), Val(c,1,k), Val(c,2,k), Val(c,3,k), ResolveInterfaceName(Val(c,3,k), interfaceNames), Val(c,4,k), RouteType(Val(c,5,k)), RouteProtocol(Val(c,6,k)))).ToList();
    }

    private async void LoadArp_Click(object sender, RoutedEventArgs e)
    {
        var c = await LoadColumnsAsync("ARP", new[] { "1.3.6.1.2.1.4.22.1.3", "1.3.6.1.2.1.4.22.1.2", "1.3.6.1.2.1.4.22.1.1", "1.3.6.1.2.1.4.22.1.4" });
        if (c == null) return;
        var interfaceNames = await LoadInterfaceNamesAsync();
        ArpGrid.ItemsSource = Keys(c).Select(k => new ArpRow(Val(c,0,k), Mac(c[1].GetValueOrDefault(k)), Val(c,2,k), ResolveInterfaceName(Val(c,2,k), interfaceNames), ArpType(Val(c,3,k)))).ToList();
    }

    private async Task<IReadOnlyDictionary<string, string>> LoadInterfaceNamesAsync()
    {
        var options = Options();
        var cacheKey = $"{options.Host}|{options.Port}|{options.Version}|{options.User}|{options.Community}|{options.Context}";
        if (string.Equals(cacheKey, _interfaceNameCacheKey, StringComparison.Ordinal) && _interfaceNameCache.Count > 0)
            return _interfaceNameCache;

        const string ifNameRoot = "1.3.6.1.2.1.31.1.1.1.1";
        const string ifDescrRoot = "1.3.6.1.2.1.2.2.1.2";
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        _cts = new CancellationTokenSource();
        SetBusy(true, Tr("Interface-Namen werden aufgelöst…", "Resolving interface names…"));
        try
        {
            foreach (var (root, overwrite) in new[] { (ifNameRoot, true), (ifDescrRoot, false) })
            {
                try
                {
                    var values = await _snmp.WalkAsync(options, root, _cts.Token);
                    foreach (var value in values)
                    {
                        var oid = value.Id.ToString();
                        if (!oid.StartsWith(root + ".", StringComparison.Ordinal)) continue;
                        var index = oid[(root.Length + 1)..];
                        var name = value.Data.ToString().Trim();
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        if (overwrite || !names.ContainsKey(index)) names[index] = name;
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    Log(Tr($"Interface-Zuordnung über {root} nicht verfügbar: {ex.Message}", $"Interface mapping through {root} unavailable: {ex.Message}"));
                }
            }
            _interfaceNameCacheKey = cacheKey;
            _interfaceNameCache = names;
            return names;
        }
        catch (OperationCanceledException) { return names; }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            SetBusy(false, Tr($"{names.Count} Interface-Namen aufgelöst", $"{names.Count} interface names resolved"));
        }
    }

    private static string ResolveInterfaceName(string index, IReadOnlyDictionary<string, string> names) =>
        !string.IsNullOrWhiteSpace(index) && names.TryGetValue(index, out var name) ? name : "—";

    private async void LoadLldp_Click(object sender, RoutedEventArgs e)
    {
        var c = await LoadColumnsAsync("LLDP", new[] { "1.0.8802.1.1.2.1.4.1.1.4", "1.0.8802.1.1.2.1.4.1.1.5", "1.0.8802.1.1.2.1.4.1.1.6", "1.0.8802.1.1.2.1.4.1.1.7", "1.0.8802.1.1.2.1.4.1.1.8", "1.0.8802.1.1.2.1.4.1.1.9", "1.0.8802.1.1.2.1.4.1.1.10" });
        if (c == null) return;
        const string localPortRoot = "1.0.8802.1.1.2.1.3.7.1.3";
        var localPorts = new Dictionary<string, string>();
        try
        {
            var localPortValues = await _snmp.WalkAsync(Options(), localPortRoot, CancellationToken.None);
            localPorts = localPortValues.ToDictionary(v => v.Id.ToString()[(localPortRoot.Length + 1)..], v => v.Data.ToString());
        }
        catch (Exception ex) { Log(Tr($"LLDP-Zuordnung lokaler Ports nicht verfügbar: {ex.Message}", $"LLDP local port mapping unavailable: {ex.Message}")); }
        LldpGrid.ItemsSource = Keys(c).Select(k => new LldpRow(LocalPortName(k, localPorts), LldpChassisId(c[1].GetValueOrDefault(k), Val(c,0,k)), LldpPortId(c[3].GetValueOrDefault(k), Val(c,2,k)), Val(c,4,k), Val(c,5,k), Val(c,6,k))).ToList();
    }

    private async Task<List<Dictionary<string,ISnmpData>>?> LoadColumnsAsync(string feature, IReadOnlyList<string> roots)
    {
        _cts = new CancellationTokenSource(); SetBusy(true, $"{feature}…");
        try
        {
            var columns = new List<Dictionary<string,ISnmpData>>();
            foreach (var root in roots)
            {
                var values = await _snmp.WalkAsync(Options(), root, _cts.Token);
                columns.Add(values.ToDictionary(v => v.Id.ToString()[(root.Length + 1)..], v => v.Data));
            }
            StatusText.Text = _language == "de" ? $"{feature}: {Keys(columns).Count()} Einträge" : $"{feature}: {Keys(columns).Count()} entries";
            Log(Tr($"{feature}: Tabelle geladen.", $"{feature}: table loaded.")); return columns;
        }
        catch (OperationCanceledException) { StatusText.Text = _language == "de" ? "Abgebrochen" : "Cancelled"; return null; }
        catch (Exception ex) { ShowError(Tr($"{feature} fehlgeschlagen", $"{feature} failed"), ex); return null; }
        finally { _cts?.Dispose(); _cts = null; SetBusy(false, StatusText.Text); }
    }

    private static IEnumerable<string> Keys(List<Dictionary<string,ISnmpData>> c) => c.SelectMany(x => x.Keys).Distinct().OrderBy(OidSortKey);
    private static string Val(List<Dictionary<string,ISnmpData>> c, int column, string key) => c[column].TryGetValue(key, out var value) ? value.ToString() : "";
    private static string Status(string value) => value switch { "1" => "up", "2" => "down", "3" => "testing", _ => value };
    private static string FormatSpeed(string value) => ulong.TryParse(value, out var n) ? n >= 1_000_000_000 ? $"{n/1_000_000_000d:0.##} Gbit/s" : n >= 1_000_000 ? $"{n/1_000_000d:0.##} Mbit/s" : n >= 1000 ? $"{n/1000d:0.##} kbit/s" : $"{n} bit/s" : value;
    private static string FormatInterfaceSpeed(string ifSpeed, string highSpeed) =>
        ulong.TryParse(highSpeed, out var mbps) && mbps > 0 ? mbps >= 1000 ? $"{mbps / 1000d:0.##} Gbit/s" : $"{mbps} Mbit/s" : FormatSpeed(ifSpeed);
    private static string Mac(ISnmpData? value)
    {
        if (value is not OctetString octets) return value?.ToString() ?? "";
        var bytes = octets.GetRaw();
        return bytes.Length == 0 ? "" : string.Join(":", bytes.Select(x => x.ToString("X2")));
    }
    private static string InterfaceType(string value) => value switch
    {
        "6" => "ethernetCsmacd", "24" => "softwareLoopback", "53" => "propVirtual", "62" => "fastEther",
        "117" => "gigabitEthernet", "135" => "l2vlan", "161" => "ieee8023adLag", _ => value
    };
    private static bool IsPhysicalInterfaceType(string value) => value is "6" or "62" or "69" or "117";
    private static string BroadcastAddress(string address, string mask)
    {
        if (!System.Net.IPAddress.TryParse(address, out var ip) || !System.Net.IPAddress.TryParse(mask, out var netmask)) return "";
        var a = ip.GetAddressBytes(); var m = netmask.GetAddressBytes();
        if (a.Length != 4 || m.Length != 4) return "";
        return new System.Net.IPAddress(a.Zip(m, (x, y) => (byte)(x | ~y)).ToArray()).ToString();
    }
    private static string RouteType(string value) => value switch { "1" => "other", "2" => "invalid", "3" => "direct", "4" => "indirect", _ => value };
    private static string RouteProtocol(string value) => value switch { "1" => "other", "2" => "local", "3" => "netmgmt", "4" => "icmp", "8" => "rip", "13" => "ospf", "14" => "bgp", _ => value };
    private static string ArpType(string value) => value switch { "1" => "other", "2" => "invalid", "3" => "dynamic", "4" => "static", _ => value };
    private static string LldpChassisId(ISnmpData? value, string subtype) => subtype switch { "4" => Mac(value), "5" => NetworkAddress(value), _ => TextOrHex(value) };
    private static string LldpPortId(ISnmpData? value, string subtype) => subtype switch { "3" => Mac(value), "4" => NetworkAddress(value), _ => TextOrHex(value) };
    private static string LocalPortName(string remoteIndex, IReadOnlyDictionary<string, string> localPorts)
    {
        var parts = remoteIndex.Split('.');
        var localPortNumber = parts.Length >= 2 ? parts[^2] : remoteIndex;
        return localPorts.GetValueOrDefault(localPortNumber, localPortNumber);
    }
    private static string NetworkAddress(ISnmpData? value)
    {
        if (value is not OctetString octets) return value?.ToString() ?? "";
        var bytes = octets.GetRaw();
        if (bytes.Length == 5 && bytes[0] == 1) return new System.Net.IPAddress(bytes[1..]).ToString();
        if (bytes.Length == 17 && bytes[0] == 2) return new System.Net.IPAddress(bytes[1..]).ToString();
        return Convert.ToHexString(bytes);
    }
    private static string TextOrHex(ISnmpData? value)
    {
        if (value is not OctetString octets) return value?.ToString() ?? "";
        var bytes = octets.GetRaw();
        return bytes.All(x => x is >= 32 and <= 126) ? System.Text.Encoding.UTF8.GetString(bytes) : Mac(value);
    }

    private async Task<bool> RunQueryAsync(string operation, Func<CancellationToken, Task<IList<Variable>>> action)
    {
        _cts = new CancellationTokenSource(); SetBusy(true, Tr($"{operation} wird ausgeführt…", $"Running {operation}…"));
        var sw = Stopwatch.StartNew();
        try
        {
            var answer = await action(_cts.Token); sw.Stop();
            foreach (var v in answer)
            {
                var oid = v.Id.ToString(); var node = ResolveNode(oid);
                _results.Add(new(DateTime.Now.ToString("HH:mm:ss"), operation, oid, node?.Name ?? "", v.Data.TypeCode.ToString(), v.Data.ToString(), $"{sw.ElapsedMilliseconds} ms"));
            }
            if (operation == "WALK") { PopulateWalkTable(answer); DataTabs.SelectedItem = WalkTableTab; }
            StatusText.Text = Tr($"{answer.Count} Antwort(en) in {sw.ElapsedMilliseconds} ms", $"{answer.Count} response(s) in {sw.ElapsedMilliseconds} ms");
            Log(Tr($"{operation} {_currentOid}: {answer.Count} Antwort(en), {sw.ElapsedMilliseconds} ms.", $"{operation} {_currentOid}: {answer.Count} response(s), {sw.ElapsedMilliseconds} ms."));
            return true;
        }
        catch (OperationCanceledException) { StatusText.Text = Tr("Abgebrochen", "Cancelled"); Log(Tr($"{operation} abgebrochen.", $"{operation} cancelled.")); return false; }
        catch (Exception ex) { ShowError(Tr($"{operation} fehlgeschlagen", $"{operation} failed"), ex); return false; }
        finally { _cts.Dispose(); _cts = null; SetBusy(false, StatusText.Text); }
    }

    private void PopulateWalkTable(IList<Variable> variables)
    {
        var cells = new List<(string Index,string Column,string Value)>();
        foreach (var variable in variables)
        {
            var oid=variable.Id.ToString(); var node=ResolveNode(oid);
            var column=node?.Name ?? oid; var index=node != null && oid.Length>node.Oid.Length ? oid[(node.Oid.Length+1)..] : "0";
            cells.Add((index,column,variable.Data.ToString()));
        }
        var table=new DataTable(); table.Columns.Add(_language=="de"?"Index":"Index");
        foreach(var name in cells.Select(x=>x.Column).Distinct()) table.Columns.Add(name);
        foreach(var group in cells.GroupBy(x=>x.Index).OrderBy(x=>OidSortKey(string.IsNullOrWhiteSpace(x.Key)?"0":x.Key)))
        {
            var row=table.NewRow(); row[0]=group.Key;
            foreach(var cell in group) row[cell.Column]=cell.Value;
            table.Rows.Add(row);
        }
        WalkTableGrid.ItemsSource=table.DefaultView;
    }

    private MibNode? ResolveNode(string oid) => _nodes.Where(n => oid == n.Oid || oid.StartsWith(n.Oid + ".", StringComparison.Ordinal)).OrderByDescending(n => n.Oid.Length).FirstOrDefault();
    private SnmpOptions Options()
    {
        _ = int.TryParse(PortBox.Text, out var port);
        return new SnmpOptions(HostBox.Text.Trim(), port > 0 ? port : 161, Selected(VersionBox), CommunityBox.Text,
            UserBox.Text, Selected(AuthBox), AuthPasswordBox.Password, Selected(PrivacyBox), PrivacyPasswordBox.Password, ContextBox.Text, _currentTimeout);
    }
    private static string Selected(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "";
    private void SetBusy(bool busy, string text) { BusyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed; CancelButton.IsEnabled = busy; StatusText.Text = text; }
    private void Log(string text) { LogBox.AppendText($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}\r\n"); LogBox.ScrollToEnd(); }
    private void ShowError(string title, Exception ex)
    {
        StatusText.Text = title;
        Log($"{Tr("FEHLER", "ERROR")}: {title}: {ex.Message}");
        MibMessageWindow.ShowError(this, title, ex.Message, Tr("Ein Fehler ist aufgetreten", "An error occurred"), Tr("Schließen", "Close"));
    }
    private string Tr(string de, string en) => _language == "de" ? de : en;
    private void Cancel_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();
    private void ClearResults_Click(object sender, RoutedEventArgs e) => _results.Clear();
    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(_settings, _language) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        _settings = dialog.ResultSettings; _settings.Language = _language; _settings.Dark = _dark;
        SaveSettings(); RefreshProfiles();
    }
    private void Update_Click(object sender, RoutedEventArgs e)
    {
        new UpdateWindow(_settings, _language) { Owner = this }.ShowDialog();
        SaveSettings();
    }
    private void ProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || ProfileBox.SelectedItem is not SnmpProfile p) return;
        if (!_syncingConnectionControls)
        {
            _syncingConnectionControls = true;
            ToolbarProfileBox.SelectedItem = p;
            _syncingConnectionControls = false;
        }
        _settings.SelectedProfile = p.Name;
        ApplyProfile(p);
        SaveSettings();
    }
    private void ToolbarProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingConnectionControls || ToolbarProfileBox.SelectedItem is not SnmpProfile p) return;
        _syncingConnectionControls = true;
        ProfileBox.SelectedItem = p;
        _syncingConnectionControls = false;
        _settings.SelectedProfile = p.Name;
        ApplyProfile(p);
        SaveSettings();
    }
    private void HostBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingConnectionControls || !IsInitialized) return;
        _syncingConnectionControls = true;
        ToolbarHostBox.Text = HostBox.Text;
        _syncingConnectionControls = false;
    }
    private void ToolbarHostBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingConnectionControls || !IsInitialized) return;
        _syncingConnectionControls = true;
        HostBox.Text = ToolbarHostBox.Text;
        _syncingConnectionControls = false;
    }
    private void RefreshProfiles()
    {
        ProfileBox.ItemsSource = null; ToolbarProfileBox.ItemsSource = null;
        ProfileBox.ItemsSource = _settings.Profiles; ToolbarProfileBox.ItemsSource = _settings.Profiles;
        if (_settings.Profiles.Count == 0) return;
        var selected = _settings.Profiles.FirstOrDefault(x => x.Name == _settings.SelectedProfile) ?? _settings.Profiles[0];
        _syncingConnectionControls = true;
        ProfileBox.SelectedItem = selected; ToolbarProfileBox.SelectedItem = selected;
        _syncingConnectionControls = false;
        ApplyProfile(selected);
    }
    private void ApplyProfile(SnmpProfile p)
    {
        PortBox.Text = p.Port.ToString();
        _currentTimeout = p.Timeout is >= 100 and <= 120000 ? p.Timeout : 3000;
        SelectCombo(VersionBox, p.Version);
        CommunityBox.Text = p.Community;
        UserBox.Text = p.User;
        SelectCombo(AuthBox, p.AuthType);
        AuthPasswordBox.Password = p.AuthPassword;
        SelectCombo(PrivacyBox, p.PrivacyType);
        PrivacyPasswordBox.Password = p.PrivacyPassword;
        ContextBox.Text = p.Context;
        UpdateVersionFields();
    }
    private static void SelectCombo(ComboBox box, string value)
    {
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(x => string.Equals(x.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase)) ?? box.Items.OfType<ComboBoxItem>().FirstOrDefault();
    }
    private void VersionBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateVersionFields();
    private void UpdateVersionFields()
    {
        if (!IsInitialized) return;
        var isV3 = Selected(VersionBox) == "v3";
        CommunityLabel.Visibility = CommunityBox.Visibility = isV3 ? Visibility.Collapsed : Visibility.Visible;
        V3Panel.Visibility = isV3 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Exit_Click(object sender, RoutedEventArgs e) => Close();
    private void ThemeButton_Click(object sender, RoutedEventArgs e) { _dark = !_dark; ApplyTheme(); SaveSettings(); }
    private void LanguageButton_Click(object sender, RoutedEventArgs e) { _language = _language == "de" ? "en" : "de"; ApplyLanguage(); SaveSettings(); }

    private void ApplyTheme()
    {
        SetBrush("AccentBrush", _dark ? "#4B91F7" : "#1769E0"); SetBrush("AccentHoverBrush", _dark ? "#6DA7FA" : "#0F56BD");
        SetBrush("WindowBrush", _dark ? "#111318" : "#F4F6FA"); SetBrush("SurfaceBrush", _dark ? "#1A1D24" : "#FFFFFF");
        SetBrush("SurfaceAltBrush", _dark ? "#222630" : "#F8FAFD"); SetBrush("TextBrush", _dark ? "#F2F4F8" : "#172033");
        SetBrush("SubtleTextBrush", _dark ? "#AEB5C2" : "#697386"); SetBrush("BorderBrush", _dark ? "#303541" : "#E4E8F0");
        SetBrush("InputBrush", _dark ? "#222630" : "#F8FAFD"); SetBrush("SelectionBrush", _dark ? "#243C60" : "#E8F1FF");
        SetBrush("SelectionTextBrush", _dark ? "#FFFFFF" : "#104FAE");
        Application.Current.Resources[SystemColors.WindowBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_dark ? "#1A1D24" : "#FFFFFF"));
        Application.Current.Resources[SystemColors.WindowTextBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_dark ? "#F2F4F8" : "#172033"));
        Application.Current.Resources[SystemColors.ControlBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_dark ? "#222630" : "#F8FAFD"));
        Application.Current.Resources[SystemColors.ControlTextBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_dark ? "#F2F4F8" : "#172033"));
        Application.Current.Resources[SystemColors.HighlightBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_dark ? "#3A254D" : "#E9DDF4"));
        Application.Current.Resources[SystemColors.HighlightTextBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_dark ? "#FFFFFF" : "#172033"));
        Application.Current.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_dark ? "#3A254D" : "#E9DDF4"));
        Application.Current.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_dark ? "#FFFFFF" : "#172033"));
        RefreshHostThemeResources();
        SetButtonContent(ThemeButton, _dark ? "\uE706" : "\uE708", _dark ? Tr("Hell", "Light") : Tr("Dunkel", "Dark"));
    }

    public void RefreshHostThemeResources()
    {
        // The stock TreeViewItem template uses Windows system highlight brushes
        // internally and therefore ignores the background set by our item style.
        // Override those keys only for the MIB tree so selection follows the
        // current NetOps accent/selection palette in both light and dark mode.
        var selection = TryFindResource("SelectionBrush") as Brush;
        var selectionText = TryFindResource("SelectionTextBrush") as Brush;
        if (selection != null)
        {
            MibTree.Resources[SystemColors.HighlightBrushKey] = selection;
            MibTree.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = selection;
        }
        if (selectionText != null)
        {
            MibTree.Resources[SystemColors.HighlightTextBrushKey] = selectionText;
            MibTree.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = selectionText;
        }
    }

    private static void SetBrush(string key, string color) => Application.Current.Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));

    private void ApplyLanguage()
    {
        var de = _language == "de";
        SubtitleText.Text = de ? "Netzwerkdiagnose und MIB-Explorer" : "Network diagnostics and MIB explorer";
        LanguageButton.ToolTip = de ? "Zu Englisch wechseln" : "Switch to German"; SetButtonContent(LanguageButton, "\uE774", null);
        SetButtonContent(LoadMibButton, "\uE710", de ? "MIB laden" : "Load MIB"); SetButtonContent(LoadFolderButton, "\uE8B7", de ? "MIB-Ordner" : "MIB folder");
        SetButtonContent(GetButton, "\uE896", "GET"); SetButtonContent(NextButton, "\uE72A", "GET NEXT"); SetButtonContent(WalkButton, "\uE8FD", "WALK");
        SetButtonContent(ClearButton, "\uE74D", de ? "Leeren" : "Clear"); SetButtonContent(ClearSearchButton, "\uE711", null);
        MibLibraryTitle.Text = de ? "MIB-Bibliothek" : "MIB library"; WorkspaceTitle.Text = de ? "SNMP-Arbeitsbereich" : "SNMP workspace";
        WorkspaceSubtitle.Text = de ? "Geräte abfragen und Managementinformationen untersuchen." : "Query devices and inspect management information.";
        ConnectionGroup.Header = de ? "Verbindung" : "Connection"; DataTypeLabel.Text = de ? "Datentyp" : "Data type"; ValueLabel.Text = de ? "Wert" : "Value";
        SetTab.Header = "SNMP SET"; SetButtonContent(ApplySetButton, "\uE70F", de ? "Wert schreiben" : "Write value");
        WorkspacePanel.Header = de ? "SNMP-Konfiguration" : "SNMP configuration"; ToolbarTargetLabel.Text = ToolbarTargetLabel2.Text = de ? "Ziel" : "Target";
        SetButtonContent(CancelButton, "\uE711", de ? "Abbrechen" : "Cancel");
        ResultsTab.Header = de ? "Ergebnisse" : "Results"; DetailsPanel.Header = de ? "MIB-Details" : "MIB details"; WalkTableTab.Header = de ? "WALK-Tabelle" : "WALK table"; LogTab.Header = de ? "Protokoll" : "Log";
        InterfacesTab.Header = "Interfaces"; IpTab.Header = de ? "IP-Adressen" : "IP addresses"; RoutesTab.Header = de ? "Routing" : "Routing"; ArpTab.Header = "ARP"; LldpTab.Header = de ? "LLDP-Nachbarn" : "LLDP neighbors";
        SetButtonContent(LoadInterfacesButton, "\uE895", de ? "Interfaces laden" : "Load interfaces"); SetButtonContent(LoadIpButton, "\uE895", de ? "IP-Adressen laden" : "Load IP addresses");
        SetButtonContent(LoadRoutesButton, "\uE895", de ? "Routen laden" : "Load routes"); SetButtonContent(LoadArpButton, "\uE895", de ? "ARP-Tabelle laden" : "Load ARP table"); SetButtonContent(LoadLldpButton, "\uE895", de ? "LLDP-Nachbarn laden" : "Load LLDP neighbors");
        ProfileLabel.Text = ToolbarProfileLabel.Text = de ? "Profil" : "Profile"; SetButtonContent(SettingsButton, "\uE713", de ? "Optionen" : "Options"); SetButtonContent(UpdateButton, "\uE895", "Updates");
        SearchLabel.Text = de ? "MIB-Baum durchsuchen" : "Search MIB tree"; ClearSearchButton.ToolTip = de ? "Suche löschen" : "Clear search"; ContextCopyItem.Header = de ? "OID kopieren" : "Copy OID"; ContextDetailsItem.Header = de ? "Details anzeigen" : "Show details";
        SearchBox.ToolTip = de ? "Nach Name, OID oder Beschreibung suchen" : "Search by name, OID or description";
        PreviousSearchResultButton.ToolTip = de ? "Vorheriger Treffer (Umschalt+F3)" : "Previous result (Shift+F3)";
        NextSearchResultButton.ToolTip = de ? "Nächster Treffer (F3)" : "Next result (F3)";
        if (SearchNavigationPanel.Visibility == Visibility.Visible) ShowCurrentSearchResult();
        SetButtonContent(ThemeButton, _dark ? "\uE706" : "\uE708", _dark ? (de ? "Hell" : "Light") : (de ? "Dunkel" : "Dark"));
        ResultsGrid.Columns[0].Header = de ? "Zeit" : "Time"; ResultsGrid.Columns[1].Header = de ? "Vorgang" : "Operation"; ResultsGrid.Columns[2].Header = "OID"; ResultsGrid.Columns[3].Header = "Name"; ResultsGrid.Columns[4].Header = de ? "Typ" : "Type"; ResultsGrid.Columns[5].Header = de ? "Wert" : "Value"; ResultsGrid.Columns[6].Header = de ? "Dauer" : "Duration";
        InterfacesGrid.Columns[1].Header = "Name"; InterfacesGrid.Columns[2].Header = de ? "Typ" : "Type"; InterfacesGrid.Columns[4].Header = de ? "Geschwindigkeit" : "Speed"; InterfacesGrid.Columns[6].Header = de ? "Administrativ" : "Admin"; InterfacesGrid.Columns[7].Header = de ? "Betriebsstatus" : "Operational";
        IpGrid.Columns[0].Header = de ? "IP-Adresse" : "IP address"; IpGrid.Columns[1].Header = de ? "Interface-Index" : "Interface index"; IpGrid.Columns[2].Header = de ? "Interface-Name" : "Interface name"; IpGrid.Columns[3].Header = de ? "Netzmaske" : "Netmask"; IpGrid.Columns[4].Header = "Broadcast";
        RoutesGrid.Columns[0].Header = de ? "Ziel" : "Destination"; RoutesGrid.Columns[1].Header = de ? "Netzmaske" : "Netmask"; RoutesGrid.Columns[2].Header = de ? "Nächster Hop" : "Next hop"; RoutesGrid.Columns[3].Header = de ? "Interface-Index" : "Interface index"; RoutesGrid.Columns[4].Header = de ? "Interface-Name" : "Interface name"; RoutesGrid.Columns[6].Header = de ? "Typ" : "Type"; RoutesGrid.Columns[7].Header = de ? "Protokoll" : "Protocol";
        ArpGrid.Columns[0].Header = de ? "IP-Adresse" : "IP address"; ArpGrid.Columns[2].Header = de ? "Interface-Index" : "Interface index"; ArpGrid.Columns[3].Header = de ? "Interface-Name" : "Interface name"; ArpGrid.Columns[4].Header = de ? "Typ" : "Type";
        LldpGrid.Columns[0].Header = de ? "Lokaler Port" : "Local port"; LldpGrid.Columns[1].Header = "Chassis ID"; LldpGrid.Columns[2].Header = de ? "Remote-Port" : "Remote port"; LldpGrid.Columns[3].Header = de ? "Portbeschreibung" : "Port description"; LldpGrid.Columns[4].Header = de ? "Systemname" : "System name"; LldpGrid.Columns[5].Header = de ? "Systembeschreibung" : "System description";
        UpdateMibStatus();
        StatusText.Text = de ? "Bereit" : "Ready";
    }

    private static void SetButtonContent(Button button, string glyph, string? text)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), Foreground = button.Style == Application.Current.FindResource("AccentButton") as Style ? Brushes.White : (Brush)Application.Current.FindResource("AccentBrush"), VerticalAlignment = VerticalAlignment.Center });
        if (!string.IsNullOrWhiteSpace(text)) panel.Children.Add(new TextBlock { Text = text, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        button.Content = panel;
    }

    private void UpdateMibStatus()
    {
        MibStatus.Text = _loadedMibFileCount is int files
            ? Tr($"{_nodes.Count:N0} Objekte aus {files:N0} Datei(en)", $"{_nodes.Count:N0} objects from {files:N0} file(s)")
            : Tr($"{_nodes.Count:N0} Standardobjekte automatisch geladen", $"{_nodes.Count:N0} standard objects loaded automatically");
    }

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var s = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(_settingsPath));
                if (s != null) _settings = s;
            }
        }
        catch { }
        if (_settings.Profiles.Count == 0)
        {
            _settings.Profiles.Add(new SnmpProfile { Name = "Default" });
            _settings.SelectedProfile = "Default";
        }
        _language = _settings.Language; _dark = _settings.Dark;
    }

    private void ApplyNetOpsStartup(NetOpsStartup startup)
    {
        if (!_netOpsMode) return;
        _dark = string.Equals(startup.Theme, "dark", StringComparison.OrdinalIgnoreCase);
        _language = string.Equals(startup.Language, "de", StringComparison.OrdinalIgnoreCase) ? "de" : "en";
        var imported = LoadNetOpsProfiles(startup.ProfileFile);
        _settings.Profiles = imported;
        _settings.SelectedProfile = imported.FirstOrDefault(profile =>
            string.Equals(profile.Name, _settings.SelectedProfile, StringComparison.OrdinalIgnoreCase))?.Name
            ?? imported.FirstOrDefault()?.Name
            ?? "";
        if (!string.IsNullOrWhiteSpace(startup.Target))
        {
            HostBox.Text = startup.Target;
            ToolbarHostBox.Text = startup.Target;
        }
    }

    private static NetOpsStartup ReadNetOpsStartup()
    {
        var args = Environment.GetCommandLineArgs();
        static string Value(string[] values, string name)
        {
            for (var index = 1; index < values.Length - 1; index++)
                if (string.Equals(values[index], name, StringComparison.OrdinalIgnoreCase)) return values[index + 1] ?? "";
            return "";
        }
        return new NetOpsStartup(Value(args, "--netops-profiles"), Value(args, "--netops-theme"), Value(args, "--netops-language"), Value(args, "--target"));
    }

    private static List<SnmpProfile> LoadNetOpsProfiles(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return [];
            var bytes = File.ReadAllBytes(path);
            var header = Encoding.ASCII.GetBytes("NWSP1");
            if (bytes.Length <= header.Length || !bytes.Take(header.Length).SequenceEqual(header)) return [];
            var entropy = Encoding.UTF8.GetBytes("NetOps Workspace SNMP profiles v1");
            var clear = ProtectedData.Unprotect(bytes.Skip(header.Length).ToArray(), entropy, DataProtectionScope.CurrentUser);
            var profiles = JsonSerializer.Deserialize<List<NetOpsSnmpProfile>>(clear, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
            return profiles.Where(profile => !string.IsNullOrWhiteSpace(profile.Name)).Select(profile => new SnmpProfile
            {
                Name = profile.Name.Trim(),
                Port = 161,
                Timeout = 3000,
                Version = profile.Version.Contains("3", StringComparison.OrdinalIgnoreCase) ? "v3" : profile.Version.Contains("1", StringComparison.OrdinalIgnoreCase) ? "v1" : "v2c",
                Community = profile.Community ?? "",
                User = profile.UserName ?? "",
                AuthType = UsesAuthentication(profile.SecurityLevel) ? NormalizeAuth(profile.AuthenticationProtocol) : "Keine",
                AuthPassword = profile.AuthenticationPassword ?? "",
                PrivacyType = UsesPrivacy(profile.SecurityLevel) ? NormalizePrivacy(profile.PrivacyProtocol) : "Keine",
                PrivacyPassword = profile.PrivacyPassword ?? "",
                Context = ""
            }).ToList();
        }
        catch { return []; }
    }

    private static string NormalizeAuth(string value) => (value ?? "").Trim().ToUpperInvariant() switch
    {
        "MD5" => "MD5", "SHA" or "SHA1" or "SHA-1" => "SHA-1", "SHA256" or "SHA-256" or "SHA2-256" or "SHA-2-256" => "SHA-256",
        "SHA384" or "SHA-384" or "SHA2-384" or "SHA-2-384" => "SHA-384", "SHA512" or "SHA-512" or "SHA2-512" or "SHA-2-512" => "SHA-512", _ => "Keine"
    };

    private static string NormalizePrivacy(string value) => (value ?? "").Trim().ToUpperInvariant() switch
    {
        "DES" => "DES", "AES" or "AES128" or "AES-128" => "AES-128", "AES192" or "AES-192" => "AES-192",
        "AES256" or "AES-256" => "AES-256", _ => "Keine"
    };

    private static bool UsesAuthentication(string securityLevel) =>
        !(securityLevel ?? "").Contains("noAuth", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(securityLevel, "community", StringComparison.OrdinalIgnoreCase);

    private static bool UsesPrivacy(string securityLevel) =>
        string.Equals((securityLevel ?? "").Trim(), "authPriv", StringComparison.OrdinalIgnoreCase);

    private void SaveSettings()
    {
        if (_netOpsMode) return;
        try
        {
            _settings.Language = _language; _settings.Dark = _dark;
            var persisted = _netOpsMode
                ? new UserSettings { Language = _language, Dark = _dark, MibFolder = _settings.MibFolder, SelectedProfile = _settings.SelectedProfile, IncludePrereleases = _settings.IncludePrereleases, Profiles = [] }
                : _settings;
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(persisted, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    private async Task LoadDefaultMibFolderAsync()
    {
        if (string.IsNullOrWhiteSpace(_settings.MibFolder) || !Directory.Exists(_settings.MibFolder)) return;
        var files=Directory.EnumerateFiles(_settings.MibFolder,"*",SearchOption.AllDirectories).Where(x=>new[]{".mib",".my",".txt",""}.Contains(Path.GetExtension(x).ToLowerInvariant()));
        await LoadMibsAsync(files);
    }
}

internal sealed record NetOpsStartup(string ProfileFile, string Theme, string Language, string Target);
internal sealed class NetOpsSnmpProfile
{
    public string Name { get; set; } = "";
    public string Version { get; set; } = "SNMPv2c";
    public string Community { get; set; } = "";
    public string UserName { get; set; } = "";
    public string SecurityLevel { get; set; } = "authPriv";
    public string AuthenticationProtocol { get; set; } = "";
    public string AuthenticationPassword { get; set; } = "";
    public string PrivacyProtocol { get; set; } = "";
    public string PrivacyPassword { get; set; } = "";
}
