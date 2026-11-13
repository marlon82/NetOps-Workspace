## NetOps Workspace 3.2.1 Build 7 (Pre-release)

This pre-release improves Topology Discovery actions and discovery reliability.

### Highlights

- Fabric Extend endpoint addresses are no longer queried as standalone SNMP devices during recursive discovery.
- Topology File Transfer now reuses credentials from an existing session or the SSH profile assigned to the discovered device.
- Multiple Topology File Transfer targets open as separate device tabs.
- The Topology web action is now consistently named **Web**, independent of whether the session uses HTTP or HTTPS.
- IS-IS alternate paths are now labelled **Backup** in Device Details.
- Includes the topology loading and rendering improvements from the previous validation build.

### Downloads

- **Self-contained:** includes the required .NET runtime.
- **Framework-dependent:** smaller download; requires the .NET 10 Desktop Runtime for Windows x64.

This is a pre-release build intended for validation before the next stable release.
