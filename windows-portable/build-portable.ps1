param(
    [switch]$RequireSigning
)

$ErrorActionPreference = "Stop"
$RootDir = Split-Path -Parent $PSScriptRoot
$BuildDir = Join-Path $RootDir "build\portable-work"
$DistDir = Join-Path $RootDir "dist\windows-portable\v1.1.0"
$PayloadDir = Join-Path $PSScriptRoot "Nook.Portable.Installer\Payload"
$PayloadZip = Join-Path $PayloadDir "portable-payload.zip"
$SignScript = Join-Path $RootDir "scripts\sign-windows.ps1"

$HasSigningConfig = [bool]($env:WINDOWS_CODESIGN_THUMBPRINT -or $env:WINDOWS_CODESIGN_PFX_PATH)
if ($RequireSigning -and -not $HasSigningConfig) {
    throw "Windows Authenticode signing was required (-RequireSigning), but neither WINDOWS_CODESIGN_THUMBPRINT nor WINDOWS_CODESIGN_PFX_PATH is set."
}
if (-not $HasSigningConfig) {
    Write-Warning "Windows signing secrets (WINDOWS_CODESIGN_THUMBPRINT / WINDOWS_CODESIGN_PFX_PATH) are not set. Built .exe binaries will be left unsigned. Pass -RequireSigning in release CI to enforce signing."
}

function Invoke-OptionalCodeSign {
    param(
        [Parameter(Mandatory = $true)]
        [string]$FilePath
    )
    if (-not (Test-Path -LiteralPath $FilePath)) {
        throw "Expected executable not found for signing: $FilePath"
    }
    if ($HasSigningConfig -or $RequireSigning) {
        & $SignScript -Path $FilePath -RequireSigning:$RequireSigning
        if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) {
            throw "sign-windows.ps1 failed for $FilePath (exit code $LASTEXITCODE)."
        }
    }
}

New-Item -ItemType Directory -Force -Path $DistDir | Out-Null
New-Item -ItemType Directory -Force -Path $PayloadDir | Out-Null

Write-Host "==> Running Nook.Portable.Tests..."
dotnet test "$PSScriptRoot\Nook.Portable.Tests\Nook.Portable.Tests.csproj" -c Release --nologo

foreach ($Rid in @("win-x64", "win-arm64")) {
    $Arch = $Rid.Replace("win-", "")
    $PayloadStage = Join-Path $BuildDir "payload-$Rid"
    $InstallerStage = Join-Path $BuildDir "installer-$Rid"
    $StandaloneDir = Join-Path $BuildDir "NookPortable-$Arch"

    foreach ($d in @($PayloadStage, $InstallerStage, $StandaloneDir)) {
        if (Test-Path $d) { Remove-Item -Recurse -Force $d }
        New-Item -ItemType Directory -Path $d | Out-Null
    }
    if (Test-Path $PayloadZip) { Remove-Item -Force $PayloadZip }

    Write-Host "==> [1/3] Building Portable payload ($Rid)..."
    dotnet publish "$PSScriptRoot\Nook.Portable.App\Nook.Portable.App.csproj" -c Release -r $Rid --self-contained true -p:DebugType=none -p:DebugSymbols=false -o $PayloadStage --nologo
    dotnet publish "$PSScriptRoot\Nook.Portable.Cli\Nook.Portable.Cli.csproj" -c Release -r $Rid --self-contained true -p:DebugType=none -p:DebugSymbols=false -o $PayloadStage --nologo
    Invoke-OptionalCodeSign -FilePath (Join-Path $PayloadStage "NookPortable.exe")
    Invoke-OptionalCodeSign -FilePath (Join-Path $PayloadStage "nook-portable-cli.exe")
    New-Item -ItemType Directory -Force -Path "$PayloadStage\NookData" | Out-Null
    Compress-Archive -Path "$PayloadStage\*" -DestinationPath $PayloadZip -CompressionLevel Optimal

    Write-Host "==> [2/3] Building Nook-Portable-Installer-$Arch-v1.1.0.exe ($Rid)..."
    dotnet publish "$PSScriptRoot\Nook.Portable.Installer\Nook.Portable.Installer.csproj" `
        -c Release -r $Rid --self-contained true `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=none -p:DebugSymbols=false -o $InstallerStage --nologo
    Copy-Item "$InstallerStage\Nook-Portable-Installer.exe" "$DistDir\Nook-Portable-Installer-$Arch-v1.1.0.exe" -Force
    Remove-Item -Force $PayloadZip

    Write-Host "==> [3/3] Building Nook-Portable-Folder-$Arch-v1.1.0.zip ($Rid)..."
    dotnet publish "$PSScriptRoot\Nook.Portable.App\Nook.Portable.App.csproj" `
        -c Release -r $Rid --self-contained true `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=none -p:DebugSymbols=false -o $StandaloneDir --nologo
    dotnet publish "$PSScriptRoot\Nook.Portable.Cli\Nook.Portable.Cli.csproj" `
        -c Release -r $Rid --self-contained true `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=none -p:DebugSymbols=false -o $StandaloneDir --nologo
    Invoke-OptionalCodeSign -FilePath (Join-Path $StandaloneDir "NookPortable.exe")
    Invoke-OptionalCodeSign -FilePath (Join-Path $StandaloneDir "nook-portable-cli.exe")
    New-Item -ItemType Directory -Force -Path "$StandaloneDir\NookData" | Out-Null

    $ZipOut = Join-Path $DistDir "Nook-Portable-Folder-$Arch-v1.1.0.zip"
    if (Test-Path $ZipOut) { Remove-Item -Force $ZipOut }
    Compress-Archive -Path $StandaloneDir -DestinationPath $ZipOut -CompressionLevel Optimal
}

Write-Host "==> Signing release .exe artifacts before hashing..."
Get-ChildItem $DistDir -Filter "*.exe" | ForEach-Object {
    Invoke-OptionalCodeSign -FilePath $_.FullName
}

Get-ChildItem $DistDir -Filter "*v1.1.0*" | ForEach-Object {
    $hash = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower()
    "$hash  $($_.Name)"
} | Set-Content (Join-Path $DistDir "SHA256SUMS.txt")

Write-Host "==> Packaged Portable module in: $DistDir"
