using System;
using System.IO;
using System.Text;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace ACLISessionManager.Wpf.Services
{
    /// <summary>
    /// Optional troubleshooting trace for the integrated terminal. It records only
    /// received terminal data and NetOps-generated state events. User input is never
    /// captured, so passwords and interactive keystrokes do not enter this trace.
    /// </summary>
    internal sealed class TerminalVtDiagnosticLog
    {
        private readonly TerminalLogContext context;
        private readonly object sync = new();
        private Channel<string> queue;
        private Task completion = Task.CompletedTask;

        internal TerminalVtDiagnosticLog(TerminalLogContext context) => this.context = context;

        internal bool IsRecording { get { lock (sync) return queue != null; } }
        internal string FilePath { get; private set; }
        internal event Action<string> Failed;

        internal Task StartAsync(string root, string pattern) => Task.Run(() =>
        {
            Task previous;
            lock (sync) { if (queue != null) return; previous = completion; }
            previous.GetAwaiter().GetResult();

            var readablePath = TerminalTrafficLog.Expand(root, pattern, context);
            var requested = Path.Combine(Path.GetDirectoryName(readablePath)!,
                Path.GetFileNameWithoutExtension(readablePath) + ".vttrace");
            Directory.CreateDirectory(Path.GetDirectoryName(requested)!);
            StreamWriter output = null;
            for (var suffix = 0; suffix < 10000; suffix++)
            {
                var path = suffix == 0
                    ? requested
                    : Path.Combine(Path.GetDirectoryName(requested)!, Path.GetFileNameWithoutExtension(requested) + "_" + suffix + ".vttrace");
                try
                {
                    output = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
                    FilePath = path;
                    break;
                }
                catch (IOException) when (File.Exists(path)) { }
            }
            if (output == null) throw new IOException("Could not create a unique VT diagnostic trace file.");

            var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(8192)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false
            });
            lock (sync)
            {
                if (queue != null) { output.Dispose(); return; }
                queue = channel;
                completion = Task.Run(async () =>
                {
                    try
                    {
                        using (output)
                        {
                            await foreach (var item in channel.Reader.ReadAllAsync())
                            {
                                await output.WriteAsync(item);
                                for (var count = 0; count < 255 && channel.Reader.TryRead(out var next); count++)
                                    await output.WriteAsync(next);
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
            }
            CaptureEvent("TRACE", $"Started; session={context.SessionName}; host={context.IP}; window={context.WindowName}; id={context.SessionId}");
        });

        internal void CaptureReceived(string value, int columns, int rows, int cursorRow, int cursorColumn)
        {
            if (string.IsNullOrEmpty(value)) return;
            Write("RX", $"geometry={columns}x{rows}; cursor={cursorRow + 1},{cursorColumn + 1}; data={Escape(value)}");
        }

        internal void CaptureEvent(string name, string details) => Write(name, details ?? string.Empty);

        private void Write(string kind, string details)
        {
            string error = null;
            lock (sync)
            {
                if (queue == null) return;
                var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] [{kind}] {details}{Environment.NewLine}";
                if (!queue.Writer.TryWrite(line))
                {
                    queue.Writer.TryComplete();
                    queue = null;
                    error = "The VT diagnostic trace queue is full. Recording stopped.";
                }
            }
            if (error != null) NotifyFailure(error);
        }

        internal async Task StopAsync()
        {
            Task pending;
            lock (sync)
            {
                if (queue != null)
                {
                    var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] [TRACE] Stopped{Environment.NewLine}";
                    queue.Writer.TryWrite(line);
                    queue.Writer.TryComplete();
                    queue = null;
                }
                pending = completion;
            }
            await pending;
        }

        private void NotifyFailure(string error) { try { Failed?.Invoke(error); } catch { } }

        internal static string Escape(string value)
        {
            var result = new StringBuilder(value.Length + 32);
            foreach (var character in value)
            {
                switch (character)
                {
                    case '\x1b': result.Append("\\e"); break;
                    case '\r': result.Append("\\r"); break;
                    case '\n': result.Append("\\n"); break;
                    case '\t': result.Append("\\t"); break;
                    case '\b': result.Append("\\b"); break;
                    case '\\': result.Append("\\\\"); break;
                    default:
                        if (char.IsControl(character) || character is '\u2028' or '\u2029')
                            result.Append("\\u").Append(((int)character).ToString("X4"));
                        else result.Append(character);
                        break;
                }
            }
            return result.ToString();
        }
    }
}
