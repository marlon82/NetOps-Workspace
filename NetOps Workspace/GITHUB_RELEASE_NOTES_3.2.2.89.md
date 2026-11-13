## NetOps Workspace 3.2.2 Build 89

Build 89 contains all changes from Build 62 and extends the Relay platform, software-update workflow, topology routing and integrated tools.

### New in Build 89

- **Linux and Windows Relay 0.1.22:** both Relay platforms now use the same version and expose the same secured API for TCP tunnels, SSH/SFTP, SNMP, discovery, polling, ping, probes, XIQ-SE synchronization and image distribution.
- **Windows Relay installer and service:** install a self-contained Windows x64 Relay as a restricted Windows service, including certificates, firewall rule, configuration, image storage, update support and complete uninstall.
- **Richer Relay connection details:** **Settings > Relays > Test** shows Relay version, operating system, API port, allowed target/client CIDRs, storage, retention, parallel limit and supported functions.
- **Relay diagnostics and updates:** diagnostics can be downloaded and opened directly. Linux and Windows Relays can be updated from NetOps Workspace while preserving configuration, certificates and stored images.
- **Relay image library:** list, add and remove retained images in Relay settings. Software Update can select a verified stored image without uploading it again.
- **Efficient multi-device software updates:** a shared image is uploaded to a Relay only once, reused by concurrent devices and distributed directly from Relay to each switch. Logs now identify the Relay-to-device SFTP transfer, target path, progress and verified completion.
- **Route-aware operational tools:** Topology Discovery, topology polling, XIQ-SE synchronization, Ping Monitor, SNMP Checker and Device Details can use the effective Direct or Relay route. LLDP neighbors rejected by the Relay allowlist are skipped instead of cancelling the complete discovery.
- **Topology controls:** the connection-route selector is available without covering saved-topology controls. The link legend is resizable in both directions, adapts its layout to the available width and can be reset to its compact default size.
- **Integrated terminal:** terminal I/O remains responsive while multiline command blocks run, paging behavior is scoped by device family, and interactive multiline paste can pause and continue with `@resume`.
- **Usability:** Relay settings use readable full-width controls, supported RDP window sizes are derived from the current displays, and tool windows retain their own taskbar icons.
- **Validation:** Release builds for NetOps Workspace and both Relay platforms completed successfully with 0 warnings and 0 errors.

---
## Changes already included from Build 62
Build 62 contains all changes from Build 61 and fixes Topology Discovery routing for duplicate target addresses.

### New in Build 62

- **Explicit Topology Discovery route:** the discovery toolbar now offers **Default / inherit**, **Direct connection**, and every configured NetOps Relay.
- **Conflicting session routes resolved:** choosing Direct or a named Relay bypasses ambiguous automatic session lookup when the same host/IP exists in several sessions with different routes.
- **Complete Relay discovery path:** the selected Relay is held for the full SNMP topology-discovery operation, including LLDP/CDP/SONMP expansion, and is registered for subsequent polling and device-detail requests.
- **Saved route:** topology files preserve the selected connection route and restore it when opened again.
- **Default behavior retained:** **Default / inherit** continues to resolve the route from session, folder, and global settings and still reports genuinely ambiguous configurations.
- **Validation:** Release build completed with 0 warnings and 0 errors; 174 Windows/Relay regression assertions passed.

---
## Changes already included from Build 61
## NetOps Workspace 3.2.2 Build 61

Build 61 contains all changes from Build 60 and adds the following Relay wizard and route-display improvements.

### New in Build 61

- **Download the latest Relay installer:** the NetOps Relay install and update wizard can query the published GitHub releases and download the newest `NetOpsRelay-…-linux-x64.run` package directly.
- **Verified download:** the wizard validates the downloaded installer against the SHA-256 digest published with the GitHub asset before selecting it. The user chooses the local save location, and partial or invalid downloads are removed.
- **Detailed completion page:** after installation or update, the wizard shows the result, active Relay version, profile, API endpoint, target-network handling, certificate handling, mutual-TLS connection test, supported functions and parallel-connection limit.
- **Folder Relay routes and inherited badges:** changing only a folder's Relay route is now saved correctly. The session tree shows `RELAY` on that folder and on devices inheriting its route or the global default.
- **What's New:** the in-app summary includes the new Relay installer download and inherited route indicators.
- **Validation:** 171 Windows/Relay regression assertions passed, together with the Configuration Generator and What's New UI checks.

---
## Changes already included from Build 60
Build 60 contains all improvements from Build 59 and adds the following Relay and update changes.

### New in Build 60

- **Relay version display:** **Settings > Relays > Test connection** now shows the software version reported by the active Linux Relay.
- **Legacy Relay detection:** older Relays that do not report a version are identified as legacy installations and receive a clear update recommendation.
- **Relay session badge:** sessions routed through a Relay show a `RELAY` badge directly in the session tree. The tooltip names the effective Relay and indicates when direct connection is attempted first.
- **Improved tunnel errors:** failed session launches include the Relay name, Relay version and target. Relay 0.1.7 reports distinct DNS, routing, timeout, connection-refused and policy errors.
- **Wizard-based Relay updates:** an existing Relay profile changes the NMS-V context-menu action to **Update NetOps Relay...**. The wizard installs the new binary and restarts the service while preserving CIDR networks, API port, certificates, stored images, service account and the existing Windows Relay profile.
- **Relay 0.1.7:** the new Linux package reports its active version through the capabilities API and supports the in-place wizard update.
- **Update channel correction:** NetOps Workspace now checks the `marlon82/NetOps-Workspace` repository for Stable and Beta releases.
- **Validation:** 168 Windows/Relay regression checks and 16 isolated Linux installer, upgrade and uninstall checks passed.

---
## Changes already included from Build 59

This release brings the optional NetOps Relay, major topology and device-detail improvements, readable terminal recording, a multi-device download workflow and the integrated Configuration Generator. It summarizes the main changes since **3.2.1 Build 9**.

### Highlights

- **NetOps Relay:** run terminal, SFTP/SCP, SNMP, discovery, ping, traceroute, port checks, subnet scans and software-image operations from a remote Linux network.
- **Topology Discovery:** improved physical-device identity, link deduplication, port names, Extreme model recognition, device grouping, minimap consistency and label placement.
- **Terminal recording:** optional plain UTF-8 logs per session with configurable folders and filenames, without terminal control sequences or transmitted passwords.
- **Terminal stability:** corrected LF/VT cursor behavior and reliable paged output without overwritten rows or queued Enter keys at the final prompt.
- **Device details:** more complete SNMP data and dedicated front-panel rows for every member of a multi-unit stack.
- **Bulk downloads:** a new progress window shows all selected devices, planned actions, active transfers, completed steps and queued files.
- **Guided software updates:** update one or multiple Fabric Engine / VSP devices either directly or through a NetOps Relay. NetOps Workspace validates and assigns images by device family, shows progress and logs per device, and lets the user enable or disable each step: **Upload**, **Add software**, **Activate**, **Create Fulltech**, and **Save + reboot**. Direct updates transfer the image to each device over SFTP. With a Relay route, each image is uploaded to the Relay once, verified by size and SHA-256, and then distributed in parallel; temporary Relay images are removed after completion or according to the configured retention period.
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

Relay 0.1.7 also provides structured DNS and TCP failure reasons and reads `sysObjectID` during SNMP identity, polling and discovery operations.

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
- Quitting paged Fabric Engine output with `q` immediately restores normal typing, so spaces in the next command are no longer suppressed.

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

### Install NetOps Relay manually on another Linux host

The Relay is not limited to an ExtremeCloud IQ Site Engine appliance. You can install it manually on any compatible **Linux x64 host with systemd** that can reach the required device networks. The installer is self-contained; no separate .NET runtime is required. The host still needs the standard .NET 10 system libraries, including glibc and OpenSSL, plus Bash, tar, xz and sha256sum.

1. Download `NetOpsRelay-0.1.7-linux-x64.run` from this release and copy it to the Linux host.
2. Make the installer executable and run it as root. Replace the example CIDRs with the networks the Relay may access:

   ```bash
   chmod +x NetOpsRelay-0.1.7-linux-x64.run
   sudo ./NetOpsRelay-0.1.7-linux-x64.run --targets "10.20.0.0/16,192.168.50.0/24"
   ```

3. Enter a new password of at least 12 characters for the generated Windows client PFX. This password protects the client certificate; it is not a NetOps feature-unlock password.
4. The installer detects the Linux hostname, DNS suffixes and active IP addresses, creates the server and client certificates, creates the dedicated `netops-relay` account, installs the service and starts it on HTTPS port `7443`.
5. Permit inbound TCP `7443` from the Windows computers that will use the Relay. The installer does not modify the Linux firewall.
6. Read the generated connection information and verify the service:

   ```bash
   sudo cat /etc/netops-relay/connection-info.txt
   sudo systemctl status netops-relay
   sudo journalctl -u netops-relay -n 50 --no-pager
   ```

7. Copy `/etc/netops-relay/netops-client.pfx` securely to the Windows computer. The file is readable only by root on the Linux host.
8. In NetOps Workspace open **Settings > Relays**, select **New**, and enter:
   - a descriptive Relay name;
   - the HTTPS URL from `connection-info.txt`, normally `https://<linux-host>:7443`;
   - the server certificate SHA-256 fingerprint printed by the installer;
   - the copied client PFX and its password;
   - the desired maximum number of parallel connections.
9. Select **Save relay**, then **Test connection**. A successful test displays the Relay capabilities, image-storage path, storage limit, retention and parallel-connection limit.
10. Assign the Relay through **Connection route** globally, on a folder, or on an individual session.

The `--hostname` option can override the preferred certificate endpoint, `--client-networks` can restrict Windows source networks, and `--api-port` can change the API port. Running a newer installer preserves an existing configuration and its certificates. For complete removal, run `sudo bash /opt/netops-relay/uninstall.sh` and confirm with `REMOVE`.

### Upgrade notes

- Existing sessions, profiles and settings remain compatible.
- Relay upgrades preserve their configuration and certificates.
- The **self-contained** Windows package includes the .NET runtime.
- The smaller **framework-dependent** package requires the .NET 10 Desktop Runtime for Windows x64.

### Validation

- Release build: 0 warnings and 0 errors
- Automated regression: 168 checks covering Relay, mTLS, routing, SNMP, topology, terminal, logging, installer, localization and key UI workflows


