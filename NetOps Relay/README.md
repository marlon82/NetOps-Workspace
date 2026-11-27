# NetOps Relay 0.1.40

Version 0.1.23 introduced a secured runtime setting for image retention. NetOps Workspace can set the retention period from one minute up to 3650 days; the value applies immediately and survives service restarts and Relay updates. The Relay also reports its active software version, operating system, API port and configured CIDR networks to NetOps Workspace and can be installed as an in-place update by the Relay wizard. Updates retain the existing configuration, certificates, stored images and service account. XIQ-SE synchronization uses a dedicated Relay action for the appliance API on port 8443. Software image distribution normalizes and validates the short-lived device SSH host-key pin supplied by NetOps Workspace for the current operation. Verified image-cache lookup lets an identical retained image be reused without uploading it again.

Linux companion for NetOps Workspace for Windows. The server uses HTTPS and WebSocket with mutual TLS. It never runs a local shell or accepts arbitrary Linux commands. It requires an explicit client-certificate registry and destination-network allowlist; it refuses to start without them.

## Included

- Byte-preserving TCP tunnels used by the existing ACLI terminal, SFTP/SCP clients, RDP and optional browser port forwarding.
- XIQ-SE synchronization over the assigned session or folder Relay route. Existing Relay configurations receive a separate default `XiqSeApiPorts` allowlist containing port 8443 when the updated service starts.
- SNMP GET/WALK, identity queries, interface polling and topology discovery executed by the same SNMP/LLDP/SONMP/CDP engine used in Windows.
- Relay-side DNS resolution, ICMP/TTL probes, TCP and UDP probes. Windows uses these for Ping Monitor, traceroute, port monitoring/scanning and subnet scanning.
- Software-image staging with declared size, SHA-256 verification, per-client isolation, storage limits, parallel SFTP distribution and live upload progress. NetOps Workspace can list the retained images belonging to its registered client certificate.
- Mandatory registered device SSH host keys for relay-side image distribution.
- Scheduled image cleanup. Windows requests immediate deletion after the update batch unless the relay profile's retention option is enabled. Abandoned images expire using the server's retention policy.
- Structured audit events through systemd/journald, without request bodies, credentials or device command output.

## Windows feature access

NetOps Workspace 3.2.2.5 includes a common password verifier generated from the configured access-password file. Only a random salt and PBKDF2-SHA256 verifier (600,000 iterations) are embedded, never the password itself. The source password file is needed only when building or changing the distribution password; client computers do not need it and do not need to provision their own password.

On a computer that has never been activated, the RELAYS tab and route fields are hidden. Open Settings > **Erweiterte Funktionen…**, enter the common password once and choose **Dauerhaft freischalten**. Activation is saved in `%ProgramData%\NetOps Workspace\FeatureAccess\relay-activation.secure`, protected by Windows DPAPI LocalMachine and file permissions. It is loaded automatically on future starts and applies to all Windows users on that computer. Other computers still need one initial password entry. Relay profiles and certificate passwords remain separately protected with DPAPI CurrentUser.

**Erweiterte Funktionen sperren** explicitly revokes the remembered activation and closes this process's relay tunnels. The activating user or a Windows administrator can revoke/write the shared activation; other users have read access. Open instances retain their process state until closed. A shared activation is a feature-visibility gate, not an OS authorization boundary. Relay API access independently requires a registered client certificate and private key.

The embedded verifier is kept stable while the password remains unchanged, so routine rebuilds and updates retain activation. Rotating the distribution password or replacing its verifier requires reactivation. Corrupt or copied machine activation data fails closed. The legacy per-user password-setup files from 3.2.2.2 are ignored by this version. `UnlockRelayAccess.cmd` opens the one-time activation dialog; `--configure-relay-access` remains an alias for backwards compatibility and no longer changes the distribution password.

## Compact Linux installer

The self-contained Linux x64 installer includes the service executable, systemd unit, configuration setup and TLS certificate generation in one checksum-verified XZ-compressed file:

```sh
sudo bash NetOpsRelay-0.1.40-linux-x64.run
```

It automatically reads the configured Linux hostname, DNS suffixes and active non-loopback IP addresses and includes them as certificate Subject Alternative Names. It prints a suggested API URL and writes the URL/fingerprint to `/etc/netops-relay/connection-info.txt`. It asks only for allowed target CIDRs and a new password for the Windows client PFX certificate. This PFX password is separate from the Windows feature-unlock password. The installer creates a dedicated `netops-relay` system account, installs under `/opt/netops-relay`, creates server and registered client certificates under `/etc/netops-relay`, protects their file permissions, configures the image directory and enables/starts the systemd service.

For unattended setup, provide the target networks as arguments (optionally override the preferred endpoint using `--hostname`) and send the PFX password through stdin using `--pfx-password-stdin`; passwords are never accepted as command-line arguments. `--no-start` installs without starting/enabling the service. `--client-networks` adds an optional source-IP allowlist. `--help` lists all options. Existing configuration and certificates are retained on upgrade.

Transfer `/etc/netops-relay/netops-client.pfx` securely to Windows and use the server certificate SHA-256 fingerprint printed by the installer in the Windows relay profile. The PFX is readable only by root on a real system installation. The service runs as the dedicated unprivileged account with `CAP_NET_RAW` for ICMP. The installer does not change the firewall; permit inbound TCP 7443 from the intended Windows clients. Register device SSH host keys in `SshHostKeySha256` before relay-side software-image distribution.

Requires Linux x64 with systemd, Bash, tar, xz, sha256sum, standard account/file utilities and the normal system libraries for .NET 10 (OpenSSL, glibc). No separately installed .NET runtime, Python or OpenSSL command-line utility is needed for installation. Certificates expire after one year and should be renewed administratively before expiry.

`--root /absolute/test-directory` is an isolated validation mode: it skips real account/systemd changes and keeps files under that prefix. It is not a production service installation.

## Linux setup

Publish from the project root:

```powershell
dotnet publish '.\NetOps Relay\NetOps Relay.csproj' -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -o '.\work\relay-linux-x64'
```

Use `linux-arm64` for an ARM64 Linux host. Copy the published executable and deployment files to Linux. The supplied self-contained binary needs no separately installed .NET runtime; it still needs the operating system libraries required by .NET 10, including OpenSSL. The relay uses invariant globalization and does not require ICU.

Create a dedicated Linux account and directories:

```sh
sudo useradd --system --home /var/lib/netops-relay --shell /usr/sbin/nologin netops-relay
sudo install -d -o root -g netops-relay -m 0750 /etc/netops-relay
sudo install -d -o root -g root -m 0755 /opt/netops-relay
sudo install -d -o netops-relay -g netops-relay -m 0700 /var/lib/netops-relay/images
sudo install -m 0755 NetOps.Relay /opt/netops-relay/NetOps.Relay
sudo install -o root -g netops-relay -m 0640 appsettings.example.json /etc/netops-relay/appsettings.json
```

Generate a server certificate whose SAN matches the hostname entered in Windows. The following names are examples; replace them before running:

```sh
openssl req -x509 -newkey rsa:3072 -nodes -days 365 -subj '/CN=relay.example.net' \
  -addext 'subjectAltName=DNS:relay.example.net' -addext 'extendedKeyUsage=serverAuth' \
  -keyout server.key -out server.crt
openssl req -x509 -newkey rsa:3072 -nodes -days 365 -subj '/CN=NetOps-Frankfurt' \
  -addext 'extendedKeyUsage=clientAuth' -addext 'keyUsage=digitalSignature' \
  -keyout client.key -out client.crt
openssl pkcs12 -export -out netops-client.pfx -inkey client.key -in client.crt
openssl x509 -in server.crt -noout -fingerprint -sha256
openssl x509 -in client.crt -noout -fingerprint -sha256
sudo install -o root -g netops-relay -m 0640 server.key /etc/netops-relay/server.key
sudo install -o root -g netops-relay -m 0640 server.crt /etc/netops-relay/server.crt
```

The PFX export asks for a password. Transfer the PFX securely to the intended Windows user. The relay needs the client's certificate fingerprint, not its private key. Keep its private key out of the deployment directory and remove temporary unencrypted key copies after secure provisioning.

Edit `/etc/netops-relay/appsettings.json`:

- `RegisteredClientCertificateSha256`: one 64-character hexadecimal certificate fingerprint per registered instance, without colons or `SHA256=`.
- `TargetNetworks`: explicit IPv4/IPv6 CIDRs, for example `10.20.0.0/16`. No implicit unrestricted default.
- `ClientIpAllowlist`: optional CIDRs of Windows clients. Empty disables only the source-IP restriction, never certificate authentication.
- `TcpPorts` / `UdpPorts`: allow exactly the device/service ports required. Port scans are restricted to this list.
- `XiqSeApiPorts`: XIQ-SE API ports available to synchronization through the Relay; the default is `8443`.
- `ImageDirectory`, `MaxImageBytes`, `MaxStorageBytes`, `RetentionMinutes`, `MaxParallelConnections`: operational limits controlled by the server.
- `SshHostKeySha256`: approved device keys, using `address:port` as key and the OpenSSH `SHA256:base64` fingerprint as value. Example: `"10.20.1.5:22": "SHA256:approvedFingerprint"`. Obtain and verify the device fingerprint through a trusted administrative channel.

Install the service:

```sh
sudo install -m 0644 netops-relay.service /etc/systemd/system/netops-relay.service
sudo systemctl daemon-reload
sudo systemctl enable --now netops-relay
sudo journalctl -u netops-relay -f
```

NetOps Workspace can also download a bounded diagnostics log from **Settings > Relays**. Its local copy is stored below the configured image directory, normally `/var/lib/netops-relay/images/relay-diagnostics.log`. It records actions, destinations, ports, policy decisions and safe error codes without passwords, SNMP credentials or command output.

The service runs without root. `CAP_NET_RAW` permits ICMP/TTL probes. Permit inbound TCP 7443 from the intended Windows clients in the Linux firewall. When using a reverse proxy, preserve client-certificate authentication and WebSocket upgrades; this preview is intended for a direct TLS connection.

## Configure Windows

After the one-time computer activation, add a relay under Settings > RELAYS:

1. Name and HTTPS origin, for example `https://relay.example.net:7443`.
2. Exact SHA-256 fingerprint of the relay certificate. Name/SAN and expiry are checked as well; certificate changes require an explicit profile update.
3. Registered PFX client certificate and its password.
4. Parallelism, optional default route, optional direct-first TCP fallback and image retention.
5. **Verbindung testen** checks mTLS and reports supported capabilities and effective server storage limits.

Choose **Default / inherit**, **Direct**, or a named relay in a session or folder. The nearest explicit setting wins: session, parent folders up to session root, global default. Missing assigned relays fail explicitly rather than sending credentials by another route. Direct-first applies to TCP reachability only; SNMP/ICMP use the chosen relay. Identical discovered addresses on different relays need an explicit session route before an operation.

## Implementation boundaries and validation

The Windows terminal and software-update CLI engine remain in Windows and use an end-to-end encrypted SSH connection through the relay TCP transport. Existing firmware command handling, confirmation handling and logs are reused. The relay itself handles staged-image SFTP distribution. This avoids introducing a separate general-purpose remote shell API.

The browser option is local port forwarding. HTTPS device certificates may not match `127.0.0.1`, and sites requiring their original HTTP Host header may need additional configuration. Certificate validation is never disabled. Local COM ports and provider import APIs remain their existing direct workflows.

Topology discovery results are returned after discovery; this preview does not stream individual discovery progress records. Software image distribution streams progress. Optional reverse-DNS labels still use the Windows resolver. Temporary request credentials live in managed memory and are not written to relay profiles, images or audit logs.

Windows and relay builds, permanent machine activation across process restarts, relay-control visibility, routing, mTLS, TCP transport, images, allowlists, SNMP GET/WALK and probes have automated verification. The self-extracting installer is exercised on Ubuntu WSL using an isolated prefix, including generated client registration and actual Linux service execution. A production systemd installation and real-device SFTP/firmware-update acceptance test are still required before production deployment.

## Complete removal

Use either the installed uninstaller or the installer package:

```sh
sudo bash /opt/netops-relay/uninstall.sh
# Alternative:
sudo bash NetOpsRelay-0.1.40-linux-x64.run --uninstall
```

Confirm by typing `REMOVE`. For unattended removal add `--yes`. The service is stopped and disabled first. The uninstaller removes `/opt/netops-relay`, `/etc/netops-relay` (including certificates, private keys and exported client PFX), `/var/lib/netops-relay` (including staged images), the systemd unit and its drop-ins, and the dedicated user/group created by the installer. It reloads systemd afterwards. Reinstallation creates new certificates; update the Windows relay profile accordingly.

Upgrading a 0.1.2 installation with this installer retains configuration/certificates and installs the uninstaller. A matching previous installation with its dedicated, locked system account is recognized during upgrade. Accounts already present before a fresh installation, or shared groups used by other accounts, are retained. Changed account identity or redirected/mounted managed paths cause removal to stop before deleting files. Isolated `--root` mode never changes real accounts or services.

Shared journald history is retained; deleting it would affect other services. Copies exported outside the managed directories (for example a PFX on Windows), a manually configured external image directory and the downloaded installer itself are not removed. The installer does not create these external copies. Firewall rules and network configuration are not modified by installation or removal.

The Windows relay UI follows the selected English, German, French or Spanish language, including activation, route choices, validation, connection-test messages and relay upload progress.

## Windows installation wizard (NetOps Workspace 3.2.2.6)

After unlocking relay access, right-click one session or topology device whose type is exactly `Virtual ExtremeCloud IQ - Site Engine NMS-V`, then select **Set up NetOps Relay…**. Other device types, folders and multiple selections do not offer this action.

1. Verify the Linux SSH username/password (prefilled from the assigned SSH profile where available). The session SSH port and current connection route are used. The account must be root or have passwordless `sudo`; the wizard does not change sudo policy.
2. Choose the Linux x64 `.run` installer, permitted target CIDRs, relay name, API port and client-PFX password (at least 12 characters, entered twice).
3. Review, start installation and verify the displayed SSH host-key fingerprint against the server. SFTP is pinned to the same accepted host key.

The wizard uses a private remote staging directory, verifies the uploaded SHA-256, passes the PFX password only through SSH stdin, runs the installer, obtains the client PFX and server certificate through the authenticated SSH connection, and tests mutual TLS using the exact server certificate pin. Client PFX files are saved under the user's private application-data `RelayCertificates` directory with restricted Windows ACLs. Certificate passwords stay in the encrypted per-user relay profile store. SSH passwords are not added to the relay profile.

A profile is saved only after the connection test succeeds. An existing matching API profile keeps its ID, default status and routing options. Existing Linux configuration is preserved: its API port and permitted networks must match, and the original PFX password is required. Failed setup removes the new local certificate and attempts to remove remote staging data; an already completed Linux installation is retained so the user can correct reachability or credentials and retry. No session route or global default is changed automatically. The server firewall must allow access to the chosen API port.

The wizard is translated in English, German, French and Spanish. Settings now open as a reusable normal, unowned, non-modal window from the main window, Ping Monitor and Topology Discovery.

Verification covers the wizard orchestration through a controlled SSH-transport substitute, certificate import, profile persistence, failure cleanup, installer hash mismatch, input validation, exact device filtering, feature gating, translations and modeless settings behavior. The existing live mutual-TLS relay transport tests also pass. Deployment on a real NMS-V appliance remains an environment-specific installation check.
