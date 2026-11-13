# NetOps Workspace 3.3.3.2 development baseline

This working copy was created as a separate development baseline from the
published `3.3.3.2` pre-release source snapshot. The original source folder is
preserved unchanged.

- NetOps Workspace development version: `3.3.3.2`
- Baseline release: `3.3.3.2` (pre-release)
- NetOps Relay versions remain `0.1.28` until Relay changes require a separate increment.
- The integrated SNMP MIB Browser source is included under `SNMP MibBrowser` and referenced relatively.
- Generated build and publish directories were excluded from the baseline copy.
- The Windows client project and solution are named `NetOps Workspace`.
- The Windows client uses the `NetOps.Workspace` root namespace. The legacy data path remains unchanged for compatibility.
- The standard solution contains the Windows client, Linux Relay, Windows Relay and `NetOps.Workspace.Tests`.
- The legacy VB/WinForms project remains in the source tree for reference and migration work, but is isolated from the standard solution.

## Verification

Run the automated tests and build the complete solution from the repository root:

```powershell
dotnet test .\NetOps.Workspace.Tests\NetOps.Workspace.Tests.csproj -c Debug
dotnet build '.\NetOps Workspace.sln' -c Release
```

The initial test suite covers network-address formatting, terminal paste processing,
ACLI command-line escaping and software-release cleanup parsing. Existing diagnostic
and smoke projects remain available for broader integration verification.
