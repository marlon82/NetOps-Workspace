# NetOps Workspace update packages

Publish exactly two Windows x64 single-file executables:

- `NetOps.Workspace-win-x64-selfcontained.exe` includes the .NET runtime.
- `NetOps.Workspace-win-x64-frameworkdependent.exe` requires the .NET 10 Desktop Runtime.

The application embeds its package flavor at build time. Use these publish properties:

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DistributionFlavor=SelfContained
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DistributionFlavor=FrameworkDependent
```

Generate the JSON manifest after both files have been produced:

```powershell
.\Tools\CreateUpdateManifest.ps1 `
  -SelfContainedExe '.\NetOps.Workspace-win-x64-selfcontained.exe' `
  -FrameworkDependentExe '.\NetOps.Workspace-win-x64-frameworkdependent.exe' `
  -Version '3.2.0.20' `
  -Tag 'v3.2.0.20-beta' `
  -Channel Beta `
  -ReleaseNotes 'Release notes here' `
  -OutputPath '.\NetOpsWorkspace.update'
```

Upload both executables and `NetOpsWorkspace.update` to the same GitHub release. The local installed file remains named `NetOps Workspace.exe`; the updater selects the appropriate release asset from the manifest.
