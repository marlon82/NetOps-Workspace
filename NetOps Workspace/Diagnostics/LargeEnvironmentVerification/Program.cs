using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using System.Diagnostics;
using System.Text;

var root = Path.Combine(Path.GetTempPath(), "NetOps-LargeEnvironmentVerification");
if (Directory.Exists(root)) Directory.Delete(root, true);
Directory.CreateDirectory(root);

const int folderCount = 1140;
const int sessionCount = 4000;
const int largeFolderSessions = 150;
var folders = new List<string>(folderCount);
for (var site = 0; site < 5; site++)
{
    var siteRoot = Path.Combine(root, $"XIQ-SE-{site + 1}");
    Directory.CreateDirectory(siteRoot);
    for (var index = site; index < folderCount; index += 5)
    {
        var region = Path.Combine(siteRoot, $"Region-{index / 50:00}");
        var folder = Path.Combine(region, $"Site-{index:0000}");
        Directory.CreateDirectory(folder);
        folders.Add(folder);
    }
}

var largeFolder = folders[0];
for (var index = 0; index < sessionCount; index++)
{
    var folder = index < largeFolderSessions ? largeFolder : folders[index % folders.Count];
    var model = (index % 4) switch { 0 => "5420M-48W-4YE-FabricEngine", 1 => "5320-48P-FabricEngine", 2 => "4220-24P-4X-FabricEngine", _ => "Virtual ExtremeCloud IQ - Site Engine NMS-V" };
    var content = string.Join(Environment.NewLine,
        $"name=Device-{index:0000}",
        $"host=10.{index / 65536}.{index / 256 % 256}.{index % 256}",
        "port=22",
        "prot=1",
        $"switchtype={model}",
        $"softwareversion=9.5.0.{index % 20}",
        $"syslocation=Region-{index % 23:00}/Site-{index % folderCount:0000}",
        "connectionroute=Direct");
    File.WriteAllText(Path.Combine(folder, $"Device-{index:0000}.ini"), content, Encoding.Default);
}

var repository = new SessionRepository(root);
var watch = Stopwatch.StartNew();
var nodes = repository.Load();
watch.Stop();
var initialLoadMs = watch.Elapsed.TotalMilliseconds;

static IEnumerable<SessionNode> Flatten(IEnumerable<SessionNode> nodes)
{
    foreach (var node in nodes)
    {
        yield return node;
        foreach (var child in Flatten(node.Children)) yield return child;
    }
}

var all = Flatten(nodes).ToList();
var largeNode = all.First(node => node.IsFolder && string.Equals(node.FilePath, largeFolder, StringComparison.OrdinalIgnoreCase));
watch.Restart();
var preparedRows = Flatten(largeNode.Children).Where(node => !node.IsFolder)
    .Select(node => new { node.Name, node.Host, node.SwitchType, node.SoftwareVersion, node.Metadata, node.UsesRelay })
    .ToList();
watch.Stop();
var largeFolderMs = watch.Elapsed.TotalMilliseconds;

var queries = new[] { "5", "54", "542", "5420", "5420 && 9.5.0.1", "Region-17", "Device-3999" };
var memoryTimes = new List<double>();
foreach (var query in queries)
{
    watch.Restart();
    _ = repository.Filter(nodes, query);
    watch.Stop();
    memoryTimes.Add(watch.Elapsed.TotalMilliseconds);
}

watch.Restart();
var diskResult = new SessionRepository(root).Load("5420 && 9.5.0.1");
watch.Stop();
var diskSearchMs = watch.Elapsed.TotalMilliseconds;
watch.Restart();
var memoryResult = repository.Filter(nodes, "5420 && 9.5.0.1");
watch.Stop();
var memorySearchMs = watch.Elapsed.TotalMilliseconds;

Console.WriteLine($"Folders={all.Count(node => node.IsFolder)} Sessions={all.Count(node => !node.IsFolder)}");
Console.WriteLine($"InitialLoadMs={initialLoadMs:F1}");
Console.WriteLine($"LargeFolderRows={preparedRows.Count} LargeFolderPrepareMs={largeFolderMs:F1}");
Console.WriteLine($"DiskSearchMs={diskSearchMs:F1} MemorySearchMs={memorySearchMs:F1} Speedup={(diskSearchMs / Math.Max(memorySearchMs, 0.01)):F1}x");
Console.WriteLine($"TypingSearchMaxMs={memoryTimes.Max():F1} TypingSearchAverageMs={memoryTimes.Average():F1}");
Console.WriteLine($"DiskMatches={Flatten(diskResult).Count(node => !node.IsFolder)} MemoryMatches={Flatten(memoryResult).Count(node => !node.IsFolder)}");

if (all.Count(node => node.IsFolder) < folderCount || all.Count(node => !node.IsFolder) != sessionCount || preparedRows.Count < largeFolderSessions)
    return 1;
if (Flatten(diskResult).Count(node => !node.IsFolder) != Flatten(memoryResult).Count(node => !node.IsFolder))
    return 2;
return 0;
