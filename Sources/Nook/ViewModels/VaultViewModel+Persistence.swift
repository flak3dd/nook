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
            diskConflictSummary = vaultStore.inspectDiskConflictSummary()
            showSmartSortBanner("Saving paused. \(error.localizedDescription)")
            return false
        }
    }

    public func openConflictResolutionSheet() {
        diskConflictSummary = vaultStore.inspectDiskConflictSummary()
        isConflictSheetPresented = true
    }

    /// Exports the current in-memory document as an encrypted `.nookbackup` WITHOUT attempting to overwrite the live vault.
    public func exportRecoveryCopy(to url: URL, passphrase: String) throws {
        let doc = makeDocument()
        let data = try vaultStore.exportEncryptedBackup(document: doc, passphrase: passphrase)
        try data.write(to: url, options: [.atomic])
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
        showSmartSortBanner("Saved encrypted recovery copy (\(url.lastPathComponent))")
    }

    /// Preserves unsaved local edits into a sibling encrypted `.conflict-local-*.nook` file, then reloads the disk version safely.
    /// Returns an error message on failure without discarding in-memory edits.
    public func preserveLocalAndReloadDiskVault() -> String? {
        guard hasLoadedVault else { return "Vault is not loaded." }
        let preservedPath: String
        do {
            preservedPath = try vaultStore.preservePendingConflict(makeDocument(), session: sessionKey)
        } catch {
            return "Could not preserve local edits safely: \(error.localizedDescription). Nothing was discarded."
        }

        do {
            let (reloaded, header) = try vaultStore.reloadAuthenticated(session: sessionKey)
            notes = reloaded.notes
            quickLaunchItems = reloaded.quickLaunchItems
            purgedNoteIDs = reloaded.purgedNoteIDs
            currentVaultHeader = header
            syncGuard.recordKnownDiskState(for: vaultStore.vaultURL)
            vaultError = nil
            hasUnsavedEdits = false
            isConflictSheetPresented = false
            diskConflictSummary = nil
            selectedNoteID = listedNotes.first?.id
            captureSecretBaselines()
            showSmartSortBanner("Kept local edits in \((preservedPath as NSString).lastPathComponent) and reloaded disk vault")
            return nil
        } catch {
            // Disk vault changed protection/key or is unreadable: keep preserved local file and require safe unlock/inspection.
            diskConflictSummary = vaultStore.inspectDiskConflictSummary()
            vaultError = "Local edits saved to \((preservedPath as NSString).lastPathComponent), but the disk vault could not be decrypted with the current session (\(error.localizedDescription))."
            return vaultError
        }
    }

}
