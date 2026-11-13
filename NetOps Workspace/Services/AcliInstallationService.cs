using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ACLISessionManager.Wpf.Services
{
    public sealed class AcliComponentVersion
    {
        public string Component { get; set; }
        public string InstalledVersion { get; set; }
        public string AvailableVersion { get; set; }
        public string Status { get; set; }
        public bool IsCurrent { get; set; }
        internal string RelativeFolder { get; set; }
    }

    public sealed class AcliInstallationInfo
    {
        public bool IsInstalled { get; set; }
        public string Folder { get; set; }
        public string InstallerVersion { get; set; }
        public string LatestInstallerVersion { get; set; }
        public string LatestTag { get; set; }
        public string InstallerName { get; set; }
        public string InstallerUrl { get; set; }
        public long InstallerSize { get; set; }
        public List<AcliComponentVersion> Components { get; set; } = new List<AcliComponentVersion>();
    }

    public static class AcliInstallationService
    {
        private const string ReleasesApi = "https://api.github.com/repos/lgastevens/ACLI-terminal/releases/latest";
        private static readonly Regex VersionPattern = new Regex(@"(?:our\s+)?\$Version\s*=\s*[""']?(?<version>[0-9][0-9A-Za-z._-]*)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex DigestPattern = new Regex(@"^(?<file>\S.*?)\s{2,}(?<version>[0-9][0-9A-Za-z._-]*)\s*(?<folder>.*)$", RegexOptions.Compiled);

        public static string FindFolder()
        {
            var configured = Environment.GetEnvironmentVariable("ACLIDIR");
            var legacy = Environment.GetEnvironmentVariable("ACLI");
            var candidates = new[]
            {
                configured,
                Directory.Exists(legacy ?? "") ? legacy : Path.GetDirectoryName(legacy ?? ""),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ACLI"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "ACLI"),
                EmbeddedAcliRuntimeService.FindReadyFolder(),
                AppContext.BaseDirectory
            };
            return candidates.FirstOrDefault(IsValidFolder);
        }

        public static bool IsValidFolder(string folder) => !string.IsNullOrWhiteSpace(folder) &&
            File.Exists(Path.Combine(folder, "acli.pl")) && File.Exists(Path.Combine(folder, "Perl", "bin", "perl.exe"));

        public static void SelectFolder(string folder)
        {
            if (!IsValidFolder(folder)) throw new InvalidDataException("The selected folder does not contain a complete ACLI Terminal installation.");
            Environment.SetEnvironmentVariable("ACLIDIR", folder, EnvironmentVariableTarget.User);
            Environment.SetEnvironmentVariable("ACLIDIR", folder, EnvironmentVariableTarget.Process);
        }

        public static async Task<AcliInstallationInfo> InspectAsync(bool includeOnline)
        {
            var info = new AcliInstallationInfo { Folder = FindFolder() };
            info.IsInstalled = IsValidFolder(info.Folder);
            if (info.IsInstalled) info.InstallerVersion = ReadVersion(Path.Combine(info.Folder, "README.txt"));

            List<AcliComponentVersion> available = null;
            if (includeOnline)
            {
                var release = await GetLatestReleaseAsync().ConfigureAwait(false);
                info.LatestTag = (string)release["tag_name"] ?? "";
                info.LatestInstallerVersion = info.LatestTag.TrimStart('v', 'V');
                var assets = (release["assets"] as JArray)?.OfType<JObject>().ToList() ?? new List<JObject>();
                var installer = assets.FirstOrDefault(asset => Regex.IsMatch((string)asset["name"] ?? "", @"^ACLI-Install.*\.exe$", RegexOptions.IgnoreCase));
                var digest = assets.FirstOrDefault(asset => ((string)asset["name"] ?? "").StartsWith("update.digest.", StringComparison.OrdinalIgnoreCase));
                info.InstallerName = (string)installer?["name"] ?? "";
                info.InstallerUrl = (string)installer?["browser_download_url"] ?? "";
                info.InstallerSize = (long?)installer?["size"] ?? 0;
                if (digest != null)
                {
                    using var client = CreateClient(TimeSpan.FromSeconds(30));
                    available = ParseDigest(await client.GetStringAsync((string)digest["browser_download_url"]).ConfigureAwait(false));
                }
            }

            var definitions = available ?? DefaultComponents();
            foreach (var component in definitions)
            {
                var path = info.IsInstalled ? Path.Combine(info.Folder, component.RelativeFolder ?? "", component.Component) : null;
                component.InstalledVersion = path != null ? ReadVersion(path) : "";
                var comparison=CompareComponentVersions(component.InstalledVersion,component.AvailableVersion);
                component.Status = !info.IsInstalled || string.IsNullOrWhiteSpace(component.InstalledVersion) ? "Missing" :
                    string.IsNullOrWhiteSpace(component.AvailableVersion) ? "Installed" :
                    comparison>=0 ? "Current" : "Update available";
                component.IsCurrent = component.Status == "Current";
                info.Components.Add(component);
            }
            return info;
        }

        public static async Task<string> DownloadInstallerAsync(IProgress<string> progress)
        {
            var info = await InspectAsync(true).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(info.InstallerUrl)) throw new InvalidOperationException("The latest ACLI release does not contain a Windows installer.");
            var folder = Path.Combine(Path.GetTempPath(), "ACLI-Session-Manager", "ACLI-Terminal", info.LatestTag);
            Directory.CreateDirectory(folder);
            var target = Path.Combine(folder, info.InstallerName);
            var partial = target + ".download";
            if (File.Exists(partial)) File.Delete(partial);
            using (var client = CreateClient(TimeSpan.FromMinutes(15)))
            using (var response = await client.GetAsync(info.InstallerUrl, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? info.InstallerSize;
                using var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                using var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                var buffer = new byte[81920]; long received = 0; int read;
                while ((read = await input.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer, 0, read).ConfigureAwait(false); received += read;
                    if (total > 0) progress?.Report("Downloading ACLI Terminal: " + (received * 100 / total) + "%");
                }
            }
            var file = new FileInfo(partial);
            if (!file.Exists || file.Length < 1024 * 1024 || (info.InstallerSize > 0 && file.Length != info.InstallerSize)) throw new InvalidDataException("The downloaded ACLI installer failed size verification.");
            using (var stream = File.OpenRead(partial)) if (stream.ReadByte() != 'M' || stream.ReadByte() != 'Z') throw new InvalidDataException("The downloaded ACLI installer is not a valid Windows executable.");
            if (File.Exists(target)) File.Delete(target);
            File.Move(partial, target);
            return target;
        }

        public static async Task RunInstallerAsync(string installer)
        {
            var currentExe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(currentExe)) throw new FileNotFoundException("The running ACLI Session Manager executable could not be located.");
            var arguments = "--install-acli-helper " + Quote(installer) + " " + Quote(currentExe);
            var process = Process.Start(new ProcessStartInfo(currentExe) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Path.GetDirectoryName(currentExe), Arguments = arguments });
            if (process == null) throw new InvalidOperationException("The elevated ACLI installation helper could not be started.");
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) throw new InvalidOperationException("The ACLI installer or Session Manager protection step failed. Exit code: " + process.ExitCode + ".");
            if (!IsValidFolder(FindFolder())) throw new InvalidOperationException("ACLI Terminal was not detected after the installer closed.");
        }

        public static async Task RunElevatedInstallerHelperAsync(string installer, string sessionManagerExe)
        {
            if (!File.Exists(installer)) throw new FileNotFoundException("The downloaded ACLI installer was not found.", installer);
            if (!File.Exists(sessionManagerExe)) throw new FileNotFoundException("The current ACLI Session Manager executable was not found.", sessionManagerExe);
            var backupFolder = Path.Combine(Path.GetTempPath(), "ACLI-Session-Manager", "ACLI-Protected-Install-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(backupFolder);
            var protectedExe = Path.Combine(backupFolder, "ACLI Session Manager.exe");
            File.Copy(sessionManagerExe, protectedExe, true);
            var installerProcess = Process.Start(new ProcessStartInfo(installer) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(installer) });
            if (installerProcess == null) throw new InvalidOperationException("The ACLI installer could not be started.");
            await installerProcess.WaitForExitAsync();
            if (installerProcess.ExitCode != 0) throw new InvalidOperationException("The ACLI installer returned exit code " + installerProcess.ExitCode + ".");

            var folder = FindFolder();
            if (!IsValidFolder(folder)) throw new InvalidOperationException("ACLI Terminal was not detected after installation.");
            var installedSessionManager = Path.Combine(folder, "ACLI Session Manager.exe");
            Exception lastError = null;
            for (var attempt = 0; attempt < 30; attempt++)
            {
                try
                {
                    File.Copy(protectedExe, installedSessionManager, true);
                    var source = new FileInfo(protectedExe); var target = new FileInfo(installedSessionManager);
                    if (!target.Exists || target.Length != source.Length) throw new IOException("The protected Session Manager executable failed verification.");
                    return;
                }
                catch (Exception ex) { lastError = ex; await Task.Delay(500).ConfigureAwait(false); }
            }
            throw new IOException("The current ACLI Session Manager could not be restored after ACLI installation.", lastError);
        }

        public static async Task RunComponentUpdateAsync()
        {
            var folder = FindFolder();
            var updater = string.IsNullOrWhiteSpace(folder) ? null : Path.Combine(folder, "UPDATE.BAT");
            if (!File.Exists(updater)) throw new FileNotFoundException("UPDATE.BAT was not found in the ACLI installation.", updater);
            var process = Process.Start(new ProcessStartInfo(updater) { UseShellExecute = true, Verb = "runas", WorkingDirectory = folder, WindowStyle = ProcessWindowStyle.Normal });
            if (process == null) throw new InvalidOperationException("The ACLI component updater could not be started.");
            await process.WaitForExitAsync();
        }

        private static async Task<JObject> GetLatestReleaseAsync()
        {
            using var client = CreateClient(TimeSpan.FromSeconds(20));
            return JObject.Parse(await client.GetStringAsync(ReleasesApi).ConfigureAwait(false));
        }

        private static HttpClient CreateClient(TimeSpan timeout)
        {
            var client = new HttpClient { Timeout = timeout };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ACLI-Session-Manager/3.1.3");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        private static string Quote(string value) => "\"" + (value ?? "").Replace("\"", "\\\"") + "\"";

        private static List<AcliComponentVersion> ParseDigest(string digest)
        {
            var result = new List<AcliComponentVersion>();
            foreach (var line in Regex.Split(digest ?? "", "\\r?\\n"))
            {
                var match = DigestPattern.Match(line.TrimEnd());
                if (!match.Success) continue;
                var name = match.Groups["file"].Value.Trim();
                if (name.Equals("ACLI-Install605.exe", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Strawberry Perl", StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(new AcliComponentVersion { Component = name, AvailableVersion = match.Groups["version"].Value.Trim(), RelativeFolder = match.Groups["folder"].Value.Trim() });
            }
            return result;
        }

        private static List<AcliComponentVersion> DefaultComponents() => new[] { "README.txt", "acli.pl", "acli.alias", "acli.sed", "update.pl", "ConsoleZ" }
            .Select(name => new AcliComponentVersion { Component = name }).ToList();

        private static string ReadVersion(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return "";
            try
            {
                if (string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase)) return FileVersionInfo.GetVersionInfo(path).FileVersion ?? "";
                foreach (var line in File.ReadLines(path).Take(160))
                {
                    var match = VersionPattern.Match(line);
                    if (match.Success) return match.Groups["version"].Value;
                }
            }
            catch { }
            return "";
        }

        private static int CompareComponentVersions(string installed,string available)
        {
            if(string.Equals(installed,available,StringComparison.OrdinalIgnoreCase))return 0;
            var installedParts=Regex.Matches(installed??"",@"\d+").Cast<Match>().Select(match=>long.TryParse(match.Value,out var value)?value:0).ToArray();
            var availableParts=Regex.Matches(available??"",@"\d+").Cast<Match>().Select(match=>long.TryParse(match.Value,out var value)?value:0).ToArray();
            if(installedParts.Length==0||availableParts.Length==0)return -1;
            for(var index=0;index<Math.Max(installedParts.Length,availableParts.Length);index++)
            {
                var left=index<installedParts.Length?installedParts[index]:0;var right=index<availableParts.Length?availableParts[index]:0;
                if(left!=right)return left.CompareTo(right);
            }
            return string.Compare(installed,available,StringComparison.OrdinalIgnoreCase);
        }
    }
}
