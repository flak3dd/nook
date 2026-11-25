import Carbon.HIToolbox
import Foundation
import Testing
@testable import NookCore

@Suite("HotKeyShortcut & Settings")
struct HotKeyShortcutTests {
    @Test("Default shortcut formats cleanly and converts modifiers to Carbon flags")
    func defaultShortcutFormatting() {
        let shortcut = HotKeyShortcut.defaultSummon
        #expect(shortcut.displayString == "⌥ Space")
        #expect(shortcut.isValidGlobalShortcut)
        #expect(shortcut.modifiers.carbonFlags == UInt32(optionKey))
    }

    @Test("Multi-modifier shortcut orders Control, Option, Shift, Command consistently")
    func modifierOrderingAndValidation() {
        let shortcut = HotKeyShortcut(
            keyCode: UInt32(kVK_ANSI_K),
            modifiers: [.command, .shift, .control]
        )
        #expect(shortcut.displayString == "⌃ ⇧ ⌘ K")
        #expect(shortcut.isValidGlobalShortcut)

        let bareLetter = HotKeyShortcut(keyCode: UInt32(kVK_ANSI_A), modifiers: [])
        #expect(!bareLetter.isValidGlobalShortcut)

        let shiftLetter = HotKeyShortcut(keyCode: UInt32(kVK_ANSI_A), modifiers: [.shift])
        #expect(!shiftLetter.isValidGlobalShortcut)

        let shiftFunctionKey = HotKeyShortcut(keyCode: UInt32(kVK_F5), modifiers: [.shift])
        #expect(shiftFunctionKey.isValidGlobalShortcut)
    }

    @Test("SettingsStore roundtrips custom theme and hotkey in UserDefaults")
    func settingsRoundtrip() {
        let suiteName = "com.nook.tests.\(UUID().uuidString)"
        let defaults = UserDefaults(suiteName: suiteName)!
        defer { defaults.removePersistentDomain(forName: suiteName) }

        let store = SettingsStore(defaultsKey: "test.settings")
        let custom = AppSettings(
            theme: .lavender,
            summonShortcut: HotKeyShortcut(keyCode: UInt32(kVK_ANSI_N), modifiers: [.control, .option]),
            autoLock: .oneMinute,
            clipboardClear: .fifteenSeconds,
            requireBiometricUnlock: true,
            hideOnOutsideClick: false,
            hideFromScreenShare: true
        )
        store.save(custom, to: defaults)
        let loaded = store.load(from: defaults)
        #expect(loaded == custom)
    }
}
