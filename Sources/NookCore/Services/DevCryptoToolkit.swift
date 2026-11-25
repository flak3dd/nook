import CryptoKit
import Foundation

/// Generated Ed25519 SSH keypair formatted as standard OpenSSH PEM + authorized_keys + SHA256 fingerprint.
public struct SshKeypairResult: Equatable, Sendable {
    public let comment: String
    public let publicKeyAuthorizedLine: String
    public let privateKeyOpenSshPem: String
    public let fingerprintSha256: String

    public init(
        comment: String,
        publicKeyAuthorizedLine: String,
        privateKeyOpenSshPem: String,
        fingerprintSha256: String
    ) {
        self.comment = comment
        self.publicKeyAuthorizedLine = publicKeyAuthorizedLine
        self.privateKeyOpenSshPem = privateKeyOpenSshPem
        self.fingerprintSha256 = fingerprintSha256
    }
}

/// Offline decoded JWT header & payload claims.
public struct JwtInspectionResult: Equatable, Sendable {
    public let algorithm: String
    public let tokenType: String?
    public let keyId: String?
    public let issuer: String?
    public let subject: String?
    public let audience: String?
    public let issuedAt: Date?
    public let notBefore: Date?
    public let expiresAt: Date?
    public let headerJson: String
    public let payloadJson: String

    public func isExpired(now: Date = Date()) -> Bool {
        guard let expiresAt else { return false }
        return expiresAt <= now
    }

    public func expirySummary(now: Date = Date()) -> String {
        guard let expiresAt else { return "No expiration (exp) claim" }
        let delta = expiresAt.timeIntervalSince(now)
        if delta <= 0 {
            let daysAgo = Int(abs(delta) / 86_400)
            return daysAgo > 0 ? "Expired \(daysAgo)d ago" : "Expired"
        }
        let days = Int(delta / 86_400)
        if days > 0 { return "Valid (\(days)d remaining)" }
        let hours = Int(delta / 3_600)
        if hours > 0 { return "Valid (\(hours)h remaining)" }
        let mins = max(1, Int(delta / 60))
        return "Valid (\(mins)m remaining)"
    }
}

/// Result of checking a secret via k-Anonymity SHA-1 prefix lookup (never sends plaintext passwords).
public struct BreachCheckFinding: Identifiable, Equatable, Sendable {
    public var id: String { "\(noteID.uuidString):\(secretID.uuidString)" }
    public let noteID: UUID
    public let noteTitle: String
    public let secretID: UUID
    public let secretLabel: String
    public let breachCount: Int
}

/// One label→value row of a starter-card template for a given note category.
public struct TemplateAssignment: Equatable, Sendable {
    public let label: String
    public let value: String
    public let masked: Bool

    public init(label: String, value: String, masked: Bool) {
        self.label = label
        self.value = value
        self.masked = masked
    }
}

/// Built-in zero-dependency developer cryptography toolkit: Ed25519 SSH keygen, offline JWT inspector, and k-Anonymity breach check.
public enum DevCryptoToolkit {

    // MARK: - Ed25519 SSH Keypair Generator

    public static func generateEd25519SshKeypair(comment: String = "nook-vault") -> SshKeypairResult {
        let priv = Curve25519.Signing.PrivateKey()
        return formatEd25519SshKeypair(
            seed32: priv.rawRepresentation,
            publicKey32: priv.publicKey.rawRepresentation,
            comment: comment
        )
    }

    /// Deterministic formatter for testing & cross-platform verification.
    public static func formatEd25519SshKeypair(
        seed32: Data,
        publicKey32: Data,
        comment: String = "nook-vault",
        checkInt: UInt32? = nil
    ) -> SshKeypairResult {
        let cleanComment = comment.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? "nook-vault" : comment.trimmingCharacters(in: .whitespacesAndNewlines)

        // OpenSSH public key blob: string("ssh-ed25519") + string(pub32)
        var pubBlob = Data()
        appendSshString(&pubBlob, Data("ssh-ed25519".utf8))
        appendSshString(&pubBlob, publicKey32)

        let pubBase64 = pubBlob.base64EncodedString()
        let pubLine = "ssh-ed25519 \(pubBase64) \(cleanComment)"

        let fpDigest = Data(SHA256.hash(data: pubBlob))
        let fpB64 = fpDigest.base64EncodedString().replacingOccurrences(of: "=", with: "")
        let fingerprint = "SHA256:\(fpB64)"

        // OpenSSH private block
        let check = checkInt ?? UInt32.random(in: 0...UInt32.max)
        var privBlock = Data()
        appendUInt32BE(&privBlock, check)
        appendUInt32BE(&privBlock, check)
        appendSshString(&privBlock, Data("ssh-ed25519".utf8))
        appendSshString(&privBlock, publicKey32)
        var combinedSecret = Data()
        combinedSecret.append(seed32)
        combinedSecret.append(publicKey32)
        appendSshString(&privBlock, combinedSecret)
        appendSshString(&privBlock, Data(cleanComment.utf8))

        var padByte: UInt8 = 1
        while privBlock.count % 8 != 0 {
            privBlock.append(padByte)
            padByte &+= 1
        }

        // OpenSSH key v1 envelope
        var envelope = Data("openssh-key-v1\0".utf8)
        appendSshString(&envelope, Data("none".utf8)) // ciphername
        appendSshString(&envelope, Data("none".utf8)) // kdfname
        appendSshString(&envelope, Data())            // kdfoptions
        appendUInt32BE(&envelope, 1)                  // num keys
        appendSshString(&envelope, pubBlob)
        appendSshString(&envelope, privBlock)

        let wrappedB64 = wrapLines(envelope.base64EncodedString(), width: 70)
        let pem = "-----BEGIN OPENSSH PRIVATE KEY-----\n\(wrappedB64)\n-----END OPENSSH PRIVATE KEY-----\n"

        return SshKeypairResult(
            comment: cleanComment,
            publicKeyAuthorizedLine: pubLine,
            privateKeyOpenSshPem: pem,
            fingerprintSha256: fingerprint
        )
    }

    public static func makeSshKeyNote(
        title: String,
        folder: String? = nil,
        comment: String = "nook-vault"
    ) -> NoteItem {
        let kp = generateEd25519SshKeypair(comment: comment)
        let cleanTitle = title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? "SSH Key (\(kp.comment))" : title.trimmingCharacters(in: .whitespacesAndNewlines)
        return NoteItem(
            title: cleanTitle,
            folder: folder,
            category: .secret,
            body: "Generated Ed25519 SSH keypair inside Nook.\nFingerprint: \(kp.fingerprintSha256)",
            secrets: [
                SecretEntry(label: "FINGERPRINT", value: kp.fingerprintSha256, isMaskedByDefault: false),
                SecretEntry(label: "PUBLIC_KEY", value: kp.publicKeyAuthorizedLine, isMaskedByDefault: false),
                SecretEntry(label: "PRIVATE_KEY", value: kp.privateKeyOpenSshPem, isMaskedByDefault: true)
            ]
        )
    }

    // MARK: - Offline JWT Inspector

    public static func looksLikeJWT(_ raw: String) -> Bool {
        inspectJWT(raw) != nil
    }

    public static func inspectJWT(_ raw: String) -> JwtInspectionResult? {
        var token = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if token.lowercased().hasPrefix("bearer ") {
            token = String(token.dropFirst("bearer ".count)).trimmingCharacters(in: .whitespacesAndNewlines)
        }
        let parts = token.split(separator: ".", omittingEmptySubsequences: false)
        guard parts.count == 3,
              !parts[0].isEmpty, !parts[1].isEmpty,
              let headerData = base64URLDecode(String(parts[0])),
              let payloadData = base64URLDecode(String(parts[1])),
              let headerObj = try? JSONSerialization.jsonObject(with: headerData) as? [String: Any],
              let payloadObj = try? JSONSerialization.jsonObject(with: payloadData) as? [String: Any] else {
            return nil
        }

        let alg = (headerObj["alg"] as? String) ?? "unknown"
        let typ = headerObj["typ"] as? String
        let kid = headerObj["kid"] as? String

        let iss = payloadObj["iss"] as? String
        let sub = payloadObj["sub"] as? String
        let aud: String? = {
            if let s = payloadObj["aud"] as? String { return s }
            if let arr = payloadObj["aud"] as? [String] { return arr.joined(separator: ", ") }
            return nil
        }()

        func numericDate(_ key: String) -> Date? {
            if let d = payloadObj[key] as? Double { return Date(timeIntervalSince1970: d) }
            if let i = payloadObj[key] as? Int { return Date(timeIntervalSince1970: Double(i)) }
            return nil
        }

        let prettyHeader = prettyJSON(headerObj)
        let prettyPayload = prettyJSON(payloadObj)

        return JwtInspectionResult(
            algorithm: alg,
            tokenType: typ,
            keyId: kid,
            issuer: iss,
            subject: sub,
            audience: aud,
            issuedAt: numericDate("iat"),
            notBefore: numericDate("nbf"),
            expiresAt: numericDate("exp"),
            headerJson: prettyHeader,
            payloadJson: prettyPayload
        )
    }

    // MARK: - k-Anonymity SHA-1 Breach Check (HIBP Range API)

    /// Computes uppercase 40-character SHA-1 hex digest locally (only the first 5 characters are ever sent externally).
    public static func sha1UpperHex(_ secret: String) -> String {
        let digest = Insecure.SHA1.hash(data: Data(secret.utf8))
        return digest.map { String(format: "%02X", $0) }.joined()
    }

    /// Parses a HIBP `/range/<prefix>` response body to find the breach count for a 35-char uppercase suffix.
    public static func parseHibpRangeResponse(body: String, suffix: String) -> Int {
        let target = suffix.uppercased()
        for rawLine in body.components(separatedBy: .newlines) {
            let line = rawLine.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !line.isEmpty else { continue }
            let parts = line.split(separator: ":", maxSplits: 1)
            if parts.count == 2 && parts[0].uppercased() == target {
                return Int(parts[1].trimmingCharacters(in: .whitespaces)) ?? 0
            }
        }
        return 0
    }

    /// Queries the HIBP k-Anonymity range API sending ONLY the first 5 hex chars of SHA-1(password).
    public static func checkPasswordBreachCount(_ password: String) async throws -> Int {
        let trimmed = password.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.count >= 4 else { return 0 }
        let fullHash = sha1UpperHex(trimmed)
        let prefix = String(fullHash.prefix(5))
        let suffix = String(fullHash.dropFirst(5))

        guard let url = URL(string: "https://api.pwnedpasswords.com/range/\(prefix)") else { return 0 }
        var req = URLRequest(url: url)
        req.timeoutInterval = 8
        req.setValue("true", forHTTPHeaderField: "Add-Padding")
        req.setValue("Nook-Vault/\(AppSettings.appVersion)", forHTTPHeaderField: "User-Agent")

        let (data, response) = try await URLSession.shared.data(for: req)
        if let http = response as? HTTPURLResponse, http.statusCode != 200 {
            return 0
        }
        let body = String(decoding: data, as: UTF8.self)
        return parseHibpRangeResponse(body: body, suffix: suffix)
    }

    /// Runs opt-in k-Anonymity breach checks across all masked non-TOTP secrets in active notes, deduplicating prefixes.
    public static func checkVaultBreaches(notes: [NoteItem]) async throws -> [BreachCheckFinding] {
        var prefixCache: [String: String] = [:]
        var findings: [BreachCheckFinding] = []

        for note in notes where !note.isTrashed {
            let noteTitle = note.title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? "Untitled Note" : note.title
            for entry in note.secrets where entry.isMaskedByDefault {
                let val = entry.value.trimmingCharacters(in: .whitespacesAndNewlines)
                guard val.count >= 6,
                      !val.contains("\n"),
                      TOTPGenerator.configuration(for: entry) == nil,
                      !looksLikeJWT(val) else { continue }

                let hash = sha1UpperHex(val)
                let prefix = String(hash.prefix(5))
                let suffix = String(hash.dropFirst(5))

                let rangeBody: String
                if let cached = prefixCache[prefix] {
                    rangeBody = cached
                } else {
                    guard let url = URL(string: "https://api.pwnedpasswords.com/range/\(prefix)") else { continue }
                    var req = URLRequest(url: url)
                    req.timeoutInterval = 8
                    req.setValue("true", forHTTPHeaderField: "Add-Padding")
                    req.setValue("Nook-Vault/\(AppSettings.appVersion)", forHTTPHeaderField: "User-Agent")
                    let (data, resp) = try await URLSession.shared.data(for: req)
                    guard (resp as? HTTPURLResponse)?.statusCode == 200 else { continue }
                    rangeBody = String(decoding: data, as: UTF8.self)
                    prefixCache[prefix] = rangeBody
                }

                let count = parseHibpRangeResponse(body: rangeBody, suffix: suffix)
                if count > 0 {
                    findings.append(BreachCheckFinding(
                        noteID: note.id,
                        noteTitle: noteTitle,
                        secretID: entry.id,
                        secretLabel: entry.label,
                        breachCount: count
                    ))
                }
            }
        }
        return findings
    }

    // MARK: - Helpers

    private static func appendUInt32BE(_ data: inout Data, _ value: UInt32) {
        var be = value.bigEndian
        withUnsafeBytes(of: &be) { data.append(contentsOf: $0) }
    }

    private static func appendSshString(_ data: inout Data, _ payload: Data) {
        appendUInt32BE(&data, UInt32(payload.count))
        data.append(payload)
    }

    private static func wrapLines(_ s: String, width: Int) -> String {
        var lines: [String] = []
        var idx = s.startIndex
        while idx < s.endIndex {
            let end = s.index(idx, offsetBy: width, limitedBy: s.endIndex) ?? s.endIndex
            lines.append(String(s[idx..<end]))
            idx = end
        }
        return lines.joined(separator: "\n")
    }

    private static func base64URLDecode(_ input: String) -> Data? {
        var s = input.replacingOccurrences(of: "-", with: "+").replacingOccurrences(of: "_", with: "/")
        let rem = s.count % 4
        if rem > 0 { s += String(repeating: "=", count: 4 - rem) }
        return Data(base64Encoded: s)
    }

    private static func prettyJSON(_ obj: [String: Any]) -> String {
        guard let data = try? JSONSerialization.data(withJSONObject: obj, options: [.prettyPrinted, .sortedKeys]),
              let str = String(data: data, encoding: .utf8) else {
            return "{}"
        }
        return str
    }

    // MARK: - Default Note Templates (One-Click Starter Cards)

    /// Curated starter cards: one hand-tuned example per category so new Nook users can
    /// click a category chip and get a sensible pre-filled template instead of a blank note.
    public static func defaultTemplatesByCategory() -> [NoteCategory: [TemplateAssignment]] {
        [
            .apiKey: [
                TemplateAssignment(label: "API_KEY", value: "sk-live-YourApiKeyHere1234567890", masked: true),
                TemplateAssignment(label: "API_BASE_URL", value: "https://api.example.com/v1", masked: false),
                TemplateAssignment(label: "ORGANIZATION_ID", value: "org_000000000000000000", masked: false)
            ],
            .secret: [
                TemplateAssignment(label: "BEARER_TOKEN", value: "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.your-token-here", masked: true),
                TemplateAssignment(label: "REFRESH_TOKEN", value: "paste-refresh-token-here", masked: true),
                TemplateAssignment(label: "ISSUED_TO", value: "service account or app name", masked: false)
            ],
            .server: [
                TemplateAssignment(label: "HOST", value: "192.168.1.10", masked: false),
                TemplateAssignment(label: "USERNAME", value: "root", masked: false),
                TemplateAssignment(label: "PASSWORD", value: "server-password", masked: true)
            ],
            .finance: [
                TemplateAssignment(label: "SEED_PHRASE", value: "twelve word recovery phrase goes here", masked: true),
                TemplateAssignment(label: "ADDRESS", value: "0xYourPublicAddress0000000000", masked: false)
            ],
            .login: [
                TemplateAssignment(label: "URL", value: "https://example.com/login", masked: false),
                TemplateAssignment(label: "USERNAME", value: "you@example.com", masked: false),
                TemplateAssignment(label: "PASSWORD", value: "your-password-here", masked: true)
            ],
            .note: [
                TemplateAssignment(label: "REFERENCE_LINK", value: "https://", masked: false)
            ]
        ]
    }

    /// True when any populated secret value looks like a real credential (not the template's example text).
    public static func containsSecureRandomKey(_ note: NoteItem) -> Bool {
        let templateMarkers = [
            "YourApiKeyHere", "your-token-here", "paste-refresh-token-here",
            "your-password-here", "example.com", "000000000000000000",
            "twelve word recovery phrase", "0xYourPublicAddress"
        ]
        return note.secrets.contains { entry in
            let trimmed = entry.value.trimmingCharacters(in: .whitespacesAndNewlines)
            guard trimmed.count >= 8 else { return false }
            return !templateMarkers.contains { marker in
                trimmed.localizedCaseInsensitiveContains(marker)
            }
        }
    }

    /// Edits `note` in place so every secret matches the curated template for its category.
    public static func templateAssignments(for note: inout NoteItem) {
        let templates = defaultTemplatesByCategory()[note.category] ?? []
        guard !templates.isEmpty else { return }
        for (idx, entry) in note.secrets.enumerated() {
            guard let match = templates.first(where: {
                $0.label.caseInsensitiveCompare(entry.label) == .orderedSame
            }) else { continue }
            note.secrets[idx].value = match.value
            note.secrets[idx].isMaskedByDefault = match.masked
        }
    }

    /// Builds fresh `SecretEntry` rows from the curated template for a category (used by "New Note from Template").
    public static func starterSecrets(for category: NoteCategory) -> [SecretEntry] {
        (defaultTemplatesByCategory()[category] ?? []).map {
            SecretEntry(label: $0.label, value: $0.value, isMaskedByDefault: $0.masked)
        }
    }
}
