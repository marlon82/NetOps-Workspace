using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ACLISessionManager.Wpf.Services
{
    public sealed class MobaXtermImportResult
    {
        public int Imported { get; set; }
        public int SkippedUnsupported { get; set; }
        public int SkippedInvalid { get; set; }
    }

    public sealed class MobaXtermSession
    {
        public string Name { get; set; }
        public string Folder { get; set; }
        public string Host { get; set; }
        public int Port { get; set; }
        public string Username { get; set; }
        public int Protocol { get; set; }
    }

    public static class MobaXtermImportService
    {
        public static string FindDefaultSource()
        {
            var candidates = new[]
            {
                Path.Combine(AppContext.BaseDirectory, "MobaXterm.ini"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MobaXterm", "MobaXterm.ini"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MobaXterm", "MobaXterm.ini")
            };
            return candidates.FirstOrDefault(File.Exists) ?? string.Empty;
        }

        public static IReadOnlyList<MobaXtermSession> Parse(string source, out int unsupported, out int invalid)
        {
            unsupported = 0;
            invalid = 0;
            var unsupportedCount = 0;
            var invalidCount = 0;
            var sessions = new List<MobaXtermSession>();
            if (string.IsNullOrWhiteSpace(source) || !File.Exists(source)) return sessions;

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var lines = File.ReadAllLines(source, Encoding.GetEncoding(1252));
            string section = string.Empty;
            var entries = new List<KeyValuePair<string, string>>();

            void Flush()
            {
                if (!section.StartsWith("Bookmarks", StringComparison.OrdinalIgnoreCase) && entries.Count == 0) return;
                var folder = entries.LastOrDefault(entry => entry.Key.Equals("SubRep", StringComparison.OrdinalIgnoreCase)).Value ?? string.Empty;
                foreach (var entry in entries)
                {
                    if (entry.Key.Equals("SubRep", StringComparison.OrdinalIgnoreCase) || entry.Key.Equals("ImgNum", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!TryParseSession(entry.Key, entry.Value, folder, out var parsed, out var isUnsupported))
                    {
                        if (isUnsupported) unsupportedCount++; else invalidCount++;
                        continue;
                    }
                    sessions.Add(parsed);
                }
                entries.Clear();
            }

            foreach (var original in lines)
            {
                var line = original.Trim();
                if (line.Length == 0 || line.StartsWith(";", StringComparison.Ordinal)) continue;
                if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
                {
                    Flush();
                    section = line.Substring(1, line.Length - 2).Trim();
                    continue;
                }
                var separator = original.IndexOf('=');
                if (separator < 1) continue;
                if (section.Length == 0 || section.StartsWith("Bookmarks", StringComparison.OrdinalIgnoreCase))
                    entries.Add(new KeyValuePair<string, string>(original.Substring(0, separator).Trim(), original.Substring(separator + 1).Trim()));
            }
            Flush();
            unsupported = unsupportedCount;
            invalid = invalidCount;
            return sessions;
        }

        public static MobaXtermImportResult Import(string source, string rootFolder)
        {
            var sessions = Parse(source, out var unsupported, out var invalid);
            var result = new MobaXtermImportResult { SkippedUnsupported = unsupported, SkippedInvalid = invalid };
            var targetRoot = NetOpsDataPath.Combine("Sessions", Safe(rootFolder));
            foreach (var session in sessions)
            {
                var relative = NormalizeFolder(session.Folder);
                var folder = string.IsNullOrWhiteSpace(relative) ? targetRoot : Path.Combine(targetRoot, relative);
                Directory.CreateDirectory(folder);
                var output = UniquePath(folder, Safe(session.Name));
                File.WriteAllLines(output, new[]
                {
                    "name=" + session.Name, "host=" + session.Host,
                    "port=" + session.Port.ToString(CultureInfo.InvariantCulture), "httpsport=443", "webprotocol=https",
                    "prot=" + session.Protocol.ToString(CultureInfo.InvariantCulture), "profile=0",
                    "username=" + session.Username, "password=", "interactive=True", "sockets=",
                }, Encoding.Default);
                result.Imported++;
            }
            return result;
        }

        private static bool TryParseSession(string name, string value, string folder, out MobaXtermSession session, out bool unsupported)
        {
            session = null;
            unsupported = false;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(value)) return false;
            var characteristics = value.Split('#').FirstOrDefault(part => part.Contains('%'));
            if (characteristics == null) return false;
            var fields = characteristics.Split('%');
            if (fields.Length < 3 || !int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var type)) return false;
            int protocol, defaultPort;
            switch (type)
            {
                case 0: protocol = 1; defaultPort = 22; break;
                case 1: protocol = 0; defaultPort = 23; break;
                case 4: protocol = 3; defaultPort = 3389; break;
                default: unsupported = true; return false;
            }
            var host = Decode(fields.ElementAtOrDefault(1));
            if (string.IsNullOrWhiteSpace(host)) return false;
            var port = defaultPort;
            if (int.TryParse(fields.ElementAtOrDefault(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedPort) && parsedPort is >= 1 and <= 65535) port = parsedPort;
            var username = Decode(fields.ElementAtOrDefault(3));
            if (username.Equals("<default>", StringComparison.OrdinalIgnoreCase)) username = string.Empty;
            session = new MobaXtermSession { Name = Decode(name), Folder = Decode(folder), Host = host, Port = port, Username = username, Protocol = protocol };
            return true;
        }

        private static string Decode(string value) => (value ?? string.Empty).Replace("__DIEZE__", "#").Replace("__PERCENT__", "%").Trim();

        private static string NormalizeFolder(string value)
        {
            var parts = (value ?? string.Empty).Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries).Select(Safe).Where(part => part.Length > 0);
            return string.Join(Path.DirectorySeparatorChar.ToString(), parts);
        }

        private static string UniquePath(string folder, string name)
        {
            var candidate = Path.Combine(folder, name + ".ini");
            for (var copy = 2; File.Exists(candidate); copy++) candidate = Path.Combine(folder, name + " (" + copy.ToString(CultureInfo.InvariantCulture) + ").ini");
            return candidate;
        }

        private static string Safe(string value)
        {
            value = string.IsNullOrWhiteSpace(value) ? "MobaXterm" : value.Trim();
            foreach (var character in Path.GetInvalidFileNameChars()) value = value.Replace(character, '_');
            return value.TrimEnd('.', ' ');
        }
    }
}
