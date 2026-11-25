import CryptoKit
import Foundation

public enum TOTPAlgorithm: String, Codable, Equatable, Sendable {
    case sha1 = "SHA1"
    case sha256 = "SHA256"
    case sha512 = "SHA512"
}

public struct TOTPConfiguration: Equatable, Sendable {
    public let secret: Data
    public let digits: Int
    public let period: Int
    public let algorithm: TOTPAlgorithm
    public let issuer: String?
    public let accountName: String?

    public init(
        secret: Data,
        digits: Int = 6,
        period: Int = 30,
        algorithm: TOTPAlgorithm = .sha1,
        issuer: String? = nil,
        accountName: String? = nil
    ) {
        self.secret = secret
        self.digits = max(6, min(8, digits))
        self.period = max(10, period)
        self.algorithm = algorithm
        self.issuer = issuer
        self.accountName = accountName
    }
}

public struct TOTPSnapshot: Equatable, Sendable {
    public let code: String
    public let formattedCode: String
    public let secondsRemaining: Int
    public let period: Int
    public let progress: Double

    public init(code: String, secondsRemaining: Int, period: Int) {
        self.code = code
        if code.count == 6 {
            let mid = code.index(code.startIndex, offsetBy: 3)
            self.formattedCode = "\(code[..<mid]) \(code[mid...])"
        } else if code.count == 8 {
            let mid = code.index(code.startIndex, offsetBy: 4)
            self.formattedCode = "\(code[..<mid]) \(code[mid...])"
        } else {
            self.formattedCode = code
        }
        self.secondsRemaining = secondsRemaining
        self.period = period
        self.progress = period > 0 ? Double(secondsRemaining) / Double(period) : 0
    }
}

/// RFC 6238 / RFC 4226 TOTP generator supporting `otpauth://` URIs and Base32 2FA seeds.
public enum TOTPGenerator {
    private static let totpKeywords: [String] = [
        "totp", "2fa", "mfa", "otp", "authenticator", "two-factor", "two_factor"
    ]

    /// Determines whether a `SecretEntry` represents a live 2FA/TOTP seed and parses its configuration.
    public static func configuration(for entry: SecretEntry) -> TOTPConfiguration? {
        configuration(label: entry.label, rawValue: entry.value)
    }

    public static func configuration(label: String, rawValue: String) -> TOTPConfiguration? {
        let trimmed = rawValue.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }

        if trimmed.lowercased().hasPrefix("otpauth://") {
            return parseOTPAuthURI(trimmed)
        }

        let lowerLabel = label.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let hasTOTPKeyword = totpKeywords.contains { lowerLabel.contains($0) }
        guard hasTOTPKeyword else { return nil }

        guard let decoded = decodeBase32(trimmed), decoded.count >= 5 else {
            return nil
        }
        return TOTPConfiguration(secret: decoded)
    }

    /// Computes the rolling TOTP code and countdown state for the given timestamp.
    public static func snapshot(for entry: SecretEntry, at date: Date = Date()) -> TOTPSnapshot? {
        guard let config = configuration(for: entry) else { return nil }
        return snapshot(for: config, at: date)
    }

    public static func snapshot(for config: TOTPConfiguration, at date: Date = Date()) -> TOTPSnapshot {
        let unixSeconds = max(0, Int64(date.timeIntervalSince1970))
        let period64 = Int64(config.period)
        let counter = UInt64(unixSeconds / period64)
        let elapsed = Int(unixSeconds % period64)
        let remaining = config.period - elapsed
        let code = generateHOTP(secret: config.secret, counter: counter, digits: config.digits, algorithm: config.algorithm)
        return TOTPSnapshot(code: code, secondsRemaining: remaining, period: config.period)
    }

    public static func generateHOTP(
        secret: Data,
        counter: UInt64,
        digits: Int = 6,
        algorithm: TOTPAlgorithm = .sha1
    ) -> String {
        var bigEndianCounter = counter.bigEndian
        let counterData = Data(bytes: &bigEndianCounter, count: MemoryLayout<UInt64>.size)
        let key = SymmetricKey(data: secret)

        let macBytes: [UInt8]
        switch algorithm {
        case .sha1:
            macBytes = Array(HMAC<Insecure.SHA1>.authenticationCode(for: counterData, using: key))
        case .sha256:
            macBytes = Array(HMAC<SHA256>.authenticationCode(for: counterData, using: key))
        case .sha512:
            macBytes = Array(HMAC<SHA512>.authenticationCode(for: counterData, using: key))
        }

        let offset = Int(macBytes[macBytes.count - 1] & 0x0f)
        let binary: UInt32 =
            (UInt32(macBytes[offset] & 0x7f) << 24) |
            (UInt32(macBytes[offset + 1]) << 16) |
            (UInt32(macBytes[offset + 2]) << 8) |
            UInt32(macBytes[offset + 3])

        var modulus: UInt32 = 1
        for _ in 0..<max(6, min(8, digits)) {
            modulus *= 10
        }
        let otp = binary % modulus
        let raw = String(otp)
        if raw.count >= digits {
            return raw
        }
        return String(repeating: "0", count: digits - raw.count) + raw
    }

    public static func parseOTPAuthURI(_ uriString: String) -> TOTPConfiguration? {
        guard let components = URLComponents(string: uriString),
              components.scheme?.lowercased() == "otpauth",
              components.host?.lowercased() == "totp" else {
            return nil
        }

        let queryItems = components.queryItems ?? []
        var params: [String: String] = [:]
        for item in queryItems {
            if let value = item.value {
                params[item.name.lowercased()] = value
            }
        }

        guard let secretParam = params["secret"],
              let secretData = decodeBase32(secretParam),
              !secretData.isEmpty else {
            return nil
        }

        let digits = params["digits"].flatMap(Int.init) ?? 6
        let period = params["period"].flatMap(Int.init) ?? 30
        let algorithm: TOTPAlgorithm = {
            switch params["algorithm"]?.uppercased() {
            case "SHA256": return .sha256
            case "SHA512": return .sha512
            default: return .sha1
            }
        }()

        let cleanPath = components.path.trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        let issuer = params["issuer"]
        let accountName = cleanPath.isEmpty ? nil : cleanPath

        return TOTPConfiguration(
            secret: secretData,
            digits: digits,
            period: period,
            algorithm: algorithm,
            issuer: issuer,
            accountName: accountName
        )
    }

    /// Decodes an RFC 4648 Base32 secret (ignoring spaces, hyphens, and trailing `=` padding).
    public static func decodeBase32(_ input: String) -> Data? {
        let cleaned = input
            .uppercased()
            .replacingOccurrences(of: " ", with: "")
            .replacingOccurrences(of: "-", with: "")
            .trimmingCharacters(in: CharacterSet(charactersIn: "="))

        guard !cleaned.isEmpty else { return nil }

        var buffer: UInt32 = 0
        var bitsLeft = 0
        var output = Data()
        output.reserveCapacity((cleaned.count * 5) / 8)

        for scalar in cleaned.unicodeScalars {
            let fiveBit: UInt32
            switch scalar.value {
            case 65...90: // A-Z
                fiveBit = scalar.value - 65
            case 50...55: // 2-7
                fiveBit = scalar.value - 24
            default:
                return nil
            }

            buffer = (buffer << 5) | fiveBit
            bitsLeft += 5
            if bitsLeft >= 8 {
                bitsLeft -= 8
                let byte = UInt8((buffer >> bitsLeft) & 0xff)
                output.append(byte)
            }
        }

        return output.isEmpty ? nil : output
    }
}
