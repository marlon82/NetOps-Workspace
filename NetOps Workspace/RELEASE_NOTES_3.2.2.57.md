# NetOps Workspace 3.2.2 Build 57

Diese Version fasst die wichtigsten Neuerungen und Korrekturen seit **NetOps Workspace 3.2.1 Build 9** zusammen.

## Highlights

- Neuer optionaler **NetOps Relay** für den sicheren Zugriff auf entfernte Netzwerke.
- Deutlich erweiterte **Topology Discovery** mit genauerer Geräte-, Link- und Porterkennung.
- Neues lesbares **Terminal-Logging** mit automatischen Ordnern und geschützter Behandlung von Zugangsdaten.
- Verbesserte integrierte Terminals, insbesondere für mehrseitige und umfangreiche Befehlsausgaben.
- Neuer Fortschrittsdialog für das Herunterladen von Dateien von mehreren Geräten.
- Vollständig integrierter **Configuration Generator** sowie übersichtlichere Werkzeugnavigation.

## NetOps Relay

NetOps Workspace kann Netzwerkoperationen jetzt über einen kompakten Linux-Dienst in einem entfernten Standort ausführen. Das Relay unterstützt:

- SSH-Terminal sowie SFTP/SCP über verschlüsselte TCP-Tunnel
- SNMP GET, SNMP WALK, Geräteabfragen und Topology Discovery
- Ping, Traceroute sowie TCP- und UDP-Prüfungen
- Port Monitor, Port Scanner und Subnet Scanner aus Sicht des entfernten Netzes
- Bereitstellung eines Softwareimages auf dem Relay und anschließende Verteilung an mehrere Geräte
- Fortschrittsübertragung, SHA-256-Prüfung, Speicherlimits und automatische Bereinigung temporärer Images

Die Verbindung verwendet HTTPS/WebSocket mit gegenseitiger TLS-Zertifikatsprüfung. Zusätzlich werden der Server-Fingerprint, zulässige Zielnetze und registrierte Client-Zertifikate geprüft. Das Relay stellt ausschließlich definierte Aktionen bereit und führt keine frei übermittelten Shell-Kommandos aus.

### Freischaltung und Routing

- Relay-Funktionen sind nach der Installation zunächst ausgeblendet.
- Die Funktion wird einmalig mit dem gemeinsamen Freischaltpasswort auf dem jeweiligen Windows-PC aktiviert.
- Die Aktivierung bleibt für alle Benutzer dieses Computers und über Programmupdates hinweg erhalten.
- Relay-Profile und Zertifikatspasswörter bleiben separat und benutzerbezogen verschlüsselt.
- Verbindungswege können global, pro Ordner oder pro Session als **Default**, **Direct** oder über ein bestimmtes Relay festgelegt werden.
- Die Vererbung folgt der Reihenfolge Session, nächster übergeordneter Ordner und globaler Standard.
- Für TCP-Verbindungen kann optional zuerst eine direkte Verbindung und anschließend das Relay versucht werden.

### Linux-Installation und Assistent

- Kompakter, eigenständiger Linux-x64-Installer ohne separat benötigte .NET-Laufzeit.
- Automatische Erkennung von Hostname, DNS-Namen und aktiven IP-Adressen für das Serverzertifikat.
- Automatische Erstellung von Server- und Client-Zertifikat, Konfiguration, Dienstkonto, Verzeichnissen und systemd-Dienst.
- Bestehende Konfigurationen und Zertifikate bleiben bei einem Update erhalten.
- Vollständige Deinstallation von Dienst, Benutzer und verwalteten Dateien über den mitgelieferten Uninstaller.
- Ein Einrichtungsassistent steht gezielt für Geräte vom Typ **Virtual ExtremeCloud IQ - Site Engine NMS-V** bereit.
- Der Assistent verwendet die vorhandenen Session- beziehungsweise SSH-Profil-Zugangsdaten, überträgt und prüft den Installer, installiert beziehungsweise aktualisiert das Relay, lädt das Client-PFX herunter, legt das Relay-Profil an und testet die mTLS-Verbindung.
- DNS-, Routing-, Timeout- und TCP-Verbindungsfehler werden mit Relay- und Zielinformationen verständlich angezeigt.

## Topology Discovery

- Verbesserte Zusammenführung von LLDP-, CDP-, SONMP- und SNMP-Daten.
- Doppelte oder dreifache Darstellungen desselben physischen Links wurden reduziert.
- Geräte mit identischem Namen, aber unterschiedlichen Chassis- beziehungsweise Port-MAC-Adressen können getrennt dargestellt werden; dies betrifft unter anderem Broadcom-Mehrportgeräte.
- Extreme-Gerätemodelle werden über `sysObjectID` genauer erkannt und auf einheitliche Modellnamen normalisiert.
- Bereits einer Session zugewiesene SNMP-Profile bleiben erhalten. Eine erfolgreiche Discovery mit `public` überschreibt kein vorhandenes SNMPv3-Profil mehr.
- Verbesserte Portzuordnung über IF-MIB-Aliase und korrekte Portnamen anstelle bloßer Interface-Indizes.
- Portbeschriftungen bleiben näher am zugehörigen Link-Endpunkt und überdecken Gerätenamen seltener.
- PoE-Symbole werden direkt auf dem jeweiligen Link positioniert.
- Die Minimap verwendet dieselbe gefilterte Gerätemenge wie die Haupttopologie.
- Gerätefilter zeigen zusätzlich die Anzahl der aktuell vorhandenen Geräte pro Typ.
- Statuszeilen, Link Details und weitere Anzeigen verwenden bereinigte Unicode-Zeichen ohne fehlerhafte Kodierungsfragmente.

### Darstellung und Bedienung

- **Automatic Device Grouping** ersetzt die frühere Branch-Bezeichnung.
- Gerätegruppen können wahlweise in der aktuellen Topologie oder in einem eigenen Fenster geöffnet werden.
- Die Topology-Einstellungen wurden kompakter angeordnet und werden nach dem Schließen sofort in einer bereits geöffneten Topologie übernommen.
- Beim Hinzufügen entdeckter Geräte kann ein vorhandener NetOps-Ordner aus einer Liste gewählt oder direkt ein neuer Ordner angelegt werden.
- Beim Speichern einer Topologie wird das Verzeichnis der konfigurierten Standardtopologie vorgeschlagen.
- Link Details stellen BN Home- und Remote-NNI-Instanzen kompakter mit ihrem jeweiligen Status dar.
- Geräte- und Linkpositionen, Portlabels und automatische Layouts wurden für große Topologien stabilisiert.

## Device Details und Front Panel

- Erweiterte SNMP-Abfragen liefern vollständigere Port-, Status- und Nachbardaten.
- Stacks und Geräte mit mehreren Units erhalten je Unit eigene Front-Panel-Zeilen; gerade und ungerade Ports werden passend angeordnet.
- Ports wie `A1`, `A2` und herstellerspezifische Bezeichnungen werden in Front Panel, Porttabelle und Topologie berücksichtigt.
- Der Bereich **Profiles and Access** wurde verkleinert, damit Front Panel, Porttabelle und Nachbarn mehr Platz erhalten.
- Die Zuordnung zu vorhandenen Sessions berücksichtigt die tatsächlich gespeicherte Session und ihr SNMP-Profil, ohne unsichere Namensannahmen.

## Integriertes Terminal

- Optionales automatisches Terminal-Logging pro Session als normale UTF-8-Textdatei.
- ANSI-/Terminal-Steuerzeichen werden aus den Logs entfernt, sodass Befehle und Ausgaben direkt lesbar sind.
- Übertragene Tastatureingaben werden nicht protokolliert; Passwörter und andere eingegebene Geheimnisse gelangen dadurch nicht in die Logdatei.
- Erkennbare Zugangsdaten in empfangenen Ausgaben werden zusätzlich maskiert.
- Logverzeichnis und Dateinamensmuster sind im Reiter **Terminal** konfigurierbar.
- Standardmuster: `{Date:yy}\{Date:MM}\{Date:dd}\{SessionName}_{IP}_{Time:HH-mm-ss}.log`
- Unterordner werden aus dem Muster automatisch angelegt.
- Das Menü **Output & log** bündelt Aufzeichnung, Ausgabeaktionen und das Öffnen des aktuellen Logordners im Explorer.
- Verbesserte Ein-/Ausgabelatenz und geordnete Verarbeitung schneller Tastatureingaben.
- Pager-Prompts werden aus der sichtbaren Ausgabe entfernt, Seiten bleiben im Scrollback erhalten und die Cursorposition folgt der Ausgabe.
- Pro sichtbarem Pager-Prompt wird genau eine Enter- oder Leertasten-Fortsetzung verarbeitet. Zusätzliche Eingaben werden nicht mehr am abschließenden Geräte-Prompt ausgeführt.
- Multi-command deaktiviert sich automatisch, sobald keine aktive Session mehr ausgewählt ist oder der Dialog ohne Auswahl geschlossen wird.

## Datei-Downloads und Transfers

- Neuer Fortschrittsdialog für **Download files from selected devices**.
- Alle ausgewählten Geräte werden mit individuellem Fortschritt und Status angezeigt.
- Die vollständige Aktionsfolge ist bereits vor Beginn sichtbar, einschließlich Vorbereitung, Verbindung, Erzeugung gerätespezifischer Dateien, Download, Prüfung und Abschluss.
- Fertige, laufende, wartende und fehlgeschlagene Schritte werden getrennt dargestellt.
- Die Download-Aktion für Sessiontabellen befindet sich direkt am zugehörigen Tabellenbereich.

## Configuration Generator

- ConfigGen ist als eigenes NetOps-Werkzeug mit vollständiger Oberfläche integriert.
- Command Template, mehrere Variable-Data-Spalten, Vorschau und Ausgabeoptionen stehen in einem gemeinsamen Fenster bereit.
- Import und Export von Templates, CSV-Daten und generierter Ausgabe.
- Jede Variable-Data-Spalte besitzt eine eigene Aktion, um kommaseparierte Werte in einzelne Zeilen umzuwandeln.
- Verbesserte Abstände sowie vollständige Unterstützung für Dark und Light Mode.

## Weitere Werkzeuge und Benutzeroberfläche

- Das Tools-Menü ist in die Bereiche **Monitoring**, **Discovery & Analysis**, **Access & Transfer** sowie Support gegliedert.
- Menüeinträge und Werkzeugfenster verwenden passende eigene Symbole; eigenständige Fenster zeigen diese auch in der Windows-Taskleiste.
- Im Ping Monitor ergänzt eine vorhandene IPv4-Adresse bei der Neueingabe automatisch die ersten drei Oktette.
- Relay-, Import-, Topology- und weitere Einstellungsseiten wurden in Dark und Light Mode angeglichen.
- Eingabefelder, Kombinationsfelder, Überschriften, Abstände und Aktionsbereiche verwenden konsistentere Größen und Farben.
- Relay- und Assistententexte stehen in Englisch, Deutsch, Französisch und Spanisch zur Verfügung.
- Einstellungsfenster werden normal und nicht mehr dauerhaft im Vordergrund geöffnet.

## Wichtige Korrekturen

- Genauere Extreme-Modellerkennung und Zusammenführung gleichwertiger Modellbezeichnungen.
- Schutz manuell zugewiesener SNMPv3-Profile bei Discovery und Synchronisierung.
- Korrekturen für doppelte Links, zusammengeführte Fremdgeräte, falsche Portnamen und kollidierende Labels.
- Korrekte Anzeige von Link-, Discovery- und Statusinformationen ohne fehlerhafte Sonderzeichen.
- Stabilere Terminaldarstellung bei reinen LF-Zeilenenden, VT-Cursorsteuerung und mehrseitigen Ausgaben.
- Verbesserte Relay-Fehlerdiagnose für DNS-Auflösung, fehlende Route, abgelehnte Verbindung, Timeout und Richtlinienverletzungen.
- Vereinheitlichte Größen, Farben und Typografie in Relay- und Topology-Einstellungen.

## Hinweise zum Update

- Bestehende NetOps-Sessions, Profile und Einstellungen können weiterverwendet werden.
- Relay ist optional und bleibt auf noch nicht aktivierten Computern vollständig ausgeblendet.
- Eine bereits gespeicherte Relay-Aktivierung bleibt erhalten, solange dasselbe Distributionspasswort verwendet wird.
- Updates des Linux-Relays erhalten standardmäßig Konfiguration und Zertifikate.
- Die frameworkabhängige Windows-Ausgabe benötigt die **.NET 10 Desktop Runtime für Windows x64**. Die Self-contained-Ausgabe enthält die benötigte Laufzeit.

## Qualitätssicherung

Der aktuelle Stand wurde als Release-Build ohne Compilerwarnungen erstellt. Die automatisierte Regression umfasst **175 Prüfungen** für Terminal, Relay, Zertifikate, Routing, SNMP, Discovery, Topologie, Logging, Installer, Übersetzungen und zentrale UI-Abläufe.
