import AppKit
import Foundation
import NookCore

extension VaultViewModel {
    // MARK: - Quick Launch Dock & Live Health Probes

    public func refreshEndpointHealth() {
        guard hasLoadedVault, !isLocked else { return }
        probeTask?.cancel()
        let itemsSnapshot = quickLaunchItems
        guard !itemsSnapshot.isEmpty else {
            endpointStatuses.removeAll()
            return
        }

        for item in itemsSnapshot {
            endpointStatuses[item.id] = .checking
        }

        let prober = endpointProber
        probeTask = Task { @MainActor [weak self] in
            await withTaskGroup(of: (UUID, EndpointHealthStatus).self) { group in
                for item in itemsSnapshot {
                    group.addTask {
                        let status = await prober.probe(item)
                        return (item.id, status)
                    }
                }
                for await (id, status) in group {
                    guard !Task.isCancelled else { return }
                    self?.endpointStatuses[id] = status
                }
            }
        }
    }

    public func launchQuickLaunchShortcut(_ oneBasedIndex: Int) {
        guard !isLocked, !isSettingsPresented, !isSmartImportPresented else { return }
        guard let item = QuickLaunchArrangement.item(atOneBasedIndex: oneBasedIndex, in: quickLaunchItems) else { return }
        openQuickLaunch(item)
    }

    public func addQuickLaunch(_ item: QuickLaunchItem) {
        guard hasLoadedVault else { return }
        quickLaunchItems.append(item)
        flushSave()
        refreshEndpointHealth()
    }

    public func updateQuickLaunch(_ item: QuickLaunchItem) {
        guard hasLoadedVault else { return }
        guard let index = quickLaunchItems.firstIndex(where: { $0.id == item.id }) else { return }
        quickLaunchItems[index] = item
        flushSave()
        refreshEndpointHealth()
    }

    public func setQuickLaunchColor(_ color: QuickLaunchColor?, for id: UUID) {
        guard hasLoadedVault else { return }
        guard let index = quickLaunchItems.firstIndex(where: { $0.id == id }) else { return }
        quickLaunchItems[index].color = color
        flushSave()
    }

    public func deleteQuickLaunch(_ item: QuickLaunchItem) {
        deleteQuickLaunch(id: item.id)
    }

    public func deleteQuickLaunch(id: UUID) {
        guard hasLoadedVault else { return }
        quickLaunchItems.removeAll { $0.id == id }
        endpointStatuses.removeValue(forKey: id)
        flushSave()
    }

    public func moveQuickLaunch(id: UUID, offset: Int) {
        guard hasLoadedVault else { return }
        let updated = QuickLaunchArrangement.moving(quickLaunchItems, id: id, by: offset)
        guard updated != quickLaunchItems else { return }
        quickLaunchItems = updated
        flushSave()
    }

    public func openQuickLaunch(_ item: QuickLaunchItem) {
        guard let url = item.resolvedURL else {
            vaultError = "Enter a valid IP address or domain for “\(item.title)”."
            return
        }
        NSWorkspace.shared.open(url)
    }

    public func copyQuickLaunchAddress(_ item: QuickLaunchItem) {
        clipboardManager.copySecret(item.address, label: item.title, clearAfter: .off)
    }
}
