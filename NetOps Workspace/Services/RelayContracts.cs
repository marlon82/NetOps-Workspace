using System;
using System.Collections.Generic;
using NetOps.Workspace.Models;

namespace NetOps.Relay.Protocol
{
    public sealed class RelayCapabilities
    {
        public int ProtocolVersion { get; set; } = 1;
        public string RelayVersion { get; set; }
        public string OperatingSystem { get; set; }
        public string[] TargetNetworks { get; set; } = System.Array.Empty<string>();
        public string[] ClientNetworks { get; set; } = System.Array.Empty<string>();
        public int[] TcpPorts { get; set; } = System.Array.Empty<int>();
        public int[] UdpPorts { get; set; } = System.Array.Empty<int>();
        public int[] XiqSeApiPorts { get; set; } = System.Array.Empty<int>();
        public int ApiPort { get; set; }
        public string[] Features { get; set; } = System.Array.Empty<string>();
        public string ImageDirectory { get; set; }
        public long MaxStorageBytes { get; set; }
        public int RetentionMinutes { get; set; }
        public int MaxParallelConnections { get; set; }
    }
    public sealed class RelayRetentionSettings
    {
        public int RetentionMinutes { get; set; }
    }
    public sealed class RelayTargetNetworkSettings
    {
        public string[] TargetNetworks { get; set; } = System.Array.Empty<string>();
    }
    public sealed class RelayPortSettings
    {
        public int[] TcpPorts { get; set; } = System.Array.Empty<int>();
        public int[] UdpPorts { get; set; } = System.Array.Empty<int>();
        public int[] XiqSeApiPorts { get; set; } = System.Array.Empty<int>();
    }
    public sealed class SnmpOperation
    {
        public string Target { get; set; }
        public int Port { get; set; } = 161;
        public string Oid { get; set; } = "1.3.6.1.2.1.1.5.0";
        public List<SnmpProfile> Profiles { get; set; } = new();
        public int TimeoutMilliseconds { get; set; } = 3000;
        public int Retries { get; set; }
        public Dictionary<string, int> InterfaceIndexes { get; set; } = new();
    }
    public sealed class DiscoveryOperation
    {
        public string[] Seeds { get; set; } = System.Array.Empty<string>();
        public List<SnmpProfile> Profiles { get; set; } = new();
        public int MaxDepth { get; set; } = 8;
        public string[] ExcludedDeviceClasses { get; set; } = System.Array.Empty<string>();
        public string[] ExcludedAddresses { get; set; } = System.Array.Empty<string>();
        public Dictionary<string, string> PreferredProfileIds { get; set; } = new();
        public bool IncludeForwardingDatabase { get; set; }
    }
    public sealed class NetworkProbeOperation
    {
        public string Target { get; set; }
        public int Port { get; set; }
        public int TimeoutMilliseconds { get; set; } = 1000;
        public int Ttl { get; set; } = 128;
        public bool DontFragment { get; set; } = true;
        public int PayloadSize { get; set; } = 32;
        public byte[] UdpPayload { get; set; } = System.Array.Empty<byte>();
    }
    public sealed class NetworkProbeResult
    {
        public bool Success { get; set; }
        public string Status { get; set; }
        public string Address { get; set; }
        public long RoundtripTime { get; set; }
    }
    public sealed class XiqSeQueryOperation
    {
        public string Target { get; set; }
        public int Port { get; set; } = 8443;
        public string Username { get; set; }
        public string Password { get; set; }
        public string Query { get; set; }
        public bool AcceptSelfSignedCertificate { get; set; }
    }
    public sealed class XiqSeQueryResult
    {
        public int StatusCode { get; set; }
        public string ReasonPhrase { get; set; }
        public string Content { get; set; }
    }
    public sealed class RelayImage
    {
        public string Sha256 { get; set; }
        public long Size { get; set; }
        public bool AlreadyPresent { get; set; }
    }
    public sealed class RelayStoredImage
    {
        public string Sha256 { get; set; }
        public string FileName { get; set; }
        public string Label { get; set; }
        public string Platform { get; set; }
        public string Version { get; set; }
        public string Build { get; set; }
        public string ReleaseStatus { get; set; }
        public string[] Chassis { get; set; } = System.Array.Empty<string>();
        public bool HasDistributionInfo { get; set; }
        public long Size { get; set; }
        public DateTime LastUsedUtc { get; set; }
        public DateTime ExpiresUtc { get; set; }
        public bool InUse { get; set; }
    }
    public sealed class RelayImageMetadata
    {
        public string FileName { get; set; }
        public string Label { get; set; }
        public string Platform { get; set; }
        public string Version { get; set; }
        public string Build { get; set; }
        public string ReleaseStatus { get; set; }
        public string[] Chassis { get; set; } = System.Array.Empty<string>();
        public bool DistributionInfoRead { get; set; }
        public bool HasDistributionInfo { get; set; }
    }
    public sealed class RelayUpdateResult
    {
        public bool Accepted { get; set; }
        public string Version { get; set; }
        public string Sha256 { get; set; }
    }
    public sealed class ImageDistributionOperation
    {
        public string Target { get; set; }
        public int Port { get; set; } = 22;
        public string HostKeySha256 { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }
        public string ImageSha256 { get; set; }
        public string FileName { get; set; }
    }
    public sealed class RelayProgress
    {
        public string Stage { get; set; }
        public int Percent { get; set; }
        public long BytesTransferred { get; set; }
        public long TotalBytes { get; set; }
        public bool Reused { get; set; }
        public string RemotePath { get; set; }
        public bool Completed { get; set; }
        public bool Failed { get; set; }
        public string ErrorCode { get; set; }
        public string ErrorMessage { get; set; }
    }
    public sealed class SnmpWalkValue
    {
        public string Oid { get; set; }
        public string Value { get; set; }
        public string Type { get; set; }
    }
}
