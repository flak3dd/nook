$ErrorActionPreference = "Stop"
$RootDir = Split-Path -Parent $PSScriptRoot
$BuildDir = Join-Path $RootDir "build"
$DistDir = Join-Path $RootDir "dist\windows\v1.1.0"
$PayloadDir = Join-Path $PSScriptRoot "Nook.Setup\Payload"
$PayloadZip = Join-Path $PayloadDir "payload.zip"

New-Item -ItemType Directory -Force -Path $DistDir | Out-Null
New-Item -ItemType Directory -Force -Path $PayloadDir | Out-Null

Write-Host "==> Running Nook.Core unit tests..."
dotnet test "$PSScriptRoot\Nook.Core.Tests\Nook.Core.Tests.csproj" -c Release --nologo

foreach ($Rid in @("win-x64", "win-arm64")) {
    $Arch = $Rid.Replace("win-", "")
    $PayloadStage = Join-Path $BuildDir "setup-stage-$Rid"
    $SetupStage = Join-Path $BuildDir "setup-out-$Rid"
    $PortableDir = Join-Path $BuildDir "windows-$Rid"

    foreach ($d in @($PayloadStage, $SetupStage, $PortableDir)) {
        if (Test-Path $d) { Remove-Item -Recurse -Force $d }
        New-Item -ItemType Directory -Path $d | Out-Null
    }
    if (Test-Path $PayloadZip) { Remove-Item -Force $PayloadZip }

    Write-Host "==> [1/3] Building shared-runtime Installer payload ($Rid)..."
    dotnet publish "$PSScriptRoot\Nook.App\Nook.App.csproj" -c Release -r $Rid --self-contained true -p:DebugType=none -p:DebugSymbols=false -o $PayloadStage --nologo
    dotnet publish "$PSScriptRoot\Nook.Cli\Nook.Cli.csproj" -c Release -r $Rid --self-contained true -p:DebugType=none -p:DebugSymbols=false -o $PayloadStage --nologo
    Copy-Item "$PSScriptRoot\Nook.App\Assets\Nook.ico" "$PayloadStage\Nook.ico"
    Compress-Archive -Path "$PayloadStage\*" -DestinationPath $PayloadZip -CompressionLevel Optimal
    Remove-Item -Recurse -Force $PayloadStage

    Write-Host "==> [2/3] Building Nook-Setup-$Arch-v1.1.0.exe ($Rid)..."
    dotnet publish "$PSScriptRoot\Nook.Setup\Nook.Setup.csproj" `
        -c Release -r $Rid --self-contained true `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=none -p:DebugSymbols=false -o $SetupStage --nologo
    Copy-Item "$SetupStage\Nook-Setup.exe" "$DistDir\Nook-Setup-$Arch-v1.1.0.exe" -Force
    Remove-Item -Recurse -Force $SetupStage
    Remove-Item -Force $PayloadZip

    Write-Host "==> [3/3] Building Portable zip ($Rid)..."
    dotnet publish "$PSScriptRoot\Nook.App\Nook.App.csproj" `
        -c Release -r $Rid --self-contained true `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=none -p:DebugSymbols=false -o $PortableDir --nologo
    dotnet publish "$PSScriptRoot\Nook.Cli\Nook.Cli.csproj" `
        -c Release -r $Rid --self-contained true `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none -p:DebugSymbols=false -o $PortableDir --nologo
    Copy-Item "$PSScriptRoot\Nook.App\Assets\Nook.ico" "$PortableDir\Nook.ico"

    $PortableZip = Join-Path $DistDir "Nook-Portable-$Arch-v1.1.0.zip"
    if (Test-Path $PortableZip) { Remove-Item -Force $PortableZip }
    Compress-Archive -Path "$PortableDir\*" -DestinationPath $PortableZip -CompressionLevel Optimal
}

Get-ChildItem $DistDir -Filter "*v1.1.0*" | ForEach-Object {
    $hash = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower()
    "$hash  $($_.Name)"
} | Set-Content (Join-Path $DistDir "SHA256SUMS.txt")

Write-Host "==> Packaged Windows v1.1.0 release in: $DistDir"
