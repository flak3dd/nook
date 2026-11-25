import Foundation

/// Parsed visual block for Nook's lightweight Markdown preview and interactive checklists.
public enum MarkdownBlock: Identifiable, Equatable, Sendable {
    case heading(id: String, level: Int, text: String)
    case checklist(id: String, lineIndex: Int, isChecked: Bool, text: String)
    case bullet(id: String, text: String)
    case codeBlock(id: String, language: String?, code: String)
    case divider(id: String)
    case paragraph(id: String, text: String)

    public var id: String {
        switch self {
        case .heading(let id, _, _),
             .checklist(let id, _, _, _),
             .bullet(let id, _),
             .codeBlock(let id, _, _),
             .divider(let id),
             .paragraph(let id, _):
            return id
        }
    }
}

/// Zero-dependency Markdown parser & checklist toggle helper shared by macOS GUI and tests.
public enum MarkdownNoteRenderer {
    public static func parseBlocks(_ markdown: String) -> [MarkdownBlock] {
        let normalized = markdown.replacingOccurrences(of: "\r\n", with: "\n")
        let lines = normalized.components(separatedBy: "\n")
        var blocks: [MarkdownBlock] = []

        var i = 0
        while i < lines.count {
            let line = lines[i]
            let trimmed = line.trimmingCharacters(in: .whitespaces)

            if trimmed.isEmpty {
                i += 1
                continue
            }

            // Fenced code block ``` or ~~~
            if trimmed.hasPrefix("```") || trimmed.hasPrefix("~~~") {
                let fence = String(trimmed.prefix(3))
                let lang = String(trimmed.dropFirst(3)).trimmingCharacters(in: .whitespaces)
                let startIndex = i
                i += 1
                var codeLines: [String] = []
                while i < lines.count {
                    if lines[i].trimmingCharacters(in: .whitespaces).hasPrefix(fence) {
                        i += 1
                        break
                    }
                    codeLines.append(lines[i])
                    i += 1
                }
                blocks.append(.codeBlock(
                    id: "code-\(startIndex)",
                    language: lang.isEmpty ? nil : lang,
                    code: codeLines.joined(separator: "\n")
                ))
                continue
            }

            // Horizontal rule
            if trimmed == "---" || trimmed == "***" || trimmed == "___" {
                blocks.append(.divider(id: "hr-\(i)"))
                i += 1
                continue
            }

            // Headings (#, ##, ###)
            if trimmed.hasPrefix("#") {
                var level = 0
                for ch in trimmed where ch == "#" { level += 1 }
                if (1...3).contains(level),
                   trimmed.count > level,
                   trimmed[trimmed.index(trimmed.startIndex, offsetBy: level)] == " " {
                    let text = String(trimmed.dropFirst(level + 1)).trimmingCharacters(in: .whitespaces)
                    blocks.append(.heading(id: "h-\(i)", level: level, text: text))
                    i += 1
                    continue
                }
            }

            // Checklist item: - [ ] / - [x] / * [ ] / * [X]
            if let (checked, text) = parseChecklistLine(trimmed) {
                blocks.append(.checklist(id: "chk-\(i)", lineIndex: i, isChecked: checked, text: text))
                i += 1
                continue
            }

            // Bullet item: - foo / * foo
            if (trimmed.hasPrefix("- ") || trimmed.hasPrefix("* ") || trimmed.hasPrefix("• ")) && trimmed.count > 2 {
                let text = String(trimmed.dropFirst(2)).trimmingCharacters(in: .whitespaces)
                blocks.append(.bullet(id: "bul-\(i)", text: text))
                i += 1
                continue
            }

            // Paragraph (merge consecutive plain lines)
            let startIdx = i
            var paraLines: [String] = [line]
            i += 1
            while i < lines.count {
                let nextTrim = lines[i].trimmingCharacters(in: .whitespaces)
                if nextTrim.isEmpty ||
                    nextTrim.hasPrefix("#") ||
                    nextTrim.hasPrefix("```") ||
                    nextTrim.hasPrefix("~~~") ||
                    nextTrim.hasPrefix("- ") ||
                    nextTrim.hasPrefix("* ") ||
                    nextTrim == "---" || nextTrim == "***" {
                    break
                }
                paraLines.append(lines[i])
                i += 1
            }
            blocks.append(.paragraph(id: "p-\(startIdx)", text: paraLines.joined(separator: "\n")))
        }

        return blocks
    }

    /// Toggles the `- [ ]` ↔ `- [x]` checkbox at `lineIndex` in the raw Markdown string.
    public static func toggleChecklistItem(in markdown: String, lineIndex: Int) -> String {
        let useCRLF = markdown.contains("\r\n")
        let normalized = markdown.replacingOccurrences(of: "\r\n", with: "\n")
        var lines = normalized.components(separatedBy: "\n")
        guard lines.indices.contains(lineIndex) else { return markdown }

        let line = lines[lineIndex]
        if let range = line.range(of: "[ ]") {
            lines[lineIndex] = line.replacingCharacters(in: range, with: "[x]")
        } else if let range = line.range(of: "[x]") {
            lines[lineIndex] = line.replacingCharacters(in: range, with: "[ ]")
        } else if let range = line.range(of: "[X]") {
            lines[lineIndex] = line.replacingCharacters(in: range, with: "[ ]")
        }

        let joined = lines.joined(separator: "\n")
        return useCRLF ? joined.replacingOccurrences(of: "\n", with: "\r\n") : joined
    }

    /// Extracts HTTP/HTTPS URLs from a text span for clickable preview links.
    public static func extractLinks(in text: String) -> [URL] {
        guard let detector = try? NSDataDetector(types: NSTextCheckingResult.CheckingType.link.rawValue) else {
            return []
        }
        let range = NSRange(text.startIndex..<text.endIndex, in: text)
        return detector.matches(in: text, options: [], range: range).compactMap(\.url)
    }

    private static func parseChecklistLine(_ trimmed: String) -> (Bool, String)? {
        let prefixes: [(String, Bool)] = [
            ("- [ ] ", false), ("* [ ] ", false),
            ("- [x] ", true), ("- [X] ", true),
            ("* [x] ", true), ("* [X] ", true),
            ("- [ ]", false), ("- [x]", true), ("- [X]", true)
        ]
        for (prefix, checked) in prefixes {
            if trimmed.hasPrefix(prefix) {
                let rest = String(trimmed.dropFirst(prefix.count)).trimmingCharacters(in: .whitespaces)
                return (checked, rest)
            }
        }
        return nil
    }
}
