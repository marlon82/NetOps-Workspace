using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace NetOps.Relay;

internal static class RelayBootstrap
{
    public static int Initialize(string[] arguments, string suppliedPassword = null)
    {
        try
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            var allowed = new HashSet<string> { "--config-dir", "--image-dir", "--hostname", "--targets", "--client-networks", "--api-port" };
            for (var i = 0; i < arguments.Length; i += 2)
            {
                if (i + 1 >= arguments.Length || !allowed.Contains(arguments[i]) || !values.TryAdd(arguments[i], arguments[i + 1])) throw new ArgumentException();
            }
            string Required(string key) => values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : throw new ArgumentException();
            var directory = Required("--config-dir"); var imageDirectory = Required("--image-dir");
            var detected = DetectLocalEndpoints();
            var hostname = values.GetValueOrDefault("--hostname", "");
            if (string.IsNullOrWhiteSpace(hostname)) hostname = detected.Preferred;
            if (!Path.IsPathFullyQualified(directory) || !Path.IsPathFullyQualified(imageDirectory) || Uri.CheckHostName(hostname) == UriHostNameType.Unknown) throw new ArgumentException();
            var targets = Required("--targets").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var clients = values.GetValueOrDefault("--client-networks", "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var apiPort = int.Parse(values.GetValueOrDefault("--api-port", "7443"));
            foreach (var cidr in targets.Concat(clients)) RelayPolicy.ParseNetwork(cidr);
            var config = Path.Combine(directory, "appsettings.json");
            if (File.Exists(config) || new[] { "server.crt", "server.key", "netops-client.pfx" }.Any(file => File.Exists(Path.Combine(directory, file)))) throw new IOException();
            // The installer sends this through stdin; never accept a private-key password on a command line.
            var password = suppliedPassword ?? Console.ReadLine();
            if (password == null || password.Length < 12) throw new ArgumentException();
            using var serverKey = RSA.Create(3072); using var clientKey = RSA.Create(3072);
            var serverRequest = new CertificateRequest("CN=NetOps Relay", serverKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder();
            var certificateNames = new[] { hostname }.Concat(detected.Names).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var name in certificateNames)
                if (IPAddress.TryParse(name, out var ip)) names.AddIpAddress(ip); else names.AddDnsName(name);
            serverRequest.CertificateExtensions.Add(names.Build());
            serverRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            serverRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
            using var server = serverRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(365));
            var clientRequest = new CertificateRequest("CN=NetOps Workspace", clientKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            clientRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            clientRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.2") }, false));
            using var client = clientRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(365));
            var options = new RelayOptions { ApiPort = apiPort, CertificatePath = Path.Combine(directory, "server.crt"), PrivateKeyPath = Path.Combine(directory, "server.key"), TargetNetworks = targets, ClientIpAllowlist = clients, RegisteredClientCertificateSha256 = new[] { client.GetCertHashString(HashAlgorithmName.SHA256) }, ImageDirectory = imageDirectory, UdpPorts = new[] { 53, 123, 161 } };
            options.Validate();
            Directory.CreateDirectory(directory);
            void Write(string name, byte[] contents)
            {
                using var file = new FileStream(Path.Combine(directory, name), FileMode.CreateNew, FileAccess.Write, FileShare.None); file.Write(contents);
            }
            Write("server.crt", System.Text.Encoding.UTF8.GetBytes(server.ExportCertificatePem()));
            Write("server.key", System.Text.Encoding.UTF8.GetBytes(serverKey.ExportPkcs8PrivateKeyPem()));
            Write("netops-client.pfx", client.Export(X509ContentType.Pfx, password)); password = null;
            Write("appsettings.json", JsonSerializer.SerializeToUtf8Bytes(new { Relay = options }, new JsonSerializerOptions { WriteIndented = true }));
            var apiHost = IPAddress.TryParse(hostname, out var apiAddress) && apiAddress.AddressFamily == AddressFamily.InterNetworkV6 ? "[" + hostname + "]" : hostname;
            var connectionInfo = "Relay API: https://" + apiHost + ":" + apiPort + "\nServer certificate SHA-256: " + server.GetCertHashString(HashAlgorithmName.SHA256) + "\nCertificate names/IPs: " + string.Join(", ", certificateNames) + "\nWindows client certificate: " + Path.Combine(directory, "netops-client.pfx") + "\n";
            Write("connection-info.txt", System.Text.Encoding.UTF8.GetBytes(connectionInfo));
            Console.WriteLine("TLS and relay configuration initialized.");
            Console.WriteLine("Relay API: https://" + apiHost + ":" + apiPort);
            Console.WriteLine("Relay certificate SHA-256: " + server.GetCertHashString(HashAlgorithmName.SHA256));
            Console.WriteLine("Windows client certificate: " + Path.Combine(directory, "netops-client.pfx"));
            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException || ex is FormatException || ex is IOException || ex is UnauthorizedAccessException || ex is CryptographicException || ex is InvalidOperationException)
        {
            Console.Error.WriteLine("Initialization failed. Check paths, existing files, hostname, CIDRs, API port and a PFX password of at least 12 characters.");
            return 1;
        }
    }

    private static (string Preferred, string[] Names) DetectLocalEndpoints()
    {
        var names = new List<string>();
        var host = Dns.GetHostName();
        if (Uri.CheckHostName(host) == UriHostNameType.Dns) names.Add(host);
        var interfaces = NetworkInterface.GetAllNetworkInterfaces()
            .Where(item => item.OperationalStatus == OperationalStatus.Up && item.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(item => item.GetIPProperties())
            .OrderByDescending(item => item.GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any) && !g.Address.Equals(IPAddress.IPv6Any)))
            .ToList();
        var addresses = new List<IPAddress>();
        foreach (var properties in interfaces)
        {
            if (!string.IsNullOrWhiteSpace(properties.DnsSuffix) && Uri.CheckHostName(host + "." + properties.DnsSuffix) == UriHostNameType.Dns) names.Add(host + "." + properties.DnsSuffix);
            addresses.AddRange(properties.UnicastAddresses.Select(item => item.Address).Where(address => !IPAddress.IsLoopback(address) && !address.IsIPv6LinkLocal && !address.Equals(IPAddress.Any) && !address.Equals(IPAddress.IPv6Any)));
        }
        names.AddRange(addresses.Select(address => address.ToString()));
        var preferred = addresses.FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork)?.ToString() ?? addresses.FirstOrDefault()?.ToString() ?? host;
        return (preferred, names.Where(name => Uri.CheckHostName(name) != UriHostNameType.Unknown).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }
}
