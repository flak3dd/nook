import CryptoKit
import Darwin
import Foundation
import Security

public enum VaultStoreError: Error, LocalizedError, Sendable {
    case requiresMasterPassphrase
    case missingVaultFile
    case invalidPassphraseHeader
    case weakBackupPassphrase
    case syncConflict(String)
    case missingMasterKey

    public var errorDescription: String? {
        switch self {
        case .requiresMasterPassphrase:
            return "Vault is encrypted with a Master Password."
        case .missingVaultFile:
            return "Encrypted vault file does not exist."
        case .invalidPassphraseHeader:
            return "Encrypted file header is missing key derivation parameters."
        case .weakBackupPassphrase:
            return "Backup password must be at least 6 characters."
        case .syncConflict(let message):
            return message
        case .missingMasterKey:
            return "The device key for this vault is missing. A new key was not created, and the vault was not replaced."
        }
    }
}

public struct VaultBackupMergeSummary: Equatable, Sendable {
    public let document: VaultDocument
    public let addedNotes: Int
    public let updatedNotes: Int
    public let addedEndpoints: Int
}

public struct ResolvedVaultEnvironment: Equatable, Sendable {
    public let matchedName: String
    public let isFolder: Bool
    public let noteCount: Int
    public let variables: [String: String]
}

/// In-memory session key material explicitly zeroized with `memset_s` when Nook locks, sleeps, or deallocates.
public final class VaultSessionKey: @unchecked Sendable {
    private let lock = NSLock()
    private var keyBytes: [UInt8]
    private var isWiped = false
    public let header: VaultEnvelopeHeader

    internal init(keyBytes: [UInt8], header: VaultEnvelopeHeader) {
        self.keyBytes = keyBytes
        self.header = header
    }

    internal init(key: SymmetricKey, header: VaultEnvelopeHeader) {
        self.keyBytes = key.withUnsafeBytes { Array($0) }
        self.header = header
    }

    internal var key: SymmetricKey {
        lock.lock()
        let copy = keyBytes
        lock.unlock()
        return SymmetricKey(data: copy)
    }

    internal func withSymmetricKey<T>(_ body: (SymmetricKey) throws -> T) throws -> T {
        lock.lock()
        guard !isWiped, keyBytes.count == 32 else {
            lock.unlock()
            throw VaultStoreError.requiresMasterPassphrase
        }
        var copy = keyBytes
        lock.unlock()
        defer { Argon2id.secureZeroBytes(&copy) }
        return try body(SymmetricKey(data: copy))
    }

    /// Immediately scrubs raw 256-bit key material from RAM using `memset_s`.
    public func wipe() {
        lock.lock()
        defer { lock.unlock() }
        if !isWiped {
            Argon2id.secureZeroBytes(&keyBytes)
            keyBytes.removeAll(keepingCapacity: false)
            isWiped = true
        }
    }

    deinit {
        wipe()
    }
}

/// Reads and writes the encrypted `VaultDocument` at `~/Library/Application Support/Nook/vault.nook`
/// (or an adjacent `NookData/vault.nook` when launched from a Universal Multi-OS USB drive).
public final class VaultStore: @unchecked Sendable {
    public let vaultURL: URL
    private let keyStore: MasterKeyStore
    private let crypto: VaultCrypto
    private let ioLock = NSLock()
    /// Set only from bytes that were decrypted, or from ciphertext this store just wrote.
    private var authenticatedDigest: String?

    public init(
        vaultURL: URL = VaultStore.defaultVaultURL(),
        keyStore: MasterKeyStore = KeychainMasterKeyStore(),
        crypto: VaultCrypto = VaultCrypto()
    ) {
        self.vaultURL = vaultURL
        self.keyStore = keyStore
        self.crypto = crypto
    }

    public static func defaultVaultURL(fileManager: FileManager = .default) -> URL {
        // 1. Explicit portable data directory override
        if let envDir = ProcessInfo.processInfo.environment["NOOK_PORTABLE_DATA_DIR"],
           !envDir.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            return URL(fileURLWithPath: (envDir as NSString).expandingTildeInPath, isDirectory: true)
                .appendingPathComponent("vault.nook")
        }

        // 2. Universal Multi-OS USB auto-detection: Nook.app sitting beside ./NookData/
        let bundleParent = Bundle.main.bundleURL.deletingLastPathComponent()
        let adjacentPortableDir = bundleParent.appendingPathComponent("NookData", isDirectory: true)
        var isDir: ObjCBool = false
        if fileManager.fileExists(atPath: adjacentPortableDir.path, isDirectory: &isDir), isDir.boolValue {
            return adjacentPortableDir.appendingPathComponent("vault.nook")
        }

        let appSupport = fileManager.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? fileManager.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support", isDirectory: true)
        return appSupport
            .appendingPathComponent("Nook", isDirectory: true)
            .appendingPathComponent("vault.nook")
    }

    /// Path to the crash-safe rolling backup written atomically before every vault save.
    public var backupVaultURL: URL {
        URL(fileURLWithPath: vaultURL.path + ".bak")
    }

    /// Whether a rolling `.bak` snapshot exists beside `vault.nook`.
    public var hasBackupVault: Bool {
        FileManager.default.fileExists(atPath: backupVaultURL.path)
    }

    /// Automatic restoration is disabled. A readable backup header does not prove it is newer
    /// or authentic, and replacing the primary can destroy the only remaining copy.
    @discardableResult
    public func restoreFromBackup() throws -> Bool {
        guard hasBackupVault else { return false }
        throw VaultStoreError.syncConflict(
            "Automatic backup restoration is disabled. Preserve the primary and backup and recover manually after authenticating the backup."
        )
    }

    /// Reads vault bytes from disk. A structurally invalid primary is copied to a new timestamped
    /// quarantine file and left in place. The backup is never written over the primary.
    private func readValidatedVaultBytes() throws -> (bytes: Data, header: VaultEnvelopeHeader) {
        guard let primaryBytes = try readOptionalBytes(at: vaultURL) else {
            throw VaultStoreError.missingVaultFile
        }
        do {
            let header = try crypto.inspectHeader(in: primaryBytes)
            return (primaryBytes, header)
        } catch VaultCryptoError.invalidHeader {
            quarantineUnreadablePrimary()
            throw VaultCryptoError.invalidHeader
        }
    }

    /// Reads the authenticated header metadata from disk without decrypting notes.
    public func inspectCurrentHeader() throws -> VaultEnvelopeHeader? {
        if try readOptionalBytes(at: vaultURL) != nil {
            return try readValidatedVaultBytes().header
        }
        if hasBackupVault || hasRetainedRevision() {
            throw VaultStoreError.syncConflict(
                "Vault is missing but a backup or retained revision exists. No automatic restore was performed."
            )
        }
        return nil
    }

    /// Inspects the existing vault header to determine whether a Master Password is required.
    public func currentProtectionMode() throws -> VaultProtectionMode {
        try inspectCurrentHeader()?.protection ?? .keychain
    }

    /// Loads or creates a device-bound Keychain-encrypted vault.
    public func loadOrInitialize() throws -> VaultDocument {
        ioLock.lock()
        defer { ioLock.unlock() }
        if try readOptionalBytes(at: vaultURL) == nil {
            if authenticatedDigest != nil || hasBackupVault || hasRetainedRevision() {
                throw VaultStoreError.syncConflict(
                    "Vault is missing after it was opened, or a backup or retained revision exists. Nothing was initialized or restored."
                )
            }
            let key = try keyStore.loadOrCreateKey()
            let initial = VaultDocument(
                notes: Self.starterNotes(),
                quickLaunchItems: Self.starterQuickLaunchItems()
            )
            try saveUnlocked(initial, using: key, header: VaultEnvelopeHeader(protection: .keychain))
            return initial
        }

        let (ciphertext, header) = try readValidatedVaultBytes()
        guard header.protection == .keychain else {
            throw VaultStoreError.requiresMasterPassphrase
        }

        guard let key = try keyStore.loadExistingKey() else {
            throw VaultStoreError.missingMasterKey
        }
        let document = try crypto.decrypt(ciphertext, using: key)
        authenticatedDigest = VaultSyncGuard.sha256Hex(of: ciphertext)
        if header.version < 2 {
            try saveUnlocked(document, using: key, header: VaultEnvelopeHeader(protection: .keychain))
        }
        return document
    }

    /// Derives the vault key from the user's Master Password (+ optional 2FA Keyfile) and decrypts `vault.nook`.
    public func unlockWithPassphrase(
        _ passphrase: String,
        keyfileData: Data? = nil
    ) throws -> (document: VaultDocument, session: VaultSessionKey) {
        ioLock.lock()
        defer { ioLock.unlock() }
        let (ciphertext, header) = try readValidatedVaultBytes()
        guard header.protection == .passphrase, header.salt != nil else {
            throw VaultStoreError.invalidPassphraseHeader
        }
        var derivedBytes = try crypto.deriveKeyBytes(for: header, passphrase: passphrase, keyfileData: keyfileData)
        let session = VaultSessionKey(keyBytes: derivedBytes, header: header)
        Argon2id.secureZeroBytes(&derivedBytes)
        do {
            let document = try session.withSymmetricKey { key in
                try crypto.decrypt(ciphertext, using: key)
            }
            authenticatedDigest = VaultSyncGuard.sha256Hex(of: ciphertext)
            return (document, session)
        } catch {
            session.wipe()
            throw error
        }
    }

    /// Decrypts raw encrypted bytes (e.g. a remote synced `vault.nook` or conflict copy) using the active session key.
    public func decryptRaw(_ data: Data, session: VaultSessionKey?) throws -> VaultDocument {
        if let session {
            return try session.withSymmetricKey { key in
                try crypto.decrypt(data, using: key)
            }
        }
        guard let key = try keyStore.loadExistingKey() else {
            throw VaultStoreError.missingMasterKey
        }
        return try crypto.decrypt(data, using: key)
    }

    /// Re-authenticates the current on-disk vault using the active session (or Keychain key) and updates the expected digest.
    /// Call only after the user explicitly chooses to reload the disk version (e.g. after preserving local conflict edits).
    public func reloadAuthenticated(session: VaultSessionKey?) throws -> (document: VaultDocument, header: VaultEnvelopeHeader) {
        ioLock.lock()
        defer { ioLock.unlock() }
        let (ciphertext, header) = try readValidatedVaultBytes()
        let document: VaultDocument
        if let session {
            guard header.protection == .passphrase else {
                throw VaultStoreError.syncConflict("Vault protection mode changed on disk; unlock again to open it.")
            }
            document = try session.withSymmetricKey { key in
                try crypto.decrypt(ciphertext, using: key)
            }
        } else {
            guard header.protection == .keychain else {
                throw VaultStoreError.requiresMasterPassphrase
            }
            guard let key = try keyStore.loadExistingKey() else {
                throw VaultStoreError.missingMasterKey
            }
            document = try crypto.decrypt(ciphertext, using: key)
        }
        authenticatedDigest = VaultSyncGuard.sha256Hex(of: ciphertext)
        return (document, header)
    }

    /// Re-encrypts the vault solely under a Master Password (+ optional Keyfile 2FA) using Argon2id (NOOKv3) or PBKDF2 (NOOKv2).
    public func enablePassphraseProtection(
        _ passphrase: String,
        document: VaultDocument,
        kdf: VaultKDFAlgorithm = .argon2id,
        keyfileData: Data? = nil,
        argon2MemoryKiB: Int = VaultCrypto.defaultArgon2MemoryKiB,
        argon2TimeCost: Int = VaultCrypto.defaultArgon2TimeCost,
        pbkdf2Iterations: Int = VaultCrypto.defaultPBKDF2Iterations
    ) throws -> VaultSessionKey {
        let salt = try crypto.generateRandomSalt()
        let hasKeyfile = (keyfileData?.isEmpty == false)
        let header: VaultEnvelopeHeader
        var derivedBytes: [UInt8]

        switch kdf {
        case .argon2id:
            derivedBytes = try crypto.deriveArgon2idKeyBytes(
                from: passphrase,
                salt: salt,
                memoryKiB: argon2MemoryKiB,
                timeCost: argon2TimeCost,
                parallelism: VaultCrypto.defaultArgon2Parallelism,
                keyfileData: keyfileData
            )
            header = VaultEnvelopeHeader(
                version: 3,
                protection: .passphrase,
                kdf: .argon2id,
                salt: salt,
                memoryKiB: argon2MemoryKiB,
                timeCost: argon2TimeCost,
                parallelism: VaultCrypto.defaultArgon2Parallelism,
                requiresKeyfile: hasKeyfile ? true : nil
            )
        case .pbkdf2:
            derivedBytes = try crypto.deriveKeyBytes(from: passphrase, salt: salt, iterations: pbkdf2Iterations, keyfileData: keyfileData)
            header = VaultEnvelopeHeader(
                version: hasKeyfile ? 3 : 2,
                protection: .passphrase,
                kdf: .pbkdf2,
                salt: salt,
                iterations: pbkdf2Iterations,
                requiresKeyfile: hasKeyfile ? true : nil
            )
        }

        let session = VaultSessionKey(keyBytes: derivedBytes, header: header)
        Argon2id.secureZeroBytes(&derivedBytes)
        do {
            ioLock.lock()
            defer { ioLock.unlock() }
            try session.withSymmetricKey { key in
                try saveUnlocked(document, using: key, header: header)
            }
            try keyStore.deleteKey()
            return session
        } catch {
            session.wipe()
            throw error
        }
    }

    /// Re-encrypts the vault under a freshly generated macOS Keychain key (`WhenUnlockedThisDeviceOnly`).
    public func disablePassphraseProtection(document: VaultDocument) throws {
        ioLock.lock()
        defer { ioLock.unlock() }
        let key = try keyStore.loadOrCreateKey()
        try saveUnlocked(document, using: key, header: VaultEnvelopeHeader(protection: .keychain))
    }

    /// Exports a portable, standalone encrypted `.nookbackup` payload (supports NOOKv3 Argon2id & NOOKv2 PBKDF2 + optional keyfile).
    public func exportEncryptedBackup(
        document: VaultDocument,
        passphrase: String,
        iterations: Int = VaultCrypto.defaultPBKDF2Iterations,
        kdf: VaultKDFAlgorithm = .pbkdf2,
        keyfileData: Data? = nil,
        argon2MemoryKiB: Int = VaultCrypto.defaultArgon2MemoryKiB,
        argon2TimeCost: Int = VaultCrypto.defaultArgon2TimeCost
    ) throws -> Data {
        guard passphrase.trimmingCharacters(in: .whitespacesAndNewlines).count >= 6 else {
            throw VaultStoreError.weakBackupPassphrase
        }
        let salt = try crypto.generateRandomSalt()
        let hasKeyfile = (keyfileData?.isEmpty == false)

        if kdf == .argon2id {
            let key = try crypto.deriveArgon2idKey(
                from: passphrase,
                salt: salt,
                memoryKiB: argon2MemoryKiB,
                timeCost: argon2TimeCost,
                parallelism: VaultCrypto.defaultArgon2Parallelism,
                keyfileData: keyfileData
            )
            let header = VaultEnvelopeHeader(
                version: 3,
                protection: .passphrase,
                kdf: .argon2id,
                salt: salt,
                memoryKiB: argon2MemoryKiB,
                timeCost: argon2TimeCost,
                parallelism: VaultCrypto.defaultArgon2Parallelism,
                requiresKeyfile: hasKeyfile ? true : nil
            )
            return try crypto.encrypt(document, using: key, header: header)
        } else {
            let key = try crypto.deriveKey(from: passphrase, salt: salt, iterations: iterations, keyfileData: keyfileData)
            let header = VaultEnvelopeHeader(
                version: hasKeyfile ? 3 : 2,
                protection: .passphrase,
                kdf: .pbkdf2,
                salt: salt,
                iterations: iterations,
                requiresKeyfile: hasKeyfile ? true : nil
            )
            return try crypto.encrypt(document, using: key, header: header)
        }
    }

    /// Decrypts a portable `.nookbackup` or `.nook` payload (NOOKv2 PBKDF2 or NOOKv3 Argon2id + optional keyfile).
    public func importEncryptedBackup(from data: Data, passphrase: String, keyfileData: Data? = nil) throws -> VaultDocument {
        let header = try crypto.inspectHeader(in: data)
        guard header.protection == .passphrase, header.salt != nil else {
            throw VaultStoreError.invalidPassphraseHeader
        }
        let key = try crypto.deriveKey(for: header, passphrase: passphrase, keyfileData: keyfileData)
        return try crypto.decrypt(data, using: key)
    }

    /// Performs a real non-destructive restore test in memory without touching the active vault on disk.
    public func verifyEncryptedBackup(
        from data: Data,
        passphrase: String,
        keyfileData: Data? = nil,
        now: Date = Date()
    ) throws -> BackupVerificationResult {
        let header = try crypto.inspectHeader(in: data)
        guard header.protection == .passphrase, header.salt != nil else {
            throw VaultStoreError.invalidPassphraseHeader
        }
        let key = try crypto.deriveKey(for: header, passphrase: passphrase, keyfileData: keyfileData)
        let document = try crypto.decrypt(data, using: key)
        let activeNotes = document.notes.filter { !$0.isTrashed }
        let trashedNotes = document.notes.filter(\.isTrashed)
        let secretCount = activeNotes.reduce(0) { $0 + $1.secrets.count }
        let kdfName = header.effectiveKDF == .argon2id ? "NOOKv3 Argon2id" : "NOOKv2 PBKDF2"
        return BackupVerificationResult(
            noteCount: document.notes.count,
            activeNoteCount: activeNotes.count,
            trashedNoteCount: trashedNotes.count,
            secretCount: secretCount,
            quickLaunchCount: document.quickLaunchItems.count,
            kdfName: kdfName,
            verifiedAt: now
        )
    }

    /// Collects non-secret metadata about the vault file on disk and any sibling conflict copies for recovery UI.
    public func inspectDiskConflictSummary() -> VaultDiskConflictSummary {
        let fm = FileManager.default
        let exists = fm.fileExists(atPath: vaultURL.path)
        var fileSize: Int64?
        var modifiedAt: Date?
        var headerDescription: String?
        var readError: String?

        if exists {
            if let attrs = try? fm.attributesOfItem(atPath: vaultURL.path) {
                fileSize = (attrs[.size] as? NSNumber)?.int64Value
                modifiedAt = attrs[.modificationDate] as? Date
            }
            do {
                let bytes = try Data(contentsOf: vaultURL)
                let header = try crypto.inspectHeader(in: bytes)
                let modeLabel = header.protection == .passphrase
                    ? (header.effectiveKDF == .argon2id ? "Master Password (NOOKv3 Argon2id)" : "Master Password (NOOKv2 PBKDF2)")
                    : "Device Keychain (NOOKv\(header.version))"
                headerDescription = header.requiresKeyfile == true ? "\(modeLabel) + Keyfile" : modeLabel
            } catch {
                readError = error.localizedDescription
            }
        } else {
            readError = "Primary vault file is missing or currently inaccessible."
        }

        let dir = vaultURL.deletingLastPathComponent()
        let stem = vaultURL.deletingPathExtension().lastPathComponent.lowercased()
        let primaryName = vaultURL.lastPathComponent
        let copies = ((try? fm.contentsOfDirectory(at: dir, includingPropertiesForKeys: nil, options: [])) ?? [])
            .filter { url in
                let name = url.lastPathComponent
                guard name.caseInsensitiveCompare(primaryName) != .orderedSame,
                      name.lowercased().hasSuffix(".nook") else { return false }
                let lower = name.lowercased()
                return lower.contains("conflict") || lower.hasPrefix(stem + "-") || lower.hasPrefix(stem + " (")
            }
            .map(\.path)
            .sorted()

        return VaultDiskConflictSummary(
            vaultPath: vaultURL.path,
            fileExists: exists,
            fileSizeBytes: fileSize,
            modifiedAt: modifiedAt,
            headerDescription: headerDescription,
            readError: readError,
            conflictCopyPaths: copies
        )
    }

    /// Creates a filtered "Travel Vault" document containing only selected folders (plus optional unfiled notes / endpoints).
    public static func createTravelDocument(
        from source: VaultDocument,
        selectedFolders: Set<String>,
        includeUnfiled: Bool = false,
        includeQuickLaunch: Bool = false
    ) -> VaultDocument {
        let normalizedSelection = Set(selectedFolders.map { $0.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() })
        let filteredNotes = source.notes.filter { note in
            guard !note.isTrashed else { return false }
            if let folder = note.normalizedFolder {
                return normalizedSelection.contains(folder.lowercased())
            }
            return includeUnfiled
        }
        return VaultDocument(
            notes: filteredNotes,
            quickLaunchItems: includeQuickLaunch ? source.quickLaunchItems : []
        )
    }

    /// Exports an Argon2id-encrypted filtered Travel Vault containing only selected folders.
    public func exportTravelVault(
        from source: VaultDocument,
        selectedFolders: Set<String>,
        passphrase: String,
        includeUnfiled: Bool = false,
        includeQuickLaunch: Bool = false,
        keyfileData: Data? = nil,
        argon2MemoryKiB: Int = VaultCrypto.defaultArgon2MemoryKiB,
        argon2TimeCost: Int = VaultCrypto.defaultArgon2TimeCost
    ) throws -> Data {
        let travelDoc = Self.createTravelDocument(
            from: source,
            selectedFolders: selectedFolders,
            includeUnfiled: includeUnfiled,
            includeQuickLaunch: includeQuickLaunch
        )
        return try exportEncryptedBackup(
            document: travelDoc,
            passphrase: passphrase,
            kdf: .argon2id,
            keyfileData: keyfileData,
            argon2MemoryKiB: argon2MemoryKiB,
            argon2TimeCost: argon2TimeCost
        )
    }

    /// Non-destructively merges an imported backup into the current vault document.
    public static func mergeBackup(
        current: VaultDocument,
        imported: VaultDocument
    ) -> VaultBackupMergeSummary {
        var mergedNotes = current.notes
        var addedNotes = 0
        var updatedNotes = 0

        let purgedIDs = Set(current.purgedNoteIDs).union(imported.purgedNoteIDs)
        for incoming in imported.notes where !purgedIDs.contains(incoming.id) {
            if let existingIdx = mergedNotes.firstIndex(where: { $0.id == incoming.id }) {
                if incoming.updatedAt > mergedNotes[existingIdx].updatedAt {
                    mergedNotes[existingIdx] = incoming
                    updatedNotes += 1
                }
            } else {
                mergedNotes.append(incoming)
                addedNotes += 1
            }
        }
        if !purgedIDs.isEmpty {
            let before = mergedNotes.count
            mergedNotes.removeAll { purgedIDs.contains($0.id) }
            let removed = before - mergedNotes.count
            if removed > 0, updatedNotes >= removed {
                updatedNotes -= removed
            }
        }

        var mergedEndpoints = current.quickLaunchItems
        var addedEndpoints = 0
        for endpoint in imported.quickLaunchItems {
            let duplicate = mergedEndpoints.contains {
                $0.id == endpoint.id ||
                ($0.address.caseInsensitiveCompare(endpoint.address) == .orderedSame &&
                 $0.title.caseInsensitiveCompare(endpoint.title) == .orderedSame)
            }
            if !duplicate {
                mergedEndpoints.append(endpoint)
                addedEndpoints += 1
            }
        }

        let merged = VaultDocument(
            notes: mergedNotes,
            quickLaunchItems: mergedEndpoints,
            purgedNoteIDs: purgedIDs.sorted { $0.uuidString < $1.uuidString }
        )
        return VaultBackupMergeSummary(
            document: merged,
            addedNotes: addedNotes,
            updatedNotes: updatedNotes,
            addedEndpoints: addedEndpoints
        )
    }

    /// Resolves a folder name or note title into in-memory environment variables for zero-disk `nook env` execution.
    public static func resolveEnvironment(
        for target: String,
        in document: VaultDocument,
        now: Date = Date()
    ) -> ResolvedVaultEnvironment? {
        let trimmed = target.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }

        // 1. Match folder name first (case-insensitive), merging oldest -> newest so newer edits win.
        let activeNotes = document.notes.filter { !$0.isTrashed }
        let folderMatches = activeNotes
            .filter { ($0.normalizedFolder ?? "").caseInsensitiveCompare(trimmed) == .orderedSame }
            .sorted { $0.updatedAt < $1.updatedAt }

        if !folderMatches.isEmpty {
            let canonicalFolder = folderMatches.last?.normalizedFolder ?? trimmed
            let vars = collectEnvironmentVariables(from: folderMatches, now: now)
            return ResolvedVaultEnvironment(
                matchedName: canonicalFolder,
                isFolder: true,
                noteCount: folderMatches.count,
                variables: vars
            )
        }

        // 2. Fallback: match note title (exact case-insensitive first, then substring).
        let exactNoteMatches = activeNotes
            .filter { $0.title.trimmingCharacters(in: .whitespacesAndNewlines).caseInsensitiveCompare(trimmed) == .orderedSame }
            .sorted { $0.updatedAt < $1.updatedAt }

        if let best = exactNoteMatches.last {
            return ResolvedVaultEnvironment(
                matchedName: best.title,
                isFolder: false,
                noteCount: 1,
                variables: collectEnvironmentVariables(from: [best], now: now)
            )
        }

        return nil
    }

    private static func collectEnvironmentVariables(
        from notes: [NoteItem],
        now: Date
    ) -> [String: String] {
        var env: [String: String] = [:]
        for note in notes {
            for pair in note.envPairs(includeEmpty: false) {
                env[pair.key] = pair.value
            }
            for entry in note.secrets {
                if let snapshot = TOTPGenerator.snapshot(for: entry, at: now) {
                    let rawKey = entry.label.trimmingCharacters(in: .whitespacesAndNewlines)
                    let normalized = rawKey.isEmpty
                        ? "NOOK_TOTP"
                        : rawKey.uppercased().replacingOccurrences(of: " ", with: "_")
                    env["\(normalized)_CODE"] = snapshot.code
                }
            }
        }
        return env
    }

    /// Encrypts and writes the vault only when the on-disk bytes still match the revision
    /// this store authenticated. An existing `.bak` is never overwritten.
    public func save(_ document: VaultDocument, session: VaultSessionKey? = nil) throws {
        ioLock.lock()
        defer { ioLock.unlock() }
        if let session {
            try session.withSymmetricKey { key in
                let current = try requireExpectedRevision()
                try authenticateCurrentForSave(current, key: key)
                try saveUnlocked(document, using: key, header: session.header)
            }
            return
        }
        let current = try requireExpectedRevision()
        if let current, (try? crypto.inspectHeader(in: current))?.protection == .passphrase {
            throw VaultStoreError.requiresMasterPassphrase
        }
        let key: SymmetricKey
        if current == nil {
            key = try keyStore.loadOrCreateKey()
        } else if let existing = try keyStore.loadExistingKey() {
            key = existing
        } else {
            throw VaultStoreError.missingMasterKey
        }
        try authenticateCurrentForSave(current, key: key)
        try saveUnlocked(document, using: key, header: VaultEnvelopeHeader(protection: .keychain))
    }

    /// Keeps an encrypted copy of unsaved edits beside the vault without touching the primary.
    public func preservePendingConflict(_ document: VaultDocument, session: VaultSessionKey?) throws -> String {
        ioLock.lock()
        defer { ioLock.unlock() }
        guard authenticatedDigest != nil else {
            throw VaultStoreError.syncConflict("No authenticated vault revision is available for an encrypted copy of the pending edits.")
        }
        let encrypted: Data
        if let session {
            encrypted = try session.withSymmetricKey { key in
                try crypto.encrypt(document, using: key, header: session.header)
            }
        } else if let key = try keyStore.loadExistingKey() {
            encrypted = try crypto.encrypt(document, using: key, header: VaultEnvelopeHeader(protection: .keychain))
        } else {
            throw VaultStoreError.missingMasterKey
        }
        let id = UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased()
        let copyURL = vaultURL.deletingLastPathComponent()
            .appendingPathComponent(vaultURL.deletingPathExtension().lastPathComponent + ".conflict-local-" + id + ".nook")
        try writeNewFile(encrypted, to: copyURL)
        return copyURL.path
    }

    func verifyExpectedRevision() throws {
        ioLock.lock()
        defer { ioLock.unlock() }
        _ = try requireExpectedRevision()
    }

    /// Generates a strong random secret string using the system CSPRNG.
    public static func generateRandomSecret(length: Int = 24, includeSymbols: Bool = true) -> String {
        let upper = Array("ABCDEFGHJKLMNPQRSTUVWXYZ")
        let lower = Array("abcdefghijkmnopqrstuvwxyz")
        let digits = Array("23456789")
        let symbols = Array("!@#$%^&*-_=+")
        let alphabet = includeSymbols ? (upper + lower + digits + symbols) : (upper + lower + digits)

        var rng = SystemRandomNumberGenerator()
        var chars: [Character] = []
        chars.reserveCapacity(length)

        // Guarantee character class diversity when length permits.
        if length >= 4 {
            chars.append(upper.randomElement(using: &rng)!)
            chars.append(lower.randomElement(using: &rng)!)
            chars.append(digits.randomElement(using: &rng)!)
            chars.append((includeSymbols ? symbols : digits).randomElement(using: &rng)!)
        }
        while chars.count < length {
            chars.append(alphabet.randomElement(using: &rng)!)
        }
        chars.shuffle(using: &rng)
        return String(chars)
    }

    /// Generates a memorable passphrase from the EFF large wordlist (7,776 words).
    /// The default of 6 words is about 77 bits. Fewer than 6 words is not offered.
    public static func generateMemorablePassphrase(
        wordCount: Int = 6,
        separator: String = "-",
        includeNumber: Bool = false
    ) -> String {
        PassphraseGenerator.memorable(wordCount: wordCount, separator: separator, includeNumber: includeNumber)
    }

    /// Friendly starter cards shown on very first launch.
    public static func starterNotes(now: Date = Date()) -> [NoteItem] {
        [
            NoteItem(
                title: "Welcome to Nook",
                category: .note,
                body: "Press your global hotkey anytime to bring Nook to the front of all apps. Click any secret row below to copy it, or click the eye icon to reveal and edit.",
                secrets: [
                    SecretEntry(label: "Tip", value: "Try ⌥ Space to toggle Nook", isMaskedByDefault: false),
                    SecretEntry(label: "Sample Secret", value: "nook-pastel-vault-demo", isMaskedByDefault: true)
                ],
                isPinned: true,
                createdAt: now,
                updatedAt: now
            ),
            NoteItem(
                title: "Production API Keys",
                category: .apiKey,
                body: "Example API credentials note. Replace with your own tokens or delete anytime.",
                secrets: [
                    SecretEntry(label: "Endpoint", value: "https://api.example.com/v1", isMaskedByDefault: false),
                    SecretEntry(label: "API Key", value: "sk_live_demo_9941pastel7720", isMaskedByDefault: true)
                ],
                isPinned: false,
                createdAt: now.addingTimeInterval(-60),
                updatedAt: now.addingTimeInterval(-60)
            ),
            NoteItem(
                title: "Personal Login & Recovery",
                category: .login,
                body: "Store logins, PINs, Wi-Fi passphrases, and backup recovery codes in one encrypted pastel vault.",
                secrets: [
                    SecretEntry(label: "Username", value: "you@example.com", isMaskedByDefault: false),
                    SecretEntry(label: "Password", value: "Mochi-Pastel-2026!", isMaskedByDefault: true),
                    SecretEntry(label: "Backup Code", value: "4910-8832-7104", isMaskedByDefault: true)
                ],
                isPinned: false,
                createdAt: now.addingTimeInterval(-120),
                updatedAt: now.addingTimeInterval(-120)
            )
        ]
    }

    /// Customizable starter endpoint buttons shown along the bottom Quick Launch dock.
    public static func starterQuickLaunchItems() -> [QuickLaunchItem] {
        [
            QuickLaunchItem(title: "Local Dev", address: "localhost:3000", kind: .web),
            QuickLaunchItem(title: "Router / NAS", address: "192.168.1.1", kind: .server)
        ]
    }

    private func readOptionalBytes(at url: URL) throws -> Data? {
        let path = url.path
        guard FileManager.default.fileExists(atPath: path) else { return nil }
        do {
            return try Data(contentsOf: url)
        } catch {
            throw VaultStoreError.syncConflict(
                "Vault file cannot be read: '\(path)'. Nothing was replaced. (\(error.localizedDescription))"
            )
        }
    }

    private func hasRetainedRevision() -> Bool {
        let fm = FileManager.default
        let dir = vaultURL.deletingLastPathComponent()
        guard let names = try? fm.contentsOfDirectory(atPath: dir.path) else { return false }
        let name = vaultURL.lastPathComponent
        let stem = vaultURL.deletingPathExtension().lastPathComponent
        return names.contains { file in
            file.hasPrefix(name + ".revision-") ||
                file.hasPrefix(name + ".pending-") ||
                file.hasPrefix(name + ".corrupt") ||
                file == name + ".restore.tmp" ||
                (file.hasPrefix(stem + ".conflict-") && file.hasSuffix(".nook"))
        }
    }

    /// Copies structurally invalid primary bytes to a new timestamped file. Never replaces
    /// the primary and never overwrites an earlier quarantine of the same bytes.
    private func quarantineUnreadablePrimary() {
        guard let bytes = try? Data(contentsOf: vaultURL), !bytes.isEmpty else { return }
        let digest = VaultSyncGuard.sha256Hex(of: bytes)
        let fm = FileManager.default
        let dir = vaultURL.deletingLastPathComponent()
        let prefix = vaultURL.lastPathComponent + ".corrupt-"
        if let names = try? fm.contentsOfDirectory(atPath: dir.path) {
            for name in names where name.hasPrefix(prefix) {
                let existingURL = dir.appendingPathComponent(name)
                if let existing = try? Data(contentsOf: existingURL),
                   VaultSyncGuard.sha256Hex(of: existing) == digest {
                    return
                }
            }
        }
        let stamp = ISO8601DateFormatter().string(from: Date()).replacingOccurrences(of: ":", with: "")
        let dest = URL(fileURLWithPath: vaultURL.path + ".corrupt-" + stamp)
        try? bytes.write(to: dest, options: [.atomic])
        try? fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: dest.path)
    }

    private func requireExpectedRevision(ignoreOwnNewRevision: Bool = false) throws -> Data? {
        let current = try readOptionalBytes(at: vaultURL)
        if authenticatedDigest == nil {
            if current == nil && !hasBackupVault && (ignoreOwnNewRevision || !hasRetainedRevision()) {
                return nil
            }
            throw VaultStoreError.syncConflict(
                "Vault revision is not authenticated, or a backup exists. Nothing was replaced."
            )
        }
        guard let current, VaultSyncGuard.sha256Hex(of: current) == authenticatedDigest else {
            throw VaultStoreError.syncConflict(
                "Vault changed or is missing since it was authenticated. Nothing was replaced."
            )
        }
        return current
    }

    private func authenticateCurrentForSave(_ current: Data?, key: SymmetricKey) throws {
        guard let current else { return }
        do {
            _ = try crypto.decrypt(current, using: key)
        } catch {
            throw VaultStoreError.syncConflict(
                "The current vault cannot be authenticated with this session. Nothing was replaced."
            )
        }
    }

    /// Caller must hold `ioLock`.
    private func saveUnlocked(
        _ document: VaultDocument,
        using key: SymmetricKey,
        header: VaultEnvelopeHeader
    ) throws {
        let fm = FileManager.default
        let directory = vaultURL.deletingLastPathComponent()
        if !fm.fileExists(atPath: directory.path) {
            try fm.createDirectory(at: directory, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        }
        let lockHandle = try acquireWriteLock()
        defer {
            flock(lockHandle.fileDescriptor, LOCK_UN)
            try? lockHandle.close()
        }

        let expected = try requireExpectedRevision()
        let encrypted = try crypto.encrypt(document, using: key, header: header)
        let id = UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased()
        let pendingURL = URL(fileURLWithPath: vaultURL.path + ".pending-" + id + ".tmp")
        let revisionNewURL = URL(fileURLWithPath: vaultURL.path + ".revision-new-" + id)
        try writeNewFile(encrypted, to: pendingURL)
        try writeNewFile(encrypted, to: revisionNewURL)
        _ = try requireExpectedRevision(ignoreOwnNewRevision: expected == nil)

        if expected == nil {
            do {
                try fm.moveItem(at: pendingURL, to: vaultURL)
            } catch {
                throw VaultStoreError.syncConflict(
                    "Vault creation conflicted; pending ciphertext remains at '\(pendingURL.path)'. (\(error.localizedDescription))"
                )
            }
            try? fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: vaultURL.path)
            authenticatedDigest = VaultSyncGuard.sha256Hex(of: encrypted)
            return
        }

        let displacedName = vaultURL.lastPathComponent + ".revision-" + id
        do {
            _ = try fm.replaceItemAt(vaultURL, withItemAt: pendingURL, backupItemName: displacedName, options: [.withoutDeletingBackupItem])
        } catch {
            throw VaultStoreError.syncConflict(
                "Vault replacement failed. Preserve the primary and pending ciphertext '\(pendingURL.path)'. (\(error.localizedDescription))"
            )
        }
        let displacedURL = directory.appendingPathComponent(displacedName)
        let actualDisplaced = try readOptionalBytes(at: displacedURL)
        if actualDisplaced == nil || VaultSyncGuard.sha256Hex(of: actualDisplaced!) != VaultSyncGuard.sha256Hex(of: expected!) {
            throw VaultStoreError.syncConflict(
                "Vault changed during replacement. Preserve '\(displacedURL.path)' and '\(vaultURL.path)' and resolve them manually."
            )
        }
        try? fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: vaultURL.path)
        authenticatedDigest = VaultSyncGuard.sha256Hex(of: encrypted)
        if !fm.fileExists(atPath: backupVaultURL.path) {
            try? fm.moveItem(at: displacedURL, to: backupVaultURL)
            try? fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: backupVaultURL.path)
        }
    }

    private func acquireWriteLock() throws -> FileHandle {
        let url = URL(fileURLWithPath: vaultURL.path + ".write-lock")
        let fm = FileManager.default
        if !fm.fileExists(atPath: url.path) {
            fm.createFile(atPath: url.path, contents: nil, attributes: [.posixPermissions: 0o600])
        }
        let handle = try FileHandle(forUpdating: url)
        if flock(handle.fileDescriptor, LOCK_EX | LOCK_NB) != 0 {
            try? handle.close()
            throw VaultStoreError.syncConflict("Could not acquire the vault write lock. No vault was replaced.")
        }
        return handle
    }

    private func writeNewFile(_ bytes: Data, to url: URL) throws {
        let fm = FileManager.default
        if fm.fileExists(atPath: url.path) {
            throw VaultStoreError.syncConflict("Refusing to overwrite '\(url.path)'.")
        }
        try bytes.write(to: url, options: [.atomic])
        try? fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
    }
}
