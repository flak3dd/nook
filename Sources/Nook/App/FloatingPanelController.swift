import AppKit
import NookCore
import SwiftUI

/// Borderless-looking floating `NSPanel` that floats above all apps and full-screen spaces while retaining full keyboard input.
final class NookFloatingPanel: NSPanel {
    var onCancelRequested: (() -> Void)?

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { true }

    override func cancelOperation(_ sender: Any?) {
        onCancelRequested?()
    }
}

/// Manages creation, positioning, frontmost summoning, and dismissal of Nook's floating panel.
@MainActor
public final class FloatingPanelController: NSObject, NSWindowDelegate {
    private let panel: NookFloatingPanel
    private let viewModel: VaultViewModel
    private var previousFrontmostApp: NSRunningApplication?
    private nonisolated(unsafe) var resignObserver: NSObjectProtocol?
    private var hasPositionedOnce = false
    private var restingOrigin: NSPoint?
    private var transitionToken: UInt64 = 0
    private var isHiding = false

    public var isVisible: Bool {
        panel.isVisible && !isHiding
    }

    public init(viewModel: VaultViewModel) {
        self.viewModel = viewModel

        let initialRect = NSRect(x: 0, y: 0, width: 1024, height: 660)
        self.panel = NookFloatingPanel(
            contentRect: initialRect,
            styleMask: [.titled, .fullSizeContentView, .resizable],
            backing: .buffered,
            defer: false
        )

        super.init()

        configurePanel()
        installContentView()
        observeAppResignActive()
        applySettings(viewModel.settings)

        viewModel.onRequestDismissAndReturnFocus = { [weak self] in
            self?.hide(restorePreviousApp: true)
        }
    }

    deinit {
        if let resignObserver {
            NotificationCenter.default.removeObserver(resignObserver)
        }
    }

    public func toggle() {
        if isVisible {
            hide(restorePreviousApp: true)
        } else {
            show()
        }
    }

    public func show() {
        if let frontApp = NSWorkspace.shared.frontmostApplication,
           frontApp.processIdentifier != ProcessInfo.processInfo.processIdentifier {
            previousFrontmostApp = frontApp
        }

        transitionToken &+= 1
        let token = transitionToken
        let wasVisible = panel.isVisible
        isHiding = false

        if !hasPositionedOnce {
            positionOnActiveScreen()
            hasPositionedOnce = true
            restingOrigin = panel.frame.origin
        } else {
            if let restingOrigin, wasVisible {
                panel.setFrameOrigin(restingOrigin)
            }
            clampFrameToVisibleScreen()
            restingOrigin = panel.frame.origin
        }

        let targetFrame = panel.frame
        let reduceMotion = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion

        if !wasVisible {
            panel.alphaValue = 0
            if !reduceMotion {
                var startFrame = targetFrame
                startFrame.origin.y -= 9
                panel.setFrame(startFrame, display: false)
                if let layer = panel.contentView?.layer {
                    let bounds = layer.bounds
                    var transform = CATransform3DIdentity
                    transform = CATransform3DTranslate(transform, bounds.midX, bounds.midY, 0)
                    transform = CATransform3DScale(transform, 0.975, 0.975, 1)
                    transform = CATransform3DTranslate(transform, -bounds.midX, -bounds.midY, 0)
                    layer.transform = transform
                }
            }
        }

        panel.orderFrontRegardless()
        panel.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)

        viewModel.handlePanelWillShow()

        if reduceMotion {
            panel.setFrame(targetFrame, display: true)
            panel.contentView?.layer?.transform = CATransform3DIdentity
            panel.alphaValue = 1
            return
        }

        if let layer = panel.contentView?.layer {
            let scaleAnim = CABasicAnimation(keyPath: "transform")
            scaleAnim.fromValue = layer.presentation()?.transform ?? layer.transform
            scaleAnim.toValue = CATransform3DIdentity
            scaleAnim.duration = 0.20
            scaleAnim.timingFunction = CAMediaTimingFunction(controlPoints: 0.16, 1.0, 0.30, 1.0)
            layer.transform = CATransform3DIdentity
            layer.add(scaleAnim, forKey: "nookSummonScale")
        }

        NSAnimationContext.runAnimationGroup { context in
            context.duration = 0.18
            context.allowsImplicitAnimation = true
            context.timingFunction = CAMediaTimingFunction(controlPoints: 0.16, 1.0, 0.30, 1.0)
            panel.animator().alphaValue = 1
            panel.animator().setFrame(targetFrame, display: true)
        } completionHandler: { [weak self] in
            Task { @MainActor [weak self] in
                guard let self, self.transitionToken == token else { return }
                self.restingOrigin = self.panel.frame.origin
            }
        }
    }

    public func hide(restorePreviousApp: Bool) {
        guard panel.isVisible, !isHiding else { return }

        transitionToken &+= 1
        let token = transitionToken
        isHiding = true
        restingOrigin = panel.frame.origin

        let targetApp = restorePreviousApp ? previousFrontmostApp : nil
        previousFrontmostApp = nil

        // Flush saves, hide revealed secrets, and enforce immediate auto-lock before any visual fade.
        viewModel.handlePanelDidHide()

        if let targetApp, !targetApp.isTerminated {
            targetApp.activate()
        }

        let reduceMotion = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
        if reduceMotion {
            isHiding = false
            panel.orderOut(nil)
            return
        }

        var endFrame = panel.frame
        endFrame.origin.y -= 6

        NSAnimationContext.runAnimationGroup { context in
            context.duration = 0.12
            context.allowsImplicitAnimation = true
            context.timingFunction = CAMediaTimingFunction(controlPoints: 0.4, 0.0, 0.2, 1.0)
            panel.animator().alphaValue = 0
            panel.animator().setFrame(endFrame, display: true)
        } completionHandler: { [weak self] in
            Task { @MainActor [weak self] in
                guard let self, self.transitionToken == token else { return }
                self.isHiding = false
                self.panel.orderOut(nil)
                if let restingOrigin = self.restingOrigin {
                    self.panel.setFrameOrigin(restingOrigin)
                }
                self.panel.alphaValue = 1
            }
        }
    }

    public func windowDidMove(_ notification: Notification) {
        if !isHiding && panel.alphaValue >= 0.99 {
            restingOrigin = panel.frame.origin
        }
    }

    public func applySettings(_ settings: AppSettings) {
        panel.sharingType = settings.hideFromScreenShare ? .none : .readOnly
        refreshAppearance()
    }

    public func refreshAppearance() {
        let appearanceName: NSAppearance.Name = viewModel.effectiveTheme.isDark ? .darkAqua : .aqua
        panel.appearance = NSAppearance(named: appearanceName)
    }

    private var shouldAutoHideOnResign: Bool {
        panel.isVisible &&
        viewModel.settings.hideOnOutsideClick &&
        !viewModel.isPanelPinned &&
        !viewModel.isRecordingHotKey &&
        !viewModel.isAuthenticatingBiometrics &&
        !viewModel.isPresentingFileDialog
    }

    public func windowDidResignKey(_ notification: Notification) {
        guard shouldAutoHideOnResign else { return }
        // Only auto-hide if focus moved to a different application, not an internal sheet/popover.
        if let activeApp = NSWorkspace.shared.frontmostApplication,
           activeApp.processIdentifier != ProcessInfo.processInfo.processIdentifier {
            hide(restorePreviousApp: false)
        }
    }

    private func configurePanel() {
        panel.delegate = self
        panel.titleVisibility = .hidden
        panel.titlebarAppearsTransparent = true
        panel.isMovableByWindowBackground = true
        panel.backgroundColor = .clear
        panel.isOpaque = false
        panel.hasShadow = true
        panel.minSize = NSSize(width: 680, height: 410)
        panel.maxSize = NSSize(width: 1120, height: 820)
        panel.hidesOnDeactivate = false
        panel.isReleasedWhenClosed = false
        panel.animationBehavior = .none

        // Float above normal & full-screen apps across every macOS Space.
        panel.level = NSWindow.Level(rawValue: Int(CGWindowLevelForKey(.floatingWindow)) + 1)
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]

        // Hide standard traffic lights so our pastel header stays minimal and clean.
        panel.standardWindowButton(.closeButton)?.isHidden = true
        panel.standardWindowButton(.miniaturizeButton)?.isHidden = true
        panel.standardWindowButton(.zoomButton)?.isHidden = true

        panel.onCancelRequested = { [weak self] in
            self?.handleEscapeKey()
        }
    }

    private func installContentView() {
        let rootView = MainPanelView(
            viewModel: viewModel,
            onDismiss: { [weak self] in
                self?.hide(restorePreviousApp: true)
            }
        )
        let hostingView = NSHostingView(rootView: rootView)
        hostingView.wantsLayer = true
        hostingView.layer?.backgroundColor = NSColor.clear.cgColor
        panel.contentView = hostingView
    }

    private func observeAppResignActive() {
        resignObserver = NotificationCenter.default.addObserver(
            forName: NSApplication.didResignActiveNotification,
            object: NSApp,
            queue: .main
        ) { [weak self] _ in
            Task { @MainActor [weak self] in
                guard let self, self.shouldAutoHideOnResign else { return }
                self.hide(restorePreviousApp: false)
            }
        }
    }

    private func handleEscapeKey() {
        if viewModel.isRecordingHotKey {
            viewModel.isRecordingHotKey = false
            return
        }
        if viewModel.isSettingsPresented {
            viewModel.isSettingsPresented = false
            return
        }
        if viewModel.isSmartImportPresented {
            viewModel.isSmartImportPresented = false
            return
        }
        if !viewModel.searchQuery.isEmpty {
            viewModel.searchQuery = ""
            return
        }
        hide(restorePreviousApp: true)
    }

    private func positionOnActiveScreen() {
        let mouseLocation = NSEvent.mouseLocation
        let screen = NSScreen.screens.first(where: { NSMouseInRect(mouseLocation, $0.frame, false) })
            ?? NSScreen.main
            ?? NSScreen.screens.first

        guard let visibleFrame = screen?.visibleFrame else {
            panel.center()
            return
        }

        let size = panel.frame.size
        let x = visibleFrame.midX - size.width / 2
        // Slightly above geometric center for classic Spotlight ergonomics.
        let y = visibleFrame.midY - size.height / 2 + min(48, visibleFrame.height * 0.06)
        panel.setFrameOrigin(NSPoint(x: round(x), y: round(y)))
    }

    private func clampFrameToVisibleScreen() {
        let currentFrame = panel.frame
        let onScreen = NSScreen.screens.contains { $0.visibleFrame.intersects(currentFrame) }
        if !onScreen {
            positionOnActiveScreen()
        }
    }
}
