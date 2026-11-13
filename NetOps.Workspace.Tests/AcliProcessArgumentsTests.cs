using NetOps.Workspace.Services;
using Xunit;

namespace NetOps.Workspace.Tests;

public sealed class AcliProcessArgumentsTests
{
    [Fact]
    public void Quote_PreservesSpacesQuotesAndTrailingSlashes()
        => Assert.Equal("\"a b\\\"c\\\\\"", AcliProcessArguments.Quote("a b\"c\\"));

    [Fact]
    public void SshLogin_ReplacesEmbeddedPasswordQuoteWithTransportEscape()
        => Assert.Equal("\"admin:p\u007fass\"", AcliProcessArguments.SshLogin("admin", "p\"ass"));
}
