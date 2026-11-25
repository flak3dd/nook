import CryptoKit
import Foundation
import Testing
@testable import NookCore

@Suite("VaultCrypto")
struct VaultCryptoTests {
    @Test("Encrypt and decrypt NOOKv2 roundtrip preserves notes, secrets, and quick launch items")
    func encryptDecryptRoundtrip() throws {
        let crypto = VaultCrypto()
        let key = SymmetricKey(size: .bits256)
        let doc = VaultDocument(
            notes: VaultStore.starterNotes(),
            quickLaunchItems: VaultStore.starterQuickLaunchItems()
        )

        let ciphertext = try crypto.encrypt(doc, using: key)
        #expect(ciphertext.starts(with: Data("NOOKv2".utf8)))

        let header = try crypto.inspectHeader(in: ciphertext)
        #expect(header.version == 2)
        #expect(header.protection == .keychain)

        let decrypted = try crypto.decrypt(ciphertext, using: key)
        #expect(decrypted == doc)
    }

    @Test("Legacy NOOKv1 ciphertext remains readable for automatic migration")
    func legacyV1DecryptsCleanly() throws {
        let crypto = VaultCrypto()
        let key = SymmetricKey(size: .bits256)
        let doc = VaultDocument(notes: [NoteItem(title: "Legacy Note", body: "plain")])

        let plaintext = try JSONEncoder().encode(doc)
        let magic = Data("NOOKv1".utf8)
        let sealed = try AES.GCM.seal(plaintext, using: key, authenticating: magic)
        var legacyBytes = magic
        legacyBytes.append(sealed.combined!)

        let header = try crypto.inspectHeader(in: legacyBytes)
        #expect(header.version == 1)
        #expect(header.protection == .keychain)

        let decrypted = try crypto.decrypt(legacyBytes, using: key)
        #expect(decrypted == doc)
    }

    @Test("PBKDF2 passphrase derivation produces deterministic keys and rejects wrong passwords")
    func passphraseDerivationAndWrongPasswordRejection() throws {
        let crypto = VaultCrypto()
        let salt = try crypto.generateRandomSalt()
        let iterations = 10_000
        let rightKey = try crypto.deriveKey(from: "pastel-correct-horse-battery", salt: salt, iterations: iterations)
        let sameKey = try crypto.deriveKey(from: "pastel-correct-horse-battery", salt: salt, iterations: iterations)
        let wrongKey = try crypto.deriveKey(from: "wrong-password", salt: salt, iterations: iterations)

        #expect(rightKey == sameKey)
        #expect(rightKey != wrongKey)

        let doc = VaultDocument(
            notes: [NoteItem(title: "API Vault", secrets: [SecretEntry(label: "Token", value: "tok_live_abc")])],
            quickLaunchItems: [QuickLaunchItem(title: "Router", address: "192.168.1.1", kind: .server)]
        )
        let header = VaultEnvelopeHeader(protection: .passphrase, salt: salt, iterations: iterations)
        let ciphertext = try crypto.encrypt(doc, using: rightKey, header: header)

        let inspected = try crypto.inspectHeader(in: ciphertext)
        #expect(inspected.protection == .passphrase)
        #expect(inspected.salt == salt)
        #expect(inspected.iterations == iterations)

        let decrypted = try crypto.decrypt(ciphertext, using: sameKey)
        #expect(decrypted == doc)

        #expect(throws: VaultCryptoError.invalidPassphraseOrCorrupted) {
            _ = try crypto.decrypt(ciphertext, using: wrongKey)
        }
    }

    @Test("Decrypt fails with wrong symmetric key")
    func decryptWithWrongKeyFails() throws {
        let crypto = VaultCrypto()
        let keyA = SymmetricKey(size: .bits256)
        let keyB = SymmetricKey(size: .bits256)
        let doc = VaultDocument(notes: [NoteItem(title: "Secret Note")])

        let ciphertext = try crypto.encrypt(doc, using: keyA)
        #expect(throws: VaultCryptoError.corruptedCiphertext) {
            _ = try crypto.decrypt(ciphertext, using: keyB)
        }
    }

    @Test("Decrypt rejects missing magic header and tampered bytes")
    func decryptRejectsTamperedData() throws {
        let crypto = VaultCrypto()
        let key = SymmetricKey(size: .bits256)
        let doc = VaultDocument(notes: [NoteItem(title: "API Key")])

        #expect(throws: VaultCryptoError.invalidHeader) {
            _ = try crypto.decrypt(Data("BADHDR12345".utf8), using: key)
        }

        var tampered = try crypto.encrypt(doc, using: key)
        tampered[tampered.count - 1] ^= 0xFF
        #expect(throws: VaultCryptoError.corruptedCiphertext) {
            _ = try crypto.decrypt(tampered, using: key)
        }
    }
}
