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

/// Left rail: prominent creation controls, All items, Favorites, folders and Trash. Vault files and profile IDs are unchanged.
struct VaultNavigationRail: View {
    @Bindable var viewModel: VaultViewModel

    @State private var isCreatingFolderPrimary = false
    @State private var isCreatingFolderHeader = false
    @State private var isCreatingFolderEmpty = false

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
            railButton("Favorites", systemImage: "pin", count: viewModel.activeNotes.filter(\.isPinned).count, navigation: .favorites)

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
                            let folderCount = viewModel.activeNotes.filter {
                                $0.normalizedFolder?.caseInsensitiveCompare(folder) == .orderedSame
                            }.count
                            railButton(folder, systemImage: "folder", count: folderCount, navigation: .folder(folder))
                                .contextMenu {
                                    Button("New Note in '\(folder)'") {
                                        viewModel.navigation = .folder(folder)
                                        viewModel.isViewingTrash = false
                                        viewModel.createNewNote(inFolder: folder)
                                    }
                                    Divider()
                                    Button("Move Folder to Trash", role: .destructive) {
                                        viewModel.deleteFolder(folder)
                                        if viewModel.navigation == .folder(folder) {
                                            viewModel.navigation = .all
                                        }
                                    }
                                }
                        }
                    }
                }
            }

            Spacer(minLength: 0)
            railButton("Trash", systemImage: "trash", count: viewModel.trashedNotes.count, navigation: .trash)
        }
        .padding(9)
        .frame(maxHeight: .infinity)
        .background(Color(pastel: palette.sidebarBackground))
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Vault navigation")
    }

    private func railButton(
        _ title: String,
        systemImage: String,
        count: Int? = nil,
        navigation: VaultNavigation
    ) -> some View {
        let selected = viewModel.navigation == navigation
        return Button {
            viewModel.navigation = navigation
            viewModel.isViewingTrash = navigation == .trash
            viewModel.narrowShowsDetail = false
            if viewModel.selectedNote.map({ navigation.includes($0) }) != true {
                viewModel.selectedNoteID = viewModel.listedNotes.first?.id
            }
        } label: {
            HStack(spacing: 6) {
                Label(title, systemImage: systemImage)
                    .font(.nook(size: 13, weight: selected ? .semibold : .regular))
                    .foregroundStyle(Color(pastel: selected ? palette.accent : palette.primaryInk))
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
                selected ? Color(pastel: palette.selectedCard) : Color.clear,
                in: RoundedRectangle(cornerRadius: 8, style: .continuous)
            )
        }
        .buttonStyle(.nookCard)
        .accessibilityLabel(title)
        .accessibilityHint(selected ? "Selected" : "Show these items")
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

/// Middle column: search results for the selected navigation section.
struct VaultItemList: View {
    @Bindable var viewModel: VaultViewModel

    @State private var isCreatingFolderEmpty = false

    private var palette: PastelPalette { viewModel.palette }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 6) {
                Text(heading)
                    .font(.nook(size: 13, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .lineLimit(1)
                Text("\(viewModel.listedNotes.count)")
                    .font(.nook(size: 11, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .padding(.horizontal, 6)
                    .padding(.vertical, 2)
                    .background(Color(pastel: palette.idleCard), in: Capsule())
                    .accessibilityLabel("\(viewModel.listedNotes.count) items")
                Spacer(minLength: 4)
                if viewModel.navigation != .trash {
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
            .padding(.horizontal, 12)
            .padding(.vertical, 7)

            Divider()
                .overlay(Color(pastel: palette.border).opacity(0.45))

            if viewModel.listedNotes.isEmpty {
                VStack(spacing: 10) {
                    Text(viewModel.searchQuery.isEmpty ? "No items yet" : "No items match this search")
                        .font(.nook(size: 15, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                    Text(viewModel.searchQuery.isEmpty ? "Start with a note or organize with a new folder." : "Try a different title, folder or label.")
                        .font(.nook(size: 12))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                        .multilineTextAlignment(.center)
                    if !viewModel.searchQuery.isEmpty {
                        Button("Clear search") { viewModel.updateSearchQuery("") }
                            .nookControl("Clear search", hint: "Shows every item in this section")
                    } else if viewModel.navigation != .trash {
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
            } else {
                List(viewModel.listedNotes, selection: selection) { note in
                    Text(note.title.isEmpty ? "Untitled" : note.title)
                        .font(.nook(size: 13, weight: viewModel.selectedNoteID == note.id ? .semibold : .regular))
                        .lineLimit(1)
                        .frame(minHeight: 32, alignment: .leading)
                        .accessibilityLabel(note.title.isEmpty ? "Untitled" : note.title)
                        .accessibilityHint("Opens this item. Secret values stay hidden.")
                }
                .listStyle(.sidebar)
                .scrollContentBackground(.hidden)
            }
        }
        .background(Color(pastel: palette.editorBackground).opacity(0.35))
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Matching items")
    }

    private var heading: String {
        switch viewModel.navigation {
        case .all: return "All items"
        case .favorites: return "Favorites"
        case .folder(let name): return name
        case .trash: return "Trash"
        }
    }

    private var selection: Binding<UUID?> {
        Binding(
            get: { viewModel.selectedNoteID },
            set: { id in
                if let id { viewModel.selectNote(id) }
                viewModel.narrowShowsDetail = id != nil
            }
        )
    }
}
