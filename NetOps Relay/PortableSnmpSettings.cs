using System.Net;

namespace ACLISessionManager.Wpf.Services
{
    // Shared SNMP engine only needs these settings; no Windows UI, DPAPI or local profiles on Linux.
    internal sealed class AppSettings
    {
        public string DataRoot => Path.GetTempPath();
        public bool TopologyDiscoveryDebugLogging => false;
        public static AppSettings Load() => new AppSettings();
    }
    internal static class RelaySnmpGuard
    {
        public static Action<IPAddress> RequireAddress { get; set; } = _ => throw new UnauthorizedAccessException();
        public static int MaxParallel { get; set; } = 8;
    }
}
