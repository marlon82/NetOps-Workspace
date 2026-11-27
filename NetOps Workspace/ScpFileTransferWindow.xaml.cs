using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using Renci.SshNet;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NetOps.Workspace
{
    public partial class ScpFileTransferWindow : Window, INotifyPropertyChanged
    {
        private static ScpFileTransferWindow current;
        private ScpWorkspace activeWorkspace;
        private Point tabDragStart;
        private ScpWorkspace draggedWorkspace;
        private bool transferResizeActive;
        private double transferResizeStartY;
        private double transferResizeBrowserHeight;
        private double transferResizeListHeight;
        private readonly HashSet<ScpTransferItem> removalScheduled=new();
        private readonly HashSet<ScpTransferItem> historyRecorded=new();
        private FileTransferHistoryWindow historyWindow;
        public ObservableCollection<ScpWorkspace> Workspaces { get; } = new();
        public ObservableCollection<ScpTransferItem> Transfers { get; } = new();
        internal ObservableCollection<FileTransferHistoryEntry> TransferHistory { get; } = new();
        public ScpWorkspace ActiveWorkspace { get => activeWorkspace; private set { activeWorkspace=value;Notify(); } }
        public string GlobalTransferHeading=>"TRANSFERS — ALL SESSIONS";
        public string GlobalFooterText=>$"SFTP / SCP  ·  {Transfers.Count(item=>item.IsActive)} active  ·  {Transfers.Count(item=>item.Status=="Completed")} completed";
        public string GlobalTransferredText=>"Transferred: "+ScpWorkspace.FormatSize(Transfers.Sum(item=>(long)Math.Min(item.TransferredBytes,(ulong)long.MaxValue)));
        public string HistoryButtonText=>"History ("+TransferHistory.Count+")";

        public static void ShowSessions(Window owner,IEnumerable<SessionNode> sessions)
        {
            if(current==null||!current.IsLoaded){current=new ScpFileTransferWindow();current.Show();}
            foreach(var node in sessions.Where(node=>node!=null&&!node.IsFolder&&node.Protocol==1))_ = current.AddSessionAsync(node);
            if(current.WindowState==WindowState.Minimized)current.WindowState=WindowState.Normal;current.Activate();
        }

        internal static void PromptDirectConnection(Window owner)
        {
            var dialogOwner=current!=null&&current.IsLoaded?current:owner;
            if(current!=null&&current.IsLoaded)
            {
                if(current.WindowState==WindowState.Minimized)current.WindowState=WindowState.Normal;
                current.Activate();
            }
            var dialog=new FileTransferConnectionWindow{Owner=dialogOwner};
            if(dialog.ShowDialog()==true)ShowDirectConnection(dialogOwner,dialog.Session,dialog.Credentials);
        }

        internal static async void ShowDirectConnection(Window owner,SessionNode session,ResolvedSessionCredentials credentials)
        {
            if(session==null||credentials==null)return;
            try
            {
                if(current==null||!current.IsLoaded){current=new ScpFileTransferWindow();current.Show();}
                var workspace=await current.AddSessionAsync(session,credentials);
                if(workspace==null)
                {
                    ModernMessageWindow.ShowMessage(current,"File Transfer","The connection could not be opened. Check the host, credentials and connection route.",ModernMessageKind.Error);
                    return;
                }
                if(current.WindowState==WindowState.Minimized)current.WindowState=WindowState.Normal;
                current.Activate();
            }
            catch(Exception ex)
            {
                ModernMessageWindow.ShowMessage(current??owner,"File Transfer",ex.Message,ModernMessageKind.Error);
            }
        }

        public static async Task ShowSessionsAndUploadAsync(Window owner,IEnumerable<SessionNode> sessions,string filePath,string destinationPath)
        {
            if(!File.Exists(filePath))return;
            if(current==null||!current.IsLoaded){current=new ScpFileTransferWindow();current.Show();}
            var requested=sessions.Where(node=>node!=null&&!node.IsFolder&&node.Protocol==1).GroupBy(node=>node.FilePath??node.Name,StringComparer.OrdinalIgnoreCase).Select(group=>group.First()).ToList();
            var workspaces=(await Task.WhenAll(requested.Select(current.AddSessionAsync))).Where(item=>item!=null).Distinct().ToList();
            if(current.WindowState==WindowState.Minimized)current.WindowState=WindowState.Normal;current.Activate();
            var entry=ScpEntry.FromLocal(new FileInfo(filePath));
            var validations=await Task.WhenAll(workspaces.Select(workspace=>workspace.ValidateUploadDirectoryAsync(destinationPath)));
            var valid=validations.Where(result=>result.Success).ToList();
            var uploadResults=await Task.WhenAll(valid.Select(async result=>new BulkUploadDeviceResult(result.Workspace.Name,await result.Workspace.UploadAsync(entry,result.NormalizedPath),null)));
            var failures=validations.Where(result=>!result.Success).Select(result=>result.Workspace.Name+": "+result.Error)
                .Concat(requested.Where(node=>!workspaces.Any(workspace=>string.Equals(workspace.FilePath,node.FilePath,StringComparison.OrdinalIgnoreCase))).Select(node=>node.Name+": "+LocalizationService.Text("Connection failed")))
                .Concat(uploadResults.Where(result=>!result.Success).Select(result=>result.Device+": "+LocalizationService.Text("Upload failed"))).ToList();
            var successful=uploadResults.Count(result=>result.Success);
            if(failures.Count==0)
            {
                ModernMessageWindow.ShowMessage(current,LocalizationService.Text("Upload completed"),string.Format(LocalizationService.Text("The file was uploaded successfully to {0} device(s)."),successful),ModernMessageKind.Information);
            }
            else
            {
                ModernMessageWindow.ShowMessage(current,LocalizationService.Text("Upload completed with errors"),string.Format(LocalizationService.Text("Successful devices: {0}\nDevices with errors: {1}\n\n{2}"),successful,requested.Count-successful,string.Join(Environment.NewLine,failures)),ModernMessageKind.Warning);
            }
        }

        public static async Task ShowSessionsAndDownloadAsync(Window owner,IEnumerable<SessionNode> sessions,BulkDownloadRequest request)
        {
            if(request==null)return;
            Directory.CreateDirectory(request.TargetFolder);
            if(current==null||!current.IsLoaded){current=new ScpFileTransferWindow();current.Show();}
            var requested=sessions.Where(node=>node!=null&&!node.IsFolder&&node.Protocol==1).GroupBy(node=>node.FilePath??node.Name,StringComparer.OrdinalIgnoreCase).Select(group=>group.First()).ToList();
            var workspaces=(await Task.WhenAll(requested.Select(current.AddSessionAsync))).Where(item=>item!=null).Distinct().ToList();
            if(current.WindowState==WindowState.Minimized)current.WindowState=WindowState.Normal;current.Activate();
            var results=await Task.WhenAll(workspaces.Select(workspace=>workspace.DownloadSelectedFilesAsync(request)));
            var connectionFailures=requested.Where(node=>!workspaces.Any(workspace=>string.Equals(workspace.FilePath,node.FilePath,StringComparison.OrdinalIgnoreCase))).Select(node=>node.Name+": "+LocalizationService.Text("Connection failed")).ToList();
            var failures=results.Where(result=>!result.Success).SelectMany(result=>result.Failures.Select(failure=>result.Device+": "+failure)).Concat(connectionFailures).ToList();
            var successful=Math.Max(0,requested.Count-results.Count(result=>!result.Success)-connectionFailures.Count);
            if(failures.Count==0)ModernMessageWindow.ShowMessage(current,LocalizationService.Text("Download completed"),string.Format(LocalizationService.Text("All requested files were downloaded successfully from {0} device(s)."),successful),ModernMessageKind.Information);
            else ModernMessageWindow.ShowMessage(current,LocalizationService.Text("Download completed with errors"),string.Format(LocalizationService.Text("Successful devices: {0}\nDevices with errors: {1}\n\n{2}"),successful,requested.Count-successful,string.Join(Environment.NewLine,failures)),ModernMessageKind.Warning);
        }

        private ScpFileTransferWindow()
        {
            InitializeComponent();ThemeWindowManager.Prepare(this);DataContext=this;
            foreach(var entry in FileTransferHistoryRepository.Load())TransferHistory.Add(entry);
            Transfers.CollectionChanged+=(_,args)=>{if(args.NewItems!=null)foreach(ScpTransferItem item in args.NewItems)item.PropertyChanged+=Transfer_PropertyChanged;NotifyTransferSummary();};
            SourceInitialized+=(_,__)=>{ThemeWindowManager.Apply(this);TaskbarWindowIdentity.Set(this,"ACLI.SessionManager.ScpTransfer");};
            Closing+=Window_Closing;Closed+=(_,__)=>{foreach(var workspace in Workspaces)workspace.Dispose();current=null;};
        }

        private async Task<ScpWorkspace> AddSessionAsync(SessionNode node)
        {
            return await AddSessionAsync(node,SessionCredentialResolver.Resolve(node));
        }

        private async Task<ScpWorkspace> AddSessionAsync(SessionNode node,ResolvedSessionCredentials credentials)
        {
            var existing=Workspaces.FirstOrDefault(item=>string.Equals(item.FilePath,node.FilePath,StringComparison.OrdinalIgnoreCase));
            if(existing!=null){SessionTabs.SelectedItem=existing;if(!existing.IsConnected)await existing.ConnectAsync();return existing;}
            if(credentials==null||string.IsNullOrWhiteSpace(credentials.User)||string.IsNullOrEmpty(credentials.Password)){ModernMessageWindow.ShowMessage(this,"File Transfer","No usable username and password were found for "+node.Name+".",ModernMessageKind.Warning);return null;}
            var workspace=new ScpWorkspace(node,credentials,Transfers);Workspaces.Add(workspace);SessionTabs.SelectedItem=workspace;ActiveWorkspace=workspace;await workspace.ConnectAsync();
            return workspace.IsConnected?workspace:null;
        }

        private void SessionTabs_SelectionChanged(object sender,SelectionChangedEventArgs e){if(SessionTabs.SelectedItem is ScpWorkspace workspace)ActiveWorkspace=workspace;}
        private void NewConnection_Click(object sender,RoutedEventArgs e)=>PromptDirectConnection(this);
        private void SessionTabs_MouseDown(object sender,MouseButtonEventArgs e){tabDragStart=e.GetPosition(SessionTabs);var tab=ItemsControl.ContainerFromElement(SessionTabs,e.OriginalSource as DependencyObject) as TabItem;draggedWorkspace=tab?.DataContext as ScpWorkspace;}
        private void SessionTabs_MouseMove(object sender,MouseEventArgs e){if(e.LeftButton!=MouseButtonState.Pressed||draggedWorkspace==null)return;var point=e.GetPosition(SessionTabs);if(Math.Abs(point.X-tabDragStart.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(point.Y-tabDragStart.Y)<SystemParameters.MinimumVerticalDragDistance)return;DragDrop.DoDragDrop(SessionTabs,draggedWorkspace,DragDropEffects.Move);}
        private void SessionTabs_Drop(object sender,DragEventArgs e){if(!e.Data.GetDataPresent(typeof(ScpWorkspace)))return;var source=e.Data.GetData(typeof(ScpWorkspace)) as ScpWorkspace;var tab=ItemsControl.ContainerFromElement(SessionTabs,e.OriginalSource as DependencyObject) as TabItem;var target=tab?.DataContext as ScpWorkspace;if(source==null||target==null||ReferenceEquals(source,target))return;var index=Workspaces.IndexOf(target);Workspaces.Remove(source);Workspaces.Insert(index,source);SessionTabs.SelectedItem=source;}
        private void TransferResizeHandle_MouseLeftButtonDown(object sender,MouseButtonEventArgs e)
        {
            transferResizeActive=true;transferResizeStartY=e.GetPosition(TransferLayoutRoot).Y;transferResizeBrowserHeight=FileBrowserRow.ActualHeight;transferResizeListHeight=TransferListRow.ActualHeight;TransferResizeHandle.CaptureMouse();e.Handled=true;
        }
        private void TransferResizeHandle_MouseMove(object sender,MouseEventArgs e)
        {
            if(!transferResizeActive||e.LeftButton!=MouseButtonState.Pressed)return;var delta=e.GetPosition(TransferLayoutRoot).Y-transferResizeStartY;var total=transferResizeBrowserHeight+transferResizeListHeight;var browser=Math.Max(FileBrowserRow.MinHeight,Math.Min(total-TransferListRow.MinHeight,transferResizeBrowserHeight+delta));FileBrowserRow.Height=new GridLength(browser,GridUnitType.Pixel);TransferListRow.Height=new GridLength(total-browser,GridUnitType.Pixel);e.Handled=true;
        }
        private void TransferResizeHandle_MouseLeftButtonUp(object sender,MouseButtonEventArgs e){if(!transferResizeActive)return;transferResizeActive=false;TransferResizeHandle.ReleaseMouseCapture();e.Handled=true;}
        private void TransferResizeHandle_LostMouseCapture(object sender,MouseEventArgs e)=>transferResizeActive=false;
        private void CloseTab_Click(object sender,RoutedEventArgs e){if((sender as FrameworkElement)?.Tag is not ScpWorkspace workspace)return;if(workspace.ActiveTransferCount>0&&!ModernMessageWindow.Confirm(this,"Close SCP session","Transfers are still active for "+workspace.Name+". Close this session?","Close"))return;workspace.Dispose();Workspaces.Remove(workspace);ActiveWorkspace=Workspaces.FirstOrDefault();}
        private async void Reconnect_Click(object s,RoutedEventArgs e){if(ActiveWorkspace!=null)await ActiveWorkspace.ConnectAsync();}
        private async void Disconnect_Click(object s,RoutedEventArgs e){if(ActiveWorkspace!=null)await ActiveWorkspace.DisconnectAsync();}
        private async void LocalRefresh_Click(object s,RoutedEventArgs e){if(ActiveWorkspace!=null)await ActiveWorkspace.LoadLocalAsync();}
        private async void RemoteRefresh_Click(object s,RoutedEventArgs e){if(ActiveWorkspace!=null)await ActiveWorkspace.LoadRemoteAsync();}
        private async void RefreshBoth_Click(object s,RoutedEventArgs e){if(ActiveWorkspace!=null)await ActiveWorkspace.RefreshAsync();}
        private async void LocalUp_Click(object s,RoutedEventArgs e){if(ActiveWorkspace==null)return;var parent=Directory.GetParent(ActiveWorkspace.LocalPath);if(parent!=null){ActiveWorkspace.LocalPath=parent.FullName;await ActiveWorkspace.LoadLocalAsync();}}
        private async void RemoteUp_Click(object s,RoutedEventArgs e){if(ActiveWorkspace==null||ActiveWorkspace.RemotePath=="/")return;ActiveWorkspace.RemotePath=RemoteParent(ActiveWorkspace.RemotePath);await ActiveWorkspace.LoadRemoteAsync();}
        private async void LocalGrid_DoubleClick(object s,MouseButtonEventArgs e){if(ActiveWorkspace==null||LocalGrid.SelectedItem is not ScpEntry entry||!entry.IsDirectory)return;ActiveWorkspace.LocalPath=entry.FullPath;await ActiveWorkspace.LoadLocalAsync();}
        private async void RemoteGrid_DoubleClick(object s,MouseButtonEventArgs e){if(ActiveWorkspace==null||RemoteGrid.SelectedItem is not ScpEntry entry||!entry.IsDirectory)return;ActiveWorkspace.RemotePath=entry.FullPath;await ActiveWorkspace.LoadRemoteAsync();}
        private void FileGrid_Sorting(object sender,DataGridSortingEventArgs e)
        {
            if(sender is not DataGrid grid||string.IsNullOrWhiteSpace(e.Column.SortMemberPath))return;e.Handled=true;
            var direction=e.Column.SortDirection==ListSortDirection.Ascending?ListSortDirection.Descending:ListSortDirection.Ascending;
            foreach(var column in grid.Columns)column.SortDirection=null;e.Column.SortDirection=direction;
            if(CollectionViewSource.GetDefaultView(grid.ItemsSource) is ListCollectionView view)view.CustomSort=new ScpEntryComparer(e.Column.SortMemberPath,direction);
        }
        private void FileGrid_PreviewMouseRightButtonDown(object sender,MouseButtonEventArgs e)
        {
            var row=FindVisualParent<DataGridRow>(e.OriginalSource as DependencyObject);
            if(row!=null&&!row.IsSelected)
            {
                if(Keyboard.Modifiers!=ModifierKeys.Control) ((DataGrid)sender).SelectedItems.Clear();
                row.IsSelected=true;
                row.Focus();
            }
        }
        private static T FindVisualParent<T>(DependencyObject current) where T:DependencyObject
        {
            while(current!=null){if(current is T result)return result;current=VisualTreeHelper.GetParent(current);}
            return null;
        }
        private async void LocalOpenMenu_Click(object sender,RoutedEventArgs e){if(ActiveWorkspace==null||LocalGrid.SelectedItem is not ScpEntry entry||!entry.IsDirectory)return;ActiveWorkspace.LocalPath=entry.FullPath;await ActiveWorkspace.LoadLocalAsync();}
        private void LocalUploadMenu_Click(object sender,RoutedEventArgs e)=>Upload_Click(sender,e);
        private async void LocalRenameMenu_Click(object sender,RoutedEventArgs e)
        {
            var entries=LocalGrid.SelectedItems.OfType<ScpEntry>().ToList();
            if(entries.Count!=1){ModernMessageWindow.ShowMessage(this,"Rename","Select exactly one file or folder to rename.",ModernMessageKind.Information);return;}
            var entry=entries[0];
            var prompt=new TextPromptWindow("Rename local item","New name",entry.DisplayName){Owner=this};
            if(prompt.ShowDialog()!=true)return;
            try
            {
                var name=ValidateEntryName(prompt.Value);
                var parent=Path.GetDirectoryName(entry.FullPath)??ActiveWorkspace?.LocalPath??string.Empty;
                var destination=Path.Combine(parent,name);
                if(string.Equals(entry.FullPath,destination,StringComparison.OrdinalIgnoreCase))return;
                if(File.Exists(destination)||Directory.Exists(destination))throw new IOException("An item with this name already exists.");
                if(entry.IsDirectory)Directory.Move(entry.FullPath,destination);else File.Move(entry.FullPath,destination);
                if(ActiveWorkspace!=null)await ActiveWorkspace.LoadLocalAsync();
            }
            catch(Exception ex){ModernMessageWindow.ShowMessage(this,"Rename failed",ex.Message,ModernMessageKind.Error);}
        }
        private async void LocalDeleteMenu_Click(object sender,RoutedEventArgs e)
        {
            var entries=LocalGrid.SelectedItems.OfType<ScpEntry>().ToList();
            if(entries.Count==0)return;
            if(!ConfirmDelete(entries,"local"))return;
            try
            {
                await Task.Run(()=>
                {
                    foreach(var entry in entries)
                    {
                        if(entry.IsDirectory)
                        {
                            var recursive=!entry.IsSymbolicLink;
                            Directory.Delete(entry.FullPath,recursive);
                        }
                        else File.Delete(entry.FullPath);
                    }
                });
                if(ActiveWorkspace!=null)await ActiveWorkspace.LoadLocalAsync();
            }
            catch(Exception ex){ModernMessageWindow.ShowMessage(this,"Delete failed",ex.Message,ModernMessageKind.Error);}
        }
        private async void LocalRefreshMenu_Click(object sender,RoutedEventArgs e){if(ActiveWorkspace!=null)await ActiveWorkspace.LoadLocalAsync();}
        private async void RemoteOpenMenu_Click(object sender,RoutedEventArgs e){if(ActiveWorkspace==null||RemoteGrid.SelectedItem is not ScpEntry entry||!entry.IsDirectory)return;ActiveWorkspace.RemotePath=entry.FullPath;await ActiveWorkspace.LoadRemoteAsync();}
        private void RemoteDownloadMenu_Click(object sender,RoutedEventArgs e)=>Download_Click(sender,e);
        private async void RemoteRenameMenu_Click(object sender,RoutedEventArgs e)
        {
            if(ActiveWorkspace==null)return;
            var entries=RemoteGrid.SelectedItems.OfType<ScpEntry>().ToList();
            if(entries.Count!=1){ModernMessageWindow.ShowMessage(this,"Rename","Select exactly one remote file or folder to rename.",ModernMessageKind.Information);return;}
            if(!ActiveWorkspace.IsSftp){ShowSftpOperationRequired("rename");return;}
            var entry=entries[0];
            var prompt=new TextPromptWindow("Rename remote item","New name",entry.DisplayName){Owner=this};
            if(prompt.ShowDialog()!=true)return;
            try{await ActiveWorkspace.RenameRemoteEntryAsync(entry,ValidateEntryName(prompt.Value));}
            catch(Exception ex){ModernMessageWindow.ShowMessage(this,"Rename failed",ex.Message,ModernMessageKind.Error);}
        }
        private async void RemoteDeleteMenu_Click(object sender,RoutedEventArgs e)
        {
            if(ActiveWorkspace==null)return;
            var entries=RemoteGrid.SelectedItems.OfType<ScpEntry>().ToList();
            if(entries.Count==0)return;
            if(!ActiveWorkspace.IsSftp){ShowSftpOperationRequired("delete");return;}
            if(!ConfirmDelete(entries,"remote"))return;
            try{await ActiveWorkspace.DeleteRemoteEntriesAsync(entries);}
            catch(Exception ex){ModernMessageWindow.ShowMessage(this,"Delete failed",ex.Message,ModernMessageKind.Error);}
        }
        private async void RemoteRefreshMenu_Click(object sender,RoutedEventArgs e){if(ActiveWorkspace!=null)await ActiveWorkspace.LoadRemoteAsync();}
        private static string ValidateEntryName(string value)
        {
            var name=(value??string.Empty).Trim();
            if(string.IsNullOrWhiteSpace(name)||name=="."||name==".."||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.Contains('/')||name.Contains('\\'))throw new ArgumentException("Enter a valid file or folder name without path separators.");
            return name;
        }
        private bool ConfirmDelete(IReadOnlyList<ScpEntry> entries,string location)
        {
            var names=string.Join(Environment.NewLine,entries.Take(8).Select(item=>"• "+item.DisplayName+(item.IsDirectory?" (folder)":"")));
            if(entries.Count>8)names+=Environment.NewLine+"• … and "+(entries.Count-8)+" more";
            var noun=entries.Count==1?"item":"items";
            return ModernMessageWindow.Confirm(this,"Delete "+location+" "+noun+"?","The following "+noun+" will be permanently deleted:"+Environment.NewLine+Environment.NewLine+names,"Delete",ModernMessageKind.Warning);
        }
        private void ShowSftpOperationRequired(string operation)=>ModernMessageWindow.ShowMessage(this,"SFTP required","Remote "+operation+" is only available when the device provides SFTP. Classic SCP does not support safe remote file-system operations.",ModernMessageKind.Warning);
        private async void LocalBreadcrumb_Click(object sender,RoutedEventArgs e){if(ActiveWorkspace==null||(sender as FrameworkElement)?.Tag is not string path)return;ActiveWorkspace.LocalPath=path;await ActiveWorkspace.LoadLocalAsync();}
        private async void LocalDrive_SelectionChanged(object sender,SelectionChangedEventArgs e){if(ActiveWorkspace==null||(sender as ComboBox)?.SelectedItem is not string drive||string.Equals(ActiveWorkspace.LocalPath,drive,StringComparison.OrdinalIgnoreCase))return;ActiveWorkspace.LocalPath=drive;await ActiveWorkspace.LoadLocalAsync();}
        private async void RemoteBreadcrumb_Click(object sender,RoutedEventArgs e){if(ActiveWorkspace==null||(sender as FrameworkElement)?.Tag is not string path)return;if(!ActiveWorkspace.IsSftp){var prompt=new TextPromptWindow("Remote SCP path","Remote folder or file-system path",ActiveWorkspace.RemotePath){Owner=this};if(prompt.ShowDialog()!=true)return;ActiveWorkspace.RemotePath=prompt.Value.Trim();return;}ActiveWorkspace.RemotePath=path;await ActiveWorkspace.LoadRemoteAsync();}
        private async void LocalNewFolder_Click(object s,RoutedEventArgs e){if(ActiveWorkspace==null)return;var prompt=new TextPromptWindow("New local folder","Folder name","New folder"){Owner=this};if(prompt.ShowDialog()!=true)return;Directory.CreateDirectory(Path.Combine(ActiveWorkspace.LocalPath,prompt.Value));await ActiveWorkspace.LoadLocalAsync();}
        private async void RemoteNewFolder_Click(object s,RoutedEventArgs e){if(ActiveWorkspace==null)return;var prompt=new TextPromptWindow("New remote folder","Folder name","New folder"){Owner=this};if(prompt.ShowDialog()!=true)return;await ActiveWorkspace.CreateRemoteFolderAsync(prompt.Value);}
        private async void Upload_Click(object s,RoutedEventArgs e)
        {
            if(ActiveWorkspace==null)return;
            foreach(var entry in LocalGrid.SelectedItems.OfType<ScpEntry>().ToList())
            {
                if(ActiveWorkspace.UploadTargetExists(entry)&&!ConfirmOverwrite(entry,true))continue;
                await ActiveWorkspace.UploadEntryAsync(entry);
            }
        }
        private async void Download_Click(object s,RoutedEventArgs e)
        {
            if(ActiveWorkspace==null)return;
            var entries=RemoteGrid.SelectedItems.OfType<ScpEntry>().ToList();
            if(entries.Count==0&&!ActiveWorkspace.IsSftp)
            {
                var prompt=new TextPromptWindow("Download using SCP","Remote file or folder path",ActiveWorkspace.RemotePath){Owner=this};
                if(prompt.ShowDialog()!=true)return;
                var path=prompt.Value.Trim();entries.Add(new ScpEntry{DisplayName=Path.GetFileName(path.Replace('/','\\')),FullPath=path,Size=0});
            }
            foreach(var entry in entries)
            {
                if(ActiveWorkspace.DownloadTargetExists(entry)&&!ConfirmOverwrite(entry,false))continue;
                await ActiveWorkspace.DownloadEntryAsync(entry);
            }
        }
        private bool ConfirmOverwrite(ScpEntry entry,bool upload)
        {
            var direction=upload?"remote":"local";
            if(entry.IsDirectory)
                return ModernMessageWindow.Confirm(this,"Merge existing folder?","A "+direction+" folder named \""+entry.DisplayName+"\" already exists. Existing files with the same name may be replaced.","Continue",ModernMessageKind.Warning);
            return ModernMessageWindow.Confirm(this,"Replace existing file?","A "+direction+" file named \""+entry.DisplayName+"\" already exists and will be replaced.","Replace",ModernMessageKind.Warning);
        }
        private async void Transfer_PropertyChanged(object sender,PropertyChangedEventArgs e)
        {
            NotifyTransferSummary();
            if(sender is not ScpTransferItem item||!IsTerminalTransferStatus(item.Status))return;
            if(historyRecorded.Add(item))RecordHistory(item);
            if(item.Status!="Completed"||!removalScheduled.Add(item))return;
            await Task.Delay(1200);
            Transfers.Remove(item);removalScheduled.Remove(item);NotifyTransferSummary();
        }
        private static bool IsTerminalTransferStatus(string status)=>status=="Completed"||status=="Canceled"||status.StartsWith("Failed",StringComparison.OrdinalIgnoreCase);
        private void RecordHistory(ScpTransferItem item)
        {
            var error=item.Status.StartsWith("Failed:",StringComparison.OrdinalIgnoreCase)?item.Status.Substring("Failed:".Length).Trim():"";
            TransferHistory.Insert(0,new FileTransferHistoryEntry{CompletedUtc=DateTime.UtcNow,Device=item.SessionName,Host=item.Workspace.Host,Direction=item.Direction,FileName=item.FileName,LocalPath=item.LocalPath,RemotePath=item.RemotePath,TotalBytes=item.TotalBytes,TransferredBytes=item.TransferredBytes,Status=item.Status.StartsWith("Failed",StringComparison.OrdinalIgnoreCase)?"Failed":item.Status,Error=error});
            while(TransferHistory.Count>1000)TransferHistory.RemoveAt(TransferHistory.Count-1);
            FileTransferHistoryRepository.Save(TransferHistory);Notify(nameof(HistoryButtonText));
        }
        private void History_Click(object sender,RoutedEventArgs e)
        {
            if(historyWindow?.IsLoaded==true){if(historyWindow.WindowState==WindowState.Minimized)historyWindow.WindowState=WindowState.Normal;historyWindow.Activate();return;}
            historyWindow=new FileTransferHistoryWindow(TransferHistory,ClearHistory){Owner=this};historyWindow.Closed+=(_,__)=>historyWindow=null;historyWindow.Show();
        }
        private void ClearHistory(){TransferHistory.Clear();FileTransferHistoryRepository.Save(TransferHistory);Notify(nameof(HistoryButtonText));}
        private void NotifyTransferSummary(){Notify(nameof(GlobalFooterText));Notify(nameof(GlobalTransferredText));Notify(nameof(HistoryButtonText));}
        private void TransferPause_Click(object sender,RoutedEventArgs e){if((sender as FrameworkElement)?.DataContext is ScpTransferItem item)item.TogglePause();}
        private async void TransferResume_Click(object sender,RoutedEventArgs e)
        {
            if((sender as FrameworkElement)?.DataContext is not ScpTransferItem item||!item.CanResume)return;
            historyRecorded.Remove(item);removalScheduled.Remove(item);
            await item.Workspace.ResumeTransferAsync(item);
        }
        private void TransferOpenFolder_Click(object sender,RoutedEventArgs e){if((sender as FrameworkElement)?.DataContext is not ScpTransferItem item)return;var folder=Path.GetDirectoryName(item.LocalPath);if(string.IsNullOrWhiteSpace(folder))return;try{Process.Start(new ProcessStartInfo("explorer.exe",File.Exists(item.LocalPath)?"/select,\""+item.LocalPath+"\"":"\""+folder+"\""){UseShellExecute=true});}catch{}}
        private void TransferCancelRemove_Click(object sender,RoutedEventArgs e){if((sender as FrameworkElement)?.DataContext is not ScpTransferItem item)return;if(item.IsActive){item.Cancel();item.Workspace.AbortCurrentOperations();}else Transfers.Remove(item);NotifyTransferSummary();}
        private void Window_Closing(object sender,CancelEventArgs e){var active=Workspaces.Sum(item=>item.ActiveTransferCount);if(active>0&&!ModernMessageWindow.Confirm(this,"Close File Transfer",active+" transfer(s) are still active. Close the window?","Close"))e.Cancel=true;}
        private static string RemoteParent(string value){var normalized=(value??"/").TrimEnd('/');var index=normalized.LastIndexOf('/');return index<=0?"/":normalized.Substring(0,index);}
        public event PropertyChangedEventHandler PropertyChanged;private void Notify([CallerMemberName]string name=null)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(name));
    }

    public sealed class ScpWorkspace:INotifyPropertyChanged,IDisposable
    {
        private static readonly HashSet<string> ProtectedHiddenFiles=new(StringComparer.OrdinalIgnoreCase){"snmp_usm_moc.txt","snmp_group.txt","snmp_comm_moc.txt"};
        private readonly SessionNode node;private readonly ResolvedSessionCredentials credentials;private readonly RelayProfile relay;private SftpClient client;private ScpClient scpClient;private string localPath=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);private string remotePath="/";private string statusText="Connecting";private Brush statusBrush=Brushes.Goldenrod;private bool busy;private bool suppressConnectionErrors;private bool localLoading;private bool remoteLoading;private CancellationTokenSource localLoadingDelay;private CancellationTokenSource remoteLoadingDelay;
        public string Name=>node.Name;public string Host=>node.Host;public string FilePath=>node.FilePath;public string ConnectionText=>credentials.User+"@"+node.Host+":"+node.Port;public string CredentialText=>"Credentials: "+credentials.SourceName+" · "+RouteText;public string RouteText=>relay==null?LocalizationService.Text("Direct connection"):"Relay: "+relay.Name;public string LastConnectionError{get;private set;}
        public string LocalPath{get=>localPath;set{localPath=value;Notify();Notify(nameof(LocalBreadcrumb));Notify(nameof(LocalBreadcrumbSegments));Notify(nameof(SelectedDrive));}}public string RemotePath{get=>remotePath;set{remotePath=value;Notify();Notify(nameof(RemoteBreadcrumb));Notify(nameof(RemoteBreadcrumbSegments));}}
        public string LocalBreadcrumb=>string.Join("   ›   ",(LocalPath??"").Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries));public string RemoteBreadcrumb=>RemotePath=="/"?"/": "/   ›   "+string.Join("   ›   ",(RemotePath??"").Split(new[]{'/'},StringSplitOptions.RemoveEmptyEntries));
        public IReadOnlyList<string> AvailableDrives=>DriveInfo.GetDrives().Where(drive=>drive.IsReady).Select(drive=>drive.RootDirectory.FullName).ToList();public string SelectedDrive=>Path.GetPathRoot(LocalPath??"");
        public IReadOnlyList<ScpBreadcrumbSegment> LocalBreadcrumbSegments{get{var result=new List<ScpBreadcrumbSegment>();var current=Path.GetPathRoot(LocalPath??"")??"";var parts=(LocalPath??"").Substring(Math.Min(current.Length,(LocalPath??"").Length)).Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries);foreach(var part in parts){current=Path.Combine(current,part);result.Add(new ScpBreadcrumbSegment{Label="›  "+part,Path=current});}return result;}}
        public IReadOnlyList<ScpBreadcrumbSegment> RemoteBreadcrumbSegments{get{var result=new List<ScpBreadcrumbSegment>{new(){Label="/",Path="/"}};var current="";foreach(var part in(RemotePath??"").Split(new[]{'/'},StringSplitOptions.RemoveEmptyEntries)){current+="/"+part;result.Add(new ScpBreadcrumbSegment{Label="›  "+part,Path=current});}return result;}}
        public string StatusText{get=>statusText;private set{statusText=value;Notify();Notify(nameof(StatusBackground));}}public Brush StatusBrush{get=>statusBrush;private set{statusBrush=value;Notify();}}public Brush StatusBackground=>StatusText.Contains("SCP",StringComparison.OrdinalIgnoreCase)?new SolidColorBrush(Color.FromRgb(55,48,20)):StatusText.StartsWith("Connected",StringComparison.OrdinalIgnoreCase)?new SolidColorBrush(Color.FromRgb(20,57,33)):StatusText.Equals("Disconnected",StringComparison.OrdinalIgnoreCase)?new SolidColorBrush(Color.FromRgb(58,29,34)):new SolidColorBrush(Color.FromRgb(55,48,20));
        public ObservableCollection<ScpEntry> LocalEntries{get;}=new();public ObservableCollection<ScpEntry> RemoteEntries{get;}=new();public ObservableCollection<ScpTransferItem> Transfers{get;}
        public Visibility LocalLoadingVisibility=>localLoading?Visibility.Visible:Visibility.Collapsed;
        public Visibility RemoteLoadingVisibility=>remoteLoading?Visibility.Visible:Visibility.Collapsed;
        public bool IsSftp=>client?.IsConnected==true;public bool IsConnected=>client?.IsConnected==true||scpClient?.IsConnected==true;public string TransferModeText=>IsSftp?"SFTP browser":"Classic SCP";public Visibility ScpHelpVisibility=>IsSftp?Visibility.Collapsed:Visibility.Visible;
        public int ActiveTransferCount=>Transfers.Count(item=>ReferenceEquals(item.Workspace,this)&&item.IsActive);public Visibility ActivityVisibility=>ActiveTransferCount>0?Visibility.Visible:Visibility.Collapsed;
        internal ScpWorkspace(SessionNode node,ResolvedSessionCredentials credentials,ObservableCollection<ScpTransferItem> transfers){this.node=node;this.credentials=credentials;relay=RelayRouteResolver.Resolve(node.Host,node.FilePath);Transfers=transfers;}
        public async Task ConnectAsync(bool showErrors=true){if(busy)return;busy=true;suppressConnectionErrors=!showErrors;LastConnectionError=null;StatusText="Connecting";StatusBrush=Brushes.Goldenrod;Exception sftpError=null;try{await Task.Run(()=>{try{client?.Dispose();client=RoutedSshClients.Sftp(node,credentials.User,credentials.Password,relay);client.ConnectionInfo.Timeout=TimeSpan.FromSeconds(90);client.OperationTimeout=TimeSpan.FromSeconds(120);client.Connect();}catch(Exception ex){sftpError=ex;client?.Dispose();client=null;scpClient?.Dispose();scpClient=RoutedSshClients.Scp(node,credentials.User,credentials.Password,RemotePathTransformation.ShellQuote,relay);scpClient.ConnectionInfo.Timeout=TimeSpan.FromSeconds(90);scpClient.OperationTimeout=TimeSpan.FromSeconds(120);scpClient.Connect();}});StatusText=IsSftp?"Connected · SFTP":"Connected · SCP · Resume unavailable";StatusBrush=IsSftp?Brushes.LimeGreen:Brushes.Goldenrod;await RefreshAsync();}catch(Exception ex){RemoteEntries.Clear();StatusText="Connection failed";StatusBrush=Brushes.IndianRed;var detail=sftpError==null?ex.Message:"SFTP: "+sftpError.Message+Environment.NewLine+"SCP: "+ex.Message;LastConnectionError=detail;if(showErrors)ModernMessageWindow.ShowMessage(Application.Current.Windows.OfType<ScpFileTransferWindow>().FirstOrDefault(),"SCP connection failed",Name+Environment.NewLine+detail,ModernMessageKind.Error);}finally{suppressConnectionErrors=false;busy=false;NotifyAll();}}
        public async Task DisconnectAsync()
        {
            var oldSftp=client;var oldScp=scpClient;client=null;scpClient=null;
            RemoteEntries.Clear();StatusText="Disconnected";StatusBrush=Brushes.IndianRed;NotifyAll();
            await Task.Run(()=>DisposeClients(oldSftp,oldScp));
        }

        public void AbortCurrentOperations()
        {
            var oldSftp=client;var oldScp=scpClient;client=null;scpClient=null;
            StatusText="Transfer canceled · reconnect required";StatusBrush=Brushes.IndianRed;NotifyAll();
            _=Task.Run(()=>DisposeClients(oldSftp,oldScp));
        }

        public async Task ResumeTransferAsync(ScpTransferItem transfer)
        {
            if(transfer==null||!transfer.CanResume)return;
            transfer.PrepareResume();
            try
            {
                if(!IsConnected)await ConnectAsync(false);
                if(!IsConnected)throw new IOException("The device could not be reconnected.");
                if(transfer.Direction=="Upload")
                {
                    if(!File.Exists(transfer.LocalPath))throw new FileNotFoundException("The local source file no longer exists.",transfer.LocalPath);
                    await UploadIntoTransferAsync(transfer,transfer.LocalPath,transfer.RemotePath,IsSftp);
                    transfer.Complete();await LoadRemoteAsync();
                }
                else if(transfer.Direction=="Download")
                {
                    await DownloadIntoTransferAsync(transfer,transfer.RemotePath,transfer.LocalPath,IsSftp);
                    transfer.Complete();await LoadLocalAsync();
                }
            }
            catch(OperationCanceledException){transfer.MarkCanceled();}
            catch(Exception ex){transfer.Fail(ex.Message);}
            NotifyAll();
        }

        private static void DisposeClients(SftpClient sftp,ScpClient scp)
        {
            try{if(sftp?.IsConnected==true)sftp.Disconnect();}catch{}try{sftp?.Dispose();}catch{}
            try{if(scp?.IsConnected==true)scp.Disconnect();}catch{}try{scp?.Dispose();}catch{}
        }
        public async Task RefreshAsync(){await LoadLocalAsync();await LoadRemoteAsync();}
        public async Task LoadLocalAsync()
        {
            var loading=BeginLoadingDelay(true);
            try{var entries=await Task.Run(()=>new DirectoryInfo(LocalPath).EnumerateFileSystemInfos().OrderByDescending(item=>(item.Attributes&FileAttributes.Directory)!=0).ThenBy(item=>item.Name,StringComparer.CurrentCultureIgnoreCase).Select(ScpEntry.FromLocal).ToList());Replace(LocalEntries,entries);}
            catch(Exception ex){StatusText=ex.Message;Notify();}
            finally{EndLoadingDelay(true,loading);}
        }
        public async Task LoadRemoteAsync()
        {
            var loading=BeginLoadingDelay(false);
            if(client?.IsConnected!=true){Replace(RemoteEntries,Array.Empty<ScpEntry>());NotifyAll();EndLoadingDelay(false,loading);return;}
            try
            {
                var candidates=new[]{RemotePath,client.WorkingDirectory,".","/intflash","intflash:","/"}.Where(path=>!string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.Ordinal).ToList();
                List<ScpEntry> entries=null;string resolvedPath=null;Exception lastError=null;
                foreach(var candidate in candidates){try{entries=await Task.Run(()=>client.ListDirectory(candidate).Where(item=>item.Name!="."&&item.Name!="..").OrderByDescending(item=>item.IsDirectory).ThenBy(item=>item.Name,StringComparer.CurrentCultureIgnoreCase).Select(item=>ScpEntry.FromRemote(item)).ToList());resolvedPath=candidate=="."?client.WorkingDirectory:candidate;break;}catch(Exception candidateError){lastError=candidateError;}}
                if(entries==null)throw lastError??new IOException("No readable remote directory was found.");
                RemotePath=string.IsNullOrWhiteSpace(resolvedPath)?"/":resolvedPath;Replace(RemoteEntries,entries);
            }
            catch(Exception ex)
            {
                // Some network-device SSH servers (notably Mocana on Fabric Engine)
                // accept the SFTP subsystem but reject the first directory request with
                // the generic SSH_FX_FAILURE response. Treat that as unsupported SFTP
                // and continue with classic SCP instead of failing the whole tab.
                try
                {
                    await Task.Run(()=>
                    {
                        client?.Dispose();client=null;
                        scpClient?.Dispose();
                        scpClient=RoutedSshClients.Scp(node,credentials.User,credentials.Password,RemotePathTransformation.ShellQuote,relay);
                        scpClient.ConnectionInfo.Timeout=TimeSpan.FromSeconds(12);
                        scpClient.OperationTimeout=TimeSpan.FromSeconds(45);
                        scpClient.Connect();
                    });
                    Replace(RemoteEntries,Array.Empty<ScpEntry>());
                    StatusText="Connected · SCP · Resume unavailable";StatusBrush=Brushes.Goldenrod;NotifyAll();
                }
                catch(Exception scpError)
                {
                    StatusText="Connection failed";StatusBrush=Brushes.IndianRed;NotifyAll();
                    LastConnectionError="SFTP: "+ex.Message+Environment.NewLine+"SCP: "+scpError.Message;
                    if(!suppressConnectionErrors)ModernMessageWindow.ShowMessage(Application.Current.Windows.OfType<ScpFileTransferWindow>().FirstOrDefault(),"SCP connection failed",Name+Environment.NewLine+LastConnectionError,ModernMessageKind.Error);
                }
            }
            finally{EndLoadingDelay(false,loading);}
        }

        private CancellationTokenSource BeginLoadingDelay(bool local)
        {
            var source=new CancellationTokenSource();
            var previous=local?Interlocked.Exchange(ref localLoadingDelay,source):Interlocked.Exchange(ref remoteLoadingDelay,source);
            try{previous?.Cancel();}catch{}finally{previous?.Dispose();}
            _=ShowLoadingAfterDelayAsync(local,source);
            return source;
        }
        private async Task ShowLoadingAfterDelayAsync(bool local,CancellationTokenSource source)
        {
            try
            {
                await Task.Delay(250,source.Token);
                if(source.IsCancellationRequested)return;
                if(local){localLoading=true;Notify(nameof(LocalLoadingVisibility));}
                else{remoteLoading=true;Notify(nameof(RemoteLoadingVisibility));}
            }
            catch(OperationCanceledException){}
        }
        private void EndLoadingDelay(bool local,CancellationTokenSource source)
        {
            try{source.Cancel();}catch{}
            if(local)
            {
                if(ReferenceEquals(Interlocked.CompareExchange(ref localLoadingDelay,null,source),source)){localLoading=false;Notify(nameof(LocalLoadingVisibility));}
            }
            else if(ReferenceEquals(Interlocked.CompareExchange(ref remoteLoadingDelay,null,source),source)){remoteLoading=false;Notify(nameof(RemoteLoadingVisibility));}
            source.Dispose();
        }
        public async Task CreateRemoteFolderAsync(string name){if(client?.IsConnected!=true||string.IsNullOrWhiteSpace(name))return;await Task.Run(()=>client.CreateDirectory(RemoteCombine(RemotePath,name.Trim())));await LoadRemoteAsync();}
        public async Task SelectDefaultBulkUploadDirectoryAsync()
        {
            if(client?.IsConnected!=true)return;
            var selected=await Task.Run(() =>
            {
                var candidates=new[]
                {
                    RemoteCombine(RemotePath,"shared"),
                    "/intflash/shared",
                    RemoteCombine(client.WorkingDirectory,"shared"),
                    "/shared"
                }
                .Where(path=>!string.IsNullOrWhiteSpace(path))
                .Distinct(StringComparer.OrdinalIgnoreCase);

                foreach(var candidate in candidates)
                {
                    try
                    {
                        if(client.Exists(candidate)&&client.GetAttributes(candidate).IsDirectory)return candidate;
                    }
                    catch
                    {
                        // Some network-device SFTP servers reject individual probes.
                        // Continue with the next known shared-folder location.
                    }
                }
                return null;
            });
            if(string.IsNullOrWhiteSpace(selected))return;
            RemotePath=selected;
            await LoadRemoteAsync();
        }
        public async Task<UploadDirectoryValidationResult> ValidateUploadDirectoryAsync(string path)
        {
            var normalized=(path??string.Empty).Trim().Replace('\\','/');
            if(normalized.Length>1)normalized=normalized.TrimEnd('/');
            if(string.IsNullOrWhiteSpace(normalized))return new UploadDirectoryValidationResult(this,false,normalized,LocalizationService.Text("No destination folder was specified."));
            if(client?.IsConnected!=true)return new UploadDirectoryValidationResult(this,false,normalized,LocalizationService.Text("The destination folder cannot be verified because this device does not provide SFTP."));
            try
            {
                await Task.Run(() =>
                {
                    // A few Fabric Engine SFTP servers reject Exists/GetAttributes probes even
                    // though the directory itself can be opened. Listing is therefore the
                    // authoritative availability and access check for bulk uploads.
                    client.ListDirectory(normalized).Take(1).ToList();
                    try
                    {
                        var attributes=client.GetAttributes(normalized);
                        if(!attributes.IsDirectory)throw new IOException(LocalizationService.Text("The destination path is not a folder."));
                    }
                    catch(IOException){throw;}
                    catch
                    {
                        // The successful directory listing above is sufficient when the server
                        // does not implement a separate attributes request correctly.
                    }
                });
                RemotePath=normalized;
                return new UploadDirectoryValidationResult(this,true,normalized,null);
            }
            catch(Exception ex)
            {
                return new UploadDirectoryValidationResult(this,false,normalized,ex.Message);
            }
        }
        public async Task RenameRemoteEntryAsync(ScpEntry entry,string newName)
        {
            if(client?.IsConnected!=true)throw new InvalidOperationException("The remote device is not connected through SFTP.");
            if(entry==null||string.IsNullOrWhiteSpace(newName))return;
            var target=RemoteCombine(RemoteParentPath(entry.FullPath),newName.Trim());
            if(string.Equals(entry.FullPath,target,StringComparison.Ordinal))return;
            await Task.Run(()=>
            {
                if(client.Exists(target))throw new IOException("An item with this name already exists on the remote device.");
                client.RenameFile(entry.FullPath,target);
            });
            await LoadRemoteAsync();
        }
        public async Task DeleteRemoteEntriesAsync(IEnumerable<ScpEntry> selectedEntries)
        {
            if(client?.IsConnected!=true)throw new InvalidOperationException("The remote device is not connected through SFTP.");
            var entries=(selectedEntries??Enumerable.Empty<ScpEntry>()).Where(item=>item!=null).ToList();
            await Task.Run(()=>{foreach(var entry in entries)DeleteRemoteEntry(entry);});
            await LoadRemoteAsync();
        }
        private void DeleteRemoteEntry(ScpEntry entry)
        {
            if(entry.IsDirectory&&!entry.IsSymbolicLink)
            {
                foreach(var child in client.ListDirectory(entry.FullPath).Where(item=>item.Name!="."&&item.Name!="..").Select(ScpEntry.FromRemote).ToList())DeleteRemoteEntry(child);
                client.DeleteDirectory(entry.FullPath);
                return;
            }
            client.DeleteFile(entry.FullPath);
        }
        public async Task UploadEntryAsync(ScpEntry entry)
        {
            if(!entry.IsDirectory){await UploadAsync(entry);return;}
            var remoteRoot=RemoteCombine(RemotePath,entry.DisplayName);
            if(IsSftp)
            {
                var uploadFiles=await Task.Run(() =>
                {
                    EnsureRemoteDirectory(remoteRoot);
                    foreach(var directory in Directory.EnumerateDirectories(entry.FullPath,"*",SearchOption.AllDirectories))
                        EnsureRemoteDirectory(RemoteCombine(remoteRoot,Path.GetRelativePath(entry.FullPath,directory).Replace('\\','/')));
                    return Directory.EnumerateFiles(entry.FullPath,"*",SearchOption.AllDirectories)
                        .Select(file=>(Path:file,Relative:Path.GetRelativePath(entry.FullPath,file).Replace('\\','/'),Size:new FileInfo(file).Length))
                        .ToList();
                });
                foreach(var file in uploadFiles)await UploadFileToAsync(file.Path,RemoteCombine(remoteRoot,file.Relative),file.Relative,file.Size);
                await LoadRemoteAsync();return;
            }
            var transfer=new ScpTransferItem(this,"Upload",entry.DisplayName,entry.FullPath,remoteRoot,0);Transfers.Insert(0,transfer);try{await Task.Run(()=>{var watch=Stopwatch.StartNew();EventHandler<Renci.SshNet.Common.ScpUploadEventArgs> progress=(_,args)=>{transfer.Checkpoint();transfer.Update((ulong)Math.Max(0,args.Uploaded),watch.Elapsed);};scpClient.Uploading+=progress;try{scpClient.Upload(new DirectoryInfo(entry.FullPath),remoteRoot);}finally{scpClient.Uploading-=progress;}});transfer.Complete();}catch(OperationCanceledException){transfer.MarkCanceled();}catch(Exception ex){transfer.Fail(ex.Message);}NotifyAll();
        }
        public bool UploadTargetExists(ScpEntry entry)
        {
            // The currently displayed remote directory is authoritative for both SFTP and SCP browsing.
            return RemoteEntries.Any(item=>string.Equals(item.DisplayName,entry.DisplayName,StringComparison.Ordinal));
        }
        public bool DownloadTargetExists(ScpEntry entry)
        {
            var destination=Path.Combine(LocalPath,entry.DisplayName);
            return File.Exists(destination)||Directory.Exists(destination);
        }
        public async Task DownloadEntryAsync(ScpEntry entry)
        {
            if(!entry.IsDirectory){await DownloadAsync(entry);return;}
            var localRoot=Path.Combine(LocalPath,entry.DisplayName);Directory.CreateDirectory(localRoot);
            if(IsSftp){foreach(var file in await Task.Run(()=>EnumerateRemoteFiles(entry.FullPath))){var relative=file.FullPath.Substring(entry.FullPath.TrimEnd('/').Length).TrimStart('/').Replace('/',Path.DirectorySeparatorChar);await DownloadFileToAsync(file.FullPath,Path.Combine(localRoot,relative),file.DisplayName,file.Size);}return;}
            var transfer=new ScpTransferItem(this,"Download",entry.DisplayName,localRoot,entry.FullPath,0);Transfers.Insert(0,transfer);try{await Task.Run(()=>{var watch=Stopwatch.StartNew();EventHandler<Renci.SshNet.Common.ScpDownloadEventArgs> progress=(_,args)=>{transfer.Checkpoint();transfer.SetTotal(args.Size);transfer.Update((ulong)Math.Max(0,args.Downloaded),watch.Elapsed);};scpClient.Downloading+=progress;try{scpClient.Download(entry.FullPath,new DirectoryInfo(localRoot));}finally{scpClient.Downloading-=progress;}});transfer.Complete();await LoadLocalAsync();}catch(OperationCanceledException){transfer.MarkCanceled();}catch(Exception ex){transfer.Fail(ex.Message);}NotifyAll();
        }
        public async Task<BulkDownloadDeviceResult> DownloadSelectedFilesAsync(BulkDownloadRequest request,CancellationToken cancellationToken=default,Action<BulkDownloadStage,string> progress=null)
        {
            var firstTransferNumber=Transfers.Where(item=>ReferenceEquals(item.Workspace,this)).Select(item=>item.Number).DefaultIfEmpty(0).Max();
            var deviceFolder=Path.Combine(request.TargetFolder,SanitizeFileName(Name));Directory.CreateDirectory(deviceFolder);
            cancellationToken.ThrowIfCancellationRequested();progress?.Invoke(BulkDownloadStage.Preparing,"Preparing download");
            if(request.FullTech){progress?.Invoke(BulkDownloadStage.Downloading,"Generating fulltech");await GenerateAndDownloadFullTechAsync(deviceFolder);}
            // Do not rely exclusively on imported model metadata here. Many Fabric Engine
            // sessions only contain a model name (for example "5320-..."), so a strict
            // "FabricEngine" string check silently skipped the requested preparation.
            if(request.Configs&&(request.SaveConfig||request.BackupConfig)){cancellationToken.ThrowIfCancellationRequested();await PrepareFabricEngineConfigurationAsync(request,progress);}
            var collectFiles=request.Logs||request.Configs||request.HiddenFiles;
            if(collectFiles&&IsSftp)
            {
                cancellationToken.ThrowIfCancellationRequested();progress?.Invoke(BulkDownloadStage.Preparing,"Discovering selected files");
                var rootFiles=await Task.Run(()=>ListRemoteDirectoryFiles("/intflash"));
                var sharedFiles=await Task.Run(()=>ListRemoteDirectoryFiles("/intflash/shared"));
                var queue=rootFiles.Where(file=>MatchesRootSelection(file.DisplayName,request)).Select(file=>(File:file,Local:Path.Combine(deviceFolder,file.DisplayName))).Concat(sharedFiles.Where(file=>MatchesSharedSelection(file.DisplayName,request)).Select(file=>(File:file,Local:Path.Combine(deviceFolder,"shared",file.DisplayName)))).Select(value=>(value.File.FullPath,value.Local,value.File.DisplayName,value.File.Size,Transfer:new ScpTransferItem(this,"Download",value.File.DisplayName,value.Local,value.File.FullPath,value.File.Size))).ToList();
                foreach(var item in queue){item.Transfer.SetStatus("Queued");Transfers.Add(item.Transfer);}
                progress?.Invoke(BulkDownloadStage.Downloading,"Downloading selected files");
                foreach(var item in queue){cancellationToken.ThrowIfCancellationRequested();item.Transfer.SetStatus("Transferring");await DownloadFileToAsync(item.FullPath,item.Local,item.DisplayName,item.Size,item.Transfer);}
            }
            else if(collectFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();progress?.Invoke(BulkDownloadStage.Downloading,"Downloading selected files");
                var temporary=Path.Combine(deviceFolder,".acli-download-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temporary);var transfer=new ScpTransferItem(this,"Download","Selected files",deviceFolder,"/intflash + /intflash/shared",0);Transfers.Insert(0,transfer);
                try
                {
                    var patterns=new List<(string Remote,string Local)>();if(request.Logs){patterns.Add(("/intflash/log.*","root"));patterns.Add(("/intflash/shared/log.*","shared"));}if(request.Configs){patterns.Add(("/intflash/*.cfg","root"));patterns.Add(("/intflash/*.tgz","root"));patterns.Add(("/intflash/shared/*.cfg","shared"));}if(request.HiddenFiles)patterns.Add(("/intflash/*.txt","root"));
                    await Task.Run(()=>{var watch=Stopwatch.StartNew();using var wildcardClient=RoutedSshClients.Scp(node,credentials.User,credentials.Password,RemotePathTransformation.None,relay);wildcardClient.ConnectionInfo.Timeout=TimeSpan.FromSeconds(12);wildcardClient.OperationTimeout=TimeSpan.FromSeconds(45);wildcardClient.Connect();EventHandler<Renci.SshNet.Common.ScpDownloadEventArgs> progress=(_,args)=>{transfer.Checkpoint();transfer.SetTotal(args.Size);transfer.Update((ulong)Math.Max(0,args.Downloaded),watch.Elapsed);};wildcardClient.Downloading+=progress;try{foreach(var pattern in patterns){var folder=Path.Combine(temporary,pattern.Local);Directory.CreateDirectory(folder);try{wildcardClient.Download(pattern.Remote,new DirectoryInfo(folder));}catch{}}}finally{wildcardClient.Downloading-=progress;wildcardClient.Disconnect();}});
                    foreach(var file in Directory.EnumerateFiles(temporary,"*",SearchOption.AllDirectories)){if(ProtectedHiddenFiles.Contains(Path.GetFileName(file)))continue;var relative=Path.GetRelativePath(temporary,file);if(relative.StartsWith("root"+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))relative=relative.Substring(5);var destination=Path.Combine(deviceFolder,relative);Directory.CreateDirectory(Path.GetDirectoryName(destination)!);File.Move(file,destination,true);}transfer.Complete();
                }
                catch(OperationCanceledException){transfer.MarkCanceled();}catch(Exception ex){transfer.Fail(ex.Message);}finally{try{Directory.Delete(temporary,true);}catch{}}NotifyAll();
            }
            cancellationToken.ThrowIfCancellationRequested();progress?.Invoke(BulkDownloadStage.Verifying,"Verifying downloaded files");
            foreach(var item in Transfers.Where(item=>ReferenceEquals(item.Workspace,this)&&item.Number>firstTransferNumber&&item.Direction=="Download"&&item.Status=="Completed").ToList()){if(!string.IsNullOrWhiteSpace(item.LocalPath)&&!File.Exists(item.LocalPath)&&!Directory.Exists(item.LocalPath))item.Fail("Downloaded file is missing");}
            if(request.CreateArchive){cancellationToken.ThrowIfCancellationRequested();progress?.Invoke(BulkDownloadStage.Finishing,"Creating ZIP archive");await CreateDeviceArchiveAsync(deviceFolder,request.TargetFolder);}
            progress?.Invoke(BulkDownloadStage.Finishing,"Finishing");
            var failures=Transfers.Where(item=>ReferenceEquals(item.Workspace,this)&&item.Number>firstTransferNumber&&(item.Status.StartsWith("Failed",StringComparison.OrdinalIgnoreCase)||item.Status=="Canceled")).Select(item=>item.FileName+": "+item.Status).ToList();
            return new BulkDownloadDeviceResult(Name,failures.Count==0,failures);
        }
        private async Task PrepareFabricEngineConfigurationAsync(BulkDownloadRequest request,Action<BulkDownloadStage,string> progress)
        {
            if(request.SaveConfig)
            {
                progress?.Invoke(BulkDownloadStage.Preparing,"Saving current configuration");
                var saveItem=new ScpTransferItem(this,"Command","save config","",Name,0);Transfers.Insert(0,saveItem);saveItem.SetStatus("Saving configuration");
                try{await Task.Run(()=>ExecuteInteractiveCommands(new[]{"enable","save config"},TimeSpan.FromMinutes(3),true));saveItem.Complete();}catch(Exception ex){saveItem.Fail(ex.Message);}NotifyAll();
            }
            if(request.BackupConfig)
            {
                progress?.Invoke(BulkDownloadStage.Preparing,"Creating configuration archive");
                var archiveName="config_"+SanitizeFileName(Name)+"_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".tgz";
                var backupItem=new ScpTransferItem(this,"Command",archiveName,"","/intflash/"+archiveName,0);Transfers.Insert(0,backupItem);backupItem.SetStatus("Creating configuration archive");
                try
                {
                    var output=await Task.Run(()=>ExecuteInteractiveCommands(new[]{"enable","backup configure "+archiveName},TimeSpan.FromMinutes(20),true));
                    if(IsSftp)
                    {
                        var deadline=DateTime.UtcNow.AddMinutes(10);string discovered=null;
                        while(discovered==null&&DateTime.UtcNow<deadline){discovered=FindGeneratedArchive(archiveName,output);if(discovered==null)await Task.Delay(2000);}
                        if(discovered==null)throw new FileNotFoundException("The generated configuration archive was not found. SSH output: "+output.Trim(),archiveName);
                        backupItem.SetRemotePath(discovered);
                    }
                    backupItem.Complete();
                }
                catch(Exception ex){backupItem.Fail(ex.Message);}NotifyAll();
            }
        }
        private string FindGeneratedArchive(string requestedName,string commandOutput)
        {
            var baseName=Path.GetFileNameWithoutExtension(requestedName);var candidates=new List<string>{"/intflash/"+requestedName,"/intflash/shared/"+requestedName,"/"+requestedName};
            foreach(Match match in Regex.Matches(commandOutput??string.Empty,@"(?i)(/[\w./-]*"+Regex.Escape(baseName)+@"[\w.-]*)"))candidates.Insert(0,match.Groups[1].Value);
            foreach(var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase)){try{if(client.Exists(candidate)&&!client.GetAttributes(candidate).IsDirectory)return candidate;}catch{}}
            foreach(var folder in new[]{"/intflash","/intflash/shared","/"}){try{var match=client.ListDirectory(folder).Where(item=>!item.IsDirectory&&(item.Name.Equals(requestedName,StringComparison.OrdinalIgnoreCase)||item.Name.StartsWith(baseName,StringComparison.OrdinalIgnoreCase))).OrderByDescending(item=>item.LastWriteTimeUtc).FirstOrDefault();if(match!=null)return match.FullName;}catch{}}
            return null;
        }
        private async Task CreateDeviceArchiveAsync(string deviceFolder,string targetFolder)
        {
            if(!Directory.Exists(deviceFolder)||!Directory.EnumerateFileSystemEntries(deviceFolder).Any())return;
            var archiveName=SanitizeFileName(Name)+"_"+DateTime.Now.ToString("yyyyMMdd_HH-mm-ss")+".zip";var archivePath=Path.Combine(targetFolder,archiveName);var transfer=new ScpTransferItem(this,"Archive",archiveName,archivePath,deviceFolder,0);Transfers.Insert(0,transfer);transfer.SetStatus("Creating archive");
            try{await Task.Run(()=>ZipFile.CreateFromDirectory(deviceFolder,archivePath,CompressionLevel.Optimal,false));transfer.Complete();}catch(Exception ex){transfer.Fail(ex.Message);}NotifyAll();
        }
        private async Task GenerateAndDownloadFullTechAsync(string deviceFolder)
        {
            var fileName="fulltech_"+SanitizeFileName(Name)+"_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".txt";var remoteFile="/intflash/"+fileName;var localFile=Path.Combine(deviceFolder,fileName);var transfer=new ScpTransferItem(this,"Download",fileName,localFile,remoteFile,0);Transfers.Insert(0,transfer);transfer.SetStatus("Generating fulltech");
            try
            {
                var commandOutput=await Task.Run(()=>ExecuteInteractiveCommands(new[]{"enable","show fulltech file "+fileName},TimeSpan.FromMinutes(30),true));
                transfer.SetStatus("Waiting for file");
                if(IsSftp){var deadline=DateTime.UtcNow.AddMinutes(10);string discovered=null;while(discovered==null&&DateTime.UtcNow<deadline){discovered=FindGeneratedFullTech(fileName,commandOutput);if(discovered==null)await Task.Delay(2000);}if(discovered==null)throw new FileNotFoundException("The generated fulltech file was not found. SSH output: "+commandOutput.Trim(),remoteFile);remoteFile=discovered;transfer.SetRemotePath(remoteFile);var attributes=client.GetAttributes(remoteFile);transfer.SetTotal((long)attributes.Size);}
                transfer.SetStatus("Transferring");await DownloadIntoTransferAsync(transfer,remoteFile,localFile);transfer.Complete();
            }
            catch(OperationCanceledException){transfer.MarkCanceled();}catch(Exception ex){transfer.Fail(ex.Message);}NotifyAll();
        }
        private string FindGeneratedFullTech(string requestedName,string commandOutput)
        {
            var baseName=Path.GetFileNameWithoutExtension(requestedName);var candidates=new List<string>{"/intflash/"+requestedName,"/intflash/shared/"+requestedName,"/"+requestedName};
            foreach(Match match in Regex.Matches(commandOutput??string.Empty,@"(?i)(/[\w./-]*"+Regex.Escape(baseName)+@"[\w.-]*)"))candidates.Insert(0,match.Groups[1].Value);
            foreach(var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase)){try{if(client.Exists(candidate)&&!client.GetAttributes(candidate).IsDirectory)return candidate;}catch{}}
            foreach(var folder in new[]{"/intflash","/intflash/shared","/"}){try{var match=client.ListDirectory(folder).Where(item=>!item.IsDirectory&&(item.Name.Equals(requestedName,StringComparison.OrdinalIgnoreCase)||item.Name.StartsWith(baseName,StringComparison.OrdinalIgnoreCase))).OrderByDescending(item=>item.LastWriteTimeUtc).FirstOrDefault();if(match!=null)return match.FullName;}catch{}}
            return null;
        }
        private string ExecuteInteractiveCommands(IEnumerable<string> commands,TimeSpan timeout,bool confirmPrompts=false)
        {
            using var ssh=RoutedSshClients.Ssh(node,credentials.User,credentials.Password,relay);ssh.ConnectionInfo.Timeout=TimeSpan.FromSeconds(20);ssh.Connect();using var shell=ssh.CreateShellStream("acli-file-transfer",120,40,1200,800,65536);
            var drainUntil=DateTime.UtcNow.AddSeconds(2);while(DateTime.UtcNow<drainUntil){while(shell.DataAvailable)shell.Read();Thread.Sleep(100);}
            var completeOutput=new StringBuilder();var deadline=DateTime.UtcNow.Add(timeout);
            foreach(var command in commands.Where(value=>!string.IsNullOrWhiteSpace(value)))
            {
                shell.WriteLine(command);shell.Flush();var output=new StringBuilder();var lastData=DateTime.UtcNow;var received=false;var confirmationSent=false;var passwordSent=false;var promptReached=false;
                while(DateTime.UtcNow<deadline)
                {
                    if(shell.DataAvailable)
                    {
                        var chunk=shell.Read();if(!string.IsNullOrEmpty(chunk)){output.Append(chunk);received=true;lastData=DateTime.UtcNow;var current=StripTerminalSequences(output.ToString());
                            if(!passwordSent&&Regex.IsMatch(current,@"(?i)password\s*:\s*$")){shell.WriteLine(credentials.Password);shell.Flush();passwordSent=true;lastData=DateTime.UtcNow;continue;}
                            if(confirmPrompts&&!confirmationSent&&Regex.IsMatch(current,@"(?is)(\(\s*y(?:es)?\s*/\s*n(?:o)?\s*\)|\[\s*y(?:es)?\s*/\s*n(?:o)?\s*\]|continue\s*\?)\s*$")){shell.WriteLine("y");shell.Flush();confirmationSent=true;lastData=DateTime.UtcNow;continue;}
                        }
                    }
                    else if(received&&DateTime.UtcNow-lastData>TimeSpan.FromSeconds(1)&&Regex.IsMatch(StripTerminalSequences(output.ToString()),@"(?m)[^\r\n]*[>#]\s*$")){promptReached=true;break;}
                    Thread.Sleep(250);
                }
                var text=StripTerminalSequences(output.ToString());completeOutput.AppendLine(text);
                if(!promptReached)throw new TimeoutException("The switch command '"+command+"' did not finish within "+timeout.TotalMinutes.ToString("0")+" minutes. Output: "+text.Trim());
                if(Regex.IsMatch(text,@"(?i)(invalid|unknown|incomplete|ambiguous)\s+command|command\s+not\s+found|operation\s+failed|permission\s+denied|authentication\s+failed"))throw new IOException("Command '"+command+"' failed: "+text.Trim());
            }
            ssh.Disconnect();return completeOutput.ToString();
        }
        private static string StripTerminalSequences(string value)=>Regex.Replace(value??string.Empty,"\\x1B(?:[@-Z\\-_]|\\[[0-?]*[ -/]*[@-~])",string.Empty);
        private static bool MatchesRootSelection(string name,BulkDownloadRequest request){var extension=Path.GetExtension(name);return(request.Logs&&name.StartsWith("log.",StringComparison.OrdinalIgnoreCase))||(request.Configs&&(extension.Equals(".cfg",StringComparison.OrdinalIgnoreCase)||extension.Equals(".tgz",StringComparison.OrdinalIgnoreCase)))||(request.HiddenFiles&&extension.Equals(".txt",StringComparison.OrdinalIgnoreCase)&&!ProtectedHiddenFiles.Contains(name));}
        private static bool MatchesSharedSelection(string name,BulkDownloadRequest request){var extension=Path.GetExtension(name);return(request.Logs&&name.StartsWith("log.",StringComparison.OrdinalIgnoreCase))||(request.Configs&&extension.Equals(".cfg",StringComparison.OrdinalIgnoreCase));}
        private static string SanitizeFileName(string value){foreach(var character in Path.GetInvalidFileNameChars())value=value.Replace(character,'_');return string.IsNullOrWhiteSpace(value)?"device":value;}
        private List<ScpEntry> EnumerateRemoteFiles(string root){var result=new List<ScpEntry>();var pending=new Stack<string>();var visited=new HashSet<string>(StringComparer.Ordinal);pending.Push(root);while(pending.Count>0){var folder=pending.Pop();if(!visited.Add(folder))continue;IEnumerable<Renci.SshNet.Sftp.ISftpFile> items;try{items=client.ListDirectory(folder).ToList();}catch{continue;}foreach(var item in items){if(item.Name=="."||item.Name=="..")continue;if(item.IsDirectory&&!item.IsSymbolicLink)pending.Push(item.FullName);else if(!item.IsDirectory)result.Add(ScpEntry.FromRemote(item));}}return result;}
        private List<ScpEntry> ListRemoteDirectoryFiles(string path){try{return client.ListDirectory(path).Where(item=>item.Name!="."&&item.Name!=".."&&!item.IsDirectory).OrderBy(item=>item.Name,StringComparer.CurrentCultureIgnoreCase).Select(ScpEntry.FromRemote).ToList();}catch{return new List<ScpEntry>();}}
        private void EnsureRemoteDirectory(string path){var current="";foreach(var part in path.Split(new[]{'/'},StringSplitOptions.RemoveEmptyEntries)){current+="/"+part;if(!client.Exists(current))client.CreateDirectory(current);}}
        private async Task UploadFileToAsync(string localFile,string remoteFile,string label,long size){var transfer=new ScpTransferItem(this,"Upload",label,localFile,remoteFile,size);Transfers.Insert(0,transfer);try{await UploadIntoTransferAsync(transfer,localFile,remoteFile,false);transfer.Complete();}catch(OperationCanceledException){transfer.MarkCanceled();}catch(Exception ex){transfer.Fail(ex.Message);}NotifyAll();}
        private async Task DownloadFileToAsync(string remoteFile,string localFile,string label,long size,ScpTransferItem existing=null){Directory.CreateDirectory(Path.GetDirectoryName(localFile)!);var transfer=existing??new ScpTransferItem(this,"Download",label,localFile,remoteFile,size);if(existing==null)Transfers.Insert(0,transfer);try{await DownloadIntoTransferAsync(transfer,remoteFile,localFile);transfer.Complete();}catch(OperationCanceledException){transfer.MarkCanceled();throw;}catch(Exception ex){transfer.Fail(ex.Message);}NotifyAll();}
        private async Task UploadIntoTransferAsync(ScpTransferItem transfer,string localFile,string remoteFile,bool resume)
        {
            await Task.Run(()=>
            {
                var localSize=new FileInfo(localFile).Length;transfer.SetTotal(localSize);long offset=0;
                if(client?.IsConnected==true)
                {
                    if(resume&&client.Exists(remoteFile)){offset=(long)client.GetAttributes(remoteFile).Size;if(offset>localSize)offset=0;}
                    using var source=File.OpenRead(localFile);source.Position=offset;
                    using var destination=client.Open(remoteFile,offset>0?FileMode.OpenOrCreate:FileMode.Create,FileAccess.Write);destination.Position=offset;
                    CopyWithProgress(source,destination,transfer,offset);
                }
                else
                {
                    using var source=File.OpenRead(localFile);var watch=Stopwatch.StartNew();
                    EventHandler<Renci.SshNet.Common.ScpUploadEventArgs> progress=(_,args)=>{transfer.Checkpoint();transfer.Update((ulong)Math.Max(0,args.Uploaded),watch.Elapsed);};
                    scpClient.Uploading+=progress;try{scpClient.Upload(source,remoteFile);}finally{scpClient.Uploading-=progress;}
                }
            });
        }
        private async Task DownloadIntoTransferAsync(ScpTransferItem transfer,string remoteFile,string localFile,bool resume=false){Directory.CreateDirectory(Path.GetDirectoryName(localFile)!);await Task.Run(()=>{if(client?.IsConnected==true){var remoteSize=(long)client.GetAttributes(remoteFile).Size;transfer.SetTotal(remoteSize);var offset=resume&&File.Exists(localFile)?new FileInfo(localFile).Length:0;if(offset>remoteSize)offset=0;using var source=client.OpenRead(remoteFile);source.Position=offset;using var destination=new FileStream(localFile,offset>0?FileMode.OpenOrCreate:FileMode.Create,FileAccess.Write,FileShare.Read);destination.Position=offset;CopyWithProgress(source,destination,transfer,offset);}else{using var stream=File.Create(localFile);var watch=Stopwatch.StartNew();EventHandler<Renci.SshNet.Common.ScpDownloadEventArgs> progress=(_,args)=>{transfer.Checkpoint();if(transfer.TotalBytes==0)transfer.SetTotal(args.Size);transfer.Update((ulong)Math.Max(0,args.Downloaded),watch.Elapsed);};scpClient.Downloading+=progress;try{scpClient.Download(remoteFile,stream);}finally{scpClient.Downloading-=progress;}}});}
        private static void CopyWithProgress(Stream source,Stream destination,ScpTransferItem transfer,long offset)
        {
            var buffer=new byte[128*1024];var transferred=offset;var watch=Stopwatch.StartNew();int count;
            transfer.Update((ulong)Math.Max(0,transferred),watch.Elapsed);
            while((count=source.Read(buffer,0,buffer.Length))>0){transfer.Checkpoint();destination.Write(buffer,0,count);transferred+=count;transfer.Update((ulong)transferred,watch.Elapsed);}
            destination.Flush();
        }
        public async Task<bool> UploadAsync(ScpEntry entry,string destinationDirectory=null){if(client?.IsConnected!=true&&scpClient?.IsConnected!=true)return false;var destination=RemoteCombine(destinationDirectory??RemotePath,entry.DisplayName);var transfer=new ScpTransferItem(this,"Upload",entry.DisplayName,entry.FullPath,destination,entry.Size);Transfers.Insert(0,transfer);NotifyAll();try{await Task.Run(()=>{using var stream=File.OpenRead(entry.FullPath);var watch=Stopwatch.StartNew();if(client?.IsConnected==true)client.UploadFile(stream,destination,true,value=>{transfer.Checkpoint();transfer.Update(value,watch.Elapsed);});else{EventHandler<Renci.SshNet.Common.ScpUploadEventArgs> progress=(_,args)=>{transfer.Checkpoint();transfer.Update((ulong)Math.Max(0,args.Uploaded),watch.Elapsed);};scpClient.Uploading+=progress;try{scpClient.Upload(stream,destination);}finally{scpClient.Uploading-=progress;}}});transfer.Complete();await LoadRemoteAsync();NotifyAll();return true;}catch(OperationCanceledException){transfer.MarkCanceled();}catch(Exception ex){transfer.Fail(ex.Message);}NotifyAll();return false;}
        public async Task DownloadAsync(ScpEntry entry){if(client?.IsConnected!=true&&scpClient?.IsConnected!=true)return;var destination=Path.Combine(LocalPath,string.IsNullOrWhiteSpace(entry.DisplayName)?"download":entry.DisplayName);var transfer=new ScpTransferItem(this,"Download",entry.DisplayName,destination,entry.FullPath,entry.Size);Transfers.Insert(0,transfer);NotifyAll();try{await Task.Run(()=>{using var stream=File.Create(destination);var watch=Stopwatch.StartNew();if(client?.IsConnected==true)client.DownloadFile(entry.FullPath,stream,value=>{transfer.Checkpoint();transfer.Update(value,watch.Elapsed);});else{EventHandler<Renci.SshNet.Common.ScpDownloadEventArgs> progress=(_,args)=>{transfer.Checkpoint();if(transfer.TotalBytes==0)transfer.SetTotal(args.Size);transfer.Update((ulong)Math.Max(0,args.Downloaded),watch.Elapsed);};scpClient.Downloading+=progress;try{scpClient.Download(entry.FullPath,stream);}finally{scpClient.Downloading-=progress;}}});transfer.Complete();await LoadLocalAsync();}catch(OperationCanceledException){transfer.MarkCanceled();}catch(Exception ex){transfer.Fail(ex.Message);}NotifyAll();}
        private static string RemoteCombine(string folder,string name)=>folder=="/"?"/"+name:folder.TrimEnd('/')+"/"+name;
        private static string RemoteParentPath(string value){var normalized=(value??"/").TrimEnd('/');var index=normalized.LastIndexOf('/');return index<=0?"/":normalized.Substring(0,index);}
        private static void Replace<T>(ObservableCollection<T> target,IEnumerable<T> values){Application.Current.Dispatcher.Invoke(()=>{target.Clear();foreach(var value in values)target.Add(value);});}
        internal static string FormatSize(long size){if(size<1024)return size+" B";if(size<1048576)return(size/1024d).ToString("0.0")+" KB";if(size<1073741824)return(size/1048576d).ToString("0.0")+" MB";return(size/1073741824d).ToString("0.0")+" GB";}
        public void Dispose(){var oldSftp=client;var oldScp=scpClient;client=null;scpClient=null;_=Task.Run(()=>DisposeClients(oldSftp,oldScp));}public event PropertyChangedEventHandler PropertyChanged;private void Notify([CallerMemberName]string name=null){var dispatcher=Application.Current?.Dispatcher;if(dispatcher==null||dispatcher.HasShutdownStarted)return;if(dispatcher.CheckAccess())PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(name));else dispatcher.BeginInvoke(new Action(()=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(name))));}public void NotifyAll()=>Notify(null);
    }

    public sealed record UploadDirectoryValidationResult(ScpWorkspace Workspace,bool Success,string NormalizedPath,string Error);
    public sealed record BulkUploadDeviceResult(string Device,bool Success,string Error);

    public sealed class ScpEntry
    {
        public string DisplayName{get;init;}public string FullPath{get;init;}public bool IsDirectory{get;init;}public bool IsSymbolicLink{get;init;}public long Size{get;init;}public DateTime Modified{get;init;}public string Permissions{get;init;}public ImageSource IconImage=>ExplorerIconProvider.GetIcon(DisplayName,IsDirectory);public string SizeText=>IsDirectory?"Folder":ScpWorkspace.FormatSize(Size);public string ModifiedText=>Modified.ToLocalTime().ToString("g");
        public static ScpEntry FromLocal(FileSystemInfo info){var directory=(info.Attributes&FileAttributes.Directory)!=0;return new ScpEntry{DisplayName=info.Name,FullPath=info.FullName,IsDirectory=directory,IsSymbolicLink=(info.Attributes&FileAttributes.ReparsePoint)!=0,Size=directory?0:((FileInfo)info).Length,Modified=info.LastWriteTimeUtc,Permissions=""};}
        public static ScpEntry FromRemote(Renci.SshNet.Sftp.ISftpFile file)=>new(){DisplayName=file.Name,FullPath=file.FullName,IsDirectory=file.IsDirectory,IsSymbolicLink=file.IsSymbolicLink,Size=(long)file.Attributes.Size,Modified=file.LastWriteTimeUtc,Permissions=file.Attributes.ToString()};
    }

    internal sealed class ScpEntryComparer:IComparer
    {
        private readonly string member;private readonly int direction;public ScpEntryComparer(string member,ListSortDirection direction){this.member=member;this.direction=direction==ListSortDirection.Ascending?1:-1;}
        public int Compare(object left,object right){if(left is not ScpEntry a||right is not ScpEntry b)return 0;if(a.IsDirectory!=b.IsDirectory)return a.IsDirectory?-1:1;var result=member switch{nameof(ScpEntry.Size)=>a.Size.CompareTo(b.Size),nameof(ScpEntry.Modified)=>a.Modified.CompareTo(b.Modified),nameof(ScpEntry.Permissions)=>StringComparer.CurrentCultureIgnoreCase.Compare(a.Permissions,b.Permissions),_=>StringComparer.CurrentCultureIgnoreCase.Compare(a.DisplayName,b.DisplayName)};return result*direction;}
    }

    internal static class ExplorerIconProvider
    {
        private const uint ShgfiIcon=0x100,ShgfiSmallIcon=0x1,ShgfiUseFileAttributes=0x10;
        private const uint FileAttributeDirectory=0x10,FileAttributeNormal=0x80;
        private static readonly Dictionary<string,ImageSource> Cache=new(StringComparer.OrdinalIgnoreCase);

        public static ImageSource GetIcon(string name,bool directory)
        {
            var key=directory?"<folder>":Path.GetExtension(name??string.Empty);
            if(string.IsNullOrWhiteSpace(key))key="<file>";
            lock(Cache)
            {
                if(Cache.TryGetValue(key,out var cached))return cached;
                var lookup=directory?"folder":("file"+(key=="<file>"?string.Empty:key));
                var info=new ShellFileInfo();
                SHGetFileInfo(lookup,directory?FileAttributeDirectory:FileAttributeNormal,ref info,(uint)Marshal.SizeOf<ShellFileInfo>(),ShgfiIcon|ShgfiSmallIcon|ShgfiUseFileAttributes);
                if(info.IconHandle==IntPtr.Zero)return null;
                try
                {
                    var image=Imaging.CreateBitmapSourceFromHIcon(info.IconHandle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                    image.Freeze();
                    Cache[key]=image;
                    return image;
                }
                finally{DestroyIcon(info.IconHandle);}
            }
        }

        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        private struct ShellFileInfo{public IntPtr IconHandle;public int IconIndex;public uint Attributes;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]public string DisplayName;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)]public string TypeName;}
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]private static extern IntPtr SHGetFileInfo(string path,uint attributes,ref ShellFileInfo info,uint infoSize,uint flags);
        [DllImport("user32.dll")]private static extern bool DestroyIcon(IntPtr icon);
    }
    public sealed class ScpBreadcrumbSegment{public string Label{get;init;}public string Path{get;init;}}

    public sealed class ScpTransferItem:INotifyPropertyChanged
    {
        private static int nextNumber;private readonly ManualResetEventSlim pauseGate=new(true);private volatile bool canceled;private double progress;private string status="Transferring";private double bytesPerSecond;private long totalBytes;private long lastProgressNotificationTicks;private int progressNotificationPending;
        public int Number{get;}=Interlocked.Increment(ref nextNumber);public ScpWorkspace Workspace{get;}public string SessionName=>Workspace.Name;public string Direction{get;}public string DirectionGlyph=>Direction=="Upload"?"\uE72A":Direction=="Archive"?"\uE7B8":"\uE72B";public string FileName{get;}public string LocalPath{get;}public string RemotePath{get;private set;}public long TotalBytes=>totalBytes;public ulong TransferredBytes{get;private set;}
        public double Progress{get=>progress;private set{progress=value;Notify();Notify(nameof(ProgressText));Notify(nameof(EtaText));Notify(nameof(ProgressVisibility));Notify(nameof(RowBackground));}}public string ProgressText=>Progress.ToString("0")+"%";public string SpeedText=>bytesPerSecond<=0?"—":ScpWorkspace.FormatSize((long)bytesPerSecond)+"/s";public string EtaText=>bytesPerSecond<=0||TotalBytes<=0||TransferredBytes>=(ulong)TotalBytes?"—":TimeSpan.FromSeconds(Math.Max(0,(TotalBytes-(long)TransferredBytes)/bytesPerSecond)).ToString(@"mm\:ss");public string Status{get=>status;private set{status=value;Notify();Notify(nameof(IsActive));Notify(nameof(PauseGlyph));Notify(nameof(StatusGlyph));Notify(nameof(StatusBrush));Notify(nameof(PauseVisibility));Notify(nameof(OpenFolderVisibility));Notify(nameof(StatusDisplayText));Notify(nameof(ProgressVisibility));Notify(nameof(RowBackground));Notify(nameof(TransferSizeText));}}
        public bool IsActive=>Status=="Transferring"||Status=="Paused"||Status=="Generating fulltech"||Status=="Waiting for file"||Status=="Creating archive";public Visibility PauseVisibility=>(Status=="Transferring"||Status=="Paused")?Visibility.Visible:Visibility.Collapsed;public Visibility OpenFolderVisibility=>IsActive?Visibility.Collapsed:Visibility.Visible;public string PauseGlyph=>Status=="Paused"?"\uE768":"\uE769";public string StatusGlyph=>Status=="Completed"?"\uE73E":Status=="Queued"?"\uE823":IsActive?"\uE895":"\uE711";public Brush StatusBrush=>Status=="Completed"?new SolidColorBrush(Color.FromRgb(33,217,139)):Status=="Queued"?new SolidColorBrush(Color.FromRgb(242,188,59)):Status=="Transferring"?new SolidColorBrush(Color.FromRgb(22,137,232)):IsActive||Status=="Paused"?Brushes.Goldenrod:Brushes.IndianRed;public string TransferSizeText=>TotalBytes<=0?"—":TransferredBytes>0&&Status!="Completed"?ScpWorkspace.FormatSize((long)TransferredBytes)+" / "+ScpWorkspace.FormatSize(TotalBytes):ScpWorkspace.FormatSize(TotalBytes);public string StatusDisplayText=>Status=="Transferring"?ProgressText:Status.StartsWith("Failed",StringComparison.OrdinalIgnoreCase)?LocalizationService.Text("Failed"):LocalizationService.Text(Status);public Visibility ProgressVisibility=>Status=="Transferring"||Status=="Paused"?Visibility.Visible:Visibility.Collapsed;public Brush RowBackground=>Status=="Transferring"?new SolidColorBrush(Color.FromArgb(48,126,88,220)):Brushes.Transparent;
        public bool CanResume=>(Status=="Canceled"||Status.StartsWith("Failed",StringComparison.OrdinalIgnoreCase))&&(Direction=="Upload"||Direction=="Download")&&TotalBytes>0;
        public Visibility ResumeVisibility=>CanResume?Visibility.Visible:Visibility.Collapsed;
        public string ResumeToolTip=>Workspace.IsSftp?"Resume transfer":"Retry transfer from the beginning (SCP does not support resume)";
        public ScpTransferItem(ScpWorkspace workspace,string direction,string file,string localPath,string remotePath,long total){Workspace=workspace;Direction=direction;FileName=file;LocalPath=localPath;RemotePath=remotePath;totalBytes=Math.Max(0,total);}public void SetTotal(long value){totalBytes=Math.Max(0,value);Notify(nameof(TotalBytes));Notify(nameof(EtaText));Notify(nameof(TransferSizeText));Notify(nameof(CanResume));Notify(nameof(ResumeVisibility));}
        public void Checkpoint(){pauseGate.Wait();if(canceled)throw new OperationCanceledException();}
        public void SetStatus(string value)=>Status=value;
        public void PrepareResume(){canceled=false;pauseGate.Set();bytesPerSecond=0;Status="Resuming";Notify(nameof(CanResume));Notify(nameof(ResumeVisibility));Notify(nameof(ResumeToolTip));}
        public void SetRemotePath(string value){RemotePath=value;Notify(nameof(RemotePath));}
        public void TogglePause(){if(!IsActive)return;if(Status=="Paused"){Status="Transferring";pauseGate.Set();}else{Status="Paused";pauseGate.Reset();}}
        public void Cancel(){canceled=true;pauseGate.Set();Status="Canceled";NotifyResume();}public void MarkCanceled(){Status="Canceled";NotifyResume();}
        public void Update(ulong value,TimeSpan elapsed)
        {
            TransferredBytes=value;progress=TotalBytes<=0?0:Math.Min(100,value*100d/TotalBytes);bytesPerSecond=elapsed.TotalSeconds<=0?0:value/elapsed.TotalSeconds;
            var now=Stopwatch.GetTimestamp();var minimumTicks=Stopwatch.Frequency/8; // at most 8 visual updates per second
            var previous=Interlocked.Read(ref lastProgressNotificationTicks);
            if(now-previous<minimumTicks||Interlocked.Exchange(ref progressNotificationPending,1)!=0)return;
            Interlocked.Exchange(ref lastProgressNotificationTicks,now);
            var dispatcher=Application.Current?.Dispatcher;
            if(dispatcher==null||dispatcher.HasShutdownStarted){Interlocked.Exchange(ref progressNotificationPending,0);return;}
            dispatcher.BeginInvoke(new Action(()=>
            {
                Interlocked.Exchange(ref progressNotificationPending,0);
                Notify(nameof(TransferredBytes));Notify(nameof(TransferSizeText));Notify(nameof(Progress));Notify(nameof(ProgressText));Notify(nameof(SpeedText));Notify(nameof(EtaText));
            }),System.Windows.Threading.DispatcherPriority.Background);
        }
        public void Complete(){Progress=100;Status="Completed";NotifyResume();}public void Fail(string message){Status="Failed: "+message;NotifyResume();}private void NotifyResume(){Notify(nameof(CanResume));Notify(nameof(ResumeVisibility));Notify(nameof(ResumeToolTip));}public event PropertyChangedEventHandler PropertyChanged;private void Notify([CallerMemberName]string name=null)=>Application.Current.Dispatcher.BeginInvoke(new Action(()=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(name))));
    }
}
