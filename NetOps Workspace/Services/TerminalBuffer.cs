using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace NetOps.Workspace.Services
{
    internal readonly struct TerminalRun
    {
        public TerminalRun(string text, int foreground, bool bold) { Text = text; Foreground = foreground; Bold = bold; }
        public string Text { get; }
        public int Foreground { get; }
        public bool Bold { get; }
    }

    internal sealed class TerminalBuffer
    {
        private struct Cell { public char Character; public int Foreground; public bool Bold; }
        private readonly object sync = new object();
        private readonly List<Cell[]> screen = new List<Cell[]>();
        private readonly Queue<Cell[]> history = new Queue<Cell[]>();
        private readonly Dictionary<Cell[], int> wrappedLines = new Dictionary<Cell[], int>();
        private readonly HashSet<Cell[]> explicitIdlePromptLines = new HashSet<Cell[]>(ReferenceEqualityComparer.Instance);
        private int columns = 140, rows = 40, row, column, savedRow, savedColumn, snapshotCursorLine;
        private int scrollTop, scrollBottom = 39;
        private bool originMode;
        private bool compactNextPagedOutput;
        private int compactPagedRowOrigin = -1;
        private int compactPagedLastAbsoluteRow = -1;
        private int finalizedPagedPromptRow = -1;
        private bool preserveClearedViewport;
        private int state, foreground = -1;
        private long resizeRedrawUntil;
        private int resizeRedrawRowOrigin = -1;
        private bool resizeRedrawPending;
        private bool resizeRedrawCoordinateMapped;
        private bool vossHomeMarkerCandidate;
        private bool vossHomeMarkerPending;
        private bool discardInterruptedSgrTail;
        private bool preserveNextIdlePrompt;
        private int vossHomeMarkerReturnRow;
        private int vossHomeMarkerReturnColumn;
        private Cell vossHomeMarkerPreviousCell;
        private bool bold;
        private string csi = "";
        private readonly bool hpArubaLineFeedCompatibility;
        private bool vossCommandRedrawCompaction;
        private readonly bool runtimeBehaviorDetection;
        private static readonly Regex VossPromptCommandPattern = new Regex(
            @"^\s*\S+(?::\d+)?(?:\([^\r\n)]*\))?[>#%]+\s+(?<command>\S.*)\s*$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public TerminalBuffer(bool hpArubaLineFeedCompatibility = false, bool vossCommandRedrawCompaction = false, bool runtimeBehaviorDetection = true)
        {
            this.hpArubaLineFeedCompatibility = hpArubaLineFeedCompatibility;
            this.vossCommandRedrawCompaction = vossCommandRedrawCompaction;
            this.runtimeBehaviorDetection = runtimeBehaviorDetection;
            EnsureRows();
        }

        internal bool VossCommandRedrawCompactionEnabled
        {
            get { lock (sync) return vossCommandRedrawCompaction; }
        }

        public void Resize(int newColumns, int newRows)
        {
            lock (sync)
            {
                var targetColumns = Math.Max(20, newColumns); var targetRows = Math.Max(5, newRows);
                if (targetColumns != columns || targetRows != rows)
                {
                    // ACLI/VOSS can delay its ConPTY redraw until the next command.
                    // Keep the first redraw pending by state instead of assuming it
                    // will arrive inside the short history-cleanup time window.
                    resizeRedrawUntil = Environment.TickCount64 + 5000;
                    resizeRedrawRowOrigin = -1;
                    resizeRedrawPending = true;
                    resizeRedrawCoordinateMapped = false;
                }
                rows = targetRows;
                // A pseudoconsole resize invalidates the previous DEC scrolling
                // region. ConPTY/VOSS will publish a fresh region as part of its
                // redraw; retaining an old bottom margin makes subsequent line feeds
                // scroll in the middle of the enlarged viewport.
                scrollTop = 0;
                scrollBottom = targetRows - 1;
                originMode = false;
                if (targetColumns != columns)
                {
                    // Preserve and reflow the live viewport before ConPTY adopts the new
                    // dimensions. Clearing it here allowed the old split viewport to be
                    // archived while ConPTY redrew it, mixing narrow and wide table rows
                    // after returning from a split layout to the single-tab layout.
                    ReflowVisibleScreen(targetColumns, targetRows);
                    columns = targetColumns; rows = targetRows;
                    EnsureRows();
                    savedRow = Math.Min(savedRow, rows - 1);
                    savedColumn = Math.Min(savedColumn, columns - 1);
                    return;
                }
                columns = targetColumns;
                // A ConPTY resize is followed by an ACLI viewport redraw. Do not move
                // rows from the old viewport into history here, otherwise the redraw
                // duplicates those rows when switching horizontal/vertical split.
                var removedRows = 0;
                while (screen.Count > rows)
                {
                    var removed = screen[0]; screen.RemoveAt(0); wrappedLines.Remove(removed); removedRows++;
                }
                row = Math.Max(0, row - removedRows);
                EnsureRows(); row = Math.Min(row, rows - 1); column = Math.Min(column, columns - 1);
            }
        }

        private void ReflowVisibleScreen(int targetColumns, int targetRows)
        {
            var lastContentRow = screen.FindLastIndex(line => line.Any(cell => cell.Character != ' '));
            var lastRow = Math.Max(row, lastContentRow);
            var logicalLines = new List<Cell[]>();
            var current = new List<Cell>();
            var cursorLogicalLine = 0; var cursorLogicalOffset = 0;
            for (var index = 0; index <= lastRow; index++)
            {
                var line = screen[index];
                var wrapped = wrappedLines.TryGetValue(line, out var wrapLength);
                var length = wrapped ? Math.Min(wrapLength, line.Length) : line.Length;
                if (!wrapped) while (length > 0 && line[length - 1].Character == ' ') length--;
                if (index == row)
                {
                    cursorLogicalLine = logicalLines.Count;
                    cursorLogicalOffset = current.Count + Math.Min(column, line.Length);
                    length = Math.Max(length, Math.Min(column, line.Length));
                }
                for (var cell = 0; cell < length; cell++) current.Add(line[cell]);
                if (!wrapped) { logicalLines.Add(current.ToArray()); current.Clear(); }
            }
            if (current.Count > 0) logicalLines.Add(current.ToArray());
            if (logicalLines.Count == 0) logicalLines.Add(Array.Empty<Cell>());

            foreach (var line in screen) wrappedLines.Remove(line);
            screen.Clear();
            var cursorPhysicalRow = 0; var physicalRow = 0;
            for (var logicalIndex = 0; logicalIndex < logicalLines.Count; logicalIndex++)
            {
                var logical = logicalLines[logicalIndex];
                var requiredLength = logicalIndex == cursorLogicalLine ? Math.Max(logical.Length, cursorLogicalOffset + 1) : logical.Length;
                var chunkCount = Math.Max(1, (requiredLength + targetColumns - 1) / targetColumns);
                if (logicalIndex == cursorLogicalLine)
                {
                    cursorPhysicalRow = physicalRow + Math.Min(cursorLogicalOffset / targetColumns, chunkCount - 1);
                    column = Math.Min(targetColumns - 1, cursorLogicalOffset % targetColumns);
                }
                for (var chunk = 0; chunk < chunkCount; chunk++)
                {
                    var line = Blank(targetColumns); var source = chunk * targetColumns;
                    var count = Math.Min(targetColumns, Math.Max(0, logical.Length - source));
                    if (count > 0) Array.Copy(logical, source, line, 0, count);
                    screen.Add(line);
                    if (chunk < chunkCount - 1) wrappedLines[line] = count;
                    physicalRow++;
                }
            }
            var removed = Math.Max(0, screen.Count - targetRows);
            if (removed > 0)
            {
                for (var index = 0; index < removed; index++)
                {
                    history.Enqueue(screen[0]);
                    screen.RemoveAt(0);
                }
                while (history.Count > 2500)
                {
                    var discarded = history.Dequeue();
                    wrappedLines.Remove(discarded);
                }
                cursorPhysicalRow -= removed;
            }
            row = Math.Max(0, Math.Min(targetRows - 1, cursorPhysicalRow));
        }

        public void Feed(string value)
        {
            var containsPrintableText = ContainsPrintableTerminalText(value);
            lock (sync)
            {
                // Do not rely solely on the session's saved device description.
                // ACLI reports the concrete VOSS platform only after connecting,
                // and the VOSS prompt/pager itself is an equally reliable signal.
                // Enable before interpreting this packet so its first cursor/pager
                // sequence already receives the correct redraw handling.
                if (runtimeBehaviorDetection && !vossCommandRedrawCompaction && TerminalDeviceBehavior.IsVossRuntimeOutput(value))
                    vossCommandRedrawCompaction = true;

                // A continuation key can reach the device while the UI-side pager
                // check races with the final prompt bytes. If fresh printable output
                // then arrives while a complete pager prompt is still in the live
                // viewport, close that stale page before painting the continuation.
                // This prevents --More-- and its cursor row from being archived in
                // the middle of Fabric Engine output after a terminal resize.
                if (containsPrintableText && HasCompletePagerPromptUnsafe())
                    TryDismissPagerUnsafe(true);

                foreach (var character in value ?? "")
                {
                // A VOSS SGR sequence can be interrupted by a new absolute CUP
                // repaint: ESC[3 ESC[47;115H CR LF 9m. After the newer ESC has
                // cancelled the incomplete CSI, the detached `9m` suffix is not
                // text and must not become a separate output line. Keep parsing
                // intervening escape sequences normally and discard only the
                // delayed numeric SGR suffix once the parser is back in ground
                // state.
                if (state == 0 && discardInterruptedSgrTail)
                {
                    if (character is '\r' or '\n' or '\0') continue;
                    if (character is >= '0' and <= '9' || character == ';') continue;
                    if (character == 'm') { discardInterruptedSgrTail = false; continue; }
                    if (character != '\x1b') discardInterruptedSgrTail = false;
                }
                if (state == 2)
                {
                    // ACLI can insert a physical CR/LF while writing a long VOSS
                    // row even when it is in the middle of an ANSI CSI sequence
                    // (captured example: ESC [ 3 CR LF 9 m). A real terminal
                    // treats control characters inside CSI as formatting noise;
                    // keeping them in the argument made the parser discard the
                    // colour command and print its trailing bytes as cursor debris.
                    if (character is '\r' or '\n' or '\0') continue;
                    if (character == '\x1b')
                    {
                        // The newer ESC cancels an incomplete CSI. Remember a
                        // split SGR prefix so its delayed numeric tail can also be
                        // suppressed after the replacement cursor sequence.
                        discardInterruptedSgrTail = csi.Length > 0
                            && csi.All(value => value is >= '0' and <= '9' || value == ';');
                        csi = "";
                        state = 1;
                        continue;
                    }
                    if (character >= '@' && character <= '~')
                    {
                        ExecuteCsi(character, csi);
                        csi = "";
                        state = 0;
                    }
                    else csi += character;
                    continue;
                }
                if (state == 3) { if (character == '\a') state = 0; else if (character == '\x1b') state = 4; continue; }
                if (state == 4) { state = character == '\\' ? 0 : 3; continue; }
                if (state == 1)
                {
                    // Consecutive ESC bytes occur in ACLI's VOSS HOME/CUP
                    // repaint stream. The newest ESC starts a fresh sequence;
                    // it must not make the following '[' visible as plain text.
                    if (character == '\x1b') state = 1;
                    else if (character == '[') { state = 2; csi = ""; }
                    else if (character == ']') state = 3;
                    else
                    {
                        if (character == '7') { savedRow = row; savedColumn = column; }
                        else if (character == '8') { row = savedRow; column = savedColumn; }
                        else if (character == 'D') NewLine(false); // IND
                        else if (character == 'E') { column = 0; NewLine(false); } // NEL
                        else if (character == 'M') ReverseIndex(); // RI
                        state = 0;
                    }
                    continue;
                }
                if (character == '\x1b') { state = 1; continue; }
                if (character == '\r') { column = 0; continue; }
                // HP/Aruba CLIs emit bare LF for table rows. Their terminal profile
                // expects that LF to behave like CRLF. Keep the normal VT behaviour
                // (LF preserves the column) for every other platform, especially
                // Fabric Engine, which uses explicit cursor control while paging.
                if (character == '\n' || character == '\u0085')
                {
                    if (compactNextPagedOutput && ScreenIsBlank())
                    {
                        row = column = 0;
                        continue;
                    }
                    if (hpArubaLineFeedCompatibility) column = 0;
                    NewLine(false);
                    continue;
                }
                if (character == '\u0084') { NewLine(false); continue; }
                if (character == '\u008d') { ReverseIndex(); continue; }
                if (character == '\b') { column = Math.Max(0, column - 1); continue; }
                if (character == '\t') { column = Math.Min(columns - 1, ((column / 8) + 1) * 8); continue; }
                if (character < ' ' || character == '\u007f') continue;
                // A physical bottom-row CUP may follow the final prompt in the next
                // ConPTY packet. Any printable text arriving first proves that no
                // such repaint follows and releases the one-shot association.
                if (finalizedPagedPromptRow >= 0) finalizedPagedPromptRow = -1;
                if (vossHomeMarkerCandidate)
                {
                    // ACLI/VOSS refreshes its physical viewport while a command is
                    // active by writing a transient "1" at HOME and immediately
                    // returning to the physical bottom row. It is a redraw marker,
                    // not command output. Remember the overwritten cell and the
                    // logical input row so the following CUP can restore both.
                    vossHomeMarkerCandidate = false;
                    // ACLI uses different one-cell repaint sentinels depending on
                    // its current input state (observed values include "1", "L"
                    // and "R"). The following CUP decides whether the cell was a
                    // transient marker. If another printable character follows,
                    // this remains ordinary output and is kept unchanged.
                    if (row == 0 && column == 0 && character is '1' or 'L' or 'R')
                    {
                        vossHomeMarkerPreviousCell = screen[0][0];
                        vossHomeMarkerPending = true;
                    }
                }
                else if (vossHomeMarkerPending)
                {
                    // More printable data means this was genuine output beginning
                    // with "1", not the one-cell ACLI redraw marker.
                    vossHomeMarkerPending = false;
                }
                if (compactNextPagedOutput && character != ' ' && ScreenIsBlank()) row = 0;
                screen[row][column] = new Cell { Character = character, Foreground = foreground, Bold = bold }; column++;
                if (column >= columns) { column = 0; NewLine(true); }
                }

                // Cursor positioning and the echoed command commonly arrive in
                // separate reads. Finish resize compaction only after printable
                // text was actually painted at the mapped coordinate.
                if (resizeRedrawPending && resizeRedrawCoordinateMapped && containsPrintableText)
                {
                    resizeRedrawPending = false;
                    resizeRedrawCoordinateMapped = false;
                    resizeRedrawRowOrigin = -1;
                }

                // Pressing Enter on an empty VOSS prompt deliberately creates a
                // second prompt line. Remember that physical line so the redraw
                // compactor does not mistake normal terminal input for one of
                // ACLI's duplicated viewport repaints.
                if (preserveNextIdlePrompt && CurrentRowLooksLikePromptUnsafe())
                {
                    explicitIdlePromptLines.Add(screen[row]);
                    preserveNextIdlePrompt = false;
                }
            }
            if (compactNextPagedOutput && CurrentRowLooksLikePromptUnsafe())
            {
                // Fabric Engine redraws paged output with absolute cursor positions.
                // The final prompt can therefore be written above cells left from the
                // preceding page. Those cells are no longer part of the live terminal
                // viewport; keeping them made output appear below the prompt and left
                // the rendered caret in the middle of the command output.
                FinalizeCompactedPagedOutput();
            }
        }

        public IReadOnlyList<IReadOnlyList<TerminalRun>> SnapshotStyled(int maximumLines = 1200)
        {
            lock (sync)
            {
                var source = history.Concat(screen).ToList();
                if (source.Count > maximumLines) source = source.Skip(source.Count - maximumLines).ToList();
                var logicalLines = new List<Cell[]>(); var current = new List<Cell>();
                var explicitIdlePromptLogicalLines = new HashSet<int>();
                var cursorPhysicalLine = source.FindIndex(line => row >= 0 && row < screen.Count && ReferenceEquals(line, screen[row]));
                var cursorLineIndex = 0;
                for (var physicalIndex = 0; physicalIndex < source.Count; physicalIndex++)
                {
                    var physicalLine = source[physicalIndex];
                    if (physicalIndex == cursorPhysicalLine) cursorLineIndex = logicalLines.Count;
                    if (explicitIdlePromptLines.Contains(physicalLine)) explicitIdlePromptLogicalLines.Add(logicalLines.Count);
                    var isWrapped = wrappedLines.TryGetValue(physicalLine, out var wrapLength);
                    var length = isWrapped ? Math.Min(wrapLength, physicalLine.Length) : physicalLine.Length;
                    if (!isWrapped) while (length > 0 && physicalLine[length - 1].Character == ' ') length--;
                    for (var index = 0; index < length; index++) current.Add(physicalLine[index]);
                    if (!isWrapped) { logicalLines.Add(current.ToArray()); current.Clear(); }
                }
                if (current.Count > 0) logicalLines.Add(current.ToArray());
                var lines = logicalLines.Select(ToRuns).ToList();
                // Trailing blanks are normally removed from terminal rows. Preserve
                // them on the active input line up to the cursor, otherwise an echoed
                // space is sent correctly but remains invisible until another visible
                // character arrives.
                if (cursorLineIndex >= 0 && cursorLineIndex < lines.Count)
                {
                    var cursorColumn = CurrentLogicalColumnUnsafe();
                    var activeLine = lines[cursorLineIndex].ToList();
                    var visibleLength = RunText(activeLine).Length;
                    if (cursorColumn > visibleLength)
                    {
                        activeLine.Add(new TerminalRun(new string(' ', cursorColumn - visibleLength), foreground, bold));
                        lines[cursorLineIndex] = activeLine;
                    }
                }
                if (Environment.TickCount64 <= resizeRedrawUntil)
                {
                    // When ConPTY shrinks, some viewport rows move into history and ACLI
                    // may immediately redraw the same rows. Remove only the exact overlap
                    // at that boundary; genuine repeated output elsewhere is untouched.
                    var historyLogicalCount = LogicalLineCount(history);
                    var boundary = Math.Min(historyLogicalCount, lines.Count);
                    var maximumOverlap = Math.Min(boundary, lines.Count - boundary);
                    for (var overlap = maximumOverlap; overlap > 0; overlap--)
                    {
                        var matches = true;
                        for (var index = 0; index < overlap; index++)
                            if (!string.Equals(RunText(lines[boundary - overlap + index]), RunText(lines[boundary + index]), StringComparison.Ordinal)) { matches = false; break; }
                        if (matches)
                        {
                            if (cursorLineIndex >= boundary) cursorLineIndex = Math.Max(boundary - overlap, cursorLineIndex - overlap);
                            lines.RemoveRange(boundary, overlap); break;
                        }
                    }
                }
                if (vossCommandRedrawCompaction)
                    CompactVossCommandRedraws(lines, ref cursorLineIndex, explicitIdlePromptLogicalLines);
                // A local Clear screen keeps the previous output in scrollback and
                // replaces the complete live viewport with empty rows. Retain those
                // rows until the new viewport has filled and scrolled once; otherwise
                // trimming them here makes the archived output immediately visible
                // again and the command appears to add only one blank line.
                if (!preserveClearedViewport)
                    while (lines.Count > 1 && lines[^1].Count == 0 && cursorLineIndex != lines.Count - 1) lines.RemoveAt(lines.Count - 1);
                snapshotCursorLine = Math.Max(0, Math.Min(lines.Count - 1, cursorLineIndex));
                return lines;
            }
        }

        public IReadOnlyList<IReadOnlyList<TerminalRun>> SnapshotAllStyled()
        {
            return SnapshotStyled(int.MaxValue);
        }

        public void ClearScreen()
        {
            lock (sync)
            {
                resizeRedrawUntil = 0;
                resizeRedrawPending = false;
                resizeRedrawCoordinateMapped = false;
                resizeRedrawRowOrigin = -1;
                ClearVisible(true);
                preserveClearedViewport = true;
            }
        }

        public void ClearScreenAndScrollback()
        {
            lock (sync)
            {
                resizeRedrawUntil = 0;
                resizeRedrawPending = false;
                resizeRedrawCoordinateMapped = false;
                resizeRedrawRowOrigin = -1;
                state = 0;
                csi = "";
                ClearVisible(false);
                preserveClearedViewport = false;
            }
        }
        private int LogicalLineCount(IEnumerable<Cell[]> source)
        {
            var count = 0; var pending = false;
            foreach (var line in source) { pending = true; if (!wrappedLines.ContainsKey(line)) { count++; pending = false; } }
            return count + (pending ? 1 : 0);
        }
        private static string RunText(IReadOnlyList<TerminalRun> runs) => string.Concat(runs.Select(item => item.Text));

        private static void CompactVossCommandRedraws(
            List<IReadOnlyList<TerminalRun>> lines,
            ref int cursorLineIndex,
            IReadOnlySet<int> explicitIdlePromptLogicalLines)
        {
            // ACLI can submit the same idle prompt two or three times while it
            // switches its own input rendering back from a paged command. Remove
            // those redraw duplicates first, while physical-to-logical indices are
            // still unchanged. Prompts explicitly produced by pressing Enter on an
            // empty input line are protected and remain visible.
            for (var index = lines.Count - 2; index >= 0; index--)
            {
                var currentText = RunText(lines[index]).Trim();
                var nextText = RunText(lines[index + 1]).Trim();
                var token = VossPromptToken(currentText);
                if (token.Length == 0
                    || explicitIdlePromptLogicalLines.Contains(index)
                    || explicitIdlePromptLogicalLines.Contains(index + 1)
                    || !string.Equals(currentText, token, StringComparison.Ordinal)
                    || !string.Equals(currentText, nextText, StringComparison.Ordinal))
                    continue;

                lines.RemoveAt(index);
                if (cursorLineIndex > index) cursorLineIndex--;
                else if (cursorLineIndex == index) cursorLineIndex = Math.Min(index, lines.Count - 1);
            }

            // VOSS occasionally emits several bare LFs and then redraws the command
            // at the preserved cursor column. The empty viewport rows and the second,
            // indented command are terminal-layout debris rather than command output.
            // Match the redraw against the command already present after a real VOSS
            // prompt so ordinary blank sections and repeated output rows remain intact.
            for (var promptIndex = 0; promptIndex < lines.Count - 4; promptIndex++)
            {
                var promptMatch = VossPromptCommandPattern.Match(RunText(lines[promptIndex]));
                if (!promptMatch.Success) continue;
                var command = promptMatch.Groups["command"].Value.Trim();
                if (command.Length == 0) continue;

                var redrawIndex = promptIndex + 1;
                while (redrawIndex < lines.Count && string.IsNullOrWhiteSpace(RunText(lines[redrawIndex]))) redrawIndex++;
                var blankCount = redrawIndex - promptIndex - 1;
                if (blankCount < 3 || redrawIndex >= lines.Count) continue;
                var redrawText = RunText(lines[redrawIndex]);
                var redrawCommand = redrawText.Trim();
                // VOSS expands accepted command abbreviations during the ACLI
                // repaint (for example "show vlan i-s" becomes
                // "show vlan i-sid"). This is still the duplicated command row,
                // provided it is indented and starts with the text entered at the
                // prompt.
                var sameCommand = string.Equals(redrawCommand, command, StringComparison.Ordinal);
                var expandedAbbreviation = redrawText.Length > redrawText.TrimStart().Length
                    && redrawCommand.StartsWith(command, StringComparison.OrdinalIgnoreCase);
                if (!sameCommand && !expandedAbbreviation) continue;

                var removeStart = promptIndex + 1;
                var removeCount = redrawIndex - promptIndex;
                lines.RemoveRange(removeStart, removeCount);
                if (cursorLineIndex >= removeStart + removeCount) cursorLineIndex -= removeCount;
                else if (cursorLineIndex >= removeStart) cursorLineIndex = promptIndex;
            }

            // ACLI aliases are echoed before VOSS redraws the command at its
            // preserved physical viewport row. Depending on the window height,
            // the duplicated command can be overwritten by the first result row,
            // leaving only a large block of empty layout rows between "alias%"
            // and the command header. Those rows are not part of device output.
            for (var aliasIndex = 0; aliasIndex < lines.Count - 1; aliasIndex++)
            {
                if (!RunText(lines[aliasIndex]).TrimStart().StartsWith("alias%", StringComparison.OrdinalIgnoreCase)) continue;
                var outputIndex = aliasIndex + 1;
                while (outputIndex < lines.Count && string.IsNullOrWhiteSpace(RunText(lines[outputIndex]))) outputIndex++;
                var blankCount = outputIndex - aliasIndex - 1;
                if (blankCount < 3 || outputIndex >= lines.Count) continue;
                lines.RemoveRange(aliasIndex + 1, blankCount);
                if (cursorLineIndex >= outputIndex) cursorLineIndex -= blankCount;
                else if (cursorLineIndex > aliasIndex) cursorLineIndex = aliasIndex;
            }

            // VOSS/ACLI sometimes repaints an idle prompt on the physical bottom
            // row before the next command is entered. The terminal then exposes
            // the unused remainder of that physical viewport as a long run of
            // blank rows between two prompts. Unlike ordinary command output,
            // both sides carry the same VOSS prompt token, so this layout-only
            // gap can be removed without collapsing deliberate blank sections in
            // device output.
            for (var promptIndex = 0; promptIndex < lines.Count - 1; promptIndex++)
            {
                var promptToken = VossPromptToken(RunText(lines[promptIndex]));
                if (promptToken.Length == 0) continue;

                var nextIndex = promptIndex + 1;
                while (nextIndex < lines.Count && string.IsNullOrWhiteSpace(RunText(lines[nextIndex]))) nextIndex++;
                var blankCount = nextIndex - promptIndex - 1;
                // Even a single empty physical row is layout debris when ACLI
                // redraws the exact same idle VOSS prompt on both sides. Recent
                // ConPTY builds frequently advance by two rows during this repaint,
                // which otherwise leaves one visible blank line after every Enter.
                if (blankCount < 1 || nextIndex >= lines.Count
                    || !string.Equals(promptToken, VossPromptToken(RunText(lines[nextIndex])), StringComparison.Ordinal))
                    continue;

                lines.RemoveRange(promptIndex + 1, blankCount);
                if (cursorLineIndex >= nextIndex) cursorLineIndex -= blankCount;
                else if (cursorLineIndex > promptIndex) cursorLineIndex = promptIndex;
            }

        }

        public void PreserveNextIdlePrompt()
        {
            lock (sync) preserveNextIdlePrompt = true;
        }

        private static string VossPromptToken(string value)
        {
            var text = (value ?? string.Empty).Trim();
            if (text.Length == 0) return string.Empty;
            var separator = text.IndexOfAny(new[] { ' ', '\t' });
            var token = separator < 0 ? text : text[..separator];
            return token.IndexOf(':') >= 0 && token[^1] is '#' or '>' or '%'
                ? token
                : string.Empty;
        }

        public int CursorColumn
        {
            get
            {
                lock (sync) return CurrentLogicalColumnUnsafe();
            }
        }
        public int CursorLine
        {
            get { lock (sync) return snapshotCursorLine; }
        }
        private int CurrentLogicalColumnUnsafe()
        {
            var logicalColumn = Math.Max(0, column);
            for (var index = row - 1; index >= 0 && wrappedLines.TryGetValue(screen[index], out var wrapLength); index--)
                logicalColumn += Math.Min(wrapLength, screen[index].Length);
            return logicalColumn;
        }

        public bool TryDismissPager(bool archiveCompletedPage = true)
        {
            lock (sync) return TryDismissPagerUnsafe(archiveCompletedPage);
        }

        private bool TryDismissPagerUnsafe(bool archiveCompletedPage)
        {
            for (var index = screen.Count - 1; index >= 0; index--)
            {
                var text = new string(screen[index].Select(cell => cell.Character).ToArray());
                if (!LooksLikePagerPrompt(text)) continue;
                var firstPagerRow = index;
                while (firstPagerRow > 0 && wrappedLines.ContainsKey(screen[firstPagerRow - 1])) firstPagerRow--;
                var lastPagerRow = index;
                while (lastPagerRow < screen.Count - 1 && wrappedLines.ContainsKey(screen[lastPagerRow])) lastPagerRow++;
                for (var clearIndex = firstPagerRow; clearIndex <= lastPagerRow; clearIndex++)
                {
                    wrappedLines.Remove(screen[clearIndex]);
                    screen[clearIndex] = Blank();
                }
                if (archiveCompletedPage)
                {
                    // A paged network-device command reuses the same terminal
                    // viewport for every continued page. Preserve the completed
                    // page before the device paints its continuation.
                    // Fabric Engine may repaint a continuation page at an
                    // absolute row near the bottom of the viewport. Leading
                    // empty viewport rows are layout, not command output, and
                    // must not be copied into scrollback between pages.
                    ArchiveVisibleScreen(trimLeadingBlankRows: true);
                    screen.Clear();
                    row = column = savedRow = savedColumn = 0;
                    EnsureRows();
                    compactNextPagedOutput = true;
                    compactPagedRowOrigin = -1;
                    compactPagedLastAbsoluteRow = -1;
                }
                else
                {
                    // Quit does not produce another page. Keep the current
                    // viewport, but remove the unused gap before a pager that was
                    // painted on the last terminal row. Otherwise the next prompt
                    // appeared 2-25 blank lines below the aborted command.
                    var previousContentRow = -1;
                    for (var contentRow = firstPagerRow - 1; contentRow >= 0; contentRow--)
                        if (screen[contentRow].Any(cell => cell.Character != ' '))
                        {
                            previousContentRow = contentRow;
                            break;
                        }
                    row = Math.Max(0, Math.Min(previousContentRow + 1, screen.Count - 1));
                    column = 0;
                    savedRow = row;
                    savedColumn = 0;
                }
                return true;
            }
            return false;
        }

        private bool HasCompletePagerPromptUnsafe()
        {
            foreach (var line in screen)
            {
                var text = new string(line.Select(cell => cell.Character).ToArray()).Trim();
                if (!LooksLikePagerPrompt(text)) continue;
                if (text.IndexOf("Continue", StringComparison.OrdinalIgnoreCase) >= 0
                    || text.IndexOf("next page:", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static bool ContainsPrintableTerminalText(string value)
        {
            var escapeState = 0;
            foreach (var character in value ?? string.Empty)
            {
                if (escapeState == 1)
                {
                    if (character == '[') escapeState = 2;
                    else if (character == ']') escapeState = 3;
                    else escapeState = 0;
                    continue;
                }
                if (escapeState == 2)
                {
                    if (character >= '@' && character <= '~') escapeState = 0;
                    continue;
                }
                if (escapeState == 3)
                {
                    if (character == '\a') escapeState = 0;
                    else if (character == '\x1b') escapeState = 4;
                    continue;
                }
                if (escapeState == 4) { escapeState = character == '\\' ? 0 : 3; continue; }
                if (character == '\x1b') { escapeState = 1; continue; }
                if (character > ' ' && character != '\u007f') return true;
            }
            return false;
        }

        private bool ScreenIsBlank()
        {
            return screen.All(line => line.All(cell => cell.Character == ' '));
        }

        public bool IsAtCommandPrompt()
        {
            lock (sync)
            {
                return IsAtCommandPromptUnsafe();
            }
        }

        private bool IsAtCommandPromptUnsafe()
        {
            if (CurrentRowLooksLikePromptUnsafe()) return true;
            for (var index = screen.Count - 1; index >= 0; index--)
            {
                var text = new string(screen[index].Select(cell => cell.Character).ToArray()).Trim();
                if (text.Length == 0) continue;
                if (LooksLikePagerPrompt(text)) return false;
                var final = text[^1];
                return text.Length <= 256
                    && final is '#' or '>' or '$' or '%'
                    && text.IndexOfAny(new[] { '\r', '\n' }) < 0;
            }
            return false;
        }

        private bool CurrentRowLooksLikePromptUnsafe()
        {
            if (row < 0 || row >= screen.Count) return false;
            var text = new string(screen[row].Select(cell => cell.Character).ToArray()).Trim();
            if (text.Length == 0 || LooksLikePagerPrompt(text)) return false;
            var final = text[^1];
            return text.Length <= 256
                && final is '#' or '>' or '$' or '%'
                && text.IndexOfAny(new[] { '\r', '\n' }) < 0;
        }

        private static bool LooksLikePagerPrompt(string value)
        {
            var text = (value ?? string.Empty).Trim();
            return text.StartsWith("--More", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("-- MORE --", StringComparison.OrdinalIgnoreCase)
                || (text.IndexOf("next page:", StringComparison.OrdinalIgnoreCase) >= 0
                    && text.IndexOf("Space", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static IReadOnlyList<TerminalRun> ToRuns(Cell[] cells)
        {
            var length = cells.Length; while (length > 0 && cells[length - 1].Character == ' ') length--;
            var runs = new List<TerminalRun>();
            for (var start = 0; start < length;)
            {
                var style = cells[start]; var end = start + 1;
                while (end < length && cells[end].Foreground == style.Foreground && cells[end].Bold == style.Bold) end++;
                runs.Add(new TerminalRun(new string(cells.Skip(start).Take(end - start).Select(cell => cell.Character).ToArray()), style.Foreground, style.Bold)); start = end;
            }
            return runs;
        }

        private void ExecuteCsi(char command, string arguments)
        {
            var privateMode = arguments.StartsWith("?", StringComparison.Ordinal);
            var clean = arguments.TrimStart('?', '>', '!');
            var values = clean.Split(';').Select(value => int.TryParse(value, out var number) ? number : 0).ToArray();
            int Value(int index, int fallback = 1) => index < values.Length && values[index] > 0 ? values[index] : fallback;
            switch (command)
            {
                case 'm': ApplyGraphics(values); break;
            case 'A': row = Math.Max(CursorTopBoundary(), row - Value(0)); break;
            case 'B': row = compactNextPagedOutput && ScreenIsBlank() ? 0 : Math.Min(CursorBottomBoundary(), row + Value(0)); break;
                case 'C': column = Math.Min(columns - 1, column + Value(0)); break; case 'D': column = Math.Max(0, column - Value(0)); break;
                case 'a': column = Math.Min(columns - 1, column + Value(0)); break;
                case 'e': row = Math.Min(CursorBottomBoundary(), row + Value(0)); break;
                case 'E': row = Math.Min(CursorBottomBoundary(), row + Value(0)); column = 0; break;
                case 'F': row = Math.Max(CursorTopBoundary(), row - Value(0)); column = 0; break;
            case 'G': column = Math.Min(columns - 1, Value(0) - 1); break;
            case 'd': row = AbsolutePagedRow(OriginAdjustedRow(Value(0) - 1)); break;
            case 'H': case 'f':
                var requestedRow = OriginAdjustedRow(Value(0) - 1);
                var requestedColumn = Math.Min(columns - 1, Value(1) - 1);
                // ACLI redraws Up/Down command-history entries on the physical
                // bottom row, even when the compact logical prompt currently sits
                // one row above it after pager output or a resize. Keep such an
                // input repaint on the active prompt row. Otherwise every history
                // step creates another blank/logical line and commands appear to
                // jump, overlap or leave large gaps.
                if (vossCommandRedrawCompaction
                    // ACLI normally uses the last physical row, but reserves the
                    // bottom two rows in some VOSS modes (observed as CUP 29 in a
                    // 31-row terminal). All of these coordinates repaint the live
                    // prompt/input line, not an older scrollback row.
                    && requestedRow >= Math.Max(0, rows - 3)
                    && requestedColumn > 0
                    && VossPromptToken(new string(screen[row].Select(cell => cell.Character).ToArray())).Length > 0)
                {
                    wrappedLines.Remove(screen[row]);
                    column = requestedColumn;
                    vossHomeMarkerCandidate = false;
                    break;
                }
                // Long VOSS/ACLI log records can split a styled value at the
                // right edge using CR/LF followed by CUP <rows-1>;<columns>.
                // The absolute coordinate addresses the physical viewport row,
                // but the printable suffix belongs to the logical continuation
                // row that CR/LF has already created. Mapping the CUP literally
                // inserts the remaining physical rows as an empty scrollback
                // block before values such as the tail of a MAC address.
                if (vossCommandRedrawCompaction
                    && requestedRow >= rows - 2
                    && requestedColumn >= columns - 1
                    && !screen[row].Any(cell => cell.Character != ' '))
                {
                    wrappedLines.Remove(screen[row]);
                    column = requestedColumn;
                    vossHomeMarkerCandidate = false;
                    break;
                }
                // After completing a VOSS command ACLI sometimes performs a
                // markerless repaint: ESC[H ESC ESC[<bottom>;<col>H. The HOME
                // cursor is only a staging position; keep the caret on the
                // compact logical prompt row instead of moving it to the
                // physical viewport bottom and leaving dozens of blank lines.
                if (vossCommandRedrawCompaction
                    && vossHomeMarkerCandidate
                    && requestedRow >= rows - 1)
                {
                    row = Math.Max(0, Math.Min(rows - 1, vossHomeMarkerReturnRow));
                    column = requestedColumn;
                    vossHomeMarkerCandidate = false;
                    break;
                }
                if (finalizedPagedPromptRow == row && requestedRow >= rows - 1)
                {
                    column = requestedColumn;
                    finalizedPagedPromptRow = -1;
                    vossHomeMarkerCandidate = false;
                    break;
                }
                finalizedPagedPromptRow = -1;
                if (vossHomeMarkerPending)
                {
                    screen[0][0] = vossHomeMarkerPreviousCell;
                    vossHomeMarkerPending = false;
                    // ESC[H <marker> ESC[<rows>;<column>H is an ACLI repaint of the
                    // current prompt. Keep it on the compact logical row instead
                    // of creating a viewport-sized gap in scrollback.
                    var returnRowText = vossHomeMarkerReturnRow >= 0 && vossHomeMarkerReturnRow < screen.Count
                        ? new string(screen[vossHomeMarkerReturnRow].Select(cell => cell.Character).ToArray()).Trim()
                        : string.Empty;
                    // VossPromptToken also recognizes an active input row such as
                    // "switch:1#% show ip". Checking only the final character worked
                    // for an empty prompt, but made every subsequently typed
                    // character advance to ACLI's next physical repaint row.
                    var returnRowIsPrompt = VossPromptToken(returnRowText).Length > 0;
                    // ACLI performs the same one-cell HOME repaint for interactive
                    // Linux shells. After readline handles Backspace correctly,
                    // ConPTY can report a stale CUP column several cells to the
                    // right. The cursor position immediately before the repaint is
                    // authoritative because it already includes BS/EL processing.
                    if (requestedRow == vossHomeMarkerReturnRow)
                    {
                        row = Math.Max(0, Math.Min(rows - 1, vossHomeMarkerReturnRow));
                        column = Math.Max(0, Math.Min(columns - 1, vossHomeMarkerReturnColumn));
                        vossHomeMarkerCandidate = false;
                        break;
                    }
                    // During the initial ACLI login the prompt is painted on the
                    // current row and the repaint cursor is then placed on the next
                    // physical row (rather than the bottom row used by later VOSS
                    // redraws). Logically the input caret still belongs directly
                    // behind that prompt; accepting the physical row made the
                    // terminal look unfocused until the user pressed Enter once.
                    var initialPromptRepaint = returnRowIsPrompt
                        && requestedRow == vossHomeMarkerReturnRow + 1;
                    if (requestedRow >= rows - 1 || initialPromptRepaint)
                    {
                        row = Math.Max(0, Math.Min(rows - 1, vossHomeMarkerReturnRow));
                        column = requestedColumn;
                        vossHomeMarkerCandidate = false;
                        break;
                    }
                }
                // VOSS commonly writes the final command prompt on the compacted
                // continuation row and appends a CUP to the physical bottom row in
                // the same ConPTY packet. Finalizing only after Feed() would then
                // inspect the empty bottom row, retain a viewport-sized gap and put
                // the caret below the prompt. Finish while the active row is still
                // the prompt and treat the bottom-row CUP as its physical repaint.
                if (compactNextPagedOutput
                    && requestedRow >= rows - 1
                    && CurrentRowLooksLikePromptUnsafe())
                {
                    FinalizeCompactedPagedOutput();
                    column = requestedColumn;
                    vossHomeMarkerCandidate = false;
                    break;
                }
                // A VOSS continuation page is physically repainted on the last
                // terminal row.  ACLI can first write the beginning of a table
                // row, erase the unused tail and then use CUP <last-row>;<column>
                // before appending the remaining columns.  That CUP still refers
                // to the current logical table row.  Mapping it through the page
                // origin would otherwise insert a viewport-sized blank gap and
                // split one table row across two logical rows.
                if (compactNextPagedOutput
                    && requestedRow >= rows - 1
                    && requestedColumn > 0
                    && (screen[row].Any(cell => cell.Character != ' ')
                        || screen.Any(line => line.Any(cell => cell.Character != ' '))))
                {
                    // ACLI also clears a whole route-table row before returning
                    // to the physical bottom row and painting its replacement.
                    // The current compact row is blank in that sequence, but the
                    // CUP still belongs to it. Remapping it through the page origin
                    // jumps backwards and later scrolls the unused viewport rows
                    // into history as a large visible gap.
                    compactPagedLastAbsoluteRow = requestedRow;
                    column = requestedColumn;
                    vossHomeMarkerCandidate = false;
                    break;
                }
                if (requestedRow == 0 && requestedColumn == 0)
                {
                    vossHomeMarkerReturnRow = row;
                    vossHomeMarkerReturnColumn = column;
                    vossHomeMarkerCandidate = true;
                }
                else vossHomeMarkerCandidate = false;
                row = AbsolutePagedRow(requestedRow);
                column = requestedColumn;
                break;
                case 'J':
                    var clearMode = Value(0, 0);
                    if (clearMode == 2 || clearMode == 3)
                    {
                        // During a ConPTY resize ACLI redraws the viewport. Do not append
                        // that viewport to history: it is about to be emitted again and
                        // would otherwise appear twice. Existing history is never cleared.
                        ClearVisible(!resizeRedrawPending && Environment.TickCount64 > resizeRedrawUntil);
                    }
                    break;
                case 'K': EraseLine(Value(0, 0)); break;
                case 'X': EraseCharacters(Value(0)); break;
                case 'P': DeleteCharacters(Value(0)); break;
                case '@': InsertCharacters(Value(0)); break;
                case 'L': InsertLines(Value(0)); break;
                case 'M': DeleteLines(Value(0)); break;
                case 'S': ScrollUp(Value(0)); break;
                case 'T': ScrollDown(Value(0)); break;
                case 'r': SetScrollRegion(values); break;
                case 'h':
                    if (privateMode && values.Contains(6)) SetOriginMode(true);
                    break;
                case 'l':
                    if (privateMode && values.Contains(6)) SetOriginMode(false);
                    break;
                case 's': savedRow = row; savedColumn = column; break; case 'u': row = savedRow; column = savedColumn; break;
            }
        }

        private int CursorTopBoundary() => row >= scrollTop && row <= scrollBottom ? scrollTop : 0;

        private void FinalizeCompactedPagedOutput()
        {
            for (var index = row + 1; index < screen.Count; index++)
            {
                wrappedLines.Remove(screen[index]);
                screen[index] = Blank();
            }
            compactNextPagedOutput = false;
            compactPagedRowOrigin = -1;
            compactPagedLastAbsoluteRow = -1;
            finalizedPagedPromptRow = row;
        }

        private int CursorBottomBoundary() => row >= scrollTop && row <= scrollBottom ? scrollBottom : rows - 1;
        private int OriginAdjustedRow(int requestedRow) => originMode
            ? Math.Min(scrollBottom, scrollTop + Math.Max(0, requestedRow))
            // Keep the raw absolute coordinate until AbsolutePagedRow has applied
            // pager compaction. VOSS can address the next physical line just beyond
            // the viewport after a wrapped row; clamping it here would move backwards
            // and overwrite the wrapped continuation.
            : Math.Max(0, requestedRow);

        private void SetOriginMode(bool enabled)
        {
            originMode = enabled;
            row = enabled ? scrollTop : 0;
            column = 0;
        }

        private void SetScrollRegion(int[] values)
        {
            var top = values.Length > 0 && values[0] > 0 ? values[0] - 1 : 0;
            var bottom = values.Length > 1 && values[1] > 0 ? values[1] - 1 : rows - 1;
            top = Math.Max(0, Math.Min(rows - 1, top));
            bottom = Math.Max(0, Math.Min(rows - 1, bottom));
            if (top >= bottom) return;
            scrollTop = top;
            scrollBottom = bottom;
            row = originMode ? scrollTop : 0;
            column = 0;
        }

        private void InsertLines(int count)
        {
            if (row < scrollTop || row > scrollBottom) return;
            var amount = Math.Min(Math.Max(1, count), scrollBottom - row + 1);
            for (var index = 0; index < amount; index++)
            {
                var removed = screen[scrollBottom];
                screen.RemoveAt(scrollBottom);
                wrappedLines.Remove(removed);
                screen.Insert(row, Blank());
            }
        }

        private void DeleteLines(int count)
        {
            if (row < scrollTop || row > scrollBottom) return;
            var amount = Math.Min(Math.Max(1, count), scrollBottom - row + 1);
            for (var index = 0; index < amount; index++)
            {
                var removed = screen[row];
                screen.RemoveAt(row);
                wrappedLines.Remove(removed);
                screen.Insert(scrollBottom, Blank());
            }
        }

        private void ScrollUp(int count)
        {
            var amount = Math.Min(Math.Max(1, count), scrollBottom - scrollTop + 1);
            for (var index = 0; index < amount; index++)
            {
                var removed = screen[scrollTop];
                screen.RemoveAt(scrollTop);
                if (scrollTop == 0 && scrollBottom == rows - 1)
                {
                    history.Enqueue(removed);
                    TrimHistory();
                    preserveClearedViewport = false;
                }
                else wrappedLines.Remove(removed);
                screen.Insert(scrollBottom, Blank());
            }
        }

        private void ScrollDown(int count)
        {
            var amount = Math.Min(Math.Max(1, count), scrollBottom - scrollTop + 1);
            for (var index = 0; index < amount; index++)
            {
                var removed = screen[scrollBottom];
                screen.RemoveAt(scrollBottom);
                wrappedLines.Remove(removed);
                screen.Insert(scrollTop, Blank());
            }
        }

        private int AbsolutePagedRow(int requestedRow)
        {
            var target = Math.Max(0, requestedRow);
            if (compactNextPagedOutput)
            {
                // A Fabric Engine continuation can issue one or more preliminary
                // absolute cursor moves before it paints the first visible cell.
                // Keep following those moves while the new page is blank so the
                // first actual row always starts at the top of the compact page.
                var blank = ScreenIsBlank();
                if (compactPagedRowOrigin < 0 || blank)
                {
                    compactPagedRowOrigin = target;
                    compactPagedLastAbsoluteRow = target;
                }
                var compactTarget = Math.Min(rows - 1, Math.Max(0, target - compactPagedRowOrigin));
                // A wrapped row advances the local cursor although VOSS continues
                // addressing the next physical output row using its original page
                // coordinates. Never move backwards for a monotonically increasing
                // absolute row; doing so overwrites the wrapped tail and leaves the
                // final prompt/caret inside earlier output.
                if (!blank && compactPagedLastAbsoluteRow >= 0 && target > compactPagedLastAbsoluteRow && compactTarget < row)
                    compactTarget = row;
                compactPagedLastAbsoluteRow = target;
                return compactTarget;
            }

            if (resizeRedrawPending)
            {
                var lastContentRow = screen.FindLastIndex(line => line.Any(cell => cell.Character != ' '));
                var nextContentRow = Math.Max(0, lastContentRow + 1);
                // ConPTY and Fabric Engine preserve the cursor's distance from the
                // bottom when a terminal grows. An absolute move to that new bottom
                // row represents viewport layout, not dozens of printable blank
                // lines. Anchor it immediately after the existing content instead.
                if (resizeRedrawRowOrigin < 0 && target > nextContentRow)
                    resizeRedrawRowOrigin = target - nextContentRow;
                if (resizeRedrawRowOrigin >= 0)
                {
                    var compactTarget = Math.Min(rows - 1, Math.Max(0, target - resizeRedrawRowOrigin));
                    // Once content occupies the compacted row, a later move to
                    // the physical bottom row is the pager prompt. Do not map it
                    // back over command output that was already rendered there.
                    if (target >= rows - 1 && screen[compactTarget].Any(cell => cell.Character != ' '))
                    {
                        resizeRedrawPending = false;
                        resizeRedrawCoordinateMapped = false;
                        resizeRedrawRowOrigin = -1;
                        return Math.Min(rows - 1, target);
                    }
                    resizeRedrawCoordinateMapped = true;
                    return compactTarget;
                }
            }

            return Math.Min(rows - 1, target);
        }

        private void ApplyGraphics(int[] values)
        {
            if (values.Length == 0) values = new[] { 0 };
            for (var index = 0; index < values.Length; index++)
            {
                var value = values[index];
                if (value == 0) { foreground = -1; bold = false; }
                else if (value == 1) bold = true;
                else if (value == 22) bold = false;
                else if (value == 39) foreground = -1;
                else if (value >= 30 && value <= 37) foreground = Palette(value - 30, false);
                else if (value >= 90 && value <= 97) foreground = Palette(value - 90, true);
                else if (value == 38 && index + 2 < values.Length && values[index + 1] == 5) { foreground = Color256(values[index + 2]); index += 2; }
                else if (value == 38 && index + 4 < values.Length && values[index + 1] == 2) { foreground = (Clamp(values[index + 2]) << 16) | (Clamp(values[index + 3]) << 8) | Clamp(values[index + 4]); index += 4; }
            }
        }

        private void EraseLine(int mode)
        {
            var line = screen[row];
            var start = mode == 1 ? 0 : mode == 2 ? 0 : column;
            var end = mode == 1 ? column : line.Length - 1;
            if (start <= end)
            {
                for (var index = Math.Max(0, start); index <= Math.Min(line.Length - 1, end); index++)
                    line[index] = new Cell { Character = ' ', Foreground = -1 };
            }
            // Erasing a line never moves the cursor. If the right side was erased,
            // the physical row no longer represents a soft-wrapped continuation.
            if (mode == 0 || mode == 2) wrappedLines.Remove(line);
        }

        private void EraseCharacters(int count)
        {
            var line = screen[row];
            for (var index = column; index < Math.Min(line.Length, column + Math.Max(1, count)); index++)
                line[index] = new Cell { Character = ' ', Foreground = -1 };
        }

        private void DeleteCharacters(int count)
        {
            var line = screen[row]; var amount = Math.Min(Math.Max(1, count), line.Length - column);
            if (amount <= 0) return;
            Array.Copy(line, column + amount, line, column, line.Length - column - amount);
            for (var index = line.Length - amount; index < line.Length; index++)
                line[index] = new Cell { Character = ' ', Foreground = -1 };
        }

        private void InsertCharacters(int count)
        {
            var line = screen[row]; var amount = Math.Min(Math.Max(1, count), line.Length - column);
            if (amount <= 0) return;
            Array.Copy(line, column, line, column + amount, line.Length - column - amount);
            for (var index = column; index < column + amount; index++)
                line[index] = new Cell { Character = ' ', Foreground = -1 };
        }

        private static int Palette(int index, bool bright)
        {
            var normal = new[] { 0x1E1E1E, 0xE05252, 0x5EB95E, 0xE5C453, 0x5A8DEE, 0xC678DD, 0x56B6C2, 0xD7DAE0 };
            var vivid = new[] { 0x697386, 0xFF6B6B, 0x7BD88F, 0xFFD866, 0x6EA8FE, 0xD98CFF, 0x72D5E3, 0xFFFFFF };
            return (bright ? vivid : normal)[Math.Max(0, Math.Min(7, index))];
        }
        private static int Color256(int value)
        {
            value = Math.Max(0, Math.Min(255, value)); if (value < 16) return Palette(value & 7, value > 7);
            if (value >= 232) { var grey = 8 + (value - 232) * 10; return (grey << 16) | (grey << 8) | grey; }
            value -= 16; var r = value / 36; var g = (value / 6) % 6; var b = value % 6;
            int Scale(int component) => component == 0 ? 0 : 55 + component * 40;
            return (Scale(r) << 16) | (Scale(g) << 8) | Scale(b);
        }
        private static int Clamp(int value) => Math.Max(0, Math.Min(255, value));
        private void NewLine(bool wrapped)
        {
            if (wrapped) wrappedLines[screen[row]] = columns; else wrappedLines.Remove(screen[row]);
            if (row == scrollBottom)
            {
                if (scrollTop != 0 || scrollBottom != rows - 1) { ScrollUp(1); return; }
                preserveClearedViewport = false;
                history.Enqueue(screen[0]);
                TrimHistory();
                screen.RemoveAt(0);
                screen.Add(Blank());
                row = rows - 1;
                return;
            }
            row = Math.Min(rows - 1, row + 1);
        }
        private void ReverseIndex()
        {
            if (row == scrollTop)
            {
                if (scrollTop != 0 || scrollBottom != rows - 1) { ScrollDown(1); return; }
                screen.Insert(0, Blank());
                var removed = screen[^1];
                screen.RemoveAt(screen.Count - 1);
                wrappedLines.Remove(removed);
                return;
            }
            row = Math.Max(0, row - 1);
        }
        private void ClearVisible(bool preserveInScrollback)
        {
            if (preserveInScrollback) ArchiveVisibleScreen();
            else history.Clear();
            if (!preserveInScrollback) wrappedLines.Clear();
            screen.Clear(); row = column = 0; scrollTop = 0; scrollBottom = rows - 1; originMode = false; EnsureRows();
        }
        private void ArchiveVisibleScreen(bool trimLeadingBlankRows = false)
        {
            var firstContent = trimLeadingBlankRows
                ? screen.FindIndex(line => line.Any(cell => cell.Character != ' '))
                : 0;
            var lastContent = screen.FindLastIndex(line => line.Any(cell => cell.Character != ' '));
            if (firstContent < 0) return;
            if (!trimLeadingBlankRows)
            {
                for (var index = firstContent; index <= lastContent; index++) history.Enqueue(screen[index]);
            }
            else
            {
                // VOSS paints paged output into an absolute terminal viewport. After
                // a resize, unused viewport rows and occasionally one stale character
                // (for example "1" from the next port row) can remain between two
                // page sections. They are screen layout, not command output. Preserve
                // genuine one/two-line section spacing, but do not archive large
                // viewport gaps or the isolated character attached to such a gap.
                var previousWasLayoutGap = false;
                for (var index = firstContent; index <= lastContent;)
                {
                    if (screen[index].All(cell => cell.Character == ' '))
                    {
                        var blankStart = index;
                        while (index <= lastContent && screen[index].All(cell => cell.Character == ' ')) index++;
                        var blankCount = index - blankStart;
                        previousWasLayoutGap = blankCount >= 3;
                        if (!previousWasLayoutGap)
                            for (var blank = blankStart; blank < index; blank++) history.Enqueue(screen[blank]);
                        else
                            for (var blank = blankStart; blank < index; blank++) wrappedLines.Remove(screen[blank]);
                        continue;
                    }

                    var textLength = screen[index].Count(cell => cell.Character != ' ');
                    var followingBlankCount = 0;
                    for (var probe = index + 1;
                         probe <= lastContent && screen[probe].All(cell => cell.Character == ' ') && followingBlankCount < 3;
                         probe++) followingBlankCount++;
                    if (textLength <= 2 && (previousWasLayoutGap || followingBlankCount >= 3))
                    {
                        wrappedLines.Remove(screen[index]);
                        index++;
                        continue;
                    }

                    history.Enqueue(screen[index]);
                    previousWasLayoutGap = false;
                    index++;
                }
            }
            while (history.Count > 2500) { var removed = history.Dequeue(); wrappedLines.Remove(removed); }
        }
        private void EnsureRows() { while (screen.Count < rows) screen.Add(Blank()); while (screen.Count > rows) { history.Enqueue(screen[0]); screen.RemoveAt(0); } }
        private void TrimHistory() { while (history.Count > 2500) { var removed = history.Dequeue(); wrappedLines.Remove(removed); } }
        private Cell[] Blank(int length = -1) => Enumerable.Range(0, length < 0 ? columns : length).Select(_ => new Cell { Character = ' ', Foreground = -1 }).ToArray();
    }
}
