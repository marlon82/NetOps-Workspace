using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using ACLISessionManager.Wpf.Models;
using NetOps.Relay.Protocol;
using Renci.SshNet;

namespace ACLISessionManager.Wpf.Services
{
    internal static class RoutedSshClients
    {
        public static SftpClient Sftp(SessionNode node, string user, string password) { var endpoint = RelayTcpBridge.Resolve(node.Host, node.Port, node.FilePath); return new SftpClient(endpoint.Host, endpoint.Port, user, password); }
        public static ScpClient Scp(SessionNode node, string user, string password, IRemotePathTransformation transformation) { var endpoint = RelayTcpBridge.Resolve(node.Host, node.Port, node.FilePath); return new ScpClient(endpoint.Host, endpoint.Port, user, password, transformation); }
        public static SshClient Ssh(SessionNode node, string user, string password) { var endpoint = RelayTcpBridge.Resolve(node.Host, node.Port, node.FilePath); return new SshClient(endpoint.Host, endpoint.Port, user, password); }
        public static SftpClient Sftp(SessionNode node, string user, string password, RelayProfile relay) { var endpoint = RelayTcpBridge.Resolve(node.Host, node.Port, relay); return new SftpClient(endpoint.Host, endpoint.Port, user, password); }
        public static ScpClient Scp(SessionNode node, string user, string password, IRemotePathTransformation transformation, RelayProfile relay) { var endpoint = RelayTcpBridge.Resolve(node.Host, node.Port, relay); return new ScpClient(endpoint.Host, endpoint.Port, user, password, transformation); }
        public static SshClient Ssh(SessionNode node, string user, string password, RelayProfile relay) { var endpoint = RelayTcpBridge.Resolve(node.Host, node.Port, relay); return new SshClient(endpoint.Host, endpoint.Port, user, password); }
    }
    internal static class RelayOperationContext
    {
        private sealed record Route(RelayProfile Profile);
        private static readonly AsyncLocal<Route> Current = new();
        public static RelayProfile Resolve(string host) => !RelayFeatureAccess.IsUnlocked ? null : Current.Value != null ? Current.Value.Profile : RelayRouteResolver.Resolve(host);
        public static IDisposable ForHost(string host, string sessionPath = null)
        {
            var previous = Current.Value; Current.Value = new Route(RelayRouteResolver.Resolve(host, sessionPath));
            return new Scope(() => Current.Value = previous);
        }
        public static IDisposable ForRoute(string route)
        {
            var previous = Current.Value; Current.Value = new Route(RelayRouteResolver.ResolveRoute(route));
            return new Scope(() => Current.Value = previous);
        }
        private sealed class Scope(Action restore) : IDisposable { public void Dispose() => restore(); }
    }
    internal sealed class RoutedPingReply
    {
        public IPStatus Status { get; init; }
        public IPAddress Address { get; init; }
        public long RoundtripTime { get; init; }
        public PingOptions Options { get; init; }
    }
    internal static class RelayNetworkProbe
    {
        public static Task<RoutedPingReply> PingAsync(string host, int timeout) => PingAsync(host, TimeSpan.FromMilliseconds(timeout), Array.Empty<byte>(), new PingOptions(128, true), default);
        public static Task<RoutedPingReply> PingAsync(IPAddress address, TimeSpan timeout, byte[] payload, PingOptions options, CancellationToken token) => PingAsync(address.ToString(), timeout, payload, options, token);
        public static async Task<RoutedPingReply> PingAsync(string host, TimeSpan timeout, byte[] payload, PingOptions options, CancellationToken token)
        {
            var relay = RelayOperationContext.Resolve(host);
            if (relay != null)
            {
                using var client = new NetOpsRelayClient(relay);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(timeout + TimeSpan.FromSeconds(25));
                var reply = await client.PostAsync<NetworkProbeResult>("ping", new NetworkProbeOperation { Target = host, TimeoutMilliseconds = (int)timeout.TotalMilliseconds, Ttl = options.Ttl, DontFragment = options.DontFragment, PayloadSize = payload.Length }, deadline.Token);
                return new RoutedPingReply { Status = Enum.TryParse<IPStatus>(reply.Status, out var status) ? status : IPStatus.Unknown, Address = IPAddress.TryParse(reply.Address, out var address) ? address : null, RoundtripTime = reply.RoundtripTime };
            }
            using var ping = new Ping(); var direct = await ping.SendPingAsync(host, timeout, payload, options, token);
            return new RoutedPingReply { Status = direct.Status, Address = direct.Address, RoundtripTime = direct.RoundtripTime, Options = direct.Options };
        }
        public static async Task<IPAddress[]> ResolveAddressesAsync(string host, CancellationToken token)
        {
            var relay = RelayOperationContext.Resolve(host);
            if (relay == null) return await Dns.GetHostAddressesAsync(host, token);
            using var client = new NetOpsRelayClient(relay);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(TimeSpan.FromSeconds(25));
            var addresses = await client.PostAsync<string[]>("resolve", new NetworkProbeOperation { Target = host }, deadline.Token);
            RelayRouteResolver.RegisterDiscovered(relay, addresses);
            return addresses.Select(IPAddress.Parse).ToArray();
        }
        public static async Task<NetworkProbeResult> RemotePortAsync(string host, int port, bool udp, byte[] payload, int timeout, CancellationToken token)
        {
            var relay = RelayOperationContext.Resolve(host);
            if (relay == null) return null;
            using var client = new NetOpsRelayClient(relay);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(TimeSpan.FromMilliseconds(timeout) + TimeSpan.FromSeconds(25));
            return await client.PostAsync<NetworkProbeResult>(udp ? "udp-probe" : "tcp-probe", new NetworkProbeOperation { Target = host, Port = port, UdpPayload = payload ?? Array.Empty<byte>(), TimeoutMilliseconds = timeout }, deadline.Token);
        }
    }
    internal static class RelaySnmpOperations
    {
        public static async Task<T> CallAsync<T>(RelayProfile relay, string action, SnmpOperation request, CancellationToken token)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromMinutes(5));
            using var client = new NetOpsRelayClient(relay); return await client.PostAsync<T>("snmp/" + action, request, timeout.Token);
        }
        public static async Task<List<SnmpDiscoveredDevice>> DiscoverAsync(RelayProfile relay, DiscoveryOperation request, IProgress<string> progress, CancellationToken token)
        {
            progress?.Report(LocalizationService.Text("Topology discovery is running on relay ") + relay.Name);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromMinutes(30));
            using var client = new NetOpsRelayClient(relay);
            var devices = await client.PostAsync<List<SnmpDiscoveredDevice>>("snmp/discover", request, timeout.Token);
            RelayRouteResolver.RegisterDiscovered(relay, devices.Select(d => d.Address));
            progress?.Report(LocalizationService.Text("Relay discovery completed: ") + devices.Count + LocalizationService.Text(" devices.")); return devices;
        }
    }
}
