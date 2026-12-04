import Foundation
import NookCore

extension VaultViewModel {
    public func handlePanelWillShow() {
        isSystemDarkMode = Self.detectSystemDarkMode()
        isPanelVisible = true
        hiddenLockTask?.cancel()
        hiddenLockTask = nil
        if isLockAvailable, let lastHiddenDate {
            let timeout = settings.autoLock.rawValue
            if timeout == 0 || (timeout > 0 && Date().timeIntervalSince(lastHiddenDate) >= Double(timeout)) {
                lockNow()
            }
        }
        if !isLocked {
            loadVaultIfNeeded()
            if selectedNote == nil || !filteredNotes.contains(where: { $0.id == selectedNoteID }) {
                selectedNoteID = filteredNotes.first?.id
            }
            refreshEndpointHealth()
            onRequestFocusSearch?()
        }
    }

    public func handlePanelDidHide() {
        flushSave()
        revealedSecretIDs.removeAll()
        isSettingsPresented = false
        isSmartImportPresented = false
        isSecurityHealthPresented = false
        isIntegrationsPresented = false
        isRecordingHotKey = false
        probeTask?.cancel()
        isPanelVisible = false
        lastHiddenDate = Date()
        hiddenLockTask?.cancel()
        let timeout = settings.autoLock.rawValue
        if VaultLockPolicy.shouldLock(
            lockAvailable: isLockAvailable,
            autoLockSeconds: timeout,
            panelVisible: false,
            hiddenAt: lastHiddenDate,
            now: Date(),
            systemIdleSeconds: 0
        ) {
            lockNow()
        } else if isLockAvailable && timeout > 0 {
            hiddenLockTask = Task { @MainActor [weak self] in
                try? await Task.sleep(for: .seconds(timeout))
                guard !Task.isCancelled, let self else { return }
                guard VaultLockPolicy.shouldLock(
                    lockAvailable: self.isLockAvailable,
                    autoLockSeconds: self.settings.autoLock.rawValue,
                    panelVisible: self.isPanelVisible,
                    hiddenAt: self.lastHiddenDate,
                    now: Date(),
                    systemIdleSeconds: 0
                ) else { return }
                self.lockNow()
            }
        }
    }

    public func lockNow() {
        guard flushSave() else { return }
        stopVaultFileWatcher()
        probeTask?.cancel()
        probeTask = nil
        endpointStatuses.removeAll()
        revealedSecretIDs.removeAll()
        baselineSecretValues.removeAll()
        notes = []
        quickLaunchItems = []
        selectedNoteID = nil
        searchQuery = ""
        smartSortUndoSnapshot = nil
        smartSortBanner = nil
        smartBannerTask?.cancel()
        sessionKey?.wipe()
        sessionKey = nil
        hasLoadedVault = false
        unlockError = nil
        isLocked = true
    }

    public func unlockWithBiometrics() async {
        guard protectionMode == .keychain else { return }
        isAuthenticatingBiometrics = true
        defer { isAuthenticatingBiometrics = false }
        let ok = await biometricAuth.authenticate()
        if ok {
            isLocked = false
            lastHiddenDate = nil
            loadVaultIfNeeded()
            onRequestFocusSearch?()
        }
    }

    @discardableResult
    public func unlockWithPassphrase(_ passphrase: String) -> Bool {
        let cooldown = rateLimiter.remainingCooldownSeconds()
        if cooldown > 0 {
            unlockError = "Too many failed attempts. Try again in \(cooldown)s."
            return false
        }
        do {
            let unlocked = try vaultStore.unlockWithPassphrase(passphrase, keyfileData: selectedKeyfileData)
            rateLimiter.recordSuccess()
            sessionKey = unlocked.session
            currentVaultHeader = unlocked.session.header
            notes = unlocked.document.notes
            quickLaunchItems = unlocked.document.quickLaunchItems
            purgedNoteIDs = unlocked.document.purgedNoteIDs
            syncGuard.recordKnownDiskState(for: vaultStore.vaultURL)
            noteSyncConflict(store: vaultStore, document: makeDocument(), session: unlocked.session)
            selectedNoteID = filteredNotes.first?.id
            hasLoadedVault = true
            captureSecretBaselines()
            isLocked = false
            lastHiddenDate = nil
            vaultError = nil
            unlockError = nil
            startVaultFileWatcher()
            refreshEndpointHealth()
            onRequestFocusSearch?()
            return true
        } catch {
            let penalty = rateLimiter.recordFailure()
            unlockError = penalty > 0 ? "\(error.localizedDescription) (locked \(penalty)s)" : error.localizedDescription
            return false
        }
    }

}
