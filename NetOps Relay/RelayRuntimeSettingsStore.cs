using System.Text.Json;

namespace NetOps.Relay;

public sealed class RelayRuntimeSettingsStore
{
    private const string FileName = ".netops-relay-settings.json";
    private readonly RelayOptions options;
    private readonly SemaphoreSlim gate = new(1, 1);
    private string SettingsPath => Path.Combine(options.ImageDirectory, FileName);

    public RelayRuntimeSettingsStore(RelayOptions options) => this.options = options;

    public static void Apply(RelayOptions options)
    {
        var path = Path.Combine(options.ImageDirectory, FileName);
        if (!File.Exists(path)) return;
        try
        {
            var settings = JsonSerializer.Deserialize<RuntimeSettings>(File.ReadAllText(path));
            if (settings?.RetentionMinutes is >= 1 and <= RelayOptions.MaximumRetentionMinutes)
                options.RetentionMinutes = settings.RetentionMinutes.Value;
            if (settings?.TargetNetworks is { Length: > 0 })
            {
                var networks = NormalizeNetworks(settings.TargetNetworks);
                foreach (var network in networks) RelayPolicy.ParseNetwork(network);
                options.TargetNetworks = networks;
            }
        }
        catch (JsonException)
        {
            throw new InvalidDataException("The persisted Relay runtime settings are invalid.");
        }
    }

    public async Task SetRetentionMinutesAsync(int retentionMinutes, CancellationToken token)
    {
        if (retentionMinutes is < 1 or > RelayOptions.MaximumRetentionMinutes)
            throw new ArgumentException("Image retention must be between one minute and 3650 days.");

        await gate.WaitAsync(token);
        string temporary = null;
        try
        {
            Directory.CreateDirectory(options.ImageDirectory);
            temporary = SettingsPath + ".new";
            var settings = ReadCurrent();
            settings.RetentionMinutes = retentionMinutes;
            var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(temporary, json, token);
            File.Move(temporary, SettingsPath, true);
            temporary = null;
            options.RetentionMinutes = retentionMinutes;
        }
        finally
        {
            if (temporary != null) File.Delete(temporary);
            gate.Release();
        }
    }

    public async Task SetTargetNetworksAsync(IEnumerable<string> targetNetworks, CancellationToken token)
    {
        var networks = NormalizeNetworks(targetNetworks);
        if (networks.Length == 0) throw new ArgumentException("Configure at least one allowed target CIDR network.");
        foreach (var network in networks) RelayPolicy.ParseNetwork(network);

        await gate.WaitAsync(token);
        string temporary = null;
        try
        {
            Directory.CreateDirectory(options.ImageDirectory);
            temporary = SettingsPath + ".new";
            var settings = ReadCurrent();
            settings.TargetNetworks = networks;
            var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(temporary, json, token);
            File.Move(temporary, SettingsPath, true);
            temporary = null;
            options.TargetNetworks = networks;
        }
        finally
        {
            if (temporary != null) File.Delete(temporary);
            gate.Release();
        }
    }

    private RuntimeSettings ReadCurrent()
    {
        if (!File.Exists(SettingsPath)) return new RuntimeSettings();
        return JsonSerializer.Deserialize<RuntimeSettings>(File.ReadAllText(SettingsPath)) ?? new RuntimeSettings();
    }

    private static string[] NormalizeNetworks(IEnumerable<string> networks) => (networks ?? Array.Empty<string>())
        .Select(network => network?.Trim())
        .Where(network => !string.IsNullOrWhiteSpace(network))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private sealed class RuntimeSettings
    {
        public int? RetentionMinutes { get; set; }
        public string[] TargetNetworks { get; set; }
    }
}
