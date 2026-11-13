using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using NetOps.Relay.Protocol;

namespace NetOps.Relay;

public static class RelayImageMetadataReader
{
    public static RelayImageMetadata Read(string path, string fileName)
    {
        var result = new RelayImageMetadata
        {
            FileName = fileName,
            DistributionInfoRead = true,
        };

        try
        {
            using var file = File.OpenRead(path);
            var gzipOffset = FindGzipOffset(file);
            if (gzipOffset < 0) return result;
            file.Position = gzipOffset;
            using var gzip = new GZipStream(file, CompressionMode.Decompress, leaveOpen: false);
            using var tar = new TarReader(gzip, leaveOpen: false);
            TarEntry entry;
            while ((entry = tar.GetNextEntry()) != null)
            {
                if (!string.Equals(Path.GetFileName(entry.Name), "distribution.info", StringComparison.OrdinalIgnoreCase) || entry.DataStream == null)
                    continue;

                using var reader = new StreamReader(entry.DataStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);
                Populate(result, reader.ReadToEnd());
                result.HasDistributionInfo = true;
                return result;
            }
        }
        catch (InvalidDataException)
        {
            // Keep the image usable even when an older or vendor-specific package
            // does not expose a readable distribution.info archive entry.
        }
        catch (IOException)
        {
            // The caller can still list and distribute the image by name and hash.
        }

        return result;
    }

    private static long FindGzipOffset(Stream stream)
    {
        const int maximumHeaderBytes = 64 * 1024;
        stream.Position = 0;
        var previous = -1;
        for (var index = 0; index < maximumHeaderBytes; index++)
        {
            var current = stream.ReadByte();
            if (current < 0) break;
            if (previous == 0x1f && current == 0x8b) return index - 1;
            previous = current;
        }
        return -1;
    }

    private static void Populate(RelayImageMetadata metadata, string text)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in (text ?? string.Empty).Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = line.IndexOf('=');
            if (separator <= 0) continue;
            values[line[..separator].Trim()] = line[(separator + 1)..].Trim();
        }

        metadata.Label = Value("LABEL");
        metadata.Platform = Value("PLATFORM");
        metadata.Version = Value("VERSION");
        metadata.Build = Value("BUILD");
        metadata.ReleaseStatus = Value("RELEASESTATUS");
        metadata.Chassis = Value("CHASSIS")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        string Value(string key) => values.TryGetValue(key, out var value) ? value : string.Empty;
    }
}
