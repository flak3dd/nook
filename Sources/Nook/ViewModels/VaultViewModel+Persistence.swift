import Foundation
import NookCore

extension VaultViewModel {
    // MARK: - Encrypted Persistence

    func scheduleSave() {
        guard hasLoadedVault else { return }
        hasUnsavedEdits = true
        saveTask?.cancel()
        saveTask = Task { @MainActor [weak self] in
            try? await Task.sleep(for: .milliseconds(250))
            guard !Task.isCancelled else { return }
            self?.flushSave()
        }
    }

    @discardableResult
    public func flushSave() -> Bool {
        saveTask?.cancel()
        saveTask = nil
        guard hasLoadedVault else { return true }
        isSaving = true
        defer { isSaving = false }
        commitPendingSecretRotations()
        do {
            let report = try syncGuard.saveWithSyncMerge(
                store: vaultStore,
                document: makeDocument(),
                session: sessionKey
            )
            if report.didMergeRemoteChanges {
                notes = report.mergedDocument.notes
                quickLaunchItems = report.mergedDocument.quickLaunchItems
                purgedNoteIDs = report.mergedDocument.purgedNoteIDs
                showSmartSortBanner("Cloud sync merged (+\(report.addedNotes) new, ~\(report.updatedNotes) updated)")
            }
            vaultError = nil
            hasUnsavedEdits = false
            return true
        } catch {
            vaultError = error.localizedDescription
            showSmartSortBanner("Saving paused. \(error.localizedDescription)")
            return false
        }
    }

}
