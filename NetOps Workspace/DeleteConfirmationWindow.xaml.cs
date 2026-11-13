using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

namespace ACLISessionManager.Wpf
{
    public sealed class DeleteCandidate
    {
        public string Name { get; set; }
        public string Details { get; set; }
        public string Location { get; set; }
        public int Sessions { get; set; }
        public int Folders { get; set; }
    }

    public partial class DeleteConfirmationWindow : Window
    {
        public DeleteConfirmationWindow(IEnumerable<SessionNode> nodes)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            var root = NetOpsDataPath.Combine("Sessions");
            var items = nodes.Where(node => node != null).Select(node => Describe(node, root)).ToList();
            ItemsGrid.ItemsSource = items;
            var sessions = items.Sum(item => item.Sessions); var folders = items.Sum(item => item.Folders);
            SummaryText.Text = Summary(items.Count, sessions, folders);
        }

        private static DeleteCandidate Describe(SessionNode node, string root)
        {
            if (!node.IsFolder) return new DeleteCandidate { Name = node.Name, Details = Word("Session", "Session", "Session", "Sesión") + "  •  " + node.ProtocolName + "  •  " + Services.NetworkAddress.Endpoint(node.Host, node.Port), Location = Relative(node.FilePath, root), Sessions = 1 };
            var sessions = 0; var folders = 1;
            try { if (Directory.Exists(node.FilePath)) { sessions = Directory.EnumerateFiles(node.FilePath, "*.ini", SearchOption.AllDirectories).Count(file => !file.EndsWith("__FolderData__.ini", StringComparison.OrdinalIgnoreCase)); folders += Directory.EnumerateDirectories(node.FilePath, "*", SearchOption.AllDirectories).Count(); } } catch { }
            return new DeleteCandidate { Name = node.Name, Details = FolderDetails(sessions, folders - 1), Location = Relative(node.FilePath, root), Sessions = sessions, Folders = folders };
        }

        private static string Summary(int items, int sessions, int folders)
        {
            if (LocalizationService.Language == "de") return items + (items == 1 ? " ausgewähltes Element" : " ausgewählte Elemente") + "  •  " + sessions + (sessions == 1 ? " Session" : " Sessions") + "  •  " + folders + (folders == 1 ? " Ordner" : " Ordner");
            if (LocalizationService.Language == "fr") return items + (items == 1 ? " élément sélectionné" : " éléments sélectionnés") + "  •  " + sessions + (sessions == 1 ? " session" : " sessions") + "  •  " + folders + (folders == 1 ? " dossier" : " dossiers");
            if (LocalizationService.Language == "es") return items + (items == 1 ? " elemento seleccionado" : " elementos seleccionados") + "  •  " + sessions + (sessions == 1 ? " sesión" : " sesiones") + "  •  " + folders + (folders == 1 ? " carpeta" : " carpetas");
            return items + (items == 1 ? " selected item" : " selected items") + "  •  " + sessions + (sessions == 1 ? " session" : " sessions") + "  •  " + folders + (folders == 1 ? " folder" : " folders");
        }
        private static string FolderDetails(int sessions, int subfolders)
        {
            if (LocalizationService.Language == "de") return "Ordner  •  " + sessions + (sessions == 1 ? " Session" : " Sessions") + "  •  " + subfolders + (subfolders == 1 ? " Unterordner" : " Unterordner");
            if (LocalizationService.Language == "fr") return "Dossier  •  " + sessions + (sessions == 1 ? " session" : " sessions") + "  •  " + subfolders + (subfolders == 1 ? " sous-dossier" : " sous-dossiers");
            if (LocalizationService.Language == "es") return "Carpeta  •  " + sessions + (sessions == 1 ? " sesión" : " sesiones") + "  •  " + subfolders + (subfolders == 1 ? " subcarpeta" : " subcarpetas");
            return "Folder  •  " + sessions + (sessions == 1 ? " session" : " sessions") + "  •  " + subfolders + (subfolders == 1 ? " subfolder" : " subfolders");
        }
        private static string Word(string english, string german, string french, string spanish) => LocalizationService.Language == "de" ? german : LocalizationService.Language == "fr" ? french : LocalizationService.Language == "es" ? spanish : english;

        private static string Relative(string path, string root)
        {
            if (string.IsNullOrWhiteSpace(path)) return "—";
            try { var full = Path.GetFullPath(path); var prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar; return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? full.Substring(prefix.Length) : full; }
            catch { return path; }
        }
        private void Delete_Click(object sender, RoutedEventArgs e) => DialogResult = true;
        private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    }
}
