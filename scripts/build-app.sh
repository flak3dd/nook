#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BUILD_DIR="$ROOT_DIR/build"
APP_DIR="$BUILD_DIR/Nook.app"
CONTENTS_DIR="$APP_DIR/Contents"
MACOS_DIR="$CONTENTS_DIR/MacOS"
RESOURCES_DIR="$CONTENTS_DIR/Resources"
ICONSET_DIR="$BUILD_DIR/AppIcon.iconset"

CONFIGURATION="${CONFIGURATION:-release}"
CODESIGN_IDENTITY="${CODESIGN_IDENTITY:--}"
FORCE_LAUNCH=0
if [[ "${1:-}" == "--launch" || "${1:-}" == "--update" ]]; then
  FORCE_LAUNCH=1
fi

echo "==> Building Nook & nook CLI ($CONFIGURATION)..."
cd "$ROOT_DIR"
swift build -c "$CONFIGURATION"

BIN_DIR="$(swift build -c "$CONFIGURATION" --show-bin-path)"
EXECUTABLE_PATH="$BIN_DIR/Nook"
CLI_EXECUTABLE_PATH="$BIN_DIR/nook-cli"

if [[ ! -f "$EXECUTABLE_PATH" ]]; then
  echo "Error: compiled binary not found at $EXECUTABLE_PATH" >&2
  exit 1
fi

if [[ ! -f "$CLI_EXECUTABLE_PATH" ]]; then
  echo "Error: compiled CLI binary not found at $CLI_EXECUTABLE_PATH" >&2
  exit 1
fi

WAS_RUNNING=0
if pgrep -f "$APP_DIR/Contents/MacOS/Nook" >/dev/null 2>&1; then
  WAS_RUNNING=1
  echo "==> Gracefully stopping running Nook instance to apply update..."
  osascript -e 'tell application id "com.nook.app" to quit' >/dev/null 2>&1 || true
  for _ in {1..20}; do
    if ! pgrep -f "$APP_DIR/Contents/MacOS/Nook" >/dev/null 2>&1; then
      break
    fi
    sleep 0.1
  done
  pkill -TERM -f "$APP_DIR/Contents/MacOS/Nook" >/dev/null 2>&1 || true
fi

echo "==> Generating pastel AppIcon.icns & branding assets..."
rm -rf "$APP_DIR" "$ICONSET_DIR"
mkdir -p "$MACOS_DIR" "$RESOURCES_DIR" "$ROOT_DIR/assets/branding"
swift "$ROOT_DIR/scripts/generate-icon.swift" "$ICONSET_DIR" "$ROOT_DIR/assets/branding"
iconutil -c icns "$ICONSET_DIR" -o "$RESOURCES_DIR/AppIcon.icns"
rm -rf "$ICONSET_DIR"

echo "==> Assembling Nook.app bundle (v1.1.0)..."
cp "$EXECUTABLE_PATH" "$MACOS_DIR/Nook"
cp "$CLI_EXECUTABLE_PATH" "$MACOS_DIR/nook-cli"
chmod +x "$MACOS_DIR/Nook" "$MACOS_DIR/nook-cli"
rm -f "$BUILD_DIR/nook"
ln -sf "$MACOS_DIR/nook-cli" "$BUILD_DIR/nook-cli"

cat > "$CONTENTS_DIR/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleDevelopmentRegion</key>
  <string>en</string>
  <key>CFBundleDisplayName</key>
  <string>Nook</string>
  <key>CFBundleExecutable</key>
  <string>Nook</string>
  <key>CFBundleIconFile</key>
  <string>AppIcon</string>
  <key>CFBundleIdentifier</key>
  <string>com.nook.app</string>
  <key>CFBundleInfoDictionaryVersion</key>
  <string>6.0</string>
  <key>CFBundleName</key>
  <string>Nook</string>
  <key>CFBundlePackageType</key>
  <string>APPL</string>
  <key>CFBundleShortVersionString</key>
  <string>1.1.0</string>
  <key>CFBundleVersion</key>
  <string>2</string>
  <key>LSMinimumSystemVersion</key>
  <string>14.0</string>
  <key>LSUIElement</key>
  <true/>
  <key>NSHighResolutionCapable</key>
  <true/>
  <key>NSPrincipalClass</key>
  <string>NSApplication</string>
</dict>
</plist>
PLIST

echo "==> Code-signing Nook.app & embedded nook-cli (identity: $CODESIGN_IDENTITY)..."
SIGN_ARGS=(--force --sign "$CODESIGN_IDENTITY")
if [[ "$CODESIGN_IDENTITY" != "-" ]]; then
  # Hardened runtime is required for Developer ID notarisation. Ad-hoc "-" cannot use it usefully.
  SIGN_ARGS+=(--options runtime --timestamp --entitlements "$ROOT_DIR/scripts/entitlements.plist")
fi
codesign "${SIGN_ARGS[@]}" "$MACOS_DIR/nook-cli"
codesign "${SIGN_ARGS[@]}" "$APP_DIR"
if [[ "$CODESIGN_IDENTITY" != "-" && -n "${APPLE_ID:-}" ]]; then
  "$ROOT_DIR/scripts/notarize-macos.sh" "$APP_DIR"
fi

echo "==> Built: $APP_DIR (v1.1.0) + CLI: $BUILD_DIR/nook-cli"

if [[ "$WAS_RUNNING" -eq 1 || "$FORCE_LAUNCH" -eq 1 ]]; then
  echo "==> Relaunching updated Nook.app (v1.1.0)..."
  open "$APP_DIR" --args --show >/dev/null 2>&1 </dev/null
else
  echo "    Launch with: open \"$APP_DIR\""
fi
