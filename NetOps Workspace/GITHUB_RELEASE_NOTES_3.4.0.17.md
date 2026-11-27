# NetOps Workspace 3.4.0.17

This is the stable NetOps Workspace 3.4.0 release for Windows.

## What's new

- Native ConPTY-based Integrated Terminal with ACLI session launch, session parameters and the established NetOps terminal workspace.
- Python scripting engine with JSON session data, per-run credential confirmation, editable run defaults and syntax-highlighted help and examples.
- Script access to device CLI commands, interactive responses, inherited NetOps Relay routes, SFTP, SCP and TFTP file transfers.
- Integrated protected TFTP server with live transfer progress and activity logging.
- Configuration planning toolkit with reusable snippets, templates, configuration backups and line-by-line comparison.
- Flexible session-tree sorting by name, IP address, device type or location.
- Manual session and folder ordering by drag and drop.
- Nested folders inside Favorites.
- Immediate synchronization from the context menu of XIQ-SE synchronized folders.

## Changed

- Integrated Terminal tabs stay in one row and can be navigated with fixed left and right arrow buttons.
- New or selected terminal tabs automatically scroll fully into view.
- Terminal activity indication blinks more slowly.
- Double-clicking a session-tree folder expands or collapses it.
- TFTP transfers show transferred bytes, total size, percentage and status.
- Session-tree sorting and manual order persist across searches, reloads and restarts.
- Existing Favorites migrate automatically to the folder-capable format.
- Removing a Favorites folder keeps its contents by moving them one level up.
- SSH sessions launch ACLI explicitly in SSH mode and report missing imported credentials instead of falling back to another protocol.
- Saved topology loading and large topology rebuilds show progress for reading, layout and rendering.
- Topology filters are restored before expensive view construction, reducing the amount of data rendered on load.
- Large-topology rendering, node movement and device-group expansion/collapse were optimized.
- Topology device detection and icons were refined for Fabric Engine, Switch Engine, Summit switches, access points and generic switches.
- Draw.io export can use the currently filtered topology and uses matching device icons.
- NetOps Relay routing is applied automatically to supported CLI, web and file-transfer operations.

## Fixed

- Closing a terminal during ACLI or SSH login terminates the complete process tree without a `cmd.exe` application error.
- ACLI, SSH and helper processes are cleaned up together without orphaned processes.
- Late terminal callbacks and ConPTY pipe handles are released safely after terminal shutdown.
- Multi-line paste into Telnet and console sessions no longer stops after the first command.
- Terminal output buffering no longer drops sections of longer command output.
- TFTP progress updates no longer trigger repeated read-only binding errors.
- Newly opened terminal tabs remain visible when the tab strip overflows.
- Invalid XML control characters no longer abort Draw.io topology export.
- Saved topology loading avoids building hidden devices before applying persisted filters.
- Device groups can be expanded and collapsed again without rebuilding more of the topology than necessary.
- IS-IS adjacency details are hidden for devices that are not Fabric Engine or VOSS switches.
- Edited Python script defaults are refreshed before every run.
- Multiple Python scripts can be imported together and required support modules are installed automatically.
- Python script editing no longer depends on a missing theme brush.
- Relay web proxy handling supports additional web ports and long-lived Site Engine browser connections more reliably.

## Downloads

- `NetOps.Workspace-win-x64-selfcontained.exe`: recommended standalone executable; includes the .NET runtime.
- `NetOps.Workspace-win-x64-frameworkdependent.exe`: smaller executable; requires the matching .NET 10 Desktop Runtime.
- ZIP packages contain the corresponding executable under its installed name, `NetOps Workspace.exe`.
- `NetOpsWorkspace.update`: stable-channel update manifest used by the in-app updater.
- `SHA256SUMS.txt` and individual `.sha256` files can be used to verify every release asset.

## Upgrade notes

- Existing settings, sessions, profiles, Favorites and saved topologies are retained.
- The optional Python runtime remains a separate installation.
- Test the Relay update in a maintenance window when upgrading older Relay installations.

