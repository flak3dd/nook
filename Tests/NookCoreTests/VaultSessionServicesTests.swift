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
}
