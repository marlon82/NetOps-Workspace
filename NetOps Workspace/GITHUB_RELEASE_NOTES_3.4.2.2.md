# NetOps Workspace 3.4.2 Build 2 Beta

This beta introduces the first NetOps Workspace 3.4.2 improvements for terminal window management, session search and temporary SSH file transfers.

## What's new

- Open Integrated Terminal windows can be renamed; the custom name is shown in the window title and on the taskbar.
- Integrated SSH File Server for temporary SFTP and SCP transfers with an on-demand SFTPGo runtime.

## Changed

- Session search results are highlighted without automatically selecting every matching device.
- Double-clicking a search result opens only the device that was clicked.
- TFTP Server and SSH File Server are available under Access & configuration in both tool-menu layouts.
- SSH File Server uses the NetOps card layout with grouped settings and clear runtime, Start and Stop states.
- SSH runtime installation displays download percentage, transferred size and a separate verification phase.

## Fixed

- SSH File Server runtime installation selects the correct x64 executable from packages that also contain x86 and ARM64 variants.

## Downloads

- `NetOps.Workspace-win-x64-selfcontained.exe`: recommended standalone executable; includes the .NET runtime.
- `NetOps.Workspace-win-x64-frameworkdependent.exe`: smaller executable; requires the matching .NET 10 Desktop Runtime.
- `NetOpsWorkspace.update`: beta-channel update manifest used by the in-app updater.
- `SHA256SUMS.txt` and individual `.sha256` files verify the release assets.

This is a beta release intended for testing before the next stable release.
