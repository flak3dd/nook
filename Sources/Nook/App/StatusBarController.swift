import AppKit
import NookCore

/// Manages Nook's persistent macOS menu bar item for left-click toggling and right-click quick actions.
@MainActor
public final class StatusBarController: NSObject, NSMenuDelegate {
    private let statusItem: NSStatusItem
    private let viewModel: VaultViewModel
    private let panelController: FloatingPanelController
    private let contextMenu = NSMenu()

    public init(viewModel: VaultViewModel, panelController: FloatingPanelController) {
        self.viewModel = viewModel
        self.panelController = panelController
        self.statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        super.init()

        configureStatusButton()
        contextMenu.delegate = self
    }

    private func configureStatusButton() {
        guard let button = statusItem.button else { return }
        button.image = NookMenuBarIcon.makeImage(isLocked: viewModel.isLocked)
        button.toolTip = "Nook (\(viewModel.settings.summonShortcut.displayString))"
        button.target = self
        button.action = #selector(statusItemClicked(_:))
        button.sendAction(on: [.leftMouseUp, .rightMouseUp])
    }

    public func refreshIcon() {
        statusItem.button?.image = NookMenuBarIcon.makeImage(isLocked: viewModel.isLocked)
    }

    public func refreshTooltip() {
        statusItem.button?.toolTip = "Nook (\(viewModel.settings.summonShortcut.displayString))"
    }

    @objc private func statusItemClicked(_ sender: NSStatusBarButton) {
        guard let event = NSApp.currentEvent else {
            panelController.toggle()
            return
        }
        if event.type == .rightMouseUp || event.modifierFlags.contains(.control) {
            rebuildMenu()
            statusItem.menu = contextMenu
            statusItem.button?.performClick(nil)
        } else {
            panelController.toggle()
        }
    }

    public func menuDidClose(_ menu: NSMenu) {
        statusItem.menu = nil
    }

    private func rebuildMenu() {
        contextMenu.removeAllItems()

        let headerItem = NSMenuItem(title: "Nook v\(AppSettings.appVersion)", action: nil, keyEquivalent: "")
        headerItem.isEnabled = false
        contextMenu.addItem(headerItem)
        contextMenu.addItem(.separator())

        let toggleTitle = panelController.isVisible
            ? "Hide Nook (\(viewModel.settings.summonShortcut.displayString))"
            : "Show Nook (\(viewModel.settings.summonShortcut.displayString))"
        let toggleItem = NSMenuItem(title: toggleTitle, action: #selector(togglePanelAction), keyEquivalent: "")
        toggleItem.target = self
        contextMenu.addItem(toggleItem)

        let newNoteItem = NSMenuItem(title: "New Note", action: #selector(newNoteAction), keyEquivalent: "n")
        newNoteItem.target = self
        contextMenu.addItem(newNoteItem)

        let smartImportItem = NSMenuItem(title: "Smart Credential Import…", action: #selector(smartImportAction), keyEquivalent: "N")
        smartImportItem.keyEquivalentModifierMask = [.command, .shift]
        smartImportItem.target = self
        contextMenu.addItem(smartImportItem)

        let settingsItem = NSMenuItem(title: "Preferences, Backups & CLI…", action: #selector(openSettingsAction), keyEquivalent: ",")
        settingsItem.target = self
        contextMenu.addItem(settingsItem)

        if viewModel.isLockAvailable && !viewModel.isLocked {
            let lockItem = NSMenuItem(title: "Lock Vault", action: #selector(lockVaultAction), keyEquivalent: "l")
            lockItem.target = self
            contextMenu.addItem(lockItem)
        }

        contextMenu.addItem(.separator())

        let quitItem = NSMenuItem(title: "Quit Nook", action: #selector(quitAction), keyEquivalent: "q")
        quitItem.target = self
        contextMenu.addItem(quitItem)
    }

    @objc private func togglePanelAction() {
        panelController.toggle()
    }

    @objc private func newNoteAction() {
        if !panelController.isVisible {
            panelController.show()
        }
        viewModel.createNewNote()
    }

    @objc private func smartImportAction() {
        if !panelController.isVisible {
            panelController.show()
        }
        viewModel.isSettingsPresented = false
        viewModel.isSmartImportPresented = true
    }

    @objc private func openSettingsAction() {
        if !panelController.isVisible {
            panelController.show()
        }
        viewModel.isSettingsPresented = true
    }

    @objc private func lockVaultAction() {
        viewModel.lockNow()
    }

    @objc private func quitAction() {
        viewModel.flushSave()
        NSApp.terminate(nil)
    }
}
