#!/usr/bin/env bash
# Submit a Developer ID-signed app for notarisation and staple the ticket.
# Required environment (never commit the values):
#   APPLE_ID                  Apple ID email for notarytool
#   APPLE_TEAM_ID             10-character Team ID
#   APPLE_NOTARY_PASSWORD     app-specific password, or use APPLE_NOTARY_KEY
#   APPLE_NOTARY_KEY          optional path to an App Store Connect API key (.p8)
#   APPLE_NOTARY_KEY_ID       required with APPLE_NOTARY_KEY
#   APPLE_NOTARY_ISSUER_ID    required with APPLE_NOTARY_KEY
set -euo pipefail

APP_PATH="${1:-}"
if [[ -z "$APP_PATH" || ! -d "$APP_PATH" ]]; then
  echo "usage: $0 /path/to/Nook.app" >&2
  exit 2
fi

if [[ -n "${APPLE_NOTARY_KEY:-}" ]]; then
  : "${APPLE_NOTARY_KEY_ID:?Set APPLE_NOTARY_KEY_ID}"
  : "${APPLE_NOTARY_ISSUER_ID:?Set APPLE_NOTARY_ISSUER_ID}"
  xcrun notarytool submit "$APP_PATH" --key "$APPLE_NOTARY_KEY" --key-id "$APPLE_NOTARY_KEY_ID" --issuer "$APPLE_NOTARY_ISSUER_ID" --wait
else
  : "${APPLE_ID:?Set APPLE_ID}"
  : "${APPLE_TEAM_ID:?Set APPLE_TEAM_ID}"
  : "${APPLE_NOTARY_PASSWORD:?Set APPLE_NOTARY_PASSWORD}"
  xcrun notarytool submit "$APP_PATH" --apple-id "$APPLE_ID" --team-id "$APPLE_TEAM_ID" --password "$APPLE_NOTARY_PASSWORD" --wait
fi
xcrun stapler staple "$APP_PATH"
echo "Notarised and stapled: $APP_PATH"
