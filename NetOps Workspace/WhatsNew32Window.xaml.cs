using NetOps.Workspace.Services;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace NetOps.Workspace
{
    public partial class WhatsNew32Window : Window
    {
        private sealed record ChangeCard(string Glyph, string Title, string Text);

        public WhatsNew32Window()
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            ApplyLanguage();
            SourceInitialized += (_, __) => ThemeWindowManager.Apply(this);
        }

        private void ApplyLanguage()
        {
            switch (LocalizationService.Language)
            {
                case "de": ApplyGerman(); break;
                case "fr": ApplyFrench(); break;
                case "es": ApplySpanish(); break;
                default: ApplyEnglish(); break;
            }
        }

        private void ApplyEnglish() => Apply(
            "What's new / changed / fixed in 3.4.0 Build 14", "The key changes in this build.", "WHAT'S NEW", "CHANGED", "FIXED", "Got it",
            new[]
            {
                Card("Py", "Python scripting engine", "Manage and run Python scripts from selected sessions. Session data is passed as JSON; credential access is declared by the script and requires confirmation for every run. The optional Python runtime is installed separately."),
                Card("\uE896", "Python file transfers", "Scripts can execute device CLI commands and transfer files using SFTP or classic SCP. Session credentials and the effective direct or inherited NetOps Relay route are applied automatically."),
                Card("T", "Integrated TFTP server", "Start a protected TFTP server from Discovery & diagnostics or temporarily from a Python script. Transfers and errors are recorded while files remain restricted to the selected root folder."),
                Card("\uE943", "Configuration planning toolkit", "A snippet library, template manager, configuration backup library and line-by-line configuration comparison are now available under Configuration & planning."),
                Card("\uE896", "Flexible session-tree sorting", "Sort folders and sessions by name, IP address, device type or location, with folders first, sessions first or a mixed list."),
                Card("\uE8B5", "Manual order by drag and drop", "Arrange folders and sessions freely. A visible insertion line or folder outline shows the destination before the item is dropped."),
                Card("\uE9D9", "Folders inside Favorites", "Create nested Favorites folders and organize frequently used sessions without changing their physical session folders."),
                Card("\uE895", "Synchronize XIQ-SE folders immediately", "Right-click an XIQ-SE synchronized folder and select Synchronize with XIQ-SE now. The action remains available even if the folder was part of a multiple selection."),
            },
            new[]
            {
                Card("\uE8B7", "Persistent tree order", "The selected sorting mode and manually arranged order are retained after reloads, searches and restarts."),
                Card("\uE895", "Existing Favorites migrate automatically", "The previous flat Favorites list is retained and upgraded automatically when the new folder structure is first saved."),
                Card("\uE7C3", "Safe folder removal", "Removing a Favorites folder keeps its sessions and child folders by moving them one level up; original session files are never deleted."),
                Card("\uE72E", "Strict SSH connection handling", "SSH sessions now always launch ACLI explicitly in SSH mode. Missing imported credentials are reported clearly instead of allowing an unintended protocol fallback."),
                Card("\uE895", "Visible topology update progress", "Loading saved topologies and rebuilding large views now shows clear progress phases for reading data, recalculating the layout and rendering the result."),
                Card("Py", "Complete Python help and examples", "The scripting help documents session fields, manifests, CLI execution, interactive responses, Relay routing, SFTP, SCP and TFTP with syntax-highlighted examples."),
            },
            new[]
            {
                Card("\uE73E", "Closing terminals during login", "Closing an integrated terminal while ACLI or SSH is still logging in now ends the complete process tree without a cmd.exe application error."),
                Card("\uE73E", "No orphaned terminal helpers", "ACLI, SSH and their helper processes now share one Windows lifetime scope and are cleaned up together."),
                Card("\uE7BA", "Terminal shutdown cleanup", "Late terminal callbacks and ConPTY pipe handles are released safely after the terminal window has closed."),
                Card("\uE73E", "Reliable Draw.io topology export", "Invalid control characters from device, group or link data are removed safely so they can no longer abort the Draw.io XML export."),
                Card("Py", "Reliable script editing and imports", "Edited defaults refresh before every run, multiple scripts can be imported together, support modules are installed automatically and the editor no longer depends on a missing theme brush."),
            });

        private void ApplyGerman() => Apply(
            "Neu / geändert / behoben in 3.4.0 Build 14", "Die wichtigsten Änderungen dieser Build-Version.", "NEU", "GEÄNDERT", "BEHOBEN", "Verstanden",
            new[]
            {
                Card("Py", "Python-Scripting-Engine", "Python-Scripts lassen sich fuer ausgewaehlte Sessions verwalten und starten. Sessiondaten werden als JSON uebergeben; der Zugriff auf Zugangsdaten muss deklariert und bei jedem Lauf bestaetigt werden. Die optionale Python-Runtime wird separat installiert."),
                Card("\uE896", "Dateitransfer in Python-Scripts", "Scripts können Gerätebefehle ausführen und Dateien per SFTP oder klassischem SCP übertragen. Zugangsdaten und die direkte oder vererbte Relay-Route werden automatisch verwendet."),
                Card("T", "Integrierter TFTP-Server", "Der geschützte TFTP-Server kann in NetOps oder vorübergehend aus Python gestartet werden. Transfers und Fehler werden protokolliert; alle Dateien bleiben auf den gewählten Stammordner begrenzt."),
                Card("\uE943", "Werkzeuge fuer die Konfigurationsplanung", "Unter Configuration & planning stehen jetzt Snippet-Bibliothek, Vorlagenverwaltung, Konfigurationssicherungen und ein zeilenweiser Konfigurationsvergleich bereit."),
                Card("\uE896", "Flexible Sortierung des Session-Baums", "Ordner und Sessions lassen sich nach Name, IP-Adresse, Gerätetyp oder Standort sortieren – mit Ordnern zuerst, Sessions zuerst oder als gemischte Liste."),
                Card("\uE8B5", "Manuelle Reihenfolge per Drag-and-drop", "Ordner und Sessions lassen sich frei anordnen. Eine sichtbare Einfügelinie oder Ordnerumrandung zeigt vor dem Ablegen das Ziel."),
                Card("\uE9D9", "Ordner innerhalb der Favoriten", "Verschachtelte Favoritenordner organisieren häufig verwendete Sessions, ohne deren tatsächliche Session-Ordner zu verändern."),
                Card("\uE895", "XIQ-SE-Ordner sofort synchronisieren", "Per Rechtsklick auf einen synchronisierten XIQ-SE-Ordner steht jetzt „Jetzt mit XIQ-SE synchronisieren“ bereit. Die Aktion bleibt auch sichtbar, wenn der Ordner zuvor Teil einer Mehrfachauswahl war."),
            },
            new[]
            {
                Card("\uE8B7", "Dauerhaft gespeicherte Baumreihenfolge", "Sortiermodus und manuell angeordnete Reihenfolge bleiben nach Neuladen, Suche und Neustart erhalten."),
                Card("\uE895", "Automatische Übernahme bestehender Favoriten", "Die bisherige flache Favoritenliste bleibt erhalten und wird beim ersten Speichern der neuen Ordnerstruktur automatisch aktualisiert."),
                Card("\uE7C3", "Sicheres Löschen von Favoritenordnern", "Beim Entfernen eines Favoritenordners werden Sessions und Unterordner eine Ebene nach oben verschoben; die ursprünglichen Session-Dateien werden nicht gelöscht."),
                Card("\uE72E", "Eindeutige SSH-Verbindungsbehandlung", "SSH-Sessions starten ACLI jetzt immer ausdrücklich im SSH-Modus. Fehlende importierte Zugangsdaten werden verständlich gemeldet, statt einen unbeabsichtigten Protokollwechsel zuzulassen."),
                Card("\uE895", "Sichtbarer Fortschritt bei Topologie-Updates", "Beim Laden gespeicherter Topologien und beim Neuaufbau großer Ansichten zeigen klare Fortschrittsstufen das Einlesen, die Layoutberechnung und die Darstellung an."),
                Card("Py", "Vollständige Python-Hilfe", "Die Hilfe beschreibt Sessionfelder, Manifeste, CLI-Kommandos, interaktive Antworten, Relay-Routing, SFTP, SCP und TFTP mit Syntaxhervorhebung."),
            },
            new[]
            {
                Card("\uE73E", "Terminal während der Anmeldung schließen", "Wird ein integriertes Terminal während einer laufenden ACLI- oder SSH-Anmeldung geschlossen, endet nun der vollständige Prozessbaum ohne cmd.exe-Anwendungsfehler."),
                Card("\uE73E", "Keine verwaisten Terminal-Hilfsprozesse", "ACLI, SSH und deren Hilfsprozesse verwenden nun einen gemeinsamen Windows-Lebenszyklus und werden zusammen beendet."),
                Card("\uE7BA", "Bereinigter Terminal-Shutdown", "Späte Terminal-Rückmeldungen und ConPTY-Pipe-Handles werden nach dem Schließen des Terminalfensters sicher freigegeben."),
                Card("\uE73E", "Zuverlässiger Draw.io-Topologieexport", "Ungültige Steuerzeichen aus Geräte-, Gruppen- oder Verbindungsdaten werden sicher entfernt und können den Draw.io-XML-Export nicht mehr abbrechen."),
                Card("Py", "Zuverlässiges Bearbeiten und Importieren", "Geänderte Vorgaben werden vor jedem Lauf neu geladen, mehrere Scripts können gemeinsam importiert werden und Hilfsmodule werden automatisch bereitgestellt."),
            });

        private void ApplyFrench() => Apply(
            "Nouveautés / modifications / corrections dans 3.4.0 Build 14", "Les principales modifications de cette version.", "NOUVEAUTÉS", "MODIFIÉ", "CORRIGÉ", "Compris",
            new[]
            {
                Card("Py", "Moteur de scripts Python", "Gerez et executez des scripts Python pour les sessions selectionnees. Les donnees sont transmises en JSON et l'acces aux identifiants exige une confirmation a chaque execution. Le runtime Python reste separe."),
                Card("\uE896", "Transfert de fichiers Python", "Les scripts exécutent des commandes CLI et transfèrent des fichiers par SFTP ou SCP avec les identifiants et la route Relay effective."),
                Card("T", "Serveur TFTP intégré", "Démarrez un serveur TFTP protégé depuis NetOps ou Python. Les transferts sont journalisés et restent limités au dossier racine."),
                Card("\uE943", "Outils de planification de configuration", "Une bibliotheque d'extraits, un gestionnaire de modeles, les sauvegardes de configuration et la comparaison ligne par ligne sont maintenant disponibles."),
                Card("\uE896", "Tri flexible de l’arborescence des sessions", "Triez dossiers et sessions par nom, adresse IP, type d’équipement ou emplacement, avec les dossiers ou les sessions en premier, ou dans une liste mixte."),
                Card("\uE8B5", "Ordre manuel par glisser-déposer", "Organisez librement dossiers et sessions. Une ligne d’insertion ou le contour du dossier indique la destination avant le dépôt."),
                Card("\uE9D9", "Dossiers dans les favoris", "Créez des dossiers de favoris imbriqués sans modifier les dossiers physiques des sessions."),
                Card("\uE895", "Synchronisation immédiate des dossiers XIQ-SE", "Un clic droit sur un dossier synchronisé XIQ-SE permet maintenant de lancer immédiatement la synchronisation, même après une sélection multiple."),
            },
            new[]
            {
                Card("\uE8B7", "Ordre de l’arborescence persistant", "Le mode de tri et l’ordre manuel sont conservés après rechargement, recherche et redémarrage."),
                Card("\uE895", "Migration automatique des favoris existants", "L’ancienne liste plate est conservée et mise à niveau automatiquement lors du premier enregistrement de la nouvelle structure."),
                Card("\uE7C3", "Suppression sûre des dossiers", "La suppression d’un dossier de favoris conserve son contenu en le déplaçant d’un niveau vers le haut; les fichiers de session d’origine ne sont jamais supprimés."),
                Card("\uE72E", "Gestion SSH explicite", "Les sessions SSH lancent toujours ACLI explicitement en mode SSH. Les identifiants importés manquants sont signalés clairement sans basculement involontaire de protocole."),
                Card("\uE895", "Progression visible des mises à jour", "Le chargement des topologies et la reconstruction des grandes vues affichent maintenant des étapes claires pour la lecture, le calcul de la disposition et le rendu."),
                Card("Py", "Aide Python complète", "L'aide décrit les sessions, manifestes, commandes CLI, routes Relay, SFTP, SCP et TFTP avec des exemples colorés."),
            },
            new[]
            {
                Card("\uE73E", "Fermeture du terminal pendant la connexion", "Fermer un terminal intégré pendant une connexion ACLI ou SSH termine désormais tout l’arbre de processus sans erreur cmd.exe."),
                Card("\uE73E", "Aucun processus auxiliaire orphelin", "ACLI, SSH et leurs processus auxiliaires partagent maintenant le même cycle de vie Windows et sont arrêtés ensemble."),
                Card("\uE7BA", "Nettoyage à la fermeture du terminal", "Les rappels tardifs et les handles de canal ConPTY sont libérés en toute sécurité après la fermeture de la fenêtre."),
                Card("\uE73E", "Export de topologie Draw.io fiable", "Les caractères de contrôle XML non valides sont supprimés afin que l’export Draw.io ne soit plus interrompu."),
                Card("Py", "Édition et import fiables", "Les valeurs modifiées sont rechargées, plusieurs scripts peuvent être importés et les modules d'assistance sont installés automatiquement."),
            });

        private void ApplySpanish() => Apply(
            "Novedades / cambios / correcciones en 3.4.0 Build 14", "Los cambios principales de esta compilación.", "NOVEDADES", "CAMBIADO", "CORREGIDO", "Entendido",
            new[]
            {
                Card("Py", "Motor de scripts Python", "Administra y ejecuta scripts Python para las sesiones seleccionadas. Los datos se entregan como JSON y el acceso a credenciales requiere confirmacion en cada ejecucion. El runtime de Python se instala por separado."),
                Card("\uE896", "Transferencia de archivos Python", "Los scripts ejecutan comandos CLI y transfieren archivos mediante SFTP o SCP usando las credenciales y la ruta Relay efectiva."),
                Card("T", "Servidor TFTP integrado", "Inicia un servidor TFTP protegido desde NetOps o Python. Las transferencias se registran y los archivos quedan limitados a la carpeta raíz."),
                Card("\uE943", "Herramientas de planificacion de configuracion", "Ahora hay una biblioteca de fragmentos, un gestor de plantillas, copias de configuracion y comparacion linea por linea."),
                Card("\uE896", "Ordenación flexible del árbol de sesiones", "Ordena carpetas y sesiones por nombre, dirección IP, tipo de dispositivo o ubicación, con carpetas primero, sesiones primero o una lista mixta."),
                Card("\uE8B5", "Orden manual mediante arrastrar y soltar", "Organiza libremente carpetas y sesiones. Una línea de inserción o el contorno de la carpeta muestra el destino antes de soltar."),
                Card("\uE9D9", "Carpetas dentro de Favoritos", "Crea carpetas de favoritos anidadas sin cambiar las carpetas físicas de las sesiones."),
                Card("\uE895", "Sincronización inmediata de carpetas XIQ-SE", "Al hacer clic derecho en una carpeta sincronizada con XIQ-SE se puede iniciar la sincronización inmediatamente, incluso después de una selección múltiple."),
            },
            new[]
            {
                Card("\uE8B7", "Orden persistente del árbol", "El modo de ordenación y el orden manual se conservan tras recargas, búsquedas y reinicios."),
                Card("\uE895", "Migración automática de favoritos existentes", "La lista plana anterior se conserva y se actualiza automáticamente al guardar por primera vez la nueva estructura."),
                Card("\uE7C3", "Eliminación segura de carpetas", "Al eliminar una carpeta de Favoritos, su contenido sube un nivel; los archivos de sesión originales nunca se eliminan."),
                Card("\uE72E", "Gestión SSH explícita", "Las sesiones SSH siempre inician ACLI explícitamente en modo SSH. Las credenciales importadas que falten se notifican claramente sin cambiar de protocolo."),
                Card("\uE895", "Progreso visible al actualizar topologías", "La carga de topologías y la reconstrucción de vistas grandes muestran ahora fases claras para leer datos, calcular el diseño y representar el resultado."),
                Card("Py", "Ayuda completa de Python", "La ayuda documenta sesiones, manifiestos, CLI, rutas Relay, SFTP, SCP y TFTP con ejemplos resaltados."),
            },
            new[]
            {
                Card("\uE73E", "Cerrar terminales durante el inicio de sesión", "Cerrar un terminal integrado mientras ACLI o SSH inicia sesión termina ahora todo el árbol de procesos sin errores de cmd.exe."),
                Card("\uE73E", "Sin procesos auxiliares huérfanos", "ACLI, SSH y sus procesos auxiliares comparten ahora un único ciclo de vida de Windows y se cierran juntos."),
                Card("\uE7BA", "Limpieza al cerrar el terminal", "Las devoluciones tardías y los handles de canal ConPTY se liberan de forma segura después de cerrar la ventana."),
                Card("\uE73E", "Exportación fiable de topologías Draw.io", "Los caracteres de control XML no válidos se eliminan para que ya no interrumpan la exportación a Draw.io."),
                Card("Py", "Edición e importación fiables", "Los valores se recargan antes de ejecutar, se pueden importar varios scripts y los módulos auxiliares se instalan automáticamente."),
            });

        private static ChangeCard Card(string glyph, string title, string text) => new(glyph, title, text);

        private void Apply(string title, string intro, string added, string changed, string fixedHeading, string close,
            IReadOnlyList<ChangeCard> newItems, IReadOnlyList<ChangeCard> changedItems, IReadOnlyList<ChangeCard> fixedItems)
        {
            var german = LocalizationService.Language == "de";
            Title = german ? "Neu / geändert / behoben in 3.4.1 Build 19" : "What's new / changed / fixed in 3.4.1 Build 19";
            Heading.Text = Title;
            Intro.Text = german ? "Die wichtigsten Änderungen dieser Build-Version." : "The key changes in this build.";
            NewHeading.Text = german ? "NEU" : "WHAT'S NEW";
            ChangedHeading.Text = german ? "GEÄNDERT" : "CHANGED";
            FixedHeading.Text = german ? "BEHOBEN" : "FIXED";
            CloseButton.Content = german ? "Verstanden" : "Got it";
            NewItems.ItemsSource = german ? new[]
            {
                Card("\uE895", "XIQ-SE-Regeln pro Profil", "Das Löschen synchronisierter Sessions und das Ignorieren ausgewählter Gerätefamilien können pro XIQ-SE-Profil aktiviert, deaktiviert oder von den globalen Einstellungen geerbt werden."),
                Card("\uE81E", "Zeitbereich im Ping-Graph zoomen", "Mit Umschalt+Ziehen lässt sich im Ping-Graph ein Start- und Endzeitpunkt auswählen. Ein Klick auf die Zoom-Anzeige kehrt zur normalen Ansicht zurück."),
                Card("\uE77F", "Ping-Ziele aus der Zwischenablage", "IP-Adressen und Hostnamen können zeilenweise, tabulator-, semikolon- oder kommasepariert direkt aus der Zwischenablage übernommen werden."),
                Card("\uE8FD", "Mehrere Terminal Button Bars", "Frei benennbare Befehlsleisten lassen sich manuell auswählen oder über Gerätemuster wie FabricEngine, VOSS, SwitchEngine und EXOS automatisch zuordnen."),
                Card("\uE8A7", "MAC Forwarding Database", "Die Device Details zeigen Standard-, Fabric-Engine- und I-SID-MAC-Einträge. Aktive Ports ohne gelernte MAC-Adresse werden gekennzeichnet."),
                Card("\uE95E", "Ping-Monitor-Fenster auswählen", "Neue Ping-Ziele können einem beliebigen geöffneten Ping Monitor hinzugefügt oder bewusst in einem neuen Fenster gestartet werden."),
                Card("\uE70F", "Ping-Monitore frei benennen", "Jedes Ping-Monitor-Fenster kann einen eigenen Namen erhalten, der im Kopfbereich, in der Taskleiste und in der Zielauswahl erscheint.")
            } : new[]
            {
                Card("\uE895", "Per-profile XIQ-SE synchronization policies", "Clearing synchronized sessions and ignoring selected device families can now be enabled, disabled or inherited from global settings for each XIQ-SE profile."),
                Card("\uE81E", "Ping graph time-range zoom", "Shift-drag selects a start and end time in a Ping Monitor graph. Clicking the Zoom indicator returns to the normal view."),
                Card("\uE77F", "Ping targets from the clipboard", "IP addresses and host names can be added directly from line-, tab-, semicolon- or comma-separated clipboard content."),
                Card("\uE8FD", "Multiple terminal button bars", "Freely named command bars can be selected manually or assigned automatically using device patterns such as FabricEngine, VOSS, SwitchEngine and EXOS."),
                Card("\uE8A7", "MAC forwarding database", "Device Details now display standard, Fabric Engine and I-SID MAC entries. Active ports without a learned MAC address are marked."),
                Card("\uE95E", "Choose a Ping Monitor window", "New ping targets can be added to any open Ping Monitor or deliberately started in a new window."),
                Card("\uE70F", "Name Ping Monitor windows", "Each Ping Monitor window can have its own name, shown in its header, the taskbar and the destination picker.")
            };
            ChangedItems.ItemsSource = german ? new[]
            {
                Card("\uE943", "Mehrere Configuration-Generator-Fenster", "Der Configuration Generator kann parallel mehrfach geöffnet werden und besitzt ein eigenes Symbol in der Windows-Taskleiste."),
                Card("T", "Bereinigung pro Variablenspalte", "Tabs und überflüssige Leerzeichen am Zeilenende lassen sich für jede Variable-Data-Spalte separat entfernen."),
                Card("\uE7C5", "Ruhigere Terminal-Aktivitätsanzeige", "Das Blinken eines inaktiven Tabs endet nach einer Minute; die Akzentfarbe kennzeichnet die ungelesene Aktivität weiterhin."),
                Card("\uE70F", "Scrollbarer Settings-Import", "Der Import-Bereich in den Einstellungen zeigt bei kleinen Fenstern jetzt eine vertikale Scrollleiste."),
                Card("T", "Aktualisierbare TFTP-Interfaces", "Der TFTP-Server kann aktive IPv4-Netzwerkadapter neu einlesen und zeigt Adresse sowie Adaptername an. Die laufende Serverbindung bleibt geschützt."),
                Card("\uE8B7", "Dateiliste im TFTP-Server", "Dateien im TFTP-Root werden mit relativem Pfad, Größe und Änderungszeit aufgelistet. Dateiname oder TFTP-Pfad lassen sich direkt kopieren."),
                Card("\uE774", "Wiederholte Ping-Namensauflösung", "Fehlgeschlagene DNS-Auflösungen werden nach 5, 15 und 60 Sekunden sowie anschließend alle fünf Minuten wiederholt, bis ein Name gefunden wurde.")
            } : new[]
            {
                Card("\uE943", "Multiple Configuration Generator windows", "Configuration Generator can be opened multiple times in parallel and has its own Windows taskbar icon."),
                Card("T", "Cleanup per variable column", "Tabs and unnecessary trailing whitespace can be removed separately for every Variable Data column."),
                Card("\uE7C5", "Calmer terminal activity indication", "An inactive tab stops blinking after one minute while its accent color continues to indicate unread activity."),
                Card("\uE70F", "Scrollable Settings Import", "The Import section in Settings now displays a vertical scrollbar in smaller windows."),
                Card("T", "Refreshable TFTP interfaces", "TFTP Server can refresh active IPv4 network adapters and displays both address and adapter name while protecting the running server binding."),
                Card("\uE8B7", "File list in TFTP Server", "Files in the TFTP root are listed with relative path, size and modification time. The file name or TFTP path can be copied directly."),
                Card("\uE774", "Repeated ping name resolution", "Failed DNS lookups are retried after 5, 15 and 60 seconds and then every five minutes until a name is resolved.")
            };
            FixedItems.ItemsSource = german ? new[]
            {
                Card("\uE756", "Stabilere Eingabe im Integrated Terminal", "Doppelte Befehle nach Enter, verschobene erste Ausgabezeilen und fehlerhafte Neuzeilen bei der Tab-Vervollständigung wurden in der nativen ConPTY-/ACLI-Darstellung korrigiert."),
                Card("\uE70A", "Zuverlässiges Folgen der Terminalausgabe", "Follow bleibt auch bei verzögerten Layout- und Scroll-Ereignissen aktiv und springt nach neuen Ausgaben sicher zur letzten Zeile."),
                Card("\uE8EF", "Einheitlicher Multi-command-Schalter", "Der Multi-command-Schalter wird in Single, Side by side, Stacked und Tiles jetzt identisch angezeigt und ist in allen Ansichten verfügbar."),
                Card("\uE81E", "Mouseover im Ping-Zoom", "Zeit- und Latenzbeschriftungen bleiben auch im gezoomten Ping-Graph sichtbar."),
                Card("\uE756", "Flüssigere Terminalausgabe", "ConPTY-Ausgaben werden ohne blockierende Verarbeitung übernommen, gebündelt dargestellt und bei langem Scrollback inkrementell aktualisiert."),
                Card("\uE70A", "Ruhigerer Follow-Modus", "Scroll- und Caret-Aktualisierungen werden zusammengefasst, damit schnelle Show-Ausgaben nicht durch wiederholte Layout-Durchläufe stocken."),
                Card("\uE8B7", "NetOps-Downloadordner", "Der Standardordner für Geräte-Downloads heißt jetzt NetOps File Transfer statt ACLI File Transfer.")
            } : new[]
            {
                Card("\uE756", "More reliable Integrated Terminal input", "Duplicate commands after Enter, shifted first output lines and incorrect new lines during tab completion were corrected in the native ConPTY/ACLI rendering path."),
                Card("\uE70A", "Reliable terminal output following", "Follow remains enabled through delayed layout and scroll events and reliably returns to the latest output line."),
                Card("\uE8EF", "Consistent Multi-command control", "The Multi-command control now looks identical and remains available in Single, Side by side, Stacked and Tiles views."),
                Card("\uE81E", "Ping zoom mouseover", "Time and latency labels remain visible in a zoomed Ping Monitor graph."),
                Card("\uE756", "Smoother terminal output", "ConPTY output is accepted without blocking processing, rendered in batches and updated incrementally during long scrollback."),
                Card("\uE70A", "Calmer Follow mode", "Scroll and caret updates are coalesced so fast show output is not slowed down by repeated layout passes."),
                Card("\uE8B7", "NetOps download folder", "The default folder for device downloads is now named NetOps File Transfer instead of ACLI File Transfer.")
            };
            return;
#pragma warning disable CS0162
            title = title.Replace("Build 14", "Build 17").Replace("Build 15", "Build 17").Replace("Build 16", "Build 17");
            var build15New = LocalizationService.Language switch
            {
                "de" => Card("\uE756", "Integrated-Terminal auf nativem ConPTY", "Das Integrated-Terminal verwendet jetzt den neuen nativen ConPTY-Host und startet ACLI mit Ziel, Port und Zugangsdaten. Name, Icon und Terminal-Arbeitsbereich bleiben erhalten."),
                "fr" => Card("\uE756", "Terminal intégré sur ConPTY natif", "Le terminal Integrated utilise maintenant le nouvel hôte ConPTY natif et exécute ACLI avec l'hôte, le port et les identifiants, tout en conservant son nom et son icône."),
                "es" => Card("\uE756", "Terminal integrado sobre ConPTY nativo", "El terminal Integrated usa ahora el nuevo host ConPTY nativo y ejecuta ACLI con host, puerto y credenciales, conservando su nombre e icono."),
                _ => Card("\uE756", "Integrated terminal on native ConPTY", "The Integrated terminal now uses the new native ConPTY host and starts ACLI with the session host, port and credentials while retaining its established name, icon and workspace.")
            };
            var build15Changed = LocalizationService.Language switch
            {
                "de" => Card("T", "Live-Fortschritt bei TFTP-Transfers", "Der integrierte TFTP-Server zeigt jetzt übertragene Bytes, Gesamtgröße, Prozentwert und Status in einer laufend aktualisierten Aktivitätszeile."),
                "fr" => Card("T", "Progression TFTP en direct", "Le serveur TFTP intégré affiche maintenant les octets transférés, la taille totale, le pourcentage et l'état dans une seule ligne actualisée."),
                "es" => Card("T", "Progreso TFTP en directo", "El servidor TFTP integrado muestra ahora bytes transferidos, tamaño total, porcentaje y estado en una sola fila actualizada continuamente."),
                _ => Card("T", "Live TFTP transfer progress", "The integrated TFTP server now shows transferred bytes, total size, percentage and status in one continuously updated activity row.")
            };
            var build16Changed = LocalizationService.Language switch
            {
                "de" => Card("\uE8B7", "Ordner per Doppelklick öffnen", "Ein Doppelklick auf einen Ordner im Session-Baum klappt ihn jetzt direkt auf oder zu. Der konfigurierte Doppelklick für Sessions bleibt unverändert."),
                "fr" => Card("\uE8B7", "Ouvrir les dossiers par double-clic", "Un double-clic sur un dossier de l'arborescence des sessions le développe ou le réduit. L'action configurée pour les sessions reste inchangée."),
                "es" => Card("\uE8B7", "Abrir carpetas con doble clic", "Al hacer doble clic en una carpeta del árbol de sesiones, ahora se expande o contrae. La acción configurada para las sesiones no cambia."),
                _ => Card("\uE8B7", "Double-click folders to expand", "Double-clicking a folder in the session tree now expands or collapses it directly. The configured double-click action for sessions remains unchanged.")
            };
            var build17Changed = LocalizationService.Language switch
            {
                "de" => Card("\uE7C5", "Einzeilige Terminal-Tab-Leiste", "Auch bei vielen offenen Sessions bleiben die Tabs des Integrated-Terminals in einer Zeile. Feste Pfeiltasten rechts navigieren durch verdeckte Tabs. Die Aktivitätsanzeige blinkt jetzt deutlich langsamer und ruhiger."),
                "fr" => Card("\uE7C5", "Barre d'onglets du terminal sur une seule ligne", "Même avec de nombreuses sessions ouvertes, les onglets du terminal intégré restent sur une seule ligne. Des boutons fléchés fixes à droite permettent de parcourir les onglets masqués. L'indication d'activité clignote désormais plus lentement."),
                "es" => Card("\uE7C5", "Barra de pestañas del terminal en una sola línea", "Incluso con muchas sesiones abiertas, las pestañas del terminal integrado permanecen en una sola línea. Los botones de flecha fijos de la derecha permiten navegar por las pestañas ocultas. El indicador de actividad ahora parpadea más despacio."),
                _ => Card("\uE7C5", "Single-row terminal tab bar", "Even with many open sessions, Integrated Terminal tabs remain in one row. Fixed arrow buttons on the right navigate through hidden tabs. The activity indication now blinks more slowly and calmly.")
            };
            var build17Fixed = LocalizationService.Language switch
            {
                "de" => Card("\uE8A7", "Neue Terminal-Tabs sofort sichtbar", "Neu geöffnete oder ausgewählte Terminal-Tabs werden automatisch vollständig in den sichtbaren Bereich der Tab-Leiste gescrollt."),
                "fr" => Card("\uE8A7", "Nouveaux onglets du terminal immédiatement visibles", "Les onglets du terminal nouvellement ouverts ou sélectionnés défilent automatiquement jusqu'à être entièrement visibles dans la barre d'onglets."),
                "es" => Card("\uE8A7", "Nuevas pestañas del terminal visibles de inmediato", "Las pestañas del terminal recién abiertas o seleccionadas se desplazan automáticamente hasta quedar completamente visibles en la barra."),
                _ => Card("\uE8A7", "New terminal tabs are immediately visible", "Newly opened or selected terminal tabs automatically scroll fully into view in the tab bar.")
            };
            Title = title;
            Heading.Text = title;
            Intro.Text = intro;
            NewHeading.Text = added;
            ChangedHeading.Text = changed;
            FixedHeading.Text = fixedHeading;
            CloseButton.Content = close;
            NewItems.ItemsSource = new[] { build15New }.Concat(newItems).ToList();
            ChangedItems.ItemsSource = new[] { build17Changed, build16Changed, build15Changed }.Concat(changedItems).ToList();
            FixedItems.ItemsSource = new[] { build17Fixed }.Concat(fixedItems).ToList();
#pragma warning restore CS0162
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
