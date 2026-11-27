using NetOps.Workspace.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NetOps.Workspace.Services
{
    internal sealed class PythonScriptManifest
    {
        public string Name { get; set; } = string.Empty;
        public string Version { get; set; } = "1.0.0";
        public string Description { get; set; } = string.Empty;
        [JsonIgnore]
        public string ScriptFile { get; set; } = string.Empty;
        [JsonIgnore]
        public string DisplayName => string.IsNullOrWhiteSpace(Version) ? Name : $"{Name}  v{Version}";
        public bool SupportsMultipleSessions { get; set; } = true;
        public bool RunPerSession { get; set; }
        public bool RequiresCredentials { get; set; }
        public List<PythonScriptParameter> Parameters { get; set; } = new();
        public PythonScriptPreRun PreRun { get; set; }
    }

    internal sealed class PythonScriptPreRun
    {
        public string ButtonLabel { get; set; } = "Load choices";
        public string Description { get; set; } = string.Empty;
        public bool RunAutomatically { get; set; }
    }

    internal sealed class PythonScriptParameter
    {
        public string Name { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string DefaultValue { get; set; } = string.Empty;
        public string SessionDefault { get; set; } = string.Empty;
        public bool Required { get; set; }
        public bool Secret { get; set; }
        public string GlobalSecret { get; set; } = string.Empty;
        public bool DynamicChoices { get; set; }
        public List<string> Choices { get; set; } = new();
    }

    internal sealed class PythonScriptChoice
    {
        [JsonProperty("value")]
        public string Value { get; set; } = string.Empty;
        [JsonProperty("label")]
        public string Label { get; set; } = string.Empty;
        public override string ToString() => string.IsNullOrWhiteSpace(Label) ? Value : Label;
    }

    internal sealed class PythonPreRunParameterUpdate
    {
        [JsonProperty("choices")]
        public List<PythonScriptChoice> Choices { get; set; } = new();
        [JsonProperty("value")]
        public string Value { get; set; } = string.Empty;
    }

    internal sealed class PythonPreRunResult
    {
        [JsonProperty("message")]
        public string Message { get; set; } = string.Empty;
        [JsonProperty("parameters")]
        public Dictionary<string, PythonPreRunParameterUpdate> Parameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    internal sealed class PythonRunResult
    {
        public int ExitCode { get; set; }
        public string Output { get; set; } = string.Empty;
        public string Error { get; set; } = string.Empty;
    }

    internal static class PythonScriptService
    {
        internal static string ScriptsFolder => Path.Combine(ApplicationDataPath.Root, "Scripts");
        internal static string RuntimeFolder => Path.Combine(ApplicationDataPath.Root, "Runtime", "Python");
        internal static string BundledExecutable => Path.Combine(RuntimeFolder, "python.exe");
        internal const string RuntimeVersion = "3.13.17";
        internal static readonly Uri RuntimeUri = new Uri("https://www.python.org/ftp/python/3.13.17/python-3.13.17-embed-amd64.zip");
        internal static readonly Uri PipUri = new Uri("https://bootstrap.pypa.io/get-pip.py");

        internal static string ResolvePython()
        {
            var configured = AppSettings.Load().PythonExecutablePath;
            if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;
            return File.Exists(BundledExecutable) ? BundledExecutable : null;
        }

        internal static List<PythonScriptManifest> LoadScripts()
        {
            Directory.CreateDirectory(ScriptsFolder);
            EnsureSupportModules();
            return Directory.GetFiles(ScriptsFolder, "*.py", SearchOption.TopDirectoryOnly).Where(file => !IsSupportModule(file)).Select(file =>
            {
                var manifestFile = ManifestFile(file);
                PythonScriptManifest manifest = null;
                try { if (File.Exists(manifestFile)) manifest = JsonConvert.DeserializeObject<PythonScriptManifest>(File.ReadAllText(manifestFile)); } catch { }
                manifest ??= new PythonScriptManifest();
                manifest.ScriptFile = file;
                if (string.IsNullOrWhiteSpace(manifest.Name)) manifest.Name = Path.GetFileNameWithoutExtension(file);
                if (string.IsNullOrWhiteSpace(manifest.Version)) manifest.Version = "1.0.0";
                foreach (var parameter in manifest.Parameters ?? new List<PythonScriptParameter>())
                {
                    // Backward-compatible migration for the CSR script manifests
                    // released before session-backed defaults became explicit.
                    if (!string.IsNullOrWhiteSpace(parameter.SessionDefault)) continue;
                    if (parameter.Name.Equals("common_name", StringComparison.OrdinalIgnoreCase)
                        || parameter.Name.Equals("dns_name", StringComparison.OrdinalIgnoreCase))
                        parameter.SessionDefault = "name";
                    else if (parameter.Name.Equals("ip_san", StringComparison.OrdinalIgnoreCase))
                        parameter.SessionDefault = "host";
                }
                return manifest;
            }).OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static bool IsSupportModule(string file) => Path.GetFileName(file) is string name
            && (name.Equals("netops_cli.py", StringComparison.OrdinalIgnoreCase)
                || name.Equals("netops_tftp.py", StringComparison.OrdinalIgnoreCase)
                || name.Equals("netops_site_engine.py", StringComparison.OrdinalIgnoreCase));

        internal static void SaveManifest(PythonScriptManifest manifest)
        {
            Directory.CreateDirectory(ScriptsFolder);
            File.WriteAllText(ManifestFile(manifest.ScriptFile), JsonConvert.SerializeObject(manifest, Formatting.Indented), new UTF8Encoding(false));
        }

        internal static async Task InstallRuntimeAsync(IProgress<int> progress, CancellationToken token)
        {
            var parent = Path.GetDirectoryName(RuntimeFolder);
            Directory.CreateDirectory(parent);
            var staging = Path.Combine(parent, "Python-install-" + Guid.NewGuid().ToString("N"));
            var archive = Path.Combine(staging, "python.zip");
            Directory.CreateDirectory(staging);
            try
            {
                using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
                using var response = await client.GetAsync(RuntimeUri, HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? 0;
                await using (var input = await response.Content.ReadAsStreamAsync(token))
                await using (var output = File.Create(archive))
                {
                    var buffer = new byte[81920]; long readTotal = 0; int read;
                    while ((read = await input.ReadAsync(buffer, token)) > 0) { await output.WriteAsync(buffer.AsMemory(0, read), token); readTotal += read; if (total > 0) progress?.Report((int)(readTotal * 90 / total)); }
                }
                var extracted = Path.Combine(staging, "runtime"); Directory.CreateDirectory(extracted);
                ZipFile.ExtractToDirectory(archive, extracted); progress?.Report(95);
                if (!File.Exists(Path.Combine(extracted, "python.exe"))) throw new InvalidDataException("The downloaded package does not contain python.exe.");
                var pathFile = Directory.GetFiles(extracted, "python*._pth").FirstOrDefault();
                if (pathFile != null) File.WriteAllText(pathFile, File.ReadAllText(pathFile).Replace("#import site", "import site"));
                var getPip = Path.Combine(staging, "get-pip.py");
                await File.WriteAllBytesAsync(getPip, await client.GetByteArrayAsync(PipUri, token), token); progress?.Report(96);
                await RunInstaller(Path.Combine(extracted, "python.exe"), new[] { getPip, "--disable-pip-version-check", "--no-warn-script-location" }, staging, token); progress?.Report(98);
                await RunInstaller(Path.Combine(extracted, "python.exe"), new[] { "-m", "pip", "install", "--disable-pip-version-check", "--no-warn-script-location", "paramiko" }, staging, token);
                if (Directory.Exists(RuntimeFolder)) Directory.Move(RuntimeFolder, RuntimeFolder + ".old-" + DateTime.Now.ToString("yyyyMMddHHmmss"));
                Directory.Move(extracted, RuntimeFolder); progress?.Report(100);
            }
            finally { try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { } }
        }

        internal static async Task<PythonRunResult> RunAsync(PythonScriptManifest script, IEnumerable<SessionNode> sessions, bool includeCredentials, IReadOnlyDictionary<string, string> parameters, Action<string> onOutput, CancellationToken token)
        {
            EnsureSupportModules();
            var python = ResolvePython() ?? throw new InvalidOperationException("No Python runtime is configured. Install the NetOps Python Runtime or select an existing python.exe.");
            var selected = (sessions ?? Array.Empty<SessionNode>()).Where(node => node != null && !node.IsFolder).ToList();
            if (!script.SupportsMultipleSessions && selected.Count > 1) throw new InvalidOperationException("This script supports only one session.");
            var contextSessions = new List<Dictionary<string, object>>();
            foreach (var node in selected)
            {
                var credentials = includeCredentials ? SessionCredentialResolver.Resolve(node) : null;
                var targetPort = node.Port is >= 1 and <= 65535 ? node.Port : 22;
                var relay = includeCredentials ? RelayRouteResolver.Resolve(node.Host, node.FilePath) : null;
                var endpoint = includeCredentials ? await RelayTcpBridge.ResolveAsync(node.Host, targetPort, node.FilePath, token) : new RoutedEndpoint(node.Host, targetPort);
                contextSessions.Add(new Dictionary<string, object>
                {
                    ["name"] = node.Name ?? string.Empty, ["host"] = node.Host ?? string.Empty, ["port"] = targetPort,
                    ["protocol"] = node.ProtocolName, ["deviceType"] = node.SwitchType ?? string.Empty,
                    ["softwareVersion"] = node.SoftwareVersion ?? string.Empty, ["location"] = node.SysLocation ?? string.Empty,
                    ["connectionRoute"] = relay?.Id ?? "Direct", ["connectionRouteName"] = relay?.Name ?? "Direct connection",
                    ["routedThroughRelay"] = relay != null && (!string.Equals(endpoint.Host, node.Host, StringComparison.OrdinalIgnoreCase) || endpoint.Port != targetPort),
                    ["connectHost"] = endpoint.Host, ["connectPort"] = endpoint.Port,
                    ["username"] = credentials?.User ?? string.Empty, ["password"] = credentials?.Password ?? string.Empty,
                    ["parameters"] = ResolveSessionVariables(parameters, node)
                });
            }
            if (script.RunPerSession)
            {
                var combinedOutput = new StringBuilder(); var combinedError = new StringBuilder(); var exitCode = 0;
                foreach (var session in contextSessions)
                {
                    var sessionName = session["name"]?.ToString() ?? session["host"]?.ToString() ?? "Session";
                    onOutput?.Invoke("=== " + sessionName + " ===");
                    var context = JsonConvert.SerializeObject(new { apiVersion = 1, script = script.Name, credentialsIncluded = includeCredentials, parameters = session["parameters"], sessions = new[] { session } });
                    var result = await ExecuteAsync(script, python, context, onOutput, token);
                    combinedOutput.Append(result.Output); combinedError.Append(result.Error);
                    if (result.ExitCode != 0) exitCode = result.ExitCode;
                }
                return new PythonRunResult { ExitCode = exitCode, Output = combinedOutput.ToString(), Error = combinedError.ToString() };
            }
            var sharedParameters = selected.Count == 1 ? ResolveSessionVariables(parameters, selected[0]) : parameters ?? new Dictionary<string, string>();
            var sharedContext = JsonConvert.SerializeObject(new { apiVersion = 1, script = script.Name, credentialsIncluded = includeCredentials, parameters = sharedParameters, sessions = contextSessions });
            return await ExecuteAsync(script, python, sharedContext, onOutput, token);
        }

        private static Dictionary<string, string> ResolveSessionVariables(IReadOnlyDictionary<string, string> parameters, SessionNode session)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["session.name"] = session?.Name ?? string.Empty,
                ["session.host"] = session?.Host ?? string.Empty,
                ["session.ip"] = session?.Host ?? string.Empty,
                ["session.port"] = session?.Port.ToString() ?? string.Empty,
                ["session.protocol"] = session?.ProtocolName ?? string.Empty,
                ["session.deviceType"] = session?.SwitchType ?? string.Empty,
                ["session.softwareVersion"] = session?.SoftwareVersion ?? string.Empty,
                ["session.location"] = session?.SysLocation ?? string.Empty
            };
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in parameters ?? new Dictionary<string, string>())
                result[item.Key] = Regex.Replace(item.Value ?? string.Empty, @"\{\{\s*([A-Za-z0-9_.]+)\s*\}\}", match => values.TryGetValue(match.Groups[1].Value, out var replacement) ? replacement : match.Value);
            return result;
        }

        internal static Dictionary<string, string> ResolveParameters(PythonScriptManifest script, IReadOnlyDictionary<string, string> entered)
        {
            var result = new Dictionary<string, string>(entered ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
            foreach (var parameter in script?.Parameters ?? new List<PythonScriptParameter>())
            {
                if (string.IsNullOrWhiteSpace(parameter.GlobalSecret)) continue;
                var resolved = ScriptSecretRepository.Resolve(parameter.GlobalSecret);
                if (string.IsNullOrEmpty(resolved))
                    throw new InvalidOperationException("Global script secret '" + parameter.GlobalSecret + "' is missing or empty. Open Global Secrets in Python Script Manager and configure it.");
                result[parameter.Name] = resolved;
            }
            return result;
        }

        internal static async Task<PythonPreRunResult> RunPreRunAsync(PythonScriptManifest script, IEnumerable<SessionNode> sessions, IReadOnlyDictionary<string, string> parameters, CancellationToken token)
        {
            EnsureSupportModules();
            var python = ResolvePython() ?? throw new InvalidOperationException("No Python runtime is configured. Install the NetOps Python Runtime or select an existing python.exe.");
            var selected = (sessions ?? Array.Empty<SessionNode>()).Where(node => node != null && !node.IsFolder).Select(node => new
            {
                name = node.Name ?? string.Empty,
                host = node.Host ?? string.Empty,
                port = node.Port is >= 1 and <= 65535 ? node.Port : 22,
                protocol = node.ProtocolName,
                deviceType = node.SwitchType ?? string.Empty,
                softwareVersion = node.SoftwareVersion ?? string.Empty,
                location = node.SysLocation ?? string.Empty,
            }).ToList();
            var context = JsonConvert.SerializeObject(new { apiVersion = 1, phase = "preRun", script = script.Name, credentialsIncluded = false, parameters = parameters ?? new Dictionary<string, string>(), sessions = selected });
            var result = await ExecuteAsync(script, python, context, null, token);
            if (result.ExitCode != 0)
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.Error) ? "The pre-run script failed." : result.Error.Trim());
            try
            {
                return JsonConvert.DeserializeObject<PythonPreRunResult>(result.Output) ?? new PythonPreRunResult();
            }
            catch (JsonException error)
            {
                throw new InvalidDataException("The pre-run script did not return valid JSON. " + error.Message);
            }
        }

        private static async Task<PythonRunResult> ExecuteAsync(PythonScriptManifest script, string python, string context, Action<string> onOutput, CancellationToken token)
        {
            var scriptFolder = Path.GetDirectoryName(script.ScriptFile);
            var start = new ProcessStartInfo(python) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = scriptFolder };
            start.ArgumentList.Add("-u");
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("import runpy,sys;sys.path.insert(0,sys.argv[1]);runpy.run_path(sys.argv[2],run_name='__main__')");
            start.ArgumentList.Add(scriptFolder);
            start.ArgumentList.Add(script.ScriptFile);
            using var process = new Process { StartInfo = start, EnableRaisingEvents = true };
            if (!process.Start()) throw new InvalidOperationException("Python could not be started.");
            using var abort = token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch { } });
            await process.StandardInput.WriteAsync(context.AsMemory(), token); await process.StandardInput.FlushAsync(); process.StandardInput.Close();
            var output = new StringBuilder(); var error = new StringBuilder();
            var outputTask = ReadLines(process.StandardOutput, output, onOutput, token);
            var errorTask = ReadLines(process.StandardError, error, line => onOutput?.Invoke("[stderr] " + line), token);
            await process.WaitForExitAsync(token); await Task.WhenAll(outputTask, errorTask);
            return new PythonRunResult { ExitCode = process.ExitCode, Output = output.ToString(), Error = error.ToString() };
        }

        private static async Task ReadLines(StreamReader reader, StringBuilder target, Action<string> callback, CancellationToken token)
        {
            while (await reader.ReadLineAsync(token) is string line) { target.AppendLine(line); callback?.Invoke(line); }
        }
        private static void EnsureSupportModules()
        {
            Directory.CreateDirectory(ScriptsFolder);
            EnsureSupportModule("netops_cli.py", "NetOpsWorkspace.Python.netops_cli.py");
            EnsureSupportModule("netops_tftp.py", "NetOpsWorkspace.Python.netops_tftp.py");
        }
        private static void EnsureSupportModule(string fileName, string resourceName)
        {
            var target = Path.Combine(ScriptsFolder, fileName);
            using var input = typeof(PythonScriptService).Assembly.GetManifestResourceStream(resourceName);
            if (input == null) return;
            using var memory = new MemoryStream(); input.CopyTo(memory); var desired = memory.ToArray();
            if (!File.Exists(target) || !File.ReadAllBytes(target).SequenceEqual(desired)) File.WriteAllBytes(target, desired);
        }
        private static async Task RunInstaller(string executable, IEnumerable<string> arguments, string workingDirectory, CancellationToken token)
        {
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = workingDirectory };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Python package installer could not be started.");
            var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync(token);
            if (process.ExitCode != 0) throw new InvalidOperationException("Python package installation failed: " + await error);
            await output;
        }
        private static string ManifestFile(string scriptFile) => Path.ChangeExtension(scriptFile, ".netops-script.json");
    }
}
