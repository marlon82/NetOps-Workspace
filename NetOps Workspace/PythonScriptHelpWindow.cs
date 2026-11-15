using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Highlighting;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NetOps.Workspace
{
    internal sealed class PythonScriptHelpWindow : Window
    {
        internal PythonScriptHelpWindow()
        {
            Title = "Python Scripting Help"; Width = 980; Height = 760; MinWidth = 720; MinHeight = 520; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (Brush)Application.Current.FindResource("WindowBrush"); Foreground = (Brush)Application.Current.FindResource("TextBrush"); ThemeWindowManager.Prepare(this); Content = Build();
        }

        private UIElement Build()
        {
            var root = new Grid { Margin = new Thickness(18) }; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) }; header.Children.Add(new TextBlock { Text = "Python scripting in NetOps", FontSize = 24, FontWeight = FontWeights.SemiBold }); header.Children.Add(new TextBlock { Text = "Script format, session context, parameters, security and examples", Foreground = (Brush)Application.Current.FindResource("SecondaryBrush") }); root.Children.Add(header);
            var tabs = new TabControl(); Grid.SetRow(tabs, 1); root.Children.Add(tabs);
            Add(tabs, "Overview", Overview); Add(tabs, "Context JSON", Context); Add(tabs, "Manifest", Manifest); AddExamples(tabs); Add(tabs, "Security & runtime", Security);
            var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false }; Grid.SetRow(footer, 2); var close = new Button { Content = "Close", Padding = new Thickness(14, 7, 14, 7) }; close.Click += (_, __) => Close(); DockPanel.SetDock(close, Dock.Right); footer.Children.Add(close); root.Children.Add(footer); return root;
        }

        private static void Add(ItemsControl tabs, string title, string text) => tabs.Items.Add(new TabItem { Header = title, Content = new TextBox { Text = text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas"), FontSize = 13, Padding = new Thickness(14) } });

        private static void AddExamples(ItemsControl tabs)
        {
            var examples = new TabControl();
            examples.Items.Add(new TabItem { Header = "Session data", Content = Code(SessionDataExample) });
            examples.Items.Add(new TabItem { Header = "CLI command", Content = Code(CliExample) });
            examples.Items.Add(new TabItem { Header = "Multiple commands", Content = Code(MultipleCommandsExample) });
            examples.Items.Add(new TabItem { Header = "Interactive prompts", Content = Code(InteractiveExample) });
            examples.Items.Add(new TabItem { Header = "File transfer", Content = Code(FileTransferExample) });
            examples.Items.Add(new TabItem { Header = "TFTP server", Content = Code(TftpExample) });
            examples.Items.Add(new TabItem { Header = "Local module", Content = Code(LocalModuleExample) });
            tabs.Items.Add(new TabItem { Header = "Examples", Content = examples });
        }

        private static TextEditor Code(string text)
        {
            var editor = new TextEditor
            {
                Text = text, IsReadOnly = true, ShowLineNumbers = true,
                FontFamily = new FontFamily("Consolas"), FontSize = 13,
                Background = Application.Current.TryFindResource("ElevatedBrush") as Brush ?? Brushes.White,
                Foreground = Application.Current.TryFindResource("TextBrush") as Brush ?? Brushes.Black,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            editor.TextArea.TextView.LineTransformers.Add(new PythonSyntaxColorizer());
            return editor;
        }

        private const string Overview = @"HOW IT WORKS

1. Select one or more devices in the Sessions tree.
2. Open Python Scripts and import or select a .py file.
3. A matching .netops-script.json manifest controls its name, permissions and Run fields.
4. NetOps starts Python and writes one UTF-8 JSON document to standard input.
5. The script reads the document, performs its work and writes status text to stdout/stderr.

FILES

Scripts:       %AppData%\NetOps Workspace\Scripts
Runtime:       %AppData%\NetOps Workspace\Runtime\Python
Manifest:      MyScript.netops-script.json beside MyScript.py
Local modules: Other .py files beside the main script can be imported normally.

IMPORT AND EDITING

Import accepts multiple .py files. Matching manifests and netops_site_engine.py are copied automatically. View / Edit provides Python highlighting and a Run defaults tab. Ctrl+S saves code and manifest defaults.

CURRENT BOUNDARY

NetOps supplies data and starts the process. A script does not run inside the NetOps process and has no direct NetOps UI access. The bundled netops_cli module provides SSH command execution plus SFTP/SCP upload and download and automatically uses the effective direct or Relay endpoint resolved by NetOps. The bundled netops_tftp module can start a temporary TFTP server from a script. The interactive TFTP Server tool is available under Discovery & diagnostics.";

        private const string Context = @"READ THE CONTEXT

import json
import sys

context = json.load(sys.stdin)
parameters = context.get(""parameters"", {})
sessions = context.get(""sessions"", [])

SCHEMA (API VERSION 1)

{
  ""apiVersion"": 1,
  ""script"": ""Display name"",
  ""credentialsIncluded"": true,
  ""parameters"": {
    ""command"": ""show version"",
    ""debug"": ""Disable""
  },
  ""sessions"": [
    {
      ""name"": ""SW-01"",
      ""host"": ""192.0.2.10"",
      ""port"": 22,
      ""protocol"": ""SSH"",
      ""deviceType"": ""VSP-7400"",
      ""softwareVersion"": ""..."",
      ""location"": ""Datacenter"",
      ""connectionRoute"": ""relay-profile-id"",
      ""connectionRouteName"": ""Datacenter Relay"",
      ""routedThroughRelay"": true,
      ""connectHost"": ""127.0.0.1"",
      ""connectPort"": 52144,
      ""username"": ""admin"",
      ""password"": ""secret""
    }
  ]
}

SESSION FIELD REFERENCE

name                 Session display name
host / port          Original device address and port
protocol             Configured protocol, for example SSH
deviceType           Device type / description from the session
softwareVersion      Discovered or stored software version
location             Discovered or stored sysLocation
connectionRoute      Effective route ID (Direct or Relay profile ID)
connectionRouteName  Human-readable effective route
routedThroughRelay   true when the local Relay bridge is active
connectHost / Port   Effective endpoint; normally used by netops_cli
username / password  Resolved credentials, otherwise empty

All parameter values are strings. username/password are empty unless RequiresCredentials is true and the user approves that run. host/port always identify the device. connectHost/connectPort may point to NetOps' local Relay bridge. netops_cli uses that endpoint automatically. Code should use .get() and tolerate missing future fields. Check apiVersion before depending on a particular schema.";

        private const string Manifest = @"SIDECAR FILE: MyScript.netops-script.json

{
  ""Name"": ""Run show command"",
  ""Description"": ""Runs a read-only command on selected switches."",
  ""SupportsMultipleSessions"": true,
  ""RequiresCredentials"": true,
  ""Parameters"": [
    {
      ""Name"": ""command"",
      ""Label"": ""Command"",
      ""Description"": ""Read-only CLI command"",
      ""DefaultValue"": ""show version"",
      ""Required"": true,
      ""Secret"": false,
      ""Choices"": []
    },
    {
      ""Name"": ""debug"",
      ""Label"": ""Debug output"",
      ""DefaultValue"": ""Disable"",
      ""Choices"": [""Disable"", ""Enable""]
    },
    {
      ""Name"": ""api_token"",
      ""Label"": ""API token"",
      ""Required"": true,
      ""Secret"": true
    }
  ]
}

Name: Display name in NetOps.
Description: Explanation shown before a run.
SupportsMultipleSessions: false rejects more than one selected device.
RequiresCredentials: Requests resolved usernames/passwords and triggers confirmation every run.
Parameters: Creates fields in the Run dialog.
Choices: Creates a drop-down; otherwise a text field is used.
Secret: Creates a PasswordBox. Secret defaults are not stored by the editor.

The Run defaults tab edits DefaultValue in this manifest. Changing a constant in Python does not change a manifest default. Values entered for a run are passed only through stdin.";

        private const string SessionDataExample = @"import json
import sys

context = json.load(sys.stdin)
parameters = context.get(""parameters"", {})

for device in context.get(""sessions"", []):
    print(f""Name: {device.get('name')}"")
    print(f""Device: {device.get('host')}:{device.get('port')}"")
    print(f""Type: {device.get('deviceType')}"")
    print(f""Version: {device.get('softwareVersion')}"")
    print(f""Location: {device.get('location')}"")
    print(f""Route: {device.get('connectionRouteName')}"")
    print(f""Relay active: {device.get('routedThroughRelay')}"")";

        private const string CliExample = @"import json
import sys
from netops_cli import NetOpsCli, NetOpsCliError

context = json.load(sys.stdin)
command = context.get(""parameters"", {}).get(""command"", ""show version"")

for device in context.get(""sessions"", []):
    try:
        # The effective Direct/Relay route is used automatically.
        with NetOpsCli(device, command_timeout=30) as cli:
            cli.enable()  # optional
            output = cli.run(command)
            print(f""--- {device['name']} ---\n{output}"", flush=True)
    except (NetOpsCliError, ValueError) as error:
        print(f""{device.get('name')}: {error}"", file=sys.stderr)
        raise SystemExit(1)";

        private const string MultipleCommandsExample = @"import json
import sys
from netops_cli import NetOpsCli

context = json.load(sys.stdin)

commands = [""show sys-info"", ""show vlan""]

for device in context.get(""sessions"", []):
    with NetOpsCli(device) as cli:
        results = cli.run_many(commands, stop_on_error=True)
        for result in results:
            print(f""\n$ {result['command']}"")
            print(result[""output""])";

        private const string LocalModuleExample = @"# main_script.py
from helpers import normalize_name

print(normalize_name(""  Core-Switch-01  ""))


# helpers.py in the same NetOps Scripts folder
def normalize_name(value):
    return value.strip().lower()";

        private const string InteractiveExample = @"import json
import sys
from netops_cli import NetOpsCli

context = json.load(sys.stdin)
device = context[""sessions""][0]
challenge = context[""parameters""][""challenge""]

with NetOpsCli(device) as cli:
    # Responses are never logged by netops_cli.
    output = cli.run_interactive(
        ""certificate ca ntCA action enroll"",
        [challenge],
        timeout=15,
    )
    print(output)";

        private const string FileTransferExample = @"import json
import sys
from pathlib import Path
from netops_cli import NetOpsCli, NetOpsCliError

context = json.load(sys.stdin)
device = context[""sessions""][0]

def show_progress(transferred, total, percent):
    print(f""Transfer: {percent}% ({transferred}/{total} bytes)"", flush=True)

try:
    with NetOpsCli(device) as netops:
        # Upload through the session's effective Direct/Relay route.
        uploaded = netops.upload(
            r""C:\Temp\config.cfg"",
            ""/intflash/shared/config.cfg"",
            progress=show_progress,
            create_directories=False,
        )
        print(f""Uploaded {uploaded['bytes']} bytes"")

        # Download uses the same internal NetOps connection and credentials.
        downloaded = netops.download(
            ""/intflash/shared/result.txt"",
            Path.home() / ""Downloads"" / ""result.txt"",
            progress=show_progress,
        )
        print(f""Downloaded to {downloaded['localPath']}"")

        # SCP alternatives for devices without an SFTP subsystem:
        netops.scp_upload(r""C:\Temp\image.bin"", ""/intflash/image.bin"", show_progress)
        netops.scp_download(""/intflash/config.cfg"", r""C:\Temp\config.cfg"", show_progress)
except (NetOpsCliError, ValueError, OSError) as error:
    print(error, file=sys.stderr)
    raise SystemExit(1)";

        private const string TftpExample = @"import json
import sys
import threading
from pathlib import Path
from netops_cli import NetOpsCli
from netops_tftp import NetOpsTftpServer

context = json.load(sys.stdin)
device = context[""sessions""][0]
root = Path.home() / ""Downloads"" / ""NetOps-TFTP""
completed = threading.Event()

def log(event):
    print(f""TFTP {event['operation']}: {event['file']} {event['status']}"", flush=True)
    if event[""operation""] in (""upload"", ""download""):
        completed.set()

# Port 69 is the standard. A higher port can be used for testing.
# 0.0.0.0 makes the server reachable through all IPv4 interfaces.
with NetOpsTftpServer(root, host=""0.0.0.0"", port=69, on_event=log) as tftp:
    print(f""TFTP root: {root} | listening on UDP {tftp.address[1]}"")

    # Example: tell the selected device to fetch a file from this computer.
    # Replace 192.0.2.50 with an IP address of the NetOps computer that the
    # network device can reach, and adapt the command to the device platform.
    with NetOpsCli(device) as cli:
        print(cli.run(""copy tftp://192.0.2.50/config.cfg /intflash/config.cfg""))

    # Keep serving until one transfer completes, with a finite safety timeout.
    if not completed.wait(timeout=120):
        raise TimeoutError(""No TFTP transfer completed within 120 seconds."")";

        private const string Security = @"TRUST MODEL

Python scripts run with the same Windows user permissions as NetOps. They are not sandboxed. Only import and run scripts whose source you trust. Review them with View / Edit first.

CREDENTIALS

Credentials are included only when the manifest requests them and the user confirms the run. They are sent once in JSON over stdin—not in command-line arguments, environment variables or NetOps logs. A script can still print, transmit or store them, so source review remains essential.

SECRET PARAMETERS

Secret fields use a PasswordBox and are not persisted as Run defaults. Never hard-code tokens, passwords or challenges in Python or manifests.

PYTHON RUNTIME

Install Python Runtime downloads the official 64-bit Python embeddable runtime from python.org into the NetOps application-data folder. It is separate from both EXE variants. NetOps also installs pip and Paramiko for SSH-based scripts. Alternatively select an existing python.exe; required third-party packages must then be installed in that interpreter.

DEPENDENCIES

Standard-library modules, netops_cli, netops_tftp and Paramiko are available with the NetOps runtime. NetOpsCli.run/run_many/run_interactive execute CLI commands. NetOpsCli.upload/download transfer individual files over SFTP. NetOpsCli.scp_upload/scp_download use classic SCP for devices without an SFTP subsystem. All SSH transfer methods use the same effective Direct or Relay route. Transfer methods return a dictionary containing direction, protocol (SCP methods), localPath, remotePath and bytes. Their optional progress callback receives transferred bytes, total bytes and percent. SCP transfers support individual files; use SFTP when directory creation or browsing is required.

NetOpsTftpServer(root, host, port) runs inside the Python process and does not use the SSH/Relay route: the network device must be able to reach an IP address of the NetOps computer on the selected UDP port. Files can never escape root. allow_download and allow_upload control RRQ/WRQ, overwrite controls replacement of uploads, and on_event receives transfer events. Use a with block or call stop() in finally. Windows Firewall may require an inbound UDP rule. Binding standard port 69 can fail when it is already occupied; select another port only if the device supports it.

Other packages are not automatically installed. Prefer a local helper module or install packages into the selected interpreter. Reinstall the NetOps runtime if an older installation does not contain Paramiko.

NETWORK SAFETY

Validate all parameters before building commands. Use allow-lists for choices, finite connect/read timeouts and explicit TLS verification in production. Avoid shell=True and never concatenate untrusted values into operating-system commands. Test configuration-changing scripts on a non-production device first.";
    }
}
