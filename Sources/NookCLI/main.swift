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

    private static func printUsage() {
        print(
            """
            nook \(AppSettings.appVersion) — Zero-disk secret runner for Nook Vault

            USAGE:
              nook folders
              nook env <folder-or-note> -- <command> [args...]
              nook print-env <folder-or-note> [--json]
              nook get <folder-or-note> <label>
              nook totp <folder-or-note> [label]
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
              nook folders
              nook env wealthclaw -- social-ops health
              nook get wealthclaw MASTODON_TOKEN
              nook export-note "Production API Keys" --format md --out api-keys.md --redact
              nook doctor --json
              nook scan ~/projects/myapp --folder myapp --dry-run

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
