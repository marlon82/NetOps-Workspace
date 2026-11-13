using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ACLISessionManager.Wpf.Services
{
    public sealed class GitHubReportRequest
    {
        public string Kind { get; set; } = "Bug";
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string Steps { get; set; } = "";
        public string Expected { get; set; } = "";
        public bool IncludeSystemInformation { get; set; } = true;
        public bool IncludeApplicationLogs { get; set; }
        public IReadOnlyList<string> Attachments { get; set; } = Array.Empty<string>();
    }

    public sealed class GitHubReportResult
    {
        public string Url { get; set; } = "";
        public string DraftFile { get; set; } = "";
        public IReadOnlyList<string> FilesRequiringBrowserUpload { get; set; } = Array.Empty<string>();
    }

    public static class GitHubReportService
    {
        public const string RepositoryUrl = "https://github.com/marlon82/NetOps-Workspace";
        private const int MaximumPrefilledBodyLength = 12000;

        public static async Task<GitHubReportResult> SubmitAsync(GitHubReportRequest request, IProgress<string> progress = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.Title)) throw new InvalidOperationException("A title is required.");
            if (string.IsNullOrWhiteSpace(request.Description)) throw new InvalidOperationException("A description is required.");

            var attachments = request.Attachments.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var inlineFiles = attachments.Where(IsTextFile).ToList();
            var browserFiles = attachments.Where(path => !IsTextFile(path)).ToList();
            var body = BuildBody(request, inlineFiles);
            if (browserFiles.Count > 0)
                body += Environment.NewLine + "## Additional attachments" + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, browserFiles.Select(path => "- `" + Path.GetFileName(path) + "`")) + Environment.NewLine;
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report("Opening GitHub sign-in...");
            string draftFile = "";
            var prefilledBody = body;
            if (body.Length > MaximumPrefilledBodyLength)
            {
                var folder = Path.Combine(Path.GetTempPath(), "NetOps Workspace", "Issue drafts");
                Directory.CreateDirectory(folder);
                draftFile = Path.Combine(folder, "NetOps-issue-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".md");
                File.WriteAllText(draftFile, body, new UTF8Encoding(false));
                prefilledBody = body.Substring(0, MaximumPrefilledBodyLength)
                    + Environment.NewLine + Environment.NewLine
                    + "---" + Environment.NewLine
                    + "The complete report was saved locally as `" + Path.GetFileName(draftFile) + "`. Attach that file before submitting if the omitted details are required.";
                browserFiles.Add(draftFile);
            }
            var url = RepositoryUrl + "/issues/new?title=" + Uri.EscapeDataString(PrefixTitle(request))
                + "&body=" + Uri.EscapeDataString(prefilledBody);
            return await Task.FromResult(new GitHubReportResult
            {
                Url = url,
                DraftFile = draftFile,
                FilesRequiringBrowserUpload = browserFiles
            });
        }

        private static string BuildBody(GitHubReportRequest request, List<string> inlineFiles)
        {
            var builder = new StringBuilder();
            builder.AppendLine("## Description").AppendLine().AppendLine(request.Description.Trim()).AppendLine();
            if (!string.IsNullOrWhiteSpace(request.Steps)) builder.AppendLine("## Steps to reproduce").AppendLine().AppendLine(request.Steps.Trim()).AppendLine();
            if (!string.IsNullOrWhiteSpace(request.Expected)) builder.AppendLine("## Expected behavior").AppendLine().AppendLine(request.Expected.Trim()).AppendLine();
            if (request.IncludeSystemInformation)
            {
                var settings = AppSettings.Load();
                builder.AppendLine("## Environment").AppendLine()
                    .AppendLine("- NetOps Workspace: " + CurrentVersion())
                    .AppendLine("- Windows: " + Environment.OSVersion.VersionString)
                    .AppendLine("- .NET: " + Environment.Version)
                    .AppendLine("- UI language: " + settings.Language)
                    .AppendLine("- Theme: " + (settings.DarkMode ? "Dark" : "Light") + " / " + settings.AccentColor)
                    .AppendLine();
            }
            if (request.IncludeApplicationLogs)
            {
                foreach (var log in FindLogFiles()) AppendTextFile(builder, log, 60 * 1024, "Diagnostic log");
            }
            var remaining = 350 * 1024;
            foreach (var file in inlineFiles)
            {
                if (remaining <= 0) { builder.AppendLine("- Attachment omitted because the report size limit was reached: `" + Path.GetFileName(file) + "`"); continue; }
                var used = AppendTextFile(builder, file, Math.Min(remaining, 100 * 1024), "Attached file");
                remaining -= used;
            }
            builder.AppendLine().AppendLine("---").AppendLine("Submitted from NetOps Workspace.");
            return builder.ToString();
        }

        private static int AppendTextFile(StringBuilder builder, string path, int maximumBytes, string heading)
        {
            try
            {
                if (!IsTextFile(path)) { builder.AppendLine("- Binary attachment requires browser upload: `" + Path.GetFileName(path) + "`"); return 0; }
                var bytes = File.ReadAllBytes(path); var truncated = bytes.Length > maximumBytes;
                var start = Math.Max(0, bytes.Length - maximumBytes); var text = Encoding.UTF8.GetString(bytes, start, bytes.Length - start).Replace("```", "` ` `");
                builder.AppendLine().AppendLine("<details><summary>" + heading + ": " + EscapeHtml(Path.GetFileName(path)) + (truncated ? " (tail, truncated)" : "") + "</summary>").AppendLine()
                    .AppendLine("```text").AppendLine(text).AppendLine("```").AppendLine("</details>");
                return Math.Min(bytes.Length, maximumBytes);
            }
            catch (Exception exception) { builder.AppendLine("- Could not read attachment `" + Path.GetFileName(path) + "`: " + exception.Message); return 0; }
        }

        private static IEnumerable<string> FindLogFiles()
        {
            var settings = AppSettings.Load();
            var data = NetOpsDataPath.Resolve(settings);
            return new[]
            {
                Path.Combine(data, "log.txt"), Path.Combine(data, "topology-discovery.log"),
                Path.Combine(data, "update.log"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetOps Workspace", "startup.log")
            }.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
        }

        private static bool IsTextFile(string path) => new[] { ".txt", ".log", ".json", ".xml", ".csv", ".tsv", ".md", ".ini", ".yaml", ".yml" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
        private static string PrefixTitle(GitHubReportRequest request) => "[" + (string.Equals(request.Kind, "Feature", StringComparison.OrdinalIgnoreCase) ? "Feature" : "Bug") + "] " + request.Title.Trim();
        private static string EscapeHtml(string value) => value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        private static string CurrentVersion() => Assembly.GetEntryAssembly()?.GetName().Version?.ToString(4) ?? "unknown";
    }
}
