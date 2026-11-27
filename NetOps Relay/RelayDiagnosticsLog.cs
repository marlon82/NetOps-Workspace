using System.Text;

namespace NetOps.Relay;

public sealed class RelayDiagnosticsLog
{
    private const long MaximumBytes = 2 * 1024 * 1024;
    private readonly object sync = new();
    private readonly string path;
    private readonly RelayOptions options;

    public RelayDiagnosticsLog(RelayOptions options)
    {
        this.options = options;
        path = Path.Combine(options.ImageDirectory, "relay-diagnostics.log");
        Record("relay", null, null, "started", "diagnostics_ready");
    }

    public void Record(string action, string target, int? port, string result, string reason)
    {
        var safeTarget = Sanitize(target, 512);
        // Relay diagnostics use UTC on every supported operating system. The
        // explicit +00:00 offset makes entries directly comparable with the
        // client-local timestamps written by NetOps Workspace.
        var line = $"{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss.fff zzz} action={Sanitize(action, 80)}" +
                   (string.IsNullOrWhiteSpace(safeTarget) ? "" : $" target={safeTarget}") +
                   (port.HasValue ? $" port={port.Value}" : "") +
                   $" result={Sanitize(result, 40)} reason={Sanitize(reason, 1024)}{Environment.NewLine}";
        Append(line);
    }

    public void RecordRetentionDeletion(string path, string fileName, string sha256, long sizeBytes, DateTime lastUsedUtc, DateTime expiresUtc)
    {
        var line = $"{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss.fff zzz} action=image_retention_cleanup" +
                   $" result=deleted fileName={Sanitize(fileName, 128)} sha256={Sanitize(sha256, 64)}" +
                   $" sizeBytes={sizeBytes} lastUsedUtc={lastUsedUtc:O} expiresUtc={expiresUtc:O}" +
                   $" retentionMinutes={options.RetentionMinutes} path={Sanitize(path, 1024)}{Environment.NewLine}";
        Append(line);
    }

    public void RecordImageRelease(string client, string sha256)
    {
        Append($"{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss.fff zzz} action=image_release" +
               $" client={Sanitize(client, 128)} sha256={Sanitize(sha256, 64)}" +
               $" result=released retentionMinutes={options.RetentionMinutes}{Environment.NewLine}");
    }

    public void RecordConfigurationChange(string setting, string client, string previousValue, string newValue)
    {
        Append($"{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss.fff zzz} action=relay_configuration_change" +
               $" setting={Sanitize(setting, 80)} client={Sanitize(client, 128)}" +
               $" previous={Sanitize(previousValue, 1024)} new={Sanitize(newValue, 1024)}" +
               $" result=updated{Environment.NewLine}");
    }

    private void Append(string line)
    {
        try
        {
            lock (sync)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length > MaximumBytes)
                    File.Move(path, path + ".1", true);
                File.AppendAllText(path, line, Encoding.UTF8);
            }
        }
        catch { }
    }

    public string Read()
    {
        lock (sync)
        {
            var header = new StringBuilder()
                .AppendLine("NetOps Relay diagnostics")
                .AppendLine("Relay version: " + (typeof(RelayDiagnosticsLog).Assembly.GetName().Version?.ToString(3) ?? "unknown"))
                .AppendLine("Operating system: " + RelaySystemInformation.Description)
                .AppendLine("Relay API port: " + options.ApiPort)
                .AppendLine("Allowed target networks: " + string.Join(", ", options.TargetNetworks ?? Array.Empty<string>()))
                .AppendLine("Allowed client networks: " + ((options.ClientIpAllowlist?.Length ?? 0) > 0 ? string.Join(", ", options.ClientIpAllowlist) : "not restricted"))
                .AppendLine("Allowed TCP ports: " + string.Join(", ", options.TcpPorts ?? Array.Empty<int>()))
                .AppendLine("Allowed XIQ-SE ports: " + string.Join(", ", options.XiqSeApiPorts ?? Array.Empty<int>()))
                .AppendLine("Allowed UDP ports: " + string.Join(", ", options.UdpPorts ?? Array.Empty<int>()))
                .AppendLine("Image directory: " + options.ImageDirectory)
                .AppendLine("Storage limit: " + options.MaxStorageBytes + " bytes")
                .AppendLine("Retention: " + options.RetentionMinutes + " minutes")
                .AppendLine("Maximum parallel connections: " + options.MaxParallelConnections)
                .AppendLine(new string('-', 72));
            try
            {
                if (File.Exists(path)) header.Append(File.ReadAllText(path, Encoding.UTF8));
            }
            catch { header.AppendLine("The local diagnostics file could not be read."); }
            return header.ToString();
        }
    }

    private static string Sanitize(string value, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var safe = new string(value.Where(character => !char.IsControl(character)).ToArray())
            .Replace(" ", "_")
            .Replace("=", "-");
        return safe.Length <= maximumLength ? safe : safe[..maximumLength];
    }
}
