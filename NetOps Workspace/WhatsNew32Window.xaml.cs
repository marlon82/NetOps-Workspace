using ACLISessionManager.Wpf.Services;
using System.Windows;

namespace ACLISessionManager.Wpf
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
            ApplyEnglish();
            switch (LocalizationService.Language)
            {
                case "de": ApplyGerman(); break;
                case "fr": ApplyFrench(); break;
                case "es": ApplySpanish(); break;
            }
        }

        private void ApplyEnglish()
        {
            Title = "What's new / changed / fixed in 3.3.3 Build 2";
            Heading.Text = Title;
            Intro.Text = "The key changes in this build.";
            NewHeading.Text = "WHAT'S NEW";
            ChangedHeading.Text = "CHANGED";
            FixedHeading.Text = "FIXED";
            WindowsRelayTitle.Text = "Flexible session-tree sorting";
            WindowsRelayText.Text = "Sort folders and sessions by name, IP address, device type or location, with folders first, sessions first or a mixed list.";
            RelayTransferTitle.Text = "Manual order by drag and drop";
            RelayTransferText.Text = "Arrange folders and sessions freely. A visible insertion line or folder outline shows the destination before the item is dropped.";
            DiagnosticsTitle.Text = "Folders inside Favorites";
            DiagnosticsText.Text = "Create nested Favorites folders and organize frequently used sessions without changing their physical session folders.";
            StructuredToolsTitle.Text = "Persistent tree order";
            StructuredToolsText.Text = "The selected sorting mode and manually arranged order are retained after reloads, searches and restarts.";
            SearchCacheTitle.Text = "Existing Favorites migrate automatically";
            SearchCacheText.Text = "The previous flat Favorites list is retained and upgraded automatically when the new folder structure is first saved.";
            InterfacePolishTitle.Text = "Safe folder removal";
            InterfacePolishText.Text = "Removing a Favorites folder keeps its sessions and child folders by moving them one level up; original session files are never deleted.";
            RelayWizardFixTitle.Text = "Closing terminals during login";
            RelayWizardFixText.Text = "Closing an integrated terminal while ACLI or SSH is still logging in now ends the complete process tree without a cmd.exe application error.";
            WorkflowFixesTitle.Text = "No orphaned terminal helpers";
            WorkflowFixesText.Text = "ACLI, SSH and their helper processes now share one Windows lifetime scope and are cleaned up together.";
            TerminalWindowFixTitle.Text = "Terminal shutdown cleanup";
            TerminalWindowFixText.Text = "Late terminal callbacks and ConPTY pipe handles are released safely after the terminal window has closed.";
            CloseButton.Content = "Got it";
        }

        private void ApplyGerman()
        {
            Title = "Neu / geändert / behoben in 3.3.3 Build 2";
            Heading.Text = Title;
            Intro.Text = "Die wichtigsten Änderungen dieser Build-Version.";
            NewHeading.Text = "NEU";
            ChangedHeading.Text = "GEÄNDERT";
            FixedHeading.Text = "BEHOBEN";
            WindowsRelayTitle.Text = "Dateiübertragungsverlauf und robuste Sessions";
            WindowsRelayText.Text = "Erfolgreiche und fehlgeschlagene Übertragungen bleiben nachvollziehbar. Verbindungsaufbau und laufende Transfers blockieren den NetOps-Arbeitsbereich nicht mehr.";
            RelayTransferTitle.Text = "Profile direkt am Einsatzort bearbeiten";
            RelayTransferText.Text = "SSH-, SNMP- und XIQ-SE-Profile lassen sich direkt an der Profilauswahl bearbeiten. Topology Discovery kann außerdem mit ausgewählten Sessions oder vollständigen Ordnern gestartet werden.";
            DiagnosticsTitle.Text = "Erweiterte Ping-Diagnose";
            DiagnosticsText.Text = "ICMP-Paketgröße und Don't Fragment sind konfigurierbar. Traceroute zeigt die gemessenen Antwortzeiten der einzelnen Hops genauer an.";
            StructuredToolsTitle.Text = "Übersichtlichere Tool-Struktur";
            StructuredToolsText.Text = "Geräteaktionen bleiben kompakt und Kontextmenüs sind einheitlicher gruppiert. Software Update befindet sich nun unter File Transfer; Discovery-Werkzeuge sind klarer getrennt.";
            SearchCacheTitle.Text = "Verbesserte XIQ-SE-Synchronisierung";
            SearchCacheText.Text = "Bei leerem sysName wird nickName verwendet. Geräte mit gleichem Namen, aber unterschiedlichen IP-Adressen bleiben als separate Sessions erhalten.";
            InterfacePolishTitle.Text = "Flexiblere externe Konsolen";
            InterfacePolishText.Text = "ConsoleZ-Fenster können beim Beenden von NetOps geöffnet bleiben. Die standardmäßig aktive Option besitzt nun einen eigenen ConsoleZ-Bereich.";
            RelayWizardFixTitle.Text = "Terminaleingabe und -darstellung";
            RelayWizardFixText.Text = "Verbessert wurden Fabric-Engine/VOSS-Paging, Prompt- und Resize-Verarbeitung, Linux-UTF-8-Ausgabe, Backspace im normalen und transparenten Modus sowie Enter- und Zeilenumbruchdarstellung.";
            WorkflowFixesTitle.Text = "Neueste Software-Update-Ausgabe verfolgen";
            WorkflowFixesText.Text = "Nach dem Prüfen älterer Einträge springt „Follow output“ zuverlässig zur neuesten Software-Update-Meldung und nicht mehr zum ältesten Eintrag.";
            TerminalWindowFixTitle.Text = "Einheitliche Themes und Fenster";
            TerminalWindowFixText.Text = "Fenster erhalten Theme und gespeicherte Position, bevor sie sichtbar werden. Auch die Ecke zwischen horizontaler und vertikaler Scrollbar folgt nun dem Light- oder Dark-Theme.";
            Title = "Neu / geändert / behoben in 3.3.3 Build 2";
            Heading.Text = Title;
            Intro.Text = "Die wichtigsten Änderungen dieser Build-Version.";
            NewHeading.Text = "NEU";
            ChangedHeading.Text = "GEÄNDERT";
            FixedHeading.Text = "BEHOBEN";
            WindowsRelayTitle.Text = "Flexible Sortierung des Session-Baums";
            WindowsRelayText.Text = "Ordner und Sessions lassen sich nach Name, IP-Adresse, Gerätetyp oder Standort sortieren – mit Ordnern zuerst, Sessions zuerst oder als gemischte Liste.";
            RelayTransferTitle.Text = "Manuelle Reihenfolge per Drag-and-drop";
            RelayTransferText.Text = "Ordner und Sessions lassen sich frei anordnen. Eine sichtbare Einfügelinie oder Ordnerumrandung zeigt vor dem Ablegen das Ziel.";
            DiagnosticsTitle.Text = "Ordner innerhalb der Favoriten";
            DiagnosticsText.Text = "Verschachtelte Favoritenordner organisieren häufig verwendete Sessions, ohne deren tatsächliche Session-Ordner zu verändern.";
            StructuredToolsTitle.Text = "Dauerhaft gespeicherte Baumreihenfolge";
            StructuredToolsText.Text = "Sortiermodus und manuell angeordnete Reihenfolge bleiben nach Neuladen, Suche und Neustart erhalten.";
            SearchCacheTitle.Text = "Automatische Übernahme bestehender Favoriten";
            SearchCacheText.Text = "Die bisherige flache Favoritenliste bleibt erhalten und wird beim ersten Speichern der neuen Ordnerstruktur automatisch aktualisiert.";
            InterfacePolishTitle.Text = "Sicheres Löschen von Favoritenordnern";
            InterfacePolishText.Text = "Beim Entfernen eines Favoritenordners werden Sessions und Unterordner eine Ebene nach oben verschoben; die ursprünglichen Session-Dateien werden nicht gelöscht.";
            RelayWizardFixTitle.Text = "Terminal während der Anmeldung schließen";
            RelayWizardFixText.Text = "Wird ein integriertes Terminal während einer laufenden ACLI- oder SSH-Anmeldung geschlossen, endet nun der vollständige Prozessbaum ohne cmd.exe-Anwendungsfehler.";
            WorkflowFixesTitle.Text = "Keine verwaisten Terminal-Hilfsprozesse";
            WorkflowFixesText.Text = "ACLI, SSH und deren Hilfsprozesse verwenden nun einen gemeinsamen Windows-Lebenszyklus und werden zusammen beendet.";
            TerminalWindowFixTitle.Text = "Bereinigter Terminal-Shutdown";
            TerminalWindowFixText.Text = "Späte Terminal-Rückmeldungen und ConPTY-Pipe-Handles werden nach dem Schließen des Terminalfensters sicher freigegeben.";
            CloseButton.Content = "Verstanden";
        }

        private void ApplyFrench()
        {
            Title = "Nouveautés / modifications / corrections dans 3.3.3 Build 2";
            Heading.Text = Title;
            Intro.Text = "Les principales modifications de cette version.";
            NewHeading.Text = "NOUVEAUTÉS";
            ChangedHeading.Text = "MODIFIÉ";
            FixedHeading.Text = "CORRIGÉ";
            WindowsRelayTitle.Text = "Historique des transferts et sessions robustes";
            WindowsRelayText.Text = "Consultez les transferts terminés ou échoués tandis que la connexion et les transferts actifs s’exécutent sans bloquer l’espace de travail NetOps.";
            RelayTransferTitle.Text = "Profils modifiables là où ils sont utilisés";
            RelayTransferText.Text = "Modifiez les profils SSH, SNMP et XIQ-SE directement depuis leur sélecteur. Topology Discovery peut aussi démarrer avec des sessions sélectionnées ou des dossiers complets.";
            DiagnosticsTitle.Text = "Diagnostic Ping étendu";
            DiagnosticsText.Text = "Configurez la taille des paquets ICMP et l’option Don't Fragment. Traceroute affiche plus précisément les temps de réponse mesurés pour chaque saut.";
            StructuredToolsTitle.Text = "Organisation des outils plus claire";
            StructuredToolsText.Text = "Les actions restent compactes et les menus contextuels sont mieux regroupés. Software Update se trouve désormais sous File Transfer, avec des séparateurs plus clairs.";
            SearchCacheTitle.Text = "Synchronisation XIQ-SE améliorée";
            SearchCacheText.Text = "nickName est utilisé lorsque sysName est vide. Les équipements ayant le même nom mais des adresses IP différentes restent des sessions distinctes.";
            InterfacePolishTitle.Text = "Consoles externes plus flexibles";
            InterfacePolishText.Text = "Les fenêtres ConsoleZ peuvent rester ouvertes à la fermeture de NetOps. Cette option, activée par défaut, dispose maintenant de sa propre section ConsoleZ.";
            RelayWizardFixTitle.Text = "Saisie et rendu du terminal";
            RelayWizardFixText.Text = "Amélioration de la pagination Fabric Engine/VOSS, des invites et redimensionnements, de l’UTF-8 Linux, de Backspace en mode normal ou transparent et du rendu des nouvelles lignes.";
            WorkflowFixesTitle.Text = "Suivi de la sortie Software Update";
            WorkflowFixesText.Text = "Après consultation d’anciennes entrées, Follow output revient désormais au message de mise à jour le plus récent au lieu du plus ancien.";
            TerminalWindowFixTitle.Text = "Cohérence des thèmes et fenêtres";
            TerminalWindowFixText.Text = "Le thème et la position enregistrée sont appliqués avant l’affichage. L’intersection des barres de défilement suit également le thème clair ou sombre.";
            Title = "Nouveautés / modifications / corrections dans 3.3.3 Build 2";
            Heading.Text = Title;
            Intro.Text = "Les principales modifications de cette version.";
            NewHeading.Text = "NOUVEAUTÉS";
            ChangedHeading.Text = "MODIFIÉ";
            FixedHeading.Text = "CORRIGÉ";
            WindowsRelayTitle.Text = "Tri flexible de l’arborescence des sessions";
            WindowsRelayText.Text = "Triez dossiers et sessions par nom, adresse IP, type d’équipement ou emplacement, avec les dossiers ou les sessions en premier, ou dans une liste mixte.";
            RelayTransferTitle.Text = "Ordre manuel par glisser-déposer";
            RelayTransferText.Text = "Organisez librement dossiers et sessions. Une ligne d’insertion ou le contour du dossier indique la destination avant le dépôt.";
            DiagnosticsTitle.Text = "Dossiers dans les favoris";
            DiagnosticsText.Text = "Créez des dossiers de favoris imbriqués sans modifier les dossiers physiques des sessions.";
            StructuredToolsTitle.Text = "Ordre de l’arborescence persistant";
            StructuredToolsText.Text = "Le mode de tri et l’ordre manuel sont conservés après rechargement, recherche et redémarrage.";
            SearchCacheTitle.Text = "Migration automatique des favoris existants";
            SearchCacheText.Text = "L’ancienne liste plate est conservée et mise à niveau automatiquement lors du premier enregistrement de la nouvelle structure.";
            InterfacePolishTitle.Text = "Suppression sûre des dossiers";
            InterfacePolishText.Text = "La suppression d’un dossier de favoris conserve son contenu en le déplaçant d’un niveau vers le haut; les fichiers de session d’origine ne sont jamais supprimés.";
            RelayWizardFixTitle.Text = "Fermeture du terminal pendant la connexion";
            RelayWizardFixText.Text = "Fermer un terminal intégré pendant une connexion ACLI ou SSH termine désormais tout l’arbre de processus sans erreur cmd.exe.";
            WorkflowFixesTitle.Text = "Aucun processus auxiliaire orphelin";
            WorkflowFixesText.Text = "ACLI, SSH et leurs processus auxiliaires partagent maintenant le même cycle de vie Windows et sont arrêtés ensemble.";
            TerminalWindowFixTitle.Text = "Nettoyage à la fermeture du terminal";
            TerminalWindowFixText.Text = "Les rappels tardifs et les handles de canal ConPTY sont libérés en toute sécurité après la fermeture de la fenêtre.";
            CloseButton.Content = "Compris";
        }

        private void ApplySpanish()
        {
            Title = "Novedades / cambios / correcciones en 3.3.3 Build 2";
            Heading.Text = Title;
            Intro.Text = "Los cambios principales de esta compilación.";
            NewHeading.Text = "NOVEDADES";
            ChangedHeading.Text = "CAMBIADO";
            FixedHeading.Text = "CORREGIDO";
            WindowsRelayTitle.Text = "Historial de transferencias y sesiones robustas";
            WindowsRelayText.Text = "Consulta transferencias completadas o fallidas mientras la conexión y las transferencias activas se ejecutan sin bloquear el espacio de trabajo de NetOps.";
            RelayTransferTitle.Text = "Perfiles editables donde se utilizan";
            RelayTransferText.Text = "Edita perfiles SSH, SNMP y XIQ-SE directamente desde sus selectores. Topology Discovery también puede iniciarse con sesiones seleccionadas o carpetas completas.";
            DiagnosticsTitle.Text = "Diagnóstico Ping ampliado";
            DiagnosticsText.Text = "Configura el tamaño del paquete ICMP y Don't Fragment. Traceroute muestra con más precisión los tiempos de respuesta medidos en cada salto.";
            StructuredToolsTitle.Text = "Organización de herramientas más clara";
            StructuredToolsText.Text = "Las acciones permanecen compactas y los menús contextuales están mejor agrupados. Software Update está ahora dentro de File Transfer, con separadores más claros.";
            SearchCacheTitle.Text = "Sincronización XIQ-SE mejorada";
            SearchCacheText.Text = "Se utiliza nickName cuando sysName está vacío. Los dispositivos con el mismo nombre y distintas direcciones IP permanecen como sesiones separadas.";
            InterfacePolishTitle.Text = "Consolas externas más flexibles";
            InterfacePolishText.Text = "Las ventanas ConsoleZ pueden permanecer abiertas al cerrar NetOps. La opción, activada de forma predeterminada, tiene ahora su propia sección ConsoleZ.";
            RelayWizardFixTitle.Text = "Entrada y renderizado del terminal";
            RelayWizardFixText.Text = "Mejoras en paginación, prompt y redimensionado de Fabric Engine/VOSS, salida UTF-8 de Linux, Backspace en modo normal o transparente y representación de nuevas líneas.";
            WorkflowFixesTitle.Text = "Seguimiento de la salida de Software Update";
            WorkflowFixesText.Text = "Después de revisar entradas antiguas, Follow output vuelve de forma fiable al mensaje de actualización más reciente en lugar del más antiguo.";
            TerminalWindowFixTitle.Text = "Coherencia de temas y ventanas";
            TerminalWindowFixText.Text = "El tema y la posición guardada se aplican antes de mostrar la ventana. La intersección de las barras de desplazamiento también sigue el tema claro u oscuro.";
            Title = "Novedades / cambios / correcciones en 3.3.3 Build 2";
            Heading.Text = Title;
            Intro.Text = "Los cambios principales de esta compilación.";
            NewHeading.Text = "NOVEDADES";
            ChangedHeading.Text = "CAMBIADO";
            FixedHeading.Text = "CORREGIDO";
            WindowsRelayTitle.Text = "Ordenación flexible del árbol de sesiones";
            WindowsRelayText.Text = "Ordena carpetas y sesiones por nombre, dirección IP, tipo de dispositivo o ubicación, con carpetas primero, sesiones primero o una lista mixta.";
            RelayTransferTitle.Text = "Orden manual mediante arrastrar y soltar";
            RelayTransferText.Text = "Organiza libremente carpetas y sesiones. Una línea de inserción o el contorno de la carpeta muestra el destino antes de soltar.";
            DiagnosticsTitle.Text = "Carpetas dentro de Favoritos";
            DiagnosticsText.Text = "Crea carpetas de favoritos anidadas sin cambiar las carpetas físicas de las sesiones.";
            StructuredToolsTitle.Text = "Orden persistente del árbol";
            StructuredToolsText.Text = "El modo de ordenación y el orden manual se conservan tras recargas, búsquedas y reinicios.";
            SearchCacheTitle.Text = "Migración automática de favoritos existentes";
            SearchCacheText.Text = "La lista plana anterior se conserva y se actualiza automáticamente al guardar por primera vez la nueva estructura.";
            InterfacePolishTitle.Text = "Eliminación segura de carpetas";
            InterfacePolishText.Text = "Al eliminar una carpeta de Favoritos, su contenido sube un nivel; los archivos de sesión originales nunca se eliminan.";
            RelayWizardFixTitle.Text = "Cerrar terminales durante el inicio de sesión";
            RelayWizardFixText.Text = "Cerrar un terminal integrado mientras ACLI o SSH aún inicia sesión termina ahora todo el árbol de procesos sin errores de cmd.exe.";
            WorkflowFixesTitle.Text = "Sin procesos auxiliares huérfanos";
            WorkflowFixesText.Text = "ACLI, SSH y sus procesos auxiliares comparten ahora un único ciclo de vida de Windows y se cierran juntos.";
            TerminalWindowFixTitle.Text = "Limpieza al cerrar el terminal";
            TerminalWindowFixText.Text = "Las devoluciones tardías y los handles de canal ConPTY se liberan de forma segura después de cerrar la ventana.";
            CloseButton.Content = "Entendido";
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
