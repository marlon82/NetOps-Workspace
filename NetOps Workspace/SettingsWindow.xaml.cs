using NetOps.Workspace.Services;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows.Input;
using System.Collections.Generic;
using System.IO;

namespace NetOps.Workspace
{
    public partial class SettingsWindow : Window
    {
        private readonly AppSettings settings;
        private System.Collections.Generic.List<AcliComponentVersion> acliComponents = new System.Collections.Generic.List<AcliComponentVersion>();
        private void FabricNavigatorGitHub_Click(object sender, MouseButtonEventArgs e) { Process.Start(new ProcessStartInfo("https://github.com/marlon82/FabricNavigator") { UseShellExecute = true }); e.Handled = true; }
        public SettingsWindow()
        {
            InitializeComponent(); ThemeWindowManager.Prepare(this); settings = AppSettings.Load(); InitializeRelayControls(); InitializeTerminalLoggingControls(); RootBox.Text = settings.DataRoot; KeepOpenBox.IsChecked = settings.KeepQuickLaunchOpen;
            var doubleClickAction = string.Equals(settings.DoubleClickAction, "Launch", StringComparison.OrdinalIgnoreCase)
                ? "Connect"
                : settings.DoubleClickAction;
            PopulateRdpResolutions();
            Select(ProtocolBox, settings.DefaultProtocol); Select(ModeBox, settings.DefaultMode); Select(DoubleClickBox, doubleClickAction); Select(LogBox, settings.LogLevel); Select(BaudBox, settings.SerialBaudRate); Select(RdpBox, settings.RdpResolution);
            RdpEngineBox.SelectedIndex = string.Equals(settings.RdpEngine, "Integrated", System.StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            Select(TreeStartupBox, settings.TreeStartupState);
            StartWindowsMaximizedBox.IsChecked = settings.StartWindowsMaximized;
            Select(TerminalEngineBox, settings.TerminalEngine);
            KeepConsoleZWindowsOpenBox.IsChecked=settings.KeepConsoleZWindowsOpenOnExit;
            ConfirmTerminalCloseBox.IsChecked=settings.ConfirmCloseActiveTerminals;
            ShowTerminalQuickSelectorBox.IsChecked=settings.ShowTerminalQuickSelector;
            StripTerminalPromptsOnPasteBox.IsChecked=settings.StripTerminalPromptsOnPaste;
            AcliLoginTimeoutBox.Text=Math.Max(10,Math.Min(300,settings.AcliLoginTimeoutSeconds)).ToString();
            ShowCurrentAcliComponentsBox.IsChecked=settings.ShowCurrentAcliComponents;
            LoadDeviceActionBarSettings();
            SelectTag(ToolMenuLayoutBox, settings.ToolMenuLayout);
            UpdatesBox.IsChecked=settings.CheckUpdates; UpdateChannelBox.SelectedIndex=string.Equals(settings.UpdateChannel,"Beta",System.StringComparison.OrdinalIgnoreCase)?1:0; SelectTag(UpdatePackageBox,settings.UpdatePackagePreference);CurrentUpdatePackageText.Text=LocalizationService.Text(UpdateService.PackageVariantDisplayName(UpdateService.CurrentPackageVariant)); WindowsBox.Text=settings.ContainingWindows; SecureOnlyBox.IsChecked=settings.SecureCrtSupportedOnly; SaveXiqBox.IsChecked=settings.SaveXiqCredentials; SyncXiqSnmpCredentialsBox.IsChecked=settings.XiqSyncSnmpCredentials; ClearXiqBox.IsChecked=settings.XiqClearSessions; PreserveXiqPreferencesBox.IsChecked=settings.XiqPreserveSessionPreferences; SyncFabricNavigatorSnmpCredentialsBox.IsChecked=settings.FabricNavigatorSyncSnmpCredentials; ClearFabricNavigatorBox.IsChecked=settings.FabricNavigatorClearSessions; PreserveFabricNavigatorPreferencesBox.IsChecked=settings.FabricNavigatorPreserveSessionPreferences; IgnoreFamilyBox.IsChecked=settings.XiqIgnoreFamily; IgnoreListBox.Text=settings.XiqIgnoreFamilyList;
            LanguageBox.SelectedIndex = settings.Language == "de" ? 1 : settings.Language == "fr" ? 2 : settings.Language == "es" ? 3 : 0;
            ThemeBox.SelectedIndex = settings.DarkMode ? 1 : 0;
            SelectTag(AccentColorBox,settings.AccentColor);
            SelectUid(PingIntervalBox,settings.PingIntervalMilliseconds.ToString());SelectTimeout(settings.PingTimeoutMilliseconds);PingPayloadSizeBox.Text=settings.PingPayloadSize.ToString();PingDontFragmentBox.IsChecked=settings.PingDontFragment;SelectTag(PingTracerouteRefreshBox,settings.PingTracerouteRefreshSeconds.ToString());SelectTag(PingGraphBox,settings.PingGraphSeconds.ToString());SelectTag(PingViewModeBox,settings.PingViewMode);SelectTag(PortMonitorIntervalBox,settings.PortMonitorIntervalMilliseconds.ToString());SelectTag(PortMonitorGraphBox,settings.PortMonitorGraphSeconds.ToString());SelectTag(PortMonitorViewModeBox,settings.PortMonitorViewMode);PingYellowLatencyBox.Text=settings.PingYellowLatencyMs.ToString();PingOrangeLatencyBox.Text=settings.PingOrangeLatencyMs.ToString();PingRedLatencyBox.Text=settings.PingRedLatencyMs.ToString();SelectTag(PingLatencyProfileBox,settings.PingLatencyProfile);
            SelectTag(TopologyLayoutBox,settings.TopologyLayout);SelectTag(TopologyStatusDisplayBox,settings.TopologyStatusDisplay);TopologySshMatchingBox.IsChecked=settings.TopologySshMatching;TopologyDiscoveryDebugLoggingBox.IsChecked=settings.TopologyDiscoveryDebugLogging;SelectTag(TopologyDiscoveryMaxDepthBox,settings.TopologyDiscoveryMaxDepth.ToString());TopologyExcludedIpRangesBox.Text=settings.TopologyDiscoveryExcludedIpRanges;LoadTopologyDiscoveryExclusions();TopologyPollingEnabledBox.IsChecked=settings.TopologyPollingEnabled;SelectTag(TopologyPollingIntervalBox,settings.TopologyPollingIntervalMinutes.ToString());TopologyGroupLargeBranchesBox.IsChecked=settings.TopologyGroupLargeBranches;TopologyGroupThresholdBox.Text=Math.Max(3,settings.TopologyGroupThreshold).ToString();TopologyLargeModeThresholdBox.Text=Math.Max(20,settings.TopologyLargeModeThreshold).ToString();SelectTag(TopologyDeviceGroupOpenModeBox,settings.TopologyDeviceGroupOpenMode);TopologyAnimationsBox.IsChecked=settings.TopologyAnimations;TopologyShowPortLabelsBox.IsChecked=settings.TopologyShowPortLabels;TopologyShowRemoteAreaFramesBox.IsChecked=settings.TopologyShowRemoteAreaFrames;SelectTag(TopologyLinkColorModeBox,settings.TopologyLinkColorMode);SelectTag(TopologyNodeLabelBox,settings.TopologyNodeLabel);SelectTag(TopologyDeviceDetailsViewBox,settings.TopologyDeviceDetailsView);TopologyLoadDefaultOnOpenBox.IsChecked=settings.TopologyLoadDefaultOnOpen;TopologyDefaultPathBox.Text=settings.DefaultTopologyPath;
            MibBrowserFolderBox.Text=settings.MibBrowserMibFolder;MibBrowserLoadFolderBox.IsChecked=settings.MibBrowserLoadFolderOnStart;MibBrowserTimeoutBox.Text=Math.Max(100,settings.MibBrowserTimeoutMilliseconds).ToString();
            AcliIniPathText.Text = AcliIniService.UserFilePath;
            Loaded += async (_, __) => await RefreshAcliAsync(true);
            Closed += (_,__) => { if(Saved || DialogResult==true){SaveTopologySettings();AccentThemeService.Apply(settings);} };
        }
        public void SelectPingTab()=>SettingsTabs.SelectedItem=PingTab;
        public void SelectTopologyTab()=>SettingsTabs.SelectedItem=TopologyTab;
        private void SaveTopologySettings()
        {
            settings.TopologyLayout=((ComboBoxItem)TopologyLayoutBox.SelectedItem).Tag.ToString();
            settings.TopologyStatusDisplay=((ComboBoxItem)TopologyStatusDisplayBox.SelectedItem).Tag.ToString();
            settings.TopologySshMatching=TopologySshMatchingBox.IsChecked==true;
            settings.TopologyDiscoveryDebugLogging=TopologyDiscoveryDebugLoggingBox.IsChecked==true;
            settings.TopologyDiscoveryMaxDepth=int.Parse(((ComboBoxItem)TopologyDiscoveryMaxDepthBox.SelectedItem).Tag.ToString());
            settings.TopologyDiscoveryExcludedIpRanges=string.Join(", ",(TopologyExcludedIpRangesBox.Text??"").Split(new[]{',',';',' ','\r','\n','\t'},StringSplitOptions.RemoveEmptyEntries).Select(value=>value.Trim()).Where(value=>value.Length>0));
            settings.TopologyDiscoveryExcludedDeviceTypes=string.Join(",",new[]{("Switch",TopologyExcludeSwitchesBox),("AccessPoint",TopologyExcludeAccessPointsBox),("Firewall",TopologyExcludeFirewallsBox),("Server",TopologyExcludeServersBox),("Phone",TopologyExcludePhonesBox),("Endpoint",TopologyExcludeEndpointsBox),("Unknown",TopologyExcludeUnknownBox)}.Where(entry=>entry.Item2.IsChecked==true).Select(entry=>entry.Item1));
            settings.TopologyPollingEnabled=TopologyPollingEnabledBox.IsChecked==true;
            settings.TopologyPollingIntervalMinutes=int.Parse(((ComboBoxItem)TopologyPollingIntervalBox.SelectedItem).Tag.ToString());
            settings.TopologyGroupLargeBranches=TopologyGroupLargeBranchesBox.IsChecked==true;
            settings.TopologyGroupThreshold=Math.Max(3,PositiveInt(TopologyGroupThresholdBox.Text,15));
            settings.TopologyLargeModeThreshold=Math.Max(20,Math.Min(5000,PositiveInt(TopologyLargeModeThresholdBox.Text,350)));
            settings.TopologyDeviceGroupOpenMode=((ComboBoxItem)TopologyDeviceGroupOpenModeBox.SelectedItem).Tag.ToString();
            settings.TopologyAnimations=TopologyAnimationsBox.IsChecked==true;
            settings.TopologyShowPortLabels=TopologyShowPortLabelsBox.IsChecked==true;
            settings.TopologyShowRemoteAreaFrames=TopologyShowRemoteAreaFramesBox.IsChecked==true;
            settings.TopologyLinkColorMode=((ComboBoxItem)TopologyLinkColorModeBox.SelectedItem).Tag.ToString();
            settings.TopologyNodeLabel=((ComboBoxItem)TopologyNodeLabelBox.SelectedItem).Tag.ToString();
            settings.TopologyDeviceDetailsView=((ComboBoxItem)TopologyDeviceDetailsViewBox.SelectedItem).Tag.ToString();
            settings.TopologyLoadDefaultOnOpen=TopologyLoadDefaultOnOpenBox.IsChecked==true;
            settings.DefaultTopologyPath=TopologyDefaultPathBox.Text?.Trim()??"";
            settings.Save();
        }
        private void LoadTopologyDiscoveryExclusions()
        {
            var excluded=new System.Collections.Generic.HashSet<string>((settings.TopologyDiscoveryExcludedDeviceTypes??"").Split(new[]{','},StringSplitOptions.RemoveEmptyEntries),StringComparer.OrdinalIgnoreCase);
            TopologyExcludeSwitchesBox.IsChecked=excluded.Contains("Switch");TopologyExcludeAccessPointsBox.IsChecked=excluded.Contains("AccessPoint");TopologyExcludeFirewallsBox.IsChecked=excluded.Contains("Firewall");TopologyExcludeServersBox.IsChecked=excluded.Contains("Server");TopologyExcludePhonesBox.IsChecked=excluded.Contains("Phone");TopologyExcludeEndpointsBox.IsChecked=excluded.Contains("Endpoint");TopologyExcludeUnknownBox.IsChecked=excluded.Contains("Unknown");
        }
        private static void Select(ComboBox box, string value) { foreach (ComboBoxItem item in box.Items) if (LocalizationService.Canonical(item.Content.ToString()) == value) { box.SelectedItem = item; return; } box.SelectedIndex = 0; }
        private void PopulateRdpResolutions()
        {
            RdpBox.Items.Clear();
            var displays = System.Windows.Forms.Screen.AllScreens.Select(screen => (screen.Bounds.Width, screen.Bounds.Height));
            foreach (var resolution in DisplayResolutionService.SupportedWindowSizes(displays)) RdpBox.Items.Add(new ComboBoxItem { Content = resolution });
            RdpBox.Items.Add(new ComboBoxItem { Content = "Fullscreen" });
        }
        private static void SelectTag(ComboBox box,string value){foreach(ComboBoxItem item in box.Items)if(string.Equals(item.Tag?.ToString(),value,StringComparison.OrdinalIgnoreCase)){box.SelectedItem=item;return;}box.SelectedIndex=0;}
        private static void SelectUid(ComboBox box,string value){foreach(ComboBoxItem item in box.Items)if(string.Equals(item.Uid,value,StringComparison.OrdinalIgnoreCase)){box.SelectedItem=item;return;}box.SelectedIndex=3;}
        private void SelectTimeout(int value){foreach(ComboBoxItem item in PingTimeoutBox.Items)if(string.Equals(item.Tag?.ToString(),value.ToString(),StringComparison.OrdinalIgnoreCase)){PingTimeoutBox.SelectedItem=item;return;}SelectTag(PingTimeoutBox,"Custom");PingCustomTimeoutBox.Text=value.ToString();PingCustomTimeoutBox.Visibility=Visibility.Visible;}
        private void PingTimeoutBox_SelectionChanged(object sender,SelectionChangedEventArgs e){if(PingCustomTimeoutBox==null)return;PingCustomTimeoutBox.Visibility=PingTimeoutBox.SelectedItem is ComboBoxItem item&&string.Equals(item.Tag?.ToString(),"Custom",StringComparison.OrdinalIgnoreCase)?Visibility.Visible:Visibility.Collapsed;}
        private int TimeoutValue(){if(PingTimeoutBox.SelectedItem is ComboBoxItem item&&int.TryParse(item.Tag?.ToString(),out var selected))return selected;var digits=new string((PingCustomTimeoutBox.Text??string.Empty).Where(char.IsDigit).ToArray());return int.TryParse(digits,out var custom)?Math.Max(10,Math.Min(60000,custom)):0;}
        private void PingIntervalBox_SelectionChanged(object sender,SelectionChangedEventArgs e){if(settings!=null&&PingIntervalBox?.SelectedItem is ComboBoxItem item&&int.TryParse(item.Uid,out var milliseconds))settings.PingIntervalMilliseconds=milliseconds;}
        private void AccentColorBox_SelectionChanged(object sender,SelectionChangedEventArgs e){if(settings!=null&&AccentColorBox?.SelectedItem is ComboBoxItem item)settings.AccentColor=item.Tag?.ToString()=="Blue"?"Blue":"Purple";}
        private void PingLatencyProfileBox_SelectionChanged(object sender,SelectionChangedEventArgs e)
        {
            if(PingYellowLatencyBox==null||PingLatencyProfileBox.SelectedItem is not ComboBoxItem item)return;var profile=item.Tag?.ToString()??"LAN";var custom=string.Equals(profile,"Custom",StringComparison.OrdinalIgnoreCase);PingYellowLatencyBox.IsEnabled=PingOrangeLatencyBox.IsEnabled=PingRedLatencyBox.IsEnabled=custom;if(profile=="LAN"){PingYellowLatencyBox.Text="50";PingOrangeLatencyBox.Text="100";PingRedLatencyBox.Text="200";}else if(profile=="WAN"){PingYellowLatencyBox.Text="100";PingOrangeLatencyBox.Text="250";PingRedLatencyBox.Text="500";}
        }
        private void Browse_Click(object sender, RoutedEventArgs e) { var dialog = new OpenFolderDialog { InitialDirectory = RootBox.Text, Title = LocalizationService.Text("Select the NetOps data root") }; if (dialog.ShowDialog(this) == true) RootBox.Text = dialog.FolderName; }
        private void BrowseDefaultTopology_Click(object sender, RoutedEventArgs e) { var dialog = new OpenFileDialog { Filter = "Topology JSON|*.json|All files|*.*", FileName = TopologyDefaultPathBox.Text }; if (dialog.ShowDialog(this) == true) { TopologyDefaultPathBox.Text = dialog.FileName; TopologyLoadDefaultOnOpenBox.IsChecked = true; } }
        private void BrowseMibBrowserFolder_Click(object sender, RoutedEventArgs e) { var dialog = new OpenFolderDialog { InitialDirectory = Directory.Exists(MibBrowserFolderBox.Text) ? MibBrowserFolderBox.Text : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Title = "Select the default MIB folder" }; if (dialog.ShowDialog(this) == true) { MibBrowserFolderBox.Text = dialog.FolderName; MibBrowserLoadFolderBox.IsChecked = true; } }
        private void EditAcliIni_Click(object sender, RoutedEventArgs e) { new AcliIniEditorWindow { Owner = this }.ShowDialog(); AcliIniPathText.Text = AcliIniService.UserFilePath; }
        private void EditTerminalColors_Click(object sender,RoutedEventArgs e)=>new TerminalPaletteWindow{Owner=this}.ShowDialog();
        private void EditTerminalRules_Click(object sender,RoutedEventArgs e)=>new TerminalHighlightRulesWindow{Owner=this}.ShowDialog();
        private void ManageTerminalButtonBars_Click(object sender,RoutedEventArgs e)=>new TerminalCommandBarManagerWindow{Owner=this}.ShowDialog();
        private void EditAliases_Click(object sender,RoutedEventArgs e)=>new AcliAliasWindow{Owner=this}.ShowDialog();
        private async void RefreshAcli_Click(object sender, RoutedEventArgs e) => await RefreshAcliAsync(true);
        private async Task RefreshAcliAsync(bool online)
        {
            AcliInstallStatusText.Text = L("Checking ACLI Terminal…", "ACLI Terminal wird geprüft…", "Vérification d’ACLI Terminal…", "Comprobando ACLI Terminal…");
            InstallAcliButton.IsEnabled = UpdateAcliButton.IsEnabled = false;
            try
            {
                var info = await AcliInstallationService.InspectAsync(online);
                foreach (var component in info.Components)
                    component.Status = component.Status switch
                    {
                        "Missing" => L("Missing", "Fehlt", "Manquant", "Falta"),
                        "Current" => L("Current", "Aktuell", "À jour", "Actual"),
                        "Update available" => L("Update available", "Update verfügbar", "Mise à jour disponible", "Actualización disponible"),
                        _ => L("Installed", "Installiert", "Installé", "Instalado")
                    };
                acliComponents = info.Components;
                ApplyAcliComponentFilter();
                AcliInstallPathText.Text = info.IsInstalled ? info.Folder : L("No ACLI installation was detected.", "Keine ACLI-Installation erkannt.", "Aucune installation ACLI détectée.", "No se detectó ninguna instalación de ACLI.");
                AcliInstallStatusText.Text = info.IsInstalled
                    ? string.Format(L("Installed distribution: {0} · Latest installer: {1}", "Installierte Distribution: {0} · Neuester Installer: {1}", "Distribution installée : {0} · Dernier installateur : {1}", "Distribución instalada: {0} · Instalador más reciente: {1}"), Empty(info.InstallerVersion), Empty(info.LatestInstallerVersion))
                    : L("ACLI Terminal is not installed", "ACLI Terminal ist nicht installiert", "ACLI Terminal n’est pas installé", "ACLI Terminal no está instalado");
                InstallAcliButton.IsEnabled = true;
                UpdateAcliButton.IsEnabled = info.IsInstalled;
            }
            catch (Exception ex)
            {
                AcliInstallStatusText.Text = L("ACLI information could not be loaded", "ACLI-Informationen konnten nicht geladen werden", "Impossible de charger les informations ACLI", "No se pudo cargar la información de ACLI");
                AcliInstallPathText.Text = ex.Message;
                var installed = AcliInstallationService.IsValidFolder(AcliInstallationService.FindFolder());
                InstallAcliButton.IsEnabled = true; UpdateAcliButton.IsEnabled = installed;
            }
        }
        private async void InstallAcli_Click(object sender, RoutedEventArgs e) { if (await AcliSetupCoordinator.InstallAsync(this)) await RefreshAcliAsync(true); }
        private async void UpdateAcli_Click(object sender, RoutedEventArgs e)
        {
            if (!ModernMessageWindow.Confirm(this, L("Update ACLI components", "ACLI-Komponenten aktualisieren", "Mettre à jour les composants ACLI", "Actualizar componentes ACLI"), L("The installed UPDATE.BAT will check every ACLI component and offer the available updates. Continue?", "Die installierte UPDATE.BAT prüft jede ACLI-Komponente und bietet verfügbare Updates an. Fortfahren?", "Le fichier UPDATE.BAT installé vérifiera chaque composant ACLI et proposera les mises à jour disponibles. Continuer ?", "El archivo UPDATE.BAT instalado comprobará cada componente ACLI y ofrecerá las actualizaciones disponibles. ¿Continuar?"), LocalizationService.Text("Update"))) return;
            try { await AcliInstallationService.RunComponentUpdateAsync(); await RefreshAcliAsync(true); }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "ACLI update failed", ex.Message, ModernMessageKind.Error); }
        }
        private async void SelectAcliFolder_Click(object sender, RoutedEventArgs e)
        {
            var current = AcliInstallationService.FindFolder();
            var dialog = new OpenFolderDialog { InitialDirectory = current ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Title = L("Select ACLI Terminal folder", "ACLI-Terminal-Ordner auswählen", "Sélectionner le dossier ACLI Terminal", "Seleccionar carpeta de ACLI Terminal") };
            if (dialog.ShowDialog(this) != true) return;
            try { AcliInstallationService.SelectFolder(dialog.FolderName); await RefreshAcliAsync(true); }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, "ACLI Terminal", ex.Message, ModernMessageKind.Error); }
        }
        private void ShowCurrentAcliComponents_Changed(object sender, RoutedEventArgs e) => ApplyAcliComponentFilter();
        private void ApplyAcliComponentFilter()
        {
            if (AcliComponentsGrid == null) return;
            AcliComponentsGrid.ItemsSource = ShowCurrentAcliComponentsBox?.IsChecked == false ? acliComponents.Where(component => !component.IsCurrent).ToList() : acliComponents;
        }
        private static string Empty(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value;
        private static string L(string en, string de, string fr, string es) => LocalizationService.Language switch { "de" => de, "fr" => fr, "es" => es, _ => en };
        private static string Value(ComboBox box)=>LocalizationService.Canonical(((ComboBoxItem)box.SelectedItem).Content.ToString());
        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (!SaveTerminalLoggingSettings()) return;
            settings.DataRoot=RootBox.Text.Trim();settings.DefaultProtocol=Value(ProtocolBox);settings.DefaultMode=Value(ModeBox);settings.KeepQuickLaunchOpen=KeepOpenBox.IsChecked==true;
            settings.StartWindowsMaximized=StartWindowsMaximizedBox.IsChecked==true;
            settings.DoubleClickAction=Value(DoubleClickBox);settings.LogLevel=Value(LogBox);settings.SerialBaudRate=Value(BaudBox);settings.RdpResolution=Value(RdpBox);settings.RdpEngine=((ComboBoxItem)RdpEngineBox.SelectedItem).Tag.ToString();
            settings.TreeStartupState=Value(TreeStartupBox);settings.TerminalEngine=((ComboBoxItem)TerminalEngineBox.SelectedItem).Tag.ToString();settings.KeepConsoleZWindowsOpenOnExit=KeepConsoleZWindowsOpenBox.IsChecked==true;settings.ConfirmCloseActiveTerminals=ConfirmTerminalCloseBox.IsChecked==true;settings.ShowTerminalQuickSelector=ShowTerminalQuickSelectorBox.IsChecked==true;settings.StripTerminalPromptsOnPaste=StripTerminalPromptsOnPasteBox.IsChecked==true;settings.AcliLoginTimeoutSeconds=Math.Max(10,Math.Min(300,PositiveInt(AcliLoginTimeoutBox.Text,45)));settings.ShowCurrentAcliComponents=ShowCurrentAcliComponentsBox.IsChecked==true;
            settings.CheckUpdates=UpdatesBox.IsChecked==true;settings.UpdateChannel=((ComboBoxItem)UpdateChannelBox.SelectedItem).Tag.ToString();settings.UpdatePackagePreference=((ComboBoxItem)UpdatePackageBox.SelectedItem).Tag.ToString();settings.ContainingWindows=WindowsBox.Text;
            settings.DeviceActionBarActions = SaveDeviceActionBarSettings();
            settings.ToolMenuLayout = ((ComboBoxItem)ToolMenuLayoutBox.SelectedItem).Tag.ToString();
            settings.ToolMenuLayoutExplicit = true;
            settings.MibBrowserMibFolder=MibBrowserFolderBox.Text?.Trim()??"";settings.MibBrowserLoadFolderOnStart=MibBrowserLoadFolderBox.IsChecked==true;settings.MibBrowserTimeoutMilliseconds=Math.Max(100,Math.Min(120000,PositiveInt(MibBrowserTimeoutBox.Text,3000)));
            settings.SecureCrtSupportedOnly=SecureOnlyBox.IsChecked==true;settings.SaveXiqCredentials=SaveXiqBox.IsChecked==true;settings.XiqSyncSnmpCredentials=SyncXiqSnmpCredentialsBox.IsChecked==true;settings.XiqClearSessions=ClearXiqBox.IsChecked==true;settings.XiqPreserveSessionPreferences=PreserveXiqPreferencesBox.IsChecked==true;settings.FabricNavigatorSyncSnmpCredentials=SyncFabricNavigatorSnmpCredentialsBox.IsChecked==true;settings.FabricNavigatorClearSessions=ClearFabricNavigatorBox.IsChecked==true;settings.FabricNavigatorPreserveSessionPreferences=PreserveFabricNavigatorPreferencesBox.IsChecked==true;settings.XiqIgnoreFamily=IgnoreFamilyBox.IsChecked==true;settings.XiqIgnoreFamilyList=IgnoreListBox.Text;
            settings.Language=((ComboBoxItem)LanguageBox.SelectedItem).Tag.ToString();settings.DarkMode=((ComboBoxItem)ThemeBox.SelectedItem).Tag.ToString()=="dark";settings.PingIntervalSeconds=int.Parse(((ComboBoxItem)PingIntervalBox.SelectedItem).Tag.ToString());settings.PingTimeoutMilliseconds=TimeoutValue();settings.PingPayloadSize=int.TryParse(PingPayloadSizeBox.Text,out var pingPayloadSize)?Math.Max(0,Math.Min(65500,pingPayloadSize)):32;settings.PingDontFragment=PingDontFragmentBox.IsChecked==true;settings.PingTracerouteRefreshSeconds=int.Parse(((ComboBoxItem)PingTracerouteRefreshBox.SelectedItem).Tag.ToString());settings.PingGraphSeconds=int.Parse(((ComboBoxItem)PingGraphBox.SelectedItem).Tag.ToString());settings.PingViewMode=((ComboBoxItem)PingViewModeBox.SelectedItem).Tag.ToString();settings.PortMonitorIntervalMilliseconds=int.Parse(((ComboBoxItem)PortMonitorIntervalBox.SelectedItem).Tag.ToString());settings.PortMonitorGraphSeconds=int.Parse(((ComboBoxItem)PortMonitorGraphBox.SelectedItem).Tag.ToString());settings.PortMonitorViewMode=((ComboBoxItem)PortMonitorViewModeBox.SelectedItem).Tag.ToString();settings.PingLatencyProfile=((ComboBoxItem)PingLatencyProfileBox.SelectedItem).Tag.ToString();settings.PingYellowLatencyMs=PositiveInt(PingYellowLatencyBox.Text,50);settings.PingOrangeLatencyMs=Math.Max(settings.PingYellowLatencyMs+1,PositiveInt(PingOrangeLatencyBox.Text,100));settings.PingRedLatencyMs=Math.Max(settings.PingOrangeLatencyMs+1,PositiveInt(PingRedLatencyBox.Text,200));
            settings.Save();TerminalLoggingSettingsChanged?.Invoke();LocalizationService.SetLanguage(settings.Language);Application.Current.Resources.MergedDictionaries[0]=new ResourceDictionary{Source=new System.Uri(settings.DarkMode?"Themes/Dark.xaml":"Themes/Light.xaml",System.UriKind.Relative)};ThemeWindowManager.ApplyAll();Saved=true;if(normalWindow)Close();else DialogResult=true;
        }
        private static int PositiveInt(string text,int fallback)=>int.TryParse(text,out var value)&&value>0?value:fallback;

        private void LoadDeviceActionBarSettings()
        {
            var selected = new HashSet<string>((settings.DeviceActionBarActions ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);
            ActionTerminalBox.IsChecked = selected.Contains("Terminal");
            ActionPingBox.IsChecked = selected.Contains("Ping");
            ActionTracerouteBox.IsChecked = selected.Contains("Traceroute");
            ActionWebBox.IsChecked = selected.Contains("Web");
            ActionSnmpCheckBox.IsChecked = selected.Contains("SnmpCheck");
            ActionFindMacBox.IsChecked = selected.Contains("FindMac");
            ActionFindIpBox.IsChecked = selected.Contains("FindIp");
            ActionFileTransferBox.IsChecked = selected.Contains("FileTransfer");
            ActionSoftwareUpdateBox.IsChecked = selected.Contains("SoftwareUpdate");
            ActionSaveRebootBox.IsChecked = selected.Contains("SaveReboot");
            ActionCommandRunnerBox.IsChecked = selected.Contains("CommandRunner");
            ActionRefreshBox.IsChecked = selected.Contains("Refresh");
            ActionDeviceDetailsBox.IsChecked = selected.Contains("DeviceDetails");
        }

        private string SaveDeviceActionBarSettings()
        {
            var selected = new List<string>();
            void Add(CheckBox box, string value) { if (box.IsChecked == true) selected.Add(value); }
            Add(ActionTerminalBox, "Terminal"); Add(ActionPingBox, "Ping"); Add(ActionTracerouteBox, "Traceroute"); Add(ActionWebBox, "Web");
            Add(ActionSnmpCheckBox, "SnmpCheck"); Add(ActionFindMacBox, "FindMac"); Add(ActionFindIpBox, "FindIp"); Add(ActionFileTransferBox, "FileTransfer");
            Add(ActionSoftwareUpdateBox, "SoftwareUpdate"); Add(ActionSaveRebootBox, "SaveReboot"); Add(ActionCommandRunnerBox, "CommandRunner"); Add(ActionRefreshBox, "Refresh"); Add(ActionDeviceDetailsBox, "DeviceDetails");
            return string.Join(',', selected);
        }
        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}
