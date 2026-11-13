namespace ACLISessionManager.Wpf.Services
{
    internal static class TerminalPasteText
    {
        private static readonly System.Text.RegularExpressions.Regex PausePattern = new(
            @"(?im)(?:^\s*%\s*(?:invalid input|incomplete command|ambiguous command|unknown command|syntax error)\b|\binvalid input detected\b)",
            System.Text.RegularExpressions.RegexOptions.Compiled);

        public static string NormalizeLineEndings(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;

            // A terminal expects one carriage return per submitted line. Sending a
            // Windows CRLF unchanged makes ACLI see CR and LF as two submissions.
            return text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r");
        }

        public static string[] CreateTransmissionChunks(string text)
        {
            var normalized = NormalizeLineEndings(text);
            if (string.IsNullOrEmpty(normalized)) return System.Array.Empty<string>();

            // Keep every submitted line as an individual terminal write. The
            // integrated terminal can then wait for the device response and retain
            // all lines that have not been sent when the device rejects a command.
            // A final line without a newline remains unsubmitted, matching normal
            // terminal paste behaviour.
            var chunks = new System.Collections.Generic.List<string>();
            var start = 0;
            for (var index = 0; index < normalized.Length; index++)
            {
                if (normalized[index] != '\r') continue;
                chunks.Add(normalized.Substring(start, index - start + 1));
                start = index + 1;
            }
            if (start < normalized.Length) chunks.Add(normalized.Substring(start));
            return chunks.ToArray();
        }

        public static bool ShouldPauseAfterOutput(string output)
        {
            if (string.IsNullOrWhiteSpace(output)) return false;
            var plain = System.Text.RegularExpressions.Regex.Replace(
                output,
                "\\x1B(?:\\[[0-?]*[ -/]*[@-~]|\\][^\\a]*(?:\\a|\\x1B\\\\))",
                "").Replace("\b", "");
            return PausePattern.IsMatch(plain);
        }
    }
}
