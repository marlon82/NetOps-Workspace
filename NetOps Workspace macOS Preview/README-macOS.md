# NetOps Workspace for macOS 3.2.1.12 Preview

This is the native macOS companion for NetOps Workspace. Separate self-contained packages are supplied for Apple Silicon (`arm64`) and Intel (`x64`); no separate .NET runtime is required.

## Included

- Full manual session management: create, edit, clone and delete sessions
- Manual folder creation and hierarchical session organization
- SSH, Telnet, RDP and serial session definitions
- Per-session username, port, web protocol/port, device type, software, uptime and location
- Fast session search and folder/session detail views
- JSON and CSV import/export plus compatible session-folder storage
- Native SSH and Telnet launch in macOS Terminal
- Native ping and traceroute launch
- HTTP/HTTPS launch using each session's configured web settings
- Native SFTP launch using the configured host, SSH port and username
- Network toolbox with ping/traceroute, TCP/UDP checks, subnet scanning, port scanning, subnet calculation and SNMP checks
- Selectable persistent session-data folder
- Apple Silicon and Intel application bundles

## Platform-specific behavior

- Terminal sessions are handed off to macOS Terminal. The Windows ConPTY/ACLI integrated terminal is not available natively on macOS.
- RDP sessions are handed off through the registered `rdp://` handler and require a compatible macOS RDP client.
- SFTP is opened through the native command-line client.
- Passwords protected with Windows DPAPI cannot be decrypted on macOS. Credentials must be re-entered or supplied by a future Keychain-backed profile implementation.

## Windows-only functions not included

- Windows ActiveX RDP workspace and Windows COM/WMI serial-device integration
- DPAPI credential migration, Windows firewall/shortcut handling and the Windows in-place updater
- Windows-specific ACLI/ConsoleZ integration
- The full WPF topology, synchronized-import and batch-transfer implementations are not yet portable; the macOS build provides the portable session and network-tool workflows instead

## First start

The preview is unsigned and not notarized. Extract the archive, then run:

```bash
chmod +x "NetOps Workspace.app/Contents/MacOS/NetOps Workspace"
xattr -dr com.apple.quarantine "NetOps Workspace.app"
open "NetOps Workspace.app"
```

Use **Data** to choose an existing NetOps Workspace session directory, or start immediately with **New Session** and **New Folder**.

## Validation status

The packages were cross-published and structurally validated on Windows. Final execution, Developer ID signing and Apple notarization require macOS and an Apple Developer certificate.
