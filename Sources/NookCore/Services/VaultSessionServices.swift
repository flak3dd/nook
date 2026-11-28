import Foundation

/// Decides when a hidden or idle vault should lock. The panel does not have to be visible.
public enum VaultLockPolicy {
    public static func shouldLock(
        lockAvailable: Bool,
        autoLockSeconds: Int,
        panelVisible: Bool,
        hiddenAt: Date?,
        now: Date,
        systemIdleSeconds: TimeInterval
    ) -> Bool {
        guard lockAvailable, autoLockSeconds >= 0 else { return false }
        if autoLockSeconds == 0 {
            return !panelVisible
        }
        let limit = TimeInterval(autoLockSeconds)
        if !panelVisible, let hiddenAt, now.timeIntervalSince(hiddenAt) >= limit {
            return true
        }
        return systemIdleSeconds >= limit
    }
}

/// What the footer may claim about the last save. A failed write is never reported as saved.
public enum VaultSavePhase: Equatable, Sendable {
    case saved
    case saving
    case unsaved
    case paused(String)
    case failed(String)

    public var label: String {
        switch self {
        case .saved: return "Saved"
        case .saving: return "Saving…"
        case .unsaved: return "Unsaved changes"
        case .paused: return "Saving paused"
        case .failed: return "Couldn't save"
        }
    }

    public var detail: String? {
        switch self {
        case .paused(let message), .failed(let message):
            return message
        case .saved, .saving, .unsaved:
            return nil
        }
    }

    public static func resolve(isSaving: Bool, hasUnsavedEdits: Bool, lastError: String?) -> VaultSavePhase {
        if let lastError, !lastError.isEmpty {
            let lowered = lastError.lowercased()
            if lowered.contains("conflict") || lowered.contains("paused") || lowered.contains("preserve") || lowered.contains("resolve") {
                return .paused(lastError)
            }
            return .failed(lastError)
        }
        if isSaving { return .saving }
        if hasUnsavedEdits { return .unsaved }
        return .saved
    }
}

public enum BackupVerificationState: String, Codable, Equatable, Sendable, CaseIterable {
    case notCreated
    case createdNotTested
    case restoreTested
    case unknown

    public var label: String {
        switch self {
        case .notCreated: return "Not created"
        case .createdNotTested: return "Created, not yet restore-tested"
        case .restoreTested: return "Restore test completed"
        case .unknown: return "Status unknown"
        }
    }
}

/// Which part of the vault the navigation rail is showing. Existing note data is not changed.
public enum VaultNavigation: Equatable, Sendable {
    case all
    case favorites
    case folder(String)
    case trash

    public func includes(_ note: NoteItem) -> Bool {
        switch self {
        case .all:
            return !note.isTrashed
        case .favorites:
            return note.isPinned && !note.isTrashed
        case .folder(let name):
            return !note.isTrashed && note.normalizedFolder?.caseInsensitiveCompare(name) == .orderedSame
        case .trash:
            return note.isTrashed
        }
    }
}

public enum WorkspaceColumnLayout: Equatable, Sendable {
    case threeColumn
    case listAndDetail
    case singlePane

    public static func forWidth(_ width: CGFloat) -> WorkspaceColumnLayout {
        if width >= 960 { return .threeColumn }
        if width >= 760 { return .listAndDetail }
        return .singlePane
    }
}

public enum QuickLaunchArrangement {
    public static func item(atOneBasedIndex index: Int, in items: [QuickLaunchItem]) -> QuickLaunchItem? {
        let zero = index - 1
        guard items.indices.contains(zero) else { return nil }
        return items[zero]
    }

    public static func moving(_ items: [QuickLaunchItem], id: UUID, by offset: Int) -> [QuickLaunchItem] {
        guard let index = items.firstIndex(where: { $0.id == id }) else { return items }
        let destination = index + offset
        guard items.indices.contains(destination) else { return items }
        var copy = items
        copy.swapAt(index, destination)
        return copy
    }
}

public enum VaultDocumentBuilder {
    public static func make(
        notes: [NoteItem],
        quickLaunchItems: [QuickLaunchItem],
        purgedNoteIDs: [UUID]
    ) -> VaultDocument {
        VaultDocument(notes: notes, quickLaunchItems: quickLaunchItems, purgedNoteIDs: purgedNoteIDs)
    }

    public static func recordingPurge(of ids: some Sequence<UUID>, into existing: [UUID]) -> [UUID] {
        var result = existing
        for id in ids where !result.contains(id) {
            result.append(id)
        }
        return result
    }
}

public struct VaultImportPlan: Equatable, Sendable {
    public let document: VaultDocument
    public let message: String

    public static func commit(current: VaultDocument, imported: VaultDocument, replaceExisting: Bool) -> VaultImportPlan {
        if replaceExisting {
            return VaultImportPlan(
                document: imported,
                message: "Restored \(imported.notes.count) notes and \(imported.quickLaunchItems.count) endpoints."
            )
        }
        let summary = VaultStore.mergeBackup(current: current, imported: imported)
        return VaultImportPlan(
            document: summary.document,
            message: "Merged \(summary.addedNotes) new notes, \(summary.updatedNotes) updated, and \(summary.addedEndpoints) endpoints."
        )
    }
}
