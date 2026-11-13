using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;


using System.Text.RegularExpressions;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace ACLISessionManager.Wpf.Services
{
    internal sealed record TerminalLogContext(string SessionName, string IP, string WindowName, DateTime Started, string SessionId);

    internal sealed class TerminalTrafficLog
    {
        private static readonly ConcurrentDictionary<TerminalTrafficLog, byte> Active = new();
        static TerminalTrafficLog() { AppDomain.CurrentDomain.ProcessExit += (_, __) => { try { Task.WhenAll(Active.Keys.Select(log => log.StopAsync())).Wait(TimeSpan.FromSeconds(5)); } catch { } }; }
        public const string DefaultPattern = @"{Date:yy}\{Date:MM}\{Date:dd}\{SessionName}_{IP}_{Time:HH-mm-ss}.log";
        private readonly TerminalLogContext context;
        private readonly object sync = new();
        private Channel<string> queue;
        private Task completion = Task.CompletedTask;
        private TerminalTranscript transcript = new();
        public string FilePath { get; private set; }
        public bool IsRecording { get { lock (sync) return queue != null; } }
        public event Action<string> Failed;
        public TerminalTrafficLog(TerminalLogContext context) { this.context = context; }
        public static string Expand(string root, string pattern, TerminalLogContext context)
        {
            if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root) || root.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0) throw new ArgumentException("Choose an absolute log directory.");
            if (string.IsNullOrWhiteSpace(pattern) || pattern.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0 || Path.IsPathRooted(pattern)) throw new ArgumentException("Enter a relative log filename pattern.");
            string Safe(string value)
            {
                var invalid = Path.GetInvalidFileNameChars();
                var clean = new string((value ?? "").Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
                if (clean.Length == 0 || clean == "." || clean == "..") clean = "session";
                if (Regex.IsMatch(clean, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", RegexOptions.IgnoreCase)) clean = "_" + clean;
                return clean.Length > 100 ? clean.Substring(0, 100).TrimEnd('.', ' ') : clean;
            }
            var expanded = Regex.Replace(pattern, @"\{([^{}]+)\}", match =>
            {
                var token = match.Groups[1].Value;
                var name = token.Split(':')[0];
                var format = token.Length > name.Length ? token.Substring(name.Length + 1) : null;
                if (name.Equals("Date", StringComparison.OrdinalIgnoreCase)) return Safe(context.Started.ToString(format ?? "yyyy-MM-dd", CultureInfo.InvariantCulture));
                if (name.Equals("Time", StringComparison.OrdinalIgnoreCase)) return Safe(context.Started.ToString(format ?? "HH-mm-ss", CultureInfo.InvariantCulture));
                if (name.Equals("DateTime", StringComparison.OrdinalIgnoreCase)) return Safe(context.Started.ToString(format ?? "yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture));
                if (format != null) throw new ArgumentException("Only date and time placeholders support a format.");
                return name.ToLowerInvariant() switch { "sessionname" => Safe(context.SessionName), "ip" => Safe(context.IP), "windowname" => Safe(context.WindowName), "sessionid" => Safe(context.SessionId), _ => throw new ArgumentException(LocalizationService.Text("Unknown log filename placeholder:") + " " + name) };
            });
            if (expanded.Contains('{') || expanded.Contains('}')) throw new ArgumentException("Invalid log filename placeholder.");
            var segments = expanded.Split(new[] { '\\', '/' });
            if (segments.Any(segment => string.IsNullOrWhiteSpace(segment) || segment == "." || segment == ".." || segment.EndsWith('.') || segment.EndsWith(' ') || segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Regex.IsMatch(segment, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", RegexOptions.IgnoreCase))) throw new ArgumentException("Invalid log path segment.");
            var basePath = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var path = Path.GetFullPath(Path.Combine(basePath, Path.Combine(segments)));
            if (!path.StartsWith(basePath, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Log files must stay inside the log directory.");
            return path;
        }
        public Task StartAsync(string root, string pattern) => Task.Run(() =>
        {
            Task previous;
            lock (sync) { if (queue != null) return; previous = completion; }
            previous.GetAwaiter().GetResult();
                StreamWriter output;
                if (FilePath != null) output = new StreamWriter(new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
                else
                {
                    var requested = Expand(root, pattern, context);
                    Directory.CreateDirectory(Path.GetDirectoryName(requested));
                    for (var suffix = 0; ; suffix++)
                    {
                        var path = suffix == 0 ? requested : Path.Combine(Path.GetDirectoryName(requested), Path.GetFileNameWithoutExtension(requested) + "_" + suffix + Path.GetExtension(requested));
                        try { output = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)); FilePath = path; break; }
                        catch (IOException) when (File.Exists(path) && suffix < 10000) { }
                    }
                }
                var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(4096) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });
            lock (sync)
            {
                if (queue != null) { output.Dispose(); return; }
                queue = channel;
                transcript = new TerminalTranscript();
                Active[this] = 0;
                completion = Task.Run(async () =>
                {
                    try
                    {
                        using (output)
                        {
                            await foreach (var first in channel.Reader.ReadAllAsync())
                            {
                                await output.WriteAsync(first);
                                for (var count = 0; count < 255 && channel.Reader.TryRead(out var next); count++) await output.WriteAsync(next);
                                await output.FlushAsync();
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        lock (sync) { if (ReferenceEquals(queue, channel)) queue = null; }
                        NotifyFailure(ex.Message);
                    }
                });
                Capture("META", "Recording started: " + context.SessionName + " (" + context.IP + ")");
            }
        });
        public void Capture(string direction, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            string error = null;
            lock (sync)
            {
                if (queue == null) return;
                if (direction == "TX") return;
                var entry = direction == "META"
                    ? transcript.Flush() + "[" + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz") + "] " + TerminalTranscript.Redact(Regex.Replace(text, @"[\p{Cc}\p{Cf}]", " ")) + Environment.NewLine
                    : transcript.Feed(text);
                if (entry.Length == 0) return;
                if (!queue.Writer.TryWrite(entry)) { queue.Writer.TryComplete(); queue = null; error = "The terminal log queue is full. Recording stopped."; }
            }
            if (error != null) NotifyFailure(error);
        }
        private void NotifyFailure(string error) { try { Failed?.Invoke(error); } catch { } }
        public async Task StopAsync()
        {
            Task pending;
            lock (sync) { if (queue != null) Capture("META", "Recording stopped"); queue?.Writer.TryComplete(); queue = null; pending = completion; }
            await pending;
            lock (sync) { if (queue == null) Active.TryRemove(this, out _); }
        }
    }
    internal sealed class TerminalTranscript
    {
        private readonly StringBuilder line = new();
        private readonly StringBuilder csi = new();
        private int cursor;
        private int escape;
        private bool overflow;
        public static string Redact(string text)
        {
            text = Regex.Replace(text, @"(?i)(\b(?:password|passphrase|passwort|kennwort|pin)(?:\s+for\s+[^:\r\n]+)?\s*[:=]\s*).*", "$1[REDACTED]");
            text = Regex.Replace(text, @"(?i)(\b(?:password|passwd|secret|community|token|api[-_]?key)\s+(?:(?:0|5|7|8|9)\s+)?)(?:""[^""]*""|'[^']*'|\S+)", "$1[REDACTED]");
            return Regex.Replace(text, @"(?i)(://[^\s/:]+:)[^\s/@]+(@)", "$1[REDACTED]$2");
        }
        public string Feed(string text)
        {
            var result = new StringBuilder();
            foreach (var c in text)
            {
                if (escape != 0)
                {
                    if (escape == 1) escape = c == '[' ? 2 : c is ']' or 'P' or '^' or '_' ? 3 : c >= ' ' && c <= '/' ? 5 : 0;
                    else if (escape == 2)
                    {
                        if (c >= '@' && c <= '~')
                        {
                            ApplyCsi(csi.ToString(), c);
                            csi.Clear();
                            escape = 0;
                        }
                        else csi.Append(c);
                    }
                    else if (escape == 3) { if (c == '\a' || c == '\u009c') escape = 0; else if (c == '\u001b') escape = 4; }
                    else if (escape == 4) escape = c == '\\' ? 0 : c == '\u001b' ? 4 : 3;
                    else if (escape == 5 && c >= '0' && c <= '~') escape = 0;
                    continue;
                }
                if (c == '\u001b') { csi.Clear(); escape = 1; continue; }
                if (c == '\u009b') { csi.Clear(); escape = 2; continue; }
                if (c is '\u009d' or '\u0090' or '\u009e' or '\u009f') { escape = 3; continue; }
                if (c == '\n') { result.Append(Flush()); continue; }
                if (c == '\r') { cursor = 0; continue; }
                if (c == '\b') { cursor = Math.Max(0, cursor - 1); continue; }
                if (char.IsControl(c) && c != '\t') continue;
                if (c == '\t')
                {
                    var nextTab = ((cursor / 8) + 1) * 8;
                    while (cursor < nextTab) Put(' ');
                    continue;
                }
                // Omit oversized lines instead of exposing a partial secret.
                if (line.Length >= 65536) overflow = true;
                if (!overflow) Put(c);
            }
            return result.ToString();
        }
        private void Put(char value)
        {
            while (line.Length < cursor) line.Append(' ');
            if (cursor < line.Length) line[cursor] = value;
            else line.Append(value);
            cursor++;
        }
        private void ApplyCsi(string parameters, char command)
        {
            var values = (parameters ?? string.Empty).TrimStart('?', '>', '!')
                .Split(';', StringSplitOptions.None)
                .Select(value => int.TryParse(value, out var parsed) ? parsed : 0)
                .ToArray();
            var first = values.Length == 0 || values[0] == 0 ? 1 : values[0];
            switch (command)
            {
                case 'G': cursor = Math.Max(0, first - 1); break;
                case 'C': cursor = Math.Min(65535, cursor + first); break;
                case 'D': cursor = Math.Max(0, cursor - first); break;
                case 'H':
                case 'f':
                    if (values.Length > 1) cursor = Math.Max(0, (values[1] == 0 ? 1 : values[1]) - 1);
                    break;
                case 'K':
                    var mode = values.Length == 0 ? 0 : values[0];
                    if (mode == 2) { line.Clear(); cursor = 0; }
                    else if (mode == 1)
                    {
                        for (var index = 0; index <= cursor && index < line.Length; index++) line[index] = ' ';
                    }
                    else if (cursor < line.Length) line.Length = cursor;
                    break;
            }
        }
        public string Flush()
        {
            var value = overflow ? "[Overlong terminal line omitted]" : Redact(line.ToString().TrimEnd());
            line.Clear(); cursor = 0; overflow = false;
            return value.Length == 0 ? "" : value + Environment.NewLine;
        }
    }}
