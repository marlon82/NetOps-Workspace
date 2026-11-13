using ACLISessionManager.Wpf.Models;
using ACLISessionManager.Wpf.Services;
using Microsoft.Win32;
using Renci.SshNet;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ACLISessionManager.Wpf
{
    public partial class CommandRunnerWindow : Window
    {
        readonly CancellationTokenSource windowLifetime = new();
        CancellationTokenSource runCancellation;
        readonly string automaticLogFolder;
        readonly string commandTemplateFolder = Path.Combine(ApplicationDataPath.Root, "Command Templates");
        readonly bool startAutomatically;
        readonly bool saveRebootMode;
        bool running;
        string displayedOutput = string.Empty;
        bool displayedOutputSearchable;
        int currentOutputMatch;
        List<int> outputMatchPositions = new();
        List<CommandRunnerVariableDefinition> templateVariables = new();
        Dictionary<string, Dictionary<string, string>> templateVariableValues = new(StringComparer.OrdinalIgnoreCase);

        public ObservableCollection<CommandRunnerDevice> Devices { get; } = new();
        public ObservableCollection<SessionSelectionTreeNode> DeviceTreeRoots { get; } = new();

        public CommandRunnerWindow(IEnumerable<SessionNode> sessions)
            : this(sessions, null, null, null, false)
        {
        }

        public CommandRunnerWindow(IEnumerable<SessionNode> sessions, string title, string subtitle, string initialCommands, bool autoStart)
        {
            InitializeComponent();
            ThemeWindowManager.Prepare(this);
            DataContext = this;
            startAutomatically = autoStart;
            saveRebootMode = string.Equals(title?.Trim(), "Save & Reboot", StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(title))
            {
                Title = title;
                HeaderTitleText.Text = title;
            }
            if (saveRebootMode)
                Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Resources/save-reboot.ico", UriKind.Absolute));
            WindowPlacementStore.Attach(
                this,
                saveRebootMode ? "NetOps.Workspace.SaveReboot" : "NetOps.Workspace.CommandRunner");
            if (!string.IsNullOrWhiteSpace(subtitle)) HeaderSubtitleText.Text = subtitle;
            if (!string.IsNullOrWhiteSpace(initialCommands)) CommandsBox.Text = initialCommands;
            automaticLogFolder = Path.Combine(AppSettings.Load().TerminalLogDirectory, "Command Runner", DateTime.Now.ToString("yyyy"), DateTime.Now.ToString("MM"), DateTime.Now.ToString("dd"));
            var suppliedSessions = (sessions ?? Array.Empty<SessionNode>()).Where(node => node != null).ToList();
            foreach (var session in suppliedSessions
                         .Where(node => node != null && !node.IsFolder && (node.Protocol == 0 || node.Protocol == 1) && !string.IsNullOrWhiteSpace(node.Host))
                         .GroupBy(node => string.IsNullOrWhiteSpace(node.FilePath) ? node.Host + ":" + node.Port : node.FilePath, StringComparer.OrdinalIgnoreCase)
                         .Select(group => group.First()))
            {
                var device = new CommandRunnerDevice(session);
                device.Changed += (_, __) => Dispatcher.BeginInvoke(new Action(UpdateOverallStatus));
                Devices.Add(device);
            }
            var scopes = suppliedSessions.Where(node => node.IsFolder).ToList();
            foreach (var root in SessionSelectionTreeBuilder.Build(Devices, scopes, scopes.Count > 0, "Selected devices"))
                DeviceTreeRoots.Add(root);
            UpdateDeviceCount();
            UpdateRunControls();
            SourceInitialized += (_, __) => TaskbarWindowIdentity.Set(
                this,
                saveRebootMode ? "NetOps.Workspace.SaveReboot" : "NetOps.Workspace.CommandRunner");
            Loaded += (_, __) =>
            {
                ThemeWindowManager.Apply(this);
                if (startAutomatically) Dispatcher.BeginInvoke(new Action(() => Start_Click(StartButton, new RoutedEventArgs())));
            };
            Closed += (_, __) => { windowLifetime.Cancel(); runCancellation?.Cancel(); };
        }

        async void Start_Click(object sender, RoutedEventArgs e)
        {
            if (running) return;
            var rawCommands = CommandsBox.Text;
            if (string.IsNullOrWhiteSpace(rawCommands))
            {
                ModernMessageWindow.ShowMessage(this, "Command Runner", "Enter at least one command.", ModernMessageKind.Warning);
                return;
            }
            var targets = Devices.Where(device => device.IsSelected).ToList();
            if (targets.Count == 0)
            {
                ModernMessageWindow.ShowMessage(this, "Command Runner", "Select at least one SSH or Telnet session.", ModernMessageKind.Warning);
                return;
            }
            var useVariables = UseVariablesBox.IsChecked == true;
            var commandsByDevice = new Dictionary<CommandRunnerDevice, string[]>();
            var missingMessages = new List<string>();
            foreach (var device in targets)
            {
                var resolved = CommandVariableResolver.Resolve(rawCommands, device, templateVariables, templateVariableValues, useVariables, out var missing);
                commandsByDevice[device] = resolved;
                if (missing.Count > 0)
                    missingMessages.Add(device.Name + ": " + string.Join(", ", missing.Distinct(StringComparer.OrdinalIgnoreCase)));
            }
            if (missingMessages.Count > 0)
            {
                ModernMessageWindow.ShowMessage(this, "Missing template variables",
                    "Required variable values are missing. Open Variables… and complete the values before starting.\n\n" +
                    string.Join(Environment.NewLine, missingMessages.Take(12)) +
                    (missingMessages.Count > 12 ? Environment.NewLine + $"…and {missingMessages.Count - 12} more device(s)." : string.Empty),
                    ModernMessageKind.Warning);
                return;
            }
            if (commandsByDevice.Values.Any(commands => commands.Length == 0))
            {
                ModernMessageWindow.ShowMessage(this, "Command Runner", "The resolved template does not contain any commands.", ModernMessageKind.Warning);
                return;
            }

            if (PingMonitorBox.IsChecked == true)
                PingMonitorWindow.ShowTargets(this, targets.Select(device => device.Session));

            running = true;
            runCancellation = CancellationTokenSource.CreateLinkedTokenSource(windowLifetime.Token);
            var runSequentially = SequentialBox.IsChecked == true;
            var stopOnError = StopOnErrorBox.IsChecked == true;
            var saveSeparateLogs = SeparateLogsBox.IsChecked == true;
            var autoAnswerYesNo = AutoAnswerBox.IsChecked == true;
            var yesNoAnswer = string.Equals((AutoAnswerChoice.SelectedItem as ComboBoxItem)?.Tag?.ToString(), "n", StringComparison.OrdinalIgnoreCase) ? "n" : "y";
            foreach (var device in Devices)
                if (device.IsSelected) device.Reset(commandsByDevice[device].Length);
                else device.Exclude();
            UpdateRunControls();
            UpdateOverallStatus();
            var token = runCancellation.Token;
            try
            {
                if (runSequentially)
                {
                    foreach (var device in targets)
                    {
                        token.ThrowIfCancellationRequested();
                        await RunDeviceAsync(device, commandsByDevice[device], stopOnError, saveSeparateLogs, autoAnswerYesNo, yesNoAnswer, token);
                    }
                }
                else
                    await Task.WhenAll(targets.Select(device => RunDeviceAsync(device, commandsByDevice[device], stopOnError, saveSeparateLogs, autoAnswerYesNo, yesNoAnswer, token)));
            }
            catch (OperationCanceledException) { }
            finally
            {
                foreach (var device in Devices.Where(item => item.State is "Queued" or "Running")) device.SetStopped();
                running = false;
                runCancellation.Dispose();
                runCancellation = null;
                UpdateRunControls();
                UpdateOverallStatus();
            }
        }

        async Task RunDeviceAsync(CommandRunnerDevice device, string[] commands, bool stopOnError, bool saveSeparateLog,
            bool autoAnswerYesNo, string yesNoAnswer, CancellationToken token)
        {
            device.Begin();
            UpdateOverallStatus();
            try
            {
                await Task.Run(() => ExecuteDevice(device, commands, stopOnError, autoAnswerYesNo, yesNoAnswer, token), token);
                if (device.State == "Running") device.Complete();
            }
            catch (OperationCanceledException)
            {
                device.SetStopped();
                device.Append("[STOP] Execution stopped by the user." + Environment.NewLine);
            }
            catch (Exception ex)
            {
                device.Fail(ex.Message);
                device.Append("[ERROR] " + ex.Message + Environment.NewLine);
            }
            finally
            {
                if (saveSeparateLog) SaveAutomaticLog(device);
                Dispatcher.Invoke(UpdateOverallStatus);
            }
        }

        void ExecuteDevice(CommandRunnerDevice device, string[] commands, bool stopOnError,
            bool autoAnswerYesNo, string yesNoAnswer, CancellationToken token)
        {
            var credentials = SessionCredentialResolver.Resolve(device.Session);
            if (credentials == null || (device.Session.Protocol == 1 && string.IsNullOrWhiteSpace(credentials.User)))
                throw new InvalidOperationException("No usable credentials were found for this session.");
            var targetPort = device.Session.Port is >= 1 and <= 65535 ? device.Session.Port : device.Session.Protocol == 0 ? 23 : 22;
            device.Append($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] Connecting to {device.Host}:{targetPort} ({credentials.SourceName})...{Environment.NewLine}");
            var endpoint = RelayTcpBridge.ResolveAsync(device.Host, targetPort, device.Session.FilePath, token).GetAwaiter().GetResult();
            if (device.Session.Protocol == 0)
            {
                ExecuteTelnetDevice(device, commands, stopOnError, credentials.User, credentials.Password ?? string.Empty,
                    endpoint.Host, endpoint.Port, autoAnswerYesNo, yesNoAnswer, token);
                return;
            }
            var connection = new PasswordConnectionInfo(endpoint.Host, endpoint.Port, credentials.User, credentials.Password ?? string.Empty) { Timeout = TimeSpan.FromSeconds(25) };
            using var ssh = new SshClient(connection);
            using var abort = token.Register(() => { try { ssh.Dispose(); } catch { } });
            ssh.Connect();
            device.Append($"[CONNECTED] {(endpoint.Host == device.Host ? "Direct" : "Relay")} SSH connection established.{Environment.NewLine}");
            using var shell = ssh.CreateShellStream("netops-command-runner", 160, 50, 1800, 1000, 65536);
            ReadUntilQuiet(shell, TimeSpan.FromSeconds(4), token, credentials.Password, out _);

            for (var index = 0; index < commands.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                var command = commands[index];
                device.SetCommand(index + 1, commands.Length, command);
                device.Append($"{Environment.NewLine}[SEND] {MaskSensitive(command, credentials.Password)}{Environment.NewLine}");
                shell.WriteLine(command);
                shell.Flush();
                var output = ReadUntilQuiet(shell, TimeSpan.FromMinutes(5), token, credentials.Password, out var timedOut,
                    autoAnswerYesNo, yesNoAnswer,
                    answer => device.Append($"[AUTO RESPONSE] Confirmation prompt answered with {(answer == "y" ? "Yes" : "No")} ({answer}).{Environment.NewLine}"));
                if (!string.IsNullOrEmpty(output)) device.Append(output + (output.EndsWith("\n", StringComparison.Ordinal) ? string.Empty : Environment.NewLine));
                if (timedOut) throw new TimeoutException($"Command {index + 1} did not finish within five minutes.");
                if (stopOnError && ContainsCliError(output))
                    throw new InvalidOperationException($"Device output reported an error after command {index + 1}: {command}");
            }
            try { ssh.Disconnect(); } catch { }
        }

        void ExecuteTelnetDevice(CommandRunnerDevice device, string[] commands, bool stopOnError, string user, string password,
            string host, int port, bool autoAnswerYesNo, string yesNoAnswer, CancellationToken token)
        {
            using var client = new TcpClient();
            client.ConnectAsync(host, port, token).AsTask().Wait(token);
            using var stream = client.GetStream();
            stream.ReadTimeout = 250;
            stream.WriteTimeout = 5000;
            device.Append($"[CONNECTED] {(host == device.Host ? "Direct" : "Relay")} Telnet connection established.{Environment.NewLine}");

            var greeting = ReadTelnetUntilQuiet(stream, TimeSpan.FromSeconds(5), token, password, out _);
            if (!string.IsNullOrEmpty(greeting)) device.Append(greeting + (greeting.EndsWith(Environment.NewLine, StringComparison.Ordinal) ? string.Empty : Environment.NewLine));
            var loginPrompt = greeting;
            if (Regex.IsMatch(loginPrompt, @"(?i)(login|user\s*name|username)\s*[:>]\s*$"))
            {
                WriteTelnetLine(stream, user);
                loginPrompt = ReadTelnetUntilQuiet(stream, TimeSpan.FromSeconds(4), token, password, out _);
                if (!string.IsNullOrEmpty(loginPrompt)) device.Append(loginPrompt + (loginPrompt.EndsWith(Environment.NewLine, StringComparison.Ordinal) ? string.Empty : Environment.NewLine));
            }
            if (Regex.IsMatch(loginPrompt, @"(?i)password\s*[:>]\s*$"))
            {
                WriteTelnetLine(stream, password);
                var loginResult = ReadTelnetUntilQuiet(stream, TimeSpan.FromSeconds(5), token, password, out _);
                if (!string.IsNullOrEmpty(loginResult)) device.Append(loginResult + (loginResult.EndsWith(Environment.NewLine, StringComparison.Ordinal) ? string.Empty : Environment.NewLine));
            }

            for (var index = 0; index < commands.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                var command = commands[index];
                device.SetCommand(index + 1, commands.Length, command);
                device.Append($"{Environment.NewLine}[SEND] {MaskSensitive(command, password)}{Environment.NewLine}");
                WriteTelnetLine(stream, command);
                var output = ReadTelnetUntilQuiet(stream, TimeSpan.FromMinutes(5), token, password, out var timedOut,
                    autoAnswerYesNo, yesNoAnswer,
                    answer => device.Append($"[AUTO RESPONSE] Confirmation prompt answered with {(answer == "y" ? "Yes" : "No")} ({answer}).{Environment.NewLine}"));
                if (!string.IsNullOrEmpty(output)) device.Append(output + (output.EndsWith(Environment.NewLine, StringComparison.Ordinal) ? string.Empty : Environment.NewLine));
                if (timedOut) throw new TimeoutException($"Command {index + 1} did not finish within five minutes.");
                if (stopOnError && ContainsCliError(output))
                    throw new InvalidOperationException($"Device output reported an error after command {index + 1}: {command}");
            }
        }

        static void WriteTelnetLine(NetworkStream stream, string value)
        {
            var bytes = Encoding.UTF8.GetBytes((value ?? string.Empty) + "\r\n");
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }

        static string ReadTelnetUntilQuiet(NetworkStream stream, TimeSpan maximum, CancellationToken token, string password,
            out bool timedOut, bool autoAnswerYesNo = false, string yesNoAnswer = "y", Action<string> onAutoAnswer = null)
        {
            var result = new StringBuilder();
            var buffer = new byte[8192];
            var watch = Stopwatch.StartNew();
            var lastData = Stopwatch.StartNew();
            var receivedAny = false;
            var confirmationAnswered = false;
            while (watch.Elapsed < maximum)
            {
                token.ThrowIfCancellationRequested();
                if (stream.DataAvailable)
                {
                    var count = stream.Read(buffer, 0, buffer.Length);
                    if (count <= 0) break;
                    result.Append(DecodeTelnet(buffer, count, stream));
                    receivedAny = true;
                    lastData.Restart();
                    if (IsPagingPrompt(result))
                    {
                        var space = new byte[] { 32 };
                        stream.Write(space, 0, 1);
                        stream.Flush();
                        lastData.Restart();
                    }
                    else if (autoAnswerYesNo && IsYesNoPrompt(result))
                    {
                        if (!confirmationAnswered)
                        {
                            var answer = string.Equals(yesNoAnswer, "n", StringComparison.OrdinalIgnoreCase) ? "n" : "y";
                            WriteTelnetLine(stream, answer);
                            onAutoAnswer?.Invoke(answer);
                            lastData.Restart();
                            confirmationAnswered = true;
                        }
                    }
                    else confirmationAnswered = false;
                }
                else
                {
                    if (receivedAny && lastData.Elapsed >= TimeSpan.FromMilliseconds(900)) break;
                    Thread.Sleep(45);
                }
            }
            timedOut = watch.Elapsed >= maximum;
            return NormalizeTerminalText(MaskSensitive(result.ToString(), password));
        }

        static string DecodeTelnet(byte[] buffer, int count, NetworkStream stream)
        {
            var text = new List<byte>(count);
            for (var i = 0; i < count; i++)
            {
                if (buffer[i] != 255) { text.Add(buffer[i]); continue; }
                if (++i >= count) break;
                var command = buffer[i];
                if (command == 255) { text.Add(255); continue; }
                if (command is 251 or 252 or 253 or 254)
                {
                    if (++i >= count) break;
                    var option = buffer[i];
                    var response = new byte[] { 255, command is 251 or 252 ? (byte)254 : (byte)252, option };
                    stream.Write(response, 0, response.Length);
                    continue;
                }
                if (command == 250)
                    while (i + 1 < count && !(buffer[i] == 255 && buffer[i + 1] == 240)) i++;
            }
            return Encoding.UTF8.GetString(text.ToArray());
        }

        static string ReadUntilQuiet(ShellStream shell, TimeSpan maximum, CancellationToken token, string password,
            out bool timedOut, bool autoAnswerYesNo = false, string yesNoAnswer = "y", Action<string> onAutoAnswer = null)
        {
            var result = new StringBuilder();
            var watch = Stopwatch.StartNew();
            var lastData = Stopwatch.StartNew();
            var receivedAny = false;
            var confirmationAnswered = false;
            while (watch.Elapsed < maximum)
            {
                token.ThrowIfCancellationRequested();
                if (shell.DataAvailable)
                {
                    var chunk = shell.Read();
                    if (!string.IsNullOrEmpty(chunk))
                    {
                        result.Append(MaskSensitive(chunk, password));
                        receivedAny = true;
                        lastData.Restart();
                        if (IsPagingPrompt(result))
                        {
                            shell.Write(" "); shell.Flush();
                            lastData.Restart();
                        }
                        else if (autoAnswerYesNo && IsYesNoPrompt(result))
                        {
                            if (!confirmationAnswered)
                            {
                                var answer = string.Equals(yesNoAnswer, "n", StringComparison.OrdinalIgnoreCase) ? "n" : "y";
                                shell.WriteLine(answer);
                                shell.Flush();
                                onAutoAnswer?.Invoke(answer);
                                lastData.Restart();
                                confirmationAnswered = true;
                            }
                        }
                        else confirmationAnswered = false;
                    }
                }
                else
                {
                    if (receivedAny && lastData.Elapsed >= TimeSpan.FromMilliseconds(900)) break;
                    Thread.Sleep(45);
                }
            }
            timedOut = watch.Elapsed >= maximum;
            return NormalizeTerminalText(result.ToString());
        }

        static bool IsPagingPrompt(StringBuilder text)
        {
            if (text == null || text.Length == 0) return false;

            // Pager prompts frequently arrive with cursor-positioning sequences,
            // backspaces or a bell at the end. Inspect a cleaned tail so the
            // Command Runner can continue every page without waiting for input.
            var tail = text.Length <= 512 ? text.ToString() : text.ToString(text.Length - 512, 512);
            tail = Regex.Replace(tail, @"\x1B\[[0-?]*[ -/]*[@-~]", string.Empty);
            tail = Regex.Replace(tail, @"[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]", string.Empty)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .TrimEnd();

            return Regex.IsMatch(tail,
                @"(?ix)(?:" +
                @"--\s*more\s*--(?:\s*,[^\r\n]*)?" +
                @"|--\s*more\s*\([^\r\n]*(?:q\s*=\s*quit|space\s*/\s*return\s*=\s*continue)[^\r\n]*\)--" +
                @"|next\s+page\s*:\s*space[^\r\n]*" +
                @"|press\s+(?:any\s+key|space(?:\s+key)?)\s+to\s+continue[^\r\n]*" +
                @")$",
                RegexOptions.CultureInvariant);
        }

        internal static bool IsYesNoPrompt(StringBuilder text)
        {
            if (text == null || text.Length == 0) return false;
            var tail = text.Length <= 512 ? text.ToString() : text.ToString(text.Length - 512, 512);
            tail = Regex.Replace(tail, @"\x1B\[[0-?]*[ -/]*[@-~]", string.Empty);
            tail = Regex.Replace(tail, @"[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]", string.Empty)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .TrimEnd();
            return Regex.IsMatch(tail,
                @"(?ix)(?:\(\s*y(?:es)?\s*/\s*n(?:o)?\s*\)|\[\s*y(?:es)?\s*/\s*n(?:o)?\s*\])\s*(?:[:?]\s*)?$",
                RegexOptions.CultureInvariant);
        }

        static string NormalizeTerminalText(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            value = Regex.Replace(value, @"\x1B\[[0-?]*[ -/]*[@-~]", string.Empty);
            value = value.Replace("\r\n", "\n").Replace('\r', '\n');
            value = Regex.Replace(value,
                @"(?im)^.*?(--\s*more\s*--.*|--\s*more\s*\(.*(?:q\s*=\s*quit|space\s*/\s*return\s*=\s*continue).*$|next\s+page\s*:\s*space.*$|press\s+(?:any\s+key|space(?:\s+key)?)\s+to\s+continue.*$)",
                string.Empty);
            return value.Replace("\n", Environment.NewLine);
        }

        static bool ContainsCliError(string output) => !string.IsNullOrWhiteSpace(output) && Regex.IsMatch(output,
            @"(?im)(^|\r?\n)\s*(ERROR\s*:|%\s*(Invalid|Error)|Invalid input|Command failed|Failure\s*:)", RegexOptions.CultureInvariant);

        static string MaskSensitive(string value, string password) => string.IsNullOrEmpty(value) || string.IsNullOrEmpty(password)
            ? value ?? string.Empty
            : value.Replace(password, "<hidden>", StringComparison.Ordinal);

        void Stop_Click(object sender, RoutedEventArgs e)
        {
            if (!running) return;
            StopButton.IsEnabled = false;
            OverallStatusText.Text = "Stopping running commands...";
            runCancellation?.Cancel();
        }

        void CommandsBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateRunControls();

        void AutoAnswerBox_Changed(object sender, RoutedEventArgs e)
        {
            if (AutoAnswerChoice != null) AutoAnswerChoice.IsEnabled = !running && AutoAnswerBox.IsChecked == true;
        }

        void UseVariablesBox_Changed(object sender, RoutedEventArgs e)
        {
            if (VariablesButton != null) VariablesButton.IsEnabled = !running && UseVariablesBox.IsChecked == true;
        }

        void Variables_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new CommandVariableEditorWindow(CommandsBox.Text, Devices.ToList(), templateVariables, templateVariableValues) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            templateVariables = dialog.ResultDefinitions ?? new List<CommandRunnerVariableDefinition>();
            templateVariableValues = dialog.ResultValues ?? new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            OverallStatusText.Text = $"{templateVariables.Count} template variable(s) configured.";
        }

        void LoadTemplate_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(commandTemplateFolder);
                var dialog = new OpenFileDialog
                {
                    Title = "Load configuration template",
                    Filter = "NetOps command templates (*.netopscmd)|*.netopscmd|Legacy command templates (*.txt;*.cfg;*.conf)|*.txt;*.cfg;*.conf|All files (*.*)|*.*",
                    InitialDirectory = commandTemplateFolder,
                    CheckFileExists = true,
                    Multiselect = false
                };
                if (dialog.ShowDialog(this) != true) return;
                var fileContent = File.ReadAllText(dialog.FileName);
                CommandRunnerTemplateDocument document = null;
                if (string.Equals(Path.GetExtension(dialog.FileName), ".netopscmd", StringComparison.OrdinalIgnoreCase)
                    || fileContent.TrimStart().StartsWith("{", StringComparison.Ordinal))
                {
                    document = JsonSerializer.Deserialize<CommandRunnerTemplateDocument>(fileContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (document == null || document.Version != 1 || document.Commands == null)
                        throw new InvalidDataException("This NetOps command template is invalid or uses an unsupported version.");
                }
                var template = document?.Commands ?? fileContent;
                if (!string.IsNullOrWhiteSpace(CommandsBox.Text)
                    && !string.Equals(CommandsBox.Text, template, StringComparison.Ordinal)
                    && !ModernMessageWindow.Confirm(this, "Replace commands?",
                        "Loading this template replaces the current command sequence.", "Load template", ModernMessageKind.Question))
                    return;
                CommandsBox.Text = template;
                templateVariables = document?.Variables?.Where(item => item != null).Select(item => item.Clone()).ToList()
                    ?? new List<CommandRunnerVariableDefinition>();
                templateVariableValues = CloneVariableValues(document?.DeviceValues);
                if (document != null) UseVariablesBox.IsChecked = document.UseVariables;
                CommandsBox.CaretIndex = CommandsBox.Text.Length;
                CommandsBox.Focus();
                OverallStatusText.Text = "Template loaded: " + Path.GetFileName(dialog.FileName);
            }
            catch (Exception ex)
            {
                ModernMessageWindow.ShowMessage(this, "Load configuration template", ex.Message, ModernMessageKind.Error);
            }
        }

        void SaveTemplate_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(CommandsBox.Text))
            {
                ModernMessageWindow.ShowMessage(this, "Save configuration template", "Enter at least one command before saving a template.", ModernMessageKind.Warning);
                return;
            }
            try
            {
                Directory.CreateDirectory(commandTemplateFolder);
                var dialog = new SaveFileDialog
                {
                    Title = "Save configuration template",
                    Filter = "NetOps command templates (*.netopscmd)|*.netopscmd|Plain command files (*.txt;*.cfg;*.conf)|*.txt;*.cfg;*.conf|All files (*.*)|*.*",
                    DefaultExt = ".netopscmd",
                    AddExtension = true,
                    InitialDirectory = commandTemplateFolder,
                    FileName = "CommandTemplate_" + DateTime.Now.ToString("yyyyMMdd") + ".netopscmd"
                };
                if (dialog.ShowDialog(this) != true) return;
                if (string.Equals(Path.GetExtension(dialog.FileName), ".netopscmd", StringComparison.OrdinalIgnoreCase))
                {
                    var document = new CommandRunnerTemplateDocument
                    {
                        Name = Path.GetFileNameWithoutExtension(dialog.FileName),
                        Commands = CommandsBox.Text,
                        UseVariables = UseVariablesBox.IsChecked == true,
                        Variables = templateVariables.Select(item => item.Clone()).ToList(),
                        DeviceValues = CloneVariableValues(templateVariableValues)
                    };
                    File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
                }
                else
                {
                    if (templateVariables.Count > 0 && !ModernMessageWindow.Confirm(this, "Save commands only?",
                        "Plain command files cannot store variable definitions or per-device values. Save only the command text?",
                        "Save commands only", ModernMessageKind.Warning)) return;
                    File.WriteAllText(dialog.FileName, CommandsBox.Text, new UTF8Encoding(false));
                }
                OverallStatusText.Text = "Template saved: " + Path.GetFileName(dialog.FileName);
            }
            catch (Exception ex)
            {
                ModernMessageWindow.ShowMessage(this, "Save configuration template", ex.Message, ModernMessageKind.Error);
            }
        }

        void UpdateRunControls()
        {
            StartButton.IsEnabled = !running && Devices.Any(device => device.IsSelected) && !string.IsNullOrWhiteSpace(CommandsBox.Text);
            StopButton.IsEnabled = running;
            CommandsBox.IsEnabled = !running;
            SequentialBox.IsEnabled = !running;
            StopOnErrorBox.IsEnabled = !running;
            SeparateLogsBox.IsEnabled = !running;
            PingMonitorBox.IsEnabled = !running;
            AutoAnswerBox.IsEnabled = !running;
            AutoAnswerChoice.IsEnabled = !running && AutoAnswerBox.IsChecked == true;
            UseVariablesBox.IsEnabled = !running;
            VariablesButton.IsEnabled = !running && UseVariablesBox.IsChecked == true;
            DevicesList.IsEnabled = !running;
            LoadTemplateButton.IsEnabled = !running;
            SaveTemplateButton.IsEnabled = !running && !string.IsNullOrWhiteSpace(CommandsBox.Text);
        }

        static Dictionary<string, Dictionary<string, string>> CloneVariableValues(IReadOnlyDictionary<string, Dictionary<string, string>> source)
        {
            var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            if (source == null) return result;
            foreach (var pair in source)
                result[pair.Key] = pair.Value == null
                    ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(pair.Value, StringComparer.OrdinalIgnoreCase);
            return result;
        }

        void UpdateOverallStatus()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(UpdateOverallStatus); return; }
            var targets = Devices.Where(device => device.IsSelected).ToList();
            var completed = targets.Count(device => device.State == "Completed");
            var failed = targets.Count(device => device.State == "Failed");
            var stopped = targets.Count(device => device.State == "Stopped");
            var active = targets.Count(device => device.State == "Running");
            var done = completed + failed + stopped;
            OverallProgress.Value = targets.Count == 0 ? 0 : done * 100d / targets.Count;
            OverallStatusText.Text = running
                ? $"{active} running · {completed} completed · {failed} failed · {targets.Count - done - active} queued"
                : $"{completed} completed · {failed} failed" + (stopped > 0 ? $" · {stopped} stopped" : string.Empty);
            RefreshSelectedDevice();
        }

        void DevicesList_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e) => RefreshSelectedDevice();

        void DeviceCheck_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not SessionSelectionTreeNode node) return;
            node.SetSelected(node.IsChecked != true);
            UpdateDeviceCount();
            UpdateRunControls();
            UpdateOverallStatus();
        }

        void UpdateDeviceCount() => DeviceCountText.Text = $"{Devices.Count(device => device.IsSelected)} / {Devices.Count}";

        void RefreshSelectedDevice()
        {
            var selectedNode = DevicesList.SelectedItem as SessionSelectionTreeNode;
            if (selectedNode?.IsFolder == true)
            {
                var groupDevices = EnumerateTreeDevices(selectedNode).ToList();
                SelectedDeviceName.Text = selectedNode.Name;
                SelectedDeviceHost.Text = $"Combined output · {groupDevices.Count} device(s)";
                var finished = groupDevices.Count(item => item.State is "Completed" or "Failed" or "Stopped" or "Excluded");
                SelectedDeviceStatus.Text = groupDevices.Count == 0 ? "Empty" : $"{finished} / {groupDevices.Count} finished";
                SelectedProgress.Value = groupDevices.Count == 0 ? 0 : groupDevices.Average(item => item.Progress);
                OutputSearchPanel.Visibility = Visibility.Visible;
                SetDisplayedOutput(BuildCombinedOutput(groupDevices), true);
                return;
            }

            if (selectedNode?.Item is not CommandRunnerDevice device)
            {
                SelectedDeviceName.Text = "Select a device";
                SelectedDeviceHost.Text = string.Empty;
                SelectedDeviceStatus.Text = "Queued";
                SelectedProgress.Value = 0;
                OutputSearchPanel.Visibility = Visibility.Collapsed;
                SetDisplayedOutput(string.Empty, false);
                return;
            }

            SelectedDeviceName.Text = device.Name;
            SelectedDeviceHost.Text = device.Host + ":" + (device.Session.Port > 0 ? device.Session.Port : 22);
            SelectedDeviceStatus.Text = device.StateText;
            SelectedProgress.Value = device.Progress;
            OutputSearchPanel.Visibility = Visibility.Collapsed;
            SetDisplayedOutput(device.Log, false);
        }

        static IEnumerable<CommandRunnerDevice> EnumerateTreeDevices(SessionSelectionTreeNode node)
        {
            if (node?.Item is CommandRunnerDevice device) yield return device;
            if (node == null) yield break;
            foreach (var child in node.Children)
                foreach (var nested in EnumerateTreeDevices(child))
                    yield return nested;
        }

        static string BuildCombinedOutput(IReadOnlyList<CommandRunnerDevice> devices)
        {
            if (devices == null || devices.Count == 0) return "No devices are available in this group.";
            var output = new StringBuilder();
            foreach (var device in devices)
            {
                if (output.Length > 0) output.AppendLine().AppendLine();
                output.AppendLine(new string('=', 92));
                output.Append("DEVICE: ").Append(device.Name).Append("  |  ").Append(device.Host);
                if (device.Session.Port > 0) output.Append(':').Append(device.Session.Port);
                output.Append("  |  STATUS: ").AppendLine(device.StateText);
                output.AppendLine(new string('=', 92));
                output.Append(string.IsNullOrWhiteSpace(device.Log) ? "[No output available]" : device.Log.TrimEnd());
            }
            return output.ToString();
        }

        void SetDisplayedOutput(string text, bool searchable)
        {
            text ??= string.Empty;
            var follow = OutputBox.VerticalOffset >= Math.Max(0, OutputBox.ExtentHeight - OutputBox.ViewportHeight - 4);
            var changed = !string.Equals(displayedOutput, text, StringComparison.Ordinal)
                || displayedOutputSearchable != searchable;
            displayedOutput = text;
            displayedOutputSearchable = searchable;
            if (changed)
                RenderDisplayedOutput(searchable && !string.IsNullOrWhiteSpace(OutputSearchBox.Text));
            if (follow && string.IsNullOrWhiteSpace(OutputSearchBox.Text)) OutputBox.ScrollToEnd();
        }

        void RenderDisplayedOutput(bool highlightSearch)
        {
            var document = new FlowDocument
            {
                PagePadding = new Thickness(0),
                PageWidth = Math.Max(Math.Max(800, OutputBox.ActualWidth - 30),
                    (displayedOutput.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None).DefaultIfEmpty(string.Empty).Max(line => line.Length) * 7.7) + 30),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12.5,
                Foreground = (Brush)FindResource("TextBrush")
            };
            var paragraph = new Paragraph { Margin = new Thickness(0) };
            document.Blocks.Add(paragraph);
            outputMatchPositions = new List<int>();
            Run currentRun = null;
            var query = highlightSearch ? OutputSearchBox.Text : string.Empty;
            if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(displayedOutput))
            {
                paragraph.Inlines.Add(new Run(displayedOutput));
                currentOutputMatch = 0;
                OutputSearchCountText.Text = string.IsNullOrWhiteSpace(OutputSearchBox.Text) ? "0 matches" : "0 matches";
                OutputBox.Document = document;
                return;
            }

            for (var position = 0; position <= displayedOutput.Length - query.Length;)
            {
                var found = displayedOutput.IndexOf(query, position, StringComparison.CurrentCultureIgnoreCase);
                if (found < 0) break;
                outputMatchPositions.Add(found);
                position = found + Math.Max(1, query.Length);
            }
            if (outputMatchPositions.Count == 0)
            {
                paragraph.Inlines.Add(new Run(displayedOutput));
                currentOutputMatch = 0;
                OutputSearchCountText.Text = "0 matches";
                OutputBox.Document = document;
                return;
            }

            currentOutputMatch = Math.Max(0, Math.Min(currentOutputMatch, outputMatchPositions.Count - 1));
            var cursor = 0;
            for (var index = 0; index < outputMatchPositions.Count; index++)
            {
                var match = outputMatchPositions[index];
                if (match > cursor) paragraph.Inlines.Add(new Run(displayedOutput.Substring(cursor, match - cursor)));
                var run = new Run(displayedOutput.Substring(match, query.Length))
                {
                    Background = index == currentOutputMatch
                        ? (Brush)FindResource("AccentBrush")
                        : (Brush)FindResource("SelectionBrush"),
                    Foreground = index == currentOutputMatch ? Brushes.White : (Brush)FindResource("TextBrush"),
                    FontWeight = FontWeights.SemiBold
                };
                paragraph.Inlines.Add(run);
                if (index == currentOutputMatch) currentRun = run;
                cursor = match + query.Length;
            }
            if (cursor < displayedOutput.Length) paragraph.Inlines.Add(new Run(displayedOutput.Substring(cursor)));
            OutputSearchCountText.Text = $"{currentOutputMatch + 1} / {outputMatchPositions.Count}";
            OutputBox.Document = document;
            currentRun?.BringIntoView();
        }

        void OutputSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            currentOutputMatch = 0;
            RenderDisplayedOutput(!string.IsNullOrWhiteSpace(OutputSearchBox.Text));
        }

        void OutputSearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            MoveOutputMatch(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
            e.Handled = true;
        }

        void PreviousOutputMatch_Click(object sender, RoutedEventArgs e) => MoveOutputMatch(-1);
        void NextOutputMatch_Click(object sender, RoutedEventArgs e) => MoveOutputMatch(1);

        void MoveOutputMatch(int delta)
        {
            if (outputMatchPositions.Count == 0) return;
            currentOutputMatch = (currentOutputMatch + delta + outputMatchPositions.Count) % outputMatchPositions.Count;
            RenderDisplayedOutput(true);
        }

        void SaveCombinedOutput_Click(object sender, RoutedEventArgs e) => SaveCurrentOutput(true);

        void SaveCurrentOutput(bool combined)
        {
            var selectedNode = DevicesList.SelectedItem as SessionSelectionTreeNode;
            if (string.IsNullOrWhiteSpace(displayedOutput)) return;
            var baseName = combined && selectedNode != null ? selectedNode.Name : (selectedNode?.Item as CommandRunnerDevice)?.Name;
            var dialog = new SaveFileDialog
            {
                Title = combined ? "Save combined command output" : "Save command log",
                Filter = "Log files (*.log)|*.log|Text files (*.txt)|*.txt|All files (*.*)|*.*",
                DefaultExt = ".log",
                AddExtension = true,
                FileName = SafeFileName(baseName) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".log"
            };
            if (dialog.ShowDialog(this) == true)
                File.WriteAllText(dialog.FileName, displayedOutput, new UTF8Encoding(false));
        }

        void SaveAutomaticLog(CommandRunnerDevice device)
        {
            try
            {
                Directory.CreateDirectory(automaticLogFolder);
                var path = Path.Combine(automaticLogFolder, SafeFileName(device.Name) + "_" + SafeFileName(device.Host) + "_" + DateTime.Now.ToString("HH-mm-ss") + ".log");
                File.WriteAllText(path, device.Log, new UTF8Encoding(false));
                device.LogPath = path;
            }
            catch (Exception ex) { device.Append("[LOG ERROR] " + ex.Message + Environment.NewLine); }
        }

        void SaveSelectedLog_Click(object sender, RoutedEventArgs e)
        {
            var selectedNode = DevicesList.SelectedItem as SessionSelectionTreeNode;
            if (selectedNode?.IsFolder == true) { SaveCurrentOutput(true); return; }
            if (selectedNode?.Item is not CommandRunnerDevice device) return;
            var dialog = new SaveFileDialog { Title = "Save command log", Filter = "Log files (*.log)|*.log|Text files (*.txt)|*.txt|All files (*.*)|*.*", FileName = SafeFileName(device.Name) + "_" + SafeFileName(device.Host) + ".log" };
            if (dialog.ShowDialog(this) == true) File.WriteAllText(dialog.FileName, device.Log, new UTF8Encoding(false));
        }

        void SaveAllLogs_Click(object sender, RoutedEventArgs e)
        {
            using var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = "Select the folder for device command logs", UseDescriptionForTitle = true, InitialDirectory = Directory.Exists(automaticLogFolder) ? automaticLogFolder : AppSettings.Load().TerminalLogDirectory };
            if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            foreach (var device in Devices)
                File.WriteAllText(Path.Combine(dialog.SelectedPath, SafeFileName(device.Name) + "_" + SafeFileName(device.Host) + "_" + stamp + ".log"), device.Log, new UTF8Encoding(false));
        }

        void OpenLogFolder_Click(object sender, RoutedEventArgs e)
        {
            Directory.CreateDirectory(automaticLogFolder);
            Process.Start(new ProcessStartInfo("explorer.exe", automaticLogFolder) { UseShellExecute = true });
        }

        static string SafeFileName(string value)
        {
            var result = string.IsNullOrWhiteSpace(value) ? "device" : value.Trim();
            foreach (var character in Path.GetInvalidFileNameChars()) result = result.Replace(character, '_');
            return result;
        }
    }

    public sealed class CommandRunnerDevice : ISessionSelectionItem
    {
        readonly StringBuilder log = new();
        bool selected = true;
        public SessionNode Session { get; }
        public string Name => Session.Name;
        public string Host => Session.Host;
        public string VariableKey => (Host ?? string.Empty).Trim() + ":" + (Session.Port > 0 ? Session.Port : Session.Protocol == 0 ? 23 : 22);
        public bool IsSelected { get => selected; set { if (selected == value) return; selected = value; Notify(); } }
        public string SelectionName => string.IsNullOrWhiteSpace(Name) ? Host : Name;
        public string SelectionSubtitle => Host;
        public string SelectionStatus => StateText;
        public string SelectionDetail => ProgressText;
        public string State { get; private set; } = "Queued";
        public string StateText { get; private set; } = "Queued";
        public string ProgressText { get; private set; } = "Waiting to start";
        public double Progress { get; private set; }
        public string Log { get { lock (log) return log.ToString(); } }
        public string LogPath { get; set; }
        public event PropertyChangedEventHandler PropertyChanged;
        public event EventHandler Changed;

        public CommandRunnerDevice(SessionNode session) => Session = session;
        public void Reset(int count) { lock (log) log.Clear(); State = "Queued"; StateText = "Queued"; ProgressText = $"0 of {count} commands"; Progress = 0; NotifyAll(); }
        public void Exclude() { State = "Excluded"; StateText = "Excluded"; ProgressText = string.Empty; Progress = 0; NotifyAll(); }
        public void Begin() { State = "Running"; StateText = "Running"; ProgressText = "Connecting"; Progress = 2; NotifyAll(); }
        public void SetCommand(int current, int total, string command) { State = "Running"; StateText = "Running"; ProgressText = $"{current} of {total} commands"; Progress = Math.Max(2, (current - 1) * 100d / Math.Max(1, total)); NotifyAll(); }
        public void Complete() { State = "Completed"; StateText = "Completed"; ProgressText = "All commands finished"; Progress = 100; NotifyAll(); }
        public void Fail(string message) { State = "Failed"; StateText = "Failed"; ProgressText = message; Progress = 100; NotifyAll(); }
        public void SetStopped() { State = "Stopped"; StateText = "Stopped"; ProgressText = "Cancelled"; NotifyAll(); }
        public void Append(string value) { lock (log) log.Append(value); Notify(nameof(Log)); RaiseChanged(); }
        void NotifyAll() { Notify(nameof(State)); Notify(nameof(StateText)); Notify(nameof(ProgressText)); Notify(nameof(Progress)); Notify(nameof(SelectionStatus)); Notify(nameof(SelectionDetail)); RaiseChanged(); }
        void Notify([CallerMemberName] string property = null) => Application.Current?.Dispatcher?.BeginInvoke(new Action(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property))));
        void RaiseChanged() => Application.Current?.Dispatcher?.BeginInvoke(new Action(() => Changed?.Invoke(this, EventArgs.Empty)));
    }
}
