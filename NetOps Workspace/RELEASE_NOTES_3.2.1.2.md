## NetOps Workspace 3.2.1 Build 2 (Pre-release)

This pre-release improves the reliability and visual consistency of Topology Discovery.

### Highlights

- Fixed a Topology Discovery crash when existing CLI profiles contain duplicate internal IDs.
- Duplicate profile IDs are now handled deterministically and recorded in the discovery log for troubleshooting.
- Existing session credentials can still be reused during topology discovery without copying passwords into topology files.
- Reworked the Topology Discovery window icon as a balanced square network symbol so it remains clear in the title bar and Windows taskbar.
- Fixed an integrated-terminal input error where WPF document elements were incorrectly treated as visual elements when opening or interacting with a terminal session.

### Downloads

- **Self-contained:** includes the required .NET runtime.
- **Framework-dependent:** smaller download; requires the .NET 10 Desktop Runtime for Windows x64.

This is a pre-release build intended for validation before the next stable release.
