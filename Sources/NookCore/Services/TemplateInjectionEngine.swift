import Foundation

/// A parsed `{{ nook://... }}` placeholder inside a configuration or template file.
public struct SecretTemplateReference: Equatable, Hashable, Sendable {
    public let rawPlaceholder: String
    public let rawURI: String
    public let segments: [String]

    public init(rawPlaceholder: String, rawURI: String, segments: [String]) {
        self.rawPlaceholder = rawPlaceholder
        self.rawURI = rawURI
        self.segments = segments
    }
}

/// Non-secret metadata for a single resolved template reference.
public struct ResolvedTemplateReference: Equatable, Sendable {
    public let reference: SecretTemplateReference
    public let matchedNoteTitle: String
    public let matchedFolder: String?
    public let matchedFieldLabel: String
    public let isTOTP: Bool

    public init(
        reference: SecretTemplateReference,
        matchedNoteTitle: String,
        matchedFolder: String?,
        matchedFieldLabel: String,
        isTOTP: Bool
    ) {
        self.reference = reference
        self.matchedNoteTitle = matchedNoteTitle
        self.matchedFolder = matchedFolder
        self.matchedFieldLabel = matchedFieldLabel
        self.isTOTP = isTOTP
    }
}

/// Outcome of rendering or dry-running a `{{ nook://... }}` template.
public struct TemplateRenderResult: Equatable, Sendable {
    /// Rendered output text (`nil` when executed with `dryRun: true` so secret values are never materialized).
    public let renderedText: String?
    public let resolvedReferences: [ResolvedTemplateReference]
    public let missingReferences: [SecretTemplateReference]
    /// Distinct non-empty substituted secret values (kept in-memory only for response scrubbing; empty in dry-run).
    public let substitutedValues: [String]

    public var isComplete: Bool {
        missingReferences.isEmpty
    }
}

public enum TemplateInjectionError: LocalizedError, Equatable, Sendable {
    case missingReferences([String])
    case folderNotAllowed(String)

    public var errorDescription: String? {
        switch self {
        case .missingReferences(let refs):
            return "Unresolved Nook template reference(s): \(refs.joined(separator: ", "))"
        case .folderNotAllowed(let folder):
            return "Access to folder '\(folder)' is blocked by the active integration folder scope."
        }
    }
}

/// Zero-disk template resolver supporting `{{ nook://folder/note/FIELD }}`, `{{ nook://folder/FIELD }}`, and `{{ nook://note/FIELD }}`.
public enum TemplateInjectionEngine {
    private static let placeholderPattern = #"\{\{\s*nook://([^}\r\n]+?)\s*\}\}"#

    /// Extracts all `{{ nook://... }}` references from a template without touching any secret values.
    public static func extractReferences(from template: String) -> [SecretTemplateReference] {
        guard let regex = try? NSRegularExpression(pattern: placeholderPattern, options: []) else {
            return []
        }
        let ns = template as NSString
        let matches = regex.matches(in: template, range: NSRange(location: 0, length: ns.length))
        return matches.compactMap { match -> SecretTemplateReference? in
            guard match.numberOfRanges >= 2 else { return nil }
            let full = ns.substring(with: match.range(at: 0))
            let uri = ns.substring(with: match.range(at: 1)).trimmingCharacters(in: .whitespacesAndNewlines)
            let segments = uri
                .split(separator: "/", omittingEmptySubsequences: true)
                .map { String($0).trimmingCharacters(in: .whitespacesAndNewlines) }
                .filter { !$0.isEmpty }
            guard segments.count >= 2 else { return nil }
            return SecretTemplateReference(rawPlaceholder: full, rawURI: uri, segments: segments)
        }
    }

    /// Resolves template references against active vault notes.
    /// Fails closed on unresolved references unless `allowMissing == true` or `dryRun == true`.
    public static func render(
        template: String,
        document: VaultDocument,
        allowedFolders: Set<String>? = nil,
        allowMissing: Bool = false,
        dryRun: Bool = false,
        now: Date = Date()
    ) throws -> TemplateRenderResult {
        let normalizedScope = allowedFolders.map { Set($0.map { $0.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() }) }
        let activeNotes = document.notes
            .filter { !$0.isTrashed }
            .sorted { $0.updatedAt > $1.updatedAt }

        let refs = extractReferences(from: template)
        var resolvedMeta: [ResolvedTemplateReference] = []
        var missing: [SecretTemplateReference] = []
        var resolvedValuesByPlaceholder: [String: String] = [:]
        var substitutedValues: [String] = []
        var seenSubstituted = Set<String>()

        for ref in refs {
            if let match = resolveSingle(ref, in: activeNotes, allowedFolders: normalizedScope, now: now) {
                resolvedMeta.append(match.meta)
                if !dryRun {
                    resolvedValuesByPlaceholder[ref.rawPlaceholder] = match.value
                    if !match.value.isEmpty && seenSubstituted.insert(match.value).inserted {
                        substitutedValues.append(match.value)
                    }
                }
            } else {
                // Check if reference existed outside allowed folder scope so we fail with an explicit scope error
                if let normalizedScope,
                   let outOfScopeMatch = resolveSingle(ref, in: activeNotes, allowedFolders: nil, now: now) {
                    let folderLabel = outOfScopeMatch.meta.matchedFolder ?? "(unfiled)"
                    if !normalizedScope.contains(folderLabel.lowercased()) {
                        throw TemplateInjectionError.folderNotAllowed(folderLabel)
                    }
                }
                missing.append(ref)
            }
        }

        if !dryRun && !allowMissing && !missing.isEmpty {
            throw TemplateInjectionError.missingReferences(missing.map { "nook://\($0.rawURI)" })
        }

        if dryRun {
            return TemplateRenderResult(
                renderedText: nil,
                resolvedReferences: resolvedMeta,
                missingReferences: missing,
                substitutedValues: []
            )
        }

        var output = template
        for (placeholder, value) in resolvedValuesByPlaceholder {
            output = output.replacingOccurrences(of: placeholder, with: value)
        }

        return TemplateRenderResult(
            renderedText: output,
            resolvedReferences: resolvedMeta,
            missingReferences: missing,
            substitutedValues: substitutedValues
        )
    }

    /// Resolves hostnames pinned on notes referenced by a template (from non-secret URL/Host fields or Quick Launch links).
    public static func pinnedHosts(for references: [SecretTemplateReference], in document: VaultDocument) -> Set<String> {
        let activeNotes = document.notes.filter { !$0.isTrashed }
        var hosts = Set<String>()
        for ref in references {
            guard let match = resolveSingle(ref, in: activeNotes, allowedFolders: nil, now: Date()),
                  let note = activeNotes.first(where: {
                      $0.title == match.meta.matchedNoteTitle && $0.normalizedFolder == match.meta.matchedFolder
                  }) else { continue }
            for entry in note.secrets {
                let lowerLabel = entry.label.lowercased()
                if lowerLabel.contains("url") || lowerLabel.contains("host") || lowerLabel.contains("endpoint") || lowerLabel.contains("domain") || lowerLabel.contains("base") {
                    if let host = extractHostname(from: entry.value) {
                        hosts.insert(host)
                    }
                }
            }
        }
        return hosts
    }

    private static func extractHostname(from raw: String) -> String? {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        let candidate = trimmed.contains("://") ? trimmed : "https://\(trimmed)"
        guard let host = URL(string: candidate)?.host?.lowercased(), !host.isEmpty else { return nil }
        return host
    }

    private static func resolveSingle(
        _ ref: SecretTemplateReference,
        in activeNotes: [NoteItem],
        allowedFolders: Set<String>?,
        now: Date
    ) -> (meta: ResolvedTemplateReference, value: String)? {
        let scopedNotes = activeNotes.filter { note in
            guard let allowedFolders else { return true }
            guard let folder = note.normalizedFolder?.lowercased() else { return false }
            return allowedFolders.contains(folder)
        }

        // 3+ segments: folder / noteTitle / fieldLabel
        if ref.segments.count >= 3 {
            let folderName = ref.segments[0]
            let noteName = ref.segments[1]
            let fieldName = ref.segments.dropFirst(2).joined(separator: "/")
            let matchingNotes = scopedNotes.filter {
                ($0.normalizedFolder ?? "").caseInsensitiveCompare(folderName) == .orderedSame &&
                $0.title.trimmingCharacters(in: .whitespacesAndNewlines).caseInsensitiveCompare(noteName) == .orderedSame
            }
            for note in matchingNotes {
                if let hit = matchSecret(fieldName, in: note, ref: ref, now: now) {
                    return hit
                }
            }
            return nil
        }

        // 2 segments: try folder/field first, then noteTitle/field
        let scope = ref.segments[0]
        let fieldName = ref.segments[1]

        let folderNotes = scopedNotes.filter {
            ($0.normalizedFolder ?? "").caseInsensitiveCompare(scope) == .orderedSame
        }
        for note in folderNotes {
            if let hit = matchSecret(fieldName, in: note, ref: ref, now: now) {
                return hit
            }
        }

        let titleNotes = scopedNotes.filter {
            $0.title.trimmingCharacters(in: .whitespacesAndNewlines).caseInsensitiveCompare(scope) == .orderedSame
        }
        for note in titleNotes {
            if let hit = matchSecret(fieldName, in: note, ref: ref, now: now) {
                return hit
            }
        }

        return nil
    }

    private static func matchSecret(
        _ fieldName: String,
        in note: NoteItem,
        ref: SecretTemplateReference,
        now: Date
    ) -> (meta: ResolvedTemplateReference, value: String)? {
        let normalizedTarget = normalizeKey(fieldName)
        for entry in note.secrets {
            let trimmedVal = entry.value.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !trimmedVal.isEmpty else { continue }
            let exactMatch = entry.label.trimmingCharacters(in: .whitespacesAndNewlines)
                .caseInsensitiveCompare(fieldName) == .orderedSame
            let envMatch = normalizeKey(entry.label) == normalizedTarget
            if exactMatch || envMatch {
                if let snap = TOTPGenerator.snapshot(for: entry, at: now) {
                    let meta = ResolvedTemplateReference(
                        reference: ref,
                        matchedNoteTitle: note.title,
                        matchedFolder: note.normalizedFolder,
                        matchedFieldLabel: entry.label,
                        isTOTP: true
                    )
                    return (meta, snap.code)
                }
                let meta = ResolvedTemplateReference(
                    reference: ref,
                    matchedNoteTitle: note.title,
                    matchedFolder: note.normalizedFolder,
                    matchedFieldLabel: entry.label,
                    isTOTP: false
                )
                return (meta, entry.value)
            }
        }
        return nil
    }

    private static func normalizeKey(_ raw: String) -> String {
        raw.trimmingCharacters(in: .whitespacesAndNewlines)
            .uppercased()
            .replacingOccurrences(of: " ", with: "_")
            .replacingOccurrences(of: "-", with: "_")
    }
}
