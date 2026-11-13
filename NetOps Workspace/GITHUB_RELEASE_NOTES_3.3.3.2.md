## What's new
- Session folders and sessions can now be sorted by name, IP address, device type or location, with folders first, sessions first or a mixed tree.
- A new **Manual order** mode allows folders and sessions to be arranged by drag and drop. A visible insertion line or folder outline shows the exact destination.
- Favorites now support nested folders and drag-and-drop organization without changing the physical session folders.

## Changed
- The selected tree sorting mode and manually arranged order are persisted across searches, reloads and application restarts.
- The original name-based order is explicitly marked as the default sorting mode.
- Existing flat Favorites are migrated automatically, and removing a Favorites folder keeps its content by moving it one level up.
- File uploads request a destination path and validate that path for the selected devices; longer directory operations display a loading indicator.
- Integrated-terminal login timing can be adjusted, and Settings no longer blocks already open terminal sessions.

## Fixed
- Closing an integrated terminal while ACLI or SSH is still logging in no longer leaves helper processes behind or triggers a `cmd.exe` application error.
- Terminal cleanup now safely handles late callbacks and ConPTY pipe handles after the window has closed.
- Linux and FabricEngine/VOSS input handling was refined for Backspace, Enter, transparent mode and prompt/resize behavior.
- Terminal command styling and workspace layout icons now use consistent weights and rendering.

## Downloads
- **Self-contained**: no separate .NET Desktop Runtime required.
- **Framework-dependent**: smaller download; requires the matching .NET Desktop Runtime.
- ZIP packages contain the corresponding `NetOps Workspace.exe`.
- SHA-256 checksum files are included for every asset.
- Current Linux and Windows NetOps Relay installers are included for convenience.
