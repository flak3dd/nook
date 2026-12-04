import Foundation

/// A single redacted secret leak finding reported by `nook guard`. Never holds raw secret values.
public struct SecretLeakFinding: Equatable, Hashable, Codable, Sendable, Identifiable {
    public let id: UUID
    public let filePath: String
    public let lineNumber: Int
    public let ruleName: String
    public let suggestedKey: String
    public let suggestedFolder: String
    public let redactedPreview: String

    public init(
        id: UUID = UUID(),
        filePath: String,
        lineNumber: Int,
        ruleName: String,
        suggestedKey: String,
        suggestedFolder: String,
        redactedPreview: String
    ) {
        self.id = id
        self.filePath = filePath
        self.lineNumber = lineNumber
        self.ruleName = ruleName
        self.suggestedKey = suggestedKey
        self.suggestedFolder = suggestedFolder
        self.redactedPreview = redactedPreview
    }
}

/// Summary report emitted by `RepoSecretGuard`.
public struct SecretGuardReport: Equatable, Codable, Sendable {
    public let scannedFileCount: Int
    public let findings: [SecretLeakFinding]

    public var passed: Bool { findings.isEmpty }

    public init(scannedFileCount: Int, findings: [SecretLeakFinding]) {
        self.scannedFileCount = scannedFileCount
        self.findings = findings
    }
}

public enum RepoSecretGuardError: LocalizedError, Sendable {
    case notAGitRepository(String)
    case hookAlreadyExists(String)
    case gitCommandFailed(String)

    public var errorDescription: String? {
        switch self {
        case .notAGitRepository(let path):
            return "No .git directory found at '\(path)'."
        case .hookAlreadyExists(let path):
            return "An existing non-Nook pre-commit hook already exists at '\(path)'. Pass --force to overwrite."
        case .gitCommandFailed(let msg):
            return "Git command failed: \(msg)"
        }
    }
}

/// Fast pre-commit and directory secret leak scanner that always emits redacted previews only.
public enum RepoSecretGuard {
    private static let nookHookMarker = "# nook-guard-managed-hook"

    private static let skippedDirectoryNames: Set<String> = [
        ".git", "node_modules", ".build", "build", "bin", "obj", "dist",
        ".venv", "venv", "__pycache__", ".next", ".turbo", "Pods", "DerivedData"
    ]

    private static let skippedExtensions: Set<String> = [
        "png", "jpg", "jpeg", "gif", "webp", "ico", "icns", "pdf",
        "zip", "tar", "gz", "tgz", "7z", "dmg", "exe", "dll", "dylib", "so", "a", "o",
        "woff", "woff2", "ttf", "otf", "mp4", "mov", "mp3", "wav",
        "nook", "nookbackup", "bak", "sqlite", "db", "lock"
    ]

    private struct TokenRule {
        let name: String
        let suggestedKey: String
        let pattern: String
    }

    private static let tokenRules: [TokenRule] = [
        TokenRule(name: "PEM Private Key", suggestedKey: "PRIVATE_KEY", pattern: #"-----BEGIN (?:RSA |EC |DSA |OPENSSH |PGP )?PRIVATE KEY-----"#),
        TokenRule(name: "AWS Access Key ID", suggestedKey: "AWS_ACCESS_KEY_ID", pattern: #"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b"#),
        TokenRule(name: "GitHub Token", suggestedKey: "GITHUB_TOKEN", pattern: #"\b(?:gh[pousr]_[A-Za-z0-9_]{20,}|github_pat_[A-Za-z0-9_]{22,})\b"#),
        TokenRule(name: "Stripe Secret Key", suggestedKey: "STRIPE_SECRET_KEY", pattern: #"\b(?:sk|rk)_(?:live|test)_[0-9a-zA-Z]{16,}\b"#),
        TokenRule(name: "Anthropic API Key", suggestedKey: "ANTHROPIC_API_KEY", pattern: #"\bsk-ant-[A-Za-z0-9_-]{20,}\b"#),
        TokenRule(name: "OpenAI API Key", suggestedKey: "OPENAI_API_KEY", pattern: #"\bsk-(?:proj-)?[A-Za-z0-9_-]{24,}\b"#),
        TokenRule(name: "Slack Token", suggestedKey: "SLACK_TOKEN", pattern: #"\bxox[baprs]-[0-9A-Za-z-]{14,}\b"#),
        TokenRule(name: "Google API Key", suggestedKey: "GOOGLE_API_KEY", pattern: #"\bAIza[0-9A-Za-z_-]{35}\b"#),
        TokenRule(name: "Cloudflare / Bearer JWT", suggestedKey: "AUTH_JWT", pattern: #"\beyJ[A-Za-z0-9_-]{12,}\.eyJ[A-Za-z0-9_-]{12,}\.[A-Za-z0-9_-]{12,}\b"#)
    ]

    private static let envAssignmentPattern =
        #"(?i)^\s*(?:export\s+)?([A-Z][A-Z0-9_]{2,}(?:SECRET|TOKEN|API_KEY|APIKEY|PASSWORD|PASSWD|PRIVATE_KEY|ACCESS_KEY|AUTH_KEY|CLIENT_SECRET|WEBHOOK_SECRET|DATABASE_URL))\s*[:=]\s*["']?([^\s"'#]{10,})["']?"#

    /// Masks a secret value so raw credentials are never printed in terminal output, CI logs, or MCP payloads.
    public static func redactSecret(_ raw: String) -> String {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed.hasPrefix("-----BEGIN") {
            return "-----BEGIN [REDACTED PRIVATE KEY]-----"
        }
        guard trimmed.count > 10 else {
            return "••••••••"
        }
        let prefix = trimmed.prefix(min(6, trimmed.count / 3))
        let suffix = trimmed.suffix(4)
        return "\(prefix)••••\(suffix)"
    }

    /// Scans a single text buffer for leaked credentials.
    public static func scanText(
        _ content: String,
        filePath: String,
        defaultFolder: String = "repo-secrets"
    ) -> [SecretLeakFinding] {
        let lowerPath = filePath.lowercased()
        if lowerPath.hasSuffix(".example") || lowerPath.hasSuffix(".sample") || lowerPath.hasSuffix(".template") {
            return []
        }

        let compiledTokenRules: [(TokenRule, NSRegularExpression)] = tokenRules.compactMap { rule in
            guard let regex = try? NSRegularExpression(pattern: rule.pattern, options: []) else { return nil }
            return (rule, regex)
        }
        let envRegex = try? NSRegularExpression(pattern: envAssignmentPattern, options: [])

        var findings: [SecretLeakFinding] = []
        let lines = content.components(separatedBy: .newlines)

        for (index, line) in lines.enumerated() {
            let trimmed = line.trimmingCharacters(in: .whitespaces)
            if trimmed.isEmpty || trimmed.contains("nook://") || trimmed.contains("nook-guard:ignore") {
                continue
            }

            let nsLine = line as NSString
            let fullRange = NSRange(location: 0, length: nsLine.length)
            var matchedOnLine = false

            for (rule, regex) in compiledTokenRules {
                let matches = regex.matches(in: line, range: fullRange)
                for match in matches {
                    let raw = nsLine.substring(with: match.range)
                    if isLikelyPlaceholder(raw) { continue }
                    findings.append(SecretLeakFinding(
                        filePath: filePath,
                        lineNumber: index + 1,
                        ruleName: rule.name,
                        suggestedKey: rule.suggestedKey,
                        suggestedFolder: defaultFolder,
                        redactedPreview: redactSecret(raw)
                    ))
                    matchedOnLine = true
                }
            }

            if !matchedOnLine, let envRegex, let match = envRegex.firstMatch(in: line, range: fullRange), match.numberOfRanges >= 3 {
                let key = nsLine.substring(with: match.range(at: 1))
                let val = nsLine.substring(with: match.range(at: 2))
                if !isLikelyPlaceholder(val) && !val.hasPrefix("$") && !val.contains("{{") && !val.contains("process.env") {
                    findings.append(SecretLeakFinding(
                        filePath: filePath,
                        lineNumber: index + 1,
                        ruleName: "Hardcoded Secret Assignment",
                        suggestedKey: key.uppercased(),
                        suggestedFolder: defaultFolder,
                        redactedPreview: redactSecret(val)
                    ))
                }
            }
        }

        return findings
    }

    /// Recursively scans files under a directory (skipping build/vendor/git/binary files).
    public static func scanDirectory(_ rootURL: URL, maxFiles: Int = 1500) -> SecretGuardReport {
        let fm = FileManager.default
        let folderName = rootURL.lastPathComponent.isEmpty ? "repo-secrets" : rootURL.lastPathComponent
        var isDir: ObjCBool = false
        guard fm.fileExists(atPath: rootURL.path, isDirectory: &isDir) else {
            return SecretGuardReport(scannedFileCount: 0, findings: [])
        }

        if !isDir.boolValue {
            guard let text = try? String(contentsOf: rootURL, encoding: .utf8) else {
                return SecretGuardReport(scannedFileCount: 0, findings: [])
            }
            let findings = scanText(text, filePath: rootURL.lastPathComponent, defaultFolder: folderName)
            return SecretGuardReport(scannedFileCount: 1, findings: findings)
        }

        guard let enumerator = fm.enumerator(
            at: rootURL,
            includingPropertiesForKeys: [.isDirectoryKey, .fileSizeKey],
            options: []
        ) else {
            return SecretGuardReport(scannedFileCount: 0, findings: [])
        }

        var scanned = 0
        var findings: [SecretLeakFinding] = []
        let basePath = rootURL.standardizedFileURL.path

        for case let fileURL as URL in enumerator {
            if scanned >= maxFiles { break }
            let values = try? fileURL.resourceValues(forKeys: [.isDirectoryKey, .fileSizeKey])
            if values?.isDirectory == true {
                if skippedDirectoryNames.contains(fileURL.lastPathComponent) {
                    enumerator.skipDescendants()
                }
                continue
            }
            if skippedExtensions.contains(fileURL.pathExtension.lowercased()) { continue }
            if let size = values?.fileSize, size > 512 * 1024 { continue }
            guard let text = try? String(contentsOf: fileURL, encoding: .utf8) else { continue }

            scanned += 1
            let fullPath = fileURL.standardizedFileURL.path
            let relPath = fullPath.hasPrefix(basePath + "/")
                ? String(fullPath.dropFirst(basePath.count + 1))
                : fileURL.lastPathComponent
            findings.append(contentsOf: scanText(text, filePath: relPath, defaultFolder: folderName))
        }

        return SecretGuardReport(scannedFileCount: scanned, findings: findings)
    }

    /// Scans only git-staged file blobs (`git diff --cached`) without reading unstaged files.
    public static func scanStagedGitFiles(in repoURL: URL) throws -> SecretGuardReport {
        let listOut = try runGit(["diff", "--cached", "--name-only", "--diff-filter=ACM"], cwd: repoURL)
        let paths = listOut
            .components(separatedBy: .newlines)
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
            .filter { !$0.isEmpty }

        let folderName = repoURL.lastPathComponent.isEmpty ? "repo-secrets" : repoURL.lastPathComponent
        var scanned = 0
        var findings: [SecretLeakFinding] = []

        for relPath in paths {
            let ext = (relPath as NSString).pathExtension.lowercased()
            if skippedExtensions.contains(ext) { continue }
            guard let blob = try? runGit(["show", ":\(relPath)"], cwd: repoURL) else { continue }
            scanned += 1
            findings.append(contentsOf: scanText(blob, filePath: relPath, defaultFolder: folderName))
        }

        return SecretGuardReport(scannedFileCount: scanned, findings: findings)
    }

    /// Installs a clean `.git/hooks/pre-commit` script invoking `nook-cli guard --staged`.
    @discardableResult
    public static func installPreCommitHook(in repoURL: URL, cliPath: String, force: Bool = false) throws -> URL {
        let gitDir = repoURL.appendingPathComponent(".git", isDirectory: true)
        guard FileManager.default.fileExists(atPath: gitDir.path) else {
            throw RepoSecretGuardError.notAGitRepository(repoURL.path)
        }
        let hooksDir = gitDir.appendingPathComponent("hooks", isDirectory: true)
        try FileManager.default.createDirectory(at: hooksDir, withIntermediateDirectories: true)
        let hookURL = hooksDir.appendingPathComponent("pre-commit")

        if FileManager.default.fileExists(atPath: hookURL.path),
           let existing = try? String(contentsOf: hookURL, encoding: .utf8),
           !existing.contains(nookHookMarker),
           !force {
            throw RepoSecretGuardError.hookAlreadyExists(hookURL.path)
        }

        let escapedCLI = cliPath.replacingOccurrences(of: "\"", with: "\\\"")
        let script = """
        #!/usr/bin/env bash
        \(nookHookMarker)
        set -euo pipefail
        "\(escapedCLI)" guard --staged
        """
        try Data(script.utf8).write(to: hookURL, options: [.atomic])
        try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: hookURL.path)
        return hookURL
    }

    private static func isLikelyPlaceholder(_ raw: String) -> Bool {
        let lower = raw.lowercased()
        let markers = [
            "example", "placeholder", "changeme", "your_", "your-", "replace_me",
            "dummy", "sample", "xxxx", "00000000", "1234567890", "abcdefg", "fake_"
        ]
        if markers.contains(where: { lower.contains($0) }) { return true }
        let uniqueChars = Set(lower)
        return uniqueChars.count <= 3
    }

    private static func runGit(_ arguments: [String], cwd: URL) throws -> String {
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/usr/bin/env")
        proc.arguments = ["git"] + arguments
        proc.currentDirectoryURL = cwd
        let outPipe = Pipe()
        let errPipe = Pipe()
        proc.standardOutput = outPipe
        proc.standardError = errPipe
        try proc.run()
        let outData = outPipe.fileHandleForReading.readDataToEndOfFile()
        let errData = errPipe.fileHandleForReading.readDataToEndOfFile()
        proc.waitUntilExit()
        if proc.terminationStatus != 0 {
            let errText = String(data: errData, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? "exit \(proc.terminationStatus)"
            throw RepoSecretGuardError.gitCommandFailed(errText)
        }
        return String(data: outData, encoding: .utf8) ?? ""
    }
}
