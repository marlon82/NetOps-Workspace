using ACLISessionManager.Wpf.Services;using System.Collections.ObjectModel;using System.ComponentModel;using System.Linq;using System.Windows;using System.Windows.Controls;using System.Windows.Media;
namespace ACLISessionManager.Wpf
{
 public partial class TerminalPaletteWindow:Window
 {
  private const string LightDefaults="#172033;#B42318;#237A35;#806000;#2459A9;#7A3E9D;#006F78;#374151",DarkDefaults="#697386;#FF6B6B;#7BD88F;#FFD866;#6EA8FE;#D98CFF;#72D5E3;#FFFFFF";
  private readonly ObservableCollection<ColorItem> lightColors=new(),darkColors=new();
  public TerminalPaletteWindow(){InitializeComponent();ThemeWindowManager.Prepare(this);var settings=AppSettings.Load();Load(lightColors,settings.TerminalLightPalette,LightDefaults);Load(darkColors,settings.TerminalDarkPalette,DarkDefaults);LightColorList.ItemsSource=lightColors;DarkColorList.ItemsSource=darkColors;}
  private static void Load(ObservableCollection<ColorItem> target,string palette,string defaults){target.Clear();var names=new[]{"Black / default","Red","Green","Yellow","Blue","Magenta","Cyan","White / bright"};var fallback=defaults.Split(';');var values=(string.IsNullOrWhiteSpace(palette)?defaults:palette).Split(';');for(var i=0;i<names.Length;i++)target.Add(new ColorItem{Name=names[i],Value=i<values.Length?values[i]:fallback[i]});}
  private void Color_TextChanged(object sender,TextChangedEventArgs e){if((sender as FrameworkElement)?.DataContext is ColorItem item)item.Refresh();}
  private void Reset_Click(object sender,RoutedEventArgs e){Load(lightColors,LightDefaults,LightDefaults);Load(darkColors,DarkDefaults,DarkDefaults);}
  private void Save_Click(object sender,RoutedEventArgs e){var invalid=lightColors.Concat(darkColors).FirstOrDefault(item=>!item.IsValid);if(invalid!=null){ModernMessageWindow.ShowMessage(this,"Terminal syntax colors","Invalid color: "+invalid.Value,ModernMessageKind.Error);return;}var settings=AppSettings.Load();settings.TerminalLightPalette=string.Join(";",lightColors.Select(item=>item.Value));settings.TerminalDarkPalette=string.Join(";",darkColors.Select(item=>item.Value));settings.Save();foreach(Window window in Application.Current.Windows)foreach(var view in Find<TerminalView>(window))view.RefreshTheme();DialogResult=true;}
  private static System.Collections.Generic.IEnumerable<T> Find<T>(DependencyObject root)where T:DependencyObject{if(root==null)yield break;for(var i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=VisualTreeHelper.GetChild(root,i);if(child is T result)yield return result;foreach(var nested in Find<T>(child))yield return nested;}}
  private void Cancel_Click(object sender,RoutedEventArgs e)=>Close();
  private sealed class ColorItem:INotifyPropertyChanged{private string value;public string Name{get;set;}public string Value{get=>value;set{this.value=value;Refresh();}}public Brush Preview{get{try{return new SolidColorBrush((Color)ColorConverter.ConvertFromString(Value));}catch{return Brushes.Transparent;}}}public bool IsValid{get{try{ColorConverter.ConvertFromString(Value);return true;}catch{return false;}}}public void Refresh()=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(Preview)));public event PropertyChangedEventHandler PropertyChanged;}
 }
}
