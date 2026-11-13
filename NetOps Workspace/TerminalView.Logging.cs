using System;
using System.Threading;
using System.Threading.Tasks;
using ACLISessionManager.Wpf.Services;

namespace ACLISessionManager.Wpf
{
    public partial class TerminalView
    {
        private TerminalTrafficLog trafficLog;
        private TerminalVtDiagnosticLog vtDiagnosticLog;
        private readonly SemaphoreSlim trafficGate = new SemaphoreSlim(1, 1);
        private readonly SemaphoreSlim vtDiagnosticGate = new SemaphoreSlim(1, 1);
        private bool trafficReady;
        public event Action TrafficLoggingChanged;
        public bool IsTrafficRecording => trafficLog?.IsRecording == true;
        public string TrafficLogPath => trafficLog?.FilePath;
        public bool IsVtDiagnosticRecording => vtDiagnosticLog?.IsRecording == true;
        public string VtDiagnosticLogPath => vtDiagnosticLog?.FilePath;
        public string TrafficLogError { get; private set; }
        private void InitializeTrafficLog(string title, string host, string group)
        {
            var context = new TerminalLogContext(title, host, group, DateTime.Now, Guid.NewGuid().ToString("N"));
            trafficLog = new TerminalTrafficLog(context);
            vtDiagnosticLog = new TerminalVtDiagnosticLog(context);
            trafficLog.Failed += error => Dispatcher.BeginInvoke(new Action(() => { TrafficLogError = error; TrafficLoggingChanged?.Invoke(); }));
            vtDiagnosticLog.Failed += error => Dispatcher.BeginInvoke(new Action(() => { TrafficLogError = error; TrafficLoggingChanged?.Invoke(); }));
            terminal.InputSent += text => trafficLog.Capture("TX", text);
            SettingsWindow.TerminalLoggingSettingsChanged += ApplyTrafficDefaults;
        }
        private async void ApplyTrafficDefaults()
        {
            if (!trafficReady || disposed) return;
            try
            {
                var settings = AppSettings.Load();
                await SetTrafficLoggingAsync(settings.TerminalLoggingEnabled);
                await SetVtDiagnosticLoggingAsync(settings.TerminalVtDiagnosticLoggingEnabled);
            }
            catch (Exception ex) { TrafficLogError = ex.Message; TrafficLoggingChanged?.Invoke(); }
        }
        private async Task InitializeAutomaticTrafficLogAsync()
        {
            trafficReady = true;
            try
            {
                var settings = AppSettings.Load();
                await SetTrafficLoggingAsync(settings.TerminalLoggingEnabled);
                await SetVtDiagnosticLoggingAsync(settings.TerminalVtDiagnosticLoggingEnabled);
            }
            catch (Exception ex) { TrafficLogError = ex.Message; TrafficLoggingChanged?.Invoke(); }
        }
        public async Task SetTrafficLoggingAsync(bool enabled)
        {
            await trafficGate.WaitAsync();
            try
            {
                if (enabled && !disposed)
                {
                    var settings = AppSettings.Load();
                    await trafficLog.StartAsync(settings.TerminalLogDirectory, settings.TerminalLogPattern);
                    if (disposed) await trafficLog.StopAsync();
                }
                else await trafficLog.StopAsync();
                TrafficLogError = null;
            }
            finally { trafficGate.Release(); TrafficLoggingChanged?.Invoke(); }
        }
        private async Task SetVtDiagnosticLoggingAsync(bool enabled)
        {
            await vtDiagnosticGate.WaitAsync();
            try
            {
                if (enabled && !disposed)
                {
                    var settings = AppSettings.Load();
                    await vtDiagnosticLog.StartAsync(settings.TerminalLogDirectory, settings.TerminalLogPattern);
                    if (disposed) await vtDiagnosticLog.StopAsync();
                }
                else await vtDiagnosticLog.StopAsync();
                TrafficLogError = null;
            }
            finally { vtDiagnosticGate.Release(); TrafficLoggingChanged?.Invoke(); }
        }
        private void CloseTrafficLog()
        {
            SettingsWindow.TerminalLoggingSettingsChanged -= ApplyTrafficDefaults;
            _ = SetTrafficLoggingAsync(false);
            _ = SetVtDiagnosticLoggingAsync(false);
        }
    }
}
