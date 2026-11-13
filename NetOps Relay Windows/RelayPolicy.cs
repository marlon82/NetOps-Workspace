using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace NetOps.Relay;

public sealed class RelayConnectionFailure(string code) : IOException(code)
{
    public string Code { get; } = code;
    public static RelayConnectionFailure FromSocket(SocketError error) => new(error switch {
        SocketError.ConnectionRefused => "connection_refused",
        SocketError.HostUnreachable or SocketError.NetworkUnreachable or SocketError.NetworkDown or SocketError.HostDown => "target_unreachable",
        SocketError.TimedOut => "connect_timeout",
        _ => "connect_failed"
    });
    public static RelayConnectionFailure FromException(Exception error)
    {
        for (var current = error; current != null; current = current.InnerException)
        {
            if (current is RelayConnectionFailure failure) return failure;
            if (current is SocketException socket) return FromSocket(socket.SocketErrorCode);
        }
        return null;
    }
}

public sealed class RelayOptions
{
    public const int MaximumRetentionMinutes = 3650 * 24 * 60;
    public int ApiPort { get; set; } = 7443;
    public string CertificatePath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NetOps Relay", "Config", "server.crt");
    public string PrivateKeyPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NetOps Relay", "Config", "server.key");
    public string[] RegisteredClientCertificateSha256 { get; set; } = Array.Empty<string>();
    public string[] ClientIpAllowlist { get; set; } = Array.Empty<string>();
    public string[] TargetNetworks { get; set; } = Array.Empty<string>();
    public int[] TcpPorts { get; set; } = new[] { 22, 23, 80, 443, 3389 };
    public int[] XiqSeApiPorts { get; set; } = new[] { 8443 };
    public int[] UdpPorts { get; set; } = new[] { 53, 161 };
    public int MaxParallelConnections { get; set; } = 8;
    public string ImageDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NetOps Relay", "Images");
    public long MaxImageBytes { get; set; } = 2L * 1024 * 1024 * 1024;
    public long MaxStorageBytes { get; set; } = 8L * 1024 * 1024 * 1024;
    public int RetentionMinutes { get; set; } = 60;
    public Dictionary<string, string> SshHostKeySha256 { get; set; } = new();
    public void Validate()
    {
        if (ApiPort < 1 || ApiPort > 65535 || MaxParallelConnections < 1 || MaxParallelConnections > 64 || RetentionMinutes < 1 || RetentionMinutes > MaximumRetentionMinutes || MaxImageBytes < 1 || MaxStorageBytes < MaxImageBytes) throw new InvalidOperationException("Invalid relay limits.");
        if (RegisteredClientCertificateSha256.Length == 0 || TargetNetworks.Length == 0) throw new InvalidOperationException("Register at least one client certificate and configure explicit target networks.");
        foreach (var pin in RegisteredClientCertificateSha256) if (!RelayPolicy.IsHash(pin)) throw new InvalidOperationException("Client certificate pins must contain 64 hexadecimal characters.");
        foreach (var cidr in TargetNetworks.Concat(ClientIpAllowlist)) RelayPolicy.ParseNetwork(cidr);
        if (TcpPorts.Concat(XiqSeApiPorts ?? Array.Empty<int>()).Concat(UdpPorts).Any(p => p < 1 || p > 65535)) throw new InvalidOperationException("Invalid allowed port.");
        if (!Path.IsPathFullyQualified(ImageDirectory)) throw new InvalidOperationException("Image directory must be absolute.");
    }
}

public sealed class RelayPolicy(RelayOptions options)
{
    public static bool IsHash(string value) => value != null && value.Length == 64 && value.All(Uri.IsHexDigit);
    public bool AuthorizeClient(X509Certificate2 cert, IPAddress remoteAddress)
    {
        return AuthorizeCertificate(cert) && (options.ClientIpAllowlist.Length == 0 || remoteAddress != null && options.ClientIpAllowlist.Any(cidr => Contains(cidr, remoteAddress)));
    }
    public bool AuthorizeCertificate(X509Certificate2 cert)
    {
        if (cert == null || DateTime.UtcNow < cert.NotBefore.ToUniversalTime() || DateTime.UtcNow > cert.NotAfter.ToUniversalTime()) return false;
        var hash = cert.GetCertHash(HashAlgorithmName.SHA256);
        if (!options.RegisteredClientCertificateSha256.Any(pin => CryptographicOperations.FixedTimeEquals(Convert.FromHexString(pin), hash))) return false;
        return true;
    }
    public string ClientId(X509Certificate2 certificate) => certificate.GetCertHashString(HashAlgorithmName.SHA256);
    public void RequireAddress(IPAddress address)
    {
        if (!options.TargetNetworks.Any(cidr => Contains(cidr, address))) throw new UnauthorizedAccessException("Target is outside the allowed networks.");
    }
    public void RequirePort(int port, bool udp = false)
    {
        if (!(udp ? options.UdpPorts : options.TcpPorts.Concat(options.XiqSeApiPorts ?? Array.Empty<int>())).Contains(port)) throw new UnauthorizedAccessException("Target port is not allowed.");
    }
    public string RequireSshHostKey(IPAddress address, int port, string operationPin = null)
    {
        var key = address + ":" + port;
        options.SshHostKeySha256.TryGetValue(key, out var configuredPin);
        configuredPin = NormalizeSshHostKeyPin(configuredPin);
        operationPin = NormalizeSshHostKeyPin(operationPin);
        if (configuredPin != null)
        {
            if (operationPin != null && !string.Equals(configuredPin, operationPin, StringComparison.Ordinal)) throw new UnauthorizedAccessException("The device SSH host key does not match the registered host key.");
            return configuredPin;
        }
        if (operationPin != null) return operationPin;
        throw new UnauthorizedAccessException("Register or provide the device SSH host key before relay image distribution.");
    }
    public static string NormalizeSshHostKeyPin(string fingerprint)
    {
        var value = fingerprint?.Trim();
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (value.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase)) value = value[7..];
        if (value.Length is < 43 or > 44 || value.Any(character => !char.IsLetterOrDigit(character) && character is not '+' and not '/' and not '=')) return null;
        return "SHA256:" + value.TrimEnd('=');
    }
    public async Task<IPAddress> ResolveAsync(string target, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(target) || target.Length > 253) throw new ArgumentException("Invalid target.");
        var addresses = await Dns.GetHostAddressesAsync(target, token);
        if (addresses.Length == 0) throw new ArgumentException("Target could not be resolved.");
        // Validate every result, then connect to this exact address (no second DNS lookup).
        foreach (var address in addresses) RequireAddress(address);
        return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses[0];
    }
    public static (IPAddress Address, int Prefix) ParseNetwork(string cidr)
    {
        var parts = cidr.Split('/');
        if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out var network) || !int.TryParse(parts[1], out var prefix) || prefix < 0 || prefix > network.GetAddressBytes().Length * 8) throw new ArgumentException("Invalid CIDR: " + cidr);
        return (network, prefix);
    }
    public static bool Contains(string cidr, IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var (network, prefix) = ParseNetwork(cidr); var expected = network.GetAddressBytes(); var actual = address.GetAddressBytes();
        if (expected.Length != actual.Length) return false;
        for (int i = 0; i < expected.Length; i++) { int bits = Math.Clamp(prefix - i * 8, 0, 8); int mask = (0xff << (8 - bits)) & 0xff; if ((expected[i] & mask) != (actual[i] & mask)) return false; }
        return true;
    }
}
