using NetOps.Workspace.Services;
using Xunit;

namespace NetOps.Workspace.Tests;

public sealed class XmlTextSanitizerTests
{
    [Fact]
    public void Sanitize_RemovesCharactersThatAreInvalidInXml10()
    {
        var actual = XmlTextSanitizer.Sanitize("Switch\0\u0001\u000B-01");

        Assert.Equal("Switch-01", actual);
    }

    [Fact]
    public void Sanitize_PreservesValidWhitespaceAndSupplementaryUnicode()
    {
        const string value = "Switch\tA\r\n📡";

        Assert.Equal(value, XmlTextSanitizer.Sanitize(value));
    }
}
