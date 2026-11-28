import AppKit
import NookCore
import SwiftUI

/// Calm pastel lock view shown when Master Password (+ optional Keyfile 2FA) or Touch ID protection is active.
struct LockScreenView: View {
    @Bindable var viewModel: VaultViewModel

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var passphraseInput: String = ""
    @State private var shakeTrigger: CGFloat = 0
    @FocusState private var isPassphraseFocused: Bool

    private var palette: PastelPalette {
        viewModel.palette
    }

    var body: some View {
        VStack(spacing: 14) {
            NookLogoView(palette: palette, size: 68, showLockBadge: true)

            if viewModel.protectionMode == .passphrase {
                let isArgon2 = viewModel.currentVaultHeader?.effectiveKDF == .argon2id
                let needsKeyfile = viewModel.currentVaultHeader?.isKeyfileRequired == true

                VStack(spacing: 5) {
                    Text(viewModel.activeProfile.name)
                        .font(.nook(size: 20, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                        .accessibilityLabel("Vault \(viewModel.activeProfile.name)")
                    Text("Unlock")
                        .font(.nook(size: 13))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                    HStack(spacing: 6) {
                        Text(isArgon2 ? "NOOKv3 Argon2id" : "NOOKv2 PBKDF2")
                            .font(.system(size: 10, weight: .semibold, design: .monospaced))
                            .foregroundStyle(Color(pastel: palette.accent))
                            .padding(.horizontal, 7)
                            .padding(.vertical, 2)
                            .background(Color(pastel: palette.accentSoft), in: Capsule())
                        if needsKeyfile {
                            Text("Keyfile required")
                                .font(.nook(size: 12, weight: .semibold))
                                .foregroundStyle(Color(pastel: palette.primaryInk))
                                .padding(.horizontal, 7)
                                .padding(.vertical, 2)
                                .background(Color(pastel: palette.accentSoft), in: Capsule())
                                .accessibilityLabel("Keyfile required")
                        }
                    }
                    Text(needsKeyfile
                         ? "Enter the master password and the required keyfile. A keyfile is an extra file, not a second factor. Nook cannot reset a lost password or keyfile."
                         : "Enter the master password. Nook cannot reset a lost password. An encrypted backup is the recovery path.")
                        .font(.nook(size: 12))
                        .multilineTextAlignment(.center)
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                        .frame(maxWidth: 360)
                }

                VStack(spacing: 8) {
                    SecureField("Master Password", text: $passphraseInput)
                        .textFieldStyle(.plain)
                        .focused($isPassphraseFocused)
                        .accessibilityLabel("Master password")
                        .accessibilityHint("Required to unlock this vault")
                        .font(.system(size: 13))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                        .padding(.horizontal, 12)
                        .padding(.vertical, 8)
                        .frame(width: 260)
                        .background(
                            Color(pastel: palette.secretRowBackground),
                            in: RoundedRectangle(cornerRadius: 10, style: .continuous)
                        )
                        .nookFocusGlow(isFocused: isPassphraseFocused, palette: palette, cornerRadius: 10)
                        .modifier(NookShakeEffect(animatableData: reduceMotion ? 0 : shakeTrigger))
                        .onSubmit {
                            submitPassphrase()
                        }

                    if needsKeyfile || viewModel.selectedKeyfileName != nil {
                        HStack(spacing: 6) {
                            Button {
                                pickKeyfile()
                            } label: {
                                Label(
                                    viewModel.selectedKeyfileName ?? "Attach 2FA Keyfile…",
                                    systemImage: "key.horizontal.fill"
                                )
                                .font(.system(size: 11, weight: .medium))
                                .foregroundStyle(Color(pastel: palette.primaryInk))
                                .padding(.horizontal, 10)
                                .padding(.vertical, 4.5)
                                .background(Color(pastel: palette.idleCard), in: Capsule())
                                .overlay(Capsule().stroke(Color(pastel: palette.border), lineWidth: 0.8))
                            }
                            .buttonStyle(.nookTactile)

                            if viewModel.selectedKeyfileName != nil {
                                Button {
                                    withAnimation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion)) {
                                        viewModel.clearKeyfile()
                                    }
                                } label: {
                                    Image(systemName: "xmark.circle.fill")
                                        .font(.system(size: 12))
                                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                                }
                                .buttonStyle(.nookTactile)
                                .transition(.opacity.combined(with: .scale(scale: 0.8)))
                            }
                        }
                        .transition(reduceMotion ? .opacity : .opacity.combined(with: .scale(scale: 0.94)))
                    }

                    if let error = viewModel.unlockError {
                        Text(error)
                            .font(.system(size: 11.5, weight: .medium))
                            .foregroundStyle(Color.red)
                            .multilineTextAlignment(.center)
                            .frame(maxWidth: 300)
                            .transition(reduceMotion ? .opacity : .opacity.combined(with: .offset(y: -3)))
                    }

                    Button(action: submitPassphrase) {
                        HStack(spacing: 6) {
                            Image(systemName: "key.fill")
                                .font(.system(size: 12))
                            Text("Decrypt & Unlock")
                                .font(.system(size: 12.5, weight: .semibold))
                        }
                        .foregroundStyle(Color(pastel: palette.accent))
                        .padding(.horizontal, 16)
                        .padding(.vertical, 8)
                        .background(Color(pastel: palette.accentSoft), in: Capsule())
                        .overlay(Capsule().stroke(Color(pastel: palette.border), lineWidth: 1))
                    }
                    .buttonStyle(.nookTactile)
                    .disabled(passphraseInput.isEmpty)
                    .opacity(passphraseInput.isEmpty ? 0.5 : 1)
                }
                .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: viewModel.unlockError)
                .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: viewModel.selectedKeyfileName)
                .onAppear {
                    isPassphraseFocused = true
                }
            } else {
                VStack(spacing: 4) {
                    Text("Nook Vault is Locked")
                        .font(.system(size: 16, weight: .semibold, design: .rounded))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                    Text("Unlock with Touch ID or your Mac password to decrypt your notes.")
                        .font(.system(size: 12))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                }

                Button {
                    Task {
                        await viewModel.unlockWithBiometrics()
                    }
                } label: {
                    HStack(spacing: 6) {
                        Image(systemName: "touchid")
                            .font(.system(size: 13))
                        Text("Unlock Nook")
                            .font(.system(size: 12.5, weight: .semibold))
                    }
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .padding(.horizontal, 16)
                    .padding(.vertical, 8)
                    .background(Color(pastel: palette.selectedCard), in: Capsule())
                    .overlay(
                        Capsule().stroke(Color(pastel: palette.border), lineWidth: 1)
                    )
                }
                .buttonStyle(.nookTactile)
                .keyboardShortcut(.defaultAction)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Color(pastel: palette.windowBackground))
    }

    private func submitPassphrase() {
        guard !passphraseInput.isEmpty else { return }
        if viewModel.unlockWithPassphrase(passphraseInput) {
            passphraseInput = ""
        } else if !reduceMotion {
            withAnimation(.spring(response: 0.36, dampingFraction: 0.35)) {
                shakeTrigger += 1
            }
        }
    }

    private func pickKeyfile() {
        let panel = NSOpenPanel()
        panel.title = "Select 2FA Keyfile (.nookkey or any file)"
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false
        viewModel.isPresentingFileDialog = true
        let ok = panel.runModal() == .OK
        viewModel.isPresentingFileDialog = false
        if ok, let url = panel.url {
            try? viewModel.loadKeyfile(from: url)
        }
    }
}
