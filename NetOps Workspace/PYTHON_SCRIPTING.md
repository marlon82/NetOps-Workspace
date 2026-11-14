# Python scripting in NetOps Workspace

NetOps runs Python scripts as separate processes. Select sessions in the Sessions tree, open **Python Scripts**, then import and run a `.py` file. Scripts are stored in `%AppData%\NetOps Workspace\Scripts`.

## Execution contract

NetOps writes one UTF-8 JSON document to standard input. The script reads it with `json.load(sys.stdin)`, writes live output to stdout/stderr and returns exit code `0` for success. Cancel terminates the process tree.

```python
import json
import sys

context = json.load(sys.stdin)
for session in context.get("sessions", []):
    print(session["name"], session["host"], session["protocol"])
```

Schema version 1:

```json
{
  "apiVersion": 1,
  "script": "Script display name",
  "credentialsIncluded": true,
  "parameters": { "command": "show version" },
  "sessions": [
    {
      "name": "SW-01",
      "host": "192.0.2.10",
      "port": 22,
      "protocol": "SSH",
      "deviceType": "VSP-7400",
      "softwareVersion": "...",
      "location": "Datacenter",
      "connectionRoute": "relay-profile-id",
      "connectionRouteName": "Datacenter Relay",
      "routedThroughRelay": true,
      "connectHost": "127.0.0.1",
      "connectPort": 52144,
      "username": "admin",
      "password": "secret"
    }
  ]
}
```

Parameter values are strings. Credentials are empty unless requested by the manifest and approved by the user. `host`/`port` identify the original device. `connectHost`/`connectPort` contain the effective endpoint after resolving explicit, inherited or default Relay routes.

Session fields:

- `name`: display name
- `host`, `port`: original device endpoint
- `protocol`: configured session protocol
- `deviceType`, `softwareVersion`, `location`: stored or discovered inventory data
- `connectionRoute`, `connectionRouteName`: effective Direct/Relay route
- `routedThroughRelay`: whether the local Relay bridge is active
- `connectHost`, `connectPort`: effective endpoint used by `netops_cli`
- `username`, `password`: resolved credentials when requested and approved

## Manifest

Place `<name>.netops-script.json` beside `<name>.py`:

```json
{
  "Name": "Run show command",
  "Description": "Runs a read-only command.",
  "SupportsMultipleSessions": true,
  "RequiresCredentials": true,
  "Parameters": [
    {
      "Name": "command",
      "Label": "Command",
      "Description": "Read-only CLI command",
      "DefaultValue": "show version",
      "Required": true,
      "Secret": false,
      "Choices": []
    },
    {
      "Name": "debug",
      "Label": "Debug output",
      "DefaultValue": "Disable",
      "Choices": ["Disable", "Enable"]
    },
    {
      "Name": "api_token",
      "Label": "API token",
      "Required": true,
      "Secret": true
    }
  ]
}
```

`Choices` creates a drop-down. `Secret` creates a PasswordBox and secret defaults are not persisted. **View / Edit > Run defaults** edits manifest defaults; changing a Python constant does not update the manifest.

## Runtime and modules

The optional runtime is downloaded from python.org to `%AppData%\NetOps Workspace\Runtime\Python`. NetOps installs pip and Paramiko. An existing `python.exe` may be selected instead, but its packages are managed by the user. Local modules beside the main script can be imported normally.

## Execute CLI commands

NetOps supplies `netops_cli.py` in the Scripts folder. Set `RequiresCredentials` to `true`, then use the approved session data:

```python
import json
import sys
from netops_cli import NetOpsCli, NetOpsCliError

context = json.load(sys.stdin)
for device in context["sessions"]:
    try:
        with NetOpsCli(device, command_timeout=30) as cli:
            cli.enable()  # optional
            output = cli.run("show version")
            print(f"--- {device['name']} ---\n{output}", flush=True)
    except NetOpsCliError as error:
        print(f"{device['name']}: {error}", file=sys.stderr)
```

`run()` returns the device output. `run_many()` executes a list and returns dictionaries containing `command` and `output`. `enable()` handles an optional password prompt. The API supports SSH and automatically connects through the effective NetOps Relay route when one is assigned or inherited.

`run_interactive(command, responses)` handles ordered password/challenge prompts without logging the response values:

```python
with NetOpsCli(device) as cli:
    output = cli.run_interactive(
        "certificate ca ntCA action enroll",
        [challenge],
        timeout=15,
    )
```

## Security

Scripts are not sandboxed and run with the current Windows user's permissions. Credentials are supplied only after confirmation and travel through stdin, never command-line arguments or environment variables. A script can still disclose them, so only run trusted source. Do not persist secrets in scripts or manifests. Validate command parameters, use finite timeouts and enable TLS verification in production.

The application contains the same documentation under **Python Scripts > Help**, including additional examples and current limitations.
