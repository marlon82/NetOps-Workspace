using ACLISessionManager.Wpf.Models;using ACLISessionManager.Wpf.Services;using System;using System.Collections.Generic;using System.Collections.ObjectModel;using System.IO;using System.Linq;using System.Text;using System.Windows;using System.Windows.Controls;
namespace ACLISessionManager.Wpf
{
 public sealed class DiscoveredDeviceImportRow
 {
  public bool Selected{get;set;}=true;public string Name{get;set;}public string Host{get;set;}public string DeviceType{get;set;}public string Software{get;set;}public string Location{get;set;}public string Uptime{get;set;}public List<ConnectionProfile> Profiles{get;set;}public ConnectionProfile SelectedProfile{get;set;}public string MatchStatus{get;set;}
 }
 sealed class DiscoveredDeviceFolderChoice
 {
  public string DisplayName{get;set;}public string FullPath{get;set;}
 }
 public partial class DiscoveredDeviceImportWindow:Window
 {
  readonly ObservableCollection<DiscoveredDeviceImportRow> rows;readonly string sessionRoot;
  public int ImportedCount{get;private set;}
  public DiscoveredDeviceImportWindow(IEnumerable<SnmpDiscoveredDevice> devices)
  {
   InitializeComponent();ThemeWindowManager.Prepare(this);SourceInitialized+=(_,__)=>ThemeWindowManager.Apply(this);sessionRoot=NetOpsDataPath.Combine("Sessions");Directory.CreateDirectory(sessionRoot);LoadFolders();var profiles=ProfileRepository.Load();rows=new ObservableCollection<DiscoveredDeviceImportRow>((devices??Enumerable.Empty<SnmpDiscoveredDevice>()).Select(device=>new DiscoveredDeviceImportRow{Selected=device.SnmpReadable&&device.MatchedSshProfileId.HasValue&&!string.IsNullOrWhiteSpace(device.Address),Name=device.Name,Host=device.Address,DeviceType=device.Description,Software=device.SoftwareVersion,Location=device.Location,Uptime=device.Uptime,Profiles=profiles,SelectedProfile=profiles.FirstOrDefault(x=>x.Id==device.MatchedSshProfileId)??profiles.First(),MatchStatus=!device.SnmpReadable?"LLDP only / SNMP unavailable":device.MatchedSshProfileId.HasValue?"SNMP readable / SSH matched":"SNMP readable / SSH not matched"}));DevicesGrid.ItemsSource=rows;SummaryText.Text=rows.Count+" discovered device(s) · "+rows.Count(x=>x.Selected)+" ready and selected";
  }
  void LoadFolders(string selectedPath=null)
  {
   var choices=new List<DiscoveredDeviceFolderChoice>{new DiscoveredDeviceFolderChoice{DisplayName=LocalizationService.Text("Sessions root"),FullPath=sessionRoot}};
   choices.AddRange(SessionFolderCatalog.RelativeFolders(sessionRoot).Select(path=>new DiscoveredDeviceFolderChoice{DisplayName=path,FullPath=Path.Combine(sessionRoot,path)}));FolderBox.ItemsSource=choices;
   FolderBox.SelectedItem=choices.FirstOrDefault(x=>!string.IsNullOrWhiteSpace(selectedPath)&&string.Equals(x.FullPath,selectedPath,StringComparison.OrdinalIgnoreCase))??choices.FirstOrDefault(x=>string.Equals(x.DisplayName,"Topology Discovery",StringComparison.OrdinalIgnoreCase))??choices[0];
  }
  void NewFolder_Click(object sender,RoutedEventArgs e)
  {
   var prompt=new TextPromptWindow(LocalizationService.Text("New folder"),LocalizationService.Text("Folder name"),"Topology Discovery"){Owner=this};if(prompt.ShowDialog()!=true)return;
   try{var folder=SessionFolderCatalog.CreateUnique(sessionRoot,prompt.Value);LoadFolders(folder);}catch(Exception ex){ModernMessageWindow.ShowMessage(this,LocalizationService.Text("New folder"),LocalizationService.Text(ex.Message),ModernMessageKind.Warning);}
  }
  void Import_Click(object sender,RoutedEventArgs e)
  {
   DevicesGrid.CommitEdit(DataGridEditingUnit.Cell,true);DevicesGrid.CommitEdit(DataGridEditingUnit.Row,true);var selected=rows.Where(x=>x.Selected&&!string.IsNullOrWhiteSpace(x.Host)).ToList();if(selected.Count==0){ModernMessageWindow.ShowMessage(this,"Add discovered devices","Select at least one device with an IP address.",ModernMessageKind.Warning);return;}var folder=(FolderBox.SelectedItem as DiscoveredDeviceFolderChoice)?.FullPath;if(string.IsNullOrWhiteSpace(folder)){ModernMessageWindow.ShowMessage(this,"Add discovered devices",LocalizationService.Text("Choose a destination folder."),ModernMessageKind.Warning);return;}Directory.CreateDirectory(folder);var keep=ExistingBox.SelectedIndex==0;
   foreach(var row in selected){var existing=Directory.EnumerateFiles(sessionRoot,"*.ini",SearchOption.AllDirectories).FirstOrDefault(file=>ReadValue(file,"host").Equals(row.Host,StringComparison.OrdinalIgnoreCase));if(existing!=null&&!keep)continue;var file=existing??Path.Combine(folder,SafeFile(row.Name)+".ini");var profileId=row.SelectedProfile?.Id??0;var containing=existing==null?"":ReadValue(existing,"containingwindow");var interactive=existing==null?"True":ReadValue(existing,"interactive");var sockets=existing==null?"":ReadValue(existing,"sockets");File.WriteAllLines(file,new[]{"name="+row.Name,"host="+row.Host,"port=22","prot=1","profile="+profileId,"username=","password=","interactive="+(string.IsNullOrWhiteSpace(interactive)?"True":interactive),"sockets="+sockets,"containingwindow="+containing,"switchtype="+row.DeviceType,"softwareversion="+row.Software,"sysuptime="+row.Uptime,"syslocation="+row.Location},Encoding.Default);ImportedCount++;}DialogResult=true;
  }
  static string ReadValue(string file,string key){if(string.IsNullOrWhiteSpace(file)||!File.Exists(file))return "";try{var prefix=key+"=";return File.ReadLines(file,Encoding.Default).FirstOrDefault(x=>x.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))?.Substring(prefix.Length).Trim()??"";}catch{return "";}}
  static string SafeFile(string value){value=string.IsNullOrWhiteSpace(value)?"Discovered device":value.Trim();foreach(var c in Path.GetInvalidFileNameChars())value=value.Replace(c,'_');return value;}
  void Cancel_Click(object sender,RoutedEventArgs e)=>DialogResult=false;
 }
}
