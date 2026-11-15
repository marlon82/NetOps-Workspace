using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;

namespace NetOps.Workspace
{
    public partial class App : Application
    {
        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(uint eventId,uint flags,IntPtr item1,IntPtr item2);

        private string startupUpdateError;
        protected override void OnStartup(StartupEventArgs e)
        {
            BootstrapLog("WPF startup entered. Version=" + (typeof(App).Assembly.GetName().Version?.ToString() ?? "unknown") + "; Executable=" + (Environment.ProcessPath ?? "unknown"));
            // Some Windows/RDP graphics-driver combinations leave the WPF client area entirely
            // white although the visual tree is loaded. Software composition is reliable for this
            // UI and avoids that driver-dependent failure in the portable single-file build.
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            if (e.Args.Length >= 3 && string.Equals(e.Args[0], "--install-acli-helper", StringComparison.OrdinalIgnoreCase))
            {
                base.OnStartup(e); ShutdownMode = ShutdownMode.OnExplicitShutdown; InstallAcliAndProtectSessionManagerAsync(e.Args[1], e.Args[2]); return;
            }
            if(e.Args.Length>=3&&string.Equals(e.Args[0],"--remove-legacy",StringComparison.OrdinalIgnoreCase))RemoveLegacyExecutable(e.Args[1],e.Args[2]);
            if (e.Args.Length >= 3 && string.Equals(e.Args[0], "--apply-update", StringComparison.OrdinalIgnoreCase))
            {
                base.OnStartup(e); ShutdownMode = ShutdownMode.OnExplicitShutdown; ApplyUpdateAndRestartAsync(e.Args[1], e.Args[2],e.Args.Length>=4?e.Args[3]:""); return;
            }
            if(e.Args.Length>=2&&string.Equals(e.Args[0],"--update-failed",StringComparison.OrdinalIgnoreCase))
            {
                try{startupUpdateError=System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(e.Args[1]));}catch{startupUpdateError=e.Args[1];}
            }
            if(TryStartLegacyExecutableMigration()){base.OnStartup(e);Shutdown();return;}
            Services.AppSettings settings;
            try
            {
                settings = Services.AppSettings.Load();
                BootstrapLog("Application settings loaded. EmbeddedACLI=" + Services.EmbeddedAcliRuntimeService.HasEmbeddedRuntime + "; DetectedACLI=" + (Services.AcliInstallationService.FindFolder() ?? "none"));
            }
            catch(Exception ex)
            {
                BootstrapLog("Loading application settings failed: " + ex);
                MessageBox.Show("NetOps Workspace could not load its application settings.\n\n" + ex.Message + "\n\nStartup log:\n" + BootstrapLogPath, "NetOps Workspace", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(-1);
                return;
            }
            Services.LocalizationService.SetLanguage(settings.Language);
            if (settings.DarkMode) Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri("Themes/Dark.xaml", UriKind.Relative) };
            Services.AccentThemeService.Apply(settings);
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, args) =>
            {
                // Loaded is raised for every element in the window's visual tree. Applying the
                // theme/localization for each descendant repeatedly blocks the first render on
                // large session trees. Only handle the Window's own Loaded notification.
                if (sender is Window window && ReferenceEquals(args.OriginalSource, window))
                {
                    Services.AdaptiveWindowSizing.Apply(window);
                    Services.WindowPlacementStore.Attach(window);
                    ThemeWindowManager.Apply(window);
                    // The MIB browser localizes itself. Walking its complete, explicitly built MIB
                    // tree here may visit more than 14,000 controls and competes with later theme
                    // updates on the UI thread.
                    if (window is not SnmpMibBrowser.MainWindow)
                        window.Dispatcher.BeginInvoke(new Action(() => Services.LocalizationService.Apply(window)), System.Windows.Threading.DispatcherPriority.ContextIdle);
                }
            }));
            EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ContextMenu), System.Windows.Controls.ContextMenu.OpenedEvent, new RoutedEventHandler((sender, args) => Services.LocalizationService.Apply((DependencyObject)sender)));
            EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ToolTip), System.Windows.Controls.ToolTip.OpenedEvent, new RoutedEventHandler((sender, args) => Services.LocalizationService.Apply((DependencyObject)sender)));
            EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.ToolTipOpeningEvent, new System.Windows.Controls.ToolTipEventHandler((sender, args) => Services.LocalizationService.ApplyToolTip(sender as FrameworkElement)));
            EventManager.RegisterClassHandler(typeof(System.Windows.Controls.DataGrid), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, args) => Services.LocalizationService.ApplyDataGridColumns(sender as System.Windows.Controls.DataGrid)));
            DispatcherUnhandledException += (sender, args) => { LogCrash("Dispatcher", args.Exception); ModernMessageWindow.ShowMessage(Current.MainWindow, Services.LocalizationService.Text("Unexpected error"), args.Exception.Message, ModernMessageKind.Error); args.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (sender, args) => LogCrash("AppDomain fatal", args.ExceptionObject as Exception);
            TaskScheduler.UnobservedTaskException += (sender, args) => { LogCrash("Background task", args.Exception); args.SetObserved(); };
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            base.OnStartup(e);
            if (e.Args.Any(arg => string.Equals(arg, "--unlock-relay-access", StringComparison.OrdinalIgnoreCase) || string.Equals(arg, "--configure-relay-access", StringComparison.OrdinalIgnoreCase))) { Shutdown(); return; }
            Exit += (_, __) => { Services.ApplicationLifetimeService.TerminateOwnedProcesses(); Services.RelayTcpBridge.CloseAll(); };
            CompleteStartupAsync();
        }

        private async void InstallAcliAndProtectSessionManagerAsync(string installer, string sessionManagerExe)
        {
            var exitCode = 0;
            try { await Services.AcliInstallationService.RunElevatedInstallerHelperAsync(installer, sessionManagerExe); }
            catch (Exception ex) { exitCode = 1; LogCrash("ACLI installation helper", ex); }
            Shutdown(exitCode);
        }

        private async void ApplyUpdateAndRestartAsync(string processIdText, string targetExe,string legacyExe)
        {
            var sourceExe = Environment.ProcessPath;
            var logFolder = Services.NetOpsDataPath.Root;
            var logFile = Path.Combine(logFolder, "update.log");
            try
            {
                Directory.CreateDirectory(logFolder);
                if (!int.TryParse(processIdText, out var processId) || string.IsNullOrWhiteSpace(sourceExe) || string.IsNullOrWhiteSpace(targetExe)) throw new InvalidOperationException("Invalid updater arguments.");
                File.AppendAllText(logFile,DateTime.Now.ToString("O")+" Update helper started. Source="+sourceExe+", Target="+targetExe+", PID="+processId+Environment.NewLine);
                await Task.Run(() =>
                {
                try { using var oldProcess = Process.GetProcessById(processId); if(!oldProcess.WaitForExit(120000))throw new TimeoutException("The previous NetOps Workspace process did not exit within 120 seconds."); } catch (ArgumentException) { }
                    var targetFolder = Path.GetDirectoryName(targetExe); Directory.CreateDirectory(targetFolder);
                    Exception lastError = null;
                    for (var attempt = 0; attempt < 60; attempt++)
                    {
                        try
                        {
                            File.AppendAllText(logFile,DateTime.Now.ToString("O")+" Replacement attempt "+(attempt+1)+Environment.NewLine);
                            File.Copy(sourceExe,targetExe,true);
                            var sourceInfo=new FileInfo(sourceExe);var targetInfo=new FileInfo(targetExe);if(!targetInfo.Exists||targetInfo.Length!=sourceInfo.Length)throw new IOException("The copied update file failed size verification.");
                            if(!string.IsNullOrWhiteSpace(legacyExe)&&!string.Equals(legacyExe,targetExe,StringComparison.OrdinalIgnoreCase))
                            {
                                UpdateLegacyShortcuts(legacyExe,targetExe);
                                if(File.Exists(legacyExe))File.Delete(legacyExe);
                            }
                            Process.Start(new ProcessStartInfo(targetExe) { UseShellExecute = true, WorkingDirectory = targetFolder });
                            File.AppendAllText(logFile, DateTime.Now.ToString("O") + " Update installed successfully: " + targetExe + Environment.NewLine);
                            return;
                        }
                        catch (Exception ex) { lastError = ex; File.AppendAllText(logFile,DateTime.Now.ToString("O")+" Replacement attempt failed: "+ex+Environment.NewLine);System.Threading.Thread.Sleep(500); }
                    }
                    throw new IOException("The application file could not be replaced after 60 attempts.", lastError);
                });
            }
            catch (Exception ex)
            {
                try { Directory.CreateDirectory(logFolder); File.AppendAllText(logFile, DateTime.Now.ToString("O") + " Update failed" + Environment.NewLine + ex + Environment.NewLine); } catch { }
                try { if (File.Exists(targetExe)){var encoded=Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(ex.Message));Process.Start(new ProcessStartInfo(targetExe){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(targetExe),Arguments="--update-failed \""+encoded+"\""});} } catch { }
            }
            finally { Shutdown(); }
        }

        private bool TryStartLegacyExecutableMigration()
        {
            try
            {
                var current=Environment.ProcessPath;if(string.IsNullOrWhiteSpace(current)||!string.Equals(Path.GetFileName(current),"ACLI Session Manager.exe",StringComparison.OrdinalIgnoreCase))return false;
                var target=Path.Combine(Path.GetDirectoryName(current),"NetOps Workspace.exe");File.Copy(current,target,true);UpdateLegacyShortcuts(current,target);
                var arguments="--remove-legacy \""+Environment.ProcessId+"\" \""+current.Replace("\"","\\\"")+"\"";Process.Start(new ProcessStartInfo(target){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(target),Arguments=arguments});return true;
            }
            catch(Exception ex){LogCrash("Legacy executable migration",ex);return false;}
        }

        private static void RemoveLegacyExecutable(string processIdText,string legacyExe)
        {
            try
            {
                if(int.TryParse(processIdText,out var processId)){try{using var oldProcess=Process.GetProcessById(processId);oldProcess.WaitForExit(120000);}catch(ArgumentException){}}
                if(!string.IsNullOrWhiteSpace(legacyExe)&&File.Exists(legacyExe)&&!string.Equals(legacyExe,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))File.Delete(legacyExe);
            }
            catch(Exception ex){LogCrash("Removing legacy executable",ex);}
        }

        private static void UpdateLegacyShortcuts(string legacyExe,string targetExe)
        {
            if(string.IsNullOrWhiteSpace(legacyExe)||string.IsNullOrWhiteSpace(targetExe))return;
            var pinnedRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Microsoft","Internet Explorer","Quick Launch","User Pinned");
            var roots=new[]{Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),pinnedRoot};
            var changed=false;
            foreach(var root in roots.Where(path=>!string.IsNullOrWhiteSpace(path)&&Directory.Exists(path)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var shellType=Type.GetTypeFromProgID("WScript.Shell");if(shellType==null)continue;dynamic shell=Activator.CreateInstance(shellType);
                    foreach(var file in Directory.EnumerateFiles(root,"*.lnk",SearchOption.AllDirectories))
                    {
                        try
                        {
                            dynamic shortcut=shell.CreateShortcut(file);var shortcutTarget=(string)shortcut.TargetPath;
                            if(!string.Equals(Path.GetFullPath(shortcutTarget??""),Path.GetFullPath(legacyExe),StringComparison.OrdinalIgnoreCase))continue;
                            shortcut.TargetPath=targetExe;shortcut.WorkingDirectory=Path.GetDirectoryName(targetExe);shortcut.IconLocation=targetExe+",0";shortcut.Save();changed=true;
                        }
                        catch{}
                    }
                }
                catch(Exception ex){LogCrash("Updating legacy shortcuts",ex);}
            }
            if(changed)try{SHChangeNotify(0x08000000,0,IntPtr.Zero,IntPtr.Zero);}catch{}
        }

        private async void CompleteStartupAsync()
        {
            BootstrapLog("Completing application startup.");
            MigrationProgressWindow progressWindow = null;
            try
            {
                if(Services.ProfileRepository.NeedsStorageMigration)
                {
                    progressWindow=new MigrationProgressWindow(ProfileMigrationText("Profile storage migration","Profilspeicher-Migration","Migration du stockage des profils","Migración del almacenamiento de perfiles"),ProfileMigrationText("Securing connection profiles","Verbindungsprofile werden geschützt","Sécurisation des profils de connexion","Protegiendo perfiles de conexión"),ProfileMigrationText("The legacy profile files are being backed up and migrated.","Die alten Profildateien werden gesichert und migriert.","Les anciens fichiers de profils sont sauvegardés et migrés.","Se están respaldando y migrando los archivos de perfiles antiguos."));progressWindow.Show();progressWindow.Activate();progressWindow.Focus();
                    var profileMigration=await Task.Run(()=>Services.ProfileRepository.MigrateLegacyStorage());progressWindow.CloseWhenComplete();progressWindow=null;
                    var summary=string.Format(ProfileMigrationText("{0} profiles were migrated successfully to the encrypted Profiles.secure file.\n\nBackup:\n{1}","{0} Profile wurden erfolgreich in die verschlüsselte Datei Profiles.secure migriert.\n\nSicherung:\n{1}","{0} profils ont été migrés vers le fichier chiffré Profiles.secure.\n\nSauvegarde :\n{1}","{0} perfiles se migraron al archivo cifrado Profiles.secure.\n\nCopia de seguridad:\n{1}"),profileMigration.Profiles,profileMigration.BackupFile);
                    ModernMessageWindow.ShowMessage(null,ProfileMigrationText("Profile migration completed","Profilmigration abgeschlossen","Migration des profils terminée","Migración de perfiles completada"),summary);
                }
                if (Services.PasswordMigrationService.NeedsMigration())
                {
                    var migrate = ModernMessageWindow.Confirm(null, Services.LocalizationService.Text("Password migration required"), Services.LocalizationService.Format("MigrationRequired"), Services.LocalizationService.Text("Migrate"));
                    if (migrate)
                    {
                        progressWindow = new MigrationProgressWindow(); progressWindow.Show(); progressWindow.Activate(); progressWindow.Focus();
                        var progress = new Progress<string>(progressWindow.UpdateStatus);
                        var migration = await Task.Run(() => Services.PasswordMigrationService.Run(progress));
                        progressWindow.CloseWhenComplete(); progressWindow = null;
                        ModernMessageWindow.ShowMessage(null, Services.LocalizationService.Text("Password migration successful"), Services.LocalizationService.Format("MigrationSummary", migration.BackupFile, migration.TotalSessions, migration.MigratedSessions, migration.TotalProfiles, migration.MigratedProfiles, migration.AlreadyProtectedProfiles, migration.MigratedXiqProfiles));
                    }
                }
            }
            catch (Exception ex)
            {
                progressWindow?.CloseWhenComplete(); LogCrash("Startup migration", ex);
                ModernMessageWindow.ShowMessage(null, Services.LocalizationService.Text("Password migration"), Services.LocalizationService.Format("MigrationFailed", ex.Message), ModernMessageKind.Error);
            }
            try
            {
                var window = new MainWindow(); MainWindow = window; ShutdownMode = ShutdownMode.OnMainWindowClose; window.Show();BootstrapLog("Main window shown successfully.");
                if(!string.IsNullOrWhiteSpace(startupUpdateError))ModernMessageWindow.ShowMessage(window,Services.LocalizationService.Text("Update installation failed"),startupUpdateError+Environment.NewLine+Environment.NewLine+Services.NetOpsDataPath.Combine("update.log"),ModernMessageKind.Error);
                var settings=Services.AppSettings.Load();
            const string currentWhatsNewVersion="3.4.0-build-11-python-file-transfer-tftp";
                if(!string.Equals(settings.LastWhatsNewVersion,currentWhatsNewVersion,StringComparison.OrdinalIgnoreCase))
                {
                    new WhatsNew32Window{Owner=window}.ShowDialog();
                    settings.SeenWhatsNew31=true;settings.SeenWhatsNew32=true;settings.LastWhatsNewVersion=currentWhatsNewVersion;settings.Save();
                }
                _ = SerialLauncherWindow.PreloadAsync();
            }
            catch (Exception ex) { BootstrapLog("Main window startup failed: "+ex);LogCrash("Main window startup", ex); ModernMessageWindow.ShowMessage(null, Services.LocalizationService.Text("NetOps Workspace startup"), ex.Message+Environment.NewLine+Environment.NewLine+"Startup log:"+Environment.NewLine+BootstrapLogPath, ModernMessageKind.Error); Shutdown(-1); }
        }

        private static string ProfileMigrationText(string english,string german,string french,string spanish)=>Services.LocalizationService.Language switch{"de"=>german,"fr"=>french,"es"=>spanish,_=>english};

        private static void LogCrash(string area, Exception exception)
        {
            BootstrapLog(area+": "+(exception?.ToString()??"Unknown fatal error"));
            try
            {
                var folder = Services.NetOpsDataPath.Root; Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder, "log.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " - Error - " + area + ": " + (exception?.ToString() ?? "Unknown fatal error") + Environment.NewLine);
            }
            catch { }
        }

        private static string BootstrapLogPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NetOps Workspace","startup.log");
        private static void BootstrapLog(string message)
        {
            try
            {
                var path=BootstrapLogPath;Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if(File.Exists(path)&&new FileInfo(path).Length>512*1024)File.Move(path,path+".old",true);
                File.AppendAllText(path,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+" "+message+Environment.NewLine);
            }
            catch { }
        }
    }
}
