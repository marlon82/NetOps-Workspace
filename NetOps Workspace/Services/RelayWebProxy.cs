using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NetOps.Workspace.Services
{
    /// <summary>
    /// HTTP-aware loopback proxy for browser connections routed through a NetOps Relay.
    /// It preserves the target Host header and rewrites redirects/cookie domains back to
    /// the loopback URL so the browser never tries to bypass the Relay.
    /// </summary>
    internal sealed class RelayWebProxy : IDisposable
    {
        private static readonly ConcurrentDictionary<string, Lazy<Task<RelayWebProxy>>> Proxies = new();
        private readonly HttpListener listener = new();
        private readonly CancellationTokenSource stop = new();
        private readonly RelayProfile relay;
        private readonly string targetHost;
        private readonly int targetPort;
        private string targetScheme;
        private readonly Uri publicBaseUri;
        private readonly HttpClient client;

        private RelayWebProxy(RelayProfile relay, string scheme, string host, int port, int localPort)
        {
            this.relay = relay;
            targetScheme = scheme;
            targetHost = host;
            targetPort = port;
            publicBaseUri = new Uri($"http://127.0.0.1:{localPort}/");
            listener.Prefixes.Add(publicBaseUri.AbsoluteUri);

            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.None,
                // Rapid Logic closes/reset its TLS socket after most responses.
                // A pooled RelayWebSocketStream can therefore look reusable after
                // Content-Length bytes were read while its close frame is still
                // pending. Never reuse those tunnels, and keep concurrency low so
                // the embedded server can finish large compressed assets.
                PooledConnectionIdleTimeout = TimeSpan.Zero,
                PooledConnectionLifetime = TimeSpan.Zero,
                MaxConnectionsPerServer = 2,
                ConnectCallback = ConnectThroughRelayAsync,
                SslOptions = new SslClientAuthenticationOptions
                {
                    RemoteCertificateValidationCallback = (_, _, _, _) => true
                }
            };
            client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            listener.Start();
            _ = ListenAsync();
        }

        static RelayWebProxy()
        {
            RelayFeatureAccess.Changed += () =>
            {
                if (!RelayFeatureAccess.IsUnlocked) CloseAll();
            };
        }

        public static async Task<Uri> ResolveAsync(string scheme, string host, int port, string sessionPath, CancellationToken token)
        {
            var relay = RelayRouteResolver.Resolve(host, sessionPath);
            if (relay == null)
                return BuildTargetUri(scheme, host, port, "/");

            if (relay.TryDirectFirst)
            {
                try
                {
                    using var direct = new TcpClient();
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(2000);
                    await direct.ConnectAsync(host, port, timeout.Token);
                    return BuildTargetUri(scheme, host, port, "/");
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (SocketException) { }
                catch (OperationCanceledException) { }
            }

            var key = string.Join("|", relay.Id, scheme.ToLowerInvariant(), host.ToLowerInvariant(), port);
            var lazy = Proxies.GetOrAdd(key, _ => new Lazy<Task<RelayWebProxy>>(async () =>
            {
                // Fail before opening the browser if the target is blocked or unreachable.
                using var probe = new NetOpsRelayClient(relay);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                using var socket = await probe.OpenTcpAsync(host, port, timeout.Token);
                var localPort = ReserveLoopbackPort();
                return new RelayWebProxy(relay, scheme, host, port, localPort);
            }));

            try
            {
                return (await lazy.Value.WaitAsync(token)).publicBaseUri;
            }
            catch
            {
                if (lazy.IsValueCreated && lazy.Value.IsFaulted) Proxies.TryRemove(key, out _);
                throw;
            }
        }

        private static int ReserveLoopbackPort()
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            return ((IPEndPoint)probe.LocalEndpoint).Port;
        }

        private async ValueTask<Stream> ConnectThroughRelayAsync(SocketsHttpConnectionContext _, CancellationToken token)
        {
            var relayClient = new NetOpsRelayClient(relay);
            try
            {
                var socket = await relayClient.OpenTcpAsync(targetHost, targetPort, token);
                return new RelayWebSocketStream(relayClient, socket);
            }
            catch
            {
                relayClient.Dispose();
                throw;
            }
        }

        private async Task ListenAsync()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    var context = await listener.GetContextAsync().WaitAsync(stop.Token);
                    _ = ProcessAsync(context);
                }
            }
            catch (OperationCanceledException) { }
            catch (HttpListenerException) when (stop.IsCancellationRequested) { }
            catch (ObjectDisposedException) when (stop.IsCancellationRequested) { }
        }

        private async Task ProcessAsync(HttpListenerContext context)
        {
            var requestTimer = Stopwatch.StartNew();
            try
            {
                if (context.Request.IsWebSocketRequest)
                {
                    await ForwardWebSocketAsync(context);
                    return;
                }

                var path = context.Request.RawUrl;
                if (string.IsNullOrWhiteSpace(path)) path = "/";
                var activeScheme = Volatile.Read(ref targetScheme);
                var targetUri = BuildTargetUri(activeScheme, targetHost, targetPort, path);
                if (context.Request.HttpMethod.Equals("POST", StringComparison.OrdinalIgnoreCase))
                {
                    await ForwardLegacyPostAsync(context, targetUri, activeScheme, requestTimer);
                    return;
                }
                HttpResponseMessage response = null;
                byte[] bufferedBody = null;
                string toleratedResponseEnd = null;
                var successfulAttempt = 0;
                var retryable = context.Request.HttpMethod.Equals("GET", StringComparison.OrdinalIgnoreCase)
                    || context.Request.HttpMethod.Equals("HEAD", StringComparison.OrdinalIgnoreCase);
                // Some Rapid Logic firmware versions abort otherwise valid large
                // static responses at a random TLS-record boundary. Direct packet
                // captures show the device itself sending RST, while an occasional
                // retry completes the same resource. Keep retries bounded but high
                // enough to obtain one complete cacheable browser asset.
                var attempts = retryable ? 30 : 1;
                using var accumulatedBody = new MemoryStream();
                var resumedResponse = false;
                for (var attempt = 1; attempt <= attempts; attempt++)
                {
                    using var request = new HttpRequestMessage(new HttpMethod(context.Request.HttpMethod), targetUri);
                    if (context.Request.HasEntityBody)
                    {
                        request.Content = new StreamContent(context.Request.InputStream);
                        // Preserve the browser's known request length. StreamContent
                        // otherwise has no computable length, so HttpClient switches to
                        // chunked transfer encoding. A number of embedded switch web
                        // servers reject chunked login POSTs with HTTP 500 or terminate
                        // their response before the advertised body has been sent.
                        if (context.Request.ContentLength64 >= 0)
                            request.Content.Headers.ContentLength = context.Request.ContentLength64;
                    }

                    CopyRequestHeaders(context.Request, request);
                    if (retryable && accumulatedBody.Length > 0)
                        request.Headers.TryAddWithoutValidation("Range", $"bytes={accumulatedBody.Length}-");
                    request.Headers.Host = HostHeader(targetHost, targetPort, activeScheme);
                    RewriteRequestOriginHeaders(context.Request, request, activeScheme);

                    try
                    {
                        // Stop after the headers and stream the body separately.
                        // This keeps a TLS EOF after a valid embedded-device body
                        // out of the retry loop, while handshake/header failures
                        // are still retried safely for GET and HEAD requests.
                        response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop.Token);
                        if (retryable)
                        {
                            if (accumulatedBody.Length > 0 && response.StatusCode != HttpStatusCode.PartialContent)
                                accumulatedBody.SetLength(0);
                            try
                            {
                                var part = await ReadCompleteBodyAsync(response, stop.Token);
                                accumulatedBody.Write(part.Body, 0, part.Body.Length);
                                bufferedBody = accumulatedBody.ToArray();
                                toleratedResponseEnd = part.ToleratedReason;
                            }
                            catch (IncompleteUpstreamBodyException ex) when (attempt < attempts)
                            {
                                accumulatedBody.Write(ex.PartialBody, 0, ex.PartialBody.Length);
                                resumedResponse = true;
                                AppendResumeDiagnostic(context.Request, attempt, accumulatedBody.Length, ex.ExpectedBytes);
                                response.Dispose();
                                response = null;
                                await Task.Delay(TimeSpan.FromMilliseconds(100), stop.Token);
                                continue;
                            }
                            catch
                            {
                                response.Dispose();
                                response = null;
                                throw;
                            }
                        }
                        successfulAttempt = attempt;
                        break;
                    }
                    catch (Exception ex) when (retryable && attempt < attempts && IsTransientUpstreamFailure(ex))
                    {
                        AppendRetryDiagnostic(context.Request, attempt, ex);
                        await Task.Delay(TimeSpan.FromMilliseconds(100), stop.Token);
                    }
                }

                using (response ?? throw new HttpRequestException("The upstream device returned no response."))
                {
                    if ((int)response.StatusCode >= 500)
                        AppendUpstreamDiagnostic(context.Request, response.StatusCode, response.ReasonPhrase);
                    context.Response.StatusCode = resumedResponse && response.StatusCode == HttpStatusCode.PartialContent
                        ? (int)HttpStatusCode.OK : (int)response.StatusCode;
                    context.Response.StatusDescription = resumedResponse && response.StatusCode == HttpStatusCode.PartialContent
                        ? "OK" : response.ReasonPhrase;
                    CopyResponseHeaders(response, context.Response);
                    if (resumedResponse)
                        context.Response.Headers.Remove("Content-Range");

                    if (bufferedBody != null)
                    {
                        await context.Response.OutputStream.WriteAsync(bufferedBody, stop.Token);
                        if (toleratedResponseEnd != null)
                            AppendToleratedResponseEnd(context.Request, toleratedResponseEnd,
                                bufferedBody.LongLength, response.Content.Headers.ContentLength);
                    }
                    else
                    {
                        await using var body = await response.Content.ReadAsStreamAsync(stop.Token);
                        await body.CopyToAsync(context.Response.OutputStream, stop.Token);
                    }
                    AppendResponseDiagnostic(context.Request, response, successfulAttempt,
                        requestTimer.ElapsedMilliseconds, bufferedBody?.LongLength, toleratedResponseEnd);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                AppendDiagnostic(context.Request, ex);
                try
                {
                    context.Response.StatusCode = (int)HttpStatusCode.BadGateway;
                    context.Response.ContentType = "text/plain; charset=utf-8";
                    var text = "NetOps Relay web proxy could not complete the request.\r\n\r\n"
                        + DescribeException(ex)
                        + "\r\n\r\nDiagnostic file:\r\n" + DiagnosticPath;
                    // Chromium replaces very small proxy-error bodies with its own
                    // generic 502 page. Padding keeps the actionable NetOps message.
                    var message = Encoding.UTF8.GetBytes(text.PadRight(640));
                    context.Response.ContentLength64 = message.Length;
                    await context.Response.OutputStream.WriteAsync(message);
                }
                catch { }
            }
            finally
            {
                try { context.Response.Close(); } catch { }
            }
        }

        private void AppendDiagnostic(HttpListenerRequest request, Exception exception)
        {
            try
            {
                var file = DiagnosticPath;
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                // Do not log query strings, cookies, authorization data or bodies.
                var path = request?.Url?.AbsolutePath ?? "/";
                var entry = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz")
                    + " method=" + (request?.HttpMethod ?? "?")
                    + " target=" + targetHost + ":" + targetPort
                    + " path=" + path
                    + " error=" + DescribeException(exception).Replace('\r', ' ').Replace('\n', ' ')
                    + Environment.NewLine;
                File.AppendAllText(file, entry);
            }
            catch { }
        }

        private void AppendUpstreamDiagnostic(HttpListenerRequest request, HttpStatusCode statusCode, string reasonPhrase)
        {
            try
            {
                var file = DiagnosticPath;
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var entry = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz")
                    + " method=" + (request?.HttpMethod ?? "?")
                    + " target=" + targetHost + ":" + targetPort
                    + " path=" + (request?.Url?.AbsolutePath ?? "/")
                    + " upstream_status=" + (int)statusCode
                    + " reason=" + (reasonPhrase ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ')
                    + Environment.NewLine;
                File.AppendAllText(file, entry);
            }
            catch { }
        }

        private static string DiagnosticPath => NetOpsDataPath.Combine("relay-web-proxy.log");

        private static bool IsTransientUpstreamFailure(Exception error)
            => error is IOException or HttpRequestException or WebSocketException
               || error.InnerException != null && IsTransientUpstreamFailure(error.InnerException);

        private void AppendRetryDiagnostic(HttpListenerRequest request, int attempt, Exception error)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DiagnosticPath));
                var entry = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz")
                    + " method=" + (request?.HttpMethod ?? "?")
                    + " target=" + targetHost + ":" + targetPort
                    + " path=" + (request?.Url?.AbsolutePath ?? "/")
                    + " retry=" + attempt
                    + " reason=" + error.GetType().Name
                    + " detail=" + DescribeException(error).Replace('\r', ' ').Replace('\n', ' ')
                    + Environment.NewLine;
                File.AppendAllText(DiagnosticPath, entry);
            }
            catch { }
        }

        private void AppendResponseDiagnostic(HttpListenerRequest request, HttpResponseMessage response,
            int attempt, long elapsedMilliseconds, long? receivedBytes, string endReason)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DiagnosticPath));
                var contentType = response.Content.Headers.ContentType?.ToString() ?? "unknown";
                var entry = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz")
                    + " method=" + (request?.HttpMethod ?? "?")
                    + " target=" + targetHost + ":" + targetPort
                    + " path=" + (request?.Url?.AbsolutePath ?? "/")
                    + " result=completed"
                    + " status=" + (int)response.StatusCode
                    + " attempt=" + attempt
                    + " elapsed_ms=" + elapsedMilliseconds
                    + " received_bytes=" + (receivedBytes?.ToString() ?? "streamed")
                    + " expected_bytes=" + (response.Content.Headers.ContentLength?.ToString() ?? "unknown")
                    + " content_type=" + contentType.Replace(' ', '_')
                    + " end=" + (endReason ?? "normal")
                    + Environment.NewLine;
                File.AppendAllText(DiagnosticPath, entry);
            }
            catch { }
        }

        private static bool IsTlsCloseWithoutNotify(Exception error)
        {
            for (var current = error; current != null; current = current.InnerException)
                if (current is IOException && (current.Message.Contains("unexpected EOF", StringComparison.OrdinalIgnoreCase)
                    || current.Message.Contains("0 bytes from the transport stream", StringComparison.OrdinalIgnoreCase)))
                    return true;
            return false;
        }

        private static async Task<(byte[] Body, string ToleratedReason)> ReadCompleteBodyAsync(
            HttpResponseMessage response, CancellationToken token)
        {
            await using var source = await response.Content.ReadAsStreamAsync(token);
            using var destination = new MemoryStream();
            var buffer = new byte[64 * 1024];
            string toleratedReason = null;
            try
            {
                while (true)
                {
                    var read = await source.ReadAsync(buffer.AsMemory(), token);
                    if (read == 0) break;
                    await destination.WriteAsync(buffer.AsMemory(0, read), token);
                }
            }
            catch (HttpIOException ex) when (ex.HttpRequestError == HttpRequestError.ResponseEnded)
            {
                toleratedReason = "http_response_ended";
            }
            catch (IOException ex) when (IsTlsCloseWithoutNotify(ex))
            {
                toleratedReason = "tls_eof_without_close_notify";
            }

            var expected = response.Content.Headers.ContentLength;
            if (expected.HasValue && destination.Length < expected.Value)
                throw new IncompleteUpstreamBodyException(destination.ToArray(), expected.Value);

            return (destination.ToArray(), toleratedReason);
        }

        private void AppendResumeDiagnostic(HttpListenerRequest request, int attempt,
            long accumulatedBytes, long expectedPartBytes)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DiagnosticPath));
                File.AppendAllText(DiagnosticPath, DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz")
                    + " method=" + (request?.HttpMethod ?? "GET")
                    + " target=" + targetHost + ":" + targetPort
                    + " path=" + (request?.Url?.AbsolutePath ?? "/")
                    + " retry=" + attempt + " mode=range_resume"
                    + " accumulated_bytes=" + accumulatedBytes
                    + " expected_part_bytes=" + expectedPartBytes + Environment.NewLine);
            }
            catch { }
        }

        private sealed class IncompleteUpstreamBodyException : IOException
        {
            public byte[] PartialBody { get; }
            public long ExpectedBytes { get; }

            public IncompleteUpstreamBodyException(byte[] partialBody, long expectedBytes)
                : base($"The upstream response ended after {partialBody.LongLength} of {expectedBytes} bytes.")
            {
                PartialBody = partialBody;
                ExpectedBytes = expectedBytes;
            }
        }

        private void AppendToleratedResponseEnd(HttpListenerRequest request, string reason,
            long receivedBytes, long? expectedBytes)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DiagnosticPath));
                var entry = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz")
                    + " method=" + (request?.HttpMethod ?? "?")
                    + " target=" + targetHost + ":" + targetPort
                    + " path=" + (request?.Url?.AbsolutePath ?? "/")
                    + " result=accepted_premature_response_end"
                    + " reason=" + reason
                    + " received_bytes=" + receivedBytes
                    + " expected_bytes=" + (expectedBytes?.ToString() ?? "unknown")
                    + Environment.NewLine;
                File.AppendAllText(DiagnosticPath, entry);
            }
            catch { }
        }

        private static string DescribeException(Exception exception)
        {
            var parts = new System.Collections.Generic.List<string>();
            for (var current = exception; current != null; current = current.InnerException)
            {
                var part = current.GetType().Name + ": " + current.Message;
                if (parts.Count == 0 || !string.Equals(parts[^1], part, StringComparison.Ordinal))
                    parts.Add(part);
            }
            return string.Join("\r\nCaused by: ", parts);
        }

        private async Task ForwardLegacyPostAsync(HttpListenerContext context, Uri targetUri,
            string activeScheme, Stopwatch timer)
        {
            await using var relayStream = await ConnectThroughRelayAsync(null, stop.Token);
            Stream upstream = relayStream;
            if (activeScheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            {
                // Configure certificate validation in AuthenticateAsClientAsync only.
                // Supplying it both here and in SslClientAuthenticationOptions is
                // rejected by current .NET versions before the POST is transmitted.
                var tls = new SslStream(relayStream, false);
                await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = targetHost,
                    RemoteCertificateValidationCallback = (_, _, _, _) => true
                }, stop.Token);
                upstream = tls;
            }

            var header = new StringBuilder()
                .Append(context.Request.HttpMethod).Append(' ').Append(targetUri.PathAndQuery).Append(" HTTP/1.1\r\n")
                .Append("Host: ").Append(HostHeader(targetHost, targetPort, activeScheme)).Append("\r\n")
                .Append("Connection: close\r\n");
            foreach (var name in context.Request.Headers.AllKeys.Where(name =>
                         !IsHopByHop(name) && !name.Equals("Host", StringComparison.OrdinalIgnoreCase)
                         && !name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
                         && !name.Equals("Origin", StringComparison.OrdinalIgnoreCase)
                         && !name.Equals("Referer", StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var value in context.Request.Headers.GetValues(name) ?? Array.Empty<string>())
                    header.Append(name).Append(": ").Append(value.Replace("\r", "").Replace("\n", "")).Append("\r\n");
            }
            var upstreamOrigin = activeScheme + "://" + HostHeader(targetHost, targetPort, activeScheme);
            if (!string.IsNullOrWhiteSpace(context.Request.Headers["Origin"]))
                header.Append("Origin: ").Append(upstreamOrigin).Append("\r\n");
            if (!string.IsNullOrWhiteSpace(context.Request.Headers["Referer"]))
                header.Append("Referer: ").Append(upstreamOrigin).Append(context.Request.Url?.PathAndQuery ?? "/").Append("\r\n");
            if (context.Request.ContentLength64 >= 0)
                header.Append("Content-Length: ").Append(context.Request.ContentLength64).Append("\r\n");
            header.Append("\r\n");
            await upstream.WriteAsync(Encoding.ASCII.GetBytes(header.ToString()), stop.Token);
            if (context.Request.HasEntityBody)
                await context.Request.InputStream.CopyToAsync(upstream, stop.Token);
            await upstream.FlushAsync(stop.Token);

            using var raw = new MemoryStream();
            var buffer = new byte[16 * 1024];
            string endReason = "normal";
            try
            {
                while (true)
                {
                    var read = await upstream.ReadAsync(buffer.AsMemory(), stop.Token);
                    if (read == 0) break;
                    raw.Write(buffer, 0, read);
                }
            }
            catch (IOException ex) when (IsTlsCloseWithoutNotify(ex))
            {
                endReason = "tls_eof_without_close_notify";
            }

            var response = ParseLegacyHttpResponse(raw.ToArray());
            context.Response.StatusCode = response.StatusCode;
            context.Response.StatusDescription = response.ReasonPhrase;
            foreach (var pair in response.Headers)
            {
                if (IsHopByHop(pair.Key) || pair.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var value in pair.Value)
                {
                    var adjusted = pair.Key.Equals("Location", StringComparison.OrdinalIgnoreCase) ? RewriteLocation(value)
                        : pair.Key.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase) ? RewriteCookie(value) : value;
                    try { context.Response.Headers.Add(pair.Key, adjusted); } catch { }
                }
            }
            await context.Response.OutputStream.WriteAsync(response.Body, stop.Token);
            AppendLegacyPostDiagnostic(context.Request, response, timer.ElapsedMilliseconds, endReason);
        }

        private static LegacyHttpResponse ParseLegacyHttpResponse(byte[] raw)
        {
            var separator = Encoding.ASCII.GetBytes("\r\n\r\n");
            var headerEnd = raw.AsSpan().IndexOf(separator);
            if (headerEnd < 0) throw new IOException("The target closed the legacy HTTP response before its headers were complete.");
            var lines = Encoding.Latin1.GetString(raw, 0, headerEnd)
                .Split(new[] { "\r\n" }, StringSplitOptions.None);
            var status = lines[0].Split(' ', 3);
            if (status.Length < 2 || !int.TryParse(status[1], out var statusCode))
                throw new IOException("The target returned an invalid HTTP status line.");
            var headers = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines.Skip(1))
            {
                var colon = line.IndexOf(':');
                if (colon <= 0) continue;
                var name = line[..colon].Trim();
                if (!headers.TryGetValue(name, out var values)) headers[name] = values = new();
                values.Add(line[(colon + 1)..].Trim());
            }
            var body = raw.AsSpan(headerEnd + separator.Length).ToArray();
            if (headers.TryGetValue("Transfer-Encoding", out var encodings)
                && encodings.Any(value => value.Contains("chunked", StringComparison.OrdinalIgnoreCase)))
                body = DecodeChunkedBody(body);
            if (headers.TryGetValue("Content-Length", out var lengths) && long.TryParse(lengths.FirstOrDefault(), out var expected)
                && body.LongLength < expected)
                throw new IOException($"The target POST response ended after {body.LongLength} of {expected} bytes.");
            return new LegacyHttpResponse(statusCode, status.Length > 2 ? status[2] : string.Empty, headers, body);
        }

        private static byte[] DecodeChunkedBody(byte[] input)
        {
            using var output = new MemoryStream();
            var offset = 0;
            while (offset < input.Length)
            {
                var lineEnd = input.AsSpan(offset).IndexOf("\r\n"u8);
                if (lineEnd < 0) throw new IOException("Incomplete chunk-size line in target response.");
                var sizeText = Encoding.ASCII.GetString(input, offset, lineEnd).Split(';')[0];
                if (!int.TryParse(sizeText, System.Globalization.NumberStyles.HexNumber, null, out var size))
                    throw new IOException("Invalid chunk size in target response.");
                offset += lineEnd + 2;
                if (size == 0) break;
                if (offset + size + 2 > input.Length) throw new IOException("Incomplete chunk in target response.");
                output.Write(input, offset, size);
                offset += size + 2;
            }
            return output.ToArray();
        }

        private void AppendLegacyPostDiagnostic(HttpListenerRequest request, LegacyHttpResponse response,
            long elapsedMilliseconds, string endReason)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DiagnosticPath));
                File.AppendAllText(DiagnosticPath, DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz")
                    + " method=POST target=" + targetHost + ":" + targetPort
                    + " path=" + (request?.Url?.AbsolutePath ?? "/")
                    + " result=legacy_post_completed status=" + response.StatusCode
                    + " elapsed_ms=" + elapsedMilliseconds + " received_bytes=" + response.Body.LongLength
                    + " end=" + endReason + Environment.NewLine);
            }
            catch { }
        }

        private sealed record LegacyHttpResponse(int StatusCode, string ReasonPhrase,
            System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>> Headers, byte[] Body);

        private async Task ForwardWebSocketAsync(HttpListenerContext context)
        {
            var activeScheme = Volatile.Read(ref targetScheme);
            var webSocketScheme = activeScheme.Equals("https", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws";
            var path = string.IsNullOrWhiteSpace(context.Request.RawUrl) ? "/" : context.Request.RawUrl;
            var targetUri = BuildTargetUri(webSocketScheme, targetHost, targetPort, path);
            var (upstream, negotiatedProtocol) = await OpenUpstreamWebSocketAsync(context.Request, targetUri, activeScheme, stop.Token);
            using (upstream)
            {
            var accepted = await context.AcceptWebSocketAsync(string.IsNullOrWhiteSpace(negotiatedProtocol) ? null : negotiatedProtocol);
            using var browser = accepted.WebSocket;
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            var toUpstream = PumpWebSocketAsync(browser, upstream, cancellation.Token);
            var toBrowser = PumpWebSocketAsync(upstream, browser, cancellation.Token);
            await Task.WhenAny(toUpstream, toBrowser);
            cancellation.Cancel();
            try { await Task.WhenAll(toUpstream, toBrowser); } catch (OperationCanceledException) { }
            }
        }

        private async Task<(WebSocket Socket, string Protocol)> OpenUpstreamWebSocketAsync(HttpListenerRequest request, Uri targetUri, string activeScheme, CancellationToken token)
        {
            var stream = await ConnectThroughRelayAsync(null, token);
            try
            {
                if (targetUri.Scheme.Equals("wss", StringComparison.OrdinalIgnoreCase))
                {
                    var tls = new SslStream(stream, false, (_, _, _, _) => true);
                    await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = targetHost }, token);
                    stream = tls;
                }

                var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
                var protocols = request.Headers["Sec-WebSocket-Protocol"];
                var builder = new StringBuilder()
                    .Append("GET ").Append(targetUri.PathAndQuery).Append(" HTTP/1.1\r\n")
                    .Append("Host: ").Append(HostHeader(targetHost, targetPort, activeScheme)).Append("\r\n")
                    .Append("Connection: Upgrade\r\nUpgrade: websocket\r\nSec-WebSocket-Version: 13\r\n")
                    .Append("Sec-WebSocket-Key: ").Append(key).Append("\r\n");
                AppendWebSocketHeader(builder, request, "Cookie");
                AppendWebSocketHeader(builder, request, "Authorization");
                AppendWebSocketHeader(builder, request, "User-Agent");
                if (!string.IsNullOrWhiteSpace(protocols)) builder.Append("Sec-WebSocket-Protocol: ").Append(protocols).Append("\r\n");
                if (!string.IsNullOrWhiteSpace(request.Headers["Origin"]))
                    builder.Append("Origin: ").Append(activeScheme).Append("://").Append(HostHeader(targetHost, targetPort, activeScheme)).Append("\r\n");
                builder.Append("\r\n");
                await stream.WriteAsync(Encoding.ASCII.GetBytes(builder.ToString()), token);

                var responseHeader = await ReadHttpHeaderAsync(stream, token);
                var lines = responseHeader.Split(new[] { "\r\n" }, StringSplitOptions.None);
                if (lines.Length == 0 || !lines[0].Contains(" 101 ", StringComparison.Ordinal))
                    throw new IOException("The target rejected the WebSocket upgrade: " + (lines.FirstOrDefault() ?? "empty response"));
                var headers = lines.Skip(1).Select(line => line.Split(':', 2)).Where(parts => parts.Length == 2)
                    .ToDictionary(parts => parts[0].Trim(), parts => parts[1].Trim(), StringComparer.OrdinalIgnoreCase);
                var expectedAccept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                if (!headers.TryGetValue("Sec-WebSocket-Accept", out var accept) || !string.Equals(accept, expectedAccept, StringComparison.Ordinal))
                    throw new IOException("The target returned an invalid WebSocket handshake.");
                headers.TryGetValue("Sec-WebSocket-Protocol", out var negotiatedProtocol);
                return (WebSocket.CreateFromStream(stream, false, negotiatedProtocol, TimeSpan.FromSeconds(20)), negotiatedProtocol);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        private static void AppendWebSocketHeader(StringBuilder builder, HttpListenerRequest request, string name)
        {
            var value = request.Headers[name];
            if (!string.IsNullOrWhiteSpace(value)) builder.Append(name).Append(": ").Append(value.Replace("\r", string.Empty).Replace("\n", string.Empty)).Append("\r\n");
        }

        private static async Task<string> ReadHttpHeaderAsync(Stream stream, CancellationToken token)
        {
            using var memory = new MemoryStream();
            var last = new byte[4];
            while (memory.Length < 32768)
            {
                var value = new byte[1];
                if (await stream.ReadAsync(value, token) == 0) throw new EndOfStreamException("The target closed the WebSocket handshake.");
                memory.WriteByte(value[0]);
                last[0] = last[1]; last[1] = last[2]; last[2] = last[3]; last[3] = value[0];
                if (last[0] == '\r' && last[1] == '\n' && last[2] == '\r' && last[3] == '\n')
                    return Encoding.ASCII.GetString(memory.ToArray());
            }
            throw new InvalidDataException("The target WebSocket response header is too large.");
        }

        private static async Task PumpWebSocketAsync(WebSocket source, WebSocket destination, CancellationToken token)
        {
            var buffer = new byte[65536];
            while (!token.IsCancellationRequested && source.State is WebSocketState.Open or WebSocketState.CloseSent && destination.State == WebSocketState.Open)
            {
                var result = await source.ReceiveAsync(buffer.AsMemory(), token);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await destination.CloseOutputAsync(source.CloseStatus ?? WebSocketCloseStatus.NormalClosure, source.CloseStatusDescription, token);
                    return;
                }
                await destination.SendAsync(buffer.AsMemory(0, result.Count), result.MessageType, result.EndOfMessage, token);
            }
        }

        private static void CopyRequestHeaders(HttpListenerRequest source, HttpRequestMessage target)
        {
            foreach (var name in source.Headers.AllKeys.Where(name => !IsHopByHop(name) && !name.Equals("Host", StringComparison.OrdinalIgnoreCase) && !name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)))
            {
                var values = source.Headers.GetValues(name);
                if (values == null) continue;
                if (!target.Headers.TryAddWithoutValidation(name, values) && target.Content != null)
                    target.Content.Headers.TryAddWithoutValidation(name, values);
            }
        }

        private void RewriteRequestOriginHeaders(HttpListenerRequest source, HttpRequestMessage target, string activeScheme)
        {
            var upstreamOrigin = activeScheme + "://" + HostHeader(targetHost, targetPort, activeScheme);
            var origin = source.Headers["Origin"];
            if (!string.IsNullOrWhiteSpace(origin) && Uri.TryCreate(origin, UriKind.Absolute, out var originUri)
                && IsLoopbackProxyUri(originUri))
            {
                target.Headers.Remove("Origin");
                target.Headers.TryAddWithoutValidation("Origin", upstreamOrigin);
            }

            var referer = source.Headers["Referer"];
            if (!string.IsNullOrWhiteSpace(referer) && Uri.TryCreate(referer, UriKind.Absolute, out var refererUri)
                && IsLoopbackProxyUri(refererUri))
            {
                target.Headers.Remove("Referer");
                target.Headers.TryAddWithoutValidation("Referer", upstreamOrigin + refererUri.PathAndQuery);
            }
        }

        private bool IsLoopbackProxyUri(Uri uri)
            => IPAddress.TryParse(uri.Host, out var address) && IPAddress.IsLoopback(address)
               && uri.Port == publicBaseUri.Port;

        private void CopyResponseHeaders(HttpResponseMessage source, HttpListenerResponse target)
        {
            foreach (var header in source.Headers.Concat(source.Content.Headers))
            {
                if (IsHopByHop(header.Key) || header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var value in header.Value)
                {
                    var adjusted = header.Key.Equals("Location", StringComparison.OrdinalIgnoreCase) ? RewriteLocation(value)
                        : header.Key.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase) ? RewriteCookie(value)
                        : value;
                    try { target.Headers.Add(header.Key, adjusted); } catch { }
                }
            }
        }

        private string RewriteLocation(string value)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var location)) return value;
            if (!location.Host.Equals(targetHost, StringComparison.OrdinalIgnoreCase)) return value;
            if (!IsTargetPort(location)) return value;
            // Some device UIs redirect HTTP to HTTPS on the same configured port.
            // The browser must stay on the local HTTP endpoint, while subsequent proxy
            // requests use the redirected upstream scheme to avoid a redirect loop.
            if (location.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase)
                || location.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
                Volatile.Write(ref targetScheme, location.Scheme.ToLowerInvariant());
            return new Uri(publicBaseUri, location.PathAndQuery + location.Fragment).AbsoluteUri;
        }

        private string RewriteCookie(string value)
        {
            var rewritten = Regex.Replace(value, @";\s*Domain\s*=\s*[^;]+", string.Empty, RegexOptions.IgnoreCase);
            // The browser-facing endpoint is deliberately loopback HTTP because
            // the target certificate cannot match 127.0.0.1. Secure cookies would
            // otherwise be stored but withheld after login. SameSite=None requires
            // Secure, so make it Lax for this same-origin loopback session.
            rewritten = Regex.Replace(rewritten, @";\s*Secure(?=\s*;|\s*$)", string.Empty, RegexOptions.IgnoreCase);
            rewritten = Regex.Replace(rewritten, @";\s*SameSite\s*=\s*None", "; SameSite=Lax", RegexOptions.IgnoreCase);
            return rewritten;
        }

        private bool IsTargetPort(Uri uri)
            => uri.Port == targetPort || uri.IsDefaultPort && targetPort == (uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ? 443 : 80);

        private static bool IsHopByHop(string name)
            => name.Equals("Connection", StringComparison.OrdinalIgnoreCase)
               || name.Equals("Keep-Alive", StringComparison.OrdinalIgnoreCase)
               || name.Equals("Proxy-Authenticate", StringComparison.OrdinalIgnoreCase)
               || name.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase)
               || name.Equals("TE", StringComparison.OrdinalIgnoreCase)
               || name.Equals("Trailer", StringComparison.OrdinalIgnoreCase)
               || name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)
               || name.Equals("Upgrade", StringComparison.OrdinalIgnoreCase);

        private static Uri BuildTargetUri(string scheme, string host, int port, string path)
            => new Uri($"{scheme}://{NetworkAddress.HostForUri(host)}:{port}{(path.StartsWith("/") ? path : "/" + path)}");

        private static string HostHeader(string host, int port, string scheme)
        {
            var defaultPort = scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ? 443 : 80;
            return NetworkAddress.HostForUri(host) + (port == defaultPort ? string.Empty : ":" + port);
        }

        public static void CloseAll()
        {
            foreach (var pair in Proxies.ToArray())
                if (Proxies.TryRemove(pair.Key, out var lazy) && lazy.IsValueCreated)
                    _ = lazy.Value.ContinueWith(task => { if (task.Status == TaskStatus.RanToCompletion) task.Result.Dispose(); }, TaskScheduler.Default);
        }

        public void Dispose()
        {
            stop.Cancel();
            listener.Close();
            client.Dispose();
            stop.Dispose();
        }

        private sealed class RelayWebSocketStream : Stream
        {
            private readonly NetOpsRelayClient client;
            private readonly ClientWebSocket socket;
            private byte[] pending = Array.Empty<byte>();
            private int pendingOffset;

            public RelayWebSocketStream(NetOpsRelayClient client, ClientWebSocket socket)
            {
                this.client = client;
                this.socket = socket;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

            public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
            {
                // Stream.ReadAsync must not consume data for a zero-length read.
                // SslStream uses such probes internally; returning zero after
                // consuming a Relay frame makes TLS interpret the tunnel as EOF.
                if (buffer.IsEmpty) return 0;

                if (pendingOffset < pending.Length)
                {
                    var count = Math.Min(buffer.Length, pending.Length - pendingOffset);
                    pending.AsMemory(pendingOffset, count).CopyTo(buffer);
                    pendingOffset += count;
                    return count;
                }

                var receiveBuffer = new byte[Math.Max(65536, buffer.Length)];
                var total = 0;
                ValueWebSocketReceiveResult result;
                do
                {
                    try
                    {
                        result = await socket.ReceiveAsync(receiveBuffer.AsMemory(total), token);
                    }
                    catch (WebSocketException) when (socket.State is WebSocketState.Aborted or WebSocketState.Closed or WebSocketState.CloseReceived)
                    {
                        // A Relay TCP tunnel represents a byte stream. Once the
                        // remote TCP side has closed, an incomplete WebSocket close
                        // exchange is still an ordinary stream EOF for HTTP/TLS.
                        return 0;
                    }
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        // Acknowledge the Relay close frame. Without this reply the
                        // Relay waits its full five-second close-handshake grace
                        // period for every embedded HTTP response.
                        if (socket.State == WebSocketState.CloseReceived)
                        {
                            try
                            {
                                await socket.CloseOutputAsync(
                                    socket.CloseStatus ?? WebSocketCloseStatus.NormalClosure,
                                    socket.CloseStatusDescription,
                                    CancellationToken.None);
                            }
                            catch (WebSocketException) { }
                        }
                        return 0;
                    }
                    if (result.MessageType != WebSocketMessageType.Binary) throw new IOException("Unexpected Relay frame.");
                    total += result.Count;
                    if (!result.EndOfMessage && total == receiveBuffer.Length) Array.Resize(ref receiveBuffer, receiveBuffer.Length * 2);
                } while (!result.EndOfMessage);

                var copied = Math.Min(buffer.Length, total);
                receiveBuffer.AsMemory(0, copied).CopyTo(buffer);
                pending = receiveBuffer.AsSpan(0, total).ToArray();
                pendingOffset = copied;
                return copied;
            }

            public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
                => socket.SendAsync(buffer, WebSocketMessageType.Binary, true, token);
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing) { socket.Dispose(); client.Dispose(); }
                base.Dispose(disposing);
            }
        }
    }
}
