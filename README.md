# Nook (v1.1.0 — macOS & Windows)

A lightweight, pastel-themed background notes & secrets vault for **macOS** (Swift 6 / AppKit / SwiftUI `LSUIElement` menu bar app) and **Windows 10/11** (.NET 10 / WPF / Win32 System Tray app) that stays quietly running in the background and springs to the very front of all apps when you press your global hotkey.

Both platforms (plus **Nook Portable** for USB / synced folders) share the **`NOOKv3` encrypted vault & `.nookbackup` format** (RFC 9106 **`Argon2id`** + optional **keyfile** + `AES-256-GCM`, with readers for `NOOKv1` / `NOOKv2` PBKDF2). The format is specified in [`spec/NOOKv3.md`](spec/NOOKv3.md). Swift and C# each implement it and must pass the same golden vectors. A keyfile is an extra secret mixed into the KDF, not a second authentication factor. macOS `Nook.app` auto-detects an adjacent `./NookData/vault.nook` on Universal USB sticks.

## Highlights

- **Constant Background Presence & Safe-Eject**:
  - **macOS**: Menu bar agent (`LSUIElement`) with `SMAppService` Launch at Login, `⌥ Space` global Carbon hotkey, and portable `./NookData/vault.nook` auto-detection.
  - **Windows & Windows Portable**: System Tray process (`NotifyIcon`) with `Alt + Space` Win32 `RegisterHotKey`, foreground activation, Windows 11 DWM rounded corners, `WM_DEVICECHANGE` USB-removal auto-lock/exit, and true Windows Shell Safe-Eject (`⏏ Eject`).
- **Top-Bar Multi-Vault "Nook Pallets" Switcher & Light/Dark Pastel Themes**: Instantly switch between isolated encrypted `.nook` vault profiles (*Personal*, *Work*, *Client*, *Travel*) with optional per-pallet color themes across **5 Light + 4 Dark Pastel palettes** (*Sakura Blush*, *Matcha Mist*, *Lavender Cloud*, *Buttercream*, *Sky Sorbet*, *Midnight Sakura*, *Espresso Matcha*, *Twilight Lavender*, *Slate Sky*) and automatic OS Light ↔ Dark switching.
- **Markdown Preview, Interactive Checklists, Encrypted Attachments & Note Export**: Toggle *Edit / Preview* with clickable `- [ ]` checklists and copyable fenced code blocks; drag-and-drop encrypted certificates/files (`.pem`, `.p12`, `.ovpn`, PDF up to 5 MB) directly inside the AES-256-GCM vault; export notes or entire folders as `.md`, `.txt`, or `.env` (with optional secret redaction); and generate offline printable **Emergency Recovery Sheets (HTML + inline SVG 2FA QR codes)**.
- **Zero-Clipboard Auto-Type (macOS & Windows), QR 2FA & Custom Sequences**: Live 6-digit RFC 6238 rolling codes, 1-click **`QR 2FA`** scanning from clipboard/images/screen, cross-platform zero-clipboard Auto-Type (macOS `CGEvent` + Windows `SendInput`) with editable per-note sequences (`{USERNAME}{TAB}{PASSWORD}{TAB}{TOTP}{ENTER}`, `{DELAY ms}`, `{SECRET:label}`), and a Diceware passphrase generator.
- **1-Click Importer, `.env` Drift Diff, Terminal Launcher & Dev Crypto Toolkit**: Offline import from **Bitwarden JSON/CSV**, **1Password CSV/`.1pux`**, **KeePass 2.x XML**, and **Chrome/Edge/Firefox CSV**; bidirectional local **`.env` Drift Diff**; 1-click **SSH / Terminal** launching; built-in **Ed25519 SSH Keypair Generator**; inline **Offline JWT Inspector**; and opt-in **k-Anonymity SHA-1 Breach Check** inside the Security Health Dashboard.
- **Encrypted 30-Day Trash Bin, Note Revision History & Security Health**: Soft-delete notes/folders into a recoverable 30-day Trash bin, roll back note edits via automatic revision snapshots, audit vault health (0–100 score), receive Windows tray 7-day expiry notifications, toggle Portable `--readonly` mode, and export folder-selective `NOOKv3` Travel Vaults.
- **Cloud-sync conflict detection**: SHA-256 revision tracking notices external edits and Dropbox/OneDrive/Syncthing conflict copies. Nook does not merge them automatically. It leaves every file in place and, when it can, writes unsaved edits to a separate encrypted conflict copy.
- **Quick-Paste (`⏎` / `Enter`) & Color-Coded Quick Launch Dock**: Multi-token search (`wealthclaw mastodon token`) + `Enter` copies the matched secret/2FA code and restores focus to your previous app. Bottom Quick Launch dock checks live TCP reachability/latency, supports **8 pastel color tags** (Rose, Peach, Butter, Mint, Sky, Lavender, Teal, Slate), and binds `⌘1`–`⌘9` (macOS) / `Ctrl+1`–`Ctrl+9` (Windows).
- **Recursive Directory Secret & Config Scanner (`⌘⇧D` / `Ctrl+Shift+D` & `scan` CLI)**: Recursively searches any project or config directory (skipping `node_modules`, `.git`, build/vendor folders) to auto-extract `.env` / `.env.*`, JSON/JSONC/YAML/TOML/INI/XML configs, GCP service accounts, SSH/PEM private keys, and API tokens into an organized Nook folder with interactive preview & 1-click Undo.
- **CLI (`nook-cli` / `nook-cli.exe` / `nook-portable-cli.exe`)**: Supports `folders`, `env`, `print-env`, `get`, `totp`, `search`, `scan`, `doctor`, `--keyfile`, and `--json`. `env` injects secrets into a child process environment, which the operating system can still observe. Prefer a TTY prompt or `NOOK_MASTER_PASSWORD_FILE`. `NOOK_MASTER_PASSWORD` still works and prints a warning because the process environment and shell history can expose it. Windows Portable can share an unlock over a same-user named pipe (`PortableIpcServer`) and ships `Portable-Shell.ps1` tab completion.
- **Encryption & screen-share privacy**:
  - **NOOKv3 Argon2id + optional keyfile**: RFC 9106 Argon2id + HMAC-SHA256 keyfile binding + `PasswordStrengthMeter` + `UnlockRateLimiter`. Suggested passphrases are 6 words from the EFF large wordlist. This is not a claim that a stolen unlocked computer, or a stolen passphrase plus keyfile, is safe.
  - **macOS**: Device-only Keychain (`WhenUnlockedThisDeviceOnly`) or Zero-Key Master Password, `NSWindow.SharingType.none`, and transient pasteboard wipe.
  - **Windows**: Windows **DPAPI** or Zero-Key Master Password, `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`, and Windows Clipboard History / Cloud Sync exclusion (`CanIncludeInClipboardHistory = 0`).

---

## Build & Run — macOS

```bash
# Run Swift unit tests
swift test

# Build & hot-update build/Nook.app + build/nook-cli
./scripts/build-app.sh --update

# Zero-disk CLI examples
./build/nook-cli --version
./build/nook-cli env wealthclaw -- social-ops health
```

## Build & Run — Windows (Cross-Compiled on macOS or Built on Windows)

```bash
# Build standalone self-contained Windows x64 & ARM64 executables + .zip bundles
./scripts/build-windows.sh
```

Or on Windows PowerShell:

```powershell
.\windows\build-windows.ps1
```

Outputs:
- `build/windows-win-x64/Nook.exe` + `nook-cli.exe` (`build/Nook-Windows-x64-v1.1.0.zip`)
- `build/windows-win-arm64/Nook.exe` + `nook-cli.exe` (`build/Nook-Windows-arm64-v1.1.0.zip`)
