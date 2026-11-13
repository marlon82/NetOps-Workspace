namespace ACLISessionManager.Wpf.Models
{
    public sealed class FabricNavigatorProfile
    {
        public string Server { get; set; }
        public string Token { get; set; }
        public string Path { get; set; }
        public string ConnectionRoute { get; set; } = "Default";
        public bool AllowUntrustedCertificate { get; set; }
        public System.DateTime? LastSyncUtc { get; set; }
        public string DisplayName => string.IsNullOrWhiteSpace(Path) ? Server : Server + " — " + Path;
        public string RouteDisplay => string.IsNullOrWhiteSpace(ConnectionRoute) || ConnectionRoute == "Default"
            ? "Default / inherit"
            : ConnectionRoute == "Direct" ? "Direct" : "Relay: " + ConnectionRoute;
    }
}
