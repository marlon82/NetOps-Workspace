using NetOps.Workspace.Services;
using Xunit;

namespace NetOps.Workspace.Tests;

public sealed class TerminalPasteTextTests
{
    [Theory]
    [InlineData("one\r\ntwo\n", "one\rtwo\r")]
    [InlineData("one\rtwo", "one\rtwo")]
    public void NormalizeLineEndings_UsesSingleCarriageReturns(string input, string expected)
        => Assert.Equal(expected, TerminalPasteText.NormalizeLineEndings(input));

    [Fact]
    public void CreateTransmissionChunks_PreservesUnterminatedLastLine()
        => Assert.Equal(new[] { "show version\r", "show vlan" }, TerminalPasteText.CreateTransmissionChunks("show version\nshow vlan"));

    [Theory]
    [InlineData("% Invalid input detected", true)]
    [InlineData("configuration accepted", false)]
    public void ShouldPauseAfterOutput_RecognizesCliErrors(string output, bool expected)
        => Assert.Equal(expected, TerminalPasteText.ShouldPauseAfterOutput(output));
}
