using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace ACLISessionManager.Wpf.Services
{
    public enum UpdatePackageVariant
    {
        SelfContained,
        FrameworkDependent
    }

    public sealed class UpdateInfo
    {
        public Version CurrentVersion { get; set; }
        public Version LatestVersion { get; set; }
        public string Tag { get; set; }
        public string ReleaseUrl { get; set; }
        public string ReleaseNotes { get; set; }
        public string AssetName { get; set; }
        public string AssetDownloadUrl { get; set; }
        public long AssetSize { get; set; }
        public string AssetDigest { get; set; }
        public string TargetExecutableName { get; set; } = "NetOps Workspace.exe";
        public string LegacyExecutableName { get; set; } = "ACLI Session Manager.exe";
        public UpdatePackageVariant PackageVariant { get; set; }
        public bool IsUpdateAvailable => LatestVersion > CurrentVersion;
    }

    public static class UpdateService
    {
        private const string LatestReleaseApi = "https://api.github.com/repos/marlon82/NetOps-Workspace/releases/latest";
        private const string ReleasesApi = "https://api.github.com/repos/marlon82/NetOps-Workspace/releases?per_page=30";
        private const string ManifestName = "NetOpsWorkspace.update";

        public static UpdatePackageVariant CurrentPackageVariant
        {
            get
            {
                var value = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
                    .FirstOrDefault(attribute => string.Equals(attribute.Key, "DistributionFlavor", StringComparison.OrdinalIgnoreCase))?.Value;
                return string.Equals(value, "FrameworkDependent", StringComparison.OrdinalIgnoreCase)
                    ? UpdatePackageVariant.FrameworkDependent
                    : UpdatePackageVariant.SelfContained;
            }
        }

        public static string PackageVariantDisplayName(UpdatePackageVariant variant) => variant == UpdatePackageVariant.FrameworkDependent
            ? "Framework-dependent (.NET 10 Desktop Runtime required)"
            : "Self-contained (.NET runtime included)";

        public static async Task<UpdateInfo> CheckAsync(string channel = "Stable", string packagePreference = "Current")
        {
            using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) })
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("NetOps-Workspace/3.2");
                client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                JObject release;
                if (string.Equals(channel, "Beta", StringComparison.OrdinalIgnoreCase))
                {
                    var releases = JArray.Parse(await client.GetStringAsync(ReleasesApi));
                    release = releases.OfType<JObject>()
                        .Where(item => !(bool?)item["draft"] ?? true)
                        .Select(item => new { Release = item, Version = ParseVersion((string)item["tag_name"]) })
                        .Where(item => item.Version != null)
                        .OrderByDescending(item => item.Version)
                        .ThenByDescending(item => (DateTime?)item.Release["published_at"] ?? DateTime.MinValue)
                        .Select(item => item.Release)
                        .FirstOrDefault();
                    if (release == null) throw new InvalidOperationException("GitHub does not contain a published Stable or Beta release.");
                }
                else release = JObject.Parse(await client.GetStringAsync(LatestReleaseApi));
                var tag = (string)release["tag_name"] ?? "";
                var assets = release["assets"] as JArray ?? new JArray();
                var manifestAsset=assets.OfType<JObject>().FirstOrDefault(value=>string.Equals((string)value["name"],ManifestName,StringComparison.OrdinalIgnoreCase));
                JObject manifest=null;
                if(manifestAsset!=null)
                {
                    var manifestText=await client.GetStringAsync((string)manifestAsset["browser_download_url"]);
                    manifest=JObject.Parse(manifestText);
                }
                var latest = ParseVersion((string)manifest?["version"]??tag);
                if (latest == null) throw new InvalidOperationException("The latest GitHub release has no recognizable version tag: " + tag);
                var requestedVariant = ResolvePackageVariant(packagePreference);
                var packages = manifest?["packages"] as JObject;
                var executable = packages?[requestedVariant == UpdatePackageVariant.FrameworkDependent ? "frameworkDependent" : "selfContained"] as JObject;
                if (packages != null && executable == null)
                    throw new InvalidDataException("The update manifest does not contain the requested package variant: " + PackageVariantDisplayName(requestedVariant));
                // Schema 1 compatibility: existing releases expose one generic executable.
                executable ??= manifest?["executable"] as JObject;
                var desiredName=Path.GetFileName((string)executable?["name"]??(string)manifest?["targetExecutable"]??"NetOps Workspace.exe");
                var defaultAssetName = requestedVariant == UpdatePackageVariant.FrameworkDependent
                    ? "NetOps.Workspace-win-x64-frameworkdependent.exe"
                    : "NetOps.Workspace-win-x64-selfcontained.exe";
                var assetName=Path.GetFileName((string)executable?["assetName"]??(packages == null?desiredName:defaultAssetName));
                var asset = assets.OfType<JObject>().FirstOrDefault(value=>string.Equals((string)value["name"],assetName,StringComparison.OrdinalIgnoreCase))??assets.OfType<JObject>()
                    .Where(value => ((string)value["name"] ?? "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(value => ((string)value["name"] ?? "").IndexOf(requestedVariant == UpdatePackageVariant.FrameworkDependent ? "frameworkdependent" : "selfcontained", StringComparison.OrdinalIgnoreCase) >= 0)
                    .ThenByDescending(value => string.Equals((string)value["name"], "NetOps Workspace.exe", StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(value => string.Equals((string)value["name"], "ACLI Session Manager.exe", StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
                var update = new UpdateInfo
                {
                    CurrentVersion = Normalize(Assembly.GetExecutingAssembly().GetName().Version),
                    LatestVersion = latest,
                    Tag = tag,
                    ReleaseUrl = (string)release["html_url"] ?? "https://github.com/marlon82/NetOps-Workspace/releases/latest",
                    ReleaseNotes = (string)manifest?["releaseNotes"]??(string)release["body"] ?? "",
                    AssetName = assetName,
                    AssetDownloadUrl = (string)executable?["downloadUrl"]??(string)asset?["browser_download_url"] ?? "",
                    AssetSize = (long?)executable?["size"]??(long?)asset?["size"] ?? 0,
                    AssetDigest = !string.IsNullOrWhiteSpace((string)executable?["sha256"])?"sha256:"+(string)executable["sha256"]:(string)asset?["digest"] ?? "",
                    TargetExecutableName = desiredName,
                    LegacyExecutableName = Path.GetFileName((string)manifest?["legacyExecutable"]??"ACLI Session Manager.exe"),
                    PackageVariant = requestedVariant
                };
                RequireSha256(update);
                return update;
            }
        }

        private static UpdatePackageVariant ResolvePackageVariant(string preference)
        {
            if (string.Equals(preference, "SelfContained", StringComparison.OrdinalIgnoreCase)) return UpdatePackageVariant.SelfContained;
            if (string.Equals(preference, "FrameworkDependent", StringComparison.OrdinalIgnoreCase)) return UpdatePackageVariant.FrameworkDependent;
            return CurrentPackageVariant;
        }

        public static async Task<string> DownloadAsync(UpdateInfo update, IProgress<string> progress)
        {
            if (update == null || string.IsNullOrWhiteSpace(update.AssetDownloadUrl)) throw new InvalidOperationException(LocalizationService.Format("UpdateAssetMissing"));
            if (update.PackageVariant == UpdatePackageVariant.FrameworkDependent && !HasRequiredDesktopRuntime())
                throw new InvalidOperationException(LocalizationService.Text("The smaller update requires the .NET 10 Desktop Runtime. Install it first or select the self-contained update package in Settings."));
            var folder = Path.Combine(Path.GetTempPath(), "NetOps-Workspace", "Update-" + update.LatestVersion);
            Directory.CreateDirectory(folder);
            var target = Path.Combine(folder,Path.GetFileName(string.IsNullOrWhiteSpace(update.TargetExecutableName)?"NetOps Workspace.exe":update.TargetExecutableName));
            var partial = target + ".download";
            if (File.Exists(partial)) File.Delete(partial);
            progress?.Report(LocalizationService.Format("UpdateDownloading", update.AssetName));
            using (var client = new HttpClient { Timeout = TimeSpan.FromMinutes(15) })
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("NetOps-Workspace/" + update.CurrentVersion);
                using (var response = await client.GetAsync(update.AssetDownloadUrl, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    var total = response.Content.Headers.ContentLength ?? update.AssetSize;
                    using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                    {
                        var buffer = new byte[81920]; long received = 0; int read;
                        while ((read = await input.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
                        {
                            await output.WriteAsync(buffer, 0, read).ConfigureAwait(false); received += read;
                            if (total > 0) progress?.Report(LocalizationService.Format("UpdateDownloadProgress", received * 100 / total));
                        }
                    }
                }
            }
            ValidateDownload(partial, update);
            if (File.Exists(target)) File.Delete(target);
            File.Move(partial, target);
            progress?.Report(LocalizationService.Format("UpdatePreparingInstall"));
            return target;
        }

        private static void ValidateDownload(string file, UpdateInfo update)
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length < 1024 * 1024 || (update.AssetSize > 0 && info.Length != update.AssetSize)) throw new InvalidDataException(LocalizationService.Format("UpdateInvalidFile"));
            using (var stream = File.OpenRead(file)) if (stream.ReadByte() != 'M' || stream.ReadByte() != 'Z') throw new InvalidDataException(LocalizationService.Format("UpdateInvalidFile"));
            var expected = RequireSha256(update);
            using var sha = SHA256.Create(); using var hashStream = File.OpenRead(file);
            var actual = Convert.ToHexString(sha.ComputeHash(hashStream));
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) throw new CryptographicException(LocalizationService.Format("UpdateChecksumFailed"));
        }

        private static string RequireSha256(UpdateInfo update)
        {
            var digest = update?.AssetDigest?.Trim() ?? "";
            if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                throw new CryptographicException("The update release does not provide a SHA-256 checksum. The update was blocked.");
            var value = digest.Substring(7).Trim();
            if (value.Length != 64 || value.Any(character => !Uri.IsHexDigit(character)))
                throw new CryptographicException("The update release contains an invalid SHA-256 checksum. The update was blocked.");
            return value;
        }

        public static void StartReplacement(string downloadedFile,UpdateInfo update)
        {
            var currentExe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(currentExe)) throw new FileNotFoundException(LocalizationService.Format("UpdateCurrentExeMissing"));
            var targetName=Path.GetFileName(string.IsNullOrWhiteSpace(update?.TargetExecutableName)?"NetOps Workspace.exe":update.TargetExecutableName);var targetExe=Path.Combine(Path.GetDirectoryName(currentExe),targetName);var legacyExe=string.Equals(currentExe,targetExe,StringComparison.OrdinalIgnoreCase)?"":currentExe;
            AppendUpdateLog("Starting update helper. Download="+downloadedFile+", Target="+targetExe+", Legacy="+legacyExe+", PID="+Environment.ProcessId);
            // Use an explicit command line here. ArgumentList is not passed reliably by
            // ShellExecute on every supported Windows/UAC combination.
            var arguments="--apply-update "+Quote(Environment.ProcessId.ToString())+" "+Quote(targetExe)+" "+Quote(legacyExe);
            var start = new ProcessStartInfo(downloadedFile) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(downloadedFile),Arguments=arguments };
            if (!CanWrite(Path.GetDirectoryName(targetExe))) start.Verb = "runas";
            if (Process.Start(start) == null) throw new InvalidOperationException(LocalizationService.Format("UpdateHelperStartFailed"));
        }

        private static string Quote(string value)=>"\""+(value??"").Replace("\"","\\\"")+"\"";
        private static void AppendUpdateLog(string message)
        {
            try{var folder=NetOpsDataPath.Root;Directory.CreateDirectory(folder);File.AppendAllText(Path.Combine(folder,"update.log"),DateTime.Now.ToString("O")+" "+message+Environment.NewLine);}catch{}
        }

        private static bool CanWrite(string folder)
        {
            try { var probe = Path.Combine(folder, ".acli-update-" + Guid.NewGuid().ToString("N") + ".tmp"); using (File.Create(probe)) { } File.Delete(probe); return true; } catch { return false; }
        }

        private static bool HasRequiredDesktopRuntime()
        {
            try
            {
                var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "shared", "Microsoft.WindowsDesktop.App");
                return Directory.Exists(root) && Directory.EnumerateDirectories(root)
                    .Select(Path.GetFileName)
                    .Select(value => Version.TryParse(value, out var version) ? version : null)
                    .Any(version => version != null && version.Major >= 10);
            }
            catch { return false; }
        }

        private static Version ParseVersion(string tag)
        {
            var clean = (tag ?? "").Trim().TrimStart('v', 'V');
            var suffix = clean.IndexOfAny(new[] { '-', '+' });
            if (suffix >= 0) clean = clean.Substring(0, suffix);
            var parts = clean.Split('.');
            if (parts.Length == 0 || parts.Any(part => !int.TryParse(part, out _))) return null;
            var numbers = parts.Select(int.Parse).Concat(new[] { 0, 0, 0, 0 }).Take(4).ToArray();
            return new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        }

        private static Version Normalize(Version version) => new Version(version.Major, Math.Max(0, version.Minor), Math.Max(0, version.Build), Math.Max(0, version.Revision));
    }
}
