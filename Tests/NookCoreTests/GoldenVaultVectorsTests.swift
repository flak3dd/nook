import CryptoKit
import Foundation
import Testing
@testable import NookCore

struct GoldenVaultFile: Decodable {
    let plaintextUtf8: String
    let vectors: [GoldenVaultVector]
}

struct GoldenVaultVector: Decodable {
    let name: String
    let kdf: String
    let password: String?
    let saltHex: String?
    let iterations: Int?
    let memoryKiB: Int?
    let timeCost: Int?
    let parallelism: Int?
    let keyfileUtf8: String?
    let keyHex: String
    let vaultHex: String
}

@Suite("Shared NOOK golden vectors")
struct GoldenVaultVectorsTests {
    @Test("Swift decrypts and re-derives the shared v1, v2 and v3 vectors")
    func sharedVectors() throws {
        let file = try Self.load()
        let crypto = VaultCrypto()
        #expect(file.vectors.count == 4)
        for vector in file.vectors {
            let keyBytes = Self.hex(vector.keyHex)
            if let password = vector.password, let saltHex = vector.saltHex {
                let salt = Self.hex(saltHex)
                let keyfile = vector.keyfileUtf8.map { Data($0.utf8) }
                let derived: [UInt8]
                if vector.kdf == "argon2id" {
                    derived = try crypto.deriveArgon2idKeyBytes(
                        from: password,
                        salt: salt,
                        memoryKiB: vector.memoryKiB ?? 0,
                        timeCost: vector.timeCost ?? 0,
                        parallelism: vector.parallelism ?? 0,
                        keyfileData: keyfile
                    )
                } else {
                    derived = try crypto.deriveKeyBytes(
                        from: password,
                        salt: salt,
                        iterations: vector.iterations ?? 0,
                        keyfileData: keyfile
                    )
                }
                #expect(derived == Array(keyBytes))
            }
            let document = try crypto.decrypt(Self.hex(vector.vaultHex), using: SymmetricKey(data: keyBytes))
            #expect(document.schemaVersion == 2)
            #expect(document.notes.isEmpty)
            #expect(file.plaintextUtf8.contains("\"schemaVersion\":2"))
        }
    }

    @Test("Crafted headers cannot request unbounded KDF work or a huge header")
    func headerBounds() {
        let crypto = VaultCrypto()
        let salt = Data("salt".utf8)
        let hugeMemory = VaultEnvelopeHeader(
            version: 3, protection: .passphrase, kdf: .argon2id, salt: salt,
            memoryKiB: 262_145, timeCost: 1, parallelism: 1
        )
        #expect(throws: VaultCryptoError.keyDerivationFailed) {
            _ = try crypto.deriveKeyBytes(for: hugeMemory, passphrase: "password")
        }
        let hugeIterations = VaultEnvelopeHeader(
            version: 2, protection: .passphrase, kdf: .pbkdf2, salt: salt, iterations: 10_000_001
        )
        #expect(throws: VaultCryptoError.keyDerivationFailed) {
            _ = try crypto.deriveKeyBytes(for: hugeIterations, passphrase: "password")
        }
        var crafted = Data("NOOKv2".utf8)
        crafted.append(contentsOf: [0xFF, 0xFF, 0xFF, 0xFF])
        #expect(throws: VaultCryptoError.invalidHeader) {
            _ = try crypto.inspectHeader(in: crafted)
        }
    }

    @Test("A missing device key is not replaced, and purged notes stay purged")
    func missingKeyAndTombstone() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("nook-golden-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: dir) }
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let url = dir.appendingPathComponent("vault.nook")
        let first = VaultStore(vaultURL: url, keyStore: InMemoryMasterKeyStore())
        _ = try first.loadOrInitialize()
        let secondKeys = InMemoryMasterKeyStore()
        let second = VaultStore(vaultURL: url, keyStore: secondKeys)
        #expect {
            _ = try second.loadOrInitialize()
        } throws: { error in
            if case VaultStoreError.missingMasterKey = error { return true }
            return false
        }
        #expect(secondKeys.hasStoredKey == false)
        #expect(FileManager.default.fileExists(atPath: url.path))

        let id = UUID()
        let current = VaultDocument(notes: [], purgedNoteIDs: [id])
        let imported = VaultDocument(notes: [NoteItem(id: id, title: "should stay deleted")])
        let merged = VaultStore.mergeBackup(current: current, imported: imported)
        #expect(merged.document.notes.isEmpty)
        #expect(merged.document.purgedNoteIDs.contains(id))
    }

    @Test("Suggested passphrases are six EFF words and SSH values are not shell commands")
    func passphraseAndSsh() {
        let phrase = VaultStore.generateMemorablePassphrase(separator: " ")
        let parts = phrase.split(separator: " ").map(String.init)
        #expect(parts.count == 6)
        #expect(PassphraseGenerator.words.count == 7776)
        #expect(parts.allSatisfy { PassphraseGenerator.words.contains($0) })

        #expect(SshTargetParser.parse("ssh host;calc") == nil)
        #expect(SshTargetParser.parse("host | calc") == nil)
        #expect(SshTargetParser.parse("ssh -oProxyCommand=calc host") == nil)
        let target = SshTargetParser.parse("ssh://alice@[2001:db8::1]:2222")
        #expect(target?.username == "alice")
        #expect(target?.host == "2001:db8::1")
        #expect(target?.port == 2222)
        #expect(target?.shellCommand.contains(";") == false)
    }

    private static func load() throws -> GoldenVaultFile {
        let url = URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .appendingPathComponent("spec/golden-vectors.json")
        let data = try Data(contentsOf: url)
        return try JSONDecoder().decode(GoldenVaultFile.self, from: data)
    }

    private static func hex(_ value: String) -> Data {
        var data = Data()
        var index = value.startIndex
        while index < value.endIndex {
            let next = value.index(index, offsetBy: 2)
            data.append(UInt8(value[index..<next], radix: 16)!)
            index = next
        }
        return data
    }
}
