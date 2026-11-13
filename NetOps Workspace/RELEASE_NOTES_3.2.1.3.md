## NetOps Workspace 3.2.1 Build 3 (Pre-release)

This pre-release resolves two reliability issues found during Build 2 validation.

### Highlights

- Fixed an integrated-terminal error where WPF document elements were incorrectly passed to the visual-tree API when opening or interacting with terminal sessions.
- Fixed a Topology Discovery crash when existing CLI profiles contain duplicate internal IDs.
- Duplicate profile IDs are now handled deterministically and recorded in the discovery log.
- Existing session credentials can still be reused during topology discovery without copying passwords into topology files.
- Reworked the Topology Discovery window icon as a balanced square network symbol.

### Downloads

- **Self-contained:** includes the required .NET runtime.
- **Framework-dependent:** smaller download; requires the .NET 10 Desktop Runtime for Windows x64.

This is a pre-release build intended for validation before the next stable release.
