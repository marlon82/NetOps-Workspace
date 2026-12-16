using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.ComponentModel;
using System.Windows.Controls.Primitives;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;
using System.Windows.Threading;

namespace NetOps.Workspace
{
    public partial class TerminalWorkspaceWindow : Window
    {
        private enum TerminalLayout { Single, SideBySide, Stacked, Tiles }
        private string windowName;
        private readonly ObservableCollection<TerminalTab> tabs = new ObservableCollection<TerminalTab>();
        private readonly ObservableCollection<TerminalTab> splitTabs = new ObservableCollection<TerminalTab>();
        private readonly ObservableCollection<TerminalSplitHeader> splitHeaders = new ObservableCollection<TerminalSplitHeader>();
        private readonly ObservableCollection<TerminalCommandButton> commands = new ObservableCollection<TerminalCommandButton>();
        private readonly ObservableCollection<TerminalCommandBar> commandBars = new ObservableCollection<TerminalCommandBar>();
        private TerminalCommandBar activeCommandBar;
        private bool suppressCommandBarSelection;
        private TerminalLayout layout;
        private TerminalTab activeTab;
        private Point tabDragStart;
        private TerminalTab draggedTab;
        private Point commandDragStart;
        private TerminalCommandButton draggedCommand;
        private DateTime lastCommandDragCompletedUtc;
        private readonly List<double> sideBySideSizes = new List<double>();
        private readonly List<double> stackedSizes = new List<double>();
        private bool multiCommandEnabled;
        private bool suppressMultiCommandSelectionEvents;
        private double terminalZoomFontSize = 13d;
        private bool synchronizingZoom;
        private readonly DispatcherTimer activityBlinkTimer;
        internal int ActiveSessionCount => tabs.Count(tab => tab.View.HasActiveSession);

        public TerminalWorkspaceWindow(string name)
        {
            InitializeComponent(); ThemeWindowManager.Prepare(this); windowName = name; Title = name; WindowNameText.Text = name; Tabs.ItemsSource = tabs;
            SplitHeaders.ItemsSource = splitHeaders;
            MultiCommandSessions.ItemsSource = tabs;
            SourceInitialized += (_, __) =>
            {
                // Apply the native title-bar theme and restore the saved bounds
                // before Windows presents the first frame. The global Loaded
                // handler is too late here and caused a white, centered window
                // to flash before moving to its saved position.
                ThemeWindowManager.Apply(this);
                TaskbarWindowIdentity.Set(this, "ACLI.SessionManager.IntegratedTerminal");
            };
            foreach (var bar in TerminalCommandButtonStore.LoadBars()) commandBars.Add(bar);
            CommandBarSelector.ItemsSource = commandBars; CommandButtons.ItemsSource = commands; SelectCommandBar(commandBars.FirstOrDefault());
            activityBlinkTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            activityBlinkTimer.Tick += (_, __) => { var now = DateTime.UtcNow; foreach (var tab in tabs) tab.UpdateActivityBlinking(now); };
            activityBlinkTimer.Start();
            Closed += (_, __) => { activityBlinkTimer.Stop(); foreach (var tab in tabs) tab.View.Dispose(); IntegratedTerminalService.WorkspaceClosed(windowName, this); };
            Closing += TerminalWorkspaceWindow_Closing;
        }
        private void TerminalWorkspaceWindow_Closing(object sender,CancelEventArgs e)
        {
            if(ApplicationLifetimeService.IsShuttingDown)return;
            if(!AppSettings.Load().ConfirmCloseActiveTerminals)return;var active=tabs.Count(tab=>tab.View.HasActiveSession);if(active==0)return;
            var language=LocalizationService.Language;var title=language=="de"?"Aktive Terminal-Sessions schließen?":language=="fr"?"Fermer les sessions de terminal actives ?":language=="es"?"¿Cerrar las sesiones de terminal activas?":"Close active terminal sessions?";
            var message=language=="de"?$"In diesem Fenster sind noch {active} aktive Sessions geöffnet. Möchtest du das Terminalfenster wirklich schließen?":language=="fr"?$"Cette fenêtre contient encore {active} sessions actives. Voulez-vous vraiment fermer la fenêtre du terminal ?":language=="es"?$"Esta ventana todavía contiene {active} sesiones activas. ¿Desea cerrar la ventana del terminal?":$"This window still contains {active} active sessions. Do you really want to close the terminal window?";
            if(!ModernMessageWindow.Confirm(this,title,message,LocalizationService.Text("Close"),ModernMessageKind.Warning))e.Cancel=true;
        }

        private void RenameWindow_Click(object sender, RoutedEventArgs e)
        {
            var language = LocalizationService.Language;
            var title = language == "de" ? "Integrated Terminal umbenennen"
                : language == "fr" ? "Renommer le terminal intégré"
                : language == "es" ? "Cambiar nombre del terminal integrado"
                : "Rename Integrated Terminal";
            var label = language == "de" ? "Fenstername"
                : language == "fr" ? "Nom de la fenêtre"
                : language == "es" ? "Nombre de la ventana"
                : "Window name";
            var prompt = new TextPromptWindow(title, label, windowName) { Owner = this };
            if (prompt.ShowDialog() != true) return;
            var newName = prompt.Value?.Trim();
            if (!IntegratedTerminalService.TryRenameWorkspace(windowName, newName, this, out var error))
            {
                ModernMessageWindow.ShowMessage(this, title, error, ModernMessageKind.Warning);
                return;
            }
            windowName = newName;
            WindowNameText.Text = newName;
            Title = newName;
        }

        public void AddSession(string title, string command, string workingDirectory, string logIdentity = null, string deviceDescription = null, bool rawTerminal = false)
        {
            var tab = new TerminalTab { Title = title, View = new TerminalView(command, workingDirectory, title, logIdentity, windowName, deviceDescription, rawTerminal), LogIdentity = logIdentity, DeviceDescription = deviceDescription, Started = DateTime.Now };
            tab.View.SetZoom(terminalZoomFontSize);
            tab.View.Activity += () => Dispatcher.BeginInvoke(new Action(() => { if (!IsVisibleTab(tab)) tab.MarkActivity(); }));
            tab.View.Activated += () => Dispatcher.BeginInvoke(new Action(() => SetActive(tab)));
            tab.View.TrafficLoggingChanged += () => Dispatcher.BeginInvoke(new Action(UpdateTrafficLoggingUi));
            tab.View.SearchRequested += () => Dispatcher.BeginInvoke(new Action(ShowSearch));
            tab.View.InputRoutingRequested += RouteTerminalInput;
            tab.View.ZoomChanged += () => Dispatcher.BeginInvoke(new Action(() => SynchronizeZoom(tab.View)));
            tabs.Add(tab); SetActive(tab);
            if (layout == TerminalLayout.Single) Tabs.SelectedItem = tab; else UpdateSplitTabs();
            EnsureTerminalTabVisible(tab);
            UpdateMultiCommandUi();
            EmptyText.Visibility = Visibility.Collapsed;
            if (!IsVisible) Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate();
        }

        private void SetActive(TerminalTab tab) { MultiCommandPopup.IsOpen=false;var changed=!ReferenceEquals(activeTab,tab);activeTab = tab; foreach (var item in tabs) item.IsActive = ReferenceEquals(item, tab); if (tab != null) {tab.HasActivity = false;if(changed){tab.View.FollowLatestOutput();SelectCommandBarFor(tab);}} CurrentLogButton.Visibility = tab != null && AcliSessionLogService.IsEnabled(out _) ? Visibility.Visible : Visibility.Collapsed; UpdateZoomDisplay(); UpdateTrafficLoggingUi(); if (ToolbarSearchPanel.Visibility == Visibility.Visible) UpdateToolbarSearch(); }
        private void ZoomOut_Click(object sender,RoutedEventArgs e){activeTab?.View.ChangeZoom(-1);activeTab?.View.ActivateTerminal();}
        private void ZoomIn_Click(object sender,RoutedEventArgs e){activeTab?.View.ChangeZoom(1);activeTab?.View.ActivateTerminal();}
        private void SynchronizeZoom(TerminalView source)
        {
            if (synchronizingZoom) return;
            synchronizingZoom = true;
            try
            {
                terminalZoomFontSize = source.ZoomFontSize;
                foreach (var item in tabs)
                    if (!ReferenceEquals(item.View, source)) item.View.SetZoom(terminalZoomFontSize);
                UpdateZoomDisplay();
            }
            finally { synchronizingZoom = false; }
        }
        private void UpdateZoomDisplay(){if(ZoomLevelText!=null)ZoomLevelText.Text=(int)Math.Round(terminalZoomFontSize/13d*100d)+"%";}
        private bool IsVisibleTab(TerminalTab tab) => layout == TerminalLayout.Single ? ReferenceEquals(Tabs.SelectedItem, tab) : splitTabs.Contains(tab);
        private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (Tabs.SelectedItem is TerminalTab tab) { tab.HasActivity = false; SetActive(tab); EnsureTerminalTabVisible(tab); tab.View.ActivateTerminal(); } }

        private ScrollViewer TerminalTabHeaderScrollViewer => Tabs.Template.FindName("TerminalTabHeaderScrollViewer", Tabs) as ScrollViewer;
        private Button PreviousTerminalTabsButton => Tabs.Template.FindName("PreviousTerminalTabsButton", Tabs) as Button;
        private Button NextTerminalTabsButton => Tabs.Template.FindName("NextTerminalTabsButton", Tabs) as Button;
        private void NewTerminalTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.ContextMenu == null) return;
            button.ContextMenu.PlacementTarget = button;
            button.ContextMenu.Placement = PlacementMode.Bottom;
            button.ContextMenu.IsOpen = true;
        }
        private void TerminalQuickLaunch_Click(object sender, RoutedEventArgs e) => new QuickLaunchWindow(windowName) { Owner = this }.Show();
        private void TerminalSerialLauncher_Click(object sender, RoutedEventArgs e) => new SerialLauncherWindow(windowName) { Owner = this }.Show();
        private void TerminalServersLauncher_Click(object sender, RoutedEventArgs e)
        {
            var window = new TerminalServersWindow { Owner = this };
            window.UseContainingWindow(windowName);
            window.Show();
        }
        private void PreviousTerminalTabs_Click(object sender, RoutedEventArgs e) => ScrollTerminalTabs(-1);
        private void NextTerminalTabs_Click(object sender, RoutedEventArgs e) => ScrollTerminalTabs(1);
        private void ScrollTerminalTabs(int direction)
        {
            var viewer = TerminalTabHeaderScrollViewer;
            if (viewer == null) return;
            viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset + direction * Math.Max(180d, viewer.ViewportWidth * 0.7d));
            UpdateTerminalTabNavigation();
        }
        private void TerminalTabHeaderScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e) => UpdateTerminalTabNavigation();
        private void TerminalTabHeaderScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateTerminalTabNavigation();
        private void UpdateTerminalTabNavigation()
        {
            var viewer = TerminalTabHeaderScrollViewer;
            var previous = PreviousTerminalTabsButton;
            var next = NextTerminalTabsButton;
            if (viewer == null || previous == null || next == null) return;
            previous.IsEnabled = viewer.HorizontalOffset > 0.5d;
            next.IsEnabled = viewer.HorizontalOffset < viewer.ScrollableWidth - 0.5d;
        }
        private void EnsureTerminalTabVisible(TerminalTab tab)
        {
            if (tab == null || layout != TerminalLayout.Single) return;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
            {
                var viewer = TerminalTabHeaderScrollViewer;
                var item = Tabs.ItemContainerGenerator.ContainerFromItem(tab) as TabItem;
                if (viewer == null || item == null || !item.IsVisible) return;
                try
                {
                    var left = item.TransformToAncestor(viewer).Transform(new Point(0, 0)).X;
                    var right = left + item.ActualWidth;
                    if (left < 0) viewer.ScrollToHorizontalOffset(Math.Max(0, viewer.HorizontalOffset + left));
                    else if (right > viewer.ViewportWidth) viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset + right - viewer.ViewportWidth);
                    UpdateTerminalTabNavigation();
                }
                catch (InvalidOperationException)
                {
                    item.BringIntoView();
                }
            }));
        }

        private void Tabs_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            draggedTab = null;
            if (FindAncestor<System.Windows.Controls.Primitives.ButtonBase>(e.OriginalSource as DependencyObject) != null) return;
            var item = FindAncestor<TabItem>(e.OriginalSource as DependencyObject);
            if (item?.DataContext is TerminalTab tab) { draggedTab = tab; tabDragStart = e.GetPosition(Tabs); }
        }
        private void Tabs_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (draggedTab == null || e.LeftButton != MouseButtonState.Pressed) return;
            var point=e.GetPosition(Tabs);
            if(Math.Abs(point.X-tabDragStart.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(point.Y-tabDragStart.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            var tab=draggedTab;draggedTab=null;DragDrop.DoDragDrop(Tabs,tab,DragDropEffects.Move);
        }
        private void Tabs_DragOver(object sender, DragEventArgs e){e.Effects=e.Data.GetDataPresent(typeof(TerminalTab))?DragDropEffects.Move:DragDropEffects.None;e.Handled=true;}
        private void Tabs_Drop(object sender, DragEventArgs e)
        {
            if(e.Data.GetData(typeof(TerminalTab)) is not TerminalTab source)return;
            var targetItem=FindAncestor<TabItem>(e.OriginalSource as DependencyObject);var target=targetItem?.DataContext as TerminalTab;
            var oldIndex=tabs.IndexOf(source);if(oldIndex<0)return;var newIndex=target==null?tabs.Count-1:tabs.IndexOf(target);if(newIndex<0||newIndex==oldIndex)return;
            tabs.Move(oldIndex,newIndex);Tabs.SelectedItem=source;if(layout!=TerminalLayout.Single)UpdateSplitTabs();e.Handled=true;
        }
        private static T FindAncestor<T>(DependencyObject value) where T:DependencyObject
        {
            while(value!=null)
            {
                if(value is T match)return match;
                // FlowDocument elements such as Run are not Visual objects. Only
                // actual tab-header visuals participate in drag-and-drop.
                if(value is Visual || value is System.Windows.Media.Media3D.Visual3D)
                    value=VisualTreeHelper.GetParent(value);
                else
                    return null;
            }
            return null;
        }

        private void SetLayout(TerminalLayout value)
        {
            if (value == TerminalLayout.Single)
            {
                RememberSplitSizes(); ClearMultiPaneHosts(); splitTabs.Clear(); splitHeaders.Clear(); SplitGrid.Visibility = TileScrollViewer.Visibility = SplitHeaderBar.Visibility = Visibility.Collapsed; Tabs.Visibility = Visibility.Visible; Tabs.ItemsSource = tabs; Tabs.SelectedItem = activeTab ?? tabs.FirstOrDefault();
            }
            else
            {
                RememberSplitSizes(); ClearMultiPaneHosts(); Tabs.SelectedItem = null; Tabs.ItemsSource = null; Tabs.Visibility = Visibility.Collapsed; SplitHeaderBar.Visibility = Visibility.Visible; SplitGrid.Visibility = value == TerminalLayout.Tiles ? Visibility.Collapsed : Visibility.Visible; TileScrollViewer.Visibility = value == TerminalLayout.Tiles ? Visibility.Visible : Visibility.Collapsed; layout = value; UpdateSplitTabs();
            }
            layout = value;
        }
        private void ClearMultiPaneHosts()
        {
            SplitGrid.Children.Clear(); SplitGrid.ColumnDefinitions.Clear(); SplitGrid.RowDefinitions.Clear();
            TileGrid.Children.Clear(); TileGrid.ColumnDefinitions.Clear(); TileGrid.RowDefinitions.Clear();
        }
        private void UpdateSplitTabs() { if (layout != TerminalLayout.Single) RememberSplitSizes(); ClearMultiPaneHosts(); splitTabs.Clear(); var selected = tabs.Where(tab => tab.IsSplitSelected).ToList(); if (selected.Count == 0) selected = tabs.ToList(); foreach (var tab in selected) { splitTabs.Add(tab); tab.HasActivity = false; } RefreshSplitHeaders(); if (activeTab == null || !splitTabs.Contains(activeTab)) SetActive(splitTabs.FirstOrDefault()); if (layout == TerminalLayout.Tiles) BuildTileGrid(); else if (layout != TerminalLayout.Single) BuildSplitGrid(); }

        private void BuildTileGrid()
        {
            TileGrid.Children.Clear(); TileGrid.ColumnDefinitions.Clear(); TileGrid.RowDefinitions.Clear();
            if (splitTabs.Count == 0) return;
            var columns = splitTabs.Count == 1 ? 1 : 2;
            var rows = (int)Math.Ceiling(splitTabs.Count / (double)columns);
            for (var column = 0; column < columns; column++) TileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 260 });
            var viewportHeight = Math.Max(0, TileScrollViewer.ActualHeight);
            var visibleRows = viewportHeight >= 760 ? 3 : 2;
            var rowHeight = Math.Max(220, viewportHeight > 0 ? (viewportHeight - 8) / Math.Min(rows, visibleRows) : 280);
            for (var row = 0; row < rows; row++) TileGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowHeight) });
            for (var index = 0; index < splitTabs.Count; index++)
            {
                var presenter = new ContentControl { Content = splitTabs[index], ContentTemplate = (DataTemplate)FindResource("TilePaneTemplate") };
                Grid.SetRow(presenter, index / columns); Grid.SetColumn(presenter, index % columns); TileGrid.Children.Add(presenter);
            }
        }

        private void BuildSplitGrid()
        {
            SplitGrid.Children.Clear(); SplitGrid.ColumnDefinitions.Clear(); SplitGrid.RowDefinitions.Clear();
            if (splitTabs.Count == 0) return;
            var horizontal = layout == TerminalLayout.SideBySide;
            var saved = horizontal ? sideBySideSizes : stackedSizes;
            var sizes = saved.Count == splitTabs.Count ? saved.ToArray() : Enumerable.Repeat(1d, splitTabs.Count).ToArray();
            for (var index = 0; index < splitTabs.Count; index++)
            {
                if (index > 0)
                {
                    if (horizontal) SplitGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                    else SplitGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });
                    var splitter = new GridSplitter
                    {
                        Background = TryFindResource("BorderBrush") as Brush ?? Brushes.Gray,
                        HorizontalAlignment = horizontal ? HorizontalAlignment.Stretch : HorizontalAlignment.Stretch,
                        VerticalAlignment = horizontal ? VerticalAlignment.Stretch : VerticalAlignment.Stretch,
                        ResizeDirection = horizontal ? GridResizeDirection.Columns : GridResizeDirection.Rows,
                        ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                        Cursor = horizontal ? Cursors.SizeWE : Cursors.SizeNS,
                        ShowsPreview = true,
                        ToolTip = LocalizationService.Text("Drag to resize the terminal panes")
                    };
                    if (horizontal) { splitter.Width = 6; Grid.SetColumn(splitter, index * 2 - 1); }
                    else { splitter.Height = 6; Grid.SetRow(splitter, index * 2 - 1); }
                    splitter.DragCompleted += Splitter_DragCompleted;
                    SplitGrid.Children.Add(splitter);
                }
                if (horizontal) SplitGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.05, sizes[index]), GridUnitType.Star), MinWidth = 120 });
                else SplitGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Math.Max(0.05, sizes[index]), GridUnitType.Star), MinHeight = 90 });
                var presenter = new ContentControl { Content = splitTabs[index], ContentTemplate = (DataTemplate)FindResource("PaneTemplate") };
                if (horizontal) Grid.SetColumn(presenter, index * 2); else Grid.SetRow(presenter, index * 2);
                SplitGrid.Children.Add(presenter);
            }
        }

        private void Splitter_DragCompleted(object sender, DragCompletedEventArgs e) => RememberSplitSizes();
        private void RememberSplitSizes()
        {
            if (layout == TerminalLayout.Tiles || splitTabs.Count == 0 || SplitGrid.Visibility != Visibility.Visible) return;
            var target = layout == TerminalLayout.SideBySide ? sideBySideSizes : stackedSizes;
            var sizes = layout == TerminalLayout.SideBySide
                ? SplitGrid.ColumnDefinitions.Where((_, index) => index % 2 == 0).Select(definition => definition.ActualWidth).ToList()
                : SplitGrid.RowDefinitions.Where((_, index) => index % 2 == 0).Select(definition => definition.ActualHeight).ToList();
            if (sizes.Count != splitTabs.Count || sizes.Sum() <= 0) return;
            target.Clear(); target.AddRange(sizes);
        }
        private void RefreshSplitHeaders()
        {
            splitHeaders.Clear();
            splitHeaders.Add(new TerminalSplitHeader { Title = LocalizationService.Text("Split view") + " (" + splitTabs.Count + ")" });
            foreach (var tab in tabs.Where(item => !splitTabs.Contains(item))) splitHeaders.Add(new TerminalSplitHeader { Title = tab.Title, Tab = tab });
        }
        private void SplitHeader_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement element || element.Tag is not TerminalSplitHeader header || header.Tab == null) return;
            SetActive(header.Tab); SetLayout(TerminalLayout.Single); Tabs.SelectedItem = header.Tab; header.Tab.View.ActivateTerminal();
        }
        private void TabTitle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) { if (e.ClickCount == 2 && (sender as FrameworkElement)?.DataContext is TerminalTab tab) { RenameTab(tab); e.Handled = true; } }
        private void SplitHeaderTitle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) { if (e.ClickCount == 2 && (sender as FrameworkElement)?.DataContext is TerminalSplitHeader header && header.Tab != null) { RenameTab(header.Tab); e.Handled = true; } }
        private void RenameTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item && item.Parent is ContextMenu menu && menu.PlacementTarget is FrameworkElement target && target.DataContext is TerminalTab tab) RenameTab(tab);
        }
        private void RenameTab(TerminalTab tab)
        {
            var dialog = new TextPromptWindow("Rename tab", "Tab name", tab.Title) { Owner = this };
            if (dialog.ShowDialog() == true) { tab.Title = dialog.Value; RefreshSplitHeaders(); }
        }
        private void SingleLayout_Click(object sender, RoutedEventArgs e) => SetLayout(TerminalLayout.Single);
        private void SideBySideLayout_Click(object sender, RoutedEventArgs e) => SetLayout(TerminalLayout.SideBySide);
        private void StackedLayout_Click(object sender, RoutedEventArgs e) => SetLayout(TerminalLayout.Stacked);
        private void TilesLayout_Click(object sender, RoutedEventArgs e) => SetLayout(TerminalLayout.Tiles);
        private void TileScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e) { if (layout == TerminalLayout.Tiles && Math.Abs(e.NewSize.Height - e.PreviousSize.Height) > 20) BuildTileGrid(); }
        private void SplitSelection_Click(object sender, RoutedEventArgs e) { if (layout != TerminalLayout.Single) Dispatcher.BeginInvoke(new Action(UpdateSplitTabs)); }
        private void TabMultiCommandSelection_Click(object sender,RoutedEventArgs e)
        {
            if(!multiCommandEnabled)
            {
                SetMultiCommandEnabled(MultiCommandModePolicy.Next(multiCommandEnabled,0,MultiCommandModeAction.OpenSelector));
            }
            UpdateMultiCommandUi(true);e.Handled=true;
        }
        private void TileMultiCommandSelection_Click(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox box && box.IsChecked == true && !multiCommandEnabled) SetMultiCommandEnabled(true);
            UpdateMultiCommandUi(true);
            activeTab?.View.ActivateTerminal();
            e.Handled = true;
        }

        private void ShowSearch_Click(object sender, RoutedEventArgs e) => ShowSearch();
        private void ShowSearch() { ToolbarSearchPanel.Visibility = Visibility.Visible; ToolbarSearchBox.Focus(); ToolbarSearchBox.SelectAll(); UpdateToolbarSearch(); }
        private IEnumerable<TerminalTab> ActiveSearchScope() => layout == TerminalLayout.Single
            ? (activeTab == null ? Enumerable.Empty<TerminalTab>() : new[] { activeTab })
            : splitTabs.ToList();
        private void HideSearch_Click(object sender, RoutedEventArgs e) { foreach(var tab in ActiveSearchScope())tab.View.ClearSearchFromToolbar(); ToolbarSearchPanel.Visibility = Visibility.Collapsed; activeTab?.View.ActivateTerminal(); }
        private void ToolbarSearchBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateToolbarSearch();
        private void UpdateToolbarSearch() { if (ToolbarSearchBox == null || ToolbarSearchResult == null) return; var scope=ActiveSearchScope().ToList();foreach(var tab in scope)tab.View.SearchFromToolbar(ToolbarSearchBox.Text,ToolbarMatchCase?.IsChecked==true,ToolbarWholeWord?.IsChecked==true);UpdateToolbarSearchCounter(scope); }
        private void UpdateToolbarSearchCounter(List<TerminalTab> scope){var total=scope.Sum(tab=>tab.View.SearchMatchCount);var activeIndex=scope.IndexOf(activeTab);var current=activeIndex<0?0:scope.Take(activeIndex).Sum(tab=>tab.View.SearchMatchCount)+activeTab.View.CurrentSearchMatchNumber;ToolbarSearchResult.Text=current+" / "+total;ToolbarSearchResult.ToolTip=layout==TerminalLayout.Single?"Matches in the active terminal":"Matches across "+scope.Count+" terminals in the active split view";}
        private void ToolbarSearchOption_Changed(object sender,RoutedEventArgs e)=>UpdateToolbarSearch();
        private void ToolbarPrevious_Click(object sender, RoutedEventArgs e) => MoveToolbarSearch(-1);
        private void ToolbarNext_Click(object sender, RoutedEventArgs e) => MoveToolbarSearch(1);
        private void MoveToolbarSearch(int direction) { var scope=ActiveSearchScope().ToList();if(scope.Count==0)return;var currentIndex=Math.Max(0,scope.IndexOf(activeTab));var current=scope[currentIndex];if(current.View.SearchMatchCount==0||direction>0&&current.View.CurrentSearchMatchNumber>=current.View.SearchMatchCount||direction<0&&current.View.CurrentSearchMatchNumber<=1){for(var step=1;step<=scope.Count;step++){var candidate=scope[(currentIndex+(direction>0?step:-step)+scope.Count*2)%scope.Count];if(candidate.View.SearchMatchCount==0)continue;activeTab=candidate;foreach(var tab in tabs)tab.IsActive=ReferenceEquals(tab,candidate);candidate.HasActivity=false;candidate.View.MoveSearchFromToolbar(direction>0?0:-1);current=candidate;break;}}else current.View.MoveSearchFromToolbar(direction);UpdateToolbarSearchCounter(scope);ToolbarSearchBox.Focus(); }
        private void ToolbarSearchBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { HideSearch_Click(sender, e); e.Handled = true; } else if (e.Key == Key.Enter) { MoveToolbarSearch((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1); e.Handled = true; } }
        private void OpenCurrentLog_Click(object sender, RoutedEventArgs e)
        {
            if (activeTab == null) return;
            try
            {
                var file = AcliSessionLogService.FindCurrent(activeTab.LogIdentity, activeTab.Started);
                if (string.IsNullOrWhiteSpace(file)) { AcliSessionLogService.IsEnabled(out var folder); ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Session log"), LocalizationService.Format("No current session log was found in {0}.", folder)); return; }
                AcliSessionLogService.Open(file);
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Session log"), ex.Message, ModernMessageKind.Error); }
        }

        private bool RouteTerminalInput(TerminalView source,string input)
        {
            if(!multiCommandEnabled)return false;
            var sourceTab=tabs.FirstOrDefault(item=>ReferenceEquals(item.View,source));
            if(sourceTab==null||!sourceTab.IsMultiCommandSelected)return false;
            foreach(var tab in tabs.Where(item=>item.IsMultiCommandSelected&&item.View.HasActiveSession).ToList())tab.View.SendRoutedInput(input);
            return true;
        }
        private void MultiCommandButton_Click(object sender,RoutedEventArgs e)
        {
            if(!multiCommandEnabled)
            {
                SetMultiCommandEnabled(MultiCommandModePolicy.Next(multiCommandEnabled,0,MultiCommandModeAction.OpenSelector));suppressMultiCommandSelectionEvents=true;
                foreach(var tab in tabs)tab.IsMultiCommandSelected=false;
                MultiCommandSelectAllBox.IsChecked=false;suppressMultiCommandSelectionEvents=false;
            }
            MultiCommandPopup.IsOpen=!MultiCommandPopup.IsOpen;UpdateMultiCommandUi();
        }
        private void OutputActionsButton_Click(object sender, RoutedEventArgs e)
        {
            TrafficLogButton.ContextMenu.IsOpen = !TrafficLogButton.ContextMenu.IsOpen;
        }
        private void CloseOutputActionsPopup_Click(object sender, RoutedEventArgs e)
        {
            TrafficLogButton.ContextMenu.IsOpen = false;
            activeTab?.View.ActivateTerminal();
        }
        private void ClearVisibleOutput_Click(object sender, RoutedEventArgs e)
        {
            TrafficLogButton.ContextMenu.IsOpen = false;
            activeTab?.View.ClearVisibleOutput();
        }
        private void ClearCompleteOutput_Click(object sender, RoutedEventArgs e)
        {
            if (activeTab == null) return;
            if (!ModernMessageWindow.Confirm(this, "Clear screen and scrollback?", "The complete local output history of this terminal tab will be removed.", "Clear", ModernMessageKind.Warning)) return;
            TrafficLogButton.ContextMenu.IsOpen = false;
            activeTab.View.ClearCompleteOutput();
        }
        private async void CopyCompleteOutput_Click(object sender, RoutedEventArgs e)
        {
            if (activeTab == null) return;
            var selectedTab = activeTab;
            try
            {
                var output = selectedTab.View.CompleteOutput(false);
                TrafficLogButton.ContextMenu.IsOpen = false;
                if (string.IsNullOrEmpty(output))
                {
                    selectedTab.View.ActivateTerminal();
                    return;
                }

                Exception clipboardError = null;
                for (var attempt = 0; attempt < 8; attempt++)
                {
                    try
                    {
                        Clipboard.SetDataObject(output, true);
                        selectedTab.View.ActivateTerminal();
                        return;
                    }
                    catch (Exception ex) when (ex.HResult == unchecked((int)0x800401D0))
                    {
                        clipboardError = ex;
                        if (attempt < 7) await Task.Delay(40 + attempt * 35);
                    }
                }

                ModernMessageWindow.ShowMessage(
                    this,
                    "Clipboard unavailable",
                    "The Windows clipboard is currently being used by another application. Please try copying the output again.",
                    ModernMessageKind.Warning);
                _ = clipboardError;
                selectedTab.View.ActivateTerminal();
            }
            catch (Exception ex)
            {
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Unexpected error"), ex.Message, ModernMessageKind.Error);
            }
        }
        private void SaveCompleteOutput_Click(object sender, RoutedEventArgs e)
        {
            if (activeTab == null) return;
            var safeTitle = string.Concat((activeTab.Title ?? "terminal").Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
            var dialog = new SaveFileDialog
            {
                Title = "Save complete terminal output",
                FileName = safeTitle + "-terminal-output.txt",
                Filter = "Text file (*.txt)|*.txt|ANSI terminal file (*.ans)|*.ans",
                DefaultExt = ".txt",
                AddExtension = true
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                var includeAnsiColors = dialog.FilterIndex == 2 || string.Equals(Path.GetExtension(dialog.FileName), ".ans", StringComparison.OrdinalIgnoreCase);
                File.WriteAllText(dialog.FileName, activeTab.View.CompleteOutput(includeAnsiColors), new UTF8Encoding(false));
                TrafficLogButton.ContextMenu.IsOpen = false;
                activeTab.View.ActivateTerminal();
            }
            catch (Exception ex)
            {
                ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Unexpected error"), ex.Message, ModernMessageKind.Error);
            }
        }
        private void CloseMultiCommandPopup_Click(object sender,RoutedEventArgs e){MultiCommandPopup.IsOpen=false;activeTab?.View.ActivateTerminal();}
        private void MultiCommandPopup_Closed(object sender,EventArgs e){UpdateMultiCommandUi(true);}
        private void MultiCommandSelectAll_Changed(object sender,RoutedEventArgs e)
        {
            if(suppressMultiCommandSelectionEvents||!multiCommandEnabled)return;
            suppressMultiCommandSelectionEvents=true;
            var selected=MultiCommandSelectAllBox.IsChecked==true;
            foreach(var tab in tabs)tab.IsMultiCommandSelected=selected;
            suppressMultiCommandSelectionEvents=false;

            // Keep the mode enabled while its selector is open. Otherwise clearing the
            // selection disables the mode immediately and the next Select All click is
            // ignored by the guard above. Closing the popup still finalizes an empty
            // selection and disables multi-command mode as intended.
            UpdateMultiCommandUi();
        }
        private void MultiCommandSession_Changed(object sender,RoutedEventArgs e)
        {
            if(!suppressMultiCommandSelectionEvents)UpdateMultiCommandUi();
        }
        private void SetMultiCommandEnabled(bool enabled)
        {
            multiCommandEnabled=enabled;
            if(enabled)
            {
                MultiCommandButton.SetResourceReference(Control.BackgroundProperty,"SelectionBrush");
                MultiCommandButton.SetResourceReference(Control.ForegroundProperty,"SelectionTextBrush");
            }
            else
            {
                MultiCommandButton.ClearValue(Control.BackgroundProperty);
                MultiCommandButton.ClearValue(Control.ForegroundProperty);
            }
        }
        private void UpdateMultiCommandUi(bool disableWhenEmpty=false)
        {
            if(MultiCommandCountText==null)return;
            var selected=tabs.Count(tab=>tab.IsMultiCommandSelected);
            if(disableWhenEmpty)SetMultiCommandEnabled(MultiCommandModePolicy.Next(multiCommandEnabled,selected,MultiCommandModeAction.FinalizeSelection));
            var active=tabs.Count(tab=>tab.IsMultiCommandSelected&&tab.View.HasActiveSession);
            MultiCommandCountText.Text=active.ToString();
            MultiCommandCountBadge.Visibility=multiCommandEnabled?Visibility.Visible:Visibility.Collapsed;
            MultiCommandSelectionSummary.Text=LocalizationService.Format("MultiCommandSelection",active,selected);
            suppressMultiCommandSelectionEvents=true;
            MultiCommandSelectAllBox.IsThreeState=selected>0&&selected<tabs.Count;
            MultiCommandSelectAllBox.IsChecked=selected==0?false:selected==tabs.Count?true:null;
            suppressMultiCommandSelectionEvents=false;
        }

        private void Command_Click(object sender, RoutedEventArgs e)
        {
            // Releasing the mouse after a drag must not also execute the command.
            if ((DateTime.UtcNow - lastCommandDragCompletedUtc).TotalMilliseconds < 500) return;
            if (sender is Button button && button.Tag is TerminalCommandButton command && activeTab != null)
                activeTab.View.SendCommand(command.Command, true);
        }
        private void CommandButtons_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            draggedCommand = FindAncestor<Button>(e.OriginalSource as DependencyObject)?.Tag as TerminalCommandButton;
            commandDragStart = e.GetPosition(CommandButtons);
        }
        private void CommandButtons_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (draggedCommand == null || e.LeftButton != MouseButtonState.Pressed) return;
            var point = e.GetPosition(CommandButtons);
            if (Math.Abs(point.X - commandDragStart.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(point.Y - commandDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var command = draggedCommand;
            draggedCommand = null;
            DragDrop.DoDragDrop(CommandButtons, command, DragDropEffects.Move);
            lastCommandDragCompletedUtc = DateTime.UtcNow;
        }
        private void CommandButtons_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(typeof(TerminalCommandButton)) ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        }
        private void CommandButtons_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(typeof(TerminalCommandButton)) is not TerminalCommandButton source) return;
            var oldIndex = commands.IndexOf(source);
            if (oldIndex < 0) return;

            var targetButton = FindAncestor<Button>(e.OriginalSource as DependencyObject);
            var target = targetButton?.Tag as TerminalCommandButton;
            var insertIndex = target == null ? commands.Count : commands.IndexOf(target);
            if (targetButton != null && e.GetPosition(targetButton).X > targetButton.ActualWidth / 2d) insertIndex++;
            if (oldIndex < insertIndex) insertIndex--;
            insertIndex = Math.Max(0, Math.Min(insertIndex, commands.Count - 1));
            if (insertIndex != oldIndex)
            {
                commands.Move(oldIndex, insertIndex);
                SaveCommands();
            }
            e.Handled = true;
        }
        private void AddCommand_Click(object sender, RoutedEventArgs e) { var dialog = new TerminalCommandEditWindow { Owner = this }; if (dialog.ShowDialog() == true) { commands.Add(dialog.Value); SaveCommands(); } }
        private void EditCommand_Click(object sender, RoutedEventArgs e) { var old = CommandFromSender(sender); if (old == null) return; var dialog = new TerminalCommandEditWindow(old) { Owner = this }; if (dialog.ShowDialog() == true) { var index = commands.IndexOf(old); commands[index] = dialog.Value; SaveCommands(); } }
        private void DeleteCommand_Click(object sender, RoutedEventArgs e) { var command = CommandFromSender(sender); if (command != null && ModernMessageWindow.Confirm(this, LocalizationService.Text("Delete terminal button?"), command.Name + "\n\n" + command.Command, LocalizationService.Text("Delete"), ModernMessageKind.Warning)) { commands.Remove(command); SaveCommands(); } }
        private static TerminalCommandButton CommandFromSender(object sender)
        {
            if (sender is FrameworkElement element && element.Tag is TerminalCommandButton direct) return direct;
            if (sender is MenuItem dataItem && dataItem.DataContext is TerminalCommandButton dataCommand) return dataCommand;
            if (sender is MenuItem item && ItemsControl.ItemsControlFromItemContainer(item) is ContextMenu menu && menu.PlacementTarget is FrameworkElement target) return target.Tag as TerminalCommandButton;
            return null;
        }
        private void SaveCommands() { try { if (activeCommandBar != null) activeCommandBar.Buttons = commands.ToList(); TerminalCommandButtonStore.SaveBars(commandBars); } catch (Exception ex) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Unexpected error"), ex.Message, ModernMessageKind.Error); } }
        private void CommandBarSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!suppressCommandBarSelection && CommandBarSelector.SelectedItem is TerminalCommandBar bar) SelectCommandBar(bar);
        }
        private void SelectCommandBar(TerminalCommandBar bar)
        {
            if (bar == null) return;
            activeCommandBar = bar; commands.Clear(); foreach (var command in bar.Buttons ?? new List<TerminalCommandButton>()) commands.Add(command);
            suppressCommandBarSelection = true; CommandBarSelector.SelectedItem = bar; suppressCommandBarSelection = false;
        }
        private void SelectCommandBarFor(TerminalTab tab)
        {
            var match = TerminalCommandBarPolicy.Match(commandBars, tab?.DeviceDescription, tab?.Title);
            if (match != null) SelectCommandBar(match);
        }
        private void ManageCommandBars_Click(object sender, RoutedEventArgs e)
        {
            SaveCommands(); var selectedId = activeCommandBar?.Id; var dialog = new TerminalCommandBarManagerWindow { Owner = this }; dialog.ShowDialog();
            commandBars.Clear(); foreach (var bar in TerminalCommandButtonStore.LoadBars()) commandBars.Add(bar);
            SelectCommandBar(commandBars.FirstOrDefault(bar => bar.Id == selectedId) ?? commandBars.FirstOrDefault());
            if (activeTab != null) SelectCommandBarFor(activeTab);
        }

        private void CloseSpecificTab_Click(object sender, RoutedEventArgs e) { e.Handled = true; if (sender is not Button button || button.Tag is not TerminalTab tab) return; splitTabs.Remove(tab); tab.View.Dispose(); tabs.Remove(tab); if (ReferenceEquals(activeTab, tab)) SetActive(tabs.FirstOrDefault()); if (layout != TerminalLayout.Single) UpdateSplitTabs(); EmptyText.Visibility = tabs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;UpdateMultiCommandUi(true); }
        internal void RefreshTerminalThemes() { foreach (var tab in tabs) tab.View.RefreshTheme(); }
    }
}
