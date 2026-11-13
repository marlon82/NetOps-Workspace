## NetOps Workspace 3.2.1 Build 1 (Pre-release)

This pre-release focuses on session access and topology integration.

### Highlights

- Added a per-session web protocol setting so device web interfaces can be opened with either HTTPS or HTTP. HTTPS remains the default.
- Topology Discovery now reuses credentials stored directly in existing sessions, even when no separate CLI profile is assigned.
- Known sessions are matched by management address, host or session name, avoiding unnecessary SSH profile tests.
- Session passwords are resolved only when a terminal is launched and are not copied into saved topology files.

### Downloads

- **Self-contained:** includes the required .NET runtime.
- **Framework-dependent:** smaller download; requires the .NET 10 Desktop Runtime for Windows x64.

This is a pre-release build intended for validation before the next stable release.
