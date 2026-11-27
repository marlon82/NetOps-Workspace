using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NetOps.Workspace
{
    internal sealed class PythonScriptRunWindow : Window
    {
        private readonly PythonScriptManifest script; private readonly List<SessionNode> sessions;
        private readonly Dictionary<string, Control> parameterControls = new();
        private readonly TextBox output = new() { IsReadOnly = true, AcceptsReturn = true, FontFamily = new FontFamily("Consolas"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly TextBlock status = new() { VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock busyIndicator = new()
        {
            Text = "↻",
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(4, 0, 7, 0),
            Visibility = Visibility.Collapsed,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new RotateTransform()
        };
        private readonly Button runButton, cancelButton; private Button preRunButton; private CancellationTokenSource cancellation;
        private bool preRunCompleted;

        internal PythonScriptRunWindow(PythonScriptManifest script, IEnumerable<SessionNode> sessions)
        {
            this.script = script; this.sessions = sessions.ToList(); Title = "Run Python Script"; Width = 920; Height = 700; MinWidth = 700; MinHeight = 520; WindowStartupLocation = WindowStartupLocation.CenterOwner; PythonWindowIcon.Apply(this);
            ResizeMode = ResizeMode.CanResizeWithGrip;
            SizeToContent = SizeToContent.Manual;
            Background = (Brush)Application.Current.FindResource("WindowBrush"); Foreground = (Brush)Application.Current.FindResource("TextBrush"); ThemeWindowManager.Prepare(this);
            preRunCompleted = script.PreRun == null;
            runButton = Button(script.PreRun == null ? "Run" : "2. Run script", Run); runButton.Style = (Style)FindResource("PrimaryButton"); runButton.IsEnabled = preRunCompleted; cancelButton = Button("Cancel", Cancel); cancelButton.IsEnabled = false; Content = Build(); Closed += (_, __) => cancellation?.Cancel();
            Loaded += (_, __) => { if (script.PreRun?.RunAutomatically == true && !preRunCompleted && cancellation == null) PreRun(preRunButton, new RoutedEventArgs()); };
            if (!script.SupportsMultipleSessions && this.sessions.Count > 1) { runButton.IsEnabled = false; status.Text = "This script supports only one selected session."; status.Foreground = Brushes.Orange; }
        }

        private UIElement Build()
        {
            var root = new Grid { Margin = new Thickness(18) }; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var head = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            head.Children.Add(new TextBlock { Text = script.Name, FontSize = 22, FontWeight = FontWeights.SemiBold });
            head.Children.Add(new TextBlock { Text = script.Description, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.FindResource("SecondaryBrush") });
            head.Children.Add(new TextBlock { Text = $"{sessions.Count} session(s) · Credentials: {(script.RequiresCredentials ? "requested" : "not requested")}", Margin = new Thickness(0, 5, 0, 0), Foreground = (Brush)Application.Current.FindResource("AccentBrush") });
            if (script.Parameters.Count > 0)
            {
                var panel = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
                head.Children.Add(new TextBlock { Text = "Session variables: {{session.name}}, {{session.host}}, {{session.port}}, {{session.deviceType}}, {{session.softwareVersion}}, {{session.location}}", FontSize = 10, Foreground = (Brush)Application.Current.FindResource("SecondaryBrush"), Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap });
                foreach (var parameter in script.Parameters)
                {
                    var field = new StackPanel { Width = 260, Margin = new Thickness(0, 0, 12, 8) };
                    field.Children.Add(new TextBlock { Text = (string.IsNullOrWhiteSpace(parameter.Label) ? parameter.Name : parameter.Label) + (parameter.Required ? " *" : ""), FontSize = 10, FontWeight = FontWeights.SemiBold, ToolTip = parameter.Description });
                    Control control;
                    if (!string.IsNullOrWhiteSpace(parameter.GlobalSecret)) control = new TextBox { Text = "Global secret: " + parameter.GlobalSecret, IsReadOnly = true, IsEnabled = false, Height = 40, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Resolved securely when the script starts." };
                    else if (parameter.DynamicChoices) control = new ComboBox { IsEnabled = false, Height = 40, Padding = new Thickness(10, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Load the available choices before running the script." };
                    else if (parameter.Choices?.Count > 0) control = new ComboBox { ItemsSource = parameter.Choices, SelectedItem = parameter.Choices.Contains(parameter.DefaultValue) ? parameter.DefaultValue : parameter.Choices.FirstOrDefault(), Height = 40, Padding = new Thickness(10, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
                    else if (parameter.Secret) control = new PasswordBox { Password = parameter.DefaultValue ?? "", Height = 40, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center };
                    else control = new TextBox { Text = InitialValue(parameter), Height = 40, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center };
                    parameterControls[parameter.Name] = control; field.Children.Add(control); panel.Children.Add(field);
                    if (!string.IsNullOrWhiteSpace(parameter.SessionDefault) && sessions.Count > 1)
                        field.Children.Add(new TextBlock { Text = parameter.SessionDefault.Equals("host", StringComparison.OrdinalIgnoreCase) ? "Uses each selected session IP." : "Uses each selected session name.", FontSize = 10, Foreground = (Brush)Application.Current.FindResource("SecondaryBrush"), Margin = new Thickness(2, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
                }
                head.Children.Add(panel);
            }
            root.Children.Add(head); Grid.SetRow(output, 1); root.Children.Add(output);
            var footerArea = new StackPanel { Margin = new Thickness(0, 12, 0, 0) }; Grid.SetRow(footerArea, 2);
            var footer = new DockPanel { LastChildFill = false };
            if (script.PreRun != null)
            {
                var guidance = new Border { Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 10), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1) };
                guidance.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush"); guidance.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
                guidance.Child = new TextBlock { Text = script.PreRun.RunAutomatically ? "Pre-run starts automatically. Wait until the available data has loaded, then run the script." : "Required order: 1. Load the available data, then 2. run the script.", TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.FindResource("AccentBrush"), FontWeight = FontWeights.SemiBold };
                footerArea.Children.Add(guidance);
                preRunButton = Button((script.PreRun.RunAutomatically ? "Reload: " : "1. ") + (string.IsNullOrWhiteSpace(script.PreRun.ButtonLabel) ? "Load choices" : script.PreRun.ButtonLabel), PreRun); preRunButton.ToolTip = script.PreRun.Description; preRunButton.Style = (Style)FindResource("PrimaryButton"); footer.Children.Add(preRunButton);
            }
            busyIndicator.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            footer.Children.Add(runButton); footer.Children.Add(cancelButton); footer.Children.Add(Button("Help", (_, __) => new PythonScriptHelpWindow { Owner = this }.ShowDialog())); footer.Children.Add(busyIndicator); footer.Children.Add(status); var close = Button("Close", (_, __) => Close()); DockPanel.SetDock(close, Dock.Right); footer.Children.Add(close); footerArea.Children.Add(footer); root.Children.Add(footerArea); return root;
        }

        private Button Button(string text, RoutedEventHandler handler) { var b = new Button { Content = text, Padding = new Thickness(13, 7, 13, 7), Margin = new Thickness(0, 0, 8, 0) }; b.Click += handler; return b; }
        private async void Run(object sender, RoutedEventArgs e)
        {
            Dictionary<string, string> parameters;
            try { parameters = PythonScriptService.ResolveParameters(script, script.Parameters.ToDictionary(item => item.Name, item => Value(parameterControls[item.Name]))); }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, Title, ex.Message, ModernMessageKind.Warning); return; }
            var missing = script.Parameters.FirstOrDefault(item => item.Required && string.IsNullOrWhiteSpace(parameters[item.Name]) && !HasUsableSessionDefault(item));
            if (missing != null) { ModernMessageWindow.ShowMessage(this, Title, "Enter a value for " + (string.IsNullOrWhiteSpace(missing.Label) ? missing.Name : missing.Label) + ".", ModernMessageKind.Warning); return; }
            var includeCredentials = false;
            if (script.RequiresCredentials)
            {
                includeCredentials = ModernMessageWindow.Confirm(this, "Allow credential access?", $"The script “{script.Name}” requests usernames and decrypted passwords for {sessions.Count} selected session(s).\n\nCredentials and secret parameters are sent once through standard input and are not added to command-line arguments, environment variables or NetOps logs. Allow this run?", "Allow and run");
                if (!includeCredentials) return;
            }
            output.Clear(); cancellation = new CancellationTokenSource(); runButton.IsEnabled = false; cancelButton.IsEnabled = true; SetBusy(true, "Running...");
            try { var result = await PythonScriptService.RunAsync(script, sessions, includeCredentials, parameters, line => Dispatcher.Invoke(() => { output.AppendText(line + Environment.NewLine); output.ScrollToEnd(); }), cancellation.Token); status.Text = result.ExitCode == 0 ? "Completed successfully." : "Finished with exit code " + result.ExitCode + "."; }
            catch (OperationCanceledException) { status.Text = "Cancelled."; }
            catch (Exception ex) { status.Text = "Failed."; ModernMessageWindow.ShowMessage(this, "Python script failed", ex.Message, ModernMessageKind.Error); }
            finally { SetBusy(false); cancellation.Dispose(); cancellation = null; runButton.IsEnabled = true; cancelButton.IsEnabled = false; }
        }
        private async void PreRun(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button) return;
            Dictionary<string, string> parameters;
            try
            {
                // Pre-run can authenticate to APIs with entered parameter secrets
                // and manifest-linked global secrets. Session credentials remain excluded.
                parameters = PythonScriptService.ResolveParameters(
                    script,
                    script.Parameters.ToDictionary(item => item.Name, item => Value(parameterControls[item.Name])));
            }
            catch (Exception ex) { ModernMessageWindow.ShowMessage(this, Title, ex.Message, ModernMessageKind.Warning); return; }
            button.IsEnabled = false; runButton.IsEnabled = false; SetBusy(true, "Loading available choices...");
            cancellation = new CancellationTokenSource();
            try
            {
                var result = await PythonScriptService.RunPreRunAsync(script, sessions, parameters, cancellation.Token);
                foreach (var update in result.Parameters)
                {
                    if (!parameterControls.TryGetValue(update.Key, out var control)) continue;
                    var parameter = script.Parameters.FirstOrDefault(item => item.Name.Equals(update.Key, StringComparison.OrdinalIgnoreCase));
                    if (control is ComboBox combo)
                    {
                        combo.ItemsSource = update.Value.Choices;
                        combo.IsEnabled = true;
                        combo.SelectedItem = update.Value.Choices.FirstOrDefault(choice => string.Equals(choice.Value, update.Value.Value, StringComparison.OrdinalIgnoreCase))
                            ?? update.Value.Choices.FirstOrDefault();
                    }
                    else if (control is TextBox textBox && update.Value.Value != null && !(sessions.Count > 1 && !string.IsNullOrWhiteSpace(parameter?.SessionDefault)))
                    {
                        textBox.Text = update.Value.Value;
                    }
                    else if (control is PasswordBox passwordBox && update.Value.Value != null)
                    {
                        passwordBox.Password = update.Value.Value;
                    }
                }
                preRunCompleted = true;
                runButton.IsEnabled = script.SupportsMultipleSessions || sessions.Count <= 1;
                status.Text = string.IsNullOrWhiteSpace(result.Message) ? "Choices loaded." : result.Message;
            }
            catch (OperationCanceledException) { status.Text = "Cancelled."; }
            catch (Exception ex) { status.Text = "Loading failed."; ModernMessageWindow.ShowMessage(this, "Load script data", ex.Message, ModernMessageKind.Error); }
            finally { SetBusy(false); cancellation.Dispose(); cancellation = null; button.IsEnabled = true; runButton.IsEnabled = preRunCompleted && (script.SupportsMultipleSessions || sessions.Count <= 1); }
        }
        private void SetBusy(bool isBusy, string message = null)
        {
            if (message != null) status.Text = message;
            var rotation = (RotateTransform)busyIndicator.RenderTransform;
            if (isBusy)
            {
                busyIndicator.Visibility = Visibility.Visible;
                rotation.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(850))
                {
                    RepeatBehavior = RepeatBehavior.Forever
                });
            }
            else
            {
                rotation.BeginAnimation(RotateTransform.AngleProperty, null);
                rotation.Angle = 0;
                busyIndicator.Visibility = Visibility.Collapsed;
            }
        }
        private static string Value(Control control) => control switch { PasswordBox box => box.Password, ComboBox box when box.SelectedItem is PythonScriptChoice choice => choice.Value, ComboBox box => box.SelectedItem?.ToString() ?? "", TextBox box => box.Text, _ => "" };
        private string InitialValue(PythonScriptParameter parameter)
        {
            if (!string.IsNullOrWhiteSpace(parameter.DefaultValue)) return parameter.DefaultValue;
            if (sessions.Count > 1 && !string.IsNullOrWhiteSpace(parameter.SessionDefault)) return parameter.SessionDefault.Equals("host", StringComparison.OrdinalIgnoreCase) ? "{{session.host}}" : "{{session.name}}";
            if (sessions.Count != 1 || string.IsNullOrWhiteSpace(parameter.SessionDefault)) return "";
            return SessionValue(parameter, sessions[0]);
        }
        private bool HasUsableSessionDefault(PythonScriptParameter parameter) => !string.IsNullOrWhiteSpace(parameter.SessionDefault)
            && sessions.Count > 0 && sessions.All(session => !string.IsNullOrWhiteSpace(SessionValue(parameter, session)));
        private static string SessionValue(PythonScriptParameter parameter, SessionNode session) => parameter.SessionDefault.Equals("host", StringComparison.OrdinalIgnoreCase)
            ? session.Host ?? "" : session.Name ?? session.Host ?? "";
        private void Cancel(object sender, RoutedEventArgs e) => cancellation?.Cancel();
    }
}
