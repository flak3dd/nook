import AppKit
import CoreGraphics
import Foundation
import NookCore
import Observation
import ServiceManagement
import UniformTypeIdentifiers

/// Active tab inside the Smart Import & Tools overlay.
public enum SmartImportMode: String, CaseIterable, Identifiable, Sendable {
    case paste
    case directoryScan
    case vaultImport
    case envDiff

    public var id: String { rawValue }
}

/// Central state coordinator for Nook's encrypted vault, pastel theming, hotkeys, health probes, and lock lifecycle.
@MainActor
@Observable
public final class VaultViewModel {
    public var notes: [NoteItem] = [] {
        didSet { vaultRevision &+= 1 }
    }
    public var quickLaunchItems: [QuickLaunchItem] = []
    public var endpointStatuses: [UUID: EndpointHealthStatus] = [:]
    public var selectedNoteID: UUID?
    public var searchQuery: String = ""
    public var settings: AppSettings
    public var isLocked: Bool = false {
        didSet {
            if oldValue != isLocked {
                onLockStateChanged?(isLocked)
            }
        }
    }
    public var isPanelPinned: Bool = false
    public var isSettingsPresented: Bool = false
    public var isSmartImportPresented: Bool = false
    public var isSecurityHealthPresented: Bool = false
    public var isViewingTrash: Bool = false
    public var isSystemDarkMode: Bool = false
    public var smartImportMode: SmartImportMode = .paste
    public var isPresentingFileDialog: Bool = false
    public var selectedKeyfileName: String?
    public var selectedKeyfileData: Data?
    public var currentVaultHeader: VaultEnvelopeHeader? {
        didSet { vaultRevision &+= 1 }
    }
    public var breachFindings: [BreachCheckFinding] = []
    public var isCheckingBreaches: Bool = false
    public var breachCheckError: String?
    public var smartSortIncludeEmptyGroups: Bool = true
    public var collapsedFolders: Set<String> = []
    public var smartSortBanner: String?
    public var hasSmartSortUndo: Bool { smartSortUndoSnapshot != nil }
    /// When non-nil, MainPanelView presents a typed-confirmation sheet for an irreversible deletion.
    var pendingDeletion: DeletionState? = nil
    /// Category chip picked in the "New Note" menu; pre-fills the created note with a starter template.
    public var pendingTemplateCategory: NoteCategory? = nil
    public var isRecordingHotKey: Bool = false {
        didSet {
            hotKeyManager.isPausedForRecording = isRecordingHotKey
        }
    }
    public var isAuthenticatingBiometrics: Bool = false
    public var hotKeyError: String?
    public var launchAtLogin: Bool = false
    public var launchAtLoginError: String?
    public var vaultError: String?
    public var unlockError: String?
    public var protectionMode: VaultProtectionMode = .keychain
    public var revealedSecretIDs: Set<UUID> = []
    public private(set) var vaultRevision: Int = 0

    public let clipboardManager: ClipboardManager
    public var onSettingsChanged: ((AppSettings) -> Void)?
    public var onAppearanceChanged: (() -> Void)?
    public var onRequestFocusSearch: (() -> Void)?
    public var onRequestFocusTitle: (() -> Void)?
    public var onRequestDismissAndReturnFocus: (() -> Void)?
    public var onLockStateChanged: ((Bool) -> Void)?

    private struct SmartSortUndoSnapshot {
        let previousNote: NoteItem?
        let createdNoteIDs: [UUID]
        let folderName: String
        var trashedNoteIDs: [(String, UUID)] = []
    }

    /// A destructive action (permanent delete / empty trash) staged behind a typed confirmation.
    struct DeletionState {
        let title: String
        let message: String
        let requiredText: String
        let confirmLabel: String
        let action: () -> Void
    }

    // Memoized derived indices (recomputed at most once per vaultRevision)
    @ObservationIgnored private var cachedActiveNotes: [NoteItem] = []
    @ObservationIgnored private var cachedActiveNotesRev: Int = -1
    @ObservationIgnored private var cachedTrashedNotes: [NoteItem] = []
    @ObservationIgnored private var cachedTrashedNotesRev: Int = -1
    @ObservationIgnored private var cachedReusedSecretIDs: Set<UUID> = []
    @ObservationIgnored private var cachedReusedSecretIDsRev: Int = -1
    @ObservationIgnored private var cachedAllFolderNames: [String] = []
    @ObservationIgnored private var cachedAllFolderNamesRev: Int = -1
    @ObservationIgnored private var cachedHealthReport: VaultHealthReport?
    @ObservationIgnored private var cachedHealthReportRev: Int = -1
    @ObservationIgnored private var cachedFilteredNotes: [NoteItem] = []
    @ObservationIgnored private var cachedFilteredRev: Int = -1
    @ObservationIgnored private var cachedFilteredQuery: String = ""
    @ObservationIgnored private var cachedFilteredTrash: Bool = false

    private var vaultStore: VaultStore
    private let settingsStore: SettingsStore
    private let hotKeyManager: GlobalHotKeyManager
    private let biometricAuth: BiometricAuthManager
    private let endpointProber = EndpointProbeService()
    private var syncGuard = VaultSyncGuard()
    private let rateLimiter = UnlockRateLimiter()
    private var saveTask: Task<Void, Never>?
    private var smartBannerTask: Task<Void, Never>?
    private var probeTask: Task<Void, Never>?
    @ObservationIgnored private nonisolated(unsafe) var idleMonitorTask: Task<Void, Never>?
    @ObservationIgnored private nonisolated(unsafe) var hiddenLockTask: Task<Void, Never>?
    private var purgedNoteIDs: [UUID] = []
    @ObservationIgnored private nonisolated(unsafe) var syncDebounceTask: Task<Void, Never>?
    @ObservationIgnored private nonisolated(unsafe) var vaultDirWatcher: DispatchSourceFileSystemObject?
    @ObservationIgnored private nonisolated(unsafe) var watchedDirFD: CInt = -1
    @ObservationIgnored private nonisolated(unsafe) var appearanceObserver: NSObjectProtocol?
    private var smartSortUndoSnapshot: SmartSortUndoSnapshot?
    private var baselineSecretValues: [UUID: String] = [:]
    private var baselineNoteSnapshots: [UUID: (title: String, body: String, folder: String?)] = [:]
    private var sessionKey: VaultSessionKey?
    private var lastHiddenDate: Date?
    private var hasLoadedVault = false

    deinit {
        idleMonitorTask?.cancel()
        syncDebounceTask?.cancel()
        if let watcher = vaultDirWatcher {
            watcher.cancel()
            vaultDirWatcher = nil
        } else if watchedDirFD >= 0 {
            close(watchedDirFD)
            watchedDirFD = -1
        }
        if let obs = appearanceObserver {
            DistributedNotificationCenter.default().removeObserver(obs)
        }
    }

    public init(
        vaultStore: VaultStore? = nil,
        settingsStore: SettingsStore = SettingsStore(),
        clipboardManager: ClipboardManager = ClipboardManager(),
        hotKeyManager: GlobalHotKeyManager,
        biometricAuth: BiometricAuthManager = BiometricAuthManager()
    ) {
        self.settingsStore = settingsStore
        self.clipboardManager = clipboardManager
        self.hotKeyManager = hotKeyManager
        self.biometricAuth = biometricAuth

        let loadedSettings = settingsStore.load()
        self.settings = loadedSettings
        self.isSystemDarkMode = Self.detectSystemDarkMode()
        self.vaultStore = vaultStore ?? Self.makeVaultStore(for: loadedSettings.activeProfile)
        self.launchAtLogin = (SMAppService.mainApp.status == .enabled)

        let detectedHeader = try? self.vaultStore.inspectCurrentHeader()
        let detectedMode = detectedHeader?.protection ?? .keychain
        self.currentVaultHeader = detectedHeader
        self.protectionMode = detectedMode
        self.isLocked = (detectedMode == .passphrase) || loadedSettings.requireBiometricUnlock

        hotKeyManager.register(shortcut: loadedSettings.summonShortcut)
        self.hotKeyError = hotKeyManager.lastRegistrationError

        observeSystemAppearanceChanges()
        startIdleInactivityMonitor()

        if !self.isLocked {
            loadVaultIfNeeded()
        }
    }

    private func observeSystemAppearanceChanges() {
        appearanceObserver = DistributedNotificationCenter.default().addObserver(
            forName: Notification.Name("AppleInterfaceThemeChangedNotification"),
            object: nil,
            queue: .main
        ) { [weak self] _ in
            Task { @MainActor [weak self] in
                guard let self else { return }
                let updated = Self.detectSystemDarkMode()
                if self.isSystemDarkMode != updated {
                    self.isSystemDarkMode = updated
                    self.onAppearanceChanged?()
                }
            }
        }
    }

    private func startIdleInactivityMonitor() {
        idleMonitorTask?.cancel()
        idleMonitorTask = Task { @MainActor [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(5))
                guard !Task.isCancelled, let self else { break }
                guard !self.isLocked, self.isLockAvailable else { continue }
                let timeout = self.settings.autoLock.rawValue
                guard timeout > 0 else { continue }
                let idleSeconds = CGEventSource.secondsSinceLastEventType(
                    .combinedSessionState,
                    eventType: CGEventType(rawValue: ~0)!
                )
                if idleSeconds >= Double(timeout) {
                    self.lockNow()
                }
            }
        }
    }

    private func startVaultFileWatcher() {
        stopVaultFileWatcher()
        let dirURL = vaultStore.vaultURL.deletingLastPathComponent()
        try? FileManager.default.createDirectory(at: dirURL, withIntermediateDirectories: true)
        let fd = open(dirURL.path, O_EVTONLY)
        guard fd >= 0 else { return }
        watchedDirFD = fd

        let source = VaultDirectoryWatcher.makeSource(fileDescriptor: fd) { [weak self] in
            self?.scheduleExternalSyncPull()
        }
        source.setCancelHandler {
            close(fd)
        }
        vaultDirWatcher = source
        source.resume()
    }

    private func stopVaultFileWatcher() {
        syncDebounceTask?.cancel()
        syncDebounceTask = nil
        if let watcher = vaultDirWatcher {
            watcher.cancel()
            vaultDirWatcher = nil
            watchedDirFD = -1
        } else if watchedDirFD >= 0 {
            close(watchedDirFD)
            watchedDirFD = -1
        }
    }

    private func scheduleExternalSyncPull() {
        guard hasLoadedVault, !isLocked else { return }
        syncDebounceTask?.cancel()
        syncDebounceTask = Task { @MainActor [weak self] in
            try? await Task.sleep(for: .milliseconds(450))
            guard !Task.isCancelled, let self, self.hasLoadedVault, !self.isLocked else { return }
            let currentDoc = self.makeDocument()
            do {
                _ = try self.syncGuard.pullExternalUpdatesIfChanged(
                    store: self.vaultStore,
                    current: currentDoc,
                    session: self.sessionKey
                )
                _ = try self.syncGuard.scanAndMergeConflictCopies(
                    store: self.vaultStore,
                    current: currentDoc,
                    session: self.sessionKey
                )
            } catch {
                self.vaultError = error.localizedDescription
                self.showSmartSortBanner("Saving paused. \(error.localizedDescription)")
            }
        }
    }

    public static func detectSystemDarkMode() -> Bool {
        if let style = UserDefaults.standard.string(forKey: "AppleInterfaceStyle") {
            return style.caseInsensitiveCompare("Dark") == .orderedSame
        }
        let appearance = NSApp?.effectiveAppearance ?? NSAppearance.currentDrawing()
        return appearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
    }

    public static func palletsDirectoryURL() -> URL {
        VaultStore.defaultVaultURL()
            .deletingLastPathComponent()
            .appendingPathComponent("pallets", isDirectory: true)
    }

    public static func makeVaultStore(for profile: VaultProfile) -> VaultStore {
        if let customPath = profile.vaultPath, !customPath.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            let expanded = (customPath as NSString).expandingTildeInPath
            let url = URL(fileURLWithPath: expanded)
            return VaultStore(
                vaultURL: url,
                keyStore: KeychainMasterKeyStore(account: "pallet-\(profile.id.uuidString)")
            )
        }
        return VaultStore(
            vaultURL: VaultStore.defaultVaultURL(),
            keyStore: KeychainMasterKeyStore(account: "default-vault")
        )
    }

    public var currentVaultPath: String {
        vaultStore.vaultURL.path
    }

    public var activeProfile: VaultProfile {
        settings.activeProfile
    }

    public var effectiveTheme: PastelTheme {
        settings.effectiveTheme(isSystemDark: isSystemDarkMode)
    }

    public var isLockAvailable: Bool {
        protectionMode == .passphrase || settings.requireBiometricUnlock
    }

    public var palette: PastelPalette {
        effectiveTheme.palette
    }

    public var activeNotes: [NoteItem] {
        let rev = vaultRevision
        if cachedActiveNotesRev != rev {
            cachedActiveNotes = notes.filter { !$0.isTrashed }
            cachedActiveNotesRev = rev
        }
        return cachedActiveNotes
    }

    public var trashedNotes: [NoteItem] {
        let rev = vaultRevision
        if cachedTrashedNotesRev != rev {
            cachedTrashedNotes = notes.filter { $0.isTrashed }
                .sorted { ($0.deletedAt ?? .distantPast) > ($1.deletedAt ?? .distantPast) }
            cachedTrashedNotesRev = rev
        }
        return cachedTrashedNotes
    }

    public var filteredNotes: [NoteItem] {
        let rev = vaultRevision
        let query = searchQuery
        let viewingTrash = isViewingTrash
        if cachedFilteredRev != rev || cachedFilteredQuery != query || cachedFilteredTrash != viewingTrash {
            let pool = viewingTrash ? trashedNotes : activeNotes
            cachedFilteredNotes = pool
                .filter { $0.matches(query: query) }
                .sorted { lhs, rhs in
                    if viewingTrash {
                        return (lhs.deletedAt ?? .distantPast) > (rhs.deletedAt ?? .distantPast)
                    }
                    if lhs.isPinned != rhs.isPinned {
                        return lhs.isPinned && !rhs.isPinned
                    }
                    return lhs.updatedAt > rhs.updatedAt
                }
            cachedFilteredRev = rev
            cachedFilteredQuery = query
            cachedFilteredTrash = viewingTrash
        }
        return cachedFilteredNotes
    }

    public var selectedNoteIndex: Int? {
        guard let selectedNoteID else { return nil }
        return notes.firstIndex(where: { $0.id == selectedNoteID })
    }

    public var selectedNote: NoteItem? {
        guard let idx = selectedNoteIndex else { return nil }
        return notes[idx]
    }

    /// Best-matching secret in the active note for Quick-Paste (`⏎`).
    public var quickPasteTargetSecret: SecretEntry? {
        guard let note = selectedNote else { return nil }
        return note.bestMatchingSecret(for: searchQuery)
    }

    /// Memoized set of masked secret IDs reused across 2+ distinct notes (O(1) on repeat reads).
    public var reusedSecretIDs: Set<UUID> {
        let rev = vaultRevision
        if cachedReusedSecretIDsRev != rev {
            cachedReusedSecretIDs = VaultHygiene.reusedSecretIDs(in: notes)
            cachedReusedSecretIDsRev = rev
        }
        return cachedReusedSecretIDs
    }

    public func noteHasReusedSecret(_ note: NoteItem, reusedSet: Set<UUID>? = nil) -> Bool {
        let lookup = reusedSet ?? reusedSecretIDs
        return note.secrets.contains { lookup.contains($0.id) }
    }

    // MARK: - Vault Lifecycle

    public func loadVaultIfNeeded() {
        guard !hasLoadedVault else { return }
        if protectionMode == .passphrase && sessionKey == nil {
            isLocked = true
            return
        }
        do {
            var document = try vaultStore.loadOrInitialize()
            let purged = document.purgeExpiredTrash(retentionDays: 30)
            notes = document.notes
            quickLaunchItems = document.quickLaunchItems
            purgedNoteIDs = document.purgedNoteIDs
            currentVaultHeader = try? vaultStore.inspectCurrentHeader()
            syncGuard.recordKnownDiskState(for: vaultStore.vaultURL)
            noteSyncConflict(store: vaultStore, document: makeDocument(), session: nil)
            selectedNoteID = filteredNotes.first?.id
            hasLoadedVault = true
            captureSecretBaselines()
            vaultError = nil
            unlockError = nil
            if purged > 0 { scheduleSave() }
            startVaultFileWatcher()
            refreshEndpointHealth()
        } catch VaultStoreError.requiresMasterPassphrase {
            protectionMode = .passphrase
            isLocked = true
        } catch {
            vaultError = error.localizedDescription
        }
    }

    public func handlePanelWillShow() {
        isSystemDarkMode = Self.detectSystemDarkMode()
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
        isRecordingHotKey = false
        probeTask?.cancel()
        lastHiddenDate = Date()
        hiddenLockTask?.cancel()
        let timeout = settings.autoLock.rawValue
        if isLockAvailable && (timeout == 0 || settings.autoLock == .immediately) {
            lockNow()
        } else if isLockAvailable && timeout > 0 {
            hiddenLockTask = Task { @MainActor [weak self] in
                try? await Task.sleep(for: .seconds(timeout))
                guard !Task.isCancelled, let self, !self.isLocked, self.isLockAvailable else { return }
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

    public func enableMasterPassphrase(_ passphrase: String, keyfileData: Data? = nil) -> Bool {
        let trimmed = passphrase.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.count >= 6 else {
            vaultError = "Master password must be at least 6 characters."
            return false
        }
        loadVaultIfNeeded()
        do {
            let effectiveKeyfile = keyfileData ?? selectedKeyfileData
            let newSession = try vaultStore.enablePassphraseProtection(
                passphrase,
                document: makeDocument(),
                kdf: .argon2id,
                keyfileData: effectiveKeyfile
            )
            sessionKey = newSession
            currentVaultHeader = newSession.header
            protectionMode = .passphrase
            syncGuard.recordKnownDiskState(for: vaultStore.vaultURL)
            vaultError = nil
            return true
        } catch {
            vaultError = error.localizedDescription
            return false
        }
    }

    public func disableMasterPassphrase() -> Bool {
        guard hasLoadedVault else { return false }
        do {
            try vaultStore.disablePassphraseProtection(
                document: makeDocument()
            )
            sessionKey?.wipe()
            sessionKey = nil
            currentVaultHeader = try? vaultStore.inspectCurrentHeader()
            protectionMode = .keychain
            syncGuard.recordKnownDiskState(for: vaultStore.vaultURL)
            vaultError = nil
            return true
        } catch {
            vaultError = error.localizedDescription
            return false
        }
    }

    public func loadKeyfile(from url: URL) throws {
        let data = try Data(contentsOf: url)
        selectedKeyfileData = data
        selectedKeyfileName = url.lastPathComponent
    }

    public func generateAndSaveKeyfile(to url: URL) throws {
        let data = try VaultCrypto().generateKeyfileData()
        try data.write(to: url, options: [.atomic])
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
        selectedKeyfileData = data
        selectedKeyfileName = url.lastPathComponent
    }

    public func clearKeyfile() {
        selectedKeyfileData = nil
        selectedKeyfileName = nil
    }

    public var healthReport: VaultHealthReport {
        let rev = vaultRevision
        if let cached = cachedHealthReport, cachedHealthReportRev == rev {
            return cached
        }
        let report = VaultHealthAuditor.audit(notes: notes, header: sessionKey?.header ?? currentVaultHeader)
        cachedHealthReport = report
        cachedHealthReportRev = rev
        return report
    }

    public func exportTravelVault(
        to url: URL,
        selectedFolders: Set<String>,
        passphrase: String,
        includeQuickLaunch: Bool = false
    ) throws {
        flushSave()
        let doc = makeDocument()
        let data = try vaultStore.exportTravelVault(
            from: doc,
            selectedFolders: selectedFolders,
            passphrase: passphrase,
            includeQuickLaunch: includeQuickLaunch
        )
        try data.write(to: url, options: [.atomic])
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
    }

    @discardableResult
    public func importQR2FA(decodedPayload: String, into noteID: UUID) -> Bool {
        let entry = SecretEntry(label: "2FA (TOTP)", value: decodedPayload.trimmingCharacters(in: .whitespacesAndNewlines), isMaskedByDefault: true)
        guard TOTPGenerator.configuration(for: entry) != nil else {
            vaultError = "QR code does not contain a valid otpauth://totp or Base32 seed."
            return false
        }
        updateNote(id: noteID) { note in
            note.secrets.append(entry)
        }
        vaultError = nil
        showSmartSortBanner("Imported 2FA (TOTP) seed from QR code")
        flushSave()
        return true
    }

    // MARK: - Encrypted Backups & CLI Companion

    public var cliExecutablePath: String {
        let bundled = Bundle.main.bundleURL.appendingPathComponent("Contents/MacOS/nook-cli").path
        if FileManager.default.isExecutableFile(atPath: bundled) {
            return bundled
        }
        let adjacent = URL(fileURLWithPath: CommandLine.arguments[0])
            .deletingLastPathComponent()
            .appendingPathComponent("nook-cli")
            .path
        return adjacent
    }

    public func copyCLIRunExample() {
        let sampleFolder = allFolderNames.first ?? "wealthclaw"
        let quotedFolder = sampleFolder.contains(" ") ? "\"\(sampleFolder)\"" : sampleFolder
        let cmd = "\"\(cliExecutablePath)\" env \(quotedFolder) -- env"
        clipboardManager.copySecret(cmd, label: "nook CLI command", clearAfter: .off)
    }

    public func copyCLIPathExport() {
        let binDir = (cliExecutablePath as NSString).deletingLastPathComponent
        let exportLine = "export PATH=\"\(binDir):$PATH\""
        clipboardManager.copySecret(exportLine, label: "CLI PATH snippet", clearAfter: .off)
    }

    public func exportEncryptedBackup(to url: URL, passphrase: String) throws {
        flushSave()
        let doc = makeDocument()
        let data = try vaultStore.exportEncryptedBackup(document: doc, passphrase: passphrase)
        try data.write(to: url, options: [.atomic])
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
    }

    public func importEncryptedBackup(from url: URL, passphrase: String, replaceExisting: Bool) throws -> String {
        let data = try Data(contentsOf: url)
        let imported = try vaultStore.importEncryptedBackup(from: data, passphrase: passphrase)

        if replaceExisting {
            notes = imported.notes
            quickLaunchItems = imported.quickLaunchItems
            purgedNoteIDs = imported.purgedNoteIDs
            selectedNoteID = filteredNotes.first?.id
            captureSecretBaselines()
            flushSave()
            refreshEndpointHealth()
            return "Restored \(imported.notes.count) notes and \(imported.quickLaunchItems.count) endpoints."
        } else {
            let summary = VaultStore.mergeBackup(current: makeDocument(), imported: imported)
            notes = summary.document.notes
            quickLaunchItems = summary.document.quickLaunchItems
            purgedNoteIDs = summary.document.purgedNoteIDs
            if selectedNoteID == nil {
                selectedNoteID = filteredNotes.first?.id
            }
            captureSecretBaselines()
            flushSave()
            refreshEndpointHealth()
            return "Merged \(summary.addedNotes) new notes, \(summary.updatedNotes) updated, and \(summary.addedEndpoints) endpoints."
        }
    }

    // MARK: - Keyboard Quick-Paste (`Search -> Return`)

    public func updateSearchQuery(_ newValue: String) {
        searchQuery = newValue
        let matches = filteredNotes
        if let current = selectedNoteID, matches.contains(where: { $0.id == current }) {
            return
        }
        selectedNoteID = matches.first?.id
    }

    public func performQuickPasteFromSearch(keepOpen: Bool = false) {
        guard !isLocked else { return }
        if selectedNote == nil {
            selectedNoteID = filteredNotes.first?.id
        }
        guard let note = selectedNote else { return }

        if let secret = note.bestMatchingSecret(for: searchQuery) {
            copySecret(secret)
        } else {
            let trimmedBody = note.body.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !trimmedBody.isEmpty else { return }
            clipboardManager.copySecret(
                trimmedBody,
                label: note.title.isEmpty ? "Note" : note.title,
                clearAfter: settings.clipboardClear
            )
        }

        if settings.quickPasteAutoDismiss && !keepOpen {
            searchQuery = ""
            onRequestDismissAndReturnFocus?()
        }
    }

    // MARK: - Note & Secret CRUD

    public func selectNote(_ id: UUID) {
        flushSave()
        selectedNoteID = id
        revealedSecretIDs.removeAll()
        captureSecretBaselines()
    }

    public func stepSelection(delta: Int) {
        let list = filteredNotes
        guard !list.isEmpty else { return }
        if let currentID = selectedNoteID,
           let idx = list.firstIndex(where: { $0.id == currentID }) {
            let nextIdx = max(0, min(list.count - 1, idx + delta))
            selectNote(list[nextIdx].id)
        } else {
            selectNote(list[0].id)
        }
    }

    public func createNewNote(inFolder folder: String? = nil) {
        if isLocked { return }
        let now = Date()
        let templateCategory = pendingTemplateCategory
        pendingTemplateCategory = nil
        var newNote = NoteItem(
            title: "New Note",
            folder: folder,
            mode: .basic,
            category: templateCategory ?? .note,
            body: "",
            secrets: [],
            isPinned: false,
            createdAt: now,
            updatedAt: now
        )
        if templateCategory != nil {
            newNote.secrets = DevCryptoToolkit.starterSecrets(for: newNote.category)
        }
        notes.insert(newNote, at: 0)
        if let folder = newNote.normalizedFolder {
            collapsedFolders.remove(folder)
        }
        searchQuery = ""
        selectedNoteID = newNote.id
        revealedSecretIDs.removeAll()
        scheduleSave()
        onRequestFocusTitle?()
    }

    public func deleteNote(_ id: UUID) {
        if isViewingTrash {
            requestPermanentNoteDeletion(id)
            return
        }
        guard let idx = notes.firstIndex(where: { $0.id == id }) else { return }
        let title = notes[idx].title
        notes[idx].deletedAt = Date()
        notes[idx].isPinned = false
        notes[idx].updatedAt = Date()
        if selectedNoteID == id {
            selectedNoteID = filteredNotes.first?.id
        }
        scheduleSave()
        showSmartSortBanner("Moved \"\(title)\" to Trash (30-day recovery)")
    }

    public func restoreNoteFromTrash(_ id: UUID) {
        guard let idx = notes.firstIndex(where: { $0.id == id }) else { return }
        let title = notes[idx].title
        notes[idx].deletedAt = nil
        notes[idx].updatedAt = Date()
        if isViewingTrash {
            selectedNoteID = filteredNotes.first?.id
        }
        scheduleSave()
        showSmartSortBanner("Restored \"\(title)\" from Trash")
    }

    /// Stages an irreversible permanent deletion behind a typed confirmation (type the count).
    public func requestPermanentNoteDeletion(_ id: UUID) {
        guard let note = notes.first(where: { $0.id == id }) else { return }
        let title = note.title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? "Untitled Note" : note.title
        pendingDeletion = DeletionState(
            title: "Permanently Delete \"\(title)\"?",
            message: "This note and its secrets will be removed from the vault forever. Trash recovery does not apply.",
            requiredText: "DELETE",
            confirmLabel: "Delete Forever"
        ) { [weak self] in
            guard let self else { return }
            self.notes.removeAll { $0.id == id }
            self.purgedNoteIDs.append(id)
            self.baselineNoteSnapshots.removeValue(forKey: id)
            if self.selectedNoteID == id {
                self.selectedNoteID = self.filteredNotes.first?.id
            }
            self.scheduleSave()
            self.showSmartSortBanner("Permanently deleted \"\(title)\"")
        }
    }

    /// Stages emptying the trash behind a typed confirmation (type the note count).
    public func requestEmptyTrashConfirmation() {
        let count = trashedNotes.count
        guard count > 0 else { return }
        let trashedIDs = Set(trashedNotes.map(\.id))
        pendingDeletion = DeletionState(
            title: "Permanently Delete \(count) Trashed Note\(count == 1 ? "" : "s")?",
            message: "Emptying the trash erases these notes and all their secrets from the encrypted vault file forever.",
            requiredText: "\(count)",
            confirmLabel: "Empty Trash"
        ) { [weak self] in
            guard let self else { return }
            self.notes.removeAll { $0.isTrashed }
            for id in trashedIDs where !self.purgedNoteIDs.contains(id) {
                self.purgedNoteIDs.append(id)
            }
            for id in trashedIDs { self.baselineNoteSnapshots.removeValue(forKey: id) }
            if let sel = self.selectedNoteID, trashedIDs.contains(sel) {
                self.selectedNoteID = self.filteredNotes.first?.id
            }
            self.isViewingTrash = false
            self.flushSave()
            self.showSmartSortBanner("Permanently emptied \(count) trashed note(s)")
        }
    }

    public func cancelPendingDeletion() {
        pendingDeletion = nil
    }

    public func restoreRevision(_ revision: NoteRevision, for noteID: UUID) {
        guard let idx = notes.firstIndex(where: { $0.id == noteID }) else { return }
        notes[idx].restoreRevision(revision)
        baselineNoteSnapshots[noteID] = (notes[idx].title, notes[idx].body, notes[idx].folder)
        flushSave()
        showSmartSortBanner("Restored previous note revision")
    }

    public func togglePinNote(_ id: UUID) {
        guard let idx = notes.firstIndex(where: { $0.id == id }) else { return }
        notes[idx].isPinned.toggle()
        notes[idx].updatedAt = Date()
        scheduleSave()
    }

    public func updateNote(id: UUID, mutate: (inout NoteItem) -> Void) {
        guard let idx = notes.firstIndex(where: { $0.id == id }) else { return }
        mutate(&notes[idx])
        notes[idx].updatedAt = Date()
        scheduleSave()
    }

    public func updateSecret(_ secretID: UUID, in noteID: UUID, mutate: (inout SecretEntry) -> Void) {
        updateNote(id: noteID) { note in
            if let idx = note.secrets.firstIndex(where: { $0.id == secretID }) {
                mutate(&note.secrets[idx])
            }
        }
    }

    public func addSecretRow(to noteID: UUID) {
        let entry = SecretEntry(label: "Secret", value: "", isMaskedByDefault: false)
        revealedSecretIDs.insert(entry.id)
        updateNote(id: noteID) { note in
            note.secrets.append(entry)
        }
    }

    public func addTOTPSecretRow(to noteID: UUID) {
        let entry = SecretEntry(label: "2FA (TOTP)", value: "", isMaskedByDefault: true)
        revealedSecretIDs.insert(entry.id)
        updateNote(id: noteID) { note in
            note.secrets.append(entry)
        }
    }

    public func removeSecretRow(_ secretID: UUID, from noteID: UUID) {
        revealedSecretIDs.remove(secretID)
        baselineSecretValues.removeValue(forKey: secretID)
        updateNote(id: noteID) { note in
            note.secrets.removeAll { $0.id == secretID }
        }
    }

    public func generateSecret(for secretID: UUID, in noteID: UUID) {
        let generated = VaultStore.generateRandomSecret(length: 24, includeSymbols: true)
        revealedSecretIDs.insert(secretID)
        updateSecret(secretID, in: noteID) { entry in
            let previous = entry.value
            entry.value = generated
            entry.recordRotation(previousValue: previous)
        }
        baselineSecretValues[secretID] = generated
        flushSave()
    }

    public func setSecretExpiry(_ date: Date?, for secretID: UUID, in noteID: UUID) {
        updateSecret(secretID, in: noteID) { entry in
            entry.expiresAt = date
        }
        flushSave()
    }

    public func restorePreviousSecretValue(_ historyItem: SecretHistoryItem, for secretID: UUID, in noteID: UUID) {
        updateSecret(secretID, in: noteID) { entry in
            let current = entry.value
            entry.value = historyItem.value
            entry.recordRotation(previousValue: current)
        }
        baselineSecretValues[secretID] = historyItem.value
        flushSave()
        clipboardManager.copySecret(
            historyItem.value,
            label: "Restored secret",
            clearAfter: settings.clipboardClear
        )
    }

    public func clearSecretHistory(for secretID: UUID, in noteID: UUID) {
        updateSecret(secretID, in: noteID) { entry in
            entry.previousValues.removeAll()
        }
        flushSave()
    }

    public func copyRawValue(_ value: String, label: String) {
        guard !value.isEmpty else { return }
        clipboardManager.copySecret(value, label: label, clearAfter: settings.clipboardClear)
    }

    public func isSecretRevealed(_ entry: SecretEntry) -> Bool {
        if !entry.isMaskedByDefault {
            return true
        }
        return revealedSecretIDs.contains(entry.id)
    }

    public func toggleSecretVisibility(_ entry: SecretEntry, in noteID: UUID) {
        if entry.isMaskedByDefault {
            if revealedSecretIDs.contains(entry.id) {
                revealedSecretIDs.remove(entry.id)
            } else {
                revealedSecretIDs.insert(entry.id)
            }
        } else {
            updateSecret(entry.id, in: noteID) { $0.isMaskedByDefault = true }
            revealedSecretIDs.remove(entry.id)
        }
    }

    /// Copies a secret row; if the row is a TOTP seed, copies its live 6-digit code.
    public func copySecret(_ entry: SecretEntry, forceRawSeed: Bool = false) {
        guard !entry.value.isEmpty else { return }
        let cleanLabel = entry.label.isEmpty ? "Secret" : entry.label
        if !forceRawSeed, let totp = TOTPGenerator.snapshot(for: entry) {
            clipboardManager.copySecret(
                totp.code,
                label: "\(cleanLabel) code",
                clearAfter: settings.clipboardClear
            )
            return
        }
        clipboardManager.copySecret(
            entry.value,
            label: cleanLabel,
            clearAfter: settings.clipboardClear
        )
    }

    public func copyPrimarySecretOfSelectedNote() {
        guard let target = quickPasteTargetSecret else { return }
        copySecret(target)
    }

    public func copyTOTPOfSelectedNote() {
        guard let note = selectedNote,
              let totpEntry = note.secrets.first(where: { TOTPGenerator.snapshot(for: $0) != nil }) else {
            return
        }
        copySecret(totpEntry)
    }

    private func captureSecretBaselines() {
        var map: [UUID: String] = [:]
        var noteSnaps: [UUID: (title: String, body: String, folder: String?)] = [:]
        for note in notes {
            noteSnaps[note.id] = (note.title, note.body, note.folder)
            for entry in note.secrets {
                let trimmed = entry.value.trimmingCharacters(in: .whitespacesAndNewlines)
                if !trimmed.isEmpty {
                    map[entry.id] = entry.value
                }
            }
        }
        baselineSecretValues = map
        baselineNoteSnapshots = noteSnaps
    }

    private func commitPendingSecretRotations() {
        for nIdx in notes.indices {
            let noteID = notes[nIdx].id
            if let snap = baselineNoteSnapshots[noteID],
               (snap.title != notes[nIdx].title || snap.body != notes[nIdx].body) {
                let prevBodyTrim = snap.body.trimmingCharacters(in: .whitespacesAndNewlines)
                let curBodyTrim = notes[nIdx].body.trimmingCharacters(in: .whitespacesAndNewlines)
                if !prevBodyTrim.isEmpty || (snap.title != "New Note" && snap.title != "Untitled Note" && snap.title != notes[nIdx].title) {
                    if abs(prevBodyTrim.count - curBodyTrim.count) >= 4 || snap.title != notes[nIdx].title {
                        notes[nIdx].recordRevision(previousTitle: snap.title, previousBody: snap.body, previousFolder: snap.folder)
                    }
                }
            }
            baselineNoteSnapshots[noteID] = (notes[nIdx].title, notes[nIdx].body, notes[nIdx].folder)

            for sIdx in notes[nIdx].secrets.indices {
                let id = notes[nIdx].secrets[sIdx].id
                let current = notes[nIdx].secrets[sIdx].value
                let trimmedCurrent = current.trimmingCharacters(in: .whitespacesAndNewlines)
                if let baseline = baselineSecretValues[id],
                   !baseline.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
                   !trimmedCurrent.isEmpty,
                   baseline != current {
                    notes[nIdx].secrets[sIdx].recordRotation(previousValue: baseline)
                }
                if !trimmedCurrent.isEmpty {
                    baselineSecretValues[id] = current
                } else {
                    baselineSecretValues.removeValue(forKey: id)
                }
            }
        }
    }

    // MARK: - Folders & Smart File Creation

    public var allFolderNames: [String] {
        let rev = vaultRevision
        if cachedAllFolderNamesRev != rev {
            var seen = Set<String>()
            var result: [String] = []
            for note in activeNotes.sorted(by: { $0.updatedAt > $1.updatedAt }) {
                if let folder = note.normalizedFolder, seen.insert(folder).inserted {
                    result.append(folder)
                }
            }
            cachedAllFolderNames = result
            cachedAllFolderNamesRev = rev
        }
        return cachedAllFolderNames
    }

    public func isFolderCollapsed(_ folder: String) -> Bool {
        collapsedFolders.contains(folder)
    }

    public func toggleFolderCollapsed(_ folder: String) {
        if collapsedFolders.contains(folder) {
            collapsedFolders.remove(folder)
        } else {
            collapsedFolders.insert(folder)
        }
    }

    public func renameFolder(from oldName: String, to newName: String) {
        let trimmed = newName.trimmingCharacters(in: .whitespacesAndNewlines)
        let target: String? = trimmed.isEmpty ? nil : trimmed
        for idx in notes.indices where notes[idx].normalizedFolder == oldName {
            notes[idx].folder = target
            notes[idx].updatedAt = Date()
        }
        if collapsedFolders.remove(oldName) != nil, let target {
            collapsedFolders.insert(target)
        }
        scheduleSave()
    }

    public func deleteFolder(_ folder: String) {
        let now = Date()
        var moved = 0
        var trashedTitles: [(String, UUID)] = []
        for idx in notes.indices where !notes[idx].isTrashed && notes[idx].normalizedFolder == folder {
            notes[idx].deletedAt = now
            notes[idx].isPinned = false
            notes[idx].updatedAt = now
            trashedTitles.append((notes[idx].title, notes[idx].id))
            moved += 1
        }
        collapsedFolders.remove(folder)
        if let selected = selectedNoteID, !filteredNotes.contains(where: { $0.id == selected }) {
            selectedNoteID = filteredNotes.first?.id
        }
        scheduleSave()
        if moved > 0 {
            smartSortUndoSnapshot = SmartSortUndoSnapshot(
                previousNote: nil,
                createdNoteIDs: [],
                folderName: folder,
                trashedNoteIDs: trashedTitles
            )
            showSmartSortBanner("Moved \(moved) note(s) from '\(folder)' to Trash")
        }
    }

    public func copyNoteAsDotEnv(_ note: NoteItem) {
        let lines = note.asDotEnvLines(includeEmpty: false)
        guard !lines.isEmpty else { return }
        clipboardManager.copySecret(
            lines,
            label: "\(note.title) .env",
            clearAfter: settings.clipboardClear
        )
    }

    public func copyNoteExport(
        _ note: NoteItem,
        format: NoteExportFormat,
        redactSecrets: Bool = false
    ) {
        let rendered = NoteExporter.render(note, format: format, redactSecrets: redactSecrets)
        let hasSensitiveData = !redactSecrets && note.secrets.contains { $0.isMaskedByDefault && !$0.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
        clipboardManager.copySecret(
            rendered,
            label: "\(note.title) (.\(format.fileExtension))",
            clearAfter: hasSensitiveData ? settings.clipboardClear : .off
        )
    }

    public func exportNote(
        _ note: NoteItem,
        to url: URL,
        format: NoteExportFormat,
        redactSecrets: Bool = false
    ) throws {
        let rendered = NoteExporter.render(note, format: format, redactSecrets: redactSecrets)
        guard let data = rendered.data(using: .utf8) else {
            throw CocoaError(.fileWriteInapplicableStringEncoding)
        }
        try data.write(to: url, options: [.atomic])
        if !redactSecrets && !note.secrets.isEmpty {
            try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
        }
        let suffix = redactSecrets ? " (redacted)" : ""
        showSmartSortBanner("Exported \"\(url.lastPathComponent)\"\(suffix)")
        vaultError = nil
    }

    public func presentExportNoteDialog(
        for note: NoteItem,
        format: NoteExportFormat,
        redactSecrets: Bool = false
    ) {
        let panel = NSSavePanel()
        panel.title = "Export Note as \(format.displayName)"
        panel.nameFieldStringValue = NoteExporter.suggestedFilename(for: note, format: format, redacted: redactSecrets)
        panel.canCreateDirectories = true
        panel.isExtensionHidden = false
        if format == .markdown, let mdType = UTType(filenameExtension: "md") {
            panel.allowedContentTypes = [mdType, .plainText]
        } else {
            panel.allowedContentTypes = [.plainText]
        }

        isPresentingFileDialog = true
        let response = panel.runModal()
        isPresentingFileDialog = false

        guard response == .OK, let url = panel.url else { return }
        do {
            try exportNote(note, to: url, format: format, redactSecrets: redactSecrets)
        } catch {
            vaultError = error.localizedDescription
        }
    }

    public func copyFolderAsDotEnv(_ folder: String) {
        let folderNotes = notes
            .filter { $0.normalizedFolder == folder }
            .sorted { $0.updatedAt > $1.updatedAt }
        let blocks = folderNotes.compactMap { note -> String? in
            let lines = note.asDotEnvLines(includeEmpty: false)
            guard !lines.isEmpty else { return nil }
            return "# \(note.title)\n\(lines)"
        }
        let combined = blocks.joined(separator: "\n\n")
        guard !combined.isEmpty else { return }
        clipboardManager.copySecret(
            combined,
            label: "\(folder) .env",
            clearAfter: settings.clipboardClear
        )
    }

    public func effectiveFolderName(for note: NoteItem) -> String {
        let trimmedTitle = note.title.trimmingCharacters(in: .whitespacesAndNewlines)
        let genericTitles: Set<String> = ["", "New Note", "Untitled Note"]
        if !genericTitles.contains(trimmedTitle) {
            return trimmedTitle
        }
        return note.normalizedFolder ?? "Imported Credentials"
    }

    public func setNoteMode(_ mode: NoteMode, for noteID: UUID) {
        guard let idx = notes.firstIndex(where: { $0.id == noteID }) else { return }
        notes[idx].mode = mode
        notes[idx].updatedAt = Date()
        scheduleSave()

        if mode == .credentialPaste {
            let note = notes[idx]
            if SmartVaultParser.looksLikeAutoSortable(note.body, minAssignmentCount: 2) {
                smartCreateFromNote(note, rawText: note.body)
            }
        }
    }

    /// Updates note body; when `Credential Paste` mode is active, auto-sorts pasted credentials into a folder.
    public func handleNoteBodyEdited(noteID: UUID, newBody: String) {
        guard let idx = notes.firstIndex(where: { $0.id == noteID }) else { return }
        let existing = notes[idx]
        let previousBody = existing.body

        notes[idx].body = newBody
        notes[idx].updatedAt = Date()
        scheduleSave()

        // Basic mode stays strictly plain text with zero automatic formatting or sorting.
        guard existing.mode == .credentialPaste else { return }

        let addedLength = newBody.count - previousBody.count
        guard addedLength >= 10,
              SmartVaultParser.looksLikeAutoSortable(newBody, minAssignmentCount: 2) else {
            return
        }

        smartCreateFromNote(notes[idx], rawText: newBody)
    }

    public func sortNoteNow(_ noteID: UUID) {
        guard let note = notes.first(where: { $0.id == noteID }) else { return }
        smartCreateFromNote(note, rawText: note.body)
    }

    private func smartCreateFromNote(_ note: NoteItem, rawText: String) {
        let targetFolder = effectiveFolderName(for: note)
        _ = smartCreateFromPaste(
            rawText,
            folderName: targetFolder,
            includeEmptyGroups: smartSortIncludeEmptyGroups,
            replacingNote: note
        )
    }

    @discardableResult
    public func smartCreateFromPaste(
        _ rawText: String,
        folderName: String,
        includeEmptyGroups: Bool = true,
        replacingNote: NoteItem? = nil
    ) -> SmartParsePreview {
        let preview = SmartVaultParser.parse(
            rawText,
            folderName: folderName,
            includeEmptyGroups: includeEmptyGroups
        )
        guard !preview.notes.isEmpty else { return preview }

        if let replacingNote {
            notes.removeAll { $0.id == replacingNote.id }
        }

        notes.insert(contentsOf: preview.notes, at: 0)
        collapsedFolders.remove(preview.folderName)
        searchQuery = ""
        selectedNoteID = preview.notes.first?.id
        revealedSecretIDs.removeAll()
        isSmartImportPresented = false
        captureSecretBaselines()
        scheduleSave()

        smartSortUndoSnapshot = SmartSortUndoSnapshot(
            previousNote: replacingNote,
            createdNoteIDs: preview.notes.map(\.id),
            folderName: preview.folderName
        )
        showSmartSortBanner("Sorted \(preview.notes.count) notes into '\(preview.folderName)'")
        return preview
    }

    public func openSmartImport(mode: SmartImportMode = .paste) {
        guard !isLocked else { return }
        isSettingsPresented = false
        if isSmartImportPresented && smartImportMode == mode {
            isSmartImportPresented = false
        } else {
            smartImportMode = mode
            isSmartImportPresented = true
        }
    }

    public func importDirectoryScanNotes(_ scannedNotes: [NoteItem], folderName: String) {
        guard !scannedNotes.isEmpty else { return }
        let trimmedFolder = folderName.trimmingCharacters(in: .whitespacesAndNewlines)
        let targetFolder = trimmedFolder.isEmpty ? "Scanned Folder" : trimmedFolder

        // Existing (non-trashed) cards already in this folder, keyed by (title, trimmed secret value set)
        // — the same value-based identity `VaultHygiene` uses for duplicate-secret detection.
        var existingIndex: [String: Int] = [:]
        for (idx, note) in notes.enumerated() where !note.isTrashed && note.normalizedFolder == targetFolder {
            let valueKey = note.secrets
                .map { $0.value.trimmingCharacters(in: .whitespacesAndNewlines) }
                .filter { !$0.isEmpty }
                .sorted()
                .joined(separator: "\n")
            existingIndex["\(note.title.lowercased())||\(valueKey)"] = idx
        }

        var toInsert: [NoteItem] = []
        var updatedCount = 0
        var skippedCount = 0
        func valueKey(for note: NoteItem) -> String {
            note.secrets
                .map { $0.value.trimmingCharacters(in: .whitespacesAndNewlines) }
                .filter { !$0.isEmpty }
                .sorted()
                .joined(separator: "\n")
        }
        func identityKey(title: String, values: String) -> String {
            "\(title.lowercased())||\(values)"
        }

        for scanItem in scannedNotes {
            var prepared = scanItem
            prepared.folder = targetFolder
            let key = identityKey(title: prepared.title, values: valueKey(for: prepared))

            if let existingIdx = existingIndex[key] {
                // Update in place: pull in any newly discovered secrets, keep note identity.
                for secret in prepared.secrets
                where !notes[existingIdx].secrets.contains(where: { $0.label == secret.label && $0.value == secret.value }) {
                    notes[existingIdx].secrets.append(secret)
                }
                notes[existingIdx].updatedAt = Date()
                updatedCount += 1
            } else if let localIdx = toInsert.firstIndex(where: { identityKey(title: $0.title, values: valueKey(for: $0)) == key }) {
                // Duplicate within the same scan batch: merge into the staged card instead of adding another.
                for secret in prepared.secrets
                where !toInsert[localIdx].secrets.contains(where: { $0.label == secret.label && $0.value == secret.value }) {
                    toInsert[localIdx].secrets.append(secret)
                }
                skippedCount += 1
            } else {
                toInsert.append(prepared)
            }
        }
        let insertedCount = toInsert.count

        if !toInsert.isEmpty {
            notes.insert(contentsOf: toInsert, at: 0)
        }
        collapsedFolders.remove(targetFolder)
        searchQuery = ""
        if insertedCount > 0 {
            selectedNoteID = toInsert.first?.id
        }
        revealedSecretIDs.removeAll()
        isSmartImportPresented = false
        captureSecretBaselines()
        scheduleSave()

        let keyCount = toInsert.reduce(0) { $0 + $1.secrets.count }
        smartSortUndoSnapshot = SmartSortUndoSnapshot(
            previousNote: nil,
            createdNoteIDs: toInsert.map(\.id),
            folderName: targetFolder
        )
        var summary = "Imported \(insertedCount) card(s) (\(keyCount) keys) into '\(targetFolder)'"
        if updatedCount > 0 {
            summary += " · updated \(updatedCount) existing"
        }
        if skippedCount > 0 {
            summary += " · skipped \(skippedCount) duplicate(s)"
        }
        showSmartSortBanner(summary)
    }

    public func undoLastSmartSort() {
        guard let snapshot = smartSortUndoSnapshot else { return }
        let createdSet = Set(snapshot.createdNoteIDs)
        notes.removeAll { createdSet.contains($0.id) }

        // Restore notes trashed by a folder deletion (folder delete → Undo → notes return).
        if !snapshot.trashedNoteIDs.isEmpty {
            let restoredIDs = Set(snapshot.trashedNoteIDs.map(\.1))
            let folder = snapshot.folderName
            for idx in notes.indices where restoredIDs.contains(notes[idx].id) {
                notes[idx].deletedAt = nil
                notes[idx].updatedAt = Date()
            }
            if !restoredIDs.isEmpty {
                collapsedFolders.remove(folder)
            }
        }

        if var restored = snapshot.previousNote {
            restored.mode = .basic
            notes.insert(restored, at: 0)
            selectedNoteID = restored.id
        } else {
            selectedNoteID = filteredNotes.first?.id
        }

        smartSortUndoSnapshot = nil
        smartSortBanner = nil
        smartBannerTask?.cancel()
        captureSecretBaselines()
        scheduleSave()
    }

    public func dismissSmartSortBanner() {
        smartBannerTask?.cancel()
        smartSortBanner = nil
        smartSortUndoSnapshot = nil
    }

    private func showSmartSortBanner(_ message: String) {
        smartBannerTask?.cancel()
        smartSortBanner = message
        smartBannerTask = Task { @MainActor [weak self] in
            try? await Task.sleep(for: .seconds(8))
            guard !Task.isCancelled else { return }
            self?.smartSortBanner = nil
            self?.smartSortUndoSnapshot = nil
        }
    }

    // MARK: - Settings & Hotkey

    public func updateTheme(_ theme: PastelTheme) {
        settings.theme = theme
        if let idx = settings.vaultProfiles.firstIndex(where: { $0.id == activeProfile.id }),
           settings.vaultProfiles[idx].theme != nil {
            settings.vaultProfiles[idx].theme = theme
        }
        persistSettings()
    }

    public func toggleLightDarkTheme() {
        let current = effectiveTheme
        let toggled = current.isDark ? current.lightCounterpart : current.darkCounterpart
        settings.followSystemAppearance = false
        updateTheme(toggled)
    }

    // MARK: - Multi-Vault Workspace Profiles ("Nook Pallets")

    public func switchProfile(_ profile: VaultProfile) {
        guard profile.id != activeProfile.id else { return }
        flushSave()
        probeTask?.cancel()
        probeTask = nil

        settings.activeProfileID = profile.id
        persistSettings()

        // Wipe in-memory vault state before loading target pallet
        notes = []
        quickLaunchItems = []
        endpointStatuses.removeAll()
        revealedSecretIDs.removeAll()
        baselineSecretValues.removeAll()
        baselineNoteSnapshots.removeAll()
        breachFindings = []
        breachCheckError = nil
        selectedNoteID = nil
        searchQuery = ""
        isViewingTrash = false
        isSettingsPresented = false
        isSmartImportPresented = false
        isSecurityHealthPresented = false
        stopVaultFileWatcher()
        sessionKey?.wipe()
        sessionKey = nil
        selectedKeyfileData = nil
        selectedKeyfileName = nil
        hasLoadedVault = false
        unlockError = nil
        vaultError = nil

        vaultStore = Self.makeVaultStore(for: profile)
        syncGuard = VaultSyncGuard()

        let detectedHeader = try? vaultStore.inspectCurrentHeader()
        currentVaultHeader = detectedHeader
        protectionMode = detectedHeader?.protection ?? .keychain
        isLocked = (protectionMode == .passphrase) || settings.requireBiometricUnlock

        if !isLocked {
            loadVaultIfNeeded()
        }
        showSmartSortBanner("Switched to \(profile.icon) \(profile.name) pallet")
    }

    @discardableResult
    public func createProfile(name: String, icon: String = "🎨", theme: PastelTheme? = nil) -> VaultProfile {
        let cleanName = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let finalName = cleanName.isEmpty ? "Pallet \(settings.vaultProfiles.count + 1)" : cleanName
        let id = UUID()
        let palletDir = Self.palletsDirectoryURL()
        try? FileManager.default.createDirectory(at: palletDir, withIntermediateDirectories: true)
        let vaultFile = palletDir.appendingPathComponent("\(id.uuidString).nook")
        let profile = VaultProfile(id: id, name: finalName, vaultPath: vaultFile.path, theme: theme, icon: icon)
        settings.vaultProfiles.append(profile)
        persistSettings()
        switchProfile(profile)
        return profile
    }

    public func openExternalVaultProfile() {
        let panel = NSOpenPanel()
        panel.title = "Open Existing .nook Vault as Nook Pallet"
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false

        isPresentingFileDialog = true
        let response = panel.runModal()
        isPresentingFileDialog = false

        guard response == .OK, let url = panel.url else { return }
        if let existing = settings.vaultProfiles.first(where: { $0.vaultPath == url.path }) {
            switchProfile(existing)
            return
        }
        let stem = url.deletingPathExtension().lastPathComponent
        let profile = VaultProfile(
            name: stem.isEmpty ? "External Vault" : stem,
            vaultPath: url.path,
            theme: nil,
            icon: "🔐"
        )
        settings.vaultProfiles.append(profile)
        persistSettings()
        switchProfile(profile)
    }

    public func renameActiveProfile(to newName: String) {
        let clean = newName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !clean.isEmpty,
              let idx = settings.vaultProfiles.firstIndex(where: { $0.id == activeProfile.id }) else { return }
        settings.vaultProfiles[idx].name = clean
        persistSettings()
    }

    public func setProfileTheme(_ theme: PastelTheme?, for profileID: UUID) {
        guard let idx = settings.vaultProfiles.firstIndex(where: { $0.id == profileID }) else { return }
        settings.vaultProfiles[idx].theme = theme
        persistSettings()
    }

    public func removeProfile(_ profile: VaultProfile) {
        guard profile.id != VaultProfile.defaultPrimaryID, settings.vaultProfiles.count > 1 else { return }
        let wasActive = (profile.id == activeProfile.id)
        settings.vaultProfiles.removeAll { $0.id == profile.id }
        persistSettings()
        if wasActive, let fallback = settings.vaultProfiles.first {
            switchProfile(fallback)
        }
    }

    // MARK: - Encrypted File Attachments

    public func presentAttachFileDialog(for noteID: UUID) {
        let panel = NSOpenPanel()
        panel.title = "Attach Encrypted File or Certificate (max 5 MB)"
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = true

        isPresentingFileDialog = true
        let response = panel.runModal()
        isPresentingFileDialog = false

        guard response == .OK else { return }
        attachFiles(urls: panel.urls, to: noteID)
    }

    public func attachFiles(urls: [URL], to noteID: UUID) {
        var added = 0
        for url in urls {
            do {
                let data = try Data(contentsOf: url)
                let attachment = try NoteAttachment.create(filename: url.lastPathComponent, data: data)
                updateNote(id: noteID) { note in
                    note.attachments.append(attachment)
                }
                added += 1
            } catch {
                vaultError = error.localizedDescription
            }
        }
        if added > 0 {
            flushSave()
            showSmartSortBanner("Encrypted & attached \(added) file(s) inside vault")
        }
    }

    public func exportAttachment(_ attachment: NoteAttachment) {
        guard let data = attachment.decodedData() else {
            vaultError = "Could not decode attachment bytes."
            return
        }
        let panel = NSSavePanel()
        panel.title = "Save Decrypted Attachment"
        panel.nameFieldStringValue = attachment.filename
        panel.canCreateDirectories = true

        isPresentingFileDialog = true
        let response = panel.runModal()
        isPresentingFileDialog = false

        guard response == .OK, let url = panel.url else { return }
        do {
            try data.write(to: url, options: [.atomic])
            try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
            showSmartSortBanner("Saved attachment \"\(url.lastPathComponent)\"")
            vaultError = nil
        } catch {
            vaultError = error.localizedDescription
        }
    }

    public func copyAttachmentText(_ attachment: NoteAttachment) {
        guard let data = attachment.decodedData(),
              let text = String(data: data, encoding: .utf8) else {
            vaultError = "Attachment is binary — use Save to export it."
            return
        }
        clipboardManager.copySecret(text, label: attachment.filename, clearAfter: settings.clipboardClear)
    }

    public func removeAttachment(_ attachmentID: UUID, from noteID: UUID) {
        updateNote(id: noteID) { note in
            note.attachments.removeAll { $0.id == attachmentID }
        }
        flushSave()
    }

    // MARK: - Markdown Checklist Toggle & Auto-Type

    public func toggleChecklistItem(in noteID: UUID, lineIndex: Int) {
        updateNote(id: noteID) { note in
            note.body = MarkdownNoteRenderer.toggleChecklistItem(in: note.body, lineIndex: lineIndex)
        }
        flushSave()
    }

    public func setAutoTypeSequence(_ sequence: String?, for noteID: UUID) {
        let trimmed = sequence?.trimmingCharacters(in: .whitespacesAndNewlines)
        updateNote(id: noteID) { note in
            note.autoTypeSequence = (trimmed?.isEmpty == false) ? trimmed : nil
        }
        flushSave()
    }

    public func autoTypeNote(_ note: NoteItem) {
        guard let steps = AutoTypeSequenceParser.buildLoginSteps(for: note) else {
            vaultError = "No username/password or custom Auto-Type sequence configured on this note."
            return
        }
        guard MacAutoTypeService.ensureAccessibilityTrust(prompt: true) else {
            vaultError = "Grant Accessibility access in System Settings → Privacy & Security → Accessibility for Zero-Clipboard Auto-Type."
            return
        }
        onRequestDismissAndReturnFocus?()
        MacAutoTypeService.execute(steps: steps)
        showSmartSortBanner("Auto-Typed \"\(note.title)\" (zero clipboard)")
    }

    public func autoTypeSecret(_ entry: SecretEntry) {
        let payload: String
        if let totp = TOTPGenerator.snapshot(for: entry) {
            payload = totp.code
        } else {
            payload = entry.value
        }
        guard !payload.isEmpty else { return }
        guard MacAutoTypeService.ensureAccessibilityTrust(prompt: true) else {
            vaultError = "Grant Accessibility access in System Settings → Privacy & Security → Accessibility for Auto-Type."
            return
        }
        onRequestDismissAndReturnFocus?()
        MacAutoTypeService.execute(steps: [.text(payload)])
        showSmartSortBanner("Auto-Typed \(entry.label) (zero clipboard)")
    }

    // MARK: - Password Manager Importer, Bulk Folder Export, Recovery Sheet, .env Diff & Dev Toolkit

    public func importExternalVaultFile(at url: URL, targetFolder: String?) throws -> VaultImportResult {
        let result = try VaultImporter.importFile(at: url, targetFolder: targetFolder, existingNotes: activeNotes)
        guard !result.notes.isEmpty else { return result }
        notes.insert(contentsOf: result.notes, at: 0)
        for folder in Set(result.notes.compactMap(\.normalizedFolder)) {
            collapsedFolders.remove(folder)
        }
        searchQuery = ""
        selectedNoteID = result.notes.first?.id
        revealedSecretIDs.removeAll()
        captureSecretBaselines()
        flushSave()

        smartSortUndoSnapshot = SmartSortUndoSnapshot(
            previousNote: nil,
            createdNoteIDs: result.notes.map(\.id),
            folderName: result.notes.first?.normalizedFolder ?? result.detectedFormat.rawValue
        )
        showSmartSortBanner("Imported \(result.notes.count) card(s) from \(result.detectedFormat.rawValue) (\(result.skippedDuplicates) duplicate(s) skipped)")
        return result
    }

    public func presentExportFolderDialog(folder: String, format: FolderExportFormat, redactSecrets: Bool = false) {
        let panel = NSSavePanel()
        panel.title = "Export Folder '\(folder)' as \(format.displayName)"
        panel.nameFieldStringValue = NoteExporter.suggestedFolderFilename(folderName: folder, format: format, redacted: redactSecrets)
        panel.canCreateDirectories = true

        isPresentingFileDialog = true
        let response = panel.runModal()
        isPresentingFileDialog = false

        guard response == .OK, let url = panel.url else { return }
        let content = NoteExporter.renderFolderBundle(notes: activeNotes, folderName: folder, format: format, redactSecrets: redactSecrets)
        do {
            try Data(content.utf8).write(to: url, options: [.atomic])
            if !redactSecrets {
                try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
            }
            showSmartSortBanner("Exported folder '\(folder)' -> \(url.lastPathComponent)")
            vaultError = nil
        } catch {
            vaultError = error.localizedDescription
        }
    }

    public func presentEmergencyRecoverySheetDialog(includeTotpQRCodes: Bool = true) {
        let panel = NSSavePanel()
        panel.title = "Save Printable Emergency Recovery Sheet (HTML + QR)"
        panel.nameFieldStringValue = "Nook-Emergency-Recovery-Sheet.html"
        panel.canCreateDirectories = true

        isPresentingFileDialog = true
        let response = panel.runModal()
        isPresentingFileDialog = false

        guard response == .OK, let url = panel.url else { return }
        let doc = makeDocument(notes: activeNotes)
        let html = NoteExporter.renderEmergencyRecoverySheetHTML(
            document: doc,
            header: sessionKey?.header ?? currentVaultHeader,
            vaultPath: currentVaultPath,
            keyfileData: selectedKeyfileData,
            includeTotpQRCodes: includeTotpQRCodes
        )
        do {
            try Data(html.utf8).write(to: url, options: [.atomic])
            try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
            NSWorkspace.shared.open(url)
            showSmartSortBanner("Generated Emergency Recovery Sheet (\(url.lastPathComponent))")
            vaultError = nil
        } catch {
            vaultError = error.localizedDescription
        }
    }

    public func diffFolderAgainstDotEnv(folder: String, dotEnvURL: URL) throws -> DotEnvDiffReport {
        let doc = makeDocument(notes: activeNotes)
        let vaultVars = VaultStore.resolveEnvironment(for: folder, in: doc)?.variables ?? [:]
        let localContent = (try? String(contentsOf: dotEnvURL, encoding: .utf8)) ?? ""
        return DotEnvDiffEngine.diff(folderName: folder, vaultVars: vaultVars, localDotEnvContent: localContent)
    }

    public func syncVaultFolderToDotEnv(folder: String, dotEnvURL: URL) throws {
        let doc = makeDocument(notes: activeNotes)
        let vaultVars = VaultStore.resolveEnvironment(for: folder, in: doc)?.variables ?? [:]
        let existing = (try? String(contentsOf: dotEnvURL, encoding: .utf8)) ?? ""
        let patched = DotEnvDiffEngine.patchDotEnvContent(existing, applying: vaultVars)
        try Data(patched.utf8).write(to: dotEnvURL, options: [.atomic])
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: dotEnvURL.path)
        showSmartSortBanner("Synced '\(folder)' (\(vaultVars.count) keys) → \(dotEnvURL.lastPathComponent)")
    }

    public func pullDotEnvDriftIntoFolder(folder: String, entries: [DotEnvDriftEntry]) {
        let pullable = entries.filter { $0.localValue != nil }
        guard !pullable.isEmpty else { return }
        var targetIdx = notes.firstIndex { !$0.isTrashed && $0.normalizedFolder?.caseInsensitiveCompare(folder) == .orderedSame }
        if targetIdx == nil {
            let newNote = NoteItem(title: "\(folder) .env", folder: folder, category: .apiKey, body: "Synced from local .env")
            notes.insert(newNote, at: 0)
            targetIdx = 0
        }
        guard let fallbackIdx = targetIdx else { return }

        for entry in pullable {
            guard let localVal = entry.localValue else { continue }
            var updatedExisting = false
            for nIdx in notes.indices where !notes[nIdx].isTrashed && notes[nIdx].normalizedFolder?.caseInsensitiveCompare(folder) == .orderedSame {
                if let sIdx = notes[nIdx].secrets.firstIndex(where: { $0.label.caseInsensitiveCompare(entry.key) == .orderedSame }) {
                    let prev = notes[nIdx].secrets[sIdx].value
                    notes[nIdx].secrets[sIdx].value = localVal
                    notes[nIdx].secrets[sIdx].recordRotation(previousValue: prev)
                    notes[nIdx].updatedAt = Date()
                    updatedExisting = true
                    break
                }
            }
            if !updatedExisting {
                notes[fallbackIdx].secrets.append(SecretEntry(label: entry.key, value: localVal, isMaskedByDefault: true))
                notes[fallbackIdx].updatedAt = Date()
            }
        }
        captureSecretBaselines()
        flushSave()
        showSmartSortBanner("Pulled \(pullable.count) key(s) from .env into '\(folder)'")
    }

    public func launchTerminalForFolder(_ folder: String) {
        let quotedCLI = MacAutoTypeService.shellQuote(cliExecutablePath)
        let quotedFolder = MacAutoTypeService.shellQuote(folder)
        let vaultFlag = activeProfile.vaultPath != nil ? " --vault \(MacAutoTypeService.shellQuote(currentVaultPath))" : ""
        let cmd = "\(quotedCLI)\(vaultFlag) env \(quotedFolder) -- ${SHELL:-/bin/zsh}"
        if MacAutoTypeService.launchInTerminal(command: cmd) {
            showSmartSortBanner("Launched shell with '\(folder)' secrets in memory")
        }
    }

    public func launchSshForNote(_ note: NoteItem) {
        if let sshCmd = MacAutoTypeService.inferSshCommand(for: note) {
            if MacAutoTypeService.launchInTerminal(command: sshCmd) {
                showSmartSortBanner("Launched Terminal: \(sshCmd)")
            }
        } else if let folder = note.normalizedFolder {
            launchTerminalForFolder(folder)
        }
    }

    public func createGeneratedSshKeyNote(title: String = "", folder: String? = nil, comment: String = "nook-vault") {
        let note = DevCryptoToolkit.makeSshKeyNote(title: title, folder: folder, comment: comment)
        notes.insert(note, at: 0)
        if let f = note.normalizedFolder { collapsedFolders.remove(f) }
        isViewingTrash = false
        isSmartImportPresented = false
        isSettingsPresented = false
        isSecurityHealthPresented = false
        searchQuery = ""
        selectedNoteID = note.id
        captureSecretBaselines()
        flushSave()
        showSmartSortBanner("Generated Ed25519 SSH keypair (\(note.secrets.first?.value ?? ""))")
    }

    public func runBreachCheck() async {
        guard !isCheckingBreaches else { return }
        isCheckingBreaches = true
        breachCheckError = nil
        defer { isCheckingBreaches = false }
        do {
            let results = try await DevCryptoToolkit.checkVaultBreaches(notes: activeNotes)
            breachFindings = results
        } catch {
            breachCheckError = "Breach check failed: \(error.localizedDescription)"
        }
    }

    @discardableResult
    public func updateHotKey(_ shortcut: HotKeyShortcut) -> Bool {
        let success = hotKeyManager.register(shortcut: shortcut)
        hotKeyError = hotKeyManager.lastRegistrationError
        if success {
            settings.summonShortcut = shortcut
            persistSettings()
        } else {
            _ = hotKeyManager.register(shortcut: settings.summonShortcut)
        }
        return success
    }

    public func updateSettings(_ mutate: (inout AppSettings) -> Void) {
        mutate(&settings)
        persistSettings()
    }

    public func setLaunchAtLogin(_ enabled: Bool) {
        launchAtLoginError = nil
        do {
            if enabled {
                try SMAppService.mainApp.register()
            } else {
                try SMAppService.mainApp.unregister()
            }
            launchAtLogin = enabled
        } catch {
            launchAtLogin = (SMAppService.mainApp.status == .enabled)
            launchAtLoginError = "Launch at Login requires running from Nook.app in /Applications."
        }
    }

    private func makeDocument(notes: [NoteItem]? = nil, quickLaunch: [QuickLaunchItem]? = nil) -> VaultDocument {
        VaultDocument(
            notes: notes ?? self.notes,
            quickLaunchItems: quickLaunch ?? quickLaunchItems,
            purgedNoteIDs: purgedNoteIDs
        )
    }

    private func noteSyncConflict(store: VaultStore, document: VaultDocument, session: VaultSessionKey?) {
        do {
            _ = try syncGuard.scanAndMergeConflictCopies(store: store, current: document, session: session)
        } catch {
            vaultError = error.localizedDescription
            showSmartSortBanner("Saving paused. \(error.localizedDescription)")
        }
    }

    private func persistSettings() {
        settingsStore.save(settings)
        onSettingsChanged?(settings)
    }

    // MARK: - Encrypted Persistence

    private func scheduleSave() {
        guard hasLoadedVault else { return }
        saveTask?.cancel()
        saveTask = Task { @MainActor [weak self] in
            try? await Task.sleep(for: .milliseconds(250))
            guard !Task.isCancelled else { return }
            self?.flushSave()
        }
    }

    @discardableResult
    public func flushSave() -> Bool {
        saveTask?.cancel()
        saveTask = nil
        guard hasLoadedVault else { return true }
        commitPendingSecretRotations()
        do {
            let report = try syncGuard.saveWithSyncMerge(
                store: vaultStore,
                document: makeDocument(),
                session: sessionKey
            )
            if report.didMergeRemoteChanges {
                notes = report.mergedDocument.notes
                quickLaunchItems = report.mergedDocument.quickLaunchItems
                purgedNoteIDs = report.mergedDocument.purgedNoteIDs
                showSmartSortBanner("Cloud sync merged (+\(report.addedNotes) new, ~\(report.updatedNotes) updated)")
            }
            vaultError = nil
            return true
        } catch {
            vaultError = error.localizedDescription
            showSmartSortBanner("Saving paused. \(error.localizedDescription)")
            return false
        }
    }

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
        let idx = oneBasedIndex - 1
        guard quickLaunchItems.indices.contains(idx) else { return }
        openQuickLaunch(quickLaunchItems[idx])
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
        guard let index = quickLaunchItems.firstIndex(where: { $0.id == id }) else { return }
        let target = index + offset
        guard quickLaunchItems.indices.contains(target) else { return }
        quickLaunchItems.swapAt(index, target)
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
