using System.Collections.Generic;
using Xunit;

namespace NetOps.Workspace.Tests;

public sealed class PingMonitorInputTests
{
    [Fact]
    public void ClipboardInput_AcceptsMarkdownLinksHostNamesAndAddresses()
    {
        var input="[www.google.de](http://www.google.de/),8.8.8.8,[www.heise.de](http://www.heise.de/),192.168.0.2,192.168.0.3";

        var valid=PingMonitorWindow.TryExpandTargetInput(input,out var hosts,out var error);

        Assert.True(valid,error);
        Assert.Equal(new List<string>{"www.google.de","8.8.8.8","www.heise.de","192.168.0.2","192.168.0.3"},hosts);
    }

    [Theory]
    [InlineData("https://www.example.org/status", "www.example.org")]
    [InlineData("[Example](https://example.org/)", "example.org")]
    public void NormalizePingTargetToken_ExtractsUrlHost(string input,string expected)
        =>Assert.Equal(expected,PingMonitorWindow.NormalizePingTargetToken(input));
}
