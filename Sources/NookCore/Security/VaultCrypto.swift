import CommonCrypto
import Compression
import CryptoKit
import Foundation
import Security

/// Defines how the vault's 256-bit AES encryption key is protected on disk.
public enum VaultProtectionMode: String, Codable, Equatable, Sendable {
    /// Device-bound random 256-bit key stored in macOS Keychain (`WhenUnlockedThisDeviceOnly`).
    case keychain
    /// 256-bit key derived solely from the user's Master Password (zero key stored on Mac).
    case passphrase
}

/// Key derivation algorithm used for Master Password protection.
public enum VaultKDFAlgorithm: String, Codable, Equatable, Sendable {
    /// Legacy NOOKv2 PBKDF2-HMAC-SHA256.
    case pbkdf2
    /// Memory-hard NOOKv3 RFC 9106 Argon2id.
    case argon2id
}

/// Authenticated metadata stored at the front of `NOOKv2` and `NOOKv3` vault files.
public struct VaultEnvelopeHeader: Codable, Equatable, Sendable {
    public let version: Int
    public let protection: VaultProtectionMode
    public let kdf: VaultKDFAlgorithm?
    public let salt: Data?
    public let iterations: Int?
    public let memoryKiB: Int?
    public let timeCost: Int?
    public let parallelism: Int?
    public let requiresKeyfile: Bool?
    /// Optional pre-encryption payload compression (`"deflate"` = raw RFC 1951 DEFLATE; `nil` = uncompressed JSON).
    public let compression: String?
    /// True when the header named a KDF this build does not implement. Never treated as PBKDF2.
    public let hasUnsupportedKDF: Bool

    public init(
        version: Int = 2,
        protection: VaultProtectionMode,
        kdf: VaultKDFAlgorithm? = nil,
        salt: Data? = nil,
        iterations: Int? = nil,
        memoryKiB: Int? = nil,
        timeCost: Int? = nil,
        parallelism: Int? = nil,
        requiresKeyfile: Bool? = nil,
        compression: String? = nil,
        hasUnsupportedKDF: Bool = false
    ) {
        self.version = version
        self.protection = protection
        self.kdf = kdf
        self.salt = salt
        self.iterations = iterations
        self.memoryKiB = memoryKiB
        self.timeCost = timeCost
        self.parallelism = parallelism
        self.requiresKeyfile = requiresKeyfile
        self.compression = compression
        self.hasUnsupportedKDF = hasUnsupportedKDF
    }

    public func withCompression(_ algorithm: String?) -> VaultEnvelopeHeader {
        VaultEnvelopeHeader(
            version: version,
            protection: protection,
            kdf: kdf,
            salt: salt,
            iterations: iterations,
            memoryKiB: memoryKiB,
            timeCost: timeCost,
            parallelism: parallelism,
            requiresKeyfile: requiresKeyfile,
            compression: algorithm,
            hasUnsupportedKDF: hasUnsupportedKDF
        )
    }

    private enum CodingKeys: String, CodingKey {
        case version, protection, kdf, salt, iterations, memoryKiB, timeCost, parallelism, requiresKeyfile, compression
    }

    public init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        version = try container.decodeIfPresent(Int.self, forKey: .version) ?? 2
        protection = try container.decode(VaultProtectionMode.self, forKey: .protection)
        salt = try container.decodeIfPresent(Data.self, forKey: .salt)
        iterations = try container.decodeIfPresent(Int.self, forKey: .iterations)
        memoryKiB = try container.decodeIfPresent(Int.self, forKey: .memoryKiB)
        timeCost = try container.decodeIfPresent(Int.self, forKey: .timeCost)
        parallelism = try container.decodeIfPresent(Int.self, forKey: .parallelism)
        requiresKeyfile = try container.decodeIfPresent(Bool.self, forKey: .requiresKeyfile)
        compression = try container.decodeIfPresent(String.self, forKey: .compression)
        if container.contains(.kdf) {
            if let known = try? container.decode(VaultKDFAlgorithm.self, forKey: .kdf) {
                kdf = known
                hasUnsupportedKDF = false
            } else {
                struct DiscardKDF: Decodable {
                    init(from decoder: Decoder) throws {
                        let single = try decoder.singleValueContainer()
                        if (try? single.decode(String.self)) != nil { return }
                        if (try? single.decode(Int.self)) != nil { return }
                        if (try? single.decode(Double.self)) != nil { return }
                        if (try? single.decode(Bool.self)) != nil { return }
                        throw DecodingError.dataCorruptedError(in: single, debugDescription: "unrepresentable header field")
                    }
                }
                _ = try container.decode(DiscardKDF.self, forKey: .kdf)
                kdf = nil
                hasUnsupportedKDF = true
            }
        } else {
            kdf = nil
            hasUnsupportedKDF = false
        }
    }

    public func encode(to encoder: Encoder) throws {
        var container = encoder.container(keyedBy: CodingKeys.self)
        try container.encode(version, forKey: .version)
        try container.encode(protection, forKey: .protection)
        try container.encodeIfPresent(kdf, forKey: .kdf)
        try container.encodeIfPresent(salt, forKey: .salt)
        try container.encodeIfPresent(iterations, forKey: .iterations)
        try container.encodeIfPresent(memoryKiB, forKey: .memoryKiB)
        try container.encodeIfPresent(timeCost, forKey: .timeCost)
        try container.encodeIfPresent(parallelism, forKey: .parallelism)
        try container.encodeIfPresent(requiresKeyfile, forKey: .requiresKeyfile)
        try container.encodeIfPresent(compression, forKey: .compression)
    }

    public var effectiveKDF: VaultKDFAlgorithm {
        kdf ?? (version >= 3 ? .argon2id : .pbkdf2)
    }

    public var isKeyfileRequired: Bool {
        requiresKeyfile == true
    }

    public var isCompressed: Bool {
        compression?.lowercased() == "deflate"
    }
}

public enum VaultCryptoError: Error, LocalizedError, Sendable {
    case invalidHeader
    case corruptedCiphertext
    case invalidPassphraseOrCorrupted
    case keyDerivationFailed
    case keyfileRequired
    case payloadDecodeFailed

    public var errorDescription: String? {
        switch self {
        case .invalidHeader:
            return "Vault file does not begin with a valid Nook header or contains an unrepresentable header field."
        case .payloadDecodeFailed:
            return "Vault decrypted but the note payload could not be decoded. The file was not replaced."
        case .corruptedCiphertext:
            return "Vault could not be decrypted or failed integrity verification."
        case .invalidPassphraseOrCorrupted:
            return "Incorrect master password, wrong keyfile, or corrupted vault data."
        case .keyDerivationFailed:
            return "Failed to derive encryption key."
        case .keyfileRequired:
            return "This vault requires its 2FA Keyfile in addition to the Master Password."
        }
    }
}

/// Authenticated AES-256-GCM encryption/decryption, optional RFC 1951 DEFLATE payload compression,
/// and Argon2id (NOOKv3) / PBKDF2-SHA256 (NOOKv2) key derivation.
public struct VaultCrypto: Sendable {
    public static let defaultPBKDF2Iterations = 600_000
    public static let defaultArgon2MemoryKiB = Argon2id.defaultMemoryKiB
    public static let defaultArgon2TimeCost = Argon2id.defaultTimeCost
    public static let defaultArgon2Parallelism = Argon2id.defaultParallelism
    public static let maxPBKDF2Iterations = 10_000_000
    public static let maxArgon2MemoryKiB = 262_144
    public static let maxArgon2TimeCost = 10
    public static let maxArgon2Parallelism = 16
    public static let maxArgon2MemoryTimeKiB = 1_048_576

    private static let v1MagicHeader = Data("NOOKv1".utf8)
    private static let v2MagicHeader = Data("NOOKv2".utf8)
    private static let v3MagicHeader = Data("NOOKv3".utf8)
    private static let maxHeaderBytes = 16_384
    public static let maxDecompressedBytes = 128 * 1024 * 1024

    public init() {}

    public func generateRandomSalt(byteCount: Int = 32) throws -> Data {
        var bytes = [UInt8](repeating: 0, count: byteCount)
        let status = SecRandomCopyBytes(kSecRandomDefault, byteCount, &bytes)
        guard status == errSecSuccess else {
            throw VaultCryptoError.keyDerivationFailed
        }
        return Data(bytes)
    }

    /// Generates a new high-entropy `.nookkey` 2FA keyfile payload.
    public func generateKeyfileData() throws -> Data {
        var raw = try generateRandomSalt(byteCount: 64)
        defer { Argon2id.secureZero(&raw) }
        return Data("NOOK-KEYFILE-v1\n\(raw.base64EncodedString())\n".utf8)
    }

    /// Combines the UTF-8 passphrase with an optional keyfile via HMAC-SHA256(key: SHA256(keyfile), msg: passphrase).
    public func combinePassphraseAndKeyfile(_ passphrase: String, keyfileData: Data?) -> Data {
        var passData = Data(passphrase.utf8)
        guard let keyfileData, !keyfileData.isEmpty else {
            return passData
        }
        defer { Argon2id.secureZero(&passData) }
        var keyfileHash = Data(SHA256.hash(data: keyfileData))
        defer { Argon2id.secureZero(&keyfileHash) }
        let hmac = HMAC<SHA256>.authenticationCode(for: passData, using: SymmetricKey(data: keyfileHash))
        return Data(hmac)
    }

    public func deriveKeyBytes(
        from passphrase: String,
        salt: Data,
        iterations: Int = VaultCrypto.defaultPBKDF2Iterations,
        keyfileData: Data? = nil
    ) throws -> [UInt8] {
        try validatePBKDF2(salt: salt, iterations: iterations)
        var passwordData = combinePassphraseAndKeyfile(passphrase, keyfileData: keyfileData)
        defer { Argon2id.secureZero(&passwordData) }
        var derived = [UInt8](repeating: 0, count: 32)

        let status: Int32 = passwordData.withUnsafeBytes { passRaw in
            salt.withUnsafeBytes { saltRaw in
                let passPtr = passRaw.bindMemory(to: Int8.self).baseAddress
                let saltPtr = saltRaw.bindMemory(to: UInt8.self).baseAddress
                return CCKeyDerivationPBKDF(
                    CCPBKDFAlgorithm(kCCPBKDF2),
                    passPtr,
                    passwordData.count,
                    saltPtr,
                    salt.count,
                    CCPseudoRandomAlgorithm(kCCPRFHmacAlgSHA256),
                    UInt32(iterations),
                    &derived,
                    derived.count
                )
            }
        }

        guard status == kCCSuccess else {
            Argon2id.secureZeroBytes(&derived)
            throw VaultCryptoError.keyDerivationFailed
        }
        return derived
    }

    public func deriveKey(
        from passphrase: String,
        salt: Data,
        iterations: Int = VaultCrypto.defaultPBKDF2Iterations,
        keyfileData: Data? = nil
    ) throws -> SymmetricKey {
        var bytes = try deriveKeyBytes(from: passphrase, salt: salt, iterations: iterations, keyfileData: keyfileData)
        defer { Argon2id.secureZeroBytes(&bytes) }
        return SymmetricKey(data: bytes)
    }

    public func deriveArgon2idKeyBytes(
        from passphrase: String,
        salt: Data,
        memoryKiB: Int = VaultCrypto.defaultArgon2MemoryKiB,
        timeCost: Int = VaultCrypto.defaultArgon2TimeCost,
        parallelism: Int = VaultCrypto.defaultArgon2Parallelism,
        keyfileData: Data? = nil
    ) throws -> [UInt8] {
        try validateArgon2(salt: salt, memoryKiB: memoryKiB, timeCost: timeCost, parallelism: parallelism)
        var material = combinePassphraseAndKeyfile(passphrase, keyfileData: keyfileData)
        defer { Argon2id.secureZero(&material) }
        var derived = Argon2id.deriveKey(
            password: material,
            salt: salt,
            memoryKiB: memoryKiB,
            timeCost: timeCost,
            parallelism: parallelism,
            tagLength: 32
        )
        defer { Argon2id.secureZero(&derived) }
        return Array(derived)
    }

    public func deriveArgon2idKey(
        from passphrase: String,
        salt: Data,
        memoryKiB: Int = VaultCrypto.defaultArgon2MemoryKiB,
        timeCost: Int = VaultCrypto.defaultArgon2TimeCost,
        parallelism: Int = VaultCrypto.defaultArgon2Parallelism,
        keyfileData: Data? = nil
    ) throws -> SymmetricKey {
        var bytes = try deriveArgon2idKeyBytes(
            from: passphrase,
            salt: salt,
            memoryKiB: memoryKiB,
            timeCost: timeCost,
            parallelism: parallelism,
            keyfileData: keyfileData
        )
        defer { Argon2id.secureZeroBytes(&bytes) }
        return SymmetricKey(data: bytes)
    }

    /// Derives raw 256-bit key bytes matching the KDF parameters described in `header`.
    public func deriveKeyBytes(for header: VaultEnvelopeHeader, passphrase: String, keyfileData: Data? = nil) throws -> [UInt8] {
        guard header.protection == .passphrase, let salt = header.salt, !salt.isEmpty else {
            throw VaultCryptoError.invalidHeader
        }
        if header.hasUnsupportedKDF {
            throw VaultCryptoError.keyDerivationFailed
        }
        switch header.effectiveKDF {
        case .argon2id:
            try validateArgon2(
                salt: salt,
                memoryKiB: header.memoryKiB ?? Self.defaultArgon2MemoryKiB,
                timeCost: header.timeCost ?? Self.defaultArgon2TimeCost,
                parallelism: header.parallelism ?? Self.defaultArgon2Parallelism
            )
        case .pbkdf2:
            guard let iterations = header.iterations, iterations > 0 else {
                throw VaultCryptoError.invalidHeader
            }
            try validatePBKDF2(salt: salt, iterations: iterations)
        }
        if header.isKeyfileRequired && (keyfileData == nil || keyfileData!.isEmpty) {
            throw VaultCryptoError.keyfileRequired
        }
        switch header.effectiveKDF {
        case .argon2id:
            return try deriveArgon2idKeyBytes(
                from: passphrase,
                salt: salt,
                memoryKiB: header.memoryKiB ?? Self.defaultArgon2MemoryKiB,
                timeCost: header.timeCost ?? Self.defaultArgon2TimeCost,
                parallelism: header.parallelism ?? Self.defaultArgon2Parallelism,
                keyfileData: keyfileData
            )
        case .pbkdf2:
            return try deriveKeyBytes(from: passphrase, salt: salt, iterations: header.iterations!, keyfileData: keyfileData)
        }
    }

    private func validatePBKDF2(salt: Data, iterations: Int) throws {
        guard !salt.isEmpty, iterations > 0, iterations <= Self.maxPBKDF2Iterations else {
            throw VaultCryptoError.keyDerivationFailed
        }
    }

    private func validateArgon2(salt: Data, memoryKiB: Int, timeCost: Int, parallelism: Int) throws {
        guard !salt.isEmpty,
              memoryKiB >= 8, memoryKiB <= Self.maxArgon2MemoryKiB,
              timeCost >= 1, timeCost <= Self.maxArgon2TimeCost,
              parallelism >= 1, parallelism <= Self.maxArgon2Parallelism else {
            throw VaultCryptoError.keyDerivationFailed
        }
        let effectiveMemoryKiB = max(memoryKiB, 8 * parallelism)
        let (work, overflow) = effectiveMemoryKiB.multipliedReportingOverflow(by: timeCost)
        guard !overflow, work <= Self.maxArgon2MemoryTimeKiB else {
            throw VaultCryptoError.keyDerivationFailed
        }
    }

    /// Derives the 256-bit key matching the KDF parameters described in `header`.
    public func deriveKey(for header: VaultEnvelopeHeader, passphrase: String, keyfileData: Data? = nil) throws -> SymmetricKey {
        var bytes = try deriveKeyBytes(for: header, passphrase: passphrase, keyfileData: keyfileData)
        defer { Argon2id.secureZeroBytes(&bytes) }
        return SymmetricKey(data: bytes)
    }

    /// Reads the unencrypted (but GCM-authenticated) envelope header without decrypting notes.
    public func inspectHeader(in data: Data) throws -> VaultEnvelopeHeader {
        if data.starts(with: Self.v1MagicHeader) {
            return VaultEnvelopeHeader(version: 1, protection: .keychain)
        }
        let parsed = try parseEnvelopeLayout(from: data)
        return parsed.header
    }

    public func encrypt(
        _ document: VaultDocument,
        using key: SymmetricKey,
        header: VaultEnvelopeHeader = VaultEnvelopeHeader(protection: .keychain),
        enableCompression: Bool = true
    ) throws -> Data {
        let encoder = JSONEncoder()
        var plaintext = try encoder.encode(document)
        defer { Argon2id.secureZero(&plaintext) }

        var payloadToSeal = plaintext
        var effectiveHeader = header.withCompression(nil)
        if enableCompression, plaintext.count >= 256,
           let compressed = Self.compressDeflate(plaintext),
           compressed.count + 26 < plaintext.count {
            payloadToSeal = compressed
            effectiveHeader = header.withCompression("deflate")
        }
        defer {
            if effectiveHeader.isCompressed {
                Argon2id.secureZero(&payloadToSeal)
            }
        }

        let headerJSON = try encoder.encode(effectiveHeader)
        guard !headerJSON.isEmpty, headerJSON.count <= Self.maxHeaderBytes else {
            throw VaultCryptoError.invalidHeader
        }
        let magic = (effectiveHeader.version >= 3 || effectiveHeader.kdf == .argon2id || effectiveHeader.requiresKeyfile == true)
            ? Self.v3MagicHeader
            : Self.v2MagicHeader

        var headerLengthBE = UInt32(headerJSON.count).bigEndian
        let lengthBytes = Data(bytes: &headerLengthBE, count: MemoryLayout<UInt32>.size)

        var aad = Data(capacity: magic.count + lengthBytes.count + headerJSON.count)
        aad.append(magic)
        aad.append(lengthBytes)
        aad.append(headerJSON)

        let sealedBox = try AES.GCM.seal(payloadToSeal, using: key, authenticating: aad)
        guard let combined = sealedBox.combined else {
            throw VaultCryptoError.corruptedCiphertext
        }

        var output = Data(capacity: aad.count + combined.count)
        output.append(aad)
        output.append(combined)
        return output
    }

    public func decrypt(_ data: Data, using key: SymmetricKey) throws -> VaultDocument {
        if data.starts(with: Self.v1MagicHeader) {
            return try decryptV1(data, using: key)
        }
        guard data.starts(with: Self.v2MagicHeader) || data.starts(with: Self.v3MagicHeader) else {
            throw VaultCryptoError.invalidHeader
        }
        let layout = try parseEnvelopeLayout(from: data)
        do {
            let sealedBox = try AES.GCM.SealedBox(combined: layout.ciphertext)
            var plaintext = try AES.GCM.open(sealedBox, using: key, authenticating: layout.aad)
            defer { Argon2id.secureZero(&plaintext) }

            let jsonBytes: Data
            if layout.header.isCompressed {
                guard var inflated = Self.decompressDeflate(plaintext) else {
                    throw VaultCryptoError.corruptedCiphertext
                }
                defer { Argon2id.secureZero(&inflated) }
                jsonBytes = inflated
            } else {
                jsonBytes = plaintext
            }
            do {
                return try JSONDecoder().decode(VaultDocument.self, from: jsonBytes)
            } catch is VaultCryptoError {
                throw VaultCryptoError.corruptedCiphertext
            } catch {
                throw VaultCryptoError.payloadDecodeFailed
            }
        } catch let error as VaultCryptoError {
            throw error
        } catch {
            if layout.header.protection == .passphrase {
                throw VaultCryptoError.invalidPassphraseOrCorrupted
            }
            throw VaultCryptoError.corruptedCiphertext
        }
    }

    // MARK: - RFC 1951 Raw DEFLATE Compression (Compatible with .NET System.IO.Compression.DeflateStream)

    public static func compressDeflate(_ input: Data) -> Data? {
        runCompressionStream(input, operation: COMPRESSION_STREAM_ENCODE, maxOutputBytes: maxDecompressedBytes)
    }

    public static func decompressDeflate(_ input: Data, maxOutputBytes: Int = maxDecompressedBytes) -> Data? {
        runCompressionStream(input, operation: COMPRESSION_STREAM_DECODE, maxOutputBytes: maxOutputBytes)
    }

    private static func runCompressionStream(
        _ input: Data,
        operation: compression_stream_operation,
        maxOutputBytes: Int
    ) -> Data? {
        let dummyPtr = UnsafeMutablePointer<UInt8>.allocate(capacity: 1)
        defer { dummyPtr.deallocate() }

        var stream = compression_stream(
            dst_ptr: dummyPtr,
            dst_size: 0,
            src_ptr: UnsafePointer(dummyPtr),
            src_size: 0,
            state: nil
        )
        let initStatus = compression_stream_init(&stream, operation, COMPRESSION_ZLIB)
        guard initStatus != COMPRESSION_STATUS_ERROR else { return nil }
        defer { compression_stream_destroy(&stream) }

        let chunkSize = 65_536
        let dstBuffer = UnsafeMutablePointer<UInt8>.allocate(capacity: chunkSize)
        defer {
            _ = memset_s(dstBuffer, chunkSize, 0, chunkSize)
            dstBuffer.deallocate()
        }

        var output = Data()
        let flags = Int32(COMPRESSION_STREAM_FINALIZE.rawValue)

        let success: Bool = input.withUnsafeBytes { rawSrc in
            let srcBase = rawSrc.bindMemory(to: UInt8.self).baseAddress
            stream.src_ptr = srcBase ?? UnsafePointer(dummyPtr)
            stream.src_size = rawSrc.count

            while true {
                stream.dst_ptr = dstBuffer
                stream.dst_size = chunkSize
                let status = compression_stream_process(&stream, flags)
                let produced = chunkSize - stream.dst_size
                if produced > 0 {
                    if output.count + produced > maxOutputBytes {
                        return false
                    }
                    output.append(dstBuffer, count: produced)
                }
                if status == COMPRESSION_STATUS_END {
                    return true
                }
                if status == COMPRESSION_STATUS_ERROR {
                    return false
                }
            }
        }

        return success ? output : nil
    }

    private func decryptV1(_ data: Data, using key: SymmetricKey) throws -> VaultDocument {
        let payload = data.dropFirst(Self.v1MagicHeader.count)
        do {
            let sealedBox = try AES.GCM.SealedBox(combined: payload)
            var plaintext = try AES.GCM.open(sealedBox, using: key, authenticating: Self.v1MagicHeader)
            defer { Argon2id.secureZero(&plaintext) }
            return try JSONDecoder().decode(VaultDocument.self, from: plaintext)
        } catch {
            throw VaultCryptoError.corruptedCiphertext
        }
    }

    private func parseEnvelopeLayout(from data: Data) throws -> (header: VaultEnvelopeHeader, aad: Data, ciphertext: Data) {
        let magic: Data
        if data.starts(with: Self.v3MagicHeader) {
            magic = Self.v3MagicHeader
        } else if data.starts(with: Self.v2MagicHeader) {
            magic = Self.v2MagicHeader
        } else {
            throw VaultCryptoError.invalidHeader
        }

        let magicLen = magic.count
        let lengthLen = MemoryLayout<UInt32>.size
        guard data.count >= magicLen + lengthLen else {
            throw VaultCryptoError.invalidHeader
        }

        let lengthSlice = data[magicLen..<(magicLen + lengthLen)]
        let rawLen: UInt32 = lengthSlice.withUnsafeBytes { $0.loadUnaligned(as: UInt32.self) }
        let headerLen = Int(UInt32(bigEndian: rawLen))
        guard headerLen > 0, headerLen <= Self.maxHeaderBytes, data.count >= magicLen + lengthLen + headerLen else {
            throw VaultCryptoError.invalidHeader
        }

        let headerStart = magicLen + lengthLen
        let headerEnd = headerStart + headerLen
        let headerData = data[headerStart..<headerEnd]
        guard let header = try? JSONDecoder().decode(VaultEnvelopeHeader.self, from: headerData) else {
            throw VaultCryptoError.invalidHeader
        }

        let aad = Data(data[0..<headerEnd])
        let ciphertext = Data(data[headerEnd..<data.endIndex])
        return (header, aad, ciphertext)
    }
}
