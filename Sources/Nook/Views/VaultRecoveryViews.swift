import AppKit
import NookCore
import SwiftUI
import UniformTypeIdentifiers

/// Persistent top banner displayed whenever saving has failed or paused due to a sync conflict.
/// Never replaces a failed write with a transient toast.
struct VaultSaveRecoveryBanner: View {
    @Bindable var viewModel: VaultViewModel

    @State private var isExportingRecovery = false
    @State private var recoveryPassphrase = ""
    @State private var recoveryFeedback: String?
    @State private var recoveryIsError = false

    private var palette: PastelPalette { viewModel.palette }

    var body: some View {
        switch viewModel.savePhase {
        case .paused(let detail):
            bannerBody(
                isConflict: true,
                title: "Saving paused — vault conflict detected",
                detail: detail
            )
        case .failed(let detail):
            bannerBody(
                isConflict: false,
                title: "Couldn't save vault changes",
                detail: detail
            )
        case .saved, .saving, .unsaved:
            EmptyView()
        }
    }

    private func bannerBody(isConflict: Bool, title: String, detail: String) -> some View {
        let fg = palette.isDark
            ? (isConflict ? Color(red: 1.0, green: 0.84, blue: 0.52) : Color(red: 1.0, green: 0.64, blue: 0.68))
            : (isConflict ? Color(red: 0.58, green: 0.32, blue: 0.04) : Color(red: 0.68, green: 0.14, blue: 0.20))
        let bg = palette.isDark
            ? (isConflict ? Color(red: 0.45, green: 0.28, blue: 0.06).opacity(0.45) : Color(red: 0.50, green: 0.12, blue: 0.16).opacity(0.45))
            : (isConflict ? Color(red: 0.99, green: 0.95, blue: 0.85) : Color(red: 0.99, green: 0.90, blue: 0.92))

        return HStack(spacing: 10) {
            Image(systemName: isConflict ? "exclamationmark.arrow.trianglehead.2.clockwise.rotate.90" : "exclamationmark.triangle.fill")
                .font(.system(size: 13, weight: .bold))
                .foregroundStyle(fg)

            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(.nook(size: 12.5, weight: .bold))
                    .foregroundStyle(fg)
                Text(detail)
                    .font(.nook(size: 11))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .lineLimit(2)
            }

            Spacer(minLength: 8)

            if isConflict {
                Button("Review & Resolve…") {
                    viewModel.openConflictResolutionSheet()
                }
                .buttonStyle(.nookTactile)
                .font(.nook(size: 11.5, weight: .bold))
                .foregroundStyle(Color.nookOnAccent(for: palette))
                .padding(.horizontal, 11)
                .padding(.vertical, 6)
                .background(Color(pastel: palette.accent), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                .nookControl("Review and resolve conflict", hint: "Opens non-destructive conflict recovery options")
            } else {
                Button("Retry Save") {
                    viewModel.flushSave()
                }
                .buttonStyle(.nookTactile)
                .font(.nook(size: 11.5, weight: .bold))
                .foregroundStyle(Color.nookOnAccent(for: palette))
                .padding(.horizontal, 11)
                .padding(.vertical, 6)
                .background(Color(pastel: palette.accent), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                .nookControl("Retry Save", hint: "Retries saving the current vault")
            }

            Button("Export Recovery Copy…") {
                recoveryFeedback = nil
                isExportingRecovery = true
            }
            .buttonStyle(.nookTactile)
            .font(.nook(size: 11.5, weight: .semibold))
            .foregroundStyle(Color(pastel: palette.accent))
            .padding(.horizontal, 10)
            .padding(.vertical, 6)
            .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .stroke(Color(pastel: palette.accent).opacity(0.55), lineWidth: 1)
            )
            .nookControl("Export Encrypted Recovery Copy", hint: "Saves an encrypted backup of your unsaved edits")
            .popover(isPresented: $isExportingRecovery, arrowEdge: .bottom) {
                recoveryExportPopover
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 9)
        .background(bg)
        .overlay(
            Rectangle()
                .frame(height: 1)
                .foregroundStyle(fg.opacity(0.35)),
            alignment: .bottom
        )
    }

    private var recoveryExportPopover: some View {
        VStack(alignment: .leading, spacing: 9) {
            Text("Export Encrypted Recovery Copy")
                .font(.nook(size: 13, weight: .bold, design: .rounded))
                .foregroundStyle(Color(pastel: palette.primaryInk))
            Text("Encrypts your current in-memory edits into a separate `.nookbackup` file without touching the vault on disk.")
                .font(.nook(size: 11))
                .foregroundStyle(Color(pastel: palette.secondaryInk))
                .fixedSize(horizontal: false, vertical: true)
            SecureField("Recovery Password (min 6 chars)", text: $recoveryPassphrase)
                .textFieldStyle(.roundedBorder)
                .font(.nook(size: 12))
            if let recoveryFeedback {
                Text(recoveryFeedback)
                    .font(.nook(size: 11, weight: .medium))
                    .foregroundStyle(recoveryIsError ? Color.red : Color(pastel: palette.accent))
            }
            HStack {
                Spacer()
                Button("Cancel") { isExportingRecovery = false }
                    .buttonStyle(.nookTactile)
                    .font(.nook(size: 11.5))
                Button("Save Copy…") {
                    exportCopy()
                }
                .buttonStyle(.nookTactile)
                .font(.nook(size: 11.5, weight: .bold))
                .foregroundStyle(Color.nookOnAccent(for: palette))
                .padding(.horizontal, 11)
                .padding(.vertical, 5)
                .background(Color(pastel: palette.accent), in: RoundedRectangle(cornerRadius: 7, style: .continuous))
                .disabled(recoveryPassphrase.count < 6)
                .opacity(recoveryPassphrase.count < 6 ? 0.5 : 1.0)
            }
        }
        .padding(14)
        .frame(width: 280)
        .background(Color(pastel: palette.windowBackground))
        .preferredColorScheme(palette.isDark ? .dark : .light)
    }

    private func exportCopy() {
        guard recoveryPassphrase.count >= 6 else {
            recoveryIsError = true
            recoveryFeedback = "Enter at least 6 characters for the recovery password."
            return
        }
        let panel = NSSavePanel()
        panel.title = "Export Encrypted Recovery Copy"
        panel.nameFieldStringValue = "nook-recovery-\(ISO8601DateFormatter().string(from: Date()).prefix(10)).nookbackup"
        panel.allowedContentTypes = [UTType(filenameExtension: "nookbackup") ?? .data]
        viewModel.isPresentingFileDialog = true
        let response = panel.runModal()
        viewModel.isPresentingFileDialog = false
        guard response == .OK, let url = panel.url else { return }
        do {
            try viewModel.exportRecoveryCopy(to: url, passphrase: recoveryPassphrase)
            recoveryPassphrase = ""
            recoveryIsError = false
            recoveryFeedback = "Saved recovery copy: \(url.lastPathComponent)"
            isExportingRecovery = false
        } catch {
            recoveryIsError = true
            recoveryFeedback = error.localizedDescription
        }
    }
}

/// Non-destructive save-conflict modal: compares masked session summary vs disk state and never preselects overwrite.
struct SaveConflictSheet: View {
    @Bindable var viewModel: VaultViewModel

    @State private var recoveryPassphrase = ""
    @State private var actionFeedback: String?
    @State private var actionFeedbackIsError = false

    private var palette: PastelPalette { viewModel.palette }

    var body: some View {
        let summary = viewModel.diskConflictSummary
        let activeSecretCount = viewModel.activeNotes.reduce(0) { $0 + $1.secrets.count }

        VStack(alignment: .leading, spacing: 14) {
            HStack(spacing: 10) {
                Image(systemName: "exclamationmark.shield.fill")
                    .font(.system(size: 20, weight: .bold))
                    .foregroundStyle(Color(pastel: palette.accent))
                VStack(alignment: .leading, spacing: 2) {
                    Text("Saving Paused — Vault Conflict")
                        .font(.nook(size: 16, weight: .bold, design: .rounded))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                    Text("The vault file on disk changed or could not be verified. Nook paused writes so neither version is overwritten silently.")
                        .font(.nook(size: 12))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                }
                Spacer()
            }

            if let err = viewModel.vaultError {
                Text(err)
                    .font(.nook(size: 11.5))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .padding(10)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(Color(pastel: palette.headerBackground), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 9, style: .continuous)
                            .stroke(Color(pastel: palette.border), lineWidth: 1)
                    )
            }

            // Masked side-by-side summary (no secret values exposed)
            HStack(alignment: .top, spacing: 10) {
                comparisonCard(
                    title: "Your Unsaved Session",
                    icon: "doc.badge.clock",
                    lines: [
                        "\(viewModel.activeNotes.count) active notes · \(activeSecretCount) secrets (masked)",
                        "\(viewModel.allFolderNames.count) folders · \(viewModel.quickLaunchItems.count) Quick Launch items",
                        "Status: \(viewModel.savePhase.label)"
                    ]
                )

                comparisonCard(
                    title: "Vault File on Disk",
                    icon: "externaldrive.badge.exclamationmark",
                    lines: diskLines(for: summary)
                )
            }

            if let copies = summary?.conflictCopyPaths, !copies.isEmpty {
                VStack(alignment: .leading, spacing: 4) {
                    Text("Preserved encrypted conflict copies (\(copies.count))")
                        .font(.nook(size: 11.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                    ForEach(copies.prefix(3), id: \.self) { path in
                        Text("• \((path as NSString).lastPathComponent)")
                            .font(.system(size: 11, design: .monospaced))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                            .lineLimit(1)
                    }
                }
                .padding(9)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
            }

            // Option 1: Export encrypted recovery copy
            VStack(alignment: .leading, spacing: 6) {
                Text("Export an encrypted recovery copy of your unsaved session")
                    .font(.nook(size: 12, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                HStack(spacing: 8) {
                    SecureField("Recovery Password (min 6 chars)", text: $recoveryPassphrase)
                        .textFieldStyle(.roundedBorder)
                        .font(.nook(size: 12))
                    Button("Export Recovery Copy…") {
                        runRecoveryExport()
                    }
                    .buttonStyle(.nookTactile)
                    .font(.nook(size: 12, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.accent))
                    .padding(.horizontal, 11)
                    .padding(.vertical, 6)
                    .background(Color(pastel: palette.accentSoft), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                            .stroke(Color(pastel: palette.accent).opacity(0.55), lineWidth: 1.1)
                    )
                    .disabled(recoveryPassphrase.count < 6)
                    .opacity(recoveryPassphrase.count < 6 ? 0.5 : 1.0)
                    .nookControl("Export Encrypted Recovery Copy", hint: "Saves an encrypted backup of your unsaved session")
                }
            }

            if let actionFeedback {
                Text(actionFeedback)
                    .font(.nook(size: 11.5, weight: .medium))
                    .foregroundStyle(actionFeedbackIsError ? Color.red : Color(pastel: palette.accent))
            }

            Divider().overlay(Color(pastel: palette.border).opacity(0.55))

            HStack(spacing: 8) {
                Button("Keep Both & Reload Disk Vault") {
                    if let error = viewModel.preserveLocalAndReloadDiskVault() {
                        actionFeedbackIsError = true
                        actionFeedback = error
                    }
                }
                .buttonStyle(.nookTactile)
                .font(.nook(size: 12, weight: .bold))
                .foregroundStyle(Color.nookOnAccent(for: palette))
                .padding(.horizontal, 12)
                .padding(.vertical, 7)
                .background(Color(pastel: palette.accent), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                .nookControl("Keep Both and Reload Disk Vault", hint: "Encrypts your unsaved edits into a sibling conflict file first, then reloads the disk vault")

                Spacer()

                Button("Keep Editing in Memory") {
                    viewModel.isConflictSheetPresented = false
                }
                .buttonStyle(.nookTactile)
                .font(.nook(size: 12, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.primaryInk))
                .padding(.horizontal, 12)
                .padding(.vertical, 7)
                .background(Color(pastel: palette.idleCard), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .stroke(Color(pastel: palette.border), lineWidth: 1)
                )
                .nookControl("Keep Editing in Memory", hint: "Closes this dialog without discarding your unsaved edits")
            }
        }
        .padding(18)
        .frame(width: 560)
        .background(Color(pastel: palette.windowBackground), in: RoundedRectangle(cornerRadius: 16, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 16, style: .continuous)
                .stroke(Color(pastel: palette.border), lineWidth: 1.2)
        )
        .shadow(color: Color.black.opacity(palette.isDark ? 0.45 : 0.18), radius: 22, x: 0, y: 8)
    }

    private func comparisonCard(title: String, icon: String, lines: [String]) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 6) {
                Image(systemName: icon)
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.accent))
                Text(title)
                    .font(.nook(size: 12.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
            }
            ForEach(lines, id: \.self) { line in
                Text(line)
                    .font(.nook(size: 11.5))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
        .padding(11)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 10, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 1)
        )
    }

    private func diskLines(for summary: VaultDiskConflictSummary?) -> [String] {
        guard let summary else {
            return ["Disk metadata unavailable."]
        }
        var result: [String] = []
        result.append("File: \((summary.vaultPath as NSString).lastPathComponent)")
        if summary.fileExists {
            if let size = summary.fileSizeBytes {
                let formattedSize = ByteCountFormatter.string(fromByteCount: size, countStyle: .file)
                if let modified = summary.modifiedAt {
                    let df = DateFormatter()
                    df.dateStyle = .short
                    df.timeStyle = .medium
                    result.append("\(formattedSize) · Modified \(df.string(from: modified))")
                } else {
                    result.append("Size: \(formattedSize)")
                }
            }
            if let header = summary.headerDescription {
                result.append("Format: \(header)")
            }
        }
        if let readError = summary.readError {
            result.append("Warning: \(readError)")
        }
        return result
    }

    private func runRecoveryExport() {
        guard recoveryPassphrase.count >= 6 else { return }
        let panel = NSSavePanel()
        panel.title = "Export Encrypted Recovery Copy"
        panel.nameFieldStringValue = "nook-recovery-\(ISO8601DateFormatter().string(from: Date()).prefix(10)).nookbackup"
        panel.allowedContentTypes = [UTType(filenameExtension: "nookbackup") ?? .data]
        viewModel.isPresentingFileDialog = true
        let response = panel.runModal()
        viewModel.isPresentingFileDialog = false
        guard response == .OK, let url = panel.url else { return }
        do {
            try viewModel.exportRecoveryCopy(to: url, passphrase: recoveryPassphrase)
            recoveryPassphrase = ""
            actionFeedbackIsError = false
            actionFeedback = "Exported encrypted recovery copy: \(url.lastPathComponent)"
        } catch {
            actionFeedbackIsError = true
            actionFeedback = error.localizedDescription
        }
    }
}
