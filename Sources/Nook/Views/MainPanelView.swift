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
    @State private var isCreatingFolderEmpty = false

    private enum ActiveSurface: Equatable {
        case locked, settings, smartImport, securityHealth, integrations, workspace
    }

    private var activeSurface: ActiveSurface {
        if viewModel.isLocked { return .locked }
        if viewModel.isSettingsPresented { return .settings }
        if viewModel.isSmartImportPresented { return .smartImport }
        if viewModel.isSecurityHealthPresented { return .securityHealth }
        if viewModel.isIntegrationsPresented { return .integrations }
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

                if !viewModel.isLocked {
                    VaultSaveRecoveryBanner(viewModel: viewModel)
                }

                mainContent
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: activeSurface)

                if activeSurface == .workspace && !viewModel.settings.isQuickLaunchCollapsed && (!viewModel.quickLaunchItems.isEmpty || viewModel.isQuickLaunchForceShown) {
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

            if viewModel.isConflictSheetPresented {
                ZStack {
                    Color.black.opacity(palette.isDark ? 0.50 : 0.28)
                        .ignoresSafeArea()
                    SaveConflictSheet(viewModel: viewModel)
                        .transition(reduceMotion ? .opacity : .scale(scale: 0.94).combined(with: .opacity))
                }
                .transition(.opacity)
                .zIndex(25)
            }
        }
        .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: viewModel.pendingDeletion != nil)
        .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: viewModel.isConflictSheetPresented)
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
        HStack(spacing: 12) {
            // Left: Brand + Clean Vault Selector
            HStack(spacing: 8) {
                NookLogoView(palette: palette, size: 24)

                Text("Nook")
                    .font(.nook(size: 14.5, weight: .bold, design: .rounded))
                    .foregroundStyle(Color(pastel: palette.primaryInk))

                Menu {
                    Section("Vaults") {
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
                        Label("New Vault…", systemImage: "plus.rectangle.on.folder")
                    }

                    Button {
                        viewModel.openExternalVaultProfile()
                    } label: {
                        Label("Add Existing .nook Vault…", systemImage: "folder.badge.plus")
                    }

                    Button {
                        renamePalletDraft = viewModel.activeProfile.name
                        isRenamingPallet = true
                    } label: {
                        Label("Rename '\(viewModel.activeProfile.name)'…", systemImage: "pencil")
                    }

                    Menu("Vault Color Theme") {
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
                    HStack(spacing: 5) {
                        Text(viewModel.activeProfile.icon)
                            .font(.system(size: 11.5))
                        Text(viewModel.activeProfile.name)
                            .font(.nook(size: 12.5, weight: .semibold, design: .rounded))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                            .lineLimit(1)
                        Image(systemName: "chevron.down")
                            .font(.system(size: 8.5, weight: .bold))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                    }
                    .padding(.horizontal, 10)
                    .frame(minHeight: 32)
                    .background(Color(pastel: palette.idleCard), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                            .stroke(Color(pastel: palette.border).opacity(0.65), lineWidth: 0.9)
                    )
                }
                .menuStyle(.borderlessButton)
                .fixedSize()
                .accessibilityLabel("Active vault \(viewModel.activeProfile.name)")
                .help("Switch isolated encrypted vaults · Summon hotkey: \(viewModel.settings.summonShortcut.displayString)")
                .popover(isPresented: $isCreatingPallet, arrowEdge: .bottom) {
                    newPalletPopover
                }
                .popover(isPresented: $isRenamingPallet, arrowEdge: .bottom) {
                    renamePalletPopover
                }
            }

            Spacer(minLength: 4)

            // Center: Generous, Calm Search Bar
            HStack(spacing: 7) {
                Image(systemName: "magnifyingglass")
                    .font(.system(size: 12, weight: isSearchFocused ? .semibold : .regular))
                    .foregroundStyle(Color(pastel: isSearchFocused ? palette.accent : palette.secondaryInk))

                TextField(
                    "Search your vault…",
                    text: Binding(
                        get: { viewModel.searchQuery },
                        set: { viewModel.updateSearchQuery($0) }
                    )
                )
                .textFieldStyle(.plain)
                .focused($isSearchFocused)
                .font(.nook(size: 13))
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

                if !viewModel.searchQuery.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                    quickPasteStatusChip
                        .popover(
                            isPresented: Binding(
                                get: { viewModel.isQuickPastePickerPresented },
                                set: { viewModel.isQuickPastePickerPresented = $0 }
                            ),
                            arrowEdge: .bottom
                        ) {
                            quickPasteFieldPickerPopover
                        }
                }

                if !viewModel.searchQuery.isEmpty {
                    Button {
                        viewModel.updateSearchQuery("")
                    } label: {
                        Image(systemName: "xmark.circle.fill")
                            .font(.system(size: 12))
                            .foregroundStyle(Color(pastel: palette.secondaryInk).opacity(0.75))
                    }
                    .buttonStyle(.nookTactile)
                    .transition(.opacity.combined(with: .scale(scale: 0.8)))
                }
            }
            .padding(.horizontal, 11)
            .frame(maxWidth: 440, minHeight: 34)
            .background(
                Color(pastel: palette.secretRowBackground),
                in: RoundedRectangle(cornerRadius: 9, style: .continuous)
            )
            .nookFocusGlow(isFocused: isSearchFocused, palette: palette, cornerRadius: 9)
            .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: viewModel.searchQuery.isEmpty)
            .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: viewModel.quickPasteTargetSecret?.id)
            .disabled(viewModel.isLocked)

            Spacer(minLength: 4)

            // Right: Clean Essential Actions (Tools · Lock · Settings · Close)
            HStack(spacing: 6) {
                let isToolActive = viewModel.isSmartImportPresented || viewModel.isSecurityHealthPresented || viewModel.isIntegrationsPresented
                Menu {
                    Section("Vault Tools") {
                        Button {
                            viewModel.isIntegrationsPresented = false
                            viewModel.openSmartImport(mode: .paste)
                        } label: {
                            Label("Smart Credential Import (⌘⇧N)", systemImage: "sparkles")
                        }

                        Button {
                            viewModel.isIntegrationsPresented = false
                            viewModel.openSmartImport(mode: .directoryScan)
                        } label: {
                            Label("Scan Directory for Secrets (⌘⇧D)", systemImage: "folder.badge.gearshape")
                        }

                        Button {
                            viewModel.isIntegrationsPresented = false
                            viewModel.openSmartImport(mode: .envDiff)
                        } label: {
                            Label("Compare Against Local .env…", systemImage: "arrow.left.arrow.right")
                        }

                        Button {
                            viewModel.isSettingsPresented = false
                            viewModel.isSmartImportPresented = false
                            viewModel.isIntegrationsPresented = false
                            viewModel.isSecurityHealthPresented.toggle()
                        } label: {
                            Label("Security Health & Expiry Alerts", systemImage: "checkmark.shield")
                        }

                        Button {
                            viewModel.isSettingsPresented = false
                            viewModel.isSmartImportPresented = false
                            viewModel.isSecurityHealthPresented = false
                            viewModel.isIntegrationsPresented.toggle()
                        } label: {
                            Label("Integrations & Bridges (MCP · Proxy · Cloud)…", systemImage: "point.3.connected.trianglepath.dotted")
                        }
                    }

                    Divider()

                    Menu("Pastel Theme (\(viewModel.effectiveTheme.displayName))") {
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
                    }

                    Button {
                        withAnimation(NookMotion.resolve(NookMotion.bouncy, reduceMotion: reduceMotion)) {
                            viewModel.isPanelPinned.toggle()
                        }
                    } label: {
                        Label(
                            viewModel.isPanelPinned ? "Unpin Window from Top" : "Pin Window on Top",
                            systemImage: viewModel.isPanelPinned ? "pin.slash" : "pin"
                        )
                    }

                    Button {
                        withAnimation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion)) {
                            let currentlyShowing = !viewModel.settings.isQuickLaunchCollapsed && (!viewModel.quickLaunchItems.isEmpty || viewModel.isQuickLaunchForceShown)
                            if currentlyShowing {
                                viewModel.updateSettings { $0.isQuickLaunchCollapsed = true }
                                viewModel.isQuickLaunchForceShown = false
                            } else {
                                viewModel.updateSettings { $0.isQuickLaunchCollapsed = false }
                                viewModel.isQuickLaunchForceShown = true
                            }
                        }
                    } label: {
                        let currentlyShowing = !viewModel.settings.isQuickLaunchCollapsed && (!viewModel.quickLaunchItems.isEmpty || viewModel.isQuickLaunchForceShown)
                        Label(
                            currentlyShowing ? "Hide Quick Launch Bar" : "Show Quick Launch Bar",
                            systemImage: "bolt.horizontal"
                        )
                    }
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "ellipsis.circle")
                            .font(.system(size: 12.5, weight: .medium))
                        Text("Tools")
                            .font(.nook(size: 12, weight: .semibold))
                    }
                    .foregroundStyle(Color(pastel: isToolActive ? palette.accent : palette.primaryInk))
                    .padding(.horizontal, 10)
                    .frame(minHeight: 32)
                    .background(
                        Color(pastel: isToolActive ? palette.accentSoft : palette.idleCard),
                        in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                            .stroke(Color(pastel: isToolActive ? palette.accent : palette.border).opacity(0.65), lineWidth: 0.9)
                    )
                }
                .menuStyle(.borderlessButton)
                .fixedSize()
                .disabled(viewModel.isLocked)
                .accessibilityLabel("Vault tools and view options")
                .help("Import, Scan, Security Health, Themes & View Options")

                if viewModel.isLockAvailable && !viewModel.isLocked {
                    Button {
                        viewModel.lockNow()
                    } label: {
                        HStack(spacing: 5) {
                            Image(systemName: "lock.fill")
                                .font(.system(size: 11, weight: .semibold))
                            Text("Lock")
                                .font(.nook(size: 12, weight: .semibold))
                        }
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                        .padding(.horizontal, 11)
                        .frame(minHeight: 32)
                        .background(Color(pastel: palette.idleCard), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                        .overlay(
                            RoundedRectangle(cornerRadius: 8, style: .continuous)
                                .stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 0.9)
                        )
                    }
                    .buttonStyle(.nookTactile)
                    .accessibilityLabel("Lock vault")
                    .help("Lock vault (⌘L)")
                }

                Button {
                    viewModel.isSettingsPresented.toggle()
                } label: {
                    Image(systemName: "gearshape")
                        .font(.system(size: 12.5, weight: .medium))
                        .foregroundStyle(Color(pastel: viewModel.isSettingsPresented ? palette.accent : palette.secondaryInk))
                        .rotationEffect(.degrees(viewModel.isSettingsPresented ? 45 : 0))
                        .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: viewModel.isSettingsPresented)
                        .frame(width: 32, height: 32)
                        .background(
                            viewModel.isSettingsPresented ? Color(pastel: palette.accentSoft) : Color.clear,
                            in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                        )
                }
                .buttonStyle(.nookTactile)
                .accessibilityLabel("Settings")
                .help("Preferences, Security & Backups (⌘,)")

                Button(action: onDismiss) {
                    Image(systemName: "xmark")
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                        .frame(width: 32, height: 32)
                }
                .buttonStyle(.nookTactile)
                .accessibilityLabel("Hide Nook")
                .help("Hide Nook (Esc)")
            }
        }
        .padding(.horizontal, 16)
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
            case .integrations:
                IntegrationsOverlayView(viewModel: viewModel)
                    .transition(surfaceTransition)
            case .workspace:
                GeometryReader { geo in
                    let layout = WorkspaceColumnLayout.forWidth(geo.size.width)
                    let railVisible = layout == .threeColumn || (layout == .listAndDetail && navigationRevealed)
                    HStack(spacing: 0) {
                        if railVisible {
                            VaultNavigationRail(viewModel: viewModel)
                                .frame(width: 196)
                            Divider().overlay(Color(pastel: palette.border).opacity(0.55))
                        }
                        if layout != .singlePane || !viewModel.narrowShowsDetail {
                            VaultItemList(viewModel: viewModel, showCompactCreateButtons: !railVisible)
                                .frame(width: layout == .singlePane ? nil : 264)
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

        let saveIcon: String = {
            switch viewModel.savePhase {
            case .saved: return "checkmark.circle"
            case .saving: return "arrow.trianglehead.2.clockwise"
            case .unsaved: return "circle.dotted"
            case .paused, .failed: return "exclamationmark.triangle"
            }
        }()

        return HStack(spacing: 10) {
            // Left: calm vault state indicator
            HStack(spacing: 6) {
                Circle()
                    .fill(viewModel.isLocked ? Color(pastel: palette.secondaryInk) : Color(red: 0.22, green: 0.68, blue: 0.44))
                    .frame(width: 7, height: 7)
                Text(viewModel.isLocked ? "Vault locked" : "Vault unlocked")
                    .font(.nook(size: 11.5, weight: .medium))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .accessibilityLabel(viewModel.isLocked ? "Vault is locked" : "Vault is unlocked")
                Text("·")
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                Text(viewModel.protectionMode == .passphrase ? "Zero-Key" : "AES-256")
                    .font(.nook(size: 11.5))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .help(
                        viewModel.protectionMode == .passphrase
                            ? "Zero-key AES-256-GCM encryption (\(viewModel.currentVaultHeader?.effectiveKDF == .argon2id ? "Argon2id" : "PBKDF2") master password)"
                            : "AES-256-GCM encryption protected by device-only Keychain"
                    )

                if !viewModel.isLocked && !viewModel.quickLaunchItems.isEmpty && viewModel.settings.isQuickLaunchCollapsed {
                    Button {
                        withAnimation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion)) {
                            viewModel.updateSettings { $0.isQuickLaunchCollapsed = false }
                        }
                    } label: {
                        HStack(spacing: 3) {
                            Image(systemName: "bolt.horizontal.fill")
                                .font(.system(size: 9))
                            Text("Quick (\(viewModel.quickLaunchItems.count))")
                                .font(.nook(size: 10.5, weight: .medium))
                        }
                        .foregroundStyle(Color(pastel: palette.accent))
                        .padding(.horizontal, 7)
                        .padding(.vertical, 2)
                        .background(Color(pastel: palette.accentSoft), in: Capsule())
                    }
                    .buttonStyle(.nookTactile)
                    .accessibilityLabel("Show Quick Launch bar")
                }
            }

            Spacer(minLength: 12)

            // Center: strictly transient feedback only (completely calm when idle)
            Group {
                if let toast = viewModel.clipboardManager.statusBanner {
                    Label(toast, systemImage: "checkmark.circle.fill")
                        .font(.nook(size: 11.5, weight: .medium))
                        .foregroundStyle(Color(pastel: palette.accent))
                        .id(footerBannerID)
                        .transition(bannerTransition)
                } else if let smartMsg = viewModel.smartSortBanner {
                    HStack(spacing: 6) {
                        Label(smartMsg, systemImage: "sparkles")
                            .font(.nook(size: 11.5, weight: .medium))
                            .foregroundStyle(Color(pastel: palette.accent))
                            .lineLimit(1)
                        if viewModel.hasSmartSortUndo {
                            Button("Undo") {
                                viewModel.undoLastSmartSort()
                            }
                            .buttonStyle(.nookTactile)
                            .font(.nook(size: 11, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                            .padding(.horizontal, 7)
                            .padding(.vertical, 2)
                            .background(Color(pastel: palette.accentSoft), in: Capsule())
                        }
                    }
                    .id(footerBannerID)
                    .transition(bannerTransition)
                }
            }
            .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: footerBannerID)

            Spacer(minLength: 12)

            // Right: honest save status
            HStack(spacing: 5) {
                Image(systemName: saveIcon)
                    .font(.system(size: 11.5, weight: .medium))
                    .foregroundStyle(
                        viewModel.savePhase == .saved
                            ? Color(pastel: palette.secondaryInk)
                            : Color(pastel: palette.accent)
                    )
                Text(viewModel.savePhase.label)
                    .font(.nook(size: 11.5, weight: .medium))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .accessibilityLabel("Save status \(viewModel.savePhase.label)")
            }
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 7)
        .background(Color(pastel: palette.headerBackground).opacity(0.92))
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
                    navigationRevealed = true
                    viewModel.isNewFolderPopoverPresented = true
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

    @ViewBuilder
    private var quickPasteStatusChip: some View {
        switch viewModel.quickPasteResolution {
        case .confident(let target):
            let isTOTP = TOTPGenerator.configuration(for: target) != nil
            let noteTitle = (viewModel.selectedNote ?? viewModel.listedNotes.first)?.title
                .trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            let fieldName = isTOTP ? "2FA" : (target.label.isEmpty ? "Secret" : target.label)
            let chipLabel = noteTitle.isEmpty ? fieldName : "\(noteTitle) · \(fieldName)"
            Button {
                viewModel.performQuickPasteFromSearch(keepOpen: false)
            } label: {
                HStack(spacing: 3) {
                    Text("⏎")
                        .font(.system(size: 10, weight: .bold, design: .monospaced))
                    Text(chipLabel)
                        .font(.system(size: 10.5, weight: .semibold, design: .monospaced))
                        .lineLimit(1)
                }
                .foregroundStyle(Color(pastel: palette.accent))
                .padding(.horizontal, 7)
                .padding(.vertical, 2)
                .background(Color(pastel: palette.accentSoft), in: Capsule())
            }
            .buttonStyle(.nookTactile)
            .transition(reduceMotion ? .opacity : .scale(scale: 0.88).combined(with: .opacity))
            .accessibilityLabel("Copy \(fieldName) from \(noteTitle.isEmpty ? "selected note" : noteTitle)")
            .help("Press Return to copy \(fieldName) and return to your previous app (Shift+Return keeps Nook open)")

        case .ambiguous(let candidates):
            Button {
                viewModel.quickPastePickerKeepOpen = NSEvent.modifierFlags.contains(.shift)
                viewModel.isQuickPastePickerPresented = true
            } label: {
                HStack(spacing: 3) {
                    Text("⏎")
                        .font(.system(size: 10, weight: .bold, design: .monospaced))
                    Text("Choose field (\(candidates.count))")
                        .font(.system(size: 10.5, weight: .semibold, design: .monospaced))
                        .lineLimit(1)
                }
                .foregroundStyle(Color(pastel: palette.accent))
                .padding(.horizontal, 7)
                .padding(.vertical, 2)
                .background(Color(pastel: palette.accentSoft), in: Capsule())
                .overlay(
                    Capsule().stroke(Color(pastel: palette.accent).opacity(0.45), lineWidth: 0.9)
                )
            }
            .buttonStyle(.nookTactile)
            .transition(reduceMotion ? .opacity : .scale(scale: 0.88).combined(with: .opacity))
            .accessibilityLabel("Choose which field to copy (\(candidates.count) options)")
            .help("Multiple fields match — press Return or click to choose which field to copy")

        case .noteBody:
            Button {
                viewModel.performQuickPasteFromSearch(keepOpen: false)
            } label: {
                HStack(spacing: 3) {
                    Text("⏎")
                        .font(.system(size: 10, weight: .bold, design: .monospaced))
                    Text("Copy note")
                        .font(.system(size: 10.5, weight: .semibold, design: .monospaced))
                        .lineLimit(1)
                }
                .foregroundStyle(Color(pastel: palette.accent))
                .padding(.horizontal, 7)
                .padding(.vertical, 2)
                .background(Color(pastel: palette.accentSoft), in: Capsule())
            }
            .buttonStyle(.nookTactile)
            .transition(reduceMotion ? .opacity : .scale(scale: 0.88).combined(with: .opacity))
            .accessibilityLabel("Copy note text")

        case .none:
            EmptyView()
        }
    }

    private var quickPasteFieldPickerPopover: some View {
        let noteTitle = (viewModel.selectedNote ?? viewModel.listedNotes.first)?.title
            .trimmingCharacters(in: .whitespacesAndNewlines) ?? "Selected item"
        let candidates: [SecretEntry] = {
            if case .ambiguous(let list) = viewModel.quickPasteResolution {
                return list
            }
            return []
        }()

        return VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 6) {
                Image(systemName: "doc.on.clipboard")
                    .font(.system(size: 12, weight: .bold))
                    .foregroundStyle(Color(pastel: palette.accent))
                Text("Choose field to copy")
                    .font(.nook(size: 13, weight: .bold, design: .rounded))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
            }
            Text(noteTitle.isEmpty ? "Selected item" : noteTitle)
                .font(.nook(size: 11.5))
                .foregroundStyle(Color(pastel: palette.secondaryInk))
                .lineLimit(1)

            Divider().overlay(Color(pastel: palette.border).opacity(0.5))

            VStack(spacing: 4) {
                ForEach(candidates) { entry in
                    let isTOTP = TOTPGenerator.configuration(for: entry) != nil
                    let label = entry.label.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? "Secret" : entry.label
                    Button {
                        viewModel.pickQuickPasteSecret(entry)
                    } label: {
                        HStack(spacing: 8) {
                            Image(systemName: isTOTP ? "clock.badge.checkmark" : (entry.isMaskedByDefault ? "key.fill" : "text.alignleft"))
                                .font(.system(size: 11.5, weight: .semibold))
                                .foregroundStyle(Color(pastel: palette.accent))
                                .frame(width: 16)
                            Text(label)
                                .font(.nook(size: 12.5, weight: .semibold))
                                .foregroundStyle(Color(pastel: palette.primaryInk))
                                .lineLimit(1)
                            Spacer()
                            Text(isTOTP ? "Copy 2FA" : "Copy")
                                .font(.nook(size: 11, weight: .semibold))
                                .foregroundStyle(Color(pastel: palette.accent))
                                .padding(.horizontal, 7)
                                .padding(.vertical, 2)
                                .background(Color(pastel: palette.accentSoft), in: Capsule())
                        }
                        .padding(.horizontal, 9)
                        .padding(.vertical, 7)
                        .frame(maxWidth: .infinity, minHeight: 32, alignment: .leading)
                        .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                        .overlay(
                            RoundedRectangle(cornerRadius: 8, style: .continuous)
                                .stroke(Color(pastel: palette.border).opacity(0.65), lineWidth: 0.9)
                        )
                    }
                    .buttonStyle(.nookCard)
                    .nookControl("Copy \(label) for \(noteTitle)", hint: "Copies this masked field to the clipboard")
                }
            }
        }
        .padding(12)
        .frame(width: 270)
        .background(Color(pastel: palette.windowBackground))
        .preferredColorScheme(palette.isDark ? .dark : .light)
    }

    private var newPalletPopover: some View {
        let icons = ["🌸", "💼", "✈", "🔐", "🧪", "🛠", "🌙", "🎨"]
        return VStack(alignment: .leading, spacing: 10) {
            Text("New Isolated Vault")
                .font(.system(size: 12.5, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.primaryInk))

            TextField("Vault name (e.g. Work, Client A, Travel)…", text: $newPalletName)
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
                Button("Create Vault") {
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
            Text("Rename Vault")
                .font(.system(size: 12.5, weight: .semibold))
            TextField("Vault name…", text: $renamePalletDraft, onCommit: {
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
