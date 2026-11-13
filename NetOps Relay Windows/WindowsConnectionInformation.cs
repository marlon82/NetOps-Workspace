namespace NetOps.Relay;

internal static class WindowsConnectionInformation
{
    private static readonly string[] ManagedPrefixes =
    {
        "Windows service:", "Client certificate:", "Configuration:", "Firewall:"
    };

    public static string Merge(string existing, string serviceDisplayName, string serviceName, string configDirectory, int apiPort)
    {
        var retained = (existing ?? string.Empty)
            .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
            .Where(line => !ManagedPrefixes.Any(prefix => line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        var prefixText = retained.All(string.IsNullOrWhiteSpace) ? string.Empty : string.Join(Environment.NewLine, retained).TrimEnd() + Environment.NewLine;
        return prefixText +
            "Windows service: " + serviceDisplayName + " (" + serviceName + ")" + Environment.NewLine +
            "Client certificate: " + Path.Combine(configDirectory, "netops-client.pfx") + Environment.NewLine +
            "Configuration: " + Path.Combine(configDirectory, "appsettings.json") + Environment.NewLine +
            "Firewall: TCP " + apiPort + " on Domain and Private profiles" + Environment.NewLine;
    }
}
