using ACLISessionManager.Wpf.Services;
using Microsoft.Win32;
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ACLISessionManager.Wpf
{
    public partial class ReportFeedbackWindow : Window
    {
        private readonly ObservableCollection<string> attachments = new();
        private readonly ObservableCollection<WindowChoice> screenshotWindows = new();
        private string screenshotFile;

        private sealed class WindowChoice
        {
            public Window Window { get; init; }
            public string DisplayName { get; init; }
        }

        public ReportFeedbackWindow()
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            AttachmentList.ItemsSource = attachments;
            ScreenshotWindowBox.ItemsSource = screenshotWindows;
            KindBox.Items.Add(T("Bug / problem", "Fehler / Problem", "Bug / problème", "Error / problema"));
            KindBox.Items.Add(T("Feature request", "Funktionswunsch", "Demande de fonctionnalité", "Solicitud de función"));
            KindBox.SelectedIndex = 0;
            ApplyLanguage();
            Loaded += (_, _) => RefreshScreenshotWindows();
        }

        private void AddFiles_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Multiselect = true, Title = T("Select attachments", "Anhänge auswählen", "Sélectionner des pièces jointes", "Seleccionar archivos adjuntos"), Filter = "All files (*.*)|*.*" };
            if (dialog.ShowDialog(this) != true) return;
            foreach (var file in dialog.FileNames.Where(File.Exists)) if (!attachments.Contains(file, StringComparer.OrdinalIgnoreCase)) attachments.Add(file);
        }

        private void RemoveFile_Click(object sender, RoutedEventArgs e)
        {
            foreach (var file in AttachmentList.SelectedItems.Cast<string>().ToList())
            {
                attachments.Remove(file);
                if (string.Equals(file, screenshotFile, StringComparison.OrdinalIgnoreCase)) ClearScreenshot(false);
            }
        }

        private void RefreshWindows_Click(object sender, RoutedEventArgs e) => RefreshScreenshotWindows();

        private void RefreshScreenshotWindows()
        {
            var selectedWindow = (ScreenshotWindowBox.SelectedItem as WindowChoice)?.Window;
            screenshotWindows.Clear();
            foreach (Window window in Application.Current.Windows)
            {
                if (ReferenceEquals(window, this) || !window.IsLoaded || window.Visibility != Visibility.Visible) continue;
                var title = string.IsNullOrWhiteSpace(window.Title) ? window.GetType().Name : window.Title.Trim();
                screenshotWindows.Add(new WindowChoice { Window = window, DisplayName = title + "  ·  " + window.GetType().Name });
            }
            ScreenshotWindowBox.SelectedItem = screenshotWindows.FirstOrDefault(item => ReferenceEquals(item.Window, selectedWindow))
                ?? screenshotWindows.FirstOrDefault(item => ReferenceEquals(item.Window, Owner))
                ?? screenshotWindows.FirstOrDefault();
            CaptureScreenshotButton.IsEnabled = screenshotWindows.Count > 0;
        }

        private void CaptureScreenshot_Click(object sender, RoutedEventArgs e)
        {
            if (ScreenshotWindowBox.SelectedItem is not WindowChoice choice || choice.Window == null) return;
            try
            {
                var window = choice.Window;
                window.UpdateLayout();
                var dpi = VisualTreeHelper.GetDpi(window);
                var width = Math.Max(1, (int)Math.Ceiling(window.ActualWidth * dpi.DpiScaleX));
                var height = Math.Max(1, (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY));
                var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                bitmap.Render(window);
                bitmap.Freeze();

                var folder = Path.Combine(Path.GetTempPath(), "NetOps Workspace", "Issue Screenshots");
                Directory.CreateDirectory(folder);
                var safeTitle = string.Concat((window.Title ?? window.GetType().Name).Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
                if (safeTitle.Length > 48) safeTitle = safeTitle.Substring(0, 48);
                var file = Path.Combine(folder, $"{DateTime.Now:yyyyMMdd-HHmmss}-{safeTitle}.png");
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = File.Create(file)) encoder.Save(stream);

                ClearScreenshot(false);
                screenshotFile = file;
                attachments.Add(file);
                ScreenshotPreview.Source = bitmap;
                ScreenshotPreviewCaption.Text = choice.DisplayName;
                ScreenshotPreviewBorder.Visibility = Visibility.Visible;
                RemoveScreenshotButton.IsEnabled = true;
                StatusText.Text = T("Screenshot added.", "Screenshot hinzugefügt.", "Capture d’écran ajoutée.", "Captura de pantalla añadida.");
            }
            catch (Exception exception)
            {
                ModernMessageWindow.ShowMessage(this, T("Screenshot failed", "Screenshot fehlgeschlagen", "Échec de la capture", "Error de captura"), exception.Message, ModernMessageKind.Error);
            }
        }

        private void RemoveScreenshot_Click(object sender, RoutedEventArgs e) => ClearScreenshot(true);

        private void ClearScreenshot(bool deleteFile)
        {
            var previous = screenshotFile;
            if (!string.IsNullOrWhiteSpace(previous)) attachments.Remove(previous);
            screenshotFile = null;
            ScreenshotPreview.Source = null;
            ScreenshotPreviewCaption.Text = "";
            ScreenshotPreviewBorder.Visibility = Visibility.Collapsed;
            RemoveScreenshotButton.IsEnabled = false;
            if (deleteFile && !string.IsNullOrWhiteSpace(previous))
            {
                try { if (File.Exists(previous)) File.Delete(previous); } catch { }
            }
        }

        private async void Submit_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(TitleBox.Text) || string.IsNullOrWhiteSpace(DescriptionBox.Text))
            {
                ModernMessageWindow.ShowMessage(this, T("Incomplete report", "Unvollständige Meldung", "Rapport incomplet", "Informe incompleto"), T("Enter a title and description.", "Bitte Titel und Beschreibung eingeben.", "Saisissez un titre et une description.", "Introduzca un título y una descripción."), ModernMessageKind.Warning); return;
            }
            SetBusy(true);
            try
            {
                var progress = new Progress<string>(value => StatusText.Text = value);
                var result = await GitHubReportService.SubmitAsync(new GitHubReportRequest
                {
                    Kind = KindBox.SelectedIndex == 1 ? "Feature" : "Bug", Title = TitleBox.Text, Description = DescriptionBox.Text,
                    Steps = StepsBox.Text, Expected = ExpectedBox.Text,
                    IncludeSystemInformation = SystemInfoBox.IsChecked == true, IncludeApplicationLogs = LogsBox.IsChecked == true, Attachments = attachments.ToList()
                }, progress);
                Open(result.Url);
                var attachmentNote = result.FilesRequiringBrowserUpload.Count > 0
                    ? F(" Attach the {0} prepared file(s) before submitting.", " Bitte vor dem Absenden noch {0} vorbereitete Datei(en) anhängen.", " Joignez les {0} fichier(s) préparé(s) avant l'envoi.", " Adjunte los {0} archivo(s) preparado(s) antes de enviarlo.", result.FilesRequiringBrowserUpload.Count)
                    : "";
                ModernMessageWindow.ShowMessage(this,
                    T("Continue in GitHub", "In GitHub fortfahren", "Continuer dans GitHub", "Continuar en GitHub"),
                    T("GitHub has opened in your browser. Sign in with your own GitHub account, review the prepared issue, and submit it.",
                      "GitHub wurde im Browser geöffnet. Melden Sie sich mit Ihrem eigenen GitHub-Konto an, prüfen Sie das vorbereitete Issue und senden Sie es ab.",
                      "GitHub s'est ouvert dans votre navigateur. Connectez-vous avec votre propre compte GitHub, vérifiez le rapport préparé et envoyez-le.",
                      "GitHub se ha abierto en el navegador. Inicie sesión con su propia cuenta, revise el informe preparado y envíelo.") + attachmentNote,
                    ModernMessageKind.Information);
                DialogResult = true;
            }
            catch (Exception exception)
            {
                ModernMessageWindow.ShowMessage(this, T("Report could not be sent", "Meldung konnte nicht gesendet werden", "Le rapport n’a pas pu être envoyé", "No se pudo enviar el informe"), exception.Message, ModernMessageKind.Error);
            }
            finally { SetBusy(false); }
        }

        private void OpenGitHub_Click(object sender, RoutedEventArgs e) => Open(GitHubReportService.RepositoryUrl + "/issues/new/choose");
        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
        private static void Open(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }
        private void SetBusy(bool busy) { SubmitButton.IsEnabled = !busy; CancelButton.IsEnabled = !busy; AddFilesButton.IsEnabled = !busy; RemoveFileButton.IsEnabled = !busy; RefreshWindowsButton.IsEnabled = !busy; ScreenshotWindowBox.IsEnabled = !busy; CaptureScreenshotButton.IsEnabled = !busy && screenshotWindows.Count > 0; RemoveScreenshotButton.IsEnabled = !busy && !string.IsNullOrWhiteSpace(screenshotFile); if (busy) StatusText.Text = T("Preparing report...", "Meldung wird vorbereitet…", "Préparation du rapport…", "Preparando informe…"); }

        private void ApplyLanguage()
        {
            Title = HeadingText.Text = T("Report an issue or request", "Fehler oder Wunsch melden", "Signaler un problème ou une demande", "Informar de un error o solicitud");
            IntroText.Text = T("Prepare the report, then sign in to GitHub with your own account to submit it.", "Meldung vorbereiten und anschließend mit dem eigenen Konto bei GitHub anmelden und absenden.", "Préparez le rapport, puis connectez-vous à GitHub avec votre propre compte pour l'envoyer.", "Prepare el informe y luego inicie sesión en GitHub con su propia cuenta para enviarlo.");
            TypeLabel.Text = T("TYPE", "TYP", "TYPE", "TIPO"); TitleLabel.Text = T("TITLE", "TITEL", "TITRE", "TÍTULO"); DescriptionLabel.Text = T("DESCRIPTION", "BESCHREIBUNG", "DESCRIPTION", "DESCRIPCIÓN");
            StepsLabel.Text = T("STEPS TO REPRODUCE (OPTIONAL)", "SCHRITTE ZUM REPRODUZIEREN (OPTIONAL)", "ÉTAPES POUR REPRODUIRE (FACULTATIF)", "PASOS PARA REPRODUCIR (OPCIONAL)");
            ExpectedLabel.Text = T("EXPECTED BEHAVIOR (OPTIONAL)", "ERWARTETES VERHALTEN (OPTIONAL)", "COMPORTEMENT ATTENDU (FACULTATIF)", "COMPORTAMIENTO ESPERADO (OPCIONAL)");
            AttachmentsLabel.Text = T("ATTACHMENTS", "ANHÄNGE", "PIÈCES JOINTES", "ARCHIVOS ADJUNTOS"); AddFilesText.Text = T("Add files", "Dateien hinzufügen", "Ajouter des fichiers", "Añadir archivos"); RemoveFileText.Text = T("Remove", "Entfernen", "Supprimer", "Eliminar");
            ScreenshotLabel.Text = T("WINDOW SCREENSHOT", "FENSTER-SCREENSHOT", "CAPTURE DE FENÊTRE", "CAPTURA DE VENTANA");
            CaptureScreenshotText.Text = T("Capture", "Aufnehmen", "Capturer", "Capturar");
            RemoveScreenshotText.Text = T("Remove screenshot", "Screenshot entfernen", "Supprimer la capture", "Eliminar captura");
            AttachmentHint.Text = T("Text and log files are included in the draft. Other files can be attached in GitHub before submission.", "Text- und Logdateien werden in den Entwurf aufgenommen. Andere Dateien können vor dem Absenden in GitHub angehängt werden.", "Les fichiers texte et journaux sont inclus dans le brouillon. Les autres fichiers peuvent être joints dans GitHub avant l'envoi.", "Los archivos de texto y registro se incluyen en el borrador. Otros archivos pueden adjuntarse en GitHub antes de enviarlo.");
            SystemInfoBox.Content = T("Include application and system information", "Anwendungs- und Systeminformationen hinzufügen", "Inclure les informations de l’application et du système", "Incluir información de la aplicación y del sistema"); LogsBox.Content = T("Include application logs", "Anwendungsprotokolle hinzufügen", "Inclure les journaux de l’application", "Incluir registros de la aplicación");
            PrivacyHint.Text = T("Review attachments and logs before sending. They may contain host names, IP addresses or other network information.", "Anhänge und Logs vor dem Senden prüfen. Sie können Hostnamen, IP-Adressen oder andere Netzwerkinformationen enthalten.", "Vérifiez les pièces jointes et les journaux avant l’envoi. Ils peuvent contenir des noms d’hôte, des adresses IP ou d’autres informations réseau.", "Revise los archivos y registros antes de enviarlos. Pueden contener nombres de host, direcciones IP u otra información de red.");
            OpenGitHubText.Text = T("Open GitHub", "GitHub öffnen", "Ouvrir GitHub", "Abrir GitHub"); CancelText.Text = T("Cancel", "Abbrechen", "Annuler", "Cancelar"); SubmitText.Text = T("Continue in GitHub", "In GitHub fortfahren", "Continuer dans GitHub", "Continuar en GitHub");
        }

        private static string T(string en, string de, string fr, string es) => LocalizationService.Language == "de" ? de : LocalizationService.Language == "fr" ? fr : LocalizationService.Language == "es" ? es : en;
        private static string F(string en, string de, string fr, string es, params object[] values) => string.Format(T(en, de, fr, es), values);
    }
}
