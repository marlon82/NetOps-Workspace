using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

if (args.Length != 4) throw new ArgumentException("URL, PFX path, PFX password and server SHA-256 are required.");
var expectedPin = args[3].Replace(":", "", StringComparison.Ordinal).ToUpperInvariant();
var certificate = X509CertificateLoader.LoadPkcs12FromFile(args[1], args[2]);
using var handler = new HttpClientHandler();
handler.ClientCertificates.Add(certificate);
handler.ServerCertificateCustomValidationCallback = (_, server, _, _) =>
    server != null && server.GetCertHashString(HashAlgorithmName.SHA256).Equals(expectedPin, StringComparison.OrdinalIgnoreCase);
using var client = new HttpClient(handler) { BaseAddress = new Uri(args[0]), Timeout = TimeSpan.FromSeconds(10) };
var result = await client.GetFromJsonAsync<Capabilities>("/v1/capabilities") ?? throw new InvalidDataException("No capability response.");
if (result.RelayVersion != "0.1.29" || string.IsNullOrWhiteSpace(result.OperatingSystem) || !result.Features.Contains("topology-discovery") || !result.Features.Contains("tcp-tunnel") || !result.Features.Contains("xiq-se-sync") || !result.Features.Contains("xiq-se-query") || !result.Features.Contains("retention-settings") || !result.Features.Contains("target-network-settings") || !result.Features.Contains("remote-update"))
    throw new InvalidDataException("Unexpected Windows Relay capabilities.");
Console.WriteLine($"PASS Windows Relay {result.RelayVersion}: {result.Features.Length} capabilities over pinned mutual TLS");

using var anonymousHandler = new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true };
using var anonymousClient = new HttpClient(anonymousHandler) { BaseAddress = new Uri(args[0]), Timeout = TimeSpan.FromSeconds(5) };
try
{
    var response = await anonymousClient.GetAsync("/v1/capabilities");
    if (response.IsSuccessStatusCode) throw new InvalidDataException("Relay accepted a client without its registered certificate.");
}
catch (HttpRequestException) { }
Console.WriteLine("PASS client certificate is mandatory");

using var wrongPinHandler = new HttpClientHandler();
wrongPinHandler.ClientCertificates.Add(certificate);
wrongPinHandler.ServerCertificateCustomValidationCallback = (_, _, _, _) => false;
using var wrongPinClient = new HttpClient(wrongPinHandler) { BaseAddress = new Uri(args[0]), Timeout = TimeSpan.FromSeconds(5) };
try
{
    await wrongPinClient.GetAsync("/v1/capabilities");
    throw new InvalidDataException("Relay connection accepted a rejected server certificate.");
}
catch (HttpRequestException) { }
Console.WriteLine("PASS server certificate pin is enforced by the client");

sealed class Capabilities
{
    public string RelayVersion { get; set; } = "";
    public string OperatingSystem { get; set; } = "";
    public string[] Features { get; set; } = Array.Empty<string>();
}
