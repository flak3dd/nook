import AppKit
import NookCore
import SwiftUI

/// Customizable bottom pastel dock for 1-click launching saved IPs, servers, SSH targets, and domains with live TCP health dots and ⌘1–⌘9 shortcuts.
struct QuickLaunchBarView: View {
    @Bindable var viewModel: VaultViewModel

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var editorDraft: QuickLaunchDraft?
    @State private var hoveredID: UUID?
    @State private var refreshSpin: Double = 0

    private var palette: PastelPalette { viewModel.palette }

    var body: some View {
        let isCollapsed = viewModel.settings.isQuickLaunchCollapsed
        Group {
            if isCollapsed {
                HStack(spacing: 8) {
                    Image(systemName: "bolt.horizontal.fill")
                        .font(.system(size: 10, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.accent))
                    Text("Quick Launch")
                        .font(.nook(size: 11, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                    Text("\(viewModel.quickLaunchItems.count) \(viewModel.quickLaunchItems.count == 1 ? "endpoint" : "endpoints") · ⌘1–9 active")
                        .font(.nook(size: 10.5))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                    Spacer()
                    Button {
                        withAnimation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion)) {
                            viewModel.updateSettings { $0.isQuickLaunchCollapsed = false }
                        }
                    } label: {
                        HStack(spacing: 4) {
                            Text("Show")
                                .font(.nook(size: 11, weight: .semibold))
                            Image(systemName: "chevron.up")
                                .font(.system(size: 9, weight: .bold))
                        }
                        .foregroundStyle(Color(pastel: palette.accent))
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3)
                        .background(Color(pastel: palette.accentSoft), in: Capsule())
                    }
                    .buttonStyle(.nookTactile)
                    .nookControl("Show Quick Launch bar", hint: "Expands the Quick Launch endpoints bar")
                }
                .padding(.horizontal, 14)
                .padding(.vertical, 4)
            } else {
                HStack(spacing: 7) {
                    HStack(spacing: 4) {
                        Button {
                            withAnimation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion)) {
                                viewModel.updateSettings { $0.isQuickLaunchCollapsed = true }
                            }
                        } label: {
                            Image(systemName: "chevron.down")
                                .font(.system(size: 9, weight: .bold))
                                .foregroundStyle(Color(pastel: palette.secondaryInk))
                                .frame(width: 16, height: 16)
                        }
                        .buttonStyle(.nookTactile)
                        .accessibilityLabel("Collapse Quick Launch bar")
                        .help("Collapse Quick Launch bar to free vertical space")

                        Image(systemName: "bolt.horizontal.fill")
                            .font(.system(size: 10, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.accent))
                        Text("Quick")
                            .font(.system(size: 10.5, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))

                        Button {
                            if !reduceMotion {
                                withAnimation(.spring(response: 0.42, dampingFraction: 0.72)) {
                                    refreshSpin += 360
                                }
                            }
                            viewModel.refreshEndpointHealth()
                        } label: {
                            Image(systemName: "arrow.clockwise")
                                .font(.system(size: 9.5, weight: .bold))
                                .foregroundStyle(Color(pastel: palette.secondaryInk))
                                .rotationEffect(.degrees(refreshSpin))
                                .frame(width: 16, height: 16)
                        }
                        .buttonStyle(.nookTactile)
                        .accessibilityLabel("Refresh endpoint health")
                        .help("Re-check live endpoint reachability & latency")
                    }
                    .padding(.leading, 6)
                    .padding(.trailing, 4)
                    .padding(.vertical, 3.5)
                    .background(Color(pastel: palette.accentSoft).opacity(0.65), in: RoundedRectangle(cornerRadius: 7, style: .continuous))

                    ScrollView(.horizontal, showsIndicators: false) {
                        HStack(spacing: 6) {
                            if viewModel.quickLaunchItems.isEmpty {
                                Button {
                                    editorDraft = QuickLaunchDraft()
                                } label: {
                                    Text("Add an IP address or endpoint domain for 1-click launch…")
                                        .font(.system(size: 11))
                                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                                        .padding(.horizontal, 8)
                                        .padding(.vertical, 4)
                                }
                                .buttonStyle(.nookTactile)
                            } else {
                                ForEach(Array(viewModel.quickLaunchItems.enumerated()), id: \.element.id) { index, item in
                                    quickLaunchPill(
                                        item: item,
                                        index: index,
                                        total: viewModel.quickLaunchItems.count,
                                        health: viewModel.endpointStatuses[item.id]
                                    )
                                }
                            }
                        }
                        .padding(.vertical, 2)
                        .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: viewModel.quickLaunchItems.map(\.id))
                    }

                    Button {
                        editorDraft = QuickLaunchDraft()
                    } label: {
                        HStack(spacing: 4) {
                            Image(systemName: "plus")
                                .font(.system(size: 10, weight: .bold))
                            Text("Endpoint")
                                .font(.system(size: 11, weight: .medium))
                        }
                        .foregroundStyle(Color(pastel: palette.accent))
                        .padding(.horizontal, 9)
                        .padding(.vertical, 4.5)
                        .background(Color(pastel: palette.accentSoft), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                        .overlay(
                            RoundedRectangle(cornerRadius: 8, style: .continuous)
                                .strokeBorder(Color(pastel: palette.border).opacity(0.8), lineWidth: 1)
                        )
                    }
                    .buttonStyle(.nookTactile)
                    .help("Add custom IP address, port, or domain shortcut")
                    .popover(item: $editorDraft, arrowEdge: .top) { draft in
                        QuickLaunchEditorPopover(
                            draft: draft,
                            palette: palette,
                            onSave: { saved in
                                if draft.existingID == nil {
                                    viewModel.addQuickLaunch(saved)
                                } else {
                                    viewModel.updateQuickLaunch(saved)
                                }
                                editorDraft = nil
                            },
                            onDelete: draft.existingID == nil ? nil : {
                                if let existingID = draft.existingID {
                                    viewModel.deleteQuickLaunch(id: existingID)
                                }
                                editorDraft = nil
                            },
                            onCancel: {
                                editorDraft = nil
                            }
                        )
                    }
                }
                .padding(.horizontal, 14)
                .padding(.vertical, 6)
            }
        }
        .background(Color(pastel: palette.sidebarBackground).opacity(0.82))
    }

    @ViewBuilder
    private func quickLaunchPill(
        item: QuickLaunchItem,
        index: Int,
        total: Int,
        health: EndpointHealthStatus?
    ) -> some View {
        let isHovered = hoveredID == item.id
        let colorStyle = item.color?.visualStyle
        let pillBackground = colorStyle.map { isHovered ? $0.hoverBackground : $0.background }
            ?? (isHovered ? palette.accentSoft : palette.idleCard)
        let pillBorder = colorStyle?.border ?? palette.border
        let pillInk = colorStyle?.ink ?? palette.primaryInk
        let pillAccent = colorStyle?.accent ?? palette.accent
        let pillSecondaryInk = colorStyle.map { $0.ink } ?? palette.secondaryInk

        Button {
            if NSEvent.modifierFlags.contains(.option) {
                viewModel.copyQuickLaunchAddress(item)
            } else {
                viewModel.openQuickLaunch(item)
            }
        } label: {
            HStack(spacing: 5) {
                if let colorStyle {
                    Capsule()
                        .fill(Color(pastel: colorStyle.accent))
                        .frame(width: 3, height: 13)
                }

                statusDot(for: health)

                Image(systemName: item.kind.systemImage)
                    .font(.system(size: 10.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: pillAccent))

                Text(item.title)
                    .font(.system(size: 11.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: pillInk))
                    .lineLimit(1)

                if item.compactAddressLabel.caseInsensitiveCompare(item.title) != .orderedSame {
                    Text(item.compactAddressLabel)
                        .font(.system(size: 10, design: .monospaced))
                        .foregroundStyle(Color(pastel: pillSecondaryInk).opacity(colorStyle == nil ? 1.0 : 0.78))
                        .lineLimit(1)
                }

                if case .online(let ms) = health {
                    Text("\(ms)ms")
                        .font(.system(size: 9.5, weight: .medium, design: .monospaced))
                        .foregroundStyle(
                            (colorStyle == nil && palette.isDark)
                                ? Color(red: 0.44, green: 0.88, blue: 0.64)
                                : Color(red: 0.14, green: 0.54, blue: 0.34)
                        )
                }

                if index < 9 {
                    Text("⌘\(index + 1)")
                        .font(.system(size: 9.5, weight: .semibold, design: .monospaced))
                        .foregroundStyle(Color(pastel: pillSecondaryInk).opacity(0.85))
                        .padding(.horizontal, 4)
                        .padding(.vertical, 1)
                        .background(
                            (colorStyle == nil
                                ? Color(pastel: palette.headerBackground).opacity(0.85)
                                : Color.white.opacity(0.55)),
                            in: RoundedRectangle(cornerRadius: 4, style: .continuous)
                        )
                }
            }
            .padding(.horizontal, 8.5)
            .padding(.vertical, 4.5)
            .background(
                Color(pastel: pillBackground),
                in: RoundedRectangle(cornerRadius: 8, style: .continuous)
            )
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .strokeBorder(Color(pastel: pillBorder).opacity(isHovered ? 1.0 : 0.85), lineWidth: colorStyle == nil ? 1 : 1.15)
            )
            .shadow(
                color: Color(pastel: pillAccent).opacity(isHovered ? (palette.isDark ? 0.25 : 0.14) : 0),
                radius: isHovered ? 5 : 0,
                x: 0,
                y: isHovered ? 2 : 0
            )
        }
        .buttonStyle(.nookDockChip)
        .animation(NookMotion.resolve(NookMotion.gentle, reduceMotion: reduceMotion), value: isHovered)
        .onHover { inside in
            hoveredID = inside ? item.id : (hoveredID == item.id ? nil : hoveredID)
        }
        .help(tooltipText(for: item, index: index, health: health))
        .contextMenu {
            Button("Open Endpoint", systemImage: "arrow.up.right.square") {
                viewModel.openQuickLaunch(item)
            }
            Button("Copy Address", systemImage: "doc.on.doc") {
                viewModel.copyQuickLaunchAddress(item)
            }
            Button("Re-check Status", systemImage: "arrow.clockwise") {
                viewModel.refreshEndpointHealth()
            }
            Divider()
            Menu {
                Button {
                    viewModel.setQuickLaunchColor(nil, for: item.id)
                } label: {
                    if item.color == nil {
                        Label("Theme Default", systemImage: "checkmark")
                    } else {
                        Text("Theme Default")
                    }
                }
                Divider()
                ForEach(QuickLaunchColor.allCases) { colorOption in
                    Button {
                        viewModel.setQuickLaunchColor(colorOption, for: item.id)
                    } label: {
                        if item.color == colorOption {
                            Label(colorOption.displayName, systemImage: "checkmark")
                        } else {
                            Text(colorOption.displayName)
                        }
                    }
                }
            } label: {
                Label("Color Tag", systemImage: "paintpalette")
            }
            Button("Edit…", systemImage: "pencil") {
                editorDraft = QuickLaunchDraft(item: item)
            }
            if index > 0 {
                Button("Move Left", systemImage: "arrow.left") {
                    viewModel.moveQuickLaunch(id: item.id, offset: -1)
                }
            }
            if index < total - 1 {
                Button("Move Right", systemImage: "arrow.right") {
                    viewModel.moveQuickLaunch(id: item.id, offset: 1)
                }
            }
            Divider()
            Button("Remove", systemImage: "trash", role: .destructive) {
                viewModel.deleteQuickLaunch(id: item.id)
            }
        }
    }

    @ViewBuilder
    private func statusDot(for health: EndpointHealthStatus?) -> some View {
        switch health {
        case .online:
            Circle()
                .fill(Color(red: 0.20, green: 0.74, blue: 0.48))
                .frame(width: 6.5, height: 6.5)
        case .checking:
            NookBreathingDot(color: Color(red: 0.92, green: 0.68, blue: 0.24), size: 6.5)
        case .offline:
            Circle()
                .fill(Color(red: 0.86, green: 0.42, blue: 0.46).opacity(0.85))
                .frame(width: 6.5, height: 6.5)
        case nil:
            Circle()
                .fill(Color(pastel: palette.secondaryInk).opacity(0.35))
                .frame(width: 6.5, height: 6.5)
        }
    }

    private func tooltipText(for item: QuickLaunchItem, index: Int, health: EndpointHealthStatus?) -> String {
        let urlPart = item.resolvedURL?.absoluteString ?? item.address
        let statusPart: String = {
            switch health {
            case .online(let ms): return "Online (\(ms)ms TCP)"
            case .checking: return "Checking reachability…"
            case .offline: return "Unreachable / offline"
            case nil: return "Not checked yet"
            }
        }()
        let shortcutPart = index < 9 ? " · Shortcut ⌘\(index + 1)" : ""
        return "\(urlPart)\n\(statusPart)\(shortcutPart)\nClick to open · Option-click to copy · Right-click to edit"
    }
}

private struct QuickLaunchDraft: Identifiable {
    let id: UUID
    let existingID: UUID?
    let title: String
    let address: String
    let kind: QuickLaunchKind
    let color: QuickLaunchColor?

    init() {
        self.id = UUID()
        self.existingID = nil
        self.title = ""
        self.address = ""
        self.kind = .web
        self.color = nil
    }

    init(item: QuickLaunchItem) {
        self.id = item.id
        self.existingID = item.id
        self.title = item.title
        self.address = item.address
        self.kind = item.kind
        self.color = item.color
    }
}

private struct QuickLaunchEditorPopover: View {
    let draft: QuickLaunchDraft
    let palette: PastelPalette
    let onSave: (QuickLaunchItem) -> Void
    let onDelete: (() -> Void)?
    let onCancel: () -> Void

    @State private var title: String
    @State private var address: String
    @State private var kind: QuickLaunchKind
    @State private var color: QuickLaunchColor?

    private static let allKinds: [QuickLaunchKind] = [.web, .server, .terminal, .database, .cloud]

    init(
        draft: QuickLaunchDraft,
        palette: PastelPalette,
        onSave: @escaping (QuickLaunchItem) -> Void,
        onDelete: (() -> Void)?,
        onCancel: @escaping () -> Void
    ) {
        self.draft = draft
        self.palette = palette
        self.onSave = onSave
        self.onDelete = onDelete
        self.onCancel = onCancel
        _title = State(initialValue: draft.title)
        _address = State(initialValue: draft.address)
        _kind = State(initialValue: draft.kind)
        _color = State(initialValue: draft.color)
    }

    private var candidateItem: QuickLaunchItem {
        let trimmedAddress = address.trimmingCharacters(in: .whitespacesAndNewlines)
        let trimmedTitle = title.trimmingCharacters(in: .whitespacesAndNewlines)
        let fallbackTitle = QuickLaunchItem(title: trimmedAddress, address: trimmedAddress, kind: kind, color: color).compactAddressLabel
        return QuickLaunchItem(
            id: draft.existingID ?? UUID(),
            title: trimmedTitle.isEmpty ? (fallbackTitle.isEmpty ? "Endpoint" : fallbackTitle) : trimmedTitle,
            address: trimmedAddress,
            kind: kind,
            color: color
        )
    }

    private var canSave: Bool {
        candidateItem.resolvedURL != nil
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text(draft.existingID == nil ? "Add Quick Launch" : "Edit Quick Launch")
                    .font(.system(size: 13.5, weight: .semibold, design: .rounded))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                Spacer()
            }

            VStack(alignment: .leading, spacing: 5) {
                Text("Label")
                    .font(.system(size: 11, weight: .medium))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                TextField("e.g. Home Router, Staging API, Proxmox", text: $title)
                    .textFieldStyle(.plain)
                    .font(.system(size: 12.5))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .padding(.horizontal, 9)
                    .padding(.vertical, 6)
                    .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                            .strokeBorder(Color(pastel: palette.border), lineWidth: 1)
                    )
            }

            VStack(alignment: .leading, spacing: 5) {
                Text("IP Address or Endpoint Domain")
                    .font(.system(size: 11, weight: .medium))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                TextField("e.g. 192.168.1.44:5001, dash.cloudflare.com, root@10.0.0.5", text: $address)
                    .textFieldStyle(.plain)
                    .font(.system(size: 12.5, design: .monospaced))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .padding(.horizontal, 9)
                    .padding(.vertical, 6)
                    .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                            .strokeBorder(Color(pastel: palette.border), lineWidth: 1)
                    )
                    .onSubmit {
                        if canSave {
                            onSave(candidateItem)
                        }
                    }
            }

            VStack(alignment: .leading, spacing: 5) {
                Text("Kind")
                    .font(.system(size: 11, weight: .medium))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))

                HStack(spacing: 5) {
                    ForEach(Self.allKinds, id: \.self) { option in
                        let isSelected = kind == option
                        Button {
                            kind = option
                        } label: {
                            HStack(spacing: 4) {
                                Image(systemName: option.systemImage)
                                    .font(.system(size: 10))
                                Text(option.displayName)
                                    .font(.system(size: 10.5, weight: .medium))
                            }
                            .foregroundStyle(Color(pastel: isSelected ? palette.accent : palette.secondaryInk))
                            .padding(.horizontal, 7)
                            .padding(.vertical, 4)
                            .background(
                                Color(pastel: isSelected ? palette.accentSoft : palette.secretRowBackground),
                                in: RoundedRectangle(cornerRadius: 7, style: .continuous)
                            )
                            .overlay(
                                RoundedRectangle(cornerRadius: 7, style: .continuous)
                                    .strokeBorder(Color(pastel: isSelected ? palette.accent : palette.border).opacity(0.7), lineWidth: 1)
                            )
                        }
                        .buttonStyle(.plain)
                    }
                }
            }

            VStack(alignment: .leading, spacing: 6) {
                HStack {
                    Text("Button Color")
                        .font(.system(size: 11, weight: .medium))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                    Spacer()
                    Text(color?.displayName ?? "Theme Default")
                        .font(.system(size: 10.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: color?.visualStyle.accent ?? palette.accent))
                }

                HStack(spacing: 7) {
                    // Theme Default option
                    Button {
                        color = nil
                    } label: {
                        ZStack {
                            Circle()
                                .fill(Color(pastel: palette.idleCard))
                                .frame(width: 22, height: 22)
                                .overlay(
                                    Circle()
                                        .strokeBorder(
                                            Color(pastel: color == nil ? palette.accent : palette.border),
                                            lineWidth: color == nil ? 2 : 1
                                        )
                                )
                            Image(systemName: color == nil ? "checkmark" : "sparkles")
                                .font(.system(size: 9.5, weight: .bold))
                                .foregroundStyle(Color(pastel: palette.accent))
                        }
                    }
                    .buttonStyle(.plain)
                    .help("Theme Default")

                    ForEach(QuickLaunchColor.allCases) { option in
                        let style = option.visualStyle
                        let isSelected = color == option
                        Button {
                            color = option
                        } label: {
                            ZStack {
                                Circle()
                                    .fill(Color(pastel: style.swatch))
                                    .frame(width: 22, height: 22)
                                    .overlay(
                                        Circle()
                                            .strokeBorder(
                                                Color(pastel: isSelected ? style.ink : style.border),
                                                lineWidth: isSelected ? 2 : 1
                                            )
                                    )
                                if isSelected {
                                    Image(systemName: "checkmark")
                                        .font(.system(size: 9.5, weight: .bold))
                                        .foregroundStyle(Color(pastel: style.ink))
                                }
                            }
                        }
                        .buttonStyle(.plain)
                        .help(option.displayName)
                    }
                }
            }

            HStack(spacing: 6) {
                Image(systemName: "link")
                    .font(.system(size: 10.5))
                    .foregroundStyle(Color(pastel: color?.visualStyle.accent ?? palette.accent))
                Text(candidateItem.resolvedURL?.absoluteString ?? "Enter an IP, localhost:port, SSH target, or domain")
                    .font(.system(size: 11, design: .monospaced))
                    .foregroundStyle(Color(pastel: color?.visualStyle.ink ?? palette.secondaryInk))
                    .lineLimit(1)
                    .truncationMode(.middle)
            }
            .padding(.horizontal, 8)
            .padding(.vertical, 5)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(
                Color(pastel: color?.visualStyle.background ?? palette.headerBackground).opacity(color == nil ? 0.65 : 1.0),
                in: RoundedRectangle(cornerRadius: 7, style: .continuous)
            )
            .overlay(
                RoundedRectangle(cornerRadius: 7, style: .continuous)
                    .strokeBorder(Color(pastel: color?.visualStyle.border ?? palette.border).opacity(0.6), lineWidth: 1)
            )

            HStack(spacing: 8) {
                if let onDelete {
                    Button(role: .destructive, action: onDelete) {
                        Text("Delete")
                            .font(.system(size: 11.5, weight: .medium))
                    }
                    .buttonStyle(.plain)
                    .foregroundStyle(Color.red.opacity(0.85))
                }

                Spacer()

                Button("Cancel", action: onCancel)
                    .buttonStyle(.plain)
                    .font(.system(size: 11.5, weight: .medium))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .padding(.horizontal, 10)
                    .padding(.vertical, 5)

                Button {
                    onSave(candidateItem)
                } label: {
                    Text(draft.existingID == nil ? "Add Button" : "Save")
                        .font(.system(size: 11.5, weight: .semibold))
                        .foregroundStyle(Color.white)
                        .padding(.horizontal, 12)
                        .padding(.vertical, 5)
                        .background(
                            Color(pastel: palette.accent).opacity(canSave ? 1.0 : 0.4),
                            in: RoundedRectangle(cornerRadius: 7, style: .continuous)
                        )
                }
                .buttonStyle(.plain)
                .disabled(!canSave)
            }
        }
        .padding(14)
        .frame(width: 390)
        .background(Color(pastel: palette.windowBackground))
    }
}
