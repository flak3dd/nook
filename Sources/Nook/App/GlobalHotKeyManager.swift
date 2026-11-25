import Carbon.HIToolbox
import Foundation
import NookCore

/// Registers and manages the system-wide Carbon global hotkey without Accessibility permission prompts.
@MainActor
public final class GlobalHotKeyManager {
    private nonisolated(unsafe) var hotKeyRef: EventHotKeyRef?
    private nonisolated(unsafe) var eventHandlerRef: EventHandlerRef?
    private let signature: OSType = 0x4E4F4F4B // 'NOOK'
    private let hotKeyIdentifier: UInt32 = 1

    public var isPausedForRecording: Bool = false
    public private(set) var lastRegistrationError: String?
    public var onHotKeyPressed: (() -> Void)?

    public init() {
        installEventHandler()
    }

    deinit {
        if let hotKeyRef {
            UnregisterEventHotKey(hotKeyRef)
        }
        if let eventHandlerRef {
            RemoveEventHandler(eventHandlerRef)
        }
    }

    @discardableResult
    public func register(shortcut: HotKeyShortcut) -> Bool {
        unregisterCurrentHotKey()
        lastRegistrationError = nil

        guard shortcut.isValidGlobalShortcut else {
            lastRegistrationError = "Include ⌘, ⌥, or ⌃ with a key."
            return false
        }

        let hotKeyID = EventHotKeyID(signature: signature, id: hotKeyIdentifier)
        var newRef: EventHotKeyRef?
        let status = RegisterEventHotKey(
            shortcut.keyCode,
            shortcut.modifiers.carbonFlags,
            hotKeyID,
            GetApplicationEventTarget(),
            0,
            &newRef
        )

        guard status == noErr, let newRef else {
            lastRegistrationError = "Shortcut \(shortcut.displayString) is already claimed by macOS or another app."
            return false
        }

        hotKeyRef = newRef
        return true
    }

    public func unregisterCurrentHotKey() {
        if let hotKeyRef {
            UnregisterEventHotKey(hotKeyRef)
            self.hotKeyRef = nil
        }
    }

    private func installEventHandler() {
        var eventType = EventTypeSpec(
            eventClass: OSType(kEventClassKeyboard),
            eventKind: UInt32(kEventHotKeyPressed)
        )

        let selfPtr = Unmanaged.passUnretained(self).toOpaque()
        InstallEventHandler(
            GetApplicationEventTarget(),
            { _, eventRef, userData in
                guard let userData, let eventRef else {
                    return OSStatus(eventNotHandledErr)
                }

                var pressedID = EventHotKeyID()
                let err = GetEventParameter(
                    eventRef,
                    EventParamName(kEventParamDirectObject),
                    EventParamType(typeEventHotKeyID),
                    nil,
                    MemoryLayout<EventHotKeyID>.size,
                    nil,
                    &pressedID
                )
                guard err == noErr else {
                    return OSStatus(eventNotHandledErr)
                }

                let manager = Unmanaged<GlobalHotKeyManager>.fromOpaque(userData).takeUnretainedValue()
                return MainActor.assumeIsolated {
                    manager.handlePressedEvent(id: pressedID)
                }
            },
            1,
            &eventType,
            selfPtr,
            &eventHandlerRef
        )
    }

    private func handlePressedEvent(id: EventHotKeyID) -> OSStatus {
        guard id.signature == signature, id.id == hotKeyIdentifier else {
            return OSStatus(eventNotHandledErr)
        }
        guard !isPausedForRecording else {
            return noErr
        }
        onHotKeyPressed?()
        return noErr
    }
}
