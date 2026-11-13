## NetOps Workspace 3.2.2 Build 2 — Relay Preview

Adds an optional NetOps Relay companion for Linux. Relay options start hidden and disabled. An explicitly provisioned password unlocks the feature for the current application session; a separate registered client certificate authenticates the Windows instance to the Linux service.

- Hidden RELAYS settings tab and hidden session/folder connection-route controls until feature unlock.
- Default, Direct and named-relay routes with session/folder/global precedence and route preservation during synchronized imports.
- HTTPS/WebSocket transport with mutual TLS, exact server-certificate pinning, expiry/name validation and encrypted Windows profile storage.
- Existing terminal, SFTP/SCP, RDP and optional browser access through a loopback TCP bridge.
- Relay-side SNMP operations and the shared topology engine, plus ICMP/TTL, TCP and UDP probes for monitoring and scanning.
- Verified shared software-image staging, parallel SFTP distribution, progress streaming and immediate/retention-based cleanup.
- Linux target/client allowlists, registered device SSH keys for image distribution, bounded resources and structured audit events.

Validation: Windows and Linux publish builds; 36 automated assertions covering feature visibility, password gating, routing, mutual TLS, actual TCP transport, SNMP GET/WALK, network probes and image integrity/storage handling. Linux execution and real-device firmware-update acceptance remain pending. See `NetOps Relay/README.md` for deployment and preview boundaries.
