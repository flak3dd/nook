import AppKit
import ApplicationServices
import Carbon.HIToolbox
import Foundation
import NookCore

/// Zero-clipboard macOS Auto-Type engine using `CGEvent` Unicode input, plus 1-click Terminal / SSH launcher.
enum MacAutoTypeService {
    /// Checks macOS Accessibility trust (prompting the standard System Settings dialog if `prompt == true`).
    @MainActor
    static func ensureAccessibilityTrust(prompt: Bool = true) -> Bool {
        let key = "AXTrustedCheckOptionPrompt" as CFString
        let options = [key: prompt as CFBoolean] as CFDictionary
        return AXIsProcessTrustedWithOptions(options)
    }

    /// Executes an ordered list of Auto-Type steps directly into the frontmost app without touching the clipboard.
    static func execute(steps: [AutoTypeActionKind], initialDelayMs: UInt64 = 180) {
        Task.detached(priority: .userInitiated) {
            try? await Task.sleep(for: .milliseconds(initialDelayMs))
            guard let source = CGEventSource(stateID: .hidSystemState) else { return }

            for step in steps {
                switch step {
                case .text(let str):
                    for scalar in str.unicodeScalars {
                        var utf16 = Array(String(scalar).utf16)
                        if let down = CGEvent(keyboardEventSource: source, virtualKey: 0, keyDown: true),
                           let up = CGEvent(keyboardEventSource: source, virtualKey: 0, keyDown: false) {
                            down.keyboardSetUnicodeString(stringLength: utf16.count, unicodeString: &utf16)
                            up.keyboardSetUnicodeString(stringLength: utf16.count, unicodeString: &utf16)
                            down.post(tap: .cghidEventTap)
                            up.post(tap: .cghidEventTap)
                        }
                        try? await Task.sleep(for: .milliseconds(8))
                    }
                case .tab:
                    postVirtualKey(CGKeyCode(kVK_Tab), source: source)
                    try? await Task.sleep(for: .milliseconds(35))
                case .enter:
                    postVirtualKey(CGKeyCode(kVK_Return), source: source)
                    try? await Task.sleep(for: .milliseconds(35))
                case .delayMs(let ms):
                    try? await Task.sleep(for: .milliseconds(ms))
                }
            }
        }
    }

    private static func postVirtualKey(_ keyCode: CGKeyCode, source: CGEventSource) {
        if let down = CGEvent(keyboardEventSource: source, virtualKey: keyCode, keyDown: true),
           let up = CGEvent(keyboardEventSource: source, virtualKey: keyCode, keyDown: false) {
            down.post(tap: .cghidEventTap)
            up.post(tap: .cghidEventTap)
        }
    }

    // MARK: - 1-Click Terminal / SSH Launcher

    /// Launches a shell command in macOS Terminal.app (e.g., `ssh user@host` or `nook-cli env folder -- $SHELL`).
    @discardableResult
    static func launchInTerminal(command: String) -> Bool {
        let escaped = command
            .replacingOccurrences(of: "\\", with: "\\\\")
            .replacingOccurrences(of: "\"", with: "\\\"")
        let script = """
        tell application "Terminal"
            activate
            do script "\(escaped)"
        end tell
        """
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
        proc.arguments = ["-e", script]
        do {
            try proc.run()
            return true
        } catch {
            return false
        }
    }

    /// Extracts an SSH target (`user@host` or `host`) from a note's secrets if present.
    static func inferSshCommand(for note: NoteItem) -> String? {
        let hostEntry = note.secrets.first { s in
            let l = s.label.lowercased()
            return !s.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty &&
                (l.contains("ssh") || l.contains("host") || l.contains("server") || l == "ip" || l.contains("address"))
        }
        guard let rawHost = hostEntry?.value.trimmingCharacters(in: .whitespacesAndNewlines), !rawHost.isEmpty else {
            return nil
        }
        if rawHost.lowercased().hasPrefix("ssh ") {
            return rawHost
        }
        let cleaned = rawHost
            .replacingOccurrences(of: "ssh://", with: "")
            .replacingOccurrences(of: "https://", with: "")
            .replacingOccurrences(of: "http://", with: "")
        if cleaned.contains("@") {
            return "ssh \(shellQuote(cleaned))"
        }
        if let user = AutoTypeSequenceParser.findUsernameSecret(in: note)?.value.trimmingCharacters(in: .whitespacesAndNewlines),
           !user.isEmpty, !user.contains(" ") {
            return "ssh \(shellQuote("\(user)@\(cleaned)"))"
        }
        return "ssh \(shellQuote(cleaned))"
    }

    static func shellQuote(_ value: String) -> String {
        "'\(value.replacingOccurrences(of: "'", with: "'\\''"))'"
    }
}
