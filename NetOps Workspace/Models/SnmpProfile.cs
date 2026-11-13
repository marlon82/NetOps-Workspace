namespace ACLISessionManager.Wpf.Models
{
    public sealed class SnmpProfile
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Version { get; set; } = "SNMPv3";
        public string Community { get; set; }
        public string UserName { get; set; }
        public string SecurityLevel { get; set; } = "authPriv";
        public string AuthenticationProtocol { get; set; } = "SHA-256";
        public string AuthenticationPassword { get; set; }
        public string PrivacyProtocol { get; set; } = "AES-256";
        public string PrivacyPassword { get; set; }
        public string SynchronizationSource { get; set; }
        public string SynchronizationId { get; set; }
        public bool UseForDiscovery { get; set; } = true;
        public override string ToString() => Name;
    }
}
