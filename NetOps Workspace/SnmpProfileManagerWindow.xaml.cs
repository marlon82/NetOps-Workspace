using ACLISessionManager.Wpf.Models;using ACLISessionManager.Wpf.Services;using System.Collections.ObjectModel;using System.Linq;using System.Windows;using System.Windows.Controls;
namespace ACLISessionManager.Wpf
{
 public partial class SnmpProfileManagerWindow:Window
 {
  readonly ObservableCollection<SnmpProfile> profiles=new ObservableCollection<SnmpProfile>(SnmpProfileRepository.Load());
  public SnmpProfileManagerWindow(){InitializeComponent();ThemeWindowManager.Prepare(this);SourceInitialized+=(_,__)=>ThemeWindowManager.Apply(this);ProfilesGrid.ItemsSource=profiles;UpdateMoveButtons();}
  void New_Click(object s,RoutedEventArgs e){var d=new SnmpProfileEditWindow{Owner=this};if(d.ShowDialog()==true)profiles.Add(d.Profile);}
  void Edit_Click(object s,RoutedEventArgs e){if(ProfilesGrid.SelectedItem is not SnmpProfile p)return;var clone=new SnmpProfile{Id=p.Id,Name=p.Name,Version=p.Version,Community=p.Community,UserName=p.UserName,SecurityLevel=p.SecurityLevel,AuthenticationProtocol=p.AuthenticationProtocol,AuthenticationPassword=p.AuthenticationPassword,PrivacyProtocol=p.PrivacyProtocol,PrivacyPassword=p.PrivacyPassword,SynchronizationSource=p.SynchronizationSource,SynchronizationId=p.SynchronizationId,UseForDiscovery=p.UseForDiscovery};var d=new SnmpProfileEditWindow(clone){Owner=this};if(d.ShowDialog()!=true)return;var i=profiles.IndexOf(p);profiles[i]=d.Profile;ProfilesGrid.SelectedItem=d.Profile;UpdateMoveButtons();}
  void Delete_Click(object s,RoutedEventArgs e){if(ProfilesGrid.SelectedItem is SnmpProfile p&&ModernMessageWindow.Confirm(this,"Delete SNMP profile?",p.Name,"Delete",ModernMessageKind.Warning))profiles.Remove(p);}
  void ProfilesGrid_SelectionChanged(object s,SelectionChangedEventArgs e)=>UpdateMoveButtons();
  void MoveUp_Click(object s,RoutedEventArgs e)=>MoveSelectedProfile(-1);
  void MoveDown_Click(object s,RoutedEventArgs e)=>MoveSelectedProfile(1);
  void MoveSelectedProfile(int offset)
  {
   ProfilesGrid.CommitEdit(DataGridEditingUnit.Cell,true);
   ProfilesGrid.CommitEdit(DataGridEditingUnit.Row,true);
   if(ProfilesGrid.SelectedItem is not SnmpProfile selected)return;
   var current=profiles.IndexOf(selected);
   var target=current+offset;
   if(current<0||target<0||target>=profiles.Count)return;
   profiles.Move(current,target);
   ProfilesGrid.SelectedItem=selected;
   ProfilesGrid.ScrollIntoView(selected);
   ProfilesGrid.Focus();
   UpdateMoveButtons();
  }
  void UpdateMoveButtons()
  {
   if(MoveUpButton==null||MoveDownButton==null)return;
   var index=ProfilesGrid?.SelectedItem is SnmpProfile selected?profiles.IndexOf(selected):-1;
   MoveUpButton.IsEnabled=index>0;
   MoveDownButton.IsEnabled=index>=0&&index<profiles.Count-1;
  }
  void Save_Click(object s,RoutedEventArgs e){ProfilesGrid.CommitEdit();SnmpProfileRepository.Save(profiles);DialogResult=true;}
  void Cancel_Click(object s,RoutedEventArgs e)=>DialogResult=false;
 }
}
