using Avalonia.Controls;
using Avalonia.Interactivity;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Numerics;

namespace NetOpsWorkspace.MacPreview;

public partial class NetworkToolsWindow : Window
{
    private CancellationTokenSource? cancellation;
    public NetworkToolsWindow() => InitializeComponent();

    private async void Ping_Click(object? sender, RoutedEventArgs e) => PingOutput.Text = await RunProcess("ping", "-c", "6", PingHost.Text ?? "");
    private async void Trace_Click(object? sender, RoutedEventArgs e) => PingOutput.Text = await RunProcess("traceroute", PingHost.Text ?? "");
    private async void Snmp_Click(object? sender, RoutedEventArgs e)
    {
        var oid = ((SnmpOid.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "").Split(' ')[0];
        SnmpOutput.Text = await RunProcess("snmpget", "-v2c", "-c", SnmpCommunity.Text ?? "public", SnmpHost.Text ?? "", oid);
        if (SnmpOutput.Text.Contains("not found", StringComparison.OrdinalIgnoreCase)) SnmpOutput.Text += "\nInstall Net-SNMP first (for example: brew install net-snmp).";
    }
    private async void PortCheck_Click(object? sender, RoutedEventArgs e)
    {
        var host = PortHost.Text?.Trim() ?? ""; var port = (int)(PortNumber.Value ?? 443); var started = Stopwatch.StartNew();
        try
        {
            if (PortProtocol.SelectedIndex == 1) { using var udp = new UdpClient(); await udp.SendAsync([], 0, host, port); PortOutput.Text = $"UDP datagram sent to {host}:{port} in {started.ElapsedMilliseconds} ms. UDP cannot confirm that the remote service accepted it."; }
            else { using var client = new TcpClient(); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3)); await client.ConnectAsync(host, port, timeout.Token); PortOutput.Text = $"OPEN  {host}:{port}  {started.ElapsedMilliseconds} ms"; }
        }
        catch (Exception ex) { PortOutput.Text = $"CLOSED / UNREACHABLE  {host}:{port}\n{ex.Message}"; }
    }
    private async void SubnetScan_Click(object? sender, RoutedEventArgs e)
    {
        cancellation?.Cancel(); cancellation = new(); SubnetOutput.Text = "Scanning...";
        try
        {
            var addresses = Addresses(SubnetInput.Text ?? "").Take(4096).ToList();
            var results = new List<string>(); using var gate = new SemaphoreSlim(64);
            var tasks = addresses.Select(async address => { await gate.WaitAsync(cancellation.Token); try { using var ping = new Ping(); var reply = await ping.SendPingAsync(address, 700); if (reply.Status == IPStatus.Success) { string name; try { name = (await Dns.GetHostEntryAsync(address)).HostName; } catch { name = "—"; } lock (results) results.Add($"{address,-40} {reply.RoundtripTime,5} ms  {name}"); } } finally { gate.Release(); } });
            await Task.WhenAll(tasks); SubnetOutput.Text = results.Count == 0 ? "No reachable hosts found." : string.Join(Environment.NewLine, results.OrderBy(x => x));
        }
        catch (OperationCanceledException) { SubnetOutput.Text += "\nCancelled."; }
        catch (Exception ex) { SubnetOutput.Text = ex.Message; }
    }
    private void Cancel_Click(object? sender, RoutedEventArgs e) => cancellation?.Cancel();
    private async void PortScan_Click(object? sender, RoutedEventArgs e)
    {
        var host = ScanHost.Text?.Trim() ?? ""; var ports = ParsePorts(PortRange.Text ?? "").Distinct().Take(4096).ToList(); var open = new List<int>();
        await Parallel.ForEachAsync(ports, new ParallelOptions { MaxDegreeOfParallelism = 80 }, async (port, token) => { try { using var client = new TcpClient(); using var timeout = new CancellationTokenSource(700); await client.ConnectAsync(host, port, timeout.Token); lock (open) open.Add(port); } catch { } });
        PortScanOutput.Text = open.Count == 0 ? "No open TCP ports found." : "Open TCP ports:\n" + string.Join("\n", open.OrderBy(value => value));
    }
    private void Calculate_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var parts = (CalculatorInput.Text ?? "").Split('/'); var ip = IPAddress.Parse(parts[0]); var prefix = int.Parse(parts[1]);
            if (ip.AddressFamily != AddressFamily.InterNetwork || prefix is < 0 or > 32) throw new FormatException("Enter an IPv4 address with /prefix.");
            var value = BitConverter.ToUInt32(ip.GetAddressBytes().Reverse().ToArray()); var mask = prefix == 0 ? 0u : uint.MaxValue << (32 - prefix); var network = value & mask; var broadcast = network | ~mask;
            string I(uint v) => new IPAddress(BitConverter.GetBytes(v).Reverse().ToArray()).ToString();
            var usable = prefix >= 31 ? Math.Max(0, (long)(broadcast - network + 1)) : Math.Max(0, (long)(broadcast - network - 1));
            CalculatorOutput.Text = $"Address          {ip}\nPrefix           /{prefix}\nSubnet mask      {I(mask)}\nInverted mask    {I(~mask)}\n\nNetwork          {I(network)}\nFirst IP         {I(prefix >= 31 ? network : network + 1)}\nLast IP          {I(prefix >= 31 ? broadcast : broadcast - 1)}\nBroadcast        {I(broadcast)}\nHosts            {usable:N0}";
        }
        catch (Exception ex) { CalculatorOutput.Text = ex.Message; }
    }
    private static IEnumerable<IPAddress> Addresses(string cidr)
    {
        var parts = cidr.Split('/'); var ip = IPAddress.Parse(parts[0]); var prefix = int.Parse(parts[1]); if (ip.AddressFamily != AddressFamily.InterNetwork || prefix is < 0 or > 32) throw new FormatException("Enter an IPv4 subnet with /prefix.");
        var value = BitConverter.ToUInt32(ip.GetAddressBytes().Reverse().ToArray()); var mask = prefix == 0 ? 0u : uint.MaxValue << (32 - prefix); var start = value & mask; var end = start | ~mask;
        if (prefix < 31) { start++; end--; } for (var current = start; current <= end; current++) { yield return new IPAddress(BitConverter.GetBytes(current).Reverse().ToArray()); if (current == uint.MaxValue) break; }
    }
    private static IEnumerable<int> ParsePorts(string text)
    {
        foreach (var token in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var range = token.Split('-', 2); if (range.Length == 2 && int.TryParse(range[0], out var first) && int.TryParse(range[1], out var last)) for (var port = Math.Max(1, first); port <= Math.Min(65535, last); port++) yield return port;
            else if (int.TryParse(token, out var port) && port is >= 1 and <= 65535) yield return port;
        }
    }
    private static async Task<string> RunProcess(string file, params string[] arguments)
    {
        try { var start = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false }; foreach (var argument in arguments) start.ArgumentList.Add(argument); using var process = Process.Start(start)!; var stdout = await process.StandardOutput.ReadToEndAsync(); var stderr = await process.StandardError.ReadToEndAsync(); await process.WaitForExitAsync(); return string.IsNullOrWhiteSpace(stdout) ? stderr : stdout + (string.IsNullOrWhiteSpace(stderr) ? "" : "\n" + stderr); }
        catch (Exception ex) { return ex.Message; }
    }
}
