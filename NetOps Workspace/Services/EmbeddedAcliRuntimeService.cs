using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace ACLISessionManager.Wpf.Services
{
    internal static class EmbeddedAcliRuntimeService
    {
        private const string ResourceName = "NetOpsWorkspace.AcliRuntime.zip";
        private const string RuntimeVersion = "6.05";
        private static readonly SemaphoreSlim ExtractionLock = new SemaphoreSlim(1, 1);

        private static string RuntimeBaseFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetOps Workspace", "Runtime", "ACLI");
        private static string VersionFolder => Path.Combine(RuntimeBaseFolder, RuntimeVersion);
        internal static string RuntimeFolder => Path.Combine(VersionFolder, "ACLI");

        internal static bool HasEmbeddedRuntime
        {
            get
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
                return stream != null;
            }
        }

        internal static string FindReadyFolder() => AcliInstallationService.IsValidFolder(RuntimeFolder) ? RuntimeFolder : null;

        internal static async Task<string> EnsureReadyAsync(IProgress<string> progress = null)
        {
            var ready = FindReadyFolder();
            if (!string.IsNullOrWhiteSpace(ready)) return ready;
            if (!HasEmbeddedRuntime) return null;
            await ExtractionLock.WaitAsync().ConfigureAwait(false);
            try
            {
                ready = FindReadyFolder();
                if (!string.IsNullOrWhiteSpace(ready)) return ready;
                return await Task.Run(() => Extract(progress)).ConfigureAwait(false);
            }
            finally { ExtractionLock.Release(); }
        }

        private static string Extract(IProgress<string> progress)
        {
            Directory.CreateDirectory(RuntimeBaseFolder);
            var temporaryFolder = Path.Combine(RuntimeBaseFolder, ".extract-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporaryFolder);
            try
            {
                progress?.Report("Preparing the integrated ACLI runtime…");
                using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
                    ?? throw new InvalidOperationException("The integrated ACLI runtime is not available.");
                using var archive = new ZipArchive(resource, ZipArchiveMode.Read, false);
                var root = Path.GetFullPath(temporaryFolder + Path.DirectorySeparatorChar);
                var completed = 0;
                foreach (var entry in archive.Entries)
                {
                    var destination = Path.GetFullPath(Path.Combine(temporaryFolder, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                    if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The ACLI runtime archive contains an invalid path.");
                    if (string.IsNullOrEmpty(entry.Name)) { Directory.CreateDirectory(destination); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    using var input = entry.Open();
                    using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    input.CopyTo(output);
                    completed++;
                    if (completed % 100 == 0)
                        progress?.Report("Preparing the integrated ACLI runtime… " + Math.Min(99, completed * 100 / Math.Max(1, archive.Entries.Count)) + "%");
                }

                var extractedRuntime = Path.Combine(temporaryFolder, "ACLI");
                if (!AcliInstallationService.IsValidFolder(extractedRuntime))
                    throw new InvalidDataException("The integrated ACLI runtime is incomplete.");
                if (Directory.Exists(VersionFolder)) Directory.Delete(VersionFolder, true);
                Directory.Move(temporaryFolder, VersionFolder);
                progress?.Report("Integrated ACLI runtime is ready.");
                return RuntimeFolder;
            }
            catch
            {
                TryDelete(temporaryFolder);
                throw;
            }
        }

        private static void TryDelete(string folder)
        {
            try
            {
                var baseFolder = Path.GetFullPath(RuntimeBaseFolder + Path.DirectorySeparatorChar);
                var target = Path.GetFullPath(folder);
                if (target.StartsWith(baseFolder, StringComparison.OrdinalIgnoreCase) && Directory.Exists(target)) Directory.Delete(target, true);
            }
            catch { }
        }
    }
}
