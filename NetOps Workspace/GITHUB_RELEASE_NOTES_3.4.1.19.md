# NetOps Workspace 3.4.1.19

This is the stable NetOps Workspace 3.4.1 release for Windows.

## What's new

- Multiple independently named Ping Monitor windows, with explicit destination selection when starting new targets.
- Ping Monitor graph range selection and zoom with a persistent custom-range indicator and hover details.
- Clipboard import for multiple ping targets, including IP addresses, host names and Markdown-style links.
- Per-profile XIQ-SE synchronization policies with optional inheritance from the global settings.
- Multiple freely named Integrated Terminal button bars with optional device matching.
- MAC Forwarding Database view in Device Details, including Q-BRIDGE, Fabric Engine FDB and I-SID MAC entries.
- Config Generator supports multiple simultaneous windows and uses its own taskbar icon.
- TFTP server interface refresh and a browsable file list with copyable file names.
- Copy buttons for calculated values in the IP Subnet Calculator.

## Changed

- Ping Monitor retries failed name resolution after 5, 15 and 60 seconds, then every 5 minutes while the target remains active.
- Ping route details start collecting immediately instead of waiting for the details panel to be expanded.
- Config Generator variable data can remove tabs and trailing whitespace per input source.
- Terminal tab activity stops blinking after one minute and remains indicated by color.
- The Integrated Terminal plus tab opens Quick Launch, Serial Port Launcher and Terminal Server actions directly after the last session tab.
- Terminal output handling, batching, scrollback and follow mode were optimized for long and fast command output.
- Saved topology rediscovery merges refreshed device information while preserving unaffected vIST, IS-IS and Fabric Extend relationships.
- Device Details sorts MAC entries naturally by port and combines matching Q-BRIDGE and Fabric Engine records.
- The default device-download directory is named `NetOps File Transfer`.

## Fixed

- Integrated Terminal commands are no longer duplicated after Enter, and tab completion no longer redraws the command on an extra line.
- Terminal cursor positioning and the first line of command output remain aligned after prompt and screen updates.
- Follow mode resumes reliably and keeps up with active output.
- Multi-command controls now have the same appearance and availability in Single, Side by Side, Stacked and Tiles layouts.
- Ping Monitor zoom preserves mouse-over labels and visibly applies the selected graph range.
- Settings Import gains a vertical scrollbar when the window is too small.
- Multiple selected session folders remain selected when they are moved together.
- Standard popup dialogs can be confirmed with Enter.
- XIQ-SE profile routing controls align correctly with the active application theme.
- Device Details MAC table headers remain readable in both light and dark themes.
- Active switch ports without learned MAC addresses are identified in the port overview.

## Downloads

- `NetOps.Workspace-win-x64-selfcontained.exe`: recommended standalone executable; includes the .NET runtime.
- `NetOps.Workspace-win-x64-frameworkdependent.exe`: smaller executable; requires the matching .NET 10 Desktop Runtime.
- ZIP packages contain the corresponding executable as `NetOps Workspace.exe`.
- `NetOpsRelay-0.1.41-windows-x64-setup.exe`: Windows Relay installer and updater package.
- `NetOpsRelay-0.1.41-linux-x64.run`: self-extracting Linux Relay installer.
- `NetOpsWorkspace.update`: stable-channel update manifest used by the in-app updater.
- `SHA256SUMS.txt` and individual `.sha256` files verify the release assets.

## Upgrade notes

- Existing settings, sessions, profiles, Favorites, terminal button bars and saved topologies are retained.
- The optional Python runtime remains a separate installation.
- Update managed Relays to 0.1.41 to use the current Relay fixes and capabilities.
- Test Relay updates in a maintenance window when upgrading production installations.
