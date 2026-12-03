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
    var minHeight: CGFloat = 32
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            HStack(spacing: 6) {
                Image(systemName: "plus")
                    .font(.system(size: 12, weight: .bold))
                Text(title)
                    .font(.nook(size: 12.5, weight: .bold, design: .rounded))
                    .lineLimit(1)
                if fullWidth {
                    Spacer(minLength: 4)
                }
                if let shortcutHint {
                    Text(shortcutHint)
                        .font(.system(size: 10, weight: .semibold, design: .monospaced))
                        .padding(.horizontal, 5)
                        .padding(.vertical, 2)
                        .background(
                            Color.nookOnAccent(for: palette).opacity(palette.isDark ? 0.14 : 0.2),
                            in: RoundedRectangle(cornerRadius: 5, style: .continuous)
                        )
                }
            }
            .foregroundStyle(Color.nookOnAccent(for: palette))
            .padding(.horizontal, fullWidth ? 11 : 12)
            .frame(maxWidth: fullWidth ? .infinity : nil, minHeight: minHeight, alignment: fullWidth ? .leading : .center)
            .background(
                LinearGradient(
                    colors: [
                        Color(pastel: palette.accent),
                        Color(pastel: palette.accent).opacity(0.88)
                    ],
                    startPoint: .topLeading,
                    endPoint: .bottomTrailing
                ),
                in: RoundedRectangle(cornerRadius: 9, style: .continuous)
            )
            .overlay(
                RoundedRectangle(cornerRadius: 9, style: .continuous)
                    .stroke(Color.white.opacity(palette.isDark ? 0.16 : 0.22), lineWidth: 0.9)
            )
            .shadow(
                color: Color(pastel: palette.accent).opacity(palette.isDark ? 0.34 : 0.28),
                radius: 6,
                x: 0,
                y: 2
            )
        }
        .buttonStyle(.nookTactile)
        .nookControl(title, hint: "Creates a new note in this vault")
        .help("\(title) (⌘N)")
    }
}

/// Prominent accent-outlined CTA for creating a new folder.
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
                    .font(.system(size: 12, weight: .bold))
                Text(title)
                    .font(.nook(size: 12.5, weight: .semibold, design: .rounded))
                    .lineLimit(1)
                if fullWidth {
                    Spacer(minLength: 4)
                }
                if let shortcutHint {
                    Text(shortcutHint)
                        .font(.system(size: 10, weight: .semibold, design: .monospaced))
                        .opacity(0.82)
                        .padding(.horizontal, 5)
                        .padding(.vertical, 2)
                        .background(
                            Color(pastel: palette.accent).opacity(palette.isDark ? 0.16 : 0.12),
                            in: RoundedRectangle(cornerRadius: 5, style: .continuous)
                        )
                }
            }
            .foregroundStyle(Color(pastel: palette.accent))
            .padding(.horizontal, fullWidth ? 11 : 11)
            .frame(maxWidth: fullWidth ? .infinity : nil, minHeight: minHeight, alignment: fullWidth ? .leading : .center)
            .background(
                Color(pastel: palette.accentSoft),
                in: RoundedRectangle(cornerRadius: 9, style: .continuous)
            )
            .overlay(
                RoundedRectangle(cornerRadius: 9, style: .continuous)
                    .stroke(Color(pastel: palette.accent).opacity(palette.isDark ? 0.65 : 0.55), lineWidth: 1.3)
            )
            .shadow(
                color: Color(pastel: palette.accent).opacity(palette.isDark ? 0.18 : 0.10),
                radius: 3,
                x: 0,
                y: 1
            )
        }
        .buttonStyle(.nookTactile)
        .nookControl(title, hint: "Creates a new folder with a starter note")
        .help("\(title) (⌘⇧F)")
    }
}

/// Left rail: prominent creation controls, All items, Favorites, folders (with drag-and-drop & full actions) and Trash.
struct VaultNavigationRail: View {
    @Bindable var viewModel: VaultViewModel

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var isCreatingFolderPrimary = false
    @State private var isCreatingFolderHeader = false
    @State private var isCreatingFolderEmpty = false
    @State private var renamingFolder: String?
    @State private var renameDraft = ""
    @State private var dropTargetedDestination: VaultNavigation?

    private var palette: PastelPalette { viewModel.palette }

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            // Prominent primary creation controls pinned at the top of the rail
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
                    isCreatingFolderPrimary = true
                }
                .disabled(viewModel.isLocked)
                .popover(isPresented: $isCreatingFolderPrimary, arrowEdge: .trailing) {
                    NewFolderPopoverView(
                        palette: palette,
                        existingFolders: viewModel.allFolderNames,
                        onCreate: { name in
                            viewModel.createFolder(named: name)
                            isCreatingFolderPrimary = false
                        },
                        onCancel: {
                            isCreatingFolderPrimary = false
                        }
                    )
                }
            }
            .padding(.bottom, 4)

            Divider()
                .overlay(Color(pastel: palette.border).opacity(0.55))
                .padding(.bottom, 2)

            railButton("All items", systemImage: "tray.full", count: viewModel.activeNotes.count, navigation: .all)
                .dropDestination(for: String.self) { items, _ in
                    handleDrop(items, destination: .all)
                } isTargeted: { targeted in
                    updateDropTarget(targeted ? .all : nil, matching: .all)
                }

            railButton("Favorites", systemImage: "pin", count: viewModel.activeNotes.filter(\.isPinned).count, navigation: .favorites)
                .dropDestination(for: String.self) { items, _ in
                    handleDrop(items, destination: .favorites)
                } isTargeted: { targeted in
                    updateDropTarget(targeted ? .favorites : nil, matching: .favorites)
                }

            HStack(spacing: 6) {
                Text("Folders")
                    .font(.nook(size: 12, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .accessibilityAddTraits(.isHeader)
                Spacer()
                Button {
                    isCreatingFolderHeader = true
                } label: {
                    HStack(spacing: 3) {
                        Image(systemName: "plus")
                            .font(.system(size: 10, weight: .bold))
                        Text("Add")
                            .font(.nook(size: 11, weight: .semibold))
                    }
                    .foregroundStyle(Color(pastel: palette.accent))
                    .padding(.horizontal, 8)
                    .padding(.vertical, 4)
                    .background(Color(pastel: palette.accentSoft), in: Capsule())
                    .overlay(
                        Capsule()
                            .stroke(Color(pastel: palette.accent).opacity(0.45), lineWidth: 1)
                    )
                }
                .buttonStyle(.nookTactile)
                .disabled(viewModel.isLocked)
                .nookControl("Add folder", hint: "Creates a new folder in this vault")
                .help("New Folder (⌘⇧F)")
                .popover(isPresented: $isCreatingFolderHeader, arrowEdge: .trailing) {
                    NewFolderPopoverView(
                        palette: palette,
                        existingFolders: viewModel.allFolderNames,
                        onCreate: { name in
                            viewModel.createFolder(named: name)
                            isCreatingFolderHeader = false
                        },
                        onCancel: {
                            isCreatingFolderHeader = false
                        }
                    )
                }
            }
            .padding(.top, 6)
            .padding(.horizontal, 2)

            ScrollView {
                VStack(alignment: .leading, spacing: 2) {
                    if viewModel.allFolderNames.isEmpty {
                        Button {
                            isCreatingFolderEmpty = true
                        } label: {
                            HStack(spacing: 6) {
                                Image(systemName: "folder.badge.plus")
                                    .font(.system(size: 12, weight: .semibold))
                                Text("Add your first folder")
                                    .font(.nook(size: 12, weight: .medium))
                            }
                            .foregroundStyle(Color(pastel: palette.accent))
                            .frame(maxWidth: .infinity, minHeight: 34, alignment: .center)
                            .padding(.horizontal, 8)
                            .background(
                                Color(pastel: palette.accentSoft).opacity(0.45),
                                in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                            )
                            .overlay(
                                RoundedRectangle(cornerRadius: 8, style: .continuous)
                                    .stroke(
                                        Color(pastel: palette.accent).opacity(0.5),
                                        style: StrokeStyle(lineWidth: 1.1, dash: [4, 3])
                                    )
                            )
                        }
                        .buttonStyle(.nookTactile)
                        .disabled(viewModel.isLocked)
                        .nookControl("Add your first folder", hint: "Creates a new folder in this vault")
                        .padding(.top, 4)
                        .popover(isPresented: $isCreatingFolderEmpty, arrowEdge: .trailing) {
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
                    } else {
                        ForEach(viewModel.allFolderNames, id: \.self) { folder in
                            folderRailRow(folder)
                        }
                    }
                }
            }

            Spacer(minLength: 0)
            railButton("Trash", systemImage: "trash", count: viewModel.trashedNotes.count, navigation: .trash)
                .dropDestination(for: String.self) { items, _ in
                    handleDrop(items, destination: .trash)
                } isTargeted: { targeted in
                    updateDropTarget(targeted ? .trash : nil, matching: .trash)
                }
        }
        .padding(9)
        .frame(maxHeight: .infinity)
        .background(Color(pastel: palette.sidebarBackground))
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Vault navigation")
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
            .padding(.horizontal, 8)
            .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .stroke(Color(pastel: palette.accent), lineWidth: 1.3)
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
            HStack(spacing: 6) {
                Label(title, systemImage: systemImage)
                    .font(.nook(size: 13, weight: selected ? .semibold : .regular))
                    .foregroundStyle(Color(pastel: selected || isDropTargeted ? palette.accent : palette.primaryInk))
                    .lineLimit(1)
                Spacer(minLength: 4)
                if let count, count > 0 {
                    Text("\(count)")
                        .font(.nook(size: 11, weight: .semibold))
                        .foregroundStyle(Color(pastel: selected ? palette.accent : palette.secondaryInk))
                }
            }
            .frame(maxWidth: .infinity, minHeight: 32, alignment: .leading)
            .padding(.horizontal, 8)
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
                        lineWidth: 1.4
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

/// Middle column: rich sortable, filterable, draggable item cards for the active navigation section.
struct VaultItemList: View {
    @Bindable var viewModel: VaultViewModel

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Namespace private var selectionNamespace
    @State private var isCreatingFolderEmpty = false

    private var palette: PastelPalette { viewModel.palette }

    private var showFolderChipOnCards: Bool {
        switch viewModel.navigation {
        case .all, .favorites: return true
        case .folder, .trash: return false
        }
    }

    var body: some View {
        let reusedSet = viewModel.reusedSecretIDs

        VStack(spacing: 0) {
            // Section header with count, sort menu / Empty Trash, and quick + Note button
            HStack(spacing: 6) {
                Text(heading)
                    .font(.nook(size: 13, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .lineLimit(1)
                Text("\(viewModel.listedNotes.count)")
                    .font(.nook(size: 11, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .contentTransition(.numericText())
                    .padding(.horizontal, 6)
                    .padding(.vertical, 2)
                    .background(Color(pastel: palette.idleCard), in: Capsule())
                    .accessibilityLabel("\(viewModel.listedNotes.count) items")

                Spacer(minLength: 4)

                if viewModel.navigation == .trash {
                    if !viewModel.trashedNotes.isEmpty {
                        Button {
                            viewModel.requestEmptyTrashConfirmation()
                        } label: {
                            HStack(spacing: 4) {
                                Image(systemName: "trash.slash")
                                    .font(.system(size: 10.5, weight: .semibold))
                                Text("Empty")
                                    .font(.nook(size: 11, weight: .semibold))
                            }
                            .foregroundStyle(palette.isDark ? Color(red: 1.0, green: 0.62, blue: 0.66) : Color(red: 0.76, green: 0.18, blue: 0.24))
                            .padding(.horizontal, 8)
                            .padding(.vertical, 5)
                            .background(
                                (palette.isDark ? Color(red: 0.76, green: 0.18, blue: 0.24).opacity(0.28) : Color(red: 0.99, green: 0.87, blue: 0.89)),
                                in: RoundedRectangle(cornerRadius: 7, style: .continuous)
                            )
                        }
                        .buttonStyle(.nookTactile)
                        .disabled(viewModel.isLocked)
                        .nookControl("Empty Trash", hint: "Permanently deletes all items in Trash after confirmation")
                    }
                } else {
                    Menu {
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
                    } label: {
                        Image(systemName: "arrow.up.arrow.down")
                            .font(.system(size: 11, weight: .semibold))
                            .foregroundStyle(Color(pastel: viewModel.listSortOrder == .updatedDescending ? palette.secondaryInk : palette.accent))
                            .frame(width: 28, height: 28)
                            .background(
                                Color(pastel: viewModel.listSortOrder == .updatedDescending ? palette.idleCard : palette.accentSoft),
                                in: RoundedRectangle(cornerRadius: 7, style: .continuous)
                            )
                    }
                    .menuStyle(.borderlessButton)
                    .fixedSize()
                    .accessibilityLabel("Sort items")
                    .help("Sort: \(viewModel.listSortOrder.displayName)")

                    Button {
                        viewModel.createNewNoteInCurrentSection()
                    } label: {
                        HStack(spacing: 4) {
                            Image(systemName: "plus")
                                .font(.system(size: 10.5, weight: .bold))
                            Text("Note")
                                .font(.nook(size: 11.5, weight: .bold))
                        }
                        .foregroundStyle(Color.nookOnAccent(for: palette))
                        .padding(.horizontal, 9)
                        .padding(.vertical, 5)
                        .background(
                            Color(pastel: palette.accent),
                            in: RoundedRectangle(cornerRadius: 7, style: .continuous)
                        )
                    }
                    .buttonStyle(.nookTactile)
                    .disabled(viewModel.isLocked)
                    .nookControl("New Note", hint: "Creates a new note in \(heading)")
                    .help("New Note in \(heading) (⌘N)")
                }
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 7)

            // Quick filter chips (All / 2FA / Expiring / Reused)
            if viewModel.navigation != .trash {
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 5) {
                        ForEach(NoteListFilter.allCases) { filter in
                            let count = viewModel.sectionFilterCount(filter)
                            let isActive = viewModel.listFilter == filter
                            if filter == .all || isActive || count > 0 {
                                Button {
                                    withAnimation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion)) {
                                        viewModel.listFilter = filter
                                        if viewModel.selectedNoteID == nil || !viewModel.listedNotes.contains(where: { $0.id == viewModel.selectedNoteID }) {
                                            viewModel.selectedNoteID = viewModel.listedNotes.first?.id
                                        }
                                    }
                                } label: {
                                    HStack(spacing: 3.5) {
                                        Text(filter.displayName)
                                            .font(.nook(size: 11, weight: isActive ? .semibold : .medium))
                                        if filter != .all && count > 0 {
                                            Text("\(count)")
                                                .font(.system(size: 9.5, weight: .bold, design: .monospaced))
                                        }
                                    }
                                    .foregroundStyle(
                                        isActive
                                            ? Color.nookOnAccent(for: palette)
                                            : Color(pastel: palette.secondaryInk)
                                    )
                                    .padding(.horizontal, 8)
                                    .padding(.vertical, 3.5)
                                    .background(
                                        Color(pastel: isActive ? palette.accent : palette.idleCard),
                                        in: Capsule()
                                    )
                                    .overlay(
                                        Capsule()
                                            .stroke(
                                                Color(pastel: isActive ? palette.accent : palette.border).opacity(0.65),
                                                lineWidth: 0.9
                                            )
                                    )
                                }
                                .buttonStyle(.nookTactile)
                                .accessibilityLabel("Filter \(filter.displayName)")
                                .accessibilityAddTraits(isActive ? .isSelected : [])
                            }
                        }
                    }
                    .padding(.horizontal, 10)
                    .padding(.bottom, 7)
                }
            }

            Divider()
                .overlay(Color(pastel: palette.border).opacity(0.45))

            if viewModel.listedNotes.isEmpty {
                emptyListState
            } else {
                ScrollView {
                    LazyVStack(spacing: 6) {
                        ForEach(viewModel.listedNotes) { note in
                            let hasReused = viewModel.noteHasReusedSecret(note, reusedSet: reusedSet)
                            let hasTOTP = note.secrets.contains { TOTPGenerator.configuration(for: $0) != nil }
                            VaultNoteCardRow(
                                note: note,
                                isSelected: note.id == viewModel.selectedNoteID,
                                showFolderChip: showFolderChipOnCards,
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
                    .padding(9)
                    .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: viewModel.selectedNoteID)
                }
            }
        }
        .background(Color(pastel: palette.editorBackground).opacity(0.35))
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
                    .font(.nook(size: 14.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                Text("Deleted items remain recoverable here for 30 days.")
                    .font(.nook(size: 12))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .multilineTextAlignment(.center)
            } else if viewModel.listFilter != .all {
                Text("No \(viewModel.listFilter.displayName.lowercased()) items here")
                    .font(.nook(size: 14.5, weight: .semibold))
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
                Text("No items match this search")
                    .font(.nook(size: 14.5, weight: .semibold))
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
                    .font(.nook(size: 15, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                Text("Start with a note or organize with a new folder.")
                    .font(.nook(size: 12))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .multilineTextAlignment(.center)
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
                .frame(maxWidth: 185)
                .padding(.top, 2)
            }
        }
        .padding(16)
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

/// Rich, scannable note card used inside `VaultItemList` with category stripe, 2FA/pin/hygiene badges, and full context menu.
private struct VaultNoteCardRow: View {
    let note: NoteItem
    let isSelected: Bool
    let showFolderChip: Bool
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

    var body: some View {
        Button(action: onSelect) {
            HStack(alignment: .top, spacing: 8) {
                Capsule()
                    .fill(Color(pastel: note.category.pastelStyle.dot))
                    .frame(width: 3.5)
                    .padding(.vertical, 2)

                VStack(alignment: .leading, spacing: 3.5) {
                    HStack(spacing: 4) {
                        Text(displayTitle)
                            .font(.nook(size: 13, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                            .lineLimit(1)

                        Spacer(minLength: 2)

                        if hasTOTP {
                            Text("2FA")
                                .font(.system(size: 8.5, weight: .bold, design: .monospaced))
                                .foregroundStyle(Color(pastel: palette.accent))
                                .padding(.horizontal, 4.5)
                                .padding(.vertical, 1)
                                .background(Color(pastel: palette.accentSoft), in: Capsule())
                        }

                        if note.isPinned {
                            Image(systemName: "pin.fill")
                                .font(.system(size: 9.5))
                                .foregroundStyle(Color(pastel: palette.accent))
                        }
                    }

                    HStack(spacing: 5) {
                        Text(note.category.displayName)
                            .font(.nook(size: 11, weight: .medium))

                        if !note.secrets.isEmpty {
                            let populated = note.secrets.filter { !$0.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }.count
                            Text("·")
                            if populated == note.secrets.count {
                                Text("\(note.secrets.count) \(note.secrets.count == 1 ? "secret" : "secrets")")
                                    .font(.nook(size: 11))
                            } else {
                                Text("\(populated)/\(note.secrets.count) filled")
                                    .font(.nook(size: 11))
                            }
                        } else if note.mode == .credentialPaste {
                            Text("·")
                            Text("Credential Paste")
                                .font(.nook(size: 11))
                        }
                    }
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .lineLimit(1)

                    if (showFolderChip && note.normalizedFolder != nil) || urgentExpiry != nil || hasReusedSecret {
                        HStack(spacing: 4) {
                            if showFolderChip, let folder = note.normalizedFolder {
                                HStack(spacing: 3) {
                                    Image(systemName: "folder")
                                        .font(.system(size: 8.5, weight: .semibold))
                                    Text(folder)
                                        .font(.nook(size: 9.5, weight: .medium))
                                        .lineLimit(1)
                                }
                                .foregroundStyle(Color(pastel: palette.secondaryInk))
                                .padding(.horizontal, 5.5)
                                .padding(.vertical, 1.5)
                                .background(Color(pastel: palette.headerBackground), in: Capsule())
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
                                    .padding(.horizontal, 5.5)
                                    .padding(.vertical, 1.5)
                                    .background(
                                        palette.isDark
                                            ? (isExpired ? Color(red: 0.76, green: 0.18, blue: 0.24).opacity(0.32) : Color(red: 0.72, green: 0.42, blue: 0.08).opacity(0.32))
                                            : (isExpired ? Color(red: 0.99, green: 0.87, blue: 0.89) : Color(red: 0.99, green: 0.93, blue: 0.82)),
                                        in: Capsule()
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
                                    .padding(.horizontal, 5.5)
                                    .padding(.vertical, 1.5)
                                    .background(
                                        palette.isDark
                                            ? Color(red: 0.58, green: 0.30, blue: 0.68).opacity(0.32)
                                            : Color(red: 0.93, green: 0.87, blue: 0.98),
                                        in: Capsule()
                                    )
                            }
                        }
                    }
                }
            }
            .padding(.horizontal, 9)
            .padding(.vertical, 8)
            .frame(maxWidth: .infinity, minHeight: 44, alignment: .leading)
            .background {
                ZStack(alignment: .leading) {
                    RoundedRectangle(cornerRadius: 10, style: .continuous)
                        .fill(
                            Color(pastel: isHovered && !isSelected ? palette.accentSoft : palette.idleCard)
                                .opacity(isHovered && !isSelected ? 0.52 : 1.0)
                        )

                    if isSelected {
                        RoundedRectangle(cornerRadius: 10, style: .continuous)
                            .fill(Color(pastel: palette.selectedCard))
                            .matchedGeometryEffect(id: "selectedVaultItemCard", in: selectionNamespace)
                    }
                }
            }
            .overlay(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .stroke(
                        Color(pastel: isSelected ? palette.accent : palette.border)
                            .opacity(isSelected ? 0.6 : (isHovered ? 0.85 : 0.48)),
                        lineWidth: isSelected ? 1.25 : 1.0
                    )
            )
            .shadow(
                color: Color(pastel: palette.accent).opacity(isSelected ? (palette.isDark ? 0.16 : 0.08) : 0),
                radius: isSelected ? 5 : 0,
                x: 0,
                y: isSelected ? 2 : 0
            )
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
                Button(note.isPinned ? "Unpin Note" : "Pin to Top", action: onTogglePin)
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
