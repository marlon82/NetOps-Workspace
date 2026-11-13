using ACLISessionManager.Wpf.Services;
using System.Globalization;
using System.Text;

internal static class TerminalTraceReplay
{
    internal static string Run(string path)
    {
        // Start with the same neutral metadata state as an imported/generic
        // session. The replay must prove that the recorded runtime stream itself
        // activates VOSS handling; forcing it here previously masked the UI bug.
        var buffer = new TerminalBuffer();
        var columns = 140;
        var rows = 40;
        var traceLineNumber = 0;
        var firstLargeBlankRun = 0;
        var firstLargeBlankRunTraceLine = 0;
        foreach (var line in File.ReadLines(path))
        {
            traceLineNumber++;
            if (TryReadGeometry(line, out var traceColumns, out var traceRows)
                && (traceColumns != columns || traceRows != rows))
            {
                columns = traceColumns;
                rows = traceRows;
                buffer.Resize(columns, rows);
            }
            if (line.Contains("] [RX] ", StringComparison.Ordinal))
            {
                var data = line.IndexOf("data=", StringComparison.Ordinal);
                if (data >= 0) buffer.Feed(Unescape(line[(data + 5)..]));
            }
            else if (line.Contains("] [PAGER] ", StringComparison.Ordinal))
            {
                buffer.TryDismissPager(!line.Contains("action=Quit", StringComparison.Ordinal));
            }

            if (firstLargeBlankRun == 0 && (line.Contains("] [RX] ", StringComparison.Ordinal) || line.Contains("] [PAGER] ", StringComparison.Ordinal)))
            {
                var snapshot = buffer.SnapshotAllStyled()
                    .Select(row => string.Concat(row.Select(run => run.Text)))
                    .ToList();
                var currentRun = 0;
                var firstContent = snapshot.FindIndex(snapshotLine => !string.IsNullOrWhiteSpace(snapshotLine));
                var lastContent = snapshot.FindLastIndex(snapshotLine => !string.IsNullOrWhiteSpace(snapshotLine));
                for (var snapshotIndex = Math.Max(0, firstContent); snapshotIndex <= lastContent; snapshotIndex++)
                {
                    var snapshotLine = snapshot[snapshotIndex];
                    currentRun = string.IsNullOrWhiteSpace(snapshotLine) ? currentRun + 1 : 0;
                    if (currentRun < 10) continue;
                    firstLargeBlankRun = currentRun;
                    firstLargeBlankRunTraceLine = traceLineNumber;
                    break;
                }
            }
        }

        var lines = buffer.SnapshotAllStyled()
            .Select(line => string.Concat(line.Select(run => run.Text)))
            .ToList();
        var output = new StringBuilder();
        output.AppendLine($"LINES={lines.Count}; CURSOR={buffer.CursorLine + 1},{buffer.CursorColumn + 1}");
        var blankRun = 0;
        var blankRunStart = -1;
        var maximumBlankRun = 0;
        for (var index = 0; index < lines.Count; index++)
        {
            if (string.IsNullOrWhiteSpace(lines[index]))
            {
                if (blankRun == 0) blankRunStart = index;
                blankRun++;
                maximumBlankRun = Math.Max(maximumBlankRun, blankRun);
            }
            else
            {
                if (blankRun >= 3)
                    output.AppendLine($"BLANK-RUN {blankRunStart + 1}-{index} ({blankRun}) between '{(blankRunStart > 0 ? lines[blankRunStart - 1] : "")}' and '{lines[index]}'");
                blankRun = 0;
            }
        }
        output.AppendLine($"MAX-BLANK-RUN={maximumBlankRun}");
        if (firstLargeBlankRunTraceLine > 0)
            output.AppendLine($"FIRST-INTERNAL-BLANK-RUN>=10 at trace line {firstLargeBlankRunTraceLine}");
        for (var index = 0; index < lines.Count; index++)
        {
            if (!lines[index].Contains("#%", StringComparison.Ordinal)
                && !lines[index].Contains("--More", StringComparison.OrdinalIgnoreCase)) continue;
            output.AppendLine($"--- line {index + 1}");
            for (var nearby = Math.Max(0, index - 2); nearby <= Math.Min(lines.Count - 1, index + 3); nearby++)
                output.AppendLine($"{nearby + 1}: {lines[nearby]}");
        }
        return output.ToString();
    }

    private static bool TryReadGeometry(string line, out int columns, out int rows)
    {
        columns = rows = 0;
        var geometry = line.IndexOf("geometry=", StringComparison.Ordinal);
        if (geometry >= 0)
        {
            var start = geometry + "geometry=".Length;
            var end = line.IndexOf(';', start);
            return TryReadSize(line.AsSpan(start, end < 0 ? line.Length - start : end - start), out columns, out rows);
        }

        if (!line.Contains("] [RESIZE] ", StringComparison.Ordinal)) return false;
        var arrow = line.IndexOf("->", StringComparison.Ordinal);
        if (arrow < 0) return false;
        var resizeStart = arrow + 2;
        var resizeEnd = line.IndexOf(';', resizeStart);
        return TryReadSize(line.AsSpan(resizeStart, resizeEnd < 0 ? line.Length - resizeStart : resizeEnd - resizeStart), out columns, out rows);
    }

    private static bool TryReadSize(ReadOnlySpan<char> value, out int columns, out int rows)
    {
        columns = rows = 0;
        value = value.Trim();
        var separator = value.IndexOf('x');
        return separator > 0
            && int.TryParse(value[..separator], NumberStyles.Integer, CultureInfo.InvariantCulture, out columns)
            && int.TryParse(value[(separator + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out rows);
    }

    private static string Unescape(string value)
    {
        var result = new StringBuilder(value.Length);
        for (var index = 0; index < value.Length; index++)
        {
            if (value[index] != '\\' || index + 1 >= value.Length)
            {
                result.Append(value[index]);
                continue;
            }

            var escaped = value[++index];
            switch (escaped)
            {
                case 'e': result.Append('\x1b'); break;
                case 'r': result.Append('\r'); break;
                case 'n': result.Append('\n'); break;
                case 't': result.Append('\t'); break;
                case 'b': result.Append('\b'); break;
                case '\\': result.Append('\\'); break;
                case 'u' when index + 4 < value.Length
                    && int.TryParse(value.Substring(index + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var codePoint):
                    result.Append((char)codePoint);
                    index += 4;
                    break;
                default:
                    result.Append('\\').Append(escaped);
                    break;
            }
        }
        return result.ToString();
    }
}
