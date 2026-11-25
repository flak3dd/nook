import AppKit
import Carbon.HIToolbox
import NookCore
import SwiftUI

/// Interactive click-to-record pill for configuring Nook's global summon hotkey.
struct HotKeyRecorderView: View {
    @Bindable var viewModel: VaultViewModel
    @State private var eventMonitor: Any?
    @State private var localValidationHint: String?

    private var palette: PastelPalette {
        viewModel.palette
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 10) {
                VStack(alignment: .leading, spacing: 2) {
                    Text("Global Summon Shortcut")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                    Text("Click the pill and press any modifier + key combo.")
                        .font(.system(size: 11.5))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                }

                Spacer()

                Button {
                    if viewModel.isRecordingHotKey {
                        stopRecording()
                    } else {
                        startRecording()
                    }
                } label: {
                    HStack(spacing: 6) {
                        if viewModel.isRecordingHotKey {
                            Circle()
                                .fill(Color(pastel: palette.accent))
                                .frame(width: 7, height: 7)
                            Text("Press keys… (Esc cancels)")
                                .font(.system(size: 12, weight: .semibold))
                        } else {
                            Image(systemName: "keyboard")
                                .font(.system(size: 11.5))
                            Text(viewModel.settings.summonShortcut.displayString)
                                .font(.system(size: 12.5, weight: .semibold, design: .monospaced))
                        }
                    }
                    .foregroundStyle(Color(pastel: viewModel.isRecordingHotKey ? palette.accent : palette.primaryInk))
                    .padding(.horizontal, 12)
                    .padding(.vertical, 6)
                    .background(
                        Color(pastel: viewModel.isRecordingHotKey ? palette.accentSoft : palette.selectedCard),
                        in: RoundedRectangle(cornerRadius: 9, style: .continuous)
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 9, style: .continuous)
                            .stroke(
                                Color(pastel: viewModel.isRecordingHotKey ? palette.accent : palette.border),
                                lineWidth: viewModel.isRecordingHotKey ? 1.5 : 1
                            )
                    )
                }
                .buttonStyle(.plain)
            }

            // Quick Presets + Reset
            HStack(spacing: 6) {
                Text("Quick presets:")
                    .font(.system(size: 11))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))

                ForEach(HotKeyShortcut.presets, id: \.self) { preset in
                    let isActive = viewModel.settings.summonShortcut == preset && !viewModel.isRecordingHotKey
                    Button {
                        stopRecording()
                        localValidationHint = nil
                        _ = viewModel.updateHotKey(preset)
                    } label: {
                        Text(preset.displayString)
                            .font(.system(size: 11, weight: .medium, design: .monospaced))
                            .foregroundStyle(Color(pastel: isActive ? palette.accent : palette.primaryInk))
                            .padding(.horizontal, 8)
                            .padding(.vertical, 3.5)
                            .background(
                                Color(pastel: isActive ? palette.accentSoft : palette.idleCard),
                                in: RoundedRectangle(cornerRadius: 6, style: .continuous)
                            )
                            .overlay(
                                RoundedRectangle(cornerRadius: 6, style: .continuous)
                                    .stroke(Color(pastel: isActive ? palette.accent : palette.border).opacity(0.8), lineWidth: 1)
                            )
                    }
                    .buttonStyle(.plain)
                }

                Spacer()
            }

            if let hint = localValidationHint ?? viewModel.hotKeyError {
                HStack(spacing: 5) {
                    Image(systemName: "exclamationmark.triangle.fill")
                        .font(.system(size: 11))
                    Text(hint)
                        .font(.system(size: 11.5))
                }
                .foregroundStyle(Color.orange)
            }
        }
        .padding(12)
        .background(
            Color(pastel: palette.secretRowBackground),
            in: RoundedRectangle(cornerRadius: 12, style: .continuous)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 12, style: .continuous)
                .stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 1)
        )
        .onDisappear {
            stopRecording()
        }
    }

    private func startRecording() {
        stopRecording()
        localValidationHint = nil
        viewModel.hotKeyError = nil
        viewModel.isRecordingHotKey = true

        eventMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { event in
            let keyCode = UInt32(event.keyCode)
            let mods = Self.extractModifiers(from: event.modifierFlags)
            let consumed = MainActor.assumeIsolated {
                handleRecordedKey(keyCode: keyCode, modifiers: mods)
            }
            return consumed ? nil : event
        }
    }

    private func stopRecording() {
        if let eventMonitor {
            NSEvent.removeMonitor(eventMonitor)
            self.eventMonitor = nil
        }
        viewModel.isRecordingHotKey = false
    }

    private func handleRecordedKey(keyCode: UInt32, modifiers: HotKeyModifiers) -> Bool {
        if keyCode == UInt32(kVK_Escape) {
            localValidationHint = nil
            stopRecording()
            return true
        }

        let candidate = HotKeyShortcut(keyCode: keyCode, modifiers: modifiers)

        guard candidate.isValidGlobalShortcut else {
            localValidationHint = "Hold ⌘, ⌥, or ⌃ together with a letter, Space, number, or F-key."
            return true
        }

        localValidationHint = nil
        stopRecording()
        _ = viewModel.updateHotKey(candidate)
        return true
    }

    private nonisolated static func extractModifiers(from flags: NSEvent.ModifierFlags) -> HotKeyModifiers {
        var result: HotKeyModifiers = []
        if flags.contains(.control) { result.insert(.control) }
        if flags.contains(.option) { result.insert(.option) }
        if flags.contains(.shift) { result.insert(.shift) }
        if flags.contains(.command) { result.insert(.command) }
        return result
    }
}
