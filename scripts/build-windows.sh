#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BUILD_DIR="$ROOT_DIR/build"
DIST_DIR="$ROOT_DIR/dist/windows/v1.1.0"
SETUP_PAYLOAD_DIR="$ROOT_DIR/windows/Nook.Setup/Payload"
SETUP_PAYLOAD_ZIP="$SETUP_PAYLOAD_DIR/payload.zip"

mkdir -p "$DIST_DIR" "$SETUP_PAYLOAD_DIR"
rm -f "$BUILD_DIR"/Nook-Windows-*.zip

echo "==> Generating multi-resolution Windows Nook.ico..."
swift "$ROOT_DIR/scripts/generate-win-ico.swift" \
  "$ROOT_DIR/scripts/generate-icon.swift" \
  "$ROOT_DIR/windows/Nook.App/Assets/Nook.ico"

echo "==> Running Windows Nook.Core unit & cross-platform interop tests..."
dotnet test "$ROOT_DIR/windows/Nook.Core.Tests/Nook.Core.Tests.csproj" -c Release --nologo

write_windows_readme() {
  local dest="$1"
  cat > "$dest" <<'TXT'
Nook v1.1.0 for Windows 10 / 11
===============================

1. Nook.exe      — Background System Tray app (press Alt + Space from any app to summon)
2. nook-cli.exe  — Zero-disk secret runner CLI (e.g. nook-cli.exe env wealthclaw -- cmd /c set)

Encrypted Vault Location:
  %LOCALAPPDATA%\Nook\vault.nook  (AES-256-GCM NOOKv3 Argon2id + optional Keyfile 2FA; compatible with macOS)

Shortcuts:
  Alt + Space        Summon / hide Nook (customizable in Preferences Ctrl+,)
  Enter (in Search)  Quick-Paste matched secret / 2FA code & restore previous app
  Ctrl + 1..9        Launch Quick Launch dock endpoint 1–9
  Ctrl + Shift + N   Smart Credential / Password Manager / .env Diff Import
  Ctrl + Shift + D   Recursive Directory Secret & Config Scanner
  Ctrl + Shift + T   Copy live 6-digit 2FA (TOTP) code
  Ctrl + L           Lock vault immediately
TXT
}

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

for RID in win-x64 win-arm64; do
  ARCH="${RID#win-}"
  PORTABLE_DIR="$BUILD_DIR/windows-$RID"
  PAYLOAD_STAGE="$BUILD_DIR/setup-stage-$RID"
  SETUP_STAGE="$BUILD_DIR/setup-out-$RID"

  rm -rf "$PORTABLE_DIR" "$PAYLOAD_STAGE" "$SETUP_STAGE" "$SETUP_PAYLOAD_ZIP"
  mkdir -p "$PORTABLE_DIR" "$PAYLOAD_STAGE" "$SETUP_STAGE"

  echo "==> [1/3] Building shared-runtime Installer payload ($RID)..."
  dotnet publish "$ROOT_DIR/windows/Nook.App/Nook.App.csproj" \
    -c Release -r "$RID" --self-contained true \
    "${DOTNET_OPT_FLAGS[@]}" \
    -o "$PAYLOAD_STAGE" --nologo

  dotnet publish "$ROOT_DIR/windows/Nook.Cli/Nook.Cli.csproj" \
    -c Release -r "$RID" --self-contained true \
    "${DOTNET_OPT_FLAGS[@]}" \
    -o "$PAYLOAD_STAGE" --nologo

  cp "$ROOT_DIR/windows/Nook.App/Assets/Nook.ico" "$PAYLOAD_STAGE/Nook.ico"
  write_windows_readme "$PAYLOAD_STAGE/README-WINDOWS.txt"

  (cd "$PAYLOAD_STAGE" && zip -9 -q -r "$SETUP_PAYLOAD_ZIP" .)
  rm -rf "$PAYLOAD_STAGE"

  echo "==> [2/3] Building Nook-Setup-${ARCH}-v1.1.0.exe graphical installer ($RID)..."
  dotnet publish "$ROOT_DIR/windows/Nook.Setup/Nook.Setup.csproj" \
    -c Release -r "$RID" --self-contained true \
    -p:PublishSingleFile=true \
    -p:EnableCompressionInSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    "${DOTNET_OPT_FLAGS[@]}" \
    -o "$SETUP_STAGE" --nologo

  cp "$SETUP_STAGE/Nook-Setup.exe" "$DIST_DIR/Nook-Setup-${ARCH}-v1.1.0.exe"
  rm -rf "$SETUP_STAGE" "$SETUP_PAYLOAD_ZIP" "$PORTABLE_DIR"
done

rmdir "$SETUP_PAYLOAD_DIR" 2>/dev/null || true

echo "==> Generating SHA256SUMS.txt..."
(
  cd "$DIST_DIR"
  rm -f Nook-Portable-*.zip
  shasum -a 256 Nook-Setup-x64-v1.1.0.exe Nook-Setup-arm64-v1.1.0.exe > SHA256SUMS.txt
)

echo "==> Packaged Windows Desktop Setup release in: $DIST_DIR"
echo "    (For the standalone USB/Folder Portable App module, run: ./scripts/build-windows-portable.sh)"
ls -lh "$DIST_DIR"
