using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NetOps.Relay.Protocol;

namespace NetOps.Workspace.Services
{
    internal sealed class NetOpsRelayClient : IDisposable
    {
        private readonly RelayProfile profile;
        private readonly X509Certificate2 certificate;
        private readonly HttpClient http;
        private static readonly ConcurrentDictionary<string, SemaphoreSlim> RequestGates = new();
        private readonly SemaphoreSlim requestGate;
        internal static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        public NetOpsRelayClient(RelayProfile profile)
        {
            if (!RelayFeatureAccess.IsUnlocked) throw new InvalidOperationException(LocalizationService.Text("Relay access is locked."));
            profile.Validate(); this.profile = profile;
            requestGate = RequestGates.GetOrAdd(profile.Id + "|" + profile.MaxParallelConnections, _ => new SemaphoreSlim(profile.MaxParallelConnections));
            // Schannel client authentication needs a user key handle; omit PersistKeySet so it is released on disposal.
            certificate = X509CertificateLoader.LoadPkcs12FromFile(profile.ClientCertificatePath, profile.ClientCertificatePassword, X509KeyStorageFlags.UserKeySet);
            if (!certificate.HasPrivateKey) throw new InvalidOperationException(LocalizationService.Text("The client certificate has no private key."));
            var handler = new HttpClientHandler { AllowAutoRedirect = false }; handler.ClientCertificates.Add(certificate);
            handler.ServerCertificateCustomValidationCallback = (_, cert, chain, errors) => VerifyServer(cert, errors);
            http = new HttpClient(handler) { BaseAddress = new Uri(profile.ApiUrl.TrimEnd('/') + "/"), Timeout = Timeout.InfiniteTimeSpan };
        }
        private bool VerifyServer(X509Certificate2 cert, SslPolicyErrors errors)
        {
            if (cert == null || DateTime.UtcNow < cert.NotBefore.ToUniversalTime() || DateTime.UtcNow > cert.NotAfter.ToUniversalTime()) return false;
            if ((errors & (SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateNotAvailable)) != 0) return false;
            // Exact out-of-band pin also permits a private/self-signed relay certificate.
            return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(RelayProfile.NormalizeFingerprint(profile.ServerCertificateSha256)), cert.GetCertHash(HashAlgorithmName.SHA256));
        }
        public async Task<RelayCapabilities> CapabilitiesAsync(CancellationToken token)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var info = await http.GetFromJsonAsync<RelayCapabilities>("v1/capabilities", JsonOptions, timeout.Token);
            if (info?.ProtocolVersion != 1) throw new InvalidDataException(LocalizationService.Text("Unsupported relay protocol version."));
            return info;
        }
        public async Task<string> DiagnosticsAsync(CancellationToken token)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await http.GetAsync("v1/diagnostics/log", timeout.Token);
            await RequireSuccessAsync(response, timeout.Token);
            return await response.Content.ReadAsStringAsync(timeout.Token);
        }
        public async Task<RelayRetentionSettings> SetRetentionAsync(int retentionMinutes, CancellationToken token)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await http.PutAsJsonAsync("v1/settings/retention", new RelayRetentionSettings { RetentionMinutes = retentionMinutes }, JsonOptions, timeout.Token);
            await RequireSuccessAsync(response, timeout.Token);
            return await response.Content.ReadFromJsonAsync<RelayRetentionSettings>(JsonOptions, timeout.Token)
                ?? throw new InvalidDataException(LocalizationService.Text("Empty relay response."));
        }
        public async Task<RelayTargetNetworkSettings> SetTargetNetworksAsync(string[] targetNetworks, CancellationToken token)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await http.PutAsJsonAsync("v1/settings/target-networks", new RelayTargetNetworkSettings { TargetNetworks = targetNetworks }, JsonOptions, timeout.Token);
            await RequireSuccessAsync(response, timeout.Token);
            return await response.Content.ReadFromJsonAsync<RelayTargetNetworkSettings>(JsonOptions, timeout.Token)
                ?? throw new InvalidDataException(LocalizationService.Text("Empty relay response."));
        }
        public async Task<RelayPortSettings> SetPortsAsync(int[] tcpPorts, int[] udpPorts, int[] xiqSeApiPorts, CancellationToken token)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var request = new RelayPortSettings { TcpPorts = tcpPorts, UdpPorts = udpPorts, XiqSeApiPorts = xiqSeApiPorts };
            using var response = await http.PutAsJsonAsync("v1/settings/ports", request, JsonOptions, timeout.Token);
            await RequireSuccessAsync(response, timeout.Token);
            return await response.Content.ReadFromJsonAsync<RelayPortSettings>(JsonOptions, timeout.Token)
                ?? throw new InvalidDataException(LocalizationService.Text("Empty relay response."));
        }
        public async Task<IReadOnlyList<RelayStoredImage>> ImagesAsync(CancellationToken token)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await http.GetAsync("v1/images", timeout.Token);
            await RequireSuccessAsync(response, timeout.Token);
            var json = await response.Content.ReadAsStringAsync(timeout.Token);
            if (string.IsNullOrWhiteSpace(json)) return Array.Empty<RelayStoredImage>();
            return JsonSerializer.Deserialize<RelayStoredImage[]>(json, JsonOptions) ?? Array.Empty<RelayStoredImage>();
        }
        public async Task RestartAsync(CancellationToken token)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var response = await http.PostAsync("v1/restart", null, timeout.Token);
            await RequireSuccessAsync(response, timeout.Token);
        }
        public async Task SetImageFileNameAsync(string hash, string fileName, CancellationToken token)
        {
            using var response = await http.PutAsJsonAsync("v1/images/" + hash + "/metadata", new RelayImageMetadata { FileName = fileName }, JsonOptions, token);
            await RequireSuccessAsync(response, token);
        }
        public async Task<T> PostAsync<T>(string action, object body, CancellationToken token)
        {
            await requestGate.WaitAsync(token);
            try
            {
                for (var attempt = 0; ; attempt++)
                {
                    using var response = await http.PostAsJsonAsync("v1/" + action, body, JsonOptions, token);
                    if ((int)response.StatusCode == 429 && attempt < 20) { await Task.Delay(Math.Min(1000, 100 + attempt * 100), token); continue; }
                    await RequireSuccessAsync(response, token);
                    return await response.Content.ReadFromJsonAsync<T>(JsonOptions, token) ?? throw new InvalidDataException(LocalizationService.Text("Empty relay response."));
                }
            }
            finally { requestGate.Release(); }
        }
        public async Task<ClientWebSocket> OpenTcpAsync(string host, int port, CancellationToken token)
        {
            var socket = new ClientWebSocket(); socket.Options.ClientCertificates.Add(certificate);
            socket.Options.CollectHttpResponseDetails = true;
            socket.Options.RemoteCertificateValidationCallback = (_, cert, chain, errors) => cert != null && VerifyServer(new X509Certificate2(cert), errors);
            var builder = new UriBuilder(profile.ApiUrl) { Scheme = "wss", Path = "/v1/tcp", Query = "target=" + Uri.EscapeDataString(host) + "&port=" + port };
            try { await socket.ConnectAsync(builder.Uri, token); return socket; }
            catch (WebSocketException)
            {
                var code = socket.HttpResponseHeaders != null && socket.HttpResponseHeaders.TryGetValue("X-NetOps-Relay-Error", out var reasons) ? reasons.FirstOrDefault() : null;
                string relayVersion = null;
                try
                {
                    using var versionTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    relayVersion = (await CapabilitiesAsync(versionTimeout.Token))?.RelayVersion;
                }
                catch { }
                var reason = code switch {
                    "dns_failed" => "DNS resolution on the relay failed. Check the target hostname and the relay DNS configuration.",
                    "dns_timeout" => "DNS resolution on the relay timed out. Check the relay DNS server.",
                    "target_unreachable" => "The target is unreachable from the relay (host or network unreachable / no route to host). Check the device, routing and firewall.",
                    "connection_refused" => "The target refused the TCP connection. Check the session port and whether SSH or Telnet is enabled.",
                    "connect_timeout" => "The TCP connection from the relay to the target timed out. Check the device, routing and firewall.",
                    "connect_failed" => "The relay could not establish a TCP connection to the target.",
                    "policy_denied" => "The relay denied access. Check the allowed target networks and ports.",
                    "policy_target_denied" => "The relay denied the target address. Add the target network to the relay allowlist.",
                    "policy_port_denied" => "The relay denied the target port. Add the required TCP or UDP port to the relay configuration.",
                    "policy_host_key_denied" => "The relay rejected the device SSH host key. Verify that the device host key has not changed.",
                    _ => null
                };
                var status = (int)socket.HttpStatusCode;
                socket.Dispose();
                if (reason == null) reason = status == 502 || status == 504
                    ? string.IsNullOrWhiteSpace(relayVersion)
                        ? "The relay could not open the target tunnel. This legacy relay does not report its version or detailed DNS/TCP diagnostics. Update the Linux relay, then test the target from the relay host."
                        : "The relay could not open the target tunnel. Check target reachability, routing, firewall and the relay journal."
                    : "The relay tunnel could not be opened. Check relay connectivity, certificates and the relay journal.";
                var versionText = string.IsNullOrWhiteSpace(relayVersion) ? LocalizationService.Text("legacy / not reported") : relayVersion;
                throw new IOException(string.Format(LocalizationService.Text("Relay: {0}\nRelay version: {1}\nTarget: {2}:{3}\n\n{4}"), profile.Name, versionText, host, port, LocalizationService.Text(reason)));
            }
            catch { socket.Dispose(); throw; }
        }
        public Task<RelayImage> UploadImageAsync(string path, CancellationToken token) => UploadImageAsync(path, null, token);
        public async Task<RelayImage> UploadImageAsync(string path, Action<RelayProgress> progress, CancellationToken token)
        {
            using var file = File.OpenRead(path);
            progress?.Invoke(new RelayProgress { Stage = "hashing", TotalBytes = file.Length });
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(file, token)); file.Position = 0;

            // Current relays can verify an existing SHA-256 object before a body is sent.
            // A legacy relay answers 404/405 and transparently falls back to PUT.
            using (var lookup = await http.GetAsync("v1/images/" + hash + "?size=" + file.Length, token))
            {
                if (lookup.IsSuccessStatusCode)
                {
                    var cached = await lookup.Content.ReadFromJsonAsync<RelayImage>(JsonOptions, token);
                    if (cached == null || cached.Size != file.Length || !hash.Equals(cached.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(LocalizationService.Text("Relay image verification failed."));
                    cached.AlreadyPresent = true;
                    await SetImageFileNameAsync(hash, Path.GetFileName(path), token);
                    progress?.Invoke(new RelayProgress { Stage = "cached", Percent = 100, BytesTransferred = file.Length, TotalBytes = file.Length, Reused = true, Completed = true });
                    return cached;
                }
                if (lookup.StatusCode != HttpStatusCode.NotFound && lookup.StatusCode != HttpStatusCode.MethodNotAllowed)
                    await RequireSuccessAsync(lookup, token);
            }

            using var content = new ProgressStreamContent(file, (sent, total) => progress?.Invoke(new RelayProgress
            {
                Stage = "staging", Percent = (int)Math.Min(100, sent * 100L / Math.Max(1L, total)),
                BytesTransferred = sent, TotalBytes = total,
            }), token);
            using var request = new HttpRequestMessage(HttpMethod.Put, "v1/images/" + hash) { Content = content };
            request.Headers.Add("X-NetOps-Image-Name", Path.GetFileName(path));
            content.Headers.ContentLength = file.Length;
            using var response = await http.SendAsync(request, token); await RequireSuccessAsync(response, token);
            var image = await response.Content.ReadFromJsonAsync<RelayImage>(JsonOptions, token);
            if (image == null || image.Size != file.Length || !hash.Equals(image.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(LocalizationService.Text("Relay image verification failed."));
            progress?.Invoke(new RelayProgress { Stage = image.AlreadyPresent ? "cached" : "staged", Percent = 100, BytesTransferred = file.Length, TotalBytes = file.Length, Reused = image.AlreadyPresent, Completed = true });
            return image;
        }
        public async Task<RelayUpdateResult> UpdateWindowsAsync(string installerPath, IProgress<int> progress, CancellationToken token)
        {
            await using var file = File.OpenRead(installerPath);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(file, token));
            file.Position = 0;
            using var content = new ProgressStreamContent(file, (sent, total) => progress?.Report((int)Math.Min(100, sent * 100L / Math.Max(1L, total))), token);
            content.Headers.ContentLength = file.Length;
            using var request = new HttpRequestMessage(HttpMethod.Put, "v1/update/windows") { Content = content };
            request.Headers.Add("X-NetOps-Installer-Sha256", hash);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token);
            await RequireSuccessAsync(response, timeout.Token);
            var result = await response.Content.ReadFromJsonAsync<RelayUpdateResult>(JsonOptions, timeout.Token);
            if (result?.Accepted != true || !hash.Equals(result.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(LocalizationService.Text("The Relay did not confirm the verified Windows update."));
            return result;
        }
        public async Task<string> DistributeImageAsync(ImageDistributionOperation operation, Action<RelayProgress> progress, CancellationToken token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "v1/images/distribute") { Content = JsonContent.Create(operation, options: JsonOptions) };
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token); await RequireSuccessAsync(response, token);
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(token));
            string path = null; bool completed = false;
            while (await reader.ReadLineAsync(token) is string line)
            {
                var item = JsonSerializer.Deserialize<RelayProgress>(line, JsonOptions) ?? throw new InvalidDataException(LocalizationService.Text("Invalid relay progress."));
                if (item.Failed)
                {
                    var detail = string.IsNullOrWhiteSpace(item.ErrorMessage)
                        ? LocalizationService.Text("Relay SFTP distribution failed. Check the relay audit log and device access.")
                        : LocalizationService.Text(item.ErrorMessage);
                    throw new IOException(detail);
                }
                progress?.Invoke(item);
                if (item.Completed) { completed = true; path = item.RemotePath; }
            }
            if (!completed || string.IsNullOrEmpty(path)) throw new IOException(LocalizationService.Text("The relay disconnected before confirming upload completion."));
            return path;
        }
        public async Task DeleteImageAsync(string hash, CancellationToken token)
        {
            using var response = await http.DeleteAsync("v1/images/" + hash, token); await RequireSuccessAsync(response, token);
        }
        public async Task ReleaseImageAsync(string hash, CancellationToken token)
        {
            using var response = await http.PostAsync("v1/images/" + hash + "/release", null, token);
            // Relays before central retention do not expose a release endpoint. Do not
            // fall back to DELETE: their own cleanup policy remains the safe authority.
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed) return;
            await RequireSuccessAsync(response, token);
        }
        private static Task RequireSuccessAsync(HttpResponseMessage response, CancellationToken token)
        {
            if (!response.IsSuccessStatusCode)
            {
                var code = response.Headers.TryGetValues("X-NetOps-Relay-Error", out var values)
                    ? values.FirstOrDefault()
                    : null;
                var reason = code switch
                {
                    "dns_failed" => "DNS resolution on the relay failed. Check the XIQ-SE address and relay DNS configuration.",
                    "dns_timeout" => "DNS resolution on the relay timed out. Check the relay DNS server.",
                    "target_unreachable" => "The target is unreachable from the relay. Check routing and the target-network allowlist.",
                    "connection_refused" => "The target refused the connection. Check the configured port and XIQ-SE service.",
                    "connect_timeout" => "The TCP connection from the relay to the target timed out before TLS started. Check the route and firewall from the Relay service account.",
                    "xiq_tls_failed" => "The relay reached the target, but the HTTPS/TLS connection to XIQ-SE failed.",
                    "xiq_request_timeout" => "XIQ-SE accepted the HTTPS connection but did not finish the data query within 10 minutes.",
                    "policy_denied" => "The relay denied the target address or port. Download the relay diagnostics log to see which policy check failed.",
                    "policy_target_denied" => "The relay denied the target address. Add the target network to the relay allowlist.",
                    "policy_port_denied" => "The relay denied the requested port. Topology Discovery requires UDP 161; XIQ-SE uses the port configured in its profile.",
                    "policy_host_key_denied" => "The relay rejected the device SSH host key. Verify that the device host key has not changed.",
                    _ => null,
                };
                if (!string.IsNullOrWhiteSpace(reason)) throw new IOException(LocalizationService.Text(reason));
                throw new HttpRequestException(LocalizationService.Text("Relay rejected the operation (HTTP ") + (int)response.StatusCode + LocalizationService.Text("). Check registration, target allowlist and relay limits."));
            }
            return Task.CompletedTask;
        }
        private sealed class ProgressStreamContent : HttpContent
        {
            private readonly Stream source;
            private readonly Action<long, long> progress;
            private readonly CancellationToken token;
            public ProgressStreamContent(Stream source, Action<long, long> progress, CancellationToken token)
            {
                this.source = source; this.progress = progress; this.token = token;
            }
            protected override async Task SerializeToStreamAsync(Stream target, TransportContext context)
            {
                var buffer = new byte[128 * 1024]; long sent = 0; int read;
                while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), token)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), token);
                    sent += read; progress?.Invoke(sent, source.Length);
                }
            }
            protected override bool TryComputeLength(out long length) { length = source.Length; return true; }
        }
        public void Dispose() { http.Dispose(); certificate.Dispose(); }
    }
}
