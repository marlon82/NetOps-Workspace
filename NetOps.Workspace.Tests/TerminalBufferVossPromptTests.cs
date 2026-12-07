using NetOps.Workspace.Services;
using System;
using System.Linq;
using Xunit;

namespace NetOps.Workspace.Tests;

public sealed class TerminalBufferVossPromptTests
{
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
