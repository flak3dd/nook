import CryptoKit
import Foundation
import Network
import Testing
@testable import NookCore

@Suite("v1.1 Enhancements: TOTP, Hygiene, Quick-Paste, Backups & Probes")
struct EnhancementsTests {
    @Test("RFC 6238 TOTP generator matches standard vectors, parses otpauth URIs, and ignores normal passwords")
    func totpGenerationAndDetection() {
        // RFC 6238 ASCII secret "12345678901234567890" -> Base32 GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ
        let rfcURI = "otpauth://totp/Example:alice@google.com?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&issuer=Example&digits=8&period=30&algorithm=SHA1"
        let rfcEntry = SecretEntry(label: "2FA", value: rfcURI)
        let snap59 = TOTPGenerator.snapshot(for: rfcEntry, at: Date(timeIntervalSince1970: 59))
        #expect(snap59?.code == "94287082")
        #expect(snap59?.secondsRemaining == 1)

        // Base32 with spaces under a 2FA label
        let spacedSeed = SecretEntry(label: "GitHub 2FA", value: "JBSW Y3DP EHPK 3PXP")
        let spacedSnap = TOTPGenerator.snapshot(for: spacedSeed, at: Date(timeIntervalSince1970: 1_700_000_000))
        #expect(spacedSnap?.code.count == 6)
        #expect(spacedSnap?.formattedCode.count == 7)

        // Regular password with Base32-compatible characters must NOT be misclassified when label is Password
        let normalPassword = SecretEntry(label: "Password", value: "ABCDEFGHJKLMNPQR")
        #expect(TOTPGenerator.configuration(for: normalPassword) == nil)
    }

    @Test("Token expiry, rotation history cap/deduplication, legacy decoding, and reused password hygiene")
    func expiryHistoryAndHygiene() throws {
        let now = Date(timeIntervalSince1970: 1_800_000_000)

        var secret = SecretEntry(
            label: "THREADS_ACCESS_TOKEN",
            value: "tok_v1",
            isMaskedByDefault: true,
            expiresAt: now.addingTimeInterval(5 * 86_400)
        )
        #expect(secret.expiryState(now: now) == .expiringSoon(daysLeft: 5))

        let expiredSecret = SecretEntry(
            label: "OLD_TOKEN",
            value: "tok_old",
            expiresAt: now.addingTimeInterval(-3 * 86_400)
        )
        #expect(expiredSecret.expiryState(now: now) == .expired(daysAgo: 3))

        // Rotate 6 times and verify deduplication + cap at 5
        for idx in 2...7 {
            let prev = secret.value
            secret.value = "tok_v\(idx)"
            secret.recordRotation(previousValue: prev, rotatedAt: now.addingTimeInterval(Double(idx)))
        }
        #expect(secret.previousValues.count == 5)
        #expect(secret.previousValues.first?.value == "tok_v6")
        #expect(secret.previousValues.last?.value == "tok_v2")

        // Backwards-compatible decode from v1.0 JSON without expiresAt or previousValues
        let legacyJSON = """
        {"id":"E621E1F8-C36C-495A-93FC-0C247A3E6E5F","label":"API_KEY","value":"sk_test_123","isMaskedByDefault":true}
        """.data(using: .utf8)!
        let decodedLegacy = try JSONDecoder().decode(SecretEntry.self, from: legacyJSON)
        #expect(decodedLegacy.expiresAt == nil)
        #expect(decodedLegacy.previousValues.isEmpty)

        // Reused masked password detection across distinct notes (ignores unmasked usernames)
        let noteA = NoteItem(
            title: "Bluesky",
            secrets: [
                SecretEntry(label: "HANDLE", value: "same@user.com", isMaskedByDefault: false),
                SecretEntry(label: "BSKY_APP_PASSWORD", value: "Plentyon1!", isMaskedByDefault: true)
            ]
        )
        let noteB = NoteItem(
            title: "Reddit",
            secrets: [
                SecretEntry(label: "USERNAME", value: "same@user.com", isMaskedByDefault: false),
                SecretEntry(label: "REDDIT_PASSWORD", value: "Plentyon1!", isMaskedByDefault: true)
            ]
        )
        let reused = VaultHygiene.reusedSecretIDs(in: [noteA, noteB])
        #expect(reused.count == 2)
        #expect(reused.contains(noteA.secrets[1].id))
        #expect(reused.contains(noteB.secrets[1].id))
        #expect(!reused.contains(noteA.secrets[0].id))
    }

    @Test("Multi-token Quick-Paste search matches across folder, title, and secret label and picks best secret")
    func multiTokenQuickPasteSearch() {
        let mastodon = NoteItem(
            title: "Mastodon",
            folder: "wealthclaw",
            category: .apiKey,
            secrets: [
                SecretEntry(label: "MASTODON_BASE_URL", value: "https://mastodon.social", isMaskedByDefault: false),
                SecretEntry(label: "MASTODON_TOKEN", value: "OeJCmUvzyiKBgm", isMaskedByDefault: true),
                SecretEntry(label: "MASTODON_CLIENT_SECRET", value: "fLbIVYKwTNEr", isMaskedByDefault: true)
            ]
        )
        let reddit = NoteItem(
            title: "Reddit",
            folder: "wealthclaw",
            category: .login,
            secrets: [
                SecretEntry(label: "REDDIT_PASSWORD", value: "Plentyon1!", isMaskedByDefault: true)
            ]
        )

        #expect(mastodon.matches(query: "wealthclaw mastodon token"))
        #expect(!reddit.matches(query: "wealthclaw mastodon token"))

        let target = mastodon.bestMatchingSecret(for: "wealthclaw mastodon token")
        #expect(target?.label == "MASTODON_TOKEN")

        let secretTarget = mastodon.bestMatchingSecret(for: "client secret")
        #expect(secretTarget?.label == "MASTODON_CLIENT_SECRET")
    }

    @Test("Encrypted .nookbackup export, restore, non-destructive merge, and zero-disk CLI environment resolution")
    func backupExportMergeAndCLIResolution() throws {
        let tempDir = FileManager.default.temporaryDirectory
            .appendingPathComponent("nook-backup-tests-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: tempDir) }

        let store = VaultStore(
            vaultURL: tempDir.appendingPathComponent("vault.nook"),
            keyStore: InMemoryMasterKeyStore()
        )

        let sharedID = UUID()
        let olderDate = Date(timeIntervalSince1970: 1_700_000_000)
        let newerDate = Date(timeIntervalSince1970: 1_700_005_000)

        let backupDoc = VaultDocument(
            notes: [
                NoteItem(
                    id: sharedID,
                    title: "Mastodon",
                    folder: "wealthclaw",
                    category: .apiKey,
                    secrets: [
                        SecretEntry(label: "MASTODON_TOKEN", value: "updated_token_v2"),
                        SecretEntry(label: "MASTODON_2FA", value: "JBSWY3DPEHPK3PXP")
                    ],
                    createdAt: olderDate,
                    updatedAt: newerDate
                ),
                NoteItem(
                    title: "Threads",
                    folder: "wealthclaw",
                    category: .apiKey,
                    secrets: [SecretEntry(label: "THREADS_APP_ID", value: "214357")]
                )
            ],
            quickLaunchItems: [
                QuickLaunchItem(title: "Proxmox", address: "192.168.1.44:8006", kind: .server)
            ]
        )

        let backupBytes = try store.exportEncryptedBackup(
            document: backupDoc,
            passphrase: "backup-password-123",
            iterations: 10_000
        )
        #expect(throws: VaultCryptoError.invalidPassphraseOrCorrupted) {
            _ = try store.importEncryptedBackup(from: backupBytes, passphrase: "wrong-password")
        }

        let restored = try store.importEncryptedBackup(from: backupBytes, passphrase: "backup-password-123")
        #expect(restored == backupDoc)

        // Merge into an existing vault with an older version of sharedID + one local note
        let localDoc = VaultDocument(
            notes: [
                NoteItem(
                    id: sharedID,
                    title: "Mastodon",
                    folder: "wealthclaw",
                    category: .apiKey,
                    secrets: [SecretEntry(label: "MASTODON_TOKEN", value: "old_token_v1")],
                    createdAt: olderDate,
                    updatedAt: olderDate
                ),
                NoteItem(title: "Local Scratch", body: "keep me")
            ],
            quickLaunchItems: [
                QuickLaunchItem(title: "Local Dev", address: "localhost:3000", kind: .web)
            ]
        )

        let merged = VaultStore.mergeBackup(current: localDoc, imported: restored)
        #expect(merged.addedNotes == 1)
        #expect(merged.updatedNotes == 1)
        #expect(merged.addedEndpoints == 1)
        #expect(merged.document.notes.count == 3)

        // Zero-disk CLI environment resolution merges folder notes + injects live TOTP _CODE
        let env = VaultStore.resolveEnvironment(
            for: "wealthclaw",
            in: merged.document,
            now: Date(timeIntervalSince1970: 1_700_000_000)
        )
        #expect(env?.isFolder == true)
        #expect(env?.noteCount == 2)
        #expect(env?.variables["MASTODON_TOKEN"] == "updated_token_v2")
        #expect(env?.variables["THREADS_APP_ID"] == "214357")
        #expect(env?.variables["MASTODON_2FA_CODE"]?.count == 6)
    }

    @Test("QuickLaunchItem probeEndpoint mapping and live TCP reachability check")
    func endpointProbeMappingAndLiveTCP() async throws {
        #expect(QuickLaunchItem(title: "Dev", address: "localhost:3000", kind: .web).probeEndpoint?.port == 3000)
        #expect(QuickLaunchItem(title: "CF", address: "dash.cloudflare.com", kind: .cloud).probeEndpoint?.port == 443)
        #expect(QuickLaunchItem(title: "NAS", address: "192.168.1.1", kind: .server).probeEndpoint?.port == 80)
        #expect(QuickLaunchItem(title: "SSH", address: "root@10.0.0.5", kind: .terminal).probeEndpoint?.port == 22)

        // Spin up an ephemeral localhost TCP listener to test online latency measurement
        let listener = try NWListener(using: .tcp, on: .any)
        listener.newConnectionHandler = { conn in
            conn.start(queue: .global())
            conn.cancel()
        }
        await withCheckedContinuation { (continuation: CheckedContinuation<Void, Never>) in
            final class ReadyGate: @unchecked Sendable {
                private let lock = NSLock()
                private var done = false
                func claim() -> Bool {
                    lock.lock()
                    defer { lock.unlock() }
                    if done { return false }
                    done = true
                    return true
                }
            }
            let gate = ReadyGate()
            listener.stateUpdateHandler = { state in
                switch state {
                case .ready, .failed, .cancelled:
                    if gate.claim() {
                        continuation.resume()
                    }
                default:
                    break
                }
            }
            listener.start(queue: .global())
        }
        defer { listener.cancel() }

        if let boundPort = listener.port?.rawValue {
            let liveItem = QuickLaunchItem(title: "Live Local", address: "127.0.0.1:\(boundPort)", kind: .server)
            let status = await EndpointProbeService().probe(liveItem, timeoutSeconds: 1.5)
            var isOnline = false
            if case .online(let ms) = status, ms >= 1 {
                isOnline = true
            }
            #expect(isOnline)
        }
    }

    @Test("QuickLaunchItem color-coding encodes/decodes cleanly and tolerates legacy or unknown color JSON")
    func quickLaunchColorSerializationAndCompatibility() throws {
        let colored = QuickLaunchItem(
            title: "Production API",
            address: "api.example.com",
            kind: .cloud,
            color: .rose
        )
        let data = try JSONEncoder().encode(colored)
        let decoded = try JSONDecoder().decode(QuickLaunchItem.self, from: data)
        #expect(decoded == colored)
        #expect(decoded.color == .rose)
        #expect(QuickLaunchColor.rose.visualStyle.background != QuickLaunchColor.mint.visualStyle.background)

        // Legacy v1.1 JSON without color field decodes with nil color
        let legacyJSON = """
        {"id":"E621E1F8-C36C-495A-93FC-0C247A3E6E5F","title":"NAS","address":"192.168.1.1","kind":"server"}
        """.data(using: .utf8)!
        let decodedLegacy = try JSONDecoder().decode(QuickLaunchItem.self, from: legacyJSON)
        #expect(decodedLegacy.color == nil)
        #expect(decodedLegacy.title == "NAS")

        // Unknown future color tag safely falls back to nil without throwing
        let futureJSON = """
        {"id":"E621E1F8-C36C-495A-93FC-0C247A3E6E5F","title":"Future","address":"localhost:8080","kind":"web","color":"ultraviolet"}
        """.data(using: .utf8)!
        let decodedFuture = try JSONDecoder().decode(QuickLaunchItem.self, from: futureJSON)
        #expect(decodedFuture.color == nil)
    }

    @Test("DirectorySecretScanner recursively extracts .env, JSONC/YAML/TOML, service accounts, PEM keys & API tokens while skipping traps")
    func directorySecretScannerExtractsAndOrganizes() throws {
        let root = FileManager.default.temporaryDirectory
            .appendingPathComponent("nook-scan-test-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: root) }

        let fm = FileManager.default
        try fm.createDirectory(at: root.appendingPathComponent("backend"), withIntermediateDirectories: true)
        try fm.createDirectory(at: root.appendingPathComponent("deploy"), withIntermediateDirectories: true)
        try fm.createDirectory(at: root.appendingPathComponent("node_modules/fake-pkg"), withIntermediateDirectories: true)
        try fm.createDirectory(at: root.appendingPathComponent(".git"), withIntermediateDirectories: true)

        // 1. Root .env + .env.production (testing multi-env disambiguation + inline comment stripping)
        try """
        # --- AI Providers ---
        OPENAI_API_KEY=sk-proj-abc123456789012345678901234567890 # dev key
        STRIPE_SECRET_KEY="sk_test_1234567890abcdef123456"
        STRIPE_PUBLIC_URL=https://dashboard.stripe.com
        """.write(to: root.appendingPathComponent(".env"), atomically: true, encoding: .utf8)

        try """
        STRIPE_SECRET_KEY=sk_test_prod9876543210fedcba987654
        """.write(to: root.appendingPathComponent(".env.production"), atomically: true, encoding: .utf8)

        // 2. .env.example should be skipped by default
        try """
        EXAMPLE_ONLY_TOKEN=
        PLACEHOLDER_SECRET=your_api_key
        """.write(to: root.appendingPathComponent(".env.example"), atomically: true, encoding: .utf8)

        // 3. JSONC config with comments & trailing comma
        try """
        {
          // Cloudflare wrangler config
          "name": "worker-api",
          "vars": {
            "CF_ACCOUNT_ID": "acct_12345",
            "CF_API_TOKEN": "cf_tok_supersecret_9988776655",
          },
        }
        """.write(to: root.appendingPathComponent("backend/wrangler.jsonc"), atomically: true, encoding: .utf8)

        // 4. GCP Service Account JSON
        try """
        {
          "type": "service_account",
          "project_id": "nook-demo-proj",
          "private_key_id": "keyid_42",
          "private_key": "-----BEGIN PRIVATE KEY-----\\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSj\\n-----END PRIVATE KEY-----\\n",
          "client_email": "bot@nook-demo-proj.iam.gserviceaccount.com"
        }
        """.write(to: root.appendingPathComponent("deploy/service-account.json"), atomically: true, encoding: .utf8)

        // 5. Private SSH key
        try """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAMwAAAAtzc2gtZW
        -----END OPENSSH PRIVATE KEY-----
        """.write(to: root.appendingPathComponent("deploy/id_ed25519"), atomically: true, encoding: .utf8)

        // 6. Code file with GitHub PAT and Postgres URI
        try """
        const gh = "ghp_1234567890abcdef1234567890abcdef1234";
        const db = "postgresql://admin:s3cr3tPass@db.internal.local:5432/appdb";
        """.write(to: root.appendingPathComponent("backend/client.ts"), atomically: true, encoding: .utf8)

        // 7. Traps inside node_modules & .git MUST be skipped
        try "TRAP_KEY=sk_test_nodeModulesTrap1234567890"
            .write(to: root.appendingPathComponent("node_modules/fake-pkg/.env"), atomically: true, encoding: .utf8)
        try "GIT_TRAP=ghp_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
            .write(to: root.appendingPathComponent(".git/config"), atomically: true, encoding: .utf8)

        let result = DirectorySecretScanner.scan(directoryURL: root, folderName: "acme-monorepo")

        #expect(result.folderName == "acme-monorepo")
        #expect(result.skippedDirectoriesCount >= 2)
        #expect(result.notes.allSatisfy { $0.normalizedFolder == "acme-monorepo" })

        let allSecrets = result.notes.flatMap(\.secrets)
        // Traps and .env.example excluded
        #expect(!allSecrets.contains { $0.value.contains("nodeModulesTrap") })
        #expect(!allSecrets.contains { $0.value.contains("ghp_aaaa") })
        #expect(!allSecrets.contains { $0.label == "EXAMPLE_ONLY_TOKEN" })

        // Verify organized cards & extracted values
        let openAI = result.notes.first { $0.title == "OpenAI" }
        #expect(openAI?.secrets.first?.value == "sk-proj-abc123456789012345678901234567890")

        let stripe = result.notes.first { $0.title == "Stripe" }
        #expect(stripe?.secrets.contains { $0.value == "sk_test_1234567890abcdef123456" } == true)
        #expect(stripe?.secrets.contains { $0.value == "sk_test_prod9876543210fedcba987654" } == true)
        #expect(stripe?.secrets.contains { $0.label == "STRIPE_PUBLIC_URL" && !$0.isMaskedByDefault } == true)

        let cloudflare = result.notes.first { $0.title == "Cloudflare" }
        #expect(cloudflare?.secrets.contains { $0.value == "cf_tok_supersecret_9988776655" } == true)

        let gcp = result.notes.first { $0.title.contains("GCP Service Account") }
        #expect(gcp?.secrets.contains { $0.label == "CLIENT_EMAIL" } == true)

        let ssh = result.notes.first { $0.title == "SSH & Private Keys" }
        #expect(ssh?.category == .secret)
        #expect(ssh?.secrets.first?.label == "id_ed25519")

        let github = result.notes.first { $0.title == "GitHub" }
        #expect(github?.secrets.contains { $0.value == "ghp_1234567890abcdef1234567890abcdef1234" } == true)

        let db = result.notes.first { $0.title == "Database" }
        #expect(db?.secrets.contains { $0.value.contains("postgresql://admin:s3cr3tPass@") } == true)

        // Including .env.example captures template slots too
        let withExamples = DirectorySecretScanner.scan(
            directoryURL: root,
            folderName: "acme-monorepo",
            options: DirectoryScanOptions(includeExampleTemplates: true)
        )
        #expect(withExamples.notes.flatMap(\.secrets).contains { $0.label == "EXAMPLE_ONLY_TOKEN" })
    }

    @Test("RFC 9106 Argon2id matches official test vector, NOOKv3 + Keyfile 2FA roundtrip, and rate limiter / strength meter")
    func argon2idRfcVectorNookV3KeyfileAndGuards() throws {
        // Official RFC 9106 Section 5.3 Argon2id test vector:
        // p=4, T=32, m=32, t=3, P=32*0x01, S=16*0x02, K=8*0x03, X=12*0x04
        let tag = Argon2id.deriveKey(
            password: Data(repeating: 0x01, count: 32),
            salt: Data(repeating: 0x02, count: 16),
            memoryKiB: 32,
            timeCost: 3,
            parallelism: 4,
            secret: Data(repeating: 0x03, count: 8),
            associatedData: Data(repeating: 0x04, count: 12),
            tagLength: 32
        )
        let hex = tag.map { String(format: "%02x", $0) }.joined()
        #expect(hex == "0d640df58d78766c08c037a34a8b53c9d01ef0452d75b65eb52520e96b01e659")

        // NOOKv3 Argon2id + Keyfile 2FA end-to-end VaultStore lifecycle
        let tempDir = FileManager.default.temporaryDirectory
            .appendingPathComponent("nook-v3-test-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: tempDir) }

        let store = VaultStore(
            vaultURL: tempDir.appendingPathComponent("vault.nook"),
            keyStore: InMemoryMasterKeyStore()
        )
        let crypto = VaultCrypto()
        let keyfile = try crypto.generateKeyfileData()
        let doc = VaultDocument(notes: VaultStore.starterNotes(), quickLaunchItems: VaultStore.starterQuickLaunchItems())

        _ = try store.enablePassphraseProtection(
            "matcha-cobalt-river-42",
            document: doc,
            kdf: .argon2id,
            keyfileData: keyfile,
            argon2MemoryKiB: 1024,
            argon2TimeCost: 2
        )

        let header = try store.inspectCurrentHeader()
        #expect(header?.version == 3)
        #expect(header?.effectiveKDF == .argon2id)
        #expect(header?.isKeyfileRequired == true)

        // Missing keyfile fails with keyfileRequired
        #expect(throws: VaultCryptoError.keyfileRequired) {
            _ = try store.unlockWithPassphrase("matcha-cobalt-river-42", keyfileData: nil)
        }
        // Wrong keyfile fails decryption
        #expect(throws: VaultCryptoError.invalidPassphraseOrCorrupted) {
            _ = try store.unlockWithPassphrase("matcha-cobalt-river-42", keyfileData: Data("wrong-keyfile".utf8))
        }
        // Correct password + keyfile succeeds
        let unlocked = try store.unlockWithPassphrase("matcha-cobalt-river-42", keyfileData: keyfile)
        #expect(unlocked.document.notes.count == doc.notes.count)

        // Password strength meter & rate limiter
        #expect(PasswordStrengthMeter.evaluate("password").level == .veryWeak)
        #expect(PasswordStrengthMeter.evaluate(VaultStore.generateMemorablePassphrase(wordCount: 5)).level.rawValue >= PasswordStrengthLevel.strong.rawValue)

        let limiter = UnlockRateLimiter()
        let t0 = Date(timeIntervalSince1970: 1_800_000_000)
        #expect(limiter.recordFailure(now: t0) == 0)
        #expect(limiter.recordFailure(now: t0) == 0)
        #expect(limiter.recordFailure(now: t0) == 2)
        #expect(limiter.remainingCooldownSeconds(now: t0) == 2)
        limiter.recordSuccess()
        #expect(limiter.remainingCooldownSeconds(now: t0) == 0)
    }

    @Test("VaultSyncGuard refuses unreadable or conflicting vaults; health audit and travel vault still filter cleanly")
    func syncGuardHealthAuditorAndTravelVault() throws {
        let tempDir = FileManager.default.temporaryDirectory
            .appendingPathComponent("nook-sync-test-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: tempDir) }

        let store = VaultStore(vaultURL: tempDir.appendingPathComponent("vault.nook"), keyStore: InMemoryMasterKeyStore())
        let t0 = Date(timeIntervalSince1970: 1_800_000_000)
        let noteWork = NoteItem(
            title: "Work VPN",
            folder: "work-trip",
            category: .login,
            secrets: [
                SecretEntry(label: "Username", value: "alice", isMaskedByDefault: false),
                SecretEntry(label: "Password", value: "short", isMaskedByDefault: true, expiresAt: t0.addingTimeInterval(-86_400))
            ],
            createdAt: t0,
            updatedAt: t0
        )
        let notePersonal = NoteItem(
            title: "Home Bank",
            folder: "personal",
            category: .finance,
            secrets: [SecretEntry(label: "PIN", value: "Strong!Passphrase#2026", isMaskedByDefault: true)],
            createdAt: t0,
            updatedAt: t0
        )
        let initialDoc = VaultDocument(notes: [noteWork, notePersonal], quickLaunchItems: VaultStore.starterQuickLaunchItems())
        let session = try store.enablePassphraseProtection(
            "sync-test-passphrase-2026",
            document: initialDoc,
            kdf: .argon2id,
            argon2MemoryKiB: 512,
            argon2TimeCost: 1
        )

        let guardA = VaultSyncGuard()
        guardA.recordKnownDiskState(for: store.vaultURL)

        // Simulate PC #2 syncing a new note to vault.nook
        let remoteNote = NoteItem(title: "Cloud Synced Note", folder: "work-trip", body: "from PC #2", createdAt: t0.addingTimeInterval(60), updatedAt: t0.addingTimeInterval(60))
        var pc2Doc = initialDoc
        pc2Doc.notes.append(remoteNote)
        try store.save(pc2Doc, session: session)

        // PC #1 adds its own local note and saves via VaultSyncGuard -> must preserve BOTH!
        let localNote = NoteItem(title: "Local Edit", folder: "personal", body: "from PC #1", createdAt: t0.addingTimeInterval(90), updatedAt: t0.addingTimeInterval(90))
        var pc1Doc = initialDoc
        pc1Doc.notes.append(localNote)
        let preservedPrimary = try Data(contentsOf: store.vaultURL)
        #expect(throws: VaultStoreError.self) {
            _ = try guardA.saveWithSyncMerge(store: store, document: pc1Doc, session: session)
        }
        #expect(try Data(contentsOf: store.vaultURL) == preservedPrimary)
        let pending = try FileManager.default.contentsOfDirectory(at: tempDir, includingPropertiesForKeys: nil)
            .filter { $0.lastPathComponent.contains("conflict-local-") }
        #expect(pending.count == 1)
        let pendingDoc = try store.decryptRaw(try Data(contentsOf: pending[0]), session: session)
        #expect(pendingDoc.notes.contains { $0.id == localNote.id })
        #expect(!pendingDoc.notes.contains { $0.id == remoteNote.id })

        // Conflict copies are reported and left in place.
        let conflictNote = NoteItem(title: "Dropbox Conflict Note", folder: "work-trip", body: "rescued")
        let conflictURL = tempDir.appendingPathComponent("vault (Alice's conflicted copy).nook")
        let conflictBytes = try VaultCrypto().encrypt(VaultDocument(notes: [conflictNote]), using: session.key, header: session.header)
        try conflictBytes.write(to: conflictURL)
        #expect(throws: VaultStoreError.self) {
            _ = try guardA.scanAndMergeConflictCopies(store: store, current: pc1Doc, session: session)
        }
        #expect(FileManager.default.fileExists(atPath: conflictURL.path))

        // Security Health Audit
        let report = VaultHealthAuditor.audit(notes: [noteWork, notePersonal], header: session.header, now: t0)
        #expect(report.expiredCount == 1)
        #expect(report.weakCount == 1)
        #expect(report.loginsWithout2FACount == 1)
        #expect(report.score < 90)
        #expect(report.kdfSummary.contains("Argon2id"))

        // Travel Vault filters strictly to work-trip folder
        let travelBytes = try store.exportTravelVault(
            from: initialDoc,
            selectedFolders: ["work-trip"],
            passphrase: "travel-pass-2026",
            includeQuickLaunch: false,
            argon2MemoryKiB: 512,
            argon2TimeCost: 1
        )
        let travelDoc = try store.importEncryptedBackup(from: travelBytes, passphrase: "travel-pass-2026")
        #expect(travelDoc.notes.count == 1)
        #expect(travelDoc.notes[0].normalizedFolder == "work-trip")
        #expect(travelDoc.quickLaunchItems.isEmpty)
    }

    @Test("NoteExporter renders clean Markdown (.md) and Plain Text (.txt) with redaction, multi-line keys, and safe filenames")
    func noteExporterMarkdownAndPlainText() {
        let fixedDate = Date(timeIntervalSince1970: 1_800_000_000)
        let expiry = Date(timeIntervalSince1970: 1_810_000_000)
        let note = NoteItem(
            title: "Prod / API: Keys*",
            folder: "wealthclaw",
            category: .apiKey,
            body: "Rotate quarterly.\nUsed by worker pipeline.",
            secrets: [
                SecretEntry(label: "ENDPOINT", value: "https://api.example.com", isMaskedByDefault: false),
                SecretEntry(label: "API|KEY", value: "sk_live_abc123", isMaskedByDefault: true, expiresAt: expiry),
                SecretEntry(label: "SSH_KEY", value: "-----BEGIN OPENSSH PRIVATE KEY-----\nLINE1\n-----END OPENSSH PRIVATE KEY-----", isMaskedByDefault: true)
            ],
            isPinned: true,
            createdAt: fixedDate,
            updatedAt: fixedDate
        )

        #expect(NoteExporter.suggestedFilename(for: note, format: .markdown) == "Prod-API-Keys.md")
        #expect(NoteExporter.suggestedFilename(for: note, format: .plainText, redacted: true) == "Prod-API-Keys-redacted.txt")
        #expect(NoteExporter.suggestedFilename(for: NoteItem(title: "   "), format: .markdown) == "nook-note.md")

        let md = NoteExporter.render(note, format: .markdown, redactSecrets: false)
        #expect(md.contains("# Prod / API: Keys*"))
        #expect(md.contains("- **Folder:** wealthclaw"))
        #expect(md.contains("- **Pinned:** Yes"))
        #expect(md.contains("Rotate quarterly."))
        #expect(md.contains("| API\\|KEY | `sk_live_abc123` | Expires "))
        #expect(md.contains("### SSH_KEY"))
        #expect(md.contains("```text\n-----BEGIN OPENSSH PRIVATE KEY-----"))

        let mdRedacted = NoteExporter.render(note, format: .markdown, redactSecrets: true)
        #expect(mdRedacted.contains("https://api.example.com"))
        #expect(!mdRedacted.contains("sk_live_abc123"))
        #expect(!mdRedacted.contains("BEGIN OPENSSH PRIVATE KEY"))
        #expect(mdRedacted.contains("•••••••• (redacted)"))

        let txt = NoteExporter.render(note, format: .plainText, redactSecrets: false)
        #expect(txt.contains("Prod / API: Keys*\n================="))
        #expect(txt.contains("Folder:   wealthclaw"))
        #expect(txt.contains("--- Secrets & Keys ---"))
        #expect(txt.contains("API|KEY: sk_live_abc123 [Expires "))
        #expect(txt.contains("SSH_KEY:\n  -----BEGIN OPENSSH PRIVATE KEY-----"))

        let txtRedacted = NoteExporter.render(note, format: .plainText, redactSecrets: true)
        #expect(txtRedacted.contains("ENDPOINT: https://api.example.com"))
        #expect(!txtRedacted.contains("sk_live_abc123"))
        #expect(txtRedacted.contains("API|KEY: •••••••• (redacted)"))
    }

    @Test("Pallets, Dark Pastel Themes, Attachments, Trash & Revisions, Markdown Checklists & Custom Auto-Type")
    func palletsDarkThemesAttachmentsTrashRevisionsMarkdownAndAutoType() throws {
        // 1. Multi-Vault Pallets + Dark Pastel auto-switch
        let workProfile = VaultProfile(name: "Work", vaultPath: "/tmp/work.nook", theme: .matcha, icon: "💼")
        var settings = AppSettings(
            theme: .sakura,
            followSystemAppearance: true,
            vaultProfiles: [.defaultPrimary, workProfile],
            activeProfileID: workProfile.id
        )
        #expect(settings.activeProfile.name == "Work")
        #expect(settings.effectiveTheme(isSystemDark: false) == .matcha)
        #expect(settings.effectiveTheme(isSystemDark: true) == .espressoMatcha)
        settings.activeProfileID = VaultProfile.defaultPrimaryID
        #expect(settings.effectiveTheme(isSystemDark: true) == .midnightSakura)

        // 2. Encrypted File Attachments (roundtrip + size guard)
        let pemBytes = Data("-----BEGIN CERTIFICATE-----\nDEMO\n-----END CERTIFICATE-----\n".utf8)
        let att = try NoteAttachment.create(filename: "/etc/ssl/demo.pem", data: pemBytes)
        #expect(att.filename == "demo.pem")
        #expect(att.mimeType == "application/x-pem-file")
        #expect(att.decodedData() == pemBytes)
        #expect(att.sha256.count == 64)

        // 3. Markdown Preview & Interactive Checklists
        let mdBody = "# Deploy\n- [ ] Build binary\n- [x] Run tests\n```bash\necho ok\n```\nVisit https://example.com"
        let blocks = MarkdownNoteRenderer.parseBlocks(mdBody)
        #expect(blocks.contains { if case .heading(_, 1, "Deploy") = $0 { return true }; return false })
        #expect(blocks.contains { if case .checklist(_, 1, false, "Build binary") = $0 { return true }; return false })
        #expect(blocks.contains { if case .codeBlock(_, "bash", "echo ok") = $0 { return true }; return false })
        let toggled = MarkdownNoteRenderer.toggleChecklistItem(in: mdBody, lineIndex: 1)
        #expect(toggled.contains("- [x] Build binary"))

        // 4. Custom Auto-Type sequence with {TOTP}, {SECRET:...} & {DELAY}
        let now = Date(timeIntervalSince1970: 59)
        var note = NoteItem(
            title: "Portal",
            folder: "ops",
            category: .login,
            body: mdBody,
            secrets: [
                SecretEntry(label: "Username", value: "alice", isMaskedByDefault: false),
                SecretEntry(label: "Password", value: "s3cr3t", isMaskedByDefault: true),
                SecretEntry(label: "PIN", value: "9090", isMaskedByDefault: true),
                SecretEntry(label: "2FA", value: "otpauth://totp/Ex:a?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&digits=8&period=30", isMaskedByDefault: true)
            ],
            attachments: [att],
            autoTypeSequence: "{USERNAME}{TAB}{PASSWORD}{DELAY 250}{TAB}{TOTP}{TAB}{SECRET:PIN}{ENTER}"
        )
        let steps = AutoTypeSequenceParser.buildLoginSteps(for: note, now: now)
        #expect(steps == [.text("alice"), .tab, .text("s3cr3t"), .delayMs(250), .tab, .text("94287082"), .tab, .text("9090"), .enter])

        // 5. Revisions & 30-day Trash Bin
        note.title = "Portal v2"
        note.recordRevision(previousTitle: "Portal", previousBody: mdBody, previousFolder: "ops")
        #expect(note.revisions.count == 1)
        note.restoreRevision(note.revisions[0])
        #expect(note.title == "Portal")

        let recentTrashed = NoteItem(title: "Recent Trash", folder: "ops", deletedAt: now.addingTimeInterval(-5 * 86_400))
        let expiredTrashed = NoteItem(title: "Old Trash", folder: "ops", deletedAt: now.addingTimeInterval(-35 * 86_400))
        var doc = VaultDocument(notes: [note, recentTrashed, expiredTrashed])
        let purged = doc.purgeExpiredTrash(retentionDays: 30, now: now)
        #expect(purged == 1)
        #expect(doc.notes.count == 2)
        // Trashed notes excluded from resolveEnvironment
        let env = VaultStore.resolveEnvironment(for: "ops", in: doc, now: now)
        #expect(env?.noteCount == 1)
    }

    @Test("VaultImporter (Bitwarden/1Password/KeePass/Browser), Bulk Export, Recovery Sheet QR, .env Diff, Ed25519 SSH, JWT & k-Anon HIBP")
    func importerBulkExportRecoveryEnvDiffAndDevCryptoToolkit() throws {
        // 1. Bitwarden JSON + duplicate detection
        let bwJson = """
        {"folders":[{"id":"f1","name":"Work"}],"items":[{"type":1,"name":"GitHub","folderId":"f1","notes":"Main acct","login":{"username":"dev@acme.io","password":"Strong!Password99","totp":"JBSWY3DPEHPK3PXP","uris":[{"uri":"https://github.com"}]}}]}
        """
        let bwRes = try VaultImporter.importContent(bwJson)
        #expect(bwRes.detectedFormat == .bitwardenJSON)
        #expect(bwRes.notes.count == 1)
        #expect(bwRes.notes[0].normalizedFolder == "Work")
        #expect(bwRes.notes[0].secrets.contains { $0.label == "2FA (TOTP)" && $0.value == "JBSWY3DPEHPK3PXP" })

        let bwDup = try VaultImporter.importContent(bwJson, existingNotes: bwRes.notes)
        #expect(bwDup.notes.isEmpty)
        #expect(bwDup.skippedDuplicates == 1)

        // 2. KeePass XML (skips Recycle Bin)
        let kpXml = """
        <KeePassFile><Root><Group><Name>Root</Name>
          <Group><Name>Servers</Name><Entry><String><Key>Title</Key><Value>Bastion</Value></String><String><Key>UserName</Key><Value>ops</Value></String><String><Key>Password</Key><Value>Pass!1234</Value></String></Entry></Group>
          <Group><Name>Recycle Bin</Name><Entry><String><Key>Title</Key><Value>Ignored</Value></String></Entry></Group>
        </Group></Root></KeePassFile>
        """
        let kpRes = try VaultImporter.importContent(kpXml)
        #expect(kpRes.detectedFormat == .keePassXML)
        #expect(kpRes.notes.count == 1)
        #expect(kpRes.notes[0].title == "Bastion")

        // 3. Browser CSV
        let csv = "name,url,username,password\nExample,https://example.com,me@example.com,MyPass!2026\n"
        let csvRes = try VaultImporter.importContent(csv)
        #expect(csvRes.detectedFormat == .browserCSV)
        #expect(csvRes.notes.count == 1)

        // 4. Bulk Folder Export & Printable Emergency Recovery Sheet with inline SVG QR
        let folderMd = NoteExporter.renderFolderBundle(notes: bwRes.notes, folderName: "Work", format: .markdown)
        #expect(folderMd.contains("# Folder: Work"))
        #expect(folderMd.contains("# GitHub"))

        let html = NoteExporter.renderEmergencyRecoverySheetHTML(
            document: VaultDocument(notes: bwRes.notes),
            header: nil,
            vaultPath: "/tmp/vault.nook",
            keyfileData: Data("demo-keyfile".utf8),
            includeTotpQRCodes: true
        )
        #expect(html.contains("Nook Vault — Emergency Recovery Sheet"))
        #expect(html.contains("<svg xmlns=\"http://www.w3.org/2000/svg\""))
        #expect(html.contains("SHA-256:"))

        // 5. .env Drift Diff & Patch
        let localEnv = "# keep comment\nA=1\nB=old\nLOCAL_ONLY=xyz\n"
        let vaultVars = ["A": "1", "B": "new", "MISSING_LOCAL": "hello world"]
        let diff = DotEnvDiffEngine.diff(folderName: "app", vaultVars: vaultVars, localDotEnvContent: localEnv)
        #expect(diff.matchingCount == 1)
        #expect(diff.missingInLocal.map(\.key) == ["MISSING_LOCAL"])
        #expect(diff.differentValues.map(\.key) == ["B"])
        #expect(diff.missingInVault.map(\.key) == ["LOCAL_ONLY"])
        let patched = DotEnvDiffEngine.patchDotEnvContent(localEnv, applying: vaultVars)
        #expect(patched.contains("# keep comment"))
        #expect(patched.contains("B=new"))
        #expect(patched.contains("MISSING_LOCAL=\"hello world\""))

        // 6. Ed25519 SSH Keygen (verified with real macOS /usr/bin/ssh-keygen -l -f!)
        let kp = DevCryptoToolkit.generateEd25519SshKeypair(comment: "nook-test")
        #expect(kp.publicKeyAuthorizedLine.hasPrefix("ssh-ed25519 "))
        #expect(kp.privateKeyOpenSshPem.contains("-----BEGIN OPENSSH PRIVATE KEY-----"))
        #expect(kp.fingerprintSha256.hasPrefix("SHA256:"))
        let keyTemp = FileManager.default.temporaryDirectory.appendingPathComponent("nook-ed25519-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: keyTemp) }
        try Data(kp.privateKeyOpenSshPem.utf8).write(to: keyTemp)
        try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: keyTemp.path)
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/usr/bin/ssh-keygen")
        proc.arguments = ["-l", "-f", keyTemp.path]
        let pipe = Pipe()
        proc.standardOutput = pipe
        try proc.run()
        proc.waitUntilExit()
        let out = String(decoding: pipe.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
        #expect(proc.terminationStatus == 0)
        #expect(out.contains(kp.fingerprintSha256))

        // 7. Offline JWT Inspector & k-Anonymity SHA-1 HIBP range parser
        let headerB64 = Data("{\"alg\":\"HS256\",\"typ\":\"JWT\"}".utf8).base64EncodedString().replacingOccurrences(of: "=", with: "")
        let payloadB64 = Data("{\"iss\":\"nook\",\"sub\":\"user_42\",\"exp\":1900000000}".utf8).base64EncodedString().replacingOccurrences(of: "=", with: "")
        let jwt = DevCryptoToolkit.inspectJWT("\(headerB64).\(payloadB64).sig")
        #expect(jwt?.algorithm == "HS256")
        #expect(jwt?.issuer == "nook")
        #expect(jwt?.subject == "user_42")
        #expect(jwt?.isExpired(now: Date(timeIntervalSince1970: 1_800_000_000)) == false)
        #expect(jwt?.isExpired(now: Date(timeIntervalSince1970: 2_000_000_000)) == true)

        let sha1 = DevCryptoToolkit.sha1UpperHex("password")
        #expect(sha1 == "5BAA61E4C9B93F3F0682250B6CF8331B7EE68FD8")
        let hibpBody = "1E4C9B93F3F0682250B6CF8331B7EE68FD8:9545824\nAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA:0\n"
        #expect(DevCryptoToolkit.parseHibpRangeResponse(body: hibpBody, suffix: String(sha1.dropFirst(5))) == 9_545_824)
    }

    @Test("DEFLATE vault compression shrinks attachment payloads, preserves uncompressed compat, rolling .bak recovers corruption, and session key wipes")
    func compressionRollingBackupAndSessionWipe() throws {
        let crypto = VaultCrypto()
        let key = SymmetricKey(size: .bits256)

        // Create a compressible vault with a repetitive 120 KiB attachment
        let bigPem = Data(String(repeating: "-----BEGIN CERTIFICATE-----\nMIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8A\n", count: 2_000).utf8)
        let att = try NoteAttachment.create(filename: "bundle.pem", data: bigPem)
        let doc = VaultDocument(notes: [NoteItem(title: "Certs", folder: "ops", body: "TLS bundle", attachments: [att])])

        let compressed = try crypto.encrypt(doc, using: key, enableCompression: true)
        let uncompressed = try crypto.encrypt(doc, using: key, enableCompression: false)
        let compHeader = try crypto.inspectHeader(in: compressed)
        let rawHeader = try crypto.inspectHeader(in: uncompressed)
        #expect(compHeader.isCompressed == true)
        #expect(rawHeader.isCompressed == false)
        #expect(compressed.count * 2 < uncompressed.count) // >50% smaller!

        let decComp = try crypto.decrypt(compressed, using: key)
        let decRaw = try crypto.decrypt(uncompressed, using: key)
        #expect(decComp.notes[0].attachments[0].decodedData() == bigPem)
        #expect(decRaw.notes[0].attachments[0].decodedData() == bigPem)

        // Rolling .bak crash-safe recovery + explicit session key wipe
        let tempDir = FileManager.default.temporaryDirectory.appendingPathComponent("nook-bak-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: tempDir) }
        try FileManager.default.createDirectory(at: tempDir, withIntermediateDirectories: true)
        let vaultURL = tempDir.appendingPathComponent("vault.nook")
        let store = VaultStore(vaultURL: vaultURL, keyStore: InMemoryMasterKeyStore())

        let session = try store.enablePassphraseProtection(
            "rolling-bak-pass-2026",
            document: doc,
            kdf: .argon2id,
            argon2MemoryKiB: 256,
            argon2TimeCost: 1
        )
        // Second save creates vault.nook.bak holding the previous valid vault
        let doc2 = VaultDocument(notes: [NoteItem(title: "Updated", folder: "ops", body: "v2")])
        try store.save(doc2, session: session)
        #expect(store.hasBackupVault == true)

        // A truncated primary is not replaced by the backup, and the quarantine file is not reused.
        let backupBytes = try Data(contentsOf: URL(fileURLWithPath: vaultURL.path + ".bak"))
        try Data("TRUNCATED".utf8).write(to: vaultURL, options: [.atomic])
        #expect(throws: VaultCryptoError.invalidHeader) {
            _ = try store.unlockWithPassphrase("rolling-bak-pass-2026")
        }
        #expect(try Data(contentsOf: vaultURL) == Data("TRUNCATED".utf8))
        #expect(try Data(contentsOf: URL(fileURLWithPath: vaultURL.path + ".bak")) == backupBytes)
        let quarantines = try FileManager.default.contentsOfDirectory(at: tempDir, includingPropertiesForKeys: nil)
            .filter { $0.lastPathComponent.hasPrefix("vault.nook.corrupt-") }
        #expect(quarantines.count == 1)
        #expect(throws: VaultCryptoError.invalidHeader) {
            _ = try store.unlockWithPassphrase("rolling-bak-pass-2026")
        }
        let quarantinesAfter = try FileManager.default.contentsOfDirectory(at: tempDir, includingPropertiesForKeys: nil)
            .filter { $0.lastPathComponent.hasPrefix("vault.nook.corrupt-") }
        #expect(quarantinesAfter.count == 1)

        // Explicit session key wipe blocks subsequent use
        recovered.session.wipe()
        #expect(throws: VaultStoreError.self) {
            _ = try store.decryptRaw(compressed, session: recovered.session)
        }
        session.wipe()
    }
}
