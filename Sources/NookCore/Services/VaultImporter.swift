import Foundation

private final class PipeBox: @unchecked Sendable {
    var data = Data()
}

/// Supported third-party password manager / browser export formats.
public enum VaultImportFormat: String, CaseIterable, Identifiable, Sendable {
    case bitwardenJSON = "Bitwarden JSON"
    case bitwardenCSV = "Bitwarden CSV"
    case onePassword1PUX = "1Password (.1pux)"
    case onePasswordCSV = "1Password CSV"
    case keePassXML = "KeePass 2.x XML"
    case browserCSV = "Browser CSV (Chrome / Edge / Firefox)"

    public var id: String { rawValue }
}

/// Result of importing credentials from another password manager or browser export.
public struct VaultImportResult: Sendable {
    public let detectedFormat: VaultImportFormat
    public let notes: [NoteItem]
    public let skippedDuplicates: Int
    public let totalParsed: Int

    public init(
        detectedFormat: VaultImportFormat,
        notes: [NoteItem],
        skippedDuplicates: Int,
        totalParsed: Int
    ) {
        self.detectedFormat = detectedFormat
        self.notes = notes
        self.skippedDuplicates = skippedDuplicates
        self.totalParsed = totalParsed
    }
}

public enum VaultImportError: LocalizedError, Sendable {
    case unsupportedFormat
    case unreadableArchive(String)

    public var errorDescription: String? {
        switch self {
        case .unsupportedFormat:
            return "Could not recognize export format. Supported: Bitwarden JSON/CSV, 1Password CSV/.1pux, KeePass XML, Chrome/Edge/Firefox CSV."
        case .unreadableArchive(let msg):
            return "Could not extract 1Password .1pux archive: \(msg)"
        }
    }
}

/// Offline zero-dependency importer for Bitwarden, 1Password, KeePass, and Browser password exports.
public enum VaultImporter {
    public static func importFile(
        at url: URL,
        targetFolder: String? = nil,
        existingNotes: [NoteItem] = []
    ) throws -> VaultImportResult {
        let ext = url.pathExtension.lowercased()
        if ext == "1pux" {
            let exportData = try extract1PUXExportData(from: url)
            return try importContent(
                exportData,
                filenameHint: "export.1pux",
                targetFolder: targetFolder,
                existingNotes: existingNotes
            )
        }
        let data = try Data(contentsOf: url)
        let text = String(data: data, encoding: .utf8) ?? String(decoding: data, as: UTF8.self)
        return try importContent(
            text,
            filenameHint: url.lastPathComponent,
            targetFolder: targetFolder,
            existingNotes: existingNotes
        )
    }

    public static func importContent(
        _ rawText: String,
        filenameHint: String? = nil,
        targetFolder: String? = nil,
        existingNotes: [NoteItem] = []
    ) throws -> VaultImportResult {
        let cleaned = rawText.replacingOccurrences(of: "\u{FEFF}", with: "").trimmingCharacters(in: .whitespacesAndNewlines)
        guard !cleaned.isEmpty else { throw VaultImportError.unsupportedFormat }

        let format: VaultImportFormat
        let parsedNotes: [NoteItem]

        if cleaned.hasPrefix("{") {
            if let data = cleaned.data(using: .utf8),
               let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any] {
                if obj["accounts"] != nil {
                    format = .onePassword1PUX
                    parsedNotes = parse1PUXJSON(obj, defaultFolder: targetFolder)
                } else if obj["items"] != nil {
                    format = .bitwardenJSON
                    parsedNotes = parseBitwardenJSON(obj, defaultFolder: targetFolder)
                } else {
                    throw VaultImportError.unsupportedFormat
                }
            } else {
                throw VaultImportError.unsupportedFormat
            }
        } else if cleaned.hasPrefix("<") && cleaned.contains("KeePassFile") {
            format = .keePassXML
            parsedNotes = parseKeePassXML(cleaned, defaultFolder: targetFolder)
        } else {
            let rows = parseCSV(cleaned)
            guard rows.count >= 2 else { throw VaultImportError.unsupportedFormat }
            let headers = rows[0].map { $0.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() }
            if headers.contains("login_username") || headers.contains("login_password") {
                format = .bitwardenCSV
            } else if headers.contains("onetimepassword") || headers.contains("one-time password") || (headers.contains("title") && headers.contains("website")) {
                format = .onePasswordCSV
            } else if headers.contains("username") || headers.contains("password") || headers.contains("url") {
                format = .browserCSV
            } else {
                throw VaultImportError.unsupportedFormat
            }
            parsedNotes = parseCSVRows(rows, headers: headers, defaultFolder: targetFolder ?? defaultFolderName(for: format))
        }

        let (deduped, skipped) = deduplicate(parsedNotes, against: existingNotes)
        return VaultImportResult(
            detectedFormat: format,
            notes: deduped,
            skippedDuplicates: skipped,
            totalParsed: parsedNotes.count
        )
    }

    private static func defaultFolderName(for format: VaultImportFormat) -> String {
        switch format {
        case .bitwardenJSON, .bitwardenCSV: return "Bitwarden Import"
        case .onePassword1PUX, .onePasswordCSV: return "1Password Import"
        case .keePassXML: return "KeePass Import"
        case .browserCSV: return "Browser Passwords"
        }
    }

    // MARK: - 1Password .1pux

    private static func extract1PUXExportData(from url: URL) throws -> String {
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/usr/bin/unzip")
        proc.arguments = ["-p", url.path, "export.data"]
        let outPipe = Pipe()
        let errPipe = Pipe()
        proc.standardOutput = outPipe
        proc.standardError = errPipe
        try proc.run()
        // Read both pipes together. Reading stdout to EOF before stderr can deadlock when unzip writes a full stderr buffer.
        let outputBox = PipeBox()
        let errorBox = PipeBox()
        let group = DispatchGroup()
        group.enter()
        DispatchQueue.global(qos: .userInitiated).async {
            outputBox.data = outPipe.fileHandleForReading.readDataToEndOfFile()
            group.leave()
        }
        group.enter()
        DispatchQueue.global(qos: .userInitiated).async {
            errorBox.data = errPipe.fileHandleForReading.readDataToEndOfFile()
            group.leave()
        }
        group.wait()
        proc.waitUntilExit()
        let data = outputBox.data
        guard proc.terminationStatus == 0, !data.isEmpty else {
            let errText = String(data: errorBox.data, encoding: .utf8) ?? "export.data not found"
            throw VaultImportError.unreadableArchive(errText.trimmingCharacters(in: .whitespacesAndNewlines))
        }
        return String(decoding: data, as: UTF8.self)
    }

    private static func parse1PUXJSON(_ root: [String: Any], defaultFolder: String?) -> [NoteItem] {
        var result: [NoteItem] = []
        let accounts = root["accounts"] as? [[String: Any]] ?? []
        for account in accounts {
            let vaults = account["vaults"] as? [[String: Any]] ?? []
            for vault in vaults {
                let vaultAttrs = vault["attrs"] as? [String: Any]
                let vaultName = (vaultAttrs?["name"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines)
                let folder = normalizedNonEmpty(defaultFolder) ?? normalizedNonEmpty(vaultName) ?? "1Password Import"

                let items = vault["items"] as? [[String: Any]] ?? []
                for item in items {
                    let overview = item["overview"] as? [String: Any] ?? [:]
                    let details = item["details"] as? [String: Any] ?? [:]
                    let title = normalizedNonEmpty(overview["title"] as? String) ?? "1Password Item"
                    let urlStr = normalizedNonEmpty(overview["url"] as? String)
                    let notesPlain = (details["notesPlain"] as? String) ?? ""

                    var secrets: [SecretEntry] = []
                    if let urlStr {
                        secrets.append(SecretEntry(label: "URL", value: urlStr, isMaskedByDefault: false))
                    }

                    for field in details["loginFields"] as? [[String: Any]] ?? [] {
                        let designation = (field["designation"] as? String)?.lowercased() ?? ""
                        let name = normalizedNonEmpty(field["name"] as? String) ?? (designation == "password" ? "Password" : "Username")
                        let value = (field["value"] as? String) ?? ""
                        guard !value.isEmpty else { continue }
                        let masked = (designation == "password") || ((field["fieldType"] as? String) == "P")
                        secrets.append(SecretEntry(label: designation == "username" ? "Username" : (designation == "password" ? "Password" : name), value: value, isMaskedByDefault: masked))
                    }

                    for section in details["sections"] as? [[String: Any]] ?? [] {
                        for field in section["fields"] as? [[String: Any]] ?? [] {
                            let label = normalizedNonEmpty(field["title"] as? String) ?? "Field"
                            let valObj = field["value"] as? [String: Any] ?? [:]
                            if let totp = valObj["totp"] as? String, !totp.isEmpty {
                                secrets.append(SecretEntry(label: "2FA (TOTP)", value: totp, isMaskedByDefault: true))
                            } else if let concealed = valObj["concealed"] as? String, !concealed.isEmpty {
                                secrets.append(SecretEntry(label: label, value: concealed, isMaskedByDefault: true))
                            } else if let str = valObj["string"] as? String, !str.isEmpty {
                                secrets.append(SecretEntry(label: label, value: str, isMaskedByDefault: false))
                            }
                        }
                    }

                    let category: NoteCategory = secrets.isEmpty ? .note : .login
                    result.append(NoteItem(title: title, folder: folder, category: category, body: notesPlain, secrets: secrets))
                }
            }
        }
        return result
    }

    // MARK: - Bitwarden JSON

    private static func parseBitwardenJSON(_ root: [String: Any], defaultFolder: String?) -> [NoteItem] {
        var folderMap: [String: String] = [:]
        for f in root["folders"] as? [[String: Any]] ?? [] {
            if let id = f["id"] as? String, let name = f["name"] as? String {
                folderMap[id] = name
            }
        }

        var result: [NoteItem] = []
        for item in root["items"] as? [[String: Any]] ?? [] {
            let title = normalizedNonEmpty(item["name"] as? String) ?? "Bitwarden Item"
            let folderID = item["folderId"] as? String
            let folder = normalizedNonEmpty(defaultFolder) ?? folderID.flatMap { folderMap[$0] } ?? "Bitwarden Import"
            let notesText = (item["notes"] as? String) ?? ""
            var secrets: [SecretEntry] = []

            if let login = item["login"] as? [String: Any] {
                if let uris = login["uris"] as? [[String: Any]], let firstURI = normalizedNonEmpty(uris.first?["uri"] as? String) {
                    secrets.append(SecretEntry(label: "URL", value: firstURI, isMaskedByDefault: false))
                }
                if let user = normalizedNonEmpty(login["username"] as? String) {
                    secrets.append(SecretEntry(label: "Username", value: user, isMaskedByDefault: false))
                }
                if let pass = normalizedNonEmpty(login["password"] as? String) {
                    secrets.append(SecretEntry(label: "Password", value: pass, isMaskedByDefault: true))
                }
                if let totp = normalizedNonEmpty(login["totp"] as? String) {
                    secrets.append(SecretEntry(label: "2FA (TOTP)", value: totp, isMaskedByDefault: true))
                }
            }

            if let card = item["card"] as? [String: Any] {
                if let num = normalizedNonEmpty(card["number"] as? String) {
                    secrets.append(SecretEntry(label: "Card Number", value: num, isMaskedByDefault: true))
                }
                if let code = normalizedNonEmpty(card["code"] as? String) {
                    secrets.append(SecretEntry(label: "CVV", value: code, isMaskedByDefault: true))
                }
            }

            for field in item["fields"] as? [[String: Any]] ?? [] {
                guard let name = normalizedNonEmpty(field["name"] as? String),
                      let val = normalizedNonEmpty(field["value"] as? String) else { continue }
                let isHidden = (field["type"] as? Int) == 1
                secrets.append(SecretEntry(label: name, value: val, isMaskedByDefault: isHidden))
            }

            let typeCode = item["type"] as? Int ?? 1
            let category: NoteCategory = typeCode == 3 ? .finance : (typeCode == 2 ? .note : .login)
            result.append(NoteItem(title: title, folder: folder, category: category, body: notesText, secrets: secrets))
        }
        return result
    }

    // MARK: - KeePass 2.x XML

    private final class KeePassXMLDelegate: NSObject, XMLParserDelegate {
        var notes: [NoteItem] = []
        let defaultFolder: String?

        private var groupStack: [String] = []
        private var inEntry = false
        private var inHistory = false
        private var inStringPair = false
        private var currentElement = ""
        private var currentText = ""
        private var currentKey = ""
        private var currentFields: [String: String] = [:]

        init(defaultFolder: String?) {
            self.defaultFolder = defaultFolder
        }

        func parser(_ parser: XMLParser, didStartElement elementName: String, namespaceURI: String?, qualifiedName qName: String?, attributes attributeDict: [String: String] = [:]) {
            currentElement = elementName
            currentText = ""
            if elementName == "History" { inHistory = true }
            else if elementName == "Group" { groupStack.append("") }
            else if elementName == "Entry" && !inHistory {
                inEntry = true
                currentFields = [:]
            } else if elementName == "String" && inEntry && !inHistory {
                inStringPair = true
                currentKey = ""
            }
        }

        func parser(_ parser: XMLParser, foundCharacters string: String) {
            currentText += string
        }

        func parser(_ parser: XMLParser, didEndElement elementName: String, namespaceURI: String?, qualifiedName qName: String?) {
            let text = currentText.trimmingCharacters(in: .whitespacesAndNewlines)
            if elementName == "Name" && !inEntry && !groupStack.isEmpty && groupStack[groupStack.count - 1].isEmpty {
                groupStack[groupStack.count - 1] = text
            } else if elementName == "Key" && inStringPair {
                currentKey = text
            } else if elementName == "Value" && inStringPair && !currentKey.isEmpty {
                currentFields[currentKey] = currentText
            } else if elementName == "String" {
                inStringPair = false
            } else if elementName == "Entry" && inEntry && !inHistory {
                inEntry = false
                let groupName = groupStack.last(where: { !$0.isEmpty }) ?? "KeePass Import"
                if groupName.lowercased().contains("recycle bin") { return }

                let title = normalizedNonEmpty(currentFields["Title"]) ?? normalizedNonEmpty(currentFields["URL"]) ?? "KeePass Entry"
                let folder = normalizedNonEmpty(defaultFolder) ?? groupName
                let body = currentFields["Notes"] ?? ""
                var secrets: [SecretEntry] = []
                if let url = normalizedNonEmpty(currentFields["URL"]) {
                    secrets.append(SecretEntry(label: "URL", value: url, isMaskedByDefault: false))
                }
                if let user = normalizedNonEmpty(currentFields["UserName"]) {
                    secrets.append(SecretEntry(label: "Username", value: user, isMaskedByDefault: false))
                }
                if let pass = normalizedNonEmpty(currentFields["Password"]) {
                    secrets.append(SecretEntry(label: "Password", value: pass, isMaskedByDefault: true))
                }
                if let otp = normalizedNonEmpty(currentFields["otp"]) ?? normalizedNonEmpty(currentFields["TOTP Seed"]) {
                    secrets.append(SecretEntry(label: "2FA (TOTP)", value: otp, isMaskedByDefault: true))
                }
                for (k, v) in currentFields.sorted(by: { $0.key < $1.key }) {
                    guard !["Title", "UserName", "Password", "URL", "Notes", "otp", "TOTP Seed"].contains(k),
                          let cleanVal = normalizedNonEmpty(v) else { continue }
                    secrets.append(SecretEntry(label: k, value: cleanVal, isMaskedByDefault: true))
                }
                notes.append(NoteItem(title: title, folder: folder, category: secrets.isEmpty ? .note : .login, body: body, secrets: secrets))
            } else if elementName == "Group" && !groupStack.isEmpty {
                groupStack.removeLast()
            } else if elementName == "History" {
                inHistory = false
            }
            currentText = ""
        }
    }

    private static func parseKeePassXML(_ xml: String, defaultFolder: String?) -> [NoteItem] {
        guard let data = xml.data(using: .utf8) else { return [] }
        let parser = XMLParser(data: data)
        let delegate = KeePassXMLDelegate(defaultFolder: defaultFolder)
        parser.delegate = delegate
        parser.parse()
        return delegate.notes
    }

    // MARK: - CSV (Bitwarden / 1Password / Chrome / Edge / Firefox)

    private static func parseCSVRows(_ rows: [[String]], headers: [String], defaultFolder: String) -> [NoteItem] {
        func col(_ row: [String], _ names: [String]) -> String? {
            for name in names {
                if let idx = headers.firstIndex(of: name), idx < row.count {
                    if let val = normalizedNonEmpty(row[idx]) { return val }
                }
            }
            return nil
        }

        var result: [NoteItem] = []
        for row in rows.dropFirst() {
            guard row.contains(where: { !$0.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }) else { continue }
            let urlVal = col(row, ["login_uri", "url", "website", "origin"])
            let userVal = col(row, ["login_username", "username", "user", "email"])
            let passVal = col(row, ["login_password", "password"])
            let totpVal = col(row, ["login_totp", "totp", "otp", "onetimepassword", "one-time password"])
            let noteBody = col(row, ["notes", "note"]) ?? ""
            let folderVal = col(row, ["folder", "grouping", "vault"]) ?? defaultFolder

            let rawTitle = col(row, ["name", "title"])
                ?? urlVal.flatMap { URL(string: $0)?.host }
                ?? urlVal
                ?? userVal
                ?? "Imported Login"

            var secrets: [SecretEntry] = []
            if let urlVal { secrets.append(SecretEntry(label: "URL", value: urlVal, isMaskedByDefault: false)) }
            if let userVal { secrets.append(SecretEntry(label: "Username", value: userVal, isMaskedByDefault: false)) }
            if let passVal { secrets.append(SecretEntry(label: "Password", value: passVal, isMaskedByDefault: true)) }
            if let totpVal { secrets.append(SecretEntry(label: "2FA (TOTP)", value: totpVal, isMaskedByDefault: true)) }

            guard !secrets.isEmpty || !noteBody.isEmpty else { continue }
            result.append(NoteItem(title: rawTitle, folder: folderVal, category: secrets.isEmpty ? .note : .login, body: noteBody, secrets: secrets))
        }
        return result
    }

    /// RFC 4180 CSV parser supporting quoted fields, embedded newlines, and escaped double quotes (`""`).
    public static func parseCSV(_ text: String) -> [[String]] {
        var rows: [[String]] = []
        var row: [String] = []
        var field = ""
        var inQuotes = false
        let chars = Array(text)
        var i = 0

        while i < chars.count {
            let ch = chars[i]
            if inQuotes {
                if ch == "\"" {
                    if i + 1 < chars.count && chars[i + 1] == "\"" {
                        field.append("\"")
                        i += 2
                        continue
                    } else {
                        inQuotes = false
                    }
                } else {
                    field.append(ch)
                }
            } else {
                if ch == "\"" && field.isEmpty {
                    inQuotes = true
                } else if ch == "," {
                    row.append(field)
                    field = ""
                } else if ch == "\r" {
                    if i + 1 < chars.count && chars[i + 1] == "\n" { i += 1 }
                    row.append(field)
                    rows.append(row)
                    row = []
                    field = ""
                } else if ch == "\n" {
                    row.append(field)
                    rows.append(row)
                    row = []
                    field = ""
                } else {
                    field.append(ch)
                }
            }
            i += 1
        }
        if !field.isEmpty || !row.isEmpty {
            row.append(field)
            rows.append(row)
        }
        return rows
    }

    // MARK: - Deduplication

    private static func deduplicate(_ incoming: [NoteItem], against existing: [NoteItem]) -> ([NoteItem], Int) {
        var seen = Set<String>()
        for note in existing where !note.isTrashed {
            seen.insert(fingerprint(for: note))
        }
        var kept: [NoteItem] = []
        var skipped = 0
        for note in incoming {
            let fp = fingerprint(for: note)
            if seen.contains(fp) {
                skipped += 1
            } else {
                seen.insert(fp)
                kept.append(note)
            }
        }
        return (kept, skipped)
    }

    private static func fingerprint(for note: NoteItem) -> String {
        let t = note.title.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let user = note.secrets.first { $0.label.lowercased().contains("user") }?.value.lowercased() ?? ""
        let pass = note.secrets.first { $0.label.lowercased().contains("pass") }?.value ?? ""
        return "\(t)|\(user)|\(pass)"
    }

    private static func normalizedNonEmpty(_ s: String?) -> String? {
        guard let trimmed = s?.trimmingCharacters(in: .whitespacesAndNewlines), !trimmed.isEmpty else { return nil }
        return trimmed
    }
}
