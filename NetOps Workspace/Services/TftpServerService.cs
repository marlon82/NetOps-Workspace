using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NetOps.Workspace.Services
{
    internal sealed record TftpLogEntry(DateTime Time, string Client, string Operation, string File, string Status);

    internal sealed class TftpServerService : IAsyncDisposable
    {
        const int BlockSize = 512;
        UdpClient listener;
        CancellationTokenSource stop;
        string root;
        public bool IsRunning => listener != null;
        public event Action<TftpLogEntry> Log;

        public Task StartAsync(string rootFolder, IPAddress address, int port)
        {
            if (IsRunning) throw new InvalidOperationException("The TFTP server is already running.");
            if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
            Directory.CreateDirectory(rootFolder);
            root = Path.GetFullPath(rootFolder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            listener = new UdpClient(new IPEndPoint(address, port));
            stop = new CancellationTokenSource();
            _ = ListenAsync(stop.Token);
            return Task.CompletedTask;
        }

        public async Task StopAsync()
        {
            if (!IsRunning) return;
            stop.Cancel(); listener.Dispose(); listener = null;
            stop.Dispose(); stop = null;
            await Task.CompletedTask;
        }

        async Task ListenAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var request = await listener.ReceiveAsync(token);
                    _ = HandleAsync(request.Buffer, request.RemoteEndPoint, token);
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (Exception ex) { Write("-", "Server", "", ex.Message); }
            }
        }

        async Task HandleAsync(byte[] packet, IPEndPoint client, CancellationToken token)
        {
            if (packet.Length < 4) return;
            var opcode = (packet[0] << 8) | packet[1];
            var fields = Encoding.ASCII.GetString(packet, 2, packet.Length - 2).Split('\0');
            var requested = fields.FirstOrDefault() ?? "";
            if (opcode is not (1 or 2)) return;
            string path;
            try { path = Resolve(requested); }
            catch (Exception ex) { await SendErrorAsync(client, 2, ex.Message); Write(client.ToString(), opcode == 1 ? "Download" : "Upload", requested, "Rejected"); return; }
            try
            {
                if (opcode == 1) await SendFileAsync(path, requested, client, token);
                else await ReceiveFileAsync(path, requested, client, token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Write(client.ToString(), opcode == 1 ? "Download" : "Upload", requested, "Failed: " + ex.Message); }
        }

        async Task SendFileAsync(string path, string name, IPEndPoint client, CancellationToken token)
        {
            if (!File.Exists(path)) { await SendErrorAsync(client, 1, "File not found"); Write(client.ToString(), "Download", name, "Not found"); return; }
            using var transfer = new UdpClient(0); transfer.Connect(client); using var file = File.OpenRead(path);
            ushort block = 1; var buffer = new byte[BlockSize];
            while (true)
            {
                var count = await file.ReadAsync(buffer.AsMemory(0, buffer.Length), token);
                var packet = new byte[count + 4]; packet[1] = 3; packet[2] = (byte)(block >> 8); packet[3] = (byte)block; Buffer.BlockCopy(buffer, 0, packet, 4, count);
                await ExchangeAsync(transfer, packet, 4, block, token);
                if (count < BlockSize) break;
                block++;
            }
            Write(client.ToString(), "Download", name, file.Length + " bytes");
        }

        async Task ReceiveFileAsync(string path, string name, IPEndPoint client, CancellationToken token)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var transfer = new UdpClient(0); transfer.Connect(client);
            await transfer.SendAsync(Ack(0), token);
            var temporary = path + ".tftp-part"; long total = 0; ushort expected = 1;
            try
            {
                await using var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None);
                while (true)
                {
                    var received = await ReceiveWithTimeoutAsync(transfer, token);
                    if (received.Length < 4 || received[1] != 3) continue;
                    var block = (ushort)((received[2] << 8) | received[3]);
                    if (block == expected)
                    {
                        var count = received.Length - 4; await file.WriteAsync(received.AsMemory(4, count), token); total += count;
                        await transfer.SendAsync(Ack(block), token); expected++;
                        if (count < BlockSize) break;
                    }
                    else await transfer.SendAsync(Ack((ushort)(expected - 1)), token);
                }
                await file.FlushAsync(token);
                File.Move(temporary, path, true);
                Write(client.ToString(), "Upload", name, total + " bytes");
            }
            finally { try { if (File.Exists(temporary)) File.Delete(temporary); } catch { } }
        }

        static async Task ExchangeAsync(UdpClient client, byte[] packet, byte expectedOpcode, ushort block, CancellationToken token)
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                await client.SendAsync(packet, token);
                try
                {
                    var answer = await ReceiveWithTimeoutAsync(client, token);
                    if (answer.Length >= 4 && answer[1] == expectedOpcode && ((answer[2] << 8) | answer[3]) == block) return;
                    if (answer.Length >= 4 && answer[1] == 5) throw new IOException(Encoding.ASCII.GetString(answer, 4, Math.Max(0, answer.Length - 5)));
                }
                catch (TimeoutException) { }
            }
            throw new TimeoutException("The TFTP client did not acknowledge the transfer.");
        }

        static async Task<byte[]> ReceiveWithTimeoutAsync(UdpClient client, CancellationToken token)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(4));
            try { return (await client.ReceiveAsync(timeout.Token)).Buffer; }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new TimeoutException(); }
        }

        string Resolve(string requested)
        {
            if (string.IsNullOrWhiteSpace(requested) || requested.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0) throw new InvalidDataException("Invalid file name");
            var relative = requested.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            var full = Path.GetFullPath(Path.Combine(root, relative));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new UnauthorizedAccessException("Path traversal is not allowed");
            return full;
        }

        async Task SendErrorAsync(IPEndPoint endpoint, ushort code, string message)
        {
            using var client = new UdpClient(0); var text = Encoding.ASCII.GetBytes(message); var packet = new byte[text.Length + 5]; packet[1] = 5; packet[2] = (byte)(code >> 8); packet[3] = (byte)code; Buffer.BlockCopy(text, 0, packet, 4, text.Length);
            await client.SendAsync(packet, packet.Length, endpoint);
        }
        static byte[] Ack(ushort block) => new byte[] { 0, 4, (byte)(block >> 8), (byte)block };
        void Write(string client, string operation, string file, string status) => Log?.Invoke(new TftpLogEntry(DateTime.Now, client, operation, file, status));
        public async ValueTask DisposeAsync() => await StopAsync();
    }
}
