import NookCore
import SwiftUI

/// Left column list of pastel folders and note cards with hygiene, 2FA, and expiry badges.
struct SidebarView: View {
    @Bindable var viewModel: VaultViewModel

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Namespace private var selectionNamespace
    @State private var renamingFolder: String?
    @State private var renameDraft: String = ""
    @State private var isCreatingFolder = false
    @State private var isCreatingFolderEmpty = false

    private var palette: PastelPalette {
        viewModel.palette
    }

    private var unfiledNotes: [NoteItem] {
        viewModel.filteredNotes.filter { $0.normalizedFolder == nil }
    }

    private var folderGroups: [(name: String, notes: [NoteItem])] {
        let grouped = Dictionary(grouping: viewModel.filteredNotes.filter { $0.normalizedFolder != nil }) {
            $0.normalizedFolder ?? ""
        }
        return grouped.keys
            .sorted { lhs, rhs in
                let lhsPinned = grouped[lhs]?.contains(where: \.isPinned) ?? false
                let rhsPinned = grouped[rhs]?.contains(where: \.isPinned) ?? false
                if lhsPinned != rhsPinned { return lhsPinned && !rhsPinned }
                let lhsDate = grouped[lhs]?.map(\.updatedAt).max() ?? .distantPast
                let rhsDate = grouped[rhs]?.map(\.updatedAt).max() ?? .distantPast
                if lhsDate != rhsDate { return lhsDate > rhsDate }
                return lhs.localizedCaseInsensitiveCompare(rhs) == .orderedAscending
            }
            .map { (name: $0, notes: grouped[$0] ?? []) }
    }

    var body: some View {
        let reusedSet = viewModel.reusedSecretIDs

        VStack(spacing: 0) {
            if viewModel.isViewingTrash {
                HStack(spacing: 6) {
                    Image(systemName: "trash.fill")
                        .font(.system(size: 10.5))
                        .foregroundStyle(Color.red)
                    Text("Trash (30d)")
                        .font(.system(size: 11.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                    Spacer()
                    if !viewModel.trashedNotes.isEmpty {
                        Button("Empty") {
                            withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                                viewModel.requestEmptyTrashConfirmation()
                            }
                        }
                        .buttonStyle(.nookTactile)
                        .font(.system(size: 10.5, weight: .semibold))
                        .foregroundStyle(Color.red)
                        .padding(.horizontal, 6)
                        .padding(.vertical, 2)
                        .background(Color.red.opacity(0.12), in: Capsule())
                    }
                    Button("Back") {
                        withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                            viewModel.isViewingTrash = false
                            viewModel.selectedNoteID = viewModel.filteredNotes.first?.id
                        }
                    }
                    .buttonStyle(.nookTactile)
                    .font(.system(size: 10.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.accent))
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 7)
                .background(Color(pastel: palette.headerBackground).opacity(0.85))
                .transition(reduceMotion ? .opacity : .move(edge: .top).combined(with: .opacity))
                Divider().overlay(Color(pastel: palette.border).opacity(0.5))
            } else {
                HStack(spacing: 6) {
                    NookProminentNoteButton(
                        title: "New Note",
                        shortcutHint: nil,
                        palette: palette,
                        fullWidth: true,
                        minHeight: 33
                    ) {
                        viewModel.createNewNoteInCurrentSection()
                    }
                    .disabled(viewModel.isLocked)

                    NookProminentFolderButton(
                        title: "Folder",
                        shortcutHint: nil,
                        palette: palette,
                        fullWidth: false,
                        minHeight: 33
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
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 8)
                Divider().overlay(Color(pastel: palette.border).opacity(0.5))
            }

            ScrollView {
                LazyVStack(spacing: 6) {
                    if viewModel.filteredNotes.isEmpty {
                        emptySearchView
                            .transition(.opacity)
                    } else if viewModel.isViewingTrash {
                        ForEach(viewModel.filteredNotes) { note in
                            noteRow(note, reusedSet: reusedSet)
                        }
                    } else {
                        ForEach(unfiledNotes) { note in
                            noteRow(note, reusedSet: reusedSet)
                        }

                        ForEach(folderGroups, id: \.name) { group in
                            let isExpanded = !viewModel.searchQuery.isEmpty || !viewModel.isFolderCollapsed(group.name)

                            FolderHeaderRow(
                                name: group.name,
                                count: group.notes.count,
                                isExpanded: isExpanded,
                                isRenaming: renamingFolder == group.name,
                                renameDraft: $renameDraft,
                                palette: palette,
                                onToggleExpand: {
                                    withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                                        viewModel.toggleFolderCollapsed(group.name)
                                    }
                                },
                                onCommitRename: {
                                    viewModel.renameFolder(from: group.name, to: renameDraft)
                                    renamingFolder = nil
                                },
                                onStartRename: {
                                    renameDraft = group.name
                                    renamingFolder = group.name
                                },
                                onNewNoteInFolder: { viewModel.createNewNote(inFolder: group.name) },
                                onCopyFolderEnv: { viewModel.copyFolderAsDotEnv(group.name) },
                                onCopyFolderCLICommand: {
                                    let quoted = group.name.contains(" ") ? "\"\(group.name)\"" : group.name
                                    let cmd = "\"\(viewModel.cliExecutablePath)\" env \(quoted) -- "
                                    viewModel.clipboardManager.copySecret(cmd, label: "nook env \(group.name)", clearAfter: .off)
                                },
                                onLaunchFolderTerminal: { viewModel.launchTerminalForFolder(group.name) },
                                onExportFolderMarkdown: { viewModel.presentExportFolderDialog(folder: group.name, format: .markdown) },
                                onExportFolderPlainText: { viewModel.presentExportFolderDialog(folder: group.name, format: .plainText) },
                                onExportFolderDotEnv: { viewModel.presentExportFolderDialog(folder: group.name, format: .dotEnv) },
                                onOpenDotEnvDiff: { viewModel.openSmartImport(mode: .envDiff) },
                                onDeleteFolder: {
                                    withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                                        viewModel.deleteFolder(group.name)
                                    }
                                }
                            )
                            .padding(.top, 4)

                            if isExpanded {
                                ForEach(group.notes) { note in
                                    noteRow(note, reusedSet: reusedSet)
                                        .padding(.leading, 10)
                                        .transition(
                                            reduceMotion
                                                ? .opacity
                                                : .opacity.combined(with: .offset(y: -4))
                                        )
                                }
                            }
                        }
                    }
                }
                .padding(10)
                .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: viewModel.selectedNoteID)
                .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: viewModel.collapsedFolders)
            }

            if !viewModel.trashedNotes.isEmpty || viewModel.isViewingTrash {
                Divider().overlay(Color(pastel: palette.border).opacity(0.45))
                Button {
                    withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                        viewModel.isViewingTrash.toggle()
                        viewModel.selectedNoteID = viewModel.filteredNotes.first?.id
                    }
                } label: {
                    HStack(spacing: 6) {
                        Image(systemName: viewModel.isViewingTrash ? "tray.full.fill" : "trash")
                            .font(.system(size: 10.5))
                        Text(viewModel.isViewingTrash ? "Active Notes (\(viewModel.activeNotes.count))" : "Trash (\(viewModel.trashedNotes.count))")
                            .font(.system(size: 11, weight: .medium))
                        Spacer()
                    }
                    .foregroundStyle(Color(pastel: viewModel.isViewingTrash ? palette.accent : palette.secondaryInk))
                    .padding(.horizontal, 12)
                    .padding(.vertical, 7)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.nookCard)
            }
        }
        .background(Color(pastel: palette.sidebarBackground))
        .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: viewModel.isViewingTrash)
    }

    private func noteRow(_ note: NoteItem, reusedSet: Set<UUID>) -> some View {
        let hasReused = viewModel.noteHasReusedSecret(note, reusedSet: reusedSet)
        let hasTOTP = note.secrets.contains { TOTPGenerator.configuration(for: $0) != nil }
        return NoteSidebarRow(
            note: note,
            isSelected: note.id == viewModel.selectedNoteID,
            hasReusedSecret: hasReused,
            hasTOTP: hasTOTP,
            urgentExpiry: note.urgentExpiryState(),
            palette: palette,
            selectionNamespace: selectionNamespace,
            onSelect: {
                withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                    viewModel.selectNote(note.id)
                }
            },
            onTogglePin: {
                withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                    viewModel.togglePinNote(note.id)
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
    }

    private var emptySearchView: some View {
        VStack(spacing: 10) {
            Image(systemName: "sparkles")
                .font(.system(size: 18))
                .foregroundStyle(Color(pastel: palette.secondaryInk).opacity(0.65))
            Text("No matching notes")
                .font(.nook(size: 12.5, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.secondaryInk))
            VStack(spacing: 6) {
                NookProminentNoteButton(
                    title: "New Note",
                    shortcutHint: nil,
                    palette: palette,
                    fullWidth: true,
                    minHeight: 32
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
            .frame(maxWidth: 168)
        }
        .frame(maxWidth: .infinity)
        .padding(.vertical, 36)
    }
}

private struct FolderHeaderRow: View {
    let name: String
    let count: Int
    let isExpanded: Bool
    let isRenaming: Bool
    @Binding var renameDraft: String
    let palette: PastelPalette
    let onToggleExpand: () -> Void
    let onCommitRename: () -> Void
    let onStartRename: () -> Void
    let onNewNoteInFolder: () -> Void
    let onCopyFolderEnv: () -> Void
    let onCopyFolderCLICommand: () -> Void
    let onLaunchFolderTerminal: () -> Void
    let onExportFolderMarkdown: () -> Void
    let onExportFolderPlainText: () -> Void
    let onExportFolderDotEnv: () -> Void
    let onOpenDotEnvDiff: () -> Void
    let onDeleteFolder: () -> Void

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var isHovered = false

    var body: some View {
        HStack(spacing: 6) {
            Button(action: onToggleExpand) {
                HStack(spacing: 6) {
                    Image(systemName: "chevron.right")
                        .font(.system(size: 9.5, weight: .bold))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                        .rotationEffect(.degrees(isExpanded ? 90 : 0))
                        .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: isExpanded)
                        .frame(width: 10)

                    Image(systemName: isExpanded ? "folder.fill" : "folder")
                        .font(.system(size: 11.5))
                        .foregroundStyle(Color(pastel: palette.accent))
                        .contentTransition(.symbolEffect(.replace))

                    if isRenaming {
                        TextField("Folder", text: $renameDraft, onCommit: onCommitRename)
                            .textFieldStyle(.plain)
                            .font(.system(size: 12, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                    } else {
                        Text(name)
                            .font(.system(size: 12, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                            .lineLimit(1)
                    }

                    Spacer(minLength: 0)

                    Text("\(count)")
                        .font(.system(size: 10.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.accent))
                        .contentTransition(.numericText())
                        .padding(.horizontal, 6)
                        .padding(.vertical, 1.5)
                        .background(Color(pastel: palette.accentSoft), in: Capsule())
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.nookCard)

            Button(action: onNewNoteInFolder) {
                Image(systemName: "plus")
                    .font(.system(size: 10, weight: .bold))
                    .foregroundStyle(Color.nookOnAccent(for: palette))
                    .frame(width: 20, height: 20)
                    .background(Color(pastel: palette.accent), in: Circle())
            }
            .buttonStyle(.nookTactile)
            .accessibilityLabel("New note in \(name)")
            .help("New note in '\(name)'")
        }
        .padding(.horizontal, 8)
        .padding(.vertical, 5)
        .background(
            Color(pastel: palette.headerBackground).opacity(isHovered ? 0.96 : 0.72),
            in: RoundedRectangle(cornerRadius: 8, style: .continuous)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .stroke(Color(pastel: palette.border).opacity(isHovered ? 0.65 : 0), lineWidth: 0.9)
        )
        .animation(NookMotion.resolve(NookMotion.gentle, reduceMotion: reduceMotion), value: isHovered)
        .onHover { isHovered = $0 }
        .contextMenu {
            Button("New Note in '\(name)'", action: onNewNoteInFolder)
            Button("Open Terminal Shell with Folder Env", action: onLaunchFolderTerminal)
            Button("Diff Against Local .env…", action: onOpenDotEnvDiff)
            Divider()
            Button("Copy Folder as .env", action: onCopyFolderEnv)
            Button("Copy Zero-Disk CLI Command (nook env)", action: onCopyFolderCLICommand)
            Menu("Export Folder Bundle") {
                Button("Export as Markdown (.md)…", action: onExportFolderMarkdown)
                Button("Export as Plain Text (.txt)…", action: onExportFolderPlainText)
                Button("Export as .env File…", action: onExportFolderDotEnv)
            }
            Button("Rename Folder…", action: onStartRename)
            Divider()
            Button("Move Folder to Trash", role: .destructive, action: onDeleteFolder)
        }
    }
}

private struct NoteSidebarRow: View {
    let note: NoteItem
    let isSelected: Bool
    let hasReusedSecret: Bool
    let hasTOTP: Bool
    let urgentExpiry: SecretExpiryState?
    let palette: PastelPalette
    let selectionNamespace: Namespace.ID
    let onSelect: () -> Void
    let onTogglePin: () -> Void
    let onCopyEnv: () -> Void
    let onExportMarkdown: () -> Void
    let onExportPlainText: () -> Void
    let onRestoreFromTrash: () -> Void
    let onDelete: () -> Void

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var isHovered = false

    var body: some View {
        Button(action: onSelect) {
            HStack(alignment: .top, spacing: 9) {
                Circle()
                    .fill(Color(pastel: note.category.pastelStyle.dot))
                    .frame(width: 8, height: 8)
                    .padding(.top, 5)

                VStack(alignment: .leading, spacing: 3.5) {
                    HStack(spacing: 4) {
                        Text(note.title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? "Untitled Note" : note.title)
                            .font(.system(size: 12.5, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                            .lineLimit(1)

                        Spacer(minLength: 0)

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
                            .font(.system(size: 11, weight: .medium))
                        if !note.secrets.isEmpty {
                            let populated = note.secrets.filter { !$0.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }.count
                            Text("·")
                            if populated == note.secrets.count {
                                Text("\(note.secrets.count) \(note.secrets.count == 1 ? "secret" : "secrets")")
                                    .font(.system(size: 11))
                            } else {
                                Text("\(populated)/\(note.secrets.count) filled")
                                    .font(.system(size: 11))
                            }
                        } else if note.mode == .credentialPaste {
                            Text("·")
                            Text("Credential Paste")
                                .font(.system(size: 11))
                        }
                    }
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .lineLimit(1)

                    if urgentExpiry != nil || hasReusedSecret {
                        HStack(spacing: 4) {
                            if let expiry = urgentExpiry {
                                let isExpired: Bool = {
                                    if case .expired = expiry { return true }
                                    return false
                                }()
                                Text(expiry.badgeLabel)
                                    .font(.system(size: 9.5, weight: .semibold))
                                    .foregroundStyle(
                                        palette.isDark
                                            ? (isExpired ? Color(red: 1.0, green: 0.62, blue: 0.66) : Color(red: 1.0, green: 0.82, blue: 0.50))
                                            : (isExpired ? Color(red: 0.76, green: 0.18, blue: 0.24) : Color(red: 0.72, green: 0.42, blue: 0.08))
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
                                    .font(.system(size: 9.5, weight: .semibold))
                                    .foregroundStyle(
                                        palette.isDark
                                            ? Color(red: 0.85, green: 0.71, blue: 0.98)
                                            : Color(red: 0.58, green: 0.30, blue: 0.68)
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
            .padding(.horizontal, 10)
            .padding(.vertical, 8)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background {
                ZStack(alignment: .leading) {
                    RoundedRectangle(cornerRadius: 11, style: .continuous)
                        .fill(Color(pastel: isHovered && !isSelected ? palette.accentSoft : palette.idleCard).opacity(isHovered && !isSelected ? 0.55 : 1.0))

                    if isSelected {
                        RoundedRectangle(cornerRadius: 11, style: .continuous)
                            .fill(Color(pastel: palette.selectedCard))
                            .matchedGeometryEffect(id: "selectedNoteCard", in: selectionNamespace)

                        Capsule()
                            .fill(Color(pastel: palette.accent))
                            .frame(width: 3, height: 22)
                            .padding(.leading, 3)
                            .matchedGeometryEffect(id: "selectedNoteAccent", in: selectionNamespace)
                    }
                }
            }
            .overlay(
                RoundedRectangle(cornerRadius: 11, style: .continuous)
                    .stroke(
                        Color(pastel: isSelected ? palette.accent : palette.border)
                            .opacity(isSelected ? 0.55 : (isHovered ? 0.85 : 0.45)),
                        lineWidth: isSelected ? 1.2 : 1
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
        .contextMenu {
            if note.isTrashed {
                Button("Restore Note from Trash", action: onRestoreFromTrash)
                Divider()
                Button("Delete Permanently", role: .destructive, action: onDelete)
            } else {
                Button(note.isPinned ? "Unpin Note" : "Pin to Top", action: onTogglePin)
                if !note.secrets.isEmpty {
                    Button("Copy Secrets as .env", action: onCopyEnv)
                }
                Divider()
                Button("Export as Markdown (.md)…", action: onExportMarkdown)
                Button("Export as Plain Text (.txt)…", action: onExportPlainText)
                Divider()
                Button("Move to Trash", role: .destructive, action: onDelete)
            }
        }
    }
}
