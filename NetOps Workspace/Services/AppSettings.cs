using System;
using System.IO;
using System.Linq;

namespace NetOps.Workspace.Services
{
    public sealed class AppSettings
    {
        private static string FileName => Path.Combine(ApplicationDataPath.Root, "wpf.settings");
        // New installations keep all application data below the branded roaming
        // application folder. Existing installations retain their saved DataRoot.
        public string DataRoot { get; set; } = ApplicationDataPath.Root;
        public bool TerminalLoggingEnabled { get; set; }
        public bool TerminalVtDiagnosticLoggingEnabled { get; set; }
        public string TerminalLogDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NetOps Workspace", "Terminal Logs");
        public string TerminalLogPattern { get; set; } = TerminalTrafficLog.DefaultPattern;
        public string DefaultMode { get; set; } = "Interactive";
        public string DefaultProtocol { get; set; } = "SSH";
        public bool KeepQuickLaunchOpen { get; set; }
        public string DoubleClickAction { get; set; } = "Connect";
        public string SerialBaudRate { get; set; } = "115200";
        public string RdpResolution { get; set; } = "1024x768";
        public string RdpEngine { get; set; } = "Mstsc";
        public string LogLevel { get; set; } = "Info";
        public bool CheckUpdates { get; set; } = true;
        public string UpdateChannel { get; set; } = "Stable";
        // Current preserves the package flavor embedded in the running executable.
        public string UpdatePackagePreference { get; set; } = "Current";
        public bool SaveXiqCredentials { get; set; } = true;
        public bool XiqSyncSnmpCredentials { get; set; } = true;
        public bool SecureCrtSupportedOnly { get; set; } = true;
        public bool XiqClearSessions { get; set; }
        public bool XiqPreserveSessionPreferences { get; set; } = true;
        public bool FabricNavigatorClearSessions { get; set; }
        public bool FabricNavigatorPreserveSessionPreferences { get; set; } = true;
        public bool FabricNavigatorSyncSnmpCredentials { get; set; } = true;
        public bool XiqIgnoreFamily { get; set; }
        public string XiqIgnoreFamilyList { get; set; } = "";
        public string ContainingWindows { get; set; } = "";
        public bool DarkMode { get; set; }
        public string AccentColor { get; set; } = "Purple";
        public string Language { get; set; } = "en";
        public string TreeStartupState { get; set; } = "Collapsed";
        // Controls the visual order of folders and sessions in the navigation tree.
        // The filesystem layout is not changed by this setting.
        public string SessionTreeSortMode { get; set; } = "FoldersFirstNameAscending";
        public bool StartWindowsMaximized { get; set; }
        // New installations start with the integrated ConPTY terminal. Existing
        // installations keep the terminal engine stored in their settings.
        public string TerminalEngine { get; set; } = "Integrated";
        public string TerminalLightPalette { get; set; } = "#172033;#B42318;#237A35;#806000;#2459A9;#7A3E9D;#006F78;#374151";
        public string TerminalDarkPalette { get; set; } = "#697386;#FF6B6B;#7BD88F;#FFD866;#6EA8FE;#D98CFF;#72D5E3;#FFFFFF";
        public bool SeenWhatsNew31 { get; set; }
        public bool SeenWhatsNew32 { get; set; }
        public string LastWhatsNewVersion { get; set; } = "";
        public bool ConfirmCloseActiveTerminals { get; set; } = true;
        // ConsoleZ is an external terminal host. Keep its windows alive by
        // default when the NetOps workspace itself is closed.
        public bool KeepConsoleZWindowsOpenOnExit { get; set; } = true;
        public bool ShowTerminalQuickSelector { get; set; } = true;
        public bool StripTerminalPromptsOnPaste { get; set; } = true;
        // ACLI itself enforces this timer during the initial device login.
        public int AcliLoginTimeoutSeconds { get; set; } = 45;
        public bool ShowCurrentAcliComponents { get; set; } = true;
        public int PingIntervalSeconds { get; set; } = 1;
        public int PingIntervalMilliseconds { get; set; } = 1000;
        // 0 keeps the adaptive timeout derived from the selected ping interval.
        public int PingTimeoutMilliseconds { get; set; }
        public int PingPayloadSize { get; set; } = 32;
        public bool PingDontFragment { get; set; }
        public int PingTracerouteRefreshSeconds { get; set; } = 60;
        public int PingGraphSeconds { get; set; } = 3600;
        public string PingViewMode { get; set; } = "Scrollable";
        public string PingLatencyProfile { get; set; } = "LAN";
        public int PingYellowLatencyMs { get; set; } = 50;
        public int PingOrangeLatencyMs { get; set; } = 100;
        public int PingRedLatencyMs { get; set; } = 200;
        public int PortMonitorIntervalMilliseconds { get; set; } = 1000;
        public int PortMonitorGraphSeconds { get; set; } = 3600;
        public string PortMonitorViewMode { get; set; } = "Scrollable";
        public string TopologyStatusDisplay { get; set; } = "Halo";
        public string TopologyLayout { get; set; } = "Force";
        public bool TopologyPollingEnabled { get; set; }
        public int TopologyPollingIntervalMinutes { get; set; } = 5;
        public bool TopologySshMatching { get; set; } = true;
        // 0 means unlimited. Seeds are depth 0 and their direct neighbors depth 1.
        public int TopologyDiscoveryMaxDepth { get; set; }
        public bool TopologyDiscoveryDebugLogging { get; set; }
        public string TopologyDiscoveryExcludedDeviceTypes { get; set; } = "";
        public string TopologyDiscoveryExcludedIpRanges { get; set; } = "";
        public string TopologyHiddenDevices { get; set; } = "";
        public bool TopologyGroupLargeBranches { get; set; } = true;
        public int TopologyGroupThreshold { get; set; } = 15;
        public int TopologyLargeModeThreshold { get; set; } = 350;
        public string TopologyDeviceGroupOpenMode { get; set; } = "Inline";
        public bool TopologyAnimations { get; set; } = true;
        public string TopologyLinkColorMode { get; set; } = "Type";
        public string TopologyNodeLabel { get; set; } = "Name";
        public bool TopologyShowPortLabels { get; set; } = true;
        public bool TopologyShowRemoteAreaFrames { get; set; } = true;
        public string TopologyAreaLabelMode { get; set; } = "Name";
        public string TopologyDeviceDetailsView { get; set; } = "A";
        public bool TopologyLoadDefaultOnOpen { get; set; }
        public string DefaultTopologyPath { get; set; } = "";
        public string RecentTopologyPaths { get; set; } = "";
        // Keep the first-run action bar focused on the three most common actions.
        // Existing installations retain the value stored in wpf.settings.
        public string DeviceActionBarActions { get; set; } = "Terminal,Ping,Web";
        // Classic preserves the original menu hierarchy. Categorized enables
        // Device Actions, Analysis & Diagnostics, and Configuration & Planning.
        public string ToolMenuLayout { get; set; } = "Classic";
        // Categorized is opt-in. This marker distinguishes a deliberate choice
        // from the value written while Variant 2 was temporarily the default.
        public bool ToolMenuLayoutExplicit { get; set; }
        public string PythonExecutablePath { get; set; } = "";
        public string MibBrowserMibFolder { get; set; } = "";
        public bool MibBrowserLoadFolderOnStart { get; set; } = true;
        public int MibBrowserTimeoutMilliseconds { get; set; } = 3000;

        public static AppSettings Load()
        {
            var value = new AppSettings();
            if (!File.Exists(FileName)) return value;
            value.AccentColor = "Blue";
            var hasPingIntervalMilliseconds=false;
            foreach (var line in File.ReadAllLines(FileName))
            {
                var parts = line.Split(new[] { '=' }, 2); if (parts.Length != 2) continue;
                if(parts[0]=="TerminalLoggingEnabled"){value.TerminalLoggingEnabled=Bool(parts[1]);continue;}
                if(parts[0]=="TerminalVtDiagnosticLoggingEnabled"){value.TerminalVtDiagnosticLoggingEnabled=Bool(parts[1]);continue;}
                if(parts[0]=="TerminalLogDirectory"){value.TerminalLogDirectory=parts[1];continue;}
                if(parts[0]=="TerminalLogPattern"){value.TerminalLogPattern=parts[1] == @"{SessionName}\{Date}\{IP}_{Time}_{SessionId}.log" ? TerminalTrafficLog.DefaultPattern : parts[1];continue;}
                if(parts[0]=="AccentColor"){value.AccentColor=string.Equals(parts[1],"Purple",StringComparison.OrdinalIgnoreCase)?"Purple":"Blue";continue;}
                if(parts[0]=="UpdatePackagePreference"){value.UpdatePackagePreference=new[]{"Current","SelfContained","FrameworkDependent"}.Contains(parts[1],StringComparer.OrdinalIgnoreCase)?parts[1]:"Current";continue;}
                if(parts[0]=="PingIntervalMilliseconds"){if(int.TryParse(parts[1],out var milliseconds)){value.PingIntervalMilliseconds=Math.Max(100,milliseconds);hasPingIntervalMilliseconds=true;}continue;}
                if(parts[0]=="PingTimeoutMilliseconds"){if(int.TryParse(parts[1],out var timeout))value.PingTimeoutMilliseconds=Math.Max(0,Math.Min(60000,timeout));continue;}
                if(parts[0]=="PingPayloadSize"){if(int.TryParse(parts[1],out var payloadSize))value.PingPayloadSize=Math.Max(0,Math.Min(65500,payloadSize));continue;}
                if(parts[0]=="PingDontFragment"){value.PingDontFragment=Bool(parts[1]);continue;}
                if(parts[0]=="PingTracerouteRefreshSeconds"){if(int.TryParse(parts[1],out var traceRefresh))value.PingTracerouteRefreshSeconds=Math.Max(30,Math.Min(3600,traceRefresh));continue;}
                if(parts[0]=="PortMonitorIntervalMilliseconds"){if(int.TryParse(parts[1],out var portInterval))value.PortMonitorIntervalMilliseconds=Math.Max(250,Math.Min(60000,portInterval));continue;}
                if(parts[0]=="PortMonitorGraphSeconds"){if(int.TryParse(parts[1],out var portGraph))value.PortMonitorGraphSeconds=Math.Max(0,portGraph);continue;}
                if(parts[0]=="PortMonitorViewMode"){value.PortMonitorViewMode=string.Equals(parts[1],"FitAll",StringComparison.OrdinalIgnoreCase)?"FitAll":"Scrollable";continue;}
                if(parts[0]=="TopologyStatusDisplay"){value.TopologyStatusDisplay=new[]{"Halo","Dot","Label"}.Contains(parts[1],StringComparer.OrdinalIgnoreCase)?parts[1]:"Halo";continue;}
                if(parts[0]=="TopologyLayout"){value.TopologyLayout=new[]{"Force","Orthogonal","Radial","Tree","Matrix"}.Contains(parts[1],StringComparer.OrdinalIgnoreCase)?parts[1]:"Force";continue;}
                if(parts[0]=="TopologyPollingIntervalMinutes"){if(int.TryParse(parts[1],out var minutes))value.TopologyPollingIntervalMinutes=Math.Max(1,Math.Min(60,minutes));continue;}
                if(parts[0]=="TopologyLinkColorMode"){value.TopologyLinkColorMode=string.Equals(parts[1],"Speed",StringComparison.OrdinalIgnoreCase)?"Speed":"Type";continue;}
                if(parts[0]=="TopologyNodeLabel"){value.TopologyNodeLabel=string.Equals(parts[1],"IP",StringComparison.OrdinalIgnoreCase)?"IP":"Name";continue;}
                if(parts[0]=="TopologyPollingEnabled"){value.TopologyPollingEnabled=Bool(parts[1]);continue;}
                if(parts[0]=="TopologySshMatching"){value.TopologySshMatching=Bool(parts[1]);continue;}
                if(parts[0]=="TopologyDiscoveryMaxDepth"){if(int.TryParse(parts[1],out var depth))value.TopologyDiscoveryMaxDepth=Math.Max(0,Math.Min(32,depth));continue;}
                if(parts[0]=="TopologyDiscoveryDebugLogging"){value.TopologyDiscoveryDebugLogging=Bool(parts[1]);continue;}
                if(parts[0]=="TopologyDiscoveryExcludedDeviceTypes"){value.TopologyDiscoveryExcludedDeviceTypes=parts[1]??"";continue;}
                if(parts[0]=="TopologyDiscoveryExcludedIpRanges"){value.TopologyDiscoveryExcludedIpRanges=parts[1]??"";continue;}
                if(parts[0]=="TopologyHiddenDevices"){value.TopologyHiddenDevices=parts[1]??"";continue;}
                if(parts[0]=="TopologyGroupLargeBranches"){value.TopologyGroupLargeBranches=Bool(parts[1]);continue;}
                if(parts[0]=="TopologyDeviceGroupOpenMode"){value.TopologyDeviceGroupOpenMode=string.Equals(parts[1],"Window",StringComparison.OrdinalIgnoreCase)?"Window":"Inline";continue;}
                if(parts[0]=="TopologyGroupThreshold"){if(int.TryParse(parts[1],out var threshold))value.TopologyGroupThreshold=Math.Max(3,Math.Min(500,threshold));continue;}
                if(parts[0]=="TopologyLargeModeThreshold"){if(int.TryParse(parts[1],out var threshold))value.TopologyLargeModeThreshold=Math.Max(20,Math.Min(5000,threshold));continue;}
                if(parts[0]=="TopologyAnimations"){value.TopologyAnimations=Bool(parts[1]);continue;}
                if(parts[0]=="TopologyShowPortLabels"){value.TopologyShowPortLabels=Bool(parts[1]);continue;}
                if(parts[0]=="TopologyShowRemoteAreaFrames"){value.TopologyShowRemoteAreaFrames=Bool(parts[1]);continue;}
                if(parts[0]=="TopologyAreaLabelMode"){value.TopologyAreaLabelMode=parts[1];continue;}
                if(parts[0]=="TopologyDeviceDetailsView"){value.TopologyDeviceDetailsView=new[]{"A","B","C"}.Contains(parts[1],StringComparer.OrdinalIgnoreCase)?parts[1]:"A";continue;}
                if(parts[0]=="DefaultTopologyPath"){value.DefaultTopologyPath=parts[1];continue;}
                if(parts[0]=="RecentTopologyPaths"){value.RecentTopologyPaths=parts[1]??"";continue;}
                if(parts[0]=="TopologyLoadDefaultOnOpen"){value.TopologyLoadDefaultOnOpen=Bool(parts[1]);continue;}
                if(parts[0]=="StartWindowsMaximized"){value.StartWindowsMaximized=Bool(parts[1]);continue;}
                if(parts[0]=="LastWhatsNewVersion"){value.LastWhatsNewVersion=parts[1]??"";continue;}
                if(parts[0]=="DeviceActionBarActions"){value.DeviceActionBarActions=parts[1]??"";continue;}
                if(parts[0]=="ToolMenuLayout"){value.ToolMenuLayout=string.Equals(parts[1],"Classic",StringComparison.OrdinalIgnoreCase)?"Classic":"Categorized";continue;}
                if(parts[0]=="ToolMenuLayoutExplicit"){value.ToolMenuLayoutExplicit=Bool(parts[1]);continue;}
                if(parts[0]=="PythonExecutablePath"){value.PythonExecutablePath=parts[1]??"";continue;}
                if(parts[0]=="MibBrowserMibFolder"){value.MibBrowserMibFolder=parts[1]??"";continue;}
                if(parts[0]=="MibBrowserLoadFolderOnStart"){value.MibBrowserLoadFolderOnStart=Bool(parts[1]);continue;}
                if(parts[0]=="MibBrowserTimeoutMilliseconds"){if(int.TryParse(parts[1],out var mibTimeout))value.MibBrowserTimeoutMilliseconds=Math.Max(100,Math.Min(120000,mibTimeout));continue;}
                if(parts[0]=="KeepConsoleZWindowsOpenOnExit"){value.KeepConsoleZWindowsOpenOnExit=Bool(parts[1]);continue;}
                if(parts[0]=="AcliLoginTimeoutSeconds"){if(int.TryParse(parts[1],out var loginTimeout))value.AcliLoginTimeoutSeconds=Math.Max(10,Math.Min(300,loginTimeout));continue;}
                if(parts[0]=="SessionTreeSortMode"){value.SessionTreeSortMode=NormalizeSessionTreeSortMode(parts[1]);continue;}
                switch (parts[0]) { case "DataRoot": value.DataRoot = parts[1]; break; case "DefaultMode": value.DefaultMode = parts[1]; break; case "DefaultProtocol": value.DefaultProtocol = parts[1]; break; case "KeepQuickLaunchOpen": value.KeepQuickLaunchOpen = Bool(parts[1]); break; case "DoubleClickAction": value.DoubleClickAction=parts[1];break;case "SerialBaudRate":value.SerialBaudRate=parts[1];break;case "RdpResolution":value.RdpResolution=parts[1];break;case "RdpEngine":value.RdpEngine=parts[1];break;case "LogLevel":value.LogLevel=parts[1];break;case "CheckUpdates":value.CheckUpdates=Bool(parts[1]);break;case "UpdateChannel":value.UpdateChannel=string.Equals(parts[1],"Beta",StringComparison.OrdinalIgnoreCase)?"Beta":"Stable";break;case "SaveXiqCredentials":value.SaveXiqCredentials=Bool(parts[1]);break;case "XiqSyncSnmpCredentials":value.XiqSyncSnmpCredentials=Bool(parts[1]);break;case "SecureCrtSupportedOnly":value.SecureCrtSupportedOnly=Bool(parts[1]);break;case "XiqClearSessions":value.XiqClearSessions=Bool(parts[1]);break;case "XiqPreserveSessionPreferences":value.XiqPreserveSessionPreferences=Bool(parts[1]);break;case "FabricNavigatorClearSessions":value.FabricNavigatorClearSessions=Bool(parts[1]);break;case "FabricNavigatorPreserveSessionPreferences":value.FabricNavigatorPreserveSessionPreferences=Bool(parts[1]);break;case "FabricNavigatorSyncSnmpCredentials":value.FabricNavigatorSyncSnmpCredentials=Bool(parts[1]);break;case "XiqIgnoreFamily":value.XiqIgnoreFamily=Bool(parts[1]);break;case "XiqIgnoreFamilyList":value.XiqIgnoreFamilyList=parts[1];break;case "ContainingWindows":value.ContainingWindows=parts[1];break;case "DarkMode":value.DarkMode=Bool(parts[1]);break;case "Language":value.Language=parts[1];break;case "TreeStartupState":value.TreeStartupState=parts[1];break;case "TerminalEngine":value.TerminalEngine=parts[1];break;case "TerminalLightPalette":value.TerminalLightPalette=parts[1];break;case "TerminalDarkPalette":value.TerminalDarkPalette=parts[1];break;case "SeenWhatsNew31":value.SeenWhatsNew31=Bool(parts[1]);break;case "SeenWhatsNew32":value.SeenWhatsNew32=Bool(parts[1]);break;case "ConfirmCloseActiveTerminals":value.ConfirmCloseActiveTerminals=Bool(parts[1]);break;case "ShowTerminalQuickSelector":value.ShowTerminalQuickSelector=Bool(parts[1]);break;case "StripTerminalPromptsOnPaste":value.StripTerminalPromptsOnPaste=Bool(parts[1]);break;case "ShowCurrentAcliComponents":value.ShowCurrentAcliComponents=Bool(parts[1]);break;case "PingIntervalSeconds":if(int.TryParse(parts[1],out var pingInterval))value.PingIntervalSeconds=pingInterval;break;case "PingGraphSeconds":if(int.TryParse(parts[1],out var pingGraph))value.PingGraphSeconds=pingGraph;break;case "PingViewMode":value.PingViewMode=string.Equals(parts[1],"FitAll",StringComparison.OrdinalIgnoreCase)?"FitAll":"Scrollable";break;case "PingLatencyProfile":value.PingLatencyProfile=new[]{"LAN","WAN","Custom"}.Contains(parts[1],StringComparer.OrdinalIgnoreCase)?parts[1]:"LAN";break;case "PingYellowLatencyMs":if(int.TryParse(parts[1],out var pingYellow))value.PingYellowLatencyMs=pingYellow;break;case "PingOrangeLatencyMs":if(int.TryParse(parts[1],out var pingOrange))value.PingOrangeLatencyMs=pingOrange;break;case "PingRedLatencyMs":if(int.TryParse(parts[1],out var pingRed))value.PingRedLatencyMs=pingRed;break; }
            }
            if(!hasPingIntervalMilliseconds)value.PingIntervalMilliseconds=Math.Max(100,value.PingIntervalSeconds*1000);
            if(!value.ToolMenuLayoutExplicit)value.ToolMenuLayout="Classic";
            if(string.Equals(value.TerminalEngine,"Native",StringComparison.OrdinalIgnoreCase))value.TerminalEngine="Integrated";
            return value;
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            File.WriteAllLines(FileName, new[] { "DataRoot=" + DataRoot, "DefaultMode=" + DefaultMode, "DefaultProtocol=" + DefaultProtocol, "KeepQuickLaunchOpen=" + KeepQuickLaunchOpen,"DoubleClickAction="+DoubleClickAction,"SerialBaudRate="+SerialBaudRate,"RdpResolution="+RdpResolution,"RdpEngine="+RdpEngine,"LogLevel="+LogLevel,"CheckUpdates="+CheckUpdates,"UpdateChannel="+UpdateChannel,"SaveXiqCredentials="+SaveXiqCredentials,"XiqSyncSnmpCredentials="+XiqSyncSnmpCredentials,"SecureCrtSupportedOnly="+SecureCrtSupportedOnly,"XiqClearSessions="+XiqClearSessions,"XiqPreserveSessionPreferences="+XiqPreserveSessionPreferences,"FabricNavigatorClearSessions="+FabricNavigatorClearSessions,"FabricNavigatorPreserveSessionPreferences="+FabricNavigatorPreserveSessionPreferences,"FabricNavigatorSyncSnmpCredentials="+FabricNavigatorSyncSnmpCredentials,"XiqIgnoreFamily="+XiqIgnoreFamily,"XiqIgnoreFamilyList="+XiqIgnoreFamilyList,"ContainingWindows="+ContainingWindows,"DarkMode="+DarkMode,"Language="+Language,"TreeStartupState="+TreeStartupState,"TerminalEngine="+TerminalEngine,"TerminalLightPalette="+TerminalLightPalette,"TerminalDarkPalette="+TerminalDarkPalette,"SeenWhatsNew31="+SeenWhatsNew31,"SeenWhatsNew32="+SeenWhatsNew32,"ConfirmCloseActiveTerminals="+ConfirmCloseActiveTerminals,"ShowTerminalQuickSelector="+ShowTerminalQuickSelector,"StripTerminalPromptsOnPaste="+StripTerminalPromptsOnPaste,"ShowCurrentAcliComponents="+ShowCurrentAcliComponents,"PingIntervalSeconds="+PingIntervalSeconds,"PingGraphSeconds="+PingGraphSeconds,"PingViewMode="+PingViewMode,"PingLatencyProfile="+PingLatencyProfile,"PingYellowLatencyMs="+PingYellowLatencyMs,"PingOrangeLatencyMs="+PingOrangeLatencyMs,"PingRedLatencyMs="+PingRedLatencyMs });
            File.AppendAllLines(FileName,new[]{"TerminalLoggingEnabled="+TerminalLoggingEnabled,"TerminalVtDiagnosticLoggingEnabled="+TerminalVtDiagnosticLoggingEnabled,"TerminalLogDirectory="+TerminalLogDirectory,"TerminalLogPattern="+TerminalLogPattern});
            File.AppendAllLines(FileName,new[]{"KeepConsoleZWindowsOpenOnExit="+KeepConsoleZWindowsOpenOnExit,"AcliLoginTimeoutSeconds="+Math.Max(10,Math.Min(300,AcliLoginTimeoutSeconds))});
            File.AppendAllLines(FileName,new[]{"SessionTreeSortMode="+NormalizeSessionTreeSortMode(SessionTreeSortMode)});
            File.AppendAllLines(FileName,new[]{"DeviceActionBarActions="+(DeviceActionBarActions??"")});
            File.AppendAllLines(FileName,new[]{"ToolMenuLayout="+(string.Equals(ToolMenuLayout,"Classic",StringComparison.OrdinalIgnoreCase)?"Classic":"Categorized"),"ToolMenuLayoutExplicit="+ToolMenuLayoutExplicit,"PythonExecutablePath="+(PythonExecutablePath??"")});
            File.AppendAllLines(FileName,new[]{"MibBrowserMibFolder="+(MibBrowserMibFolder??""),"MibBrowserLoadFolderOnStart="+MibBrowserLoadFolderOnStart,"MibBrowserTimeoutMilliseconds="+Math.Max(100,Math.Min(120000,MibBrowserTimeoutMilliseconds))});
            File.AppendAllLines(FileName,new[]{"AccentColor="+AccentColor,"UpdatePackagePreference="+UpdatePackagePreference,"PingIntervalMilliseconds="+PingIntervalMilliseconds,"PingTimeoutMilliseconds="+PingTimeoutMilliseconds,"PingPayloadSize="+Math.Max(0,Math.Min(65500,PingPayloadSize)),"PingDontFragment="+PingDontFragment,"PingTracerouteRefreshSeconds="+Math.Max(30,Math.Min(3600,PingTracerouteRefreshSeconds)),"PortMonitorIntervalMilliseconds="+PortMonitorIntervalMilliseconds,"PortMonitorGraphSeconds="+PortMonitorGraphSeconds,"PortMonitorViewMode="+PortMonitorViewMode,"TopologyStatusDisplay="+TopologyStatusDisplay,"TopologyLayout="+TopologyLayout,"TopologyPollingEnabled="+TopologyPollingEnabled,"TopologyPollingIntervalMinutes="+TopologyPollingIntervalMinutes,"TopologySshMatching="+TopologySshMatching,"TopologyDiscoveryMaxDepth="+Math.Max(0,TopologyDiscoveryMaxDepth),"TopologyDiscoveryExcludedDeviceTypes="+(TopologyDiscoveryExcludedDeviceTypes??""),"TopologyDiscoveryExcludedIpRanges="+(TopologyDiscoveryExcludedIpRanges??""),"TopologyHiddenDevices="+(TopologyHiddenDevices??""),"TopologyGroupLargeBranches="+TopologyGroupLargeBranches,"TopologyGroupThreshold="+Math.Max(3,TopologyGroupThreshold),"TopologyLargeModeThreshold="+Math.Max(20,Math.Min(5000,TopologyLargeModeThreshold)),"TopologyDeviceGroupOpenMode="+(string.Equals(TopologyDeviceGroupOpenMode,"Window",StringComparison.OrdinalIgnoreCase)?"Window":"Inline"),"TopologyAnimations="+TopologyAnimations,"TopologyLinkColorMode="+TopologyLinkColorMode,"TopologyNodeLabel="+TopologyNodeLabel,"TopologyShowPortLabels="+TopologyShowPortLabels,"TopologyShowRemoteAreaFrames="+TopologyShowRemoteAreaFrames,"TopologyAreaLabelMode="+(TopologyAreaLabelMode??"Name"),"TopologyDeviceDetailsView="+TopologyDeviceDetailsView,"TopologyLoadDefaultOnOpen="+TopologyLoadDefaultOnOpen,"DefaultTopologyPath="+(DefaultTopologyPath??""),"RecentTopologyPaths="+(RecentTopologyPaths??"")});

            File.AppendAllLines(FileName,new[]{"TopologyDiscoveryDebugLogging="+TopologyDiscoveryDebugLogging,"StartWindowsMaximized="+StartWindowsMaximized,"LastWhatsNewVersion="+(LastWhatsNewVersion??"")});
        }
        private static string NormalizeSessionTreeSortMode(string value)
        {
            return new[]
            {
                "FoldersFirstNameAscending", "FoldersFirstNameDescending",
                "SessionsFirstNameAscending", "SessionsFirstNameDescending",
                "MixedNameAscending", "MixedNameDescending",
                "FoldersFirstIpAddress", "FoldersFirstDeviceType", "FoldersFirstLocation", "Manual"
            }.Contains(value, StringComparer.OrdinalIgnoreCase)
                ? value
                : "FoldersFirstNameAscending";
        }
        private static bool Bool(string value){bool.TryParse(value,out var result);return result;}
    }
}
