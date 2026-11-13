## NetOps Workspace 3.2.2 Build 58

This release brings the optional NetOps Relay, major topology and device-detail improvements, readable terminal recording, a multi-device download workflow and the integrated Configuration Generator. It summarizes the main changes since **3.2.1 Build 9**.

### Highlights

- **NetOps Relay:** run terminal, SFTP/SCP, SNMP, discovery, ping, traceroute, port checks, subnet scans and software-image operations from a remote Linux network.
- **Topology Discovery:** improved physical-device identity, link deduplication, port names, Extreme model recognition, device grouping, minimap consistency and label placement.
- **Terminal recording:** optional plain UTF-8 logs per session with configurable folders and filenames, without terminal control sequences or transmitted passwords.
- **Terminal stability:** corrected LF/VT cursor behavior and reliable paged output without overwritten rows or queued Enter keys at the final prompt.
- **Device details:** more complete SNMP data and dedicated front-panel rows for every member of a multi-unit stack.
- **Bulk downloads:** a new progress window shows all selected devices, planned actions, active transfers, completed steps and queued files.
- **Configuration Generator:** command templates, multiple variable-data columns, CSV import/export and per-column comma-to-line conversion are now integrated into NetOps Workspace.
- **Tools and UI:** compact grouped tool menus, dedicated window/taskbar icons and more consistent Light/Dark settings pages.

### NetOps Relay

The Relay is an optional self-contained Linux service using HTTPS/WebSocket and mutual TLS. Server-certificate pinning, registered client certificates, target-network allowlists and bounded resource settings protect every operation. The API exposes defined NetOps actions only and does not accept arbitrary shell commands.

Relay settings are available without a feature-unlock password. Connection routes can be inherited globally, by folder or by session as **Default**, **Direct** or a named Relay.

The compact Linux installer:

- detects the configured hostname, DNS names and active IP addresses;
- creates the server and client certificates;
- installs the dedicated account, configuration, directories and systemd service;
- preserves configuration and certificates during upgrades;
- includes a complete uninstaller for managed Relay files, service and account.

For sessions of type **Virtual ExtremeCloud IQ - Site Engine NMS-V**, the setup wizard can upload and verify the installer over SSH, install or update the Relay, retrieve the client PFX, create the Windows Relay profile and test the mTLS connection. Existing session or SSH-profile credentials are reused where available.

Relay 0.1.6 also provides structured DNS and TCP failure reasons and reads `sysObjectID` during SNMP identity, polling and discovery operations.

### Topology and device details

- Improved merging of LLDP, CDP, SONMP and SNMP observations.
- Reduced duplicate physical links and corrected separation of same-name devices with different MAC identities, including Broadcom multi-port devices.
- Canonical Extreme model names based on `sysObjectID`.
- Assigned SNMPv3 profiles are no longer overwritten by a successful discovery using `public`.
- IF-MIB aliases provide correct port names instead of raw interface indexes where available.
- Device-type filters show the number of devices currently present.
- Device groups can open inline or in a separate topology window.
- Existing folders can be selected when importing discovered devices, with an option to create a new folder.
- The configured default-topology directory is used when saving topology files.
- Multi-unit stacks use separate odd/even front-panel rows per unit and support vendor-specific port labels such as `A1` and `A2`.
- Link details, discovery progress and status bars no longer contain broken encoding characters.

### Integrated terminal

- Configure automatic recording, log root and filename pattern under **Settings > Terminal**.
- Default pattern: `{Date:yy}\{Date:MM}\{Date:dd}\{SessionName}_{IP}_{Time:HH-mm-ss}.log`
- Folder placeholders are created automatically.
- ANSI/VT control data is removed from logs and recognizable received credentials are masked.
- Transmitted keystrokes are intentionally excluded so typed passwords are never written to disk.
- **Output & log** combines recording and output actions and can open the current log folder in Explorer.
- Faster ordered input handling and improved multi-command cleanup.

### Other improvements

- Added the **IP / Subnet Scanner** for discovering hosts in local or Relay-connected networks.
- Added the **IP Subnet Calculator** for address, mask, wildcard, prefix, network and host-range calculations.
- Ping Monitor can complete the first three octets from an already monitored IPv4 address.
- Relay errors distinguish DNS failure, missing route, refused connection, timeout and policy rejection.
- Software-version and device-type exports are attached directly to their tables.
- PoE indicators are centered on their topology links.
- Settings open as a normal reusable window instead of staying topmost.
- Relay and setup-wizard text is available in English, German, French and Spanish.
- The refreshed **What's New** dialog is shown once after upgrading to this build.

### Upgrade notes

- Existing sessions, profiles and settings remain compatible.
- Relay upgrades preserve their configuration and certificates.
- The **self-contained** Windows package includes the .NET runtime.
- The smaller **framework-dependent** package requires the .NET 10 Desktop Runtime for Windows x64.

### Validation

- Release build: 0 warnings and 0 errors
- Automated regression: 175 checks covering Relay, mTLS, routing, SNMP, topology, terminal, logging, installer, localization and key UI workflows
