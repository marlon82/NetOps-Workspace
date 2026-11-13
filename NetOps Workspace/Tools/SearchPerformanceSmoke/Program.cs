using ACLISessionManager.Wpf.Services;
using System.Diagnostics;

var root = Path.Combine(Path.GetTempPath(), "ACLI-SearchPerformance-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var create = Stopwatch.StartNew();
    for (var system = 1; system <= 5; system++)
    for (var group = 1; group <= 10; group++)
    {
        var folder = Path.Combine(root, "XIQ-SE-" + system, "Site-" + group.ToString("00"));
        Directory.CreateDirectory(folder);
        for (var device = 1; device <= 100; device++)
        {
            var number = (system - 1) * 1000 + (group - 1) * 100 + device;
            var model = number % 4 == 0 ? "5420M-48W-4YE" : number % 3 == 0 ? "5320-24P-8XE" : "VSP-4900";
            var version = number % 7 == 0 ? "9.4.1.0" : "9.5.0.0";
            File.WriteAllLines(Path.Combine(folder, "switch-" + number.ToString("0000") + ".ini"), new[]
            {
                "name=SW-" + number.ToString("0000"), "host=10." + system + "." + group + "." + device,
                "port=22", "prot=1", "switchtype=" + model, "softwareversion=" + version,
                "sysuptime=123456", "syslocation=Building " + group
            });
        }
    }
    create.Stop();
    Console.WriteLine($"Created 5000 sessions in {create.ElapsedMilliseconds} ms");

    foreach (var query in new string[] { null, "SW-4321", "5420M", "5420M && 9.4.1.0", "9.5.0.0" })
    {
        var repository = new SessionRepository(root);
        var watch = Stopwatch.StartNew();
        var nodes = repository.Load(query);
        watch.Stop();
        var sessions = Count(nodes);
        Console.WriteLine($"Query '{query ?? "<all>"}': {sessions} sessions in {watch.ElapsedMilliseconds} ms");
        if (watch.ElapsedMilliseconds > 5000) throw new InvalidOperationException("Search exceeded the 5-second performance limit.");
    }

    using var cancellation = new CancellationTokenSource();
    var cancelledSearch = Task.Run(() => new SessionRepository(root).Load("5420M", cancellation.Token));
    await Task.Delay(10); cancellation.Cancel();
    try { await cancelledSearch; throw new InvalidOperationException("Cancelled search was not stopped."); }
    catch (OperationCanceledException) { Console.WriteLine("Cancellation test: OK"); }
    Console.WriteLine("SEARCH_PERFORMANCE_OK");
}
finally
{
    if (Directory.Exists(root)) Directory.Delete(root, true);
}

static int Count(IEnumerable<ACLISessionManager.Wpf.Models.SessionNode> nodes) => nodes.Sum(node => node.IsFolder ? Count(node.Children) : 1);
