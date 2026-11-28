# Authenticode-sign Windows build outputs.
# Required environment (never commit the values). Provide one of:
#   WINDOWS_CODESIGN_THUMBPRINT   certificate in the current user's store
# or
#   WINDOWS_CODESIGN_PFX_PATH
#   WINDOWS_CODESIGN_PFX_PASSWORD
# Optional:
#   WINDOWS_TIMESTAMP_URL         defaults to http://timestamp.digicert.com
param(
    [Parameter(Mandatory = $true)]
    [string]$Path
)

$ErrorActionPreference = "Stop"
$timestamp = if ($env:WINDOWS_TIMESTAMP_URL) { $env:WINDOWS_TIMESTAMP_URL } else { "http://timestamp.digicert.com" }

if ($env:WINDOWS_CODESIGN_THUMBPRINT) {
    $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Thumbprint -eq $env:WINDOWS_CODESIGN_THUMBPRINT } | Select-Object -First 1
    if (-not $cert) { throw "No certificate with thumbprint $($env:WINDOWS_CODESIGN_THUMBPRINT)." }
    Set-AuthenticodeSignature -FilePath $Path -Certificate $cert -TimestampServer $timestamp -HashAlgorithm SHA256 | Out-Null
} elseif ($env:WINDOWS_CODESIGN_PFX_PATH) {
    if (-not $env:WINDOWS_CODESIGN_PFX_PASSWORD) { throw "Set WINDOWS_CODESIGN_PFX_PASSWORD." }
    $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2(
        $env:WINDOWS_CODESIGN_PFX_PATH,
        $env:WINDOWS_CODESIGN_PFX_PASSWORD,
        [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::Exportable)
    Set-AuthenticodeSignature -FilePath $Path -Certificate $cert -TimestampServer $timestamp -HashAlgorithm SHA256 | Out-Null
} else {
    Write-Warning "Windows signing secrets are not set. $Path was left unsigned."
    exit 0
}

Write-Host "Signed $Path"
