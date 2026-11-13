using ACLISessionManager.Wpf.Services;
using System.Windows;

namespace ACLISessionManager.Wpf
{
    public partial class WhatsNew31Window : Window
    {
        public WhatsNew31Window()
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            if (LocalizationService.Language == "de")
            {
                Title = "Neu in 3.1";
                Heading.Text = "Willkommen bei NetOps Workspace 3.1";
                Intro.Text = "Die wichtigsten Neuerungen seit Version 3.0 auf einen Blick.";
                TerminalTitle.Text = "Integriertes ACLI-Terminal";
                TerminalText.Text = "Mehrere Sessions als Tabs \u00f6ffnen und ausgew\u00e4hlte Terminals nebeneinander oder untereinander anzeigen.";
                ToolsTitle.Text = "Terminal-Werkzeuge";
                ToolsText.Text = "Live-Ausgaben durchsuchen, Gro\u00df-/Kleinschreibung oder ganze W\u00f6rter ber\u00fccksichtigen, Syntaxfarben anpassen und Befehlsbuttons erstellen.";
                ServerTitle.Text = "Terminal Server und ACLI-Aliase";
                ServerText.Text = "Terminal-Server-Eintr\u00e4ge starten, in den TreeView \u00fcbernehmen sowie pers\u00f6nliche ACLI-Aliase anzeigen, hinzuf\u00fcgen und bearbeiten.";
                InventoryTitle.Text = "Inventar und gezielte Suche";
                InventoryText.Text = "Mit 'Devices by Type' und 'Devices by Software' das Inventar auswerten. Tabellen sortieren oder einen Wert per UND beziehungsweise ODER in die Session-Suche \u00fcbernehmen.";
                ExampleText.Text = "Ausprobieren: In einer Inventartabelle mit der rechten Maustaste auf einen Wert klicken und 'Mit UND zur Suche hinzuf\u00fcgen' w\u00e4hlen.";
                CloseButton.Content = "Verstanden";
            }
            else if (LocalizationService.Language == "fr")
            {
                Title = "Nouveaut\u00e9s de la version 3.1";
                Heading.Text = "Bienvenue dans NetOps Workspace 3.1";
                Intro.Text = "Les principales nouveaut\u00e9s depuis la version 3.0.";
                TerminalText.Text = "Ouvrez plusieurs sessions dans des onglets et affichez les terminaux c\u00f4te \u00e0 c\u00f4te ou empil\u00e9s.";
                ToolsText.Text = "Recherchez dans la sortie, personnalisez les couleurs et cr\u00e9ez des boutons de commande.";
                ServerText.Text = "Lancez les serveurs de terminaux, ajoutez-les \u00e0 l'arborescence et g\u00e9rez vos alias ACLI.";
                InventoryTitle.Text = "Inventaire et recherche cibl\u00e9e";
                InventoryText.Text = "Analysez les appareils par type ou logiciel, triez les tableaux et ajoutez une valeur \u00e0 la recherche avec ET ou OU.";
                ExampleText.Text = "Essayez : cliquez avec le bouton droit sur une valeur d'inventaire pour l'ajouter \u00e0 la recherche.";
                CloseButton.Content = "Compris";
            }
            else if (LocalizationService.Language == "es")
            {
                Title = "Novedades de la versi\u00f3n 3.1";
                Heading.Text = "Bienvenido a NetOps Workspace 3.1";
                Intro.Text = "Las novedades principales desde la versi\u00f3n 3.0.";
                TerminalText.Text = "Abra varias sesiones en pesta\u00f1as y muestre terminales en paralelo o apilados.";
                ToolsText.Text = "Busque en la salida, personalice los colores y cree botones de comandos.";
                ServerText.Text = "Inicie servidores de terminal, a\u00f1\u00e1dalos al \u00e1rbol y administre sus alias de ACLI.";
                InventoryTitle.Text = "Inventario y b\u00fasqueda dirigida";
                InventoryText.Text = "Revise los dispositivos por tipo o software, ordene las tablas y a\u00f1ada un valor a la b\u00fasqueda con Y u O.";
                ExampleText.Text = "Pruebe: haga clic con el bot\u00f3n derecho en un valor del inventario para a\u00f1adirlo a la b\u00fasqueda.";
                CloseButton.Content = "Entendido";
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
