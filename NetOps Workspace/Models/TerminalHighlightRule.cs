namespace ACLISessionManager.Wpf.Models
{
    public sealed class TerminalHighlightRule
    {
        public string Name { get; set; }
        public string Pattern { get; set; }
        public string LightColor { get; set; }
        public string DarkColor { get; set; }
        public bool Enabled { get; set; } = true;
        public bool MatchCase { get; set; }
    }
}
