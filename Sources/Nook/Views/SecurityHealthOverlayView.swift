import NookCore
import SwiftUI

/// Pastel Security Health Dashboard surfacing expired/expiring tokens, reused & weak secrets, 2FA coverage, and KDF posture.
struct SecurityHealthOverlayView: View {
    @Bindable var viewModel: VaultViewModel
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private var palette: PastelPalette { viewModel.palette }

    var body: some View {
        let report = viewModel.healthReport

        VStack(spacing: 0) {
            HStack {
                VStack(alignment: .leading, spacing: 2) {
                    HStack(spacing: 8) {
                        Image(systemName: "checkmark.shield.fill")
                            .font(.system(size: 14, weight: .semibold))
                            .foregroundStyle(scoreColor(report.score))
                        Text("Security Health — \(report.score)/100")
                            .font(.system(size: 15, weight: .bold, design: .rounded))
                            .foregroundStyle(scoreColor(report.score))
                            .contentTransition(.numericText())
                    }
                    Text("\(report.kdfSummary)  ·  Keyfile 2FA: \(report.keyfileEnabled ? "Enabled" : "Off")  ·  \(report.totalSecrets) secrets in \(report.totalNotes) notes")
                        .font(.system(size: 11))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                }
                Spacer()
                Button("Done") {
                    viewModel.isSecurityHealthPresented = false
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

            Divider().overlay(Color(pastel: palette.border).opacity(0.65))

            VStack(alignment: .leading, spacing: 12) {
                HStack(spacing: 7) {
                    statChip("Expired: \(report.expiredCount)", active: report.expiredCount > 0, fg: Color.red, bg: Color.red.opacity(0.12))
                    statChip("Expiring ≤14d: \(report.expiringSoonCount)", active: report.expiringSoonCount > 0, fg: Color.orange, bg: Color.orange.opacity(0.14))
                    statChip("Reused: \(report.reusedCount)", active: report.reusedCount > 0, fg: Color.purple, bg: Color.purple.opacity(0.12))
                    statChip("Weak: \(report.weakCount)", active: report.weakCount > 0, fg: Color.orange, bg: Color.orange.opacity(0.12))
                    statChip("Logins w/o 2FA: \(report.loginsWithout2FACount)", active: false, fg: Color(pastel: palette.secondaryInk), bg: Color(pastel: palette.idleCard))

                    Spacer()

                    Button {
                        Task { await viewModel.runBreachCheck() }
                    } label: {
                        HStack(spacing: 4) {
                            Image(systemName: viewModel.isCheckingBreaches ? "arrow.triangle.2.circlepath" : "antenna.radiowaves.left.and.right")
                                .font(.system(size: 10, weight: .semibold))
                                .symbolEffect(.pulse, isActive: viewModel.isCheckingBreaches && !reduceMotion)
                            Text(viewModel.isCheckingBreaches ? "Checking…" : "Breach Check (k-Anon)")
                                .font(.system(size: 10.5, weight: .semibold))
                        }
                        .foregroundStyle(Color(pastel: palette.accent))
                        .padding(.horizontal, 8)
                        .padding(.vertical, 4)
                        .background(Color(pastel: palette.accentSoft), in: Capsule())
                    }
                    .buttonStyle(.nookTactile)
                    .disabled(viewModel.isCheckingBreaches)
                    .help("Opt-in HIBP k-Anonymity check: sends ONLY 5-char SHA-1 prefixes, never your passwords")
                }

                if let err = viewModel.breachCheckError {
                    Text(err)
                        .font(.system(size: 11))
                        .foregroundStyle(Color.red)
                }

                if !viewModel.breachFindings.isEmpty {
                    VStack(alignment: .leading, spacing: 5) {
                        Text("⚠ Breached Passwords Detected (\(viewModel.breachFindings.count)) — Rotate Immediately")
                            .font(.system(size: 11.5, weight: .bold))
                            .foregroundStyle(Color.red)
                        ForEach(viewModel.breachFindings) { b in
                            HStack {
                                Text("\(b.noteTitle) · \(b.secretLabel) — seen \(b.breachCount.formatted())× in known breaches")
                                    .font(.system(size: 11))
                                    .foregroundStyle(Color(pastel: palette.primaryInk))
                                Spacer()
                                Button("Rotate →") {
                                    viewModel.selectNote(b.noteID)
                                    viewModel.isSecurityHealthPresented = false
                                }
                                .buttonStyle(.plain)
                                .font(.system(size: 10.5, weight: .semibold))
                                .foregroundStyle(Color.red)
                            }
                        }
                    }
                    .padding(9)
                    .background(Color.red.opacity(0.08), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
                    .overlay(RoundedRectangle(cornerRadius: 9, style: .continuous).stroke(Color.red.opacity(0.35), lineWidth: 1))
                }

                if report.findings.isEmpty {
                    VStack(spacing: 8) {
                        Image(systemName: "checkmark.seal.fill")
                            .font(.system(size: 28))
                            .foregroundStyle(Color(pastel: palette.accent))
                        Text("Your vault hygiene is spotless!")
                            .font(.system(size: 14, weight: .semibold, design: .rounded))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                        Text("No expired tokens, reused passwords, or weak masked secrets detected.")
                            .font(.system(size: 11.5))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                    }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 11, style: .continuous))
                    .overlay(RoundedRectangle(cornerRadius: 11, style: .continuous).stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 1))
                } else {
                    ScrollView {
                        LazyVStack(spacing: 7) {
                            ForEach(report.findings) { finding in
                                HStack(spacing: 10) {
                                    Circle()
                                        .fill(severityColor(finding.severity))
                                        .frame(width: 8, height: 8)

                                    VStack(alignment: .leading, spacing: 2) {
                                        Text("\(finding.noteTitle)\(finding.secretLabel.map { " · \($0)" } ?? "")")
                                            .font(.system(size: 12, weight: .semibold))
                                            .foregroundStyle(Color(pastel: palette.primaryInk))
                                        Text(finding.message)
                                            .font(.system(size: 11))
                                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                                    }

                                    Spacer()

                                    if let noteID = finding.noteID {
                                        Button("Open →") {
                                            viewModel.selectNote(noteID)
                                            viewModel.isSecurityHealthPresented = false
                                        }
                                        .buttonStyle(.nookTactile)
                                        .font(.system(size: 11, weight: .semibold))
                                        .foregroundStyle(Color(pastel: palette.accent))
                                        .padding(.horizontal, 9)
                                        .padding(.vertical, 4)
                                        .background(Color(pastel: palette.accentSoft), in: Capsule())
                                    }
                                }
                                .padding(.horizontal, 11)
                                .padding(.vertical, 8)
                                .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
                                .overlay(RoundedRectangle(cornerRadius: 9, style: .continuous).stroke(Color(pastel: palette.border).opacity(0.7), lineWidth: 1))
                            }
                        }
                        .padding(2)
                    }
                }
            }
            .padding(16)
        }
        .background(Color(pastel: palette.windowBackground))
    }

    private func statChip(_ text: String, active: Bool, fg: Color, bg: Color) -> some View {
        Text(text)
            .font(.system(size: 10.5, weight: .semibold, design: .monospaced))
            .foregroundStyle(active ? fg : Color(pastel: palette.secondaryInk))
            .padding(.horizontal, 8)
            .padding(.vertical, 4)
            .background(active ? bg : Color(pastel: palette.idleCard), in: Capsule())
            .overlay(Capsule().stroke(Color(pastel: palette.border).opacity(0.65), lineWidth: 0.8))
    }

    private func scoreColor(_ score: Int) -> Color {
        if score >= 85 { return Color(red: 0.14, green: 0.54, blue: 0.34) }
        if score >= 60 { return Color.orange }
        return Color.red
    }

    private func severityColor(_ severity: VaultHealthSeverity) -> Color {
        switch severity {
        case .critical: return Color.red
        case .warning: return Color.orange
        case .info: return Color(pastel: palette.accent)
        }
    }
}
