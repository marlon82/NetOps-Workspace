using ACLISessionManager.Wpf.Services;

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal static class TerminalLogVerification
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetConsoleMode(SafeFileHandle handle, uint mode);
    public static void EchoChild()
    {
        using var input = CreateFile("CONIN$", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        using var output = CreateFile("CONOUT$", 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (input.IsInvalid || output.IsInvalid || !SetConsoleMode(input, 0x201)) { Environment.ExitCode = 2; return; }
        using var reader = new FileStream(input, FileAccess.Read);
        using var writer = new FileStream(output, FileAccess.Write);
        var bytes = new byte[1024];
        if (reader.Read(bytes, 0, bytes.Length) > 0) { writer.Write(System.Text.Encoding.UTF8.GetBytes("NETOPS_LOG_REPLY\r\n")); writer.Flush(); }
    }
    public static async Task RunAsync(string root, Action<bool, string> check)
    {
        var directory = Path.Combine(root, "traffic-logs");
        var context = new TerminalLogContext("Core/Switch:01", "2001:db8::1", "Berlin", new DateTime(2026, 10, 15, 14, 25, 36), "session-a");
        var path = TerminalTrafficLog.Expand(directory, @"{Date:yyyy}\{Date:MM}\{SessionName}_{IP}_{Time}.log", context);
        check(path.StartsWith(directory) && path.Contains(@"2026\10\Core_Switch_01_2001_db8__1_14-25-36.log"), "log template expands subfolders, timestamps, IPv6 and sanitized session name");
        foreach (var invalid in new[] { @"..\outside.log", @"C:\outside.log", "{Password}.log", @"NUL.log", @"folder\..\outside.log" })
        {
            var rejected = false; try { TerminalTrafficLog.Expand(directory, invalid, context); } catch (ArgumentException) { rejected = true; }
            check(rejected, "log template rejects unsafe or unknown pattern " + invalid);
        }
        var log = new TerminalTrafficLog(context);
        string failure = null; log.Failed += error => failure = error;
        await log.StartAsync(directory, @"{SessionName}\{Date}\same.log");
        log.Capture("RX", "Unicode: ä ß 測試\r\n\u001b[");
        log.Capture("RX", "31mred\u001b[0m\r\n\u001b]0;hidden title\u001b");
        log.Capture("RX", "\\switch# show version\r\nPass");
        log.Capture("TX", "hidden-input-secret\r");
        log.Capture("RX", "word: echoed-secret\r\nusername admin password 7 secret-value\r\nhttps://user:url-secret@example.test\r\nprogress 10%\rprogress 100%\r\nabc\bd\r\n");
        log.Capture("RX", "PORT    NAME        STATUS\r\n1/1     uplink      up\r\n1/2     client      down\r\n");
        await Task.WhenAll(Enumerable.Range(0, 200).Select(i => Task.Run(() => log.Capture(i % 2 == 0 ? "TX" : "RX", "record-" + i + "\r\n"))));
        await log.StopAsync();
        var content = File.ReadAllText(log.FilePath);
        check(content.Contains("Unicode: ä ß 測試") && content.Contains("red") && !content.Contains('\u001b') && !content.Contains("hidden title"), "plain UTF-8 transcript removes split CSI and OSC sequences");
        check(content.Contains("switch# show version") && content.Contains("progress 100%") && !content.Contains("progress 10%") && content.Contains("abd"), "transcript preserves commands and handles carriage returns and backspace");
        check(content.Contains("PORT    NAME        STATUS" + Environment.NewLine + "1/1     uplink      up" + Environment.NewLine + "1/2     client      down"), "plain terminal log preserves table column spacing");
        check(!content.Contains("hidden-input-secret") && !content.Contains("echoed-secret") && !content.Contains("secret-value") && !content.Contains("url-secret") && content.Contains("[REDACTED]"), "typed input is excluded and split password prompts, credentials and URL passwords are masked");
        check(Enumerable.Range(0, 200).All(i => content.Contains("record-" + i + Environment.NewLine) == (i % 2 != 0)) && failure == null, "concurrent output lines recorded without raw transmitted input");
        log.Capture("TX", "must-not-be-recorded");
        var ownedPath = log.FilePath;
        await log.StartAsync(directory, "new-name.log"); log.Capture("RX", "resumed"); await log.StopAsync();
        check(log.FilePath == ownedPath && !File.ReadAllText(ownedPath).Contains("must-not-be-recorded") && File.ReadAllText(ownedPath).Contains("resumed"), "stop and resume append to the same session file without logging paused data");
        var other = new TerminalTrafficLog(context with { SessionId = "session-b" });
        await other.StartAsync(directory, @"{SessionName}\{Date}\same.log"); await other.StopAsync();
        check(other.FilePath != ownedPath && File.ReadAllText(ownedPath).Contains("resumed"), "two sessions never overwrite each other when their filename pattern collides");
        var unavailable = Path.Combine(root, "not-a-directory"); File.WriteAllText(unavailable, "sentinel");
        var broken = new TerminalTrafficLog(context); bool failed = false;
        try { await broken.StartAsync(unavailable, "log.txt"); } catch (IOException) { failed = true; }
        check(failed && !broken.IsRecording && File.ReadAllText(unavailable) == "sentinel", "log creation failure leaves existing files intact and recording inactive");
        var terminalLog = new TerminalTrafficLog(context with { SessionId = "conpty" });
        await terminalLog.StartAsync(directory, "conpty.log");
        using (var terminal = new ConPtySession())
        {
            var received = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var exited = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var combined = "";
            terminal.Output += text => { terminalLog.Capture("RX", text); combined += text; if (combined.Contains("NETOPS_LOG_REPLY")) received.TrySetResult(true); };
            terminal.InputSent += text => terminalLog.Capture("TX", text);
            terminal.Exited += _ => exited.TrySetResult(true);
            terminal.Start("\"" + Environment.ProcessPath + "\" --terminal-log-echo", root);
            terminal.Write("NETOPS_LOG_INPUT\r");
            await received.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await exited.Task.WaitAsync(TimeSpan.FromSeconds(15)); await Task.Delay(100);
        }
        await terminalLog.StopAsync();
        var nativeText = File.ReadAllText(terminalLog.FilePath);
        check(nativeText.Contains("NETOPS_LOG_REPLY") && !nativeText.Contains("NETOPS_LOG_INPUT") && !nativeText.Contains('\u001b'), "real ConPTY output is readable and raw transmitted input is excluded");
    }
}
