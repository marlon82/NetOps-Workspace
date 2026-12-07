using System.Net;
using System.Net.NetworkInformation;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using NetOps.Workspace.Services;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using NetOps.Relay;
using NetOps.Relay.Protocol;
using Renci.SshNet;
using Renci.SshNet.Common;

if (!OperatingSystem.IsWindows()) { Console.Error.WriteLine("This package is the Windows Relay. Use the Linux Relay package on Linux."); return 1; }
if (WindowsRelayInstaller.TryHandle(args, out var installerExitCode)) return installerExitCode;
if (args.Length > 0 && args[0] == "--initialize") return RelayBootstrap.Initialize(args.Skip(1).ToArray());
string ArgumentValue(string name)
{
    var index = Array.FindIndex(args, value => string.Equals(value, name, StringComparison.OrdinalIgnoreCase));
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}
var configDirectory = ArgumentValue("--config-dir") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NetOps Relay", "Config");
var builder = WebApplication.CreateBuilder(args);
builder.Host.UseWindowsService(service => service.ServiceName = WindowsRelayInstaller.ServiceDisplayName);
builder.Configuration.AddJsonFile(Path.Combine(configDirectory, "appsettings.json"), optional: false, reloadOnChange: false);
var options = builder.Configuration.GetSection("Relay").Get<RelayOptions>() ?? new RelayOptions();
RelayRuntimeSettingsStore.Apply(options);
options.Validate();
var policy = new RelayPolicy(options);
var runtimeSettings = new RelayRuntimeSettingsStore(options);
var diagnostics = new RelayDiagnosticsLog(options);
var store = new RelayImageStore(options, diagnostics);
WindowsRelayUpdateManager.CleanupStagedFiles();
RelaySnmpGuard.RequireAddress = policy.RequireAddress;
RelaySnmpGuard.MaxParallel = options.MaxParallelConnections;
builder.Logging.ClearProviders(); builder.Logging.AddSimpleConsole(o => o.SingleLine = true);
builder.Logging.AddEventLog(settings => settings.SourceName = WindowsRelayInstaller.ServiceDisplayName);
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
builder.WebHost.ConfigureKestrel(server =>
{
    server.Limits.MaxRequestBodySize = options.MaxImageBytes;
    server.ListenAnyIP(options.ApiPort, listen => listen.UseHttps(https =>
    {
        var pemCertificate = X509Certificate2.CreateFromPemFile(options.CertificatePath, options.PrivateKeyPath);
        // Schannel requires a PFX-imported key on Windows diagnostic hosts. Linux uses the PEM directly.
        https.ServerCertificate = OperatingSystem.IsWindows() ? X509CertificateLoader.LoadPkcs12(pemCertificate.Export(X509ContentType.Pfx), null) : pemCertificate;
        https.ClientCertificateMode = ClientCertificateMode.RequireCertificate;
        // Registered exact certificate pins are the explicit client trust registry.
        https.ClientCertificateValidation = (cert, chain, errors) => policy.AuthorizeCertificate(cert);
    }));
});
var app = builder.Build();
app.Logger.LogInformation(
    "NetOps Relay starting version={Version} operatingSystem={OperatingSystem} apiPort={ApiPort} targetNetworks={TargetNetworks} clientNetworks={ClientNetworks} tcpPorts={TcpPorts} xiqSePorts={XiqSePorts} udpPorts={UdpPorts} imageDirectory={ImageDirectory} storageLimitBytes={StorageLimitBytes} retentionMinutes={RetentionMinutes} maxParallelConnections={MaxParallelConnections}",
    typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "unknown",
    RelaySystemInformation.Description,
    options.ApiPort,
    string.Join(",", options.TargetNetworks ?? Array.Empty<string>()),
    (options.ClientIpAllowlist?.Length ?? 0) > 0 ? string.Join(",", options.ClientIpAllowlist) : "not_restricted",
    string.Join(",", options.TcpPorts ?? Array.Empty<int>()),
    string.Join(",", options.XiqSeApiPorts ?? Array.Empty<int>()),
    string.Join(",", options.UdpPorts ?? Array.Empty<int>()),
    options.ImageDirectory,
    options.MaxStorageBytes,
    options.RetentionMinutes,
    options.MaxParallelConnections);
var capacity = new SemaphoreSlim(options.MaxParallelConnections);
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
app.Use(async (context, next) =>
{
    var cert = await context.Connection.GetClientCertificateAsync(context.RequestAborted);
    if (!policy.AuthorizeClient(cert, context.Connection.RemoteIpAddress)) { context.Response.StatusCode = 403; app.Logger.LogWarning("Relay audit authorization denied request={Request} remote={Remote}", context.TraceIdentifier, context.Connection.RemoteIpAddress); return; }
    if (context.Request.Method != "PUT" && context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodyLimit) bodyLimit.MaxRequestBodySize = 256 * 1024;
    var owner = policy.ClientId(cert); context.Items["Owner"] = owner;
    if (!await capacity.WaitAsync(0, context.RequestAborted)) { context.Response.StatusCode = 429; app.Logger.LogWarning("Relay audit capacity rejected request={Request} client={Client}", context.TraceIdentifier, owner); return; }
    var watch = System.Diagnostics.Stopwatch.StartNew();
    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
    deadline.CancelAfter(context.Request.Path == "/v1/tcp" ? TimeSpan.FromHours(8) : TimeSpan.FromHours(1));
    context.RequestAborted = deadline.Token;
    try { await next(context); }
    catch (Exception ex)
    {
        if (!context.Response.HasStarted)
        {
            context.Response.StatusCode = ex switch { UnauthorizedAccessException => 403, ArgumentException => 400, InvalidDataException => 422, RelayConnectionFailure { Code: "connect_timeout" or "dns_timeout" or "xiq_request_timeout" } => 504, OperationCanceledException => 408, _ => 502 };
            if (ex is RelayConnectionFailure failure) context.Response.Headers["X-NetOps-Relay-Error"] = failure.Code;
            else if (ex is UnauthorizedAccessException denied) context.Response.Headers["X-NetOps-Relay-Error"] = denied.Message.Contains("host key", StringComparison.OrdinalIgnoreCase) ? "policy_host_key_denied" : denied.Message.Contains("port", StringComparison.OrdinalIgnoreCase) ? "policy_port_denied" : "policy_target_denied";
        }
        else context.Abort();
        // Never log request bodies, profile names, passwords, command output or raw exception messages.
        context.Items["DiagnosticReason"] = ex is RelayConnectionFailure connectionFailure ? connectionFailure.Code : ex is UnauthorizedAccessException hostKeyPolicyException && hostKeyPolicyException.Message.Contains("host key", StringComparison.OrdinalIgnoreCase) ? "policy_host_key_denied" : ex is UnauthorizedAccessException portPolicyException && portPolicyException.Message.Contains("port", StringComparison.OrdinalIgnoreCase) ? "policy_port_denied" : ex is UnauthorizedAccessException ? "policy_target_denied" : ex.GetType().Name;
        app.Logger.LogWarning("Relay operation failed request={Request} client={Client} category={Category} reason={Reason}", context.TraceIdentifier, owner, ex.GetType().Name, context.Items["DiagnosticReason"]);
    }
    finally
    {
        capacity.Release();
        var diagnosticReason = context.Items["DiagnosticReason"] as string;
        var streamedOperationFailed = diagnosticReason?.StartsWith("sftp_", StringComparison.Ordinal) == true;
        var normalTcpClosure = diagnosticReason?.StartsWith("tcp_tunnel_closed", StringComparison.Ordinal) == true;
        diagnostics.Record(context.Request.Path.Value, context.Items["DiagnosticTarget"] as string, context.Items["DiagnosticPort"] as int?, normalTcpClosure || !streamedOperationFailed && context.Response.StatusCode is >= 200 and < 400 ? "success" : "failed", diagnosticReason ?? "http_" + context.Response.StatusCode);
        app.Logger.LogInformation("Relay audit request={Request} client={Client} action={Action} status={Status} durationMs={Duration}", context.TraceIdentifier, owner, context.Request.Path.StartsWithSegments("/v1/images") ? "images" : context.Request.Path.Value, context.Response.StatusCode, watch.ElapsedMilliseconds);
    }
});

app.MapGet("/v1/capabilities", () => new RelayCapabilities { RelayVersion = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "unknown", OperatingSystem = RelaySystemInformation.Description, ApiPort = options.ApiPort, TargetNetworks = options.TargetNetworks, ClientNetworks = options.ClientIpAllowlist, TcpPorts = options.TcpPorts, UdpPorts = options.UdpPorts, XiqSeApiPorts = options.XiqSeApiPorts, Features = new[] { "tcp-tunnel", "ssh", "sftp", "snmp-get", "snmp-walk", "topology-discovery", "topology-polling", "ping", "traceroute-probes", "tcp-probe", "udp-probe", "image-staging", "image-distribution", "image-listing", "image-metadata", "image-release", "central-retention", "retention-settings", "target-network-settings", "allowed-port-settings", "xiq-se-sync", "xiq-se-query", "diagnostics-log", "remote-update", "remote-restart" }, ImageDirectory = options.ImageDirectory, MaxStorageBytes = options.MaxStorageBytes, RetentionMinutes = options.RetentionMinutes, MaxParallelConnections = options.MaxParallelConnections });
app.MapGet("/v1/diagnostics/log", () => Results.Text(diagnostics.Read(), "text/plain; charset=utf-8"));
app.MapPost("/v1/restart", (HttpContext context) =>
{
    context.Items["DiagnosticReason"] = "restart_accepted";
    _ = Task.Run(async () =>
    {
        await Task.Delay(TimeSpan.FromSeconds(1));
        Environment.Exit(75);
    });
    return Results.Accepted(value: new { accepted = true });
});
app.MapPut("/v1/settings/retention", async (RelayRetentionSettings request, HttpContext context, CancellationToken token) =>
{
    var previous = options.RetentionMinutes;
    await runtimeSettings.SetRetentionMinutesAsync(request.RetentionMinutes, token);
    diagnostics.RecordConfigurationChange("retention_minutes", (string)context.Items["Owner"], previous.ToString(), options.RetentionMinutes.ToString());
    return Results.Ok(new RelayRetentionSettings { RetentionMinutes = options.RetentionMinutes });
});
app.MapPut("/v1/settings/target-networks", async (RelayTargetNetworkSettings request, HttpContext context, CancellationToken token) =>
{
    var previous = string.Join(",", options.TargetNetworks ?? Array.Empty<string>());
    await runtimeSettings.SetTargetNetworksAsync(request.TargetNetworks, token);
    diagnostics.RecordConfigurationChange("allowed_target_networks", (string)context.Items["Owner"], previous, string.Join(",", options.TargetNetworks ?? Array.Empty<string>()));
    return Results.Ok(new RelayTargetNetworkSettings { TargetNetworks = options.TargetNetworks });
});
app.MapPut("/v1/settings/ports", async (RelayPortSettings request, HttpContext context, CancellationToken token) =>
{
    var previous = $"TCP={string.Join(',', options.TcpPorts)};UDP={string.Join(',', options.UdpPorts)};XIQ-SE={string.Join(',', options.XiqSeApiPorts)}";
    await runtimeSettings.SetPortsAsync(request.TcpPorts, request.UdpPorts, request.XiqSeApiPorts, token);
    var current = $"TCP={string.Join(',', options.TcpPorts)};UDP={string.Join(',', options.UdpPorts)};XIQ-SE={string.Join(',', options.XiqSeApiPorts)}";
    diagnostics.RecordConfigurationChange("allowed_ports", (string)context.Items["Owner"], previous, current);
    return Results.Ok(new RelayPortSettings { TcpPorts = options.TcpPorts, UdpPorts = options.UdpPorts, XiqSeApiPorts = options.XiqSeApiPorts });
});

app.MapPut("/v1/update/windows", async (HttpContext context, CancellationToken token) =>
{
    var staged = await WindowsRelayUpdateManager.StageAsync(context.Request, token);
    context.Items["DiagnosticReason"] = "update_accepted_" + staged.Version;
    WindowsRelayUpdateManager.Start(staged.Path);
    _ = Task.Run(async () =>
    {
        await Task.Delay(1500);
        Environment.Exit(1);
    });
    return new RelayUpdateResult { Accepted = true, Version = staged.Version, Sha256 = staged.Sha256 };
});

app.MapPost("/v1/xiq-se/query", async (XiqSeQueryOperation request, HttpContext context, CancellationToken token) =>
{
    if (string.IsNullOrWhiteSpace(request.Target) || string.IsNullOrWhiteSpace(request.Username) || request.Query?.Length is < 1 or > 65536) throw new ArgumentException("Invalid XIQ-SE query request.");
    context.Items["DiagnosticTarget"] = request.Target; context.Items["DiagnosticPort"] = request.Port;
    policy.RequirePort(request.Port);
    var address = await policy.ResolveAsync(request.Target, token);
    using var handler = new SocketsHttpHandler { UseProxy = false };
    if (request.AcceptSelfSignedCertificate)
        handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, errors) => certificate != null
            && (errors & (System.Net.Security.SslPolicyErrors.RemoteCertificateNameMismatch | System.Net.Security.SslPolicyErrors.RemoteCertificateNotAvailable)) == 0;
    handler.ConnectCallback = async (_, connectToken) =>
    {
        var connection = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            using var connectDeadline = CancellationTokenSource.CreateLinkedTokenSource(connectToken);
            connectDeadline.CancelAfter(TimeSpan.FromSeconds(30));
            await connection.ConnectAsync(address, request.Port, connectDeadline.Token);
            return new NetworkStream(connection, ownsSocket: true);
        }
        catch (OperationCanceledException) when (!connectToken.IsCancellationRequested)
        {
            connection.Dispose();
            throw new RelayConnectionFailure("connect_timeout");
        }
        catch { connection.Dispose(); throw; }
    };
    using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(request.Username + ":" + request.Password)));
    var uri = new UriBuilder("https", request.Target, request.Port, "/nbi/graphql/") { Query = "query=" + Uri.EscapeDataString(request.Query) }.Uri;
    try
    {
        using var requestDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        requestDeadline.CancelAfter(TimeSpan.FromMinutes(10));
        using var response = await client.GetAsync(uri, requestDeadline.Token);
        return new XiqSeQueryResult { StatusCode = (int)response.StatusCode, ReasonPhrase = response.ReasonPhrase, Content = await response.Content.ReadAsStringAsync(requestDeadline.Token) };
    }
    catch (HttpRequestException ex) when (RelayConnectionFailure.FromException(ex) is { } failure) { throw failure; }
    catch (HttpRequestException) { throw new RelayConnectionFailure("xiq_tls_failed"); }
    catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new RelayConnectionFailure("xiq_request_timeout"); }
    finally { request.Password = null; }
});

app.Map("/v1/tcp", async (HttpContext context) =>
{
    if (!context.WebSockets.IsWebSocketRequest) { context.Response.StatusCode = 400; return; }
    var target = context.Request.Query["target"].ToString();
    if (!int.TryParse(context.Request.Query["port"], out var port)) throw new ArgumentException("Invalid port.");
    context.Items["DiagnosticTarget"] = target; context.Items["DiagnosticPort"] = port;
    policy.RequirePort(port);
    IPAddress address;
    try
    {
        using var dnsTimeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        dnsTimeout.CancelAfter(TimeSpan.FromSeconds(10));
        address = await policy.ResolveAsync(target, dnsTimeout.Token);
    }
    catch (SocketException) { throw new RelayConnectionFailure("dns_failed"); }
    catch (OperationCanceledException) when (!context.RequestAborted.IsCancellationRequested) { throw new RelayConnectionFailure("dns_timeout"); }
    using var connection = new TcpClient(address.AddressFamily);
    // Keep HTTPS tunnel TCP negotiation consistent with the Windows client.
    // This avoids oversized Linux receive-window scaling with legacy switches.
    if (port == 443)
        connection.ReceiveBufferSize = 8 * 1024 * 1024;
    try
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(15000); await connection.ConnectAsync(address, port, timeout.Token);
    }
    catch (SocketException ex) { throw RelayConnectionFailure.FromSocket(ex.SocketErrorCode); }
    catch (OperationCanceledException) when (!context.RequestAborted.IsCancellationRequested) { throw new RelayConnectionFailure("connect_timeout"); }
    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
    using var stream = connection.GetStream();
    long bytesToClient = 0;
    long bytesToTarget = 0;
    var tunnelId = Guid.NewGuid().ToString("N")[..12];
    var tunnelWatch = System.Diagnostics.Stopwatch.StartNew();
    void TraceTunnel(string eventName, string detail = "") => diagnostics.Record(
        "/v1/tcp-debug", target, port, "trace",
        $"id={tunnelId} event={eventName} ms={tunnelWatch.ElapsedMilliseconds} ws={socket.State} toClient={bytesToClient} toTarget={bytesToTarget} {detail}");
    TraceTunnel("connected", $"remote={address} receiveBuffer={connection.ReceiveBufferSize}");
    async Task ToSocket()
    {
        try
        {
            var blocks = System.Threading.Channels.Channel.CreateUnbounded<byte[]>(
                new System.Threading.Channels.UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
            async Task DrainTarget()
            {
                var buffer = new byte[65536];
                try
                {
                    while (true)
                    {
                        var received = await ReceivePreservingSocketBytesAsync(connection.Client, buffer, stop.Token);
                        if (received.Count > 0)
                            await blocks.Writer.WriteAsync(buffer.AsSpan(0, received.Count).ToArray(), stop.Token);
                        if (received.Error != SocketError.Success)
                        {
                            TraceTunnel("target_socket_end", $"socketError={received.Error} finalBytes={received.Count}");
                            break;
                        }
                        if (received.Count == 0) break;
                    }
                }
                finally { blocks.Writer.TryComplete(); }
            }
            async Task ForwardTarget()
            {
                await foreach (var block in blocks.Reader.ReadAllAsync(stop.Token))
                {
                    await socket.SendAsync(block, WebSocketMessageType.Binary, true, stop.Token);
                    Interlocked.Add(ref bytesToClient, block.Length);
                }
            }
            await Task.WhenAll(DrainTarget(), ForwardTarget());
            TraceTunnel("target_eof");
            if (socket.State == WebSocketState.Open)
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Target closed the TCP stream.", CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or SocketException)
        {
            TraceTunnel("target_reset_as_eof", $"type={ex.GetType().Name} detail={ex}");
            if (socket.State == WebSocketState.Open)
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Target ended the TCP stream.", CancellationToken.None);
        }
        catch (Exception ex) { TraceTunnel("to_client_error", $"type={ex.GetType().Name} detail={ex}"); throw; }
    }
    async Task FromSocket()
    {
        try
        {
            var buffer = new byte[65536];
            while (socket.State is WebSocketState.Open or WebSocketState.CloseSent)
            {
                var result = await socket.ReceiveAsync(buffer.AsMemory(), stop.Token);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    TraceTunnel("client_close", $"status={socket.CloseStatus}");
                    try { connection.Client.Shutdown(SocketShutdown.Send); } catch (SocketException) { }
                    return;
                }
                if (result.MessageType != WebSocketMessageType.Binary) throw new InvalidDataException();
                await stream.WriteAsync(buffer.AsMemory(0, result.Count), stop.Token);
                Interlocked.Add(ref bytesToTarget, result.Count);
            }
            TraceTunnel("client_pump_state_exit");
        }
        catch (Exception ex) { TraceTunnel("to_target_error", $"type={ex.GetType().Name} message={ex.Message}"); throw; }
    }
    try
    {
        var toSocket = ToSocket();
        var fromSocket = FromSocket();
        var first = await Task.WhenAny(toSocket, fromSocket);
        TraceTunnel(first == toSocket ? "target_pump_finished_first" : "client_pump_finished_first",
            $"taskStatus={first.Status}");
        // Complete the WebSocket close exchange before disposing the upgraded
        // response; otherwise clients observe a forcibly closed transport.
        var remaining = first == toSocket ? fromSocket : toSocket;
        var closeWait = await Task.WhenAny(remaining, Task.Delay(TimeSpan.FromSeconds(30), context.RequestAborted));
        TraceTunnel(closeWait == remaining ? "close_peer_completed" : "close_wait_timeout",
            $"remainingStatus={remaining.Status}");
        stop.Cancel();
        try { await Task.WhenAll(toSocket, fromSocket); }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or SocketException or ObjectDisposedException) { }
        TraceTunnel("finished");
        context.Items["DiagnosticReason"] = $"tcp_tunnel_closed_to_client_{bytesToClient}_to_target_{bytesToTarget}";
    }
    catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or SocketException or ObjectDisposedException)
    {
        TraceTunnel("outer_error", $"type={ex.GetType().Name} message={ex.Message}");
        context.Items["DiagnosticReason"] = $"tcp_tunnel_closed_to_client_{bytesToClient}_to_target_{bytesToTarget}";
    }
});

app.MapPost("/v1/ping", async (NetworkProbeOperation request, CancellationToken token) =>
{
    var address = await policy.ResolveAsync(request.Target, token);
    if (request.Ttl < 1 || request.Ttl > 255 || request.PayloadSize < 0 || request.PayloadSize > 65500) throw new ArgumentException();
    using var ping = new Ping();
    var started = System.Diagnostics.Stopwatch.GetTimestamp();
    var result = await ping.SendPingAsync(address, TimeSpan.FromMilliseconds(Math.Clamp(request.TimeoutMilliseconds, 10, 60000)), new byte[request.PayloadSize], new PingOptions(request.Ttl, request.DontFragment), token);
    var elapsedMilliseconds = Math.Max(1L, (long)Math.Ceiling(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds));
    return new NetworkProbeResult { Success = result.Status == IPStatus.Success, Status = result.Status.ToString(), Address = result.Address?.ToString(), RoundtripTime = result.Address != null && result.RoundtripTime <= 0 ? elapsedMilliseconds : result.RoundtripTime };
});
app.MapPost("/v1/resolve", async (NetworkProbeOperation request, CancellationToken token) =>
    new[] { (await policy.ResolveAsync(request.Target, token)).ToString() });
app.MapPost("/v1/tcp-probe", async (NetworkProbeOperation request, CancellationToken token) =>
{
    policy.RequirePort(request.Port); var address = await policy.ResolveAsync(request.Target, token);
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(Math.Clamp(request.TimeoutMilliseconds, 10, 60000));
    using var client = new TcpClient(address.AddressFamily); var watch = System.Diagnostics.Stopwatch.StartNew();
    try { await client.ConnectAsync(address, request.Port, timeout.Token); return new NetworkProbeResult { Success = true, Status = "Open", Address = address.ToString(), RoundtripTime = watch.ElapsedMilliseconds }; }
    catch (Exception ex) when (ex is SocketException || ex is OperationCanceledException && !token.IsCancellationRequested) { return new NetworkProbeResult { Status = "Closed / filtered", Address = address.ToString() }; }
});
app.MapPost("/v1/udp-probe", async (NetworkProbeOperation request, CancellationToken token) =>
{
    policy.RequirePort(request.Port, true); var address = await policy.ResolveAsync(request.Target, token);
    if ((request.UdpPayload?.Length ?? 0) > 4096) throw new ArgumentException();
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(Math.Clamp(request.TimeoutMilliseconds, 10, 60000));
    using var client = new UdpClient(address.AddressFamily); client.Connect(address, request.Port); var watch = System.Diagnostics.Stopwatch.StartNew();
    try { await client.SendAsync(request.UdpPayload ?? Array.Empty<byte>(), timeout.Token); await client.ReceiveAsync(timeout.Token); return new NetworkProbeResult { Success = true, Status = "Open", Address = address.ToString(), RoundtripTime = watch.ElapsedMilliseconds }; }
    catch (Exception ex) when (ex is SocketException || ex is OperationCanceledException && !token.IsCancellationRequested) { return new NetworkProbeResult { Status = "No response / filtered", Address = address.ToString() }; }
});

async Task<SnmpOperation> PrepareSnmp(SnmpOperation request, CancellationToken token)
{
    policy.RequirePort(request.Port, true);
    if (request.Profiles == null || request.Profiles.Count < 1 || request.Profiles.Count > 32) throw new ArgumentException();
    request.Target = (await policy.ResolveAsync(request.Target, token)).ToString();
    request.TimeoutMilliseconds = Math.Clamp(request.TimeoutMilliseconds, 10, 60000); return request;
}
app.MapPost("/v1/snmp/check", async (SnmpOperation request, CancellationToken token) => { await PrepareSnmp(request, token); return await SnmpTopologyDiscoveryService.CheckAsync(request.Target, request.Port, request.Profiles[0], request.Oid, TimeSpan.FromMilliseconds(request.TimeoutMilliseconds), Math.Clamp(request.Retries, 0, 5), token); });
app.MapPost("/v1/snmp/walk", async (SnmpOperation request, CancellationToken token) => { await PrepareSnmp(request, token); return await SnmpTopologyDiscoveryService.WalkForRelayAsync(request.Target, request.Port, request.Profiles[0], request.Oid, token); });
app.MapPost("/v1/snmp/probe", async (SnmpOperation request, CancellationToken token) => { await PrepareSnmp(request, token); return await SnmpTopologyDiscoveryService.ProbeAsync(request.Target, request.Profiles, token); });
app.MapPost("/v1/snmp/identity", async (SnmpOperation request, CancellationToken token) => { await PrepareSnmp(request, token); return await SnmpTopologyDiscoveryService.ReadHostIdentityAsync(request.Target, request.Profiles, TimeSpan.FromMilliseconds(request.TimeoutMilliseconds), token); });
app.MapPost("/v1/snmp/poll", async (SnmpOperation request, CancellationToken token) => { await PrepareSnmp(request, token); if (request.InterfaceIndexes?.Count > 4096) throw new ArgumentException(); return await SnmpTopologyDiscoveryService.PollInterfacesAsync(request.Target, request.Profiles, request.InterfaceIndexes, token); });
app.MapPost("/v1/snmp/discover", async (DiscoveryOperation request, HttpContext context, CancellationToken token) =>
{
    context.Items["DiagnosticTarget"] = request.Seeds == null ? "" : string.Join(",", request.Seeds); context.Items["DiagnosticPort"] = 161;
    policy.RequirePort(161, true);
    if (request.Seeds == null || request.Seeds.Length < 1 || request.Seeds.Length > 128 || request.Profiles == null || request.Profiles.Count < 1 || request.Profiles.Count > 32) throw new ArgumentException();
    var seeds = new List<IPAddress>();
    foreach (var target in request.Seeds)
    {
        try { seeds.Add(await policy.ResolveAsync(target, token)); }
        catch (UnauthorizedAccessException)
        {
            // LLDP can advertise management addresses outside this Relay's allowlist.
            // Skip only that neighbour so one denied address does not abort the discovery.
            diagnostics.Record("/v1/snmp/discover/skip", target, 161, "skipped", "policy_target_denied");
            app.Logger.LogInformation("Relay topology discovery skipped denied target request={Request} target={Target}", context.TraceIdentifier, target);
        }
    }
    if (seeds.Count == 0)
    {
        context.Items["DiagnosticReason"] = "all_targets_skipped_by_policy";
        return new List<SnmpDiscoveredDevice>();
    }
    // Every discovered neighbor is checked again inside the shared SNMP session constructor.
    return await SnmpTopologyDiscoveryService.DiscoverAsync(seeds, request.Profiles, null, token, Math.Clamp(request.MaxDepth, 0, 32), new HashSet<string>(request.ExcludedDeviceClasses ?? Array.Empty<string>()), request.PreferredProfileIds, null, new HashSet<string>(request.ExcludedAddresses ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase), request.IncludeForwardingDatabase);
});

app.MapGet("/v1/images", async (HttpContext context) =>
{
    var images = await store.ListAsync((string)context.Items["Owner"], context.RequestAborted);
    await context.Response.WriteAsJsonAsync(images, cancellationToken: context.RequestAborted);
});
app.MapGet("/v1/images/{hash}", async (string hash, long size, HttpContext context) =>
{
    var image = await store.FindAsync((string)context.Items["Owner"], hash, size, context.RequestAborted);
    return image == null ? Results.NotFound() : Results.Ok(image);
});
app.MapPut("/v1/images/{hash}", async (string hash, HttpContext context) =>
    await store.StoreAsync((string)context.Items["Owner"], hash, context.Request.ContentLength ?? throw new ArgumentException("Content-Length required."), context.Request.Headers["X-NetOps-Image-Name"].ToString(), context.Request.Body, context.RequestAborted));
app.MapPut("/v1/images/{hash}/metadata", async (string hash, RelayImageMetadata metadata, HttpContext context) => { await store.SetFileNameAsync((string)context.Items["Owner"], hash, metadata.FileName, context.RequestAborted); return Results.NoContent(); });
app.MapDelete("/v1/images/{hash}", async (string hash, HttpContext context) => { await store.DeleteAsync((string)context.Items["Owner"], hash, context.RequestAborted); return Results.NoContent(); });
app.MapPost("/v1/images/{hash}/release", async (string hash, HttpContext context) =>
{
    var owner = (string)context.Items["Owner"];
    await store.ReleaseAsync(owner, hash, context.RequestAborted);
    diagnostics.RecordImageRelease(owner, hash);
    return Results.NoContent();
});
app.MapPost("/v1/images/distribute", async (ImageDistributionOperation request, HttpContext context) =>
{
    context.Items["DiagnosticTarget"] = request.Target; context.Items["DiagnosticPort"] = request.Port;
    policy.RequirePort(request.Port); var address = await policy.ResolveAsync(request.Target, context.RequestAborted);
    var hostKeyPin = policy.RequireSshHostKey(address, request.Port, request.HostKeySha256);
    if (string.IsNullOrEmpty(request.Username) || string.IsNullOrEmpty(request.Password) || string.IsNullOrEmpty(request.FileName) || request.FileName.Length > 128 || !request.FileName.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-') || !(request.FileName.EndsWith(".voss", StringComparison.OrdinalIgnoreCase) || request.FileName.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("Invalid image distribution request.");
    using var lease = await store.AcquireAsync((string)context.Items["Owner"], request.ImageSha256, context.RequestAborted);
    var events = Channel.CreateBounded<RelayProgress>(new BoundedChannelOptions(128) { FullMode = BoundedChannelFullMode.DropOldest });
    context.Response.ContentType = "application/x-ndjson";
    var token = context.RequestAborted;
    var transfer = Task.Run(() =>
    {
        try
        {
            using var sftp = new SftpClient(address.ToString(), request.Port, request.Username, request.Password);
            sftp.ConnectionInfo.Timeout = TimeSpan.FromSeconds(20);
            sftp.OperationTimeout = TimeSpan.FromMinutes(45);
            sftp.KeepAliveInterval = TimeSpan.FromSeconds(15);
            sftp.BufferSize = 32 * 1024;
            sftp.HostKeyReceived += (_, key) => key.CanTrust = RelayPolicy.NormalizeSshHostKeyPin(key.FingerPrintSHA256) == hostKeyPin;
            using var registration = token.Register(() => sftp.Dispose()); sftp.Connect();
            int last = -1;
            void Upload(string path)
            {
                lease.Stream.Position = 0;
                sftp.UploadFile(lease.Stream, path, true, sent => { token.ThrowIfCancellationRequested(); var percent = (int)Math.Min(100, sent * 100UL / (ulong)Math.Max(1L, lease.Stream.Length)); if (percent != last) { last = percent; events.Writer.TryWrite(new RelayProgress { Stage = "upload", Percent = percent, RemotePath = path }); } });
            }
            var remote = "/intflash/" + request.FileName;
            if (sftp.Exists("/intflash/shared"))
            {
                remote = "/intflash/shared/" + request.FileName;
                try { Upload(remote); }
                catch (Exception ex) when (ex is SftpPermissionDeniedException or SftpPathNotFoundException)
                {
                    remote = "/intflash/" + request.FileName;
                    last = -1;
                    events.Writer.TryWrite(new RelayProgress { Stage = "fallback", RemotePath = remote });
                    Upload(remote);
                }
            }
            else Upload(remote);
            if (sftp.GetAttributes(remote).Size != lease.Stream.Length) throw new InvalidDataException("Device upload size verification failed.");
            events.Writer.TryWrite(new RelayProgress { Stage = "uploaded", Percent = 100, RemotePath = remote, Completed = true });
        }
        catch (Exception ex)
        {
            var failure = ex switch
            {
                SshAuthenticationException => ("sftp_authentication_failed", "The target rejected the SSH username or password."),
                SftpPermissionDeniedException => ("sftp_permission_denied", "The target denied write access to /intflash/shared and /intflash."),
                SftpPathNotFoundException => ("sftp_path_not_found", "Neither /intflash/shared nor /intflash is available through SFTP."),
                SshOperationTimeoutException or TimeoutException => ("sftp_timeout", "The SFTP transfer to the target timed out."),
                InvalidDataException => ("sftp_size_mismatch", "The image reached the target, but its uploaded size did not match the staged image."),
                OperationCanceledException => ("sftp_cancelled", "The SFTP transfer was cancelled or exceeded the Relay operation time limit."),
                SshConnectionException => ("sftp_connection_failed", "The SSH/SFTP connection to the target failed after the host key was verified."),
                _ => ("sftp_" + ex.GetType().Name.ToLowerInvariant(), "The SFTP transfer failed (" + ex.GetType().Name + ").")
            };
            context.Items["DiagnosticReason"] = failure.Item1;
            events.Writer.TryWrite(new RelayProgress { Stage = "failed", Failed = true, ErrorCode = failure.Item1, ErrorMessage = failure.Item2 });
            app.Logger.LogWarning("Relay audit image distribution failed request={Request} category={Category} reason={Reason}", context.TraceIdentifier, ex.GetType().Name, failure.Item1);
        }
        finally { request.Password = null; events.Writer.TryComplete(); }
    }, CancellationToken.None);
    try
    {
        await foreach (var progress in events.Reader.ReadAllAsync(token)) { await context.Response.WriteAsync(JsonSerializer.Serialize(progress, new JsonSerializerOptions(JsonSerializerDefaults.Web)) + "\n", token); await context.Response.Body.FlushAsync(token); }
    }
    finally { await transfer; }
});

var cleanup = Task.Run(async () =>
{
    using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
    try { do { try { await store.CleanupAsync(app.Lifetime.ApplicationStopping); } catch (IOException) { app.Logger.LogWarning("Image cleanup deferred due to storage IO failure."); } } while (await timer.WaitForNextTickAsync(app.Lifetime.ApplicationStopping)); }
    catch (OperationCanceledException) { }
});
await app.RunAsync();
await cleanup;
return 0;

static Task<(int Count, SocketError Error)> ReceivePreservingSocketBytesAsync(
    Socket socket, byte[] buffer, CancellationToken token)
{
    var completion = new TaskCompletionSource<(int, SocketError)>(TaskCreationOptions.RunContinuationsAsynchronously);
    var arguments = new SocketAsyncEventArgs();
    arguments.SetBuffer(buffer, 0, buffer.Length);
    CancellationTokenRegistration cancellation = default;
    void Complete(SocketAsyncEventArgs value)
    {
        completion.TrySetResult((value.BytesTransferred, value.SocketError));
        cancellation.Dispose();
        value.Dispose();
    }
    arguments.Completed += (_, value) => Complete(value);
    cancellation = token.Register(() =>
    {
        try { socket.Shutdown(SocketShutdown.Both); } catch { }
    });
    try
    {
        if (!socket.ReceiveAsync(arguments)) Complete(arguments);
    }
    catch (SocketException ex)
    {
        completion.TrySetResult((arguments.BytesTransferred, ex.SocketErrorCode));
        cancellation.Dispose();
        arguments.Dispose();
    }
    return completion.Task;
}


