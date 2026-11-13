using NetOps.Workspace.Services;
using Xunit;

namespace NetOps.Workspace.Tests;

public sealed class NetworkAddressTests
{
    [Theory]
    [InlineData(" 192.0.2.10 ", "192.0.2.10")]
    [InlineData("[2001:db8::1]", "2001:db8::1")]
    public void NormalizeHost_RemovesWhitespaceAndIpv6Brackets(string input, string expected)
        => Assert.Equal(expected, NetworkAddress.NormalizeHost(input));

    [Fact]
    public void Endpoint_BracketsIpv6Address()
        => Assert.Equal("[2001:db8::1]:7443", NetworkAddress.Endpoint("2001:db8::1", 7443));

    [Fact]
    public void BuildUri_AppliesSchemePortAndPath()
        => Assert.Equal("https://switch.example:8443/api/status", NetworkAddress.BuildUri("switch.example", "https", 8443, "/api/status").AbsoluteUri);
}
