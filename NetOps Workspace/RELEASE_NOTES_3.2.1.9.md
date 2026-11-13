## NetOps Workspace 3.2.1 Build 9 (Pre-release)

This pre-release improves topology discovery and device-detail accuracy for managed switches.

### Highlights

- Port discovery now tolerates unavailable optional SNMP tables, so valid interface, status and Auto-Sense data is retained instead of losing the complete port inventory.
- Auto-Sense NNI links are classified correctly and no longer shown as manually configured Fabric Connect links.
- Device Details and link tooltips now present the corrected Auto-Sense state and link classification.

### Downloads

- **Self-contained:** includes the required .NET runtime.
- **Framework-dependent:** smaller download; requires the .NET 10 Desktop Runtime for Windows x64.

This is a pre-release build intended for validation before the next stable release.
