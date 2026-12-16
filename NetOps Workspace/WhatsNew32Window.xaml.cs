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
                "de" => "Neu / geändert / behoben in 3.4.2 Build 1",
                "fr" => "Nouveautés / modifications / corrections de 3.4.2 Build 1",
                "es" => "Novedades / cambios / correcciones de 3.4.2 Build 1",
                _ => "What's new / changed / fixed in 3.4.2 Build 1"
            };
            Heading.Text = Title;
            Intro.Text = language switch
            {
                "de" => "Die Änderungen für diese Version werden hier gesammelt.",
                "fr" => "Les modifications de cette version seront rassemblées ici.",
                "es" => "Los cambios de esta versión se recopilarán aquí.",
                _ => "Changes for this version will be collected here."
            };
            NewHeading.Text = language == "de" ? "NEU" : language == "fr" ? "NOUVEAUTÉS" : language == "es" ? "NOVEDADES" : "WHAT'S NEW";
            ChangedHeading.Text = language == "de" ? "GEÄNDERT" : language == "fr" ? "MODIFIÉ" : language == "es" ? "CAMBIADO" : "CHANGED";
            FixedHeading.Text = language == "de" ? "BEHOBEN" : language == "fr" ? "CORRIGÉ" : language == "es" ? "CORREGIDO" : "FIXED";
            CloseButton.Content = language == "de" ? "Verstanden" : language == "fr" ? "Compris" : language == "es" ? "Entendido" : "Got it";
            NewItems.ItemsSource = Array.Empty<object>();
            ChangedItems.ItemsSource = Array.Empty<object>();
            FixedItems.ItemsSource = Array.Empty<object>();
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
