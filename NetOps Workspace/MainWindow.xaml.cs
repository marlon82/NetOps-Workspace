using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Reflection;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NetOps.Workspace
{
    public partial class MainWindow : Window
    {
        private SessionRepository repository = new SessionRepository();
        private readonly DispatcherTimer searchTimer;
        private SessionNode selected;
        private readonly HashSet<SessionNode> selectedNodes = new HashSet<SessionNode>();
        private readonly List<SessionNode> selectionOrder = new List<SessionNode>();
        private SessionNode selectionAnchor;
        private bool xiqResyncRunning;
        private bool sessionLaunchRunning;
        private Point dragStart;
        private SessionNode dragNode;
        private bool dragInProgress;
        private Border dragIndicatorTarget;
        private bool initialTreeLoad = true;
        private bool initialLoadStarted;
        private bool searchSelectionActive;
        private CancellationTokenSource searchCancellation;
        private int searchGeneration;
        private bool applyingSessionTree;
        private string selectedPathBeforeSearch;
        private string selectedPathDuringSearch;
        private List<string> selectedPathsBeforeSearch = new List<string>();
        private List<SessionNode> unfilteredSessionNodes = new List<SessionNode>();
        private readonly DispatcherTimer metadataUiTimer;
        private bool metadataUiRefreshPending;
        private bool dark = AppSettings.Load().DarkMode;
        private string sessionTreeSortMode;

        public MainWindow()
        {
            ForceRightAlignedContextMenus();
            SourceInitialized += (_, __) => ThemeWindowManager.Apply(this);
            InitializeComponent();
            ArrangeMainToolbarCommands();
            ApplyMainToolMenuLayout();
            ThemeWindowManager.Prepare(this);
            WindowPlacementStore.Attach(this, "NetOps.Workspace.MainWindow");
            sessionTreeSortMode = NormalizeSessionTreeSortMode(AppSettings.Load().SessionTreeSortMode);
            UpdateSessionTreeSortUi();
            var terminalEngine = AppSettings.Load().TerminalEngine;
            SelectTerminalEngine(terminalEngine);
            TerminalEngineQuickBox.Visibility = AppSettings.Load().ShowTerminalQuickSelector ? Visibility.Visible : Visibility.Collapsed;
            // Wait until the user has paused briefly before replacing a large
            // hierarchical tree. This also coalesces fast typing into one search.
            searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
            searchTimer.Tick += async (_, __) =>
            {
                searchTimer.Stop();
                var query = (SearchBox.Text ?? "").Trim();
                await LoadSessionsForSearchAsync(query.Length >= 2 ? query : "");
            };
            metadataUiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            metadataUiTimer.Tick += (_, __) => FlushMetadataUiRefresh();
            AddUpdateButton();
            SessionMetadataRefreshService.MetadataRefreshed += SessionMetadataRefreshService_MetadataRefreshed;
            Closed += (_, __) => SessionMetadataRefreshService.MetadataRefreshed -= SessionMetadataRefreshService_MetadataRefreshed;
            Loaded += async (_, __) => { if (AppSettings.Load().CheckUpdates) await CheckForUpdatesAsync(false); };
            ContentRendered += async (_, __) => await LoadInitialSessionsAsync();
            Closing += MainWindow_Closing;
            ThemeLabel.Text = dark ? "☀  " + LocalizationService.Text("Light") : "☾  " + LocalizationService.Text("Dark");
            var versionText = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString();
            if (Version.TryParse(versionText, out var version)) BuildVersionText.Text = LocalizationService.Format("VersionBuild", version.Major + "." + version.Minor + "." + version.Build, version.Revision);
            else BuildVersionText.Text = versionText;
        }

        private void ArrangeMainToolbarCommands()
        {
            if (MainCommandBar == null || QuickLaunchButton == null || NewButton == null || ImportButton == null) return;
            MainCommandBar.Children.Remove(NewButton);
            MainCommandBar.Children.Remove(ImportButton);
            var insertAt = MainCommandBar.Children.IndexOf(QuickLaunchButton) + 1;
            MainCommandBar.Children.Insert(insertAt++, NewButton);
            MainCommandBar.Children.Insert(insertAt, ImportButton);
        }

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!ApplicationLifetimeService.TryBeginMainWindowShutdown(this)) e.Cancel = true;
        }

        private void SessionMetadataRefreshService_MetadataRefreshed(object sender, DeviceMetadataRefreshedEventArgs e)
        {
            var device = e?.Device;
            var host = NetworkAddress.NormalizeHost(device?.Address);
            if (device == null || string.IsNullOrWhiteSpace(host)) return;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                var roots = SessionTree.ItemsSource as IEnumerable<SessionNode>;
                if (roots == null) return;
                var visibleMatches = FlattenNodes(roots)
                    .Where(node => node != null && !node.IsFolder && !node.IsFavoriteLink &&
                        string.Equals(NetworkAddress.NormalizeHost(node.Host), host, StringComparison.OrdinalIgnoreCase))
                    .Distinct()
                    .ToList();
                var sourceMatches = FlattenNodes(unfilteredSessionNodes)
                    .Where(node => node != null && !node.IsFolder &&
                        string.Equals(NetworkAddress.NormalizeHost(node.Host), host, StringComparison.OrdinalIgnoreCase))
                    .Distinct()
                    .ToList();
                var matches = sourceMatches.Concat(visibleMatches).Distinct().ToList();
                if (matches.Count == 0) return;

                var persistedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var node in matches)
                {
                    var persist = !string.IsNullOrWhiteSpace(node.FilePath)
                        && persistedPaths.Add(node.FilePath)
                        && SessionMetadataRefreshService.HasPersistentMetadataChanges(node, device);
                    SessionMetadataRefreshService.ApplyDeviceMetadata(node, device, persist);
                }

                // SessionNode raises the individual property notifications above.
                // Refreshing the complete TreeView for every polling reply blocks
                // scrolling and expanding in large environments. Coalesce the
                // heavier folder/summary work instead.
                metadataUiRefreshPending = true;
                metadataUiTimer.Stop();
                metadataUiTimer.Start();
            }), DispatcherPriority.Background);
        }

        private void FlushMetadataUiRefresh()
        {
            metadataUiTimer.Stop();
            if (!metadataUiRefreshPending) return;
            metadataUiRefreshPending = false;
            var roots = SessionTree.ItemsSource as IEnumerable<SessionNode>;
            if (roots == null) return;
            if (FolderPanel.Visibility == Visibility.Visible && FolderActions.DataContext is SessionNode)
                RefreshVisibleFolderSessionRows();
            else if (selected != null && !selected.IsFolder)
                DisplaySelection();
            UpdateSessionOverview(roots);
            UpdateInventorySummary(roots);
        }

        private void TerminalEngineQuickBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsInitialized || TerminalEngineQuickBox.SelectedItem is not ComboBoxItem item || item.Tag == null) return;
            var settings = AppSettings.Load();
            settings.TerminalEngine = item.Tag.ToString();
            settings.Save();
            StatusText.Text = "Terminal: " + (settings.TerminalEngine == "Integrated" ? LocalizationService.Text("Integrated terminal") : "ConsoleZ");
        }

        private void SelectTerminalEngine(string engine)
        {
            if (TerminalEngineQuickBox == null) return;
            foreach (var candidate in TerminalEngineQuickBox.Items.OfType<ComboBoxItem>())
                if (string.Equals(candidate.Tag?.ToString(), engine, StringComparison.OrdinalIgnoreCase))
                { TerminalEngineQuickBox.SelectedItem = candidate; return; }
            TerminalEngineQuickBox.SelectedIndex = 1;
        }

        private async Task LoadInitialSessionsAsync()
        {
            if (initialLoadStarted) return;
            initialLoadStarted = true;
            StatusText.Text = LocalizationService.Text("Loading sessions…");
            try
            {
                var nodes = await Task.Run(() =>
                {
                    var loaded = repository.Load();
                    SortSessionTree(loaded);
                    SetExpanded(loaded, string.Equals(AppSettings.Load().TreeStartupState, "Expanded", StringComparison.OrdinalIgnoreCase));
                    return loaded;
                });
                MarkXiqSyncFolders(nodes);
                unfilteredSessionNodes = nodes;
                nodes = new List<SessionNode>(nodes);
                AddFavoritesFolder(nodes);
                SortSessionTree(nodes);
                initialTreeLoad = false;
                SessionTree.ItemsSource = nodes;
                var count = CountSessions(nodes);
                SessionCount.Text = count.ToString();
                FolderCount.Text = FlattenNodes(nodes).Count(node => node.IsFolder && !node.IsFavoriteContainer).ToString();
                UpdateSessionOverview(nodes);
                UpdateInventorySummary(nodes);
                TreeCount.Text = DeviceCountText(count);
                StatusText.Text = LocalizationService.Format("LoadedFrom", repository.SessionRoot);
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Unexpected error"), ex.Message, ModernMessageKind.Error);
            }
        }

        private void LoadSessions(string query = null)
        {
            Interlocked.Increment(ref searchGeneration);
            searchCancellation?.Cancel();
            var state = CaptureTreeReloadState(query);
            var loaded = repository.Load();
            SortSessionTree(loaded);
            MarkXiqSyncFolders(loaded);
            unfilteredSessionNodes = loaded;
            var nodes = string.IsNullOrWhiteSpace(query)
                ? new List<SessionNode>(loaded)
                : repository.Filter(loaded, query);
            ApplyLoadedSessions(query, nodes, state);
        }

        private void SessionTreeSortButton_Click(object sender, RoutedEventArgs e)
        {
            UpdateSessionTreeSortUi();
            if (sender is Button button && button.ContextMenu != null)
            {
                button.ContextMenu.PlacementTarget = button;
                button.ContextMenu.IsOpen = true;
            }
        }

        private void SessionTreeSortMode_Click(object sender, RoutedEventArgs e)
        {
            if (!(sender is MenuItem item) || item.Tag == null) return;
            var mode = NormalizeSessionTreeSortMode(item.Tag.ToString());
            if (string.Equals(mode, sessionTreeSortMode, StringComparison.OrdinalIgnoreCase))
            {
                UpdateSessionTreeSortUi();
                return;
            }

            var query = (SearchBox.Text ?? string.Empty).Trim();
            if (query.Length < 2) query = string.Empty;
            var state = CaptureTreeReloadState(query);
            sessionTreeSortMode = mode;

            var settings = AppSettings.Load();
            settings.SessionTreeSortMode = mode;
            settings.Save();

            SortSessionTree(unfilteredSessionNodes);
            var nodes = string.IsNullOrWhiteSpace(query)
                ? new List<SessionNode>(unfilteredSessionNodes)
                : repository.Filter(unfilteredSessionNodes, query);
            ApplyLoadedSessions(query, nodes, state);
            UpdateSessionTreeSortUi();
        }

        private void UpdateSessionTreeSortUi()
        {
            if (SessionTreeSortContextMenu == null || SessionTreeSortButton == null) return;
            UpdateSessionTreeSortChecks(SessionTreeSortContextMenu.Items);
            SessionTreeSortButton.ToolTip = "Sort: " + SessionTreeSortDescription(sessionTreeSortMode);
        }

        private void UpdateSessionTreeSortChecks(ItemCollection items)
        {
            foreach (var value in items)
            {
                if (!(value is MenuItem menuItem)) continue;
                if (menuItem.Tag != null)
                    menuItem.IsChecked = string.Equals(menuItem.Tag.ToString(), sessionTreeSortMode, StringComparison.OrdinalIgnoreCase);
                if (menuItem.HasItems) UpdateSessionTreeSortChecks(menuItem.Items);
            }
        }

        private static string SessionTreeSortDescription(string mode)
        {
            switch (NormalizeSessionTreeSortMode(mode))
            {
                case "FoldersFirstNameDescending": return "folders first, name Z–A";
                case "SessionsFirstNameAscending": return "sessions first, name A–Z";
                case "SessionsFirstNameDescending": return "sessions first, name Z–A";
                case "MixedNameAscending": return "folders and sessions mixed, name A–Z";
                case "MixedNameDescending": return "folders and sessions mixed, name Z–A";
                case "FoldersFirstIpAddress": return "IP address";
                case "FoldersFirstDeviceType": return "device type";
                case "FoldersFirstLocation": return "location";
                case "Manual": return "manual (drag and drop)";
                default: return "folders first, name A–Z";
            }
        }

        private static string NormalizeSessionTreeSortMode(string mode)
        {
            var supported = new[]
            {
                "FoldersFirstNameAscending", "FoldersFirstNameDescending",
                "SessionsFirstNameAscending", "SessionsFirstNameDescending",
                "MixedNameAscending", "MixedNameDescending",
                "FoldersFirstIpAddress", "FoldersFirstDeviceType", "FoldersFirstLocation", "Manual"
            };
            return supported.Contains(mode, StringComparer.OrdinalIgnoreCase)
                ? supported.First(value => string.Equals(value, mode, StringComparison.OrdinalIgnoreCase))
                : "FoldersFirstNameAscending";
        }

        private void SortSessionTree(IList<SessionNode> nodes)
        {
            if (nodes == null || nodes.Count < 1) return;
            if (string.Equals(sessionTreeSortMode, "Manual", StringComparison.OrdinalIgnoreCase))
            {
                SessionTreeOrderRepository.Apply(nodes, repository.SessionRoot);
                return;
            }
            foreach (var folder in nodes.Where(node => node != null && node.IsFolder))
                SortSessionTree(folder.Children);

            var ordered = nodes.OrderBy(node => node, Comparer<SessionNode>.Create(CompareSessionTreeNodes)).ToList();
            for (var index = 0; index < ordered.Count; index++) nodes[index] = ordered[index];
        }

        private int CompareSessionTreeNodes(SessionNode left, SessionNode right)
        {
            if (ReferenceEquals(left, right)) return 0;
            if (left == null) return 1;
            if (right == null) return -1;
            if (left.IsFavoriteFolder != right.IsFavoriteFolder) return left.IsFavoriteFolder ? -1 : 1;

            var mode = NormalizeSessionTreeSortMode(sessionTreeSortMode);
            var foldersFirst = mode.StartsWith("FoldersFirst", StringComparison.OrdinalIgnoreCase);
            var sessionsFirst = mode.StartsWith("SessionsFirst", StringComparison.OrdinalIgnoreCase);
            if ((foldersFirst || sessionsFirst) && left.IsFolder != right.IsFolder)
                return foldersFirst ? (left.IsFolder ? -1 : 1) : (left.IsFolder ? 1 : -1);

            var descending = mode.EndsWith("Descending", StringComparison.OrdinalIgnoreCase);
            int comparison;
            if (mode == "FoldersFirstIpAddress" && !left.IsFolder && !right.IsFolder)
                comparison = CompareIpAddresses(left.Host, right.Host);
            else if (mode == "FoldersFirstDeviceType" && !left.IsFolder && !right.IsFolder)
                comparison = CompareOptionalValues(left.SwitchType, right.SwitchType);
            else if (mode == "FoldersFirstLocation" && !left.IsFolder && !right.IsFolder)
                comparison = CompareOptionalValues(left.SysLocation, right.SysLocation);
            else
                comparison = NaturalStringComparer.CurrentCultureIgnoreCase.Compare(left.Name ?? string.Empty, right.Name ?? string.Empty);

            if (comparison == 0)
                comparison = NaturalStringComparer.CurrentCultureIgnoreCase.Compare(left.Name ?? string.Empty, right.Name ?? string.Empty);
            if (comparison == 0)
                comparison = StringComparer.OrdinalIgnoreCase.Compare(left.FilePath ?? string.Empty, right.FilePath ?? string.Empty);
            return descending ? -comparison : comparison;
        }

        private static int CompareOptionalValues(string left, string right)
        {
            var leftEmpty = string.IsNullOrWhiteSpace(left);
            var rightEmpty = string.IsNullOrWhiteSpace(right);
            if (leftEmpty != rightEmpty) return leftEmpty ? 1 : -1;
            return NaturalStringComparer.CurrentCultureIgnoreCase.Compare(left ?? string.Empty, right ?? string.Empty);
        }

        private static int CompareIpAddresses(string left, string right)
        {
            var leftValid = System.Net.IPAddress.TryParse(NetworkAddress.NormalizeHost(left), out var leftAddress);
            var rightValid = System.Net.IPAddress.TryParse(NetworkAddress.NormalizeHost(right), out var rightAddress);
            if (leftValid != rightValid) return leftValid ? -1 : 1;
            if (!leftValid) return NaturalStringComparer.CurrentCultureIgnoreCase.Compare(left ?? string.Empty, right ?? string.Empty);
            var leftBytes = leftAddress.GetAddressBytes();
            var rightBytes = rightAddress.GetAddressBytes();
            if (leftBytes.Length != rightBytes.Length) return leftBytes.Length.CompareTo(rightBytes.Length);
            for (var index = 0; index < leftBytes.Length; index++)
            {
                var comparison = leftBytes[index].CompareTo(rightBytes[index]);
                if (comparison != 0) return comparison;
            }
            return 0;
        }

        private sealed class TreeReloadState
        {
            public bool HasQuery { get; set; }
            public HashSet<string> ExpandedPaths { get; set; }
            public string SelectedPath { get; set; }
            public List<string> SelectedPaths { get; set; }
            public double VerticalOffset { get; set; }
            public bool PreferSelectedPosition { get; set; }
        }

        private TreeReloadState CaptureTreeReloadState(string query)
        {
            var hasQuery = !string.IsNullOrWhiteSpace(query);
            var expandedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectExpanded(SessionTree.ItemsSource as IEnumerable<SessionNode>, expandedPaths);
            if (hasQuery && !searchSelectionActive)
            {
                selectedPathBeforeSearch = selected?.FilePath;
                selectedPathsBeforeSearch = selectionOrder.Where(node => !string.IsNullOrWhiteSpace(node.FilePath)).Select(node => node.FilePath).ToList();
                selectedPathDuringSearch = null;
                searchSelectionActive = true;
            }
            var returningFromSearch = !hasQuery && searchSelectionActive;
            var useSearchSelection = returningFromSearch && !string.IsNullOrWhiteSpace(selectedPathDuringSearch);
            var selectedPath = hasQuery
                ? null
                : returningFromSearch
                    ? useSearchSelection ? selectedPathDuringSearch : selectedPathBeforeSearch
                    : selected?.FilePath;
            var selectedPaths = hasQuery
                ? new List<string>()
                : returningFromSearch
                    ? useSearchSelection
                        ? selectionOrder.Where(node => !string.IsNullOrWhiteSpace(node.FilePath)).Select(node => node.FilePath).ToList()
                        : selectedPathsBeforeSearch.ToList()
                    : selectionOrder.Where(node => !string.IsNullOrWhiteSpace(node.FilePath)).Select(node => node.FilePath).ToList();
            return new TreeReloadState
            {
                HasQuery = hasQuery,
                ExpandedPaths = expandedPaths,
                SelectedPath = selectedPath,
                SelectedPaths = selectedPaths,
                VerticalOffset = FindVisualChild<ScrollViewer>(SessionTree)?.VerticalOffset ?? 0,
                PreferSelectedPosition = returningFromSearch && !string.IsNullOrWhiteSpace(selectedPath)
            };
        }

        private async Task LoadSessionsForSearchAsync(string query)
        {
            var generation = Interlocked.Increment(ref searchGeneration);
            searchCancellation?.Cancel();
            var cancellation = searchCancellation = new CancellationTokenSource();
            var state = CaptureTreeReloadState(query);
            var searchRepository = new SessionRepository(repository.SessionRoot);
            StatusText.Text = LocalizationService.Text("Searching sessions…");
            try
            {
                var snapshot = unfilteredSessionNodes;
                var nodes = await Task.Run(() => string.IsNullOrWhiteSpace(query)
                    ? new List<SessionNode>(snapshot)
                    : searchRepository.Filter(snapshot, query, cancellation.Token), cancellation.Token);
                if (cancellation.IsCancellationRequested || generation != searchGeneration || !string.Equals(query ?? "", SearchBox.Text ?? "", StringComparison.Ordinal)) return;
                repository = searchRepository;
                ApplyLoadedSessions(query, nodes, state);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { StatusText.Text = ex.Message; }
            finally { if (ReferenceEquals(searchCancellation, cancellation)) searchCancellation = null; cancellation.Dispose(); }
        }

        private void ApplyLoadedSessions(string query, List<SessionNode> nodes, TreeReloadState state)
        {
            var hasQuery = state.HasQuery;
            // The cached source tree is already decorated when it is loaded and
            // search clones copy those values. Re-reading all profile stores for
            // every search result (especially when clearing the search) only adds
            // synchronous work to the UI thread.
            AddFavoritesFolder(nodes);
            SortSessionTree(nodes);
            if (hasQuery)
                LimitSearchAutoExpansion(nodes, 200);
            applyingSessionTree = true;
            try
            {
                selected = null; selectedNodes.Clear(); selectionOrder.Clear();
                RestoreTreeState(nodes, state.ExpandedPaths, state.SelectedPath, !hasQuery);
                if (state.PreferSelectedPosition)
                    ExpandAncestorsToPath(nodes, state.SelectedPath);
                if (hasQuery)
                {
                    // These nodes are not bound to the TreeView yet. Track the
                    // complete result selection without raising one WPF property
                    // notification per match; the initial binding reads the final
                    // value once. Broad searches can otherwise stall the UI for
                    // several seconds with thousands of sessions.
                    foreach (var match in FlattenNodes(nodes).Where(node => node.IsSearchMatch))
                    {
                        match.IsMultiSelected = true;
                        if (selectedNodes.Add(match)) selectionOrder.Add(match);
                    }
                    selected = selectionOrder.FirstOrDefault();
                    selectionAnchor = selected;
                }
                else
                {
                    RestoreMultiSelection(nodes, state.SelectedPaths);
                    if (searchSelectionActive)
                    {
                        searchSelectionActive = false;
                        selectedPathBeforeSearch = null;
                        selectedPathDuringSearch = null;
                        selectedPathsBeforeSearch.Clear();
                    }
                }
                if (initialTreeLoad)
                {
                    SetExpanded(nodes, string.Equals(AppSettings.Load().TreeStartupState, "Expanded", StringComparison.OrdinalIgnoreCase));
                    initialTreeLoad = false;
                }
                SessionTree.ItemsSource = nodes;
                RestoreSessionTreeScrollPosition(nodes, state.VerticalOffset, state.SelectedPath, state.PreferSelectedPosition);
            }
            finally
            {
                applyingSessionTree = false;
            }
            var count = CountSessions(nodes);
            SessionCount.Text = count.ToString();
            FolderCount.Text = FlattenNodes(nodes).Count(node => node.IsFolder && !node.IsFavoriteContainer).ToString();
            // Search results use the multi-selection view. Rebuilding the hidden
            // inventory cards on every keystroke is unnecessary UI-thread work.
            if (!hasQuery)
            {
                UpdateSessionOverview(nodes);
                UpdateInventorySummary(nodes);
            }
            TreeCount.Text = repository.LastQueryWasBoolean ? BooleanDeviceCountText(repository.LastPrimaryMatchCount, count) : DeviceCountText(count);
            StatusText.Text = string.IsNullOrWhiteSpace(query) ? LocalizationService.Format("LoadedFrom", repository.SessionRoot) : LocalizationService.Format("FilteredBy", query);
            DisplaySelection();
        }

        private void RestoreSessionTreeScrollPosition(object expectedItemsSource, double verticalOffset, string selectedPath, bool preferSelectedPosition)
        {
            // Replacing ItemsSource resets the internal TreeView ScrollViewer to the
            // first item. Restore the previous position only after WPF has generated
            // and measured the new item containers. The reference guard prevents a
            // delayed callback from an older search/reload moving a newer result.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!ReferenceEquals(SessionTree.ItemsSource, expectedItemsSource)) return;
                var viewer = FindVisualChild<ScrollViewer>(SessionTree);
                if (viewer == null) return;
                if (!preferSelectedPosition || string.IsNullOrWhiteSpace(selectedPath))
                {
                    viewer.ScrollToVerticalOffset(verticalOffset);
                    return;
                }

                var visibleNodes = FlattenVisibleNodes(expectedItemsSource as IEnumerable<SessionNode>).ToList();
                var selectedIndex = visibleNodes.FindIndex(node =>
                    string.Equals(node.FilePath, selectedPath, StringComparison.OrdinalIgnoreCase));
                if (selectedIndex < 0)
                {
                    viewer.ScrollToVerticalOffset(verticalOffset);
                    return;
                }

                // TreeView uses logical item scrolling. Keep the selected session
                // around the middle of the viewport so its context remains visible.
                var centeredOffset = Math.Max(0, selectedIndex - Math.Max(2, viewer.ViewportHeight / 2d));
                viewer.ScrollToVerticalOffset(centeredOffset);
            }), DispatcherPriority.Loaded);
        }

        private static IEnumerable<SessionNode> FlattenVisibleNodes(IEnumerable<SessionNode> nodes)
        {
            if (nodes == null) yield break;
            foreach (var node in nodes)
            {
                yield return node;
                if (!node.IsFolder || !node.IsExpanded) continue;
                foreach (var child in FlattenVisibleNodes(node.Children)) yield return child;
            }
        }

        private static bool ExpandAncestorsToPath(IEnumerable<SessionNode> nodes, string selectedPath)
        {
            if (nodes == null || string.IsNullOrWhiteSpace(selectedPath)) return false;
            foreach (var node in nodes)
            {
                if (string.Equals(node.FilePath, selectedPath, StringComparison.OrdinalIgnoreCase)) return true;
                if (!ExpandAncestorsToPath(node.Children, selectedPath)) continue;
                if (node.IsFolder) node.IsExpanded = true;
                return true;
            }
            return false;
        }

        private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) return null;
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            {
                var child = VisualTreeHelper.GetChild(parent, index);
                if (child is T match) return match;
                var descendant = FindVisualChild<T>(child);
                if (descendant != null) return descendant;
            }
            return null;
        }

        private static int LimitSearchAutoExpansion(IEnumerable<SessionNode> nodes, int maximumVisibleSessions)
        {
            var total = 0;
            foreach (var node in nodes ?? Enumerable.Empty<SessionNode>())
            {
                if (!node.IsFolder)
                {
                    total++;
                    continue;
                }

                var childSessions = LimitSearchAutoExpansion(node.Children, maximumVisibleSessions);
                var overBudget = childSessions > maximumVisibleSessions;
                node.IsExpanded = !overBudget;
                if (overBudget)
                    CollapseSearchDescendants(node.Children);
                total += childSessions;
            }
            return total;
        }

        private static void CollapseSearchDescendants(IEnumerable<SessionNode> nodes)
        {
            foreach (var node in nodes ?? Enumerable.Empty<SessionNode>())
            {
                if (!node.IsFolder) continue;
                node.IsExpanded = false;
                CollapseSearchDescendants(node.Children);
            }
        }

        private void RestoreMultiSelection(IEnumerable<SessionNode> nodes, IEnumerable<string> paths)
        {
            var byPath = FlattenNodes(nodes).Where(node => !string.IsNullOrWhiteSpace(node.FilePath) && !node.IsFavoriteLink)
                .GroupBy(node => node.FilePath, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            foreach (var path in paths) if (byPath.TryGetValue(path, out var node)) SetMultiSelected(node, true);
            if (selected == null && selectedNodes.Count > 0) selected = selectedNodes.First();
        }

        private static int CountSessions(IEnumerable<SessionNode> nodes) => nodes.Sum(n => n.IsFavoriteContainer || n.IsFavoriteLink ? 0 : n.IsFolder ? CountSessions(n.Children) : 1);

        private void AddFavoritesFolder(List<SessionNode> nodes)
        {
            if (nodes == null) return;
            var favorites = FavoriteSessionRepository.LoadLayout(repository.SessionRoot);
            var originals = FlattenNodes(nodes).Where(node => !node.IsFavoriteLink && !string.IsNullOrWhiteSpace(node.FilePath))
                .GroupBy(node => node.FilePath, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            var root = new SessionNode { Name = LocalizationService.Text("Favorites"), FilePath = "favorite://root", IsFolder = true, IsFavoriteFolder = true, IsExpanded = true };
            var folderNodes = favorites.Folders.ToDictionary(folder => folder.Id, folder => new SessionNode
            {
                Name = folder.Name,
                FilePath = "favorite://folder/" + folder.Id,
                IsFolder = true,
                IsFavoriteSubfolder = true,
                FavoriteFolderId = folder.Id,
                FavoriteParentFolderId = folder.ParentId
            }, StringComparer.OrdinalIgnoreCase);
            foreach (var folder in favorites.Folders)
            {
                var node = folderNodes[folder.Id];
                if (!string.IsNullOrWhiteSpace(folder.ParentId) && folderNodes.TryGetValue(folder.ParentId, out var parent)) parent.Children.Add(node);
                else root.Children.Add(node);
            }
            foreach (var favorite in favorites.Sessions)
                if (originals.TryGetValue(favorite.Path, out var source))
                {
                    var link = CloneFavoriteLink(source);
                    link.FavoriteFolderId = favorite.FolderId;
                    if (!string.IsNullOrWhiteSpace(favorite.FolderId) && folderNodes.TryGetValue(favorite.FolderId, out var parent)) parent.Children.Add(link);
                    else root.Children.Add(link);
                }
            root.RecalculateFolderStatistics();
            nodes.Insert(0, root);
        }

        private static SessionNode CloneFavoriteLink(SessionNode source)
        {
            var clone = new SessionNode
            {
                Name = source.Name, FilePath = source.FilePath, Host = source.Host, Port = source.Port, HttpsPort = source.HttpsPort, WebProtocol = source.WebProtocol,
                Protocol = source.Protocol, ProfileId = source.ProfileId, SnmpProfileId = source.SnmpProfileId,
                DiscoverySshProfileId = source.DiscoverySshProfileId, SwitchType = source.SwitchType,
                SoftwareVersion = source.SoftwareVersion, SysUptime = source.SysUptime, SysLocation = source.SysLocation,
                ContainingWindow = source.ContainingWindow, DeviceIcon = source.DeviceIcon, IsFolder = source.IsFolder,
                IsExpanded = source.IsExpanded, IsFavoriteLink = true
            }.WithResolvedRelay(source.ResolvedRelay);
            foreach (var child in source.Children) clone.Children.Add(CloneFavoriteLink(child));
            return clone;
        }

        private void UpdateInventorySummary(IEnumerable<SessionNode> nodes)
        {
            var sessions = FlattenNodes(nodes).Where(node => !node.IsFolder && !node.IsFavoriteLink).ToList();
            DeviceTypeSummary.ItemsSource = CreateInventoryRows(sessions, node => DeviceModelNormalizer.Canonicalize(node.SwitchType));
            SoftwareVersionSummary.ItemsSource = CreateInventoryRows(sessions, node => node.SoftwareVersion);
        }

        private void UpdateSessionOverview(IEnumerable<SessionNode> nodes)
        {
            var sessions = FlattenNodes(nodes).Where(node => !node.IsFolder && !node.IsFavoriteLink).ToList();
            SessionProtocolSummary.Text = sessions.Count == 0 ? "—" : string.Join("  •  ", sessions
                .GroupBy(node => node.ProtocolName, StringComparer.CurrentCultureIgnoreCase)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase)
                .Select(group => group.Key + " " + group.Count().ToString("N0", CultureInfo.CurrentCulture)));
            SessionMetadataSummary.Text = LocalizationService.Format("SessionMetadataSummary",
                sessions.Count(node => !string.IsNullOrWhiteSpace(node.SwitchType)),
                sessions.Count(node => !string.IsNullOrWhiteSpace(node.SoftwareVersion)),
                sessions.Count(node => !string.IsNullOrWhiteSpace(node.SysLocation)));
        }

        private static List<InventorySummaryRow> CreateInventoryRows(IEnumerable<SessionNode> sessions, Func<SessionNode, string> valueSelector) => sessions
            .GroupBy(node => string.IsNullOrWhiteSpace(valueSelector(node)) ? "Not specified" : valueSelector(node).Trim(), StringComparer.CurrentCultureIgnoreCase)
            .Select(group => new InventorySummaryRow { Label = group.Key, Count = group.Count() })
            .OrderBy(row => row.Label, StringComparer.CurrentCultureIgnoreCase).ToList();

        private sealed class InventorySummaryRow
        {
            public string Label { get; set; }
            public int Count { get; set; }
        }

        private static string DeviceCountText(int count)
        {
            switch (LocalizationService.Language)
            {
                case "de": return count + (count == 1 ? " Gerät" : " Geräte");
                case "fr": return count + (count == 1 ? " appareil" : " appareils");
                case "es": return count + (count == 1 ? " dispositivo" : " dispositivos");
                default: return count + (count == 1 ? " device" : " devices");
            }
        }

        private static string BooleanDeviceCountText(int primaryCount, int combinedCount)
        {
            var percentage = primaryCount == 0 ? 0 : (int)Math.Round(combinedCount * 100d / primaryCount, MidpointRounding.AwayFromZero);
            return primaryCount + " | " + DeviceCountText(combinedCount) + " = " + percentage + "%";
        }

        private static void CollectExpanded(IEnumerable<SessionNode> nodes, ISet<string> paths)
        {
            if (nodes == null) return;
            foreach (var node in nodes) { if (node.IsExpanded && !string.IsNullOrWhiteSpace(node.FilePath)) paths.Add(node.FilePath); CollectExpanded(node.Children, paths); }
        }

        private void RestoreTreeState(IEnumerable<SessionNode> nodes, ISet<string> expandedPaths, string selectedPath, bool restoreExpansion)
        {
            foreach (var node in nodes)
            {
                if (restoreExpansion && expandedPaths.Contains(node.FilePath)) node.IsExpanded = true;
                if (!string.IsNullOrWhiteSpace(selectedPath) && string.Equals(node.FilePath, selectedPath, StringComparison.OrdinalIgnoreCase)) { node.IsSelected = true; selected = node; }
                RestoreTreeState(node.Children, expandedPaths, selectedPath, restoreExpansion);
            }
        }

        private void NodeCard_LeftClick(object sender, MouseButtonEventArgs e)
        {
            var node = (sender as FrameworkElement)?.DataContext as SessionNode; if (node == null) return;
            if (e.ClickCount == 1) { dragStart = e.GetPosition(SessionTree); dragNode = node; }
            var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (shift && selectionAnchor != null)
            {
                var all = FlattenNodes(SessionTree.ItemsSource as IEnumerable<SessionNode>).ToList(); var first = all.IndexOf(selectionAnchor); var last = all.IndexOf(node);
                if (!control) ClearSelected(SessionTree.ItemsSource as IEnumerable<SessionNode>);
                if (first >= 0 && last >= 0) for (var index = Math.Min(first, last); index <= Math.Max(first, last); index++) SetMultiSelected(all[index], true);
            }
            else if (control) SetMultiSelected(node, !node.IsMultiSelected);
            // Keep an existing multi-selection while the user starts dragging one
            // of its members. Clearing it on mouse-down meant that a multi-folder
            // drag could only ever move the folder under the pointer.
            else if (!(node.IsMultiSelected && selectedNodes.Count > 1))
            {
                ClearSelected(SessionTree.ItemsSource as IEnumerable<SessionNode>);
                SetMultiSelected(node, true);
            }
            selectionAnchor = node; selected = node.IsMultiSelected ? node : selectedNodes.LastOrDefault(); DisplaySelection();
            RememberSearchSelection(selected);
            if (e.ClickCount == 2) ExecuteDoubleClickAction(node);
            e.Handled = true;
        }

        private void SessionTree_BackgroundClick(object sender, MouseButtonEventArgs e)
        {
            DependencyObject current = e.OriginalSource as DependencyObject;
            while (current != null && current != SessionTree)
            {
                if (current is TreeViewItem || current is ScrollBar) return;
                current = VisualTreeHelper.GetParent(current);
            }
            if (current != SessionTree) return;
            ClearSelected(SessionTree.ItemsSource as IEnumerable<SessionNode>);
            selected = null;
            selectionAnchor = null;
            if (searchSelectionActive) selectedPathDuringSearch = null;
            DisplaySelection();
        }

        private void NodeCard_MouseMove(object sender, MouseEventArgs e)
        {
            if (dragInProgress || dragNode == null || e.LeftButton != MouseButtonState.Pressed) return;
            var position = e.GetPosition(SessionTree);
            if (Math.Abs(position.X - dragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(position.Y - dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            dragInProgress = true;
            try { DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(typeof(SessionNode), dragNode), DragDropEffects.Move); }
            finally { ClearDragIndicator(); dragInProgress = false; dragNode = null; }
        }

        private void NodeCard_ToolTipOpening(object sender, ToolTipEventArgs e)
        {
            var card = sender as FrameworkElement;
            var tooltip = card?.ToolTip as ToolTip;
            if (tooltip == null) return;
            tooltip.PlacementTarget = card;
            tooltip.Placement = PlacementMode.Custom;
            var mousePosition = Mouse.GetPosition(card);
            tooltip.CustomPopupPlacementCallback = (popupSize, targetSize, offset) => new[]
            {
                new CustomPopupPlacement(new Point(mousePosition.X + 35, mousePosition.Y + 10), PopupPrimaryAxis.None)
            };
        }

        private void NodeCard_DragOver(object sender, DragEventArgs e)
        {
            var source = e.Data.GetData(typeof(SessionNode)) as SessionNode;
            var sources = DragSources(source);
            var targetElement = sender as FrameworkElement;
            var target = targetElement?.DataContext as SessionNode;
            var reorder = sources.Count == 1 && IsReorderDrop(source, target, targetElement, e);
            e.Effects = reorder
                ? DragDropEffects.Move
                : sources.Count == 1 && CanDropIntoFavorite(source, target)
                ? source.IsFavoriteLink || source.IsFavoriteSubfolder ? DragDropEffects.Move : DragDropEffects.Copy
                : sources.Count > 0 && sources.All(item => CanMove(item, target)) ? DragDropEffects.Move : DragDropEffects.None;
            UpdateDragIndicator(targetElement as Border, target, reorder, e.Effects != DragDropEffects.None, e);
            e.Handled = true;
        }

        private void NodeCard_DragLeave(object sender, DragEventArgs e)
        {
            if (ReferenceEquals(sender, dragIndicatorTarget)) ClearDragIndicator();
        }

        private void NodeCard_Drop(object sender, DragEventArgs e)
        {
            var source = e.Data.GetData(typeof(SessionNode)) as SessionNode;
            var sources = DragSources(source);
            var targetElement = sender as FrameworkElement;
            var target = targetElement?.DataContext as SessionNode;
            e.Handled = true;
            ClearDragIndicator();
            if (sources.Count == 1 && IsReorderDrop(source, target, targetElement, e))
            {
                ReorderNode(source, target, targetElement != null && e.GetPosition(targetElement).Y >= targetElement.ActualHeight / 2);
                return;
            }
            if (sources.Count == 1 && CanDropIntoFavorite(source, target))
            {
                DropIntoFavorite(source, target);
                return;
            }
            if (sources.Count == 0 || sources.Any(item => !CanMove(item, target))) return;
            MoveNodes(sources, target);
        }

        private List<SessionNode> DragSources(SessionNode source)
        {
            if (source == null) return new List<SessionNode>();
            var candidates = source.IsMultiSelected && selectedNodes.Count > 1
                ? selectionOrder.Where(node => node != null && selectedNodes.Contains(node)).Distinct().ToList()
                : new List<SessionNode> { source };
            // Moving a selected parent already includes its selected descendants.
            // Removing them avoids duplicate destination checks and move attempts.
            return candidates
                .Where(node => !candidates.Any(parent => parent != node && parent.IsFolder && IsInside(node.FilePath, parent.FilePath)))
                .ToList();
        }

        private bool CanReorder(SessionNode source, SessionNode target)
        {
            if (!string.Equals(sessionTreeSortMode, "Manual", StringComparison.OrdinalIgnoreCase) ||
                !string.IsNullOrWhiteSpace(SearchBox?.Text) || source == null || target == null ||
                ReferenceEquals(source, target) || source.IsFavoriteContainer || target.IsFavoriteContainer ||
                string.IsNullOrWhiteSpace(source.FilePath) || string.IsNullOrWhiteSpace(target.FilePath)) return false;
            return string.Equals(Path.GetDirectoryName(source.FilePath), Path.GetDirectoryName(target.FilePath), StringComparison.OrdinalIgnoreCase);
        }

        private bool IsReorderDrop(SessionNode source, SessionNode target, FrameworkElement targetElement, DragEventArgs e)
        {
            if (!CanReorder(source, target) || targetElement == null) return false;
            // The center of a folder remains the established "move into folder"
            // target. Its upper and lower edges reorder the folder among siblings.
            if (!target.IsFolder) return true;
            var y = e.GetPosition(targetElement).Y;
            return y <= targetElement.ActualHeight * 0.25 || y >= targetElement.ActualHeight * 0.75;
        }

        private void UpdateDragIndicator(Border targetElement, SessionNode target, bool reorder, bool validDrop, DragEventArgs e)
        {
            ClearDragIndicator();
            if (targetElement == null || !validDrop) return;
            dragIndicatorTarget = targetElement;
            dragIndicatorTarget.BorderBrush = TryFindResource("AccentBrush") as Brush ?? Brushes.MediumPurple;
            if (reorder)
            {
                var insertAfter = e.GetPosition(targetElement).Y >= targetElement.ActualHeight / 2;
                dragIndicatorTarget.BorderThickness = insertAfter
                    ? new Thickness(0, 0, 0, 2)
                    : new Thickness(0, 2, 0, 0);
                dragIndicatorTarget.CornerRadius = new CornerRadius(0);
            }
            else if (target?.IsFolder == true)
            {
                dragIndicatorTarget.BorderThickness = new Thickness(2);
                dragIndicatorTarget.CornerRadius = new CornerRadius(7);
            }
        }

        private void ClearDragIndicator()
        {
            if (dragIndicatorTarget == null) return;
            dragIndicatorTarget.BorderThickness = new Thickness(0);
            dragIndicatorTarget.BorderBrush = Brushes.Transparent;
            dragIndicatorTarget.CornerRadius = new CornerRadius(7);
            dragIndicatorTarget = null;
        }

        private void ReorderNode(SessionNode source, SessionNode target, bool insertAfter)
        {
            var siblings = FindSiblingCollection(unfilteredSessionNodes, source);
            if (siblings == null || !siblings.Contains(target)) return;
            var oldIndex = siblings.IndexOf(source);
            var targetIndex = siblings.IndexOf(target);
            if (oldIndex < 0 || targetIndex < 0) return;
            siblings.RemoveAt(oldIndex);
            targetIndex = siblings.IndexOf(target) + (insertAfter ? 1 : 0);
            siblings.Insert(Math.Max(0, Math.Min(targetIndex, siblings.Count)), source);
            SessionTreeOrderRepository.Save(Path.GetDirectoryName(source.FilePath), siblings);
            LoadSessions(SearchBox.Text);
            StatusText.Text = "Manual session order saved.";
        }

        private static IList<SessionNode> FindSiblingCollection(IList<SessionNode> nodes, SessionNode wanted)
        {
            if (nodes == null || wanted == null) return null;
            if (nodes.Any(node => string.Equals(node?.FilePath, wanted.FilePath, StringComparison.OrdinalIgnoreCase))) return nodes;
            foreach (var folder in nodes.Where(node => node != null && node.IsFolder))
            {
                var result = FindSiblingCollection(folder.Children, wanted);
                if (result != null) return result;
            }
            return null;
        }

        private static bool CanDropIntoFavorite(SessionNode source, SessionNode target)
        {
            if (source == null || target == null || !target.IsFavoriteContainer) return false;
            if (source.IsFavoriteFolder) return false;
            if (source.IsFavoriteSubfolder)
                return !string.Equals(source.FavoriteFolderId, target.FavoriteFolderId, StringComparison.OrdinalIgnoreCase);
            return !string.IsNullOrWhiteSpace(source.FilePath) && (File.Exists(source.FilePath) || Directory.Exists(source.FilePath));
        }

        private void DropIntoFavorite(SessionNode source, SessionNode target)
        {
            try
            {
                var targetFolderId = target.IsFavoriteSubfolder ? target.FavoriteFolderId : null;
                if (source.IsFavoriteSubfolder)
                {
                    if (!FavoriteSessionRepository.MoveFolder(repository.SessionRoot, source.FavoriteFolderId, targetFolderId)) return;
                    StatusText.Text = "Favorite folder moved.";
                }
                else
                {
                    FavoriteSessionRepository.Move(repository.SessionRoot, source.FilePath, targetFolderId);
                    StatusText.Text = source.IsFavoriteLink ? "Favorite moved." : "Added to favorites.";
                }
                target.IsExpanded = true;
                LoadSessions(SearchBox.Text);
            }
            catch (Exception ex)
            {
                ModernMessageWindow.ShowMessage(this, "Favorites", ex.Message, ModernMessageKind.Error);
            }
        }

        private static bool CanMove(SessionNode source, SessionNode target)
        {
            if (source == null || target == null || source.IsFavoriteLink || source.IsFavoriteFolder || target.IsFavoriteFolder || !target.IsFolder || string.IsNullOrWhiteSpace(source.FilePath) || string.IsNullOrWhiteSpace(target.FilePath)) return false;
            try
            {
                var sourcePath = Path.GetFullPath(source.FilePath).TrimEnd(Path.DirectorySeparatorChar);
                var targetPath = Path.GetFullPath(target.FilePath).TrimEnd(Path.DirectorySeparatorChar);
                if (sourcePath.Equals(targetPath, StringComparison.OrdinalIgnoreCase)) return false;
                if (source.IsFolder && targetPath.StartsWith(sourcePath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return false;
                return !string.Equals(Path.GetDirectoryName(sourcePath), targetPath, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private void MoveNodes(IReadOnlyList<SessionNode> sources, SessionNode target)
        {
            if (sources == null || sources.Count == 0 || target == null) return;
            if (sources.Count == 1)
            {
                MoveNode(sources[0], target);
                return;
            }

            foreach (var source in sources)
            {
                var destination = Path.Combine(target.FilePath, Path.GetFileName(Path.GetFullPath(source.FilePath)));
                if (File.Exists(destination) || Directory.Exists(destination))
                {
                    ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Move item"), LocalizationService.Format("MoveTargetExists", destination), ModernMessageKind.Warning);
                    return;
                }
            }

            var message = LocalizationService.Language == "de"
                ? $"{sources.Count} ausgewählte Elemente nach '{target.Name}' verschieben?"
                : LocalizationService.Language == "fr"
                    ? $"Déplacer les {sources.Count} éléments sélectionnés vers « {target.Name} » ?"
                    : LocalizationService.Language == "es"
                        ? $"¿Mover {sources.Count} elementos seleccionados a «{target.Name}»?"
                        : $"Move {sources.Count} selected items to '{target.Name}'?";
            if (!ModernMessageWindow.Confirm(this, LocalizationService.Text("Move item"), message, LocalizationService.Text("Move"), ModernMessageKind.Question)) return;

            var moved = 0;
            foreach (var source in sources)
                if (MoveNode(source, target, false, false)) moved++;
            target.IsExpanded = true;
            target.Notify(nameof(SessionNode.IsExpanded));
            LoadSessions(SearchBox.Text);
            StatusText.Text = LocalizationService.Language == "de"
                ? $"{moved} Elemente wurden nach '{target.Name}' verschoben."
                : $"{moved} items moved to '{target.Name}'.";
        }

        private bool MoveNode(SessionNode source, SessionNode target, bool askForConfirmation = true, bool reloadSessions = true)
        {
            var oldPath = Path.GetFullPath(source.FilePath);
            var destination = Path.Combine(target.FilePath, Path.GetFileName(oldPath));
            if (File.Exists(destination) || Directory.Exists(destination))
            {
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Move item"), LocalizationService.Format("MoveTargetExists", destination), ModernMessageKind.Warning); return false;
            }
            var contained = source.IsFolder ? CountSessions(new[] { source }) : 1;
            var root = repository.SessionRoot;
            List<XiqProfile> xiqProfiles = null;
            XiqProfile linkedProfile = null;
            string oldXiqProfilePath = null;
            List<FabricNavigatorProfile> fabricProfiles = null;
            FabricNavigatorProfile fabricLinkedProfile = null;
            string oldFabricProfilePath = null;
            if (source.IsFolder)
            {
                try
                {
                    xiqProfiles = XiqProfileRepository.Load();
                    linkedProfile = xiqProfiles.FirstOrDefault(profile => Path.GetFullPath(XiqProfilePath.Resolve(root, profile.Path)).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Equals(oldPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase));
                    oldXiqProfilePath = linkedProfile?.Path;
                    fabricProfiles = FabricNavigatorProfileRepository.Load();
                    fabricLinkedProfile = fabricProfiles.FirstOrDefault(profile => Path.GetFullPath(XiqProfilePath.Resolve(root, profile.Path)).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Equals(oldPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase));
                    oldFabricProfilePath = fabricLinkedProfile?.Path;
                }
                catch (Exception ex) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Move item"), LocalizationService.Format("XiqProfilesReadFailed", ex.Message), ModernMessageKind.Error); return false; }
            }
            var message = LocalizationService.Format("MoveConfirmation", source.Name, source.IsFolder ? LocalizationService.Text("Folder") : LocalizationService.Text("Session"), RelativePath(oldPath, root), RelativePath(destination, root), contained);
            if (askForConfirmation && !ModernMessageWindow.Confirm(this, LocalizationService.Text("Move item"), message, LocalizationService.Text("Move"), ModernMessageKind.Question)) return false;
            var moved = false;
            try
            {
                if (source.IsFolder) Directory.Move(oldPath, destination); else File.Move(oldPath, destination);
                moved = true;
                if (linkedProfile != null)
                {
                    linkedProfile.Path = XiqProfilePath.Relative(root, destination);
                    XiqProfileRepository.Save(xiqProfiles);
                }
                if (fabricLinkedProfile != null) { fabricLinkedProfile.Path = XiqProfilePath.Relative(root, destination); FabricNavigatorProfileRepository.Save(fabricProfiles); }
                RemapNodePaths(source, oldPath, destination); target.IsExpanded = true; target.Notify(nameof(SessionNode.IsExpanded));
                if (reloadSessions) LoadSessions(SearchBox.Text);
                if (reloadSessions) StatusText.Text = LocalizationService.Format("MoveCompleted", source.Name, RelativePath(destination, root));
                return true;
            }
            catch (Exception ex)
            {
                var rolledBack = false;
                if (moved && Directory.Exists(destination) && !Directory.Exists(oldPath))
                    try { Directory.Move(destination, oldPath); rolledBack = true; } catch { }
                if (rolledBack)
                    try { if(linkedProfile!=null){linkedProfile.Path=oldXiqProfilePath;XiqProfileRepository.Save(xiqProfiles);}if(fabricLinkedProfile!=null){fabricLinkedProfile.Path=oldFabricProfilePath;FabricNavigatorProfileRepository.Save(fabricProfiles);} } catch { }
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Move item"), LocalizationService.Format("MoveFailed", ex.Message), ModernMessageKind.Error);
                if (reloadSessions) LoadSessions(SearchBox.Text);
                return false;
            }
        }

        private static void RemapNodePaths(SessionNode node, string oldRoot, string newRoot)
        {
            if (!string.IsNullOrWhiteSpace(node.FilePath) && node.FilePath.StartsWith(oldRoot, StringComparison.OrdinalIgnoreCase)) node.FilePath = newRoot + node.FilePath.Substring(oldRoot.Length);
            foreach (var child in node.Children) RemapNodePaths(child, oldRoot, newRoot);
        }

        private static string RelativePath(string path, string root)
        {
            try { return Path.GetRelativePath(root, path); } catch { return path; }
        }

        private void ExecuteDoubleClickAction(SessionNode node)
        {
            if (node == null) return;
            if (node.IsFolder)
            {
                node.IsExpanded = !node.IsExpanded;
                node.Notify(nameof(SessionNode.IsExpanded));
                return;
            }
            var doubleClickAction = AppSettings.Load().DoubleClickAction;
            if (string.Equals(doubleClickAction, "Connect", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(doubleClickAction, "Launch", StringComparison.OrdinalIgnoreCase))
            {
                LaunchSelected(null);
                return;
            }

            EditNode(node);
        }

        private void NodeCard_RightClick(object sender, MouseButtonEventArgs e)
        {
            var card = sender as FrameworkElement;
            var node = card?.DataContext as SessionNode;
            if (node == null) return;
            if (!string.IsNullOrWhiteSpace(SearchBox.Text) && node.IsSearchMatch && !node.IsMultiSelected)
            {
                var matches = FlattenNodes(SessionTree.ItemsSource as IEnumerable<SessionNode>).Where(item => item.IsSearchMatch).ToList();
                ClearSelected(SessionTree.ItemsSource as IEnumerable<SessionNode>);
                foreach (var match in matches) SetMultiSelected(match, true);
            }
            else if (!node.IsMultiSelected) { ClearSelected(SessionTree.ItemsSource as IEnumerable<SessionNode>); SetMultiSelected(node, true); }
            selected = node; selectionAnchor = node; DisplaySelection();
            RememberSearchSelection(node);
            OpenContextMenuRightOfMouse(card?.ContextMenu, card);
            e.Handled = true;
        }

        private void ClearSelected(IEnumerable<SessionNode> nodes)
        {
            // Only the tracked selection can be selected. The previous recursive
            // walk touched all folders and sessions for every click.
            var tracked = selectionOrder.ToList();
            if (selected != null && !tracked.Contains(selected)) tracked.Add(selected);
            foreach (var node in tracked)
            {
                if (node.IsSelected) { node.IsSelected = false; node.Notify(nameof(SessionNode.IsSelected)); }
                if (node.IsMultiSelected) { node.IsMultiSelected = false; node.Notify(nameof(SessionNode.IsMultiSelected)); }
            }
            selectedNodes.Clear(); selectionOrder.Clear();
        }
        private void SetMultiSelected(SessionNode node, bool value) { node.IsMultiSelected = value; node.Notify(nameof(SessionNode.IsMultiSelected)); if (value) { if (selectedNodes.Add(node)) selectionOrder.Add(node); } else { selectedNodes.Remove(node); selectionOrder.Remove(node); } }
        private static IEnumerable<SessionNode> FlattenNodes(IEnumerable<SessionNode> nodes) { if (nodes == null) yield break; foreach (var node in nodes) { yield return node; foreach (var child in FlattenNodes(node.Children)) yield return child; } }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (searchTimer == null) return;
            var query = (SearchBox.Text ?? "").Trim();
            ClearSearchButton.Visibility = query.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            searchTimer.Stop();
            searchCancellation?.Cancel();

            // A one-character query commonly matches almost the entire inventory.
            // Keep the current full tree in that case and only begin filtering once
            // the query is selective enough. When shortening an active query to one
            // character, restore the cached unfiltered tree after the same debounce.
            if (query.Length >= 2 || query.Length == 0 || searchSelectionActive)
                searchTimer.Start();
        }

        private void SummaryGrid_RightClick(object sender, MouseButtonEventArgs e)
        {
            var grid = sender as DataGrid;
            var row = ItemsControl.ContainerFromElement(grid, e.OriginalSource as DependencyObject) as DataGridRow;
            if (row?.Item is not InventorySummaryRow) { e.Handled = true; return; }
            grid.SelectedItem = row.Item;
        }

        private InventorySummaryRow SummarySearchRow(object sender)
        {
            var menu = ItemsControl.ItemsControlFromItemContainer(sender as MenuItem) as ContextMenu;
            return (menu?.PlacementTarget as DataGrid)?.SelectedItem as InventorySummaryRow;
        }

        private void ApplySummarySearch(object sender, string operation)
        {
            var row = SummarySearchRow(sender);
            if (row == null || string.Equals(row.Label, "Not specified", StringComparison.OrdinalIgnoreCase)) return;
            var current = SearchBox.Text?.Trim();
            SearchBox.Text = operation == "replace" || string.IsNullOrWhiteSpace(current) ? row.Label : current + (operation == "and" ? " && " : " || ") + row.Label;
            SearchBox.CaretIndex = SearchBox.Text.Length;
            SearchBox.Focus();
        }

        private void SummarySearchReplace_Click(object sender, RoutedEventArgs e) => ApplySummarySearch(sender, "replace");
        private void SummarySearchAnd_Click(object sender, RoutedEventArgs e) => ApplySummarySearch(sender, "and");
        private void SummarySearchOr_Click(object sender, RoutedEventArgs e) => ApplySummarySearch(sender, "or");

        private async void ClearSearch_Click(object sender, RoutedEventArgs e)
        {
            searchTimer.Stop();
            SearchBox.Clear();
            searchTimer.Stop();
            // Restore the already loaded tree instead of synchronously reading
            // thousands of session files again on the UI thread.
            await LoadSessionsForSearchAsync("");
            SearchBox.Focus();
        }

        private void SessionTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (applyingSessionTree) return;
            var node = e.NewValue as SessionNode; if (node != null && !node.IsMultiSelected) { ClearSelected(SessionTree.ItemsSource as IEnumerable<SessionNode>); SetMultiSelected(node, true); selected = node; selectionAnchor = node; }
            RememberSearchSelection(node);
            DisplaySelection();
        }

        private void SessionTreeItem_Expanded(object sender, RoutedEventArgs e)
        {
            if (applyingSessionTree || e.OriginalSource is not TreeViewItem item || item.DataContext is not SessionNode node || !node.IsFolder) return;

            // Follow an unambiguous folder chain. Sessions in a folder do not
            // prevent expansion; only the number of direct subfolders matters.
            var current = node;
            while (true)
            {
                var subfolders = current.Children.Where(child => child?.IsFolder == true).Take(2).ToList();
                if (subfolders.Count != 1) break;
                current = subfolders[0];
                if (!current.IsExpanded)
                {
                    current.IsExpanded = true;
                    current.Notify(nameof(SessionNode.IsExpanded));
                }
            }
        }

        private void RememberSearchSelection(SessionNode node)
        {
            if (!searchSelectionActive || string.IsNullOrWhiteSpace(SearchBox.Text) || string.IsNullOrWhiteSpace(node?.FilePath)) return;
            selectedPathDuringSearch = node.FilePath;
        }

        private void DisplaySelection()
        {
            ConnectButton.IsEnabled = selectedNodes.Any(node => !node.IsFolder) || (selected != null && !selected.IsFolder);
            CopySessionNameButton.Visibility = Visibility.Collapsed;
            var searchSessions = string.IsNullOrWhiteSpace(SearchBox.Text)
                ? new List<SessionNode>()
                : FlattenNodes(SessionTree.ItemsSource as IEnumerable<SessionNode> ?? Enumerable.Empty<SessionNode>())
                    .Where(node => node != null && !node.IsFolder && node.IsSearchMatch)
                    .OrderBy(node => node.Name, NaturalStringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            var showSearchResults = searchSessions.Count > 0;
            if (selectedNodes.Count > 1 || showSearchResults)
            {
                var sessions = selectionOrder.Where(node => node != null && !node.IsFolder && selectedNodes.Contains(node)).ToList();
                var folderCount = selectedNodes.Count(node => node.IsFolder);
                HeroTitle.Text = LocalizationService.Format("ItemsSelected", selectedNodes.Count);
                HeroSubtitle.Text = LocalizationService.Format("SessionsAndFolders", sessions.Count, folderCount);
                MultiSessionCount.Text = sessions.Count.ToString();
                MultiFolderCount.Text = folderCount.ToString();
                MultiProtocolSummary.Text = SelectionSummary(sessions, node => node.ProtocolName);
                MultiDeviceTypeSummary.Text = SelectionSummary(sessions, node => DeviceModelNormalizer.Canonicalize(node.SwitchType));
                MultiRefreshDeviceInfoButton.Visibility = sessions.Count > 0 && sessions.All(node => !string.IsNullOrWhiteSpace(node.SnmpProfileId)) ? Visibility.Visible : Visibility.Collapsed;
                var hasFabricTransferTarget = sessions.Any(SupportsFabricEngineFileTransfer);
                MultiUploadButton.Visibility = hasFabricTransferTarget ? Visibility.Visible : Visibility.Collapsed;
                MultiDownloadButton.Visibility = hasFabricTransferTarget ? Visibility.Visible : Visibility.Collapsed;
                MultiSaveRebootButton.Visibility = sessions.Any(SupportsFabricEngineCli) ? Visibility.Visible : Visibility.Collapsed;
                MultiSelectionSessions.ItemsSource = showSearchResults
                    ? searchSessions
                    : sessions.OrderBy(node => node.Name, NaturalStringComparer.CurrentCultureIgnoreCase).ToList();
                UpdateMultiSelectionSelectAllState();
                MultiSelectionPanel.Visibility = Visibility.Visible;
                FolderPanel.Visibility = Visibility.Collapsed; OverviewCards.Visibility = Visibility.Collapsed; DefaultActions.Visibility = Visibility.Collapsed; DeviceCard.Visibility = Visibility.Collapsed; InventorySummary.Visibility = Visibility.Collapsed;
                return;
            }
            MultiSelectionPanel.Visibility = Visibility.Collapsed;
            if (selected == null) { HeroTitle.Text = LocalizationService.Text("Infrastructure Inventory"); HeroSubtitle.Text = LocalizationService.Text("Choose a session to inspect its device data."); FolderPanel.Visibility = Visibility.Collapsed; OverviewCards.Visibility = Visibility.Visible; OverviewCards.Columns = 2; SessionsCard.Visibility = Visibility.Visible; FoldersCard.Visibility = Visibility.Visible; TypeCard.Visibility = Visibility.Collapsed; ProtocolCard.Visibility = Visibility.Collapsed; DefaultActions.Visibility = Visibility.Visible; DeviceCard.Visibility = Visibility.Collapsed; InventorySummary.Visibility = Visibility.Visible; var allNodes = SessionTree.ItemsSource as IEnumerable<SessionNode> ?? Enumerable.Empty<SessionNode>(); SessionCount.Text = CountSessions(allNodes).ToString(); FolderCount.Text = FlattenNodes(allNodes).Count(node => node.IsFolder && !node.IsFavoriteContainer).ToString(); UpdateSessionOverview(allNodes); return; }
            if (selected.IsFolder)
            {
                // Search results contain cloned folder nodes. Resolve those from
                // the in-memory source tree instead of loading every session file
                // again while the user is typing or clearing the search.
                var sourceFolder = string.IsNullOrWhiteSpace(SearchBox.Text) ? selected : FindNode(unfilteredSessionNodes, selected.FilePath) ?? selected;
                var sessions = FlattenSessions(sourceFolder).ToList();
                var subfolders = CountFolders(sourceFolder);
                HeroTitle.Text = selected.Name;
                HeroSubtitle.Text = LocalizationService.Format("FolderContentsSummary", sessions.Count, subfolders);
                FolderXiqStatusText.Text = selected.FolderSyncStatus;
                FolderXiqStatusBadge.Visibility = selected.HasSyncRoot ? Visibility.Visible : Visibility.Collapsed;
                FolderActions.DataContext = selected;
                FolderResyncButton.Visibility = ResolveExactXiqProfile(selected) != null ? Visibility.Visible : Visibility.Collapsed;
                FolderFabricResyncButton.Visibility = ResolveExactFabricNavigatorProfile(selected) != null ? Visibility.Visible : Visibility.Collapsed;
                FolderXiqStatusText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                FolderNewSessionButton.Visibility = selected.IsFavoriteContainer ? Visibility.Collapsed : Visibility.Visible;
                FolderNewFolderButton.Visibility = Visibility.Visible;
                FolderEditButton.Visibility = selected.IsFavoriteFolder ? Visibility.Collapsed : Visibility.Visible;
                FolderDeleteButton.Visibility = selected.IsFavoriteFolder ? Visibility.Collapsed : Visibility.Visible;
                SessionCount.Text = sessions.Count.ToString();
                FolderSessions.ItemsSource = sessions.Select(node => new FolderSessionRow { Node = node, Name = node.Name, IP = node.Host, Port = node.Port, DeviceType = node.SwitchType, Version = node.SoftwareVersion, Uptime = UptimeFormatter.Format(node.SysUptime), UptimeSortValue = UptimeFormatter.SortValue(node.SysUptime), Location = node.SysLocation }).OrderBy(row => row.Name, NaturalStringComparer.CurrentCultureIgnoreCase).ToList();
                FolderSessions.SelectedItems.Clear();
                FolderActions.Visibility = Visibility.Visible;
                FolderSelectedActions.Visibility = Visibility.Collapsed;
                var hasFabricTransferTarget = sessions.Any(SupportsFabricEngineFileTransfer);
                FolderUploadButton.Visibility = hasFabricTransferTarget ? Visibility.Visible : Visibility.Collapsed;
                FolderDownloadButton.Visibility = hasFabricTransferTarget ? Visibility.Visible : Visibility.Collapsed;
                FolderSaveRebootButton.Visibility = sessions.Any(SupportsFabricEngineCli) ? Visibility.Visible : Visibility.Collapsed;
                FolderDeviceTypeSummary.ItemsSource = CreateInventoryRows(sessions, node => DeviceModelNormalizer.Canonicalize(node.SwitchType));
                FolderSoftwareVersionSummary.ItemsSource = CreateInventoryRows(sessions, node => node.SoftwareVersion);
                FolderPanel.Visibility = Visibility.Visible; OverviewCards.Visibility = Visibility.Collapsed; DefaultActions.Visibility = Visibility.Collapsed; DeviceCard.Visibility = Visibility.Collapsed; InventorySummary.Visibility = Visibility.Collapsed;
                return;
            }
            FolderPanel.Visibility = Visibility.Collapsed; OverviewCards.Visibility = Visibility.Visible; DefaultActions.Visibility = Visibility.Collapsed; DeviceCard.Visibility = Visibility.Visible; InventorySummary.Visibility = Visibility.Collapsed; SessionsCard.Visibility = Visibility.Collapsed; FoldersCard.Visibility = Visibility.Collapsed; TypeCard.Visibility = Visibility.Visible; ProtocolCard.Visibility = Visibility.Visible; OverviewCards.Columns = 2;
            HeroTitle.Text = selected.Name;
            HeroSubtitle.Text = LocalizationService.Format("ReadyForDevice");
            CopySessionNameButton.Visibility = Visibility.Visible;
            DeviceActions.DataContext = selected;
            DetailRefreshDeviceInfoButton.Visibility = !string.IsNullOrWhiteSpace(selected.SnmpProfileId) ? Visibility.Visible : Visibility.Collapsed;
            DetailPingButton.Visibility = Visibility.Visible;
            DetailTracerouteButton.Visibility = Visibility.Visible;
            DetailWebButton.Visibility = Visibility.Visible;
            DetailSnmpCheckButton.Visibility = !string.IsNullOrWhiteSpace(selected.SnmpProfileId) ? Visibility.Visible : Visibility.Collapsed;
            var supportsFabricTransfer = SupportsFabricEngineFileTransfer(selected);
            DetailUploadButton.Visibility = supportsFabricTransfer ? Visibility.Visible : Visibility.Collapsed;
            DetailDownloadButton.Visibility = supportsFabricTransfer ? Visibility.Visible : Visibility.Collapsed;
            // The regular file-transfer dialog is vendor-independent. Only the
            // convenience Upload/Download actions above are Fabric/VOSS-specific.
            DetailFileTransferButton.Visibility = selected.Protocol == 1 && !string.IsNullOrWhiteSpace(selected.Host)
                ? Visibility.Visible
                : Visibility.Collapsed;
            DetailSoftwareUpdateButton.Visibility = supportsFabricTransfer ? Visibility.Visible : Visibility.Collapsed;
            DetailSaveRebootButton.Visibility = SupportsFabricEngineCli(selected) ? Visibility.Visible : Visibility.Collapsed;
            DetailCommandRunnerButton.Visibility = (selected.Protocol == 0 || selected.Protocol == 1) && !string.IsNullOrWhiteSpace(selected.Host) ? Visibility.Visible : Visibility.Collapsed;
            HostAddressValue.Text = selected.Host;
            HostPortValue.Text = selected.Port.ToString();
            TypeValue.Text = string.IsNullOrWhiteSpace(selected.SwitchType) ? "—" : selected.SwitchType;
            ProtocolValue.Text = selected.ProtocolName;
            SoftwareValue.Text = string.IsNullOrWhiteSpace(selected.SoftwareVersion) ? "—" : selected.SoftwareVersion;
            UptimeValue.Text = UptimeFormatter.Format(selected.SysUptime);
            DeviceTypeValue.Text = string.IsNullOrWhiteSpace(selected.SwitchType) ? "—" : selected.SwitchType;
            LocationValue.Text = string.IsNullOrWhiteSpace(selected.SysLocation) ? "—" : selected.SysLocation;
            DetailContainingWindow.Text = ResolveContainingWindow(selected, null);
        }

        private async void CopySessionName_Click(object sender, RoutedEventArgs e)
        {
            if (selected == null || selected.IsFolder) return;
            await CopyDetailTextToClipboardAsync(selected.Name);
        }

        private async void CopySessionIp_Click(object sender, RoutedEventArgs e)
        {
            if (selected == null || selected.IsFolder) return;
            await CopyDetailTextToClipboardAsync(selected.Host);
        }

        private async Task CopyDetailTextToClipboardAsync(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            for (var attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    Clipboard.SetDataObject(value, true);
                    return;
                }
                catch (Exception ex) when (ex.HResult == unchecked((int)0x800401D0))
                {
                    if (attempt < 7) await Task.Delay(40 + attempt * 35);
                }
            }

            ModernMessageWindow.ShowMessage(
                this,
                "Clipboard unavailable",
                "The Windows clipboard is currently being used by another application. Please try again.",
                ModernMessageKind.Warning);
        }

        private static string SelectionSummary(IEnumerable<SessionNode> sessions, Func<SessionNode, string> selector)
        {
            var values = sessions
                .GroupBy(node => string.IsNullOrWhiteSpace(selector(node)) ? LocalizationService.Text("Not specified") : selector(node).Trim(), StringComparer.CurrentCultureIgnoreCase)
                .Select(group => new { Name = group.Key, Count = group.Count() })
                .OrderByDescending(item => item.Count)
                .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(item => item.Name + " (" + item.Count + ")")
                .ToList();
            return values.Count == 0 ? "—" : string.Join("  •  ", values);
        }

        private static IEnumerable<SessionNode> FlattenSessions(SessionNode folder)
        {
            foreach (var child in folder.Children) { if (child.IsFolder) { foreach (var session in FlattenSessions(child)) yield return session; } else yield return child; }
        }
        private static int CountFolders(SessionNode folder) => folder.Children.Where(child => child.IsFolder).Sum(child => 1 + CountFolders(child));
        private void MarkXiqSyncFolders(IEnumerable<SessionNode> nodes)
        {
            try
            {
                var profiles = XiqProfileRepository.Load().Select(profile => new
                {
                    Profile = profile,
                    Path = XiqProfilePath.Resolve(repository.SessionRoot, profile.Path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                }).ToList();
                var fabricProfiles = FabricNavigatorProfileRepository.Load().Select(profile => new
                {
                    Profile = profile,
                    Path = XiqProfilePath.Resolve(repository.SessionRoot, profile.Path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                }).ToList();
                foreach (var folder in FlattenNodes(nodes).Where(node => node.IsFolder && !string.IsNullOrWhiteSpace(node.FilePath)))
                {
                    var path = Path.GetFullPath(folder.FilePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    var match = profiles.FirstOrDefault(item => path.Equals(item.Path, StringComparison.OrdinalIgnoreCase));
                    folder.IsXiqSyncRoot = match != null;
                    folder.XiqSyncServer = match?.Profile.IP;
                    folder.XiqLastSyncUtc = match?.Profile.LastSyncUtc;
                    var fabricMatch = fabricProfiles.FirstOrDefault(item => path.Equals(item.Path, StringComparison.OrdinalIgnoreCase));
                    folder.IsFabricNavigatorSyncRoot = fabricMatch != null;
                    folder.FabricNavigatorSyncServer = fabricMatch?.Profile.Server;
                    folder.FabricNavigatorLastSyncUtc = fabricMatch?.Profile.LastSyncUtc;
                }
            }
            catch (Exception ex) { StatusText.Text = LocalizationService.Format("XiqProfilesReadFailed", ex.Message); }
        }
        private static SessionNode FindNode(IEnumerable<SessionNode> nodes, string path)
        {
            foreach (var node in nodes) { if (string.Equals(node.FilePath, path, StringComparison.OrdinalIgnoreCase)) return node; var match = FindNode(node.Children, path); if (match != null) return match; }
            return null;
        }
        private void FolderSessions_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var count = FolderSessions.SelectedItems.Count;
            UpdateFolderSessionsSelectAllState();
            if (count == 0)
            {
                FolderSelectedActions.Visibility = Visibility.Collapsed;
                FolderActions.Visibility = Visibility.Visible;
                if (FolderActions.DataContext is SessionNode folder)
                {
                    ClearSelected(SessionTree.ItemsSource as IEnumerable<SessionNode>);
                    SetMultiSelected(folder, true);
                    selected = folder; selectionAnchor = folder;
                    HeroSubtitle.Text = LocalizationService.Format("FolderContentsSummary", FlattenSessions(folder).Count(), CountFolders(folder));
                }
                return;
            }
            ClearSelected(SessionTree.ItemsSource as IEnumerable<SessionNode>);
            foreach (FolderSessionRow row in FolderSessions.SelectedItems) SetMultiSelected(row.Node, true);
            selected = (FolderSessions.SelectedItem as FolderSessionRow)?.Node; selectionAnchor = selected;
            FolderActions.Visibility = Visibility.Collapsed;
            FolderSelectedActions.Visibility = Visibility.Visible;
            FolderSelectedActionTitle.Text = count == 1 ? LocalizationService.Text("SESSION ACTIONS") : LocalizationService.Text("SELECTED SESSION ACTIONS");
            FolderSelectedActionSubtitle.Text = LocalizationService.Format(count == 1 ? "TableSelectedOne" : "TableSelected", count);
            var selectedSessionRows = FolderSessions.SelectedItems.OfType<FolderSessionRow>().Select(row => row.Node).ToList();
            FolderSelectionRefreshDeviceInfoButton.Visibility = selectedSessionRows.Count > 0 && selectedSessionRows.All(node => !string.IsNullOrWhiteSpace(node.SnmpProfileId)) ? Visibility.Visible : Visibility.Collapsed;
            var hasFabricTransferTarget = selectedSessionRows.Any(SupportsFabricEngineFileTransfer);
            FolderSelectedUploadButton.Visibility = hasFabricTransferTarget ? Visibility.Visible : Visibility.Collapsed;
            FolderSelectedDownloadButton.Visibility = hasFabricTransferTarget ? Visibility.Visible : Visibility.Collapsed;
            FolderSelectedSaveRebootButton.Visibility = selectedSessionRows.Any(SupportsFabricEngineCli) ? Visibility.Visible : Visibility.Collapsed;
            HeroSubtitle.Text = FolderSelectedActionSubtitle.Text;
            ConnectButton.IsEnabled = true;
        }

        private void FolderSessionsSelectAllCheckBox_Click(object sender, RoutedEventArgs e)
        {
            var rowCount = FolderSessions.Items.OfType<FolderSessionRow>().Count();
            if (rowCount == 0) return;
            if (FolderSessions.SelectedItems.Count < rowCount) FolderSessions.SelectAll();
            else FolderSessions.UnselectAll();
            UpdateFolderSessionsSelectAllState();
            e.Handled = true;
        }

        private void UpdateFolderSessionsSelectAllState()
        {
            if (FolderSessionsSelectAllCheckBox == null) return;
            var rowCount = FolderSessions.Items.OfType<FolderSessionRow>().Count();
            var selectedCount = FolderSessions.SelectedItems.Count;
            FolderSessionsSelectAllCheckBox.IsChecked = rowCount > 0 && selectedCount == rowCount
                ? true
                : selectedCount == 0 ? false : null;
        }

        private void RefreshVisibleFolderSessionRows()
        {
            if (FolderSessions.ItemsSource is not IEnumerable<FolderSessionRow> rows) return;
            var rowList = rows.ToList();
            foreach (var row in rowList)
            {
                var node = row.Node;
                if (node == null) continue;
                row.Name = node.Name;
                row.IP = node.Host;
                row.Port = node.Port;
                row.DeviceType = node.SwitchType;
                row.Version = node.SoftwareVersion;
                row.Uptime = UptimeFormatter.Format(node.SysUptime);
                row.UptimeSortValue = UptimeFormatter.SortValue(node.SysUptime);
                row.Location = node.SysLocation;
            }
            FolderSessions.Items.Refresh();
            var sessions = rowList.Select(row => row.Node).Where(node => node != null).ToList();
            FolderDeviceTypeSummary.ItemsSource = CreateInventoryRows(sessions, node => DeviceModelNormalizer.Canonicalize(node.SwitchType));
            FolderSoftwareVersionSummary.ItemsSource = CreateInventoryRows(sessions, node => node.SoftwareVersion);
            UpdateFolderSessionsSelectAllState();
        }

        private void FolderSessionCheckBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not CheckBox checkBox) return;
            var row = ItemsControl.ContainerFromElement(FolderSessions, checkBox) as DataGridRow;
            if (row == null) return;
            row.IsSelected = !row.IsSelected;
            if (row.IsSelected) FolderSessions.CurrentItem = row.Item;
            e.Handled = true;
        }

        private void MultiSelectionCheckBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not CheckBox checkBox || checkBox.DataContext is not SessionNode node) return;
            SetMultiSelected(node, !node.IsMultiSelected);
            selected = selectionOrder.LastOrDefault();
            selectionAnchor = selected;
            DisplaySelection();
            e.Handled = true;
        }

        private void MultiSelectionSelectAllCheckBox_Click(object sender, RoutedEventArgs e)
        {
            var rows = MultiSelectionSessions.Items.OfType<SessionNode>().Where(node => !node.IsFolder).ToList();
            if (rows.Count == 0) return;
            var selectAll = rows.Any(node => !node.IsMultiSelected);
            foreach (var node in rows) SetMultiSelected(node, selectAll);
            selected = selectionOrder.LastOrDefault();
            selectionAnchor = selected;
            DisplaySelection();
            e.Handled = true;
        }

        private void UpdateMultiSelectionSelectAllState()
        {
            if (MultiSelectionSelectAllCheckBox == null) return;
            var rows = MultiSelectionSessions.Items.OfType<SessionNode>().Where(node => !node.IsFolder).ToList();
            var selectedCount = rows.Count(node => node.IsMultiSelected);
            MultiSelectionSelectAllCheckBox.IsChecked = rows.Count > 0 && selectedCount == rows.Count
                ? true
                : selectedCount == 0 ? false : null;
        }

        private void FolderSelectedEdit_Click(object sender, RoutedEventArgs e)
        {
            var sessions = selectionOrder.Where(node => node != null && !node.IsFolder).ToList();
            if (sessions.Count == 1) EditNode(sessions[0]);
            else if (sessions.Count > 1) ContextBulkEdit_Click(sender, e);
        }
        private void FolderSessions_RightClick(object sender, MouseButtonEventArgs e)
        {
            DependencyObject current = e.OriginalSource as DependencyObject;
            while (current != null && !(current is DataGridRow)) current = VisualTreeHelper.GetParent(current);
            var row = current as DataGridRow; var value = row?.Item as FolderSessionRow; if (value == null) return;
            if (!row.IsSelected) { FolderSessions.SelectedItems.Clear(); row.IsSelected = true; }
            FolderSessions.ContextMenu.DataContext = value.Node;
            OpenContextMenuRightOfMouse(FolderSessions.ContextMenu, row);
            e.Handled = true;
        }

        private void FolderSessions_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            var row = ItemsControl.ContainerFromElement(FolderSessions, e.OriginalSource as DependencyObject) as DataGridRow;
            if (row?.Item is not FolderSessionRow value || value.Node == null || value.Node.IsFolder) return;
            FolderSessions.SelectedItems.Clear();
            row.IsSelected = true;
            selected = value.Node;
            LaunchSelected(null);
            e.Handled = true;
        }

        private static void OpenContextMenuRightOfMouse(ContextMenu menu, FrameworkElement target)
        {
            if (menu == null || target == null) return;
            ForceRightAlignedContextMenus();
            var screenPosition = target.PointToScreen(Mouse.GetPosition(target));
            var presentationSource = PresentationSource.FromVisual(target);
            if (presentationSource?.CompositionTarget != null)
                screenPosition = presentationSource.CompositionTarget.TransformFromDevice.Transform(screenPosition);
            menu.IsOpen = false;
            menu.PlacementTarget = target;
            menu.Placement = PlacementMode.AbsolutePoint;
            menu.HorizontalOffset = screenPosition.X + 24;
            menu.VerticalOffset = screenPosition.Y + 4;
            menu.IsOpen = true;
        }

        internal void OpenSessionContextMenu(SessionNode node, FrameworkElement target)
        {
            if (node == null || node.IsFolder || target == null || string.IsNullOrWhiteSpace(node.FilePath) || !File.Exists(node.FilePath)) return;
            ClearSelected(SessionTree.ItemsSource as IEnumerable<SessionNode>);
            SetMultiSelected(node, true);
            selected = node;
            selectionAnchor = node;
            DisplaySelection();
            var menu = FolderSessions?.ContextMenu;
            if (menu == null) return;
            menu.DataContext = node;
            OpenContextMenuRightOfMouse(menu, target);
        }

        private static void ForceRightAlignedContextMenus()
        {
            if (!SystemParameters.MenuDropAlignment) return;
            try
            {
                var field = typeof(SystemParameters).GetField("_menuDropAlignment", BindingFlags.NonPublic | BindingFlags.Static);
                field?.SetValue(null, false);
            }
            catch { }
        }

        private XiqProfile ResolveXiqProfile(SessionNode node)
        {
            if (node == null || string.IsNullOrWhiteSpace(node.FilePath)) return null;
            var path = node.IsFolder ? node.FilePath : Path.GetDirectoryName(node.FilePath);
            try
            {
                return XiqProfileRepository.Load().Select(profile => new { Profile = profile, Root = XiqProfilePath.Resolve(repository.SessionRoot, profile.Path) })
                    .Where(item => path.Equals(item.Root, StringComparison.OrdinalIgnoreCase) || path.StartsWith(item.Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(item => item.Root.Length).Select(item => item.Profile).FirstOrDefault();
            }
            catch (Exception ex) { StatusText.Text = LocalizationService.Format("XiqProfilesReadFailed", ex.Message); return null; }
        }
        private XiqProfile ResolveExactXiqProfile(SessionNode node)
        {
            if (node == null || !node.IsFolder || string.IsNullOrWhiteSpace(node.FilePath)) return null;
            try
            {
                var nodePath = Path.GetFullPath(node.FilePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return XiqProfileRepository.Load().FirstOrDefault(profile =>
                {
                    var profilePath = XiqProfilePath.Resolve(repository.SessionRoot, profile.Path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    return nodePath.Equals(profilePath, StringComparison.OrdinalIgnoreCase);
                });
            }
            catch (Exception ex) { StatusText.Text = LocalizationService.Format("XiqProfilesReadFailed", ex.Message); return null; }
        }
        private FabricNavigatorProfile ResolveExactFabricNavigatorProfile(SessionNode node)
        {
            if (node == null || !node.IsFolder || string.IsNullOrWhiteSpace(node.FilePath)) return null;
            try
            {
                var nodePath=Path.GetFullPath(node.FilePath).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
                return FabricNavigatorProfileRepository.Load().FirstOrDefault(profile=>nodePath.Equals(XiqProfilePath.Resolve(repository.SessionRoot,profile.Path).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar),StringComparison.OrdinalIgnoreCase));
            }
            catch(Exception ex){StatusText.Text="FabricNavigator profiles: "+ex.Message;return null;}
        }
        private static string SafePath(string value) { value = value ?? ""; foreach (var character in Path.GetInvalidFileNameChars()) value = value.Replace(character, '_'); return value.Trim(); }

        private void Refresh_Click(object sender, RoutedEventArgs e) => LoadSessions(SearchBox.Text);

        private void QuickLaunch_Click(object sender, RoutedEventArgs e)
        {
            new QuickLaunchWindow().Show();
        }
        private void QuickMenu_Click(object sender, RoutedEventArgs e)
        {
            if (QuickLaunchButton.ContextMenu == null) return;
            QuickLaunchButton.ContextMenu.PlacementTarget = QuickLaunchButton;
            QuickLaunchButton.ContextMenu.Placement = PlacementMode.Bottom;
            QuickLaunchButton.ContextMenu.IsOpen = true;
        }
        private void PingMonitor_Click(object sender,RoutedEventArgs e)=>PingMonitorWindow.ShowWindow(this);
        private void PortMonitor_Click(object sender,RoutedEventArgs e)=>PortMonitorWindow.ShowWindow(this);
        private void IpSubnetScanner_Click(object sender,RoutedEventArgs e)=>new IpSubnetScannerWindow().Show();
        private void IpSubnetCalculator_Click(object sender,RoutedEventArgs e)=>new IpSubnetCalculatorWindow().Show();
        private void PortScanner_Click(object sender,RoutedEventArgs e)=>new PortScannerWindow().Show();
        private void TftpServer_Click(object sender,RoutedEventArgs e)=>new TftpServerWindow { Owner = this }.Show();
        private void SnmpChecker_Click(object sender,RoutedEventArgs e)=>new SnmpCheckerWindow().Show();
        private void SnmpAccessTest_Click(object sender, RoutedEventArgs e)
        {
            var targets = ResolveRunTargets(sender)
                .Where(node => node != null && !node.IsFolder && !string.IsNullOrWhiteSpace(node.Host))
                .Select(node => node.Host)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var window = new SnmpAccessTestWindow(targets);
            window.Show();
            window.Activate();
        }

        private void SnmpMibBrowser_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var target = ResolveRunTargets(sender)
                    .FirstOrDefault(node => node != null && !node.IsFolder && !string.IsNullOrWhiteSpace(node.Host))?.Host;
                SnmpMibBrowserLauncher.Launch(target);
            }
            catch (Exception ex)
            {
                ModernMessageWindow.ShowMessage(this, "SNMP MIB Browser", ex.Message, ModernMessageKind.Warning);
            }
        }

        private void ContextSnmpChecker_Click(object sender, RoutedEventArgs e)
        {
            var target = ResolveRunTargets(sender)
                .Where(node => node != null && !node.IsFolder && !string.IsNullOrWhiteSpace(node.Host))
                .Distinct()
                .SingleOrDefault();
            if (target == null || string.IsNullOrWhiteSpace(target.SnmpProfileId)) return;

            var routeId = target.ConnectionRoute;
            if (string.IsNullOrWhiteSpace(routeId) || string.Equals(routeId, "Default", StringComparison.OrdinalIgnoreCase))
            {
                try { routeId = RelayRouteResolver.Resolve(target.Host, target.FilePath)?.Id ?? "Default"; }
                catch { routeId = "Default"; }
            }
            var checker = new SnmpCheckerWindow(target.Host, target.SnmpProfileId, routeId);
            checker.Show();
            checker.Activate();
        }
        private void TopologyDiscovery_Click(object sender,RoutedEventArgs e)=>new TopologyDiscoveryWindow().Show();

        private void ContextTopologyDiscovery_Click(object sender, RoutedEventArgs e)
        {
            // ResolveRunTargets preserves the current multi-selection and expands
            // selected folders recursively, matching Find MAC/IP and Command Runner.
            var seedAddresses = ResolveRunTargets(sender)
                .Where(node => node != null && !node.IsFolder && !string.IsNullOrWhiteSpace(node.Host))
                .Select(node => node.Host.Trim())
                .Where(host => System.Net.IPAddress.TryParse(host, out _))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (seedAddresses.Count == 0)
            {
                ModernMessageWindow.ShowMessage(
                    this,
                    "Topology Discovery",
                    "The selected sessions do not contain a valid IP address that can be used as a discovery seed.",
                    ModernMessageKind.Warning);
                return;
            }

            var window = new TopologyDiscoveryWindow(seedAddresses);
            window.Show();
            window.Activate();
        }
        private void ConfigGenerator_Click(object sender, RoutedEventArgs e)
        {
            new ConfigurationGeneratorWindow().Show();
        }
        private void SerialLaunch_Click(object sender, RoutedEventArgs e) => new SerialLauncherWindow().Show();
        private void TerminalServers_Click(object sender, RoutedEventArgs e)
        {
            try { var dialog = new TerminalServersWindow(); dialog.Closed += (_, __) => LoadSessions(SearchBox.Text); dialog.Show(); }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Terminal Servers"), ex.Message, ModernMessageKind.Error); }
        }

        private void AddUpdateButton()
        {
            var themeButton = ThemeLabel.Parent as FrameworkElement;
            var toolbar = themeButton?.Parent as StackPanel;
            if (toolbar == null) return;
            var icon = new TextBlock { Text = "\uE895", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 14 };
            icon.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            var button = new Button { Content = icon, ToolTip = LocalizationService.Text("Check for updates") };
            button.SetResourceReference(FrameworkElement.StyleProperty, "CommandButton");
            button.Click += Update_Click;
            toolbar.Children.Insert(Math.Max(0, toolbar.Children.IndexOf(themeButton)), button);
        }

        private async void Update_Click(object sender, RoutedEventArgs e) => await CheckForUpdatesAsync(true);

        private async Task CheckForUpdatesAsync(bool showCurrentStatus)
        {
            StatusText.Text = LocalizationService.Format("CheckingUpdates");
            try
            {
                var updateSettings = AppSettings.Load();
                var update = await UpdateService.CheckAsync(updateSettings.UpdateChannel, updateSettings.UpdatePackagePreference);
                if (update.IsUpdateAvailable)
                {
                    var releaseNotes = string.IsNullOrWhiteSpace(update.ReleaseNotes) ? LocalizationService.Format("NoReleaseNotes") : update.ReleaseNotes;
                    releaseNotes += "\n\n" + LocalizationService.Text("Update package") + ": " + LocalizationService.Text(UpdateService.PackageVariantDisplayName(update.PackageVariant));
                    var dialog = new UpdateDialogWindow(LocalizationService.Text("Update available"), LocalizationService.Text("A newer version is ready"),
                        LocalizationService.Format("UpdateOffer", update.CurrentVersion, update.Tag, releaseNotes), true) { Owner = this };
                    if (dialog.ShowDialog() == true)
                    {
                        MigrationProgressWindow activity = null;
                        try
                        {
                            activity = new MigrationProgressWindow(LocalizationService.Text("Application update"), LocalizationService.Text("Downloading update"), LocalizationService.Text("Please wait. The application will restart automatically.")) { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner };
                            activity.Show(); activity.Activate(); activity.Focus();
                            var progress = new Progress<string>(activity.UpdateStatus);
                            var downloaded = await UpdateService.DownloadAsync(update, progress);
                            activity.CloseWhenComplete(); activity = null;
                            UpdateService.StartReplacement(downloaded,update);
                            ApplicationLifetimeService.BeginForcedShutdown();
                            Application.Current.Shutdown();
                            return;
                        }
                        catch (Exception ex)
                        {
                            activity?.CloseWhenComplete();
                            ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Update installation failed"), LocalizationService.Format("UpdateInstallFailed", ex.Message), ModernMessageKind.Error);
                        }
                    }
                    StatusText.Text = LocalizationService.Format("UpdateAvailableStatus", update.Tag);
                }
                else
                {
                    StatusText.Text = LocalizationService.Format("UpToDateStatus", update.CurrentVersion);
                    if (showCurrentStatus) new UpdateDialogWindow(LocalizationService.Text("You're up to date"), LocalizationService.Text("No update available"),
                        LocalizationService.Format("AlreadyLatest", update.CurrentVersion), false) { Owner = this }.ShowDialog();
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = LocalizationService.Format("UpdateFailed");
                if (showCurrentStatus) new UpdateDialogWindow(LocalizationService.Text("Update check failed"), LocalizationService.Text("GitHub could not be reached"),
                    LocalizationService.Format("UpdateErrorDetail", ex.Message), false) { Owner = this }.ShowDialog();
            }
        }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            SettingsWindow.OpenNormal(null, () => { var saved = AppSettings.Load(); dark = saved.DarkMode; TerminalEngineQuickBox.Visibility=saved.ShowTerminalQuickSelector?Visibility.Visible:Visibility.Collapsed;SelectTerminalEngine(saved.TerminalEngine);repository = new SessionRepository(); LoadSessions(SearchBox.Text); StatusText.Text = LocalizationService.Format("SettingsSaved"); });
        }

        private void About_Click(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();
        private void ReportFeedback_Click(object sender, RoutedEventArgs e) => new ReportFeedbackWindow { Owner = this }.ShowDialog();
        private void SnippetLibrary_Click(object sender, RoutedEventArgs e) => new ConfigurationLibraryWindow("Snippet") { Owner = this }.ShowDialog();
        private void ConfigurationBackup_Click(object sender, RoutedEventArgs e)
        {
            var targets = ResolveRunTargets(sender).Where(node => node != null && !node.IsFolder && node.Protocol == 1).Distinct().ToList();
            new ConfigurationBackupWindow(targets) { Owner = this }.ShowDialog();
        }
        private void ConfigurationCompare_Click(object sender, RoutedEventArgs e) => new ConfigurationCompareWindow { Owner = this }.ShowDialog();
        private void PythonScripts_Click(object sender, RoutedEventArgs e)
        {
            var targets = ResolveRunTargets(sender).Where(node => node != null && !node.IsFolder).Distinct().ToList();
            new PythonScriptManagerWindow(targets) { Owner = this }.Show();
        }
        private void ExportTreeCsv_Click(object sender, RoutedEventArgs e) => ExportTree("csv");
        private void ExportTreeJson_Click(object sender, RoutedEventArgs e) => ExportTree("json");
        private void TableExport_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not string targetName || FindName(targetName) is not DataGrid grid) return;
            var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom, Tag = grid };
            menu.Items.Add(CreateTableExportItem(LocalizationService.Text("Export complete table as CSV…"), "all:csv"));
            menu.Items.Add(CreateTableExportItem(LocalizationService.Text("Export complete table as JSON…"), "all:json"));
            menu.Items.Add(new Separator());
            var selectedCsv = CreateTableExportItem(LocalizationService.Text("Export selected rows as CSV…"), "selected:csv");
            var selectedJson = CreateTableExportItem(LocalizationService.Text("Export selected rows as JSON…"), "selected:json");
            selectedCsv.IsEnabled = selectedJson.IsEnabled = grid.SelectedItems.Count > 0;
            menu.Items.Add(selectedCsv); menu.Items.Add(selectedJson); menu.IsOpen = true;
        }

        private MenuItem CreateTableExportItem(string header, string mode)
        {
            var item = new MenuItem { Header = header, Tag = mode };
            item.Icon = new TextBlock { Text = mode.EndsWith("csv", StringComparison.Ordinal) ? "⇩" : "{}", FontFamily = new FontFamily("Consolas"), Foreground = (System.Windows.Media.Brush)FindResource("AccentBrush") };
            item.Click += TableExportMenu_Click; return item;
        }

        private void TableExportMenu_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem item || item.Parent is not ContextMenu menu || menu.Tag is not DataGrid grid) return;
            var parts = (item.Tag?.ToString() ?? "all:csv").Split(':');
            var selectedOnly = parts[0] == "selected"; var format = parts.Length > 1 ? parts[1] : "csv";
            var source = selectedOnly ? grid.SelectedItems.Cast<object>() : grid.Items.Cast<object>().Where(value => value != System.Windows.Data.CollectionView.NewItemPlaceholder);
            var rows = CreateTableExportRows(grid, source).ToList();
            if (rows.Count == 0) return;
            var dialog = new SaveFileDialog
            {
                Title = LocalizationService.Text(selectedOnly ? "Export selected table rows" : "Export complete table"),
                FileName = "NetOps-Workspace-" + grid.Name + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "." + format,
                DefaultExt = "." + format,
                Filter = format == "csv" ? "CSV files (*.csv)|*.csv|All files (*.*)|*.*" : "JSON files (*.json)|*.json|All files (*.*)|*.*"
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                if (format == "json") File.WriteAllText(dialog.FileName, Newtonsoft.Json.JsonConvert.SerializeObject(rows, Newtonsoft.Json.Formatting.Indented), new System.Text.UTF8Encoding(false));
                else WriteTableCsv(dialog.FileName, rows);
                StatusText.Text = (LocalizationService.Language == "de" ? "Tabellenzeilen exportiert: " : LocalizationService.Language == "fr" ? "Lignes exportées : " : LocalizationService.Language == "es" ? "Filas exportadas: " : "Table rows exported: ") + rows.Count + "  •  " + dialog.FileName;
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Export failed"), ex.Message, ModernMessageKind.Error); }
        }

        private static IEnumerable<Dictionary<string, object>> CreateTableExportRows(DataGrid grid, IEnumerable<object> items)
        {
            var columns = grid.Columns.Where(column => column.Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(column.Header?.ToString())).OrderBy(column => column.DisplayIndex).ToList();
            foreach (var dataItem in items)
            {
                var row = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                foreach (var column in columns)
                {
                    var header = column.Header?.ToString() ?? string.Empty;
                    string path = null;
                    if (column is DataGridBoundColumn bound && bound.Binding is System.Windows.Data.Binding binding) path = binding.Path?.Path;
                    if (string.IsNullOrWhiteSpace(path)) path = header.Equals("NAME", StringComparison.OrdinalIgnoreCase) ? "Name" : header;
                    row[header] = ReadPropertyPath(dataItem, path);
                }
                yield return row;
            }
        }

        private static object ReadPropertyPath(object value, string path)
        {
            foreach (var segment in (path ?? string.Empty).Split('.'))
            {
                if (value == null) return null;
                var property = value.GetType().GetProperty(segment, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (property == null) return null;
                value = property.GetValue(value);
            }
            return value;
        }

        private static void WriteTableCsv(string fileName, IReadOnlyList<Dictionary<string, object>> rows)
        {
            var separator = CultureInfo.CurrentCulture.TextInfo.ListSeparator;
            var headers = rows.SelectMany(row => row.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var output = new System.Text.StringBuilder().AppendLine(string.Join(separator, headers.Select(TableCsv)));
            foreach (var row in rows) output.AppendLine(string.Join(separator, headers.Select(header => TableCsv(row.TryGetValue(header, out var value) ? Convert.ToString(value, CultureInfo.CurrentCulture) : string.Empty))));
            File.WriteAllText(fileName, output.ToString(), new System.Text.UTF8Encoding(true));
        }

        private static string TableCsv(string value) => "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";

        private void ExportTree(string format)
        {
            var rows = SessionTreeExportService.Create(SessionTree.ItemsSource as IEnumerable<SessionNode>);
            var german = LocalizationService.Language == "de";
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = german ? "Komplettes Session-Inventar exportieren" : "Export complete session inventory",
                FileName = "NetOps-Workspace-Sessions-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "." + format,
                DefaultExt = "." + format,
                Filter = format == "csv" ? "CSV files (*.csv)|*.csv|All files (*.*)|*.*" : "JSON files (*.json)|*.json|All files (*.*)|*.*"
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                if (format == "csv") SessionTreeExportService.WriteCsv(dialog.FileName, rows); else SessionTreeExportService.WriteJson(dialog.FileName, rows);
                StatusText.Text = (german ? "Export abgeschlossen: " : "Export completed: ") + rows.Count + (german ? " Elemente" : " items");
                ModernMessageWindow.ShowMessage(this, german ? "Export abgeschlossen" : "Export completed", (german ? "Das vollständige Session-Inventar wurde exportiert.\n\nElemente: " : "The complete session inventory was exported.\n\nItems: ") + rows.Count + "\n\n" + dialog.FileName);
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, german ? "Export fehlgeschlagen" : "Export failed", ex.Message, ModernMessageKind.Error); }
        }

        private void NewSession_Click(object sender, RoutedEventArgs e) => OpenSessionEditor(null, selected);
        private void NewMenu_Click(object sender, RoutedEventArgs e)
        {
            if (NewButton.ContextMenu == null) return;
            NewButton.ContextMenu.PlacementTarget = NewButton;
            NewButton.ContextMenu.IsOpen = true;
        }
        private void ImportMenu_Click(object sender, RoutedEventArgs e)
        {
            if (ImportButton.ContextMenu == null) return;
            ImportButton.ContextMenu.PlacementTarget = ImportButton;
            ImportButton.ContextMenu.IsOpen = true;
        }
        private void ProfilesMenu_Click(object sender,RoutedEventArgs e)
        {
            if(ProfilesButton.ContextMenu==null)return;ProfilesButton.ContextMenu.PlacementTarget=ProfilesButton;ProfilesButton.ContextMenu.IsOpen=true;
        }
        private void SnmpProfileManager_Click(object sender,RoutedEventArgs e)=>new SnmpProfileManagerWindow{Owner=this}.ShowDialog();
        private void ToolsMenu_Click(object sender,RoutedEventArgs e)
        {
            if(ToolsButton.ContextMenu==null)return;ToolsButton.ContextMenu.PlacementTarget=ToolsButton;ToolsButton.ContextMenu.IsOpen=true;
        }
        private void RelayImageManager_Click(object sender, RoutedEventArgs e) => RelayImageManagerWindow.ShowIndependent();
        private void SecureCrtImport_Click(object sender, RoutedEventArgs e) { new SecureCrtImportWindow { Owner = this }.ShowDialog(); LoadSessions(SearchBox.Text); }
        private void MobaXtermImport_Click(object sender, RoutedEventArgs e) { if (new MobaXtermImportWindow { Owner = this }.ShowDialog() == true) LoadSessions(SearchBox.Text); }
        private void XiqImport_Click(object sender, RoutedEventArgs e) { new XiqImportWindow(ResolveXiqProfile(selected)) { Owner = this }.ShowDialog(); LoadSessions(SearchBox.Text); }
        private void FabricNavigatorImport_Click(object sender, RoutedEventArgs e) { if (new FabricNavigatorImportWindow { Owner = this }.ShowDialog() == true) LoadSessions(SearchBox.Text); }
        private void FabricNavigatorProfileManager_Click(object sender,RoutedEventArgs e){new FabricNavigatorProfileManagerWindow{Owner=this}.ShowDialog();LoadSessions(SearchBox.Text);}
        private void PortableExport_Click(object sender, RoutedEventArgs e) { new PortableTransferWindow(false) { Owner = this }.ShowDialog(); }
        private void PortableImport_Click(object sender, RoutedEventArgs e) { if (new PortableTransferWindow(true) { Owner = this }.ShowDialog() == true) LoadSessions(SearchBox.Text); }
        private void ProfileManager_Click(object sender, RoutedEventArgs e) => new ProfileManagerWindow { Owner = this }.ShowDialog();
        private void XiqProfileManager_Click(object sender, RoutedEventArgs e) => new XiqProfileManagerWindow { Owner = this }.ShowDialog();

        private async void OpenLegacyDialog(string command, string message)
        {
            try
            {
                var process = LegacyDialogLauncher.Open(command);
                StatusText.Text = message;
                await System.Threading.Tasks.Task.Run(() => process.WaitForExit());
                Dispatcher.Invoke(() => { repository = new SessionRepository(); LoadSessions(SearchBox.Text); });
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "NetOps Workspace", ex.Message, ModernMessageKind.Error); }
        }

        private void OpenSessionEditor(SessionNode session, SessionNode parent)
        {
            var dialog = new SessionEditorWindow(session, parent) { Owner = this };
            if (dialog.ShowDialog() == true) LoadSessions(SearchBox.Text);
        }

        private SessionNode ContextNode(object sender) => (sender as FrameworkElement)?.DataContext as SessionNode;
        private void SessionContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            var menu = sender as ContextMenu;
            var node = menu?.DataContext as SessionNode;
            if (node == null) return;
            var isFolder = node.IsFolder;
            var isFavoriteContainer = node.IsFavoriteContainer;
            var targets = ResolveRunTargets(menu).Where(item => item != null && !item.IsFolder).Distinct().ToList();
            var multipleSelection = selectedNodes.Count > 1;
            var multiple = targets.Count > 1 || multipleSelection;
            var singleSession = !isFolder && targets.Count == 1;
            var canRun = targets.Any(item => !string.IsNullOrWhiteSpace(item.Host));
            var commandTargets = targets.Where(item => (item.Protocol == 0 || item.Protocol == 1) && !string.IsNullOrWhiteSpace(item.Host)).ToList();
            var fileTransferTargets = targets.Where(item => item.Protocol == 1 && !string.IsNullOrWhiteSpace(item.Host)).ToList();
            var fabricTargets = targets.Where(SupportsFabricEngineFileTransfer).ToList();
            var fabricCliTargets = targets.Where(SupportsFabricEngineCli).ToList();
            var canSnmpCheck = singleSession && !string.IsNullOrWhiteSpace(targets[0].SnmpProfileId);
            var pinnedActions = LoadPinnedActions();

            SetContextVisibility(menu, "ContextNewSession", !multiple && isFolder && !isFavoriteContainer);
            SetContextVisibility(menu, "ContextNewFolder", !multiple && isFolder && (!node.IsFavoriteLink));
            SetContextVisibility(menu, "ContextEdit", !isFolder && !multiple && !node.IsFavoriteFolder && !node.IsFavoriteLink);
            // Folder settings belong to the folder itself. Descendant sessions
            // must not hide this action; only an actual multi-selection does.
            SetContextVisibility(menu, "ContextFolderEdit", isFolder && !multipleSelection && !node.IsFavoriteFolder && !node.IsFavoriteLink);
            SetContextVisibility(menu, "ContextBulkEdit", targets.Count >= 2);
            SetContextVisibility(menu, "ContextSequentialPorts", targets.Count >= 2);
            SetContextVisibility(menu, "ContextClone", singleSession && !node.IsFavoriteLink);
            SetContextVisibility(menu, "ContextDelete", !node.IsFavoriteFolder && !node.IsFavoriteLink);
            // The command belongs to the folder that opened the context menu.
            // Keep it available even when that folder is part of a previous
            // multi-selection; the handler deliberately resolves this node only.
            var canResync = isFolder && ResolveExactXiqProfile(node) != null;
            var canFabricResync = !multiple && isFolder && ResolveExactFabricNavigatorProfile(node) != null;
            SetContextVisibility(menu, "ContextXiqResync", canResync);
            SetContextVisibility(menu, "ContextFabricResync", canFabricResync);
            // A folder can contain many runnable sessions without itself being a
            // multi-selection. Keep its tree controls available regardless of how
            // many devices are below it, and allow Collapse to clear expansion
            // state retained in currently hidden descendants as well.
            SetContextVisibility(menu, "ContextExpandAll", !multipleSelection && isFolder);
            SetContextVisibility(menu, "ContextCollapseAll", !multipleSelection && isFolder);
            SetContextVisibility(menu, "ContextRefresh", targets.Count > 0 && targets.All(item => !string.IsNullOrWhiteSpace(item.SnmpProfileId)) && !pinnedActions.Contains("Refresh"));
            SetContextVisibility(menu, "ContextDetails", canSnmpCheck && !pinnedActions.Contains("DeviceDetails"));
            SetContextVisibility(menu, "ContextAddFavorite", !isFavoriteContainer && targets.Any(item => !item.IsFavoriteLink));
            SetContextVisibility(menu, "ContextRemoveFavorite", targets.Any(item => item.IsFavoriteLink));

            var tools = FindContextItem(menu, "ContextTools");
            ItemsControl toolOwner = tools;
            if (tools != null)
                toolOwner = ApplyContextToolMenuLayout(tools);
            else if (UsesCategorizedToolMenu())
                toolOwner = menu;
            if (toolOwner != null)
            {
                SetContextVisibility(toolOwner, "ToolWeb", canRun && !pinnedActions.Contains("Web"));
                SetContextVisibility(toolOwner, "ToolPing", canRun && !pinnedActions.Contains("Ping"));
                SetContextVisibility(toolOwner, "ToolTraceroute", canRun && !pinnedActions.Contains("Traceroute"));
                SetContextVisibility(toolOwner, "ToolSnmpCheck", canSnmpCheck && !pinnedActions.Contains("SnmpCheck"));
                SetContextVisibility(toolOwner, "ToolFindMac", commandTargets.Count > 0 && !pinnedActions.Contains("FindMac"));
                SetContextVisibility(toolOwner, "ToolFindIp", commandTargets.Count > 0 && !pinnedActions.Contains("FindIp"));
                var fileTransferGroup = FindContextItem(toolOwner, "ToolFileTransfer");
                if (fileTransferGroup != null)
                {
                    SetContextVisibility(fileTransferGroup, "ToolFileTransferOpen", fileTransferTargets.Count > 0 && !pinnedActions.Contains("FileTransfer"));
                    SetContextVisibility(fileTransferGroup, "ToolFileTransferUpload", fabricTargets.Count > 0);
                    SetContextVisibility(fileTransferGroup, "ToolFileTransferDownload", fabricTargets.Count > 0);
                    SetContextVisibility(fileTransferGroup, "ToolSoftwareUpdate", fabricTargets.Count > 0 && !pinnedActions.Contains("SoftwareUpdate"));
                    NormalizeContextSeparators(fileTransferGroup);
                    fileTransferGroup.Visibility = fileTransferGroup.Items.OfType<MenuItem>()
                        .Any(item => item.Visibility == Visibility.Visible)
                        ? Visibility.Visible
                        : Visibility.Collapsed;
                }
                SetContextVisibility(toolOwner, "ToolSaveReboot", fabricCliTargets.Count > 0 && !pinnedActions.Contains("SaveReboot"));
                SetContextVisibility(toolOwner, "ToolCommandRunner", commandTargets.Count > 0 && !pinnedActions.Contains("CommandRunner"));
                SetContextVisibility(toolOwner, "ToolConfigurationBackup", fileTransferTargets.Count > 0);
                SetContextVisibility(toolOwner, "ToolPythonScripts", targets.Count > 0);
                UpdateToolGroupVisibility(toolOwner, "ToolMonitoring");
                UpdateToolGroupVisibility(toolOwner, "ToolDiscoveryDiagnostics");
                UpdateToolGroupVisibility(toolOwner, "ToolAccessConfiguration");
                if (toolOwner is MenuItem toolWrapper)
                    toolWrapper.Visibility = toolWrapper.Items.OfType<MenuItem>().Any(item => item.Visibility == Visibility.Visible)
                        ? Visibility.Visible : Visibility.Collapsed;
                NormalizeContextSeparators(toolOwner);
            }

            var strip = FindContextItem(menu, "ContextToolStrip");
            if (strip?.Header is StackPanel stripPanel)
            {
                foreach (var button in stripPanel.Children.OfType<Button>())
                {
                    var visible = button.Tag?.ToString() switch
                    {
                        "terminal" => canRun && pinnedActions.Contains("Terminal"),
                        "ping" => canRun && pinnedActions.Contains("Ping"),
                        "traceroute" => canRun && pinnedActions.Contains("Traceroute"),
                        "web" => canRun && pinnedActions.Contains("Web"),
                        "snmp" => canSnmpCheck && pinnedActions.Contains("SnmpCheck"),
                        "find-mac" => commandTargets.Count > 0 && pinnedActions.Contains("FindMac"),
                        "find-ip" => commandTargets.Count > 0 && pinnedActions.Contains("FindIp"),
                        "transfer" => fileTransferTargets.Count > 0 && pinnedActions.Contains("FileTransfer"),
                        "update" => fabricTargets.Count > 0 && pinnedActions.Contains("SoftwareUpdate"),
                        "save-reboot" => fabricCliTargets.Count > 0 && pinnedActions.Contains("SaveReboot"),
                        "commands" => commandTargets.Count > 0 && pinnedActions.Contains("CommandRunner"),
                        "refresh" => targets.Count > 0 && targets.All(item => !string.IsNullOrWhiteSpace(item.SnmpProfileId)) && pinnedActions.Contains("Refresh"),
                        "details" => canSnmpCheck && pinnedActions.Contains("DeviceDetails"),
                        _ => false
                    };
                    button.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                }
                strip.Visibility = stripPanel.Children.OfType<Button>().Any(button => button.Visibility == Visibility.Visible)
                    ? Visibility.Visible : Visibility.Collapsed;
            }

            var connect = FindContextItem(menu, "ContextConnect");
            // Avoid offering the same launch action twice. When Terminal is pinned,
            // the action-bar button is the primary Connect entry; otherwise retain
            // the full Connect submenu as the fallback.
            if (connect != null)
                connect.Visibility = canRun && !pinnedActions.Contains("Terminal")
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            RelaySetupIntegration.UpdateMenu(menu, node, this, multiple);
            NormalizeContextSeparators(menu);
        }

        private static MenuItem FindContextItem(ItemsControl owner, string tag)
        {
            if (owner == null) return null;
            foreach (var item in owner.Items.OfType<MenuItem>())
            {
                if (string.Equals(item.Tag?.ToString(), tag, StringComparison.Ordinal)) return item;
                var nested = FindContextItem(item, tag);
                if (nested != null) return nested;
            }
            return null;
        }

        private bool UsesCategorizedToolMenu() =>
            !string.Equals(AppSettings.Load().ToolMenuLayout, "Classic", StringComparison.OrdinalIgnoreCase);

        private void ApplyMainToolMenuLayout()
        {
            if (!UsesCategorizedToolMenu() || ToolsButton?.ContextMenu is not ContextMenu menu)
                return;

            DiscoveryDiagnosticsToolsMenu.Header = "Analysis & diagnostics";
            MoveMenuChildren(MonitoringToolsMenu, DiscoveryDiagnosticsToolsMenu, prepend: true);
            menu.Items.Remove(MonitoringToolsMenu);

            AccessConfigurationToolsMenu.Header = "Device Actions";
            AccessConfigurationToolsMenu.Items.Remove(ConfigGeneratorMenuItem);
            AccessConfigurationToolsMenu.Items.Remove(SnippetLibraryMenuItem);
            AccessConfigurationToolsMenu.Items.Remove(ConfigurationBackupMenuItem);
            AccessConfigurationToolsMenu.Items.Remove(ConfigurationCompareMenuItem);
            menu.Items.Remove(MainFileTransferTool);
            menu.Items.Remove(MainRelayImageManagerTool);
            AccessConfigurationToolsMenu.Items.Add(new Separator());
            AccessConfigurationToolsMenu.Items.Add(MainFileTransferTool);
            AccessConfigurationToolsMenu.Items.Add(MainRelayImageManagerTool);
            menu.Items.Remove(AccessConfigurationToolsMenu);
            menu.Items.Insert(0, AccessConfigurationToolsMenu);

            var configuration = new MenuItem
            {
                Header = "Configuration & planning",
                Tag = "ToolGroup",
                Icon = new TextBlock
                {
                    Text = "\uE943",
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    Foreground = (Brush)FindResource("AccentBrush"),
                },
            };
            configuration.Items.Add(ConfigGeneratorMenuItem);
            configuration.Items.Add(SnippetLibraryMenuItem);
            configuration.Items.Add(new Separator());
            configuration.Items.Add(ConfigurationBackupMenuItem);
            configuration.Items.Add(ConfigurationCompareMenuItem);
            var analysisIndex = menu.Items.IndexOf(DiscoveryDiagnosticsToolsMenu);
            menu.Items.Insert(analysisIndex + 1, configuration);

            if (ToolsButton.Parent is StackPanel toolbar)
            {
                var insertAt = toolbar.Children.IndexOf(ToolsButton);
                toolbar.Children.Insert(insertAt++, CreateDirectToolButton("Device Actions", "\uE756", "DeviceActions", AccessConfigurationToolsMenu));
                toolbar.Children.Insert(insertAt++, CreateDirectToolButton("Analysis & diagnostics", "\uE721", "AnalysisDiagnostics", DiscoveryDiagnosticsToolsMenu));
                toolbar.Children.Insert(insertAt, CreateDirectToolButton("Configuration & planning", "\uE943", "ConfigurationPlanning", configuration));
                ToolsButton.Visibility = Visibility.Collapsed;
            }
        }

        private Button CreateDirectToolButton(string header, string glyph, string tag, MenuItem category)
        {
            var contextMenu = new ContextMenu { Placement = PlacementMode.Bottom };
            foreach (var child in category.Items.Cast<object>().ToList())
            {
                category.Items.Remove(child);
                contextMenu.Items.Add(child);
            }
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                Foreground = (Brush)FindResource("AccentBrush"),
                Margin = new Thickness(0, 0, 7, 0),
            });
            content.Children.Add(new TextBlock { Text = header });
            content.Children.Add(new TextBlock
            {
                Text = "\uE70D",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 9,
                Margin = new Thickness(7, 1, 0, 0),
            });
            var button = new Button
            {
                Content = content,
                ContextMenu = contextMenu,
                Tag = "DirectToolMenu:" + tag,
                ToolTip = "Open " + header,
            };
            button.SetResourceReference(StyleProperty, "CommandButton");
            button.Click += (_, __) =>
            {
                contextMenu.PlacementTarget = button;
                contextMenu.Placement = PlacementMode.Bottom;
                contextMenu.IsOpen = true;
            };
            return button;
        }

        private ItemsControl ApplyContextToolMenuLayout(MenuItem tools)
        {
            if (!UsesCategorizedToolMenu())
                return tools;
            if (ItemsControl.ItemsControlFromItemContainer(tools) is not ItemsControl parent)
                return tools;

            var monitoring = FindContextItem(tools, "ToolMonitoring");
            var diagnostics = FindContextItem(tools, "ToolDiscoveryDiagnostics");
            var actions = FindContextItem(tools, "ToolAccessConfiguration");
            var transfer = FindContextItem(tools, "ToolFileTransfer");
            if (monitoring == null || diagnostics == null || actions == null || transfer == null)
                return parent;

            diagnostics.Header = "Analysis & diagnostics";
            MoveMenuChildren(monitoring, diagnostics, prepend: true);
            tools.Items.Remove(monitoring);
            actions.Header = "Device Actions";
            tools.Items.Remove(transfer);
            actions.Items.Add(new Separator());
            actions.Items.Add(transfer);
            tools.Items.Remove(actions);
            tools.Items.Remove(diagnostics);
            var toolsIndex = parent.Items.IndexOf(tools);
            parent.Items.Remove(tools);
            parent.Items.Insert(toolsIndex, actions);
            parent.Items.Insert(toolsIndex + 1, diagnostics);
            return parent;
        }

        private static void MoveMenuChildren(MenuItem source, MenuItem destination, bool prepend)
        {
            var children = source.Items.Cast<object>().ToList();
            source.Items.Clear();
            var insertAt = prepend ? 0 : destination.Items.Count;
            foreach (var child in children)
                destination.Items.Insert(insertAt++, child);
            if (prepend && children.Count > 0)
                destination.Items.Insert(insertAt, new Separator());
        }

        private static void UpdateToolGroupVisibility(ItemsControl owner, string tag)
        {
            var group = FindContextItem(owner, tag);
            if (group == null) return;
            NormalizeContextSeparators(group);
            group.Visibility = group.Items.OfType<MenuItem>().Any(item => item.Visibility == Visibility.Visible)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private static HashSet<string> LoadPinnedActions()
        {
            var configured = AppSettings.Load().DeviceActionBarActions ?? string.Empty;
            return configured.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        private static void SetContextVisibility(ItemsControl owner, string tag, bool visible)
        {
            var item = FindContextItem(owner, tag);
            if (item != null)
            {
                item.IsEnabled = true;
                item.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private static void NormalizeContextSeparators(ItemsControl owner)
        {
            var hasVisibleItem = false;
            Separator pendingSeparator = null;
            foreach (var entry in owner.Items)
            {
                if (entry is Separator separator)
                {
                    separator.Visibility = Visibility.Collapsed;
                    if (hasVisibleItem) pendingSeparator = separator;
                    continue;
                }
                if (entry is not FrameworkElement element || element.Visibility != Visibility.Visible) continue;
                if (pendingSeparator != null) pendingSeparator.Visibility = Visibility.Visible;
                pendingSeparator = null;
                hasVisibleItem = true;
            }
        }

        private void ContextToolStrip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button) return;
            switch (button.Tag?.ToString())
            {
                case "terminal": ContextConnect_Click(button, e); break;
                case "ping": ContextPing_Click(button, e); break;
                case "traceroute": ContextTraceroute_Click(button, e); break;
                case "web": ContextHttps_Click(button, e); break;
                case "snmp": ContextSnmpChecker_Click(button, e); break;
                case "find-mac": FindMac_Click(button, e); break;
                case "find-ip": FindIp_Click(button, e); break;
                case "transfer": ContextScp_Click(button, e); break;
                case "update": ContextSoftwareUpdate_Click(button, e); break;
                case "save-reboot": SaveReboot_Click(button, e); break;
                case "commands": CommandRunner_Click(button, e); break;
                case "refresh": ContextRefreshDeviceMetadata_Click(button, e); break;
                case "details": ContextDeviceDetails_Click(button, e); break;
            }
            if (button.Parent is FrameworkElement parent
                && LogicalTreeHelper.GetParent(parent) is MenuItem menuItem
                && ItemsControl.ItemsControlFromItemContainer(menuItem) is ContextMenu menu)
                menu.IsOpen = false;
        }

        private void ContextAddFavorite_Click(object sender, RoutedEventArgs e)
        {
            var paths = selectionOrder.Where(item => item != null && !item.IsFavoriteLink)
                .Select(item => item.FilePath).Where(path => File.Exists(path) || Directory.Exists(path)).ToList();
            if (paths.Count == 0 && ContextNode(sender) is SessionNode node && !node.IsFavoriteLink
                && (File.Exists(node.FilePath) || Directory.Exists(node.FilePath))) paths.Add(node.FilePath);
            FavoriteSessionRepository.Add(repository.SessionRoot, paths);
            LoadSessions(SearchBox.Text);
            StatusText.Text = paths.Count == 1 ? "Added to favorites." : paths.Count + " items added to favorites.";
        }

        private void ContextRemoveFavorite_Click(object sender, RoutedEventArgs e)
        {
            var paths = selectionOrder.Where(item => item?.IsFavoriteLink == true).Select(item => item.FilePath).ToList();
            if (paths.Count == 0 && ContextNode(sender) is SessionNode node && node.IsFavoriteLink) paths.Add(node.FilePath);
            FavoriteSessionRepository.Remove(repository.SessionRoot, paths);
            LoadSessions(SearchBox.Text);
            StatusText.Text = paths.Count == 1 ? "Removed from favorites." : paths.Count + " sessions removed from favorites.";
        }

        private async void ContextDeviceDetails_Click(object sender, RoutedEventArgs e)
        {
            var node = selectionOrder.Count == 1 ? selectionOrder[0] : ContextNode(sender);
            if (node == null || node.IsFolder || string.IsNullOrWhiteSpace(node.SnmpProfileId)) return;
            var profiles = SnmpProfileRepository.Load();
            var assigned = profiles.FirstOrDefault(profile => string.Equals(profile.Id, node.SnmpProfileId, StringComparison.OrdinalIgnoreCase));
            if (assigned == null)
            {
                ModernMessageWindow.ShowMessage(this, "Device details", "The assigned SNMP profile no longer exists.", ModernMessageKind.Warning);
                return;
            }
            assigned.UseForDiscovery = true;
            var initial = new SnmpDiscoveredDevice
            {
                Address = node.Host, Name = node.Name, Description = node.SwitchType, SoftwareVersion = node.SoftwareVersion,
                Location = node.SysLocation, Uptime = node.SysUptime, SnmpReadable = true,
                MatchedSnmpProfileId = assigned.Id, MatchedSnmpProfileName = assigned.Name
            };
            async Task<SnmpDiscoveredDevice> ReadDevice(CancellationToken token, IProgress<string> progress)
            {
                using var route = RelayOperationContext.ForHost(node.Host, node.FilePath);
                var values = await Task.Run(() => SnmpTopologyDiscoveryService.DiscoverAsync(
                    SnmpTopologyDiscoveryService.ParseTargets(node.Host), new List<SnmpProfile> { assigned },
                    progress, token, 0, null, SnmpTopologyDiscoveryService.ParseTargets(node.Host).ToDictionary(address => address.ToString(), _ => assigned.Id), excludedAddresses: null, includeForwardingDatabase: true));
                var refreshed = values.FirstOrDefault(value => string.Equals(value.Address, node.Host, StringComparison.OrdinalIgnoreCase)) ?? values.FirstOrDefault();
                if (refreshed == null || !refreshed.SnmpReadable) throw new InvalidOperationException("The device did not answer with the assigned SNMP profile.");
                refreshed.MatchedSnmpProfileId = assigned.Id;
                refreshed.MatchedSnmpProfileName = assigned.Name;
                return refreshed;
            }
            Task<SnmpDiscoveredDevice> Refresh() => ReadDevice(CancellationToken.None, new Progress<string>(_ => { }));

            using var cancellation = new CancellationTokenSource();
            var activity = new MigrationProgressWindow(
                "Device details",
                "Loading device details",
                $"Reading current information from {node.Name} using SNMP…")
            {
                Owner = this,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Topmost = true
            };
            var activityClosed = false;
            void CloseActivity()
            {
                if (activityClosed) return;
                activityClosed = true;
                activity.Topmost = false;
                activity.CloseWhenComplete();
                Activate();
                Focus();
            }
            activity.EnableCancellation(cancellation.Cancel);
            activity.Show();
            activity.Activate();
            activity.Focus();
            var loadProgress = new Progress<string>(message =>
            {
                if (activityClosed || string.IsNullOrWhiteSpace(message)) return;
                var parts = message.Split('|');
                var display = parts.Length == 5 && parts[0] == "STATS"
                    ? $"Reading SNMP data… {parts[1]} checked, {parts[2]} responding"
                    : parts.Length == 6 && parts[0] == "FINALSTATS"
                        ? "Preparing device details…"
                        : message;
                activity.UpdateStatus(display);
            });
            try
            {
                var loaded = await ReadDevice(cancellation.Token, loadProgress);
                CloseActivity();
                new TopologyDeviceDetailsWindow(loaded, Refresh, refreshOnLoad: false).Show();
            }
            catch (OperationCanceledException)
            {
                CloseActivity();
                StatusText.Text = "Loading device details cancelled.";
            }
            catch (Exception ex)
            {
                CloseActivity();
                ModernMessageWindow.ShowMessage(this, "Device details", ex.Message, ModernMessageKind.Error);
            }
            finally
            {
                CloseActivity();
            }
        }
        private void ContextConnect_Click(object sender, RoutedEventArgs e) => LaunchSelected(null);
        private void DetailLaunch_Click(object sender, RoutedEventArgs e) => LaunchSelected(string.IsNullOrWhiteSpace(DetailContainingWindow.Text) ? "ACLI" : DetailContainingWindow.Text.Trim());
        private void DetailContainingWindow_DropDownOpened(object sender, EventArgs e)
        {
            var current = string.IsNullOrWhiteSpace(DetailContainingWindow.Text) ? "ACLI" : DetailContainingWindow.Text;
            var configured = (AppSettings.Load().ContainingWindows ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            var running = Process.GetProcessesByName("Console").Select(process => { try { return process.MainWindowTitle; } catch { return ""; } }).Where(title => !string.IsNullOrWhiteSpace(title));
            var names = new[] { "ACLI" }.Concat(configured).Concat(running).Concat(IntegratedTerminalService.OpenWindowNames).Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => string.Equals(name, "ACLI", StringComparison.OrdinalIgnoreCase) ? "" : name).ToList();
            DetailContainingWindow.ItemsSource = names;
            DetailContainingWindow.Text = current;
        }
        private void ContextLaunch_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            var launch = sender as MenuItem;
            var node = selectedNodes.FirstOrDefault(item => !item.IsFolder) ?? launch?.DataContext as SessionNode;
            if (launch == null || node == null || node.IsFolder) return;
            if (launch.Items.Count > 0 && launch.Items[0] is MenuItem defaultItem)
            {
                var selectedSessions = selectedNodes.Where(item => !item.IsFolder).ToList();
                var defaultName = selectedSessions.Count > 1 ? "session settings / default" : ResolveContainingWindow(node, null);
                defaultItem.Header = "Session/default window (" + defaultName + ")";
            }
            while (launch.Items.Count > 3) launch.Items.RemoveAt(3);
            var configured = (AppSettings.Load().ContainingWindows ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            var running = Process.GetProcessesByName("Console").Select(process =>
            {
                try { return process.MainWindowTitle; } catch { return ""; }
            }).Where(title => !string.IsNullOrWhiteSpace(title));
            foreach (var windowName in configured.Concat(running).Concat(IntegratedTerminalService.OpenWindowNames).Where(name => !string.Equals(name, "ACLI", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name))
            {
                var item = new MenuItem { Header = windowName, DataContext = node };
                item.Click += (_, __) => LaunchSelected(windowName);
                launch.Items.Add(item);
            }
        }
        private void ContextLaunchName_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            var input = sender as TextBox;
            if (!selectedNodes.Any(node => !node.IsFolder) || string.IsNullOrWhiteSpace(input?.Text)) return;
            LaunchSelected(input.Text.Trim());
            e.Handled = true;
            DependencyObject current = input;
            while (current != null && !(current is ContextMenu)) current = VisualTreeHelper.GetParent(current);
            if (current is ContextMenu menu) menu.IsOpen = false;
        }
        private void ContextNewSession_Click(object sender, RoutedEventArgs e) => OpenSessionEditor(null, ContextNode(sender));
        private void RootNewFolder_Click(object sender, RoutedEventArgs e) => CreateFolder(repository.SessionRoot);
        private void ContextNewFolder_Click(object sender, RoutedEventArgs e)
        {
            var node = ContextNode(sender);
            if (node?.IsFavoriteContainer == true)
            {
                CreateFavoriteFolder(node);
                return;
            }
            var parent = node == null ? repository.SessionRoot : node.IsFolder ? node.FilePath : Path.GetDirectoryName(node.FilePath);
            CreateFolder(parent);
        }
        private void CreateFavoriteFolder(SessionNode parent)
        {
            try
            {
                var prompt = new TextPromptWindow(LocalizationService.Text("New folder"), LocalizationService.Text("Folder name"), LocalizationService.Text("New folder")) { Owner = this };
                if (prompt.ShowDialog() != true || string.IsNullOrWhiteSpace(prompt.Value)) return;
                FavoriteSessionRepository.CreateFolder(repository.SessionRoot, prompt.Value, parent.IsFavoriteSubfolder ? parent.FavoriteFolderId : null);
                LoadSessions(SearchBox.Text);
                StatusText.Text = "Favorite folder created.";
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Favorites", ex.Message, ModernMessageKind.Error); }
        }
        private void CreateFolder(string parent)
        {
            try
            {
                Directory.CreateDirectory(parent);
                var prompt = new TextPromptWindow(LocalizationService.Text("New folder"), LocalizationService.Text("Folder name"), LocalizationService.Text("New folder")) { Owner = this };
                if (prompt.ShowDialog() != true) return;
                var name = prompt.Value;
                var target = Path.Combine(parent, name);
                for (var number = 2; Directory.Exists(target); number++) target = Path.Combine(parent, name + " " + number);
                Directory.CreateDirectory(target);
                LoadSessions(SearchBox.Text);
                StatusText.Text = LocalizationService.Format("FolderCreated");
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("New folder"), ex.Message, ModernMessageKind.Error); }
        }
        private List<SessionNode> ResolveRunTargets(object sender)
        {
            var context = ContextNode(sender);
            if (context?.IsFolder == true)
            {
                // Right-clicking an already selected folder must retain the complete
                // multi-selection. Expand every selected folder recursively and keep
                // explicitly selected sessions as well. NodeCard_RightClick clears the
                // selection first when the clicked folder was not selected, so that
                // case naturally continues to target only the clicked folder.
                var selectedScope = selectedNodes.Contains(context)
                    ? selectionOrder.Where(node => node != null && selectedNodes.Contains(node)).ToList()
                    : new List<SessionNode> { context };
                return selectedScope
                    .SelectMany(node => node.IsFolder ? FlattenSessions(node) : new[] { node })
                    .Where(node => node != null && !node.IsFolder)
                    .Distinct()
                    .ToList();
            }

            var targets = selectionOrder.Where(node => node != null && !node.IsFolder && selectedNodes.Contains(node)).Distinct().ToList();
            if (context != null && !context.IsFolder && !targets.Contains(context)) targets = new List<SessionNode> { context };
            if (targets.Count == 0 && selected != null && !selected.IsFolder) targets.Add(selected);
            return targets;
        }

        private List<SessionNode> ResolveFindScopeNodes(object sender)
        {
            var context = ContextNode(sender);
            if (context != null && selectedNodes.Contains(context))
                return selectionOrder.Where(node => node != null && selectedNodes.Contains(node)).Distinct().ToList();
            if (context != null) return new List<SessionNode> { context };
            var selectedScope = selectionOrder.Where(node => node != null && selectedNodes.Contains(node)).Distinct().ToList();
            if (selectedScope.Count == 0 && selected != null) selectedScope.Add(selected);
            return selectedScope;
        }

        private bool ConfirmBulkRun(string action, int count)
        {
            if (count <= 10) return count > 0;
            var message = LocalizationService.Format("ConfirmBulkRunMessage", LocalizationService.Text(action), count);
            return ModernMessageWindow.Confirm(this, LocalizationService.Text("Start multiple actions?"), message,
                LocalizationService.Text("Continue"), ModernMessageKind.Question);
        }

        private bool ConfirmSaveReboot(IReadOnlyList<SessionNode> targets)
        {
            if (targets == null || targets.Count == 0) return false;
            var preview = string.Join(Environment.NewLine, targets
                .Take(8)
                .Select(node => "• " + (string.IsNullOrWhiteSpace(node.Name) ? node.Host : node.Name)
                    + (string.IsNullOrWhiteSpace(node.Host) ? string.Empty : " (" + node.Host + ")")));
            if (targets.Count > 8)
                preview += Environment.NewLine + $"• … and {targets.Count - 8} more device(s)";
            var message = $"This will save the running configuration and immediately reboot {targets.Count} selected device(s)."
                + Environment.NewLine
                + "The ping monitor and command execution will start only after you confirm this action."
                + Environment.NewLine + Environment.NewLine
                + preview
                + Environment.NewLine + Environment.NewLine
                + "Do you really want to continue?";
            return ModernMessageWindow.Confirm(
                this,
                "Confirm Save & Reboot",
                message,
                "Save & Reboot",
                ModernMessageKind.Warning);
        }

        private async void ContextHttps_Click(object sender, RoutedEventArgs e)
        {
            var targets = ResolveRunTargets(sender).Where(node => !string.IsNullOrWhiteSpace(node.Host)).ToList();
            if (!ConfirmBulkRun("Web", targets.Count)) return;
            foreach (var target in targets)
            {
                try
                {
                    var scheme = string.Equals(target.WebProtocol, "http", StringComparison.OrdinalIgnoreCase) ? "http" : "https";
                    var defaultPort = scheme == "http" ? 80 : 443;
                    var port = target.HttpsPort is >= 1 and <= 65535 ? target.HttpsPort : defaultPort;
                    var address = await RelayWebProxy.ResolveAsync(scheme, target.Host, port, target.FilePath, default);
                    Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
                }
                catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Web", ex.Message, ModernMessageKind.Error); break; }
                if (targets.Count > 1) await Task.Delay(120);
            }
        }

        private async void ContextRefreshDeviceMetadata_Click(object sender, RoutedEventArgs e)
        {
            var targets = ResolveRunTargets(sender)
                .Where(node => node != null && !node.IsFolder && !string.IsNullOrWhiteSpace(node.Host) && !string.IsNullOrWhiteSpace(node.SnmpProfileId))
                .Distinct()
                .ToList();
            if (targets.Count == 0) return;
            var previousNames = targets.ToDictionary(node => node, node => node.Name);

            using var cancellation = new CancellationTokenSource();
            var activity = new MigrationProgressWindow(
                "Refresh device information",
                "Reading device information",
                "Name, device type, software version, location and system uptime are being loaded using SNMP.")
            {
                Owner = this,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Topmost = true
            };
            activity.EnableCancellation(cancellation.Cancel);
            activity.Show();
            activity.Activate();
            var activityClosed = false;
            void CloseActivity()
            {
                if (activityClosed) return;
                activityClosed = true;
                activity.Topmost = false;
                activity.CloseWhenComplete();
                Activate();
                Focus();
            }
            var progress = new Progress<string>(message =>
            {
                StatusText.Text = message;
                if (!activityClosed) activity.UpdateStatus(message);
            });

            try
            {
                var result = await SessionMetadataRefreshService.RefreshAsync(targets, progress, cancellation.Token);
                foreach (var target in targets)
                    SessionMetadataRefreshService.PreserveSessionName(target, previousNames[target]);
                LoadSessions(SearchBox.Text);
                var message = result.Errors.Count == 0
                    ? $"{result.Updated} of {result.Requested} device(s) updated successfully."
                    : $"{result.Updated} of {result.Requested} device(s) updated. {result.Errors.Count} failed.\n\n" + string.Join("\n", result.Errors.Take(8));
                StatusText.Text = message.Split('\n')[0];
                CloseActivity();
                ModernMessageWindow.ShowMessage(this, "Refresh device information", message,
                    result.Errors.Count == 0 ? ModernMessageKind.Information : ModernMessageKind.Warning);
            }
            catch (OperationCanceledException)
            {
                CloseActivity();
                StatusText.Text = "Device information refresh cancelled.";
            }
            catch (Exception ex)
            {
                CloseActivity();
                ModernMessageWindow.ShowMessage(this, "Refresh device information", ex.Message, ModernMessageKind.Error);
            }
            finally
            {
                CloseActivity();
            }
        }
        private void ContextPing_Click(object sender, RoutedEventArgs e)
        {
            var targets = ResolveRunTargets(sender).Where(node => !string.IsNullOrWhiteSpace(node.Host)).ToList();
            if (!ConfirmBulkRun("Ping", targets.Count)) return;
            if (targets.Count > 0) PingMonitorWindow.ShowTargets(this, targets);
        }
        private void ContextTraceroute_Click(object sender, RoutedEventArgs e)
        {
            var targets = ResolveRunTargets(sender).Where(node => !string.IsNullOrWhiteSpace(node.Host)).ToList();
            if (!ConfirmBulkRun("Traceroute", targets.Count)) return;
            if (targets.Count > 0) PingMonitorWindow.ShowTracerouteTargets(this, targets);
        }
        private void ContextScp_Click(object sender,RoutedEventArgs e)
        {
            var targets=ResolveRunTargets(sender);
            if(targets.Count==0)
            {
                ScpFileTransferWindow.PromptDirectConnection(this);
                return;
            }
            var sshTargets=targets.Where(node=>node.Protocol==1).ToList();
            if(sshTargets.Count==0){ModernMessageWindow.ShowMessage(this,LocalizationService.Text("File Transfer"),LocalizationService.Text("File Transfer is available for SSH sessions."),ModernMessageKind.Warning);return;}
            if(!ConfirmBulkRun("File Transfer",sshTargets.Count))return;
            ScpFileTransferWindow.ShowSessions(this,sshTargets);
        }
        private void ContextSoftwareUpdate_Click(object sender, RoutedEventArgs e)
        {
            var targets = ResolveRunTargets(sender)
                .Where(SupportsFabricEngineCli)
                .Distinct()
                .ToList();
            if (targets.Count == 0)
            {
                ModernMessageWindow.ShowMessage(this, "Software Update", "Select at least one SSH device. Software Update supports Fabric Engine and VSP switches.", ModernMessageKind.Warning);
                return;
            }
            if (!ConfirmBulkRun("Software Update", targets.Count)) return;
            var updateWindow = new SoftwareUpdateWindow(targets);
            updateWindow.Show();
            updateWindow.Activate();
        }
        private void CommandRunner_Click(object sender, RoutedEventArgs e)
        {
            var targets = ResolveRunTargets(sender)
                .Where(node => node != null && !node.IsFolder && (node.Protocol == 0 || node.Protocol == 1) && !string.IsNullOrWhiteSpace(node.Host))
                .Distinct()
                .ToList();
            if (targets.Count == 0)
            {
                ModernMessageWindow.ShowMessage(this, "Command Runner", "Select at least one SSH or Telnet device.", ModernMessageKind.Warning);
                return;
            }
            if (!ConfirmBulkRun("Command Runner", targets.Count)) return;
            var runner = new CommandRunnerWindow(targets);
            runner.Show();
            runner.Activate();
        }
        private void FindMac_Click(object sender, RoutedEventArgs e)
        {
            var selectedScopes = ResolveFindScopeNodes(sender);
            var targets = ResolveRunTargets(sender)
                .Where(node => node != null && !node.IsFolder && (node.Protocol == 0 || node.Protocol == 1) && !string.IsNullOrWhiteSpace(node.Host))
                .Distinct()
                .ToList();
            var allSessions = FlattenNodes(unfilteredSessionNodes)
                .Where(node => node != null && !node.IsFolder && !node.IsFavoriteLink && (node.Protocol == 0 || node.Protocol == 1) && !string.IsNullOrWhiteSpace(node.Host))
                .Distinct()
                .ToList();
            var window = new FindMacWindow(targets, allSessions, this, false, selectedScopes);
            window.Show();
            window.Activate();
        }
        private void FindIp_Click(object sender, RoutedEventArgs e)
        {
            var selectedScopes = ResolveFindScopeNodes(sender);
            var targets = ResolveRunTargets(sender)
                .Where(node => node != null && !node.IsFolder && (node.Protocol == 0 || node.Protocol == 1) && !string.IsNullOrWhiteSpace(node.Host))
                .Distinct()
                .ToList();
            var allSessions = FlattenNodes(unfilteredSessionNodes)
                .Where(node => node != null && !node.IsFolder && !node.IsFavoriteLink && (node.Protocol == 0 || node.Protocol == 1) && !string.IsNullOrWhiteSpace(node.Host))
                .Distinct()
                .ToList();
            var window = new FindMacWindow(targets, allSessions, this, true, selectedScopes);
            window.Show();
            window.Activate();
        }
        private void SaveReboot_Click(object sender, RoutedEventArgs e)
        {
            var targets = ResolveRunTargets(sender)
                .Where(SupportsFabricEngineFileTransfer)
                .Distinct()
                .ToList();
            if (targets.Count == 0)
            {
                ModernMessageWindow.ShowMessage(this, "Save & Reboot", "Select at least one Fabric Engine or VOSS SSH/Telnet device.", ModernMessageKind.Warning);
                return;
            }
            if (!ConfirmSaveReboot(targets)) return;

            // Start reachability monitoring first so the reboot transition is visible from the beginning.
            PingMonitorWindow.ShowSaveRebootTargets(this, targets);
            var runner = new CommandRunnerWindow(
                targets,
                "Save & Reboot",
                "Save the configuration, reboot the selected devices and monitor their reachability",
                "enable\r\nsave config\r\nreset -y",
                true);
            runner.Show();
            runner.Activate();
        }
        private async void ContextScpUpload_Click(object sender,RoutedEventArgs e)
        {
            var targets=ResolveRunTargets(sender);
            var sshTargets=targets.Where(SupportsFabricEngineFileTransfer).Distinct().ToList();
            if(sshTargets.Count==0){ModernMessageWindow.ShowMessage(this,"File Transfer","Upload is available only for Fabric Engine or VOSS SSH devices.",ModernMessageKind.Warning);return;}
            var dialog=new BulkFileUploadWindow{Owner=this};
            if(dialog.ShowDialog()!=true||dialog.Request==null)return;
            if(!ConfirmBulkRun("Upload",sshTargets.Count))return;
            await ScpFileTransferWindow.ShowSessionsAndUploadAsync(this,sshTargets,dialog.Request.LocalFile,dialog.Request.DestinationPath);
        }
        private async void ContextScpDownload_Click(object sender,RoutedEventArgs e)
        {
            var targets=ResolveRunTargets(sender);
            var sshTargets=targets.Where(SupportsFabricEngineFileTransfer).Distinct().ToList();
            if(sshTargets.Count==0){ModernMessageWindow.ShowMessage(this,"File Transfer","Download is available only for Fabric Engine or VOSS SSH devices.",ModernMessageKind.Warning);return;}
            if(!ConfirmBulkRun("Download",sshTargets.Count))return;
            var dialog=new BulkFileDownloadWindow{Owner=this};if(dialog.ShowDialog()!=true)return;
            await BulkDownloadProgressWindow.ShowAsync(this,sshTargets,dialog.Request);
        }

        private static bool SupportsFabricEngineFileTransfer(SessionNode node)
        {
            if (node == null || node.IsFolder || node.Protocol != 1 || string.IsNullOrWhiteSpace(node.Host)) return false;
            var identity = ((node.SwitchType ?? string.Empty) + " " + (node.SoftwareVersion ?? string.Empty)).ToUpperInvariant();
            if (identity.Contains("FABRICENGINE") || identity.Contains("FABRIC ENGINE") || identity.Contains("VOSS") || identity.Contains("VSP")) return true;
            var families = new[] { "4220", "4900", "5320", "5420", "5520", "5720", "7400", "7520", "7720" };
            return families.Any(family => identity.Split(new[] { ' ', '-', '_', '/', '(', ')' }, StringSplitOptions.RemoveEmptyEntries).Any(part => string.Equals(part, family, StringComparison.OrdinalIgnoreCase)));
        }

        private static bool SupportsFabricEngineCli(SessionNode node)
        {
            if (node == null || node.IsFolder || (node.Protocol != 0 && node.Protocol != 1) || string.IsNullOrWhiteSpace(node.Host)) return false;
            var identity = ((node.SwitchType ?? string.Empty) + " " + (node.SoftwareVersion ?? string.Empty)).ToUpperInvariant();
            if (identity.Contains("FABRICENGINE") || identity.Contains("FABRIC ENGINE") || identity.Contains("VOSS") || identity.Contains("VSP")) return true;
            var families = new[] { "4220", "4900", "5320", "5420", "5520", "5720", "7400", "7520", "7720" };
            return families.Any(family => identity.Split(new[] { ' ', '-', '_', '/', '(', ')' }, StringSplitOptions.RemoveEmptyEntries)
                .Any(part => string.Equals(part, family, StringComparison.OrdinalIgnoreCase)));
        }
        private void RunForNode(SessionNode node, string command, bool? ping)
        {
            if (node == null || node.IsFolder || string.IsNullOrWhiteSpace(node.Host)) return;
            try
            {
                var info = ping == true
                    ? new ProcessStartInfo(command, "-t " + node.Host) { UseShellExecute = true }
                    : new ProcessStartInfo(command + node.Host) { UseShellExecute = true };
                Process.Start(info);
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Run", ex.Message, ModernMessageKind.Error); }
        }
        private void ContextEdit_Click(object sender, RoutedEventArgs e)
        {
            EditNode(ContextNode(sender));
        }

        private void ContextSequentialPorts_Click(object sender, RoutedEventArgs e)
        {
            var sessions = ResolveRunTargets(sender);
            if (sessions.Count < 2) return;
            var dialog = new SequentialPortWindow(sessions) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            var originals = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            try
            {
                for (var index = 0; index < sessions.Count; index++)
                {
                    var node = sessions[index];
                    var lines = File.ReadAllLines(node.FilePath, System.Text.Encoding.Default); originals[node.FilePath] = lines;
                    var replacement = "port=" + (dialog.StartPort + index); var found = false;
                    for (var line = 0; line < lines.Length; line++) if (lines[line].StartsWith("port=", StringComparison.OrdinalIgnoreCase)) { lines[line] = replacement; found = true; break; }
                    if (!found) lines = lines.Concat(new[] { replacement }).ToArray();
                    File.WriteAllLines(node.FilePath, lines, System.Text.Encoding.Default);
                }
                LoadSessions(SearchBox.Text);
                StatusText.Text = LocalizationService.Format("SequentialPortsUpdated", sessions.Count, dialog.StartPort, dialog.StartPort + sessions.Count - 1);
            }
            catch (Exception ex)
            {
                foreach (var original in originals) try { File.WriteAllLines(original.Key, original.Value, System.Text.Encoding.Default); } catch { }
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Update sequential ports"), LocalizationService.Format("SequentialPortsFailed", ex.Message), ModernMessageKind.Error);
                LoadSessions(SearchBox.Text);
            }
        }

        private void ContextBulkEdit_Click(object sender, RoutedEventArgs e)
        {
            var sessions = ResolveRunTargets(sender);
            if (sessions.Count < 2) return;
            var dialog = new BulkSessionEditWindow(sessions) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            var originals = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var node in sessions) originals[node.FilePath] = File.ReadAllLines(node.FilePath, System.Text.Encoding.Default);
                foreach (var node in sessions)
                {
                    var lines = originals[node.FilePath].ToArray();
                    if (dialog.ChangeProtocol) lines = SetIniValue(lines, "prot", dialog.Protocol.ToString(CultureInfo.InvariantCulture));
                    if (dialog.ChangeHost) lines = SetIniValue(lines, "host", dialog.Host);
                    if (dialog.ChangePort) lines = SetIniValue(lines, "port", dialog.Port.ToString(CultureInfo.InvariantCulture));
                    if (dialog.ChangeDeviceType) lines = SetIniValue(lines, "switchtype", dialog.DeviceType);
                    if (dialog.ChangeInteractive) lines = SetIniValue(lines, "interactive", dialog.Interactive.ToString());
                    if (dialog.ChangeSockets) lines = SetIniValue(lines, "sockets", dialog.Sockets);
                    if (dialog.ChangeContainingWindow) lines = SetIniValue(lines, "containingwindow", dialog.ContainingWindow);
                    if (dialog.ChangeConnectionRoute) lines = SetIniValue(lines, "connectionroute", dialog.ConnectionRoute);
                    if (dialog.AuthenticationMode == "profile")
                    {
                        lines = SetIniValue(lines, "profile", dialog.SelectedProfile.Id.ToString(CultureInfo.InvariantCulture));
                        lines = SetIniValue(lines, "username", ""); lines = SetIniValue(lines, "password", "");
                    }
                    else if (dialog.AuthenticationMode == "direct")
                    {
                        lines = SetIniValue(lines, "profile", "0"); lines = SetIniValue(lines, "username", dialog.Username);
                        lines = SetIniValue(lines, "password", ProfileRepository.EncryptPassword(dialog.Password));
                    }
                    File.WriteAllLines(node.FilePath, lines, System.Text.Encoding.Default);
                }
                LoadSessions(SearchBox.Text);
                StatusText.Text = LocalizationService.Format("BulkEditUpdated", sessions.Count);
            }
            catch (Exception ex)
            {
                foreach (var original in originals) try { File.WriteAllLines(original.Key, original.Value, System.Text.Encoding.Default); } catch { }
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Edit selected sessions"), LocalizationService.Format("BulkEditFailed", ex.Message), ModernMessageKind.Error);
                LoadSessions(SearchBox.Text);
            }
        }

        private static string[] SetIniValue(string[] lines, string key, string value)
        {
            for (var index = 0; index < lines.Length; index++)
            {
                if (!lines[index].StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)) continue;
                lines[index] = key + "=" + (value ?? ""); return lines;
            }
            return lines.Concat(new[] { key + "=" + (value ?? "") }).ToArray();
        }

        private void EditNode(SessionNode node)
        {
            if (node == null) return;
            if (node.IsFavoriteSubfolder)
            {
                var favoritePrompt = new TextPromptWindow(LocalizationService.Text("Edit folder"), LocalizationService.Text("Folder name"), node.Name) { Owner = this };
                if (favoritePrompt.ShowDialog() != true || string.IsNullOrWhiteSpace(favoritePrompt.Value)) return;
                FavoriteSessionRepository.RenameFolder(repository.SessionRoot, node.FavoriteFolderId, favoritePrompt.Value);
                LoadSessions(SearchBox.Text);
                StatusText.Text = "Favorite folder renamed.";
                return;
            }
            if (!node.IsFolder) { OpenSessionEditor(node, null); return; }
            var originalRoute = FolderSettingsRepository.Load(node.FilePath).ConnectionRoute;
            var prompt = new FolderSettingsWindow(node.Name, node.TopologyPollingIntervalMinutes, node.InheritedTopologyPollingIntervalMinutes, originalRoute) { Owner = this };
            if (prompt.ShowDialog() != true) return;
            var nameChanged = !prompt.FolderName.Equals(node.Name, StringComparison.Ordinal);
            var pollingChanged = prompt.PollingIntervalMinutes != node.TopologyPollingIntervalMinutes;
            var routeChanged = !string.Equals(prompt.ConnectionRoute, originalRoute, StringComparison.OrdinalIgnoreCase);
            if (!nameChanged && !pollingChanged && !routeChanged) return;
            var oldPath = node.FilePath;
            var newPath = nameChanged ? Path.Combine(Path.GetDirectoryName(oldPath), prompt.FolderName) : oldPath;
            try
            {
                var profiles = XiqProfileRepository.Load();
                var linked = profiles.FirstOrDefault(profile => Path.GetFullPath(XiqProfilePath.Resolve(repository.SessionRoot, profile.Path)).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Equals(Path.GetFullPath(oldPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase));
                var fabricProfiles=FabricNavigatorProfileRepository.Load();
                var fabricLinked=fabricProfiles.FirstOrDefault(profile=>Path.GetFullPath(XiqProfilePath.Resolve(repository.SessionRoot,profile.Path)).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar).Equals(Path.GetFullPath(oldPath).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar),StringComparison.OrdinalIgnoreCase));
                if (nameChanged)
                {
                    Directory.Move(oldPath, newPath);
                    if (linked != null) { linked.Path = XiqProfilePath.Relative(repository.SessionRoot, newPath); XiqProfileRepository.Save(profiles); }
                    if(fabricLinked!=null){fabricLinked.Path=XiqProfilePath.Relative(repository.SessionRoot,newPath);FabricNavigatorProfileRepository.Save(fabricProfiles);}
                }
                FolderSettingsRepository.Save(newPath, new FolderSettings { TopologyPollingIntervalMinutes = prompt.PollingIntervalMinutes, ConnectionRoute = prompt.ConnectionRoute });
                LoadSessions(SearchBox.Text);
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Folder settings", ex.Message, ModernMessageKind.Error); }
        }
        private void ContextClone_Click(object sender, RoutedEventArgs e)
        {
            var node = ContextNode(sender); if (node == null || node.IsFolder) return;
            try
            {
                var directory = Path.GetDirectoryName(node.FilePath);
                var originalName = string.IsNullOrWhiteSpace(node.Name) ? Path.GetFileNameWithoutExtension(node.FilePath) : node.Name.Trim();
                var baseName = originalName + " - copy";
                var name = baseName;
                var target = Path.Combine(directory, SafePath(name) + ".ini");
                for (var number = 2; File.Exists(target); number++)
                {
                    name = baseName + " " + number;
                    target = Path.Combine(directory, SafePath(name) + ".ini");
                }
                var clone = new SessionNode { Name = name, FilePath = node.FilePath, Host = node.Host, Port = node.Port, HttpsPort = node.HttpsPort, WebProtocol = node.WebProtocol, Protocol = node.Protocol, SwitchType = node.SwitchType, SoftwareVersion = node.SoftwareVersion, SysUptime = node.SysUptime, SysLocation = node.SysLocation, ContainingWindow = node.ContainingWindow, DeviceIcon = node.DeviceIcon };
                var dialog = new SessionEditorWindow(clone, null, true) { Owner = this };
                if (dialog.ShowDialog() == true) LoadSessions(SearchBox.Text);
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "Clone", ex.Message, ModernMessageKind.Error); }
        }
        private void ContextDelete_Click(object sender, RoutedEventArgs e)
        {
            var contextNode = ContextNode(sender);
            if (contextNode?.IsFavoriteSubfolder == true)
            {
                var message = "Delete the favorite folder '" + contextNode.Name + "'? Its contained favorites and subfolders will be moved one level upward.";
                if (!ModernMessageWindow.Confirm(this, "Delete favorite folder", message, LocalizationService.Text("Delete"), ModernMessageKind.Question)) return;
                FavoriteSessionRepository.DeleteFolder(repository.SessionRoot, contextNode.FavoriteFolderId);
                LoadSessions(SearchBox.Text);
                StatusText.Text = "Favorite folder deleted; contained favorites were retained.";
                return;
            }
            var targets = selectedNodes.Count > 0 ? selectedNodes.ToList() : new List<SessionNode> { ContextNode(sender) }; targets.RemoveAll(item => item == null); if (targets.Count == 0) return;
            targets = targets.Where(item => !targets.Any(parent => parent != item && parent.IsFolder && IsInside(item.FilePath, parent.FilePath))).ToList();
            if (new DeleteConfirmationWindow(targets) { Owner = this }.ShowDialog() != true) return;
            try { foreach (var node in targets.OrderByDescending(item => item.FilePath?.Length ?? 0)) { if (node.IsFolder) { if (Directory.Exists(node.FilePath)) Directory.Delete(node.FilePath,true); } else if (File.Exists(node.FilePath)) File.Delete(node.FilePath); } LoadSessions(SearchBox.Text); } catch(Exception ex){ModernMessageWindow.ShowMessage(this,"Delete",ex.Message,ModernMessageKind.Error);}
        }
        private static bool IsInside(string path, string folder)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(folder)) return false;
            try { return Path.GetFullPath(path).StartsWith(Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }
        private async void ContextResync_Click(object sender, RoutedEventArgs e)
        {
            if (xiqResyncRunning) return;
            var node = ContextNode(sender) ?? selected; var profile = ResolveExactXiqProfile(node);
            if (profile == null) { ModernMessageWindow.ShowMessage(this, LocalizationService.Xiq("Synchronization"), LocalizationService.Xiq("NoProfile")); return; }
            MigrationProgressWindow activity = null;
            using var cancellation = new CancellationTokenSource();
            try
            {
                xiqResyncRunning = true; Mouse.OverrideCursor = Cursors.Wait;
                activity = new MigrationProgressWindow(LocalizationService.Xiq("Synchronization"), LocalizationService.Xiq("Synchronizing"), LocalizationService.Xiq("Contacting")) { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner };
                activity.EnableCancellation(cancellation.Cancel);
                activity.Show(); activity.Activate(); activity.Focus();
                var progress = new Progress<string>(message => { StatusText.Text = "XIQ-SE: " + message; activity?.UpdateStatus(message); });
                var result = await XiqImportService.ImportAsync(profile, progress, cancellation.Token);
                SaveXiqLastSync(profile);
                LoadSessions(SearchBox.Text); StatusText.Text = ResyncResultText(result.Imported, result.Skipped);
            }
            catch (OperationCanceledException) { StatusText.Text = LocalizationService.Format("XiqResyncCancelled"); }
            catch (Exception ex) { StatusText.Text = ResyncFailurePrefix() + ex.Message; activity?.CloseWhenComplete(); activity = null; Activate(); ModernMessageWindow.ShowMessage(this, LocalizationService.Xiq("Synchronization"), ex.Message, ModernMessageKind.Error); }
            finally { activity?.CloseWhenComplete(); xiqResyncRunning = false; Mouse.OverrideCursor = null; }
        }
        private async void ContextFabricResync_Click(object sender,RoutedEventArgs e)
        {
            if(xiqResyncRunning)return;var node=ContextNode(sender)??selected;var profile=ResolveExactFabricNavigatorProfile(node);
            if(profile==null){ModernMessageWindow.ShowMessage(this,"FabricNavigator synchronization","No FabricNavigator profile is linked to this folder.");return;}
            MigrationProgressWindow activity=null;using var cancellation=new CancellationTokenSource();
            try
            {
                xiqResyncRunning=true;Mouse.OverrideCursor=Cursors.Wait;
                activity=new MigrationProgressWindow("FabricNavigator synchronization","Synchronizing with FabricNavigator","Connecting to FabricNavigator…"){Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner};
                activity.EnableCancellation(cancellation.Cancel);activity.Show();activity.Activate();activity.Focus();
                var progress=new Progress<string>(message=>{StatusText.Text="FabricNavigator: "+message;activity?.UpdateStatus(message);});
                var result=await FabricNavigatorImportService.ImportAsync(profile,progress,cancellation.Token);SaveFabricNavigatorLastSync(profile);LoadSessions(SearchBox.Text);
                StatusText.Text="FabricNavigator synchronization completed: "+result.Imported+" sessions imported, "+result.Skipped+" skipped.";
            }
            catch(OperationCanceledException){StatusText.Text="FabricNavigator synchronization was cancelled.";}
            catch(Exception ex){activity?.CloseWhenComplete();activity=null;Activate();ModernMessageWindow.ShowMessage(this,"FabricNavigator synchronization",ex.Message,ModernMessageKind.Error);}
            finally{activity?.CloseWhenComplete();xiqResyncRunning=false;Mouse.OverrideCursor=null;}
        }
        private void SaveFabricNavigatorLastSync(FabricNavigatorProfile profile)
        {
            var profiles=FabricNavigatorProfileRepository.Load();var match=profiles.FirstOrDefault(item=>string.Equals(item.Server,profile.Server,StringComparison.OrdinalIgnoreCase)&&string.Equals(XiqProfilePath.Resolve(repository.SessionRoot,item.Path),XiqProfilePath.Resolve(repository.SessionRoot,profile.Path),StringComparison.OrdinalIgnoreCase));if(match==null)return;match.LastSyncUtc=DateTime.UtcNow;profile.LastSyncUtc=match.LastSyncUtc;FabricNavigatorProfileRepository.Save(profiles);
        }
        private void SaveXiqLastSync(XiqProfile profile)
        {
            var profiles=XiqProfileRepository.Load();var match=profiles.FirstOrDefault(item=>string.Equals(item.IP,profile.IP,StringComparison.OrdinalIgnoreCase)&&string.Equals(XiqProfilePath.Resolve(repository.SessionRoot,item.Path),XiqProfilePath.Resolve(repository.SessionRoot,profile.Path),StringComparison.OrdinalIgnoreCase));
            if(match==null)return;match.LastSyncUtc=DateTime.UtcNow;profile.LastSyncUtc=match.LastSyncUtc;XiqProfileRepository.Save(profiles);
        }
        private static string ResyncResultText(int imported, int skipped)
        {
            if (LocalizationService.Language == "de") return "XIQ-SE-Synchronisierung abgeschlossen: " + imported + " Sessions importiert, " + skipped + " übersprungen.";
            if (LocalizationService.Language == "fr") return "Synchronisation XIQ-SE terminée : " + imported + " sessions importées, " + skipped + " ignorées.";
            if (LocalizationService.Language == "es") return "Sincronización XIQ-SE completada: " + imported + " sesiones importadas, " + skipped + " omitidas.";
            return "XIQ-SE resync completed: " + imported + " sessions imported, " + skipped + " skipped.";
        }
        private static string ResyncFailurePrefix() => LocalizationService.Language == "de" ? "XIQ-SE-Synchronisierung fehlgeschlagen: " : LocalizationService.Language == "fr" ? "Échec de la synchronisation XIQ-SE : " : LocalizationService.Language == "es" ? "Error de sincronización XIQ-SE: " : "XIQ-SE resync failed: ";
        private void ContextExpandAll_Click(object sender, RoutedEventArgs e) => SetExpanded(ContextNode(sender), true);
        private void ContextCollapseAll_Click(object sender, RoutedEventArgs e) => SetExpanded(ContextNode(sender), false);
        private void GlobalExpandAll_Click(object sender, RoutedEventArgs e) => SetExpanded(SessionTree.ItemsSource as IEnumerable<SessionNode>, true);
        private void GlobalCollapseAll_Click(object sender, RoutedEventArgs e) => SetExpanded(SessionTree.ItemsSource as IEnumerable<SessionNode>, false);
        private static void SetExpanded(IEnumerable<SessionNode> nodes, bool expanded)
        {
            if (nodes == null) return;
            foreach (var node in nodes) SetExpanded(node, expanded);
        }
        private static void SetExpanded(SessionNode node, bool expanded)
        {
            if (node == null) return;
            node.IsExpanded = expanded;
            node.Notify(nameof(SessionNode.IsExpanded));
            foreach (var child in node.Children) SetExpanded(child, expanded);
        }

        private void Theme_Click(object sender, RoutedEventArgs e)
        {
            dark = !dark;
            var dictionaries = Application.Current.Resources.MergedDictionaries;
            dictionaries[0] = new ResourceDictionary { Source = new Uri(dark ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative) };
            ThemeLabel.Text = dark ? "☀  " + LocalizationService.Text("Light") : "☾  " + LocalizationService.Text("Dark");
            var settings = AppSettings.Load(); settings.DarkMode = dark; settings.Save();
            AccentThemeService.Apply(settings);
            ThemeWindowManager.ApplyAll();
        }

    }
}
