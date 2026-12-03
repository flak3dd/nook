import Foundation
import Testing
@testable import NookCore

@Suite("Vault session services")
struct VaultSessionServicesTests {
    @Test("A hidden panel locks when its own deadline passes, even if the system is active")
    func hiddenDeadlineLocksWhileActive() {
        let hidden = Date(timeIntervalSince1970: 1_000)
        let now = hidden.addingTimeInterval(300)
        #expect(VaultLockPolicy.shouldLock(
            lockAvailable: true,
            autoLockSeconds: 300,
            panelVisible: false,
            hiddenAt: hidden,
            now: now,
            systemIdleSeconds: 0
        ))
        #expect(!VaultLockPolicy.shouldLock(
            lockAvailable: true,
            autoLockSeconds: 300,
            panelVisible: false,
            hiddenAt: hidden,
            now: hidden.addingTimeInterval(299),
            systemIdleSeconds: 0
        ))
    }

    @Test("System idle locks a visible panel, and Never or an unavailable lock does not")
    func idleAndNever() {
        #expect(VaultLockPolicy.shouldLock(
            lockAvailable: true,
            autoLockSeconds: 60,
            panelVisible: true,
            hiddenAt: nil,
            now: Date(),
            systemIdleSeconds: 60
        ))
        #expect(!VaultLockPolicy.shouldLock(
            lockAvailable: true,
            autoLockSeconds: -1,
            panelVisible: false,
            hiddenAt: Date().addingTimeInterval(-10_000),
            now: Date(),
            systemIdleSeconds: 10_000
        ))
        #expect(!VaultLockPolicy.shouldLock(
            lockAvailable: false,
            autoLockSeconds: 0,
            panelVisible: false,
            hiddenAt: Date(),
            now: Date(),
            systemIdleSeconds: 0
        ))
    }

    @Test("Save status never calls a conflict or a failed write Saved")
    func savePhases() {
        #expect(VaultSavePhase.resolve(isSaving: false, hasUnsavedEdits: false, lastError: nil) == .saved)
        #expect(VaultSavePhase.resolve(isSaving: true, hasUnsavedEdits: true, lastError: nil) == .saving)
        #expect(VaultSavePhase.resolve(isSaving: false, hasUnsavedEdits: true, lastError: nil) == .unsaved)
        let paused = VaultSavePhase.resolve(isSaving: false, hasUnsavedEdits: true, lastError: "Saving paused. Conflict copies were found.")
        #expect(paused == .paused("Saving paused. Conflict copies were found."))
        #expect(VaultSavePhase.resolve(isSaving: false, hasUnsavedEdits: false, lastError: "Disk full") == .failed("Disk full"))
    }

    @Test("Quick Launch shortcuts and moves stay inside the dock")
    func quickLaunch() {
        let a = QuickLaunchItem(title: "A", address: "a.example")
        let b = QuickLaunchItem(title: "B", address: "b.example")
        let c = QuickLaunchItem(title: "C", address: "c.example")
        let items = [a, b, c]
        #expect(QuickLaunchArrangement.item(atOneBasedIndex: 2, in: items)?.id == b.id)
        #expect(QuickLaunchArrangement.item(atOneBasedIndex: 0, in: items) == nil)
        #expect(QuickLaunchArrangement.item(atOneBasedIndex: 9, in: items) == nil)
        let moved = QuickLaunchArrangement.moving(items, id: a.id, by: 2)
        #expect(moved.map(\.id) == [c.id, b.id, a.id])
        #expect(QuickLaunchArrangement.moving(items, id: c.id, by: 1).map(\.id) == items.map(\.id))
    }

    @Test("Import replace and merge keep tombstones and describe the result")
    func importPlan() {
        let kept = NoteItem(title: "Kept")
        let doomed = UUID()
        let current = VaultDocument(notes: [kept], purgedNoteIDs: [doomed])
        let imported = VaultDocument(notes: [kept, NoteItem(id: doomed, title: "Gone"), NoteItem(title: "New")])
        let merged = VaultImportPlan.commit(current: current, imported: imported, replaceExisting: false)
        #expect(merged.document.notes.contains { $0.id == kept.id })
        #expect(!merged.document.notes.contains { $0.id == doomed })
        #expect(merged.message.contains("Merged"))
        let replaced = VaultImportPlan.commit(current: current, imported: imported, replaceExisting: true)
        #expect(replaced.document.notes.contains { $0.id == doomed })
        #expect(replaced.message.hasPrefix("Restored"))
    }

    @Test("Navigation filters notes without dropping pinned or trashed items from the wrong section")
    func navigation() {
        let pinned = NoteItem(title: "Pin", folder: "Work", isPinned: true)
        let plain = NoteItem(title: "Plain", folder: "Home")
        let trashed = NoteItem(title: "Old", deletedAt: Date())
        #expect(VaultNavigation.all.includes(pinned))
        #expect(!VaultNavigation.all.includes(trashed))
        #expect(VaultNavigation.favorites.includes(pinned))
        #expect(!VaultNavigation.favorites.includes(plain))
        #expect(VaultNavigation.folder("work").includes(pinned))
        #expect(!VaultNavigation.folder("work").includes(plain))
        #expect(VaultNavigation.trash.includes(trashed))
        #expect(WorkspaceColumnLayout.forWidth(1024) == .threeColumn)
        #expect(WorkspaceColumnLayout.forWidth(800) == .listAndDetail)
        #expect(WorkspaceColumnLayout.forWidth(700) == .singlePane)
    }

    @Test("Purge recording does not duplicate identifiers")
    func purgeRecording() {
        let id = UUID()
        let once = VaultDocumentBuilder.recordingPurge(of: [id, id], into: [])
        #expect(once == [id])
        #expect(VaultDocumentBuilder.recordingPurge(of: [id], into: once) == [id])
    }

    @Test("All 9 Light and Dark pastel themes satisfy WCAG AA contrast across core text and accent surfaces")
    func allThemesMeetWCAGContrast() {
        let white = PastelColor(hex: 0xFFFFFF)
        for theme in PastelTheme.allCases {
            let p = theme.palette
            let onAccent = p.isDark
                ? PastelColor(red: p.windowBackground.red, green: p.windowBackground.green, blue: p.windowBackground.blue, alpha: 1.0)
                : white

            #expect(p.primaryInk.contrastRatio(against: p.windowBackground) >= 7.0, "primaryInk/windowBackground failed for \(theme.rawValue)")
            #expect(p.primaryInk.contrastRatio(against: p.editorBackground) >= 7.0, "primaryInk/editorBackground failed for \(theme.rawValue)")
            #expect(p.primaryInk.contrastRatio(against: p.selectedCard) >= 7.0, "primaryInk/selectedCard failed for \(theme.rawValue)")

            #expect(p.secondaryInk.contrastRatio(against: p.windowBackground) >= 4.5, "secondaryInk/windowBackground failed for \(theme.rawValue)")
            #expect(p.secondaryInk.contrastRatio(against: p.sidebarBackground) >= 4.5, "secondaryInk/sidebarBackground failed for \(theme.rawValue)")
            #expect(p.secondaryInk.contrastRatio(against: p.editorBackground) >= 4.5, "secondaryInk/editorBackground failed for \(theme.rawValue)")

            #expect(p.accent.contrastRatio(against: p.editorBackground) >= 4.5, "accent/editorBackground failed for \(theme.rawValue)")
            #expect(p.accent.contrastRatio(against: p.accentSoft) >= 4.5, "accent/accentSoft failed for \(theme.rawValue)")
            #expect(onAccent.contrastRatio(against: p.accent) >= 4.5, "onAccent/accent failed for \(theme.rawValue)")
        }
    }

    @Test("Explicit Quick-Paste returns confident target only when unambiguous, and asks when multiple fields could match")
    func quickPasteExplicitResolution() {
        let user = SecretEntry(label: "Username", value: "alice@example.com", isMaskedByDefault: false)
        let pass = SecretEntry(label: "Password", value: "super-secret-pass", isMaskedByDefault: true)
        let totp = SecretEntry(label: "2FA (TOTP)", value: "JBSWY3DPEHPK3PXP", isMaskedByDefault: true)
        let loginNote = NoteItem(title: "GitHub", folder: "Work", secrets: [user, pass, totp])

        // Query matching title only -> multiple plausible fields -> ambiguous (never silently guess)
        if case .ambiguous(let choices) = loginNote.resolveQuickPaste(for: "github") {
            #expect(choices.count == 3)
        } else {
            Issue.record("Expected ambiguous resolution when query only matches title and 3 secrets exist")
        }

        // Query matching specific field label -> confident
        #expect(loginNote.resolveQuickPaste(for: "github password") == .confident(pass))
        #expect(loginNote.resolveQuickPaste(for: "github 2fa") == .confident(totp))
        #expect(loginNote.resolveQuickPaste(for: "github username") == .confident(user))

        // Single-secret note -> always confident
        let singleNote = NoteItem(title: "Stripe", secrets: [SecretEntry(label: "API Key", value: "sk_live_123")])
        #expect(singleNote.resolveQuickPaste(for: "stripe") == .confident(singleNote.secrets[0]))

        // Body-only note -> noteBody
        let proseNote = NoteItem(title: "Memo", body: "Remember to rotate staging cert")
        #expect(proseNote.resolveQuickPaste(for: "memo") == .noteBody)

        // Empty note -> none
        let emptyNote = NoteItem(title: "Blank", body: "   ")
        #expect(emptyNote.resolveQuickPaste(for: "blank") == .none)
    }

    @Test("Non-destructive backup verification decrypts in memory without touching the live vault")
    func nonDestructiveBackupVerification() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("nook-verify-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }

        let vaultURL = dir.appendingPathComponent("vault.nook")
        let keyStore = InMemoryMasterKeyStore()
        let store = VaultStore(vaultURL: vaultURL, keyStore: keyStore)
        _ = try store.loadOrInitialize()
        let beforeDigest = VaultSyncGuard.sha256Hex(of: vaultURL)

        let backupDoc = VaultDocument(
            notes: [
                NoteItem(title: "Prod API", secrets: [SecretEntry(label: "Token", value: "tok_abc"), SecretEntry(label: "Key", value: "key_xyz")]),
                NoteItem(title: "Old Note", deletedAt: Date())
            ],
            quickLaunchItems: [QuickLaunchItem(title: "Console", address: "https://example.com")]
        )
        let backupBytes = try store.exportEncryptedBackup(
            document: backupDoc,
            passphrase: "correct-horse-battery",
            kdf: .argon2id,
            argon2MemoryKiB: 8 * 1024,
            argon2TimeCost: 1
        )

        let verified = try store.verifyEncryptedBackup(from: backupBytes, passphrase: "correct-horse-battery")
        #expect(verified.noteCount == 2)
        #expect(verified.activeNoteCount == 1)
        #expect(verified.trashedNoteCount == 1)
        #expect(verified.secretCount == 2)
        #expect(verified.quickLaunchCount == 1)
        #expect(verified.kdfName == "NOOKv3 Argon2id")

        // Active vault on disk must remain byte-for-byte untouched
        #expect(VaultSyncGuard.sha256Hex(of: vaultURL) == beforeDigest)

        // Wrong password must throw
        #expect(throws: Error.self) {
            _ = try store.verifyEncryptedBackup(from: backupBytes, passphrase: "wrong-passphrase")
        }

        // Corrupted payload must throw
        var corrupted = backupBytes
        corrupted[corrupted.count - 1] ^= 0xFF
        #expect(throws: Error.self) {
            _ = try store.verifyEncryptedBackup(from: corrupted, passphrase: "correct-horse-battery")
        }
    }

    @Test("Conflict recovery preserves local edits and reloadAuthenticated advances expected digest safely")
    func conflictRecoveryReloadAuthenticated() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("nook-reload-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }

        let vaultURL = dir.appendingPathComponent("vault.nook")
        let keyStore = InMemoryMasterKeyStore()
        let storeA = VaultStore(vaultURL: vaultURL, keyStore: keyStore)
        let guardA = VaultSyncGuard()

        let initial = try storeA.loadOrInitialize()
        guardA.recordKnownDiskState(for: vaultURL)

        // Simulate external writer updating the vault on disk
        let storeB = VaultStore(vaultURL: vaultURL, keyStore: keyStore)
        var externalDoc = try storeB.loadOrInitialize()
        externalDoc.notes.append(NoteItem(title: "From Other Machine"))
        try storeB.save(externalDoc)

        // Store A's save fails closed and preserves a conflict copy
        var localDoc = initial
        localDoc.notes.append(NoteItem(title: "Unsaved Local Edit"))
        #expect(throws: VaultStoreError.self) {
            _ = try guardA.saveWithSyncMerge(store: storeA, document: localDoc, session: nil)
        }

        let summary = storeA.inspectDiskConflictSummary()
        #expect(summary.fileExists)
        #expect(!summary.conflictCopyPaths.isEmpty)

        // Explicit user reload re-authenticates disk revision so subsequent saves succeed
        let (reloaded, _) = try storeA.reloadAuthenticated(session: nil)
        guardA.recordKnownDiskState(for: vaultURL)
        #expect(reloaded.notes.contains { $0.title == "From Other Machine" })

        var nextDoc = reloaded
        nextDoc.notes.append(NoteItem(title: "Post-Recovery Edit"))
        let report = try guardA.saveWithSyncMerge(store: storeA, document: nextDoc, session: nil)
        #expect(report.mergedDocument.notes.contains { $0.title == "Post-Recovery Edit" })
    }

    @Test("AppSettings decodes legacy JSON without isQuickLaunchCollapsed and persists toggle")
    func appSettingsQuickLaunchCollapsedCompatibility() throws {
        let legacyJSON = Data("{\"theme\":\"sakura\"}".utf8)
        let decoded = try JSONDecoder().decode(AppSettings.self, from: legacyJSON)
        #expect(decoded.isQuickLaunchCollapsed == false)

        var updated = decoded
        updated.isQuickLaunchCollapsed = true
        let encoded = try JSONEncoder().encode(updated)
        let roundTripped = try JSONDecoder().decode(AppSettings.self, from: encoded)
        #expect(roundTripped.isQuickLaunchCollapsed == true)
    }
}
