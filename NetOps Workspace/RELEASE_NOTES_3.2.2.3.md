## NetOps Workspace 3.2.2 Build 3 — Persistent Relay Activation

All installations of this distribution accept the shared password configured by the build administrator. Windows packages contain only a salted PBKDF2 verifier, never the password. An initial successful password entry remembers activation for the computer and all its Windows users, including subsequent application starts.

- Machine activation stored under ProgramData with DPAPI LocalMachine and restricted write permissions.
- Relay profiles and certificate passwords retain their per-user DPAPI protection.
- Unactivated computers keep relay controls hidden and use direct connections.
- Explicit locking revokes remembered activation; ordinary application exits do not.
- Stable embedded verifier preserves activation across builds using the same configured password.
- NetOps Relay 0.1.1 ships as a compact, self-extracting Linux x64 installer with configuration, dedicated account, TLS/client-certificate generation and systemd integration. Existing certificates/configuration survive upgrades.
- The Linux service uses invariant globalization and needs no ICU library or separately installed .NET runtime.

Validation: 40 Windows assertions, including child-process persistence and user-data independence; actual Linux execution and 9 installer checks in an isolated Ubuntu WSL prefix. Production systemd installation and real-device firmware-update acceptance remain separate deployment checks.
