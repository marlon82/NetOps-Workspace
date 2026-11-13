using System.Collections.ObjectModel;

namespace NetOpsWorkspace.MacPreview.Models;

public sealed class SessionNode
{
    public string Name { get; set; } = "";
    public string FilePath { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 22;
    public int HttpsPort { get; set; } = 443;
    public bool UseHttps { get; set; } = true;
    public int Protocol { get; set; } = 1;
    public string Username { get; set; } = "";
    public string SnmpProfileId { get; set; } = "";
    public string DeviceType { get; set; } = "";
    public string Version { get; set; } = "";
    public string Uptime { get; set; } = "";
    public string Location { get; set; } = "";
    public bool IsFolder { get; set; }
    public bool IsSearchMatch { get; set; }
    public ObservableCollection<SessionNode> Children { get; } = new();
    public string ProtocolName => Protocol switch { 0 => "TELNET", 2 or 4 => "TERMINAL SERVER", 3 => "RDP", _ => "SSH" };
    public string Icon => IsFolder ? "▣" : DeviceKind switch { "Switch" => "▤", "AccessPoint" => "◉", "Firewall" => "⬡", "Server" => "▥", _ => "▱" };
    public string DeviceKind
    {
        get
        {
            var value = (DeviceType + " " + Version).ToLowerInvariant();
            if (Contains(value, "site engine", "analytics", "access control", "nac", "server")) return "Server";
            if (Contains(value, "access point", "xiq ap", "aerohive", "wireless ap")) return "AccessPoint";
            if (Contains(value, "firewall", "fortigate", "fortinet", "palo alto", "checkpoint")) return "Firewall";
            if (Contains(value, "switch", "fabricengine", "switchengine", "voss", "exos", "ers", "vsp", "x435", "x440", "x450", "x460", "5320", "5420", "5520", "5720")) return "Switch";
            return "Laptop";
        }
    }
    public SessionNode Copy() => new()
    {
        Name = Name, Host = Host, Port = Port, HttpsPort = HttpsPort, UseHttps = UseHttps,
        Protocol = Protocol, Username = Username, SnmpProfileId = SnmpProfileId,
        DeviceType = DeviceType, Version = Version, Uptime = Uptime, Location = Location
    };
    private static bool Contains(string value, params string[] terms) => terms.Any(value.Contains);
}
