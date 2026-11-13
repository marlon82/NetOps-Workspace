using ACLISessionManager.Wpf.Models;
using System;
using System.Windows;
using System.Windows.Controls;

namespace ACLISessionManager.Wpf
{
    public partial class SnmpProfileEditWindow : Window
    {
        public SnmpProfile Profile { get; private set; }
        public SnmpProfileEditWindow(SnmpProfile profile = null)
        {
            InitializeComponent(); ThemeWindowManager.Prepare(this); SourceInitialized += (_, __) => ThemeWindowManager.Apply(this);
            Profile = profile ?? new SnmpProfile { Id = Guid.NewGuid().ToString("N") };
            NameBox.Text = Profile.Name; Select(VersionBox, Profile.Version); CommunityBox.Password = Profile.Community ?? ""; UserBox.Text = Profile.UserName;
            Select(SecurityBox, Profile.SecurityLevel); Select(AuthBox, Profile.AuthenticationProtocol); AuthPasswordBox.Password = Profile.AuthenticationPassword ?? ""; Select(PrivacyBox, Profile.PrivacyProtocol); PrivacyPasswordBox.Password = Profile.PrivacyPassword ?? ""; DiscoveryBox.IsChecked = Profile.UseForDiscovery; UpdateVersionUi();
        }
        static void Select(ComboBox box, string value){foreach(ComboBoxItem item in box.Items)if(string.Equals(item.Content?.ToString(),value,StringComparison.OrdinalIgnoreCase)){box.SelectedItem=item;return;}if(box.Items.Count>0)box.SelectedIndex=0;}
        string Value(ComboBox box)=>((ComboBoxItem)box.SelectedItem)?.Content?.ToString()??"";
        void VersionBox_SelectionChanged(object sender,SelectionChangedEventArgs e)=>UpdateVersionUi();
        void UpdateVersionUi(){if(V3Panel==null)return;var v3=Value(VersionBox)=="SNMPv3";V3Panel.Visibility=v3?Visibility.Visible:Visibility.Collapsed;CommunityPanel.Visibility=v3?Visibility.Collapsed:Visibility.Visible;}
        void Save_Click(object sender,RoutedEventArgs e){if(string.IsNullOrWhiteSpace(NameBox.Text)){ModernMessageWindow.ShowMessage(this,"SNMP profile","Please enter a profile name.",ModernMessageKind.Warning);return;}Profile.Name=NameBox.Text.Trim();Profile.Version=Value(VersionBox);Profile.Community=CommunityBox.Password;Profile.UserName=UserBox.Text.Trim();Profile.SecurityLevel=Value(SecurityBox);Profile.AuthenticationProtocol=Value(AuthBox);Profile.AuthenticationPassword=AuthPasswordBox.Password;Profile.PrivacyProtocol=Value(PrivacyBox);Profile.PrivacyPassword=PrivacyPasswordBox.Password;Profile.UseForDiscovery=DiscoveryBox.IsChecked==true;DialogResult=true;}
        void Cancel_Click(object sender,RoutedEventArgs e)=>DialogResult=false;
    }
}
