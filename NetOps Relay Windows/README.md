# NetOps Relay for Windows 0.1.29

This is the Windows x64 service package for the NetOps Relay API. NetOps Workspace can install it locally or on another Windows computer and creates the Relay profile automatically.

## Installation

Open **Settings > Relays > Install Windows Relay...** and select either:

- **Local installation:** the installer is started through UAC on the current computer.
- **Remote installation:** NetOps copies and starts the installer through Windows PowerShell Remoting (WinRM). The account must be an administrator on the destination computer. WinRM over HTTPS is recommended. When WinRM over HTTP is used with an IP address or a workgroup computer, Windows may require an appropriate TrustedHosts configuration.

The wizard obtains the verified Windows installer or accepts a local installer file. It asks for the network policy, API port, certificate identity and client-PFX password. For a remote installation, explicitly entered Windows credentials are held only for the duration of the wizard and are not stored in the Relay profile.

The wizard then:

1. verifies the installer SHA-256 before executing a remotely copied package;
2. installs the service and firewall rule;
3. retrieves and validates the generated client and server certificates;
4. saves the client PFX and Relay profile in NetOps Workspace;
5. tests the mutual-TLS connection.

The certificate and profile are saved before the final connection test. If DNS, routing or firewall access still needs correction, the generated profile remains available under **Settings > Relays** and the installation does not need to be repeated.

The executable can still be installed interactively outside NetOps Workspace:

1. Copy `NetOpsRelay-0.1.29-windows-x64-setup.exe` to the Windows computer that can reach the remote devices.
2. Run the executable and accept the Windows administrator prompt.
3. Enter the target CIDR networks that the Relay may access, for example `10.20.0.0/16,192.168.50.0/24`.
4. Optionally restrict the NetOps Workspace source computers with client CIDRs.
5. Press Enter to use the automatically detected computer name/IP for the certificate, or enter the DNS name/IP used by NetOps Workspace.
6. Confirm the HTTPS API port. The default is `7443`.
7. Enter a new password with at least 12 characters for `netops-client.pfx`.

The installer creates:

- Windows service `NetOpsRelay` (`NetOps Relay`);
- program directory `C:\Program Files\NetOps Relay`;
- configuration and certificates under `C:\ProgramData\NetOps Relay\Config`;
- image staging under `C:\ProgramData\NetOps Relay\Images`;
- a TCP firewall rule for the configured port on Domain and Private profiles;
- an uninstall entry under Windows **Installed apps**.

The service runs under the virtual account `NT SERVICE\NetOpsRelay`. Folder permissions grant the service only the access required for its program, configuration and image storage.

NetOps Workspace 3.2.2.88 and later can display the retained, SHA-256-addressed images for its registered client certificate under **Settings > Relays > Images**.

NetOps Workspace 3.2.2.90 and Relay 0.1.23 add a secured **Image retention** setting in days. It accepts periods from one minute through 3650 days, applies immediately, and remains active after service restarts and Relay updates.

## Add an independently installed Relay manually

Open `C:\ProgramData\NetOps Relay\Config\connection-info.txt`, then open **Settings > Relays > New** in NetOps Workspace and enter:

- **Name:** any descriptive name;
- **Relay API (HTTPS):** the URL printed in `connection-info.txt`;
- **Server certificate SHA-256 fingerprint:** the fingerprint printed in that file;
- **Client certificate (.pfx):** `C:\ProgramData\NetOps Relay\Config\netops-client.pfx`;
- **PFX password:** the password entered during installation.

Save the Relay and select **Test connection**. Afterwards assign the Relay globally, to a folder, to a session, or explicitly in Topology Discovery.

The connection test reports the active Relay version and Windows version. XIQ-SE synchronization uses a dedicated Relay action with the route assigned to the matching XIQ-SE session or inherited from its folder. The service allows the default XIQ-SE API port 8443 through its separate `XiqSeApiPorts` policy setting.

NetOps Workspace can download a bounded diagnostics log from **Settings > Relays**. The local copy is stored at `C:\ProgramData\NetOps Relay\Images\relay-diagnostics.log`. It contains actions, destinations, ports, policy decisions and safe error codes, but no passwords, SNMP credentials or command output.

## Update

After version 0.1.15 has been installed once, **Settings > Relays > Update relay** can securely upload and install a newer Windows Relay package over the existing mutual-TLS connection. The upload is size limited, checked with SHA-256 and accepted only as a NetOps Relay for Windows executable. The service then replaces its fixed installed executable and restarts automatically. Configuration, certificates, target networks, staged images and NetOps Workspace profiles remain unchanged.

Relays older than 0.1.15 need one final manual update because they do not yet expose the restricted remote-update action.

## Uninstall

Use **Settings > Apps > Installed apps > NetOps Relay for Windows > Uninstall**, or run:

```powershell
& 'C:\Program Files\NetOps Relay\NetOps.Relay.Windows.exe' --uninstall
```

Type `REMOVE` when prompted. This removes the service, firewall rule, program directory, configuration, certificates and staged images. Copies of the PFX made outside the managed directories remain untouched.

## Security

The Relay requires mutual TLS, an explicitly registered client certificate and an explicit destination-network allowlist. It exposes defined NetOps operations only and does not provide arbitrary command execution. Credentials sent for an operation are not written to Relay profiles or audit logs.
