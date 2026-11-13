using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ACLISessionManager.Wpf.Services
{
    internal enum RelayInstallerPlatform
    {
        LinuxX64,
        WindowsX64,
    }

    internal sealed class RelayInstallerRelease
    {
        public string FileName { get; init; }
        public string DownloadUrl { get; init; }
        public string Sha256 { get; init; }
        public Version Version { get; init; }
    }

    internal static class RelayInstallerDownloadService
    {
        private const string ReleasesUrl = "https://api.github.com/repos/marlon82/NetOps-Workspace/releases?per_page=30";
        private const long MaximumBytes = 256L * 1024 * 1024;
        private static readonly Regex LinuxFileNamePattern = new(@"\ANetOpsRelay-(?<version>\d+\.\d+\.\d+)-linux-x64\.run\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex WindowsFileNamePattern = new(@"\ANetOpsRelay-(?<version>\d+\.\d+\.\d+)-windows-x64-setup\.exe\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static async Task<RelayInstallerRelease> FindLatestAsync(CancellationToken token, RelayInstallerPlatform platform = RelayInstallerPlatform.LinuxX64)
        {
            using var client = CreateClient();
            using var response = await client.GetAsync(ReleasesUrl, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            using var stream = await response.Content.ReadAsStreamAsync(token);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token);
            return SelectLatest(document.RootElement, platform) ?? throw new InvalidOperationException(LocalizationService.Text(
                platform == RelayInstallerPlatform.WindowsX64
                    ? "No Windows x64 Relay installer was found in the published GitHub releases."
                    : "No Linux x64 Relay installer was found in the published GitHub releases."));
        }

        internal static RelayInstallerRelease SelectLatest(JsonElement releases, RelayInstallerPlatform platform = RelayInstallerPlatform.LinuxX64)
        {
            if (releases.ValueKind != JsonValueKind.Array) return null;
            var fileNamePattern = platform == RelayInstallerPlatform.WindowsX64 ? WindowsFileNamePattern : LinuxFileNamePattern;
            RelayInstallerRelease latest = null;
            foreach (var release in releases.EnumerateArray())
            {
                if (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
                if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) continue;
                foreach (var asset in assets.EnumerateArray())
                {
                    var fileName = asset.TryGetProperty("name", out var name) ? name.GetString() : null;
                    var match = fileNamePattern.Match(fileName ?? string.Empty);
                    if (!match.Success || !Version.TryParse(match.Groups["version"].Value, out var version)) continue;
                    var url = asset.TryGetProperty("browser_download_url", out var download) ? download.GetString() : null;
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)) continue;
                    var digest = asset.TryGetProperty("digest", out var hash) ? hash.GetString() : null;
                    if (digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true) digest = digest[7..];
                    if (digest == null || digest.Length != 64 || !digest.All(Uri.IsHexDigit)) continue;
                    if (latest == null || version > latest.Version) latest = new RelayInstallerRelease { FileName = fileName, DownloadUrl = url, Sha256 = digest, Version = version };
                }
            }
            return latest;
        }

        public static async Task DownloadAsync(RelayInstallerRelease release, string destination, CancellationToken token, IProgress<int> progress = null)
        {
            ArgumentNullException.ThrowIfNull(release);
            var fullPath = Path.GetFullPath(destination);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            var partial = fullPath + ".download";
            try
            {
                using var client = CreateClient();
                using var response = await client.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > MaximumBytes) throw new IOException(LocalizationService.Text("The Relay installer exceeds the permitted download size."));
                await using var source = await response.Content.ReadAsStreamAsync(token);
                await using var target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[81920]; long total = 0; int read;
                var expectedLength = response.Content.Headers.ContentLength.GetValueOrDefault();
                while ((read = await source.ReadAsync(buffer, token)) > 0)
                {
                    total += read;
                    if (total > MaximumBytes) throw new IOException(LocalizationService.Text("The Relay installer exceeds the permitted download size."));
                    sha.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), token);
                    if (expectedLength > 0) progress?.Report((int)Math.Min(100, total * 100L / expectedLength));
                }
                await target.FlushAsync(token);
                var actual = Convert.ToHexString(sha.GetHashAndReset());
                if (!actual.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase)) throw new IOException(LocalizationService.Text("The downloaded Relay installer failed SHA-256 verification."));
                progress?.Report(100);
                target.Close(); File.Move(partial, fullPath, true);
            }
            finally { if (File.Exists(partial)) File.Delete(partial); }
        }

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("NetOps-Workspace");
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            return client;
        }
    }
}
