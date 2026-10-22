<p align="center">
  <img src="docs/images/netops-workspace.png" alt="NetOps Workspace" width="112">
</p>

<h1 align="center">NetOps Workspace</h1>

<p align="center">
  A Windows workspace for network access, monitoring, discovery, configuration and software maintenance.
</p>

<p align="center">
  <a href="../../releases/latest">Download</a> ·
  <a href="../../issues">Report an issue</a> ·
  <a href="https://github.com/lgastevens/ACLI-terminal">ACLI Terminal</a>
</p>

## Overview

NetOps Workspace is a Windows desktop application for network administrators who manage switches, routers, firewalls, servers, access points and remote systems. It combines session organization, terminal access, inventory, monitoring, discovery, file transfer and repeatable maintenance workflows in one searchable interface.

Sessions are organized in an inheritable folder tree. Connection profiles, SNMP profiles and optional NetOps Relay routes can be assigned globally, per site/folder or to an individual session. NetOps Workspace is the successor to **ACLI Session Manager** and keeps compatibility with existing session data.

## Feature overview

| Area | Capabilities |
| --- | --- |
| **Session management** | Hierarchical folders, fast multi-attribute search, favorites, multi-selection, drag and drop, cloning, bulk editing and folder summaries. |
| **Terminal access** | Integrated multi-tab terminal, ACLI, SSH, Telnet, terminal servers, serial ports, split views, multi-command input and readable session recording. |
| **Monitoring and scanning** | Ping Monitor, Port Monitor, Port Scanner, IP / Subnet Scanner and SNMP Checker. |
| **Topology** | SNMP/LLDP/CDP/SONMP discovery, polling, device grouping, link classification, device details, front panels, minimap and saved layouts. |
| **File operations** | SFTP/SCP browser, queued transfers, multi-device upload and structured bulk download with progress by device and file. |
| **Software Update** | Guided Fabric Engine/VSP updates with selectable steps, family-aware image assignment, parallel devices and Direct or Relay transfer. |
| **Remote access** | Tabbed RDP workspace, HTTPS device access, configurable port forwarding and relay-backed TCP tunnels. |
| **Imports** | XIQ-SE synchronization, FabricNavigator synchronization and SecureCRT session import. |
| **Configuration tools** | Configuration Generator with command templates, variable columns, CSV import/export and output file generation. |
| **NetOps Relay** | Execute supported operations from a remote Linux or Windows network through mutual TLS and explicit target policies. |

## Session and inventory management

- Organize thousands of sessions into folders for sites, buildings, networks or teams.
- Connect through SSH, Telnet, RDP, serial and web protocols.
- Search by name, IP address, device type, software version, location and other metadata.
- Select devices from the tree, search results or inventory tables and apply bulk actions.
- Edit protocol, address, port, profiles, credentials, polling, route and containing window in bulk.
- Assign sequential ports, clone entries and move devices with a confirmation preview.
- Display inventory summaries by device type and software version and export the tables.
- Inherit the effective connection route and display `RELAY` badges on routed folders and devices.

## Integrated terminal

The integrated terminal can be used alongside the external ACLI terminal engine.

- Multiple terminal tabs and separately named terminal windows.
- Single, side-by-side and stacked layouts with adjustable dividers.
- Search, match-case and whole-word options.
- Configurable dark/light syntax colors, highlighting rules and ACLI aliases.
- Custom command buttons and multi-command input for selected sessions.
- Terminal zoom shared by every tab in a terminal window, scrollback, output following and activity indicators.
- Low-latency interactive input, device-side Tab completion and resumable multiline paste.
- Clipboard copy/paste, including ordered multiline command execution.
- Interactive multiline paste can pause on device interaction and continue with `@resume`.
- Optional plain UTF-8 recording per session with configurable folder and filename placeholders.
- Terminal control sequences are removed from logs and transmitted password input is excluded.
- The default recording pattern is `{Date:yy}\{Date:MM}\{Date:dd}\{SessionName}_{IP}_{Time:HH-mm-ss}.log`.

> ACLI-based sessions require [lgastevens/ACLI-terminal](https://github.com/lgastevens/ACLI-terminal). NetOps Workspace can detect the installation and assist with installing or updating ACLI.

## Monitoring and network tools

### Ping Monitor

Monitor multiple hosts with live latency graphs, minimum/maximum/average values, packet loss, selectable intervals, history navigation and optional CSV recording. New IPv4 entries can reuse the first three octets of an already monitored address. A Relay route measures latency from the Relay network.

### Port Monitor and Port Scanner

Monitor TCP or UDP services continuously or scan a target for listening ports. Checks can run directly or from the selected Relay.

### IP / Subnet Scanner

Discover responding hosts within a network from Windows or from a Relay-connected remote site.

### IP Subnet Calculator

Calculate prefix, subnet mask, wildcard mask, network, broadcast and usable host ranges.

### SNMP Checker

Run SNMP GET/WALK operations with the configured SNMP profiles and route. Device credentials and Relay access remain separate.

## Topology Discovery and device details

- Discover devices through SNMP and merge LLDP, CDP and SONMP neighbor information.
- Select **Default / inherit**, **Direct connection** or a named Relay for each discovery.
- Continue discovery when a neighbor falls outside a Relay target allowlist.
- Deduplicate bidirectional observations while retaining real parallel physical links.
- Identify same-name devices by management address and hardware identity where available.
- Recognize Extreme device models through `sysObjectID` and use IF-MIB names and aliases for port labels.
- Poll device state and show online, ping-only, SNMP-only and unavailable states.
- Filter by device type with live device counts.
- Group large endpoint branches automatically once a configurable threshold is exceeded; keep transit devices visible and open groups inline or in a separate window.
- Exclude individual IPs, CIDR networks and address ranges from direct or Relay discovery.
- Save layouts and route selection, load a default topology and import discovered devices into existing or new folders.
- Inspect front panels, port tables and neighbors. Multi-unit stacks use dedicated odd/even rows per unit.
- Resize and reset the link legend; its entries adapt to the available width and height.

## Secure file transfer and bulk downloads

- Tabbed SFTP/SCP sessions with local and remote file browsers.
- Upload, download, synchronization and reconnect actions.
- Transfer queue with device, paths, progress, speed, ETA and status.
- Upload one file to multiple selected devices.
- Download selected diagnostic content from multiple devices into separate device folders.
- Optional ZIP archive per device.
- Collect logs, configurations, archives, hidden diagnostic files and Fabric Engine fulltech output.
- Follow every device, planned action, active transfer, completed step and queued file in a dedicated progress window.

## Guided software updates

Software Update supports one or multiple Fabric Engine/VSP devices. NetOps Workspace detects the device family, reads `distribution.info`, assigns compatible images and lets the operator enable or disable each step. Installed and target releases are shown separately, and devices already on the target release are skipped:

0. **Cleanup**
1. **Upload**
2. **Add software**
3. **Activate**
4. **Create Fulltech**
5. **Save + reboot**

Direct mode transfers an image to every device over SFTP. With a Relay route, NetOps Workspace stages each SHA-256-addressed image once, verifies it and distributes it from the Relay to the selected switches. Concurrent devices share the same staging operation. Retained Relay images can be listed, added, removed and selected again without uploading them from the Workspace computer.

Per-device status and detail logs show Relay staging, Relay-to-switch SFTP progress, device prompts, commands, output, reboot monitoring and completion. Password input is not recorded.

## NetOps Relay

NetOps Relay is an optional service for networks that the Windows workstation cannot reach directly. Linux x64 and Windows x64 Relay packages share the same API and version. The current release includes Relay **0.1.27**.

Supported operations include:

- TCP tunnels for SSH, SFTP/SCP, RDP and optional browser forwarding;
- SSH terminal and file transfer;
- SNMP GET/WALK, device identity, topology discovery and polling;
- Ping, traceroute probes, TCP/UDP checks and subnet scanning;
- XIQ-SE synchronization on the port configured in the XIQ-SE profile;
- verified software-image staging, storage, reuse and SFTP distribution;
- bounded diagnostics download and restricted in-place updates.

The Relay uses HTTPS/WebSocket with mutual TLS, server-certificate pinning, registered client certificates, explicit target CIDR allowlists, allowed-port policies, resource limits and audit logs. It exposes defined NetOps actions and does not provide arbitrary shell execution.

Connection routes can be inherited globally, from a folder/site or from an individual session. Device SSH/SFTP and SNMP credentials are supplied only for the current operation and remain separate from the Relay certificate.

### Linux Relay

The self-contained Linux x64 installer runs on a compatible systemd host that can reach the target networks:

```bash
chmod +x NetOpsRelay-0.1.22-linux-x64.run
sudo ./NetOpsRelay-0.1.22-linux-x64.run --targets "10.20.0.0/16,192.168.50.0/24"
```

The installer detects local names and addresses, creates the server and client certificates, installs the `netops-relay` account and systemd service, and writes connection information under `/etc/netops-relay`. It does not change the Linux firewall. Upgrades retain configuration, certificates and stored images. Complete removal is available through `/opt/netops-relay/uninstall.sh`.

For a **Virtual ExtremeCloud IQ - Site Engine NMS-V** session, the built-in wizard can upload the installer over SSH, install or update the Relay, retrieve the client PFX, create the Relay profile and test the connection.

### Windows Relay

Run `NetOpsRelay-0.1.22-windows-x64-setup.exe` as administrator on the Windows x64 computer that can reach the target network. The installer creates:

- Windows service `NetOpsRelay`;
- program files under `C:\Program Files\NetOps Relay`;
- configuration, certificates and image storage under `C:\ProgramData\NetOps Relay`;
- a Domain/Private inbound firewall rule for the configured API port;
- an entry under **Installed apps** for complete removal.

Add the Windows Relay manually under **Settings > Relays** using `C:\ProgramData\NetOps Relay\Config\connection-info.txt` and `netops-client.pfx`.

### Add and test a Relay

1. Open **Settings > Relays > New**.
2. Enter a name and the HTTPS endpoint, normally `https://<relay-host>:7443`.
3. Enter the server SHA-256 fingerprint.
4. Select the generated client PFX and enter its password.
5. Save and select **Test**.

The result shows version, operating system, API port, target/client CIDRs, storage, retention, parallel limit and supported functions. The same page can download/open diagnostics, manage retained images and start a supported Relay update.

## Imports and synchronization

### XIQ-SE

Import devices, folders, profiles and metadata from one or more ExtremeCloud IQ Site Engine systems. Linked folders can be resynchronized from the session tree. XIQ-SE API access can run directly or through the route assigned to the XIQ-SE profile/folder.

### FabricNavigator

Import assigned SSH sessions through the FabricNavigator API and keep linked folders synchronized. Saved connections and tokens are protected for the current Windows user. Learn more at [marlon82/FabricNavigator](https://github.com/marlon82/FabricNavigator).

### SecureCRT

Convert existing SecureCRT SSH, Telnet and RDP sessions into the NetOps Workspace folder structure.

## Configuration Generator

Create repeated device configuration from a command template and one or more variable-data columns. Data can be entered directly, imported/exported as CSV, converted from comma-separated values into rows, copied to the clipboard or written to one file or one file per generated row.

## Quick Connect, RDP and serial access

Quick Connect starts temporary sessions without creating permanent entries and accepts a host, comma-separated hosts and IPv4 ranges. The RDP workspace opens multiple remote desktops in tabs and sizes their display windows to supported monitor dimensions. The Serial Launcher detects Windows COM ports and supports standard or custom baud rates.

## Credentials and security

Passwords, profiles and saved API credentials are protected with Windows DPAPI. Legacy credentials are backed up, migrated and verified automatically. **Export secure package** creates a password-protected transfer package that is re-encrypted for the receiving Windows user when imported.

Treat exported packages, client PFX files and API tokens as sensitive. Review diagnostic files before sharing them outside your organization.

## Requirements and installation

- Windows 10 or Windows 11, x64.
- The self-contained package needs no separate .NET installation.
- The smaller framework-dependent package requires the .NET 10 Desktop Runtime for Windows x64.
- ACLI Terminal is required only for ACLI-based SSH/Telnet sessions.

Download the preferred package from the latest release, place `NetOps Workspace.exe` in a writable application folder and start it. Stable and Beta update channels are available in the application settings. Updates use a signed release location plus file-size and SHA-256 validation.

## Data and logs

Compatibility data remains under:

```text
%USERPROFILE%\.acli\ACLISessionManager
```

Application activity is written to `log.txt`; update activity is written to `update.log`. Terminal recording paths are configurable under **Settings > Terminal**. Relay audit and diagnostics locations are shown by the relevant Relay installer and connection test.

## Languages and appearance

- English, German, French and Spanish
- Light and dark themes
- Dedicated icons for standalone tool windows

## Related projects

- [lgastevens/ACLI-terminal](https://github.com/lgastevens/ACLI-terminal) — terminal engine used for ACLI-based connections
- [marlon82/FabricNavigator](https://github.com/marlon82/FabricNavigator) — topology and secure API integration

## Feedback

Bug reports and feature requests are welcome through the repository's [issue tracker](../../issues).