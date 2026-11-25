import AppKit
import NookCore

/// AppKit lifecycle coordinator hosting the background menu bar item, global hotkey, and floating panel.
@MainActor
public final class NookAppDelegate: NSObject, NSApplicationDelegate {
    private var hotKeyManager: GlobalHotKeyManager?
    private var viewModel: VaultViewModel?
    private var panelController: FloatingPanelController?
    private var statusBarController: StatusBarController?
    private nonisolated(unsafe) var securityObservers: [NSObjectProtocol] = []

    private let hasLaunchedKey = "com.nook.app.hasLaunchedBefore"

    deinit {
        for observer in securityObservers {
            NSWorkspace.shared.notificationCenter.removeObserver(observer)
            DistributedNotificationCenter.default().removeObserver(observer)
        }
    }

    public func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)
        installMainMenu()

        let hotKeyManager = GlobalHotKeyManager()
        let viewModel = VaultViewModel(hotKeyManager: hotKeyManager)
        let panelController = FloatingPanelController(viewModel: viewModel)
        let statusBarController = StatusBarController(viewModel: viewModel, panelController: panelController)

        hotKeyManager.onHotKeyPressed = { [weak panelController] in
            panelController?.toggle()
        }

        viewModel.onSettingsChanged = { [weak panelController, weak statusBarController] settings in
            panelController?.applySettings(settings)
            statusBarController?.refreshTooltip()
        }

        viewModel.onAppearanceChanged = { [weak panelController] in
            panelController?.refreshAppearance()
        }

        viewModel.onLockStateChanged = { [weak statusBarController] _ in
            statusBarController?.refreshIcon()
        }

        self.hotKeyManager = hotKeyManager
        self.viewModel = viewModel
        self.panelController = panelController
        self.statusBarController = statusBarController

        observeSleepAndScreenLock(viewModel: viewModel, panelController: panelController)

        let defaults = UserDefaults.standard
        let shouldShowOnLaunch = !defaults.bool(forKey: hasLaunchedKey) || CommandLine.arguments.contains("--show")
        defaults.set(true, forKey: hasLaunchedKey)

        if shouldShowOnLaunch {
            panelController.show()
        }
    }

    private func observeSleepAndScreenLock(viewModel: VaultViewModel, panelController: FloatingPanelController) {
        let workspaceCenter = NSWorkspace.shared.notificationCenter
        let lockHandler: @Sendable (Notification) -> Void = { [weak viewModel, weak panelController] _ in
            Task { @MainActor in
                guard let viewModel else { return }
                viewModel.flushSave()
                if viewModel.isLockAvailable {
                    viewModel.lockNow()
                    panelController?.hide(restorePreviousApp: false)
                }
            }
        }
        securityObservers.append(
            workspaceCenter.addObserver(forName: NSWorkspace.willSleepNotification, object: nil, queue: .main, using: lockHandler)
        )
        securityObservers.append(
            workspaceCenter.addObserver(forName: NSWorkspace.screensDidSleepNotification, object: nil, queue: .main, using: lockHandler)
        )
        securityObservers.append(
            DistributedNotificationCenter.default().addObserver(
                forName: Notification.Name("com.apple.screenIsLocked"),
                object: nil,
                queue: .main,
                using: lockHandler
            )
        )
    }

    public func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        panelController?.show()
        return true
    }

    public func applicationWillTerminate(_ notification: Notification) {
        viewModel?.flushSave()
    }

    /// Provides standard Edit menu responder actions so `⌘C`/`⌘V`/`⌘A`/`⌘Z` work in an `LSUIElement` panel.
    private func installMainMenu() {
        let mainMenu = NSMenu()

        let appMenuItem = NSMenuItem()
        let appMenu = NSMenu()
        appMenu.addItem(
            withTitle: "Quit Nook",
            action: #selector(NSApplication.terminate(_:)),
            keyEquivalent: "q"
        )
        appMenuItem.submenu = appMenu
        mainMenu.addItem(appMenuItem)

        let editMenuItem = NSMenuItem()
        let editMenu = NSMenu(title: "Edit")
        editMenu.addItem(withTitle: "Undo", action: Selector(("undo:")), keyEquivalent: "z")
        let redoItem = NSMenuItem(title: "Redo", action: Selector(("redo:")), keyEquivalent: "z")
        redoItem.keyEquivalentModifierMask = [.command, .shift]
        editMenu.addItem(redoItem)
        editMenu.addItem(.separator())
        editMenu.addItem(withTitle: "Cut", action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        editMenu.addItem(withTitle: "Copy", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        editMenu.addItem(withTitle: "Paste", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        editMenu.addItem(withTitle: "Select All", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        editMenuItem.submenu = editMenu
        mainMenu.addItem(editMenuItem)

        NSApp.mainMenu = mainMenu
    }
}
