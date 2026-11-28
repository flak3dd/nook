# What the owner still has to provide

These steps need an Apple Developer account, a Windows code-signing certificate, or the website's real domain. The scripts and CI read the values by name and do not contain them.

## macOS Developer ID and notarisation

Set these as GitHub Actions secrets (or in the shell) before `scripts/build-app.sh` will produce a Gatekeeper-accepted app:

| Name | What it is |
| --- | --- |
| `APPLE_SIGNING_IDENTITY` | `Developer ID Application: Your Name (TEAMID)`. CI passes this as `CODESIGN_IDENTITY`. Ad-hoc `-` is the default when the secret is absent. |
| `APPLE_ID` | Apple ID email used by `notarytool`, when not using an API key. |
| `APPLE_TEAM_ID` | 10-character Team ID. |
| `APPLE_NOTARY_PASSWORD` | App-specific password for `notarytool`. |
| `APPLE_NOTARY_KEY` | Optional path to an App Store Connect API key (`.p8`) instead of the password. |
| `APPLE_NOTARY_KEY_ID` | Key id for that `.p8`. |
| `APPLE_NOTARY_ISSUER_ID` | Issuer id for that `.p8`. |

`scripts/notarize-macos.sh` submits the signed app and staples the ticket. The build also needs a Mac with Xcode, which the macOS CI runner provides once the secrets exist. A universal binary is not produced yet: `swift build` on the macOS 14 runner follows that runner's architecture.

## Windows Authenticode

| Name | What it is |
| --- | --- |
| `WINDOWS_CODESIGN_PFX_BASE64` | Base64 of the `.pfx`. CI writes it to a temp file and deletes it. |
| `WINDOWS_CODESIGN_PFX_PASSWORD` | Password for that `.pfx`. |
| `WINDOWS_CODESIGN_THUMBPRINT` | Alternative for a local `sign-windows.ps1` run against the Current User certificate store. |
| `WINDOWS_TIMESTAMP_URL` | Optional. Defaults to `http://timestamp.digicert.com`. |

Without these, CI still builds and tests. The executables stay unsigned. Do not commit a new `dist/` from an unsigned build and treat it as a release.

## Website

| Name | What it is |
| --- | --- |
| `NOOK_SITE_ORIGIN` | Final HTTPS origin with no trailing slash, such as `https://nook.example`. `nook-website/scripts/build.mjs` rewrites the canonical URL and `og:image`. Do not invent this in git. |
| Cloudflare account | `npx wrangler login` on a machine you control, then `npx wrangler deploy` from `nook-website/` after `node scripts/build.mjs`. The Worker name in `wrangler.jsonc` may need to change to one that is free in that account. |

`_headers` is in the built site. Confirm the Cloudflare product you pick applies it.

## Not done here

The UI redesign in `outputs/nook-ui-ux-redesign/` is still a proposal. `VaultViewModel.swift` is still one large type; lock timing, conflict reporting and purge ids were added in place rather than splitting it into separate services. Rebuilding signed `dist/` artifacts waits on the certificates above.
