# ACLI Session Manager 3.1.0 (Build 19)

Version 3.1 introduces an integrated terminal workspace while retaining ConsoleZ as a selectable compatibility option.

## Highlights

- **Integrated ACLI terminal:** Open multiple sessions as tabs, rename tabs, and arrange selected sessions in horizontal or vertical split views.
- **Terminal productivity tools:** Search live terminal output with case-sensitive and whole-word matching, open the current ACLI session log, and create reusable command buttons.
- **Custom terminal appearance:** Configure independent ANSI syntax-color palettes for light and dark mode.
- **Terminal-server integration:** Browse ACLI terminal-server definitions, launch them directly, or copy selected entries into the Session TreeView.
- **Inventory overview:** Review sortable *Devices by Type* and *Devices by Software* tables. Add inventory values directly to the session search using AND or OR filters.
- **ACLI configuration management:** Edit user-specific `acli.ini` settings and view, add, or override ACLI aliases through the modern interface.
- **Improved profile security:** Connection profiles are automatically migrated from the legacy XML pair to one Windows DPAPI-encrypted `Profiles.secure` file, with backup and verification before cleanup.
- **Safer terminal handling:** Optionally warn before closing terminal windows that still contain active sessions.

## Example workflows

- Select several sessions and launch them into one integrated terminal window, then display selected tabs side by side.
- Right-click a software version in *Devices by Software* and add it to the current search with **AND** to identify a specific device type running that version.
- Customize syntax colors under **Settings → Terminal → Syntax colors** for independent light- and dark-mode palettes.

> ACLI Terminal remains required: [lgastevens/ACLI-terminal](https://github.com/lgastevens/ACLI-terminal)
