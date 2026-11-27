using NetOps.Workspace.Services;

internal static class TerminalBufferVerification
{
    internal static void Run(Action<bool, string> check)
    {
        static List<string> Lines(TerminalBuffer buffer) => buffer.SnapshotStyled()
            .Select(line => string.Concat(line.Select(run => run.Text)))
            .ToList();

        var hpPager = new TerminalBuffer(true);
        hpPager.Resize(100, 8);
        hpPager.Feed("vlan 1\r\n   untagged 1-24\r\n-- MORE --, next page: Space, next line: Enter, quit: Control-C");
        var hpPagerDetected = hpPager.TryDismissPager();
        hpPager.Feed("vlan 2\n   tagged Trk1\nHP-Switch#");
        var hpLines = Lines(hpPager);
        var hpText = string.Join("\n", hpLines);
        check(hpPagerDetected
            && !hpText.Contains("MORE", StringComparison.OrdinalIgnoreCase)
            && hpLines.Contains("vlan 1")
            && hpLines.Contains("   untagged 1-24")
            && hpLines.Contains("vlan 2")
            && hpLines.Contains("   tagged Trk1")
            && hpLines[^1] == "HP-Switch#",
            "HP/Aruba pager prompt is removed before the next output page");
        check(hpPager.CursorLine == hpLines.Count - 1 && hpPager.CursorColumn == "HP-Switch#".Length,
            "HP/Aruba output leaves the caret at the final prompt");

        var lineFeeds = new TerminalBuffer(true);
        lineFeeds.Resize(80, 6);
        lineFeeds.Feed("1  Up  1000FDx\n2  Down  1000FDx\nHP-Switch#");
        var lineFeedLines = Lines(lineFeeds);
        check(lineFeedLines[0] == "1  Up  1000FDx"
            && lineFeedLines[1] == "2  Down  1000FDx"
            && lineFeedLines[2] == "HP-Switch#",
            "bare line feeds start HP/Aruba table rows at column zero");

        var fabricEngineLineFeeds = new TerminalBuffer();
        fabricEngineLineFeeds.Resize(80, 6);
        fabricEngineLineFeeds.Feed("abc\nx");
        var fabricEngineLines = Lines(fabricEngineLineFeeds);
        check(fabricEngineLines[0] == "abc" && fabricEngineLines[1] == "   x",
            "Fabric Engine retains standard VT line-feed cursor behaviour");
        check(TerminalDeviceBehavior.UsesHpArubaPagerCompatibility("HP J9729A 2920-48G-POE+ Switch")
            && TerminalDeviceBehavior.UsesHpArubaPagerCompatibility("Aruba-2930F-48G-4SFPP")
            && !TerminalDeviceBehavior.UsesHpArubaPagerCompatibility("5520-24X-FabricEngine"),
            "HP/Aruba terminal compatibility is not applied to Fabric Engine devices");

        var rawRuntime = new TerminalBuffer(false, false, false);
        rawRuntime.Feed("VSP-7400 FabricEngine VOSS\r\nraw output");
        check(!rawRuntime.VossCommandRedrawCompactionEnabled,
            "raw ConPTY buffer does not enable device-specific behavior from terminal output");
        check(TerminalDeviceBehavior.UsesVossCommandRedrawCompaction("5520-24X-FabricEngine 9.4.2.0")
            && TerminalDeviceBehavior.UsesVossCommandRedrawCompaction("5520-24X 9.4.2.0")
            && TerminalDeviceBehavior.UsesVossCommandRedrawCompaction("VSP 7400 8.10.6.0")
            && !TerminalDeviceBehavior.UsesVossCommandRedrawCompaction("5520-24X-SwitchEngine 32.7.1.5"),
            "Fabric Engine redraw handling also recognizes legacy model-plus-VOSS-version descriptions");
        check(TerminalDeviceBehavior.IsVossRuntimeOutput("acli.pl: Detected VSP-8284-XSQ (e4-5d-52-3d-d8-00) Single CPU system")
            && TerminalDeviceBehavior.IsVossRuntimeOutput("\rC2-DE-OBR-01P-3.3:1#% ")
            && TerminalDeviceBehavior.IsVossRuntimeOutput("--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--")
            && !TerminalDeviceBehavior.IsVossRuntimeOutput("Aruba-2930F# show interfaces"),
            "runtime terminal output identifies VOSS without relying on saved session metadata");

        var runtimeDetectedVoss = new TerminalBuffer();
        runtimeDetectedVoss.Feed("acli.pl: Detected VSP-8284-XSQ (00-11-22-33-44-55) Single CPU system\r\n");
        runtimeDetectedVoss.Feed("C2-DE-OBR-01P-3.3:1#% show int gig\r\n"
            + string.Concat(Enumerable.Repeat("\r\n", 12))
            + "               show int gig\r\nresult row");
        var runtimeDetectedLines = Lines(runtimeDetectedVoss);
        var runtimePrompt = runtimeDetectedLines.FindIndex(line => line.Contains("#% show int gig", StringComparison.Ordinal));
        var runtimeResult = runtimeDetectedLines.FindIndex(line => line == "result row");
        check(runtimeDetectedVoss.VossCommandRedrawCompactionEnabled
            && runtimePrompt >= 0
            && runtimeResult == runtimePrompt + 1
            && !runtimeDetectedLines.Any(line => line.Trim() == "show int gig"),
            "runtime-detected VOSS sessions compact the first command redraw and viewport gap");
        check(TerminalVtDiagnosticLog.Escape("row\r\n\u001b[40;1H--More--") == "row\\r\\n\\e[40;1H--More--",
            "VT diagnostic trace preserves cursor and pager controls in escaped form");

        var linuxReadline = new TerminalBuffer();
        const string linuxPrompt = "root@linux:~$ ";
        linuxReadline.Feed("\u001b[16;1H" + linuxPrompt);
        foreach (var character in "tcpd")
        {
            linuxReadline.Feed(character + " \b");
            var cursor = linuxReadline.CursorColumn + 1;
            linuxReadline.Feed($"\u001b[HL\u001b[16;{cursor}H");
        }
        for (var index = 0; index < 4; index++)
        {
            linuxReadline.Feed("\b\u001b[K \b");
            // ACLI/ConPTY has been observed returning a stale CUP column three
            // cells to the right after readline processed Backspace.
            var staleCursor = linuxReadline.CursorColumn + 4;
            linuxReadline.Feed($"\u001b[HL\u001b[16;{staleCursor}H");
        }
        var linuxLines = Lines(linuxReadline);
        check(linuxLines.Any(line => line.TrimEnd() == linuxPrompt.TrimEnd())
            && !linuxLines.Any(line => line.Contains("tcpd", StringComparison.Ordinal))
            && linuxReadline.CursorColumn == linuxPrompt.Length,
            "ACLI Linux repaint markers retain the readline cursor after Backspace");

        var vtLines = new TerminalBuffer();
        vtLines.Resize(80, 6);
        vtLines.Feed("first\u001bEsecond\u001bDthird");
        var indexedLines = Lines(vtLines);
        check(indexedLines[0] == "first"
            && indexedLines[1] == "second"
            && indexedLines[2].EndsWith("third", StringComparison.Ordinal),
            "VT index and next-line controls update terminal rows");

        var longPage = new TerminalBuffer();
        longPage.Resize(100, 24);
        for (var port = 1; port <= 17; port++) longPage.Feed($"1/{port} Up 1000FDx\r\n");
        longPage.Feed("-- MORE --, next page: Space, next line: Enter, quit: Control-C");
        var longPageDetected = longPage.TryDismissPager();
        for (var port = 18; port <= 40; port++) longPage.Feed($"1/{port} Up 1000FDx\r\n");
        longPage.Feed("HP-Switch#");
        var longPageLines = Lines(longPage);
        check(longPageDetected
            && Enumerable.Range(1, 40).All(port => longPageLines.Count(line => line.StartsWith($"1/{port} ", StringComparison.Ordinal)) == 1)
            && longPageLines[^1] == "HP-Switch#",
            "HP/Aruba pagination preserves every row across viewport pages");

        var lineByLinePager = new TerminalBuffer();
        lineByLinePager.Resize(100, 24);
        for (var port = 1; port <= 10; port++) lineByLinePager.Feed($"1/{port} Up 1000FDx\r\n");
        var everyPromptDetected = true;
        for (var port = 11; port <= 30; port++)
        {
            lineByLinePager.Feed("-- MORE --, next page: Space, next line: Enter, quit: Control-C");
            everyPromptDetected &= lineByLinePager.TryDismissPager();
            lineByLinePager.Feed($"1/{port} Up 1000FDx\r\n");
        }
        lineByLinePager.Feed("HP-Switch#");
        var lineByLineLines = Lines(lineByLinePager);
        check(everyPromptDetected
            && Enumerable.Range(1, 30).All(port => lineByLineLines.Count(line => line.StartsWith($"1/{port} ", StringComparison.Ordinal)) == 1)
            && !string.Join("\n", lineByLineLines).Contains("MORE", StringComparison.OrdinalIgnoreCase)
            && lineByLineLines[^1] == "HP-Switch#"
            && lineByLinePager.IsAtCommandPrompt(),
            "twenty HP/Aruba Enter continuations preserve output and remove every pager prompt");

        var stalePager = new TerminalBuffer();
        stalePager.Resize(40, 5);
        stalePager.Feed("-- MORE --, next page: Space, next line: Enter\r\n");
        for (var line = 0; line < 8; line++) stalePager.Feed($"line {line}\r\n");
        check(!stalePager.TryDismissPager(),
            "pager text in scrollback cannot trigger another continuation");

        var clearedScreen = new TerminalBuffer();
        clearedScreen.Resize(80, 6);
        clearedScreen.Feed("old output\r\nSwitch#");
        clearedScreen.ClearScreen();
        var clearedLines = Lines(clearedScreen);
        check(clearedLines.Count >= 8
            && clearedLines[0] == "old output"
            && clearedLines[1] == "Switch#"
            && clearedLines.Skip(clearedLines.Count - 6).All(string.IsNullOrEmpty),
            "clear screen hides archived output behind a complete empty viewport");

        var abortedPager = new TerminalBuffer();
        abortedPager.Resize(100, 30);
        abortedPager.Feed("table row 1\r\ntable row 2\r\n");
        abortedPager.Feed("\u001b[30;1H-- MORE --, next page: Space, next line: Enter, quit: Control-C");
        var abortedPagerDetected = abortedPager.TryDismissPager(false);
        abortedPager.Feed("Switch#\r\nSwitch# show interfaces\r\nresult\r\nSwitch#");
        var abortedLines = Lines(abortedPager);
        var firstPrompt = abortedLines.FindIndex(line => line == "Switch#");
        var lastTableRow = abortedLines.FindIndex(line => line == "table row 2");
        check(abortedPagerDetected
            && firstPrompt == lastTableRow + 1
            && abortedLines.Contains("Switch# show interfaces")
            && !string.Join("\n", abortedLines).Contains("MORE", StringComparison.OrdinalIgnoreCase),
            "quitting a pager removes the unused viewport gap before the next command");

        var positionedContinuation = new TerminalBuffer();
        positionedContinuation.Resize(100, 40);
        positionedContinuation.Feed("page one row 1\r\npage one row 2\r\n");
        positionedContinuation.Feed("\u001b[40;1H--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--");
        var positionedPromptDetected = positionedContinuation.TryDismissPager();
        positionedContinuation.Feed("\u001b[40;1Hpage two row 1\r\npage two row 2\r\nSwitch#");
        var positionedLines = Lines(positionedContinuation);
        var pageOneEnd = positionedLines.FindIndex(line => line == "page one row 2");
        var pageTwoStart = positionedLines.FindIndex(line => line == "page two row 1");
        check(positionedPromptDetected
            && pageTwoStart == pageOneEnd + 1
            && positionedLines.Contains("page two row 2")
            && !string.Join("\n", positionedLines).Contains("More", StringComparison.OrdinalIgnoreCase),
            "Fabric Engine pager continuation ignores the reused bottom-row cursor position");

        var repositionedContinuation = new TerminalBuffer();
        repositionedContinuation.Resize(100, 40);
        repositionedContinuation.Feed("first page row\r\n\u001b[40;1H--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--");
        var repositionedPromptDetected = repositionedContinuation.TryDismissPager();
        // Fabric Engine can home the cursor before positioning the actual next
        // page near the bottom of the viewport. Neither cursor move represents
        // printable blank output.
        repositionedContinuation.Feed("\u001b[1;1H\u001b[30;1Hsecond page row\r\n\u001b[40;1H--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--");
        var secondRepositionedPromptDetected = repositionedContinuation.TryDismissPager();
        repositionedContinuation.Feed("\u001b[1;1H\u001b[35;1Hthird page row\r\nSwitch#");
        var repositionedLines = Lines(repositionedContinuation);
        var firstIndex = repositionedLines.FindIndex(line => line.Contains("first page row", StringComparison.Ordinal));
        var secondIndex = repositionedLines.FindIndex(line => line.Contains("second page row", StringComparison.Ordinal));
        var thirdIndex = repositionedLines.FindIndex(line => line.Contains("third page row", StringComparison.Ordinal));
        check(repositionedPromptDetected
            && secondRepositionedPromptDetected
            && firstIndex >= 0
            && secondIndex == firstIndex + 1
            && thirdIndex == secondIndex + 1,
            "Fabric Engine repositioned pager pages do not add viewport-sized blank gaps");

        var resizedFabricEngine = new TerminalBuffer();
        resizedFabricEngine.Resize(80, 8);
        resizedFabricEngine.Feed("output before resize\r\nSwitch#");
        resizedFabricEngine.Resize(180, 40);
        resizedFabricEngine.Feed("\u001b[40;1Hshow log file tail\r\nfirst result row\r\n");
        resizedFabricEngine.Feed("\u001b[40;1H--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--");
        var resizedPagerDetected = resizedFabricEngine.TryDismissPager();
        resizedFabricEngine.Feed("\u001b[40;1Hsecond result row\r\nSwitch#");
        var resizedLines = Lines(resizedFabricEngine);
        var beforeResizeIndex = resizedLines.FindIndex(line => line == "Switch#");
        var resizedCommandIndex = resizedLines.FindIndex(line => line == "show log file tail");
        var firstResultIndex = resizedLines.FindIndex(line => line == "first result row");
        var secondResultIndex = resizedLines.FindIndex(line => line == "second result row");
        check(resizedPagerDetected
            && resizedCommandIndex == beforeResizeIndex + 1
            && firstResultIndex == resizedCommandIndex + 1
            && secondResultIndex == firstResultIndex + 1
            && !resizedLines.Skip(beforeResizeIndex).Any(string.IsNullOrEmpty),
            "Fabric Engine output stays compact after the terminal window is enlarged");

        // ResizePseudoConsole may synchronously return a complete VOSS viewport
        // repaint. TerminalView therefore arms the buffer with its new geometry
        // before calling ConPTY. Replaying the old viewport from HOME must replace
        // the live screen and must not archive a second copy of those rows.
        var synchronousResizeRedraw = new TerminalBuffer(false, true);
        synchronousResizeRedraw.Resize(175, 29);
        var resizeViewport = string.Join("\r\n", new[]
        {
            "1 2026-11-11T19:33:01.166Z Switch CP1 SSH new session login",
            "1 2026-11-11T19:33:01.150Z Switch CP1 authentication succeeded",
            "1 2026-11-11T19:32:51.781Z Switch CP1 certificate unavailable",
            "Switch:1#%",
            "Switch:1#% ifup",
            "       alias% show interfaces gigabitEthernet interface ||up\\s+up",
            "Command Execution Time: Wed Nov 11 19:37:14 2026 UTC",
            "Port Interface",
            "1/1 192 1000BaseTX up up",
            "Switch:1#%"
        });
        synchronousResizeRedraw.Feed(resizeViewport);
        synchronousResizeRedraw.Resize(175, 30);
        synchronousResizeRedraw.Feed("\u001b[?25l\u001b[H" + resizeViewport.Replace("\r\n", "\u001b[K\r\n") + "\u001b[K\u001b[29;15H\u001b[?25h");
        var synchronousResizeLines = Lines(synchronousResizeRedraw);
        check(synchronousResizeLines.Count(line => line.Contains("SSH new session login", StringComparison.Ordinal)) == 1
            && synchronousResizeLines.Count(line => line.Contains("Command Execution Time:", StringComparison.Ordinal)) == 1
            && synchronousResizeLines.Count(line => line.Trim() == "1/1 192 1000BaseTX up up") == 1,
            "synchronous ConPTY viewport redraw after resize replaces live rows without duplicate output");

        var delayedResizeRedraw = new TerminalBuffer(false, true);
        delayedResizeRedraw.Resize(80, 8);
        delayedResizeRedraw.Feed("output before delayed redraw\r\nSwitch#");
        delayedResizeRedraw.Resize(180, 40);
        typeof(TerminalBuffer).GetField("resizeRedrawUntil", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(delayedResizeRedraw, 0L);
        delayedResizeRedraw.Feed("\u001b[40;8H");
        delayedResizeRedraw.Feed("show sys-info\r\nresult after delayed redraw\r\nSwitch#");
        var delayedResizeLines = Lines(delayedResizeRedraw);
        var delayedPromptIndex = delayedResizeLines.FindIndex(line => line == "Switch#");
        var delayedCommandIndex = delayedResizeLines.FindIndex(line => line.Trim() == "show sys-info");
        var delayedResultIndex = delayedResizeLines.FindIndex(line => line == "result after delayed redraw");
        check(delayedPromptIndex >= 0
            && delayedCommandIndex == delayedPromptIndex + 1
            && delayedResultIndex == delayedCommandIndex + 1
            && !delayedResizeLines.Skip(delayedPromptIndex).Take(delayedResultIndex - delayedPromptIndex).Any(string.IsNullOrEmpty),
            "delayed Fabric Engine redraw after a resize remains compact after the cleanup timer expires");

        var latePagerRecognition = new TerminalBuffer();
        latePagerRecognition.Resize(180, 50);
        latePagerRecognition.Feed("page one result\r\n\u001b[50;1H--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--");
        // Model a continuation that reached the switch before PreviewKeyDown
        // managed to remove the pager row from the UI buffer.
        latePagerRecognition.Feed("\u001b[50;1Hpage two result\r\nSwitch#");
        var latePagerLines = Lines(latePagerRecognition);
        var lateFirstIndex = latePagerLines.FindIndex(line => line == "page one result");
        var lateSecondIndex = latePagerLines.FindIndex(line => line == "page two result");
        check(lateFirstIndex >= 0
            && lateSecondIndex == lateFirstIndex + 1
            && !string.Join("\n", latePagerLines).Contains("More", StringComparison.OrdinalIgnoreCase)
            && latePagerRecognition.CursorLine == latePagerLines.Count - 1,
            "late Fabric Engine pager recognition removes the stale prompt and keeps the cursor at the final line");

        var narrowPositionedContinuation = new TerminalBuffer();
        narrowPositionedContinuation.Resize(34, 12);
        narrowPositionedContinuation.Feed("page one row 1\r\npage one row 2\r\n");
        narrowPositionedContinuation.Feed("\u001b[12;1H--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--");
        var narrowPromptDetected = narrowPositionedContinuation.TryDismissPager();
        narrowPositionedContinuation.Feed("\u001b[12;1Hcontinuation row that wraps across the narrow terminal width\r\n");
        narrowPositionedContinuation.Feed("\u001b[13;1Hfinal row\r\nSwitch#");
        var narrowLines = Lines(narrowPositionedContinuation);
        var narrowPageOneEnd = narrowLines.FindIndex(line => line == "page one row 2");
        var narrowPageTwoStart = narrowLines.FindIndex(line => line.StartsWith("continuation row", StringComparison.Ordinal));
        check(narrowPromptDetected
            && narrowPageTwoStart == narrowPageOneEnd + 1
            && !narrowLines.Skip(narrowPageTwoStart).TakeWhile(line => line != "Switch#").Any(string.IsNullOrEmpty)
            && !string.Join("\n", narrowLines).Contains("More", StringComparison.OrdinalIgnoreCase),
            "wrapped Fabric Engine pager output remains compact in a small terminal window");

        var finalPromptAboveStaleRows = new TerminalBuffer();
        finalPromptAboveStaleRows.Resize(80, 12);
        finalPromptAboveStaleRows.Feed("page one\r\n\u001b[12;1H--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--");
        var finalPromptPagerDetected = finalPromptAboveStaleRows.TryDismissPager();
        finalPromptAboveStaleRows.Feed("\u001b[1;1Hnew row 1\u001b[6;1Hstale row below prompt\u001b[5;1HSwitch#");
        var finalPromptLines = Lines(finalPromptAboveStaleRows);
        check(finalPromptPagerDetected
            && finalPromptLines.Contains("new row 1")
            && finalPromptLines[^1] == "Switch#"
            && !finalPromptLines.Contains("stale row below prompt")
            && finalPromptAboveStaleRows.CursorLine == finalPromptLines.Count - 1,
            "final prompt written above stale page rows removes the unused terminal area");

        var vossScrollRegion = new TerminalBuffer();
        vossScrollRegion.Feed("\u001b[1;1Hfixed header\u001b[40;1Hfixed footer");
        vossScrollRegion.Feed("\u001b[2;39r\u001b[?6h\u001b[1;1H" + string.Join("\r\n", Enumerable.Range(1, 39).Select(index => $"row {index}")));
        var vossRegionLines = Lines(vossScrollRegion);
        check(vossRegionLines[0] == "fixed header"
            && vossRegionLines.Contains("row 39")
            && vossRegionLines[^1] == "fixed footer",
            "VOSS DEC scroll regions keep fixed rows and interpret origin-relative cursor positions");

        vossScrollRegion.Feed("\u001b[?6l\u001b[r\u001b[40;1H\u001b[2KVOSS#");
        var vossPromptLines = Lines(vossScrollRegion);
        check(vossPromptLines[^1] == "VOSS#"
            && vossScrollRegion.CursorLine == vossPromptLines.Count - 1
            && vossScrollRegion.CursorColumn == "VOSS#".Length,
            "VOSS origin reset leaves the prompt and caret on the final terminal row");

        var vossViewportDebris = new TerminalBuffer();
        vossViewportDebris.Feed("1/13 up down\r\n\u001b[18;1Ha\u001b[40;1H--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--");
        var debrisPagerDetected = vossViewportDebris.TryDismissPager();
        vossViewportDebris.Feed("\u001b[25;1H1/14 up down\r\nVOSS#");
        var debrisLines = Lines(vossViewportDebris);
        var firstPort = debrisLines.FindIndex(line => line == "1/13 up down");
        var secondPort = debrisLines.FindIndex(line => line == "1/14 up down");
        check(debrisPagerDetected
            && firstPort >= 0
            && secondPort == firstPort + 1
            && !debrisLines.Contains("a")
            && !debrisLines.Skip(firstPort).Take(secondPort - firstPort).Any(string.IsNullOrEmpty),
            "VOSS pager archive removes viewport-sized gaps and isolated cursor debris");

        var vossCommandRedraw = new TerminalBuffer(false, true);
        vossCommandRedraw.Feed("SWVTRZ1-C1:1#% show int gig\r\n\r\n\r\n\r\n\r\n\r\n\r\n               show int gig\r\n*** command output ***\r\nSWVTRZ1-C1:1#%");
        var vossCommandLines = Lines(vossCommandRedraw);
        var promptCommandIndex = vossCommandLines.FindIndex(line => line.Contains("#% show int gig", StringComparison.Ordinal));
        var commandOutputIndex = vossCommandLines.FindIndex(line => line == "*** command output ***");
        check(promptCommandIndex >= 0
            && commandOutputIndex == promptCommandIndex + 1
            && vossCommandLines.Count(line => line.Trim() == "show int gig") == 0
            && !vossCommandLines.Skip(promptCommandIndex).Take(commandOutputIndex - promptCommandIndex).Any(string.IsNullOrWhiteSpace),
            "VOSS command redraw removes the duplicated indented command and its viewport gap");

        var vossExpandedCommandRedraw = new TerminalBuffer(false, true);
        vossExpandedCommandRedraw.Feed("C1-DE-OBR-11C-7.2:1#% show vlan i-s\r\n"
            + string.Concat(Enumerable.Repeat("\r\n", 15))
            + "                      show vlan i-sid\r\nresult row");
        var expandedCommandLines = Lines(vossExpandedCommandRedraw);
        var abbreviatedPromptIndex = expandedCommandLines.FindIndex(line => line.Contains("#% show vlan i-s", StringComparison.Ordinal));
        var expandedResultIndex = expandedCommandLines.FindIndex(line => line == "result row");
        check(abbreviatedPromptIndex >= 0
            && expandedResultIndex == abbreviatedPromptIndex + 1
            && !expandedCommandLines.Any(line => line.Trim() == "show vlan i-sid"),
            "VOSS redraw compaction recognizes expanded command abbreviations");

        var vossQuitRedraw = new TerminalBuffer(false, true);
        vossQuitRedraw.Resize(80, 12);
        vossQuitRedraw.Feed("log row 1\r\nlog row 2\r\n\u001b[12;1H--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--");
        var quitPagerDetected = vossQuitRedraw.TryDismissPager(false);
        vossQuitRedraw.Feed("\r\u001b[59X\u001b[H1\u001b[12;1HAMB-CORE-02:1#% ");
        // ACLI repeats the HOME marker and bottom-row cursor move for every
        // character typed at the prompt.
        vossQuitRedraw.Feed("\u001b[H1\u001b[12;17Hi\u001b[H1\u001b[12;18Hf\u001b[H1\u001b[12;19Hu\u001b[H1\u001b[12;20Hp");
        var quitRedrawLines = Lines(vossQuitRedraw);
        var quitLogEnd = quitRedrawLines.FindIndex(line => line == "log row 2");
        var quitPrompt = quitRedrawLines.FindIndex(line => line == "AMB-CORE-02:1#% ifup");
        check(quitPagerDetected
            && quitPrompt == quitLogEnd + 1
            && !quitRedrawLines.Any(line => line.StartsWith("1MB-CORE", StringComparison.Ordinal))
            && !quitRedrawLines.Skip(quitLogEnd).Take(quitPrompt - quitLogEnd).Any(string.IsNullOrWhiteSpace),
            "VOSS pager quit keeps ACLI HOME redraw markers out of output and the prompt directly below the command");

        var vossLetterRedraw = new TerminalBuffer(false, true);
        vossLetterRedraw.Resize(163, 39);
        vossLetterRedraw.Feed("LC-DE-OBR-01-001:1#% show khi resource-scaling\r\nresult row\r\n");
        vossLetterRedraw.Feed("\u001b[H" + "L\u001b[3;1H");
        vossLetterRedraw.Feed("next row\r\n\u001b[39;1H--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--");
        var letterPagerDetected = vossLetterRedraw.TryDismissPager(false);
        vossLetterRedraw.Feed("\u001b[H" + "R\u001b[5;1HLC-DE-OBR-01-001:1#% ");
        var letterRedrawLines = Lines(vossLetterRedraw);
        check(letterPagerDetected
            && !letterRedrawLines.Any(line => line == "L" || line == "R")
            && letterRedrawLines.Contains("result row")
            && letterRedrawLines.Contains("next row")
            && letterRedrawLines[^1] == "LC-DE-OBR-01-001:1#% ",
            "VOSS letter-based HOME repaint markers do not create cursor gaps or visible debris");

        var vossCompletedFinalPage = new TerminalBuffer(false, true);
        vossCompletedFinalPage.Resize(163, 39);
        vossCompletedFinalPage.Feed("first page row\r\n\u001b[39;1H--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--");
        var firstCompletedPage = vossCompletedFinalPage.TryDismissPager();
        vossCompletedFinalPage.Feed("second page row\r\n--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--\u001b[39;59H");
        var secondCompletedPage = vossCompletedFinalPage.TryDismissPager();
        vossCompletedFinalPage.Feed("** Details:\r\n *N1 - physical nodes\r\n *N2 - BEBs\r\nLC-DE-OBR-01-001:1#%\u001b[143X\u001b[143C\u001b[39;22H");
        var completedFinalLines = Lines(vossCompletedFinalPage);
        var detailsIndex = completedFinalLines.FindIndex(line => line == "** Details:");
        var completedPromptIndex = completedFinalLines.FindIndex(line => line.TrimEnd() == "LC-DE-OBR-01-001:1#%");
        check(firstCompletedPage
            && secondCompletedPage
            && completedFinalLines.Contains("second page row")
            && detailsIndex >= 0
            && completedPromptIndex == detailsIndex + 3
            && completedPromptIndex == completedFinalLines.Count - 1
            && vossCompletedFinalPage.CursorLine == completedPromptIndex
            && vossCompletedFinalPage.CursorColumn == 21,
            "VOSS final pager page ignores a bottom-row CUP appended after the final prompt");

        var vossSplitPagedRow = new TerminalBuffer(false, true);
        vossSplitPagedRow.Resize(253, 59);
        vossSplitPagedRow.Feed("first page row\r\n\u001b[59;1H--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--");
        var splitPageDetected = vossSplitPagedRow.TryDismissPager();
        // This is the sequence captured from `show ip vrrp add`: the first
        // columns are written normally, then ACLI returns to the physical last
        // row at column 27 before appending MAC address and state columns.
        vossSplitPagedRow.Feed("\u001b[?25l\r\u001b[59X\u001b[59C\r\u001b[36m\u001b[H1\u001b[59;1H"
            + "108      108      \u001b[36m10.2.8.1\u001b[m\u001b[227X\u001b[227C\u001b[59;27H\u001b[?25h"
            + "        \u001b[95m00:00:5e:00:01:6c\u001b[m  Master   Enabled  110   1   2        config\r\n"
            + "next table row");
        var splitPagedLines = Lines(vossSplitPagedRow);
        var splitRowIndex = splitPagedLines.FindIndex(line => line.Contains("10.2.8.1", StringComparison.Ordinal));
        var nextSplitRowIndex = splitPagedLines.FindIndex(line => line == "next table row");
        check(splitPageDetected
            && splitRowIndex >= 0
            && splitPagedLines[splitRowIndex].Contains("00:00:5e:00:01:6c", StringComparison.Ordinal)
            && nextSplitRowIndex == splitRowIndex + 1,
            "VOSS bottom-row CUP continues the current logical table row without a blank viewport gap");

        var vossClearedPagedRow = new TerminalBuffer(false, true);
        vossClearedPagedRow.Resize(142, 31);
        vossClearedPagedRow.Feed("first page row\r\n\u001b[31;1H--More (q=Quit, space/return=Continue, ^P=Toggle on/off)--");
        var clearedPageDetected = vossClearedPagedRow.TryDismissPager();
        vossClearedPagedRow.Feed("route 1\r\nroute 2\r\n\u001b[128X\u001b[128C\u001b[31;15Hroute 3\r\nroute 4");
        var clearedPagedLines = Lines(vossClearedPagedRow);
        var firstRouteIndex = clearedPagedLines.FindIndex(line => line == "route 1");
        check(clearedPageDetected
            && firstRouteIndex >= 0
            && clearedPagedLines[firstRouteIndex + 1] == "route 2"
            && clearedPagedLines[firstRouteIndex + 2].TrimStart() == "route 3"
            && clearedPagedLines[firstRouteIndex + 3] == "route 4",
            "VOSS cleared bottom-row repaint does not inject an empty viewport block");

        var vossAliasGap = new TerminalBuffer(false, true);
        vossAliasGap.Feed("AMB-CORE-02:1#% ifup\r\n         alias% show interfaces gigabitEthernet interface ||up\\s+up\r\n"
            + string.Concat(Enumerable.Repeat("\r\n", 41))
            + "************************************************************************************\r\nresult");
        var aliasGapLines = Lines(vossAliasGap);
        var aliasLine = aliasGapLines.FindIndex(line => line.TrimStart().StartsWith("alias%", StringComparison.Ordinal));
        var aliasHeader = aliasGapLines.FindIndex(line => line.StartsWith("***", StringComparison.Ordinal));
        check(aliasLine >= 0 && aliasHeader == aliasLine + 1,
            "VOSS alias redraw removes viewport-height empty rows before command output");

        var vossIdlePromptGap = new TerminalBuffer(false, true);
        vossIdlePromptGap.Feed("C1-DE-OBR-11C-7.2:1#%\r\nC1-DE-OBR-11C-7.2:1#%\r\n"
            + string.Concat(Enumerable.Repeat("\r\n", 15))
            + "C1-DE-OBR-11C-7.2:1#% show ip interface\r\nresult");
        var idlePromptGapLines = Lines(vossIdlePromptGap);
        var idlePromptIndex = idlePromptGapLines.FindIndex(line => line.Contains("#% show ip interface", StringComparison.Ordinal));
        check(idlePromptIndex > 0
            && idlePromptGapLines[idlePromptIndex - 1] == "C1-DE-OBR-11C-7.2:1#%"
            && !idlePromptGapLines.Take(idlePromptIndex).Any(string.IsNullOrWhiteSpace),
            "VOSS idle prompt redraw removes the unused physical viewport before the next command");

        var repeatedVossPrompt = new TerminalBuffer(false, true);
        repeatedVossPrompt.Feed("C1-DE-OBR-11C-7.2:1#%\r\nC1-DE-OBR-11C-7.2:1#%\r\nC1-DE-OBR-11C-7.2:1#%\r\nC1-DE-OBR-11C-7.2:1#\r\nnext");
        var repeatedPromptLines = Lines(repeatedVossPrompt);
        check(repeatedPromptLines.Count(line => line == "C1-DE-OBR-11C-7.2:1#%") == 1
            && repeatedPromptLines.Count(line => line == "C1-DE-OBR-11C-7.2:1#") == 1,
            "VOSS redraw compaction removes only identical repeated prompts and preserves prompt mode changes");

        var explicitEmptyEnter = new TerminalBuffer(false, true);
        explicitEmptyEnter.Feed("SW-Desk01:1#% ");
        explicitEmptyEnter.PreserveNextIdlePrompt();
        explicitEmptyEnter.Feed("\r\nSW-Desk01:1#% ");
        explicitEmptyEnter.PreserveNextIdlePrompt();
        explicitEmptyEnter.Feed("\r\nSW-Desk01:1#% ");
        var explicitEmptyEnterLines = Lines(explicitEmptyEnter);
        check(explicitEmptyEnterLines.Count(line => line.TrimEnd() == "SW-Desk01:1#%") == 3,
            "VOSS empty Enter input preserves each intentionally created prompt line");

        var vossInitialPromptFocus = new TerminalBuffer(false, true);
        vossInitialPromptFocus.Resize(260, 57);
        vossInitialPromptFocus.Feed("acli.pl: ready\r\nLA-DE-OBR-01-029:1#%  \b\u001b[H"
            + "L\u001b[3;22H");
        var initialPromptLines = Lines(vossInitialPromptFocus);
        check(initialPromptLines[^1].TrimEnd() == "LA-DE-OBR-01-029:1#%"
            && vossInitialPromptFocus.CursorLine == initialPromptLines.Count - 1
            && vossInitialPromptFocus.CursorColumn == 21,
            "VOSS initial login repaint keeps focus and caret directly behind the first prompt");

        var vossActiveInputFocus = new TerminalBuffer(false, true);
        vossActiveInputFocus.Resize(303, 58);
        const string activePrompt = "C1-DE-OBR-11C-7.2:1#%";
        vossActiveInputFocus.Feed("acli.pl: ready\r\n" + activePrompt + "  \b");
        foreach (var character in "ipa")
        {
            vossActiveInputFocus.Feed(character + " \b\u001b[H" + "L\u001b[3;"
                + (activePrompt.Length + 3 + "ipa".IndexOf(character)) + "H");
        }
        var activeInputLines = Lines(vossActiveInputFocus);
        check(activeInputLines.Count(line => line.StartsWith(activePrompt, StringComparison.Ordinal)) == 1
            && activeInputLines[^1].TrimEnd() == activePrompt + " ipa"
            && vossActiveInputFocus.CursorLine == activeInputLines.Count - 1
            && vossActiveInputFocus.CursorColumn == (activePrompt + " ipa").Length,
            "VOSS per-keystroke HOME repaint keeps an active command on the prompt row");

        var vossWrappedAnsi = new TerminalBuffer(false, true);
        vossWrappedAnsi.Resize(163, 47);
        vossWrappedAnsi.Feed("1/2  100GbCR4  \u001b[1m\u001b[32mup\u001b[3\r\n9m\u001b[0m  up\r\n");
        var wrappedAnsiLines = Lines(vossWrappedAnsi);
        check(wrappedAnsiLines.Contains("1/2  100GbCR4  up  up")
            && !wrappedAnsiLines.Any(line => line.Contains("9m", StringComparison.Ordinal)),
            "VOSS ignores a physical line break injected inside an ANSI CSI sequence");

        var vossRepeatedEscape = new TerminalBuffer(false, true);
        vossRepeatedEscape.Resize(163, 47);
        vossRepeatedEscape.Feed("LC-DE-OBR-01-001:1#%  \b\u001b[H");
        vossRepeatedEscape.Feed("L\u001b\u001b[13;22H");
        var repeatedEscapeLines = Lines(vossRepeatedEscape);
        check(repeatedEscapeLines.Any(line => line.TrimEnd() == "LC-DE-OBR-01-001:1#%")
            && !repeatedEscapeLines.Any(line => line.Contains("[13;22H", StringComparison.Ordinal)),
            "VOSS repeated ESC repaint keeps CUP control bytes out of terminal output");

        var vossInterruptedSgr = new TerminalBuffer(false, true);
        vossInterruptedSgr.Resize(163, 47);
        vossInterruptedSgr.Feed("1/13  up\u001b[3");
        vossInterruptedSgr.Feed("\u001b[47;115H\r\n9m\u001b[0m");
        var interruptedSgrLines = Lines(vossInterruptedSgr);
        check(interruptedSgrLines.Any(line => line.StartsWith("1/13  up", StringComparison.Ordinal))
            && !interruptedSgrLines.Any(line => line.Contains("47;115H", StringComparison.Ordinal)
                || line.Trim() == "9m"),
            "VOSS interrupted SGR tails do not appear as cursor text or standalone output");

        var vossMarkerlessHome = new TerminalBuffer(false, true);
        vossMarkerlessHome.Resize(163, 47);
        vossMarkerlessHome.Feed("result row\r\nLC-DE-OBR-01-001:1#%  \b");
        vossMarkerlessHome.Feed("\u001b[H\u001b\u001b[47;22H");
        var markerlessHomeLines = Lines(vossMarkerlessHome);
        var markerlessPrompt = markerlessHomeLines.FindIndex(line => line.TrimEnd() == "LC-DE-OBR-01-001:1#%");
        check(markerlessPrompt == markerlessHomeLines.Count - 1
            && markerlessPrompt == 1
            && vossMarkerlessHome.CursorLine == markerlessPrompt
            && vossMarkerlessHome.CursorColumn == 21,
            "VOSS markerless HOME repaint keeps the final prompt on its compact logical row");

        var vossHistoryRedraw = new TerminalBuffer(false, true);
        vossHistoryRedraw.Resize(179, 45);
        const string historyPrompt = "SWVT24N2-1:1(config-if)#% ";
        vossHistoryRedraw.Feed("\u001b[44;1H" + historyPrompt + "show int gig 1/41");
        vossHistoryRedraw.Feed("\u001b[?25l\u001b[45;27Hif 1/41\u001b[?25h\u001b[10X");
        vossHistoryRedraw.Feed("\u001b[?25l\u001b[45;27Hno shut\u001b[?25h\u001b[10X");
        vossHistoryRedraw.Feed("\u001b[?25l\u001b[45;27Hfdb port 1/41\u001b[?25h\u001b[48X");
        var historyRedrawLines = Lines(vossHistoryRedraw);
        check(historyRedrawLines.Count(line => line.StartsWith(historyPrompt, StringComparison.Ordinal)) == 1
            && historyRedrawLines[^1].TrimEnd() == historyPrompt + "fdb port 1/41"
            && vossHistoryRedraw.CursorLine == historyRedrawLines.Count - 1,
            "VOSS Up/Down history redraw stays on the active prompt row after pager output");

        var vossLongLogContinuation = new TerminalBuffer(false, true);
        vossLongLogContinuation.Resize(179, 45);
        for (var index = 0; index < 31; index++)
            vossLongLogContinuation.Feed($"log record {index}\r\n");
        vossLongLogContinuation.Feed("MAC 00:05:\r\n\u001b[35m\u001b[1m\u001b[44;179H:a6:20:bb:d1\u001b[22m\u001b[K\r\n");
        var longLogContinuationLines = Lines(vossLongLogContinuation);
        var longestBlankRun = 0;
        var currentBlankRun = 0;
        foreach (var line in longLogContinuationLines)
        {
            currentBlankRun = string.IsNullOrWhiteSpace(line) ? currentBlankRun + 1 : 0;
            longestBlankRun = Math.Max(longestBlankRun, currentBlankRun);
        }
        check(longestBlankRun < 3
            && longLogContinuationLines.Any(line => line.Contains(":a6:20:bb:d1", StringComparison.Ordinal)),
            "VOSS right-edge styled log continuation does not insert a viewport-sized blank block");

        var pagerInput = new TerminalPagerInputState();
        pagerInput.ContinuationSent(false);
        check(pagerInput.WaitingForNextPrompt && pagerInput.ShouldSuppressContinuationKey(false),
            "page continuation suppresses another paging key until fresh output arrives");
        check(!pagerInput.ShouldSuppressContinuationKey(true) && !pagerInput.WaitingForNextPrompt,
            "fresh command prompt releases normal space input after page continuation");
        pagerInput.ContinuationSent(true);
        check(!pagerInput.WaitingForNextPrompt && !pagerInput.ShouldSuppressContinuationKey(false),
            "quitting paged output immediately restores spaces for the next command");
    }
}
