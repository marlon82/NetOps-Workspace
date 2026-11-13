using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace SnmpMibBrowser;

public partial class SettingsWindow : Window
{
    private readonly ObservableCollection<SnmpProfile> _profiles;
    private readonly string _language;
    public UserSettings ResultSettings { get; }

    public SettingsWindow(UserSettings settings, string language)
    {
        InitializeComponent(); WindowHostIntegration.Prepare(this); _language = language;
        ResultSettings = new UserSettings { Language=settings.Language, Dark=settings.Dark, MibFolder=settings.MibFolder, SelectedProfile=settings.SelectedProfile, IncludePrereleases=settings.IncludePrereleases,
            Profiles=settings.Profiles.Select(Clone).ToList() };
        _profiles = new(ResultSettings.Profiles); ProfilesList.ItemsSource = _profiles; MibFolderBox.Text = settings.MibFolder;
        Localize(); if (_profiles.Count > 0) ProfilesList.SelectedIndex = 0;
    }

    private static SnmpProfile Clone(SnmpProfile p) => new() { Name=p.Name, Port=p.Port, Timeout=p.Timeout, Version=p.Version, Community=p.Community, User=p.User, AuthType=p.AuthType, AuthPassword=p.AuthPassword, PrivacyType=p.PrivacyType, PrivacyPassword=p.PrivacyPassword, Context=p.Context };
    private static string Selected(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Keine";
    private static void Select(ComboBox box, string value) { foreach (ComboBoxItem i in box.Items) if (i.Content?.ToString() == value) { box.SelectedItem=i; return; } box.SelectedIndex=0; }

    private void ProfilesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProfilesList.SelectedItem is not SnmpProfile p) return;
        NameBox.Text=p.Name; PortSettingsBox.Text=p.Port.ToString(); TimeoutSettingsBox.Text=(p.Timeout is >=100 and <=120000?p.Timeout:3000).ToString(); Select(VersionSettingsBox,p.Version); CommunitySettingsBox.Text=p.Community; UserSettingsBox.Text=p.User; ContextSettingsBox.Text=p.Context; Select(AuthSettingsBox,p.AuthType); AuthPassBox.Password=p.AuthPassword; Select(PrivacySettingsBox,p.PrivacyType); PrivacyPassBox.Password=p.PrivacyPassword;
    }
    private void VersionSettingsBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsInitialized || CommunitySettingsLabel == null) return;
        var isV3 = Selected(VersionSettingsBox) == "v3";
        CommunitySettingsLabel.Visibility = CommunitySettingsBox.Visibility = isV3 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var control in new UIElement[] { UserSettingsLabel, UserSettingsBox, ContextSettingsLabel, ContextSettingsBox, AuthSettingsLabel, AuthSettingsBox, AuthPassLabel, AuthPassBox, PrivacySettingsLabel, PrivacySettingsBox, PrivacyPassLabel, PrivacyPassBox })
            control.Visibility = isV3 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void New_Click(object sender, RoutedEventArgs e) { ProfilesList.SelectedItem=null; NameBox.Text=""; PortSettingsBox.Text="161"; TimeoutSettingsBox.Text="3000"; VersionSettingsBox.SelectedIndex=1; CommunitySettingsBox.Text="public"; UserSettingsBox.Text=""; ContextSettingsBox.Text=""; AuthSettingsBox.SelectedIndex=0; AuthPassBox.Password=""; PrivacySettingsBox.SelectedIndex=0; PrivacyPassBox.Password=""; NameBox.Focus(); }
    private void SaveProfile_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text) || !int.TryParse(PortSettingsBox.Text,out var port) || port is < 1 or > 65535 || !int.TryParse(TimeoutSettingsBox.Text,out var timeout) || timeout is < 100 or > 120000) { MibMessageWindow.ShowError(this,_language=="de"?"Ungültige Profileinstellungen":"Invalid profile settings",_language=="de"?"Name, ein gültiger SNMP-Port und ein Timeout zwischen 100 und 120000 ms sind erforderlich.":"Name, a valid SNMP port, and a timeout between 100 and 120000 ms are required.",_language=="de"?"Bitte Eingaben prüfen":"Please review the input",_language=="de"?"Schließen":"Close"); return; }
        var p=ProfilesList.SelectedItem as SnmpProfile ?? new SnmpProfile();
        p.Name=NameBox.Text.Trim();p.Port=port;p.Timeout=timeout;p.Version=Selected(VersionSettingsBox);p.Community=CommunitySettingsBox.Text;p.User=UserSettingsBox.Text;p.Context=ContextSettingsBox.Text;p.AuthType=Selected(AuthSettingsBox);p.AuthPassword=AuthPassBox.Password;p.PrivacyType=Selected(PrivacySettingsBox);p.PrivacyPassword=PrivacyPassBox.Password;
        if (!_profiles.Contains(p)) _profiles.Add(p); ProfilesList.Items.Refresh(); ProfilesList.SelectedItem=p;
    }
    private void Delete_Click(object sender, RoutedEventArgs e) { if (ProfilesList.SelectedItem is SnmpProfile p && MibMessageWindow.Confirm(this,_language=="de"?"SNMP-Profil löschen":"Delete SNMP profile",(_language=="de"?"Profil löschen: ":"Delete profile: ")+p.Name,_language=="de"?"Bestätigung erforderlich":"Confirmation required",_language=="de"?"Löschen":"Delete",_language=="de"?"Abbrechen":"Cancel",MibMessageKind.Question)) _profiles.Remove(p); }
    private void Browse_Click(object sender, RoutedEventArgs e) { var d=new OpenFolderDialog{Title=_language=="de"?"Standard-MIB-Ordner":"Default MIB folder"}; if(d.ShowDialog()==true)MibFolderBox.Text=d.FolderName; }
    private void Ok_Click(object sender, RoutedEventArgs e) { ResultSettings.MibFolder=MibFolderBox.Text.Trim();ResultSettings.Profiles=_profiles.ToList();DialogResult=true; }
    private void Localize() { var de=_language=="de";Title=de?"Optionen":"Options";MibFolderGroup.Header=de?"Standard-MIB-Ordner":"Default MIB folder";SetButtonContent(BrowseButton,"\uE8B7",de?"Durchsuchen…":"Browse…");ProfilesGroup.Header=de?"SNMP-Profile":"SNMP profiles";EditorGroup.Header=de?"Profil bearbeiten":"Profile editor";SetButtonContent(NewButton,"\uE710",de?"Neu":"New");SetButtonContent(DeleteButton,"\uE74D",de?"Löschen":"Delete");SetButtonContent(SaveProfileButton,"\uE74E",de?"Profil speichern":"Save profile");SetButtonContent(OkButton,"\uE73E","OK");SetButtonContent(CancelSettingsButton,"\uE711",de?"Abbrechen":"Cancel");UserSettingsLabel.Text=de?"v3-Benutzer":"v3 user";AuthSettingsLabel.Text=de?"Authentifizierung":"Authentication";PrivacySettingsLabel.Text=de?"Verschlüsselung":"Encryption"; }
    private static void SetButtonContent(Button button,string glyph,string text){var panel=new StackPanel{Orientation=Orientation.Horizontal};panel.Children.Add(new TextBlock{Text=glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),Foreground=button.Style==Application.Current.FindResource("AccentButton") as Style?Brushes.White:(Brush)Application.Current.FindResource("AccentBrush"),VerticalAlignment=VerticalAlignment.Center});panel.Children.Add(new TextBlock{Text=text,Margin=new Thickness(7,0,0,0),VerticalAlignment=VerticalAlignment.Center});button.Content=panel;}
}
