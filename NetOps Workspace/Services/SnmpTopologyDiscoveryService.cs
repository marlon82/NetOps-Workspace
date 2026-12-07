using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json.Serialization;

#pragma warning disable CS0618 // Legacy MD5/SHA-1/DES remain available for explicitly configured SNMPv3 devices.
using NetOps.Workspace.Models;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using Lextm.SharpSnmpLib.Security;

namespace NetOps.Workspace.Services
{
    public sealed class SnmpCheckResult
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public string TargetAddress { get; set; }
        public int Port { get; set; }
        public string ProfileName { get; set; }
        public string Version { get; set; }
        public string Oid { get; set; }
        public string Value { get; set; }
        public string ValueType { get; set; }
        public long DurationMilliseconds { get; set; }
        public int Attempts { get; set; }
    }

    public sealed class SnmpHostIdentityResult
    {
        public bool Success { get; set; }
        public string ProfileId { get; set; }
        public string ProfileName { get; set; }
        public string SystemName { get; set; }
        public string Description { get; set; }
        public string SoftwareVersion { get; set; }
        public string Location { get; set; }
        public string Uptime { get; set; }
    }

    public sealed class SnmpDiscoveredDevice
    {
        public string Address { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string SoftwareVersion { get; set; }
        public string Location { get; set; }
        public string Uptime { get; set; }
        public string LldpCapabilities { get; set; }
        public string LldpChassisId { get; set; }
        public string MatchedSnmpProfileName { get; set; }
        public string MatchedSnmpProfileId { get; set; }
        public List<string> LldpNeighbors { get; set; } = new List<string>();
        public List<string> LldpNeighborAddresses { get; set; } = new List<string>();
        public List<SnmpNeighborLink> LldpLinks { get; set; } = new List<SnmpNeighborLink>();
        public List<SnmpInterfaceInfo> Interfaces { get; set; } = new List<SnmpInterfaceInfo>();
        public List<SnmpMltGroup> MltGroups { get; set; } = new List<SnmpMltGroup>();
        public List<SnmpIsisAdjacencyInfo> IsisAdjacencies { get; set; } = new List<SnmpIsisAdjacencyInfo>();
        public List<SnmpFabricAttachAssignment> FabricAttachAssignments { get; set; } = new List<SnmpFabricAttachAssignment>();
        public List<SnmpFabricAttachElement> FabricAttachElements { get; set; } = new List<SnmpFabricAttachElement>();
        public List<SnmpForwardingEntry> ForwardingDatabase { get; set; } = new List<SnmpForwardingEntry>();
        public bool ForwardingDatabaseRead { get; set; }
        public int? MatchedSshProfileId { get; set; }
        public string MatchedSshProfileName { get; set; }
        public string DirectSshUsername { get; set; }
        public string EncryptedDirectSshPassword { get; set; }
        [JsonIgnore]
        public bool HasKnownSessionCredentials { get; set; }
        public bool SnmpReadable { get; set; }
        public bool VirtualIstUp { get; set; }
        public string VirtualIstPeerIp { get; set; }
        public string VirtualIstLocalIp { get; set; }
        public int? VirtualIstVlanId { get; set; }
        public int? VirtualIstIsid { get; set; }
        public string IsisArea { get; set; }
        public string IsisAreaName { get; set; }
        public Dictionary<string, string> IsisAreaNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> IsisRemoteAreas { get; set; } = new List<string>();
        public bool IsisAreaBoundary { get; set; }
        public string IsisAreaBoundaryRole { get; set; }
        public int? IsisAdjacencyCount { get; set; }
        public int? IsisHomeAdjacencyCount { get; set; }
        public int? IsisRemoteAdjacencyCount { get; set; }
        public string FabricExtendSourceAddress { get; set; }
        public List<string> ManagementAddressAliases { get; set; } = new List<string>();
    }

    public sealed class SnmpForwardingEntry
    {
        public string MacAddress { get; set; }
        public string Port { get; set; }
        public int IfIndex { get; set; }
        public int? Vlan { get; set; }
        public int? Isid { get; set; }
        public string Source { get; set; }
        public string Status { get; set; }
        public string RemoteSystem { get; set; }
    }

    public sealed class SnmpIsisAdjacencyInfo
    {
        public string Scope { get; set; }
        public string AdjacencyId { get; set; }
        public string LocalPort { get; set; }
        public int IfIndex { get; set; }
        public string Neighbor { get; set; }
        public string State { get; set; }
        public string Active { get; set; }
        public string Path { get; set; }
    }

    public sealed class SnmpFabricAttachAssignment
    {
        public string Port { get; set; }
        public int IfIndex { get; set; }
        public int Isid { get; set; }
        public int Vlan { get; set; }
        public string State { get; set; }
        public string Origin { get; set; }
    }

    public sealed class SnmpFabricAttachElement
    {
        public string Port { get; set; }
        public int IfIndex { get; set; }
        public string ElementType { get; set; }
        public string ElementId { get; set; }
        public int? Vlan { get; set; }
        public string State { get; set; }
        public string Authentication { get; set; }
        public string OperationalAuthentication { get; set; }
        public string Trunk { get; set; }
    }

    public sealed class SnmpInterfaceInfo
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public string Speed { get; set; }
        public string AdminStatus { get; set; }
        public string OperationalStatus { get; set; }
        public string Duplex { get; set; }
        public string PoeStatus { get; set; }
        public string VlanAssignment { get; set; }
        public string VlanTagging { get; set; }
        public string Pvid { get; set; }
        public string UntagPvidOnly { get; set; }
        public string PortMediaType { get; set; }
        public string AutoSenseStatus { get; set; }
        public string Neighbor { get; set; }
        public string LinkTechnology { get; set; }
        public string MltName { get; set; }
    }

    public sealed class SnmpPollingResult
    {
        public bool Reachable { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string SoftwareVersion { get; set; }
        public string Location { get; set; }
        public string Uptime { get; set; }
        public string MatchedProfileId { get; set; }
        public string MatchedProfileName { get; set; }
        public Dictionary<string, string> InterfaceOperationalStatus { get; set; }
            = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class SnmpNeighborLink
    {
        public string Name { get; set; }
        public string Address { get; set; }
        public string ChassisId { get; set; }
        public string Description { get; set; }
        public string Capabilities { get; set; }
        public string AvailableCapabilities { get; set; }
        public string EnabledCapabilities { get; set; }
        public string LocalPort { get; set; }
        public string RemotePort { get; set; }
        public string MltName { get; set; }
        public int? MltId { get; set; }
        public string Speed { get; set; }
        public string Duplex { get; set; }
        public string AdminStatus { get; set; }
        public string OperationalStatus { get; set; }
        public string AutoSenseStatus { get; set; }
        public string PoeStatus { get; set; }
        public string LinkTechnology { get; set; }
        public string DiscoverySource { get; set; }
        public string TunnelName { get; set; }
        public string TunnelType { get; set; }
        public int? TunnelVlan { get; set; }
        public int? TunnelMtu { get; set; }
        public bool? TunnelIpsec { get; set; }
    }

    public sealed class SnmpMltGroup
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public List<int> Ports { get; set; } = new List<int>();
    }

    public static class SnmpTopologyDiscoveryService
    {
        const int SnmpRequestTimeoutMilliseconds = 1800;
        const int SnmpProfileTimeoutMilliseconds = 8000;

        static readonly IReadOnlyDictionary<string, string> SnmpV3ReportErrors =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["1.3.6.1.6.3.15.1.1.1.0"] = "Unsupported SNMPv3 security level (usmStatsUnsupportedSecLevels)",
                ["1.3.6.1.6.3.15.1.1.2.0"] = "SNMPv3 engine time is outside the accepted time window (usmStatsNotInTimeWindows)",
                ["1.3.6.1.6.3.15.1.1.3.0"] = "Unknown SNMPv3 user name (usmStatsUnknownUserNames)",
                ["1.3.6.1.6.3.15.1.1.4.0"] = "Unknown SNMPv3 engine ID (usmStatsUnknownEngineIDs)",
                ["1.3.6.1.6.3.15.1.1.5.0"] = "SNMPv3 authentication failed: wrong digest (usmStatsWrongDigests)",
                ["1.3.6.1.6.3.15.1.1.6.0"] = "SNMPv3 decryption failed (usmStatsDecryptionErrors)"
            };

        public static async Task<SnmpCheckResult> CheckAsync(
            string target,
            int port,
            SnmpProfile profile,
            string oid,
            TimeSpan timeout,
            int retries,
            CancellationToken token)
        {
#if !NETOPS_RELAY
            var relay = RelayOperationContext.Resolve(target);
            if (relay != null) return await RelaySnmpOperations.CallAsync<SnmpCheckResult>(relay, "check", new NetOps.Relay.Protocol.SnmpOperation { Target = target, Port = port, Profiles = new List<SnmpProfile> { profile }, Oid = oid, TimeoutMilliseconds = (int)timeout.TotalMilliseconds, Retries = retries }, token);
#endif
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (port < 1 || port > 65535) throw new ArgumentOutOfRangeException(nameof(port));
            if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromSeconds(60)) throw new ArgumentOutOfRangeException(nameof(timeout));
            if (retries < 0 || retries > 5) throw new ArgumentOutOfRangeException(nameof(retries));

            var normalizedOid = (oid ?? "").Trim().TrimStart('.');
            var objectIdentifier = new ObjectIdentifier(normalizedOid);
            var addresses = await Dns.GetHostAddressesAsync((target ?? "").Trim(), token);
            var address = addresses.FirstOrDefault(x => x.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                ?? addresses.FirstOrDefault();
            if (address == null) throw new InvalidOperationException("Host name could not be resolved.");

            var watch = Stopwatch.StartNew();
            Exception lastError = null;
            for (var attempt = 1; attempt <= retries + 1; attempt++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    // Creating an SNMPv3 session performs engine discovery synchronously.
                    // Keep it away from the UI thread just like the topology discovery path.
                    var session = await Task.Run(() => new SnmpSession(address, profile, null, port), token);
                    using var attemptCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
                    attemptCancellation.CancelAfter(timeout);
                    var response = await session.GetAsync(
                        new List<Variable> { new Variable(objectIdentifier) },
                        attemptCancellation.Token).WaitAsync(timeout, token);
                    watch.Stop();
                    var variable = response?.FirstOrDefault();
                    if (variable == null) throw new InvalidOperationException("The device returned an empty SNMP response.");
                    ValidateCheckResponse(normalizedOid, variable);
                    return new SnmpCheckResult
                    {
                        Success = true,
                        TargetAddress = address.ToString(),
                        Port = port,
                        ProfileName = profile.Name,
                        Version = profile.Version,
                        Oid = variable.Id.ToString(),
                        Value = variable.Data?.ToString() ?? "",
                        ValueType = variable.Data?.TypeCode.ToString() ?? "Unknown",
                        DurationMilliseconds = watch.ElapsedMilliseconds,
                        Attempts = attempt
                    };
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    lastError = ex;
                    if (attempt <= retries) await Task.Delay(120, token);
                }
            }

            watch.Stop();
            return new SnmpCheckResult
            {
                Success = false,
                Error = lastError?.GetBaseException().Message ?? "No valid SNMP response was received.",
                TargetAddress = address.ToString(),
                Port = port,
                ProfileName = profile.Name,
                Version = profile.Version,
                Oid = normalizedOid,
                DurationMilliseconds = watch.ElapsedMilliseconds,
                Attempts = retries + 1
            };
        }

        static void ValidateCheckResponse(string requestedOid, Variable variable)
        {
            var returnedOid = (variable?.Id?.ToString() ?? "").Trim().TrimStart('.');
            var value = variable?.Data?.ToString() ?? "";
            var type = variable?.Data?.TypeCode.ToString() ?? "Unknown";

            if (SnmpV3ReportErrors.TryGetValue(returnedOid, out var reportError))
            {
                var counter = string.IsNullOrWhiteSpace(value) ? "" : $" Counter value: {value}.";
                throw new InvalidOperationException($"{reportError}.{counter} Check the SNMPv3 profile credentials and security settings.");
            }

            if (!string.Equals(returnedOid, requestedOid, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"The device did not return the requested OID {requestedOid}. Returned OID: {returnedOid} ({type}), value: {value}.");
            }

            if (type.Equals("NoSuchObject", StringComparison.OrdinalIgnoreCase)
                || type.Equals("NoSuchInstance", StringComparison.OrdinalIgnoreCase)
                || type.Equals("EndOfMibView", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"The device returned {type} for OID {requestedOid}.");
            }
        }

        public static async Task<bool> ProbeAsync(
            string target,
            IEnumerable<SnmpProfile> profiles,
            CancellationToken token
        )
        {
#if !NETOPS_RELAY
            var relay = RelayOperationContext.Resolve(target);
            if (relay != null) return await RelaySnmpOperations.CallAsync<bool>(relay, "probe", new NetOps.Relay.Protocol.SnmpOperation { Target = target, Profiles = profiles.ToList() }, token);
#endif
            if (!IPAddress.TryParse(target, out var address))
                return false;
            foreach (var profile in profiles ?? Enumerable.Empty<SnmpProfile>())
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var session = new SnmpSession(address, profile);
                    var response = await session
                        .GetAsync(new List<Variable> { new Variable(SysName) }, token)
                        .WaitAsync(TimeSpan.FromMilliseconds(SnmpRequestTimeoutMilliseconds), token);
                    if (response.Count > 0 && IsUsableSnmpValue(response[0].Data.ToString()))
                        return true;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch { }
            }
            return false;
        }

        public static async Task<SnmpHostIdentityResult> ReadHostIdentityAsync(
            string target,
            IEnumerable<SnmpProfile> profiles,
            TimeSpan timeout,
            CancellationToken token
        )
        {
#if !NETOPS_RELAY
            var relay = RelayOperationContext.Resolve(target);
            if (relay != null) return await RelaySnmpOperations.CallAsync<SnmpHostIdentityResult>(relay, "identity", new NetOps.Relay.Protocol.SnmpOperation { Target = target, Profiles = profiles.ToList(), TimeoutMilliseconds = (int)timeout.TotalMilliseconds }, token);
#endif
            var result = new SnmpHostIdentityResult();
            if (!IPAddress.TryParse(target, out var address))
                return result;

            foreach (var profile in profiles ?? Enumerable.Empty<SnmpProfile>())
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var session = await Task.Run(() => new SnmpSession(address, profile), token);
                    var response = await session.GetAsync(
                        new List<Variable>
                        {
                            new Variable(SysName),
                            new Variable(SysDescr),
                            new Variable(SysLocation),
                            new Variable(SysUpTime),
                            new Variable(SysObjectId)
                        }, token).WaitAsync(timeout, token);
                    if (response == null || response.Count == 0)
                        continue;

                    string ValueFor(ObjectIdentifier oid)
                    {
                        var variable = response.FirstOrDefault(item =>
                            item?.Id != null
                            && string.Equals(item.Id.ToString(), oid.ToString(), StringComparison.Ordinal));
                        var value = variable?.Data?.ToString();
                        return IsUsableSnmpValue(value) ? value?.Trim() : null;
                    }

                    var name = ValueFor(SysName);
                    var description = ValueFor(SysDescr);
                    var location = ValueFor(SysLocation);
                    var uptime = ValueFor(SysUpTime);
                    if (string.IsNullOrWhiteSpace(name)
                        && string.IsNullOrWhiteSpace(description)
                        && string.IsNullOrWhiteSpace(location))
                        continue;

                    result.Success = true;
                    result.ProfileId = profile.Id;
                    result.ProfileName = profile.Name;
                    result.SystemName = name;
                    result.Description = DeviceModelNormalizer.FromSnmp(description, ValueFor(SysObjectId));
                    result.SoftwareVersion = SoftwareVersionFromDescription(description);
                    result.Location = location;
                    result.Uptime = uptime;
                    return result;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch { }
            }
            return result;
        }

        public static async Task<SnmpPollingResult> PollInterfacesAsync(
            string target,
            IEnumerable<SnmpProfile> profiles,
            IReadOnlyDictionary<string, int> knownInterfaceIndexes,
            CancellationToken token
        )
        {
#if !NETOPS_RELAY
            var relay = RelayOperationContext.Resolve(target);
            if (relay != null) return await RelaySnmpOperations.CallAsync<SnmpPollingResult>(relay, "poll", new NetOps.Relay.Protocol.SnmpOperation { Target = target, Profiles = profiles.ToList(), InterfaceIndexes = knownInterfaceIndexes?.ToDictionary(x => x.Key, x => x.Value) ?? new Dictionary<string, int>() }, token);
#endif
            var result = new SnmpPollingResult();
            if (!IPAddress.TryParse(target, out var address))
                return result;
            foreach (var profile in profiles ?? Enumerable.Empty<SnmpProfile>())
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var session = new SnmpSession(address, profile);
                    var response = await session
                        .GetAsync(new List<Variable>
                        {
                            new Variable(SysName),
                            new Variable(SysDescr),
                            new Variable(SysLocation),
                            new Variable(SysUpTime),
                            new Variable(SysObjectId)
                        }, token)
                        .WaitAsync(TimeSpan.FromMilliseconds(SnmpRequestTimeoutMilliseconds), token);
                    string ValueFor(ObjectIdentifier oid) => response
                        .FirstOrDefault(variable => string.Equals(variable.Id.ToString(), oid.ToString(), StringComparison.Ordinal))
                        ?.Data?.ToString();
                    var rawName = ValueFor(SysName);
                    var rawDescription = ValueFor(SysDescr);
                    if (!IsUsableSnmpValue(rawName) && !IsUsableSnmpValue(rawDescription))
                        continue;
                    result.Reachable = true;
                    result.Name = IsUsableSnmpValue(rawName) ? rawName : null;
                    result.Description = IsUsableSnmpValue(rawDescription)
                        ? DeviceModelNormalizer.FromSnmp(rawDescription, ValueFor(SysObjectId))
                        : null;
                    result.SoftwareVersion = IsUsableSnmpValue(rawDescription)
                        ? SoftwareVersionFromDescription(rawDescription)
                        : null;
                    var rawLocation = ValueFor(SysLocation);
                    result.Location = IsUsableSnmpValue(rawLocation) ? rawLocation : null;
                    var rawUptime = ValueFor(SysUpTime);
                    result.Uptime = IsUsableSnmpValue(rawUptime) ? rawUptime : null;
                    result.MatchedProfileId = profile.Id;
                    result.MatchedProfileName = profile.Name;
                    try
                    {
                        if (knownInterfaceIndexes != null && knownInterfaceIndexes.Count > 0)
                        {
                            foreach (var batch in knownInterfaceIndexes.Where(x => x.Value > 0).Chunk(20))
                            {
                                token.ThrowIfCancellationRequested();
                                var entries = batch.ToList();
                                var variables = entries
                                    .Select(x => new Variable(new ObjectIdentifier(IfOperStatus + "." + x.Value)))
                                    .ToList();
                                var states = await session.GetAsync(variables, token)
                                    .WaitAsync(TimeSpan.FromMilliseconds(SnmpRequestTimeoutMilliseconds), token);
                                for (var index = 0; index < Math.Min(entries.Count, states.Count); index++)
                                    result.InterfaceOperationalStatus[entries[index].Key]
                                        = InterfaceOperationalStatusName(states[index].Data.ToString());
                            }
                        }
                        else
                        {
                            var names = new List<Variable>();
                            var states = new List<Variable>();
                            session.Walk(IfName, names);
                            session.Walk(IfOperStatus, states);
                            var namesByIndex = names
                                .Where(x => LastOidNumber(x.Id.ToString()).HasValue)
                                .GroupBy(x => LastOidNumber(x.Id.ToString()).Value)
                                .ToDictionary(x => x.Key, x => x.First().Data.ToString());
                            foreach (var state in states)
                            {
                                var index = LastOidNumber(state.Id.ToString());
                                if (index.HasValue && namesByIndex.TryGetValue(index.Value, out var name))
                                    result.InterfaceOperationalStatus[name]
                                        = InterfaceOperationalStatusName(state.Data.ToString());
                            }
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch { }
                    return result;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch { }
            }
            return result;
        }

        static readonly object DiscoveryLogSync = new();
#if NETOPS_RELAY
        public static string DiscoveryLogPath => Path.Combine(AppContext.BaseDirectory, "topology-discovery.log");
#else
        public static string DiscoveryLogPath => NetOpsDataPath.Combine("topology-discovery.log");
#endif

        public static async Task<List<NetOps.Relay.Protocol.SnmpWalkValue>> WalkForRelayAsync(string target, int port, SnmpProfile profile, string oid, CancellationToken token)
        {
            return await Task.Run(() => {
                token.ThrowIfCancellationRequested();
                var address = IPAddress.TryParse(target, out var parsedAddress)
                    ? parsedAddress
                    : Dns.GetHostAddresses(target)
                        .FirstOrDefault(candidate => candidate.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                        ?? Dns.GetHostAddresses(target).First();
                var values = new BoundedRelayWalk(token);
                new SnmpSession(address, profile, null, port).Walk(new ObjectIdentifier(oid), values);
                token.ThrowIfCancellationRequested();
                return values.Take(65536).Select(value => new NetOps.Relay.Protocol.SnmpWalkValue { Oid = value.Id.ToString(), Value = value.Data.ToString(), Type = value.Data.TypeCode.ToString() }).ToList();
            }, token);
        }

        public static async Task<List<NetOps.Relay.Protocol.SnmpWalkValue>> WalkAsync(string target, int port, SnmpProfile profile, string oid, CancellationToken token)
        {
#if !NETOPS_RELAY
            var relay = RelayOperationContext.Resolve(target);
            if (relay != null)
            {
                return await RelaySnmpOperations.CallAsync<List<NetOps.Relay.Protocol.SnmpWalkValue>>(
                    relay,
                    "walk",
                    new NetOps.Relay.Protocol.SnmpOperation
                    {
                        Target = target,
                        Port = port,
                        Profiles = new List<SnmpProfile> { profile },
                        Oid = oid
                    },
                    token);
            }
#endif
            return await WalkForRelayAsync(target, port, profile, oid, token);
        }

#if !NETOPS_RELAY
        internal static async Task<List<NetOps.Relay.Protocol.SnmpWalkValue>> WalkAsync(
            string target,
            int port,
            SnmpProfile profile,
            string oid,
            RelayProfile relay,
            CancellationToken token)
        {
            if (relay != null)
            {
                return await RelaySnmpOperations.CallAsync<List<NetOps.Relay.Protocol.SnmpWalkValue>>(
                    relay,
                    "walk",
                    new NetOps.Relay.Protocol.SnmpOperation
                    {
                        Target = target,
                        Port = port,
                        Profiles = new List<SnmpProfile> { profile },
                        Oid = oid
                    },
                    token);
            }
            return await WalkForRelayAsync(target, port, profile, oid, token);
        }
#endif

        sealed class BoundedRelayWalk(CancellationToken token) : System.Collections.ObjectModel.Collection<Variable>
        {
            protected override void InsertItem(int index, Variable item)
            {
                token.ThrowIfCancellationRequested();
                if (Count >= 32768) throw new InvalidOperationException("SNMP walk row limit reached.");
                base.InsertItem(index, item);
            }
        }

        static void AppendDiscoveryLog(string runId, string message)
        {
#if !NETOPS_RELAY
            try
            {
                var path = DiscoveryLogPath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                lock (DiscoveryLogSync)
                {
                    if (File.Exists(path) && new FileInfo(path).Length > 100 * 1024 * 1024)
                        File.Move(path, path + ".1", true);
                    File.AppendAllText(
                        path,
                        $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{runId}] {message}{Environment.NewLine}"
                    );
                }
            }
            catch { }
#endif
        }

        sealed class SnmpSession
        {
            readonly SnmpProfile profile;
            readonly IPEndPoint endpoint;
            readonly VersionCode version;
            readonly OctetString identity;
            readonly IPrivacyProvider privacy;
            readonly ISnmpMessage report;
            readonly OctetString contextName;

            public bool SupportsContexts => version == VersionCode.V3;

            public SnmpSession(IPAddress address, SnmpProfile profile, string context = null, int port = 161)
            {
#if NETOPS_RELAY
                RelaySnmpGuard.RequireAddress(address);
#endif
                this.profile = profile;
                endpoint = new IPEndPoint(address, port);
                version =
                    profile.Version == "SNMPv1" ? VersionCode.V1
                    : profile.Version == "SNMPv3" ? VersionCode.V3
                    : VersionCode.V2;
                contextName = new OctetString(context ?? "");
                identity = new OctetString(version == VersionCode.V3
                    ? profile.UserName ?? ""
                    : string.IsNullOrWhiteSpace(context)
                        ? profile.Community ?? ""
                        : (profile.Community ?? "") + "@" + context);
                if (version != VersionCode.V3)
                    return;
                IAuthenticationProvider auth =
                    profile.SecurityLevel == "noAuthNoPriv"
                        ? DefaultAuthenticationProvider.Instance
                        : profile.AuthenticationProtocol switch
                        {
                            "MD5" => new MD5AuthenticationProvider(
                                new OctetString(profile.AuthenticationPassword ?? "")
                            ),
                            "SHA" => new SHA1AuthenticationProvider(
                                new OctetString(profile.AuthenticationPassword ?? "")
                            ),
                            _ => new SHA256AuthenticationProvider(
                                new OctetString(profile.AuthenticationPassword ?? "")
                            ),
                        };
                privacy =
                    profile.SecurityLevel != "authPriv"
                        ? new DefaultPrivacyProvider(auth)
                        : profile.PrivacyProtocol switch
                        {
                            "DES" => new DESPrivacyProvider(
                                new OctetString(profile.PrivacyPassword ?? ""),
                                auth
                            ),
                            "AES-128" => new AESPrivacyProvider(
                                new OctetString(profile.PrivacyPassword ?? ""),
                                auth
                            ),
                            _ => new AES256PrivacyProvider(
                                new OctetString(profile.PrivacyPassword ?? ""),
                                auth
                            ),
                        };
                report = Messenger
                    .GetNextDiscovery(SnmpType.GetRequestPdu)
                    .GetResponse(SnmpRequestTimeoutMilliseconds, endpoint);
            }

            public async Task<IList<Variable>> GetAsync(
                IList<Variable> variables,
                CancellationToken token
            )
            {
                if (version != VersionCode.V3)
                    return await Messenger.GetAsync(version, endpoint, identity, variables, token);
                var request = new GetRequestMessage(
                    VersionCode.V3,
                    Messenger.NextMessageId,
                    Messenger.NextRequestId,
                    identity,
                    contextName,
                    variables,
                    privacy,
                    Messenger.MaxMessageSize,
                    report
                );
                var response = await request
                    .GetResponseAsync(endpoint)
                    .WaitAsync(TimeSpan.FromMilliseconds(SnmpRequestTimeoutMilliseconds), token);
                return response.Pdu().Variables;
            }

            public IList<Variable> Get(IList<Variable> variables, int timeout = SnmpRequestTimeoutMilliseconds)
            {
                if (version != VersionCode.V3)
                    return Messenger.Get(version, endpoint, identity, variables, timeout);
                var request = new GetRequestMessage(
                    VersionCode.V3,
                    Messenger.NextMessageId,
                    Messenger.NextRequestId,
                    identity,
                    contextName,
                    variables,
                    privacy,
                    Messenger.MaxMessageSize,
                    report
                );
                return request.GetResponse(timeout, endpoint).Pdu().Variables;
            }

            public void Walk(ObjectIdentifier root, IList<Variable> output, int timeout = SnmpRequestTimeoutMilliseconds)
            {
                if (version == VersionCode.V1)
                {
                    Messenger.Walk(
                        version,
                        endpoint,
                        identity,
                        root,
                        output,
                        timeout,
                        WalkMode.WithinSubtree
                    );
                    return;
                }
                if (version == VersionCode.V2)
                {
                    Messenger.Walk(
                        version,
                        endpoint,
                        identity,
                        root,
                        output,
                        timeout,
                        WalkMode.WithinSubtree
                    );
                    return;
                }
                Messenger.BulkWalk(
                    VersionCode.V3,
                    endpoint,
                    identity,
                    contextName,
                    root,
                    output,
                    timeout,
                    10,
                    WalkMode.WithinSubtree,
                    privacy,
                    report
                );
            }

            public SnmpSession WithContext(string context) =>
                new SnmpSession(endpoint.Address, profile, context);
        }

        internal static void AppendRelatedLog(string runId, string message) =>
            AppendDiscoveryLog(runId, message);

        static readonly ObjectIdentifier SysDescr = new ObjectIdentifier("1.3.6.1.2.1.1.1.0");
        static readonly ObjectIdentifier SysObjectId = new ObjectIdentifier("1.3.6.1.2.1.1.2.0");
        static readonly ObjectIdentifier SysName = new ObjectIdentifier("1.3.6.1.2.1.1.5.0");
        static readonly ObjectIdentifier SysLocation = new ObjectIdentifier("1.3.6.1.2.1.1.6.0");
        static readonly ObjectIdentifier SysUpTime = new ObjectIdentifier("1.3.6.1.2.1.1.3.0");
        static readonly ObjectIdentifier LldpRemoteName = new ObjectIdentifier(
            "1.0.8802.1.1.2.1.4.1.1.9"
        );
        static readonly ObjectIdentifier LldpRemoteChassisId = new ObjectIdentifier(
            "1.0.8802.1.1.2.1.4.1.1.5"
        );
        static readonly ObjectIdentifier LldpRemoteDescription = new ObjectIdentifier(
            "1.0.8802.1.1.2.1.4.1.1.10"
        );
        static readonly ObjectIdentifier LldpRemoteAvailableCapabilities = new ObjectIdentifier(
            "1.0.8802.1.1.2.1.4.1.1.11"
        );
        static readonly ObjectIdentifier LldpRemoteEnabledCapabilities = new ObjectIdentifier(
            "1.0.8802.1.1.2.1.4.1.1.12"
        );

        // Use the actual LLDP port identifiers, not the optional description
        // fields. These are lldpRemPortId and lldpLocPortId respectively.
        static readonly ObjectIdentifier LldpRemotePortId = new ObjectIdentifier(
            "1.0.8802.1.1.2.1.4.1.1.7"
        );
        static readonly ObjectIdentifier LldpRemotePortDescription = new ObjectIdentifier(
            "1.0.8802.1.1.2.1.4.1.1.8"
        );
        static readonly ObjectIdentifier LldpLocalPortId = new ObjectIdentifier(
            "1.0.8802.1.1.2.1.3.7.1.3"
        );
        static readonly ObjectIdentifier LldpRemoteManagementAddress = new ObjectIdentifier(
            "1.0.8802.1.1.2.1.4.2.1.3"
        );
        // RAPID-CITY-MIB extension of lldpRemEntry.  This is the authoritative
        // per-neighbour indication whether a row was learned through LLDP or CDP.
        // Its index is identical to lldpRemEntry (timeMark.localPort.remIndex).
        static readonly ObjectIdentifier RcLldpRemoteProtocolType = new(
            "1.3.6.1.4.1.2272.1.220.1.2.3.1.1"
        );
        static readonly ObjectIdentifier RcLldpRemoteIpAddress = new(
            "1.3.6.1.4.1.2272.1.220.1.2.3.1.2"
        );

        // S5-ETH-MULTISEG-TOPOLOGY-MIB (SONMP).  The enhanced NMM table
        // index is slot.port.subPort.remoteIPv4.segmentId.  The legacy table
        // has the same shape without subPort and is used as a fallback.
        static readonly ObjectIdentifier SonmpEnhancedMacAddress = new ObjectIdentifier(
            "1.3.6.1.4.1.45.1.6.13.2.4.1.6"
        );
        static readonly ObjectIdentifier SonmpLegacyMacAddress = new ObjectIdentifier(
            "1.3.6.1.4.1.45.1.6.13.2.1.1.5"
        );

        // CISCO-CDP-MIB::cdpCacheEntry, indexed by local ifIndex and the
        // neighbor device index.
        static readonly ObjectIdentifier CdpCacheAddress = new(
            "1.3.6.1.4.1.9.9.23.1.2.1.1.4"
        );
        static readonly ObjectIdentifier CdpCacheDeviceId = new(
            "1.3.6.1.4.1.9.9.23.1.2.1.1.6"
        );
        static readonly ObjectIdentifier CdpCacheDevicePort = new(
            "1.3.6.1.4.1.9.9.23.1.2.1.1.7"
        );
        static readonly ObjectIdentifier CdpCachePlatform = new(
            "1.3.6.1.4.1.9.9.23.1.2.1.1.8"
        );
        static readonly ObjectIdentifier CdpCacheCapabilities = new(
            "1.3.6.1.4.1.9.9.23.1.2.1.1.9"
        );
        // RAPID-CITY-MIB::rcLldpPortCdpRemEntry. Kept for compatibility with
        // old saved data, but it must not be used as proof that a neighbour was
        // learned through CDP. Some FabricEngine releases mirror every remote
        // neighbour into this table.
        static readonly ObjectIdentifier RcCdpRemAddress = new(
            "1.3.6.1.4.1.2272.1.220.1.2.2.1.4"
        );
        static readonly ObjectIdentifier RcCdpRemDeviceId = new(
            "1.3.6.1.4.1.2272.1.220.1.2.2.1.7"
        );
        static readonly ObjectIdentifier RcCdpRemPortId = new(
            "1.3.6.1.4.1.2272.1.220.1.2.2.1.8"
        );
        static readonly ObjectIdentifier RcCdpRemPlatform = new(
            "1.3.6.1.4.1.2272.1.220.1.2.2.1.9"
        );
        static readonly ObjectIdentifier RcCdpRemCapabilities = new(
            "1.3.6.1.4.1.2272.1.220.1.2.2.1.10"
        );
        static readonly ObjectIdentifier RcCdpRemSysName = new(
            "1.3.6.1.4.1.2272.1.220.1.2.2.1.11"
        );
        static readonly ObjectIdentifier MltName = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.17.10.1.2"
        );
        static readonly ObjectIdentifier MltPortMembers = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.17.10.1.3"
        );
        static readonly ObjectIdentifier MltIfIndex = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.17.10.1.11"
        );
        static readonly ObjectIdentifier IfName = new ObjectIdentifier("1.3.6.1.2.1.31.1.1.1.1");
        static readonly ObjectIdentifier IfHighSpeed = new ObjectIdentifier(
            "1.3.6.1.2.1.31.1.1.1.15"
        );
        static readonly ObjectIdentifier IfAdminStatus = new ObjectIdentifier(
            "1.3.6.1.2.1.2.2.1.7"
        );
        static readonly ObjectIdentifier IfOperStatus = new ObjectIdentifier("1.3.6.1.2.1.2.2.1.8");
        static readonly ObjectIdentifier Dot3DuplexStatus = new ObjectIdentifier(
            "1.3.6.1.2.1.10.7.2.1.19"
        );
        static readonly ObjectIdentifier RcPortType = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.4.10.1.1.2"
        );
        static readonly ObjectIdentifier Dot1dBasePortIfIndex = new ObjectIdentifier(
            "1.3.6.1.2.1.17.1.4.1.2"
        );
        static readonly ObjectIdentifier Dot1qPortVlanId = new ObjectIdentifier(
            "1.3.6.1.2.1.17.7.1.4.5.1.1"
        );
        static readonly ObjectIdentifier RcVlanPortType = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.3.3.1.4"
        );
        static readonly ObjectIdentifier RcVlanPortDefaultVlan = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.3.3.1.7"
        );
        static readonly ObjectIdentifier RcVlanPortPerformTagging = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.3.3.1.8"
        );
        static readonly ObjectIdentifier RcVlanPortVlanIdList = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.3.3.1.21"
        );
        static readonly ObjectIdentifier RcVlanPortUntaggedVlanIds = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.3.3.1.24"
        );

        // rapid_city.mib: rcPortAutoSense disable(1), enable(2).
        static readonly ObjectIdentifier RcPortAutoSenseStatus = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.4.10.1.1.130"
        );
        static readonly ObjectIdentifier RcPortAutoSenseState = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.4.10.1.1.134"
        );
        static readonly ObjectIdentifier PoeDetectionStatus = new ObjectIdentifier(
            "1.3.6.1.2.1.105.1.1.1.6"
        );

        // AVAYA-FABRIC-ATTACH-MIB lives below SynOptics bayStackMibs.46
        // (enterprises.45.5.46), not below the Rapid-City enterprise tree.
        static readonly ObjectIdentifier FabricAttachPortState = new ObjectIdentifier(
            "1.3.6.1.4.1.45.5.46.1.6.1.2"
        );
        static readonly ObjectIdentifier FabricAttachDiscoveredIfIndex = new ObjectIdentifier(
            "1.3.6.1.4.1.45.5.46.1.11.1.1"
        );
        static readonly ObjectIdentifier FabricAttachAssignmentState = new(
            "1.3.6.1.4.1.45.5.46.1.5.1.4"
        );
        static readonly ObjectIdentifier FabricAttachAssignmentOrigin = new(
            "1.3.6.1.4.1.45.5.46.1.5.1.6"
        );
        static readonly ObjectIdentifier FabricAttachElementType = new(
            "1.3.6.1.4.1.45.5.46.1.11.1.2"
        );
        static readonly ObjectIdentifier FabricAttachElementVlan = new(
            "1.3.6.1.4.1.45.5.46.1.11.1.3"
        );
        static readonly ObjectIdentifier FabricAttachElementId = new(
            "1.3.6.1.4.1.45.5.46.1.11.1.4"
        );
        static readonly ObjectIdentifier FabricAttachElementState = new(
            "1.3.6.1.4.1.45.5.46.1.11.1.5"
        );
        static readonly ObjectIdentifier FabricAttachElementAuthentication = new(
            "1.3.6.1.4.1.45.5.46.1.11.1.6"
        );
        static readonly ObjectIdentifier FabricAttachElementTrunk = new(
            "1.3.6.1.4.1.45.5.46.1.11.1.7"
        );
        static readonly ObjectIdentifier FabricAttachElementOperAuthentication = new(
            "1.3.6.1.4.1.45.5.46.1.11.1.8"
        );
        static readonly ObjectIdentifier FabricAttachAssignmentOperAuthentication = new(
            "1.3.6.1.4.1.45.5.46.1.11.1.9"
        );

        // RC-ISIS-MIB: an entry exists only for an operational IS-IS
        // adjacency.  Its value is the physical ifIndex of that adjacency.
        static readonly ObjectIdentifier IsisAdjacencyIfIndex = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.63.10.1.4"
        );
        static readonly ObjectIdentifier IsisAdjacencyHostName = new(
            "1.3.6.1.4.1.2272.1.63.10.1.3"
        );
        static readonly ObjectIdentifier IsisAdjacencyParallelActive = new(
            "1.3.6.1.4.1.2272.1.63.10.1.5"
        );
        static readonly ObjectIdentifier IsisCircuitNumUpAdj = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.63.2.1.10"
        );
        static readonly ObjectIdentifier IsisCircuitOperState = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.63.2.1.8"
        );
        // ISIS-MIB: complete adjacency state table. Its index is
        // <circuit-index>.<adjacency-index>, identical to rcIsisAdjTable.
        static readonly ObjectIdentifier IsisStandardCircuitIfIndex = new(
            "1.3.6.1.2.1.138.1.3.2.1.2"
        );
        static readonly ObjectIdentifier IsisStandardAdjacencyState = new(
            "1.3.6.1.2.1.138.1.6.1.1.2"
        );
        static readonly ObjectIdentifier IsisStandardAdjacencySystemId = new(
            "1.3.6.1.2.1.138.1.6.1.1.6"
        );
        // ISIS-MIB::isisISAdjAreaAddress. The index is
        // <circuit-index>.<adjacency-index>.<area-address-index>. Unlike the
        // vendor context counters this identifies the area advertised by each
        // individual adjacency and therefore also works on multi-area BNs.
        static readonly ObjectIdentifier IsisStandardAdjacencyAreaAddress = new(
            "1.3.6.1.2.1.138.1.6.2.1.2"
        );

        // RC-ISIS-MIB: active ISIS logical interfaces represent Fabric Extend
        // overlay tunnels. The table index is the logical-interface id.
        static readonly ObjectIdentifier FabricExtendIfIndex = new("1.3.6.1.4.1.2272.1.63.26.1.2");
        static readonly ObjectIdentifier FabricExtendSourceAddress = new("1.3.6.1.4.1.2272.1.63.1.17.0");
        static readonly ObjectIdentifier FabricExtendType = new("1.3.6.1.4.1.2272.1.63.26.1.3");
        static readonly ObjectIdentifier FabricExtendDestination = new("1.3.6.1.4.1.2272.1.63.26.1.4");
        static readonly ObjectIdentifier FabricExtendDestinationIfIndex = new("1.3.6.1.4.1.2272.1.63.26.1.5");
        static readonly ObjectIdentifier FabricExtendPrimaryVlan = new("1.3.6.1.4.1.2272.1.63.26.1.7");
        static readonly ObjectIdentifier FabricExtendName = new("1.3.6.1.4.1.2272.1.63.26.1.8");
        static readonly ObjectIdentifier FabricExtendRowStatus = new("1.3.6.1.4.1.2272.1.63.26.1.9");
        static readonly ObjectIdentifier FabricExtendCircuitIndex = new("1.3.6.1.4.1.2272.1.63.26.1.10");
        static readonly ObjectIdentifier FabricExtendIpsec = new("1.3.6.1.4.1.2272.1.63.26.1.14");
        static readonly ObjectIdentifier FabricExtendMtu = new("1.3.6.1.4.1.2272.1.63.26.1.17");
        // Newer VOSS releases expose additional operational values after the
        // original RC-ISIS-MIB columns. In particular, the per-tunnel source
        // address and effective MTU are returned here even when the older MTU
        // object is absent.
        static readonly ObjectIdentifier FabricExtendEntrySourceAddress = new("1.3.6.1.4.1.2272.1.63.26.1.31");
        static readonly ObjectIdentifier FabricExtendEffectiveMtu = new("1.3.6.1.4.1.2272.1.63.26.1.33");

        // RAPID-CITY-MIB: rcVirtualIst below rcMgmt.211.
        static readonly ObjectIdentifier VirtualIstSessionStatus = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.211.1.0"
        );
        static readonly ObjectIdentifier VirtualIstPeerIp = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.211.2.0"
        );
        static readonly ObjectIdentifier VirtualIstVlanId = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.211.3.0"
        );
        static readonly ObjectIdentifier RcVlanIfIndex = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.3.2.1.6"
        );
        static readonly ObjectIdentifier RcVlanPlsbIsid = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.3.2.1.61"
        );
        static readonly ObjectIdentifier IpAddressIfIndex = new ObjectIdentifier(
            "1.3.6.1.2.1.4.20.1.2"
        );

        // ISIS-MIB (RFC 4444): isisManAreaAddrExistState. The area address is
        // encoded in the instance suffix: <length>.<area octets>.
        static readonly ObjectIdentifier IsisManualAreaState = new ObjectIdentifier(
            "1.3.6.1.2.1.138.1.1.2.1.2"
        );

        // ISIS-MIB: operational union of locally configured and learned areas.
        // Some Fabric Engine releases expose this table, but not the writable
        // manual-area state table above.
        static readonly ObjectIdentifier IsisAreaAddress = new ObjectIdentifier(
            "1.3.6.1.2.1.138.1.1.3.1.1"
        );

        // Older Avaya implementation of the same ISIS MIB below experimental.37.
        static readonly ObjectIdentifier AvayaIsisManualAreaState = new ObjectIdentifier(
            "1.3.6.1.3.37.1.1.2.1.2"
        );

        static readonly ObjectIdentifier AvayaIsisAreaAddress = new ObjectIdentifier(
            "1.3.6.1.3.37.1.1.3.1.1"
        );

        // RC-ISIS-MIB: rcIsisDynamicallyLearnedArea below rcMgmt.63.1.24.
        static readonly ObjectIdentifier RcIsisDynamicallyLearnedArea = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.63.1.24.0"
        );

        // RAPID-CITY-MIB: rcIsisGlobalMAOperState. States 3 and 4 indicate an
        // operational Multi-Area / IS-IS Area Boundary node.
        static readonly ObjectIdentifier RcIsisGlobalMultiAreaOperState = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.63.1.31.0"
        );

        // RAPID-CITY-MIB: rcIsisMultiAreaGlobalAreaName. This scalar is
        // context-specific: the default SNMPv3 context contains the home-area
        // name and isisRemoteArea contains the remote/backbone-area name.
        static readonly ObjectIdentifier RcIsisMultiAreaGlobalAreaName = new ObjectIdentifier(
            "1.3.6.1.4.1.2272.1.63.29.1.4.0"
        );

        public static async Task<List<SnmpDiscoveredDevice>> DiscoverAsync(
            IEnumerable<IPAddress> addresses,
            IList<SnmpProfile> profiles,
            IProgress<string> progress,
            CancellationToken token,
            int maxDepth = int.MaxValue,
            ISet<string> excludedDeviceClasses = null,
            IReadOnlyDictionary<string, string> preferredProfileIds = null,
            string connectionRoute = null,
            ISet<string> excludedAddresses = null,
            bool includeForwardingDatabase = false
        )
        {
            var runId = Guid.NewGuid().ToString("N")[..8];
            var excludedAddressSet = new HashSet<string>(
                excludedAddresses ?? new HashSet<string>(),
                StringComparer.OrdinalIgnoreCase
            );
#if !NETOPS_RELAY
            var seedList = (addresses ?? Array.Empty<IPAddress>())
                .Where(address => !excludedAddressSet.Contains(address.ToString()))
                .ToList();
            var relay = ResolveDiscoveryRelay(seedList, connectionRoute);
            if (relay != null)
            {
                AppendDiscoveryLog(runId, $"Relay discovery started. Relay={relay.Name}; Seeds={string.Join(",", seedList)}; Route={connectionRoute}; UDP port=161");
                try
                {
                    var relayDevices = await RelaySnmpOperations.DiscoverAsync(relay, new NetOps.Relay.Protocol.DiscoveryOperation { Seeds = seedList.Select(address => address.ToString()).ToArray(), Profiles = profiles.ToList(), MaxDepth = maxDepth, ExcludedDeviceClasses = excludedDeviceClasses?.ToArray() ?? Array.Empty<string>(), ExcludedAddresses = excludedAddressSet.ToArray(), PreferredProfileIds = preferredProfileIds?.ToDictionary(x => x.Key, x => x.Value) ?? new Dictionary<string, string>(), IncludeForwardingDatabase = includeForwardingDatabase }, progress, token);
                    relayDevices.RemoveAll(device => excludedAddressSet.Contains(device.Address));
                    foreach (var device in relayDevices)
                    {
                        device.LldpLinks.RemoveAll(link => !string.IsNullOrWhiteSpace(link.Address) && excludedAddressSet.Contains(link.Address));
                        device.LldpNeighborAddresses.RemoveAll(address => excludedAddressSet.Contains(address));
                    }
                    AppendDiscoveryLog(runId, $"Relay discovery completed. Devices={relayDevices.Count}");
                    return relayDevices;
                }
                catch (Exception ex)
                {
                    AppendDiscoveryLog(runId, $"Relay discovery failed. Category={ex.GetType().Name}; Message={ex.Message.Replace(Environment.NewLine, " ")}");
                    throw;
                }
            }
#endif
            void Log(string message) => AppendDiscoveryLog(runId, message);
            var debugLogging = AppSettings.Load().TopologyDiscoveryDebugLogging;
            var activeProfiles = SnmpProfileSelection.ForDiscovery(profiles ?? Array.Empty<SnmpProfile>(), preferredProfileIds);
            var seedAddresses = (addresses ?? Array.Empty<IPAddress>())
                .Where(address => !excludedAddressSet.Contains(address.ToString()))
                .Distinct()
                .ToList();
            maxDepth = Math.Max(0, maxDepth);
            var excludedClasses = new HashSet<string>(
                excludedDeviceClasses ?? new HashSet<string>(),
                StringComparer.OrdinalIgnoreCase
            );
            Log(
                "Discovery started. Seeds="
                    + string.Join(",", seedAddresses)
                    + "; Profiles="
                    + string.Join(
                        ", ",
                        activeProfiles.Select(x =>
                            $"{x.Name} ({x.Version}, {x.SecurityLevel})"
                        )
                    )
                    + "; MaxDepth="
                    + (maxDepth == int.MaxValue ? "Unlimited" : maxDepth.ToString())
                    + "; ExcludedClasses="
                    + (excludedClasses.Count == 0 ? "None" : string.Join(",", excludedClasses.OrderBy(x => x)))
                    + "; ExcludedAddresses="
                    + (excludedAddressSet.Count == 0 ? "None" : string.Join(",", excludedAddressSet.OrderBy(x => x)))
                    + "; DebugLogging="
                    + debugLogging
            );
            var found = new ConcurrentDictionary<string, SnmpDiscoveredDevice>(
                StringComparer.OrdinalIgnoreCase
            );
            var visited = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
            var pending = new Queue<(IPAddress Address, int Depth)>(
                seedAddresses.Select(address => (address, 0))
            );
            var completed = 0;
            var snmpResponding = 0;
            var lldpCandidates = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
            while (pending.Count > 0 && visited.Count < 1024)
            {
                token.ThrowIfCancellationRequested();
                var batch = new List<(IPAddress Address, int Depth)>();
                while (pending.Count > 0 && batch.Count <
#if NETOPS_RELAY
                    RelaySnmpGuard.MaxParallel
#else
                    64
#endif
                    )
                {
                    var next = pending.Dequeue();
                    if (!excludedAddressSet.Contains(next.Address.ToString())
                        && visited.TryAdd(next.Address.ToString(), 0))
                        batch.Add(next);
                }
                var results = await Task.WhenAll(
                    batch.Select(async entry =>
                    {
                        var address = entry.Address;
                        var device = await QueryWithProfilesAsync(
                            address,
                            activeProfiles,
                            progress,
                            token,
                            Log,
                            debugLogging,
                            preferredProfileIds != null && preferredProfileIds.TryGetValue(address.ToString(), out var preferredId) ? preferredId : null
                        );
                        var done = Interlocked.Increment(ref completed);
                        if (device != null)
                        {
                            Interlocked.Increment(ref snmpResponding);
                            foreach (var link in device.LldpLinks)
                            {
                                var key = !string.IsNullOrWhiteSpace(link.Address)
                                    ? link.Address
                                    : link.Name;
                                if (!string.IsNullOrWhiteSpace(key)
                                    && (string.IsNullOrWhiteSpace(link.Address) || !excludedAddressSet.Contains(link.Address)))
                                    lldpCandidates.TryAdd(key, 0);
                            }
                        }
                        progress?.Report(
                            $"STATS|{done}|{snmpResponding}|{lldpCandidates.Count}|{pending.Count}"
                        );
                        return (Device: device, Depth: entry.Depth);
                    })
                );
                foreach (var resultEntry in results.Where(x => x.Device != null))
                {
                    var device = resultEntry.Device;
                    var depth = resultEntry.Depth;
                    var deviceClass = ClassifyForDiscovery(device);
                    if (excludedClasses.Contains(deviceClass))
                    {
                        Log($"Device excluded: {device.Address}; Depth={depth}; Class={deviceClass}; Name={device.Name}");
                        continue;
                    }
                    found[device.Address] = device;
                    Log(
                        $"Device accepted: {device.Address}; Depth={depth}; Name={device.Name}; Profile={device.MatchedSnmpProfileName}; LLDP links={device.LldpLinks.Count}"
                    );
                    if (depth >= maxDepth)
                    {
                        if (device.LldpNeighborAddresses.Count > 0)
                            Log($"Depth limit reached: {device.Address}; Depth={depth}; Neighbors not queued={device.LldpNeighborAddresses.Count}");
                        continue;
                    }
                    var fabricExtendEndpoints = device.LldpLinks
                        .Where(link => string.Equals(
                            link.LinkTechnology,
                            "FabricExtend",
                            StringComparison.OrdinalIgnoreCase))
                        .Select(link => link.Address)
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    foreach (var neighbor in device.LldpNeighborAddresses)
                    {
                        if (!IPAddress.TryParse(neighbor, out var address)
                            || fabricExtendEndpoints.Contains(neighbor)
                            || excludedAddressSet.Contains(neighbor)
                            || visited.ContainsKey(neighbor)
                            || visited.Count + pending.Count >= 1024)
                            continue;
                        var advertisedLinks = device.LldpLinks
                            .Where(link => string.Equals(
                                link.Address,
                                neighbor,
                                StringComparison.OrdinalIgnoreCase))
                            .ToList();
                        if (advertisedLinks.Count > 0)
                        {
                            var advertisedClasses = advertisedLinks
                                .Select(ClassifyLldpLinkForDiscovery)
                                .Distinct(StringComparer.OrdinalIgnoreCase)
                                .ToList();
                            // LLDP already provides everything required to draw a
                            // confidently identified leaf. Querying every AP,
                            // phone or workstation with every SNMP profile adds
                            // seconds of timeouts without discovering another
                            // branch. The LLDP fallback is still created below.
                            if (advertisedLinks.All(IsConfidentDiscoveryLeaf)
                                || (advertisedClasses.Count > 0
                                    && advertisedClasses.All(excludedClasses.Contains)))
                            {
                                Log(
                                    $"Neighbor SNMP skipped: Source={device.Address}; Address={neighbor}; "
                                    + $"Class={string.Join(",", advertisedClasses)}; Reason=LLDP leaf or excluded class"
                                );
                                continue;
                            }
                        }
#if NETOPS_RELAY
                        try { RelaySnmpGuard.RequireAddress(address); }
                        catch (UnauthorizedAccessException)
                        {
                            // LLDP commonly advertises management addresses outside the
                            // site's Relay allowlist. Keep the neighbor visible, but never
                            // let it abort discovery of the permitted network.
                            continue;
                        }
#endif
                        pending.Enqueue((address, depth + 1));
                    }
                }
            }
            // A neighbor must remain visible even when it does not answer SNMP itself.
            // This is common for access points, firewalls, or devices using a different
            // community. Previously those LLDP entries were silently omitted from the map.
            var result = found.Values.ToList();
            var knownAddresses = new HashSet<string>(
                result.Select(x => x.Address).Where(x => !string.IsNullOrWhiteSpace(x)),
                StringComparer.OrdinalIgnoreCase
            );
            var knownNames = new HashSet<string>(
                result.Select(x => x.Name).Where(x => !string.IsNullOrWhiteSpace(x)),
                StringComparer.OrdinalIgnoreCase
            );
            foreach (var device in result)
            {
                device.LldpLinks.RemoveAll(link => !string.IsNullOrWhiteSpace(link.Address) && excludedAddressSet.Contains(link.Address));
                device.LldpNeighborAddresses.RemoveAll(address => excludedAddressSet.Contains(address));
            }
            var lldpObservations = result
                .SelectMany(owner =>
                    owner.LldpLinks.Select(link => new { Owner = owner, Link = link })
                )
                .ToList();
            foreach (var observation in lldpObservations)
            {
                var owner = observation.Owner;
                var link = observation.Link;
                if (
                    string.IsNullOrWhiteSpace(link.Name)
                    && string.IsNullOrWhiteSpace(link.Address)
                )
                {
                    var sourceName = string.IsNullOrWhiteSpace(owner.Name)
                        ? owner.Address
                        : owner.Name;
                    var sourcePort = string.IsNullOrWhiteSpace(link.LocalPort)
                        ? "unknown port"
                        : link.LocalPort;
                    link.Name = $"Unknown LLDP neighbor · {sourceName} · {sourcePort}";
                }
                var hasAddress = !string.IsNullOrWhiteSpace(link.Address);
                var existingByAddress = hasAddress
                    ? result.FirstOrDefault(x =>
                        string.Equals(x.Address, link.Address, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(
                            x.FabricExtendSourceAddress,
                            link.Address,
                            StringComparison.OrdinalIgnoreCase
                        ))
                    : null;
                var existingByName = !string.IsNullOrWhiteSpace(link.Name)
                    ? result.FirstOrDefault(x =>
                        string.Equals(x.Name, link.Name, StringComparison.OrdinalIgnoreCase)
                        && LldpNeighborIdentity.ChassisIdsCompatible(x.LldpChassisId, link.ChassisId, x.Name, link.Name))
                    : null;
                var existing = existingByAddress ?? existingByName;
                if (existing != null)
                {
                    // A device can answer SNMP while the selected view exposes only
                    // partial system data. Enrich those incomplete records with the
                    // name, model and capabilities advertised by its LLDP peers.
                    if (string.IsNullOrWhiteSpace(existing.Address) && hasAddress)
                        existing.Address = link.Address;
                    else if (
                        existingByAddress == null
                        && existingByName == existing
                        && hasAddress
                        && !string.Equals(existing.Address, link.Address, StringComparison.OrdinalIgnoreCase)
                        && (link.DiscoverySource ?? "").IndexOf(
                            "LLDP",
                            StringComparison.OrdinalIgnoreCase
                        ) >= 0
                    )
                    {
                        // SONMP frequently advertises a topology or vIST-facing IP.
                        // When LLDP identifies the same sysName and supplies a
                        // management address, that address is the one users can
                        // reliably use for polling, terminal access and NetOps.
                        var replacedAddress = existing.Address;
                        if (!string.IsNullOrWhiteSpace(replacedAddress)
                            && !existing.ManagementAddressAliases.Contains(
                                replacedAddress,
                                StringComparer.OrdinalIgnoreCase
                            ))
                            existing.ManagementAddressAliases.Add(replacedAddress);
                        existing.Address = link.Address;
                        Log(
                            $"Management address corrected from LLDP: Name={existing.Name}; Previous={replacedAddress}; Management={existing.Address}; Source={owner.Address}; LocalPort={link.LocalPort}"
                        );
                    }
                    if ((string.IsNullOrWhiteSpace(existing.Name) || existing.Name == existing.Address)
                        && !string.IsNullOrWhiteSpace(link.Name))
                        existing.Name = link.Name;
                    if (string.IsNullOrWhiteSpace(existing.LldpChassisId)
                        && !string.IsNullOrWhiteSpace(link.ChassisId))
                        existing.LldpChassisId = link.ChassisId;
                    if ((string.IsNullOrWhiteSpace(existing.SoftwareVersion)
                            || existing.SoftwareVersion.Equals("Unknown device", StringComparison.OrdinalIgnoreCase))
                        && !string.IsNullOrWhiteSpace(link.Description))
                        existing.SoftwareVersion = link.Description;
                    var classificationCapabilities = GetClassificationCapabilities(link);
                    if (!string.IsNullOrWhiteSpace(classificationCapabilities))
                        existing.LldpCapabilities = MergeCapabilities(
                            existing.LldpCapabilities,
                            classificationCapabilities
                        );
                    var inferredType = InferNeighborType(existing.Name, existing.SoftwareVersion, existing.LldpCapabilities);
                    if (!inferredType.Equals("LLDP neighbor", StringComparison.OrdinalIgnoreCase)
                        || string.IsNullOrWhiteSpace(existing.Description)
                        || existing.Description.Equals("Unknown device", StringComparison.OrdinalIgnoreCase))
                        existing.Description = inferredType;
                    continue;
                }
                var fallback = new SnmpDiscoveredDevice
                    {
                        Address = link.Address ?? "",
                        Name = string.IsNullOrWhiteSpace(link.Name)
                            ? (link.Address ?? "Unknown LLDP neighbor")
                            : link.Name,
                        Description = string.Equals(link.LinkTechnology, "FabricExtend", StringComparison.OrdinalIgnoreCase)
                            ? "Fabric Extend endpoint"
                            : InferNeighborType(
                                link.Name,
                                link.Description,
                                GetClassificationCapabilities(link)
                            ),
                        SoftwareVersion = link.Description ?? "",
                        Location = "",
                        LldpCapabilities = GetClassificationCapabilities(link) ?? "",
                        LldpChassisId = link.ChassisId,
                    };
                var fallbackClass = ClassifyForDiscovery(fallback);
                if (excludedClasses.Contains(fallbackClass))
                {
                    Log($"LLDP fallback excluded: Source={owner.Address}; LocalPort={link.LocalPort}; Class={fallbackClass}; Name={fallback.Name}; Address={fallback.Address}");
                    continue;
                }
                result.Add(fallback);
                Log(
                    $"LLDP fallback created: Source={owner.Address}; LocalPort={link.LocalPort}; Name={link.Name}; Address={link.Address}; Description={link.Description}; AvailableCapabilities={link.AvailableCapabilities}; EnabledCapabilities={link.EnabledCapabilities}; ClassificationCapabilities={GetClassificationCapabilities(link)}"
                );
                if (hasAddress)
                    knownAddresses.Add(link.Address);
                if (!string.IsNullOrWhiteSpace(link.Name))
                    knownNames.Add(link.Name);
            }
            if (includeForwardingDatabase)
            {
                foreach (var device in result.Where(item => item.SnmpReadable))
                {
                    var profile = activeProfiles.FirstOrDefault(item => string.Equals(item.Id, device.MatchedSnmpProfileId, StringComparison.OrdinalIgnoreCase))
                        ?? activeProfiles.FirstOrDefault(item => string.Equals(item.Name, device.MatchedSnmpProfileName, StringComparison.OrdinalIgnoreCase));
                    if (profile == null || !IPAddress.TryParse(device.Address, out var address)) continue;
                    try { device.ForwardingDatabase = ReadForwardingDatabase(new SnmpSession(address, profile), device, Log); device.ForwardingDatabaseRead = true; }
                    catch (Exception ex) { Log($"Forwarding database read failed: Target={device.Address}; Error={ex.GetType().Name}: {ex.Message}"); }
                }
            }
            ReconcileRemoteAreaLinks(result, Log);
            Log(
                $"Discovery completed. SNMP devices={result.Count(x => x.SnmpReadable)}; LLDP fallbacks={result.Count(x => !x.SnmpReadable)}; Total={result.Count}"
            );
            progress?.Report(
                $"FINALSTATS|{completed}|{result.Count}|{result.Count(x => x.SnmpReadable)}|{result.Count(x => !x.SnmpReadable)}|{result.Sum(x => x.LldpLinks.Count)}"
            );
            return result.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

#if !NETOPS_RELAY
        internal static RelayProfile ResolveDiscoveryRelay(IEnumerable<IPAddress> addresses, string connectionRoute)
        {
            if (!string.IsNullOrWhiteSpace(connectionRoute)
                && !string.Equals(connectionRoute, "Default", StringComparison.OrdinalIgnoreCase))
                return RelayRouteResolver.ResolveRoute(connectionRoute);

            var routes = (addresses ?? Array.Empty<IPAddress>())
                .Select(address => RelayOperationContext.Resolve(address.ToString()))
                .ToList();
            if (routes.Select(route => route?.Id ?? "Direct").Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
                throw new InvalidOperationException("Run topology discovery separately for each connection route.");
            return routes.FirstOrDefault();
        }
#endif

        static List<SnmpForwardingEntry> ReadForwardingDatabase(
            SnmpSession session,
            SnmpDiscoveredDevice device,
            Action<string> log)
        {
            const string qBridgePortOid = "1.3.6.1.2.1.17.7.1.2.2.1.2";
            const string qBridgeFdbIdOid = "1.3.6.1.2.1.17.7.1.4.2.1.3";
            const string bridgePortOid = "1.3.6.1.2.1.17.4.3.1.2";
            const string bridgePortIfIndexOid = "1.3.6.1.2.1.17.1.4.1.2";
            const string tpStatusOid = "1.3.6.1.4.1.2272.1.14.20.1.3";
            const string tpPortOid = "1.3.6.1.4.1.2272.1.14.20.1.4";
            const string tpCvidOid = "1.3.6.1.4.1.2272.1.14.20.1.9";
            const string isidStatusOid = "1.3.6.1.4.1.2272.1.14.23.1.3";
            const string isidPortOid = "1.3.6.1.4.1.2272.1.14.23.1.4";
            const string isidRemoteOid = "1.3.6.1.4.1.2272.1.14.23.1.8";
            const string isidCvidOid = "1.3.6.1.4.1.2272.1.14.23.1.9";

            List<Variable> Walk(string oid, string name)
            {
                try
                {
                    var values = new List<Variable>();
                    session.Walk(new ObjectIdentifier(oid), values);
                    return values;
                }
                catch (Exception ex)
                {
                    log?.Invoke($"Optional forwarding table unavailable: Target={device.Address}; Table={name}; Error={ex.GetType().Name}: {ex.Message}");
                    return new List<Variable>();
                }
            }
            static int[] Suffix(Variable value, string root)
            {
                var oid = value.Id.ToString().Trim('.').Split('.');
                var prefix = root.Trim('.').Split('.');
                return oid.Skip(prefix.Length).Select(part => int.TryParse(part, out var number) ? number : -1).ToArray();
            }
            static string Instance(Variable value, string root) => string.Join('.', Suffix(value, root));
            static int Number(Variable value) => int.TryParse(value.Data?.ToString(), out var number) ? number : 0;
            static string Mac(int[] suffix)
            {
                if (suffix.Length < 6) return null;
                var bytes = suffix.Skip(suffix.Length - 6).ToArray();
                return bytes.All(value => value >= 0 && value <= 255)
                    ? string.Join(":", bytes.Select(value => value.ToString("X2")))
                    : null;
            }
            static string FdbStatus(Variable value)
            {
                var raw = value?.Data?.ToString()?.Trim();
                return raw switch
                {
                    "1" => "Other",
                    "2" => "Invalid",
                    "3" => "Learned",
                    "4" => "Self",
                    "5" => "Management",
                    _ => string.IsNullOrWhiteSpace(raw) ? "Unknown" : raw
                };
            }

            var entries = new List<SnmpForwardingEntry>();
            var bridgeToIfIndex = Walk(bridgePortIfIndexOid, "BRIDGE port mapping")
                .Where(row => Suffix(row, bridgePortIfIndexOid).Length > 0)
                .GroupBy(row => Suffix(row, bridgePortIfIndexOid)[0])
                .ToDictionary(group => group.Key, group => Number(group.First()));
            var vlanByFdbId = Walk(qBridgeFdbIdOid, "Q-BRIDGE FDB/VLAN mapping")
                .Select(row => new { Vlan = Suffix(row, qBridgeFdbIdOid).FirstOrDefault(), FdbId = Number(row) })
                .Where(row => row.Vlan > 0 && row.FdbId > 0)
                .GroupBy(row => row.FdbId).ToDictionary(group => group.Key, group => group.First().Vlan);
            string PortName(int ifIndex) => device.Interfaces?.FirstOrDefault(item => item.Index == ifIndex)?.Name ?? (ifIndex > 0 ? "ifIndex " + ifIndex : "—");
            void Add(string mac, int ifIndex, int? vlan, int? isid, string source, string status = null, string remote = null)
            {
                if (string.IsNullOrWhiteSpace(mac) || ifIndex <= 0) return;
                entries.Add(new SnmpForwardingEntry { MacAddress = mac, IfIndex = ifIndex, Port = PortName(ifIndex), Vlan = vlan > 0 ? vlan : null, Isid = isid > 0 ? isid : null, Source = source, Status = status, RemoteSystem = remote });
            }

            foreach (var row in Walk(qBridgePortOid, "Q-BRIDGE FDB"))
            {
                var suffix = Suffix(row, qBridgePortOid); var bridgePort = Number(row);
                if (!bridgeToIfIndex.TryGetValue(bridgePort, out var ifIndex)) continue;
                var fdbId = suffix.Length > 6 ? suffix[^7] : 0;
                vlanByFdbId.TryGetValue(fdbId, out var vlan);
                if (vlan <= 0) vlan = fdbId;
                Add(Mac(suffix), ifIndex, vlan, null, "Q-BRIDGE", "Learned");
            }
            foreach (var row in Walk(bridgePortOid, "BRIDGE FDB"))
            {
                var bridgePort = Number(row);
                if (bridgeToIfIndex.TryGetValue(bridgePort, out var ifIndex)) Add(Mac(Suffix(row, bridgePortOid)), ifIndex, null, null, "BRIDGE", "Learned");
            }

            void AddFabricRows(string statusOid, string portOid, string cvidOid, string remoteOid, string source, bool isidTable)
            {
                var ports = Walk(portOid, source + " ports").GroupBy(row => Instance(row, portOid)).ToDictionary(group => group.Key, group => Number(group.First()));
                var vlans = Walk(cvidOid, source + " VLANs").GroupBy(row => Instance(row, cvidOid)).ToDictionary(group => group.Key, group => Number(group.First()));
                var remotes = string.IsNullOrWhiteSpace(remoteOid) ? new Dictionary<string, string>() : Walk(remoteOid, source + " remote systems").GroupBy(row => Instance(row, remoteOid)).ToDictionary(group => group.Key, group => group.First().Data?.ToString());
                foreach (var row in Walk(statusOid, source))
                {
                    var key = Instance(row, statusOid); var suffix = Suffix(row, statusOid);
                    if (!ports.TryGetValue(key, out var ifIndex)) continue;
                    vlans.TryGetValue(key, out var vlan); remotes.TryGetValue(key, out var remote);
                    var serviceId = suffix.Length > 6 ? suffix[^7] : 0;
                    if (!isidTable && vlan <= 0) vlan = serviceId;
                    Add(Mac(suffix), ifIndex, vlan, isidTable ? serviceId : null, source, FdbStatus(row), remote);
                }
            }
            AddFabricRows(tpStatusOid, tpPortOid, tpCvidOid, null, "Fabric Engine FDB", false);
            AddFabricRows(isidStatusOid, isidPortOid, isidCvidOid, isidRemoteOid, "I-SID MAC", true);

            var result = entries
                .GroupBy(item => $"{item.MacAddress}|{item.IfIndex}|{item.Vlan}|{item.Isid}", StringComparer.OrdinalIgnoreCase)
                .Select(group =>
                {
                    var item = group.First();
                    item.Source = string.Join(" + ", group.Select(entry => entry.Source)
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(value => value.Equals("Q-BRIDGE", StringComparison.OrdinalIgnoreCase) ? 0
                            : value.Equals("BRIDGE", StringComparison.OrdinalIgnoreCase) ? 1
                            : value.Equals("Fabric Engine FDB", StringComparison.OrdinalIgnoreCase) ? 2 : 3));
                    item.Status = string.Join(" + ", group.Select(entry => entry.Status)
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                        .Distinct(StringComparer.OrdinalIgnoreCase));
                    item.RemoteSystem = string.Join(", ", group.Select(entry => entry.RemoteSystem)
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                        .Distinct(StringComparer.OrdinalIgnoreCase));
                    return item;
                })
                .OrderBy(item => System.Text.RegularExpressions.Regex.Replace(
                    item.Port ?? "", @"\d+",
                    match => int.TryParse(match.Value, out var number) ? number.ToString("D8") : match.Value),
                    StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Vlan ?? int.MaxValue)
                .ThenBy(item => item.Isid ?? int.MaxValue)
                .ThenBy(item => item.MacAddress, StringComparer.OrdinalIgnoreCase)
                .ToList();
            log?.Invoke($"Forwarding database read: Target={device.Address}; Entries={result.Count}; I-SID={result.Count(item => item.Isid.HasValue)}");
            return result;
        }

        static void ReconcileRemoteAreaLinks(
            IList<SnmpDiscoveredDevice> devices,
            Action<string> log)
        {
            if (devices == null || devices.Count == 0)
                return;

            SnmpDiscoveredDevice FindPeer(SnmpNeighborLink link)
            {
                if (link == null) return null;
                if (!string.IsNullOrWhiteSpace(link.Address))
                {
                    var byAddress = devices.FirstOrDefault(device =>
                        string.Equals(device.Address, link.Address, StringComparison.OrdinalIgnoreCase)
                        || (device.ManagementAddressAliases ?? new List<string>()).Contains(
                            link.Address,
                            StringComparer.OrdinalIgnoreCase));
                    if (byAddress != null) return byAddress;
                }
                return string.IsNullOrWhiteSpace(link.Name)
                    ? null
                    : devices.FirstOrDefault(device =>
                        string.Equals(device.Name, link.Name, StringComparison.OrdinalIgnoreCase));
            }

            foreach (var device in devices.Where(device => device != null && device.SnmpReadable))
            {
                if (string.IsNullOrWhiteSpace(device.IsisArea))
                    continue;
                foreach (var link in (device.LldpLinks ?? new List<SnmpNeighborLink>())
                    .Where(link => link != null
                        && !string.Equals(link.LinkTechnology, "FabricExtend", StringComparison.OrdinalIgnoreCase)))
                {
                    var peer = FindPeer(link);
                    if (peer == null
                        || string.IsNullOrWhiteSpace(peer.IsisArea)
                        || string.Equals(device.IsisArea, peer.IsisArea, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var hasRemoteAreaEvidence = (device.IsisRemoteAreas ?? new List<string>())
                        .Contains(peer.IsisArea, StringComparer.OrdinalIgnoreCase)
                        || (device.IsisAdjacencies ?? new List<SnmpIsisAdjacencyInfo>()).Any(adjacency =>
                            string.Equals(adjacency.Scope, "Remote", StringComparison.OrdinalIgnoreCase)
                            && string.Equals(adjacency.LocalPort, link.LocalPort, StringComparison.OrdinalIgnoreCase)
                            && (string.Equals(adjacency.Neighbor, peer.Name, StringComparison.OrdinalIgnoreCase)
                                || string.Equals(adjacency.Neighbor, peer.Address, StringComparison.OrdinalIgnoreCase)));
                    if (!hasRemoteAreaEvidence)
                        continue;

                    link.LinkTechnology = "FabricConnect";
                    var evidence = "Remote IS-IS area " + peer.IsisArea;
                    link.AutoSenseStatus = string.IsNullOrWhiteSpace(link.AutoSenseStatus)
                        ? evidence
                        : link.AutoSenseStatus.IndexOf(evidence, StringComparison.OrdinalIgnoreCase) >= 0
                            ? link.AutoSenseStatus
                            : link.AutoSenseStatus + " · " + evidence;
                    if (!device.IsisRemoteAreas.Contains(peer.IsisArea, StringComparer.OrdinalIgnoreCase))
                        device.IsisRemoteAreas.Add(peer.IsisArea);
                    device.IsisAreaBoundary = true;
                    if (string.IsNullOrWhiteSpace(device.IsisAreaBoundaryRole)
                        || device.IsisAreaBoundaryRole.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
                        device.IsisAreaBoundaryRole = "Area boundary";

                    var portInfo = (device.Interfaces ?? new List<SnmpInterfaceInfo>())
                        .FirstOrDefault(port => string.Equals(
                            port.Name,
                            link.LocalPort,
                            StringComparison.OrdinalIgnoreCase));
                    var alreadyPresent = (device.IsisAdjacencies ?? new List<SnmpIsisAdjacencyInfo>())
                        .Any(adjacency =>
                            string.Equals(adjacency.Scope, "Remote", StringComparison.OrdinalIgnoreCase)
                            && string.Equals(adjacency.LocalPort, link.LocalPort, StringComparison.OrdinalIgnoreCase)
                            && (string.Equals(adjacency.Neighbor, peer.Name, StringComparison.OrdinalIgnoreCase)
                                || string.Equals(adjacency.Neighbor, peer.Address, StringComparison.OrdinalIgnoreCase)));
                    if (!alreadyPresent)
                    {
                        device.IsisAdjacencies.Add(new SnmpIsisAdjacencyInfo
                        {
                            Scope = "Remote",
                            AdjacencyId = "area-link:" + (link.LocalPort ?? "unknown"),
                            LocalPort = string.IsNullOrWhiteSpace(link.LocalPort) ? "Unknown" : link.LocalPort,
                            IfIndex = portInfo?.Index ?? 0,
                            Neighbor = string.IsNullOrWhiteSpace(peer.Name) ? peer.Address : peer.Name,
                            State = string.Equals(link.OperationalStatus, "Down", StringComparison.OrdinalIgnoreCase)
                                ? "Down" : "Up",
                            Active = "Yes",
                            Path = "Active",
                        });
                    }
                    log?.Invoke(
                        $"Remote-area link reconciled: Device={device.Name}; LocalArea={device.IsisArea}; LocalPort={link.LocalPort}; Peer={peer.Name}; RemoteArea={peer.IsisArea}; Type=FabricConnect");
                }

                var home = device.IsisAdjacencies.Count(adjacency =>
                    string.Equals(adjacency.Scope, "Home", StringComparison.OrdinalIgnoreCase));
                var remote = device.IsisAdjacencies.Count(adjacency =>
                    string.Equals(adjacency.Scope, "Remote", StringComparison.OrdinalIgnoreCase));
                device.IsisHomeAdjacencyCount = home;
                device.IsisRemoteAdjacencyCount = remote;
                device.IsisAdjacencyCount = home + remote;
            }
        }

        static string ClassifyForDiscovery(SnmpDiscoveredDevice device)
        {
            if (device == null)
                return "Unknown";

            // Do not let incomplete LLDP capability data downgrade network
            // infrastructure to an endpoint. VOSS can return an empty local
            // LLDP capability set even though the vendor tables below were
            // read successfully. A configured vIST or MLT inventory is
            // definitive switch evidence and must win over the generic
            // SNMP-readable endpoint fallback.
            if (device.VirtualIstUp
                || !string.IsNullOrWhiteSpace(device.VirtualIstPeerIp)
                || !string.IsNullOrWhiteSpace(device.VirtualIstLocalIp)
                || device.VirtualIstVlanId.HasValue
                || device.VirtualIstIsid.HasValue
                || (device.MltGroups?.Count ?? 0) > 0)
                return "Switch";

            var inferred = InferNeighborType(
                device.Name,
                string.Join(" ", device.Description ?? "", device.SoftwareVersion ?? ""),
                device.LldpCapabilities
            );
            if (inferred == "Switch") return "Switch";
            if (inferred == "Access Point") return "AccessPoint";
            if (inferred == "Firewall") return "Firewall";
            if (inferred == "Phone") return "Phone";
            if (inferred == "Endpoint") return "Endpoint";

            var value = string.Join(" ", device.Name ?? "", device.Description ?? "", device.SoftwareVersion ?? "")
                .ToLowerInvariant();
            if (value.Contains("site engine") || value.Contains("siteengine")
                || value.Contains("access control") || value.Contains("analytics")
                || value.Contains("nac") || value.Contains("network management")
                || value.Contains("server"))
                return "Server";
            if (device.SnmpReadable && !value.Contains("unknown") && !value.Contains("lldp neighbor"))
                return "Endpoint";
            return "Unknown";
        }

        static string ClassifyLldpLinkForDiscovery(SnmpNeighborLink link)
        {
            if (link == null)
                return "Unknown";
            var inferred = InferNeighborType(
                link.Name,
                link.Description,
                GetClassificationCapabilities(link)
            );
            return inferred switch
            {
                "Switch" => "Switch",
                "Access Point" => "AccessPoint",
                "Firewall" => "Firewall",
                "Phone" => "Phone",
                "Endpoint" => "Endpoint",
                _ => "Unknown",
            };
        }

        static bool IsConfidentDiscoveryLeaf(SnmpNeighborLink link)
        {
            if (link == null
                || string.Equals(link.LinkTechnology, "FabricExtend", StringComparison.OrdinalIgnoreCase))
                return false;
            var deviceClass = ClassifyLldpLinkForDiscovery(link);
            if (deviceClass != "AccessPoint" && deviceClass != "Phone" && deviceClass != "Endpoint")
                return false;
            var capabilities = GetClassificationCapabilities(link) ?? "";
            return !(capabilities.Contains("Bridge", StringComparison.OrdinalIgnoreCase)
                && capabilities.Contains("Router", StringComparison.OrdinalIgnoreCase));
        }

        static async Task<SnmpDiscoveredDevice> QueryWithProfilesAsync(
            IPAddress address,
            IList<SnmpProfile> profiles,
            IProgress<string> progress,
            CancellationToken token,
            Action<string> log,
            bool debugLogging,
            string preferredProfileId = null
        )
        {
            if (profiles.Count == 0)
                return null;
            SnmpDiscoveredDevice best = null;
            var bestScore = -1;
            var orderedProfiles = SnmpProfileSelection.ForTarget(profiles, preferredProfileId);
            var preferredProfileAvailable = false;
            if (!string.IsNullOrWhiteSpace(preferredProfileId))
            {
                var preferred = orderedProfiles.FirstOrDefault(profile => string.Equals(profile.Id, preferredProfileId, StringComparison.OrdinalIgnoreCase));
                if (preferred != null)
                {
                    preferredProfileAvailable = true;
                    log?.Invoke($"Known session profile prioritized: Target={address}; Profile={preferred.Name}");
                    orderedProfiles.Remove(preferred);
                    orderedProfiles.Insert(0, preferred);
                }
            }
            for (var index = 0; index < orderedProfiles.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var isAssignedProfile = index == 0
                    && preferredProfileAvailable
                    && string.Equals(
                        orderedProfiles[index].Id,
                        preferredProfileId,
                        StringComparison.OrdinalIgnoreCase
                    );
                if (isAssignedProfile)
                    progress?.Report(
                        $"Using assigned SNMP profile: {orderedProfiles[index].Name} on {address}"
                    );
                else if (preferredProfileAvailable)
                    progress?.Report(
                        $"Trying fallback SNMP profile {index}/{Math.Max(1, orderedProfiles.Count - 1)}: {orderedProfiles[index].Name} on {address}"
                    );
                else
                    progress?.Report(
                        $"Trying SNMP profile {index + 1}/{orderedProfiles.Count}: {orderedProfiles[index].Name} on {address}"
                    );
                var device = await QueryProfileIsolatedAsync(
                    address,
                    orderedProfiles[index],
                    index,
                    orderedProfiles.Count,
                    progress,
                    token,
                    log,
                    debugLogging
                );
                if (device == null)
                    continue;
                var score = DiscoveryQualityScore(device);
                log?.Invoke(
                    $"Profile result evaluated: Target={address}; Profile={orderedProfiles[index].Name}; Quality={score}; Name={device.Name}; LLDP links={device.LldpLinks?.Count ?? 0}"
                );
                if (index == 0 && preferredProfileAvailable
                    && string.Equals(orderedProfiles[index].Id, preferredProfileId, StringComparison.OrdinalIgnoreCase))
                {
                    log?.Invoke($"Known session profile accepted without testing remaining profiles: Target={address}; Profile={orderedProfiles[index].Name}");
                    return device;
                }
                var discoveredClass = ClassifyForDiscovery(device);
                if ((device.LldpLinks?.Count ?? 0) > 0
                    || discoveredClass == "AccessPoint"
                    || discoveredClass == "Phone"
                    || discoveredClass == "Endpoint"
                    || discoveredClass == "Firewall"
                    || discoveredClass == "Server")
                {
                    log?.Invoke(
                        $"First sufficient SNMP profile accepted: Target={address}; Profile={orderedProfiles[index].Name}; Class={discoveredClass}; LLDP links={device.LldpLinks?.Count ?? 0}"
                    );
                    return device;
                }
                if (score > bestScore)
                {
                    best = device;
                    bestScore = score;
                }
            }
            if (best != null)
                log?.Invoke(
                    $"Best profile selected: Target={address}; Profile={best.MatchedSnmpProfileName}; Quality={bestScore}; LLDP links={best.LldpLinks?.Count ?? 0}"
                );
            return best;
        }

        static int DiscoveryQualityScore(SnmpDiscoveredDevice device)
        {
            if (device == null) return -1;
            var score = 1;
            if (!string.IsNullOrWhiteSpace(device.Name)
                && !string.Equals(device.Name, device.Address, StringComparison.OrdinalIgnoreCase)) score += 20;
            if (!string.IsNullOrWhiteSpace(device.Description)
                && !device.Description.Equals("Unknown device", StringComparison.OrdinalIgnoreCase)) score += 15;
            if (!string.IsNullOrWhiteSpace(device.SoftwareVersion)) score += 10;
            if (!string.IsNullOrWhiteSpace(device.Location)) score += 4;
            score += Math.Min(500, (device.LldpLinks?.Count ?? 0) * 25);
            score += Math.Min(80, (device.LldpNeighborAddresses?.Count ?? 0) * 8);
            score += Math.Min(60, (device.MltGroups?.Count ?? 0) * 10);
            if (!string.IsNullOrWhiteSpace(device.IsisArea)) score += 5;
            if (!string.IsNullOrWhiteSpace(device.VirtualIstPeerIp)) score += 5;
            return score;
        }

        static async Task<SnmpDiscoveredDevice> QueryProfileIsolatedAsync(
            IPAddress address,
            SnmpProfile profile,
            int profileIndex,
            int profileCount,
            IProgress<string> progress,
            CancellationToken userToken,
            Action<string> log,
            bool debugLogging
        )
        {
            log?.Invoke(
                $"Profile attempt started: Target={address}; Profile={profile.Name}; Version={profile.Version}; Security={profile.SecurityLevel}"
            );
            using var attemptCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                userToken
            );
            // SNMPv3 requires an engine-discovery exchange before the actual GET.
            // Keep this timeout independent per credential and long enough for both steps.
            attemptCancellation.CancelAfter(TimeSpan.FromMilliseconds(SnmpProfileTimeoutMilliseconds));
            try
            {
                SnmpDiscoveredDevice device = null;
                for (var attempt = 1; attempt <= 2; attempt++)
                {
                    // SNMPv3 engine discovery and several library walks are
                    // synchronous. Run the complete attempt on the worker pool so
                    // one unreachable target cannot serialize an entire batch.
                    device = await Task.Run(
                        () => QueryAsync(address, profile, attemptCancellation.Token, log, debugLogging),
                        attemptCancellation.Token
                    );
                    var incomplete = device != null
                        && string.Equals(device.Name, device.Address, StringComparison.OrdinalIgnoreCase)
                        && (device.LldpLinks?.Count ?? 0) == 0;
                    if (device != null && !incomplete)
                        break;
                    // A completely silent target is not retried with the same
                    // credential. Other enabled profiles are still attempted.
                    if (device == null)
                        break;
                    if (attempt < 2)
                        log?.Invoke(
                            $"Profile attempt will be retried: Target={address}; Profile={profile.Name}; Reason={(device == null ? "timeout or no response" : "incomplete system/topology data")}"
                        );
                }
                if (device != null)
                {
                    device.MatchedSnmpProfileName = profile.Name;
                    device.MatchedSnmpProfileId = profile.Id;
                    log?.Invoke(
                        $"Profile attempt returned valid system data: Target={address}; Profile={profile.Name}"
                    );
                }
                else
                    log?.Invoke(
                        $"Profile attempt returned no valid system data: Target={address}; Profile={profile.Name}"
                    );
                return device;
            }
            catch (OperationCanceledException) when (!userToken.IsCancellationRequested)
            {
                log?.Invoke(
                    $"Profile attempt timed out: Target={address}; Profile={profile.Name}"
                );
                return null;
            }
        }

        static string MergeCapabilities(string first, string second) =>
            string.Join(
                ", ",
                (first ?? "")
                    .Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Concat((second ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                    .Select(x => x.Trim())
                    .Where(x => x.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
            );

        static async Task<SnmpDiscoveredDevice> QueryAsync(
            IPAddress address,
            SnmpProfile profile,
            CancellationToken token,
            Action<string> log = null,
            bool debugLogging = false
        )
        {
            var variables = new List<Variable>
            {
                new Variable(SysDescr),
                new Variable(SysName),
                new Variable(SysLocation),
                new Variable(SysUpTime),
                new Variable(SysObjectId),
            };
            try
            {
                var session = new SnmpSession(address, profile);
                var getTask = session.GetAsync(variables, token);
                var response = await getTask.WaitAsync(TimeSpan.FromMilliseconds(SnmpRequestTimeoutMilliseconds), token);
                string Value(int index) =>
                    response.Count > index ? response[index].Data.ToString() : "";
                var description = Value(0);
                var systemName = Value(1);
                if (!IsUsableSnmpValue(description) && !IsUsableSnmpValue(systemName))
                    return null;
                var usableDescription = IsUsableSnmpValue(description) && description.Any(char.IsLetter);
                var result = new SnmpDiscoveredDevice
                {
                    Address = address.ToString(),
                    Description = DeviceModelNormalizer.FromSnmp(
                        usableDescription ? description : "", Value(4)
                    ),
                    // sysDescr normally contains both the hardware platform and
                    // the software release (for example
                    // "VSP-4900-12MXU-12XE (9.4.1.0)").  Do not store that
                    // complete platform description in the software field.
                    SoftwareVersion = usableDescription
                        ? SoftwareVersionFromDescription(description)
                        : "",
                    Name = IsUsableSnmpValue(systemName) ? systemName : address.ToString(),
                    Location = IsUsableSnmpValue(Value(2)) ? Value(2) : "",
                    Uptime = IsUsableSnmpValue(Value(3)) ? Value(3) : "",
                    SnmpReadable = true,
                };
                if (string.IsNullOrWhiteSpace(result.Name))
                    result.Name = result.Address;
                result.IsisArea = ReadIsisArea(session);
                result.IsisAreaName = ReadIsisAreaName(session);
                if (!string.IsNullOrWhiteSpace(result.IsisArea)
                    && !string.IsNullOrWhiteSpace(result.IsisAreaName))
                    result.IsisAreaNames[result.IsisArea] = result.IsisAreaName;
                ReadIsisAreaBoundary(session, result);
                // VOSS exposes the backbone/remote area in a separate SNMPv3
                // context. Some versions do not reliably expose the multi-area
                // operational-state scalar, so probe the context independently.
                if (session.SupportsContexts) try
                {
                    var remoteSession = session.WithContext("isisRemoteArea");
                    var remoteArea = ReadIsisArea(remoteSession)
                        ?? ReadDynamicallyLearnedArea(remoteSession);
                    var remoteAreaName = ReadIsisAreaName(remoteSession);
                    if (!string.IsNullOrWhiteSpace(remoteArea)
                        && !string.Equals(remoteArea, result.IsisArea, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!result.IsisRemoteAreas.Contains(remoteArea, StringComparer.OrdinalIgnoreCase))
                            result.IsisRemoteAreas.Add(remoteArea);
                        result.IsisAreaBoundary = true;
                        if (string.IsNullOrWhiteSpace(result.IsisAreaBoundaryRole)
                            || result.IsisAreaBoundaryRole.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
                            result.IsisAreaBoundaryRole = "Area boundary";
                        if (!string.IsNullOrWhiteSpace(remoteAreaName))
                            result.IsisAreaNames[remoteArea] = remoteAreaName;
                    }
                }
                catch { }
                if (!string.IsNullOrWhiteSpace(result.IsisArea) || result.IsisAreaBoundary)
                    ReadIsisAdjacencyCounts(session, result);
                try
                {
                    var vistVariables = new List<Variable>
                    {
                        new Variable(VirtualIstSessionStatus),
                        new Variable(VirtualIstPeerIp),
                        new Variable(VirtualIstVlanId),
                    };
                    var vist = await session
                        .GetAsync(vistVariables, token)
                        .WaitAsync(TimeSpan.FromMilliseconds(SnmpRequestTimeoutMilliseconds), token);
                    var status = vist.Count > 0 ? vist[0].Data.ToString() : "";
                    var peer = vist.Count > 1 ? vist[1].Data.ToString() : "";
                    var vlan = vist.Count > 2 ? vist[2].Data.ToString() : "";
                    result.VirtualIstUp = status == "1";
                    if (
                        IPAddress.TryParse(peer, out var peerAddress)
                        && !peerAddress.Equals(IPAddress.Any)
                        && peer != "0.0.0.0"
                    )
                        result.VirtualIstPeerIp = peer;
                    if (int.TryParse(vlan, out var vlanId) && vlanId > 0)
                    {
                        result.VirtualIstVlanId = vlanId;
                        ReadVirtualIstVlanIdentity(session, result, vlanId);
                    }
                }
                catch (Exception ex)
                {
                    log?.Invoke(
                        $"Optional vIST query failed: Target={address}; Profile={profile.Name}; Error={ex.GetType().Name}: {ex.Message}"
                    );
                }
                try
                {
                    var neighbors = new List<Variable>();
                    session.Walk(LldpRemoteName, neighbors);
                    result.LldpNeighbors = neighbors
                        .Select(x => x.Data.ToString())
                        .Where(x => !string.IsNullOrWhiteSpace(x))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    var remotePorts = new List<Variable>();
                    var remoteChassisIds = new List<Variable>();
                    var remotePortDescriptions = new List<Variable>();
                    var localPorts = new List<Variable>();
                    var remoteDescriptions = new List<Variable>();
                    var remoteAvailableCapabilities = new List<Variable>();
                    var remoteEnabledCapabilities = new List<Variable>();
                    session.Walk(LldpRemotePortId, remotePorts);
                    session.Walk(LldpRemoteChassisId, remoteChassisIds);
                    session.Walk(LldpRemotePortDescription, remotePortDescriptions);
                    session.Walk(LldpLocalPortId, localPorts);
                    session.Walk(LldpRemoteDescription, remoteDescriptions);
                    session.Walk(LldpRemoteAvailableCapabilities, remoteAvailableCapabilities);
                    session.Walk(LldpRemoteEnabledCapabilities, remoteEnabledCapabilities);
                    var managementAddresses = new List<Variable>();
                    session.Walk(LldpRemoteManagementAddress, managementAddresses);
                    var remoteProtocolTypes = new List<Variable>();
                    var remoteExtendedAddresses = new List<Variable>();
                    session.Walk(RcLldpRemoteProtocolType, remoteProtocolTypes);
                    session.Walk(RcLldpRemoteIpAddress, remoteExtendedAddresses);
                    result.LldpNeighborAddresses = managementAddresses
                        .Select(x => AddressFromLldpIndex(x.Id.ToString()))
                        .Where(x => x != null)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    var localPortMap = localPorts
                        .GroupBy(x => LastOidPart(x.Id.ToString()))
                        .Where(x => x.Key != null)
                        .ToDictionary(x => x.Key, x => FormatLldpPortIdentifier(x.First().Data));
                    var remotePortMap = remotePorts
                        .GroupBy(x => RemoteEntryKey(x.Id.ToString(), LldpRemotePortId.ToString()))
                        .Where(x => x.Key != null)
                        .ToDictionary(x => x.Key, x => FormatLldpPortIdentifier(x.First().Data));
                    var chassisIdMap = remoteChassisIds
                        .GroupBy(x => RemoteEntryKey(x.Id.ToString(), LldpRemoteChassisId.ToString()))
                        .Where(x => x.Key != null)
                        .ToDictionary(x => x.Key, x => FormatSnmpIdentifier(x.First().Data));
                    var remotePortDescriptionMap = remotePortDescriptions
                        .GroupBy(x => RemoteEntryKey(x.Id.ToString(), LldpRemotePortDescription.ToString()))
                        .Where(x => x.Key != null)
                        .ToDictionary(x => x.Key, x => FormatLldpPortIdentifier(x.First().Data));
                    var descriptionMap = remoteDescriptions
                        .GroupBy(x =>
                            RemoteEntryKey(x.Id.ToString(), LldpRemoteDescription.ToString())
                        )
                        .Where(x => x.Key != null)
                        .ToDictionary(x => x.Key, x => x.First().Data.ToString());
                    var availableCapabilityMap = remoteAvailableCapabilities
                        .GroupBy(x => RemoteEntryKey(x.Id.ToString(), LldpRemoteAvailableCapabilities.ToString()))
                        .Where(x => x.Key != null)
                        .ToDictionary(x => x.Key, x => FormatLldpCapabilities(x.First().Data));
                    var enabledCapabilityMap = remoteEnabledCapabilities
                        .GroupBy(x => RemoteEntryKey(x.Id.ToString(), LldpRemoteEnabledCapabilities.ToString()))
                        .Where(x => x.Key != null)
                        .ToDictionary(x => x.Key, x => FormatLldpCapabilities(x.First().Data));
                    var capabilityMap = availableCapabilityMap.Keys
                        .Concat(enabledCapabilityMap.Keys)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(
                            key => key,
                            key => MergeCapabilities(
                                availableCapabilityMap.TryGetValue(key, out var available) ? available : null,
                                enabledCapabilityMap.TryGetValue(key, out var enabled) ? enabled : null
                            ),
                            StringComparer.OrdinalIgnoreCase
                        );
                    var addressMap = managementAddresses
                        .Select(x => new
                        {
                            Key = ManagementEntryKey(
                                x.Id.ToString(),
                                LldpRemoteManagementAddress.ToString()
                            ),
                            Address = AddressFromLldpIndex(x.Id.ToString()),
                        })
                        .Where(x => x.Key != null
                            && x.Address != null
                            && !string.Equals(x.Address, "0.0.0.0", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(x.Address, "::", StringComparison.OrdinalIgnoreCase))
                        .GroupBy(x => x.Key)
                        .ToDictionary(x => x.Key, x => x.First().Address);
                    var extendedAddressMap = remoteExtendedAddresses
                        .Select(x => new
                        {
                            Key = RemoteEntryKey(x.Id.ToString(), RcLldpRemoteIpAddress.ToString()),
                            Address = CdpAddress(x.Data),
                        })
                        .Where(x => x.Key != null
                            && x.Address != null
                            && !string.Equals(x.Address, "0.0.0.0", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(x.Address, "::", StringComparison.OrdinalIgnoreCase))
                        .GroupBy(x => x.Key)
                        .ToDictionary(x => x.Key, x => x.First().Address);
                    var protocolMap = remoteProtocolTypes
                        .Select(x => new
                        {
                            Key = RemoteEntryKey(x.Id.ToString(), RcLldpRemoteProtocolType.ToString()),
                            Protocol = SnmpInteger(x.Data) == 2 ? "CDP" : "LLDP",
                        })
                        .Where(x => x.Key != null)
                        .GroupBy(x => x.Key)
                        .ToDictionary(x => x.Key, x => x.First().Protocol);
                    var discoveredLinks = neighbors
                        .Select(variable =>
                        {
                            var key = RemoteEntryKey(
                                variable.Id.ToString(),
                                LldpRemoteName.ToString()
                            );
                            var localIndex = key?.Split('.').Skip(1).FirstOrDefault();
                            return new SnmpNeighborLink
                            {
                                Name = variable.Data.ToString(),
                                ChassisId = key != null
                                    && chassisIdMap.TryGetValue(key, out var chassisId)
                                        ? chassisId
                                        : null,
                                Address =
                                    key != null
                                    && addressMap.TryGetValue(key, out var remoteAddress)
                                        ? remoteAddress
                                        : key != null
                                          && extendedAddressMap.TryGetValue(key, out var extendedAddress)
                                            ? extendedAddress
                                        : null,
                                Description =
                                    key != null
                                    && descriptionMap.TryGetValue(key, out var remoteDescription)
                                        ? remoteDescription
                                        : null,
                                Capabilities =
                                    key != null
                                    && capabilityMap.TryGetValue(key, out var capabilities)
                                        ? capabilities
                                        : null,
                                AvailableCapabilities =
                                    key != null
                                    && availableCapabilityMap.TryGetValue(key, out var availableCapabilities)
                                        ? availableCapabilities
                                        : null,
                                EnabledCapabilities =
                                    key != null
                                    && enabledCapabilityMap.TryGetValue(key, out var enabledCapabilities)
                                        ? enabledCapabilities
                                        : null,
                                LocalPort =
                                    localIndex != null
                                    && localPortMap.TryGetValue(localIndex, out var localPort)
                                        ? localPort
                                        : localIndex,
                                RemotePort =
                                    key != null
                                    && remotePortMap.TryGetValue(key, out var remotePort)
                                    && !string.IsNullOrWhiteSpace(remotePort)
                                        ? remotePort
                                        : key != null
                                          && remotePortDescriptionMap.TryGetValue(key, out var remotePortDescription)
                                          && !string.IsNullOrWhiteSpace(remotePortDescription)
                                            ? remotePortDescription
                                        : null,
                                DiscoverySource =
                                    key != null && protocolMap.TryGetValue(key, out var protocol)
                                        ? protocol
                                        : "LLDP",
                            };
                        })
                        .ToList();
                    result.LldpLinks = ConsolidateNeighbourObservations(discoveredLinks, log, result.Address);
                    PopulateSonmpLinks(session, result, log);
                    PopulateCdpLinks(session, result, log);
                    var mltNames = new List<Variable>();
                    var mltMembers = new List<Variable>();
                    session.Walk(MltName, mltNames);
                    session.Walk(MltPortMembers, mltMembers);
                    var namesById = mltNames
                        .Select(x => new
                        {
                            Id = LastOidNumber(x.Id.ToString()),
                            Name = x.Data.ToString(),
                        })
                        .Where(x => x.Id.HasValue)
                        .ToDictionary(x => x.Id.Value, x => x.Name);
                    foreach (var member in mltMembers)
                    {
                        var id = LastOidNumber(member.Id.ToString());
                        if (!id.HasValue || member.Data is not OctetString bitmap)
                            continue;
                        var group = new SnmpMltGroup
                        {
                            Id = id.Value,
                            Name = namesById.TryGetValue(id.Value, out var mltName)
                                ? mltName
                                : "MLT " + id.Value,
                            Ports = BitmapPorts(bitmap.GetRaw()),
                        };
                        if (group.Ports.Count > 0)
                            result.MltGroups.Add(group);
                    }
                    var interfaceNames = new List<Variable>();
                    session.Walk(IfName, interfaceNames);
                    var interfaceIndexByName = interfaceNames
                        .Where(x =>
                            LastOidNumber(x.Id.ToString()).HasValue
                            && !string.IsNullOrWhiteSpace(x.Data.ToString())
                        )
                        .GroupBy(x => x.Data.ToString(), StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(
                            x => x.Key,
                            x => LastOidNumber(x.First().Id.ToString()).Value,
                            StringComparer.OrdinalIgnoreCase
                        );
                    foreach (var link in result.LldpLinks)
                    {
                        var interfaceIndex = interfaceIndexByName.TryGetValue(
                            link.LocalPort ?? "",
                            out var value
                        )
                            ? value
                            : (int?)null;
                        var group = interfaceIndex.HasValue
                            ? result.MltGroups.FirstOrDefault(x =>
                                x.Ports.Contains(interfaceIndex.Value)
                            )
                            : null;
                        if (group != null)
                        {
                            link.MltId = group.Id;
                            link.MltName = group.Name;
                        }
                    }
                    // Read both Home and Remote IS-IS contexts before classifying
                    // physical links. This lets area-boundary NNIs use the complete
                    // adjacency inventory instead of relying on a second best-effort
                    // table walk during port enrichment.
                    ReadIsisAdjacencyDetails(session, result);
                    result.Interfaces = PopulatePortDetails(
                        session,
                        result.LldpLinks,
                        result.MltGroups,
                        result.IsisAdjacencies,
                        result.Description,
                        result.Address,
                        log
                    );
                    ReadFabricAttachDetails(session, result);
                    log?.Invoke(
                        $"Topology data read: Target={address}; LLDP/SONMP links={result.LldpLinks.Count}; MLT groups={result.MltGroups.Count}; Area={result.IsisArea ?? "none"}; AreaName={result.IsisAreaName ?? "none"}; RemoteAreas={(result.IsisRemoteAreas.Count == 0 ? "none" : string.Join(",", result.IsisRemoteAreas))}; Area boundary={(result.IsisAreaBoundary ? result.IsisAreaBoundaryRole : "no")}; IS-IS adjacencies={result.IsisAdjacencies.Count}; Home={result.IsisAdjacencies.Count(item => item.Scope == "Home")}; Remote={result.IsisAdjacencies.Count(item => item.Scope == "Remote")}; FA assignments={result.FabricAttachAssignments.Count}; FA elements={result.FabricAttachElements.Count}; vIST peer={result.VirtualIstPeerIp ?? "none"}; local={result.VirtualIstLocalIp ?? "none"}; VLAN={result.VirtualIstVlanId?.ToString() ?? "none"}; I-SID={result.VirtualIstIsid?.ToString() ?? "none"}"
                    );
                }
                catch (Exception ex)
                {
                    log?.Invoke(
                        $"LLDP/port enrichment failed: Target={address}; Profile={profile.Name}; Error={ex.GetType().Name}: {ex.Message}"
                    );
                }
                try
                {
                    var sourceResponse = await session.GetAsync(
                        new List<Variable> { new Variable(FabricExtendSourceAddress) }, token
                    ).WaitAsync(TimeSpan.FromMilliseconds(SnmpRequestTimeoutMilliseconds), token);
                    var source = sourceResponse.FirstOrDefault()?.Data?.ToString();
                    if (IPAddress.TryParse(source, out var sourceAddress)
                        && !sourceAddress.Equals(IPAddress.Any))
                        result.FabricExtendSourceAddress = sourceAddress.ToString();
                }
                catch { }
                PopulateFabricExtendLinks(session, result, log);
                var fabricExtendCount = result.LldpLinks.Count(link =>
                    string.Equals(link.LinkTechnology, "FabricExtend", StringComparison.OrdinalIgnoreCase));
                if (fabricExtendCount > 0)
                    log?.Invoke($"Fabric Extend summary: Target={address}; Logical tunnels={fabricExtendCount}; Tunnel source={result.FabricExtendSourceAddress ?? "unknown"}");
                if (debugLogging)
                    WriteDetailedDiscoveryDiagnostics(session, result, profile, log);
                return result;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                log?.Invoke(
                    $"SNMP query cancelled or timed out: Target={address}; Profile={profile.Name}"
                );
                throw;
            }
            catch (Exception ex)
            {
                log?.Invoke(
                    $"SNMP query failed: Target={address}; Profile={profile.Name}; Error={ex.GetType().Name}: {ex.Message}"
                );
                return null;
            }
        }

        static void WriteDetailedDiscoveryDiagnostics(
            SnmpSession session,
            SnmpDiscoveredDevice device,
            SnmpProfile profile,
            Action<string> log
        )
        {
            if (device == null || log == null) return;
            static string Clean(string value) => string.IsNullOrWhiteSpace(value)
                ? "none"
                : value.Replace("\r", " ").Replace("\n", " ").Trim();
            log($"DEBUG DEVICE: Address={Clean(device.Address)}; Name={Clean(device.Name)}; Description={Clean(device.Description)}; Software={Clean(device.SoftwareVersion)}; Location={Clean(device.Location)}; Uptime={Clean(device.Uptime)}; SNMPProfile={Clean(profile?.Name)}; Capabilities={Clean(device.LldpCapabilities)}");
            log($"DEBUG AREA: Address={Clean(device.Address)}; LocalArea={Clean(device.IsisArea)}; Boundary={device.IsisAreaBoundary}; BoundaryRole={Clean(device.IsisAreaBoundaryRole)}; Adjacencies={device.IsisAdjacencyCount?.ToString() ?? "unknown"}; HomeAdjacencies={device.IsisHomeAdjacencyCount?.ToString() ?? "unknown"}; RemoteAdjacencies={device.IsisRemoteAdjacencyCount?.ToString() ?? "unknown"}");
            log($"DEBUG VIST: Address={Clean(device.Address)}; Up={device.VirtualIstUp}; LocalIP={Clean(device.VirtualIstLocalIp)}; PeerIP={Clean(device.VirtualIstPeerIp)}; VLAN={device.VirtualIstVlanId?.ToString() ?? "none"}; ISID={device.VirtualIstIsid?.ToString() ?? "none"}");
            foreach (var group in device.MltGroups ?? new List<SnmpMltGroup>())
                log($"DEBUG MLT: Address={Clean(device.Address)}; Id={group.Id}; Name={Clean(group.Name)}; Members={string.Join(",", group.Ports ?? new List<int>())}");
            foreach (var item in device.Interfaces ?? new List<SnmpInterfaceInfo>())
            {
                log($"DEBUG INTERFACE: Address={Clean(device.Address)}; ifIndex={item.Index}; Name={Clean(item.Name)}; Admin={Clean(item.AdminStatus)}; Oper={Clean(item.OperationalStatus)}; Speed={Clean(item.Speed)}; Duplex={Clean(item.Duplex)}; Media={Clean(item.PortMediaType)}; VLANs={Clean(item.VlanAssignment)}; Tagging={Clean(item.VlanTagging)}; PVID={Clean(item.Pvid)}; UntagPvidOnly={Clean(item.UntagPvidOnly)}; PoE={Clean(item.PoeStatus)}; AutoSense={Clean(item.AutoSenseStatus)}; Neighbor={Clean(item.Neighbor)}; Technology={Clean(item.LinkTechnology)}; MLT={Clean(item.MltName)}");
                if ((item.LinkTechnology ?? "").IndexOf("FabricConnect", StringComparison.OrdinalIgnoreCase) >= 0)
                    log($"DEBUG ISIS ADJACENCY: Address={Clean(device.Address)}; ifIndex={item.Index}; Interface={Clean(item.Name)}; Neighbor={Clean(item.Neighbor)}; State={Clean(item.OperationalStatus)}; AutoSense={Clean(item.AutoSenseStatus)}");
                if ((item.LinkTechnology ?? "").IndexOf("FabricExtend", StringComparison.OrdinalIgnoreCase) >= 0 || (item.OperationalStatus ?? "").IndexOf("logical", StringComparison.OrdinalIgnoreCase) >= 0)
                    log($"DEBUG ISIS LOGICAL INTERFACE: Address={Clean(device.Address)}; ifIndex={item.Index}; Interface={Clean(item.Name)}; State={Clean(item.OperationalStatus)}; Technology={Clean(item.LinkTechnology)}");
            }
            foreach (var link in device.LldpLinks ?? new List<SnmpNeighborLink>())
                log($"DEBUG LINK: Address={Clean(device.Address)}; Source={Clean(link.DiscoverySource)}; LocalPort={Clean(link.LocalPort)}; RemoteName={Clean(link.Name)}; RemoteAddress={Clean(link.Address)}; RemotePort={Clean(link.RemotePort)}; Description={Clean(link.Description)}; AvailableCapabilities={Clean(link.AvailableCapabilities)}; EnabledCapabilities={Clean(link.EnabledCapabilities)}; Admin={Clean(link.AdminStatus)}; Oper={Clean(link.OperationalStatus)}; Speed={Clean(link.Speed)}; Duplex={Clean(link.Duplex)}; PoE={Clean(link.PoeStatus)}; AutoSense={Clean(link.AutoSenseStatus)}; Technology={Clean(link.LinkTechnology)}; MLT={Clean(link.MltName)}; Tunnel={Clean(link.TunnelName)}; TunnelType={Clean(link.TunnelType)}; TunnelVLAN={link.TunnelVlan?.ToString() ?? "none"}; TunnelMTU={link.TunnelMtu?.ToString() ?? "none"}; IPsec={link.TunnelIpsec?.ToString() ?? "none"}");

            var diagnosticTables = new (string Name, ObjectIdentifier Oid)[]
            {
                ("IF-NAME", IfName), ("IF-ADMIN", IfAdminStatus), ("IF-OPER", IfOperStatus),
                ("IF-SPEED", IfHighSpeed), ("ISIS-ADJACENCY", IsisAdjacencyIfIndex),
                ("ISIS-MANUAL-AREA", IsisManualAreaState), ("ISIS-AREA", IsisAreaAddress),
                ("AVAYA-ISIS-MANUAL-AREA", AvayaIsisManualAreaState), ("AVAYA-ISIS-AREA", AvayaIsisAreaAddress),
                ("ISIS-DYNAMIC-REMOTE-AREA", RcIsisDynamicallyLearnedArea), ("ISIS-MULTI-AREA-STATE", RcIsisGlobalMultiAreaOperState),
                ("VIST-SESSION-STATUS", VirtualIstSessionStatus), ("VIST-PEER-IP", VirtualIstPeerIp),
                ("VIST-VLAN", VirtualIstVlanId), ("VLAN-ISID", RcVlanPlsbIsid),
                ("AUTO-SENSE-STATUS", RcPortAutoSenseStatus), ("AUTO-SENSE-STATE", RcPortAutoSenseState),
                ("FABRIC-ATTACH-PORT", FabricAttachPortState), ("FABRIC-ATTACH-DISCOVERED", FabricAttachDiscoveredIfIndex),
                ("MLT-NAME", MltName), ("MLT-MEMBERS", MltPortMembers),
                ("FABRIC-EXTEND-IFINDEX", FabricExtendIfIndex), ("FABRIC-EXTEND-TYPE", FabricExtendType),
                ("FABRIC-EXTEND-DESTINATION", FabricExtendDestination), ("FABRIC-EXTEND-DEST-IFINDEX", FabricExtendDestinationIfIndex),
                ("FABRIC-EXTEND-VLAN", FabricExtendPrimaryVlan), ("FABRIC-EXTEND-NAME", FabricExtendName),
                ("FABRIC-EXTEND-ROW-STATUS", FabricExtendRowStatus), ("FABRIC-EXTEND-IPSEC", FabricExtendIpsec),
                ("FABRIC-EXTEND-MTU", FabricExtendMtu), ("FABRIC-EXTEND-SOURCE", FabricExtendEntrySourceAddress),
                ("FABRIC-EXTEND-EFFECTIVE-MTU", FabricExtendEffectiveMtu)
            };
            foreach (var table in diagnosticTables)
            {
                if (!session.SupportsContexts
                    && (table.Name == "ISIS-DYNAMIC-REMOTE-AREA"
                        || table.Name == "ISIS-MULTI-AREA-STATE"))
                    continue;
                try
                {
                    var rows = new List<Variable>();
                    session.Walk(table.Oid, rows);
                    log($"DEBUG TABLE: Address={Clean(device.Address)}; Table={table.Name}; OID={table.Oid}; Rows={rows.Count}");
                    foreach (var row in rows)
                        log($"DEBUG RAW: Address={Clean(device.Address)}; Table={table.Name}; OID={row.Id}; Type={row.Data?.TypeCode}; Value={Clean(row.Data?.ToString())}");
                }
                catch (Exception ex)
                {
                    log($"DEBUG TABLE ERROR: Address={Clean(device.Address)}; Table={table.Name}; Error={ex.GetType().Name}: {Clean(ex.Message)}");
                }
            }
        }

        static string ReadIsisArea(SnmpSession session)
        {
            string FromTable(ObjectIdentifier root, bool readValue)
            {
                try
                {
                    var rows = new List<Variable>();
                    session.Walk(root, rows, SnmpRequestTimeoutMilliseconds);
                    foreach (var row in rows)
                    {
                        if (readValue)
                        {
                            var value = FormatIsisAreaValue(row.Data);
                            if (!string.IsNullOrWhiteSpace(value))
                                return value;
                        }
                        var suffix = OidSuffix(row.Id.ToString(), root.ToString());
                        var values = (suffix ?? "")
                            .Split('.')
                            .Where(x => byte.TryParse(x, out _))
                            .Select(byte.Parse)
                            .ToArray();
                        if (values.Length < 2)
                            continue;
                        var length = values[0];
                        if (length == 0 || values.Length < length + 1)
                            continue;
                        var area = FormatIsisArea(values.Skip(1).Take(length).ToArray());
                        if (IsPlausibleIsisArea(area))
                            return area;
                    }
                }
                catch { }
                return null;
            }

            var configured =
                FromTable(IsisManualAreaState, false)
                ?? FromTable(AvayaIsisManualAreaState, false);
            return configured;
        }

        static string ReadIsisAreaName(SnmpSession session)
        {
            if (session == null || !session.SupportsContexts)
                return null;
            try
            {
                var response = session.Get(
                    new List<Variable> { new Variable(RcIsisMultiAreaGlobalAreaName) },
                    SnmpRequestTimeoutMilliseconds);
                if (response.Count == 0)
                    return null;
                var value = response[0].Data?.ToString()?.Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(value)
                    || value.Equals("noSuchInstance", StringComparison.OrdinalIgnoreCase)
                    || value.Equals("noSuchObject", StringComparison.OrdinalIgnoreCase)
                    || value.StartsWith("1.3.6.1.", StringComparison.Ordinal))
                    return null;
                return value;
            }
            catch
            {
                return null;
            }
        }

        static string ReadDynamicallyLearnedArea(SnmpSession session)
        {
            if (!session.SupportsContexts)
                return null;
            try
            {
                var response = session.Get(
                    new List<Variable> { new Variable(RcIsisDynamicallyLearnedArea) },
                    SnmpRequestTimeoutMilliseconds
                );
                if (response.Count > 0)
                    return FormatIsisAreaValue(response[0].Data);
            }
            catch { }
            return null;
        }

        static string FormatIsisAreaValue(ISnmpData data)
        {
            if (data == null)
                return null;
            if (data is OctetString octets)
            {
                var bytes = octets.GetRaw();
                if (bytes == null || bytes.Length == 0)
                    return null;
                var text = System.Text.Encoding.ASCII.GetString(bytes).Trim('\0', ' ', '\r', '\n');
                if (text.Length > 0 && text.All(character => char.IsDigit(character) || character == '.'))
                    return IsPlausibleIsisArea(text) ? text : null;
                var formatted = FormatIsisArea(bytes);
                return IsPlausibleIsisArea(formatted) ? formatted : null;
            }

            var displayed = data.ToString()?.Trim();
            return IsPlausibleIsisArea(displayed) ? displayed : null;
        }

        static bool IsPlausibleIsisArea(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || !value.Contains('.'))
                return false;
            var groups = value.Trim().Split('.', StringSplitOptions.RemoveEmptyEntries);
            return groups.Length >= 2
                && groups.All(group => group.Length >= 2
                    && group.Length <= 4
                    && group.All(Uri.IsHexDigit));
        }

        static void ReadVirtualIstVlanIdentity(
            SnmpSession session,
            SnmpDiscoveredDevice device,
            int vlanId
        )
        {
            try
            {
                var isidOid = new ObjectIdentifier(RcVlanPlsbIsid + "." + vlanId);
                var ifIndexOid = new ObjectIdentifier(RcVlanIfIndex + "." + vlanId);
                var response = session.Get(
                    new List<Variable> { new Variable(isidOid), new Variable(ifIndexOid) },
                    SnmpRequestTimeoutMilliseconds
                );
                if (response.Count > 0
                    && int.TryParse(response[0].Data.ToString(), out var isid)
                    && isid > 0)
                    device.VirtualIstIsid = isid;
                if (response.Count < 2
                    || !int.TryParse(response[1].Data.ToString(), out var vlanIfIndex)
                    || vlanIfIndex <= 0)
                    return;
                var addresses = new List<Variable>();
                session.Walk(IpAddressIfIndex, addresses, SnmpRequestTimeoutMilliseconds);
                var localAddress = addresses.FirstOrDefault(variable =>
                    int.TryParse(variable.Data.ToString(), out var addressIfIndex)
                    && addressIfIndex == vlanIfIndex
                );
                var suffix = localAddress == null
                    ? null
                    : OidSuffix(localAddress.Id.ToString(), IpAddressIfIndex.ToString());
                if (IPAddress.TryParse(suffix, out var parsed))
                    device.VirtualIstLocalIp = parsed.ToString();
            }
            catch { }
        }

        static void ReadIsisAreaBoundary(SnmpSession session, SnmpDiscoveredDevice device)
        {
            if (!session.SupportsContexts)
            {
                device.IsisAreaBoundary = false;
                device.IsisAreaBoundaryRole = null;
                return;
            }
            try
            {
                var response = session.Get(
                    new List<Variable> { new Variable(RcIsisGlobalMultiAreaOperState) },
                    SnmpRequestTimeoutMilliseconds
                );
                if (response.Count == 0 || !int.TryParse(response[0].Data.ToString(), out var state))
                    return;
                device.IsisAreaBoundary = state == 3 || state == 4;
                device.IsisAreaBoundaryRole = state switch
                {
                    3 => "Non-designated boundary",
                    4 => "Designated boundary",
                    2 => "Initializing",
                    _ => "Disabled",
                };
            }
            catch
            {
                device.IsisAreaBoundary = false;
                device.IsisAreaBoundaryRole = null;
            }
        }

        static void ReadIsisAdjacencyCounts(SnmpSession session, SnmpDiscoveredDevice device)
        {
            int? ReadCount(SnmpSession source)
            {
                try
                {
                    var values = new List<Variable>();
                    source.Walk(IsisCircuitNumUpAdj, values, SnmpRequestTimeoutMilliseconds);
                    if (values.Count == 0)
                        return null;
                    return values.Sum(value =>
                        int.TryParse(value.Data.ToString(), out var count) ? Math.Max(0, count) : 0);
                }
                catch { return null; }
            }

            var home = ReadCount(session);
            device.IsisHomeAdjacencyCount = home;
            device.IsisAdjacencyCount = home;
            if (!device.IsisAreaBoundary || !session.SupportsContexts)
                return;

            try
            {
                var remote = ReadCount(session.WithContext("isisRemoteArea"));
                device.IsisRemoteAdjacencyCount = remote;
                if (home.HasValue || remote.HasValue)
                    device.IsisAdjacencyCount = (home ?? 0) + (remote ?? 0);
            }
            catch { }
        }

        static void ReadIsisAdjacencyDetails(SnmpSession session, SnmpDiscoveredDevice device)
        {
            var portNames = (device.Interfaces ?? new List<SnmpInterfaceInfo>())
                .Where(port => port != null && port.Index > 0)
                .GroupBy(port => port.Index)
                .ToDictionary(group => group.Key, group => group.First().Name);

            // The regular interface inventory intentionally contains physical ports only.
            // IS-IS, however, can run on logical Fabric Extend interfaces whose ifIndex
            // would otherwise be displayed as "ifIndex 1609".  Merge the complete IF-MIB
            // name table so the adjacency view can show the actual logical interface name.
            try
            {
                var allInterfaceNames = new List<Variable>();
                session.Walk(IfName, allInterfaceNames, SnmpRequestTimeoutMilliseconds);
                foreach (var variable in allInterfaceNames)
                {
                    var index = LastOidNumber(variable.Id.ToString()).GetValueOrDefault();
                    var name = variable.Data.ToString()?.Trim();
                    if (index > 0 && IsUsableSnmpValue(name)) portNames[index] = name;
                }
            }
            catch { }

            // Logical IS-IS adjacencies use interface indexes which are not always
            // present in IF-MIB::ifName. Resolve Fabric Extend and MLT interfaces
            // through their vendor tables so the UI shows their readable names.
            void MergeLogicalInterfaceNames(SnmpSession source)
            {
                void Merge(
                    ObjectIdentifier indexOid,
                    ObjectIdentifier nameOid,
                    Func<string, string> fallback)
                {
                    try
                    {
                        var indexes = new List<Variable>();
                        var names = new List<Variable>();
                        source.Walk(indexOid, indexes, SnmpRequestTimeoutMilliseconds);
                        source.Walk(nameOid, names, SnmpRequestTimeoutMilliseconds);
                        var namesByRow = names
                            .GroupBy(value => TableIndex(value.Id, nameOid), StringComparer.OrdinalIgnoreCase)
                            .ToDictionary(
                                group => group.Key,
                                group => group.First().Data.ToString(),
                                StringComparer.OrdinalIgnoreCase);
                        foreach (var variable in indexes)
                        {
                            if (!int.TryParse(variable.Data.ToString(), out var ifIndex) || ifIndex <= 0)
                                continue;
                            var row = TableIndex(variable.Id, indexOid);
                            namesByRow.TryGetValue(row, out var name);
                            name = IsUsableSnmpValue(name) ? name.Trim() : fallback(row);
                            if (IsUsableSnmpValue(name)) portNames[ifIndex] = name;
                        }
                    }
                    catch { }
                }

                Merge(FabricExtendIfIndex, FabricExtendName, row => "Fabric Extend " + row);
                Merge(MltIfIndex, MltName, row => "MLT " + row);
            }

            MergeLogicalInterfaceNames(session);
            if (device.IsisAreaBoundary && session.SupportsContexts)
            {
                try { MergeLogicalInterfaceNames(session.WithContext("isisRemoteArea")); } catch { }
            }

            void ReadScope(SnmpSession source, string scope)
            {
                var names = new List<Variable>();
                var indexes = new List<Variable>();
                var active = new List<Variable>();
                var states = new List<Variable>();
                var systemIds = new List<Variable>();
                var circuitIfIndexes = new List<Variable>();
                var adjacencyAreas = new List<Variable>();
                void SafeWalk(ObjectIdentifier oid, List<Variable> target)
                {
                    try { source.Walk(oid, target, SnmpRequestTimeoutMilliseconds); } catch { }
                }
                SafeWalk(IsisAdjacencyHostName, names);
                SafeWalk(IsisAdjacencyIfIndex, indexes);
                SafeWalk(IsisAdjacencyParallelActive, active);
                SafeWalk(IsisStandardAdjacencyState, states);
                SafeWalk(IsisStandardAdjacencySystemId, systemIds);
                SafeWalk(IsisStandardCircuitIfIndex, circuitIfIndexes);
                SafeWalk(IsisStandardAdjacencyAreaAddress, adjacencyAreas);

                Dictionary<string, TValue> FirstByIndex<TValue>(
                    IEnumerable<Variable> values,
                    ObjectIdentifier root,
                    Func<Variable, TValue> selector) => values
                    .GroupBy(value => TableIndex(value.Id, root), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(group => group.Key, group => selector(group.First()), StringComparer.OrdinalIgnoreCase);

                var nameMap = FirstByIndex(names, IsisAdjacencyHostName, value => value.Data.ToString());
                var activeMap = FirstByIndex(active, IsisAdjacencyParallelActive, value => value.Data.ToString());
                var ifIndexMap = FirstByIndex(indexes, IsisAdjacencyIfIndex,
                    value => int.TryParse(value.Data.ToString(), out var number) ? number : 0);
                var stateMap = FirstByIndex(states, IsisStandardAdjacencyState,
                    value => IsisAdjacencyStateName(value.Data.ToString()));
                var systemIdMap = FirstByIndex(systemIds, IsisStandardAdjacencySystemId,
                    value => FormatSnmpIdentifier(value.Data));
                var circuitMap = FirstByIndex(circuitIfIndexes, IsisStandardCircuitIfIndex,
                    value => int.TryParse(value.Data.ToString(), out var number) ? number : 0);
                var areaMap = adjacencyAreas
                    .Select(value => new
                    {
                        Parts = TableIndex(value.Id, IsisStandardAdjacencyAreaAddress)
                            .Split('.', StringSplitOptions.RemoveEmptyEntries),
                        Area = FormatIsisAreaValue(value.Data),
                    })
                    .Where(value => value.Parts.Length >= 2 && !string.IsNullOrWhiteSpace(value.Area))
                    .GroupBy(value => value.Parts[0] + "." + value.Parts[1], StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        group => group.Key,
                        group => group.Select(value => value.Area)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList(),
                        StringComparer.OrdinalIgnoreCase);
                var keys = new HashSet<string>(ifIndexMap.Keys, StringComparer.OrdinalIgnoreCase);
                keys.UnionWith(stateMap.Keys);
                foreach (var key in keys)
                {
                    ifIndexMap.TryGetValue(key, out var ifIndex);
                    if (ifIndex <= 0)
                    {
                        var circuitIndex = key.Split('.').FirstOrDefault();
                        if (!string.IsNullOrWhiteSpace(circuitIndex))
                            circuitMap.TryGetValue(circuitIndex, out ifIndex);
                    }
                    activeMap.TryGetValue(key, out var activeValue);
                    stateMap.TryGetValue(key, out var state);
                    nameMap.TryGetValue(key, out var neighborName);
                    systemIdMap.TryGetValue(key, out var systemId);
                    var adjacencyScope = scope;
                    if (session.SupportsContexts && areaMap.TryGetValue(key, out var learnedAreas))
                    {
                        foreach (var learnedArea in learnedAreas.Where(area =>
                            !string.Equals(area, device.IsisArea, StringComparison.OrdinalIgnoreCase)))
                        {
                            adjacencyScope = "Remote";
                            if (!device.IsisRemoteAreas.Contains(learnedArea, StringComparer.OrdinalIgnoreCase))
                                device.IsisRemoteAreas.Add(learnedArea);
                        }
                    }
                    device.IsisAdjacencies.Add(new SnmpIsisAdjacencyInfo
                    {
                        Scope = adjacencyScope,
                        AdjacencyId = key,
                        IfIndex = ifIndex,
                        LocalPort = portNames.TryGetValue(ifIndex, out var port)
                            ? port : ifIndex > 0 ? "ifIndex " + ifIndex : "—",
                        Neighbor = !string.IsNullOrWhiteSpace(neighborName)
                            ? neighborName : !string.IsNullOrWhiteSpace(systemId) ? systemId : "Unknown neighbor",
                        State = string.IsNullOrWhiteSpace(state) ? "Up" : state,
                        Active = activeValue == "1" ? "Yes" : activeValue == "2" ? "No" : "—",
                        Path = activeValue == "1" ? "Active" : activeValue == "2" ? "Backup" : "—",
                    });
                }
            }

            device.IsisAdjacencies.Clear();
            try { ReadScope(session, "Home"); } catch { }
            if (device.IsisAreaBoundary && session.SupportsContexts)
            {
                try { ReadScope(session.WithContext("isisRemoteArea"), "Remote"); } catch { }
            }
            device.IsisAdjacencies = device.IsisAdjacencies
                .GroupBy(item => $"{item.Scope}|{item.AdjacencyId}|{item.IfIndex}|{item.Neighbor}", StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderBy(item => item.Scope, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.LocalPort, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Neighbor, StringComparer.OrdinalIgnoreCase)
                .ToList();
            device.IsisHomeAdjacencyCount = device.IsisAdjacencies.Count(item =>
                string.Equals(item.Scope, "Home", StringComparison.OrdinalIgnoreCase));
            device.IsisRemoteAdjacencyCount = device.IsisAdjacencies.Count(item =>
                string.Equals(item.Scope, "Remote", StringComparison.OrdinalIgnoreCase));
            device.IsisAdjacencyCount = device.IsisAdjacencies.Count;
            if (device.IsisRemoteAdjacencyCount > 0 || device.IsisRemoteAreas.Count > 0)
            {
                device.IsisAreaBoundary = true;
                if (string.IsNullOrWhiteSpace(device.IsisAreaBoundaryRole)
                    || device.IsisAreaBoundaryRole.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
                    device.IsisAreaBoundaryRole = "Area boundary";
            }
        }

        static void ReadFabricAttachDetails(SnmpSession session, SnmpDiscoveredDevice device)
        {
            var portNames = (device.Interfaces ?? new List<SnmpInterfaceInfo>())
                .Where(port => port != null && port.Index > 0)
                .GroupBy(port => port.Index)
                .ToDictionary(group => group.Key, group => group.First().Name);
            List<Variable> Walk(ObjectIdentifier oid)
            {
                var values = new List<Variable>();
                try { session.Walk(oid, values, SnmpRequestTimeoutMilliseconds); } catch { }
                return values;
            }
            Dictionary<string, string> Map(ObjectIdentifier oid) => Walk(oid)
                .GroupBy(value => TableIndex(value.Id, oid), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First().Data.ToString(), StringComparer.OrdinalIgnoreCase);

            device.FabricAttachAssignments.Clear();
            var assignmentOrigin = Map(FabricAttachAssignmentOrigin);
            foreach (var variable in Walk(FabricAttachAssignmentState))
            {
                var key = TableIndex(variable.Id, FabricAttachAssignmentState);
                var parts = key.Split('.').Select(value => int.TryParse(value, out var number) ? number : -1).ToArray();
                if (parts.Length < 3) continue;
                var ifIndex = parts[^3];
                var isid = parts[^2];
                var vlan = parts[^1];
                if (ifIndex <= 0 || isid < 0 || vlan < 0) continue;
                assignmentOrigin.TryGetValue(key, out var origin);
                device.FabricAttachAssignments.Add(new SnmpFabricAttachAssignment
                {
                    IfIndex = ifIndex,
                    Port = portNames.TryGetValue(ifIndex, out var port) ? port : "ifIndex " + ifIndex,
                    Isid = isid,
                    Vlan = vlan,
                    State = variable.Data.ToString() switch
                    {
                        "2" => "Pending", "3" => "Active", "4" => "Rejected", _ => "Other"
                    },
                    Origin = origin switch
                    {
                        "2" => "FA proxy", "3" => "FA client", "4" => "RADIUS client",
                        "5" => "Zero-touch client", _ => "Other"
                    },
                });
            }

            device.FabricAttachElements.Clear();
            var elementTypes = Map(FabricAttachElementType);
            var elementVlans = Map(FabricAttachElementVlan);
            var elementIds = Walk(FabricAttachElementId)
                .GroupBy(value => TableIndex(value.Id, FabricAttachElementId), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => FormatSnmpIdentifier(group.First().Data), StringComparer.OrdinalIgnoreCase);
            var elementStates = Walk(FabricAttachElementState)
                .GroupBy(value => TableIndex(value.Id, FabricAttachElementState), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => FabricAttachElementStateName(group.First().Data),
                    StringComparer.OrdinalIgnoreCase);
            var elementAuthentication = Map(FabricAttachElementAuthentication);
            var elementTrunks = Map(FabricAttachElementTrunk);
            var elementOperAuthentication = Map(FabricAttachElementOperAuthentication);
            var assignmentOperAuthentication = Map(FabricAttachAssignmentOperAuthentication);
            foreach (var entry in elementTypes)
            {
                var parts = entry.Key.Split('.');
                if (parts.Length == 0 || !int.TryParse(parts[^1], out var ifIndex) || ifIndex <= 0)
                    continue;
                elementVlans.TryGetValue(entry.Key, out var vlanValue);
                elementIds.TryGetValue(entry.Key, out var elementId);
                elementStates.TryGetValue(entry.Key, out var state);
                elementAuthentication.TryGetValue(entry.Key, out var authentication);
                elementTrunks.TryGetValue(entry.Key, out var trunk);
                device.FabricAttachElements.Add(new SnmpFabricAttachElement
                {
                    IfIndex = ifIndex,
                    Port = portNames.TryGetValue(ifIndex, out var port) ? port : "ifIndex " + ifIndex,
                    ElementType = FabricAttachElementTypeName(entry.Value),
                    ElementId = string.IsNullOrWhiteSpace(elementId) ? "—" : elementId,
                    Vlan = int.TryParse(vlanValue, out var vlan) && vlan > 0 ? vlan : null,
                    State = string.IsNullOrWhiteSpace(state) ? "—" : state,
                    Authentication = authentication switch
                    {
                        "1" => "Passed", "2" => "Failed", "3" => "Not authenticated", "4" => "None", _ => "—"
                    },
                    Trunk = int.TryParse(trunk, out var trunkId) && trunkId > 0 ? trunkId.ToString() : "—",
                });
            }
            foreach (var element in device.FabricAttachElements)
            {
                var key = elementTypes.Keys.FirstOrDefault(value =>
                {
                    var parts = value.Split('.');
                    return parts.Length > 0 && int.TryParse(parts[^1], out var ifIndex) && ifIndex == element.IfIndex;
                });
                elementOperAuthentication.TryGetValue(key ?? "", out var elementStatus);
                assignmentOperAuthentication.TryGetValue(key ?? "", out var assignmentStatus);
                element.OperationalAuthentication = "Element: " + FabricAttachOperationalAuthenticationName(elementStatus)
                    + " · Assignment: " + FabricAttachOperationalAuthenticationName(assignmentStatus);
            }
        }

        static string IsisAdjacencyStateName(string value) => value switch
        {
            "1" => "Down",
            "2" => "Initializing",
            "3" => "Up",
            "4" => "Failed",
            _ => "Unknown"
        };

        static string FormatSnmpIdentifier(ISnmpData data)
        {
            if (data is not OctetString octets)
                return data?.ToString();
            var bytes = octets.GetRaw();
            if (bytes == null || bytes.Length == 0)
                return null;
            // Encoding.ASCII replaces bytes above 0x7F with '?'. Testing the
            // decoded characters therefore misclassified binary chassis IDs such
            // as 34:85:84:... as readable text (for example "4??..."). Check the
            // original octets before decoding instead.
            if (bytes.All(value => value >= 32 && value < 127))
            {
                var ascii = System.Text.Encoding.ASCII.GetString(bytes).Trim('\0', ' ', '\r', '\n');
                return ascii;
            }
            return string.Join(":", bytes.Select(value => value.ToString("X2")));
        }

        static string FormatLldpPortIdentifier(ISnmpData data)
        {
            if (data == null)
                return null;
            if (data is not OctetString octets)
                return CleanLldpPortText(data.ToString());

            var bytes = octets.GetRaw();
            if (bytes == null || bytes.Length == 0)
                return null;
            // lldpRemPortId may be a binary MAC address (subtype macAddress).
            // Never turn that into replacement characters such as "d??N" in
            // the topology. In that case the caller falls back to the readable
            // lldpRemPortDesc value (for example "gig1").
            if (bytes.Any(value => value < 32 || value >= 127))
                return null;
            return CleanLldpPortText(System.Text.Encoding.ASCII.GetString(bytes));
        }

        static string CleanLldpPortText(string value)
        {
            var result = value?.Trim('\0', ' ', '\r', '\n', '\t');
            if (string.IsNullOrWhiteSpace(result)
                || result.Contains('\uFFFD')
                || result.Any(character => char.IsControl(character)))
                return null;
            return result;
        }

        static string FabricAttachElementStateName(ISnmpData data)
        {
            if (data is not OctetString octets)
                return data?.ToString() ?? "—";
            var bytes = octets.GetRaw() ?? Array.Empty<byte>();
            bool Bit(int bit) => bytes.Length > bit / 8 && (bytes[bit / 8] & (1 << (7 - bit % 8))) != 0;
            var values = new List<string>();
            if (Bit(0)) values.Add("Tagged");
            if (Bit(1)) values.Add("Tagged / untagged");
            if (Bit(2)) values.Add("Provisioning disabled");
            if (Bit(3)) values.Add("SPBM provisioning");
            if (Bit(4)) values.Add("VLAN provisioning");
            return values.Count == 0 ? "—" : string.Join(" · ", values);
        }

        static string FabricAttachOperationalAuthenticationName(string value) => value switch
        {
            "1" => "None",
            "2" => "Success (no auth)",
            "3" => "Success",
            "4" => "Key mismatch",
            "5" => "Local auth / remote no auth",
            "6" => "Local no auth / remote auth",
            _ => "—"
        };

        static string TableIndex(ObjectIdentifier value, ObjectIdentifier root)
        {
            var oid = value?.ToString() ?? "";
            var prefix = (root?.ToString() ?? "").TrimEnd('.') + ".";
            return oid.StartsWith(prefix, StringComparison.Ordinal) ? oid.Substring(prefix.Length) : oid;
        }

        static string FabricAttachElementTypeName(string value) => value switch
        {
            "2" => "FA server", "3" => "FA proxy", "4" => "FA server (no auth)",
            "5" => "FA proxy (no auth)", "6" => "Wireless AP type 1", "7" => "Wireless AP type 2",
            "8" => "Switch", "9" => "Router", "10" => "IP phone", "11" => "IP camera",
            "12" => "IP video", "13" => "Security device", "14" => "Virtual switch",
            "15" => "Server endpoint", "16" => "ONA SDN", "17" => "ONA SPB over IP", _ => "Other"
        };

        static string FormatIsisArea(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.All(x => x == 0))
                return null;
            var hex = string.Concat(bytes.Select(x => x.ToString("X2")));
            if (hex.Length <= 2)
                return hex;
            var groups = new List<string> { hex.Substring(0, 2) };
            for (var index = 2; index < hex.Length; index += 4)
                groups.Add(hex.Substring(index, Math.Min(4, hex.Length - index)));
            return string.Join(".", groups);
        }

        static string DeviceTypeFromDescription(string description)
        {
            return DeviceModelNormalizer.FromSnmp(description, null);
        }

        static string SoftwareVersionFromDescription(string description)
        {
            if (string.IsNullOrWhiteSpace(description))
                return "";

            var normalized = description.Replace('\r', ' ').Replace('\n', ' ').Trim();
            var patterns = new[]
            {
                // Extreme FabricEngine/VOSS commonly uses: MODEL (9.4.1.0)
                @"\(\s*[vV]?(?<version>\d+(?:\.\d+){2,5}(?:[-_][A-Za-z0-9.]+)?)\s*\)",
                // Cisco/EXOS and several appliances use "Version 15.2" or
                // "software version: 33.7.1.6".
                @"\b(?:software\s+)?version\s*[:=]?\s*[vV]?(?<version>\d+(?:\.\d+){1,5}(?:[-_][A-Za-z0-9.]+)?)",
                // FortiGate-style descriptions use: v7.4.8,build...
                @"\b[vV](?<version>\d+(?:\.\d+){1,5}(?:[-_][A-Za-z0-9.]+)?)\b",
                // Conservative final fallback. Requiring at least two dots
                // avoids treating model numbers such as 4900-12MXU as releases.
                @"(?<![\d.])(?<version>\d+\.\d+\.\d+(?:\.\d+){0,3}(?:[-_][A-Za-z0-9.]+)?)(?![\d.])"
            };

            foreach (var pattern in patterns)
            {
                var match = System.Text.RegularExpressions.Regex.Match(
                    normalized,
                    pattern,
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase
                        | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                if (match.Success)
                    return match.Groups["version"].Value.Trim();
            }

            // An empty value deliberately prevents metadata refresh from
            // replacing an already correct session version with sysDescr.
            return "";
        }

        static bool IsUsableSnmpValue(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;
            var normalized = value.Trim();
            return !normalized.Equals("Null", StringComparison.OrdinalIgnoreCase)
                && !normalized.Contains("NoSuchObject", StringComparison.OrdinalIgnoreCase)
                && !normalized.Contains("NoSuchInstance", StringComparison.OrdinalIgnoreCase)
                && !normalized.Contains("EndOfMibView", StringComparison.OrdinalIgnoreCase);
        }

        static string InferNeighborType(string name, string description, string capabilities)
        {
            var normalizedCapabilities = (capabilities ?? "").ToLowerInvariant();
            if (
                normalizedCapabilities.Contains("station only")
                && !normalizedCapabilities.Contains("wlan access point")
            )
                return "Endpoint";

            var value = string.Join(" ", name ?? "", description ?? "", capabilities ?? "")
                .ToLowerInvariant();
            if (
                value.Contains("fortigate")
                || value.Contains("fortinet")
                || System.Text.RegularExpressions.Regex.IsMatch(
                    value,
                    @"(^|[^a-z0-9])fg[- ]?\d{2,4}[a-z]?([^a-z0-9]|$)"
                )
            )
                return "Firewall";
            if (
                value.Contains("access point")
                || value.Contains("wireless")
                || value.Contains("aerohive")
                || value.Contains("wap")
                || System.Text.RegularExpressions.Regex.IsMatch(
                    value,
                    @"(^|[^a-z0-9])ap[-_ ]?\d+([^a-z0-9]|$)"
                )
            )
                return "Access Point";
            if (
                value.Contains("phone")
                || value.Contains("telephone")
                || value.Contains("voip")
                || value.Contains("ip-phone")
                || value.Contains("ip phone")
            )
                return "Phone";
            if (
                value.Contains("switch")
                || value.Contains("cisco ios")
                || value.Contains("catalyst")
                || System.Text.RegularExpressions.Regex.IsMatch(value, @"\bws-c\d{3,5}\b")
                || System.Text.RegularExpressions.Regex.IsMatch(value, @"\bc\d{3,5}[a-z0-9-]*\b")
                || value.Contains("fabricengine")
                || value.Contains("switchengine")
                || value.Contains("voss")
                || value.Contains("exos")
                || value.Contains("ethernet routing switch")
                || System.Text.RegularExpressions.Regex.IsMatch(
                    value,
                    @"(^|[^a-z0-9])(sw|ers|vsp|x)[-_ ]?\d+"
                )
            )
                return "Switch";
            // A single LLDP capability is not sufficient: access points,
            // firewalls and phones can advertise one of these as well. Only the
            // Bridge + Router combination is used as the generic switch fallback.
            if (value.Contains("router") && value.Contains("bridge"))
                return "Switch";
            return "LLDP neighbor";
        }

        static string GetClassificationCapabilities(SnmpNeighborLink link)
        {
            if (link == null)
                return null;

            // LLDP distinguishes what a device could provide from what it actually
            // has enabled. Classification must prefer the enabled bitmap; otherwise
            // a normal WLAN client advertising "WLAN AP" as merely available is
            // incorrectly rendered as an access point.
            return !string.IsNullOrWhiteSpace(link.EnabledCapabilities)
                ? link.EnabledCapabilities
                : link.Capabilities;
        }

        static string FormatLldpCapabilities(ISnmpData data)
        {
            if (data is not OctetString bits)
                return data?.ToString() ?? "";
            var bytes = bits.GetRaw();
            var labels = new[]
            {
                "Other",
                "Repeater",
                "Bridge",
                "WLAN Access Point",
                "Router",
                "Telephone",
                "DOCSIS",
                "Station",
                "C-VLAN",
                "S-VLAN",
                "TPMR",
            };
            var result = new List<string>();
            for (var index = 0; index < labels.Length; index++)
            {
                var byteIndex = index / 8;
                var bitIndex = index % 8;
                if (byteIndex < bytes.Length && (bytes[byteIndex] & (1 << (7 - bitIndex))) != 0)
                    result.Add(labels[index]);
            }
            return result.Count > 0 ? string.Join(", ", result) : data.ToString();
        }

        static string AddressFromLldpIndex(string oid)
        {
            var values = oid.Split('.')
                .Where(x => x.Length > 0)
                .Select(x => int.TryParse(x, out var value) ? value : -1)
                .ToArray();
            if (values.Length < 6)
                return null;
            for (var i = values.Length - 6; i >= Math.Max(0, values.Length - 10); i--)
                if (
                    values[i] == 1
                    && values[i + 1] == 4
                    && values.Skip(i + 2).Take(4).All(x => x >= 0 && x <= 255)
                    && i + 6 == values.Length
                )
                {
                    var address = string.Join(".", values.Skip(i + 2).Take(4));
                    return address == "0.0.0.0" ? null : address;
                }
            return null;
        }

        static string LastOidPart(string oid) => oid.Split('.').LastOrDefault(x => x.Length > 0);

        static int? LastOidNumber(string oid) =>
            int.TryParse(LastOidPart(oid), out var value) ? value : null;

        static int? PortNumber(string port)
        {
            if (string.IsNullOrWhiteSpace(port))
                return null;
            var token = port.Split('/').LastOrDefault();
            return int.TryParse(token, out var value) ? value : null;
        }

        static List<int> BitmapPorts(byte[] bytes)
        {
            var result = new List<int>();
            if (bytes == null)
                return result;
            // rcMltPortMembers is a PortSet. Per RAPID-CITY-MIB every bit maps
            // to an ifIndex (not to the human-readable port number), MSB first.
            for (var byteIndex = 0; byteIndex < bytes.Length; byteIndex++)
            for (var bit = 0; bit < 8; bit++)
                if ((bytes[byteIndex] & (1 << (7 - bit))) != 0)
                    result.Add(byteIndex * 8 + bit);
            return result;
        }

        static void PopulateFabricExtendLinks(
            SnmpSession session,
            SnmpDiscoveredDevice device,
            Action<string> log
        )
        {
            try
            {
                List<Variable> Walk(ObjectIdentifier oid)
                {
                    var values = new List<Variable>();
                    session.Walk(oid, values);
                    return values;
                }
                Dictionary<int, string> Values(ObjectIdentifier oid) => Walk(oid)
                    .Where(value => LastOidNumber(value.Id.ToString()).HasValue)
                    .GroupBy(value => LastOidNumber(value.Id.ToString()).Value)
                    .ToDictionary(group => group.Key, group => group.First().Data.ToString());

                var destinations = Values(FabricExtendDestination);
                if (destinations.Count == 0)
                    return;
                var statuses = Values(FabricExtendRowStatus);
                var names = Values(FabricExtendName);
                var types = Values(FabricExtendType);
                var vlans = Values(FabricExtendPrimaryVlan);
                var mtus = Values(FabricExtendMtu);
                var effectiveMtus = Values(FabricExtendEffectiveMtu);
                var ipsec = Values(FabricExtendIpsec);
                var ifIndexes = Values(FabricExtendIfIndex);
                var destinationIfIndexes = Values(FabricExtendDestinationIfIndex);
                var sourceAddresses = Values(FabricExtendEntrySourceAddress);
                var circuitIndexes = Values(FabricExtendCircuitIndex);

                // Fabric Extend logical interfaces may belong to the remote IS-IS
                // area context. RowStatus only tells us that the logical interface
                // is configured, so use the actual circuit state and adjacency count
                // from both IS-IS contexts as the operational source of truth.
                var activeCircuits = new HashSet<int>();
                void ReadActiveCircuits(SnmpSession source, string context)
                {
                    try
                    {
                        var circuitStates = new List<Variable>();
                        var circuitAdjacencies = new List<Variable>();
                        source.Walk(IsisCircuitOperState, circuitStates, SnmpRequestTimeoutMilliseconds);
                        source.Walk(IsisCircuitNumUpAdj, circuitAdjacencies, SnmpRequestTimeoutMilliseconds);
                        var upAdjByCircuit = circuitAdjacencies
                            .Where(value => LastOidNumber(value.Id.ToString()).HasValue)
                            .GroupBy(value => LastOidNumber(value.Id.ToString()).Value)
                            .ToDictionary(
                                group => group.Key,
                                group => group.Max(value => int.TryParse(value.Data.ToString(), out var count) ? count : 0)
                            );
                        foreach (var state in circuitStates)
                        {
                            var circuit = LastOidNumber(state.Id.ToString());
                            if (!circuit.HasValue
                                || state.Data.ToString() != "1"
                                || !upAdjByCircuit.TryGetValue(circuit.Value, out var upAdjacencies)
                                || upAdjacencies <= 0)
                                continue;
                            activeCircuits.Add(circuit.Value);
                        }
                        log?.Invoke(
                            $"Fabric Extend circuit state: Target={device.Address}; Context={context}; Operational circuits={activeCircuits.Count}"
                        );
                    }
                    catch (Exception exception)
                    {
                        log?.Invoke(
                            $"Optional Fabric Extend circuit-state query failed: Target={device.Address}; Context={context}; Error={exception.GetType().Name}: {exception.Message}"
                        );
                    }
                }
                ReadActiveCircuits(session, "home");
                if (session.SupportsContexts)
                    ReadActiveCircuits(session.WithContext("isisRemoteArea"), "remote");
                var added = 0;
                foreach (var entry in destinations)
                {
                    // RowStatus is defined as active(1), but current VOSS
                    // releases return 0 for an already active logical
                    // interface. Values 2..6 still represent a deliberately
                    // inactive, incomplete, pending, or deleted row.
                    if (statuses.TryGetValue(entry.Key, out var status)
                        && status != "0" && status != "1")
                        continue;
                    if (!IPAddress.TryParse(entry.Value, out var destination)
                        || destination.Equals(IPAddress.Any)
                        || destination.Equals(IPAddress.IPv6Any))
                        continue;
                    var tunnelName = names.TryGetValue(entry.Key, out var configuredName)
                        && !string.IsNullOrWhiteSpace(configuredName)
                            ? configuredName
                            : "Fabric Extend " + entry.Key;
                    int? Number(Dictionary<int, string> values) =>
                        values.TryGetValue(entry.Key, out var text) && int.TryParse(text, out var number)
                            ? number
                            : null;
                    var tunnelType = types.TryGetValue(entry.Key, out var type)
                        ? type == "1" ? "Layer 2" : type == "2" ? "IP" : "Type " + type
                        : null;
                    var localIfIndex = Number(ifIndexes);
                    var remoteIfIndex = Number(destinationIfIndexes);
                    var circuitIndex = Number(circuitIndexes);
                    var tunnelMtu = Number(mtus) ?? Number(effectiveMtus);
                    if (string.IsNullOrWhiteSpace(device.FabricExtendSourceAddress)
                        && sourceAddresses.TryGetValue(entry.Key, out var sourceText)
                        && IPAddress.TryParse(sourceText, out var sourceAddress)
                        && !sourceAddress.Equals(IPAddress.Any)
                        && !sourceAddress.Equals(IPAddress.IPv6Any))
                        device.FabricExtendSourceAddress = sourceAddress.ToString();
                    // A RowStatus value only proves that the tunnel is configured.
                    // The tunnel is operational only while IS-IS has an adjacency on
                    // its logical ifIndex/circuit. Some VOSS versions expose values
                    // after the documented table that look like an oper-status but
                    // remain "up" for configured, inactive tunnels, so those values
                    // must not be used as the source of truth.
                    var tunnelAdjacency = device.IsisAdjacencies.FirstOrDefault(adjacency =>
                        string.Equals(adjacency.State, "Up", StringComparison.OrdinalIgnoreCase)
                        && ((localIfIndex.HasValue && localIfIndex.Value > 0
                                && adjacency.IfIndex == localIfIndex.Value)
                            || string.Equals(adjacency.LocalPort, tunnelName, StringComparison.OrdinalIgnoreCase)
                            || (circuitIndex.HasValue && circuitIndex.Value > 0
                                && (adjacency.AdjacencyId ?? "").StartsWith(
                                    circuitIndex.Value + ".",
                                    StringComparison.OrdinalIgnoreCase))));
                    var hasActiveAdjacency = tunnelAdjacency != null
                        || (circuitIndex.HasValue && activeCircuits.Contains(circuitIndex.Value));
                    var operationalStatus = hasActiveAdjacency ? "Up" : "Configured / Down";
                    device.LldpLinks.Add(new SnmpNeighborLink
                    {
                        Name = !string.IsNullOrWhiteSpace(tunnelAdjacency?.Neighbor)
                            ? tunnelAdjacency.Neighbor
                            : destination.ToString(),
                        Address = destination.ToString(),
                        // A Fabric Extend tunnel is a logical interface. Its configured
                        // logical-interface name is the useful topology endpoint label;
                        // the numeric ifIndex is only an implementation detail and can
                        // even be reported as zero on the local side.
                        LocalPort = tunnelName,
                        RemotePort = "Fabric Extend",
                        LinkTechnology = "FabricExtend",
                        DiscoverySource = "Fabric Extend",
                        TunnelName = tunnelName,
                        TunnelType = tunnelType,
                        TunnelVlan = Number(vlans),
                        TunnelMtu = tunnelMtu,
                        TunnelIpsec = ipsec.TryGetValue(entry.Key, out var ipsecValue)
                            ? ipsecValue == "1"
                            : null,
                        AdminStatus = statuses.TryGetValue(entry.Key, out var configuredStatus)
                            && configuredStatus != "0" && configuredStatus != "1"
                                ? "Inactive"
                                : "Configured",
                        OperationalStatus = operationalStatus,
                    });
                    // Fabric Extend destinations are logical tunnel endpoints, not
                    // management addresses. They must remain available for drawing
                    // the logical link, but must never enter the recursive SNMP queue.
                    added++;
                    log?.Invoke(
                        $"Fabric Extend tunnel discovered: Source={device.Address}; TunnelSource={device.FabricExtendSourceAddress ?? "unknown"}; Id={entry.Key}; Name={tunnelName}; Destination={destination}; Type={tunnelType}; RowStatus={(statuses.TryGetValue(entry.Key, out var rowStatus) ? rowStatus : "unknown")}; LogicalIfIndex={localIfIndex?.ToString() ?? "unknown"}; CircuitIndex={circuitIndex?.ToString() ?? "unknown"}; ActiveAdjacency={hasActiveAdjacency}; OperationalStatus={operationalStatus}; VLAN={Number(vlans)?.ToString() ?? "none"}; MTU={tunnelMtu?.ToString() ?? "unknown"}; IPsec={(ipsec.TryGetValue(entry.Key, out var secure) ? secure : "unknown")}" 
                    );
                }
                if (added > 0)
                    log?.Invoke($"Fabric Extend discovery completed: Target={device.Address}; Tunnels={added}");
            }
            catch (Exception ex)
            {
                log?.Invoke($"Optional Fabric Extend query failed: Target={device.Address}; Error={ex.GetType().Name}: {ex.Message}");
            }
        }

        static void PopulateSonmpLinks(
            SnmpSession session,
            SnmpDiscoveredDevice device,
            Action<string> log
        )
        {
            try
            {
                List<Variable> Walk(ObjectIdentifier oid)
                {
                    var values = new List<Variable>();
                    session.Walk(oid, values);
                    return values;
                }

                var rows = Walk(SonmpEnhancedMacAddress);
                var enhanced = rows.Count > 0;
                var root = enhanced ? SonmpEnhancedMacAddress : SonmpLegacyMacAddress;
                if (!enhanced)
                    rows = Walk(root);
                var added = 0;
                foreach (var row in rows)
                {
                    var suffix = OidSuffix(row.Id.ToString(), root.ToString());
                    var parts = (suffix ?? "")
                        .Split('.', StringSplitOptions.RemoveEmptyEntries)
                        .Select(value => int.TryParse(value, out var number) ? number : -1)
                        .ToArray();
                    var minimum = enhanced ? 8 : 7;
                    if (parts.Length < minimum)
                        continue;
                    var slot = parts[0];
                    var port = parts[1];
                    var subPort = enhanced ? parts[2] : 0;
                    var ipOffset = enhanced ? 3 : 2;
                    if (slot <= 0 || port <= 0
                        || parts.Skip(ipOffset).Take(4).Any(value => value < 0 || value > 255))
                        continue; // slot/port 0 is the artificial local-agent row.
                    var remoteAddress = string.Join(".", parts.Skip(ipOffset).Take(4));
                    if (!IPAddress.TryParse(remoteAddress, out var parsedAddress)
                        || parsedAddress.Equals(IPAddress.Any))
                        continue;
                    var segmentId = parts[ipOffset + 4];
                    var localPort = subPort > 0
                        ? $"{slot}/{port}/{subPort}"
                        : $"{slot}/{port}";
                    var remoteSlot = segmentId > 0 ? segmentId / 256 : 0;
                    var remotePortNumber = segmentId > 0 ? segmentId % 256 : 0;
                    var remotePort = remoteSlot > 0 && remotePortNumber > 0
                        ? $"{remoteSlot}/{remotePortNumber}"
                        : segmentId > 0 ? "segment " + segmentId : null;

                    var existingOnLocalPort = device.LldpLinks.FirstOrDefault(link =>
                        SamePhysicalPort(link.LocalPort, localPort));
                    if (existingOnLocalPort != null)
                    {
                        if (string.Equals(
                                existingOnLocalPort.Address,
                                remoteAddress,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            existingOnLocalPort.DiscoverySource = MergeDiscoverySources(
                                existingOnLocalPort.DiscoverySource,
                                "SONMP"
                            );
                            existingOnLocalPort.RemotePort ??= remotePort;
                        }
                        else
                        {
                            // A physical local port cannot lead to two different devices.
                            // LLDP contains the most precise endpoint identity and therefore
                            // wins over a conflicting SONMP segment-table observation.
                            log?.Invoke(
                                $"SONMP link ignored because local port is already occupied: Source={device.Address}; LocalPort={localPort}; ExistingRemote={existingOnLocalPort.Address ?? existingOnLocalPort.Name ?? "unknown"}; ExistingSource={existingOnLocalPort.DiscoverySource ?? "LLDP"}; ConflictingRemote={remoteAddress}; ConflictingRemotePort={remotePort ?? "unknown"}"
                            );
                        }
                        continue;
                    }
                    device.LldpLinks.Add(new SnmpNeighborLink
                    {
                        Name = remoteAddress,
                        Address = remoteAddress,
                        Description = "SONMP neighbor",
                        Capabilities = "Bridge, Router",
                        LocalPort = localPort,
                        RemotePort = remotePort,
                        LinkTechnology = "SONMP",
                        DiscoverySource = "SONMP",
                    });
                    if (!device.LldpNeighborAddresses.Contains(remoteAddress, StringComparer.OrdinalIgnoreCase))
                        device.LldpNeighborAddresses.Add(remoteAddress);
                    if (!device.LldpNeighbors.Contains(remoteAddress, StringComparer.OrdinalIgnoreCase))
                        device.LldpNeighbors.Add(remoteAddress);
                    added++;
                    log?.Invoke(
                        $"SONMP link discovered: Source={device.Address}; LocalPort={localPort}; Remote={remoteAddress}; RemotePort={remotePort ?? "unknown"}; Segment={segmentId}; Table={(enhanced ? "enhanced" : "legacy")}"
                    );
                }
                log?.Invoke(
                    $"SONMP discovery completed: Target={device.Address}; Rows={rows.Count}; Added links={added}"
                );
            }
            catch (Exception ex)
            {
                log?.Invoke(
                    $"Optional SONMP query failed: Target={device.Address}; Error={ex.GetType().Name}: {ex.Message}"
                );
            }
        }

        static string MergeDiscoverySources(string current, string added) =>
            string.Join(
                ", ",
                (current ?? "")
                    .Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Concat((added ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                    .Select(value => value.Trim())
                    .Where(value => value.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
            );

        static int? SnmpInteger(ISnmpData data) =>
            int.TryParse(data?.ToString(), out var value) ? value : null;

        static bool SameNeighbourIdentity(
            SnmpNeighborLink existing,
            string address,
            string name
        )
        {
            if (existing == null) return false;
            if (!string.IsNullOrWhiteSpace(existing.Address)
                && !string.IsNullOrWhiteSpace(address))
                return string.Equals(
                    existing.Address.Trim(),
                    address.Trim(),
                    StringComparison.OrdinalIgnoreCase
                );
            if (!string.IsNullOrWhiteSpace(existing.Name)
                && !string.IsNullOrWhiteSpace(name))
                return string.Equals(
                    existing.Name.Trim().TrimEnd('.'),
                    name.Trim().TrimEnd('.'),
                    StringComparison.OrdinalIgnoreCase
                );
            return false;
        }

        static List<SnmpNeighborLink> ConsolidateNeighbourObservations(
            IEnumerable<SnmpNeighborLink> observations,
            Action<string> log,
            string sourceAddress
        )
        {
            var result = new List<SnmpNeighborLink>();
            foreach (var observation in observations ?? Enumerable.Empty<SnmpNeighborLink>())
            {
                if (observation == null) continue;
                var existing = result.FirstOrDefault(link =>
                    SamePhysicalPort(link.LocalPort, observation.LocalPort)
                    && SameNeighbourIdentity(link, observation.Address, observation.Name));
                if (existing == null)
                {
                    result.Add(observation);
                    continue;
                }

                var incomingIsLldp = string.Equals(
                    observation.DiscoverySource,
                    "LLDP",
                    StringComparison.OrdinalIgnoreCase
                );
                var existingIsLldp = string.Equals(
                    existing.DiscoverySource,
                    "LLDP",
                    StringComparison.OrdinalIgnoreCase
                );
                var sources = MergeDiscoverySources(
                    existing.DiscoverySource,
                    observation.DiscoverySource
                );
                if (incomingIsLldp && !existingIsLldp)
                {
                    existing.Name = observation.Name ?? existing.Name;
                    existing.Address = observation.Address ?? existing.Address;
                    existing.Description = observation.Description ?? existing.Description;
                    existing.AvailableCapabilities = observation.AvailableCapabilities
                        ?? existing.AvailableCapabilities;
                    existing.EnabledCapabilities = observation.EnabledCapabilities
                        ?? existing.EnabledCapabilities;
                    existing.RemotePort = observation.RemotePort ?? existing.RemotePort;
                }
                else
                {
                    existing.Name ??= observation.Name;
                    existing.Address ??= observation.Address;
                    existing.Description ??= observation.Description;
                    existing.AvailableCapabilities ??= observation.AvailableCapabilities;
                    existing.EnabledCapabilities ??= observation.EnabledCapabilities;
                    existing.RemotePort ??= observation.RemotePort;
                }
                existing.Capabilities = MergeCapabilities(
                    existing.Capabilities,
                    observation.Capabilities
                );
                existing.DiscoverySource = sources;
                log?.Invoke(
                    $"Neighbour protocol observations consolidated: Source={sourceAddress}; LocalPort={existing.LocalPort}; Remote={existing.Address ?? existing.Name ?? "unknown"}; Protocols={sources}"
                );
            }
            return result;
        }

        public static string FormatDiscoverySources(IEnumerable<string> sources, string fallback = "—")
        {
            var values = (sources ?? Enumerable.Empty<string>())
                .SelectMany(source => (source ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                .Select(value => value.Trim())
                .Where(value => value.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (values.Count == 0) return fallback;

            var ordered = new[] { "LLDP", "CDP", "SONMP" }
                .Where(protocol => values.Contains(protocol, StringComparer.OrdinalIgnoreCase))
                .Concat(values.Where(value =>
                    !value.Equals("LLDP", StringComparison.OrdinalIgnoreCase)
                    && !value.Equals("CDP", StringComparison.OrdinalIgnoreCase)
                    && !value.Equals("SONMP", StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (ordered.Count == 1) return ordered[0];
            return ordered[0] + " (" + string.Join(", ", ordered.Skip(1).Select(value => "+" + value)) + ")";
        }

        public static string FormatDiscoverySources(string source, string fallback = "—") =>
            FormatDiscoverySources(new[] { source }, fallback);

        static string CdpAddress(ISnmpData data)
        {
            if (data is OctetString octets)
            {
                var raw = octets.GetRaw();
                if (raw.Length is 4 or 16)
                    return new IPAddress(raw).ToString();
            }
            return IPAddress.TryParse(data?.ToString(), out var parsed) ? parsed.ToString() : null;
        }

        static string CdpCapabilities(ISnmpData data)
        {
            if (data is not OctetString octets)
                return null;
            var raw = octets.GetRaw();
            if (raw.Length == 0)
                return null;
            var labels = new[]
            {
                "Router", "Bridge", "Source-route bridge", "Switch",
                "Host", "IGMP", "Repeater", "Phone"
            };
            var result = new List<string>();
            for (var bit = 0; bit < labels.Length; bit++)
                if ((raw[0] & (1 << bit)) != 0)
                    result.Add(labels[bit]);
            return result.Count == 0 ? null : string.Join(", ", result);
        }

        static void PopulateCdpLinks(
            SnmpSession session,
            SnmpDiscoveredDevice device,
            Action<string> log
        )
        {
            try
            {
                List<Variable> Walk(ObjectIdentifier oid)
                {
                    var values = new List<Variable>();
                    session.Walk(oid, values);
                    return values;
                }
                string Key(Variable value, ObjectIdentifier root) =>
                    OidSuffix(value.Id.ToString(), root.ToString());
                Dictionary<string, Variable> Map(ObjectIdentifier root) => Walk(root)
                    .Where(value => !string.IsNullOrWhiteSpace(Key(value, root)))
                    .GroupBy(value => Key(value, root), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

                var deviceIds = Map(CdpCacheDeviceId);
                var addresses = Map(CdpCacheAddress);
                var ports = Map(CdpCacheDevicePort);
                var platforms = Map(CdpCachePlatform);
                var capabilities = Map(CdpCacheCapabilities);
                if (deviceIds.Count == 0 && addresses.Count == 0)
                    return;
                var ifNames = Walk(IfName)
                    .Where(value => LastOidNumber(value.Id.ToString()).HasValue)
                    .GroupBy(value => LastOidNumber(value.Id.ToString()).Value)
                    .ToDictionary(group => group.Key, group => group.First().Data.ToString());
                var keys = deviceIds.Keys.Concat(addresses.Keys).Distinct(StringComparer.OrdinalIgnoreCase);
                var added = 0;
                foreach (var key in keys)
                {
                    var indexParts = key.Split('.', StringSplitOptions.RemoveEmptyEntries);
                    if (indexParts.Length < 2 || !int.TryParse(indexParts[0], out var ifIndex))
                        continue;
                    var localPort = ifNames.TryGetValue(ifIndex, out var ifName)
                        ? ifName
                        : "ifIndex " + ifIndex;
                    var address = addresses.TryGetValue(key, out var addressRow)
                        ? CdpAddress(addressRow.Data)
                        : null;
                    var name = deviceIds.TryGetValue(key, out var idRow)
                        ? idRow.Data.ToString()
                        : address;
                    var remotePort = ports.TryGetValue(key, out var portRow)
                        ? portRow.Data.ToString()
                        : null;
                    var description = platforms.TryGetValue(key, out var platformRow)
                        ? platformRow.Data.ToString()
                        : "CDP neighbor";
                    var capabilityText = capabilities.TryGetValue(key, out var capabilityRow)
                        ? CdpCapabilities(capabilityRow.Data)
                        : null;
                    var observationsOnLocalPort = device.LldpLinks
                        .Where(link => SamePhysicalPort(link.LocalPort, localPort)
                            || TopologyInterfaceIdentity.MatchesIfIndexAlias(
                                link.LocalPort,
                                localPort,
                                ifIndex))
                        .ToList();
                    var matchingObservation = observationsOnLocalPort.FirstOrDefault(link =>
                        SameNeighbourIdentity(link, address, name));
                    if (matchingObservation != null)
                    {
                        if (!SamePhysicalPort(matchingObservation.LocalPort, localPort))
                        {
                            log?.Invoke(
                                $"LLDP/CDP local-port alias resolved: Source={device.Address}; LLDPPort={matchingObservation.LocalPort}; CDPPort={localPort}; ifIndex={ifIndex}"
                            );
                        }
                        matchingObservation.DiscoverySource = MergeDiscoverySources(
                            matchingObservation.DiscoverySource,
                            "CDP"
                        );
                        matchingObservation.Address ??= address;
                        matchingObservation.Name ??= name;
                        matchingObservation.RemotePort ??= remotePort;
                        matchingObservation.Description ??= description;
                        matchingObservation.Capabilities = MergeCapabilities(
                            matchingObservation.Capabilities,
                            capabilityText
                        );
                        continue;
                    }
                    if (observationsOnLocalPort.Count > 0)
                    {
                        log?.Invoke(
                            $"CDP observation ignored because it conflicts with LLDP on the same port: Source={device.Address}; LocalPort={localPort}; LLDPRemote={observationsOnLocalPort[0].Address ?? observationsOnLocalPort[0].Name ?? "unknown"}; CDPRemote={address ?? name ?? "unknown"}; CDPRemotePort={remotePort ?? "unknown"}"
                        );
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(address))
                        continue;
                    device.LldpLinks.Add(new SnmpNeighborLink
                    {
                        Name = string.IsNullOrWhiteSpace(name) ? address : name,
                        Address = address,
                        Description = description,
                        Capabilities = capabilityText,
                        LocalPort = localPort,
                        RemotePort = remotePort,
                        LinkTechnology = "CDP",
                        DiscoverySource = "CDP",
                    });
                    if (!string.IsNullOrWhiteSpace(address)
                        && !device.LldpNeighborAddresses.Contains(address, StringComparer.OrdinalIgnoreCase))
                        device.LldpNeighborAddresses.Add(address);
                    if (!string.IsNullOrWhiteSpace(name)
                        && !device.LldpNeighbors.Contains(name, StringComparer.OrdinalIgnoreCase))
                        device.LldpNeighbors.Add(name);
                    added++;
                    log?.Invoke(
                        $"CDP link discovered: Source={device.Address}; LocalPort={localPort}; Remote={name ?? address}; Address={address ?? "unknown"}; RemotePort={remotePort ?? "unknown"}; Platform={description}; Capabilities={capabilityText ?? "unknown"}"
                    );
                }
                log?.Invoke($"CDP discovery completed: Target={device.Address}; Rows={keys.Count()}; Added links={added}");
            }
            catch (Exception ex)
            {
                log?.Invoke(
                    $"Optional CDP query failed: Target={device.Address}; Error={ex.GetType().Name}: {ex.Message}"
                );
            }

        }

        static void PopulateRapidCityCdpLinks(
            SnmpSession session,
            SnmpDiscoveredDevice device,
            Action<string> log
        )
        {
            try
            {
                List<Variable> Walk(ObjectIdentifier oid)
                {
                    var values = new List<Variable>();
                    session.Walk(oid, values);
                    return values;
                }
                string Key(Variable value, ObjectIdentifier root) =>
                    OidSuffix(value.Id.ToString(), root.ToString());
                Dictionary<string, Variable> Map(ObjectIdentifier root) => Walk(root)
                    .Where(value => !string.IsNullOrWhiteSpace(Key(value, root)))
                    .GroupBy(value => Key(value, root), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

                var addresses = Map(RcCdpRemAddress);
                var deviceIds = Map(RcCdpRemDeviceId);
                var ports = Map(RcCdpRemPortId);
                var platforms = Map(RcCdpRemPlatform);
                var capabilities = Map(RcCdpRemCapabilities);
                var sysNames = Map(RcCdpRemSysName);
                var keys = addresses.Keys.Concat(deviceIds.Keys).Concat(sysNames.Keys)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (keys.Count == 0)
                    return;

                var ifNames = Walk(IfName)
                    .Where(value => LastOidNumber(value.Id.ToString()).HasValue)
                    .GroupBy(value => LastOidNumber(value.Id.ToString()).Value)
                    .ToDictionary(group => group.Key, group => group.First().Data.ToString());
                var added = 0;
                var merged = 0;
                foreach (var key in keys)
                {
                    var indexParts = key.Split('.', StringSplitOptions.RemoveEmptyEntries);
                    if (indexParts.Length < 2 || !int.TryParse(indexParts[0], out var ifIndex))
                        continue;
                    var localPort = ifNames.TryGetValue(ifIndex, out var ifName)
                        ? ifName
                        : "ifIndex " + ifIndex;
                    var address = addresses.TryGetValue(key, out var addressRow)
                        ? CdpAddress(addressRow.Data)
                        : null;
                    var name = sysNames.TryGetValue(key, out var sysNameRow)
                        ? sysNameRow.Data.ToString()
                        : deviceIds.TryGetValue(key, out var deviceIdRow)
                            ? deviceIdRow.Data.ToString()
                            : address;
                    var remotePort = ports.TryGetValue(key, out var portRow)
                        ? portRow.Data.ToString()
                        : null;
                    var description = platforms.TryGetValue(key, out var platformRow)
                        ? platformRow.Data.ToString()
                        : "CDP neighbor";
                    var capabilityText = capabilities.TryGetValue(key, out var capabilityRow)
                        ? FormatLldpCapabilities(capabilityRow.Data)
                        : null;

                    var existing = device.LldpLinks.FirstOrDefault(link =>
                        SamePhysicalPort(link.LocalPort, localPort)
                        || TopologyInterfaceIdentity.MatchesIfIndexAlias(
                            link.LocalPort,
                            localPort,
                            ifIndex));
                    if (existing != null)
                    {
                        existing.DiscoverySource = MergeDiscoverySources(existing.DiscoverySource, "CDP");
                        existing.Address ??= address;
                        existing.Name ??= name;
                        existing.RemotePort ??= remotePort;
                        existing.Description ??= description;
                        existing.Capabilities = MergeCapabilities(existing.Capabilities, capabilityText);
                        merged++;
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(address))
                        continue;
                    device.LldpLinks.Add(new SnmpNeighborLink
                    {
                        Name = string.IsNullOrWhiteSpace(name) ? address : name,
                        Address = address,
                        Description = description,
                        Capabilities = capabilityText,
                        LocalPort = localPort,
                        RemotePort = remotePort,
                        LinkTechnology = "CDP",
                        DiscoverySource = "CDP",
                    });
                    added++;
                }
                log?.Invoke(
                    $"RAPID-CITY CDP discovery completed: Target={device.Address}; Rows={keys.Count}; Added links={added}; Merged observations={merged}"
                );
            }
            catch (Exception ex)
            {
                log?.Invoke(
                    $"Optional RAPID-CITY CDP query failed: Target={device.Address}; Error={ex.GetType().Name}: {ex.Message}"
                );
            }
        }

        static List<SnmpInterfaceInfo> PopulatePortDetails(
            SnmpSession session,
            IList<SnmpNeighborLink> links,
            IList<SnmpMltGroup> mltGroups,
            IList<SnmpIsisAdjacencyInfo> discoveredIsisAdjacencies,
            string deviceDescription,
            string deviceAddress,
            Action<string> log
        )
        {
            var interfaces = new List<SnmpInterfaceInfo>();
            try
            {
                List<Variable> Walk(ObjectIdentifier oid)
                {
                    var values = new List<Variable>();
                    session.Walk(oid, values);
                    return values;
                }
                List<Variable> WalkOptional(ObjectIdentifier oid, string tableName)
                {
                    try
                    {
                        return Walk(oid);
                    }
                    catch (Exception ex)
                    {
                        // A timeout in one vendor extension (PoE, VLAN, Auto-Sense,
                        // etc.) must not discard the already readable IF-MIB data.
                        // This used to leave Device Details with neighbor ports only
                        // and prevented all link classification for the device.
                        log?.Invoke(
                            $"Optional port table unavailable: Target={deviceAddress ?? "unknown"}; Table={tableName}; OID={oid}; Error={ex.GetType().Name}: {ex.Message}"
                        );
                        return new List<Variable>();
                    }
                }
                var names = WalkOptional(IfName, "IF-NAME");
                var indexByName = names
                    .GroupBy(x => x.Data.ToString(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        x => x.Key,
                        x => LastOidNumber(x.First().Id.ToString()).GetValueOrDefault(),
                        StringComparer.OrdinalIgnoreCase
                    );
                var indexByNormalizedName = names
                    .Select(x => new
                    {
                        Key = NormalizePortIdentity(x.Data.ToString()),
                        Index = LastOidNumber(x.Id.ToString()).GetValueOrDefault(),
                    })
                    .Where(x => !string.IsNullOrWhiteSpace(x.Key) && x.Index > 0)
                    .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        x => x.Key,
                        x => x.First().Index,
                        StringComparer.OrdinalIgnoreCase
                    );
                var nameByIndex = names
                    .Select(x => new
                    {
                        Name = (x.Data?.ToString() ?? string.Empty).Trim(),
                        Index = LastOidNumber(x.Id.ToString()).GetValueOrDefault(),
                    })
                    .Where(x => x.Index > 0 && !string.IsNullOrWhiteSpace(x.Name))
                    .GroupBy(x => x.Index)
                    .ToDictionary(x => x.Key, x => x.First().Name);
                Dictionary<int, string> Values(ObjectIdentifier oid, string tableName) =>
                    WalkOptional(oid, tableName)
                        .Where(x => LastOidNumber(x.Id.ToString()).HasValue)
                        // Some vendor tables use a compound OID index.  Taking only the
                        // last component can therefore produce the same key more than
                        // once.  A duplicate used to abort the complete port enrichment,
                        // leaving otherwise valid ifAdmin/ifOper/IS-IS data unset on all
                        // discovered links.  Keep the first non-empty value per key so
                        // optional tables cannot prevent the core interface data from
                        // being applied.
                        .GroupBy(x => LastOidNumber(x.Id.ToString()).Value)
                        .ToDictionary(
                            x => x.Key,
                            x => x.Select(item => item.Data?.ToString())
                                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))
                                ?? x.First().Data?.ToString()
                                ?? string.Empty
                        );
                var speeds = Values(IfHighSpeed, "IF-HIGH-SPEED");
                var admins = Values(IfAdminStatus, "IF-ADMIN");
                var operations = Values(IfOperStatus, "IF-OPER");
                var duplex = Values(Dot3DuplexStatus, "DOT3-DUPLEX");
                var autoSense = Values(RcPortAutoSenseStatus, "AUTO-SENSE-STATUS");
                var autoSenseStates = Values(RcPortAutoSenseState, "AUTO-SENSE-STATE");
                var poeStates = Values(PoeDetectionStatus, "POE-DETECTION-STATUS");
                var portTypes = Values(RcPortType, "RC-PORT-TYPE");
                var bridgePortIfIndexes = Values(Dot1dBasePortIfIndex, "BRIDGE-PORT-IFINDEX");
                var vlanByBridgePort = Values(Dot1qPortVlanId, "DOT1Q-PVID");
                var rcVlanPortTypes = Values(RcVlanPortType, "RC-VLAN-PORT-TYPE");
                var rcDefaultVlans = Values(RcVlanPortDefaultVlan, "RC-VLAN-DEFAULT");
                var rcPerformTagging = Values(RcVlanPortPerformTagging, "RC-VLAN-TAGGING");
                Dictionary<int, byte[]> Bitmaps(ObjectIdentifier oid, string tableName) =>
                    WalkOptional(oid, tableName)
                        .Where(x => LastOidNumber(x.Id.ToString()).HasValue && x.Data is OctetString)
                        .GroupBy(x => LastOidNumber(x.Id.ToString()).Value)
                        .ToDictionary(
                            x => x.Key,
                            x => ((OctetString)x.First().Data).GetRaw()
                        );
                var rcVlanMemberships = Bitmaps(RcVlanPortVlanIdList, "RC-VLAN-MEMBERSHIP");
                var rcUntaggedMemberships = Bitmaps(RcVlanPortUntaggedVlanIds, "RC-VLAN-UNTAGGED-MEMBERSHIP");
                var vlanByIfIndex = new Dictionary<int, string>();
                foreach (var entry in vlanByBridgePort)
                {
                    if (bridgePortIfIndexes.TryGetValue(entry.Key, out var ifIndexValue)
                        && int.TryParse(ifIndexValue, out var ifIndex)
                        && !string.IsNullOrWhiteSpace(entry.Value))
                        vlanByIfIndex[ifIndex] = entry.Value;
                }
                var faPortStates = Values(FabricAttachPortState, "FABRIC-ATTACH-PORT-STATE");
                var faDiscoveredPorts = new HashSet<int>(
                    WalkOptional(FabricAttachDiscoveredIfIndex, "FABRIC-ATTACH-DISCOVERED-IFINDEX")
                        .Select(x =>
                            int.TryParse(x.Data.ToString(), out var dataIndex)
                                ? dataIndex
                                : LastOidNumber(x.Id.ToString()).GetValueOrDefault()
                        )
                        .Where(x => x > 0)
                );
                var isisAdjacencyPorts = new HashSet<int>(
                    WalkOptional(IsisAdjacencyIfIndex, "ISIS-ADJACENCY-IFINDEX")
                        .Select(x => int.TryParse(x.Data.ToString(), out var value) ? value : 0)
                        .Where(x => x > 0)
                );
                foreach (var adjacency in discoveredIsisAdjacencies ?? Array.Empty<SnmpIsisAdjacencyInfo>())
                    if (adjacency != null
                        && adjacency.IfIndex > 0
                        && string.Equals(adjacency.State, "Up", StringComparison.OrdinalIgnoreCase))
                        isisAdjacencyPorts.Add(adjacency.IfIndex);
                // Boundary nodes expose the remote-area NNIs in a separate SNMPv3
                // context. Include those ifIndexes as well so both Home and Remote
                // NNI links are classified as IS-IS instead of Standard.
                if (session.SupportsContexts) try
                {
                    var remoteAdjacencies = new List<Variable>();
                    session.WithContext("isisRemoteArea").Walk(
                        IsisAdjacencyIfIndex, remoteAdjacencies, SnmpRequestTimeoutMilliseconds);
                    foreach (var variable in remoteAdjacencies)
                        if (int.TryParse(variable.Data.ToString(), out var remoteIfIndex) && remoteIfIndex > 0)
                            isisAdjacencyPorts.Add(remoteIfIndex);
                }
                catch { }
                foreach (var link in links)
                {
                    if (!TryResolveInterfaceIndex(
                            link.LocalPort,
                            indexByName,
                            indexByNormalizedName,
                            out var index,
                            out var mappingEvidence
                        ))
                    {
                        log?.Invoke(
                            $"Link classification: Target={deviceAddress ?? "unknown"}; LocalPort={link.LocalPort ?? "unknown"}; ifIndex=unresolved; Remote={link.Address ?? link.Name ?? "unknown"}; Type=Standard; Evidence=no exact port-to-ifIndex mapping; Source={link.DiscoverySource ?? "unknown"}"
                        );
                        continue;
                    }
                    var advertisedPort = link.LocalPort;
                    link.LocalPort = CanonicalInterfaceName(link.LocalPort, index, nameByIndex);
                    if (!string.Equals(advertisedPort, link.LocalPort, StringComparison.OrdinalIgnoreCase))
                        log?.Invoke(
                            $"Port label resolved: Target={deviceAddress ?? "unknown"}; Advertised={advertisedPort ?? "unknown"}; ifIndex={index}; ifName={link.LocalPort}; Evidence={mappingEvidence}"
                        );
                    if (
                        speeds.TryGetValue(index, out var speed)
                        && long.TryParse(speed, out var mbps)
                    )
                        link.Speed =
                            mbps >= 1000
                                ? (mbps / 1000d).ToString("0.#") + " Gbps"
                                : mbps + " Mbps";
                    if (admins.TryGetValue(index, out var admin))
                        link.AdminStatus =
                            admin == "1" ? "Up"
                            : admin == "2" ? "Down"
                            : "Testing";
                    if (operations.TryGetValue(index, out var oper))
                        link.OperationalStatus =
                            oper == "1" ? "Up"
                            : oper == "2" ? "Down"
                            : "Other (" + oper + ")";
                    if (duplex.TryGetValue(index, out var duplexValue))
                        link.Duplex = DuplexName(duplexValue, operations.GetValueOrDefault(index), speeds.GetValueOrDefault(index));
                    else if (operations.GetValueOrDefault(index) == "1"
                        && long.TryParse(speeds.GetValueOrDefault(index), out var activeSpeed)
                        && activeSpeed >= 1000)
                        link.Duplex = "Full duplex";
                    if (autoSense.TryGetValue(index, out var autoValue))
                    {
                        var configured =
                            autoValue == "1" ? "Disabled"
                            : autoValue == "2" ? "Enabled"
                            : "Unknown (" + autoValue + ")";
                        if (
                            autoValue == "2"
                            && autoSenseStates.TryGetValue(index, out var stateValue)
                        )
                            configured += " · " + AutoSenseStateName(stateValue);
                        link.AutoSenseStatus = configured;
                    }
                    if (poeStates.TryGetValue(index, out var poeValue))
                        link.PoeStatus = poeValue switch
                        {
                            "1" => "Disabled",
                            "2" => "Searching",
                            "3" => "Delivering power",
                            "4" => "Fault",
                            "5" => "Test",
                            "6" => "Other fault",
                            _ => "Unknown (" + poeValue + ")",
                        };
                    string classification;
                    string classificationEvidence;
                    if (
                        faDiscoveredPorts.Contains(index)
                        || (faPortStates.TryGetValue(index, out var faState) && faState == "1")
                    )
                    {
                        link.AutoSenseStatus = string.IsNullOrWhiteSpace(link.AutoSenseStatus)
                            ? "Fabric Attach"
                            : link.AutoSenseStatus + " · Fabric Attach";
                        link.LinkTechnology = "FabricAttach";
                        classification = "FabricAttach";
                        classificationEvidence = "Fabric Attach per-port state/discovery table";
                    }
                    else if (
                        autoSenseStates.TryGetValue(index, out var fabricState)
                        && IsFabricConnectAutoSenseState(fabricState)
                    )
                    {
                        var stateName = AutoSenseStateName(fabricState);
                        link.AutoSenseStatus = string.IsNullOrWhiteSpace(link.AutoSenseStatus)
                            ? "Auto-Sense · " + stateName
                            : link.AutoSenseStatus;
                        if (
                            isisAdjacencyPorts.Contains(index)
                            && !link.AutoSenseStatus.Contains(
                                "IS-IS adjacency",
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                            link.AutoSenseStatus += " · IS-IS adjacency";
                        link.LinkTechnology = "FabricConnect";
                        classification = "FabricConnect";
                        classificationEvidence = isisAdjacencyPorts.Contains(index)
                            ? "Auto-Sense per-port state " + stateName + " with IS-IS adjacency"
                            : "Auto-Sense per-port state " + stateName;
                    }
                    else if (isisAdjacencyPorts.Contains(index))
                    {
                        link.AutoSenseStatus = string.IsNullOrWhiteSpace(link.AutoSenseStatus)
                            ? "Manual Fabric Connect · IS-IS adjacency"
                            : link.AutoSenseStatus + " · Manual Fabric Connect · IS-IS adjacency";
                        link.LinkTechnology = "FabricConnect";
                        classification = "FabricConnect";
                        classificationEvidence = "IS-IS adjacency on exact ifIndex without an Auto-Sense NNI state";
                    }
                    else
                    {
                        classification = "Standard";
                        classificationEvidence = "no per-port Fabric Attach, IS-IS adjacency, or NNI Auto-Sense state";
                    }
                    log?.Invoke(
                        $"Link classification: Target={deviceAddress ?? "unknown"}; LocalPort={link.LocalPort ?? "unknown"}; ifIndex={index}; PortMapping={mappingEvidence}; Remote={link.Address ?? link.Name ?? "unknown"}; RemotePort={link.RemotePort ?? "unknown"}; Type={classification}; Evidence={classificationEvidence}; AutoSense={link.AutoSenseStatus ?? "none"}; Source={link.DiscoverySource ?? "unknown"}"
                    );
                }

                foreach (var variable in names)
                {
                    var index = LastOidNumber(variable.Id.ToString()).GetValueOrDefault();
                    var name = variable.Data.ToString()?.Trim();
                    if (index <= 0 || string.IsNullOrWhiteSpace(name) || !IsPhysicalPortName(name, deviceDescription))
                        continue;

                    var link = links.FirstOrDefault(x =>
                        SamePhysicalPort(x.LocalPort, name)
                        || TopologyInterfaceIdentity.MatchesIfIndexAlias(
                            x.LocalPort,
                            name,
                            index));
                    var mlt = (mltGroups ?? Array.Empty<SnmpMltGroup>())
                        .FirstOrDefault(x => x.Ports != null && x.Ports.Contains(index));
                    speeds.TryGetValue(index, out var speedValue);
                    admins.TryGetValue(index, out var adminValue);
                    operations.TryGetValue(index, out var operationValue);
                    duplex.TryGetValue(index, out var duplexValue);
                    autoSense.TryGetValue(index, out var autoValue);
                    autoSenseStates.TryGetValue(index, out var autoStateValue);
                    poeStates.TryGetValue(index, out var poeValue);
                    portTypes.TryGetValue(index, out var portTypeValue);
                    vlanByIfIndex.TryGetValue(index, out var vlanValue);
                    rcVlanPortTypes.TryGetValue(index, out var vlanPortType);
                    rcDefaultVlans.TryGetValue(index, out var rcDefaultVlan);
                    rcPerformTagging.TryGetValue(index, out var performTagging);
                    rcVlanMemberships.TryGetValue(index, out var vlanMembershipBitmap);
                    rcUntaggedMemberships.TryGetValue(index, out var untaggedMembershipBitmap);
                    var allVlans = VlanIds(vlanMembershipBitmap);
                    var untaggedVlans = VlanIds(untaggedMembershipBitmap);
                    if (allVlans.Count == 0 && !string.IsNullOrWhiteSpace(rcDefaultVlan))
                        allVlans.Add(rcDefaultVlan);
                    if (allVlans.Count == 0 && !string.IsNullOrWhiteSpace(vlanValue))
                        allVlans.Add(vlanValue);

                    var autoStatus = string.IsNullOrWhiteSpace(autoValue)
                        ? null
                        : autoValue == "1" ? "Disabled"
                        : autoValue == "2" ? "Enabled"
                        : "Unknown (" + autoValue + ")";
                    if (autoValue == "2" && !string.IsNullOrWhiteSpace(autoStateValue))
                        autoStatus += " - " + AutoSenseStateName(autoStateValue);
                    if (faDiscoveredPorts.Contains(index)
                        || (faPortStates.TryGetValue(index, out var faState) && faState == "1"))
                        autoStatus = string.IsNullOrWhiteSpace(autoStatus) ? "Fabric Attach" : autoStatus + " - Fabric Attach";
                    else if (
                        !string.IsNullOrWhiteSpace(autoStateValue)
                        && IsFabricConnectAutoSenseState(autoStateValue)
                        && isisAdjacencyPorts.Contains(index)
                    )
                        autoStatus = string.IsNullOrWhiteSpace(autoStatus)
                            ? "Auto-Sense - " + AutoSenseStateName(autoStateValue) + " - IS-IS adjacency"
                            : autoStatus + " - IS-IS adjacency";
                    else if (isisAdjacencyPorts.Contains(index))
                        autoStatus = string.IsNullOrWhiteSpace(autoStatus)
                            ? "Manual Fabric Connect - IS-IS adjacency"
                            : autoStatus + " - Manual Fabric Connect - IS-IS adjacency";

                    interfaces.Add(new SnmpInterfaceInfo
                    {
                        Index = index,
                        Name = name,
                        Speed = FormatInterfaceSpeed(speedValue),
                        AdminStatus = adminValue == "1" ? "Up" : adminValue == "2" ? "Down" : "Other",
                        OperationalStatus = operationValue == "1" ? "Up" : operationValue == "2" ? "Down" : "Other",
                        Duplex = DuplexName(duplexValue, operationValue, speedValue),
                        PoeStatus = PoeStatusName(poeValue),
                        VlanAssignment = allVlans.Count == 0 ? null : FormatVlanRanges(allVlans),
                        VlanTagging = VlanTaggingName(vlanPortType, performTagging, rcDefaultVlan ?? vlanValue, allVlans, untaggedVlans),
                        Pvid = rcDefaultVlan ?? vlanValue,
                        UntagPvidOnly = performTagging == "4" ? "Yes" : "No",
                        PortMediaType = PortMediaTypeName(portTypeValue, speedValue, name, deviceDescription),
                        AutoSenseStatus = autoStatus,
                        Neighbor = link == null ? null : (string.IsNullOrWhiteSpace(link.Name) ? link.Address : link.Name),
                        LinkTechnology = link?.LinkTechnology,
                        MltName = mlt?.Name ?? link?.MltName,
                    });
                }
            }
            catch (Exception ex)
            {
                log?.Invoke(
                    $"Port enrichment failed: Target={deviceAddress ?? "unknown"}; Error={ex.GetType().Name}: {ex.Message}"
                );
            }
            return interfaces.OrderBy(x => x.Index).ToList();
        }

        static bool TryResolveInterfaceIndex(
            string port,
            IDictionary<string, int> exactNames,
            IDictionary<string, int> normalizedNames,
            out int index,
            out string evidence
        )
        {
            index = 0;
            evidence = null;
            var value = (port ?? "").Trim();
            if (value.Length == 0)
                return false;
            if (exactNames.TryGetValue(value, out index) && index > 0)
            {
                evidence = "exact ifName";
                return true;
            }
            if (int.TryParse(value, out index)
                && index > 0
                && exactNames.Values.Contains(index))
            {
                // LLDP commonly advertises the numeric ifIndex while IF-MIB
                // exposes a vendor label such as A1 for that same interface.
                evidence = "numeric ifIndex";
                return true;
            }
            var ifIndexMatch = System.Text.RegularExpressions.Regex.Match(
                value,
                @"\bifIndex\s*[:#-]?\s*(\d+)\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase
            );
            if (ifIndexMatch.Success
                && int.TryParse(ifIndexMatch.Groups[1].Value, out index)
                && index > 0)
            {
                evidence = "explicit ifIndex";
                return true;
            }
            var normalized = NormalizePortIdentity(value);
            if (!string.IsNullOrWhiteSpace(normalized)
                && normalizedNames.TryGetValue(normalized, out index)
                && index > 0)
            {
                evidence = "normalized port name " + normalized;
                return true;
            }
            index = 0;
            return false;
        }

        static string CanonicalInterfaceName(
            string advertisedPort,
            int index,
            IReadOnlyDictionary<int, string> namesByIndex
        )
        {
            if (index > 0
                && namesByIndex != null
                && namesByIndex.TryGetValue(index, out var interfaceName)
                && !string.IsNullOrWhiteSpace(interfaceName))
                return interfaceName.Trim();
            return advertisedPort;
        }

        static string NormalizePortIdentity(string value)
        {
            var text = (value ?? "").Trim();
            if (text.Length == 0)
                return null;
            var match = System.Text.RegularExpressions.Regex.Match(
                text,
                @"(?<!\d)(\d+)\s*[/.:]\s*(\d+)(?:\s*[/.:]\s*(\d+))?(?!\d)"
            );
            if (match.Success)
                return match.Groups[3].Success
                    ? $"{match.Groups[1].Value}/{match.Groups[2].Value}/{match.Groups[3].Value}"
                    : $"{match.Groups[1].Value}/{match.Groups[2].Value}";
            match = System.Text.RegularExpressions.Regex.Match(
                text,
                @"slot\s*(\d+)\D+port\s*(\d+)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase
            );
            return match.Success ? $"{match.Groups[1].Value}/{match.Groups[2].Value}" : text;
        }

        static bool SamePhysicalPort(string left, string right)
        {
            var normalizedLeft = NormalizePortIdentity(left);
            var normalizedRight = NormalizePortIdentity(right);
            return !string.IsNullOrWhiteSpace(normalizedLeft)
                && !string.IsNullOrWhiteSpace(normalizedRight)
                && string.Equals(normalizedLeft, normalizedRight, StringComparison.OrdinalIgnoreCase);
        }

        static bool IsFabricConnectAutoSenseState(string value) =>
            value == "5" || value == "6" || value == "7" || value == "10"
            || value == "13" || value == "20" || value == "21" || value == "22"
            || value == "23";

        static bool IsPhysicalPortName(string value, string deviceDescription)
        {
            var name = (value ?? "").Trim();
            if (name.Length == 0) return false;
            var description = deviceDescription ?? "";
            var hpArubaSwitch =
                (description.IndexOf("HP ", StringComparison.OrdinalIgnoreCase) >= 0
                    || description.IndexOf("HPE ", StringComparison.OrdinalIgnoreCase) >= 0
                    || description.IndexOf("Aruba ", StringComparison.OrdinalIgnoreCase) >= 0
                    || description.IndexOf("ProCurve", StringComparison.OrdinalIgnoreCase) >= 0
                    || description.IndexOf("ArubaOS-Switch", StringComparison.OrdinalIgnoreCase) >= 0)
                && description.IndexOf("Switch", StringComparison.OrdinalIgnoreCase) >= 0;
            // FabricEngine/VOSS and EXOS numeric port formats.
            if (System.Text.RegularExpressions.Regex.IsMatch(name, @"^\d+[\/:]\d+(?:[\/:]\d+)?$"))
                return true;
            // ExtremeXOS and HP/ArubaOS-Switch expose their fixed physical
            // ports as simple numbers. HP uplink slots use A1/A2 (and similar).
            if (System.Text.RegularExpressions.Regex.IsMatch(name, @"^\d+$")
                && (description.IndexOf("ExtremeXOS", StringComparison.OrdinalIgnoreCase) >= 0
                    || description.IndexOf("SwitchEngine", StringComparison.OrdinalIgnoreCase) >= 0
                    || hpArubaSwitch))
                return true;
            if (hpArubaSwitch
                && System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Z]\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                return true;
            // Cisco IOS/IOS-XE, Extreme SwitchEngine and common third-party names.
            return System.Text.RegularExpressions.Regex.IsMatch(
                name,
                @"^(?:gi(?:gabitEthernet)?|fa(?:stEthernet)?|te(?:nGigabitEthernet)?|fo(?:rtyGigabitEthernet)?|hu(?:ndredGigE)?|eth(?:ernet)?|ge|xe|xge|port)\s*\d+(?:[\/:.]\d+){0,3}$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase
            );
        }

        static string FormatInterfaceSpeed(string value)
        {
            if (!long.TryParse(value, out var mbps) || mbps <= 0)
                return null;
            return mbps >= 1000
                ? (mbps / 1000d).ToString("0.#") + " Gbps"
                : mbps + " Mbps";
        }

        static string DuplexName(string duplex, string operational, string speed)
        {
            if (duplex == "3") return "Full duplex";
            if (duplex == "2") return "Half duplex";
            // dot3StatsDuplexStatus is frequently absent on high-speed optical
            // interfaces although those interfaces are necessarily full duplex.
            if (operational == "1" && long.TryParse(speed, out var mbps) && mbps >= 1000)
                return "Full duplex";
            return "Unknown";
        }

        static string PortMediaTypeName(string portType, string speed, string portName, string description)
        {
            if (new[] { "1", "2", "17", "23", "53", "63" }.Contains(portType))
                return "RJ45";

            var portNumberText = (portName ?? "").Split('/').LastOrDefault();
            int.TryParse(portNumberText, out var portNumber);
            var copperPorts = 0;
            var model = description ?? "";
            var baseMatch = System.Text.RegularExpressions.Regex.Match(model, @"-(\d+)(?:P|T|W)(?:-|\b)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (baseMatch.Success)
                int.TryParse(baseMatch.Groups[1].Value, out copperPorts);
            foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(model, @"-(\d+)MXT(?:-|\b)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                if (int.TryParse(match.Groups[1].Value, out var extraCopper))
                    copperPorts += extraCopper;
            if (portNumber > 0 && copperPorts > 0 && portNumber <= copperPorts)
                return "RJ45";

            long.TryParse(speed, out var mbps);
            if (mbps >= 100000)
                return "QSFP28";
            if (mbps >= 40000)
                return "QSFP";
            if (mbps >= 25000)
                return "SFP28";
            if (mbps >= 10000)
                return "SFP+";
            if (!string.IsNullOrWhiteSpace(portType) && portType != "0")
                return "SFP";
            return portNumber > copperPorts && copperPorts > 0 ? "SFP" : "RJ45";
        }

        static List<string> VlanIds(byte[] bitmap)
        {
            var result = new List<int>();
            if (bitmap != null)
                for (var byteIndex = 0; byteIndex < bitmap.Length; byteIndex++)
                    for (var bit = 0; bit < 8; bit++)
                        if ((bitmap[byteIndex] & (1 << (7 - bit))) != 0)
                        {
                            var vlan = byteIndex * 8 + bit + 1;
                            if (vlan <= 4094)
                                result.Add(vlan);
                        }
            return result.Distinct().OrderBy(x => x).Select(x => x.ToString()).ToList();
        }

        static string FormatVlanRanges(IEnumerable<string> values)
        {
            var vlans = values.Select(x => int.TryParse(x, out var value) ? value : 0)
                .Where(x => x > 0).Distinct().OrderBy(x => x).ToList();
            var ranges = new List<string>();
            for (var index = 0; index < vlans.Count;)
            {
                var start = vlans[index];
                var end = start;
                while (index + 1 < vlans.Count && vlans[index + 1] == end + 1)
                {
                    index++;
                    end = vlans[index];
                }
                ranges.Add(start == end ? start.ToString() : start + "-" + end);
                index++;
            }
            return string.Join(", ", ranges);
        }

        static string VlanTaggingName(string portType, string performTagging, string pvid, IList<string> allVlans, IList<string> untaggedVlans)
        {
            switch (performTagging)
            {
                case "1": return "tagAll";
                case "2": return "untagAll";
                case "3": return "tagPvidOnly";
                case "4": return "untagPvidOnly";
            }
            return portType == "2" ? "tagAll" : portType == "1" ? "untagAll" : "—";
        }

        static string PoeStatusName(string value) =>
            value switch
            {
                "1" => "Disabled",
                "2" => "Searching",
                "3" => "Delivering power",
                "4" => "Fault",
                "5" => "Test",
                "6" => "Other fault",
                _ => null,
            };

        static string InterfaceOperationalStatusName(string value) =>
            value switch
            {
                "1" => "Up",
                "2" => "Down",
                "3" => "Testing",
                "4" => "Unknown",
                "5" => "Dormant",
                "6" => "Not present",
                "7" => "Lower layer down",
                _ => "Unknown",
            };

        static string AutoSenseStateName(string value) =>
            value switch
            {
                "1" => "No Auto-Sense",
                "2" => "Down",
                "3" => "Wait",
                "4" => "UNI onboarding",
                "5" => "NNI",
                "6" => "NNI loop",
                "7" => "NNI IS-IS up",
                "8" => "FA proxy no-auth",
                "9" => "FA WAP",
                "10" => "NNI onboarding",
                "11" => "Voice",
                "12" => "FA proxy",
                "13" => "NNI pending",
                "14" => "SD-WAN",
                "15" => "SD-WAN pending",
                "20" => "NNI MLT",
                "21" => "NNI MLT, IS-IS up",
                "22" => "NNI MLT onboarding",
                "23" => "NNI MLT authentication failed",
                _ => "Unknown state (" + value + ")",
            };

        static string RemoteEntryKey(string oid, string root)
        {
            var suffix = OidSuffix(oid, root);
            var parts = suffix?.Split('.');
            return parts != null && parts.Length >= 3 ? string.Join(".", parts.Take(3)) : null;
        }

        static string ManagementEntryKey(string oid, string root)
        {
            var suffix = OidSuffix(oid, root);
            var parts = suffix?.Split('.');
            return parts != null && parts.Length >= 3 ? string.Join(".", parts.Take(3)) : null;
        }

        static string OidSuffix(string oid, string root)
        {
            oid = oid?.Trim('.');
            root = root?.Trim('.');
            return
                oid != null && root != null && oid.StartsWith(root + ".", StringComparison.Ordinal)
                ? oid.Substring(root.Length + 1)
                : null;
        }

        public static List<IPAddress> ParseTargets(string input)
        {
            var result = new List<IPAddress>();
            foreach (
                var raw in (input ?? "").Split(
                    new[] { ',', ';', ' ' },
                    StringSplitOptions.RemoveEmptyEntries
                )
            )
            {
                var part = NetworkAddress.NormalizeHost(raw.Trim());
                if (part.Contains('/'))
                {
                    var bits = part.Split('/');
                    if (bits.Length != 2 || !IPAddress.TryParse(bits[0], out var network))
                        continue;
                    int prefix;
                    if (
                        !int.TryParse(bits[1], out prefix)
                        && IPAddress.TryParse(bits[1], out var maskAddress)
                    )
                        prefix = MaskToPrefix(maskAddress);
                    var bytes = network.GetAddressBytes();
                    if (bytes.Length == 16)
                    {
                        // Keep interactive discovery bounded to 1024 targets. IPv6
                        // prefixes larger than /118 would expand beyond that limit.
                        if (prefix < 118 || prefix > 128)
                            continue;
                        var hostBits = 128 - prefix;
                        var ipv6Count = 1 << hostBits;
                        var baseBytes = (byte[])bytes.Clone();
                        for (var bit = prefix; bit < 128; bit++)
                            baseBytes[bit / 8] &= (byte)~(1 << (7 - bit % 8));
                        for (var offset = 0; offset < ipv6Count; offset++)
                        {
                            var addressBytes = (byte[])baseBytes.Clone();
                            var carry = offset;
                            for (var index = 15; index >= 0 && carry > 0; index--)
                            {
                                var sum = addressBytes[index] + (carry & 0xff);
                                addressBytes[index] = (byte)sum;
                                carry = (carry >> 8) + (sum >> 8);
                            }
                            result.Add(new IPAddress(addressBytes));
                        }
                        continue;
                    }
                    if (bytes.Length != 4 || prefix < 22 || prefix > 32)
                        continue;
                    uint value =
                        ((uint)bytes[0] << 24)
                        | ((uint)bytes[1] << 16)
                        | ((uint)bytes[2] << 8)
                        | bytes[3];
                    uint mask = prefix == 0 ? 0 : uint.MaxValue << (32 - prefix);
                    uint first = value & mask;
                    uint count = 1u << (32 - prefix);
                    for (uint i = count > 2 ? 1u : 0u; i < count - (count > 2 ? 1u : 0u); i++)
                        result.Add(
                            new IPAddress(
                                new[]
                                {
                                    (byte)((first + i) >> 24),
                                    (byte)((first + i) >> 16),
                                    (byte)((first + i) >> 8),
                                    (byte)(first + i),
                                }
                            )
                        );
                }
                else if (part.LastIndexOf('-') > part.LastIndexOf('.'))
                {
                    var dash = part.LastIndexOf('-');
                    var startText = part.Substring(0, dash);
                    var endText = part.Substring(dash + 1);
                    if (
                        !IPAddress.TryParse(startText, out var start)
                        || !int.TryParse(endText, out var end)
                    )
                        continue;
                    var bytes = start.GetAddressBytes();
                    if (bytes.Length != 4 || end < bytes[3] || end > 255)
                        continue;
                    for (var last = bytes[3]; last <= end; last++)
                        result.Add(
                            new IPAddress(new[] { bytes[0], bytes[1], bytes[2], (byte)last })
                        );
                }
                else if (IPAddress.TryParse(part, out var address))
                    result.Add(address);
            }
            return result.Take(1024).ToList();
        }

        static int MaskToPrefix(IPAddress mask)
        {
            var bytes = mask.GetAddressBytes();
            if (bytes.Length != 4)
                return -1;
            var bits = string.Concat(bytes.Select(x => Convert.ToString(x, 2).PadLeft(8, '0')));
            var firstZero = bits.IndexOf('0');
            if (firstZero < 0)
                return 32;
            return bits.Substring(firstZero).Contains('1') ? -1 : firstZero;
        }
    }
}
