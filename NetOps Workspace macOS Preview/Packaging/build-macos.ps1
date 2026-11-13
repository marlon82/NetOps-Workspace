param(
    [string]$OutputRoot = "Y:\CodexOutput\NetOps Workspace macOS 3.2.1.12"
)

$ErrorActionPreference = "Stop"
$projectRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $projectRoot "NetOps Workspace macOS Preview.csproj"
$readme = Join-Path $projectRoot "README-macOS.md"
$plist = Join-Path $PSScriptRoot "Info.plist"

New-Item -ItemType Directory -Path $OutputRoot -Force | Out-Null

foreach ($runtime in @("osx-arm64", "osx-x64")) {
    $architecture = if ($runtime -eq "osx-arm64") { "Apple-Silicon" } else { "Intel" }
    $staging = Join-Path $OutputRoot ("NetOps-Workspace-macOS-" + $architecture)
    $publish = Join-Path $projectRoot ("bin\Release\net10.0\" + $runtime + "\publish")
    $app = Join-Path $staging "NetOps Workspace.app"
    $macos = Join-Path $app "Contents\MacOS"
    $resources = Join-Path $app "Contents\Resources"

    if (Test-Path $staging) { Remove-Item -LiteralPath $staging -Recurse -Force }
    dotnet publish $project -c Release -r $runtime --self-contained true --nologo

    New-Item -ItemType Directory -Path $macos -Force | Out-Null
    New-Item -ItemType Directory -Path $resources -Force | Out-Null
    Copy-Item -Path (Join-Path $publish "*") -Destination $macos -Recurse -Force
    Copy-Item -LiteralPath $plist -Destination (Join-Path $app "Contents\Info.plist") -Force
    Set-Content -LiteralPath (Join-Path $app "Contents\PkgInfo") -Value "APPL????" -NoNewline
    Copy-Item -LiteralPath $readme -Destination (Join-Path $staging "README-macOS.md") -Force

    $archive = Join-Path $OutputRoot ("NetOps.Workspace.3.2.1.12.macOS-" + $architecture + ".zip")
    if (Test-Path $archive) { Remove-Item -LiteralPath $archive -Force }
    Add-Type -AssemblyName System.IO.Compression
    $archiveStream = [IO.File]::Open($archive, [IO.FileMode]::CreateNew)
    try {
        $zip = [IO.Compression.ZipArchive]::new($archiveStream, [IO.Compression.ZipArchiveMode]::Create, $false)
        try {
            foreach ($file in Get-ChildItem -LiteralPath $staging -Recurse -File) {
                $relative = $file.FullName.Substring($staging.Length).TrimStart('\').Replace('\', '/')
                $entry = $zip.CreateEntry($relative, [IO.Compression.CompressionLevel]::Optimal)
                # Preserve Unix executable permissions for the Mach-O launcher when macOS extracts the archive.
                $entry.ExternalAttributes = if ($relative -eq "NetOps Workspace.app/Contents/MacOS/NetOps Workspace") { -2115174400 } else { -2119958528 }
                $input = [IO.File]::OpenRead($file.FullName)
                try {
                    $output = $entry.Open()
                    try { $input.CopyTo($output) } finally { $output.Dispose() }
                } finally { $input.Dispose() }
            }
        } finally { $zip.Dispose() }
    } finally { $archiveStream.Dispose() }
}
