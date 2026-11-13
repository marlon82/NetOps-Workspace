using ACLISessionManager.Wpf.Services;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

internal sealed class FakeRelaySetupTransport(string installer, X509Certificate2 client, X509Certificate2 server) : IRelaySetupTransport
{
    public List<string> Commands { get; } = new();
    public bool InputWasCorrect { get; private set; }
    public bool Uploaded { get; private set; }
    public bool Cleaned { get; private set; }
    public bool BadHash { get; set; }
    public string Temporary { get; set; } = "/tmp/netops-relay-setup.abcdefghij";
    public string ExistingConfig { get; set; } = "";
    public Task<string> RunAsync(string command, string input, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); Commands.Add(command);
        string result = "";
        if (command == "id -u") result = "0\n";
        else if (command.Contains("mktemp")) result = Temporary + "\n";
        else if (command.Contains("appsettings.json")) result = ExistingConfig;
        else if (command.StartsWith("sha256sum")) result = (BadHash ? new string('0', 64) : Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(installer)))) + "  installer.run\n";
        else if (command.Contains("--pfx-password-stdin")) InputWasCorrect = input == "test-only-pfx-password\n";
        else if (command.Contains("base64" ) && command.Contains("netops-client.pfx")) result = Convert.ToBase64String(client.Export(X509ContentType.Pfx, "test-only-pfx-password"));
        else if (command.EndsWith("server.crt")) result = server.ExportCertificatePem();
        else if (command.StartsWith("rm -rf")) Cleaned = true;
        return Task.FromResult(result);
    }
    public Task UploadAsync(string local, string remote, CancellationToken token) { token.ThrowIfCancellationRequested(); Uploaded = true; return Task.CompletedTask; }
    public void Dispose() { }
}
