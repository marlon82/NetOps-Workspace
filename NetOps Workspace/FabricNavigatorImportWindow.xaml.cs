using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ACLISessionManager.Wpf
{
    public partial class FabricNavigatorImportWindow : Window
    {
        private CancellationTokenSource cancellation;
        public FabricNavigatorImportWindow() { InitializeComponent(); ThemeWindowManager.Prepare(this); GitHubHintText.Text = GitHubText(); ReloadProfiles(); }
        private void ReloadProfiles(string server = null, string path = null) { var profiles = FabricNavigatorProfileRepository.Load(); Profiles.ItemsSource = profiles; Profiles.SelectedItem = profiles.FirstOrDefault(profile => string.Equals(profile.Server, server, StringComparison.OrdinalIgnoreCase) && string.Equals(profile.Path ?? "", path ?? "", StringComparison.OrdinalIgnoreCase)) ?? profiles.FirstOrDefault(); }
        private void EditProfile_Click(object sender, RoutedEventArgs e) { if (Profiles.SelectedItem is not FabricNavigatorProfile selected || !ProfileSelectionEditor.EditFabricNavigator(this, selected)) return; ReloadProfiles(selected.Server, selected.Path); }
        private void Profiles_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Profiles.SelectedItem is not FabricNavigatorProfile profile || Server == null) return;
            Server.Text = profile.Server; Token.Password = profile.Token; Folder.Text = profile.Path; AllowUntrusted.IsChecked = profile.AllowUntrustedCertificate;
        }
        private async void Import_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(Server.Text) || string.IsNullOrWhiteSpace(Token.Password) || string.IsNullOrWhiteSpace(Folder.Text)) { Status.Text = RequiredText(); return; }
            var profile = new FabricNavigatorProfile { Server = Server.Text.Trim(), Token = Token.Password, Path = Folder.Text.Trim(), AllowUntrustedCertificate = AllowUntrusted.IsChecked == true, LastSyncUtc=(Profiles.SelectedItem as FabricNavigatorProfile)?.LastSyncUtc };
            cancellation = new CancellationTokenSource(); ImportButton.IsEnabled = false; ImportProgress.Visibility = Visibility.Visible; Cursor = Cursors.Wait;
            try
            {
                var result = await FabricNavigatorImportService.ImportAsync(profile, new Progress<string>(message => Status.Text = message), cancellation.Token);
                profile.LastSyncUtc=DateTime.UtcNow;if (SaveProfile.IsChecked == true) { var profiles = FabricNavigatorProfileRepository.Load(); profiles.RemoveAll(item => string.Equals(item.Server, profile.Server, StringComparison.OrdinalIgnoreCase) && string.Equals(item.Path, profile.Path, StringComparison.OrdinalIgnoreCase)); profiles.Add(profile); FabricNavigatorProfileRepository.Save(profiles); }
                Status.Text = ResultText(result.Imported, result.Skipped); DialogResult = true;
            }
            catch (OperationCanceledException) { Status.Text = CancelledText(); }
            catch (Exception ex) { Status.Text = FailureText(ex.Message); ModernMessageWindow.ShowMessage(this, LocalizationService.Text("Import FabricNavigator"), ex.Message, ModernMessageKind.Error); }
            finally { cancellation?.Dispose(); cancellation = null; ImportButton.IsEnabled = true; ImportProgress.Visibility = Visibility.Collapsed; Cursor = Cursors.Arrow; }
        }
        private void Cancel_Click(object sender, RoutedEventArgs e) { if (cancellation != null) { Status.Text = LocalizationService.Text("Cancelling…"); cancellation.Cancel(); } else Close(); }
        private void GitHub_Click(object sender, MouseButtonEventArgs e) { Process.Start(new ProcessStartInfo("https://github.com/marlon82/FabricNavigator") { UseShellExecute = true }); e.Handled = true; }
        private static string GitHubText() => LocalizationService.Language == "de" ? "FabricNavigator auf GitHub öffnen" : LocalizationService.Language == "fr" ? "Ouvrir FabricNavigator sur GitHub" : LocalizationService.Language == "es" ? "Abrir FabricNavigator en GitHub" : "Open FabricNavigator on GitHub";
        private static string RequiredText() => LocalizationService.Language == "de" ? "Server, API-Token und Importordner sind erforderlich." : LocalizationService.Language == "fr" ? "Le serveur, le jeton API et le dossier d’importation sont requis." : LocalizationService.Language == "es" ? "Se requieren el servidor, el token de API y la carpeta de importación." : "Server, API token and import folder are required.";
        private static string CancelledText() => LocalizationService.Language == "de" ? "Der FabricNavigator-Import wurde abgebrochen." : LocalizationService.Language == "fr" ? "L’importation FabricNavigator a été annulée." : LocalizationService.Language == "es" ? "La importación de FabricNavigator fue cancelada." : "FabricNavigator import was cancelled.";
        private static string ResultText(int imported, int skipped) => string.Format(LocalizationService.Language == "de" ? "Import abgeschlossen: {0} Sessions importiert, {1} übersprungen." : LocalizationService.Language == "fr" ? "Importation terminée : {0} sessions importées, {1} ignorées." : LocalizationService.Language == "es" ? "Importación completada: {0} sesiones importadas, {1} omitidas." : "Import completed: {0} sessions imported, {1} skipped.", imported, skipped);
        private static string FailureText(string error) => (LocalizationService.Language == "de" ? "Import fehlgeschlagen: " : LocalizationService.Language == "fr" ? "Échec de l’importation : " : LocalizationService.Language == "es" ? "Error de importación: " : "Import failed: ") + error;
    }
}
