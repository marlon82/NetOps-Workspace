# NetOps Workspace 3.4.0.17 stable release checklist

## Release identity

- Version: `3.4.0.17`
- Git tag: `v3.4.0.17`
- GitHub release title: `NetOps Workspace 3.4.0.17`
- Channel: `Stable`
- Pre-release: disabled

## Validation

- [ ] Review the working-tree changes intended for the release.
- [ ] Confirm the Release build and automated tests pass.
- [ ] Start both Windows executables on a clean test system.
- [ ] Confirm the self-contained executable starts without a separately installed .NET runtime.
- [ ] Confirm the framework-dependent executable reports or uses the required .NET 10 Desktop Runtime.
- [ ] Validate opening enough Integrated Terminal sessions to overflow the tab strip.
- [ ] Validate the left/right tab navigation and automatic visibility of newly opened tabs.
- [ ] Validate one direct and one Relay-routed connection.
- [ ] Validate topology load, saved filters and Draw.io export.
- [ ] Validate Python CLI execution and one file-transfer operation.
- [ ] Validate a TFTP transfer and its progress display.

## GitHub release

- [ ] Commit the intended source changes.
- [ ] Push the release commit.
- [ ] Create and push annotated tag `v3.4.0.17`.
- [ ] Create a GitHub release from `v3.4.0.17` with pre-release disabled.
- [ ] Use `GITHUB_RELEASE_NOTES_3.4.0.17.md` as the release description.
- [ ] Upload every file from the prepared stable-release directory.
- [ ] Verify that `NetOpsWorkspace.update` and its download URLs use tag `v3.4.0.17`.
- [ ] Download one asset from GitHub and verify its SHA-256 hash.
- [ ] Confirm the in-app stable update check finds version `3.4.0.17`.

