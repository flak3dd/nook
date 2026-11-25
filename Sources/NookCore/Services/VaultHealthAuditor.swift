import Foundation

public enum VaultHealthSeverity: String, Codable, Equatable, Sendable {
    case critical
    case warning
    case info
}

public enum VaultHealthFindingKind: String, Codable, Equatable, Sendable {
    case expiredSecret
    case expiringSoon
    case reusedSecret
    case weakSecret
    case missing2FA
    case legacyKDF
}

public struct VaultHealthFinding: Identifiable, Codable, Equatable, Sendable {
    public let id: String
    public let severity: VaultHealthSeverity
    public let kind: VaultHealthFindingKind
    public let noteID: UUID?
    public let noteTitle: String
    public let secretLabel: String?
    public let message: String

    public init(
        id: String,
        severity: VaultHealthSeverity,
        kind: VaultHealthFindingKind,
        noteID: UUID?,
        noteTitle: String,
        secretLabel: String?,
        message: String
    ) {
        self.id = id
        self.severity = severity
        self.kind = kind
        self.noteID = noteID
        self.noteTitle = noteTitle
        self.secretLabel = secretLabel
        self.message = message
    }
}

public struct VaultHealthReport: Codable, Equatable, Sendable {
    public let score: Int
    public let totalNotes: Int
    public let totalSecrets: Int
    public let expiredCount: Int
    public let expiringSoonCount: Int
    public let urgentExpiry7DaysCount: Int
    public let reusedCount: Int
    public let weakCount: Int
    public let loginsWithout2FACount: Int
    public let kdfSummary: String
    public let keyfileEnabled: Bool
    public let findings: [VaultHealthFinding]
}

/// Audits a vault for expired/expiring tokens, reused secrets, weak passwords, missing 2FA, and KDF strength.
public enum VaultHealthAuditor {
    public static func audit(
        notes: [NoteItem],
        header: VaultEnvelopeHeader? = nil,
        now: Date = Date()
    ) -> VaultHealthReport {
        let activeNotes = notes.filter { !$0.isTrashed }
        let reusedIDs = VaultHygiene.reusedSecretIDs(in: activeNotes)
        var findings: [VaultHealthFinding] = []

        var totalSecrets = 0
        var expiredCount = 0
        var expiringSoonCount = 0
        var urgent7dCount = 0
        var reusedCount = 0
        var weakCount = 0
        var loginsWithout2FA = 0

        for note in activeNotes {
            let noteTitle = note.title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? "Untitled Note" : note.title
            let hasTOTP = note.secrets.contains { TOTPGenerator.configuration(for: $0) != nil }

            if note.category == .login && !hasTOTP && !note.secrets.isEmpty {
                loginsWithout2FA += 1
                findings.append(VaultHealthFinding(
                    id: "no2fa-\(note.id.uuidString)",
                    severity: .info,
                    kind: .missing2FA,
                    noteID: note.id,
                    noteTitle: noteTitle,
                    secretLabel: nil,
                    message: "Login card '\(noteTitle)' has no 2FA (TOTP) seed configured."
                ))
            }

            for entry in note.secrets {
                totalSecrets += 1
                let label = entry.label.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? "Secret" : entry.label

                if let state = entry.expiryState(now: now) {
                    switch state {
                    case .expired(let daysAgo):
                        expiredCount += 1
                        urgent7dCount += 1
                        findings.append(VaultHealthFinding(
                            id: "exp-\(entry.id.uuidString)",
                            severity: .critical,
                            kind: .expiredSecret,
                            noteID: note.id,
                            noteTitle: noteTitle,
                            secretLabel: label,
                            message: "\(label) expired \(daysAgo == 0 ? "today" : "\(daysAgo)d ago") — rotate immediately."
                        ))
                    case .expiringSoon(let daysLeft):
                        expiringSoonCount += 1
                        if daysLeft <= 7 { urgent7dCount += 1 }
                        findings.append(VaultHealthFinding(
                            id: "soon-\(entry.id.uuidString)",
                            severity: .warning,
                            kind: .expiringSoon,
                            noteID: note.id,
                            noteTitle: noteTitle,
                            secretLabel: label,
                            message: "\(label) expires in \(daysLeft)d."
                        ))
                    case .valid:
                        break
                    }
                }

                if reusedIDs.contains(entry.id) {
                    reusedCount += 1
                    findings.append(VaultHealthFinding(
                        id: "reused-\(entry.id.uuidString)",
                        severity: .warning,
                        kind: .reusedSecret,
                        noteID: note.id,
                        noteTitle: noteTitle,
                        secretLabel: label,
                        message: "\(label) is reused across multiple notes."
                    ))
                }

                // Weak secret check (only for masked non-empty non-TOTP secrets)
                let trimmedVal = entry.value.trimmingCharacters(in: .whitespacesAndNewlines)
                if entry.isMaskedByDefault && !trimmedVal.isEmpty && TOTPGenerator.configuration(for: entry) == nil {
                    let assessment = PasswordStrengthMeter.evaluate(trimmedVal)
                    if trimmedVal.count < 10 || assessment.entropyBits < 36 {
                        weakCount += 1
                        findings.append(VaultHealthFinding(
                            id: "weak-\(entry.id.uuidString)",
                            severity: .warning,
                            kind: .weakSecret,
                            noteID: note.id,
                            noteTitle: noteTitle,
                            secretLabel: label,
                            message: "\(label) has low entropy (\(Int(assessment.entropyBits)) bits, \(trimmedVal.count) chars)."
                        ))
                    }
                }
            }
        }

        var penalty = expiredCount * 16 + expiringSoonCount * 5 + reusedCount * 8 + weakCount * 7 + min(loginsWithout2FA, 4) * 2
        let kdfSummary: String
        let keyfileEnabled = header?.isKeyfileRequired ?? false
        if let header {
            if header.protection == .passphrase {
                if header.effectiveKDF == .argon2id {
                    kdfSummary = "NOOKv3 Argon2id (\(header.memoryKiB ?? VaultCrypto.defaultArgon2MemoryKiB) KiB, t=\(header.timeCost ?? VaultCrypto.defaultArgon2TimeCost))"
                } else {
                    kdfSummary = "NOOKv2 PBKDF2-SHA256 (\(header.iterations ?? VaultCrypto.defaultPBKDF2Iterations) rounds)"
                    penalty += 5
                    findings.append(VaultHealthFinding(
                        id: "legacy-kdf",
                        severity: .info,
                        kind: .legacyKDF,
                        noteID: nil,
                        noteTitle: "Vault Encryption",
                        secretLabel: nil,
                        message: "Upgrade Master Password in Settings to migrate to memory-hard NOOKv3 Argon2id."
                    ))
                }
            } else {
                kdfSummary = "Device Keychain / DPAPI (AES-256-GCM)"
            }
        } else {
            kdfSummary = "AES-256-GCM"
        }

        // Order critical -> warning -> info
        let rank: (VaultHealthSeverity) -> Int = { s in
            switch s {
            case .critical: return 0
            case .warning: return 1
            case .info: return 2
            }
        }
        findings.sort { lhs, rhs in
            if rank(lhs.severity) != rank(rhs.severity) {
                return rank(lhs.severity) < rank(rhs.severity)
            }
            return lhs.noteTitle.localizedCaseInsensitiveCompare(rhs.noteTitle) == .orderedAscending
        }

        let score = max(0, min(100, 100 - penalty))
        return VaultHealthReport(
            score: score,
            totalNotes: activeNotes.count,
            totalSecrets: totalSecrets,
            expiredCount: expiredCount,
            expiringSoonCount: expiringSoonCount,
            urgentExpiry7DaysCount: urgent7dCount,
            reusedCount: reusedCount,
            weakCount: weakCount,
            loginsWithout2FACount: loginsWithout2FA,
            kdfSummary: kdfSummary,
            keyfileEnabled: keyfileEnabled,
            findings: findings
        )
    }
}
