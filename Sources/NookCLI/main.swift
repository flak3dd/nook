import Darwin
import Foundation
import LocalAuthentication
import NookCore

private final class AuthResultBox: @unchecked Sendable {
    private let lock = NSLock()
    private var approved = false

    func set(_ value: Bool) {
        lock.lock()
        approved = value
        lock.unlock()
    }

    func get() -> Bool {
        lock.lock()
        defer { lock.unlock() }
        return approved
    }
}

private enum NookCLI {
    static func run(arguments: [String]) -> Int32 {
        let rawArgs = Array(arguments.dropFirst())
        var customVaultURL: URL?
        var keyfileURL: URL?
        var jsonOut = false
        var args: [String] = []

        var i = 0
        while i < rawArgs.count {
            let token = rawArgs[i]
            if token == "--vault" {
                guard i + 1 < rawArgs.count else {
                    fputs("error: --vault requires a file path\n", stderr)
                    return 2
                }
                customVaultURL = URL(fileURLWithPath: (rawArgs[i + 1] as NSString).expandingTildeInPath)
                i += 2
            } else if token == "--keyfile" {
                guard i + 1 < rawArgs.count else {
                    fputs("error: --keyfile requires a file path\n", stderr)
                    return 2
                }
                keyfileURL = URL(fileURLWithPath: (rawArgs[i + 1] as NSString).expandingTildeInPath)
                i += 2
            } else if token == "--json" {
                jsonOut = true
                i += 1
            } else {
                args.append(token)
                i += 1
            }
        }

        let keyfileData = loadKeyfileData(explicitURL: keyfileURL)

        guard let subcommand = args.first else {
            printUsage()
            return 0
        }

        switch subcommand {
        case "--version", "-v", "version":
            print("nook \(AppSettings.appVersion)")
            return 0

        case "--help", "-h", "help":
            printUsage()
            return 0

        case "folders", "list":
            let store = makeStore(customVaultURL: customVaultURL)
            guard let document = unlockVault(store: store, keyfileData: keyfileData, reason: "List Nook folders and notes") else {
                return 1
            }
            printVaultSummary(document)
            return 0

        case "env":
            let rest = Array(args.dropFirst())
            guard let target = rest.first, target != "--" else {
                fputs("usage: nook env <folder-or-note> -- <command> [args...]\n", stderr)
                return 2
            }
            let afterTarget = Array(rest.dropFirst())
            let commandTokens = (afterTarget.first == "--") ? Array(afterTarget.dropFirst()) : afterTarget
            guard !commandTokens.isEmpty else {
                fputs("error: missing command after '--'\nusage: nook env \(target) -- <command> [args...]\n", stderr)
                return 2
            }

            let store = makeStore(customVaultURL: customVaultURL)
            guard let document = unlockVault(store: store, keyfileData: keyfileData, reason: "Inject Nook secrets for '\(target)'") else {
                return 1
            }
            guard let resolved = VaultStore.resolveEnvironment(for: target, in: document) else {
                fputs("error: no folder or note named '\(target)' found in Nook vault\n", stderr)
                return 1
            }

            return spawnWithInjectedEnvironment(resolved: resolved, commandTokens: commandTokens)

        case "print-env":
            let rest = Array(args.dropFirst())
            guard let target = rest.first else {
                fputs("usage: nook print-env <folder-or-note>\n", stderr)
                return 2
            }
            let store = makeStore(customVaultURL: customVaultURL)
            guard let document = unlockVault(store: store, keyfileData: keyfileData, reason: "Export Nook secrets for '\(target)'") else {
                return 1
            }
            guard let resolved = VaultStore.resolveEnvironment(for: target, in: document) else {
                fputs("error: no folder or note named '\(target)' found in Nook vault\n", stderr)
                return 1
            }
            if jsonOut, let data = try? JSONSerialization.data(withJSONObject: resolved.variables, options: [.prettyPrinted, .sortedKeys]),
               let str = String(data: data, encoding: .utf8) {
                print(str)
            } else {
                for key in resolved.variables.keys.sorted() {
                    if let val = resolved.variables[key] {
                        print("\(key)=\(val)")
                    }
                }
            }
            return 0

        case "get":
            let rest = Array(args.dropFirst())
            guard rest.count >= 2 else {
                fputs("usage: nook get <folder-or-note> <label>\n", stderr)
                return 2
            }
            let store = makeStore(customVaultURL: customVaultURL)
            guard let document = unlockVault(store: store, keyfileData: keyfileData, reason: "Read secret '\(rest[1])'") else { return 1 }
            let target = rest[0]
            let label = rest[1]
            let match = document.notes
                .filter { ($0.normalizedFolder ?? "").caseInsensitiveCompare(target) == .orderedSame || $0.title.caseInsensitiveCompare(target) == .orderedSame }
                .flatMap(\.secrets)
                .first { $0.label.caseInsensitiveCompare(label) == .orderedSame || $0.label.localizedCaseInsensitiveContains(label) }
            guard let match else {
                fputs("error: secret '\(label)' not found in '\(target)'\n", stderr)
                return 1
            }
            print(match.value)
            return 0

        case "totp":
            let rest = Array(args.dropFirst())
            guard let target = rest.first else {
                fputs("usage: nook totp <folder-or-note> [label]\n", stderr)
                return 2
            }
            let labelFilter = rest.count >= 2 ? rest[1] : nil
            let store = makeStore(customVaultURL: customVaultURL)
            guard let document = unlockVault(store: store, keyfileData: keyfileData, reason: "Generate 2FA code for '\(target)'") else { return 1 }
            let match = document.notes
                .filter { ($0.normalizedFolder ?? "").caseInsensitiveCompare(target) == .orderedSame || $0.title.caseInsensitiveCompare(target) == .orderedSame }
                .flatMap(\.secrets)
                .compactMap { entry -> (SecretEntry, TOTPSnapshot)? in
                    if let f = labelFilter, !entry.label.localizedCaseInsensitiveContains(f) { return nil }
                    guard let snap = TOTPGenerator.snapshot(for: entry) else { return nil }
                    return (entry, snap)
                }
                .first
            guard let (_, snap) = match else {
                fputs("error: no 2FA (TOTP) entry found in '\(target)'\n", stderr)
                return 1
            }
            print(snap.code)
            return 0

        case "export-note":
            return runExportNoteCommand(
                args: Array(args.dropFirst()),
                customVaultURL: customVaultURL,
                keyfileData: keyfileData
            )

        case "export-folder":
            return runExportFolderCommand(
                args: Array(args.dropFirst()),
                customVaultURL: customVaultURL,
                keyfileData: keyfileData
            )

        case "import-vault":
            return runImportVaultCommand(
                args: Array(args.dropFirst()),
                customVaultURL: customVaultURL,
                keyfileData: keyfileData
            )

        case "recovery-sheet":
            return runRecoverySheetCommand(
                args: Array(args.dropFirst()),
                customVaultURL: customVaultURL,
                keyfileData: keyfileData
            )

        case "diff-env":
            return runDiffEnvCommand(
                args: Array(args.dropFirst()),
                customVaultURL: customVaultURL,
                keyfileData: keyfileData
            )

        case "ssh-keygen":
            return runSshKeygenCommand(
                args: Array(args.dropFirst()),
                customVaultURL: customVaultURL,
                keyfileData: keyfileData
            )

        case "jwt-inspect":
            let rest = Array(args.dropFirst())
            guard let raw = rest.first, let info = DevCryptoToolkit.inspectJWT(raw) else {
                fputs("error: provide a valid JWT token\nusage: nook jwt-inspect <jwt>\n", stderr)
                return 2
            }
            print("Algorithm: \(info.algorithm)  |  Status: \(info.expirySummary())")
            if let iss = info.issuer { print("Issuer:    \(iss)") }
            if let sub = info.subject { print("Subject:   \(sub)") }
            print("\nPayload:\n\(info.payloadJson)")
            return 0

        case "doctor":
            let store = makeStore(customVaultURL: customVaultURL)
            guard let unlocked = unlockVaultForWrite(store: store, keyfileData: keyfileData, reason: "Run Nook security health audit") else { return 1 }
            let header = unlocked.session?.header ?? (try? store.inspectCurrentHeader())
            let report = VaultHealthAuditor.audit(notes: unlocked.document.notes, header: header)
            if jsonOut, let data = try? JSONEncoder().encode(report), let str = String(data: data, encoding: .utf8) {
                print(str)
            } else {
                print("Nook Security Health Score: \(report.score)/100 (\(report.kdfSummary))")
                print("Notes: \(report.totalNotes) | Secrets: \(report.totalSecrets) | Expired: \(report.expiredCount) | Expiring <=14d: \(report.expiringSoonCount) | Reused: \(report.reusedCount) | Weak: \(report.weakCount)")
                for f in report.findings {
                    print("  [\(f.severity.rawValue.uppercased())] \(f.noteTitle): \(f.message)")
                }
            }
            return 0

        case "scan":
            return runScanCommand(args: Array(args.dropFirst()), customVaultURL: customVaultURL, keyfileData: keyfileData)

        case "inject":
            return runInjectCommand(args: Array(args.dropFirst()), customVaultURL: customVaultURL, keyfileData: keyfileData, jsonOut: jsonOut)

        case "guard":
            return runGuardCommand(args: Array(args.dropFirst()), jsonOut: jsonOut)

        case "mcp":
            return runMcpCommand(args: Array(args.dropFirst()), customVaultURL: customVaultURL, keyfileData: keyfileData)

        case "proxy":
            return runProxyCommand(args: Array(args.dropFirst()), customVaultURL: customVaultURL, keyfileData: keyfileData, jsonOut: jsonOut)

        case "cloud":
            return runCloudCommand(args: Array(args.dropFirst()), customVaultURL: customVaultURL, keyfileData: keyfileData, jsonOut: jsonOut)

        default:
            fputs("error: unknown command '\(subcommand)'\n\n", stderr)
            printUsage()
            return 2
        }
    }

    private static func loadKeyfileData(explicitURL: URL?) -> Data? {
        if let explicitURL, let data = try? Data(contentsOf: explicitURL), !data.isEmpty {
            return data
        }
        if let envPath = ProcessInfo.processInfo.environment["NOOK_KEYFILE"], !envPath.isEmpty {
            let expanded = (envPath as NSString).expandingTildeInPath
            if let data = try? Data(contentsOf: URL(fileURLWithPath: expanded)), !data.isEmpty {
                return data
            }
        }
        return nil
    }

    private static func runScanCommand(args: [String], customVaultURL: URL?, keyfileData: Data?) -> Int32 {
        guard !args.isEmpty else {
            fputs("usage: nook scan <directory> [--folder <name>] [--include-examples] [--no-code] [--dry-run]\n", stderr)
            return 2
        }

        var dirPath: String?
        var folderName: String?
        var includeExamples = false
        var scanCode = true
        var dryRun = false

        var idx = 0
        while idx < args.count {
            let arg = args[idx]
            switch arg {
            case "--folder":
                guard idx + 1 < args.count else {
                    fputs("error: --folder requires a name\n", stderr)
                    return 2
                }
                folderName = args[idx + 1]
                idx += 2
            case "--include-examples":
                includeExamples = true
                idx += 1
            case "--no-code":
                scanCode = false
                idx += 1
            case "--dry-run":
                dryRun = true
                idx += 1
            default:
                if dirPath == nil {
                    dirPath = (arg as NSString).expandingTildeInPath
                    idx += 1
                } else {
                    fputs("error: unexpected argument '\(arg)'\n", stderr)
                    return 2
                }
            }
        }

        guard let dirPath else {
            fputs("error: missing directory path\n", stderr)
            return 2
        }

        let dirURL = URL(fileURLWithPath: dirPath, isDirectory: true)
        var isDir: ObjCBool = false
        guard FileManager.default.fileExists(atPath: dirURL.path, isDirectory: &isDir), isDir.boolValue else {
            fputs("error: directory not found at \(dirURL.path)\n", stderr)
            return 1
        }

        let options = DirectoryScanOptions(
            includeExampleTemplates: includeExamples,
            scanCodeFilesForAPIKeys: scanCode
        )
        let result = DirectorySecretScanner.scan(directoryURL: dirURL, folderName: folderName, options: options)

        print("Scanned \(result.scannedFileCount) files in \(result.rootPath) (skipped \(result.skippedDirectoriesCount) build/vendor dirs)")
        if result.notes.isEmpty {
            print("No keys, API tokens, or .env configs discovered.")
            return 0
        }

        print("Found \(result.populatedSecretCount) keys across \(result.matchedFiles.count) files -> \(result.notes.count) cards for folder '\(result.folderName)':")
        for note in result.notes {
            let labels = note.secrets.prefix(5).map(\.label).joined(separator: ", ")
            let more = note.secrets.count > 5 ? " +\(note.secrets.count - 5)" : ""
            print("  • \(note.title) [\(note.category.displayName)] (\(note.secrets.count) keys): \(labels)\(more)")
        }

        if dryRun {
            print("\nDry run complete (vault not modified).")
            return 0
        }

        let store = makeStore(customVaultURL: customVaultURL)
        guard let unlocked = unlockVaultForWrite(store: store, keyfileData: keyfileData, reason: "Import scanned secrets into folder '\(result.folderName)'") else {
            return 1
        }
        var doc = unlocked.document
        doc.notes.insert(contentsOf: result.notes, at: 0)
        do {
            try store.save(doc, session: unlocked.session)
            print("\nLoaded \(result.notes.count) organized cards into folder '\(result.folderName)' in \(store.vaultURL.path).")
            return 0
        } catch {
            fputs("error: failed to save vault: \(error.localizedDescription)\n", stderr)
            return 1
        }
    }

    private static func unlockVaultForWrite(store: VaultStore, keyfileData: Data?, reason: String) -> (document: VaultDocument, session: VaultSessionKey?)? {
        guard FileManager.default.fileExists(atPath: store.vaultURL.path) else {
            fputs("error: Nook vault not found at \(store.vaultURL.path)\n", stderr)
            return nil
        }

        do {
            let mode = try store.currentProtectionMode()
            switch mode {
            case .keychain:
                guard authenticateDeviceOwner(reason: reason) else {
                    fputs("error: Touch ID / macOS authentication cancelled or failed\n", stderr)
                    return nil
                }
                return (try store.loadOrInitialize(), nil)

            case .passphrase:
                guard let passphrase = readMasterPassphrase() else {
                    fputs("error: master password required to unlock Zero-Key vault\n", stderr)
                    return nil
                }
                let unlocked = try store.unlockWithPassphrase(passphrase, keyfileData: keyfileData)
                return (unlocked.document, unlocked.session)
            }
        } catch {
            fputs("error: \(error.localizedDescription)\n", stderr)
            return nil
        }
    }

    private static func makeStore(customVaultURL: URL?) -> VaultStore {
        if let customVaultURL {
            return VaultStore(vaultURL: customVaultURL)
        }
        return VaultStore()
    }

    private static func unlockVault(store: VaultStore, keyfileData: Data?, reason: String) -> VaultDocument? {
        unlockVaultForWrite(store: store, keyfileData: keyfileData, reason: reason)?.document
    }

    private static func authenticateDeviceOwner(reason: String) -> Bool {
        let context = LAContext()
        var authError: NSError?
        guard context.canEvaluatePolicy(.deviceOwnerAuthentication, error: &authError) else {
            return false
        }

        let semaphore = DispatchSemaphore(value: 0)
        let box = AuthResultBox()
        context.evaluatePolicy(.deviceOwnerAuthentication, localizedReason: reason) { success, _ in
            box.set(success)
            semaphore.signal()
        }
        semaphore.wait()
        return box.get()
    }

    private static func readMasterPassphrase() -> String? {
        if let filePath = ProcessInfo.processInfo.environment["NOOK_MASTER_PASSWORD_FILE"],
           !filePath.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            let url = URL(fileURLWithPath: (filePath as NSString).expandingTildeInPath)
            if let text = try? String(contentsOf: url, encoding: .utf8) {
                let trimmed = text.trimmingCharacters(in: .newlines)
                if !trimmed.isEmpty { return trimmed }
            }
            fputs("error: could not read NOOK_MASTER_PASSWORD_FILE\n", stderr)
            return nil
        }
        if let envPass = ProcessInfo.processInfo.environment["NOOK_MASTER_PASSWORD"], !envPass.isEmpty {
            fputs("warning: NOOK_MASTER_PASSWORD is visible to other processes and may be stored in shell history. Prefer a TTY prompt or NOOK_MASTER_PASSWORD_FILE.\n", stderr)
            return envPass
        }

        let ttyFD = open("/dev/tty", O_RDWR)
        let inputFD = ttyFD >= 0 ? ttyFD : STDIN_FILENO
        defer {
            if ttyFD >= 0 {
                close(ttyFD)
            }
        }

        var oldTermios = termios()
        let hasTermios = (tcgetattr(inputFD, &oldTermios) == 0)
        if hasTermios {
            let prompt = "Nook Master Password: "
            _ = prompt.withCString { write(ttyFD >= 0 ? ttyFD : STDERR_FILENO, $0, strlen($0)) }
            var noEcho = oldTermios
            noEcho.c_lflag &= ~tcflag_t(ECHO)
            _ = tcsetattr(inputFD, TCSANOW, &noEcho)
        }

        defer {
            if hasTermios {
                _ = tcsetattr(inputFD, TCSANOW, &oldTermios)
                _ = "\n".withCString { write(ttyFD >= 0 ? ttyFD : STDERR_FILENO, $0, 1) }
            }
        }

        var bytes: [UInt8] = []
        var byte: UInt8 = 0
        while read(inputFD, &byte, 1) == 1 {
            if byte == 10 || byte == 13 {
                break
            }
            bytes.append(byte)
        }
        let result = String(decoding: bytes, as: UTF8.self)
        return result.isEmpty ? nil : result
    }

    private static func spawnWithInjectedEnvironment(
        resolved: ResolvedVaultEnvironment,
        commandTokens: [String]
    ) -> Int32 {
        var mergedEnv = ProcessInfo.processInfo.environment
        mergedEnv.removeValue(forKey: "NOOK_MASTER_PASSWORD")
        mergedEnv.removeValue(forKey: "NOOK_MASTER_PASSWORD_FILE")
        for (key, value) in resolved.variables {
            mergedEnv[key] = value
        }

        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/env")
        process.arguments = commandTokens
        process.environment = mergedEnv
        process.standardInput = FileHandle.standardInput
        process.standardOutput = FileHandle.standardOutput
        process.standardError = FileHandle.standardError

        signal(SIGINT, SIG_IGN)
        defer { signal(SIGINT, SIG_DFL) }

        do {
            try process.run()
            process.waitUntilExit()
            return process.terminationStatus
        } catch {
            fputs("error: failed to launch '\(commandTokens.first ?? "")': \(error.localizedDescription)\n", stderr)
            return 127
        }
    }

    private static func printVaultSummary(_ document: VaultDocument) {
        let grouped = Dictionary(grouping: document.notes) { $0.normalizedFolder ?? "" }
        let folders = grouped.keys.filter { !$0.isEmpty }.sorted {
            $0.localizedCaseInsensitiveCompare($1) == .orderedAscending
        }

        print("Nook Vault (\(document.notes.count) notes, \(document.quickLaunchItems.count) quick-launch endpoints)")
        if !folders.isEmpty {
            print("\nFolders:")
            for folder in folders {
                let notes = grouped[folder] ?? []
                let secretCount = notes.reduce(0) { $0 + $1.envPairs(includeEmpty: false).count }
                print("  • \(folder)  (\(notes.count) notes, \(secretCount) env keys)")
            }
        }
        if let unfiled = grouped[""], !unfiled.isEmpty {
            print("\nUnfiled Notes:")
            for note in unfiled {
                let secretCount = note.envPairs(includeEmpty: false).count
                print("  • \(note.title)  (\(secretCount) keys)")
            }
        }
    }

    private static func runExportNoteCommand(
        args: [String],
        customVaultURL: URL?,
        keyfileData: Data?
    ) -> Int32 {
        var noteQuery: String?
        var explicitFormat: NoteExportFormat?
        var outPath: String?
        var redact = false

        var idx = 0
        while idx < args.count {
            let tok = args[idx]
            if tok == "--format" || tok == "-f" {
                guard idx + 1 < args.count else {
                    fputs("error: --format requires md or txt\n", stderr)
                    return 2
                }
                let raw = args[idx + 1].lowercased().trimmingCharacters(in: CharacterSet(charactersIn: "."))
                switch raw {
                case "md", "markdown": explicitFormat = .markdown
                case "txt", "text", "plaintext": explicitFormat = .plainText
                default:
                    fputs("error: unsupported format '\(args[idx + 1])' (use md or txt)\n", stderr)
                    return 2
                }
                idx += 2
            } else if tok == "--out" || tok == "-o" {
                guard idx + 1 < args.count else {
                    fputs("error: --out requires a file path\n", stderr)
                    return 2
                }
                outPath = (args[idx + 1] as NSString).expandingTildeInPath
                idx += 2
            } else if tok == "--redact" {
                redact = true
                idx += 1
            } else if noteQuery == nil && !tok.hasPrefix("-") {
                noteQuery = tok
                idx += 1
            } else {
                fputs("error: unknown export-note option '\(tok)'\n", stderr)
                return 2
            }
        }

        guard let query = noteQuery, !query.isEmpty else {
            fputs("usage: nook export-note <note-title> [--format md|txt] [--out <path>] [--redact]\n", stderr)
            return 2
        }

        let format: NoteExportFormat = {
            if let explicitFormat { return explicitFormat }
            if let outPath, outPath.lowercased().hasSuffix(".txt") { return .plainText }
            return .markdown
        }()

        let store = makeStore(customVaultURL: customVaultURL)
        guard let document = unlockVault(store: store, keyfileData: keyfileData, reason: "Export Nook note '\(query)'") else {
            return 1
        }

        let matched = document.notes.first { $0.title.trimmingCharacters(in: .whitespacesAndNewlines).caseInsensitiveCompare(query) == .orderedSame }
            ?? document.notes.first { $0.title.localizedCaseInsensitiveContains(query) }
            ?? document.notes.first { $0.matches(query: query) }

        guard let note = matched else {
            fputs("error: no note matching '\(query)' found in Nook vault\n", stderr)
            return 1
        }

        let rendered = NoteExporter.render(note, format: format, redactSecrets: redact)
        if let outPath {
            let outURL = URL(fileURLWithPath: outPath)
            do {
                try FileManager.default.createDirectory(at: outURL.deletingLastPathComponent(), withIntermediateDirectories: true)
                try Data(rendered.utf8).write(to: outURL, options: [.atomic])
                if !redact && !note.secrets.isEmpty {
                    try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: outURL.path)
                }
                print("Exported '\(note.title)' -> \(outURL.path) (\(format.displayName)\(redact ? ", redacted" : ""))")
                return 0
            } catch {
                fputs("error: failed to write \(outURL.path): \(error.localizedDescription)\n", stderr)
                return 1
            }
        } else {
            FileHandle.standardOutput.write(Data(rendered.utf8))
            return 0
        }
    }

    private static func runExportFolderCommand(args: [String], customVaultURL: URL?, keyfileData: Data?) -> Int32 {
        var folder: String?
        var format: FolderExportFormat = .markdown
        var outPath: String?
        var redact = false
        var i = 0
        while i < args.count {
            let t = args[i]
            if (t == "--format" || t == "-f"), i + 1 < args.count {
                switch args[i + 1].lowercased().trimmingCharacters(in: CharacterSet(charactersIn: ".")) {
                case "md", "markdown": format = .markdown
                case "txt", "text": format = .plainText
                case "env", "dotenv": format = .dotEnv
                default:
                    fputs("error: unsupported folder format '\(args[i + 1])' (use md, txt, or env)\n", stderr)
                    return 2
                }
                i += 2
            } else if (t == "--out" || t == "-o"), i + 1 < args.count {
                outPath = (args[i + 1] as NSString).expandingTildeInPath
                i += 2
            } else if t == "--redact" {
                redact = true
                i += 1
            } else if folder == nil && !t.hasPrefix("-") {
                folder = t
                i += 1
            } else {
                i += 1
            }
        }
        guard let folder else {
            fputs("usage: nook export-folder <folder> [--format md|txt|env] [--out <path>] [--redact]\n", stderr)
            return 2
        }
        let store = makeStore(customVaultURL: customVaultURL)
        guard let doc = unlockVault(store: store, keyfileData: keyfileData, reason: "Export folder '\(folder)'") else { return 1 }
        let content = NoteExporter.renderFolderBundle(notes: doc.notes, folderName: folder, format: format, redactSecrets: redact)
        if let outPath {
            let url = URL(fileURLWithPath: outPath)
            do {
                try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
                try Data(content.utf8).write(to: url, options: [.atomic])
                if !redact { try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path) }
                print("Exported folder '\(folder)' -> \(url.path)")
                return 0
            } catch {
                fputs("error: \(error.localizedDescription)\n", stderr)
                return 1
            }
        } else {
            FileHandle.standardOutput.write(Data(content.utf8))
            return 0
        }
    }

    private static func runImportVaultCommand(args: [String], customVaultURL: URL?, keyfileData: Data?) -> Int32 {
        var filePath: String?
        var folder: String?
        var i = 0
        while i < args.count {
            if args[i] == "--folder", i + 1 < args.count { folder = args[i + 1]; i += 2 }
            else if filePath == nil && !args[i].hasPrefix("-") { filePath = (args[i] as NSString).expandingTildeInPath; i += 1 }
            else { i += 1 }
        }
        guard let filePath else {
            fputs("usage: nook import-vault <export-file> [--folder <name>]\n", stderr)
            return 2
        }
        let store = makeStore(customVaultURL: customVaultURL)
        guard let unlocked = unlockVaultForWrite(store: store, keyfileData: keyfileData, reason: "Import credentials into Nook vault") else { return 1 }
        do {
            let res = try VaultImporter.importFile(at: URL(fileURLWithPath: filePath), targetFolder: folder, existingNotes: unlocked.document.notes)
            var updated = unlocked.document
            updated.notes.insert(contentsOf: res.notes, at: 0)
            try store.save(updated, session: unlocked.session)
            print("Imported \(res.notes.count) note(s) from \(res.detectedFormat.rawValue) (\(res.skippedDuplicates) duplicate(s) skipped).")
            return 0
        } catch {
            fputs("error: \(error.localizedDescription)\n", stderr)
            return 1
        }
    }

    private static func runRecoverySheetCommand(args: [String], customVaultURL: URL?, keyfileData: Data?) -> Int32 {
        var outPath: String?
        var i = 0
        while i < args.count {
            if (args[i] == "--out" || args[i] == "-o"), i + 1 < args.count {
                outPath = (args[i + 1] as NSString).expandingTildeInPath
                i += 2
            } else { i += 1 }
        }
        guard let outPath else {
            fputs("usage: nook recovery-sheet --out <path.html>\n", stderr)
            return 2
        }
        let store = makeStore(customVaultURL: customVaultURL)
        guard let unlocked = unlockVaultForWrite(store: store, keyfileData: keyfileData, reason: "Generate Nook Emergency Recovery Sheet") else { return 1 }
        let html = NoteExporter.renderEmergencyRecoverySheetHTML(
            document: unlocked.document,
            header: unlocked.session?.header ?? (try? store.inspectCurrentHeader()),
            vaultPath: store.vaultURL.path,
            keyfileData: keyfileData,
            includeTotpQRCodes: true
        )
        let url = URL(fileURLWithPath: outPath)
        do {
            try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            try Data(html.utf8).write(to: url, options: [.atomic])
            try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
            print("Saved Emergency Recovery Sheet -> \(url.path)")
            return 0
        } catch {
            fputs("error: \(error.localizedDescription)\n", stderr)
            return 1
        }
    }

    private static func runDiffEnvCommand(args: [String], customVaultURL: URL?, keyfileData: Data?) -> Int32 {
        guard args.count >= 2 else {
            fputs("usage: nook diff-env <folder> <dotenv-file>\n", stderr)
            return 2
        }
        let folder = args[0]
        let envPath = (args[1] as NSString).expandingTildeInPath
        let store = makeStore(customVaultURL: customVaultURL)
        guard let doc = unlockVault(store: store, keyfileData: keyfileData, reason: "Diff .env against folder '\(folder)'") else { return 1 }
        let vaultVars = VaultStore.resolveEnvironment(for: folder, in: doc)?.variables ?? [:]
        let localContent = (try? String(contentsOfFile: envPath, encoding: .utf8)) ?? ""
        let rep = DotEnvDiffEngine.diff(folderName: folder, vaultVars: vaultVars, localDotEnvContent: localContent)
        print("Diff '\(folder)' vs \(envPath) — Matching: \(rep.matchingCount), Missing local: \(rep.missingInLocal.count), Changed: \(rep.differentValues.count), Local only: \(rep.missingInVault.count)")
        for d in rep.allDrifts {
            print("  [\(d.status.rawValue)] \(d.key)")
        }
        return rep.totalDriftCount == 0 ? 0 : 3
    }

    private static func runSshKeygenCommand(args: [String], customVaultURL: URL?, keyfileData: Data?) -> Int32 {
        var comment = "nook-vault"
        var saveFolder: String?
        var i = 0
        while i < args.count {
            if args[i] == "--comment", i + 1 < args.count { comment = args[i + 1]; i += 2 }
            else if args[i] == "--save", i + 1 < args.count { saveFolder = args[i + 1]; i += 2 }
            else { i += 1 }
        }
        if let saveFolder {
            let store = makeStore(customVaultURL: customVaultURL)
            guard let unlocked = unlockVaultForWrite(store: store, keyfileData: keyfileData, reason: "Save generated Ed25519 SSH key to vault") else { return 1 }
            let note = DevCryptoToolkit.makeSshKeyNote(title: "SSH Key (\(comment))", folder: saveFolder, comment: comment)
            var updated = unlocked.document
            updated.notes.insert(note, at: 0)
            do {
                try store.save(updated, session: unlocked.session)
                print("Saved Ed25519 SSH key to folder '\(saveFolder)'")
                print("Fingerprint: \(note.secrets[0].value)")
                print("Public Key:  \(note.secrets[1].value)")
                return 0
            } catch {
                fputs("error: \(error.localizedDescription)\n", stderr)
                return 1
            }
        } else {
            let kp = DevCryptoToolkit.generateEd25519SshKeypair(comment: comment)
            print("Fingerprint: \(kp.fingerprintSha256)")
            print("Public Key:  \(kp.publicKeyAuthorizedLine)")
            print("\n\(kp.privateKeyOpenSshPem)")
            return 0
        }
    }

    private static func runInjectCommand(args: [String], customVaultURL: URL?, keyfileData: Data?, jsonOut: Bool) -> Int32 {
        var inputPath: String?
        var outputPath: String?
        var allowFolders: Set<String>?
        var allowMissing = false
        var dryRun = false

        var i = 0
        while i < args.count {
            switch args[i] {
            case "-i", "--in", "--input":
                guard i + 1 < args.count else { fputs("error: --in requires a path or '-'\n", stderr); return 2 }
                inputPath = args[i + 1]; i += 2
            case "-o", "--out", "--output":
                guard i + 1 < args.count else { fputs("error: --out requires a path\n", stderr); return 2 }
                outputPath = (args[i + 1] as NSString).expandingTildeInPath; i += 2
            case "--allow-folders":
                guard i + 1 < args.count else { fputs("error: --allow-folders requires comma-separated folder names\n", stderr); return 2 }
                allowFolders = Set(args[i + 1].split(separator: ",").map { String($0).trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty })
                i += 2
            case "--allow-missing":
                allowMissing = true; i += 1
            case "--dry-run":
                dryRun = true; i += 1
            default:
                if inputPath == nil {
                    inputPath = args[i]; i += 1
                } else {
                    fputs("error: unexpected argument '\(args[i])'\n", stderr); return 2
                }
            }
        }

        let templateText: String
        if let inputPath, inputPath != "-" {
            let expanded = (inputPath as NSString).expandingTildeInPath
            guard let text = try? String(contentsOfFile: expanded, encoding: .utf8) else {
                fputs("error: could not read template at '\(expanded)'\n", stderr)
                return 1
            }
            templateText = text
        } else {
            let stdinData = FileHandle.standardInput.readDataToEndOfFile()
            guard let text = String(data: stdinData, encoding: .utf8) else {
                fputs("error: stdin is not valid UTF-8\n", stderr)
                return 1
            }
            templateText = text
        }

        let store = makeStore(customVaultURL: customVaultURL)
        guard let document = unlockVault(store: store, keyfileData: keyfileData, reason: "Resolve Nook template references") else {
            return 1
        }

        do {
            let result = try TemplateInjectionEngine.render(
                template: templateText,
                document: document,
                allowedFolders: allowFolders,
                allowMissing: allowMissing,
                dryRun: dryRun
            )
            if dryRun {
                if jsonOut {
                    let payload: [String: Any] = [
                        "complete": result.isComplete,
                        "resolved": result.resolvedReferences.map { [
                            "uri": "nook://\($0.reference.rawURI)",
                            "folder": $0.matchedFolder ?? "",
                            "note": $0.matchedNoteTitle,
                            "field": $0.matchedFieldLabel,
                            "is2FA": $0.isTOTP
                        ] },
                        "missing": result.missingReferences.map { "nook://\($0.rawURI)" }
                    ]
                    if let data = try? JSONSerialization.data(withJSONObject: payload, options: [.prettyPrinted, .sortedKeys]),
                       let str = String(data: data, encoding: .utf8) {
                        print(str)
                    }
                } else {
                    print("Nook Inject Dry-Run (no secret values emitted):")
                    print("  Resolved: \(result.resolvedReferences.count)  |  Missing: \(result.missingReferences.count)")
                    for r in result.resolvedReferences {
                        print("  [OK]      nook://\(r.reference.rawURI) -> \(r.matchedFolder ?? "(unfiled)") / \(r.matchedNoteTitle) · \(r.matchedFieldLabel)\(r.isTOTP ? " (2FA)" : "")")
                    }
                    for m in result.missingReferences {
                        print("  [MISSING] nook://\(m.rawURI)")
                    }
                }
                return result.isComplete ? 0 : 2
            }

            let rendered = result.renderedText ?? ""
            if let outputPath {
                try Data(rendered.utf8).write(to: URL(fileURLWithPath: outputPath), options: [.atomic])
                try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: outputPath)
                fputs("Wrote rendered output to \(outputPath) (0600, \(result.resolvedReferences.count) references resolved)\n", stderr)
            } else {
                FileHandle.standardOutput.write(Data(rendered.utf8))
            }
            return 0
        } catch {
            fputs("error: \(error.localizedDescription)\n", stderr)
            return 2
        }
    }

    private static func runGuardCommand(args: [String], jsonOut: Bool) -> Int32 {
        var staged = false
        var installHook = false
        var force = false
        var targetPath: String?

        var i = 0
        while i < args.count {
            switch args[i] {
            case "--staged": staged = true; i += 1
            case "--install-hook": installHook = true; i += 1
            case "--force": force = true; i += 1
            default:
                if targetPath == nil {
                    targetPath = (args[i] as NSString).expandingTildeInPath; i += 1
                } else {
                    fputs("error: unexpected argument '\(args[i])'\n", stderr); return 2
                }
            }
        }

        let targetURL = URL(fileURLWithPath: targetPath ?? FileManager.default.currentDirectoryPath)

        if installHook {
            do {
                let cliPath = URL(fileURLWithPath: CommandLine.arguments[0]).standardizedFileURL.path
                let hookURL = try RepoSecretGuard.installPreCommitHook(in: targetURL, cliPath: cliPath, force: force)
                print("Installed Nook pre-commit secret guard at \(hookURL.path)")
                return 0
            } catch {
                fputs("error: \(error.localizedDescription)\n", stderr)
                return 1
            }
        }

        let report: SecretGuardReport
        if staged {
            do {
                report = try RepoSecretGuard.scanStagedGitFiles(in: targetURL)
            } catch {
                fputs("error: \(error.localizedDescription)\n", stderr)
                return 1
            }
        } else {
            report = RepoSecretGuard.scanDirectory(targetURL)
        }

        if jsonOut {
            if let data = try? JSONEncoder().encode(report), let str = String(data: data, encoding: .utf8) {
                print(str)
            }
        } else if report.passed {
            print("Nook Guard: clean (\(report.scannedFileCount) file(s) scanned, 0 secret leaks detected).")
        } else {
            fputs("Nook Guard BLOCKED: \(report.findings.count) potential secret leak(s) across \(report.scannedFileCount) file(s):\n", stderr)
            for f in report.findings {
                fputs("  [\(f.ruleName)] \(f.filePath):\(f.lineNumber) -> \(f.redactedPreview)  (move to Nook: {{ nook://\(f.suggestedFolder)/\(f.suggestedKey) }})\n", stderr)
            }
        }

        return report.passed ? 0 : 2
    }

    private static func runMcpCommand(args: [String], customVaultURL: URL?, keyfileData: Data?) -> Int32 {
        var allowFolders: Set<String>?
        var printConfigOnly = false

        var i = 0
        while i < args.count {
            switch args[i] {
            case "--allow-folders":
                guard i + 1 < args.count else { fputs("error: --allow-folders requires comma-separated folder names\n", stderr); return 2 }
                allowFolders = Set(args[i + 1].split(separator: ",").map { String($0).trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty })
                i += 2
            case "--print-config":
                printConfigOnly = true; i += 1
            default:
                fputs("error: unexpected argument '\(args[i])'\n", stderr); return 2
            }
        }

        if printConfigOnly {
            let cliPath = URL(fileURLWithPath: CommandLine.arguments[0]).standardizedFileURL.path
            print(BlindMcpServer.buildClientConfigJson(
                cliPath: cliPath,
                allowedFolders: allowFolders.map { Array($0).sorted() } ?? [],
                vaultPath: customVaultURL?.path
            ))
            return 0
        }

        let store = makeStore(customVaultURL: customVaultURL)
        guard let document = unlockVault(store: store, keyfileData: keyfileData, reason: "Start Nook schema-only blind MCP server") else {
            return 1
        }

        let settings = SettingsStore().load()
        let effectiveScope: Set<String>? = {
            if let allowFolders, !allowFolders.isEmpty { return allowFolders }
            if !settings.integrations.allowedMcpFolders.isEmpty {
                return Set(settings.integrations.allowedMcpFolders)
            }
            return nil
        }()

        let options = BlindMcpOptions(
            allowedFolders: effectiveScope,
            proxyActive: settings.integrations.allowCredentialProxy,
            pinnedProxyHosts: settings.integrations.pinnedProxyHosts,
            cloudTargets: settings.integrations.cloudTargets
        )

        fputs("nook-blind-mcp \(AppSettings.appVersion) ready on stdio (schema-only; zero secret values exposed)\n", stderr)
        fflush(stderr)

        while let line = readLine(strippingNewline: true) {
            if let response = BlindMcpServer.handleJsonRpcLine(line, document: document, options: options) {
                print(response)
                fflush(stdout)
            }
        }
        return 0
    }

    private static func runProxyCommand(args: [String], customVaultURL: URL?, keyfileData: Data?, jsonOut: Bool) -> Int32 {
        var allowedHosts = Set<String>()
        var allowedFolders: Set<String>?
        var port: UInt16 = 0
        var ttlSeconds = 900
        var allowLocalhostHTTP = false

        var i = 0
        while i < args.count {
            switch args[i] {
            case "--allow-host", "--pin-host":
                guard i + 1 < args.count else { fputs("error: --allow-host requires a hostname\n", stderr); return 2 }
                for h in args[i + 1].split(separator: ",") {
                    let clean = String(h).trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
                    if !clean.isEmpty { allowedHosts.insert(clean) }
                }
                i += 2
            case "--allow-folders", "--allow-folder":
                guard i + 1 < args.count else { fputs("error: --allow-folders requires folder name(s)\n", stderr); return 2 }
                let parts = args[i + 1].split(separator: ",").map { String($0).trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty }
                if allowedFolders == nil { allowedFolders = Set(parts) } else { allowedFolders?.formUnion(parts) }
                i += 2
            case "--port":
                guard i + 1 < args.count, let parsed = UInt16(args[i + 1]) else { fputs("error: --port requires a valid TCP port\n", stderr); return 2 }
                port = parsed; i += 2
            case "--ttl":
                guard i + 1 < args.count, let parsed = Int(args[i + 1]), parsed > 0, parsed <= 86400 else {
                    fputs("error: --ttl requires seconds between 1 and 86400\n", stderr); return 2
                }
                ttlSeconds = parsed; i += 2
            case "--allow-localhost-http":
                allowLocalhostHTTP = true; i += 1
            default:
                fputs("error: unexpected argument '\(args[i])'\n", stderr); return 2
            }
        }

        let settings = SettingsStore().load()
        if allowedHosts.isEmpty {
            allowedHosts = Set(settings.integrations.pinnedProxyHosts.map { $0.lowercased() })
        }
        guard !allowedHosts.isEmpty else {
            fputs("error: at least one destination host must be pinned via --allow-host <domain> (e.g. --allow-host api.stripe.com)\n", stderr)
            return 2
        }

        let store = makeStore(customVaultURL: customVaultURL)
        guard let document = unlockVault(store: store, keyfileData: keyfileData, reason: "Start Nook host-pinned blind credential proxy") else {
            return 1
        }

        let token = CredentialProxyPolicy.generateSessionToken()
        let expiresAt = Date().addingTimeInterval(TimeInterval(ttlSeconds))
        let policy = CredentialProxyPolicy(
            sessionToken: token,
            allowedHosts: allowedHosts,
            allowedFolders: allowedFolders,
            allowLocalhostHTTP: allowLocalhostHTTP,
            expiresAt: expiresAt
        )
        let server = LoopbackCredentialProxyServer(document: document, policy: policy)
        do {
            let boundPort = try server.start(preferredPort: port)
            let url = "http://127.0.0.1:\(boundPort)/proxy"
            if jsonOut {
                let info: [String: Any] = [
                    "proxyUrl": url,
                    "sessionToken": token,
                    "pinnedHosts": Array(allowedHosts).sorted(),
                    "allowedFolders": allowedFolders.map { Array($0).sorted() } ?? [],
                    "ttlSeconds": ttlSeconds
                ]
                if let data = try? JSONSerialization.data(withJSONObject: info, options: [.sortedKeys]),
                   let str = String(data: data, encoding: .utf8) {
                    print(str)
                    fflush(stdout)
                }
            } else {
                fputs("Nook Host-Pinned Blind Proxy listening on \(url)\n", stderr)
                fputs("NOOK_PROXY_URL=\(url)\n", stderr)
                fputs("NOOK_PROXY_TOKEN=\(token)\n", stderr)
                fputs("Pinned hosts: \(Array(allowedHosts).sorted().joined(separator: ", "))  |  Lease TTL: \(ttlSeconds)s\n", stderr)
                fflush(stderr)
            }
            Thread.sleep(forTimeInterval: TimeInterval(ttlSeconds))
            server.stop()
            fputs("Nook proxy lease expired and stopped.\n", stderr)
            return 0
        } catch {
            fputs("error: failed to bind loopback proxy: \(error.localizedDescription)\n", stderr)
            return 1
        }
    }

    private static func runCloudCommand(args: [String], customVaultURL: URL?, keyfileData: Data?, jsonOut: Bool) -> Int32 {
        guard args.count >= 3 else {
            fputs("usage: nook cloud <diff|push> <cloudflare|github|railway> <folder> --target <project-or-repo> [--env <env>] [--stage <dev|staging|prod>] [--name <label>] [--offline] [--apply] [--confirm-prod <name>]\n", stderr)
            return 2
        }

        let action = args[0].lowercased()
        guard action == "diff" || action == "push" else {
            fputs("error: cloud action must be 'diff' or 'push'\n", stderr)
            return 2
        }
        guard let provider = CloudProviderKind(rawValue: args[1].lowercased()) else {
            fputs("error: provider must be cloudflare, github, or railway\n", stderr)
            return 2
        }
        let folder = args[2]

        var projectOrRepo = ""
        var environment: String?
        var stage = "staging"
        var targetName: String?
        var offline = false
        var apply = false
        var confirmProd: String?

        var i = 3
        while i < args.count {
            switch args[i] {
            case "--target", "--repo", "--worker", "--service":
                guard i + 1 < args.count else { fputs("error: \(args[i]) requires a value\n", stderr); return 2 }
                projectOrRepo = args[i + 1]; i += 2
            case "--env", "--environment":
                guard i + 1 < args.count else { fputs("error: \(args[i]) requires a value\n", stderr); return 2 }
                environment = args[i + 1]; i += 2
            case "--stage":
                guard i + 1 < args.count else { fputs("error: --stage requires a value\n", stderr); return 2 }
                stage = args[i + 1]; i += 2
            case "--name":
                guard i + 1 < args.count else { fputs("error: --name requires a value\n", stderr); return 2 }
                targetName = args[i + 1]; i += 2
            case "--offline":
                offline = true; i += 1
            case "--apply":
                apply = true; i += 1
            case "--confirm-prod":
                guard i + 1 < args.count else { fputs("error: --confirm-prod requires the target name\n", stderr); return 2 }
                confirmProd = args[i + 1]; i += 2
            default:
                fputs("error: unexpected argument '\(args[i])'\n", stderr); return 2
            }
        }

        if provider == .github && projectOrRepo.isEmpty {
            fputs("error: GitHub Actions bridge requires --target <owner/repo>\n", stderr)
            return 2
        }

        let resolvedName = targetName ?? "\(provider.rawValue)-\(folder)-\(stage)"
        let settingsStore = SettingsStore()
        var settings = settingsStore.load()
        var target = settings.integrations.cloudTargets.first {
            $0.name.caseInsensitiveCompare(resolvedName) == .orderedSame ||
            ($0.provider == provider && $0.folder.caseInsensitiveCompare(folder) == .orderedSame && $0.projectOrRepo.caseInsensitiveCompare(projectOrRepo) == .orderedSame && ($0.environment ?? "") == (environment ?? ""))
        } ?? CloudBridgeTarget(
            name: resolvedName,
            provider: provider,
            folder: folder,
            stage: stage,
            projectOrRepo: projectOrRepo,
            environment: environment
        )
        target.stage = stage
        if !projectOrRepo.isEmpty { target.projectOrRepo = projectOrRepo }
        if environment != nil { target.environment = environment }

        let store = makeStore(customVaultURL: customVaultURL)
        guard let document = unlockVault(store: store, keyfileData: keyfileData, reason: "Run Nook cloud bridge \(action) for '\(folder)'") else {
            return 1
        }

        var remoteKeys: [CloudRemoteKeyMetadata]?
        if !offline {
            do {
                remoteKeys = try CloudSecretBridge.fetchRemoteKeyMetadata(for: target)
            } catch {
                fputs("note: could not query live remote metadata (\(error.localizedDescription)); falling back to local SHA-256 fingerprints.\n", stderr)
            }
        }

        let plan = CloudSecretBridge.computeDiffPlan(target: target, document: document, remoteKeys: remoteKeys)

        if action == "diff" || !apply {
            if jsonOut, let data = try? JSONEncoder().encode(plan), let str = String(data: data, encoding: .utf8) {
                print(str)
            } else {
                print("Nook Cloud Bridge \(action == "push" ? "Dry-Run Preview" : "Diff"): \(target.provider.displayName) · \(target.name)")
                print("Folder: \(target.folder)  |  Stage: \(target.stage)\(target.environment.map { " (\($0))" } ?? "")  |  \(plan.summaryText)")
                for item in plan.items {
                    print("  [\(item.status.rawValue.uppercased())] \(item.key) — \(item.detail)")
                }
                if action == "push" {
                    if plan.requiresProdConfirmation {
                        print("\nProduction stage safeguard: pass --apply --confirm-prod \"\(target.name)\" to push.")
                    } else {
                        print("\nDry-run only. Pass --apply to push these secrets via stdin.")
                    }
                }
            }
            return 0
        }

        do {
            let result = try CloudSecretBridge.pushSecrets(
                target: target,
                document: document,
                apply: apply,
                confirmProdToken: confirmProd
            )
            if let idx = settings.integrations.cloudTargets.firstIndex(where: { $0.id == result.updatedTarget.id }) {
                settings.integrations.cloudTargets[idx] = result.updatedTarget
            } else {
                settings.integrations.cloudTargets.append(result.updatedTarget)
            }
            settingsStore.save(settings)
            print(result.outputMessage)
            return 0
        } catch {
            fputs("error: \(error.localizedDescription)\n", stderr)
            return 2
        }
    }

    private static func printUsage() {
        print(
            """
            nook \(AppSettings.appVersion) — Zero-disk secret runner & local credential broker for Nook Vault

            USAGE:
              nook folders
              nook env <folder-or-note> -- <command> [args...]
              nook print-env <folder-or-note> [--json]
              nook get <folder-or-note> <label>
              nook totp <folder-or-note> [label]
              nook inject -i <template-file|-> [-o <out>] [--allow-folders a,b] [--dry-run] [--allow-missing]
              nook guard [--staged | <path>] [--install-hook [--force]] [--json]
              nook mcp [--allow-folders a,b] [--print-config]
              nook proxy --allow-host <domain> [--allow-folders a,b] [--port <port>] [--ttl <sec>] [--json]
              nook cloud <diff|push> <cloudflare|github|railway> <folder> --target <project-or-repo> [--env <env>] [--stage <stage>] [--apply] [--confirm-prod <name>]
              nook export-note <note-title> [--format md|txt] [--out <path>] [--redact]
              nook export-folder <folder> [--format md|txt|env] [--out <path>] [--redact]
              nook import-vault <export-file> [--folder <name>]
              nook recovery-sheet --out <path.html>
              nook diff-env <folder> <dotenv-file>
              nook ssh-keygen [--comment <text>] [--save <folder>]
              nook jwt-inspect <jwt-token>
              nook doctor [--json]
              nook scan <directory> [--folder <name>] [--include-examples] [--no-code] [--dry-run]

            EXAMPLES:
              nook inject -i config.tmpl.yaml --dry-run
              nook guard --staged
              nook mcp --allow-folders staging --print-config
              nook proxy --allow-host api.stripe.com --allow-folders payments --ttl 900
              nook cloud diff cloudflare api --target my-worker --stage staging
              nook cloud push github api --target owner/repo --stage prod --apply --confirm-prod github-api-prod

            OPTIONS:
              --vault <path>    Use a custom vault.nook or .nookbackup file
              --keyfile <path>  Supply 2FA keyfile for Keyfile-protected vaults (or env NOOK_KEYFILE)
              --json            Output machine-readable JSON
              -v, --version     Show CLI version
              -h, --help        Show this help
            """
        )
    }
}

exit(NookCLI.run(arguments: CommandLine.arguments))
