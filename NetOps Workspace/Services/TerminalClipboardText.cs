using System;
using System.Collections.Generic;

namespace NetOps.Workspace.Services
{
    internal static class TerminalClipboardText
    {
        internal static string Clean(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var lines = new List<string>(value.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'));
            for (var index = 0; index < lines.Count; index++)
                lines[index] = lines[index].TrimEnd(' ', '\t');
            while (lines.Count > 0 && lines[lines.Count - 1].Length == 0)
                lines.RemoveAt(lines.Count - 1);
            return string.Join(Environment.NewLine, lines);
        }
    }
}
