using System;
using System.Net;
using System.Net.Sockets;

namespace ACLISessionManager.Wpf.Services
{
    /// <summary>Shared IPv4, IPv6 and DNS-name formatting. Session files keep an unbracketed host.</summary>
    public static class NetworkAddress
    {
        public static string NormalizeHost(string value)
        {
            var text = (value ?? string.Empty).Trim();
            if (text.Length > 1 && text[0] == '[' && text[^1] == ']')
                text = text.Substring(1, text.Length - 2);
            return text;
        }

        public static bool IsIpv6(string host) =>
            IPAddress.TryParse(NormalizeHost(host), out var address)
            && address.AddressFamily == AddressFamily.InterNetworkV6;

        public static string HostForUri(string host)
        {
            var normalized = NormalizeHost(host);
            return IsIpv6(normalized) ? "[" + normalized + "]" : normalized;
        }

        public static string Endpoint(string host, int port) =>
            HostForUri(host) + (port > 0 ? ":" + port : string.Empty);

        public static Uri BuildUri(string server, string defaultScheme, int defaultPort, string path = null)
        {
            var value = (server ?? string.Empty).Trim().TrimEnd('/');
            if (!value.Contains("://", StringComparison.Ordinal))
                value = defaultScheme + "://" + HostForUri(value);
            var builder = new UriBuilder(value);
            if (builder.Port == -1 || builder.Port == 80 || builder.Port == 443)
                builder.Port = defaultPort;
            if (path != null)
            {
                builder.Path = path;
                builder.Query = string.Empty;
                builder.Fragment = string.Empty;
            }
            return builder.Uri;
        }
    }
}
