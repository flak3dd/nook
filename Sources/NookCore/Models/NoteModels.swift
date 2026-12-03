import CryptoKit
import Foundation

/// Visual category tag for organizing pastel note cards.
public enum NoteCategory: String, Codable, CaseIterable, Identifiable, Sendable {
    case login
    case apiKey
    case secret
    case server
    case finance
    case note

    public var id: String { rawValue }

    public var displayName: String {
        switch self {
        case .login: return "Login"
        case .apiKey: return "API Key"
        case .secret: return "Secret"
        case .server: return "Server"
        case .finance: return "Finance"
        case .note: return "Note"
        }
    }

    public var systemImage: String {
        switch self {
        case .login: return "person.crop.circle"
        case .apiKey: return "key.horizontal"
        case .secret: return "lock.shield"
        case .server: return "server.rack"
        case .finance: return "creditcard"
        case .note: return "note.text"
        }
    }
}

/// Snapshot of a rotated previous secret value retained for safe rollback.
public struct SecretHistoryItem: Identifiable, Codable, Equatable, Hashable, Sendable {
    public var id: UUID
    public var value: String
    public var rotatedAt: Date

    public init(id: UUID = UUID(), value: String, rotatedAt: Date = Date()) {
        self.id = id
        self.value = value
        self.rotatedAt = rotatedAt
    }
}

/// Computed expiration status for tokens and rotatable credentials.
public enum SecretExpiryState: Equatable, Sendable {
    case expired(daysAgo: Int)
    case expiringSoon(daysLeft: Int)
    case valid(daysLeft: Int)

    public var isUrgent: Bool {
        switch self {
        case .expired, .expiringSoon: return true
        case .valid: return false
        }
    }

    public var badgeLabel: String {
        switch self {
        case .expired(let daysAgo):
            return daysAgo <= 0 ? "Expired today" : "Expired \(daysAgo)d ago"
        case .expiringSoon(let daysLeft):
            return daysLeft == 0 ? "Expires today" : "Expires in \(daysLeft)d"
        case .valid(let daysLeft):
            return "Exp \(daysLeft)d"
        }
    }
}

/// A single masked or unmasked key-value secret row inside a note, with optional expiry and rotation history.
public struct SecretEntry: Identifiable, Codable, Equatable, Hashable, Sendable {
    public var id: UUID
    public var label: String
    public var value: String
    public var isMaskedByDefault: Bool
    public var expiresAt: Date?
    public var previousValues: [SecretHistoryItem]

    enum CodingKeys: String, CodingKey {
        case id
        case label
        case value
        case isMaskedByDefault
        case expiresAt
        case previousValues
    }

    public init(
        id: UUID = UUID(),
        label: String = "Secret",
        value: String = "",
        isMaskedByDefault: Bool = true,
        expiresAt: Date? = nil,
        previousValues: [SecretHistoryItem] = []
    ) {
        self.id = id
        self.label = label
        self.value = value
        self.isMaskedByDefault = isMaskedByDefault
        self.expiresAt = expiresAt
        self.previousValues = previousValues
    }

    public init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        id = try container.decode(UUID.self, forKey: .id)
        label = try container.decode(String.self, forKey: .label)
        value = try container.decode(String.self, forKey: .value)
        isMaskedByDefault = try container.decode(Bool.self, forKey: .isMaskedByDefault)
        expiresAt = try container.decodeIfPresent(Date.self, forKey: .expiresAt)
        previousValues = try container.decodeIfPresent([SecretHistoryItem].self, forKey: .previousValues) ?? []
    }

    /// Computes token expiration status relative to `now` (expiringSoon threshold = 14 days).
    public func expiryState(now: Date = Date(), soonThresholdDays: Int = 14) -> SecretExpiryState? {
        guard let expiresAt else { return nil }
        let seconds = expiresAt.timeIntervalSince(now)
        if seconds < 0 {
            let daysAgo = Int(abs(seconds) / 86_400)
            return .expired(daysAgo: daysAgo)
        }
        let daysLeft = Int(ceil(seconds / 86_400))
        if daysLeft <= soonThresholdDays {
            return .expiringSoon(daysLeft: daysLeft)
        }
        return .valid(daysLeft: daysLeft)
    }

    /// Pushes `previousValue` onto rotation history (deduplicated, capped at `maxHistory`).
    public mutating func recordRotation(
        previousValue: String,
        rotatedAt: Date = Date(),
        maxHistory: Int = 5
    ) {
        let trimmedPrev = previousValue.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmedPrev.isEmpty, previousValue != value else { return }
        if previousValues.first?.value == previousValue {
            return
        }
        previousValues.removeAll { $0.value == previousValue }
        previousValues.insert(SecretHistoryItem(value: previousValue, rotatedAt: rotatedAt), at: 0)
        if previousValues.count > maxHistory {
            previousValues = Array(previousValues.prefix(maxHistory))
        }
    }
}

/// An encrypted file or certificate stored inside a note (e.g. `.pem`, `.p12`, `.ovpn`, `.kubeconfig`, recovery PDF).
public struct NoteAttachment: Identifiable, Codable, Equatable, Hashable, Sendable {
    public static let maxSingleFileBytes = 5 * 1024 * 1024

    public var id: UUID
    public var filename: String
    public var mimeType: String
    public var byteSize: Int
    public var dataBase64: String
    public var sha256: String
    public var addedAt: Date

    public init(
        id: UUID = UUID(),
        filename: String,
        mimeType: String,
        byteSize: Int,
        dataBase64: String,
        sha256: String,
        addedAt: Date = Date()
    ) {
        self.id = id
        self.filename = filename
        self.mimeType = mimeType
        self.byteSize = byteSize
        self.dataBase64 = dataBase64
        self.sha256 = sha256
        self.addedAt = addedAt
    }

    public enum AttachmentError: LocalizedError, Sendable {
        case fileTooLarge(maxMB: Int)

        public var errorDescription: String? {
            switch self {
            case .fileTooLarge(let maxMB):
                return "Attachment exceeds the \(maxMB) MB encrypted vault limit."
            }
        }
    }

    public static func create(filename: String, data: Data, now: Date = Date()) throws -> NoteAttachment {
        guard data.count <= maxSingleFileBytes else {
            throw AttachmentError.fileTooLarge(maxMB: maxSingleFileBytes / (1024 * 1024))
        }
        let cleanName = (filename as NSString).lastPathComponent.trimmingCharacters(in: .whitespacesAndNewlines)
        let finalName = cleanName.isEmpty ? "attachment.bin" : cleanName
        let digest = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        return NoteAttachment(
            filename: finalName,
            mimeType: inferMimeType(for: finalName),
            byteSize: data.count,
            dataBase64: data.base64EncodedString(),
            sha256: digest,
            addedAt: now
        )
    }

    public func decodedData() -> Data? {
        Data(base64Encoded: dataBase64)
    }

    public var formattedSize: String {
        if byteSize >= 1024 * 1024 {
            return String(format: "%.1f MB", Double(byteSize) / (1024.0 * 1024.0))
        } else if byteSize >= 1024 {
            return String(format: "%.1f KB", Double(byteSize) / 1024.0)
        }
        return "\(byteSize) B"
    }

    public static func inferMimeType(for filename: String) -> String {
        switch (filename as NSString).pathExtension.lowercased() {
        case "pem", "crt", "cer", "key", "pub": return "application/x-pem-file"
        case "p12", "pfx": return "application/x-pkcs12"
        case "ovpn", "conf", "cfg", "ini", "env", "txt", "log": return "text/plain"
        case "md": return "text/markdown"
        case "json", "jsonc": return "application/json"
        case "yaml", "yml": return "application/x-yaml"
        case "pdf": return "application/pdf"
        case "png": return "image/png"
        case "jpg", "jpeg": return "image/jpeg"
        default: return "application/octet-stream"
        }
    }
}

/// Snapshot of a note's title and body captured before major edits for 1-click rollback.
public struct NoteRevision: Identifiable, Codable, Equatable, Hashable, Sendable {
    public var id: UUID
    public var title: String
    public var body: String
    public var folder: String?
    public var savedAt: Date

    public init(
        id: UUID = UUID(),
        title: String,
        body: String,
        folder: String? = nil,
        savedAt: Date = Date()
    ) {
        self.id = id
        self.title = title
        self.body = body
        self.folder = folder
        self.savedAt = savedAt
    }
}

/// Controls how pasted content inside a note editor behaves.
public enum NoteMode: String, Codable, CaseIterable, Identifiable, Sendable {
    /// Plain text note with no automatic parsing or formatting on paste.
    case basic
    /// Automatically parses pasted credentials/`.env` blocks into organized folder notes.
    case credentialPaste

    public var id: String { rawValue }

    public var displayName: String {
        switch self {
        case .basic: return "Basic"
        case .credentialPaste: return "Credential Paste"
        }
    }
}

/// A single quick-note card combining freeform context with structured secret rows, encrypted attachments, and revision history.
public struct NoteItem: Identifiable, Codable, Equatable, Hashable, Sendable {
    public var id: UUID
    public var title: String
    public var folder: String?
    public var mode: NoteMode
    public var category: NoteCategory
    public var body: String
    public var secrets: [SecretEntry]
    public var attachments: [NoteAttachment]
    public var revisions: [NoteRevision]
    public var deletedAt: Date?
    public var autoTypeSequence: String?
    public var isPinned: Bool
    public var createdAt: Date
    public var updatedAt: Date

    enum CodingKeys: String, CodingKey {
        case id, title, folder, mode, category, body, secrets, attachments, revisions, deletedAt, autoTypeSequence, isPinned, createdAt, updatedAt
    }

    public init(
        id: UUID = UUID(),
        title: String = "Untitled Note",
        folder: String? = nil,
        mode: NoteMode = .basic,
        category: NoteCategory = .note,
        body: String = "",
        secrets: [SecretEntry] = [],
        attachments: [NoteAttachment] = [],
        revisions: [NoteRevision] = [],
        deletedAt: Date? = nil,
        autoTypeSequence: String? = nil,
        isPinned: Bool = false,
        createdAt: Date = Date(),
        updatedAt: Date = Date()
    ) {
        self.id = id
        self.title = title
        let trimmedFolder = folder?.trimmingCharacters(in: .whitespacesAndNewlines)
        self.folder = (trimmedFolder?.isEmpty == false) ? trimmedFolder : nil
        self.mode = mode
        self.category = category
        self.body = body
        self.secrets = secrets
        self.attachments = attachments
        self.revisions = revisions
        self.deletedAt = deletedAt
        let trimmedSeq = autoTypeSequence?.trimmingCharacters(in: .whitespacesAndNewlines)
        self.autoTypeSequence = (trimmedSeq?.isEmpty == false) ? trimmedSeq : nil
        self.isPinned = isPinned
        self.createdAt = createdAt
        self.updatedAt = updatedAt
    }

    public init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        id = try container.decode(UUID.self, forKey: .id)
        title = try container.decode(String.self, forKey: .title)
        let rawFolder = try container.decodeIfPresent(String.self, forKey: .folder)
        let trimmedFolder = rawFolder?.trimmingCharacters(in: .whitespacesAndNewlines)
        folder = (trimmedFolder?.isEmpty == false) ? trimmedFolder : nil
        mode = try container.decodeIfPresent(NoteMode.self, forKey: .mode) ?? .basic
        category = try container.decode(NoteCategory.self, forKey: .category)
        body = try container.decode(String.self, forKey: .body)
        secrets = try container.decode([SecretEntry].self, forKey: .secrets)
        attachments = try container.decodeIfPresent([NoteAttachment].self, forKey: .attachments) ?? []
        revisions = try container.decodeIfPresent([NoteRevision].self, forKey: .revisions) ?? []
        deletedAt = try container.decodeIfPresent(Date.self, forKey: .deletedAt)
        let rawSeq = try container.decodeIfPresent(String.self, forKey: .autoTypeSequence)
        let trimmedSeq = rawSeq?.trimmingCharacters(in: .whitespacesAndNewlines)
        autoTypeSequence = (trimmedSeq?.isEmpty == false) ? trimmedSeq : nil
        isPinned = try container.decode(Bool.self, forKey: .isPinned)
        createdAt = try container.decode(Date.self, forKey: .createdAt)
        updatedAt = try container.decode(Date.self, forKey: .updatedAt)
    }

    public var isTrashed: Bool {
        deletedAt != nil
    }

    /// Captures a deduplicated revision snapshot (capped at `maxRevisions`) when title or body meaningfully changed.
    public mutating func recordRevision(
        previousTitle: String,
        previousBody: String,
        previousFolder: String?,
        savedAt: Date = Date(),
        maxRevisions: Int = 10
    ) {
        let sameAsCurrent = (previousTitle == title && previousBody == body && previousFolder == folder)
        guard !sameAsCurrent else { return }
        if let top = revisions.first, top.title == previousTitle && top.body == previousBody {
            return
        }
        revisions.insert(NoteRevision(title: previousTitle, body: previousBody, folder: previousFolder, savedAt: savedAt), at: 0)
        if revisions.count > maxRevisions {
            revisions = Array(revisions.prefix(maxRevisions))
        }
    }

    /// Restores a prior revision while saving the current state onto the revision stack.
    public mutating func restoreRevision(_ revision: NoteRevision, now: Date = Date()) {
        recordRevision(previousTitle: title, previousBody: body, previousFolder: folder, savedAt: now)
        title = revision.title
        body = revision.body
        folder = revision.folder
        updatedAt = now
    }

    /// Trimmed folder name or `nil` when unfiled.
    public var normalizedFolder: String? {
        guard let trimmed = folder?.trimmingCharacters(in: .whitespacesAndNewlines),
              !trimmed.isEmpty else {
            return nil
        }
        return trimmed
    }

    /// Multi-token search across folder, title, category, body, and secret labels (never leaks secret values).
    public func matches(query: String) -> Bool {
        let tokens = query
            .lowercased()
            .split(whereSeparator: { $0.isWhitespace })
            .map(String.init)
        guard !tokens.isEmpty else { return true }

        let lowerTitle = title.lowercased()
        let lowerFolder = normalizedFolder?.lowercased() ?? ""
        let lowerCategory = category.displayName.lowercased()
        let lowerBody = body.lowercased()
        let lowerLabels = secrets.map { $0.label.lowercased() }

        return tokens.allSatisfy { token in
            lowerTitle.contains(token) ||
            lowerFolder.contains(token) ||
            lowerCategory.contains(token) ||
            lowerBody.contains(token) ||
            lowerLabels.contains(where: { $0.contains(token) })
        }
    }

    /// Picks the best secret row in this note for Quick-Paste (`⏎`), ranking label token hits above fallback secrets.
    public func bestMatchingSecret(for query: String) -> SecretEntry? {
        let nonEmpty = secrets.filter { !$0.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
        guard !nonEmpty.isEmpty else { return nil }

        let tokens = query
            .lowercased()
            .split(whereSeparator: { $0.isWhitespace })
            .map(String.init)

        if !tokens.isEmpty {
            var bestEntry: SecretEntry?
            var bestScore = 0

            for entry in nonEmpty {
                let lowerLabel = entry.label.lowercased()
                let normalizedWords = lowerLabel.split(whereSeparator: { !$0.isLetter && !$0.isNumber }).map(String.init)
                var score = 0
                for token in tokens {
                    if lowerLabel == token || normalizedWords.contains(token) {
                        score += 10
                    } else if lowerLabel.contains(token) {
                        score += 5
                    }
                }
                if score > bestScore {
                    bestScore = score
                    bestEntry = entry
                }
            }

            if let bestEntry, bestScore > 0 {
                return bestEntry
            }
        }

        // Default to the first masked secret (password/API token) when available, else first populated row.
        return nonEmpty.first(where: \.isMaskedByDefault) ?? nonEmpty.first
    }

    /// Returns the most urgent expiration status across all secrets in this note.
    public func urgentExpiryState(now: Date = Date()) -> SecretExpiryState? {
        var soonestDays: Int?
        for entry in secrets {
            switch entry.expiryState(now: now) {
            case .expired(let daysAgo):
                return .expired(daysAgo: daysAgo)
            case .expiringSoon(let daysLeft):
                if soonestDays == nil || daysLeft < soonestDays! {
                    soonestDays = daysLeft
                }
            default:
                break
            }
        }
        if let soonestDays {
            return .expiringSoon(daysLeft: soonestDays)
        }
        return nil
    }

    /// Formats normalized `(ENV_KEY, value)` pairs for `.env` export or zero-disk CLI injection.
    public func envPairs(includeEmpty: Bool = false) -> [(key: String, value: String)] {
        secrets.compactMap { entry in
            let cleanKey = entry.label.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !cleanKey.isEmpty else { return nil }
            if !includeEmpty && entry.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                return nil
            }
            let envKey = cleanKey.contains(" ")
                ? cleanKey.uppercased().replacingOccurrences(of: " ", with: "_")
                : cleanKey
            return (key: envKey, value: entry.value)
        }
    }

    /// Formats this note's key-value secrets as `.env` lines.
    public func asDotEnvLines(includeEmpty: Bool = false) -> String {
        envPairs(includeEmpty: includeEmpty)
            .map { "\($0.key)=\($0.value)" }
            .joined(separator: "\n")
    }

    /// Resolves Quick-Paste (`⏎`) explicitly: copies only when a single target field is unambiguous;
    /// otherwise returns `.ambiguous` with candidate fields so the UI can ask the user to choose.
    public func resolveQuickPaste(for query: String) -> QuickPasteResolution {
        let nonEmpty = secrets.filter { !$0.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
        if nonEmpty.isEmpty {
            let trimmedBody = body.trimmingCharacters(in: .whitespacesAndNewlines)
            return trimmedBody.isEmpty ? .none : .noteBody
        }
        if nonEmpty.count == 1 {
            return .confident(nonEmpty[0])
        }

        let tokens = query
            .lowercased()
            .split(whereSeparator: { $0.isWhitespace })
            .map(String.init)

        if !tokens.isEmpty {
            var scored: [(entry: SecretEntry, score: Int)] = []
            var bestScore = 0

            for entry in nonEmpty {
                let lowerLabel = entry.label.lowercased()
                let normalizedWords = lowerLabel.split(whereSeparator: { !$0.isLetter && !$0.isNumber }).map(String.init)
                let isTOTP = TOTPGenerator.configuration(for: entry) != nil
                var score = 0
                for token in tokens {
                    if lowerLabel == token || normalizedWords.contains(token) {
                        score += 10
                    } else if lowerLabel.contains(token) {
                        score += 5
                    } else if isTOTP && (token == "2fa" || token == "totp" || token == "otp" || token == "code") {
                        score += 10
                    }
                }
                scored.append((entry, score))
                if score > bestScore {
                    bestScore = score
                }
            }

            if bestScore > 0 {
                let topMatches = scored.filter { $0.score == bestScore }.map(\.entry)
                if topMatches.count == 1 {
                    return .confident(topMatches[0])
                }
                return .ambiguous(topMatches)
            }
        }

        // Multiple populated fields exist and the query didn't pinpoint one specifically: ask instead of guessing.
        return .ambiguous(nonEmpty)
    }
}

/// Outcome of resolving what Quick-Paste (`Search → ⏎`) should copy for a note without guessing ambiguously.
public enum QuickPasteResolution: Equatable, Sendable {
    case confident(SecretEntry)
    case ambiguous([SecretEntry])
    case noteBody
    case none
}

/// Analyzes credential hygiene across notes (reused passwords/tokens and expiring credentials).
public enum VaultHygiene {
    /// Returns IDs of masked secrets whose exact non-empty value (>= 6 chars) is reused across 2+ distinct notes.
    public static func reusedSecretIDs(in notes: [NoteItem]) -> Set<UUID> {
        var notesByValue: [String: [(noteID: UUID, secretID: UUID)]] = [:]
        for note in notes where !note.isTrashed {
            for entry in note.secrets where entry.isMaskedByDefault {
                let trimmed = entry.value.trimmingCharacters(in: .whitespacesAndNewlines)
                guard trimmed.count >= 6 else { continue }
                if TOTPGenerator.configuration(for: entry) != nil { continue }
                notesByValue[trimmed, default: []].append((noteID: note.id, secretID: entry.id))
            }
        }

        var reused = Set<UUID>()
        for (_, occurrences) in notesByValue {
            let distinctNotes = Set(occurrences.map(\.noteID))
            if distinctNotes.count >= 2 {
                for item in occurrences {
                    reused.insert(item.secretID)
                }
            }
        }
        return reused
    }
}

/// Visual icon category for customizable dashboard Quick Launch endpoint buttons.
public enum QuickLaunchKind: String, Codable, CaseIterable, Identifiable, Sendable {
    case web
    case server
    case terminal
    case database
    case cloud

    public var id: String { rawValue }

    public var displayName: String {
        switch self {
        case .web: return "Web"
        case .server: return "Server / IP"
        case .terminal: return "SSH / Term"
        case .database: return "Database"
        case .cloud: return "Cloud"
        }
    }

    public var systemImage: String {
        switch self {
        case .web: return "globe"
        case .server: return "server.rack"
        case .terminal: return "terminal"
        case .database: return "cylinder.split.1x2"
        case .cloud: return "cloud"
        }
    }
}

/// Curated pastel color tags for visually color-coding Quick Launch endpoint buttons.
public enum QuickLaunchColor: String, Codable, CaseIterable, Identifiable, Sendable {
    case rose
    case peach
    case butter
    case mint
    case sky
    case lavender
    case teal
    case slate

    public var id: String { rawValue }

    public var displayName: String {
        switch self {
        case .rose: return "Rose"
        case .peach: return "Peach"
        case .butter: return "Butter"
        case .mint: return "Mint"
        case .sky: return "Sky"
        case .lavender: return "Lavender"
        case .teal: return "Teal"
        case .slate: return "Slate"
        }
    }
}

/// A customizable dashboard button that launches an IP address, local port, SSH endpoint, or domain URL.
public struct QuickLaunchItem: Identifiable, Codable, Equatable, Hashable, Sendable {
    public var id: UUID
    public var title: String
    public var address: String
    public var kind: QuickLaunchKind
    public var color: QuickLaunchColor?

    enum CodingKeys: String, CodingKey {
        case id, title, address, kind, color
    }

    public init(
        id: UUID = UUID(),
        title: String,
        address: String,
        kind: QuickLaunchKind = .web,
        color: QuickLaunchColor? = nil
    ) {
        self.id = id
        self.title = title
        self.address = address
        self.kind = kind
        self.color = color
    }

    public init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        id = try container.decode(UUID.self, forKey: .id)
        title = try container.decode(String.self, forKey: .title)
        address = try container.decode(String.self, forKey: .address)
        kind = try container.decodeIfPresent(QuickLaunchKind.self, forKey: .kind) ?? .web
        if let rawColor = try container.decodeIfPresent(String.self, forKey: .color) {
            color = QuickLaunchColor(rawValue: rawColor)
        } else {
            color = nil
        }
    }

    /// Clean host/IP display string stripped of redundant scheme prefixes.
    public var compactAddressLabel: String {
        var s = address.trimmingCharacters(in: .whitespacesAndNewlines)
        for prefix in ["https://", "http://"] {
            if s.lowercased().hasPrefix(prefix) {
                s = String(s.dropFirst(prefix.count))
            }
        }
        return s.hasSuffix("/") ? String(s.dropLast()) : s
    }

    /// Resolves bare IPs (`192.168.1.44:5001`), localhost, SSH targets, and domain names into a launchable `URL`.
    public var resolvedURL: URL? {
        let trimmed = address.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }

        if trimmed.contains("://") {
            return URL(string: trimmed)
        }

        if kind == .terminal || trimmed.contains("@") {
            return URL(string: "ssh://\(trimmed)")
        }

        let hostPortPart = trimmed.split(separator: "/", maxSplits: 1, omittingEmptySubsequences: true).first.map(String.init) ?? trimmed
        let hostOnly = extractHost(from: hostPortPart)
        let explicitPort = extractPort(from: hostPortPart)

        let useHTTP: Bool = {
            if explicitPort == 443 || explicitPort == 8443 { return false }
            if explicitPort != nil { return true }
            if hostOnly == "localhost" || hostOnly == "::1" || hostOnly.hasSuffix(".local") {
                return true
            }
            if isIPv4Address(hostOnly) {
                return true
            }
            return false
        }()

        let scheme = useHTTP ? "http" : "https"
        return URL(string: "\(scheme)://\(trimmed)")
    }

    /// Resolves the `(host, port)` pair used for live TCP health & latency checks.
    public var probeEndpoint: (host: String, port: UInt16)? {
        guard let url = resolvedURL, let host = url.host, !host.isEmpty else {
            return nil
        }
        if let explicit = url.port, (1...65_535).contains(explicit) {
            return (host: host, port: UInt16(explicit))
        }
        let defaultPort: UInt16
        switch url.scheme?.lowercased() {
        case "https": defaultPort = 443
        case "http": defaultPort = 80
        case "ssh", "sftp": defaultPort = 22
        case "postgres", "postgresql": defaultPort = 5432
        case "mysql": defaultPort = 3306
        case "redis": defaultPort = 6379
        default:
            defaultPort = (kind == .terminal) ? 22 : (kind == .database ? 5432 : 443)
        }
        return (host: host, port: defaultPort)
    }

    private func extractHost(from hostPort: String) -> String {
        if hostPort.hasPrefix("["), let close = hostPort.firstIndex(of: "]") {
            return String(hostPort[hostPort.index(after: hostPort.startIndex)..<close]).lowercased()
        }
        return hostPort.split(separator: ":", maxSplits: 1).first.map { String($0).lowercased() } ?? hostPort.lowercased()
    }

    private func extractPort(from hostPort: String) -> Int? {
        if hostPort.hasPrefix("["), let close = hostPort.firstIndex(of: "]") {
            let after = hostPort[hostPort.index(after: close)...]
            if after.hasPrefix(":") {
                return Int(after.dropFirst())
            }
            return nil
        }
        let parts = hostPort.split(separator: ":", maxSplits: 1)
        return parts.count == 2 ? Int(parts[1]) : nil
    }

    private func isIPv4Address(_ host: String) -> Bool {
        let octets = host.split(separator: ".", omittingEmptySubsequences: false)
        guard octets.count == 4 else { return false }
        return octets.allSatisfy { part in
            guard let val = Int(part), (0...255).contains(val) else { return false }
            return true
        }
    }
}

/// Root encrypted vault container persisted to disk.
public struct VaultDocument: Codable, Equatable, Sendable {
    public static let currentSchemaVersion = 2

    public var schemaVersion: Int
    public var notes: [NoteItem]
    public var quickLaunchItems: [QuickLaunchItem]
    /// Identifiers of notes that were permanently deleted. Merges must not bring them back.
    public var purgedNoteIDs: [UUID]

    enum CodingKeys: String, CodingKey {
        case schemaVersion, notes, quickLaunchItems, purgedNoteIDs
    }

    public init(
        schemaVersion: Int = Self.currentSchemaVersion,
        notes: [NoteItem] = [],
        quickLaunchItems: [QuickLaunchItem] = [],
        purgedNoteIDs: [UUID] = []
    ) {
        self.schemaVersion = schemaVersion
        self.notes = notes
        self.quickLaunchItems = quickLaunchItems
        self.purgedNoteIDs = purgedNoteIDs
    }

    public init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        schemaVersion = try container.decodeIfPresent(Int.self, forKey: .schemaVersion) ?? 1
        notes = try container.decode([NoteItem].self, forKey: .notes)
        quickLaunchItems = try container.decodeIfPresent([QuickLaunchItem].self, forKey: .quickLaunchItems) ?? []
        purgedNoteIDs = try container.decodeIfPresent([UUID].self, forKey: .purgedNoteIDs) ?? []
    }

    public func encode(to encoder: Encoder) throws {
        var container = encoder.container(keyedBy: CodingKeys.self)
        try container.encode(schemaVersion, forKey: .schemaVersion)
        try container.encode(notes, forKey: .notes)
        try container.encode(quickLaunchItems, forKey: .quickLaunchItems)
        if !purgedNoteIDs.isEmpty {
            try container.encode(purgedNoteIDs, forKey: .purgedNoteIDs)
        }
    }

    /// Records a permanent deletion so a later merge cannot resurrect the note.
    public mutating func recordPurge(_ ids: some Sequence<UUID>) {
        for id in ids where !purgedNoteIDs.contains(id) {
            purgedNoteIDs.append(id)
        }
    }

    /// Permanently removes trashed notes older than `retentionDays` (default 30 days).
    @discardableResult
    public mutating func purgeExpiredTrash(retentionDays: Int = 30, now: Date = Date()) -> Int {
        let cutoff = now.addingTimeInterval(-Double(retentionDays) * 86_400)
        var removed: [UUID] = []
        notes.removeAll { note in
            guard let deletedAt = note.deletedAt, deletedAt < cutoff else { return false }
            removed.append(note.id)
            return true
        }
        recordPurge(removed)
        return removed.count
    }
}
