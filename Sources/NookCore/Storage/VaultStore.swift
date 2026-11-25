import CryptoKit
import Foundation
import Security

public enum VaultStoreError: Error, LocalizedError, Sendable {
    case requiresMasterPassphrase
    case missingVaultFile
    case invalidPassphraseHeader
    case weakBackupPassphrase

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
public final class VaultStore: Sendable {
    public let vaultURL: URL
    private let keyStore: MasterKeyStore
    private let crypto: VaultCrypto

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

    /// Verifies `vault.nook.bak` has a valid Nook envelope header and restores it over `vault.nook`,
    /// preserving any damaged primary file as `vault.nook.corrupt` for safety.
    @discardableResult
    public func restoreFromBackup() throws -> Bool {
        let fm = FileManager.default
        guard fm.fileExists(atPath: backupVaultURL.path) else { return false }
        let backupBytes = try Data(contentsOf: backupVaultURL)
        _ = try crypto.inspectHeader(in: backupBytes) // Ensure backup itself has a valid header

        if fm.fileExists(atPath: vaultURL.path) {
            let corruptURL = URL(fileURLWithPath: vaultURL.path + ".corrupt")
            try? fm.removeItem(at: corruptURL)
            try? fm.copyItem(at: vaultURL, to: corruptURL)
        }
        try backupBytes.write(to: vaultURL, options: [.atomic])
        try? fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: vaultURL.path)
        return true
    }

    /// Reads vault bytes from disk, automatically self-healing from `vault.nook.bak` if primary is truncated/corrupted.
    private func readValidatedVaultBytes() throws -> (bytes: Data, header: VaultEnvelopeHeader) {
        let primaryBytes = try Data(contentsOf: vaultURL)
        do {
            let header = try crypto.inspectHeader(in: primaryBytes)
            return (primaryBytes, header)
        } catch VaultCryptoError.invalidHeader {
            if (try? restoreFromBackup()) == true {
                let recovered = try Data(contentsOf: vaultURL)
                let header = try crypto.inspectHeader(in: recovered)
                return (recovered, header)
            }
            throw VaultCryptoError.invalidHeader
        }
    }

    /// Reads the authenticated header metadata from disk without decrypting notes.
    public func inspectCurrentHeader() throws -> VaultEnvelopeHeader? {
        guard FileManager.default.fileExists(atPath: vaultURL.path) else {
            if hasBackupVault, (try? restoreFromBackup()) == true {
                return try readValidatedVaultBytes().header
            }
            return nil
        }
        return try readValidatedVaultBytes().header
    }

    /// Inspects the existing vault header to determine whether a Master Password is required.
    public func currentProtectionMode() throws -> VaultProtectionMode {
        try inspectCurrentHeader()?.protection ?? .keychain
    }

    /// Loads or creates a device-bound Keychain-encrypted vault.
    public func loadOrInitialize() throws -> VaultDocument {
        let fileManager = FileManager.default
        if !fileManager.fileExists(atPath: vaultURL.path) {
            if hasBackupVault, (try? restoreFromBackup()) == true {
                // Recovered missing primary from rolling backup; proceed to normal load
            } else {
                let key = try keyStore.loadOrCreateKey()
                let initial = VaultDocument(
                    notes: Self.starterNotes(),
                    quickLaunchItems: Self.starterQuickLaunchItems()
                )
                try save(initial, using: key, header: VaultEnvelopeHeader(protection: .keychain))
                return initial
            }
        }

        let (ciphertext, header) = try readValidatedVaultBytes()
        guard header.protection == .keychain else {
            throw VaultStoreError.requiresMasterPassphrase
        }

        let key = try keyStore.loadOrCreateKey()
        let document: VaultDocument
        do {
            document = try crypto.decrypt(ciphertext, using: key)
        } catch VaultCryptoError.corruptedCiphertext where hasBackupVault {
            if (try? restoreFromBackup()) == true {
                let recoveredBytes = try Data(contentsOf: vaultURL)
                document = try crypto.decrypt(recoveredBytes, using: key)
            } else {
                throw VaultCryptoError.corruptedCiphertext
            }
        }
        // Transparently upgrade legacy NOOKv1 files to NOOKv2.
        if header.version < 2 {
            try save(document, using: key, header: VaultEnvelopeHeader(protection: .keychain))
        }
        return document
    }

    /// Derives the vault key from the user's Master Password (+ optional 2FA Keyfile) and decrypts `vault.nook`.
    public func unlockWithPassphrase(
        _ passphrase: String,
        keyfileData: Data? = nil
    ) throws -> (document: VaultDocument, session: VaultSessionKey) {
        if !FileManager.default.fileExists(atPath: vaultURL.path) {
            guard hasBackupVault, (try? restoreFromBackup()) == true else {
                throw VaultStoreError.missingVaultFile
            }
        }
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
        let key = try keyStore.loadOrCreateKey()
        return try crypto.decrypt(data, using: key)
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
            try session.withSymmetricKey { key in
                try save(document, using: key, header: header)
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
        let key = try keyStore.loadOrCreateKey()
        try save(document, using: key, header: VaultEnvelopeHeader(protection: .keychain))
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

        for incoming in imported.notes {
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

        let merged = VaultDocument(notes: mergedNotes, quickLaunchItems: mergedEndpoints)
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

    /// Encrypts and writes the vault atomically with a rolling `.bak` snapshot and owner-only file permissions.
    public func save(_ document: VaultDocument, session: VaultSessionKey? = nil) throws {
        if let session {
            try session.withSymmetricKey { key in
                try save(document, using: key, header: session.header)
            }
            return
        }
        if try currentProtectionMode() == .passphrase {
            throw VaultStoreError.requiresMasterPassphrase
        }
        let key = try keyStore.loadOrCreateKey()
        try save(document, using: key, header: VaultEnvelopeHeader(protection: .keychain))
    }

    private func save(
        _ document: VaultDocument,
        using key: SymmetricKey,
        header: VaultEnvelopeHeader
    ) throws {
        let fileManager = FileManager.default
        let directory = vaultURL.deletingLastPathComponent()
        if !fileManager.fileExists(atPath: directory.path) {
            try fileManager.createDirectory(
                at: directory,
                withIntermediateDirectories: true,
                attributes: [.posixPermissions: 0o700]
            )
        }

        let encrypted = try crypto.encrypt(document, using: key, header: header)

        // Maintain crash-safe rolling backup of the previous valid encrypted vault before swapping
        if fileManager.fileExists(atPath: vaultURL.path),
           let existingBytes = try? Data(contentsOf: vaultURL),
           !existingBytes.isEmpty,
           (try? crypto.inspectHeader(in: existingBytes)) != nil {
            try? existingBytes.write(to: backupVaultURL, options: [.atomic])
            try? fileManager.setAttributes([.posixPermissions: 0o600], ofItemAtPath: backupVaultURL.path)
        }

        try encrypted.write(to: vaultURL, options: [.atomic])
        try? fileManager.setAttributes([.posixPermissions: 0o600], ofItemAtPath: vaultURL.path)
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

    /// Generates a memorable high-entropy Diceware-style passphrase (e.g. `matcha-cobalt-river-harbor-48`).
    public static func generateMemorablePassphrase(
        wordCount: Int = 4,
        separator: String = "-",
        includeNumber: Bool = true
    ) -> String {
        let words = [
            "amber", "anchor", "apricot", "atlas", "aurora", "bamboo", "banyan", "basil",
            "beacon", "berry", "birch", "blossom", "breeze", "canyon", "cedar", "celadon",
            "cinder", "citrus", "clover", "cobalt", "comet", "coral", "cosmos", "cypress",
            "dahlia", "dawn", "delta", "drizzle", "dune", "echo", "ember", "emerald",
            "falcon", "fern", "fjord", "flint", "forest", "frost", "garden", "garnet",
            "glacier", "grove", "harbor", "hazel", "horizon", "indigo", "iris", "island",
            "ivory", "jade", "jasmine", "juniper", "kelp", "kestrel", "lagoon", "lantern",
            "larch", "laurel", "lavender", "lemon", "lichen", "lilac", "lotus", "lunar",
            "mango", "maple", "marigold", "matcha", "meadow", "meteor", "mist", "mochi",
            "monarch", "moss", "nectar", "nebula", "nutmeg", "oasis", "obsidian", "olive",
            "onyx", "opal", "orchid", "osprey", "otter", "papaya", "peach", "pebble",
            "peony", "petal", "pine", "plum", "polaris", "poplar", "prism", "quartz",
            "quince", "rain", "raven", "redwood", "reef", "ridge", "river", "robin",
            "saffron", "sage", "sakura", "sandal", "sapphire", "sequoia", "sierra", "silk",
            "silver", "solstice", "sorbet", "sparrow", "spruce", "starling", "summit", "sunbeam",
            "thistle", "timber", "topaz", "tulip", "valley", "velvet", "verbena", "willow"
        ]
        var rng = SystemRandomNumberGenerator()
        var picked = (0..<max(3, wordCount)).map { _ in words.randomElement(using: &rng)! }
        if includeNumber {
            picked.append(String(Int.random(in: 10...99, using: &rng)))
        }
        return picked.joined(separator: separator)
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
}
