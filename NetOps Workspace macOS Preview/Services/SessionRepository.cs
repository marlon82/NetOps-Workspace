using NetOpsWorkspace.MacPreview.Models;
using System.Text;
using System.Text.Json;

namespace NetOpsWorkspace.MacPreview.Services;

public sealed class SessionRepository
{
    public SessionRepository(string root) => Root = root;
    public string Root { get; }

    public List<SessionNode> Load(string? query = null)
    {
        if (!Directory.Exists(Root)) return [];
        return LoadDirectory(Root, ParseGroups(query)).ToList();
    }

    public SessionNode Save(SessionNode node, string relativeFolder, string? originalFile = null)
    {
        var folder = SafeFolder(relativeFolder);
        Directory.CreateDirectory(folder);
        var safeName = SafeFileName(node.Name);
        if (string.IsNullOrWhiteSpace(safeName)) throw new InvalidOperationException("A session name is required.");
        var target = Path.Combine(folder, safeName + ".ini");
        if (!string.IsNullOrWhiteSpace(originalFile) && !Path.GetFullPath(originalFile).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase) && File.Exists(originalFile)) File.Delete(originalFile);
        File.WriteAllLines(target,
        [
            "name=" + node.Name.Trim(), "host=" + node.Host.Trim(), "port=" + node.Port,
            "prot=" + node.Protocol, "username=" + node.Username.Trim(), "httpsport=" + node.HttpsPort,
            "usehttps=" + (node.UseHttps ? "1" : "0"), "snmpprofileid=" + node.SnmpProfileId.Trim(),
            "switchtype=" + node.DeviceType.Trim(), "softwareversion=" + node.Version.Trim(),
            "sysuptime=" + node.Uptime.Trim(), "syslocation=" + node.Location.Trim()
        ], new UTF8Encoding(false));
        node.FilePath = target;
        return node;
    }

    public string CreateFolder(string relativeParent, string name)
    {
        var safeName = SafeFileName(name);
        if (string.IsNullOrWhiteSpace(safeName)) throw new InvalidOperationException("A folder name is required.");
        var path = Path.Combine(SafeFolder(relativeParent), safeName);
        Directory.CreateDirectory(path);
        return path;
    }

    public void Delete(SessionNode node)
    {
        EnsureInsideRoot(node.FilePath);
        if (node.IsFolder) Directory.Delete(node.FilePath, true); else File.Delete(node.FilePath);
    }

    public SessionNode Clone(SessionNode source)
    {
        if (source.IsFolder) throw new InvalidOperationException("Folders cannot be cloned as sessions.");
        var clone = source.Copy();
        var folder = Path.GetDirectoryName(source.FilePath) ?? Root;
        var baseName = source.Name + " - copy";
        var name = baseName;
        for (var suffix = 2; File.Exists(Path.Combine(folder, SafeFileName(name) + ".ini")); suffix++) name = baseName + " " + suffix;
        clone.Name = name;
        return Save(clone, Path.GetRelativePath(Root, folder));
    }

    public void ExportJson(string file)
    {
        var sessions = Flatten(Load()).Where(item => !item.IsFolder).Select(item => new SessionExport(item, Path.GetRelativePath(Root, Path.GetDirectoryName(item.FilePath) ?? Root))).ToList();
        File.WriteAllText(file, JsonSerializer.Serialize(sessions, new JsonSerializerOptions { WriteIndented = true }));
    }

    public void ExportCsv(string file)
    {
        static string Q(string value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
        var lines = new List<string> { "Folder,Name,Host,Port,Protocol,Username,DeviceType,Software,Location" };
        lines.AddRange(Flatten(Load()).Where(item => !item.IsFolder).Select(item => string.Join(',', Q(Path.GetRelativePath(Root, Path.GetDirectoryName(item.FilePath) ?? Root)), Q(item.Name), Q(item.Host), item.Port, Q(item.ProtocolName), Q(item.Username), Q(item.DeviceType), Q(item.Version), Q(item.Location))));
        File.WriteAllLines(file, lines, new UTF8Encoding(true));
    }

    public int ImportJson(string file)
    {
        var items = JsonSerializer.Deserialize<List<SessionExport>>(File.ReadAllText(file), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        foreach (var item in items) Save(item.ToNode(), item.Folder ?? "");
        return items.Count;
    }

    private IEnumerable<SessionNode> LoadDirectory(string path, string[][] groups)
    {
        foreach (var directory in Directory.EnumerateDirectories(path).OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase))
        {
            var children = LoadDirectory(directory, groups).ToList();
            var matches = Matches(Path.GetFileName(directory), groups);
            if (!matches && children.Count == 0) continue;
            var folder = new SessionNode { Name = Path.GetFileName(directory), FilePath = directory, IsFolder = true, IsSearchMatch = groups.Length > 0 && matches };
            foreach (var child in children) folder.Children.Add(child);
            yield return folder;
        }
        foreach (var node in Directory.EnumerateFiles(path, "*.ini").Where(file => !file.EndsWith("__FolderData__.ini", StringComparison.OrdinalIgnoreCase)).Select(Read).OrderBy(node => node.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var searchable = string.Join(' ', node.Name, node.Host, node.DeviceType, node.Version, node.Uptime, node.Location);
            if (Matches(searchable, groups)) { node.IsSearchMatch = groups.Length > 0; yield return node; }
        }
    }

    private static SessionNode Read(string file)
    {
        var node = new SessionNode { Name = Path.GetFileNameWithoutExtension(file), FilePath = file };
        try
        {
            foreach (var line in File.ReadLines(file, Encoding.Default))
            {
                var separator = line.IndexOf('='); if (separator < 1) continue;
                var key = line[..separator].Trim().ToLowerInvariant(); var value = line[(separator + 1)..].Trim();
                switch (key)
                {
                    case "name": node.Name = value; break; case "host": node.Host = value; break;
                    case "port": if (int.TryParse(value, out var port)) node.Port = port; break;
                    case "httpsport": if (int.TryParse(value, out var httpsPort) && httpsPort is >= 1 and <= 65535) node.HttpsPort = httpsPort; break;
                    case "usehttps": node.UseHttps = value is not ("0" or "false" or "False"); break;
                    case "prot": if (int.TryParse(value, out var protocol)) node.Protocol = protocol; break;
                    case "username": node.Username = value; break; case "snmpprofileid": node.SnmpProfileId = value; break;
                    case "switchtype": node.DeviceType = value; break; case "softwareversion": node.Version = value; break;
                    case "sysuptime": node.Uptime = value; break; case "syslocation": node.Location = value; break;
                }
            }
        }
        catch { }
        return node;
    }

    private string SafeFolder(string relative)
    {
        var candidate = Path.GetFullPath(Path.Combine(Root, relative ?? ""));
        EnsureInsideRoot(candidate);
        return candidate;
    }
    private void EnsureInsideRoot(string path)
    {
        var root = Path.GetFullPath(Root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(path);
        if (!candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase) && !candidate.Equals(root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("The selected path is outside the session folder.");
    }
    private static string SafeFileName(string value) => string.Concat((value ?? "").Trim().Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
    private static IEnumerable<SessionNode> Flatten(IEnumerable<SessionNode> nodes) { foreach (var node in nodes) { yield return node; foreach (var child in Flatten(node.Children)) yield return child; } }
    private static string[][] ParseGroups(string? query) => string.IsNullOrWhiteSpace(query) ? [] : query.Split("||", StringSplitOptions.RemoveEmptyEntries).Select(group => group.Split("&&", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Where(group => group.Length > 0).ToArray();
    private static bool Matches(string value, string[][] groups) => groups.Length == 0 || groups.Any(group => group.All(term => value.Contains(term, StringComparison.CurrentCultureIgnoreCase)));

    public sealed record SessionExport(string? Folder, string Name, string Host, int Port, int Protocol, string Username, int HttpsPort, bool UseHttps, string SnmpProfileId, string DeviceType, string Version, string Uptime, string Location)
    {
        public SessionExport(SessionNode node, string folder) : this(folder, node.Name, node.Host, node.Port, node.Protocol, node.Username, node.HttpsPort, node.UseHttps, node.SnmpProfileId, node.DeviceType, node.Version, node.Uptime, node.Location) { }
        public SessionNode ToNode() => new() { Name = Name, Host = Host, Port = Port, Protocol = Protocol, Username = Username, HttpsPort = HttpsPort, UseHttps = UseHttps, SnmpProfileId = SnmpProfileId, DeviceType = DeviceType, Version = Version, Uptime = Uptime, Location = Location };
    }
}
