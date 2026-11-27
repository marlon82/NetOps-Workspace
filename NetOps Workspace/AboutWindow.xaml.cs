using NetOps.Workspace.Services;
using System;
using System.Diagnostics;
using System.Reflection;
using System.Windows;

namespace NetOps.Workspace
{
    public partial class AboutWindow : Window
    {
        public AboutWindow()
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            MaxHeight = SystemParameters.WorkArea.Height - 24;
            MaxWidth = SystemParameters.WorkArea.Width - 24;
            Height = Math.Min(Height, MaxHeight);

            var assembly = Assembly.GetExecutingAssembly();
            var raw = assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version
                      ?? assembly.GetName().Version?.ToString()
                      ?? string.Empty;
            VersionText.Text = Version.TryParse(raw, out var version)
                ? $"{version.Major}.{version.Minor}.{version.Build} (build {version.Revision})"
                : raw;

            IntroText.Text = T(
                "A unified workspace for discovering, monitoring and operating network infrastructure.",
                "Ein zentraler Arbeitsbereich zum Erkennen, Überwachen und Betreiben von Netzwerkinfrastrukturen.",
                "Un espace de travail unifié pour découvrir, surveiller et exploiter l’infrastructure réseau.",
                "Un espacio de trabajo unificado para descubrir, supervisar y operar infraestructuras de red.");

            CapabilitiesTitle.Text = T("KEY CAPABILITIES", "WICHTIGE FUNKTIONEN", "FONCTIONS PRINCIPALES", "FUNCIONES PRINCIPALES");
            CapabilitiesText.Text = T(
                "Session inventory, favorites and bulk operations  •  Integrated multi-session terminal, serial and RDP workspaces\n" +
                "SNMP topology discovery with LLDP, CDP, SONMP and Fabric visualization  •  Device polling and detailed port/fabric data\n" +
                "Ping, route, MTU and TCP/UDP port monitoring  •  IP/subnet and port scanners with integrated SNMP Checker\n" +
                "Secure file transfer  •  SecureCRT, XIQ-SE and FabricNavigator import and synchronization  •  Secure profile handling",
                "Session-Inventar, Favoriten und Sammelaktionen  •  Integriertes Multi-Session-Terminal sowie serielle und RDP-Arbeitsbereiche\n" +
                "SNMP-Topologieerkennung mit LLDP, CDP, SONMP und Fabric-Darstellung  •  Geräte-Polling und detaillierte Port-/Fabric-Daten\n" +
                "Ping-, Routen-, MTU- und TCP/UDP-Port-Monitoring  •  IP-/Subnetz- und Portscanner mit integriertem SNMP Checker\n" +
                "Sicherer Dateitransfer  •  SecureCRT-, XIQ-SE- und FabricNavigator-Import und -Synchronisierung  •  Sichere Profilverwaltung",
                "Inventaire des sessions, favoris et opérations groupées  •  Terminal multi-session intégré, espaces série et RDP\n" +
                "Découverte de topologie SNMP avec LLDP, CDP, SONMP et visualisation Fabric  •  Interrogation des appareils et détails ports/Fabric\n" +
                "Surveillance Ping, routes, MTU et ports TCP/UDP  •  Scanners IP/sous-réseau et ports avec vérificateur SNMP intégré\n" +
                "Transfert de fichiers sécurisé  •  Importation et synchronisation SecureCRT, XIQ-SE et FabricNavigator  •  Gestion sécurisée des profils",
                "Inventario de sesiones, favoritos y operaciones masivas  •  Terminal multisesión integrado y espacios serie y RDP\n" +
                "Descubrimiento de topología SNMP con LLDP, CDP, SONMP y visualización Fabric  •  Sondeo de dispositivos y detalles de puertos/Fabric\n" +
                "Monitorización de Ping, rutas, MTU y puertos TCP/UDP  •  Escáneres IP/subred y puertos con comprobador SNMP integrado\n" +
                "Transferencia segura de archivos  •  Importación y sincronización SecureCRT, XIQ-SE y FabricNavigator  •  Gestión segura de perfiles");

            RelayHelpTitle.Text = T("How NetOps Relay works", "So funktioniert NetOps Relay", "Fonctionnement de NetOps Relay", "Cómo funciona NetOps Relay");
            RelayHelpDescription.Text = T(
                "Securely reach devices in remote networks through one managed connection.",
                "Geräte in entfernten Netzen sicher über eine zentral verwaltete Verbindung erreichen.",
                "Accédez en toute sécurité aux appareils de réseaux distants via une connexion administrée.",
                "Acceda de forma segura a dispositivos de redes remotas mediante una conexión administrada.");

            RuntimeTitle.Text = "ACLI TERMINAL";
            RuntimeText.Text = T(
                "ACLI Terminal by lgastevens provides the enhanced network CLI features used by supported terminal sessions.",
                "ACLI Terminal von lgastevens stellt die erweiterten Netzwerk-CLI-Funktionen für unterstützte Terminal-Sessions bereit.",
                "ACLI Terminal de lgastevens fournit les fonctions CLI réseau avancées utilisées par les sessions de terminal prises en charge.",
                "ACLI Terminal de lgastevens proporciona las funciones CLI de red avanzadas utilizadas por las sesiones de terminal compatibles.");

            DeveloperText.Text = T("Developed by Marlon Scheid", "Entwickelt von Marlon Scheid", "Développé par Marlon Scheid", "Desarrollado por Marlon Scheid");
            CopyrightText.Text = "© " + DateTime.Now.Year + " Marlon Scheid";

            DisclaimerTitle.Text = T("DISCLAIMER", "HAFTUNGSAUSSCHLUSS", "AVERTISSEMENT", "EXENCIÓN DE RESPONSABILIDAD");
            DisclaimerText.Text = T(
                "This software is provided as is and is used entirely at your own risk. To the fullest extent permitted by law, the developer accepts no liability for direct or indirect damage, device misconfiguration, service interruption, data loss or other consequences resulting from the use of this software. Verify commands and changes before applying them to production systems.",
                "Diese Software wird ohne Gewährleistung bereitgestellt und die Nutzung erfolgt vollständig auf eigene Gefahr. Soweit gesetzlich zulässig, übernimmt der Entwickler keine Haftung für direkte oder indirekte Schäden, Fehlkonfigurationen von Geräten, Betriebsunterbrechungen, Datenverluste oder sonstige Folgen, die aus der Nutzung dieser Software entstehen. Befehle und Änderungen sind vor dem Einsatz auf Produktivsystemen zu prüfen.",
                "Ce logiciel est fourni en l'état et son utilisation se fait entièrement à vos propres risques. Dans toute la mesure permise par la loi, le développeur décline toute responsabilité pour les dommages directs ou indirects, les erreurs de configuration, les interruptions de service, les pertes de données ou toute autre conséquence résultant de son utilisation. Vérifiez les commandes et les modifications avant de les appliquer aux systèmes de production.",
                "Este software se proporciona tal cual y se utiliza enteramente bajo su propia responsabilidad. En la máxima medida permitida por la ley, el desarrollador no asume responsabilidad por daños directos o indirectos, configuraciones incorrectas, interrupciones del servicio, pérdida de datos u otras consecuencias derivadas de su uso. Verifique los comandos y cambios antes de aplicarlos a sistemas de producción.");

            MoreToolsTitle.Text = T("MORE TOOLS BY MARLON SCHEID", "WEITERE TOOLS VON MARLON SCHEID", "AUTRES OUTILS DE MARLON SCHEID", "MÁS HERRAMIENTAS DE MARLON SCHEID");
            FabricNavigatorTitle.Text = "FabricNavigator";
            FabricNavigatorDescription.Text = T(
                "Network discovery, topology and secure API integration",
                "Netzwerkerkennung, Topologie und sichere API-Integration",
                "Découverte réseau, topologie et intégration API sécurisée",
                "Descubrimiento de red, topología e integración API segura");
            LogViewerTitle.Text = "FabricEngine Log Viewer";
            LogViewerDescription.Text = T(
                "Analyze Extreme FabricEngine and VOSS logs",
                "Extreme-FabricEngine- und VOSS-Logs analysieren",
                "Analyser les journaux Extreme FabricEngine et VOSS",
                "Analizar registros de Extreme FabricEngine y VOSS");
            StreamForgeTitle.Text = "StreamForge";
            StreamForgeDescription.Text = T(
                "Cross-platform UDP multicast and unicast stream testing and diagnostics",
                "Plattformübergreifende Tests und Diagnose für UDP-Multicast- und Unicast-Streams",
                "Tests et diagnostics multiplateformes des flux UDP multicast et unicast",
                "Pruebas y diagnóstico multiplataforma de flujos UDP multicast y unicast");

            AcliButton.Content = T("ACLI Terminal project", "ACLI-Terminal-Projekt", "Projet ACLI Terminal", "Proyecto ACLI Terminal");
            WhatsNewButtonText.Text = T("What's new / fixed", "Neuigkeiten / Fehlerbehebungen", "Nouveautes / corrections", "Novedades / correcciones");
            FeedbackButtonText.Text = T("Report issue", "Problem melden", "Signaler un probleme", "Informar problema");
            CloseButtonText.Text = LocalizationService.Text("Close");
        }

        private static string T(string en, string de, string fr, string es) =>
            LocalizationService.Language == "de" ? de :
            LocalizationService.Language == "fr" ? fr :
            LocalizationService.Language == "es" ? es : en;

        private static void Open(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        private void GitHub_Click(object sender, RoutedEventArgs e) => Open("https://github.com/marlon82/NetOps-Workspace");
        private void Acli_Click(object sender, RoutedEventArgs e) => Open("https://github.com/lgastevens/ACLI-terminal");
        private void WhatsNew_Click(object sender, RoutedEventArgs e)
        {
            new WhatsNew32Window { Owner = this }.ShowDialog();
        }

        private void Feedback_Click(object sender, RoutedEventArgs e) => new ReportFeedbackWindow { Owner = this }.ShowDialog();

        private void RelayHelp_Click(object sender, RoutedEventArgs e)
        {
            new RelayHelpWindow { Owner = this }.ShowDialog();
        }

        private void Tool_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is string url)
                Open(url);
        }
        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
