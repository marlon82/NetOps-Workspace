using NetOps.Workspace.Services;

var pasteChunks = TerminalPasteText.CreateTransmissionChunks("enable\r\nconfigure terminal\n\ninterface 1/1");
var expectedPasteChunks = new[] { "enable\r", "configure terminal\r", "\r", "interface 1/1" };
if (!pasteChunks.SequenceEqual(expectedPasteChunks))
    throw new InvalidOperationException("Multiline terminal paste was not split into resumable commands: " + string.Join(" | ", pasteChunks.Select(value => value.Replace("\r", "<CR>"))));
if (!TerminalPasteText.ShouldPauseAfterOutput("Switch(config)# y\r\n  ^\r\n% Invalid input detected at '^' marker.\r\nSwitch(config)#") ||
    TerminalPasteText.ShouldPauseAfterOutput("ERROR: User does not exist.\r\nSwitch(config)#"))
    throw new InvalidOperationException("Terminal paste rejection detection did not match ACLI command handling.");
Console.WriteLine("ACLI multiline paste queue and @resume detection: OK");

var contextualPrompt = new System.Text.RegularExpressions.Regex(
    @"^[\t ]*(?:(?:[A-Za-z0-9_.-]+@)?[A-Za-z0-9_.-]+(?::(?:\d+|[~/][^ \t\r\n#>$]*))?[\t ]*(?:\([^\r\n)]+\))?[\t ]*[>#\$%]+|<[A-Za-z0-9_.:-]+>)[\t ]*$");
if (!contextualPrompt.IsMatch("FortiGate-40F (200_Kit) #") ||
    !contextualPrompt.IsMatch("FortiGate-40F (interface) #"))
    throw new InvalidOperationException("FortiGate contextual prompts were not recognized after a pasted command.");
Console.WriteLine("FortiGate contextual paste prompt detection: OK");

if (args.Contains("--acli-inspect"))
{
    var inspection = await AcliInstallationService.InspectAsync(true);
    Console.WriteLine($"ACLI_INSPECT installed={inspection.IsInstalled} folder={inspection.Folder} distribution={inspection.InstallerVersion} latest={inspection.LatestInstallerVersion} components={inspection.Components.Count}");
    foreach (var component in inspection.Components.Take(8)) Console.WriteLine($"{component.Component}|{component.InstalledVersion}|{component.AvailableVersion}|{component.Status}");
    return;
}

var received = "";
using var terminal = new ConPtySession();
terminal.Output += value => received += value;
terminal.Start("cmd.exe /q /d /k \"echo CONPTY_OK\"", @"C:\Windows", 80, 25);
for (var i = 0; i < 30 && !received.Contains("CONPTY_OK", StringComparison.Ordinal); i++)
    await Task.Delay(100);
if (!received.Contains("CONPTY_OK", StringComparison.Ordinal))
    throw new InvalidOperationException("ConPTY returned no expected output: " + received);
Console.WriteLine("ConPTY process and pipe test: OK");

var buffer = new TerminalBuffer();
buffer.Feed("normal [31mred[0m [1;94mbold-blue[0m");
var styled = buffer.SnapshotStyled().SelectMany(line => line).ToList();
if (!styled.Any(run => run.Text.Contains("red") && run.Foreground >= 0) || !styled.Any(run => run.Text.Contains("bold-blue") && run.Bold))
    throw new InvalidOperationException("ANSI SGR styles were not retained.");
Console.WriteLine("ANSI color and bold style test: OK");
buffer.Feed("\r\nresize-retained");
buffer.Resize(40, 12);
buffer.Feed("\u001b[2Jresize-retained\r\nafter-clear");
var retainedText = string.Join("\n", buffer.SnapshotStyled().Select(line => string.Concat(line.Select(run => run.Text))));
if (!retainedText.Contains("resize-retained") || !retainedText.Contains("after-clear"))
    throw new InvalidOperationException("Resize/clear removed terminal scrollback.");
Console.WriteLine("Resize and scrollback retention test: OK");
var reflow = new TerminalBuffer(); reflow.Resize(20, 8); reflow.Feed("12345678901234567890ABCDE"); reflow.Resize(80, 8);
// ConPTY redraws the viewport after a width change. Simulate that redraw: the
// buffer intentionally discards the stale physical viewport to avoid duplicate
// or partially wrapped rows at the new width.
reflow.Feed("12345678901234567890ABCDE");
var reflowLines = reflow.SnapshotStyled().Select(line => string.Concat(line.Select(run => run.Text))).Where(line => line.Length > 0).ToList();
if (reflowLines.Count != 1 || reflowLines[0] != "12345678901234567890ABCDE") throw new InvalidOperationException("Wrapped terminal text did not reflow after resize: " + string.Join(" | ", reflowLines));
Console.WriteLine("Terminal reflow test: OK");
var pager = new TerminalBuffer(); pager.Feed("--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--");
if (!pager.TryDismissPager()) throw new InvalidOperationException("Pager prompt was not detected.");
pager.Feed("Switch#");
var pagerText = string.Join("\n", pager.SnapshotStyled().Select(line => string.Concat(line.Select(run => run.Text))));
if (pagerText.Contains("--More") || !pagerText.Contains("Switch#")) throw new InvalidOperationException("Pager prompt was not cleanly replaced.");
Console.WriteLine("Pager dismissal test: OK");
var pagerContinue = new TerminalBuffer();
pagerContinue.Feed("--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--");
if (!pagerContinue.TryDismissPager()) throw new InvalidOperationException("Pager prompt was not detected before continuing.");
pagerContinue.Feed("11   learned    64:a7:dd:05:4d:b6  Port-1/1    SW-Rack");
var pagerContinueText = string.Join("\n", pagerContinue.SnapshotStyled().Select(line => string.Concat(line.Select(run => run.Text))));
if (pagerContinueText.Contains("Toggle on/off", StringComparison.OrdinalIgnoreCase) || !pagerContinueText.Contains("SW-Rack", StringComparison.Ordinal))
    throw new InvalidOperationException("Pager continuation left prompt fragments in switch output: " + pagerContinueText);
Console.WriteLine("Pager continuation cleanup test: OK");
var resizeClear = new TerminalBuffer(); resizeClear.Feed("before-resize"); resizeClear.Resize(60, 18); resizeClear.Feed("\u001b[3Jbefore-resize\r\nafter-resize");
var resizeClearText = string.Join("\n", resizeClear.SnapshotStyled().Select(line => string.Concat(line.Select(run => run.Text))));
if (!resizeClearText.Contains("before-resize") || !resizeClearText.Contains("after-resize")) throw new InvalidOperationException("ConPTY resize clear removed previous output.");
Console.WriteLine("ConPTY resize-clear preservation test: OK");
await Task.Delay(5100);
resizeClear.Feed("\u001b[3Jdelayed-after-resize");
resizeClearText = string.Join("\n", resizeClear.SnapshotStyled().Select(line => string.Concat(line.Select(run => run.Text))));
if (!resizeClearText.Contains("before-resize") || !resizeClearText.Contains("delayed-after-resize")) throw new InvalidOperationException("Delayed ConPTY clear removed terminal scrollback.");
Console.WriteLine("Delayed ConPTY resize-clear preservation test: OK");
var rowEraseResize = new TerminalBuffer(); rowEraseResize.Resize(80, 10); rowEraseResize.Feed("important output\r\nSwitch#");
rowEraseResize.Resize(60, 10); rowEraseResize.Feed("\u001b[H\u001b[Kimportant output\r\n\u001b[KSwitch#\r\nLoading sed file\r\nLoading alias file");
var rowEraseText = string.Join("\n", rowEraseResize.SnapshotStyled().Select(line => string.Concat(line.Select(run => run.Text))));
if (!rowEraseText.Contains("important output") || !rowEraseText.Contains("Loading alias file")) throw new InvalidOperationException("Row-by-row ACLI redraw removed pre-resize output.");
Console.WriteLine("ACLI row-erase resize preservation test: OK");
var eraseLine = new TerminalBuffer(); eraseLine.Resize(80, 8);
eraseLine.Feed("Port  State  Speed     stale-data\u001b[12G\u001b[K1000\r\n1:1   Up     1000\u001b[K\r\n");
var eraseLineText = string.Join("\n", eraseLine.SnapshotStyled().Select(line => string.Concat(line.Select(run => run.Text))));
if (!eraseLineText.Contains("Port  State") || !eraseLineText.Contains("1:1   Up") || eraseLineText.Contains("stale-data"))
    throw new InvalidOperationException("CSI K erased valid switch command output: " + eraseLineText);
Console.WriteLine("ANSI erase-line switch output test: OK");
var lineEditing = new TerminalBuffer(); lineEditing.Resize(80, 5);
lineEditing.Feed("Switch#show interfaces ethernet all");
lineEditing.Feed("\u001b[14D\u001b[14Pports");
var editedLine = string.Concat(lineEditing.SnapshotStyled().Last().Select(run => run.Text));
if (editedLine.Contains("ethernet all") || !editedLine.Contains("ports"))
    throw new InvalidOperationException("ANSI command-history editing left stale characters: " + editedLine);
lineEditing.Feed("\u001b[3D\u001b[2X");
var erasedCharacters = string.Concat(lineEditing.SnapshotStyled().Last().Select(run => run.Text));
if (erasedCharacters == editedLine) throw new InvalidOperationException("ANSI erase-character did not update the input line.");
Console.WriteLine("ANSI command-history line editing test: OK");
var historyEdit = new TerminalBuffer(); historyEdit.Resize(80, 5);
historyEdit.Feed("Switch#show ports");
historyEdit.Feed("\u001b[5D\b\u001b[P");
var insertionColumn = historyEdit.CursorColumn;
historyEdit.Feed("X");
var historyEditedLine = string.Concat(historyEdit.SnapshotStyled().Last().Select(run => run.Text));
if (historyEdit.CursorColumn != insertionColumn + 1 || historyEdit.CursorColumn >= historyEditedLine.Length)
    throw new InvalidOperationException("History/backspace editing moved the insertion cursor to the end: " + historyEditedLine);
Console.WriteLine("History, left-arrow, backspace and insertion cursor test: OK");
var fullHistoryResize = new TerminalBuffer(); fullHistoryResize.Resize(40, 5);
for (var number = 1; number <= 12; number++) fullHistoryResize.Feed("history-" + number + "\r\n");
fullHistoryResize.Feed("visible-marker"); fullHistoryResize.Resize(60, 8);
fullHistoryResize.Feed("\u001b[2Jhistory-9\r\nhistory-10\r\nhistory-11\r\nhistory-12\r\nvisible-marker\r\nnew-prompt");
var fullHistoryText = string.Join("\n", fullHistoryResize.SnapshotStyled().Select(line => string.Concat(line.Select(run => run.Text))));
if (!fullHistoryText.Contains("history-1") || !fullHistoryText.Contains("history-12") || !fullHistoryText.Contains("new-prompt"))
    throw new InvalidOperationException("Resize did not retain the complete scrollback history.");
if (fullHistoryText.Split("visible-marker").Length - 1 != 1)
    throw new InvalidOperationException("Resize duplicated the visible viewport.");
Console.WriteLine("Full scrollback resize without duplicates test: OK");
var cursor = new TerminalBuffer(); cursor.Feed("Switch#show ports");
var cursorEnd = cursor.CursorColumn; cursor.Feed("\u001b[3D");
if (cursor.CursorColumn != cursorEnd - 3) throw new InvalidOperationException("ANSI cursor-left did not update the terminal caret position.");
cursor.Feed("\u001b[2C");
if (cursor.CursorColumn != cursorEnd - 1) throw new InvalidOperationException("ANSI cursor-right did not update the terminal caret position.");
Console.WriteLine("ANSI left/right caret tracking test: OK");
var asynchronousMessage = new TerminalBuffer(); asynchronousMessage.Resize(80, 8);
asynchronousMessage.Feed("Switch#show ports\u001b7\r\n% Link state changed\u001b8");
var asynchronousSnapshot = asynchronousMessage.SnapshotStyled();
if (asynchronousMessage.CursorLine != 0 || asynchronousMessage.CursorColumn != "Switch#show ports".Length)
    throw new InvalidOperationException("Asynchronous switch output moved the cursor away from the active command: line " + asynchronousMessage.CursorLine + ", column " + asynchronousMessage.CursorColumn + ".");
if (!string.Concat(asynchronousSnapshot[asynchronousMessage.CursorLine].Select(run => run.Text)).Contains("Switch#show ports"))
    throw new InvalidOperationException("The tracked cursor line does not contain the active switch prompt.");
Console.WriteLine("Asynchronous switch-message caret tracking test: OK");
var specialPassword = "pa^'$ word\\tail";
var specialCredential = "user:\"" + specialPassword + "\"";
var argumentTest = new System.Diagnostics.ProcessStartInfo(@"C:\Program Files\ACLI\Perl\bin\perl.exe")
{
    Arguments = "-e \"print $ARGV[0]\" " + AcliProcessArguments.SshLogin("user", specialPassword),
    UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
};
using var argumentProcess = System.Diagnostics.Process.Start(argumentTest);
var credentialResult = await argumentProcess.StandardOutput.ReadToEndAsync();
await argumentProcess.WaitForExitAsync();
if (!credentialResult.Contains(specialCredential, StringComparison.Ordinal))
    throw new InvalidOperationException("Special characters were changed in the ACLI credential argument.");
Console.WriteLine("Special-character ACLI credential argument test: OK");
var splitResize = new TerminalBuffer(); splitResize.Resize(40, 5);
splitResize.Feed("line-a\r\nline-b\r\nline-c\r\nline-d");
splitResize.Resize(25, 2); splitResize.Feed("\u001b[2Jline-a\r\nline-b\r\nline-c\r\nline-d");
var splitResizeLines = splitResize.SnapshotStyled().Select(line => string.Concat(line.Select(run => run.Text))).ToList();
if (splitResizeLines.Count(line => line == "line-a") != 1 || splitResizeLines.Count(line => line == "line-b") != 1)
    throw new InvalidOperationException("Split-view resize duplicated terminal output.");
Console.WriteLine("Split-view resize de-duplication test: OK");
var normalizedPaste = TerminalPasteText.NormalizeLineEndings("show ports\r\ny\nshow vlan\rquit");
if (normalizedPaste != "show ports\ry\rshow vlan\rquit" || normalizedPaste.Contains("\r\r"))
    throw new InvalidOperationException("Clipboard line endings produced duplicate terminal submissions.");
Console.WriteLine("Multiline clipboard paste line-ending test: OK");
