using System.Diagnostics;
using System.Security.Cryptography;

namespace NetOps.Relay;

internal static class WindowsRelayUpdateManager
{
    internal const long MaximumInstallerBytes = 256L * 1024 * 1024;

    public static async Task<(string Path, string Version, string Sha256)> StageAsync(HttpRequest request, CancellationToken token)
    {
        var expectedHash = request.Headers["X-NetOps-Installer-Sha256"].ToString().Replace(":", "", StringComparison.Ordinal);
        if (expectedHash.Length != 64 || !expectedHash.All(Uri.IsHexDigit))
            throw new InvalidDataException("A valid installer SHA-256 is required.");
        if (request.ContentLength is <= 0 || request.ContentLength > MaximumInstallerBytes)
            throw new InvalidDataException("The Windows Relay installer size is invalid.");

        Directory.CreateDirectory(WindowsRelayInstaller.UpdateDirectory);
        var staged = Path.Combine(WindowsRelayInstaller.UpdateDirectory, "NetOpsRelay-update-" + Guid.NewGuid().ToString("N") + ".exe");
        try
        {
            await using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await request.Body.ReadAsync(buffer, token)) > 0)
                {
                    total += read;
                    if (total > MaximumInstallerBytes) throw new InvalidDataException("The Windows Relay installer exceeds the permitted size.");
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), token);
                }
                await output.FlushAsync(token);
                var actualHash = Convert.ToHexString(hash.GetHashAndReset());
                if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(expectedHash), Convert.FromHexString(actualHash)))
                    throw new InvalidDataException("The uploaded Windows Relay installer failed SHA-256 verification.");
                if (total != request.ContentLength) throw new InvalidDataException("The Windows Relay installer upload is incomplete.");
                expectedHash = actualHash;
            }

            await using (var input = File.OpenRead(staged))
            {
                if (input.ReadByte() != 'M' || input.ReadByte() != 'Z') throw new InvalidDataException("The uploaded file is not a Windows executable.");
            }
            var versionInfo = FileVersionInfo.GetVersionInfo(staged);
            var productVersion = versionInfo.ProductVersion?.Split('+', 2)[0].Split('-', 2)[0];
            if (!string.Equals(versionInfo.ProductName, "NetOps.Relay.Windows", StringComparison.OrdinalIgnoreCase) ||
                !Version.TryParse(productVersion, out var version))
                throw new InvalidDataException("The uploaded file is not a valid NetOps Relay for Windows installer.");
            return (staged, version.ToString(3), expectedHash);
        }
        catch
        {
            try { File.Delete(staged); } catch { }
            throw;
        }
    }

    public static void CleanupStagedFiles()
    {
        try
        {
            if (!Directory.Exists(WindowsRelayInstaller.UpdateDirectory)) return;
            foreach (var file in Directory.EnumerateFiles(WindowsRelayInstaller.UpdateDirectory, "NetOpsRelay-update-*.exe"))
                try { File.Delete(file); } catch { }
        }
        catch { }
    }

    public static void Start(string stagedInstaller)
    {
        var start = new ProcessStartInfo(stagedInstaller) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("--remote-update-worker");
        start.ArgumentList.Add("--parent-pid");
        start.ArgumentList.Add(Environment.ProcessId.ToString());
        start.ArgumentList.Add("--target");
        start.ArgumentList.Add(WindowsRelayInstaller.InstalledExecutable);
        _ = Process.Start(start) ?? throw new InvalidOperationException("The Windows Relay update worker could not be started.");
    }
}
