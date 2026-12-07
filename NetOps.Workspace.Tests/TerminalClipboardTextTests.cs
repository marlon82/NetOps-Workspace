using NetOps.Workspace.Services;
using Xunit;

namespace NetOps.Workspace.Tests;

public sealed class TerminalClipboardTextTests
{
    [Fact]
    public void Clean_RemovesLinePaddingAndTrailingEmptyLines()
    {
        var input = "show vlan   \r\nresult\t\t\r\n   \t\r\n";

        var result = TerminalClipboardText.Clean(input);

        Assert.Equal($"show vlan{System.Environment.NewLine}result", result);
    }

    [Fact]
    public void Clean_PreservesLeadingWhitespaceAndBlankLinesInsideSelection()
    {
        var input = "  first  \n\n\tsecond\t";

        var result = TerminalClipboardText.Clean(input);

        Assert.Equal($"  first{System.Environment.NewLine}{System.Environment.NewLine}\tsecond", result);
    }
}
