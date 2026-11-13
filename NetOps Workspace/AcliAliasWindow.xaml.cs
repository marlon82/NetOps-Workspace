using ACLISessionManager.Wpf.Services;using System;using System.Windows;
namespace ACLISessionManager.Wpf
{
 public partial class AcliAliasWindow:Window
 {
  private AcliAliasEntry editing;
  public AcliAliasWindow(){InitializeComponent();ThemeWindowManager.Prepare(this);PathText.Text="New aliases are stored safely in "+AcliAliasService.PersonalFile;Reload();}
  private void Reload()=>AliasGrid.ItemsSource=AcliAliasService.Load();
  private void AliasGrid_SelectionChanged(object sender,System.Windows.Controls.SelectionChangedEventArgs e){if(EditSelectedButton!=null)EditSelectedButton.IsEnabled=AliasGrid.SelectedItem is AcliAliasEntry;}
  private void Edit_Click(object sender,RoutedEventArgs e){if(AliasGrid.SelectedItem is not AcliAliasEntry item)return;editing=item;AliasNameBox.Text=item.Syntax;CommandBox.Text=item.Command;DescriptionBox.Text=item.Description;SaveAliasButton.Content=LocalizationService.Text("Save alias");CancelEditButton.Visibility=Visibility.Visible;AliasNameBox.Focus();}
  private void Add_Click(object sender,RoutedEventArgs e){try{if(editing==null)AcliAliasService.Add(AliasNameBox.Text,CommandBox.Text,DescriptionBox.Text);else AcliAliasService.Update(editing,AliasNameBox.Text,CommandBox.Text,DescriptionBox.Text);ClearEditor();Reload();}catch(Exception ex){ModernMessageWindow.ShowMessage(this,"ACLI aliases",ex.Message,ModernMessageKind.Error);}}
  private void CancelEdit_Click(object sender,RoutedEventArgs e)=>ClearEditor();
  private void ClearEditor(){editing=null;AliasNameBox.Clear();CommandBox.Clear();DescriptionBox.Clear();SaveAliasButton.Content=LocalizationService.Text("Add alias");CancelEditButton.Visibility=Visibility.Collapsed;}
  private void Close_Click(object sender,RoutedEventArgs e)=>Close();
 }
}
