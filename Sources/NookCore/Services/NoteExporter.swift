import CoreImage
import CryptoKit
import Foundation

/// Supported human-readable export formats for individual notes.
public enum NoteExportFormat: String, CaseIterable, Identifiable, Sendable {
    case markdown = "md"
    case plainText = "txt"

    public var id: String { rawValue }

    public var fileExtension: String { rawValue }

    public var displayName: String {
        switch self {
        case .markdown: return "Markdown (.md)"
        case .plainText: return "Plain Text (.txt)"
        }
    }
}

/// Supported bulk folder export formats.
public enum FolderExportFormat: String, CaseIterable, Identifiable, Sendable {
    case markdown = "md"
    case plainText = "txt"
    case dotEnv = "env"

    public var id: String { rawValue }
    public var fileExtension: String { rawValue }
    public var displayName: String {
        switch self {
        case .markdown: return "Markdown Bundle (.md)"
        case .plainText: return "Plain Text Bundle (.txt)"
        case .dotEnv: return "Environment File (.env)"
        }
    }
}

/// Renders a `NoteItem` into clean, portable Markdown (`.md`) or Plain Text (`.txt`),
/// with optional redaction of masked secret values and safe filename sanitization.
public enum NoteExporter {
    public static func render(
        _ note: NoteItem,
        format: NoteExportFormat,
        redactSecrets: Bool = false
    ) -> String {
        switch format {
        case .markdown:
            return renderMarkdown(note, redactSecrets: redactSecrets)
        case .plainText:
            return renderPlainText(note, redactSecrets: redactSecrets)
        }
    }

    /// Generates a filesystem-safe export filename (e.g. `Production-API-Keys.md` or `Production-API-Keys-redacted.txt`).
    public static func suggestedFilename(
        for note: NoteItem,
        format: NoteExportFormat,
        redacted: Bool = false
    ) -> String {
        let rawTitle = note.title.trimmingCharacters(in: .whitespacesAndNewlines)
        let invalidChars = CharacterSet(charactersIn: "/\\:*?\"<>|\r\n\t")
        var sanitized = ""
        var previousWasDash = false

        for scalar in rawTitle.unicodeScalars {
            if invalidChars.contains(scalar) || CharacterSet.whitespacesAndNewlines.contains(scalar) || CharacterSet.controlCharacters.contains(scalar) {
                if !previousWasDash && !sanitized.isEmpty {
                    sanitized.append("-")
                    previousWasDash = true
                }
            } else {
                sanitized.unicodeScalars.append(scalar)
                previousWasDash = false
            }
        }

        sanitized = sanitized.trimmingCharacters(in: CharacterSet(charactersIn: "-. "))
        if sanitized.count > 80 {
            sanitized = String(sanitized.prefix(80)).trimmingCharacters(in: CharacterSet(charactersIn: "-. "))
        }
        if sanitized.isEmpty {
            sanitized = "nook-note"
        }
        if redacted {
            sanitized += "-redacted"
        }
        return "\(sanitized).\(format.fileExtension)"
    }

    // MARK: - Markdown

    private static func renderMarkdown(_ note: NoteItem, redactSecrets: Bool) -> String {
        var lines: [String] = []
        let cleanTitle = note.title.trimmingCharacters(in: .whitespacesAndNewlines)
        let displayTitle = cleanTitle.isEmpty ? "Untitled Note" : cleanTitle

        lines.append("# \(displayTitle)")
        lines.append("")
        lines.append("- **Category:** \(note.category.displayName)")
        if let folder = note.normalizedFolder {
            lines.append("- **Folder:** \(folder)")
        }
        if note.isPinned {
            lines.append("- **Pinned:** Yes")
        }
        lines.append("- **Updated:** \(formatUTC(note.updatedAt))")

        let trimmedBody = note.body.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmedBody.isEmpty {
            lines.append("")
            lines.append(trimmedBody)
        }

        if !note.secrets.isEmpty {
            lines.append("")
            lines.append("## Secrets & Keys")

            var singleLineEntries: [(label: String, value: String, note: String)] = []
            var multiLineEntries: [(label: String, value: String, note: String)] = []

            for entry in note.secrets {
                let label = entry.label.trimmingCharacters(in: .whitespacesAndNewlines)
                let displayLabel = label.isEmpty ? "Secret" : label
                let resolvedValue = displayValue(for: entry, redactSecrets: redactSecrets)
                let expiryNote = entry.expiresAt.map { "Expires \(formatDateOnly($0))" } ?? ""

                if resolvedValue.contains("\n") || resolvedValue.contains("\r") {
                    multiLineEntries.append((displayLabel, resolvedValue, expiryNote))
                } else {
                    singleLineEntries.append((displayLabel, resolvedValue, expiryNote))
                }
            }

            if !singleLineEntries.isEmpty {
                let includeDetails = singleLineEntries.contains { !$0.note.isEmpty }
                lines.append("")
                if includeDetails {
                    lines.append("| Label | Value | Details |")
                    lines.append("| --- | --- | --- |")
                    for item in singleLineEntries {
                        lines.append("| \(escapeTableCell(item.label)) | \(markdownCodeSpan(item.value)) | \(escapeTableCell(item.note)) |")
                    }
                } else {
                    lines.append("| Label | Value |")
                    lines.append("| --- | --- |")
                    for item in singleLineEntries {
                        lines.append("| \(escapeTableCell(item.label)) | \(markdownCodeSpan(item.value)) |")
                    }
                }
            }

            for item in multiLineEntries {
                lines.append("")
                let suffix = item.note.isEmpty ? "" : " (\(item.note))"
                lines.append("### \(item.label)\(suffix)")
                lines.append("")
                let fence = item.value.contains("```") ? "~~~~" : "```"
                lines.append("\(fence)text")
                lines.append(item.value)
                lines.append(fence)
            }
        }

        return lines.joined(separator: "\n") + "\n"
    }

    // MARK: - Plain Text

    private static func renderPlainText(_ note: NoteItem, redactSecrets: Bool) -> String {
        var lines: [String] = []
        let cleanTitle = note.title.trimmingCharacters(in: .whitespacesAndNewlines)
        let displayTitle = cleanTitle.isEmpty ? "Untitled Note" : cleanTitle

        lines.append(displayTitle)
        lines.append(String(repeating: "=", count: max(displayTitle.count, 16)))
        lines.append("Category: \(note.category.displayName)")
        if let folder = note.normalizedFolder {
            lines.append("Folder:   \(folder)")
        }
        if note.isPinned {
            lines.append("Pinned:   Yes")
        }
        lines.append("Updated:  \(formatUTC(note.updatedAt))")

        let trimmedBody = note.body.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmedBody.isEmpty {
            lines.append("")
            lines.append(trimmedBody)
        }

        if !note.secrets.isEmpty {
            lines.append("")
            lines.append("--- Secrets & Keys ---")
            for entry in note.secrets {
                let label = entry.label.trimmingCharacters(in: .whitespacesAndNewlines)
                let displayLabel = label.isEmpty ? "Secret" : label
                let resolvedValue = displayValue(for: entry, redactSecrets: redactSecrets)
                let expiryTag = entry.expiresAt.map { " [Expires \(formatDateOnly($0))]" } ?? ""

                if resolvedValue.contains("\n") || resolvedValue.contains("\r") {
                    lines.append("\(displayLabel):\(expiryTag)")
                    for subline in resolvedValue.components(separatedBy: .newlines) {
                        lines.append("  \(subline)")
                    }
                } else {
                    lines.append("\(displayLabel): \(resolvedValue)\(expiryTag)")
                }
            }
        }

        return lines.joined(separator: "\n") + "\n"
    }

    // MARK: - Helpers

    private static func displayValue(for entry: SecretEntry, redactSecrets: Bool) -> String {
        if entry.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            return "(empty)"
        }
        if redactSecrets && entry.isMaskedByDefault {
            return "•••••••• (redacted)"
        }
        return entry.value
    }

    private static func escapeTableCell(_ text: String) -> String {
        text.replacingOccurrences(of: "|", with: "\\|")
    }

    private static func markdownCodeSpan(_ value: String) -> String {
        let escaped = escapeTableCell(value)
        if escaped.contains("`") {
            return "`` \(escaped) ``"
        }
        return "`\(escaped)`"
    }

    private static func formatUTC(_ date: Date) -> String {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.timeZone = TimeZone(secondsFromGMT: 0)
        formatter.dateFormat = "yyyy-MM-dd HH:mm 'UTC'"
        return formatter.string(from: date)
    }

    private static func formatDateOnly(_ date: Date) -> String {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.timeZone = TimeZone(secondsFromGMT: 0)
        formatter.dateFormat = "yyyy-MM-dd"
        return formatter.string(from: date)
    }

    // MARK: - Bulk Folder Export

    /// Bundles all active notes in a folder into a single Markdown, Plain Text, or `.env` export.
    public static func renderFolderBundle(
        notes: [NoteItem],
        folderName: String,
        format: FolderExportFormat,
        redactSecrets: Bool = false
    ) -> String {
        let active = notes
            .filter { !$0.isTrashed && ($0.normalizedFolder ?? "").caseInsensitiveCompare(folderName) == .orderedSame }
            .sorted { $0.updatedAt > $1.updatedAt }

        switch format {
        case .markdown:
            var parts: [String] = [
                "# Folder: \(folderName)",
                "",
                "- **Notes:** \(active.count)",
                "- **Exported:** \(formatUTC(Date()))",
                "",
                "---"
            ]
            for note in active {
                parts.append("")
                parts.append(render(note, format: .markdown, redactSecrets: redactSecrets).trimmingCharacters(in: .newlines))
                parts.append("")
                parts.append("---")
            }
            return parts.joined(separator: "\n") + "\n"

        case .plainText:
            var parts: [String] = [
                "FOLDER: \(folderName)",
                String(repeating: "#", count: max(folderName.count + 8, 24)),
                "Notes: \(active.count) | Exported: \(formatUTC(Date()))",
                ""
            ]
            for note in active {
                parts.append(render(note, format: .plainText, redactSecrets: redactSecrets).trimmingCharacters(in: .newlines))
                parts.append("")
                parts.append("----------------------------------------")
                parts.append("")
            }
            return parts.joined(separator: "\n")

        case .dotEnv:
            var blocks: [String] = ["# Nook Folder Export: \(folderName) (\(formatUTC(Date())))"]
            for note in active {
                let envLines = note.asDotEnvLines(includeEmpty: false)
                guard !envLines.isEmpty else { continue }
                blocks.append("\n# \(note.title)\n\(envLines)")
            }
            return blocks.joined(separator: "\n") + "\n"
        }
    }

    public static func suggestedFolderFilename(folderName: String, format: FolderExportFormat, redacted: Bool = false) -> String {
        let dummy = NoteItem(title: folderName)
        let base = suggestedFilename(for: dummy, format: .plainText, redacted: redacted)
        let stem = (base as NSString).deletingPathExtension
        return "\(stem).\(format.fileExtension)"
    }

    // MARK: - Printable Emergency Recovery Sheet (Offline HTML + SVG QR Codes)

    /// Generates an offline, zero-dependency, print-ready HTML Emergency Recovery Sheet with vault KDF info,
    /// Keyfile SHA-256 fingerprint, folder inventory, and scannable inline SVG QR codes for 2FA TOTP seeds.
    public static func renderEmergencyRecoverySheetHTML(
        document: VaultDocument,
        header: VaultEnvelopeHeader?,
        vaultPath: String,
        keyfileData: Data? = nil,
        includeTotpQRCodes: Bool = true,
        now: Date = Date()
    ) -> String {
        let activeNotes = document.notes.filter { !$0.isTrashed }
        let kdfLabel: String = {
            guard let header else { return "AES-256-GCM" }
            if header.protection == .keychain { return "AES-256-GCM (Device Keychain)" }
            if header.effectiveKDF == .argon2id {
                return "NOOKv\(header.version) Argon2id (\(header.memoryKiB ?? VaultCrypto.defaultArgon2MemoryKiB) KiB, t=\(header.timeCost ?? VaultCrypto.defaultArgon2TimeCost), p=\(header.parallelism ?? 1))"
            }
            return "NOOKv\(header.version) PBKDF2-SHA256 (\(header.iterations ?? VaultCrypto.defaultPBKDF2Iterations) iterations)"
        }()

        let keyfileFingerprint: String = {
            if let keyfileData, !keyfileData.isEmpty {
                let sha = SHA256.hash(data: keyfileData).map { String(format: "%02x", $0) }.joined()
                return "Required · SHA-256: \(sha)"
            }
            return (header?.isKeyfileRequired == true) ? "Required (load keyfile to display fingerprint)" : "Not enabled"
        }()

        // Collect all 2FA TOTP seeds for offline QR recovery cards
        var totpCardsHTML = ""
        if includeTotpQRCodes {
            for note in activeNotes {
                for entry in note.secrets {
                    guard let cfg = TOTPGenerator.configuration(for: entry) else { continue }
                    let rawTrim = entry.value.trimmingCharacters(in: .whitespacesAndNewlines)
                    let otpUri: String
                    if rawTrim.lowercased().hasPrefix("otpauth://") {
                        otpUri = rawTrim
                    } else {
                        let issuer = (note.title.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed)) ?? "Nook"
                        let label = (entry.label.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed)) ?? "2FA"
                        otpUri = "otpauth://totp/\(issuer):\(label)?secret=\(rawTrim.replacingOccurrences(of: " ", with: ""))&issuer=\(issuer)&digits=\(cfg.digits)&period=\(cfg.period)"
                    }
                    let svg = renderQrSvg(payload: otpUri, pixelSize: 120) ?? "<div class='qr-fallback'>QR unavailable</div>"
                    totpCardsHTML += """
                    <div class="qr-card">
                      <div class="qr-box">\(svg)</div>
                      <div class="qr-meta">
                        <div class="qr-title">\(escapeHTML(note.title))</div>
                        <div class="qr-label">\(escapeHTML(entry.label))\(note.normalizedFolder.map { " · " + escapeHTML($0) } ?? "")</div>
                        <div class="qr-uri">\(escapeHTML(otpUri))</div>
                      </div>
                    </div>
                    """
                }
            }
        }

        // Folder inventory rows
        let grouped = Dictionary(grouping: activeNotes) { $0.normalizedFolder ?? "(Unfiled)" }
        var folderRows = ""
        for folder in grouped.keys.sorted(by: { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }) {
            let items = grouped[folder] ?? []
            let secretCount = items.reduce(0) { $0 + $1.secrets.count }
            let attachCount = items.reduce(0) { $0 + $1.attachments.count }
            let titles = items.map(\.title).prefix(6).joined(separator: ", ")
            folderRows += "<tr><td><strong>\(escapeHTML(folder))</strong></td><td>\(items.count)</td><td>\(secretCount)</td><td>\(attachCount)</td><td>\(escapeHTML(titles))</td></tr>\n"
        }

        return """
        <!DOCTYPE html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <title>Nook Emergency Recovery Sheet</title>
        <style>
          body { font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif; color: #1f1b24; max-width: 860px; margin: 28px auto; padding: 0 20px; line-height: 1.45; }
          .header { border-bottom: 2px solid #d46a92; padding-bottom: 12px; margin-bottom: 18px; display: flex; justify-content: space-between; align-items: baseline; }
          .header h1 { margin: 0; font-size: 22px; color: #8c234d; }
          .stamp { font-size: 12px; color: #665e70; }
          .warning { background: #fff4f7; border: 1px solid #f0b8cb; border-left: 4px solid #c23b72; padding: 10px 14px; border-radius: 6px; font-size: 12.5px; margin-bottom: 18px; }
          .grid { display: grid; grid-template-columns: 1fr 1fr; gap: 12px; margin-bottom: 18px; }
          .box { border: 1px solid #dfd6e3; border-radius: 8px; padding: 11px 14px; background: #faf8fc; }
          .box h3 { margin: 0 0 6px 0; font-size: 12px; text-transform: uppercase; letter-spacing: 0.6px; color: #615a70; }
          .mono { font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace; font-size: 11.5px; word-break: break-all; }
          .write-line { border-bottom: 1px dashed #9e92aa; height: 26px; margin-top: 6px; }
          table { width: 100%; border-collapse: collapse; font-size: 12.5px; margin-bottom: 20px; }
          th, td { border: 1px solid #e2dae8; padding: 7px 9px; text-align: left; }
          th { background: #f6eff8; font-weight: 600; }
          .qr-grid { display: grid; grid-template-columns: 1fr 1fr; gap: 12px; }
          .qr-card { display: flex; gap: 10px; border: 1px solid #dfd6e3; border-radius: 8px; padding: 10px; break-inside: avoid; align-items: center; }
          .qr-box svg { display: block; border: 1px solid #eee; }
          .qr-title { font-weight: 600; font-size: 13px; }
          .qr-label { font-size: 11.5px; color: #615a70; margin-bottom: 4px; }
          .qr-uri { font-family: ui-monospace, Menlo, Consolas, monospace; font-size: 9.5px; color: #555; word-break: break-all; }
          @media print { body { margin: 0; } .no-print { display: none; } }
        </style>
        </head>
        <body>
          <div class="header">
            <h1>Nook Vault — Emergency Recovery Sheet</h1>
            <span class="stamp">Generated \(escapeHTML(formatUTC(now))) · Nook v\(AppSettings.appVersion)</span>
          </div>
          <div class="warning">
            <strong>Store Offline Only:</strong> Print this sheet and place it in a physical safe or fireproof folder. Delete the temporary HTML file after printing if it contains 2FA QR recovery seeds.
          </div>
          <div class="grid">
            <div class="box">
              <h3>Vault Location &amp; Encryption</h3>
              <div><strong>Path:</strong> <span class="mono">\(escapeHTML(vaultPath))</span></div>
              <div><strong>Cipher / KDF:</strong> <span class="mono">\(escapeHTML(kdfLabel))</span></div>
              <div><strong>2FA Keyfile:</strong> <span class="mono">\(escapeHTML(keyfileFingerprint))</span></div>
            </div>
            <div class="box">
              <h3>Master Password Hint (Handwritten)</h3>
              <div style="font-size:11.5px;color:#615a70;">Write your password hint or split recovery phrase by hand after printing:</div>
              <div class="write-line"></div>
              <div class="write-line"></div>
            </div>
          </div>

          <h2>Vault Inventory (\(activeNotes.count) active notes)</h2>
          <table>
            <thead><tr><th>Folder</th><th>Notes</th><th>Secrets</th><th>Files</th><th>Cards</th></tr></thead>
            <tbody>\(folderRows)</tbody>
          </table>

          \(totpCardsHTML.isEmpty ? "" : "<h2>2FA Authenticator Backup QR Codes</h2><div class=\"qr-grid\">\(totpCardsHTML)</div>")
        </body>
        </html>
        """
    }

    /// Generates an inline vector SVG QR code using macOS CoreImage's built-in `CIQRCodeGenerator`.
    public static func renderQrSvg(payload: String, pixelSize: Int = 120) -> String? {
        guard let filter = CIFilter(name: "CIQRCodeGenerator"),
              let payloadData = payload.data(using: .utf8) else { return nil }
        filter.setValue(payloadData, forKey: "inputMessage")
        filter.setValue("M", forKey: "inputCorrectionLevel")
        guard let output = filter.outputImage else { return nil }
        let extent = output.extent.integral
        let w = Int(extent.width)
        let h = Int(extent.height)
        guard w > 0 && h > 0 else { return nil }

        let context = CIContext()
        var rgba = [UInt8](repeating: 255, count: w * h * 4)
        context.render(
            output,
            toBitmap: &rgba,
            rowBytes: w * 4,
            bounds: extent,
            format: .RGBA8,
            colorSpace: CGColorSpaceCreateDeviceRGB()
        )

        let quiet = 2
        let totalW = w + quiet * 2
        let totalH = h + quiet * 2
        var path = ""
        for y in 0..<h {
            for x in 0..<w {
                let r = rgba[(y * w + x) * 4]
                if r < 128 {
                    path += "M\(x + quiet),\(y + quiet)h1v1h-1z"
                }
            }
        }
        return "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"\(pixelSize)\" height=\"\(pixelSize)\" viewBox=\"0 0 \(totalW) \(totalH)\" shape-rendering=\"crispEdges\"><rect width=\"\(totalW)\" height=\"\(totalH)\" fill=\"#ffffff\"/><path fill=\"#111111\" d=\"\(path)\"/></svg>"
    }

    private static func escapeHTML(_ text: String) -> String {
        text
            .replacingOccurrences(of: "&", with: "&amp;")
            .replacingOccurrences(of: "<", with: "&lt;")
            .replacingOccurrences(of: ">", with: "&gt;")
            .replacingOccurrences(of: "\"", with: "&quot;")
    }
}
