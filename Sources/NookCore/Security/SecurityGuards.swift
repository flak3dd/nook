import Foundation

/// Password strength classification & entropy estimate for Master Passwords and secrets.
public enum PasswordStrengthLevel: Int, Codable, Equatable, Sendable {
    case veryWeak = 0
    case weak = 1
    case fair = 2
    case strong = 3
    case veryStrong = 4

    public var label: String {
        switch self {
        case .veryWeak: return "Very Weak"
        case .weak: return "Weak"
        case .fair: return "Fair"
        case .strong: return "Strong"
        case .veryStrong: return "Very Strong"
        }
    }
}

public struct PasswordStrengthAssessment: Equatable, Sendable {
    public let level: PasswordStrengthLevel
    public let entropyBits: Double
    public let feedback: String

    public init(level: PasswordStrengthLevel, entropyBits: Double, feedback: String) {
        self.level = level
        self.entropyBits = entropyBits
        self.feedback = feedback
    }
}

/// Evaluates passphrase entropy & diversity without external dictionaries or network calls.
public enum PasswordStrengthMeter {
    private static let commonWeak: Set<String> = [
        "password", "123456", "12345678", "qwerty", "letmein", "admin",
        "welcome", "monkey", "dragon", "baseball", "football", "passw0rd",
        "password1", "password123", "iloveyou", "trustno1", "sunshine", "master"
    ]

    public static func evaluate(_ password: String) -> PasswordStrengthAssessment {
        let trimmed = password.trimmingCharacters(in: .newlines)
        guard !trimmed.isEmpty else {
            return PasswordStrengthAssessment(level: .veryWeak, entropyBits: 0, feedback: "Enter at least 12 characters or a 4-word passphrase.")
        }

        let lower = trimmed.lowercased()
        if commonWeak.contains(lower) {
            return PasswordStrengthAssessment(level: .veryWeak, entropyBits: 8, feedback: "Avoid commonly breached passwords.")
        }

        var hasLower = false
        var hasUpper = false
        var hasDigit = false
        var hasSymbol = false
        for ch in trimmed {
            if ch.isLowercase { hasLower = true }
            else if ch.isUppercase { hasUpper = true }
            else if ch.isNumber { hasDigit = true }
            else { hasSymbol = true }
        }

        var pool = 0
        if hasLower { pool += 26 }
        if hasUpper { pool += 26 }
        if hasDigit { pool += 10 }
        if hasSymbol { pool += 32 }
        pool = max(pool, 10)

        // Penalize heavy character repetition (e.g. "aaaaaaaaaaaa")
        let uniqueRatio = Double(Set(trimmed).count) / Double(trimmed.count)
        let effectiveLen = Double(trimmed.count) * min(1.0, uniqueRatio + 0.35)
        let bits = effectiveLen * log2(Double(pool))

        let level: PasswordStrengthLevel
        let feedback: String
        switch bits {
        case ..<28:
            level = .veryWeak
            feedback = "Too short — add more length or use a 4-word passphrase."
        case 28..<45:
            level = .weak
            feedback = "Add uppercase, numbers, symbols, or extra words."
        case 45..<64:
            level = .fair
            feedback = "Decent — 14+ characters or a Keyfile makes it much stronger."
        case 64..<85:
            level = .strong
            feedback = "Strong master password."
        default:
            level = .veryStrong
            feedback = "Excellent entropy for offline Argon2id protection."
        }

        return PasswordStrengthAssessment(level: level, entropyBits: (bits * 10).rounded() / 10, feedback: feedback)
    }
}

/// Progressive in-memory rate limiter for failed Master Password unlock attempts.
public final class UnlockRateLimiter: @unchecked Sendable {
    private let lock = NSLock()
    private var consecutiveFailures: Int = 0
    private var lockedUntil: Date?

    public init() {}

    public var failureCount: Int {
        lock.lock()
        defer { lock.unlock() }
        return consecutiveFailures
    }

    public func remainingCooldownSeconds(now: Date = Date()) -> Int {
        lock.lock()
        defer { lock.unlock() }
        guard let until = lockedUntil else { return 0 }
        let delta = until.timeIntervalSince(now)
        if delta <= 0 {
            lockedUntil = nil
            return 0
        }
        return Int(ceil(delta))
    }

    @discardableResult
    public func recordFailure(now: Date = Date()) -> Int {
        lock.lock()
        defer { lock.unlock() }
        consecutiveFailures += 1
        let cooldown: TimeInterval
        switch consecutiveFailures {
        case 0...2: cooldown = 0
        case 3: cooldown = 2
        case 4: cooldown = 5
        case 5: cooldown = 15
        case 6: cooldown = 30
        default: cooldown = 60
        }
        if cooldown > 0 {
            lockedUntil = now.addingTimeInterval(cooldown)
        }
        return Int(cooldown)
    }

    public func recordSuccess() {
        lock.lock()
        defer { lock.unlock() }
        consecutiveFailures = 0
        lockedUntil = nil
    }
}
