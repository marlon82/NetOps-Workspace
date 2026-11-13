param(
    [Parameter(Mandatory = $true)][string]$InputPath,
    [Parameter(Mandatory = $true)][string]$OutputPath
)
$ErrorActionPreference = 'Stop'
try {
    if (!(Test-Path -LiteralPath $InputPath -PathType Leaf)) {
        if (Test-Path -LiteralPath $OutputPath -PathType Leaf) { exit 0 }
        throw 'Password source missing; configure RelayAccessPasswordFile for this build.'
    }
    $password = [IO.File]::ReadAllText($InputPath).TrimEnd([char[]]"`r`n")
    if ($password.Length -lt 12 -or $password.Contains("`r") -or $password.Contains("`n")) { throw 'The access password must be one line with at least 12 characters.' }
    $iterations = 600000
    # Keep the same verifier while the password stays unchanged, including across build configurations.
    if (Test-Path -LiteralPath $OutputPath -PathType Leaf) {
        $existing = [IO.File]::ReadAllText($OutputPath) | ConvertFrom-Json
        if ($existing.Version -eq 2 -and $existing.Iterations -eq $iterations) {
            $derive = [Security.Cryptography.Rfc2898DeriveBytes]::new($password, [Convert]::FromBase64String($existing.Salt), $iterations, [Security.Cryptography.HashAlgorithmName]::SHA256)
            try { $same = [Convert]::ToBase64String($derive.GetBytes(32)) -eq $existing.Hash } finally { $derive.Dispose() }
            if ($same) { $password = $null; exit 0 }
        }
    }
    $salt = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($salt) } finally { $rng.Dispose() }
    $derive = [Security.Cryptography.Rfc2898DeriveBytes]::new($password, $salt, $iterations, [Security.Cryptography.HashAlgorithmName]::SHA256)
    try { $hash = $derive.GetBytes(32) } finally { $derive.Dispose() }
    $password = $null
    $record = [ordered]@{ Version = 2; Iterations = $iterations; Salt = [Convert]::ToBase64String($salt); Hash = [Convert]::ToBase64String($hash) }
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($OutputPath))) | Out-Null
    [IO.File]::WriteAllText($OutputPath + '.new', ($record | ConvertTo-Json -Compress), [Text.UTF8Encoding]::new($false))
    Move-Item -LiteralPath ($OutputPath + '.new') -Destination $OutputPath -Force
} catch {
    [Console]::Error.WriteLine('Relay password verifier preparation failed. Check the configured password source and output path.')
    exit 1
}
