using ACLISessionManager.Wpf.Services;
using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Data;

namespace ACLISessionManager.Wpf
{
    public partial class AcliIniEditorWindow : Window
    {
        private readonly AcliIniDocument document;
        private readonly ICollectionView view;

        public AcliIniEditorWindow()
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            try
            {
                document = AcliIniService.Load();
                PathText.Text = document.SourcePath;
                OptionsGrid.ItemsSource = document.Options;
                view = CollectionViewSource.GetDefaultView(document.Options);
                view.Filter = Filter;
                UpdateCount();
                if (document.AddedOptionCount > 0)
                {
                    NewOptionsPanel.Visibility = Visibility.Visible;
                    NewOptionsText.Text = LocalizationService.Format("AcliIniOptionsAdded", document.AddedOptionCount);
                }
            }
            catch (Exception ex)
            {
                Loaded += (_, __) => { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("ACLI configuration"), ex.Message, ModernMessageKind.Error); Close(); };
            }
        }

        private bool Filter(object value)
        {
            var option = value as AcliIniOption; var query = SearchBox.Text?.Trim();
            return option != null && (string.IsNullOrWhiteSpace(query) || (option.Key ?? "").IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0 || (option.Description ?? "").IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
        }
        private void Search_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e) { view?.Refresh(); UpdateCount(); }
        private void UpdateCount() { if (CountText != null) CountText.Text = (view?.Cast<object>().Count() ?? 0) + " / " + (document?.Options.Count ?? 0); }
        private void Save_Click(object sender, RoutedEventArgs e)
        {
            try { OptionsGrid.CommitEdit(); AcliIniService.Save(document); DialogResult = true; }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, LocalizationService.Text("ACLI configuration"), LocalizationService.Format("AcliIniSaveFailed", ex.Message), ModernMessageKind.Error); }
        }
        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}
