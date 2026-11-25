import Foundation

/// A single key drift item between a local `.env` file and a Nook vault folder.
public struct DotEnvDriftEntry: Identifiable, Equatable, Sendable {
    public enum Status: String, Sendable {
        case missingInLocal
        case missingInVault
        case differentValue
    }

    public var id: String { "\(status.rawValue):\(key)" }
    public let key: String
    public let status: Status
    public let vaultValue: String?
    public let localValue: String?

    public init(key: String, status: Status, vaultValue: String?, localValue: String?) {
        self.key = key
        self.status = status
        self.vaultValue = vaultValue
        self.localValue = localValue
    }
}

/// Summary of differences between a local `.env` file and a Nook vault folder.
public struct DotEnvDiffReport: Equatable, Sendable {
    public let folderName: String
    public let missingInLocal: [DotEnvDriftEntry]
    public let missingInVault: [DotEnvDriftEntry]
    public let differentValues: [DotEnvDriftEntry]
    public let matchingCount: Int

    public var totalDriftCount: Int {
        missingInLocal.count + missingInVault.count + differentValues.count
    }

    public var allDrifts: [DotEnvDriftEntry] {
        missingInLocal + differentValues + missingInVault
    }
}

/// Compares local `.env` files against Nook vault folders and synchronizes keys in either direction.
public enum DotEnvDiffEngine {
    public static func parseDotEnv(_ content: String) -> [String: String] {
        var vars: [String: String] = [:]
        let normalized = content.replacingOccurrences(of: "\r\n", with: "\n")
        for rawLine in normalized.components(separatedBy: "\n") {
            var line = rawLine.trimmingCharacters(in: .whitespaces)
            if line.isEmpty || line.hasPrefix("#") { continue }
            if line.hasPrefix("export ") {
                line = String(line.dropFirst("export ".count)).trimmingCharacters(in: .whitespaces)
            }
            guard let eqIdx = line.firstIndex(of: "=") else { continue }
            let key = String(line[..<eqIdx]).trimmingCharacters(in: .whitespaces)
            guard !key.isEmpty else { continue }
            var val = String(line[line.index(after: eqIdx)...]).trimmingCharacters(in: .whitespaces)
            if (val.hasPrefix("\"") && val.hasSuffix("\"") && val.count >= 2) ||
               (val.hasPrefix("'") && val.hasSuffix("'") && val.count >= 2) {
                val = String(val.dropFirst().dropLast())
            } else if let commentRange = val.range(of: " #") {
                val = String(val[..<commentRange.lowerBound]).trimmingCharacters(in: .whitespaces)
            }
            vars[key] = val
        }
        return vars
    }

    public static func diff(folderName: String, vaultVars: [String: String], localDotEnvContent: String) -> DotEnvDiffReport {
        let localVars = parseDotEnv(localDotEnvContent)
        let allKeys = Set(vaultVars.keys).union(localVars.keys).sorted()

        var missingInLocal: [DotEnvDriftEntry] = []
        var missingInVault: [DotEnvDriftEntry] = []
        var differentValues: [DotEnvDriftEntry] = []
        var matchingCount = 0

        for key in allKeys {
            let vVal = vaultVars[key]
            let lVal = localVars[key]
            switch (vVal, lVal) {
            case (let v?, nil):
                missingInLocal.append(DotEnvDriftEntry(key: key, status: .missingInLocal, vaultValue: v, localValue: nil))
            case (nil, let l?):
                missingInVault.append(DotEnvDriftEntry(key: key, status: .missingInVault, vaultValue: nil, localValue: l))
            case (let v?, let l?):
                if v == l {
                    matchingCount += 1
                } else {
                    differentValues.append(DotEnvDriftEntry(key: key, status: .differentValue, vaultValue: v, localValue: l))
                }
            case (nil, nil):
                break
            }
        }

        return DotEnvDiffReport(
            folderName: folderName,
            missingInLocal: missingInLocal,
            missingInVault: missingInVault,
            differentValues: differentValues,
            matchingCount: matchingCount
        )
    }

    /// Patches an existing `.env` string with Nook vault values while preserving comments and key ordering.
    public static func patchDotEnvContent(_ existingContent: String, applying vaultVars: [String: String]) -> String {
        let normalized = existingContent.replacingOccurrences(of: "\r\n", with: "\n")
        var lines = normalized.isEmpty ? [] : normalized.components(separatedBy: "\n")
        var updatedKeys = Set<String>()

        for i in lines.indices {
            var trimmed = lines[i].trimmingCharacters(in: .whitespaces)
            if trimmed.isEmpty || trimmed.hasPrefix("#") { continue }
            var hadExport = false
            if trimmed.hasPrefix("export ") {
                hadExport = true
                trimmed = String(trimmed.dropFirst("export ".count)).trimmingCharacters(in: .whitespaces)
            }
            guard let eqIdx = trimmed.firstIndex(of: "=") else { continue }
            let key = String(trimmed[..<eqIdx]).trimmingCharacters(in: .whitespaces)
            if let newVal = vaultVars[key] {
                let prefix = hadExport ? "export " : ""
                lines[i] = "\(prefix)\(key)=\(formatEnvValue(newVal))"
                updatedKeys.insert(key)
            }
        }

        let remaining = vaultVars.keys.filter { !updatedKeys.contains($0) }.sorted()
        if !remaining.isEmpty {
            if let last = lines.last, !last.trimmingCharacters(in: .whitespaces).isEmpty {
                lines.append("")
            }
            lines.append("# Synced from Nook")
            for key in remaining {
                if let val = vaultVars[key] {
                    lines.append("\(key)=\(formatEnvValue(val))")
                }
            }
        }

        return lines.joined(separator: "\n").trimmingCharacters(in: .newlines) + "\n"
    }

    private static func formatEnvValue(_ value: String) -> String {
        if value.contains(" ") || value.contains("#") || value.contains("\"") {
            let escaped = value.replacingOccurrences(of: "\"", with: "\\\"")
            return "\"\(escaped)\""
        }
        return value
    }
}
