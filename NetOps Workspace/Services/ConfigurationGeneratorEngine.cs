using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace NetOps.Workspace.Services
{
    internal static class ConfigurationGeneratorEngine
    {
        private static readonly Regex NamedCounter = new Regex(@"%(\d+)\+\+([A-Za-z][A-Za-z0-9_]*)%", RegexOptions.Compiled);
        private static readonly Regex NumericAddition = new Regex(@"%(\d+)\+(-?\d+)", RegexOptions.Compiled);
        private static readonly Regex Placeholder = new Regex(@"%(\d+)", RegexOptions.Compiled);

        internal static IReadOnlyList<string> GenerateRows(string template, IReadOnlyList<IReadOnlyList<string>> columns, bool appendLineBreaks)
        {
            if (columns == null || columns.Count == 0) return Array.Empty<string>();
            var rowCount = columns[0]?.Count ?? 0;
            if (rowCount == 0) return Array.Empty<string>();
            var templateLines = SplitLines(template ?? string.Empty);
            var counters = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>(rowCount);
            for (var row = 0; row < rowCount; row++)
            {
                var rendered = templateLines.Select(line => RenderLine(line, columns, row, counters));
                var value = appendLineBreaks ? string.Join(Environment.NewLine, rendered) + Environment.NewLine : string.Concat(rendered);
                result.Add(value);
            }
            return result;
        }

        internal static List<List<string>> ImportSemicolon(string content)
        {
            var rows = SplitLines(content ?? string.Empty).Where(line => line.Length > 0).Select(line => line.Split(';')).ToList();
            var count = Math.Max(1, rows.Count == 0 ? 1 : rows.Max(row => row.Length));
            var columns = Enumerable.Range(0, count).Select(_ => new List<string>()).ToList();
            foreach (var row in rows)
                for (var column = 0; column < count; column++)
                    columns[column].Add(column < row.Length ? row[column] : string.Empty);
            return columns;
        }

        internal static string ExportSemicolon(IReadOnlyList<IReadOnlyList<string>> columns)
        {
            if (columns == null || columns.Count == 0) return string.Empty;
            var rows = columns.Max(column => column?.Count ?? 0);
            var output = new StringBuilder();
            for (var row = 0; row < rows; row++)
            {
                output.Append(string.Join(";", columns.Select(column => column != null && row < column.Count ? column[row] ?? string.Empty : string.Empty)));
                output.AppendLine();
            }
            return output.ToString();
        }

        internal static string[] SplitLines(string value) => (value ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        internal static string CommaSeparatedToLines(string value)
            => Regex.Replace(value ?? string.Empty, @"[ \t]*,[ \t]*", Environment.NewLine);

        internal static string RemoveTabsAndTrailingWhitespace(string value)
            => string.Join(Environment.NewLine, SplitLines(value).Select(line => line.Replace("\t", string.Empty).TrimEnd()));

        private static string RenderLine(string line, IReadOnlyList<IReadOnlyList<string>> columns, int row, IDictionary<string, long> counters)
        {
            var rendered = NamedCounter.Replace(line, match =>
            {
                var key = match.Groups[2].Value;
                if (!counters.TryGetValue(key, out var value)) value = long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                counters[key] = value + 1;
                return value.ToString(CultureInfo.InvariantCulture);
            });
            rendered = NumericAddition.Replace(rendered, match =>
            {
                var source = Value(columns, row, int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) - 1);
                return long.TryParse(source, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                    ? (value + long.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture)
                    : source;
            });
            return Placeholder.Replace(rendered, match => Value(columns, row, int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) - 1));
        }

        private static string Value(IReadOnlyList<IReadOnlyList<string>> columns, int row, int column)
            => column >= 0 && column < columns.Count && columns[column] != null && row < columns[column].Count ? columns[column][row] ?? string.Empty : string.Empty;
    }
}
