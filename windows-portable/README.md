# Nook — Windows Portable App Module (`windows-portable/`)

Standalone, zero-footprint Windows Portable edition of **Nook** designed specifically for **USB thumb drives, external SSDs, Dropbox/OneDrive synced folders, and shared/locked-down workstations**.

Unlike the standard desktop installer (`windows/`), this module never writes to `%LOCALAPPDATA%` or the Windows Registry.

## Projects in `Nook.Portable.sln`

- **`Nook.Portable.Core`**: Isolates all state inside `.\NookData\vault.nook` and `.\NookData\settings.json` adjacent to the executable (`PortableWorkspace`), enforces cross-machine **`NOOKv3` Argon2id + optional 2FA Keyfile** Zero-Key encryption (`PortableZeroKeyStore`), detects USB drive removal bitmasks (`UsbDriveHelper`), and provides the same-user local named-pipe IPC agent (`PortableIpcServer` / `PortableIpcClient`).
- **`Nook.Portable.App` (`NookPortable.exe`)**: Portable System Tray app with top-bar **Multi-Vault "Nook Pallets"** (isolated vaults inside `.\NookData\pallets\`), **5 Light + 4 Dark Pastel themes** with Windows Light/Dark auto-switch, **Markdown Preview & interactive checklists**, **encrypted file attachments**, **30-day Trash bin & revision history**, **Bitwarden/1Password/KeePass/Browser importer**, **local `.env` Drift Diff**, **Bulk Folder Export & printable Emergency Recovery Sheet (HTML + SVG QR)**, **Ed25519 SSH keygen**, **inline JWT Inspector**, **opt-in k-Anonymity Breach Check**, `NOOKv3` Argon2id + Keyfile 2FA, Cloud-Sync Auto-Merge, Zero-Clipboard Auto-Type (`SendInput` + custom sequences), QR 2FA, Read-Only mode, Travel Vault export, color-coded Quick Launch, Directory Scanner, `WM_DEVICECHANGE` auto-lock, and **`⏏ Eject`**.
- **`Nook.Portable.Cli` (`nook-portable-cli.exe`)**: Zero-disk CLI secret runner (`folders`, `env`, `print-env`, `get`, `totp`, `search`, `scan`, `export-note`, `export-folder`, `import-vault`, `recovery-sheet`, `diff-env`, `ssh-keygen`, `jwt-inspect`, `import-dotenv`, `export-backup`, `doctor`, `--keyfile`, `--json`, `--no-agent`) with automatic same-user named-pipe IPC session reuse.
- **`Nook.Portable.Installer` (`Nook-Portable-Installer-*.exe`)**: `.paf.exe`-style Matcha pastel GUI extractor with live **Refresh USB Drives**, free-space preflight checks, SHA-256 verification (`manifest.sha256`), **Desktop Vault → USB `NOOKv3` Argon2id Migration**, `Portable-Shell.ps1` with PowerShell tab completion, and automatic preservation of any existing `NookData\vault.nook`.
- **`Nook.Portable.Tests`**: Unit tests verifying `NookData` isolation, `NOOKv3` Argon2id + Keyfile unlock, USB volume bitmask matching, and live named-pipe IPC roundtrips.

## Build & Package

```bash
# Cross-compile & package Windows Portable + Universal Multi-OS USB bundle (macOS + Windows x64/ARM64)
./scripts/build-windows-portable.sh
```

Or on Windows PowerShell:

```powershell
.\windows-portable\build-portable.ps1
```
