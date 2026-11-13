using ACLISessionManager.Wpf.Services;
using System;
using System.Windows;

namespace ACLISessionManager.Wpf
{
    public partial class RelayHelpWindow : Window
    {
        public RelayHelpWindow()
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            MaxHeight = SystemParameters.WorkArea.Height - 24;
            MaxWidth = SystemParameters.WorkArea.Width - 24;
            Height = Math.Min(Height, MaxHeight);

            Title = T("NetOps Relay help", "NetOps-Relay-Hilfe", "Aide NetOps Relay", "Ayuda de NetOps Relay");
            HeaderTitle.Text = "NetOps Relay";
            HeaderSubtitle.Text = T("Secure access to devices in remote networks", "Sicherer Zugriff auf Geräte in entfernten Netzen", "Accès sécurisé aux appareils des réseaux distants", "Acceso seguro a dispositivos en redes remotas");

            OverviewTitle.Text = T("WHAT IS NETOPS RELAY?", "WAS IST NETOPS RELAY?", "QU'EST-CE QUE NETOPS RELAY ?", "¿QUÉ ES NETOPS RELAY?");
            OverviewText.Text = T(
                "NetOps Relay is a small service for Windows or Linux inside the remote network. NetOps Workspace sends authorized operations to the Relay, and the Relay communicates locally with switches, firewalls, access points and servers. The workstation therefore does not require a direct route to every managed device.",
                "NetOps Relay ist ein kleiner Dienst für Windows oder Linux im entfernten Netzwerk. NetOps Workspace sendet autorisierte Vorgänge an das Relay; das Relay kommuniziert vor Ort mit Switches, Firewalls, Access Points und Servern. Der Arbeitsplatz benötigt deshalb keine direkte Route zu jedem verwalteten Gerät.",
                "NetOps Relay est un petit service pour Windows ou Linux installé dans le réseau distant. NetOps Workspace lui transmet les opérations autorisées, puis le Relay communique localement avec les commutateurs, pare-feu, points d'accès et serveurs. Le poste de travail n'a donc pas besoin d'une route directe vers chaque appareil administré.",
                "NetOps Relay es un pequeño servicio para Windows o Linux dentro de la red remota. NetOps Workspace envía las operaciones autorizadas al Relay y este se comunica localmente con switches, firewalls, puntos de acceso y servidores. Por tanto, el equipo de trabajo no necesita una ruta directa a cada dispositivo administrado.");

            FlowTitle.Text = T("CONNECTION FLOW", "VERBINDUNGSAUFBAU", "FLUX DE CONNEXION", "FLUJO DE CONEXIÓN");
            WorkspaceNodeTitle.Text = "NetOps Workspace";
            WorkspaceNodeText.Text = T("Central operation and profiles", "Zentrale Bedienung und Profile", "Administration et profils centralisés", "Operación y perfiles centralizados");
            SecureLinkText.Text = T("Encrypted and certificate-authenticated", "Verschlüsselt und per Zertifikat authentifiziert", "Chiffré et authentifié par certificat", "Cifrado y autenticado mediante certificado");
            RelayNodeText.Text = T("Windows or Linux in the target network", "Windows oder Linux im Zielnetz", "Windows ou Linux dans le réseau cible", "Windows o Linux en la red de destino");
            DeviceLinkText.Text = T("Local device access", "Lokaler Gerätezugriff", "Accès local aux appareils", "Acceso local a dispositivos");
            DevicesNodeTitle.Text = T("Network devices", "Netzwerkgeräte", "Appareils réseau", "Dispositivos de red");
            DevicesNodeText.Text = T("Switches, firewalls, APs and servers", "Switches, Firewalls, APs und Server", "Commutateurs, pare-feu, AP et serveurs", "Switches, firewalls, AP y servidores");

            RemoteNetworkTitle.Text = T("REMOTE NETWORK / SITE", "ENTFERNTES NETZWERK / STANDORT", "RÉSEAU / SITE DISTANT", "RED / SITIO REMOTO");
            WorkstationLabel.Text = T("Administrator workstation", "Administrator-Arbeitsplatz", "Poste administrateur", "Estación del administrador");
            SwitchNodeTitle.Text = T("Switch", "Switch", "Commutateur", "Switch");
            FirewallNodeTitle.Text = T("Firewall", "Firewall", "Pare-feu", "Firewall");
            AccessPointNodeTitle.Text = T("Access point", "Access Point", "Point d'accès", "Punto de acceso");
            ServerNodeTitle.Text = T("Server", "Server", "Serveur", "Servidor");

            StepsTitle.Text = T("HOW IT WORKS", "SO FUNKTIONIERT ES", "FONCTIONNEMENT", "CÓMO FUNCIONA");
            StepsText.Text = T(
                "1. Install the Relay in the remote network.\n2. Add its profile to NetOps Workspace.\n3. Assign the Relay to sessions or folders.\n4. NetOps automatically uses the configured route for supported tools.",
                "1. Relay im entfernten Netz installieren.\n2. Das Relay-Profil in NetOps Workspace anlegen.\n3. Relay Sessions oder Ordnern zuweisen.\n4. NetOps nutzt die konfigurierte Route automatisch in unterstützten Tools.",
                "1. Installez le Relay dans le réseau distant.\n2. Ajoutez son profil dans NetOps Workspace.\n3. Affectez le Relay aux sessions ou dossiers.\n4. NetOps utilise automatiquement cette route dans les outils compatibles.",
                "1. Instale el Relay en la red remota.\n2. Añada su perfil a NetOps Workspace.\n3. Asigne el Relay a sesiones o carpetas.\n4. NetOps utiliza automáticamente la ruta configurada en las herramientas compatibles.");

            SecurityTitle.Text = T("SECURITY", "SICHERHEIT", "SÉCURITÉ", "SEGURIDAD");
            SecurityText.Text = T(
                "• Encrypted HTTPS connection on TCP 7443\n• Mutual certificate authentication\n• Verified SHA-256 certificate fingerprint\n• Password-encrypted Relay profile export and import",
                "• Verschlüsselte HTTPS-Verbindung über TCP 7443\n• Gegenseitige Zertifikatsauthentifizierung\n• Geprüfter SHA-256-Zertifikat-Fingerabdruck\n• Passwortverschlüsselter Export und Import von Relay-Profilen",
                "• Connexion HTTPS chiffrée sur TCP 7443\n• Authentification mutuelle par certificat\n• Empreinte de certificat SHA-256 vérifiée\n• Exportation et importation chiffrées des profils Relay",
                "• Conexión HTTPS cifrada por TCP 7443\n• Autenticación mutua mediante certificado\n• Huella de certificado SHA-256 verificada\n• Exportación e importación cifradas de perfiles Relay");

            UsesTitle.Text = T("SUPPORTED USE CASES", "UNTERSTÜTZTE EINSATZFÄLLE", "CAS D'UTILISATION PRIS EN CHARGE", "CASOS DE USO COMPATIBLES");
            UsesText.Text = T(
                "SNMP polling and topology discovery  •  Find MAC and Find IP  •  SSH terminal and Command Runner  •  Monitoring and diagnostics  •  File and software-image transfer  •  Device information refresh",
                "SNMP-Abfragen und Topologieerkennung  •  Find MAC und Find IP  •  SSH-Terminal und Command Runner  •  Monitoring und Diagnose  •  Datei- und Software-Image-Transfer  •  Aktualisierung der Geräteinformationen",
                "Interrogation SNMP et découverte de topologie  •  Find MAC et Find IP  •  Terminal SSH et Command Runner  •  Surveillance et diagnostic  •  Transfert de fichiers et d'images logicielles  •  Actualisation des informations des appareils",
                "Consultas SNMP y descubrimiento de topología  •  Find MAC y Find IP  •  Terminal SSH y Command Runner  •  Supervisión y diagnóstico  •  Transferencia de archivos e imágenes de software  •  Actualización de información del dispositivo");

            FooterHint.Text = T(
                "The client normally only needs access to the Relay on TCP 7443; the Relay needs access to the required device protocols in its local network.",
                "Der Client benötigt normalerweise nur Zugriff auf das Relay über TCP 7443; das Relay benötigt im lokalen Netz Zugriff auf die jeweils verwendeten Geräteprotokolle.",
                "Le client n'a normalement besoin que d'accéder au Relay sur TCP 7443 ; le Relay doit pouvoir accéder aux protocoles requis dans son réseau local.",
                "Normalmente, el cliente solo necesita acceso al Relay por TCP 7443; el Relay necesita acceso a los protocolos requeridos en su red local.");
            CloseButtonText.Text = LocalizationService.Text("Close");
        }

        private static string T(string en, string de, string fr, string es) =>
            LocalizationService.Language == "de" ? de :
            LocalizationService.Language == "fr" ? fr :
            LocalizationService.Language == "es" ? es : en;

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
