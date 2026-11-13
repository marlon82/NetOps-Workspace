using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using ACLISessionManager.Wpf.Models;
using NetOps.Relay.Protocol;

namespace ACLISessionManager.Wpf.Services
{
    /// <summary>One verified upload per relay/image/run, reused by all device transfers.</summary>
    internal sealed class RelaySoftwareImageBatch : IAsyncDisposable
    {
        private sealed record StagedImage(RelayProfile Relay, RelayImage Image);
        private sealed class StagingOperation
        {
            private readonly object sync = new();
            private readonly List<Action<RelayProgress>> observers = new();
            public Lazy<Task<StagedImage>> Work { get; }
            public StagingOperation(Func<Action<RelayProgress>, Task<StagedImage>> factory) =>
                Work = new Lazy<Task<StagedImage>>(() => factory(Report), LazyThreadSafetyMode.ExecutionAndPublication);
            public IDisposable Subscribe(Action<RelayProgress> observer)
            {
                if (observer == null) return new Subscription(null);
                lock (sync) observers.Add(observer);
                return new Subscription(() => { lock (sync) observers.Remove(observer); });
            }
            private void Report(RelayProgress progress)
            {
                Action<RelayProgress>[] snapshot;
                lock (sync) snapshot = observers.ToArray();
                foreach (var observer in snapshot) observer(progress);
            }
            private sealed class Subscription(Action dispose) : IDisposable
            {
                private Action action = dispose;
                public void Dispose() => Interlocked.Exchange(ref action, null)?.Invoke();
            }
        }
        private readonly ConcurrentDictionary<string, StagingOperation> images = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, StagedImage> usedImages = new(StringComparer.OrdinalIgnoreCase);
        public async Task<string> DistributeAsync(RelayProfile relay, SessionNode node, string localPath, string user, string password, string hostKeySha256, Action<RelayProgress> progress, CancellationToken token)
        {
            // The same profile can be materialized more than once while resolving inherited
            // routes. Key by the actual Relay identity and content hash so parallel devices
            // share one upload even when the selected file is referenced by different paths.
            progress?.Invoke(new RelayProgress { Stage = "hashing", TotalBytes = new FileInfo(localPath).Length });
            string localHash;
            await using (var input = File.OpenRead(localPath))
                localHash = Convert.ToHexString(await SHA256.HashDataAsync(input, token));
            var key = string.Join("|", relay.ApiUrl?.TrimEnd('/'), relay.ServerCertificateSha256, localHash);
            var candidate = new StagingOperation(async report =>
            {
                report(new RelayProgress { Stage = "hashing" });
                using var upload = new NetOpsRelayClient(relay);
                var uploaded = await upload.UploadImageAsync(localPath, report, token);
                if (!localHash.Equals(uploaded.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The selected image changed while it was being staged on the Relay.");
                return new StagedImage(relay, uploaded);
            });
            var operation = images.GetOrAdd(key, candidate);
            var ownsUpload = ReferenceEquals(operation, candidate);
            Action<RelayProgress> observer = ownsUpload
                ? progress
                : value => progress?.Invoke(value.Stage is "staging" or "staged"
                    ? new RelayProgress { Stage = "shared-staging", Percent = value.Percent, BytesTransferred = value.BytesTransferred, TotalBytes = value.TotalBytes, Completed = value.Completed }
                    : value);
            using var subscription = operation.Subscribe(observer);
            if (!ownsUpload) progress?.Invoke(new RelayProgress { Stage = "shared-staging", Percent = 0 });
            StagedImage image;
            try { image = await operation.Work.Value.WaitAsync(token); }
            catch { images.TryRemove(new KeyValuePair<string, StagingOperation>(key, operation)); throw; }
            if (!ownsUpload)
                progress?.Invoke(new RelayProgress { Stage = "cached", Percent = 100, BytesTransferred = image.Image.Size, TotalBytes = image.Image.Size, Reused = true, Completed = true });
            usedImages.TryAdd(key, image);
            using var client = new NetOpsRelayClient(relay);
            return await client.DistributeImageAsync(new ImageDistributionOperation { Target = node.Host, Port = node.Port > 0 ? node.Port : 22, HostKeySha256 = hostKeySha256, Username = user, Password = password, ImageSha256 = image.Image.Sha256, FileName = Path.GetFileName(localPath) }, progress, token);
        }
        public async Task<string> DistributeStoredAsync(RelayProfile relay, SessionNode node, RelayStoredImage image, string user, string password, string hostKeySha256, Action<RelayProgress> progress, CancellationToken token)
        {
            if (image == null || string.IsNullOrWhiteSpace(image.Sha256) || string.IsNullOrWhiteSpace(image.FileName))
                throw new InvalidDataException("The stored Relay image has no usable file-name metadata.");
            progress?.Invoke(new RelayProgress { Stage = "cached", Percent = 100, BytesTransferred = image.Size, TotalBytes = image.Size, Reused = true, Completed = true });
            var key = string.Join("|", relay.ApiUrl?.TrimEnd('/'), relay.ServerCertificateSha256, image.Sha256);
            usedImages.TryAdd(key, new StagedImage(relay, new RelayImage { Sha256 = image.Sha256, Size = image.Size, AlreadyPresent = true }));
            using var client = new NetOpsRelayClient(relay);
            return await client.DistributeImageAsync(new ImageDistributionOperation { Target = node.Host, Port = node.Port > 0 ? node.Port : 22, HostKeySha256 = hostKeySha256, Username = user, Password = password, ImageSha256 = image.Sha256, FileName = image.FileName }, progress, token);
        }
        public async ValueTask DisposeAsync()
        {
            foreach (var staged in usedImages.Values)
            {
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    using var client = new NetOpsRelayClient(staged.Relay);
                    await client.ReleaseImageAsync(staged.Image.Sha256, timeout.Token);
                }
                catch { /* The Relay remains the retention authority after disconnects. */ }
            }
        }
    }
}
