import Foundation

/// Ordered keystroke action executed by zero-clipboard Auto-Type engines (macOS `CGEvent` / Windows `SendInput`).
public enum AutoTypeActionKind: Equatable, Sendable {
    case text(String)
    case tab
    case enter
    case delayMs(Int)
}

/// Parses Auto-Type sequences (`{USERNAME}`, `{PASSWORD}`, `{TOTP}`, `{SECRET:label}`, `{TAB}`, `{ENTER}`, `{DELAY ms}`)
/// into ordered keystroke actions for zero-clipboard credential entry.
public enum AutoTypeSequenceParser {
    public static let defaultLoginTemplate = "{USERNAME}{TAB}{PASSWORD}"

    public static let presetTemplates: [(label: String, sequence: String)] = [
        ("Username → Tab → Password", "{USERNAME}{TAB}{PASSWORD}"),
        ("Username → Tab → Password → Enter", "{USERNAME}{TAB}{PASSWORD}{ENTER}"),
        ("Username → Tab → Password → Tab → 2FA → Enter", "{USERNAME}{TAB}{PASSWORD}{TAB}{TOTP}{ENTER}"),
        ("Username → Enter → Delay → Password → Enter", "{USERNAME}{ENTER}{DELAY 800}{PASSWORD}{ENTER}"),
        ("Password → Enter", "{PASSWORD}{ENTER}")
    ]

    public static func buildLoginSteps(
        for note: NoteItem,
        template: String? = nil,
        now: Date = Date()
    ) -> [AutoTypeActionKind]? {
        let explicit = template?.trimmingCharacters(in: .whitespacesAndNewlines)
        let customOnNote = note.autoTypeSequence?.trimmingCharacters(in: .whitespacesAndNewlines)

        let userEntry = findUsernameSecret(in: note)
        let passEntry = findPasswordSecret(in: note)
        let totpCode = note.secrets.compactMap { TOTPGenerator.snapshot(for: $0, at: now)?.code }.first ?? ""

        let effectiveTemplate: String
        if let explicit, !explicit.isEmpty {
            effectiveTemplate = explicit
        } else if let customOnNote, !customOnNote.isEmpty {
            effectiveTemplate = customOnNote
        } else {
            guard userEntry != nil || passEntry != nil else { return nil }
            if userEntry == nil {
                effectiveTemplate = "{PASSWORD}"
            } else if passEntry == nil {
                effectiveTemplate = "{USERNAME}"
            } else {
                effectiveTemplate = defaultLoginTemplate
            }
        }

        let steps = parseTemplate(
            effectiveTemplate,
            note: note,
            username: userEntry?.value ?? "",
            password: passEntry?.value ?? "",
            totp: totpCode
        )
        return steps.isEmpty ? nil : steps
    }

    public static func findUsernameSecret(in note: NoteItem) -> SecretEntry? {
        note.secrets.first { entry in
            !entry.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty &&
            TOTPGenerator.configuration(for: entry) == nil &&
            matchesAny(entry.label, ["USERNAME", "USER", "EMAIL", "LOGIN", "HANDLE", "ACCOUNT"])
        }
    }

    public static func findPasswordSecret(in note: NoteItem) -> SecretEntry? {
        note.secrets.first { entry in
            !entry.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty &&
            TOTPGenerator.configuration(for: entry) == nil &&
            matchesAny(entry.label, ["PASSWORD", "PASSWD", "PASS", "PIN"])
        } ?? note.secrets.first { entry in
            !entry.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty &&
            entry.isMaskedByDefault &&
            TOTPGenerator.configuration(for: entry) == nil
        }
    }

    private static func parseTemplate(
        _ template: String,
        note: NoteItem,
        username: String,
        password: String,
        totp: String
    ) -> [AutoTypeActionKind] {
        var steps: [AutoTypeActionKind] = []
        var buffer = ""

        func flushBuffer() {
            if !buffer.isEmpty {
                steps.append(.text(buffer))
                buffer = ""
            }
        }

        let chars = Array(template)
        var i = 0
        while i < chars.count {
            if chars[i] == "{", let closeIdx = chars[(i + 1)...].firstIndex(of: "}") {
                let rawToken = String(chars[(i + 1)..<closeIdx]).trimmingCharacters(in: .whitespaces)
                let upper = rawToken.uppercased()
                if upper == "USERNAME" {
                    buffer += username
                    i = closeIdx + 1
                    continue
                } else if upper == "PASSWORD" {
                    buffer += password
                    i = closeIdx + 1
                    continue
                } else if upper == "TOTP" {
                    buffer += totp
                    i = closeIdx + 1
                    continue
                } else if upper.hasPrefix("SECRET:") {
                    let wanted = String(rawToken.dropFirst("SECRET:".count)).trimmingCharacters(in: .whitespaces)
                    if let match = note.secrets.first(where: {
                        $0.label.trimmingCharacters(in: .whitespaces).caseInsensitiveCompare(wanted) == .orderedSame
                    }) {
                        buffer += match.value
                    }
                    i = closeIdx + 1
                    continue
                } else if upper == "TAB" {
                    flushBuffer()
                    steps.append(.tab)
                    i = closeIdx + 1
                    continue
                } else if upper == "ENTER" || upper == "RETURN" {
                    flushBuffer()
                    steps.append(.enter)
                    i = closeIdx + 1
                    continue
                } else if upper.hasPrefix("DELAY "),
                          let ms = Int(upper.dropFirst("DELAY ".count).trimmingCharacters(in: .whitespaces)),
                          (1...10_000).contains(ms) {
                    flushBuffer()
                    steps.append(.delayMs(ms))
                    i = closeIdx + 1
                    continue
                }
            }
            buffer.append(chars[i])
            i += 1
        }
        flushBuffer()
        return steps
    }

    private static func matchesAny(_ label: String, _ needles: [String]) -> Bool {
        let upper = label.uppercased()
        return needles.contains { upper.contains($0) }
    }
}
