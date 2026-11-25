import CryptoKit
import Foundation

public struct VaultSyncMergeReport: Equatable, Sendable {
    public let mergedDocument: VaultDocument
    public let didMergeRemoteChanges: Bool
    public let addedNotes: Int
    public let updatedNotes: Int
    public let addedEndpoints: Int
    public let mergedConflictFiles: [String]
}

/// Detects external cloud-sync changes (Dropbox, OneDrive, iCloud, Syncthing) via SHA-256 revision
/// tracking and automatically performs non-destructive timestamp-based merges instead of clobbering edits.
public final class VaultSyncGuard: @unchecked Sendable {
    private let lock = NSLock()
    private var lastKnownDigestHex: String?

    public init() {}

    public static func sha256Hex(of url: URL) -> String? {
        guard let data = try? Data(contentsOf: url) else { return nil }
        return sha256Hex(of: data)
    }

    public static func sha256Hex(of data: Data) -> String {
        SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
    }

    public func recordKnownDiskState(for vaultURL: URL) {
        let digest = Self.sha256Hex(of: vaultURL)
        lock.lock()
        lastKnownDigestHex = digest
        lock.unlock()
    }

    public func hasExternalChange(at vaultURL: URL) -> Bool {
        guard let current = Self.sha256Hex(of: vaultURL) else { return false }
        lock.lock()
        let known = lastKnownDigestHex
        lock.unlock()
        guard let known else { return false }
        return current != known
    }

    /// Saves `document` safely; if `vault.nook` changed on disk since the last load/save, decrypts the
    /// external file and merges changes non-destructively before writing.
    public func saveWithSyncMerge(
        store: VaultStore,
        document: VaultDocument,
        session: VaultSessionKey?
    ) throws -> VaultSyncMergeReport {
        var finalDoc = document
        var didMerge = false
        var addedNotes = 0
        var updatedNotes = 0
        var addedEndpoints = 0

        if hasExternalChange(at: store.vaultURL),
           let diskBytes = try? Data(contentsOf: store.vaultURL),
           let remoteDoc = try? store.decryptRaw(diskBytes, session: session) {
            let merged = VaultStore.mergeBackup(current: document, imported: remoteDoc)
            finalDoc = merged.document
            didMerge = (merged.addedNotes > 0 || merged.updatedNotes > 0 || merged.addedEndpoints > 0)
            addedNotes = merged.addedNotes
            updatedNotes = merged.updatedNotes
            addedEndpoints = merged.addedEndpoints
        }

        try store.save(finalDoc, session: session)
        recordKnownDiskState(for: store.vaultURL)

        return VaultSyncMergeReport(
            mergedDocument: finalDoc,
            didMergeRemoteChanges: didMerge,
            addedNotes: addedNotes,
            updatedNotes: updatedNotes,
            addedEndpoints: addedEndpoints,
            mergedConflictFiles: []
        )
    }

    /// Reloads an externally modified `vault.nook` (e.g. from Dropbox/iCloud/OneDrive) and merges remote edits non-destructively.
    public func pullExternalUpdatesIfChanged(
        store: VaultStore,
        current: VaultDocument,
        session: VaultSessionKey?
    ) -> VaultSyncMergeReport {
        guard hasExternalChange(at: store.vaultURL),
              let diskBytes = try? Data(contentsOf: store.vaultURL),
              let remoteDoc = try? store.decryptRaw(diskBytes, session: session) else {
            return VaultSyncMergeReport(
                mergedDocument: current,
                didMergeRemoteChanges: false,
                addedNotes: 0,
                updatedNotes: 0,
                addedEndpoints: 0,
                mergedConflictFiles: []
            )
        }

        let merged = VaultStore.mergeBackup(current: current, imported: remoteDoc)
        recordKnownDiskState(for: store.vaultURL)
        let changed = (merged.addedNotes > 0 || merged.updatedNotes > 0 || merged.addedEndpoints > 0)
        return VaultSyncMergeReport(
            mergedDocument: merged.document,
            didMergeRemoteChanges: changed,
            addedNotes: merged.addedNotes,
            updatedNotes: merged.updatedNotes,
            addedEndpoints: merged.addedEndpoints,
            mergedConflictFiles: []
        )
    }

    /// Scans the vault directory for Dropbox/OneDrive/Syncthing conflict copies (e.g. `vault (conflicted copy).nook`,
    /// `vault.sync-conflict-*.nook`), merges any decryptable ones into `current`, and archives absorbed files.
    public func scanAndMergeConflictCopies(
        store: VaultStore,
        current: VaultDocument,
        session: VaultSessionKey?
    ) throws -> VaultSyncMergeReport {
        let fm = FileManager.default
        let dir = store.vaultURL.deletingLastPathComponent()
        let primaryName = store.vaultURL.lastPathComponent.lowercased()
        let stem = store.vaultURL.deletingPathExtension().lastPathComponent.lowercased()

        guard let entries = try? fm.contentsOfDirectory(at: dir, includingPropertiesForKeys: [.isRegularFileKey], options: [.skipsHiddenFiles]) else {
            return VaultSyncMergeReport(
                mergedDocument: current,
                didMergeRemoteChanges: false,
                addedNotes: 0,
                updatedNotes: 0,
                addedEndpoints: 0,
                mergedConflictFiles: []
            )
        }

        let conflictFiles = entries.filter { url in
            let lower = url.lastPathComponent.lowercased()
            guard lower != primaryName, lower.hasSuffix(".nook") else { return false }
            return lower.contains("conflict") || lower.hasPrefix("\(stem)-") || lower.hasPrefix("\(stem) (")
        }

        var working = current
        var totalAdded = 0
        var totalUpdated = 0
        var totalEndpoints = 0
        var absorbedNames: [String] = []

        let archiveDir = dir.appendingPathComponent("merged-conflicts", isDirectory: true)
        for fileURL in conflictFiles {
            guard let bytes = try? Data(contentsOf: fileURL),
                  let remoteDoc = try? store.decryptRaw(bytes, session: session) else {
                continue
            }
            let summary = VaultStore.mergeBackup(current: working, imported: remoteDoc)
            working = summary.document
            totalAdded += summary.addedNotes
            totalUpdated += summary.updatedNotes
            totalEndpoints += summary.addedEndpoints
            absorbedNames.append(fileURL.lastPathComponent)

            try? fm.createDirectory(at: archiveDir, withIntermediateDirectories: true)
            let dest = archiveDir.appendingPathComponent(fileURL.lastPathComponent)
            try? fm.removeItem(at: dest)
            try? fm.moveItem(at: fileURL, to: dest)
        }

        if !absorbedNames.isEmpty {
            try store.save(working, session: session)
            recordKnownDiskState(for: store.vaultURL)
        }

        return VaultSyncMergeReport(
            mergedDocument: working,
            didMergeRemoteChanges: !absorbedNames.isEmpty,
            addedNotes: totalAdded,
            updatedNotes: totalUpdated,
            addedEndpoints: totalEndpoints,
            mergedConflictFiles: absorbedNames
        )
    }
}
