import Darwin
import Foundation

/// A host, optional user and optional port that is safe to pass to `ssh` as separate arguments.
public struct SshTarget: Equatable, Sendable {
    public let host: String
    public let username: String?
    public let port: Int?

    public init(host: String, username: String?, port: Int?) {
        self.host = host
        self.username = username
        self.port = port
    }

    /// Shell command built only from validated tokens. Metacharacters never come from the vault value.
    public var shellCommand: String {
        var parts = ["ssh"]
        if let username {
            parts.append("-l")
            parts.append(SshTargetParser.shellQuote(username))
        }
        if let port {
            parts.append("-p")
            parts.append(String(port))
        }
        parts.append(SshTargetParser.shellQuote(host))
        return parts.joined(separator: " ")
    }
}

public enum SshTargetParser {
    public static func parse(_ raw: String?, fallbackUsername: String? = nil) -> SshTarget? {
        guard let raw else { return nil }
        var value = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if value.lowercased().hasPrefix("ssh://") {
            value = String(value.dropFirst(6))
        } else if value.lowercased().hasPrefix("ssh ") {
            value = String(value.dropFirst(4)).trimmingCharacters(in: .whitespacesAndNewlines)
        }
        guard !value.isEmpty, !value.contains(where: { $0.isWhitespace || $0.isNewline || $0.asciiValue.map { $0 < 32 } == true }) else {
            return nil
        }

        var username: String?
        if let at = value.firstIndex(of: "@") {
            guard value.lastIndex(of: "@") == at else { return nil }
            username = String(value[..<at])
            value = String(value[value.index(after: at)...])
        } else if let fallbackUsername {
            let trimmed = fallbackUsername.trimmingCharacters(in: .whitespacesAndNewlines)
            if !trimmed.isEmpty { username = trimmed }
        }

        let host: String
        let portText: String?
        if value.hasPrefix("[") {
            guard let close = value.firstIndex(of: "]") else { return nil }
            host = String(value[value.index(after: value.startIndex)..<close])
            let suffix = String(value[value.index(after: close)...])
            if suffix.isEmpty {
                portText = nil
            } else if suffix.hasPrefix(":") {
                portText = String(suffix.dropFirst())
            } else {
                return nil
            }
            guard isIPv6(host) else { return nil }
        } else if value.filter({ $0 == ":" }).count > 1 {
            host = value
            portText = nil
            guard isIPv6(host) else { return nil }
        } else if let colon = value.firstIndex(of: ":") {
            host = String(value[..<colon])
            portText = String(value[value.index(after: colon)...])
        } else {
            host = value
            portText = nil
        }

        var port: Int?
        if let portText {
            guard !portText.isEmpty, portText.allSatisfy({ $0.isNumber }), let parsed = Int(portText), (1...65535).contains(parsed) else {
                return nil
            }
            port = parsed
        }
        let target = SshTarget(host: host, username: username, port: port)
        return isValid(target) ? target : nil
    }

    public static func shellQuote(_ value: String) -> String {
        "'\(value.replacingOccurrences(of: "'", with: "'\\''"))'"
    }

    private static func isIPv6(_ value: String) -> Bool {
        guard !value.contains("%") else { return false }
        var addr = in6_addr()
        return value.withCString { inet_pton(AF_INET6, $0, &addr) == 1 }
    }

    private static func isValid(_ target: SshTarget) -> Bool {
        if let port = target.port, !(1...65535).contains(port) { return false }
        if let user = target.username {
            guard (1...64).contains(user.count) else { return false }
            guard let first = user.first, first == "_" || isAsciiLetterOrDigit(first) else { return false }
            guard user.allSatisfy({ isAsciiLetterOrDigit($0) || $0 == "_" || $0 == "-" || $0 == "." }) else { return false }
        }
        let host = target.host
        if isIPv6(host) { return true }
        if isIPv4(host) { return true }
        guard (1...253).contains(host.count) else { return false }
        let labels = host.hasSuffix(".") ? String(host.dropLast()).split(separator: ".", omittingEmptySubsequences: false) : host.split(separator: ".", omittingEmptySubsequences: false)
        guard !labels.isEmpty else { return false }
        return labels.allSatisfy { label in
            (1...63).contains(label.count) &&
                isAsciiLetterOrDigit(label.first!) &&
                isAsciiLetterOrDigit(label.last!) &&
                label.allSatisfy { isAsciiLetterOrDigit($0) || $0 == "-" }
        }
    }

    private static func isIPv4(_ host: String) -> Bool {
        var addr = in_addr()
        return host.withCString { inet_pton(AF_INET, $0, &addr) == 1 }
    }

    private static func isAsciiLetterOrDigit(_ c: Character) -> Bool {
        guard let scalar = c.unicodeScalars.first, c.unicodeScalars.count == 1 else { return false }
        return (scalar >= "a" && scalar <= "z") || (scalar >= "A" && scalar <= "Z") || (scalar >= "0" && scalar <= "9")
    }
}
