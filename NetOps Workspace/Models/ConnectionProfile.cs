namespace ACLISessionManager.Wpf.Models
{
    public sealed class ConnectionProfile
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string User { get; set; }
        public string EncryptedPassword { get; set; }
        public override string ToString() => Name;
    }
}
