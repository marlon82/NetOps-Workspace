# NetOps Workspace 3.4.1 Build 13 Beta

This beta contains the accumulated NetOps Workspace 3.4.1 improvements for terminal workflows, monitoring, configuration generation, XIQ-SE synchronization, TFTP and topology discovery.

## What's new

- Per-profile XIQ-SE synchronization policies with global inheritance.
- Time-range zoom and clipboard target import in Ping Monitor.
- Multiple freely named Integrated Terminal button bars with optional device matching.
- MAC forwarding database in Device Details, including Fabric Engine and I-SID entries.
- Multiple Configuration Generator windows with a dedicated application icon.
- Refreshable TFTP interfaces and a browsable, copyable TFTP file list.

## Changed

- Configuration Generator can remove tabs and trailing whitespace per variable-data column.
- Integrated Terminal activity blinking stops after one minute while unread activity remains highlighted.
- Settings Import remains usable in small windows through vertical scrolling.
- Topology rediscovery now merges newly reported neighbours directly into the existing map.

## Fixed

- Reduced duplicate commands, shifted output and tab-completion line errors in the Integrated Terminal.
- Improved Follow behavior after delayed terminal layout and scrolling events.
- Unified the Multi-command control in Single, Side by side, Stacked and Tiles layouts.
- Preserved Ping Monitor mouseover labels while using a custom zoom range.
- Preserved vIST and IS-IS details when an individual SNMP refresh returns incomplete data.
- Kept separate Fabric Extend tunnels distinct by local port, remote port and tunnel name.

## Packages

- **Self-contained:** includes the required .NET runtime.
- **Framework-dependent:** smaller download and requires the .NET 10 Desktop Runtime.

This is a beta release intended for testing before the next stable release.
