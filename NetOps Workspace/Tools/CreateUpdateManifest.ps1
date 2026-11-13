param(
    [Parameter(Mandatory = $true)] [string] $SelfContainedExe,
    [Parameter(Mandatory = $true)] [string] $FrameworkDependentExe,
    [Parameter(Mandatory = $true)] [string] $Version,
    [Parameter(Mandatory = $true)] [string] $Tag,
    [ValidateSet('Stable', 'Beta')] [string] $Channel = 'Beta',
    [string] $Repository = 'marlon82/NetOps-Workspace',
    [string] $ReleaseNotes = '',
    [string] $OutputPath = 'NetOpsWorkspace.update'
)

$ErrorActionPreference = 'Stop'

function New-Package([string] $Path, [string] $AssetName) {
    $file = Get-Item -LiteralPath $Path
    return [ordered]@{
        name = 'NetOps Workspace.exe'
        assetName = $AssetName
        downloadUrl = "https://github.com/$Repository/releases/download/$Tag/$AssetName"
        size = $file.Length
        sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    }
}

$selfContained = New-Package $SelfContainedExe 'NetOps.Workspace-win-x64-selfcontained.exe'
$frameworkDependent = New-Package $FrameworkDependentExe 'NetOps.Workspace-win-x64-frameworkdependent.exe'

$manifest = [ordered]@{
    schemaVersion = 2
    product = 'NetOps Workspace'
    version = $Version
    channel = $Channel
    repository = $Repository
    targetExecutable = 'NetOps Workspace.exe'
    legacyExecutable = 'ACLI Session Manager.exe'
    releaseNotes = $ReleaseNotes
    # Compatibility for clients released before the two-package updater.
    executable = $selfContained
    packages = [ordered]@{
        selfContained = $selfContained
        frameworkDependent = $frameworkDependent
    }
    archives = [ordered]@{
        selfContained = 'NetOps.Workspace-win-x64-selfcontained.zip'
        frameworkDependent = 'NetOps.Workspace-win-x64-frameworkdependent.zip'
    }
}

$resolvedOutput = [IO.Path]::GetFullPath($OutputPath)
$parent = Split-Path -Parent $resolvedOutput
if ($parent) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
$json = $manifest | ConvertTo-Json -Depth 6
$utf8 = New-Object System.Text.UTF8Encoding($false)
[IO.File]::WriteAllText($resolvedOutput, $json, $utf8)
Write-Host "Created $resolvedOutput"
Write-Host 'Upload these release assets with the manifest:'
Write-Host '  NetOps.Workspace-win-x64-selfcontained.exe'
Write-Host '  NetOps.Workspace-win-x64-frameworkdependent.exe'
Write-Host '  NetOpsWorkspace.update'
