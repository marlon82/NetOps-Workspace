using NetOps.Workspace.Services;
using System;
using System.Windows;

namespace NetOps.Workspace
{
    public partial class WhatsNew32Window : Window
    {
        public WhatsNew32Window()
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            ApplyLanguage();
            SourceInitialized += (_, __) => ThemeWindowManager.Apply(this);
        }

        private void ApplyLanguage()
        {
            var language = LocalizationService.Language;
            Title = language switch
            {
                "de" => "Neu / geändert / behoben in 3.4.2 Build 2",
                "fr" => "Nouveautés / modifications / corrections de 3.4.2 Build 2",
                "es" => "Novedades / cambios / correcciones de 3.4.2 Build 2",
                _ => "What's new / changed / fixed in 3.4.2 Build 2"
            };
            Heading.Text = Title;
            Intro.Text = "Highlights and improvements included in this build.";
            NewHeading.Text = language == "de" ? "NEU" : language == "fr" ? "NOUVEAUTÉS" : language == "es" ? "NOVEDADES" : "WHAT'S NEW";
            ChangedHeading.Text = language == "de" ? "GEÄNDERT" : language == "fr" ? "MODIFIÉ" : language == "es" ? "CAMBIADO" : "CHANGED";
            FixedHeading.Text = language == "de" ? "BEHOBEN" : language == "fr" ? "CORRIGÉ" : language == "es" ? "CORREGIDO" : "FIXED";
            CloseButton.Content = language == "de" ? "Verstanden" : language == "fr" ? "Compris" : language == "es" ? "Entendido" : "Got it";
            NewItems.ItemsSource = new[]
            {
                new ChangeItem("\uE8C8", "Rename Integrated Terminal windows", "An open Integrated Terminal window can now be renamed. The custom name is shown in the window title and on the taskbar."),
                new ChangeItem("\uE898", "Integrated SSH File Server", "A local SSH file server for SCP and SFTP transfers can now be opened from Access & configuration. The required runtime can be installed on demand.")
            };
            ChangedItems.ItemsSource = new[]
            {
                new ChangeItem("\uE721", "Clearer session search behavior", "Search results are highlighted without automatically selecting every matching device."),
                new ChangeItem("\uE8A7", "Single-device double-click", "Double-clicking a search result now opens only the device that was clicked, even when several devices match the search."),
                new ChangeItem("\uE756", "File server tools grouped together", "The TFTP Server and SSH File Server are available under Access & configuration."),
                new ChangeItem("\uE8B7", "Modern SSH File Server interface", "The SSH File Server now uses the NetOps card layout with grouped settings, clear runtime and server status, and distinct Start and Stop states."),
                new ChangeItem("\uE895", "SSH runtime download progress", "Runtime installation now displays the download percentage and transferred size, followed by a separate verification phase.")
            };
            FixedItems.ItemsSource = new[]
            {
                new ChangeItem("\uE896", "SSH File Server runtime installation", "The installer now selects the correct x64 SFTPGo executable when the download package also contains x86 and ARM64 variants.")
            };
        }

        private sealed record ChangeItem(string Glyph, string Title, string Text);

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
