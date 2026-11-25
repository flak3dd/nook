# Nook Windows update — partial parity

This update compares the Windows source with the **currently implemented** Mac app, not the proposed redesign. It improves selected Windows desktop and portable behavior, but does not establish full feature parity or production readiness.

## Changes made

- Added auto-lock and clipboard-clear duration controls to both Windows editions. The new controls are disabled in portable read-only mode. Clipboard sensitivity flags are now set independently of the clear timer.
- Windows desktop clears Smart Sort undo state on lock and profile switches, and blocks undo and secret-copy actions while locked. It also drops several note caches on those transitions.
- Profile switching now stops if saving the current desktop vault fails; removing an active profile switches first rather than leaving the old vault under a different profile label.
- A wiped shared-core session can no longer be used for saving or decryption. Session use and wiping are synchronized, preventing a concurrent wipe from substituting a zeroed key during a save.
- Windows rejects requests for a redacted dotenv folder export rather than returning unredacted values. Both CLIs reject the request before opening a vault, and portable IPC returns an explicit error. Redacted Markdown or text is **not** a guarantee that arbitrary note bodies or unmasked fields contain no secrets.
- Windows desktop hides random-secret generation for recognized TOTP entries and updates the directory Scan button when a path is typed.

The changes are in the existing `windows/` and `windows-portable/` source trees. The source baseline was preserved before editing; existing Windows release artifacts, the Mac app, and real vaults were not replaced or modified.

## Verification on macOS

- Shared-core suite: **16 passed**, including wiped-session, concurrent save/wipe, redaction, and two Windows-to-Mac synthetic-vault interoperability tests. The Mac CLI was confirmed to run in both interoperability tests.
- Portable core suite: **5 passed**, including its local named-pipe test using synthetic data.
- Windows desktop WPF application, portable WPF application, and both CLIs cross-built successfully with zero warnings and zero errors in isolated staging directories.
- Both CLIs rejected a redacted dotenv request with exit code 2 without creating an output file or opening a real vault.

Windows GUI behavior, keyboard interaction, clipboard handling, accessibility, installer behavior, and full bidirectional compatibility were **not tested on Windows**. Cross-compilation is not a Windows functional test. No Windows installer was signed, replaced, or released.

## Important remaining blockers

- Sync conflict handling and recovery can still overwrite or lose data; do not rely on automatic sync as a safe conflict-resolution system.
- Other identified risks remain, including unsafe Windows terminal command construction, potential disclosure through auto-type or portable IPC, incomplete portable read-only enforcement, and loss of unsaved edits during some lock or exit paths.
- Windows still lacks Mac's optional device-authenticated unlock and other features. Settings, copied clipboard exclusion flags, profile transitions, and lock behavior need validation with disposable vaults on Windows.
- Both Windows editions are not production-ready. Do not use these changes with real secrets or represent them as a completed, signed release until the security blockers and Windows testing are addressed.
