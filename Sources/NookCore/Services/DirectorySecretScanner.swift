import Foundation

/// Options controlling recursive directory scanning for keys, APIs, `.env` configs, and private keys.
public struct DirectoryScanOptions: Equatable, Sendable {
    /// When true, also scans `.env.example`, `.env.sample`, `.env.template`, and empty template slots.
    public var includeExampleTemplates: Bool
    /// When true, scans source code, scripts, and docs for high-confidence API keys, tokens, and credential URIs.
    public var scanCodeFilesForAPIKeys: Bool
    /// Maximum directory recursion depth (0 = root directory only).
    public var maxDepth: Int
    /// Maximum individual file size in bytes to read and scan.
    public var maxFileSizeBytes: Int
    /// Upper bound on total files inspected so accidental root scans stay bounded.
    public var maxFilesToScan: Int

    public init(
        includeExampleTemplates: Bool = false,
        scanCodeFilesForAPIKeys: Bool = true,
        maxDepth: Int = 8,
        maxFileSizeBytes: Int = 512 * 1024,
        maxFilesToScan: Int = 4_000
    ) {
        self.includeExampleTemplates = includeExampleTemplates
        self.scanCodeFilesForAPIKeys = scanCodeFilesForAPIKeys
        self.maxDepth = maxDepth
        self.maxFileSizeBytes = maxFileSizeBytes
        self.maxFilesToScan = maxFilesToScan
    }
}

/// Classification of how a discovered file contributed credentials.
public enum DirectoryScanHitKind: String, Codable, Equatable, Hashable, Sendable {
    case dotEnv
    case config
    case privateKey
    case apiPattern

    public var displayName: String {
        switch self {
        case .dotEnv: return ".env"
        case .config: return "Config"
        case .privateKey: return "Private Key"
        case .apiPattern: return "API / Key"
        }
    }
}

/// Per-file summary returned by `DirectorySecretScanner`.
public struct DirectoryScanFileHit: Identifiable, Equatable, Hashable, Sendable {
    public let id: String
    public let relativePath: String
    public let kind: DirectoryScanHitKind
    public let extractedCount: Int

    public init(relativePath: String, kind: DirectoryScanHitKind, extractedCount: Int) {
        self.id = relativePath
        self.relativePath = relativePath
        self.kind = kind
        self.extractedCount = extractedCount
    }
}

/// Complete scan report plus organized `NoteItem` cards ready to load into a Nook folder.
public struct DirectoryScanResult: Equatable, Sendable {
    public let rootPath: String
    public let folderName: String
    public let scannedFileCount: Int
    public let skippedDirectoriesCount: Int
    public let matchedFiles: [DirectoryScanFileHit]
    public let notes: [NoteItem]
    public let totalSecretCount: Int
    public let populatedSecretCount: Int
    public let hitFileLimit: Bool

    public init(
        rootPath: String,
        folderName: String,
        scannedFileCount: Int,
        skippedDirectoriesCount: Int,
        matchedFiles: [DirectoryScanFileHit],
        notes: [NoteItem],
        totalSecretCount: Int,
        populatedSecretCount: Int,
        hitFileLimit: Bool
    ) {
        self.rootPath = rootPath
        self.folderName = folderName
        self.scannedFileCount = scannedFileCount
        self.skippedDirectoriesCount = skippedDirectoriesCount
        self.matchedFiles = matchedFiles
        self.notes = notes
        self.totalSecretCount = totalSecretCount
        self.populatedSecretCount = populatedSecretCount
        self.hitFileLimit = hitFileLimit
    }
}

/// Recursively searches a directory tree for `.env` configs, JSON/YAML/TOML/INI/XML secrets,
/// private keys, and high-confidence API tokens, organizing everything into a clean Nook folder.
public enum DirectorySecretScanner {
    private struct ExtractedItem {
        let groupHint: String?
        let key: String
        let value: String
        let sourcePath: String
        let kind: DirectoryScanHitKind
        let categoryHint: NoteCategory?
        let forceMasked: Bool?
        let comment: String?
    }

    private struct TokenPattern {
        let provider: String
        let defaultLabel: String
        let category: NoteCategory
        let regex: NSRegularExpression
    }

    // MARK: - Ignore Lists

    private static let ignoredDirectoryNames: Set<String> = [
        ".git", ".svn", ".hg", "node_modules", ".pnpm-store", ".yarn", "bower_components",
        ".build", "build", "dist", "out", "target", "bin", "obj", "vendor", "pods",
        ".venv", "venv", "__pycache__", ".pytest_cache", ".mypy_cache", ".ruff_cache",
        ".next", ".nuxt", ".turbo", ".cache", ".gradle", ".idea", ".vs", ".vscode-test",
        "deriveddata", "coverage", ".terraform", ".direnv", "nookdata", "carthage", ".nuget"
    ]

    private static let ignoredBinaryExtensions: Set<String> = [
        "png", "jpg", "jpeg", "gif", "webp", "svg", "ico", "icns", "bmp", "tiff",
        "pdf", "zip", "tar", "gz", "tgz", "bz2", "xz", "7z", "rar",
        "exe", "dll", "dylib", "so", "a", "o", "class", "jar", "war", "wasm",
        "sqlite", "sqlite3", "db", "lock", "nook", "nookbackup",
        "woff", "woff2", "ttf", "otf", "eot",
        "mp3", "mp4", "mov", "avi", "mkv", "wav", "flac",
        "dmg", "pkg", "msi", "pdb", "nupkg", "map", "pub"
    ]

    private static let ignoredLockFileNames: Set<String> = [
        "package-lock.json", "yarn.lock", "pnpm-lock.yaml", "cargo.lock",
        "package.resolved", "composer.lock", "gemfile.lock", "poetry.lock", "bun.lockb"
    ]

    private static let configExtensions: Set<String> = [
        "json", "jsonc", "yaml", "yml", "toml", "ini", "cfg", "conf",
        "properties", "tfvars", "config", "xml", "hcl"
    ]

    private static let codeAndDocExtensions: Set<String> = [
        "ts", "tsx", "js", "jsx", "mjs", "cjs", "py", "swift", "cs", "go",
        "rb", "rs", "php", "java", "kt", "kts", "scala", "dart", "ex", "exs",
        "sh", "zsh", "bash", "fish", "ps1", "bat", "cmd",
        "md", "txt", "http", "rest", "sql", "dockerfile", "makefile"
    ]

    private static let privateKeyExtensions: Set<String> = [
        "pem", "key", "p8", "ppk", "asc"
    ]

    private static let privateKeyExactNames: Set<String> = [
        "id_rsa", "id_ed25519", "id_ecdsa", "id_dsa"
    ]

    private static let sensitiveKeyTokens: [String] = [
        "TOKEN", "SECRET", "PASSWORD", "PASSWD", "API_KEY", "APIKEY", "ACCESS_KEY",
        "PRIVATE_KEY", "AUTH_KEY", "AUTH_TOKEN", "CLIENT_SECRET", "SIGNING_KEY",
        "ENCRYPTION_KEY", "MASTER_KEY", "WEBHOOK", "BEARER", "CREDENTIAL",
        "CONNECTION_STRING", "CONNECTIONSTRING", "DATABASE_URL", "DB_PASS", "DSN",
        "APP_KEY", "JWT", "OAUTH", "SERVICE_KEY", "ANON_KEY", "AUTHTOKEN", "PASS"
    ]

    private static let contextKeyTokens: [String] = [
        "URL", "URI", "ENDPOINT", "HOST", "PORT", "REGION", "PROJECT_ID", "CLIENT_ID",
        "APP_ID", "ACCOUNT_ID", "USERNAME", "USER", "EMAIL", "HANDLE", "BUCKET",
        "DATABASE", "DB_NAME", "ORG", "TENANT", "ISSUER", "DOMAIN", "BASE_URL"
    ]

    private static let publicSuffixes: [String] = [
        "_URL", "_URI", "_HOST", "_PORT", "_HANDLE", "_USERNAME", "_EMAIL",
        "_URN", "_ID", "_REGION", "_ENV", "_USER", "_DOMAIN", "_ENDPOINT", "_BUCKET", "_NAME"
    ]

    private static let publicExactKeys: Set<String> = [
        "URL", "URI", "HOST", "PORT", "USERNAME", "EMAIL", "HANDLE", "ID", "REGION", "ENV", "DOMAIN", "ENDPOINT"
    ]

    private static let knownServiceAliases: [String: String] = [
        "OPENAI": "OpenAI",
        "ANTHROPIC": "Anthropic",
        "CLAUDE": "Anthropic",
        "GEMINI": "Google / Gemini",
        "GOOGLE": "Google / Gemini",
        "GCP": "Google / Gemini",
        "FIREBASE": "Firebase",
        "STRIPE": "Stripe",
        "AWS": "AWS",
        "GITHUB": "GitHub",
        "GH": "GitHub",
        "CLOUDFLARE": "Cloudflare",
        "CF": "Cloudflare",
        "SUPABASE": "Supabase",
        "SLACK": "Slack",
        "DISCORD": "Discord",
        "SENDGRID": "SendGrid",
        "RESEND": "Resend",
        "SMTP": "Email / SMTP",
        "MAIL": "Email / SMTP",
        "MAILGUN": "Email / SMTP",
        "POSTMARK": "Email / SMTP",
        "DATABASE": "Database",
        "DB": "Database",
        "POSTGRES": "Database",
        "POSTGRESQL": "Database",
        "PG": "Database",
        "MYSQL": "Database",
        "MONGO": "Database",
        "MONGODB": "Database",
        "REDIS": "Redis",
        "TWILIO": "Twilio",
        "SENTRY": "Sentry",
        "DATADOG": "Datadog",
        "DD": "Datadog",
        "VERCEL": "Vercel",
        "RAILWAY": "Railway",
        "CLERK": "Clerk",
        "AUTH0": "Auth0",
        "JWT": "Auth / JWT",
        "OAUTH": "OAuth",
        "NEXTAUTH": "Auth / JWT",
        "LINEAR": "Linear",
        "GROQ": "Groq",
        "HF": "Hugging Face",
        "HUGGINGFACE": "Hugging Face",
        "REPLICATE": "Replicate",
        "PERPLEXITY": "Perplexity",
        "PPLX": "Perplexity",
        "DO": "DigitalOcean",
        "DIGITALOCEAN": "DigitalOcean",
        "NPM": "npm",
        "PYPI": "PyPI",
        "MASTODON": "Mastodon",
        "BSKY": "Bluesky",
        "REDDIT": "Reddit",
        "THREADS": "Threads",
        "LINKEDIN": "LinkedIn",
        "IG": "Instagram",
        "META": "Meta",
        "FB": "Facebook",
        "X": "X (Twitter)",
        "TWITTER": "X (Twitter)",
        "PAYPAL": "PayPal",
        "TELEGRAM": "Telegram",
        "SOCIALOPS": "Social Ops",
        "SSH": "SSH"
    ]

    private static let tokenPatterns: [TokenPattern] = {
        let defs: [(String, String, NoteCategory, String)] = [
            ("Anthropic", "ANTHROPIC_API_KEY", .apiKey, #"sk-ant-[A-Za-z0-9_-]{20,}"#),
            ("OpenAI", "OPENAI_API_KEY", .apiKey, #"sk-(?:proj-|svcacct-)?[A-Za-z0-9_-]{24,}"#),
            ("GitHub", "GITHUB_TOKEN", .apiKey, #"(?:ghp|gho|ghu|ghs)_[A-Za-z0-9]{36}\b|github_pat_[A-Za-z0-9_]{22,}"#),
            ("AWS", "AWS_ACCESS_KEY_ID", .apiKey, #"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b"#),
            ("Stripe", "STRIPE_KEY", .apiKey, #"\b(?:sk_live|sk_test|rk_live|rk_test|whsec)_[A-Za-z0-9]{16,}\b"#),
            ("Google / Gemini", "GOOGLE_API_KEY", .apiKey, #"\bAIza[0-9A-Za-z_-]{35}\b"#),
            ("Slack", "SLACK_TOKEN", .apiKey, #"\bxox[baprs]-[0-9A-Za-z-]{10,}\b"#),
            ("Slack", "SLACK_WEBHOOK_URL", .apiKey, #"https://hooks\.slack\.com/services/[A-Za-z0-9/_-]{16,}"#),
            ("Discord", "DISCORD_WEBHOOK_URL", .apiKey, #"https://discord(?:app)?\.com/api/webhooks/[0-9]+/[A-Za-z0-9_-]{20,}"#),
            ("SendGrid", "SENDGRID_API_KEY", .apiKey, #"\bSG\.[A-Za-z0-9_-]{16,}\.[A-Za-z0-9_-]{16,}\b"#),
            ("Resend", "RESEND_API_KEY", .apiKey, #"\bre_[A-Za-z0-9_]{20,}\b"#),
            ("Hugging Face", "HF_TOKEN", .apiKey, #"\bhf_[A-Za-z0-9]{25,}\b"#),
            ("Groq", "GROQ_API_KEY", .apiKey, #"\bgsk_[A-Za-z0-9]{25,}\b"#),
            ("Perplexity", "PERPLEXITY_API_KEY", .apiKey, #"\bpplx-[A-Za-z0-9]{25,}\b"#),
            ("Linear", "LINEAR_API_KEY", .apiKey, #"\blin_api_[A-Za-z0-9]{25,}\b"#),
            ("Replicate", "REPLICATE_API_TOKEN", .apiKey, #"\br8_[A-Za-z0-9]{25,}\b"#),
            ("Supabase", "SUPABASE_KEY", .apiKey, #"\b(?:sbp_[A-Za-z0-9]{20,}|sb_secret_[A-Za-z0-9_-]{20,})\b"#),
            ("npm", "NPM_TOKEN", .apiKey, #"\bnpm_[A-Za-z0-9]{30,}\b"#),
            ("PyPI", "PYPI_TOKEN", .apiKey, #"\bpypi-AgEI[A-Za-z0-9_-]{20,}\b"#),
            ("DigitalOcean", "DIGITALOCEAN_TOKEN", .apiKey, #"\bdop_v1_[a-f0-9]{64}\b"#),
            ("Database", "DATABASE_URL", .server, #"\b(?:postgres|postgresql|mysql|mongodb(?:\+srv)?|redis|rediss|amqp|amqps)://[^:\s"'`<>]+:[^@\s"'`<>]+@[^\s"'`<>]+"#),
            ("2FA (TOTP)", "TOTP_URI", .secret, #"otpauth://totp/[^\s"'`<>]+"#)
        ]
        return defs.compactMap { provider, label, cat, pattern in
            guard let regex = try? NSRegularExpression(pattern: pattern, options: []) else { return nil }
            return TokenPattern(provider: provider, defaultLabel: label, category: cat, regex: regex)
        }
    }()

    private static let codeAssignmentRegex: NSRegularExpression? = try? NSRegularExpression(
        pattern: #"(?:export\s+|\$env:|set\s+|const\s+|let\s+|var\s+)?([A-Za-z_][A-Za-z0-9_]{2,56})\s*[:=]\s*["']([^"'\r\n]{10,256})["']"#,
        options: []
    )

    // MARK: - Public API

    /// Recursively scans `directoryURL` and returns organized `NoteItem` cards ready to insert into Nook.
    public static func scan(
        directoryURL: URL,
        folderName: String? = nil,
        options: DirectoryScanOptions = DirectoryScanOptions(),
        now: Date = Date()
    ) -> DirectoryScanResult {
        let rootURL = directoryURL.standardizedFileURL
        let defaultFolder = rootURL.lastPathComponent.trimmingCharacters(in: .whitespacesAndNewlines)
        let cleanFolder: String = {
            if let explicit = folderName?.trimmingCharacters(in: .whitespacesAndNewlines), !explicit.isEmpty {
                return explicit
            }
            return defaultFolder.isEmpty ? "Scanned Folder" : defaultFolder
        }()

        let fm = FileManager.default
        var isDir: ObjCBool = false
        guard fm.fileExists(atPath: rootURL.path, isDirectory: &isDir), isDir.boolValue else {
            return DirectoryScanResult(
                rootPath: rootURL.path,
                folderName: cleanFolder,
                scannedFileCount: 0,
                skippedDirectoriesCount: 0,
                matchedFiles: [],
                notes: [],
                totalSecretCount: 0,
                populatedSecretCount: 0,
                hitFileLimit: false
            )
        }

        var scannedFiles = 0
        var skippedDirs = 0
        var hitLimit = false
        var allExtracted: [ExtractedItem] = []
        var fileHits: [DirectoryScanFileHit] = []

        func walk(dir: URL, relativePrefix: String, depth: Int) {
            guard depth <= options.maxDepth, !hitLimit else { return }
            let keys: [URLResourceKey] = [.isDirectoryKey, .isSymbolicLinkKey, .fileSizeKey, .isRegularFileKey]
            guard let entries = try? fm.contentsOfDirectory(
                at: dir,
                includingPropertiesForKeys: keys,
                options: []
            ) else {
                return
            }

            let sortedEntries = entries.sorted {
                $0.lastPathComponent.localizedCaseInsensitiveCompare($1.lastPathComponent) == .orderedAscending
            }

            for entry in sortedEntries {
                if scannedFiles >= options.maxFilesToScan {
                    hitLimit = true
                    return
                }

                guard let values = try? entry.resourceValues(forKeys: Set(keys)) else { continue }
                if values.isSymbolicLink == true { continue }

                let name = entry.lastPathComponent
                let relPath = relativePrefix.isEmpty ? name : "\(relativePrefix)/\(name)"

                if values.isDirectory == true {
                    if ignoredDirectoryNames.contains(name.lowercased()) {
                        skippedDirs += 1
                        continue
                    }
                    walk(dir: entry, relativePrefix: relPath, depth: depth + 1)
                    continue
                }

                guard values.isRegularFile == true else { continue }
                if let size = values.fileSize, size == 0 || size > options.maxFileSizeBytes {
                    continue
                }

                let lowerName = name.lowercased()
                if ignoredLockFileNames.contains(lowerName) { continue }
                let ext = entry.pathExtension.lowercased()
                if ignoredBinaryExtensions.contains(ext) { continue }
                if lowerName.hasSuffix(".min.js") || lowerName.hasSuffix(".min.css") { continue }

                let isDotEnv = isDotEnvFile(lowerName: lowerName)
                let isExample = isExampleTemplateFile(lowerName: lowerName)
                if isDotEnv && isExample && !options.includeExampleTemplates {
                    continue
                }

                let isPrivKeyFile = isPrivateKeyCandidate(lowerName: lowerName, ext: ext)
                let isConfig = isConfigFile(lowerName: lowerName, ext: ext)
                let isCodeOrDoc = codeAndDocExtensions.contains(ext) || lowerName == "dockerfile" || lowerName == "makefile"

                if !isDotEnv && !isPrivKeyFile && !isConfig && !(options.scanCodeFilesForAPIKeys && isCodeOrDoc) {
                    continue
                }

                scannedFiles += 1

                guard let data = try? Data(contentsOf: entry, options: [.mappedIfSafe]),
                      !looksBinary(data),
                      let content = decodeText(data) else {
                    continue
                }

                var fileItems: [ExtractedItem] = []
                var primaryHitKind: DirectoryScanHitKind = .apiPattern

                if isDotEnv {
                    primaryHitKind = .dotEnv
                    fileItems.append(contentsOf: extractDotEnv(
                        content: content,
                        relativePath: relPath,
                        includeEmpty: options.includeExampleTemplates
                    ))
                } else if isPrivKeyFile {
                    if let keyItem = extractPrivateKey(content: content, relativePath: relPath) {
                        primaryHitKind = .privateKey
                        fileItems.append(keyItem)
                    }
                } else if isConfig {
                    primaryHitKind = .config
                    fileItems.append(contentsOf: extractConfigFile(
                        content: content,
                        lowerName: lowerName,
                        ext: ext,
                        relativePath: relPath
                    ))
                }

                // Also scan for unmistakable API key patterns & private key blocks inside configs/code/docs
                if options.scanCodeFilesForAPIKeys && !isPrivKeyFile {
                    let existingValues = Set(fileItems.map(\.value))
                    let patternItems = extractPatternMatches(
                        content: content,
                        relativePath: relPath,
                        existingValues: existingValues,
                        isCodeFile: !isDotEnv && !isConfig
                    )
                    if !patternItems.isEmpty {
                        if fileItems.isEmpty {
                            primaryHitKind = .apiPattern
                        }
                        fileItems.append(contentsOf: patternItems)
                    }
                }

                if !fileItems.isEmpty {
                    allExtracted.append(contentsOf: fileItems)
                    fileHits.append(DirectoryScanFileHit(
                        relativePath: relPath,
                        kind: primaryHitKind,
                        extractedCount: fileItems.count
                    ))
                }
            }
        }

        walk(dir: rootURL, relativePrefix: "", depth: 0)

        let organizedNotes = organizeIntoNotes(
            items: allExtracted,
            folderName: cleanFolder,
            now: now
        )
        let allSecrets = organizedNotes.flatMap(\.secrets)
        let populatedCount = allSecrets.filter { !$0.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }.count

        return DirectoryScanResult(
            rootPath: rootURL.path,
            folderName: cleanFolder,
            scannedFileCount: scannedFiles,
            skippedDirectoriesCount: skippedDirs,
            matchedFiles: fileHits,
            notes: organizedNotes,
            totalSecretCount: allSecrets.count,
            populatedSecretCount: populatedCount,
            hitFileLimit: hitLimit
        )
    }

    // MARK: - File Type Heuristics

    private static func isDotEnvFile(lowerName: String) -> Bool {
        lowerName == ".env" ||
        lowerName.hasPrefix(".env.") ||
        lowerName.hasSuffix(".env") ||
        lowerName == ".dev.vars" ||
        lowerName == ".flaskenv" ||
        lowerName == "env.local"
    }

    private static func isExampleTemplateFile(lowerName: String) -> Bool {
        lowerName.contains(".example") ||
        lowerName.contains(".sample") ||
        lowerName.contains(".template") ||
        lowerName.contains(".dist") ||
        lowerName.contains(".default") ||
        lowerName.hasPrefix("example.")
    }

    private static func isPrivateKeyCandidate(lowerName: String, ext: String) -> Bool {
        if lowerName.hasSuffix(".pub") { return false }
        return privateKeyExtensions.contains(ext) || privateKeyExactNames.contains(lowerName)
    }

    private static func isConfigFile(lowerName: String, ext: String) -> Bool {
        if configExtensions.contains(ext) { return true }
        return lowerName == ".npmrc" ||
            lowerName == ".pypirc" ||
            lowerName == ".netrc" ||
            lowerName == "credentials" ||
            lowerName.hasSuffix("credentials") ||
            lowerName.hasSuffix(".secrets")
    }

    private static func looksBinary(_ data: Data) -> Bool {
        let sampleLen = min(data.count, 4096)
        return data.prefix(sampleLen).contains(0)
    }

    private static func decodeText(_ data: Data) -> String? {
        if let utf8 = String(data: data, encoding: .utf8) {
            return utf8
        }
        return String(data: data, encoding: .isoLatin1)
    }

    // MARK: - Tier 1: .env Extraction

    private static func extractDotEnv(
        content: String,
        relativePath: String,
        includeEmpty: Bool
    ) -> [ExtractedItem] {
        var results: [ExtractedItem] = []
        let lines = content.replacingOccurrences(of: "\r\n", with: "\n").components(separatedBy: "\n")
        var currentSection: String?

        for rawLine in lines {
            let trimmed = rawLine.trimmingCharacters(in: .whitespaces)
            if trimmed.isEmpty { continue }

            if trimmed.hasPrefix("#") {
                let body = trimmed.drop(while: { $0 == "#" }).trimmingCharacters(in: .whitespaces)
                if body.contains("---") || body.contains("===") || trimmed.hasPrefix("##") {
                    let clean = body.trimmingCharacters(in: CharacterSet(charactersIn: "-=* "))
                    if !clean.isEmpty { currentSection = clean }
                }
                continue
            }

            guard let kv = parseEnvAssignment(trimmed) else { continue }
            let trimmedVal = kv.value.trimmingCharacters(in: .whitespacesAndNewlines)
            if trimmedVal.isEmpty && !includeEmpty { continue }

            results.append(ExtractedItem(
                groupHint: nil,
                key: kv.key,
                value: kv.value,
                sourcePath: relativePath,
                kind: .dotEnv,
                categoryHint: nil,
                forceMasked: nil,
                comment: currentSection
            ))
        }
        return results
    }

    private static func parseEnvAssignment(_ line: String) -> (key: String, value: String)? {
        var working = line.trimmingCharacters(in: .whitespaces)
        if working.hasPrefix("export ") {
            working = String(working.dropFirst("export ".count)).trimmingCharacters(in: .whitespaces)
        }
        guard let eqIdx = working.firstIndex(of: "=") else { return nil }
        let rawKey = String(working[..<eqIdx]).trimmingCharacters(in: .whitespaces)
        guard isValidKeyName(rawKey) else { return nil }
        let rawVal = String(working[working.index(after: eqIdx)...]).trimmingCharacters(in: .whitespaces)
        let cleanedVal = stripQuotesAndInlineComment(rawVal)
        return (rawKey, cleanedVal)
    }

    private static func stripQuotesAndInlineComment(_ raw: String) -> String {
        guard !raw.isEmpty else { return "" }
        if raw.hasPrefix("\"") {
            // Find matching unescaped closing quote
            var result = ""
            var escaped = false
            var idx = raw.index(after: raw.startIndex)
            while idx < raw.endIndex {
                let ch = raw[idx]
                if escaped {
                    result.append(ch)
                    escaped = false
                } else if ch == "\\" {
                    escaped = true
                } else if ch == "\"" {
                    return result
                } else {
                    result.append(ch)
                }
                idx = raw.index(after: idx)
            }
            return raw.trimmingCharacters(in: CharacterSet(charactersIn: "\""))
        }
        if raw.hasPrefix("'") {
            if let endQuote = raw.dropFirst().firstIndex(of: "'") {
                return String(raw[raw.index(after: raw.startIndex)..<endQuote])
            }
            return raw.trimmingCharacters(in: CharacterSet(charactersIn: "'"))
        }
        // Unquoted: strip trailing ` # comment`
        if let range = raw.range(of: " #") ?? raw.range(of: "\t#") {
            return String(raw[..<range.lowerBound]).trimmingCharacters(in: .whitespaces)
        }
        return raw
    }

    // MARK: - Tier 2: Private Keys

    private static func extractPrivateKey(content: String, relativePath: String) -> ExtractedItem? {
        let trimmed = content.trimmingCharacters(in: .whitespacesAndNewlines)
        guard (trimmed.contains("-----BEGIN ") && trimmed.contains("PRIVATE KEY-----")) ||
              trimmed.contains("PuTTY-User-Key-File") else {
            return nil
        }
        let label = URL(fileURLWithPath: relativePath).lastPathComponent
        return ExtractedItem(
            groupHint: "SSH & Private Keys",
            key: label,
            value: trimmed,
            sourcePath: relativePath,
            kind: .privateKey,
            categoryHint: .secret,
            forceMasked: true,
            comment: nil
        )
    }

    // MARK: - Tier 3: Structured Config Files

    private static func extractConfigFile(
        content: String,
        lowerName: String,
        ext: String,
        relativePath: String
    ) -> [ExtractedItem] {
        if ext == "json" || ext == "jsonc" {
            return extractJSONConfig(content: content, relativePath: relativePath, stripComments: ext == "jsonc" || lowerName.contains("wrangler") || lowerName.contains("tsconfig"))
        }
        if lowerName == ".netrc" {
            return extractNetrc(content: content, relativePath: relativePath)
        }
        if ext == "xml" || ext == "config" {
            return extractXMLConfig(content: content, relativePath: relativePath)
        }
        // YAML, TOML, INI, .properties, .tfvars, .npmrc, .pypirc, AWS credentials
        return extractKeyValueConfig(content: content, lowerName: lowerName, relativePath: relativePath)
    }

    private static func extractJSONConfig(
        content: String,
        relativePath: String,
        stripComments: Bool
    ) -> [ExtractedItem] {
        let candidate = stripComments ? stripJSONCComments(content) : content
        let jsonData = candidate.data(using: .utf8) ?? Data()
        let parsedObj: Any?
        if let direct = try? JSONSerialization.jsonObject(with: jsonData) {
            parsedObj = direct
        } else if !stripComments,
                  let stripped = stripJSONCComments(content).data(using: .utf8),
                  let fallback = try? JSONSerialization.jsonObject(with: stripped) {
            parsedObj = fallback
        } else {
            parsedObj = nil
        }

        guard let root = parsedObj as? [String: Any] else { return [] }

        // Detect GCP / Firebase Service Account JSON
        if let typeStr = root["type"] as? String,
           typeStr == "service_account",
           let privKey = root["private_key"] as? String,
           !privKey.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            let project = (root["project_id"] as? String) ?? "GCP"
            let groupTitle = "GCP Service Account (\(project))"
            let fields = ["project_id", "client_email", "client_id", "private_key_id", "private_key", "token_uri"]
            return fields.compactMap { field in
                guard let val = root[field] as? String, !val.isEmpty else { return nil }
                return ExtractedItem(
                    groupHint: groupTitle,
                    key: field.uppercased(),
                    value: val,
                    sourcePath: relativePath,
                    kind: .config,
                    categoryHint: .apiKey,
                    forceMasked: field == "private_key" || field == "private_key_id",
                    comment: nil
                )
            }
        }

        var items: [ExtractedItem] = []

        func walkObject(_ dict: [String: Any], path: [String]) {
            var localSecrets: [(String, String)] = []
            var localContext: [(String, String)] = []

            for key in dict.keys.sorted() {
                let value = dict[key]
                if let nested = value as? [String: Any] {
                    walkObject(nested, path: path + [key])
                    continue
                }
                guard let strVal = scalarString(value) else { continue }
                let trimmedVal = strVal.trimmingCharacters(in: .whitespacesAndNewlines)
                guard !trimmedVal.isEmpty, !isPlaceholderValue(trimmedVal) else { continue }

                let combinedKey = normalizeConfigKey(path: path, leaf: key)
                let matchesToken = matchesAnyTokenPattern(trimmedVal) != nil
                if isSensitiveKeyName(key) || isSensitiveKeyName(combinedKey) || matchesToken {
                    localSecrets.append((combinedKey, trimmedVal))
                } else if isContextKeyName(key) {
                    localContext.append((combinedKey, trimmedVal))
                }
            }

            if !localSecrets.isEmpty {
                let sectionHint = path.last.flatMap { knownAliasOrCleanSection($0) }
                for (k, v) in localContext {
                    items.append(ExtractedItem(
                        groupHint: sectionHint,
                        key: k,
                        value: v,
                        sourcePath: relativePath,
                        kind: .config,
                        categoryHint: nil,
                        forceMasked: false,
                        comment: nil
                    ))
                }
                for (k, v) in localSecrets {
                    items.append(ExtractedItem(
                        groupHint: sectionHint,
                        key: k,
                        value: v,
                        sourcePath: relativePath,
                        kind: .config,
                        categoryHint: nil,
                        forceMasked: true,
                        comment: nil
                    ))
                }
            }
        }

        walkObject(root, path: [])
        return items
    }

    private static func extractKeyValueConfig(
        content: String,
        lowerName: String,
        relativePath: String
    ) -> [ExtractedItem] {
        let lines = content.replacingOccurrences(of: "\r\n", with: "\n").components(separatedBy: "\n")
        let isExplicitSecretFile = lowerName.contains("secret") ||
            lowerName.contains("cred") ||
            lowerName == ".npmrc" ||
            lowerName == ".pypirc" ||
            lowerName == "credentials"

        struct SectionBucket {
            var name: String?
            var secrets: [(String, String)] = []
            var context: [(String, String)] = []
        }

        var buckets: [SectionBucket] = [SectionBucket(name: nil)]
        var yamlParentKey: String?
        var inDockerEnvBlock = false
        var dockerEnvIndent = 0

        for rawLine in lines {
            let trimmed = rawLine.trimmingCharacters(in: .whitespaces)
            if trimmed.isEmpty || trimmed.hasPrefix("#") || trimmed.hasPrefix(";") || trimmed.hasPrefix("//") {
                continue
            }

            let indent = rawLine.prefix(while: { $0 == " " || $0 == "\t" }).count

            // INI / TOML section header: [section] or [table.subtable]
            if trimmed.hasPrefix("[") && trimmed.hasSuffix("]") && !trimmed.contains("=") {
                let sec = String(trimmed.dropFirst().dropLast())
                    .trimmingCharacters(in: CharacterSet(charactersIn: "[] \"'"))
                if !sec.isEmpty {
                    buckets.append(SectionBucket(name: sec))
                    yamlParentKey = nil
                    inDockerEnvBlock = false
                }
                continue
            }

            // YAML section header like `environment:` or `stripe:`
            if trimmed.hasSuffix(":") && !trimmed.contains("=") {
                let headerKey = String(trimmed.dropLast()).trimmingCharacters(in: .whitespaces)
                if isValidKeyName(headerKey) {
                    if headerKey.lowercased() == "environment" || headerKey.lowercased() == "env" || headerKey.lowercased() == "vars" {
                        inDockerEnvBlock = true
                        dockerEnvIndent = indent
                    } else {
                        inDockerEnvBlock = false
                        if indent == 0 {
                            buckets.append(SectionBucket(name: headerKey))
                        }
                        yamlParentKey = headerKey
                    }
                    continue
                }
            }

            if inDockerEnvBlock && indent <= dockerEnvIndent && !trimmed.hasPrefix("-") {
                inDockerEnvBlock = false
            }

            // Docker-compose list item `- KEY=VALUE`
            var candidateLine = trimmed
            if trimmed.hasPrefix("- ") {
                candidateLine = String(trimmed.dropFirst(2)).trimmingCharacters(in: .whitespaces)
            }

            guard let kv = parseConfigKVLine(candidateLine) else { continue }
            let cleanVal = kv.value.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !cleanVal.isEmpty, !isPlaceholderValue(cleanVal) else { continue }

            let keyName: String
            if let parent = yamlParentKey, indent > 0, !kv.key.contains("_"),
               !parent.lowercased().contains("vars"), !parent.lowercased().contains("env") {
                keyName = normalizeConfigKey(path: [parent], leaf: kv.key)
            } else {
                keyName = kv.key
            }

            let matchesToken = matchesAnyTokenPattern(cleanVal) != nil
            let isSensitive = isSensitiveKeyName(kv.key) ||
                isSensitiveKeyName(keyName) ||
                matchesToken ||
                (isExplicitSecretFile && (kv.key.lowercased().contains("auth") || kv.key.lowercased().contains("key") || kv.key.lowercased().contains("pass") || kv.key.lowercased().contains("token")))

            let lastIdx = buckets.count - 1
            if isSensitive || inDockerEnvBlock {
                if isSensitive {
                    buckets[lastIdx].secrets.append((keyName, cleanVal))
                } else if !isPlaceholderValue(cleanVal) {
                    buckets[lastIdx].context.append((keyName, cleanVal))
                }
            } else if isContextKeyName(kv.key) {
                buckets[lastIdx].context.append((keyName, cleanVal))
            }
        }

        var results: [ExtractedItem] = []
        for bucket in buckets where !bucket.secrets.isEmpty {
            let groupHint = bucket.name.flatMap { knownAliasOrCleanSection($0) }
            for (k, v) in bucket.context {
                results.append(ExtractedItem(
                    groupHint: groupHint,
                    key: k,
                    value: v,
                    sourcePath: relativePath,
                    kind: .config,
                    categoryHint: nil,
                    forceMasked: false,
                    comment: bucket.name
                ))
            }
            for (k, v) in bucket.secrets {
                results.append(ExtractedItem(
                    groupHint: groupHint,
                    key: k,
                    value: v,
                    sourcePath: relativePath,
                    kind: .config,
                    categoryHint: nil,
                    forceMasked: true,
                    comment: bucket.name
                ))
            }
        }
        return results
    }

    private static func extractNetrc(content: String, relativePath: String) -> [ExtractedItem] {
        var results: [ExtractedItem] = []
        let tokens = content.split(whereSeparator: { $0.isWhitespace || $0.isNewline }).map(String.init)
        var i = 0
        var currentMachine: String?
        while i < tokens.count {
            let tok = tokens[i].lowercased()
            if tok == "machine", i + 1 < tokens.count {
                currentMachine = tokens[i + 1]
                i += 2
            } else if (tok == "login" || tok == "password" || tok == "account"), i + 1 < tokens.count {
                let val = tokens[i + 1]
                let host = currentMachine ?? "netrc"
                results.append(ExtractedItem(
                    groupHint: host,
                    key: tok.uppercased(),
                    value: val,
                    sourcePath: relativePath,
                    kind: .config,
                    categoryHint: .login,
                    forceMasked: tok == "password",
                    comment: "Host: \(host)"
                ))
                i += 2
            } else {
                i += 1
            }
        }
        return results
    }

    private static func extractXMLConfig(content: String, relativePath: String) -> [ExtractedItem] {
        var results: [ExtractedItem] = []
        let patterns = [
            #"<add\s+[^>]*key\s*=\s*"([^"]+)"[^>]*value\s*=\s*"([^"]+)"[^>]*/?>"#,
            #"<add\s+[^>]*name\s*=\s*"([^"]+)"[^>]*connectionString\s*=\s*"([^"]+)"[^>]*/?>"#
        ]
        let ns = content as NSString
        for pattern in patterns {
            guard let regex = try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive]) else { continue }
            let matches = regex.matches(in: content, range: NSRange(location: 0, length: ns.length))
            for m in matches where m.numberOfRanges >= 3 {
                let key = ns.substring(with: m.range(at: 1)).trimmingCharacters(in: .whitespaces)
                let val = ns.substring(with: m.range(at: 2)).trimmingCharacters(in: .whitespaces)
                guard !key.isEmpty, !val.isEmpty, !isPlaceholderValue(val) else { continue }
                if isSensitiveKeyName(key) || pattern.contains("connectionString") || matchesAnyTokenPattern(val) != nil {
                    results.append(ExtractedItem(
                        groupHint: pattern.contains("connectionString") ? "Database" : nil,
                        key: key,
                        value: val,
                        sourcePath: relativePath,
                        kind: .config,
                        categoryHint: pattern.contains("connectionString") ? .server : .apiKey,
                        forceMasked: true,
                        comment: nil
                    ))
                }
            }
        }
        return results
    }

    // MARK: - Tier 4: High-Confidence API Pattern & Code Literal Scanner

    private static func extractPatternMatches(
        content: String,
        relativePath: String,
        existingValues: Set<String>,
        isCodeFile: Bool
    ) -> [ExtractedItem] {
        var results: [ExtractedItem] = []
        var seenValues = existingValues
        let ns = content as NSString
        let fullRange = NSRange(location: 0, length: ns.length)

        // 1. High-confidence known provider token patterns
        for pat in tokenPatterns {
            let matches = pat.regex.matches(in: content, range: fullRange)
            for match in matches {
                let rawMatch = ns.substring(with: match.range)
                    .trimmingCharacters(in: CharacterSet(charactersIn: ".,;)]}'\""))
                guard !rawMatch.isEmpty, !seenValues.contains(rawMatch), !isPlaceholderValue(rawMatch) else {
                    continue
                }
                seenValues.insert(rawMatch)
                results.append(ExtractedItem(
                    groupHint: pat.provider,
                    key: pat.defaultLabel,
                    value: rawMatch,
                    sourcePath: relativePath,
                    kind: .apiPattern,
                    categoryHint: pat.category,
                    forceMasked: true,
                    comment: nil
                ))
            }
        }

        // 2. Explicit sensitive literal assignments in scripts/code (e.g. export OPENAI_KEY="...", const STRIPE_SECRET = "...")
        if isCodeFile, let assignRegex = codeAssignmentRegex {
            let matches = assignRegex.matches(in: content, range: fullRange)
            for match in matches where match.numberOfRanges >= 3 {
                let key = ns.substring(with: match.range(at: 1)).trimmingCharacters(in: .whitespaces)
                let val = ns.substring(with: match.range(at: 2)).trimmingCharacters(in: .whitespaces)
                guard isSensitiveKeyName(key),
                      !seenValues.contains(val),
                      looksLikeRealSecretLiteral(val) else {
                    continue
                }
                seenValues.insert(val)
                results.append(ExtractedItem(
                    groupHint: nil,
                    key: key,
                    value: val,
                    sourcePath: relativePath,
                    kind: .apiPattern,
                    categoryHint: .apiKey,
                    forceMasked: true,
                    comment: nil
                ))
            }
        }

        return results
    }

    // MARK: - Organizing Extracted Items into Nook Folder Cards

    private static func organizeIntoNotes(
        items: [ExtractedItem],
        folderName: String,
        now: Date
    ) -> [NoteItem] {
        guard !items.isEmpty else { return [] }

        // Count unrecognized prefixes so multi-key services (e.g. ACME_KEY + ACME_URL) form their own card.
        var prefixCounts: [String: Int] = [:]
        for item in items where item.groupHint == nil {
            let pfx = extractPrefix(from: item.key)
            prefixCounts[pfx, default: 0] += 1
        }

        struct GroupAccumulator {
            let title: String
            var sources: [String] = []
            var sourceSet: Set<String> = []
            var comments: [String] = []
            var entries: [(label: String, value: String, masked: Bool, source: String)] = []
            var categoryHints: [NoteCategory] = []
        }

        var groups: [String: GroupAccumulator] = [:]
        var groupOrder: [String] = []

        for item in items {
            let title = resolveGroupTitle(for: item, prefixCounts: prefixCounts)
            let canonicalKey = title.lowercased()

            if groups[canonicalKey] == nil {
                groups[canonicalKey] = GroupAccumulator(title: title)
                groupOrder.append(canonicalKey)
            }

            if groups[canonicalKey]!.sourceSet.insert(item.sourcePath).inserted {
                groups[canonicalKey]!.sources.append(item.sourcePath)
            }
            if let comment = item.comment, !comment.isEmpty, !groups[canonicalKey]!.comments.contains(comment) {
                groups[canonicalKey]!.comments.append(comment)
            }
            if let hint = item.categoryHint {
                groups[canonicalKey]!.categoryHints.append(hint)
            }

            // Deduplicate identical (key, value) pairs; disambiguate colliding labels with different values
            let existingEntries = groups[canonicalKey]!.entries
            if existingEntries.contains(where: { $0.value == item.value && ($0.label.caseInsensitiveCompare(item.key) == .orderedSame || item.kind == .apiPattern) }) {
                continue
            }

            var finalLabel = item.key
            if existingEntries.contains(where: { $0.label.caseInsensitiveCompare(finalLabel) == .orderedSame }) {
                let fileName = URL(fileURLWithPath: item.sourcePath).lastPathComponent
                let candidate = "\(item.key) (\(fileName))"
                if existingEntries.contains(where: { $0.label.caseInsensitiveCompare(candidate) == .orderedSame }) {
                    finalLabel = "\(item.key) (\(item.sourcePath))"
                } else {
                    finalLabel = candidate
                }
            }

            let masked = item.forceMasked ?? shouldMask(key: item.key, value: item.value)
            groups[canonicalKey]!.entries.append((finalLabel, item.value, masked, item.sourcePath))
        }

        // Order cards: populated secrets first, higher secret count first, then alphabetical
        let sortedKeys = groupOrder.sorted { lhsKey, rhsKey in
            let lhs = groups[lhsKey]!
            let rhs = groups[rhsKey]!
            let lhsPop = lhs.entries.filter { !$0.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }.count
            let rhsPop = rhs.entries.filter { !$0.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }.count
            if (lhsPop > 0) != (rhsPop > 0) { return lhsPop > 0 }
            if lhsPop != rhsPop { return lhsPop > rhsPop }
            return lhs.title.localizedCaseInsensitiveCompare(rhs.title) == .orderedAscending
        }

        var notes: [NoteItem] = []
        for (idx, key) in sortedKeys.enumerated() {
            guard let acc = groups[key], !acc.entries.isEmpty else { continue }
            let stamp = now.addingTimeInterval(-Double(idx))

            var bodyLines = ["Extracted from:"]
            for src in acc.sources.prefix(12) {
                bodyLines.append("• \(src)")
            }
            if acc.sources.count > 12 {
                bodyLines.append("• +\(acc.sources.count - 12) more files")
            }

            let secrets = acc.entries.map { entry in
                SecretEntry(
                    label: entry.label,
                    value: entry.value,
                    isMaskedByDefault: entry.masked
                )
            }

            let category = inferCategory(entries: acc.entries, hints: acc.categoryHints)
            notes.append(NoteItem(
                title: acc.title,
                folder: folderName,
                mode: .basic,
                category: category,
                body: bodyLines.joined(separator: "\n"),
                secrets: secrets,
                isPinned: false,
                createdAt: stamp,
                updatedAt: stamp
            ))
        }

        return notes
    }

    private static func resolveGroupTitle(for item: ExtractedItem, prefixCounts: [String: Int]) -> String {
        if let hint = item.groupHint, !hint.isEmpty {
            return hint
        }

        let upperKey = item.key.uppercased()
        // Check known service prefixes or substring providers
        let prefix = extractPrefix(from: item.key)
        if let alias = knownServiceAliases[prefix] {
            return alias
        }
        // Check second segment for VITE_OPENAI_KEY / NEXT_PUBLIC_STRIPE_KEY / REACT_APP_FIREBASE_KEY
        let parts = upperKey.split(separator: "_").map(String.init)
        if parts.count >= 2 {
            if let alias = knownServiceAliases[parts[1]] {
                return alias
            }
            if parts.count >= 3, let alias = knownServiceAliases[parts[2]] {
                return alias
            }
        }

        // If 2+ keys share a custom service prefix, group them cleanly (e.g. WEALTHCLAW_*)
        if prefix.count >= 2, (prefixCounts[prefix] ?? 0) >= 2,
           !["APP", "NEXT", "VITE", "REACT", "PUBLIC", "LOCAL", "DEV", "PROD", "NODE", "SERVER", "PORT"].contains(prefix) {
            return prefix.prefix(1).uppercased() + prefix.dropFirst().lowercased()
        }

        // Otherwise organize cleanly by source directory / config filename
        let fileURL = URL(fileURLWithPath: item.sourcePath)
        let fileName = fileURL.lastPathComponent
        let parentDir = fileURL.deletingLastPathComponent().lastPathComponent
        if !parentDir.isEmpty && parentDir != "." && parentDir != "/" {
            let prettyParent = parentDir.prefix(1).uppercased() + parentDir.dropFirst()
            return "\(prettyParent) (\(fileName))"
        }
        return "App Config (\(fileName))"
    }

    // MARK: - Helpers

    private static func parseConfigKVLine(_ line: String) -> (key: String, value: String)? {
        // Check `=` first (TOML, INI, .properties, .npmrc, docker-compose env)
        if let eqIdx = line.firstIndex(of: "=") {
            let rawKey = String(line[..<eqIdx]).trimmingCharacters(in: .whitespaces)
            let colonBeforeEq = line[..<eqIdx].contains(":")
            if !colonBeforeEq, isValidConfigKey(rawKey) {
                let rawVal = String(line[line.index(after: eqIdx)...]).trimmingCharacters(in: .whitespaces)
                return (rawKey, stripQuotesAndInlineComment(rawVal))
            }
        }
        // Then YAML `key: value`
        if let colonIdx = line.firstIndex(of: ":") {
            let rawKey = String(line[..<colonIdx]).trimmingCharacters(in: .whitespaces)
            let after = String(line[line.index(after: colonIdx)...]).trimmingCharacters(in: .whitespaces)
            if isValidConfigKey(rawKey), !after.isEmpty, !after.hasPrefix("//") {
                return (rawKey, stripQuotesAndInlineComment(after))
            }
        }
        return nil
    }

    private static func isValidKeyName(_ key: String) -> Bool {
        guard !key.isEmpty, key.count <= 80 else { return false }
        let allowed = CharacterSet.alphanumerics.union(CharacterSet(charactersIn: "_.-"))
        return key.unicodeScalars.allSatisfy { allowed.contains($0) }
    }

    private static func isValidConfigKey(_ key: String) -> Bool {
        guard !key.isEmpty, key.count <= 96 else { return false }
        let allowed = CharacterSet.alphanumerics.union(CharacterSet(charactersIn: "_.-:/"))
        return key.unicodeScalars.allSatisfy { allowed.contains($0) }
    }

    private static func normalizeConfigKey(path: [String], leaf: String) -> String {
        let filtered = (path + [leaf]).filter { !$0.isEmpty }
        if filtered.count <= 1 { return leaf }
        let tail = filtered.suffix(2).joined(separator: "_")
        return tail.replacingOccurrences(of: "-", with: "_").replacingOccurrences(of: " ", with: "_")
    }

    private static func knownAliasOrCleanSection(_ raw: String) -> String? {
        let cleaned = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !cleaned.isEmpty else { return nil }
        let upper = cleaned.uppercased()
        if let alias = knownServiceAliases[upper] { return alias }
        if ["ENV", "VARS", "SECRETS", "CONFIG", "SETTINGS", "APPSETTINGS", "DEFAULT", "ENVIRONMENT", "SERVICES"].contains(upper) {
            return nil
        }
        return cleaned.prefix(1).uppercased() + cleaned.dropFirst()
    }

    private static func extractPrefix(from key: String) -> String {
        let upper = key.uppercased()
        if let us = upper.firstIndex(of: "_") {
            let head = String(upper[..<us])
            if !head.isEmpty { return head }
        }
        return upper
    }

    private static func isSensitiveKeyName(_ key: String) -> Bool {
        let upper = key.uppercased()
        if upper.hasSuffix("_PATH") || upper.hasSuffix("_FILE") || upper.hasSuffix("_DIR") || upper.hasSuffix("_COUNT") {
            return false
        }
        return sensitiveKeyTokens.contains(where: { upper.contains($0) })
    }

    private static func isContextKeyName(_ key: String) -> Bool {
        let upper = key.uppercased()
        return contextKeyTokens.contains(where: { upper == $0 || upper.hasSuffix("_\($0)") })
    }

    private static func shouldMask(key: String, value: String) -> Bool {
        guard !value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return false }
        let upper = key.uppercased()
        if matchesAnyTokenPattern(value) != nil { return true }
        if publicSuffixes.contains(where: { upper.hasSuffix($0) }) || publicExactKeys.contains(upper) {
            // Keep authenticated DB/service URLs masked!
            if value.contains("://") && value.contains("@") { return true }
            return false
        }
        return sensitiveKeyTokens.contains(where: { upper.contains($0) }) || upper.contains("KEY") || upper.contains("AUTH")
    }

    private static func matchesAnyTokenPattern(_ value: String) -> TokenPattern? {
        let ns = value as NSString
        let range = NSRange(location: 0, length: ns.length)
        return tokenPatterns.first { $0.regex.firstMatch(in: value, range: range) != nil }
    }

    private static func isPlaceholderValue(_ value: String) -> Bool {
        let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed.isEmpty { return true }
        let lower = trimmed.lowercased()
        if (trimmed.hasPrefix("${") && trimmed.hasSuffix("}")) ||
            (trimmed.hasPrefix("{{") && trimmed.hasSuffix("}}")) ||
            (trimmed.hasPrefix("<") && trimmed.hasSuffix(">")) ||
            trimmed.hasPrefix("$") && !trimmed.contains(" ") && trimmed.count < 40 && trimmed.dropFirst().allSatisfy({ $0.isLetter || $0.isNumber || $0 == "_" }) {
            return true
        }
        let placeholders = [
            "your_api_key", "your-api-key", "your_token", "your-token", "your_secret",
            "changeme", "change_me", "replace_me", "replace-me", "placeholder",
            "insert_here", "example", "dummy", "todo", "fixme", "none", "null", "undefined", "false", "true"
        ]
        if placeholders.contains(lower) { return true }
        if lower.hasPrefix("your_") || lower.hasPrefix("your-") || lower.hasPrefix("replace_") { return true }
        if trimmed.allSatisfy({ $0 == "x" || $0 == "X" || $0 == "*" || $0 == "." || $0 == "-" }) { return true }
        return false
    }

    private static func looksLikeRealSecretLiteral(_ value: String) -> Bool {
        let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.count >= 12, !isPlaceholderValue(trimmed) else { return false }
        if trimmed.contains(" ") || trimmed.contains("\t") { return false }
        if trimmed.hasPrefix("http://") || trimmed.hasPrefix("https://") {
            return trimmed.contains("webhook") || trimmed.contains("@")
        }
        // Must have at least two character classes (e.g. letters + digits/symbols) to avoid plain English words
        let hasLetter = trimmed.contains(where: \.isLetter)
        let hasDigitOrSym = trimmed.contains(where: { $0.isNumber || "-_./+!@#$%^&*".contains($0) })
        return hasLetter && hasDigitOrSym
    }

    private static func scalarString(_ value: Any?) -> String? {
        switch value {
        case let s as String: return s
        case let n as NSNumber:
            if CFGetTypeID(n) == CFBooleanGetTypeID() { return nil }
            return n.stringValue
        default: return nil
        }
    }

    private static func stripJSONCComments(_ input: String) -> String {
        var out = ""
        out.reserveCapacity(input.count)
        let chars = Array(input)
        var i = 0
        var inString = false
        var escaped = false

        while i < chars.count {
            let c = chars[i]
            if inString {
                out.append(c)
                if escaped {
                    escaped = false
                } else if c == "\\" {
                    escaped = true
                } else if c == "\"" {
                    inString = false
                }
                i += 1
                continue
            }

            if c == "\"" {
                inString = true
                out.append(c)
                i += 1
                continue
            }

            if c == "/", i + 1 < chars.count {
                let next = chars[i + 1]
                if next == "/" {
                    i += 2
                    while i < chars.count && chars[i] != "\n" { i += 1 }
                    continue
                }
                if next == "*" {
                    i += 2
                    while i + 1 < chars.count && !(chars[i] == "*" && chars[i + 1] == "/") { i += 1 }
                    i = min(i + 2, chars.count)
                    continue
                }
            }

            out.append(c)
            i += 1
        }
        return stripTrailingJSONCommas(out)
    }

    private static func stripTrailingJSONCommas(_ input: String) -> String {
        let chars = Array(input)
        var out = ""
        out.reserveCapacity(chars.count)
        var inString = false
        var escaped = false
        var i = 0
        while i < chars.count {
            let c = chars[i]
            if inString {
                out.append(c)
                if escaped { escaped = false }
                else if c == "\\" { escaped = true }
                else if c == "\"" { inString = false }
                i += 1
                continue
            }
            if c == "\"" {
                inString = true
                out.append(c)
                i += 1
                continue
            }
            if c == "," {
                var look = i + 1
                while look < chars.count && (chars[look] == " " || chars[look] == "\t" || chars[look] == "\n" || chars[look] == "\r") {
                    look += 1
                }
                if look < chars.count && (chars[look] == "}" || chars[look] == "]") {
                    i += 1
                    continue
                }
            }
            out.append(c)
            i += 1
        }
        return out
    }

    private static func inferCategory(
        entries: [(label: String, value: String, masked: Bool, source: String)],
        hints: [NoteCategory]
    ) -> NoteCategory {
        if hints.contains(.secret) { return .secret }
        let keys = entries.map { $0.label.uppercased() }
        if keys.contains(where: { $0.contains("PASSWORD") || $0.contains("PASSWD") || $0.contains("USERNAME") || $0.contains("HANDLE") }) {
            return .login
        }
        if keys.contains(where: { $0.contains("TOKEN") || $0.contains("SECRET") || $0.contains("KEY") || $0.contains("AUTH") }) {
            return .apiKey
        }
        if keys.contains(where: { $0.contains("DATABASE") || $0.contains("HOST") || $0.contains("URL") || $0.contains("PORT") }) {
            return .server
        }
        return hints.first ?? .apiKey
    }
}
