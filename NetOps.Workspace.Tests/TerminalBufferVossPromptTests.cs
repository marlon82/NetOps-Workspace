using NetOps.Workspace.Services;
using System;
using System.Linq;
using Xunit;

namespace NetOps.Workspace.Tests;

public sealed class TerminalBufferVossPromptTests
{
    [Fact]
    public void AcliTabCompletionOnThirdRowFromBottomStaysOnCurrentPrompt()
    {
        var buffer = new TerminalBuffer(false, true);
        buffer.Resize(142, 31);
        for (var index = 0; index < 205; index++)
            buffer.Feed($"history-{index}\r\n");

        buffer.Feed("REN-ACC-D12-02:1(config-if)#% ");
        buffer.Feed("span");
        buffer.Feed("\u001b[?25l\u001b[29;31Hspanning-tree \u001b[?25h");
        buffer.Feed("mstp");
        buffer.Feed("\u001b[?25l\u001b[29;31Hspanning-tree mstp edge-port true \u001b[?25h");
        buffer.Feed("\u001b[?25l\u001b[29;31H\u001b[?25h");
        buffer.Feed("\u001b[38;5;15mspanning-tree mstp edge-port true \u001b[m\r\n");
        buffer.Feed("Info: Port-1/13, changing edge-port setting success\r\n");

        var lines = buffer.SnapshotAllStyled()
            .Select(line => string.Concat(line.Select(run => run.Text)).TrimEnd())
            .ToList();
        var commandLine = lines.FindIndex(line => line.Contains(
            "REN-ACC-D12-02:1(config-if)#% spanning-tree mstp edge-port true",
            StringComparison.Ordinal));
        var outputLine = lines.FindIndex(line => line.Contains(
            "Info: Port-1/13, changing edge-port setting success",
            StringComparison.Ordinal));

        Assert.True(commandLine >= 0);
        Assert.Equal(commandLine + 1, outputLine);
        Assert.DoesNotContain(lines.Take(commandLine), line =>
            line.TrimStart().StartsWith("spanning-tree mstp edge-port true", StringComparison.Ordinal));
    }

    [Fact]
    public void AcliHomeRepaintAfterEmptyEnterDoesNotInsertBlankLines()
    {
        var buffer = new TerminalBuffer(false, true);
        buffer.Resize(300, 60);
        buffer.Feed("LC-DE-OBR-01-001:1#%  \b\u001b[H" + "L\u001b[13;22H");

        for (var physicalRow = 14; physicalRow <= 20; physicalRow++)
        {
            buffer.PreserveNextIdlePrompt();
            buffer.Feed("\u001b[?25l\u001b[HL\u001b[" + physicalRow + ";1H\u001b[?25h"
                + "\u001b[HL\u001b[" + physicalRow + ";1H"
                + "\u001b[?25lLC-DE-OBR-01-001:1#%  \b\u001b[?25h"
                + "\u001b[HL\u001b[" + physicalRow + ";22H");
        }

        var lines = buffer.SnapshotAllStyled()
            .Select(line => string.Concat(line.Select(run => run.Text)).TrimEnd())
            .ToList();
        var prompts = lines.Where(line => line == "LC-DE-OBR-01-001:1#%").ToList();
        var firstPrompt = lines.FindIndex(line => line == "LC-DE-OBR-01-001:1#%");
        var lastPrompt = lines.FindLastIndex(line => line == "LC-DE-OBR-01-001:1#%");

        Assert.True(prompts.Count >= 2);
        Assert.DoesNotContain(lines.Skip(firstPrompt).Take(lastPrompt - firstPrompt + 1), string.IsNullOrWhiteSpace);
    }
}
