using ACLISessionManager.Wpf.Models;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ACLISessionManager.Wpf.Services
{
    public sealed class SessionMetadataRefreshResult
    {
        public int Requested { get; set; }
        public int Updated { get; set; }
        public List<string> Errors { get; } = new List<string>();
    }

    public sealed class DeviceMetadataRefreshedEventArgs : EventArgs
    {
        public DeviceMetadataRefreshedEventArgs(SnmpDiscoveredDevice device) => Device = device;
        public SnmpDiscoveredDevice Device { get; }
    }

    public static class SessionMetadataRefreshService
    {
        public static event EventHandler<DeviceMetadataRefreshedEventArgs> MetadataRefreshed;

        public static void PublishMetadata(SnmpDiscoveredDevice device)
        {
            if (device != null)
                MetadataRefreshed?.Invoke(null, new DeviceMetadataRefreshedEventArgs(device));
        }

        public static bool HasPersistentMetadataChanges(SessionNode target, SnmpDiscoveredDevice device)
        {
            if (target == null || device == null) return false;
            return Differs(device.Name, target.Name) ||
                   (ShouldReplaceDeviceType(target.SwitchType, device.Description) && Differs(device.Description, target.SwitchType)) ||
                   Differs(device.SoftwareVersion, target.SoftwareVersion) ||
                   Differs(device.Location, target.SysLocation) ||
                   Differs(device.MatchedSnmpProfileId, target.SnmpProfileId);
        }

        static bool Differs(string incoming, string current) =>
            !string.IsNullOrWhiteSpace(incoming) &&
            !string.Equals(incoming.Trim(), (current ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

        internal static bool IsReliableDeviceType(string value)
        {
            var normalized = (value ?? string.Empty).Trim();
            if (normalized.Length == 0) return false;
            return !normalized.Equals("Unknown device", StringComparison.OrdinalIgnoreCase)
                && !normalized.Equals("Unknown", StringComparison.OrdinalIgnoreCase)
                && !normalized.Equals("Not specified", StringComparison.OrdinalIgnoreCase)
                && !normalized.Equals("Not available", StringComparison.OrdinalIgnoreCase)
                && !normalized.Equals("N/A", StringComparison.OrdinalIgnoreCase)
                && normalized != "-"
                && normalized != "—";
        }

        internal static bool ShouldReplaceDeviceType(string current, string incoming)
        {
            if (!IsReliableDeviceType(incoming)) return false;
            return !string.Equals(
                (current ?? string.Empty).Trim(),
                DeviceModelNormalizer.PreferSpecific(current, incoming)?.Trim(),
                StringComparison.OrdinalIgnoreCase);
        }

        internal static string PreferredDeviceType(string current, string incoming) =>
            DeviceModelNormalizer.PreferSpecific(current, incoming);

        public static async Task<SnmpDiscoveredDevice> RefreshHostAsync(
            string host,
            string preferredProfileId,
            CancellationToken token,
            string sessionPath = null)
        {
            var normalizedHost = NetworkAddress.NormalizeHost(host);
            if (string.IsNullOrWhiteSpace(normalizedHost)) return null;

            using var route = RelayOperationContext.ForHost(host, sessionPath);
            var addresses = IPAddress.TryParse(normalizedHost, out var parsed)
                ? new[] { parsed }
                : await RelayNetworkProbe.ResolveAddressesAsync(normalizedHost, token);
            var address = addresses.FirstOrDefault();
            if (address == null) return null;

            var profiles = SnmpProfileRepository.Load();
            var usableProfiles = SnmpProfileSelection.ForTarget(profiles, preferredProfileId);
            if (usableProfiles.Count == 0) return null;

            var identity = await SnmpTopologyDiscoveryService.ReadHostIdentityAsync(
                address.ToString(), usableProfiles, TimeSpan.FromMilliseconds(2500), token);
            var device = ToDevice(address.ToString(), identity, preferredProfileId);
            PublishMetadata(device);
            return device;
        }

        static SnmpDiscoveredDevice ToDevice(string address, SnmpHostIdentityResult identity, string preferredProfileId)
        {
            if (identity?.Success != true) return null;
            return new SnmpDiscoveredDevice
            {
                Address = address,
                Name = string.IsNullOrWhiteSpace(identity.SystemName) ? address : identity.SystemName,
                Description = identity.Description,
                SoftwareVersion = identity.SoftwareVersion,
                Location = identity.Location,
                Uptime = identity.Uptime,
                MatchedSnmpProfileId = string.IsNullOrWhiteSpace(identity.ProfileId) ? preferredProfileId : identity.ProfileId,
                MatchedSnmpProfileName = identity.ProfileName,
                SnmpReadable = true
            };
        }

        public static void ApplyDeviceMetadata(SessionNode target, SnmpDiscoveredDevice device, bool persist = true)
        {
            if (target == null || device == null) return;
            var preferredDeviceType = PreferredDeviceType(target.SwitchType, device.Description);
            if (!string.IsNullOrWhiteSpace(device.Name)) target.Name = device.Name;
            if (!string.IsNullOrWhiteSpace(preferredDeviceType)) target.SwitchType = preferredDeviceType;
            if (!string.IsNullOrWhiteSpace(device.SoftwareVersion)) target.SoftwareVersion = device.SoftwareVersion;
            if (!string.IsNullOrWhiteSpace(device.Location)) target.SysLocation = device.Location;
            if (!string.IsNullOrWhiteSpace(device.Uptime)) target.SysUptime = device.Uptime;
            if (!string.IsNullOrWhiteSpace(device.MatchedSnmpProfileId)) target.SnmpProfileId = device.MatchedSnmpProfileId;

            foreach (var property in new[] { nameof(SessionNode.Name), nameof(SessionNode.SwitchType),
                nameof(SessionNode.SoftwareVersion), nameof(SessionNode.SysLocation), nameof(SessionNode.SysUptime),
                nameof(SessionNode.SnmpProfileId), nameof(SessionNode.Metadata), nameof(SessionNode.TooltipMetadata),
                nameof(SessionNode.DisplaySwitchType), nameof(SessionNode.DisplaySoftwareVersion), nameof(SessionNode.DisplayUptime) })
                target.Notify(property);

            if (!persist || string.IsNullOrWhiteSpace(target.FilePath) || !File.Exists(target.FilePath)) return;
            var lines = File.ReadAllLines(target.FilePath, Encoding.Default);
            if (!string.IsNullOrWhiteSpace(device.Name)) lines = Set(lines, "name", device.Name);
            if (!string.IsNullOrWhiteSpace(preferredDeviceType)) lines = Set(lines, "switchtype", preferredDeviceType);
            if (!string.IsNullOrWhiteSpace(device.SoftwareVersion)) lines = Set(lines, "softwareversion", device.SoftwareVersion);
            if (!string.IsNullOrWhiteSpace(device.Location)) lines = Set(lines, "syslocation", device.Location);
            if (!string.IsNullOrWhiteSpace(device.Uptime)) lines = Set(lines, "sysuptime", device.Uptime);
            if (!string.IsNullOrWhiteSpace(device.MatchedSnmpProfileId)) lines = Set(lines, "snmpprofileid", device.MatchedSnmpProfileId);
            WriteAtomically(target.FilePath, lines);
        }

        public static void PreserveSessionName(SessionNode target, string previousName)
        {
            if (target == null || string.IsNullOrWhiteSpace(previousName)) return;

            if (string.IsNullOrWhiteSpace(target.Name))
            {
                target.Name = previousName.Trim();
                target.Notify(nameof(SessionNode.Name));
            }

            if (string.IsNullOrWhiteSpace(target.FilePath) || !File.Exists(target.FilePath)) return;
            var lines = File.ReadAllLines(target.FilePath, Encoding.Default);
            var storedName = lines
                .Select(line =>
                {
                    var separator = line.IndexOf('=');
                    return separator > 0 && string.Equals(line.Substring(0, separator).Trim(), "name", StringComparison.OrdinalIgnoreCase)
                        ? line.Substring(separator + 1).Trim()
                        : null;
                })
                .FirstOrDefault(value => value != null);
            if (!string.IsNullOrWhiteSpace(storedName)) return;

            lines = Set(lines, "name", previousName.Trim());
            WriteAtomically(target.FilePath, lines);
        }

        public static async Task<SessionMetadataRefreshResult> RefreshAsync(
            IEnumerable<SessionNode> sessions,
            IProgress<string> progress,
            CancellationToken token)
        {
            var targets = (sessions ?? Enumerable.Empty<SessionNode>())
                .Where(node => node != null && !node.IsFolder && !string.IsNullOrWhiteSpace(node.Host) && File.Exists(node.FilePath))
                .Distinct()
                .ToList();
            var result = new SessionMetadataRefreshResult { Requested = targets.Count };
            if (targets.Count == 0) return result;

            var profiles = SnmpProfileRepository.Load();
            if (profiles.Count == 0)
            {
                result.Errors.Add("No SNMP profiles are available.");
                return result;
            }

            var addressTargets = new Dictionary<string, List<SessionNode>>(StringComparer.OrdinalIgnoreCase);
            foreach (var target in targets)
            {
                token.ThrowIfCancellationRequested();
                progress?.Report("Resolving " + target.Name + "…");
                try
                {
                    using var route = RelayOperationContext.ForHost(target.Host, target.FilePath);
                    var addresses = IPAddress.TryParse(NetworkAddress.NormalizeHost(target.Host), out var parsed)
                        ? new[] { parsed }
                        : await RelayNetworkProbe.ResolveAddressesAsync(NetworkAddress.NormalizeHost(target.Host), token);
                    var address = addresses.FirstOrDefault();
                    if (address == null) throw new InvalidOperationException("No IP address was returned.");
                    if (!addressTargets.TryGetValue(address.ToString(), out var list))
                        addressTargets[address.ToString()] = list = new List<SessionNode>();
                    list.Add(target);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    result.Errors.Add(target.Name + ": " + ex.Message);
                }
            }

            if (addressTargets.Count == 0) return result;
            // Metadata refresh needs only the five system scalars. A full topology
            // discovery would additionally walk LLDP, interface, VLAN, IS-IS and
            // Fabric tables and can take minutes on large switches.
            var queries = new ConcurrentBag<(string Address, SnmpDiscoveredDevice Device, string Error)>();
            using var parallel = new SemaphoreSlim(Math.Min(8, addressTargets.Count));
            var checkedCount = 0;
            var respondingCount = 0;
            await Task.WhenAll(addressTargets.Select(async pair =>
            {
                await parallel.WaitAsync(token);
                try
                {
                    var target = pair.Value[0];
                    var preferredProfileId = pair.Value.Select(node => node.SnmpProfileId)
                        .FirstOrDefault(id => !string.IsNullOrWhiteSpace(id));
                    var targetProfiles = SnmpProfileSelection.ForTarget(profiles, preferredProfileId);
                    if (targetProfiles.Count == 0)
                    {
                        queries.Add((pair.Key, null, "The assigned SNMP profile is not available."));
                        return;
                    }

                    using var route = RelayOperationContext.ForHost(target.Host, target.FilePath);
                    var identity = await SnmpTopologyDiscoveryService.ReadHostIdentityAsync(
                        pair.Key, targetProfiles, TimeSpan.FromMilliseconds(2500), token);
                    var device = ToDevice(pair.Key, identity, preferredProfileId);
                    if (device != null) Interlocked.Increment(ref respondingCount);
                    queries.Add((pair.Key, device, device == null ? "no SNMP response." : null));
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    queries.Add((pair.Key, null, ex.Message));
                }
                finally
                {
                    var done = Interlocked.Increment(ref checkedCount);
                    progress?.Report($"Reading device information… {done} of {addressTargets.Count} checked, {Volatile.Read(ref respondingCount)} responding to SNMP");
                    parallel.Release();
                }
            }));
            var byAddress = queries.Where(query => query.Device != null)
                .ToDictionary(query => query.Address, query => query.Device, StringComparer.OrdinalIgnoreCase);

            foreach (var pair in addressTargets)
            {
                token.ThrowIfCancellationRequested();
                if (!byAddress.TryGetValue(pair.Key, out var device))
                {
                    var error = queries.FirstOrDefault(query => string.Equals(query.Address, pair.Key, StringComparison.OrdinalIgnoreCase)).Error;
                    result.Errors.Add(string.Join(", ", pair.Value.Select(node => node.Name)) + ": " + (string.IsNullOrWhiteSpace(error) ? "no SNMP response." : error));
                    continue;
                }
                foreach (var target in pair.Value)
                {
                    try
                    {
                        ApplyDeviceMetadata(target, device);
                        result.Updated++;
                    }
                    catch (Exception ex)
                    {
                        result.Errors.Add(target.Name + ": " + ex.Message);
                    }
                }
                PublishMetadata(device);
            }
            return result;
        }

        static string[] Set(string[] lines, string key, string value)
        {
            for (var index = 0; index < lines.Length; index++)
            {
                if (!lines[index].StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)) continue;
                lines[index] = key + "=" + (value ?? "");
                return lines;
            }
            return lines.Concat(new[] { key + "=" + (value ?? "") }).ToArray();
        }

        static void WriteAtomically(string path, string[] lines)
        {
            var temporary = path + ".metadata.new";
            File.WriteAllLines(temporary, lines, Encoding.Default);
            if (File.Exists(path)) File.Replace(temporary, path, null, true);
            else File.Move(temporary, path);
        }
    }
}
