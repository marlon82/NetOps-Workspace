using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;

namespace ACLISessionManager.Wpf
{
    public partial class ProfileManagerWindow : Window
    {
        readonly ObservableCollection<ConnectionProfile> items;
        public ProfileManagerWindow()
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            items = new ObservableCollection<ConnectionProfile>(ProfileRepository.Load().Where(p => p.Id != 0).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase));
            Grid.ItemsSource = items;
        }
        void New_Click(object s, RoutedEventArgs e) => Edit(new ConnectionProfile { Id = items.Any() ? items.Max(x => x.Id) + 1 : 1 });
        void Edit_Click(object s, RoutedEventArgs e) { if (Grid.SelectedItems.Count == 1 && Grid.SelectedItem is ConnectionProfile p) Edit(p); }
        void Edit(ConnectionProfile p) { var d = new ProfileEditWindow(p) { Owner = this }; if (d.ShowDialog() == true && !items.Contains(p)) items.Add(p); Sort(); Save(); }
        void Sort() { var ordered = items.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); items.Clear(); foreach (var p in ordered) items.Add(p); }
        void Delete_Click(object s, RoutedEventArgs e)
        {
            var selected = Grid.SelectedItems.Cast<ConnectionProfile>().ToList();
            if (selected.Count == 0) return;
            var names = string.Join(Environment.NewLine, selected.Take(8).Select(p => "• " + p.Name));
            if (selected.Count > 8) names += Environment.NewLine + "… and " + (selected.Count - 8) + " more";
            var title = selected.Count == 1 ? LocalizationService.Text("Delete profile?") : "Delete " + selected.Count + " profiles?";
            var message = selected.Count == 1 ? LocalizationService.Format("DeleteProfileMessage", selected[0].Name) : "The following SSH profiles will be deleted:" + Environment.NewLine + Environment.NewLine + names;
            if (!ModernMessageWindow.Confirm(this, title, message, LocalizationService.Text("Delete"), ModernMessageKind.Warning)) return;
            foreach (var p in selected) items.Remove(p);
            Save();
        }
        void Save() => ProfileRepository.Save(items);
        void Close_Click(object s, RoutedEventArgs e) => Close();
    }
}
