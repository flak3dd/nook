import Foundation
import Testing
@testable import NookCore

@Suite("VaultStore, Security & QuickLaunch")
struct VaultStoreTests {
    @Test("VaultStore initializes encrypted file on first launch and reloads persisted edits")
    func initializeAndSaveRoundtrip() throws {
        let tempDir = FileManager.default.temporaryDirectory
            .appendingPathComponent("nook-vault-tests-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: tempDir) }

        let vaultURL = tempDir.appendingPathComponent("vault.nook")
        let keyStore = InMemoryMasterKeyStore()
        let store = VaultStore(vaultURL: vaultURL, keyStore: keyStore)

        let firstLoad = try store.loadOrInitialize()
        #expect(firstLoad.notes.count == 3)
        #expect(!firstLoad.quickLaunchItems.isEmpty)
        #expect(FileManager.default.fileExists(atPath: vaultURL.path))

        // Verify disk file is encrypted (secret values and quick-launch targets never appear in plaintext).
        let rawBytes = try Data(contentsOf: vaultURL)
        let rawText = String(decoding: rawBytes, as: UTF8.self)
        #expect(!rawText.contains("sk_live_demo_9941pastel7720"))

        var updated = firstLoad
        updated.notes.append(
            NoteItem(
                title: "Cloudflare Token",
                category: .apiKey,
                body: "Deploy worker credentials",
                secrets: [SecretEntry(label: "Token", value: "cf_secret_12345")]
            )
        )
        updated.quickLaunchItems.append(
            QuickLaunchItem(title: "Proxmox", address: "192.168.1.44:8006", kind: .server)
        )
        try store.save(updated)

        let reloaded = try store.loadOrInitialize()
        #expect(reloaded.notes.count == 4)
        #expect(reloaded.notes.last?.title == "Cloudflare Token")
        #expect(reloaded.notes.last?.secrets.first?.value == "cf_secret_12345")
        #expect(reloaded.quickLaunchItems.last?.address == "192.168.1.44:8006")
    }

    @Test("Master password zero-key protection removes Keychain key, rejects wrong passwords, and restores Keychain mode")
    func passphraseProtectionLifecycle() throws {
        let tempDir = FileManager.default.temporaryDirectory
            .appendingPathComponent("nook-passphrase-tests-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: tempDir) }

        let vaultURL = tempDir.appendingPathComponent("vault.nook")
        let keyStore = InMemoryMasterKeyStore()
        let store = VaultStore(vaultURL: vaultURL, keyStore: keyStore)

        var document = try store.loadOrInitialize()
        document.notes.append(
            NoteItem(
                title: "wealthclaw",
                folder: "wealthclaw",
                mode: .credentialPaste,
                category: .login,
                secrets: [SecretEntry(label: "BSKY_APP_PASSWORD", value: "Plentyon1!")]
            )
        )
        try store.save(document)
        #expect(try store.currentProtectionMode() == .keychain)

        let session = try store.enablePassphraseProtection("correct-master-password", document: document)
        #expect(try store.currentProtectionMode() == .passphrase)
        #expect(!keyStore.hasStoredKey)

        #expect(throws: VaultCryptoError.invalidPassphraseOrCorrupted) {
            _ = try store.unlockWithPassphrase("wrong-master-password")
        }

        let unlocked = try store.unlockWithPassphrase("correct-master-password")
        #expect(unlocked.document.notes.last?.title == "wealthclaw")
        #expect(unlocked.document.notes.last?.secrets.first?.value == "Plentyon1!")

        // Saving while unlocked in passphrase mode preserves passphrase protection and empty Keychain.
        var edited = unlocked.document
        edited.quickLaunchItems.append(QuickLaunchItem(title: "Router", address: "192.168.1.1", kind: .server))
        try store.save(edited, session: session)
        #expect(!keyStore.hasStoredKey)
        #expect(try store.unlockWithPassphrase("correct-master-password").document.quickLaunchItems.last?.address == "192.168.1.1")

        // Switching back restores a Keychain-backed key.
        try store.disablePassphraseProtection(document: edited)
        #expect(try store.currentProtectionMode() == .keychain)
        #expect(keyStore.hasStoredKey)
        let afterSwitch = try store.loadOrInitialize()
        #expect(afterSwitch.quickLaunchItems.last?.address == "192.168.1.1")
    }

    @Test("QuickLaunchItem resolves IPs, ports, localhost, SSH targets, and domains cleanly")
    func quickLaunchURLResolution() {
        #expect(
            QuickLaunchItem(title: "NAS", address: "192.168.1.44:5001", kind: .server).resolvedURL?.absoluteString
                == "http://192.168.1.44:5001"
        )
        #expect(
            QuickLaunchItem(title: "TLS IP", address: "10.0.0.12:8443", kind: .server).resolvedURL?.absoluteString
                == "https://10.0.0.12:8443"
        )
        #expect(
            QuickLaunchItem(title: "Local Dev", address: "localhost:3000", kind: .web).resolvedURL?.absoluteString
                == "http://localhost:3000"
        )
        #expect(
            QuickLaunchItem(title: "Bastion", address: "root@10.0.0.5", kind: .terminal).resolvedURL?.absoluteString
                == "ssh://root@10.0.0.5"
        )
        #expect(
            QuickLaunchItem(title: "Cloudflare", address: "dash.cloudflare.com", kind: .cloud).resolvedURL?.absoluteString
                == "https://dash.cloudflare.com"
        )
        #expect(
            QuickLaunchItem(title: "Custom", address: "https://internal.example.com/admin", kind: .web).compactAddressLabel
                == "internal.example.com/admin"
        )
        #expect(
            QuickLaunchItem(title: "Empty", address: "   ", kind: .web).resolvedURL == nil
        )
    }

    @Test("Note search matches titles, bodies, folders, categories, and labels without matching secret values")
    func searchDoesNotLeakMaskedSecretValues() {
        let note = NoteItem(
            title: "Stripe Billing",
            folder: "payments",
            category: .finance,
            body: "Test checkout account",
            secrets: [SecretEntry(label: "Webhook Secret", value: "whsec_super_hidden_xyz")]
        )

        #expect(note.matches(query: "stripe"))
        #expect(note.matches(query: "payments"))
        #expect(note.matches(query: "finance"))
        #expect(note.matches(query: "checkout"))
        #expect(note.matches(query: "webhook"))
        #expect(!note.matches(query: "whsec_super_hidden_xyz"))
    }

    @Test("Secret generator produces requested length and high-entropy diversity")
    func secretGeneration() {
        let secretA = VaultStore.generateRandomSecret(length: 28, includeSymbols: true)
        let secretB = VaultStore.generateRandomSecret(length: 28, includeSymbols: true)
        #expect(secretA.count == 28)
        #expect(secretB.count == 28)
        #expect(secretA != secretB)

        let alnumOnly = VaultStore.generateRandomSecret(length: 20, includeSymbols: false)
        #expect(alnumOnly.count == 20)
        #expect(alnumOnly.allSatisfy { $0.isLetter || $0.isNumber })
    }
}
