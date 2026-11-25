# Nook UI/UX redesign and optimization specification

**Design proposal · 22 November 2026**  
**Scope:** macOS, Windows desktop and Windows Portable.  
**Status:** Visual concepts and an implementation specification; **not implemented in the application**. Mockup content is fictional. The concepts illustrate layout and visual direction rather than verified behavior or exact production copy.

Nook should feel like a calm, private workspace that is fast to summon and easy to trust. Keep the existing folded-note-and-keyhole identity and pastel themes, but reduce visual noise, increase the size and contrast of controls, and make the state of the vault unmistakable. The most common task—find an item and copy the right value—should take precedence over advanced tools.

This proposal builds on the [production-readiness roadmap](../nook-production-readiness/production-readiness-roadmap.md). The security and data-integrity fixes in that roadmap remain launch blockers; a redesign cannot make an unsafe operation safe. Until the relevant backend work is complete, do not ship visual states that promise reliable locking, safe merging, enforced read-only, verified backups or authenticated updates.

### Current usability baseline

The existing floating panel starts at 840 × 500 pt with a 680 × 410 pt minimum; its 228-pt sidebar and several 24–26 pt icon controls leave little room for notes and field actions at the smallest size. See `Sources/Nook/App/FloatingPanelController.swift`, `Sources/Nook/Views/SidebarView.swift` and `MainPanelView.swift`. The settings UI is a long scrolling overlay in `SettingsOverlayView.swift`, making security and recovery controls harder to scan. The Windows desktop and portable views are separate large WPF window classes, with broad UI rebuilds that complicate performance and parity; their behavior needs native testing rather than an assumption that a macOS result applies to Windows. These observations motivate reflow, larger controls, grouped settings and incremental view updates—not a change to the vault format.

## The visual direction

The interface uses soft sakura surfaces, dark plum ink, restrained borders and familiar native controls. Color is used as an accent, not as the only way to communicate status. The current brand assets remain the source of truth; the redesign does not require replacing the icon.

The [semantic design tokens](nook-design-tokens.json) define proposed light and dark colors, type, spacing, control sizing and layout breakpoints. These are design values for engineering, not an applied theme. Preserve all existing user-selectable palettes and their persisted identifiers; derive equivalent semantic roles for the other themes and validate every rendered combination.

### 1. Everyday workspace

![Proposed Nook workspace with navigation, item list, and masked credential details](https://private-us-east-1.manuscdn.com/sessionFile/y6REiRSSwulAI7J9gkyKkU/device-attachments/AQf9MoCGUQRQIcWGLhfeDs-a2/ref-1.png?Policy=eyJTdGF0ZW1lbnQiOlt7IlJlc291cmNlIjoiaHR0cHM6Ly9wcml2YXRlLXVzLWVhc3QtMS5tYW51c2Nkbi5jb20vc2Vzc2lvbkZpbGUveTZSRWlSU1N3dWxBSTdKOWdreUtrVS9kZXZpY2UtYXR0YWNobWVudHMvQVFmOU1vQ0dVUVJRSWNXR0xoZmVEcy1hMi9yZWYtMS5wbmciLCJDb25kaXRpb24iOnsiRGF0ZUxlc3NUaGFuIjp7IkFXUzpFcG9jaFRpbWUiOjE3OTcyOTI4MDB9fX1dfQ__&Key-Pair-Id=K2QY5QTL8JSY6C&Signature=MEUCIQCXWG9G2GkY0rZQ9EjF-wisxgUA76jSGpofj0VmZyvCUwIgUX455IhtkFC9FSmzWq5jifvgUJoy3jwIRPT6XxpdTLY_)

The workspace is organized into three zones: **navigation** on the left, the **matching item list** in the middle, and the **selected item** on the right. The header contains the active vault selector, search and Lock. The primary creation action is easy to find; rarely used actions move into a labeled More menu. On a narrow panel, the zones reflow rather than squeezing text and controls.

The selected item has a stable title, location and category. Each secret is presented as a labeled row with an explicit copy action. Passwords and sensitive values are masked by default. The footer presents two separate facts: the vault/protection state and the state of the last save. It must never substitute a generic green badge for evidence that an operation succeeded.

The workspace illustration displays a fictional one-time code and username; production should mask sensitive field values, including one-time codes, by default unless the user deliberately chooses otherwise. Replace its “Local vault” label with “Vault unlocked,” or a specific storage label only when the actual location is known; a local file may also reside in a synced folder.

### 2. Unlock

![Proposed Nook unlock screen with a clearly labeled password field](https://private-us-east-1.manuscdn.com/sessionFile/y6REiRSSwulAI7J9gkyKkU/device-attachments/AQf9MoCGUQRQIcWGLhfeDs-a3/ref-1.png?Policy=eyJTdGF0ZW1lbnQiOlt7IlJlc291cmNlIjoiaHR0cHM6Ly9wcml2YXRlLXVzLWVhc3QtMS5tYW51c2Nkbi5jb20vc2Vzc2lvbkZpbGUveTZSRWlSU1N3dWxBSTdKOWdreUtrVS9kZXZpY2UtYXR0YWNobWVudHMvQVFmOU1vQ0dVUVJRSWNXR0xoZmVEcy1hMy9yZWYtMS5wbmciLCJDb25kaXRpb24iOnsiRGF0ZUxlc3NUaGFuIjp7IkFXUzpFcG9jaFRpbWUiOjE3OTcyOTI4MDB9fX1dfQ__&Key-Pair-Id=K2QY5QTL8JSY6C&Signature=MEQCICJbWKFtPF0T~etBRwpgXSTjzx9LpmSTqKc-NqUyELBYAiBHJ3AcedqRociMLc9WHp27S9ce4e76Gr60yxwufNdVvA__)

The locked screen contains no note titles, preview text, search suggestions, secret labels or recent-item history. Show the selected vault name only if product policy allows that metadata to remain visible. Focus the password field and support keyboard submission, paste and assistive technology. Offer device authentication only for a configured and actually supported protection mode.

Show the keyfile picker when the selected vault header requires it; clearly label it **Required** in that case. The illustration shows a keyfile as optional only to demonstrate placement. Do not suggest that omitting a required keyfile is possible, or that a keyfile is automatically an independent second factor.

A recovery link explains available options rather than implying a password reset. Nook cannot generally recover a lost master password or keyfile. Explain device-bound keys, encrypted backup and restore limitations in plain language.

### 3. Security and backup

![Proposed Security settings with auto-lock, clipboard and backup controls](https://private-us-east-1.manuscdn.com/sessionFile/y6REiRSSwulAI7J9gkyKkU/device-attachments/AQf9MoCGUQRQIcWGLhfeDs-a4/ref-1.png?Policy=eyJTdGF0ZW1lbnQiOlt7IlJlc291cmNlIjoiaHR0cHM6Ly9wcml2YXRlLXVzLWVhc3QtMS5tYW51c2Nkbi5jb20vc2Vzc2lvbkZpbGUveTZSRWlSU1N3dWxBSTdKOWdreUtrVS9kZXZpY2UtYXR0YWNobWVudHMvQVFmOU1vQ0dVUVJRSWNXR0xoZmVEcy1hNC9yZWYtMS5wbmciLCJDb25kaXRpb24iOnsiRGF0ZUxlc3NUaGFuIjp7IkFXUzpFcG9jaFRpbWUiOjE3OTcyOTI4MDB9fX1dfQ__&Key-Pair-Id=K2QY5QTL8JSY6C&Signature=MEQCICmpXUwLNyOiJa7g7sOudR-PpW0EznqonWA~HDTIztV~AiBfvIHmKtnAJle3EGxnXXhNhBY14ra~qfDz6v5-vYqrYQ__)

Replace the single long settings page with a short settings navigation: **General**, **Appearance**, **Security**, **Backup & Recovery**, and **Advanced**. In Security, keep related settings together and explain their actual effects. Auto-lock and clipboard timeout values are explicit. Local CLI agent access is off by default in the proposed design and must not be shown as protected until the agent has been reviewed and secured.

Backup status is precise: **Not created**, **Created, not yet restore-tested**, **Restore test completed**, or **Status unknown**. A completed write is not a verified restore. Show a verified state only if a real non-destructive restore test succeeds. The example banner illustrates an unverified state, not proof that the app already tracks it.

### 4. Save conflict and recovery

![Proposed future save-conflict experience with both versions preserved](https://private-us-east-1.manuscdn.com/sessionFile/y6REiRSSwulAI7J9gkyKkU/device-attachments/AQf9MoCGUQRQIcWGLhfeDs-a5/ref-1.png?Policy=eyJTdGF0ZW1lbnQiOlt7IlJlc291cmNlIjoiaHR0cHM6Ly9wcml2YXRlLXVzLWVhc3QtMS5tYW51c2Nkbi5jb20vc2Vzc2lvbkZpbGUveTZSRWlSU1N3dWxBSTdKOWdreUtrVS9kZXZpY2UtYXR0YWNobWVudHMvQVFmOU1vQ0dVUVJRSWNXR0xoZmVEcy1hNS9yZWYtMS5wbmciLCJDb25kaXRpb24iOnsiRGF0ZUxlc3NUaGFuIjp7IkFXUzpFcG9jaFRpbWUiOjE3OTcyOTI4MDB9fX1dfQ__&Key-Pair-Id=K2QY5QTL8JSY6C&Signature=MEUCIQDG3-ACgDHs6CcG9w1MGNZP6mPzu41PUf2vZRwyHj8z4AIgFElldzovGMYfQj4h3du50yf3lYo6QUSENqSvodaFzi8_)

This screen is a **future design**, gated on the storage and sync remediation in the roadmap. It must not be enabled while the current implementation can overwrite an unreadable external version. The user sees a clear “Saving paused” state, a comparison between unsaved edits and the disk version, and explicit options to review differences, preserve both encrypted versions, or export an encrypted recovery copy. Secret values remain masked unless the user chooses to reveal them.

Do not rely on wall-clock time as proof of which edit is correct. Do not display “Your edits have not been overwritten” unless the implementation has established and retained the relevant versions. If the app cannot preserve an unsaved edit, the screen must say so rather than imply recovery is assured.

### 5. Windows Portable read-only

![Proposed Windows Portable read-only screen](https://private-us-east-1.manuscdn.com/sessionFile/y6REiRSSwulAI7J9gkyKkU/device-attachments/AQf9MoCGUQRQIcWGLhfeDs-a6/ref-1.png?Policy=eyJTdGF0ZW1lbnQiOlt7IlJlc291cmNlIjoiaHR0cHM6Ly9wcml2YXRlLXVzLWVhc3QtMS5tYW51c2Nkbi5jb20vc2Vzc2lvbkZpbGUveTZSRWlSU1N3dWxBSTdKOWdreUtrVS9kZXZpY2UtYXR0YWNobWVudHMvQVFmOU1vQ0dVUVJRSWNXR0xoZmVEcy1hNi9yZWYtMS5wbmciLCJDb25kaXRpb24iOnsiRGF0ZUxlc3NUaGFuIjp7IkFXUzpFcG9jaFRpbWUiOjE3OTcyOTI4MDB9fX1dfQ__&Key-Pair-Id=K2QY5QTL8JSY6C&Signature=MEUCIQDWGmWx0vgISaSMChPCU~tyNO2FSQ0e7TtiTFRcByPs2QIgDS~J6kVQj1wwIgx5LFg-TkhbluYCEpVMGsUndtkoyLQ_)

A persistent banner and footer identify **Read-only session**. The user can browse and copy a permitted value, but editing, first-run creation, imports and mutations are blocked at the storage boundary. The UI explains why editing is unavailable instead of simply greying out controls. A startup `--readonly` session must not be silently switched to read/write during that process.

“Eject safely” reports success only after the operating system confirms it; if ejection is blocked, explain what happened and how to retry. Read-only is a restriction on Nook's vault writes, not a promise of zero host traces or protection against a compromised machine.

## Product structure and navigation

Use **Vault** as the everyday user-facing term for the current “Nook Pallet” profile. This is a label change only: existing profile IDs, settings, paths, theme overrides and encrypted files must remain intact. A vault selector shows the active vault and offers Switch, Add existing, Create, Rename and Manage vaults. Switching must first handle dirty state; never silently discard edits or expose the previous vault's data after the switch.

The proposed left rail contains All items, Favorites, folders, Trash and New item. Search filters the active vault's visible metadata, not secret values. Filters and result counts should remain stable as selection changes. Keep Quick Launch available as a collapsible rail or clearly labeled section, not a permanently dominant footer. Preserve existing user-configured shortcuts and dock items; moving a control must not remove its capability.

Use a dedicated Tools entry or More menu for import, scan directory, .env comparison, terminal launch, SSH generation, JWT inspection and security health. Advanced functionality remains reachable, but it should not compete with daily search, lock and copy actions. Do not add network requests to the default path: breach checking and endpoint probes stay explicitly scoped and explain any network use.

### Feature coverage

The redesign must keep the existing capabilities unless an item is deliberately disabled for safety:

- Notes, folders, categories, pins, editing, Markdown preview and checklists remain available in the item detail and editor.
- Individual secret copy/reveal, TOTP and auto-type remain available as clearly labeled actions. A masked value is never copied merely because focus moves.
- Attachments, revision history and trash are accessible from item details. A permanent delete is separate from moving to Trash and requires a clear confirmation with the affected item count.
- Import and directory scan show a preview, source, scope, duplicates and changes before commit; offer a safe cancel and an undo or recoverable snapshot where supported.
- Backup, restore, selective travel export, keyfile setup, CLI options and theme settings move into the appropriate settings area.
- Quick Launch, custom hotkeys and per-vault themes continue to work. The location of commands may change, not the underlying data or security settings.
- Sync conflicts and portable read-only are presented only after their safety requirements are implemented and tested.

## Key journeys and interaction contracts

### First run and backup

1. **Choose the intended setup.** Explain the difference between a portable master-password vault and a device-bound mode. Do not imply that a device-bound key can be moved to another computer. Make external imports an explicit alternative, not an automatic overwrite.
2. **Create protection.** Provide a strongly generated passphrase from a reviewed generator or allow a user-selected one with honest guidance. Avoid the current four-word/128-word-list suggestion. If using a keyfile, explain its separate storage and loss implications before committing.
3. **Save and verify.** Explain where the encrypted vault will live. On success, suggest creating a separate encrypted backup. Offer a guided non-destructive restore test; do not label the backup verified until that test completes.
4. **Arrive at the empty vault.** Show one main action, “Create item,” plus a quieter Import option. Starter content should be clearly identified as sample data and easily removable.

### Unlock, find and copy

Summon with the user's configured global hotkey. Unlock with the selected protection mode. On success, focus search and announce the active vault without reading or exposing secrets. Search results show title, folder/category and labels but not secret values.

Preserve Nook's existing quick-paste workflow, but make the exact target explicit before pressing Return. Show the selected item **and field label** in the search result. If there are multiple plausible fields or no confident target, Return opens the item or asks the user to choose a field; it must not silently copy a different value. Provide visible Copy and Auto-Type controls for mouse, keyboard and assistive-technology users. After copying, show “Copied Password” rather than the secret itself, and explain the configured clipboard-clearing interval without guaranteeing that other applications did not retain a copy.

### Edit and save

Default to a readable detail view with Edit as a distinct action. Keep field labels visible while editing. Do not place destructive commands next to the most frequent copy action. Persist edits through a debounced save but show one of **Saving…**, **Saved**, **Unsaved changes**, **Saving paused**, or **Couldn't save** based on actual storage results. Preserve unsaved content when a save fails; show a persistent error and recovery options rather than a transient toast.

For a lock or vault switch while saving has failed, prefer a durable encrypted recovery copy. If safe preservation is unavailable, do not silently discard edits or misreport the vault as locked and saved. The final security/data-loss policy for timed lock versus volatile unsaved edits requires explicit product and security approval; test low-disk and forced-termination cases before release.

### Import and export

Display source and target vault, detected format, number of proposed new/changed/skipped entries and a preview with secrets masked. Ask for a deliberate commit after parsing. On an error, retain the original file and the current vault. For plaintext exports and printable recovery sheets, use a prominent warning about unencrypted output and a clear destination; never claim they are encrypted. For encrypted exports, distinguish completion from restore verification.

### Conflict and backup recovery

When disk content changes unexpectedly, pause saving and preserve both versions before presenting conflict options. The user can compare, keep both or export a recoverable encrypted copy. Do not preselect an overwrite and do not silently use the newest timestamp to discard an edit. The implementation must protect data if the user cancels, closes the window, loses power or changes the vault password.

### Portable and removable drive

Show whether the active vault is portable and whether the current session is read-only. If the drive disappears, stop the agent, clear reachable sensitive state where feasible, show a non-secret explanation, and do not claim unsaved edits were persisted. Eject has flush, lock, close-handles and OS-eject states. If the OS cannot eject, give a retry path; do not report success early.

## State and error patterns

- **Empty vault:** “No items yet” with Create item and Import actions. **No search results:** “No items match this search” with Clear search; preserve the query so it can be edited.
- **Loading or unlocking:** show a labeled progress indicator, retain the current context, prevent duplicate submissions and provide Cancel when the operation can actually be cancelled. An incorrect password, required missing keyfile, unreadable vault and unavailable drive receive distinct, non-sensitive next steps without exposing cryptographic internals.
- **Editing, saving and failure:** show Unsaved changes as soon as the in-memory edit is dirty; Saving only while a write is in progress; Saved only after the storage layer reports a successful commit. If saving fails, keep a persistent explanation and Retry/Recovery actions. Never convert a failed write into a success toast.
- **Locked:** remove item content, selection previews and secret accessibility values from the interface; stop the optional agent. Distinguish hiding a window from locking the vault. A timed lock must fire at the actual deadline without requiring the user to reopen the panel.
- **Read-only:** persist the banner, explain which mutations are unavailable and offer a safe copy action where supported. An attempted write is rejected by storage, even when triggered through an alternate UI or IPC path.
- **Offline or unavailable storage:** local vault use does not require a network. When an explicitly requested network tool is offline, say that only that tool is unavailable and offer Retry. If a cloud-backed folder or removable drive is unavailable, show the actual file error; do not infer sync status merely from internet connectivity or promise that an offline edit is safely synced.
- **Conflict or interrupted recovery:** pause writes, preserve available versions and present a non-destructive decision. If preservation cannot be confirmed, say what is known and offer encrypted export where possible. An interrupted restore must leave the original vault accessible or recoverable.

## Privacy and security copy rules

Describe storage by the location actually selected, not with blanket “only on this device,” “zero footprint,” “end-to-end encrypted,” or “only you have the key” claims. Explain that cloud folders, exports, backups, device-bound Keychain/DPAPI modes and a host operating system may have different access and retention properties. Call a keyfile an additional required file, not a second factor, unless the real protection model justifies that claim. The sample backup and recovery concepts show proposed controls; they do not establish that a recoverable backup exists.

Never place secret values, master passwords, one-time codes, vault contents or sensitive search queries in notifications, crash reports, application logs or analytics. A notification should contain only the operation and a non-sensitive status. Treat metadata such as item names and paths as sensitive too; avoid recording them unless explicitly justified and protected. Mask screen content when locked, but do not promise protection from screen recording, screenshots, screen sharing, malware or another application with access to a copied value.

When the clipboard timeout fires, clear the clipboard only if it still contains the value Nook placed there, using the operating system's change tracking or an equivalent ownership check; do not erase newer user content. Clipboard history, sync and other applications can retain copies despite clearing. Same-user IPC access is not a secure identity boundary: keep the local agent off by default until the roadmap fix and review are complete, minimize responses, stop it on lock, and make its limited protection clear. Preserve existing auto-lock and clipboard preferences during migration; use the existing five-minute and 30-second defaults for new profiles unless product and security review intentionally changes them.

## Layout, type and component system

The target wide layout is **1,024 × 660** logical points/DIP, subject to the visible screen and OS scaling. At **960+** width, show the navigation rail, list and detail. Between **760 and 959**, collapse navigation behind a labeled sidebar button while retaining list and detail. Below **760**, show either the list or detail with a clear Back to results action; keep search and Lock accessible. Respect the current **680 × 410** minimum as a compatibility constraint until tested alternatives are approved. The layout must also reflow under enlarged text; a numeric width breakpoint alone is insufficient.

Use the platform system font. Start with 13 pt/DIP body, 12 for secondary labels and 15–20 for headings; permit platform and user text scaling rather than freezing these sizes. Default interactive targets should be at least **32 × 32** logical units, with a preferred 36-unit button height and adequate spacing. Apple's published macOS guidance lists a 28 × 28 pt default and a 20 × 20 pt minimum; this proposal deliberately uses a larger app-level target. [1]

Use 4, 8, 12, 16, 24 and 32 as the spacing scale. Components share consistent labeled states: default, hover, focus, pressed, selected, disabled, busy and error. Icon-only controls need an accessible name, tooltip and non-color state indication. Focus is visible and moves predictably into and out of dialogs. Use a short fade or an immediate change when Reduce Motion is enabled.

### Semantic color and contrast

For the proposed Sakura light theme: canvas `#FCF9FA`, panel `#FFFFFF`, primary ink `#28242B`, secondary ink `#625761`, accent `#852E53`, selected surface `#F4E7ED`. For dark: canvas `#19151B`, panel `#241D25`, primary ink `#F6EEF2`, secondary ink `#D0C1CB`, accent `#F3A7C6`, selected surface `#5A2940`. Warning and danger text use the token file rather than ad hoc red/green values.

Indicative checks on opaque sample pairs: light primary/canvas **14.57:1**, light secondary/canvas **6.57:1**, light accent/white **8.36:1**, dark primary/canvas **15.83:1**, and dark secondary/panel **9.53:1**. These are calculations on the proposed hex pairs, not measurements of the generated screenshots or every state. Target at least **4.5:1** for ordinary text and **3:1** for meaningful control boundaries and non-text graphics, adapting the WCAG guidance to this native product. [2] Test transparency, every theme, selected/disabled/focus states and system high-contrast modes in the actual app before claiming accessibility.

## Accessibility and keyboard specification

Provide full keyboard operation and consistent, visible focus. Search is reachable with `⌘F` on macOS and `Ctrl+F` on Windows; preserve the existing summon, lock, creation and settings shortcuts where they do not conflict with platform or user settings. Arrow keys move through search results; Enter follows the explicit target rules above. Escape first closes the topmost temporary UI, then clears search, then dismisses the panel. The focus returns to the trigger after closing a dialog. Expose a discoverable shortcut list and allow users to change the global shortcut.

The unlock screen's tab order is vault selector, password, reveal, required keyfile picker when applicable, Unlock, and recovery help. After unlocking, focus search; forward traversal moves through navigation, results, detail actions and footer, with the order adjusted to the visible responsive layout. Within result lists, use one tab stop and arrow-key selection. A dialog traps focus while open and restores it on close. Do not intercept ordinary editing, undo/redo or text-selection shortcuts.

Support VoiceOver on macOS and Narrator/UI Automation on Windows. Announce item title, category, selected state and available actions without reading hidden secret values by default. Give each copy/reveal control a name such as “Copy password for Acme account,” not just “button.” Screen reader output for a secret value requires an explicit reveal/accessibility choice, a clear warning and security review; do not assume a visual mask also hides the accessibility value. Custom WPF controls need appropriate automation peers and events. [3]

Permit pasting into master-password and one-time-code inputs and use properly labeled secure fields. The W3C's authentication guidance discusses paste and password-manager support as ways to reduce cognitive burden; here it is a design reference, not a declaration of web-standard conformance for a native app. [4] Respect larger text, Increase Contrast/high-contrast, keyboard access and reduced motion. Aim for 200% text enlargement without lost functionality and test on both platforms. [1] [5]

## Performance and reliability optimization

**Search.** Build an in-memory metadata index only while the vault is unlocked. Search titles, folder names, categories and field labels; do not include secret values unless an explicitly reviewed setting is introduced. Debounce text input, cancel obsolete work, preserve selection by stable ID and avoid rebuilding the entire window on every character. Clear search and index data on lock. Do not emit queries or vault contents to telemetry.

**Lists and layout.** Use SwiftUI lazy/virtualized lists and WPF virtualization with stable identities. Measure scroll performance with large synthetic vaults. Break up the large Windows window classes into independently testable views and presentation models while preserving the shared storage core. Avoid a wholesale rewrite or vault-format changes during the visual refresh.

**Saving.** Keep the existing debounce only if a durable save result drives the UI. Surface failure persistently, make retry explicit and preserve unsaved work. Apply the conflict and crash-consistency fixes before enabling any multi-writer workflow.

**Startup and operations.** Render the locked shell promptly, then defer nonessential work. Keep cryptographic derivation, file scanning and endpoint probes off the UI thread, with cancellation and progress where relevant. Auto-lock deadlines, clipboard clearing, read-only enforcement and IPC lifecycle are security behavior, not animation or cosmetic work.

**Suggested measurable targets, not verified results:** on a defined reference machine with a synthetic vault of 500 items, achieve p95 local metadata search below 150 ms after input is delivered; no visible UI hang while unlocking or importing; and no dropped input or clipped controls during a 200% text-scale test. Record hardware, OS, dataset and measurement method, and revise targets after baseline measurements.

## Native implementation map

1. **Shared specification and tokens.** Translate `nook-design-tokens.json` into native SwiftUI semantic styles and WPF resource dictionaries. Keep existing theme IDs and user preferences; map old themes to new semantic roles. Support native high-contrast overrides. No storage-schema migration is required for a label or palette change.
2. **macOS shell.** Refactor `Sources/Nook/Views/MainPanelView.swift`, `SidebarView.swift`, `NoteEditorView.swift`, `LockScreenView.swift`, `SettingsOverlayView.swift` and `QuickLaunchBarView.swift`. Adapt `FloatingPanelController.swift` for tested sizing and reflow without changing summon, hide, focus return or screen-sharing semantics unexpectedly. Use existing view-model operations rather than duplicating storage logic.
3. **Windows desktop.** Extract the corresponding header, navigation, list, detail and settings components from `windows/Nook.App/MainWindow.cs` into WPF views/presentation models. Use system controls and automation peers; maintain DPAPI, hotkey and tray integration.
4. **Windows Portable.** Reuse shared Windows UI components where practical, but keep USB, read-only, agent and eject policy behind explicit portable-specific services. `windows-portable/Nook.Portable.App/PortableMainWindow.cs` remains the relevant integration point during migration. Enforce read-only below UI and do not inherit a desktop write path accidentally.
5. **Safety dependencies.** Complete fail-closed storage, real auto-lock, passphrase improvements, portable read-only and IPC hardening from the roadmap before enabling designs that claim those properties. Add feature flags or disable unsafe functionality rather than hiding it behind a new screen.

## Delivery order and acceptance

**Pass 1 — safe foundations.** Finalize the terminology, responsive shell, semantic tokens and accessibility components. Implement the P0 security fixes in parallel. Keep the data model and existing preferences intact.

**Pass 2 — everyday work.** Build unlock, search, list/detail, safe copy and visible save states. Validate keyboard flow and recovery from a failed save before adding advanced tools.

**Pass 3 — settings, import and recovery.** Split settings, implement backup status, add clear import/export warnings and preserve feature parity. Only then surface verified backup and safe conflict workflows.

**Pass 4 — Windows and portable parity.** Apply the same information architecture with native platform controls. Test desktop and portable behavior on actual Windows machines and removable media, including startup in read-only mode.

A design implementation is ready for release review only when: the promised workflows match real application behavior; no source or vault data is lost; all prior user settings survive; locked-state metadata and accessibility values are verified; keyboard and screen reader tasks pass; themes and text scaling are readable; error/empty/loading states are complete; and the original production-readiness gates are satisfied. Run a small usability study with representative users, including keyboard-only and screen-reader participants, using synthetic data. Ask them to find and copy a specific field, create and restore a backup, recover from a save failure, find portable read-only status, and lock the vault. Record task success, errors and confusion; no outcomes are assumed by this proposal.

### Independent acceptance checks

1. With a vault containing multiple copyable fields, navigate using only the keyboard. Enter copies only the explicitly named field or opens a field picker; changing selection alone never copies a value.
2. Trigger the configured idle deadline with the panel hidden. Without reopening it, verify that the session locks and the agent stops. Search, previews and hidden accessibility values are unavailable while locked.
3. Simulate disk-full, changed-on-disk, unreadable external version and interrupted save. A persistent error appears; the original disk file is not overwritten on uncertainty, and all versions the product claims to preserve are recoverable.
4. Create a backup, then verify its UI is not labeled restore-tested until an independent non-destructive restore test completes. Restore into an isolated location and compare synthetic content; verify device-bound limitations and lost-password guidance.
5. Start Windows Portable with `--readonly` against both an existing vault and an empty location. Exercise first-run, import, settings, archives, IPC, eject and selected export paths; verify no writes to the protected workspace. Test actual Windows and removable media.
6. Copy a synthetic secret, replace the clipboard with unrelated content, then let the timer expire. The unrelated content remains; notifications and logs contain neither the secret nor the search query.
7. At minimum window size, 200% text scaling, high-contrast mode and reduced motion on each platform, complete unlock, search, edit, lock and recovery with keyboard and a screen reader. No required control is clipped, invisible or missing an accessible name.
8. Migrate a test profile with existing hotkeys, vault IDs, themes, auto-lock and clipboard preferences. Verify those settings and vault contents survive; run the existing automated suites and the roadmap's security exit tests in addition to the UI checks.

## References

[1] [Apple Human Interface Guidelines: Accessibility](https://developer.apple.com/design/human-interface-guidelines/accessibility).  
[2] [Web Content Accessibility Guidelines 2.2](https://www.w3.org/TR/WCAG22/).  
[3] [Microsoft WPF accessibility best practices](https://learn.microsoft.com/en-us/dotnet/framework/ui-automation/accessibility-best-practices).  
[4] [W3C: Accessible Authentication Minimum](https://www.w3.org/WAI/WCAG22/Understanding/accessible-authentication-minimum.html).  
[5] [Microsoft Fluent 2 accessibility guidance](https://fluent2.microsoft.design/accessibility).

[1]: https://developer.apple.com/design/human-interface-guidelines/accessibility "Apple Human Interface Guidelines: Accessibility"
[2]: https://www.w3.org/TR/WCAG22/ "Web Content Accessibility Guidelines 2.2"
[3]: https://learn.microsoft.com/en-us/dotnet/framework/ui-automation/accessibility-best-practices "Microsoft WPF accessibility best practices"
[4]: https://www.w3.org/WAI/WCAG22/Understanding/accessible-authentication-minimum.html "W3C: Accessible Authentication Minimum"
[5]: https://fluent2.microsoft.design/accessibility "Microsoft Fluent 2 accessibility guidance"
