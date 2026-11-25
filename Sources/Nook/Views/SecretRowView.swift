import NookCore
import SwiftUI

/// Single key-value secret row supporting live TOTP 2FA codes, token expiry, rotation history, hygiene pills, and click-to-copy.
struct SecretRowView: View {
    let entry: SecretEntry
    let palette: PastelPalette
    let isRevealed: Bool
    let isQuickPasteTarget: Bool
    let isReused: Bool
    let labelBinding: Binding<String>
    let valueBinding: Binding<String>
    let onToggleVisibility: () -> Void
    let onCopy: () -> Void
    let onCopyRawSeed: () -> Void
    let onGenerate: () -> Void
    let onSetExpiry: (Date?) -> Void
    let onRestoreHistory: (SecretHistoryItem) -> Void
    let onClearHistory: () -> Void
    let onCopyRawValue: (String, String) -> Void
    let onAutoType: () -> Void
    let onDelete: () -> Void

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var isHovered = false
    @State private var justCopied = false
    @State private var isShowingLifecyclePopover = false
    @State private var isShowingJwtPopover = false

    private var jwtInfo: JwtInspectionResult? {
        DevCryptoToolkit.inspectJWT(entry.value)
    }

    private var totpConfig: TOTPConfiguration? {
        TOTPGenerator.configuration(for: entry)
    }

    private var expiryState: SecretExpiryState? {
        entry.expiryState()
    }

    var body: some View {
        HStack(spacing: 8) {
            HStack(spacing: 4) {
                if isQuickPasteTarget {
                    Text("⏎")
                        .font(.system(size: 10, weight: .bold, design: .monospaced))
                        .foregroundStyle(Color(pastel: palette.accent))
                        .padding(.horizontal, 4)
                        .padding(.vertical, 1)
                        .background(Color(pastel: palette.accentSoft), in: RoundedRectangle(cornerRadius: 4, style: .continuous))
                        .help("Press Return in search to copy this secret")
                }

                TextField("Label", text: labelBinding)
                    .textFieldStyle(.plain)
                    .font(.system(size: 11.5, weight: .medium, design: .monospaced))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
            }
            .frame(width: 152, alignment: .leading)
            .help(entry.label)

            Divider()
                .frame(height: 14)
                .overlay(Color(pastel: palette.border).opacity(0.6))

            valueSurface

            statusBadges

            HStack(spacing: 4) {
                if let jwt = jwtInfo {
                    Button {
                        isShowingJwtPopover.toggle()
                    } label: {
                        Text(jwt.isExpired() ? "JWT!" : "JWT")
                            .font(.system(size: 9.5, weight: .bold, design: .monospaced))
                            .foregroundStyle(jwt.isExpired() ? Color.red : Color(pastel: palette.accent))
                            .padding(.horizontal, 6)
                            .padding(.vertical, 3)
                            .background(
                                jwt.isExpired() ? Color.red.opacity(0.12) : Color(pastel: palette.accentSoft),
                                in: Capsule()
                            )
                    }
                    .buttonStyle(.plain)
                    .help("Inspect JWT header, claims & expiration locally offline")
                    .popover(isPresented: $isShowingJwtPopover, arrowEdge: .bottom) {
                        VStack(alignment: .leading, spacing: 8) {
                            HStack {
                                Text("Offline JWT Inspector (\(jwt.algorithm))")
                                    .font(.system(size: 12.5, weight: .semibold))
                                Spacer()
                                Text(jwt.expirySummary())
                                    .font(.system(size: 10.5, weight: .semibold))
                                    .foregroundStyle(jwt.isExpired() ? Color.red : Color(pastel: palette.accent))
                            }
                            if let iss = jwt.issuer {
                                Text("Issuer: \(iss)").font(.system(size: 11, design: .monospaced))
                            }
                            if let sub = jwt.subject {
                                Text("Subject: \(sub)").font(.system(size: 11, design: .monospaced))
                            }
                            if let aud = jwt.audience {
                                Text("Audience: \(aud)").font(.system(size: 11, design: .monospaced))
                            }
                            Divider()
                            ScrollView {
                                Text(jwt.payloadJson)
                                    .font(.system(size: 10.5, design: .monospaced))
                                    .textSelection(.enabled)
                                    .frame(maxWidth: .infinity, alignment: .leading)
                            }
                            .frame(maxHeight: 160)
                        }
                        .padding(12)
                        .frame(width: 310)
                    }
                }

                if isHovered && !entry.value.isEmpty {
                    Button(action: onAutoType) {
                        Image(systemName: "keyboard")
                            .font(.system(size: 10.5))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                            .frame(width: 22, height: 22)
                            .background(Color(pastel: palette.idleCard), in: RoundedRectangle(cornerRadius: 6, style: .continuous))
                    }
                    .buttonStyle(.nookTactile)
                    .transition(reduceMotion ? .opacity : .opacity.combined(with: .scale(scale: 0.85)))
                    .help("Zero-clipboard Auto-Type into previous app")
                }

                let hasLifecycleMetadata = (entry.expiresAt != nil) || !entry.previousValues.isEmpty
                if isHovered || hasLifecycleMetadata || isShowingLifecyclePopover {
                    Button {
                        isShowingLifecyclePopover.toggle()
                    } label: {
                        Image(systemName: entry.previousValues.isEmpty ? "calendar.badge.clock" : "clock.arrow.circlepath")
                            .font(.system(size: 11))
                            .foregroundStyle(Color(pastel: hasLifecycleMetadata ? palette.accent : palette.secondaryInk))
                            .frame(width: 22, height: 22)
                            .background(
                                Color(pastel: hasLifecycleMetadata ? palette.accentSoft : palette.idleCard).opacity(0.75),
                                in: RoundedRectangle(cornerRadius: 6, style: .continuous)
                            )
                    }
                    .buttonStyle(.nookTactile)
                    .transition(reduceMotion ? .opacity : .opacity.combined(with: .scale(scale: 0.85)))
                    .help("Token expiry & rotation history")
                    .popover(isPresented: $isShowingLifecyclePopover, arrowEdge: .bottom) {
                        SecretLifecyclePopover(
                            entry: entry,
                            hasTOTP: totpConfig != nil,
                            palette: palette,
                            onSetExpiry: onSetExpiry,
                            onRestoreHistory: { item in
                                onRestoreHistory(item)
                                isShowingLifecyclePopover = false
                            },
                            onClearHistory: onClearHistory,
                            onCopyRawSeed: {
                                onCopyRawSeed()
                                isShowingLifecyclePopover = false
                            },
                            onCopyHistoryValue: { val in
                                onCopyRawValue(val, "\(entry.label) (previous)")
                            }
                        )
                    }
                }

                if (isHovered || entry.value.isEmpty) && totpConfig == nil {
                    Button(action: onGenerate) {
                        Image(systemName: "wand.and.stars")
                            .font(.system(size: 11))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                            .frame(width: 22, height: 22)
                            .background(Color(pastel: palette.accentSoft).opacity(0.6), in: RoundedRectangle(cornerRadius: 6, style: .continuous))
                    }
                    .buttonStyle(.nookTactile)
                    .transition(reduceMotion ? .opacity : .opacity.combined(with: .scale(scale: 0.85)))
                    .help("Generate & rotate random secret (retains previous value in history)")
                }

                Button {
                    withAnimation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion)) {
                        onToggleVisibility()
                    }
                } label: {
                    Image(systemName: isRevealed ? "eye.slash" : "eye")
                        .font(.system(size: 11.5))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                        .contentTransition(.symbolEffect(.replace))
                        .frame(width: 22, height: 22)
                        .background(
                            palette.isDark ? Color.white.opacity(0.08) : Color.black.opacity(0.04),
                            in: RoundedRectangle(cornerRadius: 6, style: .continuous)
                        )
                }
                .buttonStyle(.nookTactile)
                .help(isRevealed ? (totpConfig != nil ? "Show live 2FA code" : "Mask secret") : (totpConfig != nil ? "Edit 2FA Base32 / otpauth seed" : "Reveal secret"))

                Button(action: triggerCopy) {
                    HStack(spacing: 3) {
                        Image(systemName: justCopied ? "checkmark" : "doc.on.doc")
                            .font(.system(size: 10.5, weight: .semibold))
                            .contentTransition(.symbolEffect(.replace))
                        Text(justCopied ? "Copied" : (totpConfig != nil ? "2FA" : "Copy"))
                            .font(.system(size: 11, weight: .semibold))
                    }
                    .foregroundStyle(Color(pastel: justCopied ? palette.accent : palette.primaryInk))
                    .padding(.horizontal, 8)
                    .padding(.vertical, 4)
                    .background(
                        Color(pastel: palette.accentSoft).opacity(justCopied ? 1.0 : 0.85),
                        in: RoundedRectangle(cornerRadius: 7, style: .continuous)
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 7, style: .continuous)
                            .stroke(Color(pastel: palette.accent).opacity(justCopied ? 0.65 : 0), lineWidth: 1)
                    )
                }
                .buttonStyle(.nookTactile)
                .scaleEffect(justCopied && !reduceMotion ? 1.05 : 1.0)
                .disabled(entry.value.isEmpty)
                .opacity(entry.value.isEmpty ? 0.45 : 1)
                .help(totpConfig != nil ? "Copy live 6-digit 2FA code" : "Copy value to clipboard")

                if isHovered {
                    Button(action: onDelete) {
                        Image(systemName: "xmark")
                            .font(.system(size: 10, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                            .frame(width: 20, height: 20)
                    }
                    .buttonStyle(.nookTactile)
                    .transition(reduceMotion ? .opacity : .opacity.combined(with: .scale(scale: 0.85)))
                    .help("Remove secret row")
                }
            }
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 7)
        .background(
            Color(pastel: palette.secretRowBackground),
            in: RoundedRectangle(cornerRadius: 11, style: .continuous)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 11, style: .continuous)
                .stroke(
                    Color(pastel: (justCopied || isQuickPasteTarget) ? palette.accent : palette.border)
                        .opacity((justCopied || isQuickPasteTarget) ? 0.95 : (isHovered ? 0.95 : 0.65)),
                    lineWidth: (justCopied || isQuickPasteTarget) ? 1.4 : 1
                )
        )
        .shadow(
            color: Color(pastel: (justCopied || isQuickPasteTarget) ? palette.accent : palette.primaryInk)
                .opacity(justCopied ? 0.16 : (isHovered ? (palette.isDark ? 0.22 : 0.06) : 0)),
            radius: justCopied ? 7 : (isHovered ? 5 : 0),
            x: 0,
            y: isHovered ? 2 : 0
        )
        .animation(NookMotion.resolve(NookMotion.bouncy, reduceMotion: reduceMotion), value: justCopied)
        .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: isHovered)
        .onHover { hovering in
            isHovered = hovering
        }
    }

    @ViewBuilder
    private var valueSurface: some View {
        if isRevealed {
            TextField(
                entry.label.lowercased().contains("2fa") || entry.label.lowercased().contains("totp")
                    ? "Paste Base32 2FA key or otpauth://totp/… URI"
                    : "Paste password, API key, token…",
                text: valueBinding
            )
            .textFieldStyle(.plain)
            .font(.system(size: 12.5, weight: .regular, design: .monospaced))
            .foregroundStyle(Color(pastel: palette.primaryInk))
            .frame(maxWidth: .infinity, alignment: .leading)
            .transition(.opacity)
        } else if let config = totpConfig {
            TimelineView(.periodic(from: .now, by: 1.0)) { context in
                let snap = TOTPGenerator.snapshot(for: config, at: context.date)
                Button(action: triggerCopy) {
                    HStack(spacing: 8) {
                        ZStack {
                            Circle()
                                .stroke(Color(pastel: palette.border).opacity(0.55), lineWidth: 2.2)
                            Circle()
                                .trim(from: 0, to: snap.progress)
                                .stroke(
                                    snap.secondsRemaining <= 5
                                        ? Color.orange
                                        : Color(pastel: palette.accent),
                                    style: StrokeStyle(lineWidth: 2.2, lineCap: .round)
                                )
                                .rotationEffect(.degrees(-90))
                                .animation(reduceMotion ? nil : .linear(duration: 0.95), value: snap.progress)
                        }
                        .frame(width: 15, height: 15)

                        Text(snap.formattedCode)
                            .font(.system(size: 13.5, weight: .bold, design: .monospaced))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                            .contentTransition(.numericText())
                            .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: snap.code)

                        Text("\(snap.secondsRemaining)s")
                            .font(.system(size: 10.5, weight: .medium, design: .monospaced))
                            .foregroundStyle(snap.secondsRemaining <= 5 ? Color.orange : Color(pastel: palette.secondaryInk))
                            .contentTransition(.numericText())

                        Spacer(minLength: 0)
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.nookCard)
                .help("Click to copy live 2FA code (\(snap.code))")
            }
            .transition(.opacity)
        } else {
            Button(action: triggerCopy) {
                HStack {
                    Text(entry.value.isEmpty ? "Empty secret" : "••••••••••••")
                        .font(.system(size: 12.5, weight: .medium, design: .monospaced))
                        .foregroundStyle(
                            Color(pastel: entry.value.isEmpty ? palette.secondaryInk : palette.primaryInk)
                        )
                    Spacer(minLength: 0)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.nookCard)
            .transition(.opacity)
            .help("Click to copy without revealing")
        }
    }

    @ViewBuilder
    private var statusBadges: some View {
        HStack(spacing: 4) {
            if isReused {
                Text("Reused")
                    .font(.system(size: 9.5, weight: .semibold))
                    .foregroundStyle(
                        palette.isDark
                            ? Color(red: 0.85, green: 0.71, blue: 0.98)
                            : Color(red: 0.58, green: 0.30, blue: 0.68)
                    )
                    .padding(.horizontal, 6)
                    .padding(.vertical, 2)
                    .background(
                        palette.isDark
                            ? Color(red: 0.58, green: 0.30, blue: 0.68).opacity(0.32)
                            : Color(red: 0.93, green: 0.87, blue: 0.98),
                        in: Capsule()
                    )
                    .help("This password/secret value is reused in another note")
            }

            if let expiry = expiryState {
                let style = expiryColors(for: expiry)
                Text(expiry.badgeLabel)
                    .font(.system(size: 9.5, weight: .semibold))
                    .foregroundStyle(style.fg)
                    .padding(.horizontal, 6)
                    .padding(.vertical, 2)
                    .background(style.bg, in: Capsule())
            }
        }
    }

    private func expiryColors(for state: SecretExpiryState) -> (fg: Color, bg: Color) {
        switch state {
        case .expired:
            if palette.isDark {
                return (Color(red: 1.0, green: 0.62, blue: 0.66), Color(red: 0.76, green: 0.18, blue: 0.24).opacity(0.32))
            }
            return (Color(red: 0.76, green: 0.18, blue: 0.24), Color(red: 0.99, green: 0.87, blue: 0.89))
        case .expiringSoon:
            if palette.isDark {
                return (Color(red: 1.0, green: 0.82, blue: 0.50), Color(red: 0.72, green: 0.42, blue: 0.08).opacity(0.32))
            }
            return (Color(red: 0.72, green: 0.42, blue: 0.08), Color(red: 0.99, green: 0.93, blue: 0.82))
        case .valid:
            return (Color(pastel: palette.secondaryInk), Color(pastel: palette.headerBackground))
        }
    }

    private func triggerCopy() {
        guard !entry.value.isEmpty else { return }
        onCopy()
        withAnimation(NookMotion.resolve(NookMotion.bouncy, reduceMotion: reduceMotion)) {
            justCopied = true
        }
        Task { @MainActor in
            try? await Task.sleep(for: .seconds(1.2))
            withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                justCopied = false
            }
        }
    }
}

private struct SecretLifecyclePopover: View {
    let entry: SecretEntry
    let hasTOTP: Bool
    let palette: PastelPalette
    let onSetExpiry: (Date?) -> Void
    let onRestoreHistory: (SecretHistoryItem) -> Void
    let onClearHistory: () -> Void
    let onCopyRawSeed: () -> Void
    let onCopyHistoryValue: (String) -> Void

    @State private var customDate: Date
    @State private var revealedHistoryIDs: Set<UUID> = []

    init(
        entry: SecretEntry,
        hasTOTP: Bool,
        palette: PastelPalette,
        onSetExpiry: @escaping (Date?) -> Void,
        onRestoreHistory: @escaping (SecretHistoryItem) -> Void,
        onClearHistory: @escaping () -> Void,
        onCopyRawSeed: @escaping () -> Void,
        onCopyHistoryValue: @escaping (String) -> Void
    ) {
        self.entry = entry
        self.hasTOTP = hasTOTP
        self.palette = palette
        self.onSetExpiry = onSetExpiry
        self.onRestoreHistory = onRestoreHistory
        self.onClearHistory = onClearHistory
        self.onCopyRawSeed = onCopyRawSeed
        self.onCopyHistoryValue = onCopyHistoryValue
        _customDate = State(initialValue: entry.expiresAt ?? Date().addingTimeInterval(30 * 86_400))
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 11) {
            Text("Token Expiry & Rotation History")
                .font(.system(size: 12.5, weight: .semibold, design: .rounded))
                .foregroundStyle(Color(pastel: palette.primaryInk))

            // Preset Expiry Buttons
            VStack(alignment: .leading, spacing: 6) {
                Text("Expiration Reminder")
                    .font(.system(size: 11, weight: .medium))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))

                HStack(spacing: 5) {
                    ForEach([7, 30, 60, 90], id: \.self) { days in
                        Button("+\(days)d") {
                            let target = Date().addingTimeInterval(Double(days) * 86_400)
                            customDate = target
                            onSetExpiry(target)
                        }
                        .buttonStyle(.plain)
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.accent))
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3.5)
                        .background(Color(pastel: palette.accentSoft), in: Capsule())
                    }

                    if entry.expiresAt != nil {
                        Button("Clear") {
                            onSetExpiry(nil)
                        }
                        .buttonStyle(.plain)
                        .font(.system(size: 11))
                        .foregroundStyle(Color.red.opacity(0.85))
                        .padding(.horizontal, 6)
                    }
                }

                HStack(spacing: 8) {
                    DatePicker(
                        "Custom",
                        selection: $customDate,
                        displayedComponents: [.date]
                    )
                    .labelsHidden()
                    .datePickerStyle(.compact)

                    Button("Set Date") {
                        onSetExpiry(customDate)
                    }
                    .buttonStyle(.plain)
                    .font(.system(size: 11, weight: .medium))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .padding(.horizontal, 8)
                    .padding(.vertical, 3.5)
                    .background(Color(pastel: palette.idleCard), in: RoundedRectangle(cornerRadius: 6, style: .continuous))
                }
            }

            if hasTOTP {
                Divider()
                Button {
                    onCopyRawSeed()
                } label: {
                    Label("Copy Raw 2FA Seed / URI", systemImage: "key.horizontal")
                        .font(.system(size: 11.5, weight: .medium))
                        .foregroundStyle(Color(pastel: palette.accent))
                }
                .buttonStyle(.plain)
            }

            Divider()

            VStack(alignment: .leading, spacing: 6) {
                HStack {
                    Text("Previous Rotated Values (\(entry.previousValues.count))")
                        .font(.system(size: 11, weight: .medium))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                    Spacer()
                    if !entry.previousValues.isEmpty {
                        Button("Clear History", action: onClearHistory)
                            .buttonStyle(.plain)
                            .font(.system(size: 10.5))
                            .foregroundStyle(Color.red.opacity(0.8))
                    }
                }

                if entry.previousValues.isEmpty {
                    Text("When you rotate or replace this secret, up to 5 previous values are saved here for instant rollback.")
                        .font(.system(size: 11))
                        .foregroundStyle(Color(pastel: palette.secondaryInk).opacity(0.85))
                        .fixedSize(horizontal: false, vertical: true)
                } else {
                    ForEach(entry.previousValues) { item in
                        let shown = revealedHistoryIDs.contains(item.id)
                        HStack(spacing: 6) {
                            Text(shown ? item.value : "••••••••")
                                .font(.system(size: 11, design: .monospaced))
                                .foregroundStyle(Color(pastel: palette.primaryInk))
                                .lineLimit(1)
                                .truncationMode(.middle)
                                .frame(maxWidth: .infinity, alignment: .leading)

                            Text(item.rotatedAt, style: .relative)
                                .font(.system(size: 10))
                                .foregroundStyle(Color(pastel: palette.secondaryInk))

                            Button {
                                if shown {
                                    revealedHistoryIDs.remove(item.id)
                                } else {
                                    revealedHistoryIDs.insert(item.id)
                                }
                            } label: {
                                Image(systemName: shown ? "eye.slash" : "eye")
                                    .font(.system(size: 10.5))
                            }
                            .buttonStyle(.plain)

                            Button("Copy") {
                                onCopyHistoryValue(item.value)
                            }
                            .buttonStyle(.plain)
                            .font(.system(size: 10.5, weight: .medium))
                            .foregroundStyle(Color(pastel: palette.accent))

                            Button("Restore") {
                                onRestoreHistory(item)
                            }
                            .buttonStyle(.plain)
                            .font(.system(size: 10.5, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                            .padding(.horizontal, 6)
                            .padding(.vertical, 2)
                            .background(Color(pastel: palette.accentSoft), in: Capsule())
                        }
                        .padding(.horizontal, 7)
                        .padding(.vertical, 4)
                        .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 7, style: .continuous))
                    }
                }
            }
        }
        .padding(13)
        .frame(width: 340)
        .background(Color(pastel: palette.windowBackground))
    }
}
