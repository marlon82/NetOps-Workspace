using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace ACLISessionManager.Wpf.Services
{
    internal readonly record struct RoutedEndpoint(string Host, int Port);

    /// <summary>Loopback bridge for existing ACLI, SSH.NET, RDP and browser transports.</summary>
    internal sealed class RelayTcpBridge : IDisposable
    {
        private static readonly ConcurrentDictionary<string, Lazy<Task<RelayTcpBridge>>> Bridges = new();
        private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource stop = new();
        private readonly NetOpsRelayClient client;
        private readonly string host;
        private readonly int port;
        private readonly SemaphoreSlim gate;
        private RelayTcpBridge(RelayProfile relay, string host, int port)
        {
            this.host = host; this.port = port; client = new NetOpsRelayClient(relay); gate = new SemaphoreSlim(relay.MaxParallelConnections);
            listener.Start(); _ = AcceptAsync();
        }
        static RelayTcpBridge() { RelayFeatureAccess.Changed += () => { if (!RelayFeatureAccess.IsUnlocked) CloseAll(); }; }
        public static RoutedEndpoint Resolve(string host, int port, string sessionPath = null) => ResolveAsync(host, port, sessionPath, default).GetAwaiter().GetResult();
        public static async Task<RoutedEndpoint> ResolveAsync(string host, int port, string sessionPath, CancellationToken token)
        {
            var relay = RelayRouteResolver.Resolve(host, sessionPath);
            return await ResolveAsync(host, port, relay, token);
        }
        public static Task<RoutedEndpoint> ResolveRouteAsync(string host, int port, string route, CancellationToken token)
            => ResolveAsync(host, port, RelayRouteResolver.ResolveRoute(route), token);
        internal static RoutedEndpoint Resolve(string host, int port, RelayProfile relay)
            => ResolveAsync(host, port, relay, default).GetAwaiter().GetResult();
        public static RoutedEndpoint Reopen(string host, int port, string sessionPath = null)
            => ReopenAsync(host, port, sessionPath, default).GetAwaiter().GetResult();
        public static async Task<RoutedEndpoint> ReopenAsync(string host, int port, string sessionPath, CancellationToken token)
        {
            var relay = RelayRouteResolver.Resolve(host, sessionPath);
            if (relay == null) return new RoutedEndpoint(host, port);

            var key = relay.Id + "|" + host.ToLowerInvariant() + "|" + port;
            if (Bridges.TryRemove(key, out var stale) && stale.IsValueCreated)
            {
                try { (await stale.Value).Dispose(); }
                catch { /* A failed bridge has no live resources left to release. */ }
            }
            return await ResolveAsync(host, port, relay, token);
        }
        private static async Task<RoutedEndpoint> ResolveAsync(string host, int port, RelayProfile relay, CancellationToken token)
        {
            if (relay == null) return new RoutedEndpoint(host, port);
            if (relay.TryDirectFirst)
            {
                try { using var direct = new TcpClient(); using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(2000); await direct.ConnectAsync(host, port, timeout.Token); return new RoutedEndpoint(host, port); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (SocketException) { }
                catch (OperationCanceledException) { }
            }
            var key = relay.Id + "|" + host.ToLowerInvariant() + "|" + port;
            var lazy = Bridges.GetOrAdd(key, _ => new Lazy<Task<RelayTcpBridge>>(async () =>
            {
                using var probe = new NetOpsRelayClient(relay);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                // Verify target permission/reachability before returning a listening port.
                using var socket = await probe.OpenTcpAsync(host, port, timeout.Token);
                return new RelayTcpBridge(relay, host, port);
            }));
            try
            {
                var bridge = await lazy.Value.WaitAsync(token);
                return new RoutedEndpoint("127.0.0.1", ((IPEndPoint)bridge.listener.LocalEndpoint).Port);
            }
            catch { if (lazy.IsValueCreated && lazy.Value.IsFaulted) Bridges.TryRemove(key, out _); throw; }
        }
        private async Task AcceptAsync()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    var connection = await listener.AcceptTcpClientAsync(stop.Token);
                    if (!gate.Wait(0)) { connection.Dispose(); continue; }
                    _ = ForwardAsync(connection);
                }
            }
            catch (OperationCanceledException) { }
            catch (SocketException) when (stop.IsCancellationRequested) { }
            catch (ObjectDisposedException) when (stop.IsCancellationRequested) { }
        }
        private async Task ForwardAsync(TcpClient connection)
        {
            using (connection)
            using (var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
            {
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token); timeout.CancelAfter(30000);
                    using var socket = await client.OpenTcpAsync(host, port, timeout.Token);
                    using var stream = connection.GetStream();
                    var outgoing = PumpToSocketAsync(stream, socket, cancellation.Token);
                    var incoming = PumpFromSocketAsync(socket, stream, cancellation.Token);
                    await Task.WhenAny(outgoing, incoming); cancellation.Cancel();
                    try { await Task.WhenAll(outgoing, incoming); } catch (OperationCanceledException) { }
                }
                catch (Exception ex) when (ex is OperationCanceledException || ex is WebSocketException || ex is System.IO.IOException || ex is SocketException || ex is ObjectDisposedException) { }
                finally { gate.Release(); }
            }
        }
        private static async Task PumpToSocketAsync(NetworkStream stream, ClientWebSocket socket, CancellationToken token)
        {
            var buffer = new byte[65536]; int count;
            while ((count = await stream.ReadAsync(buffer, token)) > 0) await socket.SendAsync(buffer.AsMemory(0, count), WebSocketMessageType.Binary, true, token);
        }
        private static async Task PumpFromSocketAsync(ClientWebSocket socket, NetworkStream stream, CancellationToken token)
        {
            var buffer = new byte[65536];
            while (socket.State == WebSocketState.Open) { var result = await socket.ReceiveAsync(buffer.AsMemory(), token); if (result.MessageType == WebSocketMessageType.Close) break; if (result.MessageType != WebSocketMessageType.Binary) throw new System.IO.InvalidDataException("Unexpected relay frame."); await stream.WriteAsync(buffer.AsMemory(0, result.Count), token); }
        }
        public static void CloseAll()
        {
            foreach (var pair in Bridges.ToArray()) if (Bridges.TryRemove(pair.Key, out var lazy) && lazy.IsValueCreated)
                _ = lazy.Value.ContinueWith(task => { if (task.Status == TaskStatus.RanToCompletion) task.Result.Dispose(); }, TaskScheduler.Default);
        }
        public void Dispose() { stop.Cancel(); listener.Stop(); client.Dispose(); }
    }
}
