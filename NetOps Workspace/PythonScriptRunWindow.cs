using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NetOps.Workspace
{
    internal sealed class PythonScriptRunWindow : Window
    {
        private readonly PythonScriptManifest script; private readonly List<SessionNode> sessions;
        private readonly Dictionary<string, Control> parameterControls = new();
        private readonly TextBox output = new() { IsReadOnly = true, AcceptsReturn = true, FontFamily = new FontFamily("Consolas"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly TextBlock status = new() { VerticalAlignment = VerticalAlignment.Center }; private readonly Button runButton, cancelButton; private CancellationTokenSource cancellation;

        internal PythonScriptRunWindow(PythonScriptManifest script, IEnumerable<SessionNode> sessions)
        {
            this.script = script; this.sessions = sessions.ToList(); Title = "Run Python Script"; Width = 920; Height = 700; MinWidth = 700; MinHeight = 520; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (Brush)Application.Current.FindResource("WindowBrush"); Foreground = (Brush)Application.Current.FindResource("TextBrush"); ThemeWindowManager.Prepare(this);
            runButton = Button("Run", Run); runButton.Style = (Style)FindResource("PrimaryButton"); cancelButton = Button("Cancel", Cancel); cancelButton.IsEnabled = false; Content = Build(); Closed += (_, __) => cancellation?.Cancel();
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
                foreach (var parameter in script.Parameters)
                {
                    var field = new StackPanel { Width = 260, Margin = new Thickness(0, 0, 12, 8) };
                    field.Children.Add(new TextBlock { Text = (string.IsNullOrWhiteSpace(parameter.Label) ? parameter.Name : parameter.Label) + (parameter.Required ? " *" : ""), FontSize = 10, FontWeight = FontWeights.SemiBold, ToolTip = parameter.Description });
                    Control control;
                    if (parameter.Choices?.Count > 0) control = new ComboBox { ItemsSource = parameter.Choices, SelectedItem = parameter.Choices.Contains(parameter.DefaultValue) ? parameter.DefaultValue : parameter.Choices.FirstOrDefault(), Height = 40, Padding = new Thickness(10, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
                    else if (parameter.Secret) control = new PasswordBox { Password = parameter.DefaultValue ?? "", Height = 40, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center };
                    else control = new TextBox { Text = parameter.DefaultValue ?? "", Height = 40, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center };
                    parameterControls[parameter.Name] = control; field.Children.Add(control); panel.Children.Add(field);
                }
                head.Children.Add(panel);
            }
            root.Children.Add(head); Grid.SetRow(output, 1); root.Children.Add(output);
            var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false }; Grid.SetRow(footer, 2); footer.Children.Add(runButton); footer.Children.Add(cancelButton); footer.Children.Add(Button("Help", (_, __) => new PythonScriptHelpWindow { Owner = this }.ShowDialog())); footer.Children.Add(status); var close = Button("Close", (_, __) => Close()); DockPanel.SetDock(close, Dock.Right); footer.Children.Add(close); root.Children.Add(footer); return root;
        }

        private Button Button(string text, RoutedEventHandler handler) { var b = new Button { Content = text, Padding = new Thickness(13, 7, 13, 7), Margin = new Thickness(0, 0, 8, 0) }; b.Click += handler; return b; }
        private async void Run(object sender, RoutedEventArgs e)
        {
            var parameters = script.Parameters.ToDictionary(item => item.Name, item => Value(parameterControls[item.Name]));
            var missing = script.Parameters.FirstOrDefault(item => item.Required && string.IsNullOrWhiteSpace(parameters[item.Name]));
            if (missing != null) { ModernMessageWindow.ShowMessage(this, Title, "Enter a value for " + (string.IsNullOrWhiteSpace(missing.Label) ? missing.Name : missing.Label) + ".", ModernMessageKind.Warning); return; }
            var includeCredentials = false;
            if (script.RequiresCredentials)
            {
                includeCredentials = ModernMessageWindow.Confirm(this, "Allow credential access?", $"The script “{script.Name}” requests usernames and decrypted passwords for {sessions.Count} selected session(s).\n\nCredentials and secret parameters are sent once through standard input and are not added to command-line arguments, environment variables or NetOps logs. Allow this run?", "Allow and run");
                if (!includeCredentials) return;
            }
            output.Clear(); cancellation = new CancellationTokenSource(); runButton.IsEnabled = false; cancelButton.IsEnabled = true; status.Text = "Running...";
            try { var result = await PythonScriptService.RunAsync(script, sessions, includeCredentials, parameters, line => Dispatcher.Invoke(() => { output.AppendText(line + Environment.NewLine); output.ScrollToEnd(); }), cancellation.Token); status.Text = result.ExitCode == 0 ? "Completed successfully." : "Finished with exit code " + result.ExitCode + "."; }
            catch (OperationCanceledException) { status.Text = "Cancelled."; }
            catch (Exception ex) { status.Text = "Failed."; ModernMessageWindow.ShowMessage(this, "Python script failed", ex.Message, ModernMessageKind.Error); }
            finally { cancellation.Dispose(); cancellation = null; runButton.IsEnabled = true; cancelButton.IsEnabled = false; }
        }
        private static string Value(Control control) => control switch { PasswordBox box => box.Password, ComboBox box => box.SelectedItem?.ToString() ?? "", TextBox box => box.Text, _ => "" };
        private void Cancel(object sender, RoutedEventArgs e) => cancellation?.Cancel();
    }
}
