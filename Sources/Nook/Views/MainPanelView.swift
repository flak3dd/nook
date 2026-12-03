import AppKit
import NookCore
import SwiftUI

/// Root SwiftUI surface hosted inside Nook's floating `NSPanel`.
struct MainPanelView: View {
    @Bindable var viewModel: VaultViewModel
    let onDismiss: () -> Void

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @FocusState private var isSearchFocused: Bool
    @FocusState private var isTitleFocused: Bool
    @State private var isCreatingPallet = false
    @State private var newPalletName = ""
    @State private var newPalletIcon = "💼"
    @State private var newPalletTheme: PastelTheme? = nil
    @State private var isRenamingPallet = false
    @State private var renamePalletDraft = ""
    @State private var navigationRevealed = false
    @State private var isCreatingFolder = false
    @State private var isCreatingFolderEmpty = false

    private enum ActiveSurface: Equatable {
        case locked, settings, smartImport, securityHealth, workspace
    }

    private var activeSurface: ActiveSurface {
        if viewModel.isLocked { return .locked }
        if viewModel.isSettingsPresented { return .settings }
        if viewModel.isSmartImportPresented { return .smartImport }
        if viewModel.isSecurityHealthPresented { return .securityHealth }
        return .workspace
    }

    private var footerBannerID: String {
        if let err = viewModel.vaultError { return "err:\(err)" }
        if let toast = viewModel.clipboardManager.statusBanner { return "toast:\(toast)" }
        if let smart = viewModel.smartSortBanner { return "smart:\(smart)" }
        return "idle"
    }

    private var palette: PastelPalette {
        viewModel.palette
    }

    var body: some View {
        ZStack {
            VisualEffectView(material: .hudWindow, blendingMode: .behindWindow)
            Color(pastel: palette.windowBackground)

            VStack(spacing: 0) {
                topToolbar

                Divider()
                    .overlay(Color(pastel: palette.border).opacity(0.65))

                mainContent
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: activeSurface)

                if activeSurface == .workspace {
                    VStack(spacing: 0) {
                        Divider()
                            .overlay(Color(pastel: palette.border).opacity(0.45))

                        QuickLaunchBarView(viewModel: viewModel)
                    }
                    .transition(
                        reduceMotion
                            ? .opacity
                            : .move(edge: .bottom).combined(with: .opacity)
                    )
                }

                Divider()
                    .overlay(Color(pastel: palette.border).opacity(0.5))

                footerStatusBar
            }
            .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: activeSurface == .workspace)

            // Keyboard shortcut responders
            hiddenShortcutTriggers

            if let deletion = viewModel.pendingDeletion {
                ZStack {
                    Color.black.opacity(palette.isDark ? 0.45 : 0.24)
                        .ignoresSafeArea()
                        .onTapGesture {
                            viewModel.cancelPendingDeletion()
                        }

                    TypedConfirmSheet(
                        title: deletion.title,
                        message: deletion.message,
                        requiredText: deletion.requiredText,
                        confirmLabel: deletion.confirmLabel,
                        palette: palette,
                        onConfirm: {
                            let perform = deletion.action
                            viewModel.cancelPendingDeletion()
                            perform()
                        },
                        onCancel: {
                            viewModel.cancelPendingDeletion()
                        }
                    )
                    .transition(reduceMotion ? .opacity : .scale(scale: 0.94).combined(with: .opacity))
                }
                .transition(.opacity)
                .zIndex(20)
            }
        }
        .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: viewModel.pendingDeletion != nil)
        .clipShape(RoundedRectangle(cornerRadius: 18, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 18, style: .continuous)
                .stroke(Color(pastel: palette.border), lineWidth: 1.2)
        )
        .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: viewModel.effectiveTheme)
        .preferredColorScheme(viewModel.effectiveTheme.isDark ? .dark : .light)
        .onAppear {
            viewModel.onRequestFocusSearch = {
                isSearchFocused = false
                Task { @MainActor in
                    isSearchFocused = true
                }
            }
            viewModel.onRequestFocusTitle = {
                isTitleFocused = false
                Task { @MainActor in
                    isTitleFocused = true
                }
            }
            if !viewModel.isLocked {
                isSearchFocused = true
            }
        }
    }

    private var topToolbar: some View {
        HStack(spacing: 10) {
            // App Badge + Top-Bar "Nook Pallet" Workspace Selector
            HStack(spacing: 7) {
                NookLogoView(palette: palette, size: 24)

                Menu {
                    Section("Nook Pallets (Vault Profiles)") {
                        ForEach(viewModel.settings.vaultProfiles) { profile in
                            Button {
                                viewModel.switchProfile(profile)
                            } label: {
                                let labelText = "\(profile.icon) \(profile.name)\(profile.theme.map { " · \($0.displayName)" } ?? "")"
                                if profile.id == viewModel.activeProfile.id {
                                    Label(labelText, systemImage: "checkmark")
                                } else {
                                    Text(labelText)
                                }
                            }
                        }
                    }

                    Divider()

                    Button {
                        newPalletName = ""
                        newPalletIcon = "💼"
                        newPalletTheme = nil
                        isCreatingPallet = true
                    } label: {
                        Label("New Nook Pallet…", systemImage: "plus.rectangle.on.folder")
                    }

                    Button {
                        viewModel.openExternalVaultProfile()
                    } label: {
                        Label("Open Existing .nook Vault…", systemImage: "folder.badge.plus")
                    }

                    Button {
                        renamePalletDraft = viewModel.activeProfile.name
                        isRenamingPallet = true
                    } label: {
                        Label("Rename '\(viewModel.activeProfile.name)'…", systemImage: "pencil")
                    }

                    Menu("Pallet Color Theme") {
                        Button {
                            viewModel.setProfileTheme(nil, for: viewModel.activeProfile.id)
                        } label: {
                            if viewModel.activeProfile.theme == nil {
                                Label("Use Global Theme", systemImage: "checkmark")
                            } else {
                                Text("Use Global Theme")
                            }
                        }
                        Divider()
                        ForEach(PastelTheme.allCases) { theme in
                            Button {
                                viewModel.setProfileTheme(theme, for: viewModel.activeProfile.id)
                            } label: {
                                if viewModel.activeProfile.theme == theme {
                                    Label(theme.displayName, systemImage: "checkmark")
                                } else {
                                    Text(theme.displayName)
                                }
                            }
                        }
                    }

                    if viewModel.activeProfile.id != VaultProfile.defaultPrimaryID {
                        Divider()
                        Button(role: .destructive) {
                            viewModel.removeProfile(viewModel.activeProfile)
                        } label: {
                            Label("Remove '\(viewModel.activeProfile.name)' from List", systemImage: "trash")
                        }
                    }
                } label: {
                    HStack(spacing: 4) {
                        Text(viewModel.activeProfile.icon)
                            .font(.system(size: 11.5))
                        Text(viewModel.activeProfile.name)
                            .font(.system(size: 12, weight: .bold, design: .rounded))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                            .lineLimit(1)
                        Image(systemName: "chevron.down")
                            .font(.system(size: 8.5, weight: .bold))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                    }
                    .padding(.horizontal, 8)
                    .padding(.vertical, 3.5)
                    .background(Color(pastel: palette.idleCard), in: Capsule())
                    .overlay(
                        Capsule().stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 0.9)
                    )
                }
                .menuStyle(.borderlessButton)
                .fixedSize()
                .help("Nook Pallet selector — instantly switch between isolated encrypted vaults & themes")
                .popover(isPresented: $isCreatingPallet, arrowEdge: .bottom) {
                    newPalletPopover
                }
                .popover(isPresented: $isRenamingPallet, arrowEdge: .bottom) {
                    renamePalletPopover
                }

                Text(viewModel.settings.summonShortcut.displayString)
                    .font(.system(size: 10, weight: .medium, design: .monospaced))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .padding(.horizontal, 5.5)
                    .padding(.vertical, 2)
                    .background(Color(pastel: palette.idleCard), in: RoundedRectangle(cornerRadius: 5, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 5, style: .continuous)
                            .stroke(Color(pastel: palette.border).opacity(0.6), lineWidth: 0.8)
                    )
            }

            // Search & Quick-Paste Field
            HStack(spacing: 6) {
                Image(systemName: "magnifyingglass")
                    .font(.system(size: 11.5, weight: isSearchFocused ? .semibold : .regular))
                    .foregroundStyle(Color(pastel: isSearchFocused ? palette.accent : palette.secondaryInk))

                TextField(
                    "Filter folders, notes, keys — press ⏎ to Quick-Paste…",
                    text: Binding(
                        get: { viewModel.searchQuery },
                        set: { viewModel.updateSearchQuery($0) }
                    )
                )
                .textFieldStyle(.plain)
                .focused($isSearchFocused)
                .font(.system(size: 12.5))
                .foregroundStyle(Color(pastel: palette.primaryInk))
                .onSubmit {
                    let keepOpen = NSEvent.modifierFlags.contains(.shift)
                    viewModel.performQuickPasteFromSearch(keepOpen: keepOpen)
                }
                .onKeyPress(.upArrow) {
                    viewModel.stepSelection(delta: -1)
                    return .handled
                }
                .onKeyPress(.downArrow) {
                    viewModel.stepSelection(delta: 1)
                    return .handled
                }

                if !viewModel.searchQuery.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
                   let target = viewModel.quickPasteTargetSecret {
                    let isTOTP = TOTPGenerator.configuration(for: target) != nil
                    Button {
                        viewModel.performQuickPasteFromSearch(keepOpen: false)
                    } label: {
                        HStack(spacing: 3) {
                            Text("⏎")
                                .font(.system(size: 10, weight: .bold, design: .monospaced))
                            Text(isTOTP ? "Copy 2FA" : target.label)
                                .font(.system(size: 10.5, weight: .semibold, design: .monospaced))
                                .lineLimit(1)
                        }
                        .foregroundStyle(Color(pastel: palette.accent))
                        .padding(.horizontal, 6.5)
                        .padding(.vertical, 2)
                        .background(Color(pastel: palette.accentSoft), in: Capsule())
                    }
                    .buttonStyle(.nookTactile)
                    .transition(reduceMotion ? .opacity : .scale(scale: 0.88).combined(with: .opacity))
                    .help("Press Return to copy and return focus to your previous app (Shift+Return keeps Nook open)")
                }

                if !viewModel.searchQuery.isEmpty {
                    Button {
                        viewModel.updateSearchQuery("")
                    } label: {
                        Image(systemName: "xmark.circle.fill")
                            .font(.system(size: 11.5))
                            .foregroundStyle(Color(pastel: palette.secondaryInk).opacity(0.75))
                    }
                    .buttonStyle(.nookTactile)
                    .transition(.opacity.combined(with: .scale(scale: 0.8)))
                }
            }
            .padding(.horizontal, 9)
            .padding(.vertical, 5)
            .background(
                Color(pastel: palette.secretRowBackground),
                in: RoundedRectangle(cornerRadius: 9, style: .continuous)
            )
            .nookFocusGlow(isFocused: isSearchFocused, palette: palette, cornerRadius: 9)
            .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: viewModel.searchQuery.isEmpty)
            .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: viewModel.quickPasteTargetSecret?.id)
            .disabled(viewModel.isLocked)

            // Action Buttons
            HStack(spacing: 6) {
                NookProminentNoteButton(
                    title: "New Note",
                    shortcutHint: nil,
                    palette: palette,
                    fullWidth: false,
                    minHeight: 32
                ) {
                    viewModel.createNewNoteInCurrentSection()
                }
                .disabled(viewModel.isLocked)

                NookProminentFolderButton(
                    title: "Folder",
                    shortcutHint: nil,
                    palette: palette,
                    fullWidth: false,
                    minHeight: 32
                ) {
                    isCreatingFolder = true
                }
                .disabled(viewModel.isLocked)
                .popover(isPresented: $isCreatingFolder, arrowEdge: .bottom) {
                    NewFolderPopoverView(
                        palette: palette,
                        existingFolders: viewModel.allFolderNames,
                        onCreate: { name in
                            viewModel.createFolder(named: name)
                            isCreatingFolder = false
                        },
                        onCancel: {
                            isCreatingFolder = false
                        }
                    )
                }

                Rectangle()
                    .fill(Color(pastel: palette.border).opacity(0.65))
                    .frame(width: 1, height: 20)
                    .padding(.horizontal, 2)

                Button {
                    viewModel.openSmartImport(mode: .paste)
                } label: {
                    let isPasteActive = viewModel.isSmartImportPresented && viewModel.smartImportMode == .paste
                    Image(systemName: "sparkles")
                        .font(.system(size: 11.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: isPasteActive ? palette.accent : palette.secondaryInk))
                        .frame(width: 32, height: 32)
                        .background(
                            Color(pastel: isPasteActive ? palette.accentSoft : palette.idleCard),
                            in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                        )
                }
                .buttonStyle(.nookTactile)
                .disabled(viewModel.isLocked)
                .accessibilityLabel("Smart credential import")
                .help("Smart credential import (⌘⇧N)")

                Button {
                    viewModel.openSmartImport(mode: .directoryScan)
                } label: {
                    let isScanActive = viewModel.isSmartImportPresented && viewModel.smartImportMode == .directoryScan
                    Image(systemName: "folder.badge.gearshape")
                        .font(.system(size: 11.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: isScanActive ? palette.accent : palette.secondaryInk))
                        .frame(width: 32, height: 32)
                        .background(
                            Color(pastel: isScanActive ? palette.accentSoft : palette.idleCard),
                            in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                        )
                }
                .buttonStyle(.nookTactile)
                .disabled(viewModel.isLocked)
                .accessibilityLabel("Scan directory for secrets")
                .help("Scan directory for keys, APIs & .env configs (⌘⇧D)")

                Button {
                    viewModel.isSettingsPresented = false
                    viewModel.isSmartImportPresented = false
                    viewModel.isSecurityHealthPresented.toggle()
                } label: {
                    Image(systemName: "checkmark.shield")
                        .font(.system(size: 11.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: viewModel.isSecurityHealthPresented ? palette.accent : palette.secondaryInk))
                        .frame(width: 32, height: 32)
                        .background(
                            Color(pastel: viewModel.isSecurityHealthPresented ? palette.accentSoft : palette.idleCard),
                            in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                        )
                }
                .buttonStyle(.nookTactile)
                .disabled(viewModel.isLocked)
                .accessibilityLabel("Security health")
                .help("Security Health Dashboard & Expiry Alerts")

                // Quick Pastel Palette Menu (Light + Dark Pastels + Auto System Mode)
                Menu {
                    Section("Light Pastels") {
                        ForEach(PastelTheme.lightThemes) { theme in
                            Button {
                                viewModel.updateTheme(theme)
                            } label: {
                                if viewModel.effectiveTheme == theme {
                                    Label(theme.displayName, systemImage: "checkmark")
                                } else {
                                    Text(theme.displayName)
                                }
                            }
                        }
                    }

                    Section("Dark Pastels") {
                        ForEach(PastelTheme.darkThemes) { theme in
                            Button {
                                viewModel.updateTheme(theme)
                            } label: {
                                if viewModel.effectiveTheme == theme {
                                    Label(theme.displayName, systemImage: "checkmark")
                                } else {
                                    Text(theme.displayName)
                                }
                            }
                        }
                    }

                    Divider()

                    Button {
                        viewModel.toggleLightDarkTheme()
                    } label: {
                        Label(
                            viewModel.effectiveTheme.isDark ? "Switch to Light Pastel" : "Switch to Dark Pastel",
                            systemImage: viewModel.effectiveTheme.isDark ? "sun.max.fill" : "moon.fill"
                        )
                    }

                    Button {
                        viewModel.updateSettings { $0.followSystemAppearance.toggle() }
                    } label: {
                        if viewModel.settings.followSystemAppearance {
                            Label("Follow macOS Light / Dark", systemImage: "checkmark")
                        } else {
                            Text("Follow macOS Light / Dark")
                        }
                    }
                } label: {
                    Circle()
                        .fill(Color(pastel: viewModel.effectiveTheme.palette.swatch))
                        .overlay(Circle().stroke(Color(pastel: palette.accent).opacity(0.6), lineWidth: 1.2))
                        .frame(width: 18, height: 18)
                        .frame(width: 32, height: 32)
                        .background(Color(pastel: palette.idleCard), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                }
                .menuStyle(.borderlessButton)
                .fixedSize()
                .accessibilityLabel("Switch pastel theme")
                .help("Switch light/dark pastel theme")

                Button {
                    withAnimation(NookMotion.resolve(NookMotion.bouncy, reduceMotion: reduceMotion)) {
                        viewModel.isPanelPinned.toggle()
                    }
                } label: {
                    Image(systemName: viewModel.isPanelPinned ? "pin.fill" : "pin")
                        .font(.system(size: 11.5))
                        .foregroundStyle(Color(pastel: viewModel.isPanelPinned ? palette.accent : palette.secondaryInk))
                        .rotationEffect(.degrees(viewModel.isPanelPinned ? -18 : 0))
                        .frame(width: 32, height: 32)
                        .background(
                            Color(pastel: viewModel.isPanelPinned ? palette.accentSoft : palette.idleCard),
                            in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                        )
                }
                .buttonStyle(.nookTactile)
                .accessibilityLabel(viewModel.isPanelPinned ? "Unpin panel" : "Pin panel")
                .help(viewModel.isPanelPinned ? "Unpin panel (auto-hides on outside click)" : "Pin panel on top")

                if viewModel.isLockAvailable && !viewModel.isLocked {
                    Button {
                        viewModel.lockNow()
                    } label: {
                        Image(systemName: "lock")
                            .font(.system(size: 11.5))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                            .frame(width: 32, height: 32)
                            .background(Color(pastel: palette.idleCard), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                    }
                    .buttonStyle(.nookTactile)
                    .accessibilityLabel("Lock vault")
                    .help("Lock vault (⌘L)")
                }

                Button {
                    viewModel.isSettingsPresented.toggle()
                } label: {
                    Image(systemName: "gearshape")
                        .font(.system(size: 11.5))
                        .foregroundStyle(Color(pastel: viewModel.isSettingsPresented ? palette.accent : palette.secondaryInk))
                        .rotationEffect(.degrees(viewModel.isSettingsPresented ? 45 : 0))
                        .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: viewModel.isSettingsPresented)
                        .frame(width: 32, height: 32)
                        .background(
                            Color(pastel: viewModel.isSettingsPresented ? palette.accentSoft : palette.idleCard),
                            in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                        )
                }
                .buttonStyle(.nookTactile)
                .accessibilityLabel("Settings")
                .help("Hotkey, Backups, CLI & Preferences (⌘,)")

                Button(action: onDismiss) {
                    Image(systemName: "xmark")
                        .font(.system(size: 10.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                        .frame(width: 32, height: 32)
                }
                .buttonStyle(.nookTactile)
                .accessibilityLabel("Hide Nook")
                .help("Hide Nook (Esc)")
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 10)
        .background(Color(pastel: palette.headerBackground))
    }

    private var surfaceTransition: AnyTransition {
        reduceMotion
            ? .opacity
            : .asymmetric(
                insertion: .opacity.combined(with: .scale(scale: 0.988)),
                removal: .opacity
            )
    }

    @ViewBuilder
    private var mainContent: some View {
        ZStack {
            switch activeSurface {
            case .locked:
                LockScreenView(viewModel: viewModel)
                    .transition(surfaceTransition)
            case .settings:
                SettingsOverlayView(viewModel: viewModel)
                    .transition(surfaceTransition)
            case .smartImport:
                SmartImportOverlayView(viewModel: viewModel)
                    .transition(surfaceTransition)
            case .securityHealth:
                SecurityHealthOverlayView(viewModel: viewModel)
                    .transition(surfaceTransition)
            case .workspace:
                GeometryReader { geo in
                    let layout = WorkspaceColumnLayout.forWidth(geo.size.width)
                    HStack(spacing: 0) {
                        if layout == .threeColumn || (layout == .listAndDetail && navigationRevealed) {
                            VaultNavigationRail(viewModel: viewModel)
                                .frame(width: 188)
                            Divider().overlay(Color(pastel: palette.border).opacity(0.6))
                        }
                        if layout != .singlePane || !viewModel.narrowShowsDetail {
                            VaultItemList(viewModel: viewModel)
                                .frame(width: layout == .singlePane ? nil : 240)
                                .frame(maxWidth: layout == .singlePane ? .infinity : nil)
                        }
                        if layout != .singlePane || viewModel.narrowShowsDetail {
                            if layout != .singlePane {
                                Divider().overlay(Color(pastel: palette.border).opacity(0.6))
                            }
                            VStack(spacing: 0) {
                                if layout == .singlePane {
                                    Button("Back to results") { viewModel.narrowShowsDetail = false }
                                        .nookControl("Back to results", hint: "Returns to the item list")
                                        .padding(8)
                                        .frame(maxWidth: .infinity, alignment: .leading)
                                } else if layout == .listAndDetail {
                                    Button(navigationRevealed ? "Hide sections" : "Sections") {
                                        navigationRevealed.toggle()
                                    }
                                    .nookControl(navigationRevealed ? "Hide sections" : "Show sections", hint: "Shows or hides vault navigation")
                                    .padding(8)
                                    .frame(maxWidth: .infinity, alignment: .leading)
                                }
                                detailColumn
                            }
                        }
                    }
                }
                .transition(surfaceTransition)
            }
        }
    }

    private var emptyEditorState: some View {
        VStack(spacing: 12) {
            NookLogoView(palette: palette, size: 52)
            VStack(spacing: 4) {
                Text("No note selected")
                    .font(.nook(size: 15, weight: .semibold, design: .rounded))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                Text("Create a note or start a new folder to organize your secrets.")
                    .font(.nook(size: 12))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
            }
            HStack(spacing: 10) {
                NookProminentNoteButton(
                    title: "New Note",
                    shortcutHint: "⌘N",
                    palette: palette,
                    fullWidth: false,
                    minHeight: 36
                ) {
                    viewModel.createNewNoteInCurrentSection()
                }
                .disabled(viewModel.isLocked)

                NookProminentFolderButton(
                    title: "New Folder",
                    shortcutHint: "⌘⇧F",
                    palette: palette,
                    fullWidth: false,
                    minHeight: 36
                ) {
                    isCreatingFolderEmpty = true
                }
                .disabled(viewModel.isLocked)
                .popover(isPresented: $isCreatingFolderEmpty, arrowEdge: .bottom) {
                    NewFolderPopoverView(
                        palette: palette,
                        existingFolders: viewModel.allFolderNames,
                        onCreate: { name in
                            viewModel.createFolder(named: name)
                            isCreatingFolderEmpty = false
                        },
                        onCancel: {
                            isCreatingFolderEmpty = false
                        }
                    )
                }
            }
            .padding(.top, 2)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Color(pastel: palette.editorBackground))
    }

    @ViewBuilder
    private var detailColumn: some View {
        if let note = viewModel.selectedNote {
            NoteEditorView(viewModel: viewModel, note: note, titleFocus: $isTitleFocused)
        } else {
            emptyEditorState
        }
    }

    private var footerStatusBar: some View {
        let bannerTransition: AnyTransition = reduceMotion
            ? .opacity
            : .asymmetric(
                insertion: .opacity.combined(with: .offset(y: 4)),
                removal: .opacity.combined(with: .offset(y: -4))
            )

        return HStack(spacing: 8) {
            Text(viewModel.savePhase.label)
                .font(.nook(size: 12, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.primaryInk))
                .accessibilityLabel("Save status \(viewModel.savePhase.label)")
            if let detail = viewModel.savePhase.detail {
                Text(detail)
                    .font(.nook(size: 11))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .lineLimit(1)
            }
            Text(viewModel.isLocked ? "Locked" : "Vault unlocked")
                .font(.nook(size: 11))
                .foregroundStyle(Color(pastel: palette.secondaryInk))
                .accessibilityLabel(viewModel.isLocked ? "Vault is locked" : "Vault is unlocked")
            Spacer(minLength: 8)
            Group {
                if let error = viewModel.vaultError {
                    Label(error, systemImage: "exclamationmark.triangle.fill")
                        .font(.system(size: 11))
                        .foregroundStyle(Color.red)
                        .lineLimit(1)
                        .id(footerBannerID)
                        .transition(bannerTransition)
                } else if let toast = viewModel.clipboardManager.statusBanner {
                    Label(toast, systemImage: "checkmark.circle.fill")
                        .font(.system(size: 11, weight: .medium))
                        .foregroundStyle(Color(pastel: palette.accent))
                        .id(footerBannerID)
                        .transition(bannerTransition)
                } else if let smartMsg = viewModel.smartSortBanner {
                    HStack(spacing: 6) {
                        Label(smartMsg, systemImage: "sparkles")
                            .font(.system(size: 11, weight: .medium))
                            .foregroundStyle(Color(pastel: palette.accent))
                        if viewModel.hasSmartSortUndo {
                            Button("Undo") {
                                viewModel.undoLastSmartSort()
                            }
                            .buttonStyle(.nookTactile)
                            .font(.system(size: 11, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                            .padding(.horizontal, 7)
                            .padding(.vertical, 1.5)
                            .background(Color(pastel: palette.accentSoft), in: Capsule())
                        }
                    }
                    .id(footerBannerID)
                    .transition(bannerTransition)
                } else {
                    Text("⌘N Note  ·  ⌘⇧F Folder  ·  ⏎ Quick-Paste  ·  ⌘1–9 Launch  ·  Esc Hide")
                        .font(.system(size: 11))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                        .id(footerBannerID)
                        .transition(bannerTransition)
                }
            }
            .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: footerBannerID)

            Spacer()

            HStack(spacing: 10) {
                Label(
                    viewModel.protectionMode == .passphrase ? "Zero-Key" : "AES-256",
                    systemImage: "lock.shield.fill"
                )
                .font(.system(size: 10.5, weight: .medium))
                .foregroundStyle(Color(pastel: palette.accent).opacity(0.9))
                .help(
                    viewModel.protectionMode == .passphrase
                        ? "Zero-key AES-256-GCM encryption (\(viewModel.currentVaultHeader?.effectiveKDF == .argon2id ? "Argon2id" : "PBKDF2") master password)"
                        : "AES-256-GCM encryption protected by device-only Keychain"
                )

                Text("\(viewModel.activeNotes.count) \(viewModel.activeNotes.count == 1 ? "note" : "notes")")
                    .font(.system(size: 11))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .contentTransition(.numericText())
                    .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: viewModel.activeNotes.count)
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 6)
        .background(Color(pastel: palette.headerBackground).opacity(0.85))
    }

    private var hiddenShortcutTriggers: some View {
        ZStack {
            Button("") { isSearchFocused = true }
                .keyboardShortcut("f", modifiers: .command)
            Button("") {
                viewModel.createNewNoteInCurrentSection()
            }
            .keyboardShortcut("n", modifiers: .command)
            Button("") {
                if !viewModel.isLocked {
                    isCreatingFolder = true
                }
            }
            .keyboardShortcut("f", modifiers: [.command, .shift])
            Button("") {
                viewModel.openSmartImport(mode: .paste)
            }
            .keyboardShortcut("n", modifiers: [.command, .shift])
            Button("") {
                viewModel.openSmartImport(mode: .directoryScan)
            }
            .keyboardShortcut("d", modifiers: [.command, .shift])
            Button("") {
                viewModel.isSmartImportPresented = false
                viewModel.isSettingsPresented.toggle()
            }
            .keyboardShortcut(",", modifiers: .command)
            Button("") {
                if viewModel.isLockAvailable {
                    viewModel.lockNow()
                }
            }
            .keyboardShortcut("l", modifiers: .command)
            Button("") {
                viewModel.copyPrimarySecretOfSelectedNote()
            }
            .keyboardShortcut("c", modifiers: [.command, .shift])
            Button("") {
                viewModel.copyTOTPOfSelectedNote()
            }
            .keyboardShortcut("t", modifiers: [.command, .shift])

            // ⌘1 through ⌘9 Quick Launch endpoint shortcuts
            ForEach(1...9, id: \.self) { digit in
                Button("") {
                    viewModel.launchQuickLaunchShortcut(digit)
                }
                .keyboardShortcut(KeyEquivalent(Character("\(digit)")), modifiers: .command)
            }
        }
        .opacity(0)
        .frame(width: 0, height: 0)
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }

    private var newPalletPopover: some View {
        let icons = ["🌸", "💼", "✈", "🔐", "🧪", "🛠", "🌙", "🎨"]
        return VStack(alignment: .leading, spacing: 10) {
            Text("New Nook Pallet (Isolated Vault)")
                .font(.system(size: 12.5, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.primaryInk))

            TextField("Pallet name (e.g. Work, Client A, Travel)…", text: $newPalletName)
                .textFieldStyle(.roundedBorder)
                .font(.system(size: 12))

            HStack(spacing: 5) {
                ForEach(icons, id: \.self) { icon in
                    Button(icon) {
                        newPalletIcon = icon
                    }
                    .buttonStyle(.plain)
                    .font(.system(size: 13))
                    .frame(width: 24, height: 24)
                    .background(
                        Color(pastel: newPalletIcon == icon ? palette.accentSoft : palette.idleCard),
                        in: RoundedRectangle(cornerRadius: 6, style: .continuous)
                    )
                }
            }

            Picker("Theme:", selection: $newPalletTheme) {
                Text("Global Default").tag(PastelTheme?.none)
                ForEach(PastelTheme.allCases) { theme in
                    Text(theme.displayName).tag(PastelTheme?.some(theme))
                }
            }
            .font(.system(size: 11.5))

            HStack {
                Spacer()
                Button("Cancel") { isCreatingPallet = false }
                    .buttonStyle(.plain)
                    .font(.system(size: 11.5))
                Button("Create Pallet") {
                    viewModel.createProfile(name: newPalletName, icon: newPalletIcon, theme: newPalletTheme)
                    isCreatingPallet = false
                }
                .buttonStyle(.borderedProminent)
                .controlSize(.small)
            }
        }
        .padding(12)
        .frame(width: 265)
        .preferredColorScheme(viewModel.effectiveTheme.isDark ? .dark : .light)
    }

    private var renamePalletPopover: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Rename Nook Pallet")
                .font(.system(size: 12.5, weight: .semibold))
            TextField("Pallet name…", text: $renamePalletDraft, onCommit: {
                viewModel.renameActiveProfile(to: renamePalletDraft)
                isRenamingPallet = false
            })
            .textFieldStyle(.roundedBorder)
            .font(.system(size: 12))
            HStack {
                Spacer()
                Button("Cancel") { isRenamingPallet = false }
                    .buttonStyle(.plain)
                    .font(.system(size: 11.5))
                Button("Save") {
                    viewModel.renameActiveProfile(to: renamePalletDraft)
                    isRenamingPallet = false
                }
                .buttonStyle(.borderedProminent)
                .controlSize(.small)
            }
        }
        .padding(12)
        .frame(width: 220)
        .preferredColorScheme(viewModel.effectiveTheme.isDark ? .dark : .light)
    }
}
