using ACLISessionManager.Wpf.Models;
using Renci.SshNet;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace ACLISessionManager.Wpf.Services
{
    public static class SshProfileMatcher
    {
        public static async Task MatchAsync(IList<SnmpDiscoveredDevice> devices, IProgress<string> progress, CancellationToken token, IReadOnlyDictionary<string, int> preferredProfileIds = null)
        {
            var runId = "ssh-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            void Log(string message) => SnmpTopologyDiscoveryService.AppendRelatedLog(runId, message);
            var profiles = ProfileRepository.Load().Where(x => x.Id > 0 && !string.IsNullOrWhiteSpace(x.User)).ToList();
            if (profiles.Count == 0)
            {
                Log("SSH profile matching skipped: no usable SSH profiles with a username were found.");
                return;
            }
            // LLDP-only fallback nodes must never trigger login attempts. Besides
            // reducing discovery time, this prevents credentials from being tried
            // against devices that were not authenticated through SNMP first.
            var candidates = devices.Where(device => device.SnmpReadable && IsSwitch(device) && !device.MatchedSshProfileId.HasValue && !device.HasKnownSessionCredentials).ToList();
            Log($"SSH profile matching started. Devices={devices.Count}; Switch candidates={candidates.Count}; Profiles={string.Join(", ", profiles.Select(profile => profile.Name))}");
            if (candidates.Count == 0)
            {
                Log("SSH profile matching completed: no discovered device was classified as a switch.");
                return;
            }
            using var gate = new SemaphoreSlim(4);
            var completed = 0;
            await Task.WhenAll(candidates.Select(async device =>
            {
                await gate.WaitAsync(token);
                try
                {
                    if (!await IsPortOpenAsync(device.Address, 22, token))
                    {
                        Log($"SSH skipped: Target={device.Address}; Name={device.Name}; TCP/22 is unavailable.");
                        return;
                    }
                    Log($"SSH port reachable: Target={device.Address}; Name={device.Name}");
                    var orderedProfiles = profiles.ToList();
                    if (preferredProfileIds != null && preferredProfileIds.TryGetValue(device.Address ?? "", out var preferredId))
                    {
                        var preferred = orderedProfiles.FirstOrDefault(profile => profile.Id == preferredId);
                        if (preferred != null)
                        {
                            orderedProfiles.Remove(preferred);
                            orderedProfiles.Insert(0, preferred);
                            Log($"Known session SSH profile prioritized: Target={device.Address}; Profile={preferred.Name}");
                        }
                    }
                    foreach (var profile in orderedProfiles)
                    {
                        token.ThrowIfCancellationRequested();
                        Log($"SSH profile attempt started: Target={device.Address}; Profile={profile.Name}; User={profile.User}");
                        if (await CanAuthenticateAsync(device.Address, profile, token))
                        {
                            device.MatchedSshProfileId = profile.Id;
                            device.MatchedSshProfileName = profile.Name;
                            Log($"SSH profile matched: Target={device.Address}; Profile={profile.Name}");
                            break;
                        }
                        Log($"SSH profile rejected: Target={device.Address}; Profile={profile.Name}");
                    }
                    if (!device.MatchedSshProfileId.HasValue)
                        Log($"SSH profile matching failed: Target={device.Address}; Tested profiles={profiles.Count}");
                }
                finally
                {
                    gate.Release(); var done = Interlocked.Increment(ref completed);
                    progress?.Report($"Testing SSH profiles {done}/{candidates.Count}");
                }
            }));
            Log($"SSH profile matching completed. Candidates={candidates.Count}; Matched={candidates.Count(device => device.MatchedSshProfileId.HasValue)}");
        }

        static bool IsSwitch(SnmpDiscoveredDevice device)
        {
            if (device == null) return false;
            var value = string.Join(" ", device.Name ?? "", device.Description ?? "", device.SoftwareVersion ?? "", device.LldpCapabilities ?? "").ToUpperInvariant();
            return (value.Contains("BRIDGE") && value.Contains("ROUTER"))
                || value.Contains("SWITCH")
                || value.Contains("FABRICENGINE")
                || value.Contains("FABRIC ENGINE")
                || value.Contains("SWITCHENGINE")
                || value.Contains("ETHERNET ROUTING")
                || value.Contains("VOSS")
                || value.Contains("EXOS")
                || System.Text.RegularExpressions.Regex.IsMatch(value, @"(^|[^A-Z0-9])(ERS|VSP|4900|5320|5420|5520|5720|7400|7520|7720|X435|X440|X450|X460|X465|X590|X620|X690|X695|X770|X870)([^A-Z0-9]|$)");
        }
        static async Task<bool> IsPortOpenAsync(string host, int port, CancellationToken token)
        {
            try { var endpoint = await RelayTcpBridge.ResolveAsync(host, port, null, token); using var client = new TcpClient(); await client.ConnectAsync(endpoint.Host, endpoint.Port, token).AsTask().WaitAsync(TimeSpan.FromSeconds(2), token); return true; } catch { return false; }
        }
        static async Task<bool> CanAuthenticateAsync(string host, ConnectionProfile profile, CancellationToken token)
        {
            try
            {
                var password = ProfileRepository.DecryptPassword(profile.EncryptedPassword);
                if (string.IsNullOrEmpty(password)) return false;
                return await Task.Run(() =>
                {
                    var endpoint = RelayTcpBridge.Resolve(host, 22); using var client = new SshClient(endpoint.Host, endpoint.Port, profile.User, password);
                    client.ConnectionInfo.Timeout = TimeSpan.FromSeconds(4);
                    client.Connect(); var connected = client.IsConnected; if (connected) client.Disconnect(); return connected;
                }, token).WaitAsync(TimeSpan.FromSeconds(6), token);
            }
            catch { return false; }
        }
    }
}
