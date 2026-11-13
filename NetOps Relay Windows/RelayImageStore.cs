using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using NetOps.Relay.Protocol;

namespace NetOps.Relay;

public sealed class RelayImageStore(RelayOptions options, RelayDiagnosticsLog diagnostics)
{
    private readonly SemaphoreSlim storageGate = new(1);
    private readonly ConcurrentDictionary<string, int> readers = new();
    private string ImagePath(string owner, string hash)
    {
        if (!RelayPolicy.IsHash(owner) || !RelayPolicy.IsHash(hash)) throw new ArgumentException("Invalid image identity.");
        return Path.Combine(options.ImageDirectory, owner.ToUpperInvariant(), hash.ToUpperInvariant());
    }
    private static string MetadataPath(string imagePath) => imagePath + ".metadata.json";
    private static string ValidateFileName(string fileName)
    {
        fileName = Path.GetFileName(fileName ?? string.Empty);
        if (fileName.Length is < 1 or > 128 || fileName.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-')) ||
            !(fileName.EndsWith(".voss", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Invalid image file name.");
        return fileName;
    }
    private static async Task<RelayImageMetadata> WriteMetadataAsync(string imagePath, string fileName, CancellationToken token)
    {
        fileName = ValidateFileName(fileName);
        var metadata = ReadMetadata(imagePath);
        if (metadata == null || !metadata.DistributionInfoRead)
            metadata = RelayImageMetadataReader.Read(imagePath, fileName);
        metadata.FileName = fileName;
        var metadataPath = MetadataPath(imagePath);
        var temporary = metadataPath + ".new";
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(metadata), token);
        File.Move(temporary, metadataPath, true);
        return metadata;
    }
    private static RelayImageMetadata ReadMetadata(string imagePath)
    {
        try { return JsonSerializer.Deserialize<RelayImageMetadata>(File.ReadAllText(MetadataPath(imagePath))); }
        catch { return null; }
    }
    public async Task<RelayImage> StoreAsync(string owner, string hash, long length, string fileName, Stream input, CancellationToken token)
    {
        if (length < 1 || length > options.MaxImageBytes) throw new ArgumentException("Image size exceeds the allowed limit.");
        var path = ImagePath(owner, hash);
        await storageGate.WaitAsync(token);
        string temporary = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (File.Exists(path))
            {
                using var existing = File.OpenRead(path);
                if (existing.Length != length || !hash.Equals(Convert.ToHexString(await SHA256.HashDataAsync(existing, token)), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Cached image verification failed.");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                await WriteMetadataAsync(path, fileName, token);
                return new RelayImage { Sha256 = hash.ToUpperInvariant(), Size = length, AlreadyPresent = true };
            }
            // The image quota covers staged image payloads. The diagnostics log lives in
            // the same root directory, but must never consume image capacity.
            var used = Directory.EnumerateFiles(options.ImageDirectory, "*", SearchOption.AllDirectories)
                .Where(candidate => RelayPolicy.IsHash(Path.GetFileName(candidate)))
                .Sum(candidate => new FileInfo(candidate).Length);
            if (used + length > options.MaxStorageBytes) throw new IOException("Relay image storage quota reached.");
            temporary = path + "." + Guid.NewGuid().ToString("N") + ".part";
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long written = 0;
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                var buffer = new byte[65536]; int count;
                while ((count = await input.ReadAsync(buffer, token)) > 0)
                {
                    written += count; if (written > length) throw new InvalidDataException("Image exceeds declared size.");
                    digest.AppendData(buffer, 0, count); await output.WriteAsync(buffer.AsMemory(0, count), token);
                }
            }
            if (written != length || !hash.Equals(Convert.ToHexString(digest.GetHashAndReset()), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Image size or SHA-256 mismatch.");
            File.Move(temporary, path); temporary = null;
            await WriteMetadataAsync(path, fileName, token);
            return new RelayImage { Sha256 = hash.ToUpperInvariant(), Size = length };
        }
        finally { if (temporary != null) File.Delete(temporary); storageGate.Release(); }
    }
    public async Task<RelayImage> FindAsync(string owner, string hash, long length, CancellationToken token)
    {
        var path = ImagePath(owner, hash);
        await storageGate.WaitAsync(token);
        try
        {
            if (!File.Exists(path)) return null;
            await using var existing = File.OpenRead(path);
            if (existing.Length != length || !hash.Equals(Convert.ToHexString(await SHA256.HashDataAsync(existing, token)), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Cached image verification failed.");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            return new RelayImage { Sha256 = hash.ToUpperInvariant(), Size = length, AlreadyPresent = true };
        }
        finally { storageGate.Release(); }
    }
    public async Task<IReadOnlyList<RelayStoredImage>> ListAsync(string owner, CancellationToken token)
    {
        if (!RelayPolicy.IsHash(owner)) throw new ArgumentException("Invalid image owner.");
        token.ThrowIfCancellationRequested();
        var directory = Path.Combine(options.ImageDirectory, owner.ToUpperInvariant());
        if (!Directory.Exists(directory)) return Array.Empty<RelayStoredImage>();
        await storageGate.WaitAsync(token);
        try
        {
            var images = new List<RelayStoredImage>();
            foreach (var path in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
                         .Where(path => RelayPolicy.IsHash(Path.GetFileName(path))))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var file = new FileInfo(path);
                    var stored = ReadMetadata(path);
                    var fileName = stored?.FileName ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(fileName)) fileName = file.Name + ".voss";
                    stored = await WriteMetadataAsync(path, fileName, token);
                    images.Add(new RelayStoredImage
                    {
                        Sha256 = file.Name.ToUpperInvariant(),
                        FileName = stored.FileName,
                        Label = stored.Label,
                        Platform = stored.Platform,
                        Version = stored.Version,
                        Build = stored.Build,
                        ReleaseStatus = stored.ReleaseStatus,
                        Chassis = stored.Chassis ?? Array.Empty<string>(),
                        HasDistributionInfo = stored.HasDistributionInfo,
                        Size = file.Length,
                        LastUsedUtc = file.LastWriteTimeUtc,
                        ExpiresUtc = file.LastWriteTimeUtc.AddMinutes(options.RetentionMinutes),
                        InUse = readers.GetValueOrDefault(path) > 0,
                    });
                }
                catch (IOException)
                {
                    // A retention cleanup or explicit delete may remove a file while the
                    // snapshot is being built. The next refresh will reflect that change.
                }
            }
            return images.OrderByDescending(image => image.LastUsedUtc).ToArray();
        }
        finally { storageGate.Release(); }
    }
    public async Task SetFileNameAsync(string owner, string hash, string fileName, CancellationToken token)
    {
        var path = ImagePath(owner, hash);
        await storageGate.WaitAsync(token);
        try
        {
            if (!File.Exists(path)) throw new FileNotFoundException("Stored image was not found.");
            await WriteMetadataAsync(path, fileName, token);
        }
        finally { storageGate.Release(); }
    }
    public async Task<ImageLease> AcquireAsync(string owner, string hash, CancellationToken token)
    {
        var path = ImagePath(owner, hash); await storageGate.WaitAsync(token);
        try
        {
            var stream = File.OpenRead(path);
            try
            {
                if (!hash.Equals(Convert.ToHexString(await SHA256.HashDataAsync(stream, token)), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Stored image hash mismatch.");
                stream.Position = 0; readers.AddOrUpdate(path, 1, (_, count) => count + 1); File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                return new ImageLease(stream, () => readers.AddOrUpdate(path, 0, (_, count) => Math.Max(0, count - 1)));
            }
            catch { stream.Dispose(); throw; }
        }
        finally { storageGate.Release(); }
    }
    public async Task DeleteAsync(string owner, string hash, CancellationToken token)
    {
        var path = ImagePath(owner, hash); await storageGate.WaitAsync(token);
        try { if (readers.GetValueOrDefault(path) > 0) throw new IOException("Image is still in use."); if (File.Exists(path)) File.Delete(path); if (File.Exists(MetadataPath(path))) File.Delete(MetadataPath(path)); }
        finally { storageGate.Release(); }
    }
    public async Task ReleaseAsync(string owner, string hash, CancellationToken token)
    {
        var path = ImagePath(owner, hash);
        await storageGate.WaitAsync(token);
        try
        {
            if (!File.Exists(path)) throw new FileNotFoundException("Stored image was not found.");
            if (readers.GetValueOrDefault(path) > 0) throw new IOException("Image is still in use.");
            // Releasing an image starts the Relay-wide retention period. Clients never
            // decide when an image is deleted; only CleanupAsync applies that policy.
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        finally { storageGate.Release(); }
    }
    public async Task CleanupAsync(CancellationToken token)
    {
        await storageGate.WaitAsync(token);
        try
        {
            if (!Directory.Exists(options.ImageDirectory)) return;
            var now = DateTime.UtcNow;
            foreach (var path in Directory.EnumerateFiles(options.ImageDirectory, "*", SearchOption.AllDirectories).Where(path => RelayPolicy.IsHash(Path.GetFileName(path))))
            {
                var file = new FileInfo(path);
                var lastUsedUtc = file.LastWriteTimeUtc;
                var expiresUtc = lastUsedUtc.AddMinutes(options.RetentionMinutes);
                if (expiresUtc > now || readers.GetValueOrDefault(path) > 0) continue;
                var fileName = ReadMetadata(path)?.FileName ?? string.Empty;
                var sizeBytes = file.Length;
                var sha256 = file.Name.ToUpperInvariant();
                File.Delete(path);
                if (File.Exists(MetadataPath(path))) File.Delete(MetadataPath(path));
                diagnostics.RecordRetentionDeletion(path, fileName, sha256, sizeBytes, lastUsedUtc, expiresUtc);
            }
        }
        finally { storageGate.Release(); }
    }
    public sealed class ImageLease(Stream stream, Action release) : IDisposable
    {
        public Stream Stream => stream;
        public void Dispose() { stream.Dispose(); release(); }
    }
}
