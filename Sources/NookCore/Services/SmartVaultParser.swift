import Foundation

/// Result of parsing a pasted credential dump or `.env` snippet into organized folder notes.
public struct SmartParsePreview: Equatable, Sendable {
    public let folderName: String
    public let notes: [NoteItem]
    public let totalSecretCount: Int
    public let populatedSecretCount: Int
    public let populatedNoteCount: Int
    public let emptyTemplateNoteCount: Int

    public init(
        folderName: String,
        notes: [NoteItem],
        totalSecretCount: Int,
        populatedSecretCount: Int,
        populatedNoteCount: Int,
        emptyTemplateNoteCount: Int
    ) {
        self.folderName = folderName
        self.notes = notes
        self.totalSecretCount = totalSecretCount
        self.populatedSecretCount = populatedSecretCount
        self.populatedNoteCount = populatedNoteCount
        self.emptyTemplateNoteCount = emptyTemplateNoteCount
    }
}

/// Parses `.env`, `KEY=VALUE`, `Key: Value`, and JSON credential dumps into grouped pastel notes inside a folder.
public enum SmartVaultParser {
    private struct ParsedEntry {
        let key: String
        let value: String
        let prefix: String
    }

    private struct Stanza {
        var section: String?
        var leadingComments: [String] = []
        var entries: [ParsedEntry] = []
        var inlineComments: [String] = []
        var commentedKeys: [(prefix: String, line: String)] = []
    }

    private struct ServiceBucket {
        let displayTitle: String
        let section: String?
        var notesText: [String]
        var entries: [ParsedEntry]

        var hasPopulatedEntry: Bool {
            entries.contains { !$0.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
        }
    }

    /// Heuristic determining whether pasted text looks like a structured credential/config dump.
    public static func looksLikeAutoSortable(_ text: String, minAssignmentCount: Int = 3) -> Bool {
        let lines = text.split(omittingEmptySubsequences: false, whereSeparator: \.isNewline).map(String.init)
        guard lines.count >= min(2, minAssignmentCount) else { return false }

        if let jsonResult = tryParseJSONObjects(text), jsonResult.count >= minAssignmentCount {
            return true
        }

        var assignmentCount = 0
        var commentedAssignmentCount = 0
        for rawLine in lines {
            let trimmed = rawLine.trimmingCharacters(in: .whitespaces)
            if trimmed.isEmpty { continue }
            if trimmed.hasPrefix("#") {
                let body = String(trimmed.dropFirst()).trimmingCharacters(in: .whitespaces)
                if parseKeyValueLine(body, allowColon: false) != nil {
                    commentedAssignmentCount += 1
                }
                continue
            }
            if parseKeyValueLine(trimmed, allowColon: true) != nil {
                assignmentCount += 1
            }
        }
        return assignmentCount >= minAssignmentCount ||
            (assignmentCount >= max(1, minAssignmentCount - 1) && commentedAssignmentCount >= 1)
    }

    /// Parses pasted credentials into categorized `NoteItem` cards assigned to `folderName`.
    public static func parse(
        _ rawText: String,
        folderName: String,
        includeEmptyGroups: Bool = true,
        now: Date = Date()
    ) -> SmartParsePreview {
        let cleanFolder = normalizedFolderName(folderName)

        if let jsonGroups = parseJSONIntoBuckets(rawText) {
            return finalizePreview(
                buckets: jsonGroups,
                overviewLines: [],
                folderName: cleanFolder,
                includeEmptyGroups: includeEmptyGroups,
                now: now
            )
        }

        let lines = rawText
            .replacingOccurrences(of: "\r\n", with: "\n")
            .components(separatedBy: "\n")

        var stanzas: [Stanza] = []
        var currentStanza = Stanza()
        var currentSection: String?
        var topHeaderComments: [String] = []
        var seenFirstEntry = false
        var trailingOrStandaloneComments: [String] = []

        func flushCurrentStanzaIfNeeded() {
            if !currentStanza.entries.isEmpty {
                currentStanza.section = currentSection
                stanzas.append(currentStanza)
            } else if !currentStanza.leadingComments.isEmpty || !currentStanza.commentedKeys.isEmpty {
                let collected = currentStanza.leadingComments + currentStanza.commentedKeys.map(\.line)
                if !seenFirstEntry {
                    topHeaderComments.append(contentsOf: collected)
                } else if let section = currentSection, let last = stanzas.indices.last, stanzas[last].section == section, currentStanza.commentedKeys.isEmpty {
                    // Attach trailing descriptive comment to the immediately preceding entry in the same section.
                    stanzas[last].inlineComments.append(contentsOf: collected)
                } else {
                    if let section = currentSection {
                        trailingOrStandaloneComments.append("[\(section)]")
                    }
                    trailingOrStandaloneComments.append(contentsOf: collected)
                }
            }
            currentStanza = Stanza(section: currentSection)
        }

        for rawLine in lines {
            let trimmed = rawLine.trimmingCharacters(in: .whitespaces)

            if trimmed.isEmpty {
                flushCurrentStanzaIfNeeded()
                continue
            }

            if let sectionTitle = extractSectionHeader(from: trimmed) {
                flushCurrentStanzaIfNeeded()
                currentSection = sectionTitle
                currentStanza.section = sectionTitle
                continue
            }

            if trimmed.hasPrefix("#") || trimmed.hasPrefix("//") {
                let commentContent = cleanCommentText(trimmed)
                guard !commentContent.isEmpty else { continue }

                if let commentedKV = parseKeyValueLine(commentContent, allowColon: false) {
                    let prefix = extractPrefix(from: commentedKV.key)
                    if !currentStanza.entries.isEmpty && currentStanza.entries.contains(where: { $0.prefix == prefix }) {
                        currentStanza.inlineComments.append("# \(commentContent)")
                    } else if let lastIdx = stanzas.indices.last,
                              stanzas[lastIdx].entries.contains(where: { $0.prefix == prefix }) {
                        stanzas[lastIdx].inlineComments.append("# \(commentContent)")
                    } else {
                        currentStanza.commentedKeys.append((prefix, "# \(commentContent)"))
                    }
                } else {
                    if !currentStanza.entries.isEmpty {
                        currentStanza.inlineComments.append(commentContent)
                    } else {
                        currentStanza.leadingComments.append(commentContent)
                    }
                }
                continue
            }

            if let kv = parseKeyValueLine(trimmed, allowColon: true) {
                seenFirstEntry = true
                let prefix = extractPrefix(from: kv.key)
                currentStanza.entries.append(ParsedEntry(key: kv.key, value: kv.value, prefix: prefix))
            } else {
                // Non-key prose line inside block
                if !currentStanza.entries.isEmpty {
                    currentStanza.inlineComments.append(trimmed)
                } else {
                    currentStanza.leadingComments.append(trimmed)
                }
            }
        }
        flushCurrentStanzaIfNeeded()

        let buckets = groupStanzasIntoBuckets(stanzas)
        var overviewLines: [String] = []
        if !topHeaderComments.isEmpty {
            overviewLines.append(contentsOf: topHeaderComments)
        }
        if !trailingOrStandaloneComments.isEmpty {
            if !overviewLines.isEmpty { overviewLines.append("") }
            overviewLines.append(contentsOf: trailingOrStandaloneComments)
        }

        return finalizePreview(
            buckets: buckets,
            overviewLines: overviewLines,
            folderName: cleanFolder,
            includeEmptyGroups: includeEmptyGroups,
            now: now
        )
    }

    // MARK: - Bucket Grouping

    private static func groupStanzasIntoBuckets(_ stanzas: [Stanza]) -> [ServiceBucket] {
        var orderedBuckets: [ServiceBucket] = []
        var prefixToIndex: [String: Int] = [:]

        for stanza in stanzas {
            let distinctPrefixes = orderedUnique(stanza.entries.map(\.prefix))
            let countsByPrefix = Dictionary(grouping: stanza.entries, by: \.prefix).mapValues(\.count)

            // Keep tight singleton pairs in one stanza together (e.g., IG_USER_ID + META_ACCESS_TOKEN).
            let shouldKeepStanzaUnified = distinctPrefixes.count > 1 &&
                distinctPrefixes.allSatisfy { (countsByPrefix[$0] ?? 0) == 1 }

            if shouldKeepStanzaUnified {
                let combinedTitle = distinctPrefixes.map(humanizePrefix).joined(separator: " & ")
                var notesText: [String] = []
                if let sec = stanza.section { notesText.append("Section: \(sec)") }
                notesText.append(contentsOf: stanza.leadingComments)
                notesText.append(contentsOf: stanza.inlineComments)
                notesText.append(contentsOf: stanza.commentedKeys.map(\.line))

                orderedBuckets.append(
                    ServiceBucket(
                        displayTitle: combinedTitle,
                        section: stanza.section,
                        notesText: notesText,
                        entries: stanza.entries
                    )
                )
                continue
            }

            for prefix in distinctPrefixes {
                let matchingEntries = stanza.entries.filter { $0.prefix == prefix }
                var notesText: [String] = []
                if let sec = stanza.section { notesText.append("Section: \(sec)") }
                if distinctPrefixes.count == 1 {
                    notesText.append(contentsOf: stanza.leadingComments)
                    notesText.append(contentsOf: stanza.inlineComments)
                }
                notesText.append(contentsOf: stanza.commentedKeys.filter { $0.prefix == prefix }.map(\.line))

                if let existingIdx = prefixToIndex[prefix] {
                    orderedBuckets[existingIdx].entries.append(contentsOf: matchingEntries)
                    for line in notesText where !orderedBuckets[existingIdx].notesText.contains(line) {
                        orderedBuckets[existingIdx].notesText.append(line)
                    }
                } else {
                    prefixToIndex[prefix] = orderedBuckets.count
                    orderedBuckets.append(
                        ServiceBucket(
                            displayTitle: humanizePrefix(prefix),
                            section: stanza.section,
                            notesText: notesText,
                            entries: matchingEntries
                        )
                    )
                }
            }
        }

        return orderedBuckets
    }

    private static func finalizePreview(
        buckets: [ServiceBucket],
        overviewLines: [String],
        folderName: String,
        includeEmptyGroups: Bool,
        now: Date
    ) -> SmartParsePreview {
        let populatedBuckets = buckets.filter(\.hasPopulatedEntry)
        let emptyBuckets = buckets.filter { !$0.hasPopulatedEntry }

        var resultNotes: [NoteItem] = []

        func makeNote(from bucket: ServiceBucket, offsetSeconds: TimeInterval) -> NoteItem {
            let timestamp = now.addingTimeInterval(-offsetSeconds)
            let secrets = bucket.entries.map { entry in
                SecretEntry(
                    label: entry.key,
                    value: entry.value,
                    isMaskedByDefault: shouldMask(key: entry.key, value: entry.value)
                )
            }
            return NoteItem(
                title: bucket.displayTitle,
                folder: folderName,
                category: inferCategory(from: bucket.entries),
                body: bucket.notesText.joined(separator: "\n"),
                secrets: secrets,
                isPinned: false,
                createdAt: timestamp,
                updatedAt: timestamp
            )
        }

        var offset: TimeInterval = 0
        for bucket in populatedBuckets {
            resultNotes.append(makeNote(from: bucket, offsetSeconds: offset))
            offset += 1
        }

        if !overviewLines.isEmpty {
            let timestamp = now.addingTimeInterval(-offset)
            offset += 1
            resultNotes.append(
                NoteItem(
                    title: "Overview & Behaviour",
                    folder: folderName,
                    category: .note,
                    body: overviewLines.joined(separator: "\n"),
                    secrets: [],
                    isPinned: false,
                    createdAt: timestamp,
                    updatedAt: timestamp
                )
            )
        }

        if includeEmptyGroups {
            for bucket in emptyBuckets {
                resultNotes.append(makeNote(from: bucket, offsetSeconds: offset))
                offset += 1
            }
        }

        let allSecrets = resultNotes.flatMap(\.secrets)
        let populatedCount = allSecrets.filter { !$0.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }.count

        return SmartParsePreview(
            folderName: folderName,
            notes: resultNotes,
            totalSecretCount: allSecrets.count,
            populatedSecretCount: populatedCount,
            populatedNoteCount: populatedBuckets.count,
            emptyTemplateNoteCount: emptyBuckets.count
        )
    }

    // MARK: - Line & Format Parsers

    private static func normalizedFolderName(_ folderName: String) -> String {
        let trimmed = folderName.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty ? "Imported" : trimmed
    }

    private static func extractSectionHeader(from trimmedLine: String) -> String? {
        guard trimmedLine.hasPrefix("#") else { return nil }
        let stripped = cleanCommentText(trimmedLine)
        // Match "# --- open tier ---" or "# === product apps ===" or "## open tier"
        let trimmedDashes = stripped.trimmingCharacters(in: CharacterSet(charactersIn: "-=* "))
        if stripped.contains("---") || stripped.contains("===") || trimmedLine.hasPrefix("##") {
            return trimmedDashes.isEmpty ? nil : trimmedDashes
        }
        return nil
    }

    private static func cleanCommentText(_ line: String) -> String {
        var s = line.trimmingCharacters(in: .whitespaces)
        while s.hasPrefix("#") || s.hasPrefix("/") {
            s.removeFirst()
        }
        return s.trimmingCharacters(in: .whitespaces)
    }

    private static func parseKeyValueLine(_ line: String, allowColon: Bool) -> (key: String, value: String)? {
        var working = line.trimmingCharacters(in: .whitespaces)
        if working.hasPrefix("export ") {
            working = String(working.dropFirst("export ".count)).trimmingCharacters(in: .whitespaces)
        }

        if let eqIndex = working.firstIndex(of: "=") {
            let rawKey = String(working[..<eqIndex]).trimmingCharacters(in: .whitespaces)
            if isValidKeyIdentifier(rawKey, allowSpaces: false) {
                let rawVal = String(working[working.index(after: eqIndex)...]).trimmingCharacters(in: .whitespaces)
                return (rawKey, stripQuotes(rawVal))
            }
        }

        if allowColon, let colonRange = working.range(of: ":") {
            let rawKey = String(working[..<colonRange.lowerBound]).trimmingCharacters(in: .whitespaces)
            let afterColon = String(working[colonRange.upperBound...]).trimmingCharacters(in: .whitespaces)
            // Guard against URLs like "https://..."
            if isValidKeyIdentifier(rawKey, allowSpaces: true), !afterColon.hasPrefix("//") {
                return (rawKey, stripQuotes(afterColon))
            }
        }

        return nil
    }

    private static func isValidKeyIdentifier(_ key: String, allowSpaces: Bool) -> Bool {
        guard !key.isEmpty, key.count <= 64 else { return false }
        let extra = allowSpaces ? "_.- " : "_.-"
        let allowed = CharacterSet.alphanumerics.union(CharacterSet(charactersIn: extra))
        return key.unicodeScalars.allSatisfy { allowed.contains($0) }
    }

    private static func stripQuotes(_ value: String) -> String {
        guard value.count >= 2 else { return value }
        if (value.hasPrefix("\"") && value.hasSuffix("\"")) || (value.hasPrefix("'") && value.hasSuffix("'")) {
            return String(value.dropFirst().dropLast())
        }
        return value
    }

    private static func tryParseJSONObjects(_ text: String) -> [String: Any]? {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.hasPrefix("{"), trimmed.hasSuffix("}"),
              let data = trimmed.data(using: .utf8),
              let dict = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            return nil
        }
        return dict
    }

    private static func parseJSONIntoBuckets(_ text: String) -> [ServiceBucket]? {
        guard let dict = tryParseJSONObjects(text), !dict.isEmpty else { return nil }
        var buckets: [ServiceBucket] = []
        var flatEntries: [ParsedEntry] = []

        for key in dict.keys.sorted() {
            if let nested = dict[key] as? [String: Any] {
                let entries = nested.keys.sorted().map { subKey in
                    let val = "\(nested[subKey] ?? "")"
                    return ParsedEntry(key: subKey, value: val, prefix: extractPrefix(from: key))
                }
                buckets.append(ServiceBucket(displayTitle: humanizePrefix(key), section: nil, notesText: [], entries: entries))
            } else {
                let val = "\(dict[key] ?? "")"
                flatEntries.append(ParsedEntry(key: key, value: val, prefix: extractPrefix(from: key)))
            }
        }

        if !flatEntries.isEmpty {
            let stanza = Stanza(section: nil, entries: flatEntries)
            buckets.append(contentsOf: groupStanzasIntoBuckets([stanza]))
        }
        return buckets
    }

    // MARK: - Classification & Naming

    private static func extractPrefix(from key: String) -> String {
        let upper = key.uppercased()
        if let firstUnderscore = upper.firstIndex(of: "_") {
            let head = String(upper[..<firstUnderscore])
            if !head.isEmpty { return head }
        }
        if let firstSpace = key.firstIndex(of: " ") {
            let head = String(key[..<firstSpace]).uppercased()
            if !head.isEmpty { return head }
        }
        return upper
    }

    private static let prefixAliases: [String: String] = [
        "BSKY": "Bluesky",
        "FB": "Facebook",
        "IG": "Instagram",
        "X": "X (Twitter)",
        "AWS": "AWS",
        "GCP": "GCP",
        "GH": "GitHub",
        "CF": "Cloudflare",
        "OPENAI": "OpenAI",
        "ANTHROPIC": "Anthropic",
        "LINKEDIN": "LinkedIn",
        "SOCIALOPS": "Social Ops",
        "DB": "Database",
        "SMTP": "Email / SMTP",
        "SSH": "SSH",
        "OAUTH": "OAuth",
        "API": "API"
    ]

    private static func humanizePrefix(_ prefix: String) -> String {
        let upper = prefix.uppercased()
        if let alias = prefixAliases[upper] {
            return alias
        }
        return prefix.prefix(1).uppercased() + prefix.dropFirst().lowercased()
    }

    private static func shouldMask(key: String, value: String) -> Bool {
        guard !value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            return false
        }
        let upper = key.uppercased()
        let explicitPublicSuffixes = ["_URL", "_URI", "_HOST", "_PORT", "_HANDLE", "_USERNAME", "_EMAIL", "_URN", "_ID", "_REGION", "_ENV", "_USER"]
        if explicitPublicSuffixes.contains(where: { upper.hasSuffix($0) }) ||
            ["URL", "URI", "HOST", "USERNAME", "EMAIL", "HANDLE", "ID"].contains(upper) {
            return false
        }

        let sensitiveTokens = ["TOKEN", "SECRET", "PASSWORD", "PASS", "KEY", "AUTH", "PIN", "PRIVATE", "CREDENTIAL", "WEBHOOK", "RECOVERY", "BACKUP"]
        return sensitiveTokens.contains(where: { upper.contains($0) })
    }

    private static func inferCategory(from entries: [ParsedEntry]) -> NoteCategory {
        let keys = entries.map { $0.key.uppercased() }
        if keys.contains(where: { $0.contains("PASSWORD") || $0.contains("PASS") || $0.contains("USERNAME") || $0.contains("HANDLE") }) {
            return .login
        }
        if keys.contains(where: { $0.contains("TOKEN") || $0.contains("SECRET") || $0.contains("KEY") || $0.contains("AUTH") }) {
            return .apiKey
        }
        if keys.contains(where: { $0.contains("HOST") || $0.contains("URL") || $0.contains("PORT") || $0.contains("URN") }) {
            return .server
        }
        return .note
    }

    private static func orderedUnique(_ items: [String]) -> [String] {
        var seen = Set<String>()
        return items.filter { seen.insert($0).inserted }
    }
}
