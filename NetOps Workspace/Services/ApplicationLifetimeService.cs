using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;

namespace ACLISessionManager.Wpf.Services
{
    /// <summary>
    /// Owns windows and processes launched by the current NetOps instance. This keeps
    /// unrelated applications out of the shutdown path while still ensuring that active
    /// sessions follow the configured shutdown policy. ConsoleZ can intentionally remain
    /// open because it is an external terminal host with an independent window lifetime.
    /// </summary>
    internal static class ApplicationLifetimeService
    {
        private sealed class OwnedProcess
        {
            public Process Process { get; init; }
            public bool IsActiveSession { get; init; }
            public bool IsConsoleZ { get; init; }
        }

        private static readonly object Sync = new();
        private static readonly List<OwnedProcess> Processes = new();

        public static bool IsShuttingDown { get; private set; }

        public static Process Register(Process process, bool isActiveSession, bool isConsoleZ = false)
        {
            if (process == null) return null;
            lock (Sync)
            {
                RemoveExitedProcesses();
                Processes.Add(new OwnedProcess { Process = process, IsActiveSession = isActiveSession, IsConsoleZ = isConsoleZ });
            }
            try
            {
                process.EnableRaisingEvents = true;
                process.Exited += (_, __) => Remove(process);
            }
            catch { }
            return process;
        }

        public static bool TryBeginMainWindowShutdown(Window owner)
        {
            if (IsShuttingDown) return true;

            var settings = AppSettings.Load();
            var activeSessions = IntegratedTerminalService.ActiveSessionCount
                + IntegratedRdpService.ActiveSessionCount
                + ActiveOwnedProcessCount(includeConsoleZ: !settings.KeepConsoleZWindowsOpenOnExit);

            if (activeSessions > 0 && settings.ConfirmCloseActiveTerminals)
            {
                var language = LocalizationService.Language;
                var title = language switch
                {
                    "de" => "NetOps Workspace schließen?",
                    "fr" => "Fermer NetOps Workspace ?",
                    "es" => "¿Cerrar NetOps Workspace?",
                    _ => "Close NetOps Workspace?"
                };
                var message = language switch
                {
                    "de" => $"Es sind noch {activeSessions} aktive Sessions geöffnet. Wenn NetOps Workspace geschlossen wird, werden diese Sessions sowie alle NetOps-Fenster beendet. Möchtest du fortfahren?",
                    "fr" => $"{activeSessions} sessions sont encore actives. La fermeture de NetOps Workspace mettra fin à ces sessions et fermera toutes les fenêtres NetOps. Voulez-vous continuer ?",
                    "es" => $"Todavía hay {activeSessions} sesiones activas. Al cerrar NetOps Workspace se finalizarán estas sesiones y se cerrarán todas las ventanas de NetOps. ¿Desea continuar?",
                    _ => $"There are still {activeSessions} active sessions. Closing NetOps Workspace will end these sessions and close all NetOps windows. Do you want to continue?"
                };
                if (!ModernMessageWindow.Confirm(owner, title, message, LocalizationService.Text("Close"), ModernMessageKind.Warning))
                    return false;
            }

            BeginForcedShutdown();
            return true;
        }

        public static void BeginForcedShutdown()
        {
            if (IsShuttingDown) return;
            IsShuttingDown = true;
            TerminateOwnedProcesses();
        }

        public static void TerminateOwnedProcesses()
        {
            List<OwnedProcess> snapshot;
            var keepConsoleZOpen = AppSettings.Load().KeepConsoleZWindowsOpenOnExit;
            lock (Sync)
            {
                RemoveExitedProcesses();
                snapshot = Processes.Where(item => !item.IsConsoleZ || !keepConsoleZOpen).ToList();
                Processes.Clear();
            }

            foreach (var item in snapshot)
            {
                try { item.Process.CloseMainWindow(); }
                catch { }
            }

            var deadline = DateTime.UtcNow.AddMilliseconds(900);
            foreach (var item in snapshot)
            {
                try
                {
                    if (!item.Process.HasExited)
                    {
                        var remaining = Math.Max(0, (int)(deadline - DateTime.UtcNow).TotalMilliseconds);
                        if (remaining > 0) item.Process.WaitForExit(remaining);
                    }
                    if (!item.Process.HasExited) item.Process.Kill(entireProcessTree: true);
                }
                catch { }
                finally { try { item.Process.Dispose(); } catch { } }
            }
        }

        private static int ActiveOwnedProcessCount(bool includeConsoleZ)
        {
            lock (Sync)
            {
                RemoveExitedProcesses();
                return Processes.Count(item => item.IsActiveSession
                    && (includeConsoleZ || !item.IsConsoleZ)
                    && IsRunning(item.Process));
            }
        }

        private static void Remove(Process process)
        {
            lock (Sync) Processes.RemoveAll(item => ReferenceEquals(item.Process, process));
            try { process.Dispose(); } catch { }
        }

        private static void RemoveExitedProcesses()
            => Processes.RemoveAll(item => !IsRunning(item.Process));

        private static bool IsRunning(Process process)
        {
            try { return process != null && !process.HasExited; }
            catch { return false; }
        }
    }
}
