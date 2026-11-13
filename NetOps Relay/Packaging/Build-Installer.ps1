param(
    [Parameter(Mandatory = $true)][string]$BinaryPath,
    [Parameter(Mandatory = $true)][string]$WorkDirectory,
    [Parameter(Mandatory = $true)][string]$OutputPath,
    [string]$WslDistribution = 'Ubuntu'
)
$ErrorActionPreference = 'Stop'
$relayRoot = Split-Path $PSScriptRoot
$stage = Join-Path ([IO.Path]::GetFullPath($WorkDirectory)) 'payload'
[IO.Directory]::CreateDirectory($stage) | Out-Null
Copy-Item -LiteralPath $BinaryPath -Destination (Join-Path $stage 'NetOps.Relay') -Force
foreach ($file in @('install.sh','uninstall.sh','installer-header.sh')) {
    $text = [IO.File]::ReadAllText((Join-Path $PSScriptRoot $file)).Replace("`r`n","`n")
    [IO.File]::WriteAllText((Join-Path $stage $file), $text, [Text.UTF8Encoding]::new($false))
}
foreach ($file in @('README.md','netops-relay.service')) {
    $text = [IO.File]::ReadAllText((Join-Path $relayRoot $file)).Replace("`r`n","`n")
    [IO.File]::WriteAllText((Join-Path $stage $file), $text, [Text.UTF8Encoding]::new($false))
}
function BashQuote([string]$value) { "'" + $value.Replace("'", "'\''") + "'" }
$resolved = & wsl.exe -d $WslDistribution -- wslpath -a ($stage.Replace('\','/'))
if ($LASTEXITCODE -ne 0 -or !$resolved) { throw 'Unable to resolve WSL stage path.' }
$linuxStage = $resolved.Trim()
$command = 'set -euo pipefail; cd ' + (BashQuote $linuxStage) + '; chmod 0755 NetOps.Relay; bash -n install.sh; bash -n uninstall.sh; sha256sum NetOps.Relay install.sh uninstall.sh netops-relay.service README.md > SHA256SUMS; XZ_OPT=-6 tar --format=ustar --owner=0 --group=0 -cJf ../payload.tar.xz NetOps.Relay install.sh uninstall.sh netops-relay.service README.md SHA256SUMS'
& wsl.exe -d $WslDistribution -- bash -lc $command
if ($LASTEXITCODE -ne 0) { throw 'Linux installer payload creation failed.' }
$archive = Join-Path ([IO.Path]::GetFullPath($WorkDirectory)) 'payload.tar.xz'
$hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
$header = [IO.File]::ReadAllText((Join-Path $stage 'installer-header.sh')).Replace('@PAYLOAD_SHA256@', $hash)
if (!$header.EndsWith("`n")) { $header += "`n" }
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($OutputPath))) | Out-Null
$destination = [IO.File]::Create($OutputPath)
try {
    $bytes = [Text.Encoding]::UTF8.GetBytes($header); $destination.Write($bytes, 0, $bytes.Length)
    $source = [IO.File]::OpenRead($archive)
    try { $source.CopyTo($destination) } finally { $source.Dispose() }
} finally { $destination.Dispose() }
Write-Output ('Linux installer built: ' + $OutputPath)
