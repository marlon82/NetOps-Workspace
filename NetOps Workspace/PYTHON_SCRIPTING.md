# Python scripting in NetOps Workspace

Python scripts are stored in `%AppData%\NetOps Workspace\Scripts`. Open **Tools > Access & configuration > Python Scripts** to import scripts, create an example, edit permissions, configure Python and run a script for the sessions selected in the Sessions tree.

NetOps writes one UTF-8 JSON document to the script's standard input. Secrets are never placed in command-line arguments or environment variables.

```python
import json
import sys

context = json.load(sys.stdin)
for session in context["sessions"]:
    print(session["name"], session["host"], session["protocol"])
```

The current context schema is:

```json
{
  "apiVersion": 1,
  "script": "Script display name",
  "credentialsIncluded": false,
  "sessions": [
    {
      "name": "SW-01",
      "host": "192.0.2.10",
      "port": 22,
      "protocol": "SSH",
      "deviceType": "VSP-7400",
      "softwareVersion": "...",
      "location": "Datacenter",
      "connectionRoute": "Default",
      "username": "",
      "password": ""
    }
  ]
}
```

Each `.py` file can have a sidecar manifest named `<script>.netops-script.json`:

```json
{
  "Name": "Inventory example",
  "Description": "Print selected devices",
  "SupportsMultipleSessions": true,
  "RequiresCredentials": false
}
```

When `RequiresCredentials` is enabled, NetOps shows a permission confirmation before every run. Rejecting the prompt prevents the script from starting. Script output and errors are displayed live and the complete child process tree is terminated when a run is cancelled.

The optional NetOps Python Runtime is downloaded from python.org and installed separately under `%AppData%\NetOps Workspace\Runtime\Python`. An existing `python.exe` can be selected instead.
