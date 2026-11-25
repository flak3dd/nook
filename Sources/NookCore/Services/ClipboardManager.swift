import AppKit
import Foundation
import Observation

/// Copies sensitive strings to `NSPasteboard` with transient markers and auto-expiration.
@MainActor
@Observable
public final class ClipboardManager {
    public private(set) var statusBanner: String?
    private var clearTask: Task<Void, Never>?
    private var toastClearTask: Task<Void, Never>?

    private static let transientType = NSPasteboard.PasteboardType("org.nspasteboard.TransientType")
    private static let concealedType = NSPasteboard.PasteboardType("org.nspasteboard.ConcealedType")

    public init() {}

    public func copySecret(
        _ value: String,
        label: String,
        clearAfter duration: ClipboardClearDuration
    ) {
        let pasteboard = NSPasteboard.general
        pasteboard.clearContents()

        let item = NSPasteboardItem()
        item.setString(value, forType: .string)
        // Signal clipboard history apps not to retain sensitive values.
        item.setData(Data(), forType: Self.transientType)
        item.setData(Data(), forType: Self.concealedType)
        pasteboard.writeObjects([item])

        let expectedChangeCount = pasteboard.changeCount
        clearTask?.cancel()
        toastClearTask?.cancel()

        if duration.rawValue > 0 {
            statusBanner = "Copied \(label) · clears in \(duration.rawValue)s"
            clearTask = Task { @MainActor [weak self] in
                let totalSeconds = duration.rawValue
                for remaining in stride(from: totalSeconds, through: 1, by: -1) {
                    if Task.isCancelled { return }
                    self?.statusBanner = "Copied \(label) · clears in \(remaining)s"
                    try? await Task.sleep(for: .seconds(1))
                }
                guard !Task.isCancelled else { return }
                if pasteboard.changeCount == expectedChangeCount {
                    pasteboard.clearContents()
                    self?.statusBanner = "Clipboard cleared"
                    self?.scheduleToastDismiss()
                } else {
                    self?.statusBanner = nil
                }
            }
        } else {
            statusBanner = "Copied \(label)"
            scheduleToastDismiss()
        }
    }

    public func clearImmediatelyIfOwned(expectedChangeCount: Int? = nil) {
        clearTask?.cancel()
        let pasteboard = NSPasteboard.general
        if let expectedChangeCount, pasteboard.changeCount != expectedChangeCount {
            return
        }
        pasteboard.clearContents()
        statusBanner = nil
    }

    private func scheduleToastDismiss() {
        toastClearTask?.cancel()
        toastClearTask = Task { @MainActor [weak self] in
            try? await Task.sleep(for: .seconds(2))
            guard !Task.isCancelled else { return }
            self?.statusBanner = nil
        }
    }
}
