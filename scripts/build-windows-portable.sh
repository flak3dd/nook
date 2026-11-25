#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PORTABLE_ROOT="$ROOT_DIR/windows-portable"
BUILD_DIR="$ROOT_DIR/build/portable-work"
DIST_DIR="$ROOT_DIR/dist/windows-portable/v1.1.0"
PAYLOAD_DIR="$PORTABLE_ROOT/Nook.Portable.Installer/Payload"
PAYLOAD_ZIP="$PAYLOAD_DIR/portable-payload.zip"

# Shared .NET 10 release size optimization flags (zero trimming risk, removes unused debug/satellite/ETW payloads)
DOTNET_OPT_FLAGS=(
  -p:DebugType=none
  -p:DebugSymbols=false
  -p:SatelliteResourceLanguages=en
  -p:DebuggerSupport=false
  -p:EventSourceSupport=false
  -p:HttpActivityPropagationSupport=false
  -p:MetadataUpdaterSupport=false
  -p:UseSystemResourceKeys=true
  -p:EnableUnsafeBinaryFormatterSerialization=false
)

mkdir -p "$DIST_DIR" "$PAYLOAD_DIR"

if [[ ! -f "$ROOT_DIR/windows/Nook.App/Assets/Nook.ico" ]]; then
  echo "==> Generating Windows Nook.ico..."
  swift "$ROOT_DIR/scripts/generate-win-ico.swift" \
    "$ROOT_DIR/scripts/generate-icon.swift" \
    "$ROOT_DIR/windows/Nook.App/Assets/Nook.ico"
fi

echo "==> Running Nook.Portable.Tests unit tests..."
dotnet test "$PORTABLE_ROOT/Nook.Portable.Tests/Nook.Portable.Tests.csproj" -c Release --nologo

write_portable_helpers() {
  local target_dir="$1"
  local bin_rel="${2:-}" # empty when executables sit in target_dir, or "bin" for clean shared-runtime subfolder
  local bin_prefix=""
  local ps_bin_expr='$NookRoot'
  if [[ -n "$bin_rel" ]]; then
    bin_prefix="${bin_rel}\\"
    ps_bin_expr='Join-Path $NookRoot "'"$bin_rel"'"'
  fi

  mkdir -p "$target_dir/NookData"

  printf '@echo off\r\ncd /d "%%~dp0"\r\nstart "" "%%~dp0%sNookPortable.exe" %%*\r\n' "$bin_prefix" \
    > "$target_dir/Launch-Nook-Portable.bat"

  if [[ -n "$bin_rel" ]]; then
    printf '@echo off\r\n"%%~dp0%snook-portable-cli.exe" %%*\r\n' "$bin_prefix" \
      > "$target_dir/nook-portable-cli.cmd"
  fi

  printf '@echo off\r\nset "PATH=%%~dp0%s;%%~dp0;%%PATH%%"\r\necho Nook Portable CLI ready! Try: nook-portable-cli folders ^| env ^<folder^> -- ^<cmd^> ^| doctor\r\ncmd /k "cd /d %%~dp0"\r\n' "$bin_rel" \
    > "$target_dir/Portable-Shell.bat"

  cat > "$target_dir/Portable-Shell.ps1" <<PS1
# Nook Portable PowerShell Launcher with Tab Completion
\$NookRoot = Split-Path -Parent \$MyInvocation.MyCommand.Path
\$NookBin = ${ps_bin_expr}
\$env:PATH = "\$NookBin;\$NookRoot;\$env:PATH"
\$env:NOOK_PORTABLE_DATA_DIR = Join-Path \$NookRoot "NookData"

\$subcommands = @('folders', 'list', 'env', 'print-env', 'get', 'totp', 'search', 'export-note', 'export-folder', 'import-vault', 'recovery-sheet', 'diff-env', 'ssh-keygen', 'jwt-inspect', 'scan', 'import-dotenv', 'export-backup', 'doctor', 'version', 'help')
Register-ArgumentCompleter -Native -CommandName 'nook-portable-cli','nook-portable-cli.exe' -ScriptBlock {
    param(\$wordToComplete, \$commandAst, \$cursorPosition)
    \$subcommands | Where-Object { \$_ -like "\$wordToComplete*" } | ForEach-Object {
        [System.Management.Automation.CompletionResult]::new(\$_, \$_, 'ParameterValue', \$_)
    }
}

Write-Host "🎒 Nook Portable PowerShell Ready (\$NookRoot)" -ForegroundColor Green
Write-Host "   Commands: nook-portable-cli folders | env <folder> -- <cmd> | export-note | diff-env | recovery-sheet | doctor" -ForegroundColor DarkGray
PS1

  cat > "$target_dir/PORTABLE-README.txt" <<'TXT'
Nook Portable v1.1.0 (USB / External Drive / Cloud Folder Edition)
==================================================================

Zero-Footprint Design:
  • Vault & preferences live strictly inside .\NookData\vault.nook & .\NookData\settings.json
  • NOOKv3 Argon2id + optional Keyfile 2FA + transparent DEFLATE compression + rolling .bak recovery
  • Shared single .NET 10 runtime between NookPortable.exe and nook-portable-cli.exe (zero duplicated runtime bloat)
  • Writes ZERO Windows Registry keys and ZERO %LOCALAPPDATA% files on host computers
  • Auto-merges Dropbox / OneDrive / Syncthing cloud edits & conflict copies across Pallets
  • Click "⏏ Eject" in the toolbar (or Safely Remove USB in Windows) for clean hardware eject
  • Launch with `--readonly` on untrusted/shared PCs to block all USB disk writes

Files:
  • Launch-Nook-Portable.bat  — Quick launcher (Alt + Space)
  • nook-portable-cli.cmd     — Zero-disk CLI with local IPC agent bridge (no re-auth while unlocked)
  • Portable-Shell.ps1        — PowerShell shell with nook-portable-cli on PATH & tab completion
  • Portable-Shell.bat        — Command Prompt with nook-portable-cli on PATH
  • bin\                      — Shared-runtime NookPortable.exe & nook-portable-cli.exe
  • manifest.sha256           — SHA-256 verification hashes for binaries
  • NookData\                 — Encrypted portable vault, rolling .bak, Pallets & settings directory
TXT
}

write_manifest() {
  local target_dir="$1"
  local bin_rel="${2:-}"
  (
    cd "$target_dir"
    if [[ -n "$bin_rel" ]]; then
      shasum -a 256 "${bin_rel}/NookPortable.exe" "${bin_rel}/nook-portable-cli.exe" > manifest.sha256
    else
      shasum -a 256 NookPortable.exe nook-portable-cli.exe > manifest.sha256
    fi
  )
}

UNIVERSAL_STAGE="$BUILD_DIR/Nook-Universal-USB"
rm -rf "$UNIVERSAL_STAGE"
mkdir -p "$UNIVERSAL_STAGE/NookData"

for RID in win-x64 win-arm64; do
  ARCH="${RID#win-}"
  PAYLOAD_STAGE="$BUILD_DIR/payload-$RID"
  INSTALLER_STAGE="$BUILD_DIR/installer-$RID"
  STANDALONE_DIR="$BUILD_DIR/NookPortable-$ARCH"

  rm -rf "$PAYLOAD_STAGE" "$INSTALLER_STAGE" "$STANDALONE_DIR" "$PAYLOAD_ZIP"
  mkdir -p "$PAYLOAD_STAGE/bin" "$INSTALLER_STAGE" "$STANDALONE_DIR/bin"

  echo "==> [1/3] Building single shared-runtime Portable payload ($RID — zero duplicated CLR)..."
  dotnet publish "$PORTABLE_ROOT/Nook.Portable.App/Nook.Portable.App.csproj" \
    -c Release -r "$RID" --self-contained true \
    "${DOTNET_OPT_FLAGS[@]}" \
    -o "$PAYLOAD_STAGE" --nologo

  dotnet publish "$PORTABLE_ROOT/Nook.Portable.Cli/Nook.Portable.Cli.csproj" \
    -c Release -r "$RID" --self-contained true \
    "${DOTNET_OPT_FLAGS[@]}" \
    -o "$PAYLOAD_STAGE" --nologo

  # Reuse the exact shared-runtime binaries for both the Installer payload AND the ready-to-copy Portable Folder + Universal USB!
  cp -R "$PAYLOAD_STAGE/." "$STANDALONE_DIR/bin/"
  mkdir -p "$UNIVERSAL_STAGE/win-$ARCH"
  cp -R "$PAYLOAD_STAGE/." "$UNIVERSAL_STAGE/win-$ARCH/"
  (cd "$UNIVERSAL_STAGE/win-$ARCH" && shasum -a 256 NookPortable.exe nook-portable-cli.exe > manifest.sha256)

  # Stage installer payload (flat root inside installer target folder)
  rmdir "$PAYLOAD_STAGE/bin" 2>/dev/null || true
  cp "$ROOT_DIR/windows/Nook.App/Assets/Nook.ico" "$PAYLOAD_STAGE/Nook.ico"
  write_portable_helpers "$PAYLOAD_STAGE" ""
  write_manifest "$PAYLOAD_STAGE" ""
  (cd "$PAYLOAD_STAGE" && zip -9 -q -r "$PAYLOAD_ZIP" .)
  rm -rf "$PAYLOAD_STAGE"

  echo "==> [2/3] Building Nook-Portable-Installer-${ARCH}-v1.1.0.exe (.paf-style USB/Folder Extractor)..."
  dotnet publish "$PORTABLE_ROOT/Nook.Portable.Installer/Nook.Portable.Installer.csproj" \
    -c Release -r "$RID" --self-contained true \
    -p:PublishSingleFile=true \
    -p:EnableCompressionInSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    "${DOTNET_OPT_FLAGS[@]}" \
    -o "$INSTALLER_STAGE" --nologo

  cp "$INSTALLER_STAGE/Nook-Portable-Installer.exe" \
    "$DIST_DIR/Nook-Portable-Installer-${ARCH}-v1.1.0.exe"
  rm -rf "$INSTALLER_STAGE" "$PAYLOAD_ZIP"

  echo "==> [3/3] Packaging clean shared-runtime NookPortable folder zip ($RID)..."
  cp "$ROOT_DIR/windows/Nook.App/Assets/Nook.ico" "$STANDALONE_DIR/Nook.ico"
  write_portable_helpers "$STANDALONE_DIR" "bin"
  write_manifest "$STANDALONE_DIR" "bin"

  ZIP_OUT="$DIST_DIR/Nook-Portable-Folder-${ARCH}-v1.1.0.zip"
  rm -f "$ZIP_OUT"
  (cd "$BUILD_DIR" && zip -9 -q -r "$ZIP_OUT" "NookPortable-$ARCH")
done

echo "==> [Bonus] Building Universal Multi-OS USB Bundle (Windows x64 + ARM64 + macOS sharing ./NookData)..."
if [[ -d "$ROOT_DIR/build/Nook.app" ]]; then
  cp -R "$ROOT_DIR/build/Nook.app" "$UNIVERSAL_STAGE/Nook.app"
fi

cat > "$UNIVERSAL_STAGE/Launch-Nook-Portable.bat" <<'BAT'
@echo off
setlocal
set "NOOK_PORTABLE_DATA_DIR=%~dp0NookData"
if /I "%PROCESSOR_ARCHITECTURE%"=="ARM64" (
  start "" "%~dp0win-arm64\NookPortable.exe" %*
) else if /I "%PROCESSOR_ARCHITEW6432%"=="ARM64" (
  start "" "%~dp0win-arm64\NookPortable.exe" %*
) else (
  start "" "%~dp0win-x64\NookPortable.exe" %*
)
BAT

cat > "$UNIVERSAL_STAGE/nook-portable-cli.cmd" <<'BAT'
@echo off
setlocal
set "NOOK_PORTABLE_DATA_DIR=%~dp0NookData"
if /I "%PROCESSOR_ARCHITECTURE%"=="ARM64" (
  "%~dp0win-arm64\nook-portable-cli.exe" %*
) else if /I "%PROCESSOR_ARCHITEW6432%"=="ARM64" (
  "%~dp0win-arm64\nook-portable-cli.exe" %*
) else (
  "%~dp0win-x64\nook-portable-cli.exe" %*
)
BAT

cat > "$UNIVERSAL_STAGE/Portable-Shell.ps1" <<'PS1'
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$ArchDir = if ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'Arm64') { 'win-arm64' } else { 'win-x64' }
$BinDir = Join-Path $Root $ArchDir
$env:PATH = "$BinDir;$Root;$env:PATH"
$env:NOOK_PORTABLE_DATA_DIR = Join-Path $Root "NookData"
$subcommands = @('folders', 'list', 'env', 'print-env', 'get', 'totp', 'search', 'export-note', 'export-folder', 'import-vault', 'recovery-sheet', 'diff-env', 'ssh-keygen', 'jwt-inspect', 'scan', 'import-dotenv', 'export-backup', 'doctor', 'version', 'help')
Register-ArgumentCompleter -Native -CommandName 'nook-portable-cli','nook-portable-cli.exe' -ScriptBlock {
    param($wordToComplete, $commandAst, $cursorPosition)
    $subcommands | Where-Object { $_ -like "$wordToComplete*" } | ForEach-Object {
        [System.Management.Automation.CompletionResult]::new($_, $_, 'ParameterValue', $_)
    }
}
Write-Host "🎒 Nook Universal USB PowerShell ($ArchDir -> $env:NOOK_PORTABLE_DATA_DIR)" -ForegroundColor Green
PS1

cat > "$UNIVERSAL_STAGE/UNIVERSAL-USB-README.txt" <<'TXT'
Nook Universal Multi-OS USB Edition (v1.1.0)
============================================

One USB drive, one shared encrypted vault (./NookData/vault.nook):
  • Windows (x64 & ARM64): Double-click Launch-Nook-Portable.bat (auto-selects architecture)
  • Windows CLI:           Run nook-portable-cli.cmd (or Portable-Shell.ps1 for tab completion)
  • macOS (Apple Silicon): Double-click Nook.app (automatically detects adjacent ./NookData/vault.nook!)
TXT

UNIVERSAL_ZIP="$DIST_DIR/Nook-Universal-USB-v1.1.0.zip"
rm -f "$UNIVERSAL_ZIP"
(cd "$BUILD_DIR" && zip -9 -q -r "$UNIVERSAL_ZIP" "Nook-Universal-USB")

rmdir "$PAYLOAD_DIR" 2>/dev/null || true
rm -rf "$BUILD_DIR"

echo "==> Generating SHA256SUMS.txt..."
(
  cd "$DIST_DIR"
  shasum -a 256 \
    Nook-Portable-Installer-x64-v1.1.0.exe \
    Nook-Portable-Installer-arm64-v1.1.0.exe \
    Nook-Portable-Folder-x64-v1.1.0.zip \
    Nook-Portable-Folder-arm64-v1.1.0.zip \
    Nook-Universal-USB-v1.1.0.zip > SHA256SUMS.txt
)

echo "==> Windows Portable & Universal Multi-OS USB packaged in: $DIST_DIR"
ls -lh "$DIST_DIR"
