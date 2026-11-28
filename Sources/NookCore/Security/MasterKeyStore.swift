import CryptoKit
import Foundation
import Security

public enum MasterKeyStoreError: Error, LocalizedError, Sendable {
    case keychainFailure(OSStatus)
    case invalidKeyData

    public var errorDescription: String? {
        switch self {
        case .keychainFailure(let status):
            let message = SecCopyErrorMessageString(status, nil) as String? ?? "OSStatus \(status)"
            return "Keychain error: \(message)"
        case .invalidKeyData:
            return "Stored master key in Keychain had an unexpected length."
        }
    }
}

/// Abstraction for retrieving, provisioning, or purging the vault's 256-bit AES master key.
public protocol MasterKeyStore: Sendable {
    func loadOrCreateKey() throws -> SymmetricKey
    /// Returns the existing device key. Never creates one.
    func loadExistingKey() throws -> SymmetricKey?
    func deleteKey() throws
}

/// Stores the 256-bit vault encryption key in the macOS login Keychain (locked when Mac is locked, never synced).
public struct KeychainMasterKeyStore: MasterKeyStore {
    private let service: String
    private let account: String

    public init(
        service: String = "com.nook.app.vault-master-key",
        account: String = "default-vault"
    ) {
        self.service = service
        self.account = account
    }

    public func loadOrCreateKey() throws -> SymmetricKey {
        if let existing = try loadExistingKey() {
            return existing
        }
        let generated = SymmetricKey(size: .bits256)
        try storeKey(generated)
        return generated
    }

    public func loadExistingKey() throws -> SymmetricKey? {
        try readKeychainKey()
    }

    public func deleteKey() throws {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: account
        ]
        let status = SecItemDelete(query as CFDictionary)
        guard status == errSecSuccess || status == errSecItemNotFound else {
            throw MasterKeyStoreError.keychainFailure(status)
        }
    }

    private func readKeychainKey() throws -> SymmetricKey? {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: account,
            kSecReturnData as String: true,
            kSecMatchLimit as String: kSecMatchLimitOne
        ]

        var item: CFTypeRef?
        let status = SecItemCopyMatching(query as CFDictionary, &item)
        if status == errSecItemNotFound {
            return nil
        }
        guard status == errSecSuccess else {
            throw MasterKeyStoreError.keychainFailure(status)
        }
        guard let data = item as? Data, data.count == 32 else {
            throw MasterKeyStoreError.invalidKeyData
        }
        return SymmetricKey(data: data)
    }

    private func storeKey(_ key: SymmetricKey) throws {
        let keyData = key.withUnsafeBytes { Data($0) }
        let attributes: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: account,
            kSecAttrLabel as String: "Nook Vault Master Key",
            kSecAttrAccessible as String: kSecAttrAccessibleWhenUnlockedThisDeviceOnly,
            kSecValueData as String: keyData
        ]

        let status = SecItemAdd(attributes as CFDictionary, nil)
        guard status == errSecSuccess else {
            throw MasterKeyStoreError.keychainFailure(status)
        }
    }
}

/// Deterministic in-memory key store used by automated tests without touching macOS Keychain.
public final class InMemoryMasterKeyStore: MasterKeyStore, @unchecked Sendable {
    private let lock = NSLock()
    private var key: SymmetricKey?

    public init(initialKey: SymmetricKey? = nil) {
        self.key = initialKey
    }

    public var hasStoredKey: Bool {
        lock.lock()
        defer { lock.unlock() }
        return key != nil
    }

    public func loadExistingKey() throws -> SymmetricKey? {
        lock.lock()
        defer { lock.unlock() }
        return key
    }

    public func loadOrCreateKey() throws -> SymmetricKey {
        lock.lock()
        defer { lock.unlock() }
        if let key {
            return key
        }
        let generated = SymmetricKey(size: .bits256)
        key = generated
        return generated
    }

    public func deleteKey() throws {
        lock.lock()
        defer { lock.unlock() }
        key = nil
    }
}
