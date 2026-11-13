using ACLISessionManager.Wpf.Services;
using System;
using System.Threading.Tasks;
using System.Windows;

namespace ACLISessionManager.Wpf
{
    internal static class AcliSetupCoordinator
    {
        public static async Task<bool> EnsureInstalledAsync(Window owner)
        {
            if (AcliInstallationService.IsValidFolder(AcliInstallationService.FindFolder())) return true;
            if (EmbeddedAcliRuntimeService.HasEmbeddedRuntime)
            {
                var progress = new MigrationProgressWindow(
                    L("Preparing ACLI Terminal", "ACLI Terminal wird vorbereitet", "Préparation d’ACLI Terminal", "Preparando ACLI Terminal"),
                    L("Preparing the integrated runtime", "Integrierte Laufzeit wird vorbereitet", "Préparation de l’environnement intégré", "Preparando el entorno integrado"),
                    L("This is only required once. No separate ACLI installation or administrator rights are needed.", "Dies ist nur einmal erforderlich. Eine separate ACLI-Installation oder Administratorrechte werden nicht benötigt.", "Cette opération n’est requise qu’une seule fois. Aucune installation ACLI distincte ni droits administrateur ne sont nécessaires.", "Esto solo es necesario una vez. No se requiere una instalación de ACLI independiente ni permisos de administrador."));
                if (owner != null && owner.IsVisible) progress.Owner = owner;
                progress.Show(); progress.Activate(); progress.Focus();
                try
                {
                    var reporter = new Progress<string>(progress.UpdateStatus);
                    var folder = await EmbeddedAcliRuntimeService.EnsureReadyAsync(reporter);
                    progress.CloseWhenComplete();
                    if (AcliInstallationService.IsValidFolder(folder)) return true;
                }
                catch (Exception ex)
                {
                    progress.CloseWhenComplete();
                    ModernMessageWindow.ShowMessage(owner,
                        L("ACLI runtime failed", "ACLI-Laufzeit konnte nicht vorbereitet werden", "Échec de l’environnement ACLI", "Error del entorno ACLI"), ex.Message, ModernMessageKind.Error);
                    return false;
                }
            }
            if (!ModernMessageWindow.Confirm(owner, L("ACLI Terminal required", "ACLI Terminal erforderlich", "ACLI Terminal requis", "Se requiere ACLI Terminal"), L("ACLI Terminal was not found. Download and install the current official release from lgastevens/ACLI-terminal now?", "ACLI Terminal wurde nicht gefunden. Soll die aktuelle offizielle Version von lgastevens/ACLI-terminal jetzt heruntergeladen und installiert werden?", "ACLI Terminal est introuvable. Télécharger et installer maintenant la version officielle actuelle de lgastevens/ACLI-terminal ?", "No se encontró ACLI Terminal. ¿Descargar e instalar ahora la versión oficial actual de lgastevens/ACLI-terminal?"), L("Download and install", "Herunterladen und installieren", "Télécharger et installer", "Descargar e instalar"), ModernMessageKind.Warning)) return false;
            return await InstallAsync(owner);
        }

        public static async Task<bool> InstallAsync(Window owner)
        {
            var progress = new MigrationProgressWindow(L("Install ACLI Terminal", "ACLI Terminal installieren", "Installer ACLI Terminal", "Instalar ACLI Terminal"), L("Downloading ACLI Terminal", "ACLI Terminal wird heruntergeladen", "Téléchargement d’ACLI Terminal", "Descargando ACLI Terminal"), L("The official Windows installer is downloaded from lgastevens/ACLI-terminal on GitHub.", "Der offizielle Windows-Installer wird von lgastevens/ACLI-terminal auf GitHub heruntergeladen.", "Le programme d’installation Windows officiel est téléchargé depuis lgastevens/ACLI-terminal sur GitHub.", "El instalador oficial de Windows se descarga desde lgastevens/ACLI-terminal en GitHub."));
            if (owner != null && owner.IsVisible) progress.Owner = owner;
            progress.Show(); progress.Activate(); progress.Focus();
            try
            {
                var reporter = new Progress<string>(progress.UpdateStatus);
                var installer = await AcliInstallationService.DownloadInstallerAsync(reporter);
                progress.UpdateStatus(L("Starting the ACLI installer…", "ACLI-Installer wird gestartet…", "Démarrage du programme d’installation ACLI…", "Iniciando el instalador de ACLI…"));
                await AcliInstallationService.RunInstallerAsync(installer);
                progress.CloseWhenComplete();
                ModernMessageWindow.ShowMessage(owner, L("ACLI Terminal installed", "ACLI Terminal installiert", "ACLI Terminal installé", "ACLI Terminal instalado"), L("ACLI Terminal was installed successfully and is ready to use.", "ACLI Terminal wurde erfolgreich installiert und kann verwendet werden.", "ACLI Terminal a été installé avec succès et est prêt à être utilisé.", "ACLI Terminal se instaló correctamente y está listo para usar."));
                return true;
            }
            catch (Exception ex)
            {
                progress.CloseWhenComplete();
                ModernMessageWindow.ShowMessage(owner, L("ACLI installation failed", "ACLI-Installation fehlgeschlagen", "Échec de l’installation ACLI", "Error en la instalación de ACLI"), ex.Message, ModernMessageKind.Error);
                return false;
            }
        }
        private static string L(string en, string de, string fr, string es) => LocalizationService.Language switch { "de" => de, "fr" => fr, "es" => es, _ => en };
    }
}
