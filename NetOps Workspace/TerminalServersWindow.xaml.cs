using NetOps.Workspace.Services;using System;using System.Collections.Generic;using System.Diagnostics;using System.IO;using System.Linq;using System.Text;using System.Windows;using System.Windows.Controls;
namespace NetOps.Workspace
{
    public partial class TerminalServersWindow:Window
    {
        private readonly List<TerminalServerEntry> entries;
        public TerminalServersWindow(){InitializeComponent();ThemeWindowManager.Prepare(this);SourceInitialized+=(_,__)=>{ThemeWindowManager.Apply(this);TaskbarWindowIdentity.Set(this,"NetOps.Workspace.TerminalServers");};AddToTreeLabel.Text=Translated("Add to TreeView","In TreeView übernehmen","Ajouter à l’arborescence","Añadir al árbol");var loaded=TerminalServerRepository.Load();entries=loaded.Entries;SourceText.Text=loaded.File??"No ACLI terminal-server file was found.";var configured=(AppSettings.Load().ContainingWindows??"").Split(new[]{';'},StringSplitOptions.RemoveEmptyEntries);var running=Process.GetProcessesByName("Console").Select(process=>{try{return process.MainWindowTitle;}catch{return "";}});ContainingWindowBox.ItemsSource=new[]{"ACLI Terminal Servers","ACLI"}.Concat(configured).Concat(running).Concat(IntegratedTerminalService.OpenWindowNames).Where(value=>!string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();ContainingWindowBox.Text="ACLI Terminal Servers";ApplyFilter();}
        public void UseContainingWindow(string containingWindow){if(!string.IsNullOrWhiteSpace(containingWindow))ContainingWindowBox.Text=containingWindow;}
        private void Filter_Changed(object sender,TextChangedEventArgs e){if(ServersGrid!=null)ApplyFilter();}
        private void ApplyFilter(){var query=FilterBox?.Text?.Trim()??"";var result=string.IsNullOrWhiteSpace(query)?entries:entries.Where(entry=>string.Join(" ",entry.Name,entry.Server,entry.Protocol,entry.Port,entry.Details,entry.Comments).IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0).ToList();ServersGrid.ItemsSource=result;CountText.Text=result.Count+" terminal servers";}
        private void Grid_SelectionChanged(object sender,SelectionChangedEventArgs e){var hasSelection=ServersGrid?.SelectedItems.Count>0;if(AddToTreeButton!=null)AddToTreeButton.IsEnabled=hasSelection;if(LaunchButton!=null)LaunchButton.IsEnabled=hasSelection;}
        private async void Grid_DoubleClick(object sender,System.Windows.Input.MouseButtonEventArgs e)=>await LaunchSelectedAsync();
        private async void Launch_Click(object sender,RoutedEventArgs e)=>await LaunchSelectedAsync();
        private async System.Threading.Tasks.Task LaunchSelectedAsync(){if(ServersGrid.SelectedItem is not TerminalServerEntry entry)return;if(!await AcliSetupCoordinator.EnsureInstalledAsync(this))return;var group=string.IsNullOrWhiteSpace(ContainingWindowBox.Text)?"ACLI Terminal Servers":ContainingWindowBox.Text.Trim();IntegratedTerminalService.Open(group,entry.Name,"-nt trmsrv:"+entry.Name,entry.Server);}
        private void AddToTree_Click(object sender,RoutedEventArgs e)
        {
            var selected=ServersGrid.SelectedItems.Cast<TerminalServerEntry>().ToList();if(selected.Count==0)return;
            var prompt=new TextPromptWindow(Translated("Add to TreeView","In TreeView übernehmen","Ajouter à l’arborescence","Añadir al árbol"),Translated("Target folder","Zielordner","Dossier cible","Carpeta de destino"),"Terminal Servers"){Owner=this};if(prompt.ShowDialog()!=true)return;
            try
            {
                var root=NetOpsDataPath.Combine("Sessions");var folder=Path.Combine(root,Safe(prompt.Value));Directory.CreateDirectory(folder);
                foreach(var entry in selected)
                {
                    var file=UniqueFile(folder,Safe(entry.Name)+".ini");
                    File.WriteAllLines(file,new[]{"name="+entry.Name,"host="+entry.Server,"port="+entry.Port,"prot=4","profile=0","username=","password=","interactive=True","sockets=","terminalserver="+entry.Name,"switchtype="+(entry.Details??""),"softwareversion=","sysuptime=","syslocation="+(entry.Comments??"")},Encoding.Default);
                }
                var message=string.Format(Translated("{0} terminal-server sessions were added to the folder '{1}'.","{0} Terminal-Server-Sessions wurden dem Ordner '{1}' hinzugefügt.","{0} sessions de serveur de terminaux ont été ajoutées au dossier « {1} ».","Se añadieron {0} sesiones de servidor de terminal a la carpeta '{1}'."),selected.Count,prompt.Value);
                ModernMessageWindow.ShowMessage(this,LocalizationService.Text("Terminal Servers"),message,ModernMessageKind.Information);

            }
            catch(Exception ex){ModernMessageWindow.ShowMessage(this,LocalizationService.Text("Terminal Servers"),ex.Message,ModernMessageKind.Error);}
        }
        private static string Safe(string value){value=(value??"").Trim();foreach(var character in Path.GetInvalidFileNameChars())value=value.Replace(character,'_');return string.IsNullOrWhiteSpace(value)?"Terminal Servers":value;}
        private static string UniqueFile(string folder,string name){var stem=Path.GetFileNameWithoutExtension(name);var extension=Path.GetExtension(name);var path=Path.Combine(folder,name);for(var number=2;File.Exists(path);number++)path=Path.Combine(folder,stem+" "+number+extension);return path;}
        private static string Translated(string english,string german,string french,string spanish)=>LocalizationService.Language switch{"de"=>german,"fr"=>french,"es"=>spanish,_=>english};
        private void Close_Click(object sender,RoutedEventArgs e)=>Close();
    }
}
