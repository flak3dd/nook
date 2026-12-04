import Foundation

/// Idle timeout before re-requiring Touch ID / device password unlock.
public enum AutoLockDuration: Int, Codable, CaseIterable, Identifiable, Sendable {
    case immediately = 0
    case oneMinute = 60
    case fiveMinutes = 300
    case fifteenMinutes = 900
    case never = -1

    public var id: Int { rawValue }

    public var displayName: String {
        switch self {
        case .immediately: return "Immediately on hide"
        case .oneMinute: return "After 1 minute"
        case .fiveMinutes: return "After 5 minutes"
        case .fifteenMinutes: return "After 15 minutes"
        case .never: return "Never"
        }
    }
}

/// Duration before a copied secret is automatically cleared from the clipboard.
public enum ClipboardClearDuration: Int, Codable, CaseIterable, Identifiable, Sendable {
    case fifteenSeconds = 15
    case thirtySeconds = 30
    case sixtySeconds = 60
    case off = 0

    public var id: Int { rawValue }

    public var displayName: String {
        switch self {
        case .fifteenSeconds: return "15s"
        case .thirtySeconds: return "30s"
        case .sixtySeconds: return "60s"
        case .off: return "Off"
        }
    }
}

/// An isolated encrypted workspace ("Nook Pallet") with its own `.nook` vault file and optional pastel theme.
public struct VaultProfile: Identifiable, Codable, Equatable, Hashable, Sendable {
    public var id: UUID
    public var name: String
    /// `nil` represents the default primary vault location (`vault.nook`).
    public var vaultPath: String?
    /// Optional per-pallet theme override (falls back to global `AppSettings.theme` when `nil`).
    public var theme: PastelTheme?
    /// Short icon badge shown in the top-bar Nook Pallet selector (e.g. `🌸`, `💼`, `✈`).
    public var icon: String

    public static let defaultPrimaryID = UUID(uuidString: "00000000-0000-0000-0000-000000000001")!

    public static var defaultPrimary: VaultProfile {
        VaultProfile(id: defaultPrimaryID, name: "Personal", vaultPath: nil, theme: nil, icon: "🌸")
    }

    public init(
        id: UUID = UUID(),
        name: String,
        vaultPath: String? = nil,
        theme: PastelTheme? = nil,
        icon: String = "🎨"
    ) {
        self.id = id
        self.name = name
        self.vaultPath = vaultPath
        self.theme = theme
        self.icon = icon
    }
}

/// Strictly opt-in integration settings (all external bridges disabled by default).
public struct IntegrationSettings: Codable, Equatable, Sendable {
    public var allowMcpServer: Bool
    public var allowCredentialProxy: Bool
    public var allowCloudBridges: Bool
    public var allowedMcpFolders: [String]
    public var pinnedProxyHosts: [String]
    public var cloudTargets: [CloudBridgeTarget]

    public init(
        allowMcpServer: Bool = false,
        allowCredentialProxy: Bool = false,
        allowCloudBridges: Bool = false,
        allowedMcpFolders: [String] = [],
        pinnedProxyHosts: [String] = [],
        cloudTargets: [CloudBridgeTarget] = []
    ) {
        self.allowMcpServer = allowMcpServer
        self.allowCredentialProxy = allowCredentialProxy
        self.allowCloudBridges = allowCloudBridges
        self.allowedMcpFolders = allowedMcpFolders
        self.pinnedProxyHosts = pinnedProxyHosts
        self.cloudTargets = cloudTargets
    }

    enum CodingKeys: String, CodingKey {
        case allowMcpServer
        case allowCredentialProxy
        case allowCloudBridges
        case allowedMcpFolders
        case pinnedProxyHosts
        case cloudTargets
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        allowMcpServer = try c.decodeIfPresent(Bool.self, forKey: .allowMcpServer) ?? false
        allowCredentialProxy = try c.decodeIfPresent(Bool.self, forKey: .allowCredentialProxy) ?? false
        allowCloudBridges = try c.decodeIfPresent(Bool.self, forKey: .allowCloudBridges) ?? false
        allowedMcpFolders = try c.decodeIfPresent([String].self, forKey: .allowedMcpFolders) ?? []
        pinnedProxyHosts = try c.decodeIfPresent([String].self, forKey: .pinnedProxyHosts) ?? []
        cloudTargets = try c.decodeIfPresent([CloudBridgeTarget].self, forKey: .cloudTargets) ?? []
    }
}

/// Non-secret application preferences stored in UserDefaults.
public struct AppSettings: Codable, Equatable, Sendable {
    public static let appVersion = "1.1.0"

    public var theme: PastelTheme
    public var followSystemAppearance: Bool
    public var summonShortcut: HotKeyShortcut
    public var autoLock: AutoLockDuration
    public var clipboardClear: ClipboardClearDuration
    public var requireBiometricUnlock: Bool
    public var hideOnOutsideClick: Bool
    public var hideFromScreenShare: Bool
    public var quickPasteAutoDismiss: Bool
    public var isQuickLaunchCollapsed: Bool
    public var vaultProfiles: [VaultProfile]
    public var activeProfileID: UUID?
    /// Honest backup state. A successful export is not a restore test.
    public var backupVerification: BackupVerificationState
    /// Opt-in developer/AI/cloud integration preferences (all disabled by default).
    public var integrations: IntegrationSettings

    enum CodingKeys: String, CodingKey {
        case theme
        case followSystemAppearance
        case summonShortcut
        case autoLock
        case clipboardClear
        case requireBiometricUnlock
        case hideOnOutsideClick
        case hideFromScreenShare
        case quickPasteAutoDismiss
        case isQuickLaunchCollapsed
        case vaultProfiles
        case activeProfileID
        case backupVerification
        case integrations
    }

    public init(
        theme: PastelTheme = .sakura,
        followSystemAppearance: Bool = false,
        summonShortcut: HotKeyShortcut = .defaultSummon,
        autoLock: AutoLockDuration = .fiveMinutes,
        clipboardClear: ClipboardClearDuration = .thirtySeconds,
        requireBiometricUnlock: Bool = false,
        hideOnOutsideClick: Bool = true,
        hideFromScreenShare: Bool = true,
        quickPasteAutoDismiss: Bool = true,
        isQuickLaunchCollapsed: Bool = false,
        vaultProfiles: [VaultProfile] = [.defaultPrimary],
        activeProfileID: UUID? = VaultProfile.defaultPrimaryID,
        backupVerification: BackupVerificationState = .notCreated,
        integrations: IntegrationSettings = IntegrationSettings()
    ) {
        self.theme = theme
        self.followSystemAppearance = followSystemAppearance
        self.summonShortcut = summonShortcut
        self.autoLock = autoLock
        self.clipboardClear = clipboardClear
        self.requireBiometricUnlock = requireBiometricUnlock
        self.hideOnOutsideClick = hideOnOutsideClick
        self.hideFromScreenShare = hideFromScreenShare
        self.quickPasteAutoDismiss = quickPasteAutoDismiss
        self.isQuickLaunchCollapsed = isQuickLaunchCollapsed
        self.vaultProfiles = vaultProfiles.isEmpty ? [.defaultPrimary] : vaultProfiles
        self.activeProfileID = activeProfileID ?? self.vaultProfiles.first?.id
        self.backupVerification = backupVerification
        self.integrations = integrations
    }

    public init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        theme = try container.decodeIfPresent(PastelTheme.self, forKey: .theme) ?? .sakura
        followSystemAppearance = try container.decodeIfPresent(Bool.self, forKey: .followSystemAppearance) ?? false
        summonShortcut = try container.decodeIfPresent(HotKeyShortcut.self, forKey: .summonShortcut) ?? .defaultSummon
        autoLock = try container.decodeIfPresent(AutoLockDuration.self, forKey: .autoLock) ?? .fiveMinutes
        clipboardClear = try container.decodeIfPresent(ClipboardClearDuration.self, forKey: .clipboardClear) ?? .thirtySeconds
        requireBiometricUnlock = try container.decodeIfPresent(Bool.self, forKey: .requireBiometricUnlock) ?? false
        hideOnOutsideClick = try container.decodeIfPresent(Bool.self, forKey: .hideOnOutsideClick) ?? true
        hideFromScreenShare = try container.decodeIfPresent(Bool.self, forKey: .hideFromScreenShare) ?? true
        quickPasteAutoDismiss = try container.decodeIfPresent(Bool.self, forKey: .quickPasteAutoDismiss) ?? true
        isQuickLaunchCollapsed = try container.decodeIfPresent(Bool.self, forKey: .isQuickLaunchCollapsed) ?? false
        let decodedProfiles = try container.decodeIfPresent([VaultProfile].self, forKey: .vaultProfiles) ?? []
        vaultProfiles = decodedProfiles.isEmpty ? [.defaultPrimary] : decodedProfiles
        let rawActive = try container.decodeIfPresent(UUID.self, forKey: .activeProfileID)
        if let rawActive, vaultProfiles.contains(where: { $0.id == rawActive }) {
            activeProfileID = rawActive
        } else {
            activeProfileID = vaultProfiles.first?.id
        }
        backupVerification = try container.decodeIfPresent(BackupVerificationState.self, forKey: .backupVerification) ?? .unknown
        integrations = try container.decodeIfPresent(IntegrationSettings.self, forKey: .integrations) ?? IntegrationSettings()
    }

    /// Currently active Nook Pallet profile.
    public var activeProfile: VaultProfile {
        if let activeProfileID, let match = vaultProfiles.first(where: { $0.id == activeProfileID }) {
            return match
        }
        return vaultProfiles.first ?? .defaultPrimary
    }

    /// Effective theme combining active Pallet override + system dark-mode auto-switching.
    public func effectiveTheme(isSystemDark: Bool = false) -> PastelTheme {
        let base = activeProfile.theme ?? theme
        return base.resolved(forSystemDark: isSystemDark, followSystem: followSystemAppearance)
    }
}

/// Persists `AppSettings` safely without touching secret storage.
public struct SettingsStore: Sendable {
    private let defaultsKey: String

    public init(defaultsKey: String = "com.nook.app.settings.v1") {
        self.defaultsKey = defaultsKey
    }

    public func load(from defaults: UserDefaults = .standard) -> AppSettings {
        guard let data = defaults.data(forKey: defaultsKey),
              let decoded = try? JSONDecoder().decode(AppSettings.self, from: data) else {
            return AppSettings()
        }
        return decoded
    }

    public func save(_ settings: AppSettings, to defaults: UserDefaults = .standard) {
        if let data = try? JSONEncoder().encode(settings) {
            defaults.set(data, forKey: defaultsKey)
        }
    }
}
