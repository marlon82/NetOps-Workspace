using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace NetOps.Workspace.Services
{
    public sealed class AcliIniOption
    {
        public int LineIndex { get; set; }
        public string Key { get; set; }
        public string Value { get; set; }
        public bool IsEnabled { get; set; }
        public string Description { get; set; }

        public IReadOnlyList<string> AllowedValues
        {
            get
            {
                // ACLI uses *_flg consistently as a Boolean switch. Some other
                // settings document an additional mode 2 explicitly.
                if (HasDocumentedValue(2)) return new[] { "0", "1", "2" };
                if ((Key ?? string.Empty).IndexOf("_flg", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (HasDocumentedValue(0) && HasDocumentedValue(1)))
                    return new[] { "0", "1" };
                return Array.Empty<string>();
            }
        }

        public bool HasAllowedValues => AllowedValues.Count > 0;

        private bool HasDocumentedValue(int value)
        {
            var description = Description ?? string.Empty;
            return Regex.IsMatch(description, @"(?:^|[;,.\s(])" + value + @"\s*(?:=|:|\))", RegexOptions.IgnoreCase | RegexOptions.Multiline);
        }
    }

    public sealed class AcliIniDocument
    {
        internal List<string> Lines { get; set; }
        public List<AcliIniOption> Options { get; set; }
        public string SourcePath { get; set; }
        public int AddedOptionCount { get; set; }
    }

    public static class AcliIniService
    {
        private static readonly Regex OptionPattern = new Regex(@"^(?<disabled>#?)(?<key>[A-Za-z][A-Za-z0-9_]*(?::[^\s#]+)?)[ \t]+(?<value>.*?)[ \t]*$", RegexOptions.Compiled);
        public static string UserFilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".acli", "acli.ini");

        public static AcliIniDocument Load()
        {
            var path = EnsureUserFile();
            var lines = File.ReadAllLines(path, Encoding.Default).ToList();
            var added = MergeNewInstalledOptions(path, lines);
            if (added > 0) lines = File.ReadAllLines(path, Encoding.Default).ToList();
            var document = Parse(lines, path);
            document.AddedOptionCount = added;
            return document;
        }

        private static AcliIniDocument Parse(List<string> lines, string path)
        {
            var options = new List<AcliIniOption>();
            var comments = new List<string>();
            for (var index = 0; index < lines.Count; index++)
            {
                var line = lines[index]; var match = OptionPattern.Match(line);
                if (match.Success && IsOptionKey(match.Groups["key"].Value))
                {
                    options.Add(new AcliIniOption { LineIndex = index, Key = match.Groups["key"].Value, Value = match.Groups["value"].Value.Trim(), IsEnabled = match.Groups["disabled"].Value.Length == 0, Description = CleanDescription(comments) });
                    comments.Clear();
                }
                else if (line.TrimStart().StartsWith("#")) comments.Add(line.TrimStart().TrimStart('#').Trim());
                else if (string.IsNullOrWhiteSpace(line) && comments.Count > 0) comments.Add(string.Empty);
            }
            return new AcliIniDocument { Lines = lines, Options = options, SourcePath = path };
        }

        public static string Save(AcliIniDocument document)
        {
            foreach (var option in document.Options)
                document.Lines[option.LineIndex] = (option.IsEnabled ? "" : "#") + option.Key + "\t\t" + (option.Value ?? "");
            var backup = document.SourcePath + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak";
            File.Copy(document.SourcePath, backup, false);
            File.WriteAllLines(document.SourcePath, document.Lines, Encoding.Default);
            return backup;
        }

        public static void ApplyLoginTimeout(int seconds)
        {
            seconds = Math.Max(10, Math.Min(300, seconds));
            var document = Load();
            var option = document.Options.FirstOrDefault(item => item.Key.Equals("login_timeout_val", StringComparison.OrdinalIgnoreCase));
            if (option == null || option.IsEnabled && option.Value == seconds.ToString()) return;
            option.IsEnabled = true;
            option.Value = seconds.ToString();
            Save(document);
        }

        public static void ApplyIntegratedInteractiveSessionPolicy()
        {
            var document = Load();
            var changed = false;

            // Keep interactive device sessions alive frequently enough for devices
            // whose own SSH/Telnet idle timeout is shorter than ACLI's four-minute
            // default. Transparent mode deliberately remains untouched so a keepalive
            // never appears as an unexpected prompt in a raw terminal session.
            changed |= SetOption(document, "keepalive_timer_val", "1");
            changed |= SetOption(document, "transparent_keepalive_flg", "0");

            // ACLI also has a separate local session lifetime. A value of zero is its
            // documented way to disable that timer; the device connection and the user
            // remain the authority for ending an interactive Integrated Terminal tab.
            changed |= SetOption(document, "session_timeout_val", "0");

            if (changed) Save(document);
        }

        private static bool SetOption(AcliIniDocument document, string key, string value)
        {
            var option = document.Options.FirstOrDefault(item => item.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (option == null || option.IsEnabled && string.Equals(option.Value, value, StringComparison.Ordinal)) return false;
            option.IsEnabled = true;
            option.Value = value;
            return true;
        }

        private static string EnsureUserFile()
        {
            if (File.Exists(UserFilePath)) return UserFilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(UserFilePath));
            var source = FindInstalledFile();
            if (source == null) throw new FileNotFoundException(LocalizationService.Format("AcliIniTemplateMissing"));
            File.Copy(source, UserFilePath, false);
            return UserFilePath;
        }

        private static string FindInstalledFile()
        {
            var environmentPath = Environment.GetEnvironmentVariable("ACLI");
            var managedFolder = AcliInstallationService.FindFolder();
            var candidates = new[] { Path.Combine(managedFolder ?? "", "acli.ini"), environmentPath, Path.Combine(environmentPath ?? "", "acli.ini"), @"C:\Program Files\ACLI\acli.ini", @"C:\Program Files (x86)\ACLI\acli.ini", Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "acli.ini") };
            return candidates.FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path));
        }

        private static int MergeNewInstalledOptions(string userPath, List<string> userLines)
        {
            var installedPath = FindInstalledFile();
            if (installedPath == null || string.Equals(Path.GetFullPath(installedPath), Path.GetFullPath(userPath), StringComparison.OrdinalIgnoreCase)) return 0;
            var installedLines = File.ReadAllLines(installedPath, Encoding.Default).ToList();
            var installed = Parse(installedLines, installedPath);
            var existing = new HashSet<string>(Parse(userLines, userPath).Options.Select(option => option.Key), StringComparer.OrdinalIgnoreCase);
            var missing = installed.Options.Where(option => !existing.Contains(option.Key)).ToList();
            if (missing.Count == 0) return 0;
            File.Copy(userPath, userPath + ".before-options-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak", false);
            userLines.Add(string.Empty);
            userLines.Add("#############################################");
            userLines.Add("# Options added from installed ACLI template");
            userLines.Add("#############################################");
            foreach (var option in missing)
            {
                userLines.Add(string.Empty);
                if (!string.IsNullOrWhiteSpace(option.Description)) userLines.Add("# " + option.Description);
                userLines.Add(installedLines[option.LineIndex]);
            }
            File.WriteAllLines(userPath, userLines, Encoding.Default);
            return missing.Count;
        }

        private static bool IsOptionKey(string key) => key.Equals("Version", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(key, @"_(?:val|flg|str|chr|lst|lst2)(?::|$)", RegexOptions.IgnoreCase);
        private static string CleanDescription(IEnumerable<string> comments)
        {
            var relevant = comments
                .SkipWhile(string.IsNullOrWhiteSpace)
                .Reverse()
                .SkipWhile(string.IsNullOrWhiteSpace)
                .Reverse()
                .ToList();

            // Keep paragraph/list boundaries from the INI comments. This makes
            // longer descriptions readable in the editor tooltip.
            return string.Join(Environment.NewLine, relevant);
        }
    }
}
