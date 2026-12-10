using NetOps.Workspace.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Threading;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace NetOps.Workspace
{
    public partial class TerminalView : UserControl, IDisposable
    {
        public event Action Activity;
        public event Action Activated;
        public event Action SearchRequested;
        internal event Func<TerminalView,string,bool> InputRoutingRequested;
        private readonly ConPtySession terminal = new ConPtySession();
        private readonly TerminalBuffer buffer;
        private readonly DispatcherTimer resizeTimer;
        private int dirty;
        private int renderScheduled;
        private long lastRenderTick;
        private bool terminalStarted;
        private int lastColumns, lastRows;
        private long lastActivityTick;
        private bool disposed;
        private readonly SemaphoreSlim pasteGate = new SemaphoreSlim(1, 1);
        private readonly object pastePromptSync = new object();
        private readonly object pasteResumeSync = new object();
        private readonly CancellationTokenSource pasteCancellation = new CancellationTokenSource();
        private System.Threading.Tasks.TaskCompletionSource<string> pastePromptWaiter;
        private string pastePromptOutput = "";
        private DateTime pastePromptLastOutputUtc;
        private readonly List<string> pasteResumeChunks = new List<string>();
        private readonly StringBuilder interactiveInput = new StringBuilder();
        private readonly object initialConnectionSync = new object();
        private string initialConnectionOutput = "";
        private volatile bool initialConnectionEstablished;
        private bool initialConnectionRetrySent;
        private readonly TerminalPagerInputState pagerInputState = new();
        private readonly bool hpArubaPagerCompatibility;
        private readonly bool vossCommandRedrawCompaction;
        private readonly bool rawTerminal;
        private bool autoFollowOutput = true;
        private bool suppressScrollTracking;
        private int followScrollGeneration;
        private bool followScrollPending;
        private bool rectangularSelecting;
        private bool rectangularSelectionActive;
        private (int Line, int Column) rectangularSelectionStart;
        private (int Line, int Column) rectangularSelectionEnd;
        private readonly List<TextRange> rectangularSelectionRanges = new();
        private readonly List<(TextPointer Start, TextPointer End)> searchMatches = new();
        private int currentSearchMatch = -1;
        private bool searchMatchCase,searchWholeWord;
        private bool terminalStyleCacheDirty = true;
        private FlowDocument renderedDocument;
        private readonly List<string> renderedLineKeys = new();
        private bool forceFullRender = true;
        private readonly object terminalGeometrySync = new object();
        private readonly Channel<string> outputQueue = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = true,
            AllowSynchronousContinuations = false
        });
        private readonly System.Threading.Tasks.Task outputProcessor;
        private const int MinimumRenderIntervalMs = 33;
        private const int HpArubaTerminalColumns = 120;
        private const int HpArubaTerminalRows = 24;
        private IReadOnlyList<CachedHighlightRule> cachedHighlightRules = Array.Empty<CachedHighlightRule>();
        private Color?[] cachedLightPalette = Array.Empty<Color?>();
        private Color?[] cachedDarkPalette = Array.Empty<Color?>();
        // Allow whitespace before a context suffix. FortiGate, for example,
        // changes its prompt from "FortiGate-40F #" to
        // "FortiGate-40F (200_Kit) #" after an edit command.
        private static readonly Regex PastedPromptPattern = new Regex(@"^[\t ]*(?:(?:[A-Za-z0-9_.-]+@)?[A-Za-z0-9_.-]+(?::(?:\d+|[~/][^ \t\r\n#>$]*))?[\t ]*(?:\([^\r\n)]+\))?[\t ]*[>#\$%]+|<[A-Za-z0-9_.:-]+>)[\t ]*", RegexOptions.Compiled);
        private static readonly Regex PastedInteractionPattern = new Regex(@"(?i)(?:\[(?:y(?:es)?/n(?:o)?|n(?:o)?/y(?:es)?)\]|\((?:y(?:es)?/n(?:o)?|n(?:o)?/y(?:es)?)\)|(?:continue|proceed|confirm)[^\r\n]*\?)\s*:?[\t ]*$", RegexOptions.Compiled);
        private static readonly Regex TerminalEscapePattern = new Regex("\\x1B(?:\\[[0-?]*[ -/]*[@-~]|\\][^\\a]*(?:\\a|\\x1B\\\\))", RegexOptions.Compiled);

        private sealed class CachedHighlightRule
        {
            internal CachedHighlightRule(Regex regex, string lightColor, string darkColor)
            {
                Regex = regex;
                LightColor = lightColor;
                DarkColor = darkColor;
            }

            internal Regex Regex { get; }
            internal string LightColor { get; }
            internal string DarkColor { get; }
        }
        public TerminalView(string command, string workingDirectory, string title = "Terminal", string host = "", string group = "ACLI", string deviceDescription = "", bool rawTerminal = false)
        {
            this.rawTerminal = rawTerminal;
            hpArubaPagerCompatibility = TerminalDeviceBehavior.UsesHpArubaPagerCompatibility(deviceDescription);
            vossCommandRedrawCompaction = TerminalDeviceBehavior.UsesVossCommandRedrawCompaction(deviceDescription);
            buffer = new TerminalBuffer(hpArubaPagerCompatibility, vossCommandRedrawCompaction, true);
            InitializeComponent();
            InitializeTrafficLog(title, host, group);
            // Handle terminal keys on the complete view instead of only on the
            // read-only RichTextBox. WPF may move keyboard focus to an embedded
            // scroll viewer or adornment; Backspace does not produce TextInput
            // and was therefore lost whenever Screen itself was not the focused
            // route element.
            AddHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler(Screen_KeyDown), true);
            Screen.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Screen_ScrollChanged));
            resizeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
            resizeTimer.Tick += (_, __) => { resizeTimer.Stop(); ResizeTerminalToView(); };
            outputProcessor = System.Threading.Tasks.Task.Run(ProcessOutputAsync);
            terminal.Output += value => outputQueue.Writer.TryWrite(value);
            terminal.Exited += code => Dispatcher.Invoke(() => { StateText.Text = "Exited (" + code + ")"; StateBadge.Visibility = Visibility.Visible; });
            AttachLoadedHandler(command, workingDirectory);
            PreviewMouseDown += (_, __) => Activated?.Invoke();
            GotKeyboardFocus += (_, __) => Activated?.Invoke();
        }

        private async System.Threading.Tasks.Task ProcessOutputAsync()
        {
            var combined = new StringBuilder(65536);
            await foreach (var first in outputQueue.Reader.ReadAllAsync())
            {
                combined.Append(first);
                while (combined.Length < 65536 && outputQueue.Reader.TryRead(out var next))
                    combined.Append(next);
                var value = combined.ToString();
                combined.Clear();

                // ConPTY's reader thread only enqueues data. ANSI parsing, diagnostics
                // and transcript preparation run here so a slow render or log can never
                // apply backpressure to the pseudo console pipe.
                lock (terminalGeometrySync)
                {
                    var vossModeWasEnabled = buffer.VossCommandRedrawCompactionEnabled;
                    buffer.Feed(value);
                    if (!vossModeWasEnabled && buffer.VossCommandRedrawCompactionEnabled)
                        vtDiagnosticLog.CaptureEvent("MODE", "VOSS redraw compaction enabled from runtime terminal output");
                    vtDiagnosticLog.CaptureReceived(value, lastColumns, lastRows, buffer.CursorLine, buffer.CursorColumn);
                }
                RequestRender();
                if (!rawTerminal) ObserveInitialConnection(value);
                if (!rawTerminal) ObservePastePrompt(value);
                trafficLog.Capture("RX", value);
                var now = Environment.TickCount64;
                if (now - Interlocked.Read(ref lastActivityTick) > 200)
                {
                    Interlocked.Exchange(ref lastActivityTick, now);
                    Activity?.Invoke();
                }
            }
        }

        private void AttachLoadedHandler(string command, string workingDirectory)
        {
            Loaded += async (_, __) =>
            {
                if (terminalStarted) return;
                terminalStarted = true;
                await InitializeAutomaticTrafficLogAsync();
                if (disposed) return;
                try
                {
                    var (columns, rows) = TargetTerminalGeometry();
                    lock (terminalGeometrySync)
                    {
                        // Start ConPTY and the ANSI buffer with exactly the same geometry.
                        // HP/Aruba sessions intentionally remain at 120x24 even when the
                        // WPF viewport grows, because these CLIs often keep paginating and
                        // addressing the cursor using the original terminal dimensions.
                        buffer.Resize(columns, rows);
                        terminal.Start(command, workingDirectory,
                            (short)Math.Min(short.MaxValue, columns),
                            (short)Math.Min(short.MaxValue, rows));
                        lastColumns = columns;
                        lastRows = rows;
                    }
                    StateBadge.Visibility = Visibility.Collapsed;
                    Screen.Focus();
                }
                catch (Exception ex) { StateText.Text = ex.Message; }
            };
        }
        private void ObserveInitialConnection(string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            var retry = false;
            lock (initialConnectionSync)
            {
                if (initialConnectionEstablished || initialConnectionRetrySent) return;
                initialConnectionOutput += value;
                if (initialConnectionOutput.Length > 2048) initialConnectionOutput = initialConnectionOutput.Substring(initialConnectionOutput.Length - 2048);
                if (initialConnectionOutput.IndexOf("Connected to", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    initialConnectionEstablished = true;
                    initialConnectionOutput = "";
                    return;
                }
                if (initialConnectionOutput.IndexOf("Connection failed: SPACE to re-try", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    initialConnectionRetrySent = true;
                    retry = true;
                }
            }
            if (!retry) return;
            // ACLI's first libssh connection can sporadically fail even though the
            // target and credentials are valid. ACLI then waits indefinitely for a
            // manual SPACE. Retry that initial attempt once; subsequent failures stay
            // visible and remain under user control.
            _ = System.Threading.Tasks.Task.Delay(200).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!disposed && terminal.IsRunning) terminal.Write(" ");
            })));
        }
        private void Render()
        {
            if (disposed || Interlocked.Exchange(ref dirty, 0) == 0) return;
            var retainedVerticalOffset = Screen.VerticalOffset;
            var background = TryFindResource("WindowBrush") as SolidColorBrush;
            var defaultForeground = TryFindResource("TextBrush") as Brush ?? Brushes.White;
            var backgroundColor = background?.Color ?? Color.FromRgb(0x11,0x13,0x18);
            var lightTheme = (backgroundColor.R + backgroundColor.G + backgroundColor.B) > 420;
            EnsureTerminalStyleCache();
            // Native ConPTY deliberately reflects the client output without
            // NetOps keyword/device highlighting.
            var highlightRules = rawTerminal ? Array.Empty<CachedHighlightRule>() : cachedHighlightRules;
            IReadOnlyList<IReadOnlyList<TerminalRun>> snapshot;
            int cursorLine;
            lock (terminalGeometrySync)
            {
                snapshot = buffer.SnapshotStyled();
                cursorLine = buffer.CursorLine;
            }
            var lineKeys = snapshot.Select((line, index) => LineKey(line, index == cursorLine)).ToList();
            var rebuildAll = forceFullRender || renderedDocument == null || rectangularSelecting || rectangularSelectionActive;
            var firstChangedLine = 0;
            if (!rebuildAll)
            {
                ReuseRolledScrollback(lineKeys);
                var commonCount = Math.Min(renderedLineKeys.Count, lineKeys.Count);
                while (firstChangedLine < commonCount && string.Equals(renderedLineKeys[firstChangedLine], lineKeys[firstChangedLine], StringComparison.Ordinal))
                    firstChangedLine++;
            }
            else
            {
                renderedDocument = new FlowDocument();
                renderedLineKeys.Clear();
                firstChangedLine = 0;
            }

            var document = renderedDocument;
            document.PagePadding = new Thickness(0);
            document.FontFamily = Screen.FontFamily;
            document.FontSize = Screen.FontSize;
            document.LineHeight = TerminalLineHeight;
            document.PageWidth = Math.Max(Screen.ActualWidth - Screen.Padding.Left - Screen.Padding.Right - 14, 160);

            // Device echo and command output normally change only the final terminal
            // rows. Retain every unchanged paragraph so a single key response does not
            // rebuild the complete scrollback document.
            while (document.Blocks.Count > firstChangedLine) document.Blocks.Remove(document.Blocks.LastBlock);
            if (renderedLineKeys.Count > firstChangedLine)
                renderedLineKeys.RemoveRange(firstChangedLine, renderedLineKeys.Count - firstChangedLine);
            for (var lineIndex = firstChangedLine; lineIndex < snapshot.Count; lineIndex++)
            {
                document.Blocks.Add(BuildParagraph(snapshot[lineIndex], lineIndex, cursorLine, defaultForeground, backgroundColor, lightTheme, highlightRules));
                renderedLineKeys.Add(lineKeys[lineIndex]);
            }
            forceFullRender = false;
            suppressScrollTracking = true;
            if (!ReferenceEquals(Screen.Document, document)) Screen.Document = document;
            if (autoFollowOutput)
            {
                ScrollToLatestOutput();
            }
            else
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (disposed) return;
                    Screen.ScrollToVerticalOffset(Math.Min(retainedVerticalOffset, Math.Max(0, Screen.ExtentHeight - Screen.ViewportHeight)));
                    suppressScrollTracking = false;
                }), DispatcherPriority.Loaded);
            }
            // The newly built document cannot contain stale search highlights. Avoid
            // walking every Run again unless a search is actually active.
            if (!string.IsNullOrWhiteSpace(TerminalSearchBox?.Text)) RefreshSearch(false);
            else
            {
                searchMatches.Clear();
                currentSearchMatch = -1;
                if (SearchResultText != null) SearchResultText.Text = "0 / 0";
            }
            if (rectangularSelecting || rectangularSelectionActive)
                ApplyRectangularSelectionHighlight();
        }

        private static string LineKey(IReadOnlyList<TerminalRun> line, bool isCursorLine)
        {
            var key = new StringBuilder(isCursorLine ? "C:" : "L:");
            foreach (var item in line)
                key.Append(item.Foreground).Append(item.Bold ? '1' : '0').Append(':').Append(item.Text.Length).Append(':').Append(item.Text).Append('\u001f');
            return key.ToString();
        }

        private void ReuseRolledScrollback(IReadOnlyList<string> newKeys)
        {
            if (renderedDocument == null || renderedLineKeys.Count < 32 || newKeys.Count < 32) return;
            var maximumShift = Math.Min(128, renderedLineKeys.Count - 16);
            for (var shift = 1; shift <= maximumShift; shift++)
            {
                if (!string.Equals(renderedLineKeys[shift], newKeys[0], StringComparison.Ordinal)) continue;
                var matchCount = Math.Min(16, Math.Min(renderedLineKeys.Count - shift, newKeys.Count));
                var matches = true;
                for (var index = 1; index < matchCount; index++)
                {
                    if (string.Equals(renderedLineKeys[shift + index], newKeys[index], StringComparison.Ordinal)) continue;
                    matches = false;
                    break;
                }
                if (!matches) continue;
                for (var index = 0; index < shift && renderedDocument.Blocks.FirstBlock != null; index++)
                    renderedDocument.Blocks.Remove(renderedDocument.Blocks.FirstBlock);
                renderedLineKeys.RemoveRange(0, shift);
                return;
            }
        }

        private Paragraph BuildParagraph(IReadOnlyList<TerminalRun> line, int lineIndex, int cursorLine, Brush defaultForeground,
            Color backgroundColor, bool lightTheme, IReadOnlyList<CachedHighlightRule> highlightRules)
        {
            var paragraph = new Paragraph { Margin = new Thickness(0), Padding = new Thickness(0) };
            for (var itemIndex = 0; itemIndex < line.Count; itemIndex++)
            {
                var item = line[itemIndex];
                var displayText = item.Text;
                // WPF collapses ordinary spaces at the end of a Paragraph for caret
                // rendering. Preserve their cell width only on the active terminal line.
                if (lineIndex == cursorLine && itemIndex == line.Count - 1 && displayText.EndsWith(" ", StringComparison.Ordinal))
                {
                    var trimmed = displayText.TrimEnd(' ');
                    displayText = trimmed + new string('\u00A0', displayText.Length - trimmed.Length);
                }
                // ACLI uses ANSI SGR 1 as part of its command syntax colouring. Rendering
                // that attribute with a heavier WPF font makes otherwise identical command
                // lines look inconsistent, especially in the light theme. Keep the ANSI
                // colour information but use the terminal's uniform normal font weight.
                var run = new Run(displayText) { FontWeight = FontWeights.Normal };
                run.Foreground = item.Foreground >= 0
                    ? new SolidColorBrush(ThemeColor(item.Foreground, lightTheme, backgroundColor))
                    : defaultForeground;
                AddHighlightedRuns(paragraph, run, displayText, highlightRules, lightTheme);
            }
            return paragraph;
        }

        private void RequestRender()
        {
            Interlocked.Exchange(ref dirty, 1);
            if (disposed || Interlocked.CompareExchange(ref renderScheduled, 1, 0) != 0) return;
            var elapsed = Environment.TickCount64 - Interlocked.Read(ref lastRenderTick);
            var delay = (int)Math.Max(0, MinimumRenderIntervalMs - elapsed);
            _ = System.Threading.Tasks.Task.Delay(delay).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    Render();
                    Interlocked.Exchange(ref lastRenderTick, Environment.TickCount64);
                }
                finally
                {
                    Interlocked.Exchange(ref renderScheduled, 0);
                    if (!disposed && Volatile.Read(ref dirty) != 0)
                        RequestRender();
                }
            }), DispatcherPriority.Input));
        }

        private void Screen_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (suppressScrollTracking || e.VerticalChange == 0) return;
            var atBottom = Screen.VerticalOffset >= Math.Max(0, Screen.ExtentHeight - Screen.ViewportHeight - 2);
            if (atBottom)
            {
                autoFollowOutput = true;
                FollowOutputButton.Visibility = Visibility.Collapsed;
            }
            else
            {
                autoFollowOutput = false;
                FollowOutputButton.Visibility = Visibility.Visible;
            }
        }

        private void FollowOutput_Click(object sender, RoutedEventArgs e)
        {
            autoFollowOutput = true;
            FollowOutputButton.Visibility = Visibility.Collapsed;
            ScrollToLatestOutput();
            Screen.Focus();
        }
        private static void AddHighlightedRuns(Paragraph paragraph,Run source,string text,IEnumerable<CachedHighlightRule> rules,bool lightTheme)
        {
            var matches=new List<(int Start,int Length,CachedHighlightRule Rule)>();
            foreach(var rule in rules)try{foreach(Match match in rule.Regex.Matches(text))if(match.Length>0)matches.Add((match.Index,match.Length,rule));}catch{}
            var position=0;foreach(var match in matches.OrderBy(m=>m.Start).ThenByDescending(m=>m.Length)){if(match.Start<position)continue;if(match.Start>position)paragraph.Inlines.Add(CloneRun(source,text.Substring(position,match.Start-position),null));Brush brush=null;try{brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(lightTheme?match.Rule.LightColor:match.Rule.DarkColor));}catch{}paragraph.Inlines.Add(CloneRun(source,text.Substring(match.Start,match.Length),brush));position=match.Start+match.Length;}if(position<text.Length)paragraph.Inlines.Add(CloneRun(source,text.Substring(position),null));if(text.Length==0)paragraph.Inlines.Add(source);
        }
        private static Run CloneRun(Run source,string text,Brush foreground){var run=new Run(text){FontWeight=source.FontWeight,Foreground=foreground??source.Foreground};return run;}
        private void PositionCaret()
        {
            var currentLine = Screen.Document?.Blocks.OfType<Paragraph>().ElementAtOrDefault(buffer.CursorLine);
            Screen.CaretPosition = PositionAtCharacterOffset(currentLine, buffer.CursorColumn)
                ?? Screen.Document?.ContentEnd;
        }
        private static TextPointer PositionAtCharacterOffset(Paragraph paragraph, int characterOffset)
        {
            if (paragraph == null) return null;
            var remaining = Math.Max(0, characterOffset);
            foreach (var run in paragraph.Inlines.OfType<Run>())
            {
                var length = run.Text?.Length ?? 0;
                if (remaining <= length)
                    return run.ContentStart.GetPositionAtOffset(remaining, LogicalDirection.Forward) ?? run.ContentEnd;
                remaining -= length;
            }
            return paragraph.ContentEnd;
        }
        private Color ThemeColor(int value, bool lightTheme,Color background)
        {
            var red = (byte)(value >> 16); var green = (byte)(value >> 8); var blue = (byte)value;
            var hasConfigured=TryConfiguredColor(value,lightTheme,out var configured);
            if(!lightTheme)return hasConfigured?configured:Color.FromRgb(red,green,blue);
            var color=hasConfigured?configured:Color.FromRgb(red,green,blue);
            // ANSI bright colours are designed for a dark console. Preserve their
            // hue in the light theme, but darken them until normal-size terminal
            // text has a strong contrast against the actual theme background.
            while(ContrastRatio(color,background)<5.0&&(color.R>0||color.G>0||color.B>0))
                color=Color.FromRgb((byte)(color.R*0.88),(byte)(color.G*0.88),(byte)(color.B*0.88));
            return color;
        }
        private bool TryConfiguredColor(int value,bool lightTheme,out Color color)
        {
            color=default;
            var normal=new[]{0x1E1E1E,0xE05252,0x5EB95E,0xE5C453,0x5A8DEE,0xC678DD,0x56B6C2,0xD7DAE0};
            var vivid=new[]{0x697386,0xFF6B6B,0x7BD88F,0xFFD866,0x6EA8FE,0xD98CFF,0x72D5E3,0xFFFFFF};
            var index=Array.IndexOf(normal,value);if(index<0)index=Array.IndexOf(vivid,value);if(index<0)return false;
            var palette=lightTheme?cachedLightPalette:cachedDarkPalette;if(index>=palette.Length||!palette[index].HasValue)return false;
            color=palette[index].Value;return true;
        }

        private void EnsureTerminalStyleCache()
        {
            if (!terminalStyleCacheDirty) return;
            var settings = AppSettings.Load();
            cachedLightPalette = ParsePalette(settings.TerminalLightPalette);
            cachedDarkPalette = ParsePalette(settings.TerminalDarkPalette);
            var rules = new List<CachedHighlightRule>();
            foreach (var rule in TerminalHighlightRuleService.Load().Where(rule => rule.Enabled && !string.IsNullOrWhiteSpace(rule.Pattern)))
            {
                try
                {
                    var options = RegexOptions.Compiled | RegexOptions.CultureInvariant;
                    if (!rule.MatchCase) options |= RegexOptions.IgnoreCase;
                    rules.Add(new CachedHighlightRule(new Regex(rule.Pattern, options), rule.LightColor, rule.DarkColor));
                }
                catch { }
            }
            cachedHighlightRules = rules;
            terminalStyleCacheDirty = false;
        }

        private static Color?[] ParsePalette(string value)
        {
            var values = (value ?? string.Empty).Split(';');
            var colors = new Color?[values.Length];
            for (var index = 0; index < values.Length; index++)
            {
                try { colors[index] = (Color)ColorConverter.ConvertFromString(values[index]); }
                catch { colors[index] = null; }
            }
            return colors;
        }
        private static double ContrastRatio(Color first,Color second)
        {
            static double Luminance(Color color)
            {
                static double Linear(byte component){var value=component/255d;return value<=0.04045?value/12.92:Math.Pow((value+0.055)/1.055,2.4);}
                return 0.2126*Linear(color.R)+0.7152*Linear(color.G)+0.0722*Linear(color.B);
            }
            var a=Luminance(first);var b=Luminance(second);return (Math.Max(a,b)+0.05)/(Math.Min(a,b)+0.05);
        }
        internal void RefreshTheme()
        {
            terminalStyleCacheDirty = true;
            forceFullRender = true;
            RequestRender();
        }
        internal event Action ZoomChanged;
        internal int ZoomPercent => (int)Math.Round(Screen.FontSize / 13d * 100d);
        internal double ZoomFontSize => Screen.FontSize;
        private double TerminalLineHeight => Math.Ceiling(Screen.FontSize * 1.31);
        private double TerminalCharacterWidth => Math.Max(4, Screen.FontSize * 0.615);
        internal void ChangeZoom(int direction)
        {
            var next = Math.Clamp(Screen.FontSize + Math.Sign(direction), 8, 32);
            SetZoom(next, true);
        }
        internal void SetZoom(double fontSize, bool notify = false)
        {
            var next = Math.Clamp(fontSize, 8, 32);
            if (Math.Abs(next - Screen.FontSize) < 0.1) return;
            Screen.FontSize = next;
            // Zoom is visual only. Resizing ConPTY would make ACLI redraw content
            // and could add duplicated lines to the scrollback buffer.
            forceFullRender = true;
            Interlocked.Exchange(ref dirty, 1);
            Render();
            if (notify) ZoomChanged?.Invoke();
        }
        private void TerminalView_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            ChangeZoom(e.Delta);
            e.Handled = true;
        }
        internal bool HasActiveSession => terminal.IsRunning;
        internal void ClearVisibleOutput()
        {
            buffer.ClearScreen();
            RefreshAfterBufferAction();
        }
        internal void ClearCompleteOutput()
        {
            buffer.ClearScreenAndScrollback();
            RefreshAfterBufferAction();
        }
        internal string CompleteOutput(bool includeAnsiColors)
        {
            var lines = buffer.SnapshotAllStyled();
            var output = new StringBuilder();
            foreach (var line in lines)
            {
                if (includeAnsiColors)
                {
                    foreach (var item in line)
                    {
                        output.Append("\x1b[0m");
                        if (item.Bold) output.Append("\x1b[1m");
                        if (item.Foreground >= 0)
                        {
                            var red = (item.Foreground >> 16) & 255;
                            var green = (item.Foreground >> 8) & 255;
                            var blue = item.Foreground & 255;
                            output.Append("\x1b[38;2;").Append(red).Append(';').Append(green).Append(';').Append(blue).Append('m');
                        }
                        output.Append(item.Text);
                    }
                    output.Append("\x1b[0m");
                }
                else
                {
                    foreach (var item in line) output.Append(item.Text);
                }
                output.AppendLine();
            }
            return output.ToString().TrimEnd('\r', '\n');
        }
        private void RefreshAfterBufferAction()
        {
            ResumeFollowingOutput(true);
            Interlocked.Exchange(ref dirty, 1);
            Render();
            ActivateTerminal();
        }
        internal void SendCommand(string command, bool pressEnter) { WriteInput((command ?? "") + (pressEnter ? "\r" : "")); Screen.Focus(); }
        private void RouteInput(string input){if(InputRoutingRequested?.Invoke(this,input)==true)return;terminal.Write(input);}
        private void WriteInput(string input){ResumeFollowingOutput();RouteInput(input);}
        internal void SendRoutedInput(string input){if(disposed||!terminal.IsRunning)return;ResumeFollowingOutput();terminal.Write(input??string.Empty);}
        internal void FollowLatestOutput(){if(!disposed&&Screen.IsVisible)ResumeFollowingOutput(true);}
        internal void ActivateTerminal()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (disposed || !Screen.IsVisible) return;
                // A TabControl detaches the content of inactive tabs from layout.
                // Never leave a reactivated ConPTY session at the tiny fallback
                // geometry that WPF can report while that tab is hidden.
                resizeTimer.Stop();
                ResizeTerminalToView();
                ResumeFollowingOutput(true);
                Screen.Focus();
                Keyboard.Focus(Screen);
            }), DispatcherPriority.Input);
        }
        private void Screen_TextInput(object sender, TextCompositionEventArgs e)
        {
            if (!string.IsNullOrEmpty(e.Text)) interactiveInput.Append(e.Text);
            WriteInput(e.Text);
            e.Handled = true;
        }
        private void Screen_KeyDown(object sender, KeyEventArgs e)
        {
            if ((e.Key == Key.Enter || e.Key == Key.Tab) && e.IsRepeat) { e.Handled = true; return; }
            string input = null;
            if (e.Key == Key.Back)
                vtDiagnosticLog.CaptureEvent("KEY", $"Backspace captured; source={e.OriginalSource?.GetType().Name ?? "unknown"}; modifiers={Keyboard.Modifiers}; sending=0x7F");
            if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { OpenSearch(); e.Handled = true; return; }
            if (!rawTerminal && Keyboard.Modifiers == ModifierKeys.None &&
                (e.Key == Key.Q || e.Key == Key.Space || e.Key == Key.Enter) &&
                buffer.TryDismissPager(e.Key != Key.Q))
            {
                if (hpArubaPagerCompatibility) pagerInputState.ContinuationSent(e.Key == Key.Q);
                vtDiagnosticLog.CaptureEvent("PAGER", $"action={(e.Key == Key.Q ? "Quit" : e.Key == Key.Space ? "Space" : "Enter")}; geometry={lastColumns}x{lastRows}; cursor={buffer.CursorLine + 1},{buffer.CursorColumn + 1}");
                WriteInput(e.Key == Key.Q ? "q" : e.Key == Key.Space ? " " : "\r");
                Interlocked.Exchange(ref dirty, 1);
                e.Handled = true;
                return;
            }
            // HP/Aruba accepts one character per pager prompt. Do not queue extra
            // Enter/Space presses while the device is still producing the requested
            // continuation; otherwise they are consumed at the final CLI prompt and
            // create repeated prompt lines ahead of delayed page output.
            if (hpArubaPagerCompatibility && pagerInputState.WaitingForNextPrompt && Keyboard.Modifiers == ModifierKeys.None &&
                (e.Key == Key.Q || e.Key == Key.Space || e.Key == Key.Enter))
            {
                if (pagerInputState.ShouldSuppressContinuationKey(buffer.IsAtCommandPrompt()))
                {
                    e.Handled = true;
                    return;
                }
            }
            // AltGr is reported by WPF as Ctrl+Alt. Do not translate AltGr+Q into
            // Ctrl+Q; TextInput will deliver the intended '@' character instead.
            var altGr = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == (ModifierKeys.Control | ModifierKeys.Alt);
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && !altGr)
            {
                if (e.Key == Key.V) { PasteClipboard(); e.Handled = true; return; }
                if (e.Key == Key.C && !Screen.Selection.IsEmpty) return;
                if (e.Key >= Key.A && e.Key <= Key.Z) input = ((char)(e.Key - Key.A + 1)).ToString();
            }
            if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Enter && TryResumeBufferedPaste())
            {
                e.Handled = true;
                return;
            }
            // ACLI's interactive line editor expects the VT erase character DEL
            // (0x7f). CTRL-H (0x08) is accepted by some shells, but current ACLI
            // leaves it in the input stream without editing the command line.
            input ??= e.Key switch { Key.Space => " ", Key.Enter => "\r", Key.Back => BackspaceInput(), Key.Tab => "\t", Key.Escape => "\x1b", Key.Up => "\x1b[A", Key.Down => "\x1b[B", Key.Right => "\x1b[C", Key.Left => "\x1b[D", Key.Home => "\x1b[H", Key.End => "\x1b[F", Key.Delete => "\x1b[3~", Key.PageUp => "\x1b[5~", Key.PageDown => "\x1b[6~", Key.F1 => "\x1bOP", Key.F2 => "\x1bOQ", Key.F3 => "\x1bOR", Key.F4 => "\x1bOS", _ => null };
            if (input != null)
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && interactiveInput.Length == 0)
                    buffer.PreserveNextIdlePrompt();
                TrackInteractiveInput(e.Key, input);
                WriteInput(input);
                e.Handled = true;
            }
        }
        private static string BackspaceInput() => "\x7f";
        private void TrackInteractiveInput(Key key, string input)
        {
            if (key == Key.Enter || key == Key.Escape) { interactiveInput.Clear(); return; }
            if (key == Key.Back)
            {
                if (interactiveInput.Length > 0) interactiveInput.Length--;
                return;
            }
            if (key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.Delete)
            {
                // History or cursor editing makes a local copy of the command
                // unreliable. In that case @resume is left to ACLI itself.
                interactiveInput.Clear();
                return;
            }
            if (key == Key.Space || key == Key.Tab) interactiveInput.Append(input);
        }
        private bool TryResumeBufferedPaste()
        {
            if (!string.Equals(interactiveInput.ToString().Trim(), "@resume", StringComparison.OrdinalIgnoreCase)) return false;
            string[] chunks;
            lock (pasteResumeSync)
            {
                if (pasteResumeChunks.Count == 0) return false;
                chunks = pasteResumeChunks.ToArray();
                pasteResumeChunks.Clear();
            }

            // The characters have already been echoed by ACLI. Remove them from
            // its input line and let NetOps continue its retained paste queue.
            RouteInput(new string('\x7f', interactiveInput.Length));
            interactiveInput.Clear();
            _ = RunPasteChunksAsync(chunks, true);
            return true;
        }
        private void OpenSearch()
        {
            SearchRequested?.Invoke();
        }
        internal (int Current, int Total) SearchFromToolbar(string query,bool matchCase,bool wholeWord)
        {
            searchMatchCase=matchCase;searchWholeWord=wholeWord;
            TerminalSearchBox.Text = query ?? "";
            Interlocked.Exchange(ref dirty, 1);
            Render();
            return (currentSearchMatch + 1, searchMatches.Count);
        }
        internal (int Current, int Total) MoveSearchFromToolbar(int direction)
        {
            MoveSearch(direction); return (currentSearchMatch + 1, searchMatches.Count);
        }
        internal int SearchMatchCount => searchMatches.Count;
        internal int CurrentSearchMatchNumber => currentSearchMatch < 0 ? 0 : currentSearchMatch + 1;
        internal void ClearSearchFromToolbar()
        {
            TerminalSearchBox.Clear(); searchMatches.Clear(); currentSearchMatch = -1; Interlocked.Exchange(ref dirty, 1); Render();
        }
        private void CloseSearch_Click(object sender, RoutedEventArgs e)
        {
            SearchPanel.Visibility = Visibility.Collapsed; TerminalSearchBox.Clear(); searchMatches.Clear(); currentSearchMatch = -1; ActivateTerminal();
        }
        private void TerminalSearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshSearch(true);
        private void TerminalSearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { CloseSearch_Click(sender, e); e.Handled = true; return; }
            if (e.Key == Key.Enter) { MoveSearch((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1); e.Handled = true; }
        }
        private void NextMatch_Click(object sender, RoutedEventArgs e) => MoveSearch(1);
        private void PreviousMatch_Click(object sender, RoutedEventArgs e) => MoveSearch(-1);
        private void RefreshSearch(bool selectFirst)
        {
            if (Screen.Document == null) return;
            foreach (var run in Screen.Document.Blocks.OfType<Paragraph>().SelectMany(paragraph => paragraph.Inlines.OfType<Run>()).ToList()) run.ClearValue(TextElement.BackgroundProperty);
            searchMatches.Clear(); currentSearchMatch = -1;
            var query = TerminalSearchBox?.Text;
            if (string.IsNullOrEmpty(query)) { if (SearchResultText != null) SearchResultText.Text = "0 / 0"; return; }
            var highlight = TryFindResource("SearchHighlightBrush") as Brush ?? Brushes.Goldenrod;
            foreach (var run in Screen.Document.Blocks.OfType<Paragraph>().SelectMany(paragraph => paragraph.Inlines.OfType<Run>()).ToList())
            {
                var text = run.Text ?? ""; var offset = 0;
                var comparison=searchMatchCase?StringComparison.CurrentCulture:StringComparison.CurrentCultureIgnoreCase;
                while ((offset = text.IndexOf(query, offset, comparison)) >= 0)
                {
                    if(searchWholeWord&&!IsWholeWord(text,offset,query.Length)){offset+=Math.Max(1,query.Length);continue;}
                    var start = run.ContentStart.GetPositionAtOffset(offset, LogicalDirection.Forward);
                    var end = run.ContentStart.GetPositionAtOffset(offset + query.Length, LogicalDirection.Forward);
                    if (start != null && end != null) { new TextRange(start, end).ApplyPropertyValue(TextElement.BackgroundProperty, highlight); searchMatches.Add((start, end)); }
                    offset += Math.Max(1, query.Length);
                }
            }
            if (searchMatches.Count > 0) { currentSearchMatch = selectFirst ? 0 : Math.Min(Math.Max(0, currentSearchMatch), searchMatches.Count - 1); SelectSearchMatch(); }
            else SearchResultText.Text = "0 / 0";
        }
        private static bool IsWholeWord(string text,int offset,int length)
        {
            static bool IsWordCharacter(char value)=>char.IsLetterOrDigit(value)||value=='_';
            return (offset==0||!IsWordCharacter(text[offset-1]))&&(offset+length>=text.Length||!IsWordCharacter(text[offset+length]));
        }
        private void MoveSearch(int direction)
        {
            if (searchMatches.Count == 0) return;
            currentSearchMatch = (currentSearchMatch + direction + searchMatches.Count) % searchMatches.Count;
            SelectSearchMatch();
        }
        private void SelectSearchMatch()
        {
            if (currentSearchMatch < 0 || currentSearchMatch >= searchMatches.Count) return;
            var match = searchMatches[currentSearchMatch]; Screen.Selection.Select(match.Start, match.End);
            (match.Start.Parent as FrameworkContentElement)?.BringIntoView();
            SearchResultText.Text = (currentSearchMatch + 1) + " / " + searchMatches.Count;
            TerminalSearchBox.Focus();
        }
        private void Screen_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (rectangularSelecting)
            {
                UpdateRectangularSelection(e.GetPosition(Screen));
                rectangularSelecting = false;
                rectangularSelectionActive = RectangularSelectionWidth > 0;
                if (Mouse.Captured == Screen) Screen.ReleaseMouseCapture();
                CopyRectangularSelection();
                Dispatcher.BeginInvoke(new Action(PositionCaret), DispatcherPriority.Input);
                e.Handled = true;
                return;
            }
            if (IsScrollBarInteraction(e.OriginalSource as DependencyObject))
            {
                var atBottom = Screen.VerticalOffset >= Math.Max(0, Screen.ExtentHeight - Screen.ViewportHeight - 2);
                autoFollowOutput = atBottom;
                FollowOutputButton.Visibility = atBottom ? Visibility.Collapsed : Visibility.Visible;
                return;
            }
            if (!Screen.Selection.IsEmpty)
            {
                var selectedText = Screen.Selection.Text;
                var clipboardText = TerminalClipboardText.Clean(selectedText);
                if (!string.IsNullOrEmpty(clipboardText)) try { Clipboard.SetText(clipboardText); } catch { }
            }
            // RichTextBox normally leaves its caret at the clicked/selected position.
            // It is only a renderer here; ACLI remains the authority for the cursor.
            Dispatcher.BeginInvoke(new Action(PositionCaret), DispatcherPriority.Input);
        }

        private void Screen_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Alt) == 0)
            {
                ClearRectangularSelection();
                return;
            }
            var cell = TerminalCellFromPoint(e.GetPosition(Screen));
            if (cell == null) return;
            ClearRectangularSelection();
            rectangularSelectionStart = rectangularSelectionEnd = cell.Value;
            rectangularSelecting = true;
            rectangularSelectionActive = false;
            Screen.CaptureMouse();
            Screen.Focus();
            e.Handled = true;
        }

        private void Screen_MouseMove(object sender, MouseEventArgs e)
        {
            if (!rectangularSelecting || e.LeftButton != MouseButtonState.Pressed) return;
            UpdateRectangularSelection(e.GetPosition(Screen));
            e.Handled = true;
        }

        private void UpdateRectangularSelection(Point point)
        {
            var cell = TerminalCellFromPoint(point);
            if (cell == null) return;
            rectangularSelectionEnd = cell.Value;
            ApplyRectangularSelectionHighlight();
        }

        private (int Line, int Column)? TerminalCellFromPoint(Point point)
        {
            var pointer = Screen.GetPositionFromPoint(point, true);
            var paragraph = pointer?.Paragraph;
            if (paragraph == null || Screen.Document == null) return null;
            var paragraphs = Screen.Document.Blocks.OfType<Paragraph>().ToList();
            var line = paragraphs.IndexOf(paragraph);
            if (line < 0) return null;
            var prefix = new TextRange(paragraph.ContentStart, pointer).Text
                .Replace("\r", "")
                .Replace("\n", "")
                .Replace('\u00A0', ' ');
            return (line, prefix.Length);
        }

        private int RectangularSelectionWidth => Math.Abs(rectangularSelectionEnd.Column - rectangularSelectionStart.Column);

        private void ApplyRectangularSelectionHighlight()
        {
            ClearRectangularSelectionHighlight();
            if (Screen.Document == null || RectangularSelectionWidth == 0) return;
            var paragraphs = Screen.Document.Blocks.OfType<Paragraph>().ToList();
            if (paragraphs.Count == 0) return;
            var firstLine = Math.Max(0, Math.Min(rectangularSelectionStart.Line, rectangularSelectionEnd.Line));
            var lastLine = Math.Min(paragraphs.Count - 1, Math.Max(rectangularSelectionStart.Line, rectangularSelectionEnd.Line));
            var firstColumn = Math.Min(rectangularSelectionStart.Column, rectangularSelectionEnd.Column);
            var lastColumn = Math.Max(rectangularSelectionStart.Column, rectangularSelectionEnd.Column);
            var accent = TryFindResource("AccentBrush") as SolidColorBrush;
            var highlight = accent == null
                ? new SolidColorBrush(Color.FromArgb(120, 100, 149, 237))
                : new SolidColorBrush(Color.FromArgb(115, accent.Color.R, accent.Color.G, accent.Color.B));
            for (var line = firstLine; line <= lastLine; line++)
            {
                var paragraph = paragraphs[line];
                var text = ParagraphText(paragraph);
                var startColumn = Math.Min(firstColumn, text.Length);
                var endColumn = Math.Min(lastColumn, text.Length);
                if (endColumn <= startColumn) continue;
                var start = PositionAtCharacterOffset(paragraph, startColumn);
                var end = PositionAtCharacterOffset(paragraph, endColumn);
                if (start == null || end == null) continue;
                var range = new TextRange(start, end);
                range.ApplyPropertyValue(TextElement.BackgroundProperty, highlight);
                rectangularSelectionRanges.Add(range);
            }
        }

        private void ClearRectangularSelectionHighlight()
        {
            foreach (var range in rectangularSelectionRanges)
                try { range.ApplyPropertyValue(TextElement.BackgroundProperty, Brushes.Transparent); } catch { }
            rectangularSelectionRanges.Clear();
        }

        private void ClearRectangularSelection()
        {
            if (rectangularSelecting && Mouse.Captured == Screen) Screen.ReleaseMouseCapture();
            rectangularSelecting = false;
            rectangularSelectionActive = false;
            ClearRectangularSelectionHighlight();
        }

        private void CopyRectangularSelection()
        {
            if (Screen.Document == null || RectangularSelectionWidth == 0) return;
            var paragraphs = Screen.Document.Blocks.OfType<Paragraph>().ToList();
            var firstLine = Math.Max(0, Math.Min(rectangularSelectionStart.Line, rectangularSelectionEnd.Line));
            var lastLine = Math.Min(paragraphs.Count - 1, Math.Max(rectangularSelectionStart.Line, rectangularSelectionEnd.Line));
            var firstColumn = Math.Min(rectangularSelectionStart.Column, rectangularSelectionEnd.Column);
            var lastColumn = Math.Max(rectangularSelectionStart.Column, rectangularSelectionEnd.Column);
            var lines = new List<string>();
            for (var line = firstLine; line <= lastLine; line++)
            {
                var text = ParagraphText(paragraphs[line]);
                var startColumn = Math.Min(firstColumn, text.Length);
                var length = Math.Max(0, Math.Min(lastColumn, text.Length) - startColumn);
                lines.Add(length == 0 ? "" : text.Substring(startColumn, length));
            }
            var clipboardText = TerminalClipboardText.Clean(string.Join(Environment.NewLine, lines));
            if (!string.IsNullOrEmpty(clipboardText)) try { Clipboard.SetText(clipboardText); } catch { }
        }

        private static string ParagraphText(Paragraph paragraph) =>
            new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text
                .TrimEnd('\r', '\n')
                .Replace('\u00A0', ' ');

        private bool IsScrollBarInteraction(DependencyObject source)
        {
            while (source != null && !ReferenceEquals(source, Screen))
            {
                if (source is ScrollBar || source is Thumb) return true;
                // RichTextBox input can originate from Run, Paragraph or the
                // FlowDocument itself. Those objects are content elements, not
                // Visuals, and VisualTreeHelper.GetParent would throw here.
                if (source is Visual || source is System.Windows.Media.Media3D.Visual3D)
                    source = VisualTreeHelper.GetParent(source);
                else if (source is FrameworkContentElement contentElement)
                    source = contentElement.Parent ?? LogicalTreeHelper.GetParent(contentElement);
                else
                    source = LogicalTreeHelper.GetParent(source);
            }
            return false;
        }
        private void Screen_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            PasteClipboard();
            ActivateTerminal();
            e.Handled = true;
        }
        private async void PasteClipboard()
        {
            try
            {
                if (!Clipboard.ContainsText()) return;
                var text = Clipboard.GetText();
                if (rawTerminal) { ResumeFollowingOutput(); RouteInput(text.Replace("\r\n", "\r").Replace("\n", "\r")); return; }
                if (AppSettings.Load().StripTerminalPromptsOnPaste) text = StripPromptsFromPastedText(text);
                var chunks = TerminalPasteText.CreateTransmissionChunks(text);
                if (chunks.Length == 0) return;
                lock (pasteResumeSync) pasteResumeChunks.Clear();
                await RunPasteChunksAsync(chunks, false);
            }
            catch { }
        }
        private async System.Threading.Tasks.Task RunPasteChunksAsync(string[] chunks, bool resumed)
        {
            await pasteGate.WaitAsync(pasteCancellation.Token);
            try
            {
                ResumeFollowingOutput();
                if (resumed) ShowPasteStatus($"Resuming paste: {chunks.Length} line(s) remaining.");
                for (var index = 0; index < chunks.Length && !disposed; index++)
                {
                    var submittedCommand = chunks[index].EndsWith("\r", StringComparison.Ordinal);
                    var promptTask = submittedCommand ? BeginPastePromptWait() : null;
                    RouteInput(chunks[index]);
                    if (promptTask == null) continue;

                    // Wait for output belonging to this command. This keeps unsent
                    // lines available locally instead of relying on ACLI's ConPTY
                    // paste detection, which can discard its resume buffer.
                    var output = await WaitForPastePromptAsync(promptTask, pasteCancellation.Token);
                    if (output == null)
                    {
                        RetainPasteRemainder(chunks, index + 1);
                        ShowPasteStatus($"Paste paused: no terminal prompt was detected. {RemainingPasteLineCount()} line(s) waiting; enter @resume to continue.");
                        return;
                    }
                    if (TerminalPasteText.ShouldPauseAfterOutput(output))
                    {
                        RetainPasteRemainder(chunks, index + 1);
                        ShowPasteStatus($"Paste paused after the device rejected a command. {RemainingPasteLineCount()} line(s) waiting; enter @resume to continue.");
                        return;
                    }
                }
                StateBadge.Visibility = Visibility.Collapsed;
            }
            catch (OperationCanceledException) { }
            finally { pasteGate.Release(); }
        }
        private void RetainPasteRemainder(string[] chunks, int startIndex)
        {
            lock (pasteResumeSync)
            {
                pasteResumeChunks.Clear();
                for (var index = startIndex; index < chunks.Length; index++) pasteResumeChunks.Add(chunks[index]);
            }
        }
        private int RemainingPasteLineCount()
        {
            lock (pasteResumeSync) return pasteResumeChunks.Count;
        }
        private System.Threading.Tasks.Task<string> BeginPastePromptWait()
        {
            lock (pastePromptSync)
            {
                pastePromptOutput = "";
                pastePromptLastOutputUtc = DateTime.UtcNow;
                pastePromptWaiter = new System.Threading.Tasks.TaskCompletionSource<string>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
                return pastePromptWaiter.Task;
            }
        }
        private async System.Threading.Tasks.Task<string> WaitForPastePromptAsync(System.Threading.Tasks.Task<string> promptTask, CancellationToken cancellationToken)
        {
            // Once ACLI is connected it forwards input transparently to the device.
            // Prompts in that mode are vendor-specific and cannot all be recognized
            // reliably. Treat a short quiet period as an implicit prompt instead of
            // pausing the complete clipboard paste. The quiet timer is refreshed for
            // every received chunk, so commands that still produce output are not
            // overrun by the following line.
            if (initialConnectionEstablished)
            {
                var quietPeriod = TimeSpan.FromMilliseconds(750);
                while (true)
                {
                    var quietTask = System.Threading.Tasks.Task.Delay(quietPeriod, cancellationToken);
                    var quietCompleted = await System.Threading.Tasks.Task.WhenAny(promptTask, quietTask);
                    if (quietCompleted == promptTask) return await promptTask;

                    lock (pastePromptSync)
                    {
                        if (!ReferenceEquals(pastePromptWaiter?.Task, promptTask))
                            return pastePromptOutput;
                        if (DateTime.UtcNow - pastePromptLastOutputUtc < quietPeriod)
                            continue;

                        var bufferedOutput = pastePromptOutput;
                        pastePromptWaiter = null;
                        pastePromptOutput = "";
                        return bufferedOutput;
                    }
                }
            }

            var timeoutTask = System.Threading.Tasks.Task.Delay(TimeSpan.FromMinutes(10), cancellationToken);
            var completed = await System.Threading.Tasks.Task.WhenAny(promptTask, timeoutTask);
            if (completed == promptTask) return await promptTask;
            lock (pastePromptSync)
            {
                if (ReferenceEquals(pastePromptWaiter?.Task, promptTask))
                {
                    pastePromptWaiter = null;
                    pastePromptOutput = "";
                }
            }
            return null;
        }
        private void ObservePastePrompt(string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            System.Threading.Tasks.TaskCompletionSource<string> completedWaiter = null;
            string completedOutput = null;
            lock (pastePromptSync)
            {
                if (pastePromptWaiter == null) return;
                pastePromptOutput += value;
                pastePromptLastOutputUtc = DateTime.UtcNow;
                if (pastePromptOutput.Length > 4096)
                    pastePromptOutput = pastePromptOutput.Substring(pastePromptOutput.Length - 4096);
                if (!OutputEndsWithTerminalPrompt(pastePromptOutput) && !OutputEndsWithInteractionPrompt(pastePromptOutput)) return;
                completedWaiter = pastePromptWaiter;
                completedOutput = pastePromptOutput;
                pastePromptWaiter = null;
                pastePromptOutput = "";
            }
            completedWaiter.TrySetResult(completedOutput);
        }
        internal static bool OutputEndsWithTerminalPrompt(string output)
        {
            if (string.IsNullOrWhiteSpace(output)) return false;
            var plain = TerminalEscapePattern.Replace(output, "").Replace("\b", "");
            var lines = plain.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (var index = lines.Length - 1; index >= 0; index--)
            {
                var line = lines[index].TrimEnd();
                if (line.Length == 0) continue;
                var match = PastedPromptPattern.Match(line);
                return match.Success && match.Length == line.Length;
            }
            return false;
        }
        private static bool OutputEndsWithInteractionPrompt(string output)
        {
            if (string.IsNullOrWhiteSpace(output)) return false;
            var plain = TerminalEscapePattern.Replace(output, "").Replace("\b", "").TrimEnd();
            return PastedInteractionPattern.IsMatch(plain);
        }
        private void ShowPasteStatus(string message)
        {
            if (disposed) return;
            StateText.Text = message;
            StateBadge.Visibility = Visibility.Visible;
        }
        private void ResumeFollowingOutput(bool forcePosition = false)
        {
            var needsPosition = forcePosition || !autoFollowOutput || FollowOutputButton.Visibility == Visibility.Visible;
            autoFollowOutput = true;
            FollowOutputButton.Visibility = Visibility.Collapsed;
            if (!needsPosition) return;
            ScrollToLatestOutput();
        }
        private void ScrollToLatestOutput()
        {
            // FlowDocument updates its extent asynchronously. Releasing scroll
            // tracking directly after ScrollToEnd lets the resulting delayed
            // ScrollChanged event look like a manual upward scroll and disables
            // Follow again. Keep tracking suppressed through layout, then perform
            // a final scroll against the current extent before releasing it.
            followScrollGeneration++;
            suppressScrollTracking = true;
            if (followScrollPending) return;
            followScrollPending = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                followScrollPending = false;
                if (disposed) return;
                PositionCaret();
                Screen.ScrollToEnd();
                var generation = followScrollGeneration;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (disposed || generation != followScrollGeneration) return;
                    suppressScrollTracking = false;
                }), DispatcherPriority.ContextIdle);
            }), DispatcherPriority.Loaded);
        }
        internal static string StripPromptsFromPastedText(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var parts = Regex.Split(text, "(\\r\\n|\\n|\\r)");
            for (var index = 0; index < parts.Length; index += 2) parts[index] = PastedPromptPattern.Replace(parts[index], "", 1);
            return string.Concat(parts);
        }
        private void Screen_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // Inactive TabControl content can temporarily report zero (or almost
            // zero) dimensions. Turning that into the 20x5 safety minimum sends an
            // actual SSH window-change through ACLI and makes VOSS paginate and
            // position its cursor against a geometry the user never saw.
            if (!HasUsableVisibleTerminalGeometry()) return;
            // A live window drag can produce dozens of size events. Resize ConPTY only
            // after the dimensions have settled so ACLI performs a single redraw.
            resizeTimer.Stop(); resizeTimer.Start();
        }
        private void ResizeTerminalToView()
        {
            if (!terminalStarted || !HasUsableVisibleTerminalGeometry()) return;
            var (columns, rows) = TargetTerminalGeometry();
            if (columns == lastColumns && rows == lastRows) return;
            var previousColumns = lastColumns;
            var previousRows = lastRows;
            lastColumns = columns; lastRows = rows;
            // Keep history and the current viewport in place. ACLI redraws the viewport
            // after ConPTY is resized; the buffer suppresses only duplicate archiving.
            lock (terminalGeometrySync)
            {
                // Treat the ConPTY dimension change and the local terminal-buffer
                // dimension change as one operation. Otherwise a VOSS repaint can be
                // parsed partly with the old geometry and partly with the new one,
                // which leaves blank gaps and places the prompt/caret mid-screen.
                // Resize the local VT buffer first. ConPTY can synchronously emit a
                // complete viewport repaint from ResizePseudoConsole before Resize()
                // returns. If the buffer is updated afterwards, that repaint is still
                // interpreted with the old geometry and scrolls the previous viewport
                // into history, duplicating it above the freshly painted screen.
                buffer.Resize(columns, rows);
                terminal.Resize((short)Math.Min(short.MaxValue, columns), (short)Math.Min(short.MaxValue, rows));
            }
            trafficLog.Capture("META", $"Terminal resized: {previousColumns}x{previousRows} -> {columns}x{rows}");
            vtDiagnosticLog.CaptureEvent("RESIZE", $"{previousColumns}x{previousRows} -> {columns}x{rows}; visible={IsVisible}; screen={Screen.ActualWidth:0.0}x{Screen.ActualHeight:0.0}; cursor={buffer.CursorLine + 1},{buffer.CursorColumn + 1}");
            Interlocked.Exchange(ref dirty, 1);
            RequestRender();
        }

        private bool HasUsableVisibleTerminalGeometry()
        {
            return IsLoaded
                && IsVisible
                && Screen != null
                && Screen.IsVisible
                && Screen.ActualWidth >= 160
                && Screen.ActualHeight >= 80;
        }

        private (int Columns, int Rows) TargetTerminalGeometry()
        {
            if (hpArubaPagerCompatibility)
                return (HpArubaTerminalColumns, HpArubaTerminalRows);
            return (
                Math.Max(20, (int)((Screen.ActualWidth - 20) / TerminalCharacterWidth)),
                Math.Max(5, (int)((Screen.ActualHeight - 20) / TerminalLineHeight)));
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            pasteCancellation.Cancel();
            lock (pastePromptSync)
            {
                pastePromptWaiter?.TrySetResult(null);
                pastePromptWaiter = null;
                pastePromptOutput = "";
            }
            resizeTimer.Stop();
            terminal.Dispose();
            outputQueue.Writer.TryComplete();
            CloseTrafficLog();
            pasteCancellation.Dispose();
        }
    }
}
