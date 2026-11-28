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

/// Detects external changes. Timestamp merging is disabled: it cannot preserve concurrent
/// edits, deletions, or cloud-provider conflict copies. A vault that cannot be authenticated
/// is left untouched and pending edits are written to a separate encrypted file.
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
        let current = Self.sha256Hex(of: vaultURL)
        lock.lock()
        let known = lastKnownDigestHex
        lock.unlock()
        guard let current, let known else { return true }
        return current.caseInsensitiveCompare(known) != .orderedSame
    }

    public func saveWithSyncMerge(
        store: VaultStore,
        document: VaultDocument,
        session: VaultSessionKey?
    ) throws -> VaultSyncMergeReport {
        do {
            if hasExternalChange(at: store.vaultURL) {
                throw VaultStoreError.syncConflict(
                    "Vault changed, is missing, or cannot be read. Automatic sync is disabled."
                )
            }
            try store.save(document, session: session)
            recordKnownDiskState(for: store.vaultURL)
            return VaultSyncMergeReport(
                mergedDocument: document,
                didMergeRemoteChanges: false,
                addedNotes: 0,
                updatedNotes: 0,
                addedEndpoints: 0,
                mergedConflictFiles: []
            )
        } catch let error as VaultStoreError {
            guard case .syncConflict(let message) = error else { throw error }
            do {
                let copy = try store.preservePendingConflict(document, session: session)
                throw VaultStoreError.syncConflict(
                    "\(message) Unsaved edits were encrypted to '\(copy)'. Keep both vault files and resolve the conflict manually."
                )
            } catch let preserve as VaultStoreError {
                throw preserve
            } catch {
                throw VaultStoreError.syncConflict(
                    "\(message) Could not write an encrypted copy of the pending edits; keep this session open and resolve the conflict manually. (\(error.localizedDescription))"
                )
            }
        }
    }

    /// Reports a changed or inaccessible primary without modifying the current document.
    public func pullExternalUpdatesIfChanged(
        store: VaultStore,
        current: VaultDocument,
        session: VaultSessionKey?
    ) throws -> VaultSyncMergeReport {
        if hasExternalChange(at: store.vaultURL) {
            throw VaultStoreError.syncConflict(
                "Vault changed, is missing, or cannot be read. Automatic merging is disabled; keep both versions and resolve the conflict manually."
            )
        }
        try store.verifyExpectedRevision()
        return VaultSyncMergeReport(
            mergedDocument: current,
            didMergeRemoteChanges: false,
            addedNotes: 0,
            updatedNotes: 0,
            addedEndpoints: 0,
            mergedConflictFiles: []
        )
    }

    /// Reports conflict copies without decrypting, moving, replacing, or deleting them.
    public func scanAndMergeConflictCopies(
        store: VaultStore,
        current: VaultDocument,
        session: VaultSessionKey?
    ) throws -> VaultSyncMergeReport {
        let fm = FileManager.default
        let dir = store.vaultURL.deletingLastPathComponent()
        guard fm.fileExists(atPath: dir.path) else {
            throw VaultStoreError.syncConflict(
                "Vault directory is missing or inaccessible; conflict copies cannot be checked."
            )
        }
        let primaryName = store.vaultURL.lastPathComponent
        let stem = store.vaultURL.deletingPathExtension().lastPathComponent
        let entries: [URL]
        do {
            entries = try fm.contentsOfDirectory(at: dir, includingPropertiesForKeys: nil, options: [])
        } catch {
            throw VaultStoreError.syncConflict(
                "Vault directory is missing or inaccessible; conflict copies cannot be checked. (\(error.localizedDescription))"
            )
        }
        let conflictFiles = entries.filter { url in
            let name = url.lastPathComponent
            guard name.caseInsensitiveCompare(primaryName) != .orderedSame, name.lowercased().hasSuffix(".nook") else { return false }
            let lower = name.lowercased()
            return lower.contains("conflict") || lower.hasPrefix(stem.lowercased() + "-") || lower.hasPrefix(stem.lowercased() + " (")
        }.map(\.lastPathComponent)

        if !conflictFiles.isEmpty {
            throw VaultStoreError.syncConflict(
                "Cloud conflict copies were found (\(conflictFiles.joined(separator: ", "))). They have not been merged or moved; resolve them manually."
            )
        }
        return VaultSyncMergeReport(
            mergedDocument: current,
            didMergeRemoteChanges: false,
            addedNotes: 0,
            updatedNotes: 0,
            addedEndpoints: 0,
            mergedConflictFiles: []
        )
    }
}
