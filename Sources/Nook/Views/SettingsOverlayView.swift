import AppKit
import NookCore
import SwiftUI

/// In-panel pastel settings sheet for hotkeys, themes, Quick-Paste, vault security, encrypted `.nookbackup` snapshots, and the `nook` CLI.
struct SettingsOverlayView: View {
    @Bindable var viewModel: VaultViewModel

    @State private var isEditingPassphrase = false
    @State private var newPassphrase = ""
    @State private var confirmPassphrase = ""
    @State private var suggestedPassphrase: String?
    @State private var passphraseFeedback: String?

    @State private var backupPassphrase = ""
    @State private var backupFeedback: String?
    @State private var backupFeedbackIsError = false
    @State private var selectedTravelFolders: Set<String> = []
    @State private var travelIncludeQuickLaunch = false
    @State private var settingsGroup: SettingsGroup = .general

    private enum SettingsGroup: String, CaseIterable, Identifiable {
        case general = "General"
        case appearance = "Appearance"
        case security = "Security"
        case backup = "Backup & Recovery"
        case advanced = "Advanced"
        var id: String { rawValue }
    }

    private var palette: PastelPalette {
        viewModel.palette
    }

    var body: some View {
        VStack(spacing: 0) {
            // Header
            HStack(spacing: 11) {
                NookLogoView(palette: palette, size: 34)

                VStack(alignment: .leading, spacing: 2) {
                    HStack(spacing: 6) {
                        Text("Nook Preferences")
                            .font(.system(size: 15, weight: .semibold, design: .rounded))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                        Text("v\(AppSettings.appVersion)")
                            .font(.system(size: 10.5, weight: .semibold, design: .monospaced))
                            .foregroundStyle(Color(pastel: palette.accent))
                            .padding(.horizontal, 6)
                            .padding(.vertical, 1.5)
                            .background(Color(pastel: palette.accentSoft), in: Capsule())
                    }
                    Text("Configure your summon hotkey, pastel palette, Quick-Paste, backups, and security controls.")
                        .font(.system(size: 11.5))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                }
                Spacer()
                Button("Done") {
                    viewModel.isSettingsPresented = false
                }
                .buttonStyle(.nookTactile)
                .font(.system(size: 12, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.accent))
                .padding(.horizontal, 12)
                .padding(.vertical, 5)
                .background(Color(pastel: palette.accentSoft), in: Capsule())
            }
            .padding(.horizontal, 18)
            .padding(.vertical, 12)
            .background(Color(pastel: palette.headerBackground))

            Divider()
                .overlay(Color(pastel: palette.border).opacity(0.65))

            Picker("Settings section", selection: $settingsGroup) {
                ForEach(SettingsGroup.allCases) { group in
                    Text(group.rawValue).tag(group)
                }
            }
            .pickerStyle(.segmented)
            .padding(.horizontal, 18)
            .padding(.vertical, 8)
            .accessibilityLabel("Settings section")

            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    if settingsGroup == .general {
                    HotKeyRecorderView(viewModel: viewModel)

                    }
                    if settingsGroup == .appearance {
                    // Pastel Theme Picker (Light + Dark Pastels + System Auto-Switch)
                    VStack(alignment: .leading, spacing: 9) {
                        HStack {
                            Text("Pastel Theme (Light & Dark)")
                                .font(.system(size: 13, weight: .semibold))
                                .foregroundStyle(Color(pastel: palette.primaryInk))
                            Spacer()
                            Toggle("Follow macOS Light / Dark", isOn: Binding(
                                get: { viewModel.settings.followSystemAppearance },
                                set: { enabled in
                                    viewModel.updateSettings { $0.followSystemAppearance = enabled }
                                }
                            ))
                            .toggleStyle(.checkbox)
                            .font(.system(size: 11))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                        }

                        themeRow(themes: PastelTheme.lightThemes)
                        themeRow(themes: PastelTheme.darkThemes)
                    }
                    .padding(12)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(
                        Color(pastel: palette.secretRowBackground),
                        in: RoundedRectangle(cornerRadius: 12, style: .continuous)
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 12, style: .continuous)
                            .stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 1)
                    )
                    }

                    if settingsGroup == .security {
                    // Behavior & Security Options
                    VStack(alignment: .leading, spacing: 10) {
                        Text("Behavior & Security")
                            .font(.system(size: 13, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.primaryInk))

                        settingToggleRow(
                            title: "Quick-Paste on Return (Search → ⏎ → Copy & Return)",
                            subtitle: "Pressing Return in search copies the matched secret/2FA code, hides Nook, and restores your previous app.",
                            isOn: Binding(
                                get: { viewModel.settings.quickPasteAutoDismiss },
                                set: { enabled in
                                    viewModel.updateSettings { $0.quickPasteAutoDismiss = enabled }
                                }
                            )
                        )

                        Divider().overlay(Color(pastel: palette.border).opacity(0.4))

                        settingToggleRow(
                            title: "Launch at login (Menu Bar background process)",
                            subtitle: "Keep Nook quietly running in the background after restarting your Mac.",
                            isOn: Binding(
                                get: { viewModel.launchAtLogin },
                                set: { viewModel.setLaunchAtLogin($0) }
                            )
                        )

                        if let loginErr = viewModel.launchAtLoginError {
                            Text(loginErr)
                                .font(.system(size: 11))
                                .foregroundStyle(Color.orange)
                        }

                        Divider().overlay(Color(pastel: palette.border).opacity(0.4))

                        settingToggleRow(
                            title: "Hide when clicking outside",
                            subtitle: "Auto-dismiss like Spotlight unless pinned in the toolbar.",
                            isOn: Binding(
                                get: { viewModel.settings.hideOnOutsideClick },
                                set: { enabled in
                                    viewModel.updateSettings { $0.hideOnOutsideClick = enabled }
                                }
                            )
                        )

                        Divider().overlay(Color(pastel: palette.border).opacity(0.4))

                        settingToggleRow(
                            title: "Hide window from screen sharing",
                            subtitle: "Prevents Nook from appearing in Zoom, Meet, or screen recordings.",
                            isOn: Binding(
                                get: { viewModel.settings.hideFromScreenShare },
                                set: { enabled in
                                    viewModel.updateSettings { $0.hideFromScreenShare = enabled }
                                }
                            )
                        )

                        Divider().overlay(Color(pastel: palette.border).opacity(0.4))

                        if viewModel.protectionMode == .keychain {
                            settingToggleRow(
                                title: "Lock vault with Touch ID / Mac password",
                                subtitle: "Wipes decrypted notes from memory when locked.",
                                isOn: Binding(
                                    get: { viewModel.settings.requireBiometricUnlock },
                                    set: { enabled in
                                        viewModel.updateSettings { $0.requireBiometricUnlock = enabled }
                                    }
                                )
                            )
                        }

                        if viewModel.isLockAvailable {
                            HStack {
                                Text("Auto-lock timeout (also locks on sleep / screen lock)")
                                    .font(.system(size: 12))
                                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                                Spacer()
                                Picker(
                                    "",
                                    selection: Binding(
                                        get: { viewModel.settings.autoLock },
                                        set: { val in
                                            viewModel.updateSettings { $0.autoLock = val }
                                        }
                                    )
                                ) {
                                    ForEach(AutoLockDuration.allCases) { option in
                                        Text(option.displayName).tag(option)
                                    }
                                }
                                .labelsHidden()
                                .frame(width: 175)
                            }
                        }

                        Divider().overlay(Color(pastel: palette.border).opacity(0.4))

                        HStack {
                            VStack(alignment: .leading, spacing: 2) {
                                Text("Auto-clear copied secrets")
                                    .font(.system(size: 12.5, weight: .medium))
                                    .foregroundStyle(Color(pastel: palette.primaryInk))
                                Text("Uses transient pasteboard tags so clipboard history skips secrets.")
                                    .font(.system(size: 11))
                                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                            }
                            Spacer()
                            Picker(
                                "",
                                selection: Binding(
                                    get: { viewModel.settings.clipboardClear },
                                    set: { val in
                                        viewModel.updateSettings { $0.clipboardClear = val }
                                    }
                                )
                            ) {
                                ForEach(ClipboardClearDuration.allCases) { option in
                                    Text(option.displayName).tag(option)
                                }
                            }
                            .labelsHidden()
                            .pickerStyle(.segmented)
                            .frame(width: 190)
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

                    // Disk Encryption & Theft Protection Card
                    encryptionCard

                    VStack(alignment: .leading, spacing: 6) {
                        HStack(spacing: 8) {
                            Image(systemName: viewModel.settings.backupVerification == .restoreTested ? "checkmark.seal.fill" : "exclamationmark.shield")
                                .font(.system(size: 13, weight: .semibold))
                                .foregroundStyle(Color(pastel: palette.accent))
                            Text("Backup Status: \(viewModel.settings.backupVerification.label)")
                                .font(.nook(size: 12.5, weight: .semibold))
                                .foregroundStyle(Color(pastel: palette.primaryInk))
                                .accessibilityLabel("Backup status \(viewModel.settings.backupVerification.label)")
                            Spacer()
                            Button("Verify Backup…") {
                                settingsGroup = .backup
                                runVerifyBackupDialog()
                            }
                            .buttonStyle(.nookTactile)
                            .font(.nook(size: 11.5, weight: .semibold))
                            .foregroundStyle(Color.nookOnAccent(for: palette))
                            .padding(.horizontal, 10)
                            .padding(.vertical, 5)
                            .background(Color(pastel: palette.accent), in: Capsule())
                            .nookControl("Verify Backup", hint: "Decrypts a .nookbackup file in memory without modifying this vault")
                        }
                        if let verified = viewModel.lastBackupVerificationResult {
                            Text("Verified in-memory restore test: \(verified.summaryText)")
                                .font(.nook(size: 11))
                                .foregroundStyle(Color(pastel: palette.secondaryInk))
                        } else {
                            Text("A backup is only marked restore-tested after Nook successfully decrypts and validates it non-destructively.")
                                .font(.nook(size: 11))
                                .foregroundStyle(Color(pastel: palette.secondaryInk))
                        }
                    }
                    .padding(11)
                    .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 11, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 11, style: .continuous)
                            .stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 1)
                    )
                    }

                    if settingsGroup == .backup || settingsGroup == .advanced {
                    // Zero-Disk CLI & Encrypted Backup Card
                    cliAndBackupCard
                    }

                    Text("Encrypted locally with AES-256-GCM (NOOKv3 Argon2id) · Auto-detects adjacent ./NookData/vault.nook on USB")
                        .font(.system(size: 11))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                        .frame(maxWidth: .infinity, alignment: .center)
                }
                .padding(16)
            }
        }
        .background(Color(pastel: palette.windowBackground))
    }

    private var encryptionSubtitle: String {
        if viewModel.protectionMode == .passphrase {
            let kdfLabel = viewModel.currentVaultHeader?.effectiveKDF == .argon2id
                ? "NOOKv3 Argon2id (RFC 9106)"
                : "NOOKv2 PBKDF2-SHA256"
            let kfLabel = (viewModel.currentVaultHeader?.isKeyfileRequired == true) ? " + 2FA Keyfile" : ""
            return "\(kdfLabel)\(kfLabel). No key is stored on disk or Keychain—unreadable if stolen."
        }
        return "Data is encrypted on disk with a device-only Keychain key. Add a Master Password (NOOKv3 Argon2id + optional Keyfile) so even an unlocked Mac cannot decrypt without it."
    }

    private func strengthColor(for level: PasswordStrengthLevel) -> Color {
        switch level {
        case .veryWeak, .weak: return Color.red
        case .fair: return Color.orange
        case .strong, .veryStrong: return Color(pastel: palette.accent)
        }
    }

    private var encryptionCard: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 8) {
                Image(systemName: "lock.shield.fill")
                    .font(.system(size: 14))
                    .foregroundStyle(Color(pastel: palette.accent))

                VStack(alignment: .leading, spacing: 2) {
                    Text(
                        viewModel.protectionMode == .passphrase
                            ? "Encryption: AES-256-GCM + Master Password (\(viewModel.currentVaultHeader?.effectiveKDF == .argon2id ? "NOOKv3 Argon2id" : "Zero-Key"))"
                            : "Encryption: AES-256-GCM + Device Keychain"
                    )
                    .font(.system(size: 12.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.primaryInk))

                    Text(encryptionSubtitle)
                        .font(.system(size: 11))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                }

                Spacer(minLength: 4)

                if !isEditingPassphrase {
                    Button(viewModel.protectionMode == .passphrase ? "Change Password…" : "Set Master Password…") {
                        newPassphrase = ""
                        confirmPassphrase = ""
                        suggestedPassphrase = nil
                        passphraseFeedback = nil
                        isEditingPassphrase = true
                    }
                    .buttonStyle(.plain)
                    .font(.system(size: 11.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.accent))
                    .padding(.horizontal, 10)
                    .padding(.vertical, 5)
                    .background(Color(pastel: palette.accentSoft), in: Capsule())
                }
            }

            if isEditingPassphrase {
                let strength = PasswordStrengthMeter.evaluate(newPassphrase)
                VStack(alignment: .leading, spacing: 8) {
                    HStack(spacing: 8) {
                        SecureField("New Master Password (min 6 chars)", text: $newPassphrase)
                            .textFieldStyle(.roundedBorder)
                            .font(.system(size: 12))
                        SecureField("Confirm Password", text: $confirmPassphrase)
                            .textFieldStyle(.roundedBorder)
                            .font(.system(size: 12))

                        Button("Suggest") {
                            let generated = VaultStore.generateMemorablePassphrase()
                            newPassphrase = generated
                            confirmPassphrase = generated
                            suggestedPassphrase = generated
                        }
                        .buttonStyle(.plain)
                        .font(.system(size: 11, weight: .medium))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                        .padding(.horizontal, 9)
                        .padding(.vertical, 4.5)
                        .background(Color(pastel: palette.idleCard), in: Capsule())
                        .help("Generate a high-entropy memorable Diceware passphrase")
                    }

                    if !newPassphrase.isEmpty {
                        HStack(spacing: 6) {
                            Text("\(strength.level.label) · \(Int(strength.entropyBits)) bits")
                                .font(.system(size: 10.5, weight: .semibold))
                                .foregroundStyle(strengthColor(for: strength.level))
                            Text("— \(strength.feedback)")
                                .font(.system(size: 10.5))
                                .foregroundStyle(Color(pastel: palette.secondaryInk))
                        }
                    }

                    if let suggested = suggestedPassphrase {
                        HStack(spacing: 6) {
                            Text("Generated: \(suggested)")
                                .font(.system(size: 11, design: .monospaced))
                                .foregroundStyle(Color(pastel: palette.primaryInk))
                            Button("Copy") {
                                viewModel.clipboardManager.copySecret(suggested, label: "Master Passphrase", clearAfter: .thirtySeconds)
                            }
                            .buttonStyle(.plain)
                            .font(.system(size: 10.5, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.accent))
                        }
                    }

                    // Optional 2FA Keyfile Controls
                    HStack(spacing: 8) {
                        Image(systemName: "key.fill")
                            .font(.system(size: 10.5))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                        Text("Optional 2FA Keyfile:")
                            .font(.system(size: 11, weight: .medium))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))

                        Button("New Keyfile…") {
                            runGenerateKeyfileDialog()
                        }
                        .buttonStyle(.plain)
                        .font(.system(size: 11, weight: .medium))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3.5)
                        .background(Color(pastel: palette.idleCard), in: Capsule())

                        Button("Attach Keyfile…") {
                            runAttachKeyfileDialog()
                        }
                        .buttonStyle(.plain)
                        .font(.system(size: 11, weight: .medium))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3.5)
                        .background(Color(pastel: palette.idleCard), in: Capsule())

                        if let kfName = viewModel.selectedKeyfileName {
                            HStack(spacing: 4) {
                                Text(kfName)
                                    .font(.system(size: 10.5, weight: .semibold))
                                    .lineLimit(1)
                                Button {
                                    viewModel.clearKeyfile()
                                } label: {
                                    Image(systemName: "xmark.circle.fill")
                                        .font(.system(size: 10.5))
                                }
                                .buttonStyle(.plain)
                            }
                            .foregroundStyle(Color(pastel: palette.accent))
                            .padding(.horizontal, 8)
                            .padding(.vertical, 3)
                            .background(Color(pastel: palette.accentSoft), in: Capsule())
                        }
                    }

                    if let feedback = passphraseFeedback {
                        Text(feedback)
                            .font(.system(size: 11))
                            .foregroundStyle(Color.orange)
                    }

                    HStack(spacing: 8) {
                        Button("Encrypt with NOOKv3 Argon2id") {
                            applyPassphrase()
                        }
                        .buttonStyle(.plain)
                        .font(.system(size: 11.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.accent))
                        .padding(.horizontal, 12)
                        .padding(.vertical, 5)
                        .background(Color(pastel: palette.accentSoft), in: Capsule())

                        Button("Cancel") {
                            isEditingPassphrase = false
                            suggestedPassphrase = nil
                            passphraseFeedback = nil
                        }
                        .buttonStyle(.plain)
                        .font(.system(size: 11.5))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))

                        Spacer()

                        if viewModel.protectionMode == .passphrase {
                            Button("Switch Back to Device Keychain") {
                                if viewModel.disableMasterPassphrase() {
                                    viewModel.clearKeyfile()
                                    isEditingPassphrase = false
                                    suggestedPassphrase = nil
                                    passphraseFeedback = nil
                                }
                            }
                            .buttonStyle(.plain)
                            .font(.system(size: 11))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                        }
                    }
                }
            } else if let feedback = passphraseFeedback {
                Text(feedback)
                    .font(.system(size: 11, weight: .medium))
                    .foregroundStyle(Color(pastel: palette.accent))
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
    }

    private var cliAndBackupCard: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 8) {
                Image(systemName: "terminal.fill")
                    .font(.system(size: 13))
                    .foregroundStyle(Color(pastel: palette.accent))

                VStack(alignment: .leading, spacing: 2) {
                    Text("Zero-Disk CLI Runner & Encrypted Backups")
                        .font(.system(size: 12.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                    Text("Inject folder secrets directly into process memory via Touch ID / Master Password—never writing plaintext .env files.")
                        .font(.system(size: 11))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                }
            }

            HStack(spacing: 8) {
                Text("nook-cli env \(viewModel.allFolderNames.first ?? "wealthclaw") -- <command>")
                    .font(.system(size: 11.5, design: .monospaced))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .padding(.horizontal, 9)
                    .padding(.vertical, 5)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(Color(pastel: palette.headerBackground).opacity(0.75), in: RoundedRectangle(cornerRadius: 7, style: .continuous))

                Button("Copy Command") {
                    viewModel.copyCLIRunExample()
                }
                .buttonStyle(.plain)
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.accent))
                .padding(.horizontal, 9)
                .padding(.vertical, 5)
                .background(Color(pastel: palette.accentSoft), in: Capsule())

                Button("Copy PATH") {
                    viewModel.copyCLIPathExport()
                }
                .buttonStyle(.plain)
                .font(.system(size: 11, weight: .medium))
                .foregroundStyle(Color(pastel: palette.secondaryInk))
                .padding(.horizontal, 9)
                .padding(.vertical, 5)
                .background(Color(pastel: palette.idleCard), in: Capsule())
            }

            Divider().overlay(Color(pastel: palette.border).opacity(0.45))

            VStack(alignment: .leading, spacing: 7) {
                Text("Portable Encrypted Snapshot (.nookbackup)")
                    .font(.system(size: 11.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.primaryInk))

                HStack(spacing: 8) {
                    SecureField("Backup Password (min 6 chars)", text: $backupPassphrase)
                        .textFieldStyle(.roundedBorder)
                        .font(.system(size: 12))

                    Button("Export Backup…") {
                        runExportBackupDialog()
                    }
                    .buttonStyle(.nookTactile)
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(Color.nookOnAccent(for: palette))
                    .padding(.horizontal, 10)
                    .padding(.vertical, 5)
                    .background(Color(pastel: palette.accent), in: Capsule())

                    Button("Verify Backup…") {
                        runVerifyBackupDialog()
                    }
                    .buttonStyle(.nookTactile)
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.accent))
                    .padding(.horizontal, 10)
                    .padding(.vertical, 5)
                    .background(Color(pastel: palette.accentSoft), in: Capsule())
                    .help("Non-destructive restore test: decrypts a .nookbackup in memory without altering this vault")

                    Button("Merge Backup…") {
                        runImportBackupDialog(replaceExisting: false)
                    }
                    .buttonStyle(.nookTactile)
                    .font(.system(size: 11, weight: .medium))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .padding(.horizontal, 10)
                    .padding(.vertical, 5)
                    .background(Color(pastel: palette.idleCard), in: Capsule())

                    Button("Restore & Replace…") {
                        runImportBackupDialog(replaceExisting: true)
                    }
                    .buttonStyle(.nookTactile)
                    .font(.system(size: 11))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                }

                if let verified = viewModel.lastBackupVerificationResult {
                    Label("Restore-verified: \(verified.summaryText)", systemImage: "checkmark.seal.fill")
                        .font(.nook(size: 11, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.accent))
                }

                if let msg = backupFeedback {
                    Text(msg)
                        .font(.system(size: 11, weight: .medium))
                        .foregroundStyle(backupFeedbackIsError ? Color.red : Color(pastel: palette.accent))
                }
            }

            Divider().overlay(Color(pastel: palette.border).opacity(0.45))

            VStack(alignment: .leading, spacing: 7) {
                HStack(spacing: 6) {
                    Image(systemName: "airplane.departure")
                        .font(.system(size: 11))
                        .foregroundStyle(Color(pastel: palette.accent))
                    Text("Filtered Travel Vault Export (NOOKv3 Argon2id)")
                        .font(.system(size: 11.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                }

                Text("Export only selected folders into a minimal portable vault.nook for travel or USB use (uses Backup Password above).")
                    .font(.system(size: 10.5))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))

                if viewModel.allFolderNames.isEmpty {
                    Text("Assign notes to folders first to export a filtered Travel Vault.")
                        .font(.system(size: 11))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                } else {
                    ScrollView(.horizontal, showsIndicators: false) {
                        HStack(spacing: 6) {
                            ForEach(viewModel.allFolderNames, id: \.self) { folder in
                                let chosen = selectedTravelFolders.contains(folder)
                                Button {
                                    if chosen {
                                        selectedTravelFolders.remove(folder)
                                    } else {
                                        selectedTravelFolders.insert(folder)
                                    }
                                } label: {
                                    HStack(spacing: 4) {
                                        Image(systemName: chosen ? "checkmark.circle.fill" : "folder")
                                            .font(.system(size: 10))
                                        Text(folder)
                                            .font(.system(size: 11, weight: chosen ? .semibold : .medium))
                                    }
                                    .foregroundStyle(Color(pastel: chosen ? palette.accent : palette.primaryInk))
                                    .padding(.horizontal, 8)
                                    .padding(.vertical, 3.5)
                                    .background(Color(pastel: chosen ? palette.accentSoft : palette.idleCard), in: Capsule())
                                    .overlay(
                                        Capsule().stroke(
                                            Color(pastel: chosen ? palette.accent : palette.border),
                                            lineWidth: chosen ? 1.1 : 0.8
                                        )
                                    )
                                }
                                .buttonStyle(.plain)
                            }
                        }
                    }

                    HStack(spacing: 10) {
                        Toggle("Include Quick Launch dock", isOn: $travelIncludeQuickLaunch)
                            .toggleStyle(.checkbox)
                            .font(.system(size: 11))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))

                        Spacer()

                        Button("Export Travel Vault…") {
                            runExportTravelVaultDialog()
                        }
                        .buttonStyle(.plain)
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.accent))
                        .padding(.horizontal, 10)
                        .padding(.vertical, 5)
                        .background(Color(pastel: palette.accentSoft), in: Capsule())
                        .disabled(selectedTravelFolders.isEmpty)
                        .opacity(selectedTravelFolders.isEmpty ? 0.5 : 1.0)
                    }
                }
            }

            Divider().overlay(Color(pastel: palette.border).opacity(0.45))

            HStack(spacing: 8) {
                Button("🖨 Emergency Recovery Sheet (HTML + QR)…") {
                    viewModel.presentEmergencyRecoverySheetDialog(includeTotpQRCodes: true)
                }
                .buttonStyle(.plain)
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.accent))
                .padding(.horizontal, 10)
                .padding(.vertical, 5)
                .background(Color(pastel: palette.accentSoft), in: Capsule())

                Button("🔑 Generate Ed25519 SSH Keypair") {
                    viewModel.createGeneratedSshKeyNote(title: "Ed25519 SSH Key", comment: "nook-\(viewModel.activeProfile.name.lowercased())")
                }
                .buttonStyle(.plain)
                .font(.system(size: 11, weight: .medium))
                .foregroundStyle(Color(pastel: palette.primaryInk))
                .padding(.horizontal, 10)
                .padding(.vertical, 5)
                .background(Color(pastel: palette.idleCard), in: Capsule())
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
    }

    private func applyPassphrase() {
        let trimmed = newPassphrase.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.count >= 6 else {
            passphraseFeedback = "Please use at least 6 characters."
            return
        }
        guard newPassphrase == confirmPassphrase else {
            passphraseFeedback = "Passwords do not match."
            return
        }
        if viewModel.enableMasterPassphrase(newPassphrase) {
            let kfNote = viewModel.selectedKeyfileName.map { " + Keyfile (\($0))" } ?? ""
            newPassphrase = ""
            confirmPassphrase = ""
            suggestedPassphrase = nil
            isEditingPassphrase = false
            passphraseFeedback = "Vault re-encrypted with NOOKv3 Argon2id\(kfNote)."
        }
    }

    private func runGenerateKeyfileDialog() {
        let panel = NSSavePanel()
        panel.title = "Create 2FA Vault Keyfile"
        panel.nameFieldStringValue = "nook-vault.nookkey"
        panel.canCreateDirectories = true
        panel.isExtensionHidden = false

        viewModel.isPresentingFileDialog = true
        let response = panel.runModal()
        viewModel.isPresentingFileDialog = false

        guard response == .OK, let url = panel.url else { return }
        do {
            try viewModel.generateAndSaveKeyfile(to: url)
            passphraseFeedback = "Created keyfile \(url.lastPathComponent). Keep a backup copy safe—it is required to unlock."
        } catch {
            passphraseFeedback = error.localizedDescription
        }
    }

    private func runAttachKeyfileDialog() {
        let panel = NSOpenPanel()
        panel.title = "Select Existing 2FA Keyfile"
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false

        viewModel.isPresentingFileDialog = true
        let response = panel.runModal()
        viewModel.isPresentingFileDialog = false

        guard response == .OK, let url = panel.url else { return }
        do {
            try viewModel.loadKeyfile(from: url)
            passphraseFeedback = "Attached keyfile \(url.lastPathComponent)."
        } catch {
            passphraseFeedback = error.localizedDescription
        }
    }

    private func runExportTravelVaultDialog() {
        let trimmed = backupPassphrase.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.count >= 6 else {
            backupFeedbackIsError = true
            backupFeedback = "Enter a Backup Password (at least 6 characters) before exporting a Travel Vault."
            return
        }
        guard !selectedTravelFolders.isEmpty else {
            backupFeedbackIsError = true
            backupFeedback = "Select at least one folder to include in the Travel Vault."
            return
        }

        let panel = NSSavePanel()
        panel.title = "Export Filtered Travel Vault"
        panel.nameFieldStringValue = "vault.nook"
        panel.canCreateDirectories = true
        panel.isExtensionHidden = false

        viewModel.isPresentingFileDialog = true
        let response = panel.runModal()
        viewModel.isPresentingFileDialog = false

        guard response == .OK, let url = panel.url else { return }
        do {
            try viewModel.exportTravelVault(
                to: url,
                selectedFolders: selectedTravelFolders,
                passphrase: backupPassphrase,
                includeQuickLaunch: travelIncludeQuickLaunch
            )
            backupFeedbackIsError = false
            backupFeedback = "Saved NOOKv3 Travel Vault (\(selectedTravelFolders.count) folder(s)) to \(url.lastPathComponent)."
        } catch {
            backupFeedbackIsError = true
            backupFeedback = error.localizedDescription
        }
    }

    private func runExportBackupDialog() {
        let trimmed = backupPassphrase.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.count >= 6 else {
            backupFeedbackIsError = true
            backupFeedback = "Enter a backup password (at least 6 characters) before exporting."
            return
        }

        let formatter = DateFormatter()
        formatter.dateFormat = "yyyy-MM-dd"
        let stamp = formatter.string(from: Date())

        let panel = NSSavePanel()
        panel.title = "Export Encrypted Nook Backup"
        panel.nameFieldStringValue = "nook-vault-\(stamp).nookbackup"
        panel.canCreateDirectories = true
        panel.isExtensionHidden = false

        viewModel.isPresentingFileDialog = true
        let response = panel.runModal()
        viewModel.isPresentingFileDialog = false

        guard response == .OK, let url = panel.url else { return }
        do {
            try viewModel.exportEncryptedBackup(to: url, passphrase: backupPassphrase)
            backupFeedbackIsError = false
            backupFeedback = "Saved encrypted backup to \(url.lastPathComponent)."
        } catch {
            backupFeedbackIsError = true
            backupFeedback = error.localizedDescription
        }
    }

    private func runVerifyBackupDialog() {
        let trimmed = backupPassphrase.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.count >= 6 else {
            backupFeedbackIsError = true
            backupFeedback = "Enter the backup password first so Nook can run a non-destructive restore test."
            return
        }

        let panel = NSOpenPanel()
        panel.title = "Verify Encrypted .nookbackup (Non-Destructive Restore Test)"
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false

        viewModel.isPresentingFileDialog = true
        let response = panel.runModal()
        viewModel.isPresentingFileDialog = false

        guard response == .OK, let url = panel.url else { return }
        do {
            let result = try viewModel.verifyEncryptedBackup(from: url, passphrase: backupPassphrase)
            backupFeedbackIsError = false
            backupFeedback = "Restore test passed (\(url.lastPathComponent)): \(result.summaryText). Active vault was not modified."
        } catch {
            backupFeedbackIsError = true
            backupFeedback = "Backup verification failed: \(error.localizedDescription)"
        }
    }

    private func runImportBackupDialog(replaceExisting: Bool) {
        let trimmed = backupPassphrase.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.count >= 6 else {
            backupFeedbackIsError = true
            backupFeedback = "Enter the backup password first so Nook can decrypt the .nookbackup file."
            return
        }

        let panel = NSOpenPanel()
        panel.title = replaceExisting ? "Restore & Replace Vault from .nookbackup" : "Merge Encrypted .nookbackup"
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false

        viewModel.isPresentingFileDialog = true
        let response = panel.runModal()
        viewModel.isPresentingFileDialog = false

        guard response == .OK, let url = panel.url else { return }
        do {
            let summary = try viewModel.importEncryptedBackup(
                from: url,
                passphrase: backupPassphrase,
                replaceExisting: replaceExisting
            )
            backupFeedbackIsError = false
            backupFeedback = summary
        } catch {
            backupFeedbackIsError = true
            backupFeedback = error.localizedDescription
        }
    }

    private func themeRow(themes: [PastelTheme]) -> some View {
        HStack(spacing: 7) {
            ForEach(themes) { theme in
                let isSelected = viewModel.effectiveTheme == theme
                Button {
                    viewModel.updateTheme(theme)
                } label: {
                    HStack(spacing: 5) {
                        Circle()
                            .fill(Color(pastel: theme.palette.swatch))
                            .overlay(
                                Circle().stroke(Color(pastel: theme.palette.accent).opacity(0.6), lineWidth: 1)
                            )
                            .frame(width: 13, height: 13)

                        Text(theme.displayName)
                            .font(.system(size: 11, weight: isSelected ? .semibold : .medium))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                            .lineLimit(1)
                    }
                    .padding(.horizontal, 8.5)
                    .padding(.vertical, 5)
                    .background(
                        Color(pastel: isSelected ? palette.selectedCard : palette.idleCard),
                        in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                            .stroke(
                                Color(pastel: isSelected ? palette.accent : palette.border),
                                lineWidth: isSelected ? 1.4 : 1
                            )
                    )
                    .shadow(
                        color: Color(pastel: theme.palette.accent).opacity(isSelected ? 0.22 : 0),
                        radius: isSelected ? 5 : 0,
                        x: 0,
                        y: isSelected ? 2 : 0
                    )
                }
                .buttonStyle(.nookDockChip)
            }
        }
    }

    private func settingToggleRow(
        title: String,
        subtitle: String,
        isOn: Binding<Bool>
    ) -> some View {
        Toggle(isOn: isOn) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(.system(size: 12.5, weight: .medium))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                Text(subtitle)
                    .font(.system(size: 11))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
            }
        }
        .toggleStyle(.switch)
        .tint(Color(pastel: palette.accent))
    }
}
