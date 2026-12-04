import NookCore
import SwiftUI

/// Reusable popover for creating a new named folder with a starter note inside it.
struct NewFolderPopoverView: View {
    let palette: PastelPalette
    let existingFolders: [String]
    let onCreate: (String) -> Void
    let onCancel: () -> Void

    @State private var folderName = ""
    @FocusState private var isNameFocused: Bool

    private var trimmedName: String {
        folderName.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private var alreadyExists: Bool {
        guard !trimmedName.isEmpty else { return false }
        return existingFolders.contains { $0.caseInsensitiveCompare(trimmedName) == .orderedSame }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 7) {
                Image(systemName: "folder.badge.plus")
                    .font(.system(size: 13.5, weight: .bold))
                    .foregroundStyle(Color(pastel: palette.accent))
                Text("New Folder")
                    .font(.nook(size: 13.5, weight: .bold, design: .rounded))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
            }

            TextField("Folder name (e.g. Production, Personal)…", text: $folderName)
                .textFieldStyle(.plain)
                .font(.nook(size: 12.5))
                .foregroundStyle(Color(pastel: palette.primaryInk))
                .focused($isNameFocused)
                .padding(.horizontal, 9)
                .padding(.vertical, 7)
                .background(
                    Color(pastel: palette.secretRowBackground),
                    in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                )
                .nookFocusGlow(isFocused: isNameFocused, palette: palette, cornerRadius: 8)
                .onSubmit {
                    submit()
                }

            Text(
                alreadyExists
                    ? "Folder already exists — opens a new note inside it."
                    : "Creates the folder and opens a starter note inside it."
            )
            .font(.nook(size: 11))
            .foregroundStyle(Color(pastel: palette.secondaryInk))
            .fixedSize(horizontal: false, vertical: true)

            HStack(spacing: 8) {
                Spacer()
                Button("Cancel") {
                    onCancel()
                }
                .buttonStyle(.nookTactile)
                .font(.nook(size: 12, weight: .medium))
                .foregroundStyle(Color(pastel: palette.secondaryInk))
                .padding(.horizontal, 10)
                .padding(.vertical, 6)
                .background(Color(pastel: palette.idleCard), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                .nookControl("Cancel", hint: "Closes the new folder popover")

                Button {
                    submit()
                } label: {
                    HStack(spacing: 5) {
                        Image(systemName: "folder.badge.plus")
                            .font(.system(size: 11, weight: .bold))
                        Text("Create Folder")
                            .font(.nook(size: 12, weight: .bold))
                    }
                    .foregroundStyle(Color.nookOnAccent(for: palette))
                    .padding(.horizontal, 12)
                    .padding(.vertical, 6)
                    .background(
                        Color(pastel: palette.accent),
                        in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                    )
                }
                .buttonStyle(.nookTactile)
                .disabled(trimmedName.isEmpty)
                .opacity(trimmedName.isEmpty ? 0.5 : 1.0)
                .nookControl("Create Folder", hint: "Creates the folder with a starter note")
            }
        }
        .padding(14)
        .frame(width: 270)
        .background(Color(pastel: palette.windowBackground))
        .preferredColorScheme(palette.isDark ? .dark : .light)
        .onAppear {
            Task { @MainActor in
                isNameFocused = true
            }
        }
    }

    private func submit() {
        guard !trimmedName.isEmpty else { return }
        onCreate(trimmedName)
    }
}

/// Prominent solid-accent primary CTA for creating a new note.
struct NookProminentNoteButton: View {
    let title: String
    let shortcutHint: String?
    let palette: PastelPalette
    var fullWidth: Bool = false
    var minHeight: CGFloat = 34
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            HStack(spacing: 6) {
                Image(systemName: "plus")
                    .font(.system(size: 12, weight: .bold))
                Text(title)
                    .font(.nook(size: 12.5, weight: .semibold, design: .rounded))
                    .lineLimit(1)
                if fullWidth {
                    Spacer(minLength: 4)
                }
                if let shortcutHint {
                    Text(shortcutHint)
                        .font(.system(size: 10, weight: .medium, design: .monospaced))
                        .opacity(0.85)
                }
            }
            .foregroundStyle(Color.nookOnAccent(for: palette))
            .padding(.horizontal, 12)
            .frame(maxWidth: fullWidth ? .infinity : nil, minHeight: minHeight, alignment: fullWidth ? .leading : .center)
            .background(
                Color(pastel: palette.accent),
                in: RoundedRectangle(cornerRadius: 9, style: .continuous)
            )
            .shadow(
                color: Color(pastel: palette.accent).opacity(palette.isDark ? 0.24 : 0.18),
                radius: 4,
                x: 0,
                y: 1.5
            )
        }
        .buttonStyle(.nookTactile)
        .nookControl(title, hint: "Creates a new note in this vault")
        .help("\(title) (⌘N)")
    }
}

/// Clean accent-tinted CTA for creating a new folder.
struct NookProminentFolderButton: View {
    let title: String
    let shortcutHint: String?
    let palette: PastelPalette
    var fullWidth: Bool = false
    var minHeight: CGFloat = 32
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            HStack(spacing: 6) {
                Image(systemName: "folder.badge.plus")
                    .font(.system(size: 12, weight: .semibold))
                Text(title)
                    .font(.nook(size: 12.5, weight: .semibold, design: .rounded))
                    .lineLimit(1)
                if fullWidth {
                    Spacer(minLength: 4)
                }
                if let shortcutHint {
                    Text(shortcutHint)
                        .font(.system(size: 10, weight: .medium, design: .monospaced))
                        .opacity(0.75)
                }
            }
            .foregroundStyle(Color(pastel: palette.accent))
            .padding(.horizontal, 12)
            .frame(maxWidth: fullWidth ? .infinity : nil, minHeight: minHeight, alignment: fullWidth ? .leading : .center)
            .background(
                Color(pastel: palette.accentSoft),
                in: RoundedRectangle(cornerRadius: 9, style: .continuous)
            )
            .overlay(
                RoundedRectangle(cornerRadius: 9, style: .continuous)
                    .stroke(Color(pastel: palette.accent).opacity(palette.isDark ? 0.45 : 0.35), lineWidth: 1)
            )
        }
        .buttonStyle(.nookTactile)
        .nookControl(title, hint: "Creates a new folder with a starter note")
        .help("\(title) (⌘⇧F)")
    }
}

/// Calm left navigation rail: single home for + New Note / + New Folder, VAULT sections, FOLDERS with drag-and-drop, and Trash.
struct VaultNavigationRail: View {
    @Bindable var viewModel: VaultViewModel

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var renamingFolder: String?
    @State private var renameDraft = ""
    @State private var dropTargetedDestination: VaultNavigation?

    private var palette: PastelPalette { viewModel.palette }

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            // Single unmistakable home for New Note & New Folder
            VStack(spacing: 6) {
                NookProminentNoteButton(
                    title: "New Note",
                    shortcutHint: "⌘N",
                    palette: palette,
                    fullWidth: true,
                    minHeight: 35
                ) {
                    viewModel.createNewNoteInCurrentSection()
                }
                .disabled(viewModel.isLocked)

                NookProminentFolderButton(
                    title: "New Folder",
                    shortcutHint: "⌘⇧F",
                    palette: palette,
                    fullWidth: true,
                    minHeight: 33
                ) {
                    viewModel.isNewFolderPopoverPresented = true
                }
                .disabled(viewModel.isLocked)
                .popover(
                    isPresented: Binding(
                        get: { viewModel.isNewFolderPopoverPresented },
                        set: { viewModel.isNewFolderPopoverPresented = $0 }
                    ),
                    arrowEdge: .trailing
                ) {
                    NewFolderPopoverView(
                        palette: palette,
                        existingFolders: viewModel.allFolderNames,
                        onCreate: { name in
                            viewModel.createFolder(named: name)
                            viewModel.isNewFolderPopoverPresented = false
                        },
                        onCancel: {
                            viewModel.isNewFolderPopoverPresented = false
                        }
                    )
                }
            }
            .padding(.bottom, 10)

            sectionHeader("VAULT")

            railButton("All items", systemImage: "tray.full", count: viewModel.activeNotes.count, navigation: .all)
                .dropDestination(for: String.self) { items, _ in
                    handleDrop(items, destination: .all)
                } isTargeted: { targeted in
                    updateDropTarget(targeted ? .all : nil, matching: .all)
                }

            railButton("Favorites", systemImage: "star", count: viewModel.activeNotes.filter(\.isPinned).count, navigation: .favorites)
                .dropDestination(for: String.self) { items, _ in
                    handleDrop(items, destination: .favorites)
                } isTargeted: { targeted in
                    updateDropTarget(targeted ? .favorites : nil, matching: .favorites)
                }

            sectionHeader("FOLDERS")
                .padding(.top, 10)

            ScrollView(showsIndicators: false) {
                VStack(alignment: .leading, spacing: 2) {
                    if viewModel.allFolderNames.isEmpty {
                        Text("No folders yet")
                            .font(.nook(size: 12))
                            .foregroundStyle(Color(pastel: palette.secondaryInk).opacity(0.8))
                            .padding(.horizontal, 10)
                            .padding(.vertical, 6)
                    } else {
                        ForEach(viewModel.allFolderNames, id: \.self) { folder in
                            folderRailRow(folder)
                        }
                    }
                }
            }

            Spacer(minLength: 0)

            Divider()
                .overlay(Color(pastel: palette.border).opacity(0.45))
                .padding(.vertical, 4)

            railButton("Trash", systemImage: "trash", count: viewModel.trashedNotes.count, navigation: .trash)
                .dropDestination(for: String.self) { items, _ in
                    handleDrop(items, destination: .trash)
                } isTargeted: { targeted in
                    updateDropTarget(targeted ? .trash : nil, matching: .trash)
                }
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 12)
        .frame(maxHeight: .infinity)
        .background(Color(pastel: palette.sidebarBackground))
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Vault navigation")
    }

    private func sectionHeader(_ title: String) -> some View {
        Text(title)
            .font(.system(size: 10.5, weight: .semibold))
            .tracking(0.7)
            .foregroundStyle(Color(pastel: palette.secondaryInk))
            .padding(.horizontal, 10)
            .padding(.bottom, 2)
            .accessibilityAddTraits(.isHeader)
    }

    @ViewBuilder
    private func folderRailRow(_ folder: String) -> some View {
        let nav = VaultNavigation.folder(folder)
        let folderCount = viewModel.activeNotes.filter {
            $0.normalizedFolder?.caseInsensitiveCompare(folder) == .orderedSame
        }.count

        if renamingFolder == folder {
            HStack(spacing: 6) {
                Image(systemName: "folder.fill")
                    .font(.system(size: 12))
                    .foregroundStyle(Color(pastel: palette.accent))
                TextField("Folder name", text: $renameDraft)
                    .textFieldStyle(.plain)
                    .font(.nook(size: 12.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .onSubmit {
                        viewModel.renameFolder(from: folder, to: renameDraft)
                        renamingFolder = nil
                    }
                    .onExitCommand {
                        renamingFolder = nil
                    }
                Button {
                    viewModel.renameFolder(from: folder, to: renameDraft)
                    renamingFolder = nil
                } label: {
                    Image(systemName: "checkmark")
                        .font(.system(size: 10, weight: .bold))
                        .foregroundStyle(Color(pastel: palette.accent))
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Save folder name")
            }
            .frame(maxWidth: .infinity, minHeight: 32, alignment: .leading)
            .padding(.horizontal, 10)
            .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .stroke(Color(pastel: palette.accent), lineWidth: 1.2)
            )
        } else {
            railButton(folder, systemImage: "folder", count: folderCount, navigation: nav)
                .dropDestination(for: String.self) { items, _ in
                    handleDrop(items, destination: nav)
                } isTargeted: { targeted in
                    updateDropTarget(targeted ? nav : nil, matching: nav)
                }
                .contextMenu {
                    Button("New Note in '\(folder)'") {
                        viewModel.navigation = nav
                        viewModel.isViewingTrash = false
                        viewModel.createNewNote(inFolder: folder)
                    }
                    Button("Open Terminal Shell with Folder Env") {
                        viewModel.launchTerminalForFolder(folder)
                    }
                    Button("Diff Against Local .env…") {
                        viewModel.openSmartImport(mode: .envDiff)
                    }
                    Divider()
                    Button("Copy Folder as .env") {
                        viewModel.copyFolderAsDotEnv(folder)
                    }
                    Button("Copy Zero-Disk CLI Command (nook env)") {
                        let quoted = folder.contains(" ") ? "\"\(folder)\"" : folder
                        let cmd = "\"\(viewModel.cliExecutablePath)\" env \(quoted) -- "
                        viewModel.clipboardManager.copySecret(cmd, label: "nook env \(folder)", clearAfter: .off)
                    }
                    Menu("Export Folder Bundle") {
                        Button("Export as Markdown (.md)…") {
                            viewModel.presentExportFolderDialog(folder: folder, format: .markdown)
                        }
                        Button("Export as Plain Text (.txt)…") {
                            viewModel.presentExportFolderDialog(folder: folder, format: .plainText)
                        }
                        Button("Export as .env File…") {
                            viewModel.presentExportFolderDialog(folder: folder, format: .dotEnv)
                        }
                    }
                    Button("Rename Folder…") {
                        renameDraft = folder
                        renamingFolder = folder
                    }
                    Divider()
                    Button("Move Folder to Trash", role: .destructive) {
                        withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                            viewModel.deleteFolder(folder)
                            if viewModel.navigation == nav {
                                viewModel.navigation = .all
                            }
                        }
                    }
                }
        }
    }

    private func railButton(
        _ title: String,
        systemImage: String,
        count: Int? = nil,
        navigation: VaultNavigation
    ) -> some View {
        let selected = viewModel.navigation == navigation
        let isDropTargeted = dropTargetedDestination == navigation
        return Button {
            viewModel.navigation = navigation
            viewModel.isViewingTrash = navigation == .trash
            if navigation == .trash {
                viewModel.listFilter = .all
            }
            viewModel.narrowShowsDetail = false
            if viewModel.selectedNote.map({ navigation.includes($0) }) != true {
                viewModel.selectedNoteID = viewModel.listedNotes.first?.id
            }
        } label: {
            HStack(spacing: 8) {
                Image(systemName: systemImage)
                    .font(.system(size: 12.5, weight: selected ? .semibold : .regular))
                    .foregroundStyle(Color(pastel: selected || isDropTargeted ? palette.accent : palette.secondaryInk))
                    .frame(width: 16)
                Text(title)
                    .font(.nook(size: 13, weight: selected ? .semibold : .regular))
                    .foregroundStyle(Color(pastel: selected || isDropTargeted ? palette.accent : palette.primaryInk))
                    .lineLimit(1)
                Spacer(minLength: 4)
                if let count, count > 0 {
                    Text("\(count)")
                        .font(.nook(size: 11.5, weight: .medium))
                        .foregroundStyle(Color(pastel: selected ? palette.accent : palette.secondaryInk))
                }
            }
            .frame(maxWidth: .infinity, minHeight: 32, alignment: .leading)
            .padding(.horizontal, 10)
            .background(
                isDropTargeted
                    ? Color(pastel: palette.accentSoft)
                    : (selected ? Color(pastel: palette.selectedCard) : Color.clear),
                in: RoundedRectangle(cornerRadius: 8, style: .continuous)
            )
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .stroke(
                        isDropTargeted ? Color(pastel: palette.accent) : Color.clear,
                        lineWidth: 1.3
                    )
            )
        }
        .buttonStyle(.nookCard)
        .accessibilityLabel(title)
        .accessibilityHint(selected ? "Selected" : "Show these items")
        .accessibilityAddTraits(selected ? .isSelected : [])
    }

    private func updateDropTarget(_ next: VaultNavigation?, matching target: VaultNavigation) {
        if let next {
            dropTargetedDestination = next
        } else if dropTargetedDestination == target {
            dropTargetedDestination = nil
        }
    }

    private func handleDrop(_ items: [String], destination: VaultNavigation) -> Bool {
        dropTargetedDestination = nil
        guard !viewModel.isLocked,
              let raw = items.first,
              let noteID = UUID(uuidString: raw) else { return false }

        switch destination {
        case .folder(let folder):
            viewModel.moveNote(noteID, toFolder: folder)
            return true
        case .all:
            viewModel.moveNote(noteID, toFolder: nil)
            return true
        case .favorites:
            if let note = viewModel.notes.first(where: { $0.id == noteID }), !note.isPinned {
                viewModel.togglePinNote(noteID)
            }
            return true
        case .trash:
            viewModel.deleteNote(noteID)
            return true
        }
    }
}

/// Calm middle column: clean header with unified Sort & Filter menu, breathable borderless-idle cards, and compact create fallback only when rail is hidden.
struct VaultItemList: View {
    @Bindable var viewModel: VaultViewModel
    var showCompactCreateButtons: Bool = false

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Namespace private var selectionNamespace
    @State private var isCreatingFolderCompact = false
    @State private var isCreatingFolderEmpty = false

    private var palette: PastelPalette { viewModel.palette }

    private var showFolderInSubtitle: Bool {
        switch viewModel.navigation {
        case .all, .favorites: return true
        case .folder, .trash: return false
        }
    }

    private var sortLabel: String {
        switch viewModel.listSortOrder {
        case .updatedDescending: return "Last modified"
        case .titleAscending: return "Title A–Z"
        case .category: return "Category"
        }
    }

    var body: some View {
        let reusedSet = viewModel.reusedSecretIDs

        VStack(spacing: 0) {
            // Single clean header row
            HStack(spacing: 6) {
                Text(heading)
                    .font(.nook(size: 14, weight: .bold, design: .rounded))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .lineLimit(1)

                Spacer(minLength: 4)

                if viewModel.navigation == .trash {
                    if !viewModel.trashedNotes.isEmpty {
                        Button("Empty Trash") {
                            viewModel.requestEmptyTrashConfirmation()
                        }
                        .buttonStyle(.nookTactile)
                        .font(.nook(size: 11.5, weight: .semibold))
                        .foregroundStyle(palette.isDark ? Color(red: 1.0, green: 0.62, blue: 0.66) : Color(red: 0.72, green: 0.14, blue: 0.20))
                        .padding(.horizontal, 9)
                        .padding(.vertical, 5)
                        .background(
                            palette.isDark ? Color(red: 0.76, green: 0.18, blue: 0.24).opacity(0.24) : Color(red: 0.99, green: 0.89, blue: 0.91),
                            in: RoundedRectangle(cornerRadius: 7, style: .continuous)
                        )
                        .disabled(viewModel.isLocked)
                        .nookControl("Empty Trash", hint: "Permanently deletes all items in Trash after confirmation")
                    }
                } else {
                    // Unified Sort & Filter menu (replaces extra row of filter chips)
                    Menu {
                        Section("Sort by") {
                            ForEach(NoteListSortOrder.allCases) { order in
                                Button {
                                    withAnimation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion)) {
                                        viewModel.listSortOrder = order
                                    }
                                } label: {
                                    if viewModel.listSortOrder == order {
                                        Label(order.displayName, systemImage: "checkmark")
                                    } else {
                                        Text(order.displayName)
                                    }
                                }
                            }
                        }

                        Divider()

                        Section("Filter") {
                            ForEach(NoteListFilter.allCases) { filter in
                                let count = viewModel.sectionFilterCount(filter)
                                Button {
                                    withAnimation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion)) {
                                        viewModel.listFilter = filter
                                        if viewModel.selectedNoteID == nil || !viewModel.listedNotes.contains(where: { $0.id == viewModel.selectedNoteID }) {
                                            viewModel.selectedNoteID = viewModel.listedNotes.first?.id
                                        }
                                    }
                                } label: {
                                    let title = filter == .all ? "All items" : "\(filter.displayName) (\(count))"
                                    if viewModel.listFilter == filter {
                                        Label(title, systemImage: "checkmark")
                                    } else {
                                        Text(title)
                                    }
                                }
                            }
                        }
                    } label: {
                        HStack(spacing: 4) {
                            Text(sortLabel)
                                .font(.nook(size: 11.5, weight: .medium))
                            Image(systemName: "chevron.down")
                                .font(.system(size: 8.5, weight: .semibold))
                        }
                        .foregroundStyle(Color(pastel: viewModel.listFilter != .all ? palette.accent : palette.secondaryInk))
                        .padding(.horizontal, 7)
                        .padding(.vertical, 5)
                        .background(
                            viewModel.listFilter != .all ? Color(pastel: palette.accentSoft) : Color.clear,
                            in: RoundedRectangle(cornerRadius: 7, style: .continuous)
                        )
                    }
                    .menuStyle(.borderlessButton)
                    .fixedSize()
                    .accessibilityLabel("Sort and filter items")
                    .help("Sort (\(sortLabel)) & filter items")

                    // Only shown when left rail is collapsed on narrow windows
                    if showCompactCreateButtons {
                        Button {
                            viewModel.createNewNoteInCurrentSection()
                        } label: {
                            Image(systemName: "plus")
                                .font(.system(size: 11.5, weight: .bold))
                                .foregroundStyle(Color.nookOnAccent(for: palette))
                                .frame(width: 28, height: 28)
                                .background(Color(pastel: palette.accent), in: RoundedRectangle(cornerRadius: 7, style: .continuous))
                        }
                        .buttonStyle(.nookTactile)
                        .disabled(viewModel.isLocked)
                        .nookControl("New Note", hint: "Creates a new note in \(heading)")
                        .help("New Note (⌘N)")

                        Button {
                            isCreatingFolderCompact = true
                        } label: {
                            Image(systemName: "folder.badge.plus")
                                .font(.system(size: 11.5, weight: .semibold))
                                .foregroundStyle(Color(pastel: palette.accent))
                                .frame(width: 28, height: 28)
                                .background(Color(pastel: palette.accentSoft), in: RoundedRectangle(cornerRadius: 7, style: .continuous))
                        }
                        .buttonStyle(.nookTactile)
                        .disabled(viewModel.isLocked)
                        .nookControl("New Folder", hint: "Creates a new folder")
                        .help("New Folder (⌘⇧F)")
                        .popover(isPresented: $isCreatingFolderCompact, arrowEdge: .bottom) {
                            NewFolderPopoverView(
                                palette: palette,
                                existingFolders: viewModel.allFolderNames,
                                onCreate: { name in
                                    viewModel.createFolder(named: name)
                                    isCreatingFolderCompact = false
                                },
                                onCancel: {
                                    isCreatingFolderCompact = false
                                }
                            )
                        }
                    }
                }
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 10)

            // Active filter dismissal pill (only visible when a filter is active)
            if viewModel.navigation != .trash && viewModel.listFilter != .all {
                HStack(spacing: 6) {
                    Text("Filtered: \(viewModel.listFilter.displayName)")
                        .font(.nook(size: 11, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.accent))
                    Spacer()
                    Button {
                        withAnimation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion)) {
                            viewModel.listFilter = .all
                        }
                    } label: {
                        Label("Clear", systemImage: "xmark")
                            .font(.nook(size: 10.5, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                    }
                    .buttonStyle(.plain)
                }
                .padding(.horizontal, 14)
                .padding(.bottom, 7)
            }

            if viewModel.listedNotes.isEmpty {
                emptyListState
            } else {
                ScrollView(showsIndicators: false) {
                    LazyVStack(spacing: 4) {
                        ForEach(viewModel.listedNotes) { note in
                            let hasReused = viewModel.noteHasReusedSecret(note, reusedSet: reusedSet)
                            let hasTOTP = note.secrets.contains { TOTPGenerator.configuration(for: $0) != nil }
                            VaultNoteCardRow(
                                note: note,
                                isSelected: note.id == viewModel.selectedNoteID,
                                showFolderInSubtitle: showFolderInSubtitle,
                                hasReusedSecret: hasReused,
                                hasTOTP: hasTOTP,
                                urgentExpiry: note.urgentExpiryState(),
                                availableFolders: viewModel.allFolderNames,
                                palette: palette,
                                selectionNamespace: selectionNamespace,
                                onSelect: {
                                    withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                                        viewModel.selectNote(note.id)
                                        viewModel.narrowShowsDetail = true
                                    }
                                },
                                onTogglePin: {
                                    withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                                        viewModel.togglePinNote(note.id)
                                    }
                                },
                                onMoveToFolder: { folder in
                                    withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                                        viewModel.moveNote(note.id, toFolder: folder)
                                    }
                                },
                                onCopyEnv: { viewModel.copyNoteAsDotEnv(note) },
                                onExportMarkdown: { viewModel.presentExportNoteDialog(for: note, format: .markdown) },
                                onExportPlainText: { viewModel.presentExportNoteDialog(for: note, format: .plainText) },
                                onRestoreFromTrash: {
                                    withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                                        viewModel.restoreNoteFromTrash(note.id)
                                    }
                                },
                                onDelete: {
                                    withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                                        viewModel.deleteNote(note.id)
                                    }
                                }
                            )
                            .draggable(note.id.uuidString)
                        }
                    }
                    .padding(.horizontal, 10)
                    .padding(.bottom, 10)
                    .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: viewModel.selectedNoteID)
                }
            }
        }
        .background(Color(pastel: palette.windowBackground))
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Matching items")
    }

    private var emptyListState: some View {
        VStack(spacing: 10) {
            if viewModel.navigation == .trash {
                Image(systemName: "trash")
                    .font(.system(size: 20))
                    .foregroundStyle(Color(pastel: palette.secondaryInk).opacity(0.6))
                Text("Trash is empty")
                    .font(.nook(size: 14, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                Text("Deleted items remain recoverable for 30 days.")
                    .font(.nook(size: 12))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .multilineTextAlignment(.center)
            } else if viewModel.listFilter != .all {
                Text("No \(viewModel.listFilter.displayName.lowercased()) items")
                    .font(.nook(size: 14, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                Button("Show All Items") {
                    viewModel.listFilter = .all
                }
                .buttonStyle(.nookTactile)
                .font(.nook(size: 12, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.accent))
                .padding(.horizontal, 12)
                .padding(.vertical, 6)
                .background(Color(pastel: palette.accentSoft), in: Capsule())
                .nookControl("Show All Items", hint: "Clears the active item filter")
            } else if !viewModel.searchQuery.isEmpty {
                Text("No matching items")
                    .font(.nook(size: 14, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                Text("Try a different title, folder or label.")
                    .font(.nook(size: 12))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .multilineTextAlignment(.center)
                Button("Clear search") { viewModel.updateSearchQuery("") }
                    .buttonStyle(.nookTactile)
                    .font(.nook(size: 12, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.accent))
                    .padding(.horizontal, 12)
                    .padding(.vertical, 6)
                    .background(Color(pastel: palette.accentSoft), in: Capsule())
                    .nookControl("Clear search", hint: "Shows every item in this section")
            } else {
                Text("No items yet")
                    .font(.nook(size: 14.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                Text("Create a note or folder to get started.")
                    .font(.nook(size: 12))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .multilineTextAlignment(.center)
                if showCompactCreateButtons {
                    VStack(spacing: 7) {
                        NookProminentNoteButton(
                            title: "New Note",
                            shortcutHint: nil,
                            palette: palette,
                            fullWidth: true,
                            minHeight: 34
                        ) {
                            viewModel.createNewNoteInCurrentSection()
                        }
                        .disabled(viewModel.isLocked)

                        NookProminentFolderButton(
                            title: "New Folder",
                            shortcutHint: nil,
                            palette: palette,
                            fullWidth: true,
                            minHeight: 32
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
                    .frame(maxWidth: 180)
                    .padding(.top, 2)
                }
            }
        }
        .padding(20)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private var heading: String {
        switch viewModel.navigation {
        case .all: return "All items"
        case .favorites: return "Favorites"
        case .folder(let name): return name
        case .trash: return "Trash"
        }
    }
}

/// Calm, breathable note card inspired by the workspace redesign: rounded category icon, clean 2-line hierarchy, relative timestamp, borderless idle state.
private struct VaultNoteCardRow: View {
    let note: NoteItem
    let isSelected: Bool
    let showFolderInSubtitle: Bool
    let hasReusedSecret: Bool
    let hasTOTP: Bool
    let urgentExpiry: SecretExpiryState?
    let availableFolders: [String]
    let palette: PastelPalette
    let selectionNamespace: Namespace.ID
    let onSelect: () -> Void
    let onTogglePin: () -> Void
    let onMoveToFolder: (String?) -> Void
    let onCopyEnv: () -> Void
    let onExportMarkdown: () -> Void
    let onExportPlainText: () -> Void
    let onRestoreFromTrash: () -> Void
    let onDelete: () -> Void

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var isHovered = false

    private var displayTitle: String {
        let trimmed = note.title.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty ? "Untitled Note" : trimmed
    }

    private var subtitleLine: String {
        var parts: [String] = []
        if showFolderInSubtitle, let folder = note.normalizedFolder {
            parts.append(folder)
        }
        parts.append(note.category.displayName)
        if !note.secrets.isEmpty {
            parts.append("\(note.secrets.count) \(note.secrets.count == 1 ? "secret" : "secrets")")
        }
        return parts.joined(separator: " / ")
    }

    private var relativeUpdatedLabel: String {
        let interval = max(0, Date().timeIntervalSince(note.updatedAt))
        if interval < 60 { return "now" }
        if interval < 3600 { return "\(Int(interval / 60))m ago" }
        if interval < 86400 { return "\(Int(interval / 3600))h ago" }
        if interval < 86400 * 7 { return "\(Int(interval / 86400))d ago" }
        let df = DateFormatter()
        df.dateFormat = "MMM d"
        return df.string(from: note.updatedAt)
    }

    var body: some View {
        Button(action: onSelect) {
            HStack(spacing: 10) {
                // Soft rounded category icon badge
                ZStack {
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .fill(
                            palette.isDark
                                ? Color(pastel: note.category.pastelStyle.dot).opacity(0.22)
                                : Color(pastel: note.category.pastelStyle.badgeBackground)
                        )
                    Image(systemName: note.category.systemImage)
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundStyle(Color(pastel: note.category.pastelStyle.dot))
                }
                .frame(width: 30, height: 30)

                VStack(alignment: .leading, spacing: 2.5) {
                    HStack(spacing: 5) {
                        Text(displayTitle)
                            .font(.nook(size: 13, weight: .semibold))
                            .foregroundStyle(Color(pastel: isSelected ? palette.accent : palette.primaryInk))
                            .lineLimit(1)

                        if note.isPinned {
                            Image(systemName: "star.fill")
                                .font(.system(size: 9))
                                .foregroundStyle(Color(pastel: palette.accent))
                        }

                        Spacer(minLength: 4)

                        Text(relativeUpdatedLabel)
                            .font(.nook(size: 11))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                            .lineLimit(1)
                    }

                    HStack(spacing: 5) {
                        Text(subtitleLine)
                            .font(.nook(size: 11.5))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                            .lineLimit(1)

                        Spacer(minLength: 2)

                        if hasTOTP {
                            Text("2FA")
                                .font(.system(size: 9, weight: .bold, design: .monospaced))
                                .foregroundStyle(Color(pastel: palette.accent))
                                .padding(.horizontal, 5)
                                .padding(.vertical, 1)
                                .background(Color(pastel: palette.accentSoft), in: Capsule())
                        }

                        if let expiry = urgentExpiry {
                            let isExpired: Bool = {
                                if case .expired = expiry { return true }
                                return false
                            }()
                            Text(expiry.badgeLabel)
                                .font(.nook(size: 9.5, weight: .semibold))
                                .foregroundStyle(
                                    palette.isDark
                                        ? (isExpired ? Color(red: 1.0, green: 0.62, blue: 0.66) : Color(red: 1.0, green: 0.82, blue: 0.50))
                                        : (isExpired ? Color(red: 0.72, green: 0.14, blue: 0.20) : Color(red: 0.62, green: 0.34, blue: 0.04))
                                )
                        }

                        if hasReusedSecret {
                            Text("Reused")
                                .font(.nook(size: 9.5, weight: .semibold))
                                .foregroundStyle(
                                    palette.isDark
                                        ? Color(red: 0.85, green: 0.71, blue: 0.98)
                                        : Color(red: 0.48, green: 0.20, blue: 0.60)
                                )
                        }
                    }
                }
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 9)
            .frame(maxWidth: .infinity, minHeight: 50, alignment: .leading)
            .background {
                ZStack {
                    if isHovered && !isSelected {
                        RoundedRectangle(cornerRadius: 10, style: .continuous)
                            .fill(Color(pastel: palette.accentSoft).opacity(0.42))
                    }
                    if isSelected {
                        RoundedRectangle(cornerRadius: 10, style: .continuous)
                            .fill(Color(pastel: palette.selectedCard))
                            .matchedGeometryEffect(id: "selectedVaultItemCard", in: selectionNamespace)
                    }
                }
            }
        }
        .buttonStyle(.nookCard)
        .animation(NookMotion.resolve(NookMotion.gentle, reduceMotion: reduceMotion), value: isHovered)
        .onHover { isHovered = $0 }
        .accessibilityLabel("\(displayTitle), \(note.category.displayName)")
        .accessibilityHint("Opens this item. Secret values stay hidden.")
        .accessibilityAddTraits(isSelected ? .isSelected : [])
        .contextMenu {
            if note.isTrashed {
                Button("Restore Note from Trash", action: onRestoreFromTrash)
                Divider()
                Button("Delete Permanently", role: .destructive, action: onDelete)
            } else {
                Button(note.isPinned ? "Remove from Favorites" : "Add to Favorites", action: onTogglePin)
                Menu("Move to Folder") {
                    if note.normalizedFolder != nil {
                        Button("Remove from Folder") { onMoveToFolder(nil) }
                        if !availableFolders.isEmpty { Divider() }
                    }
                    ForEach(availableFolders, id: \.self) { folder in
                        Button {
                            onMoveToFolder(folder)
                        } label: {
                            if note.normalizedFolder?.caseInsensitiveCompare(folder) == .orderedSame {
                                Label(folder, systemImage: "checkmark")
                            } else {
                                Text(folder)
                            }
                        }
                    }
                }
                if !note.secrets.isEmpty {
                    Button("Copy Secrets as .env", action: onCopyEnv)
                }
                Menu("Export Note") {
                    Button("Export as Markdown (.md)…", action: onExportMarkdown)
                    Button("Export as Plain Text (.txt)…", action: onExportPlainText)
                }
                Divider()
                Button("Move to Trash", role: .destructive, action: onDelete)
            }
        }
    }
}
