import AppKit
import NookCore
import SwiftUI
import UniformTypeIdentifiers

/// Right-hand pastel note canvas supporting `Basic` plain text, `Credential Paste` smart sorting, inline 2FA TOTP, and secret lifecycle controls.
struct NoteEditorView: View {
    @Bindable var viewModel: VaultViewModel
    let note: NoteItem
    var titleFocus: FocusState<Bool>.Binding

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Namespace private var modePillNamespace
    @State private var confirmDelete = false
    @State private var isEditingFolderPopover = false
    @State private var folderDraft = ""
    @State private var isPreviewMode = false
    @State private var isShowingRevisionsPopover = false
    @State private var isShowingAutoTypePopover = false
    @State private var autoTypeDraft = ""
    @State private var isDropTargeted = false

    private var palette: PastelPalette {
        viewModel.palette
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            // Calm, spacious header: category icon + title & quiet inline metadata + 3 clean right actions
            HStack(alignment: .center, spacing: 12) {
                ZStack {
                    RoundedRectangle(cornerRadius: 11, style: .continuous)
                        .fill(
                            palette.isDark
                                ? Color(pastel: note.category.pastelStyle.dot).opacity(0.22)
                                : Color(pastel: note.category.pastelStyle.badgeBackground)
                        )
                    Image(systemName: note.category.systemImage)
                        .font(.system(size: 17, weight: .semibold))
                        .foregroundStyle(Color(pastel: note.category.pastelStyle.dot))
                }
                .frame(width: 40, height: 40)

                VStack(alignment: .leading, spacing: 3) {
                    TextField(
                        note.mode == .credentialPaste ? "Folder Name (e.g. wealthclaw)" : "Untitled Note",
                        text: Binding(
                            get: { note.title },
                            set: { newTitle in
                                viewModel.updateNote(id: note.id) { $0.title = newTitle }
                            }
                        )
                    )
                    .textFieldStyle(.plain)
                    .focused(titleFocus)
                    .font(.nook(size: 18, weight: .bold, design: .rounded))
                    .foregroundStyle(Color(pastel: palette.primaryInk))

                    // Quiet inline metadata row: Folder / Category (/ Credential Paste badge if active)
                    HStack(spacing: 6) {
                        Button {
                            folderDraft = note.normalizedFolder ?? ""
                            isEditingFolderPopover.toggle()
                        } label: {
                            HStack(spacing: 3.5) {
                                Image(systemName: note.normalizedFolder == nil ? "folder" : "folder.fill")
                                    .font(.system(size: 10))
                                Text(note.normalizedFolder ?? "No Folder")
                                    .font(.nook(size: 12, weight: .medium))
                            }
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                        }
                        .buttonStyle(.plain)
                        .help("Change folder")
                        .popover(isPresented: $isEditingFolderPopover, arrowEdge: .bottom) {
                            folderPickerPopover
                        }

                        Text("/")
                            .font(.nook(size: 11.5))
                            .foregroundStyle(Color(pastel: palette.secondaryInk).opacity(0.6))

                        Menu {
                            ForEach(NoteCategory.allCases) { category in
                                Button {
                                    viewModel.updateNote(id: note.id) { $0.category = category }
                                } label: {
                                    Label(category.displayName, systemImage: category.systemImage)
                                }
                            }
                        } label: {
                            HStack(spacing: 3) {
                                Text(note.category.displayName)
                                    .font(.nook(size: 12, weight: .medium))
                                Image(systemName: "chevron.down")
                                    .font(.system(size: 8, weight: .semibold))
                            }
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                        }
                        .menuStyle(.borderlessButton)
                        .fixedSize()
                        .help("Change item category")

                        if note.mode == .credentialPaste {
                            Text("·")
                                .foregroundStyle(Color(pastel: palette.secondaryInk).opacity(0.6))
                            Label("Credential Paste", systemImage: "sparkles")
                                .font(.nook(size: 11, weight: .semibold))
                                .foregroundStyle(Color(pastel: palette.accent))
                        }
                    }
                }

                Spacer(minLength: 8)

                // Right: only 3 calm controls (Preview/Edit · Favorite · More •••)
                HStack(spacing: 6) {
                    Button {
                        withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                            isPreviewMode.toggle()
                        }
                    } label: {
                        HStack(spacing: 4) {
                            Image(systemName: isPreviewMode ? "pencil" : "eye")
                                .font(.system(size: 11, weight: .medium))
                            Text(isPreviewMode ? "Edit" : "Preview")
                                .font(.nook(size: 12, weight: .medium))
                        }
                        .foregroundStyle(Color(pastel: isPreviewMode ? palette.accent : palette.primaryInk))
                        .padding(.horizontal, 11)
                        .frame(minHeight: 32)
                        .background(
                            Color(pastel: isPreviewMode ? palette.accentSoft : palette.idleCard),
                            in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                        )
                        .overlay(
                            RoundedRectangle(cornerRadius: 8, style: .continuous)
                                .stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 0.9)
                        )
                    }
                    .buttonStyle(.nookTactile)
                    .nookControl(isPreviewMode ? "Edit note" : "Preview Markdown", hint: "Toggles between editing and Markdown preview")

                    Button {
                        withAnimation(NookMotion.resolve(NookMotion.bouncy, reduceMotion: reduceMotion)) {
                            viewModel.togglePinNote(note.id)
                        }
                    } label: {
                        Image(systemName: note.isPinned ? "star.fill" : "star")
                            .font(.system(size: 12.5))
                            .foregroundStyle(Color(pastel: note.isPinned ? palette.accent : palette.secondaryInk))
                            .frame(width: 32, height: 32)
                            .background(
                                Color(pastel: note.isPinned ? palette.accentSoft : palette.idleCard),
                                in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                            )
                            .overlay(
                                RoundedRectangle(cornerRadius: 8, style: .continuous)
                                    .stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 0.9)
                            )
                    }
                    .buttonStyle(.nookTactile)
                    .nookControl(note.isPinned ? "Remove from Favorites" : "Add to Favorites", hint: "Pins or unpins this item")

                    noteMoreActionsMenu
                }
            }
            .padding(.horizontal, 20)
            .padding(.top, 16)
            .padding(.bottom, 12)
            .onChange(of: note.id) {
                confirmDelete = false
                isEditingFolderPopover = false
                isPreviewMode = false
                isShowingRevisionsPopover = false
                isShowingAutoTypePopover = false
            }

            if note.isTrashed {
                HStack(spacing: 8) {
                    Image(systemName: "trash.fill")
                        .font(.system(size: 11.5))
                        .foregroundStyle(Color.red)
                    Text("This note is in Trash (auto-purged after 30 days).")
                        .font(.nook(size: 12, weight: .medium))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                    Spacer()
                    Button("Restore Note") {
                        viewModel.restoreNoteFromTrash(note.id)
                    }
                    .buttonStyle(.nookTactile)
                    .font(.nook(size: 11.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.accent))
                    .padding(.horizontal, 10)
                    .padding(.vertical, 5)
                    .background(Color(pastel: palette.accentSoft), in: Capsule())

                    Button("Delete Forever") {
                        viewModel.requestPermanentNoteDeletion(note.id)
                    }
                    .buttonStyle(.nookTactile)
                    .font(.nook(size: 11.5, weight: .semibold))
                    .foregroundStyle(Color.red)
                    .padding(.horizontal, 10)
                    .padding(.vertical, 5)
                    .background(Color.red.opacity(0.12), in: Capsule())
                }
                .padding(.horizontal, 20)
                .padding(.vertical, 8)
                .background(Color.red.opacity(0.08))
            }

            Divider()
                .overlay(Color(pastel: palette.border).opacity(0.45))

            // Scrollable Breathable Detail Canvas
            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    if note.mode == .credentialPaste {
                        credentialPasteBanner
                            .transition(reduceMotion ? .opacity : .opacity.combined(with: .move(edge: .top)))
                        notesBodyCard
                        if !note.attachments.isEmpty {
                            attachmentsSection
                        }
                        if !note.secrets.isEmpty {
                            secretsSection
                        }
                    } else if !note.secrets.isEmpty {
                        // Credentials-first hierarchy (matches 01-workspace.png)
                        secretsSection
                            .transition(reduceMotion ? .opacity : .opacity.combined(with: .move(edge: .top)))
                        if !note.attachments.isEmpty {
                            attachmentsSection
                        }
                        notesBodyCard
                    } else {
                        // Plain note hierarchy with quiet inline field creation below
                        notesBodyCard
                        HStack(spacing: 8) {
                            Button {
                                viewModel.addSecretRow(to: note.id)
                            } label: {
                                Label("Add Secret Field", systemImage: "plus")
                                    .font(.nook(size: 12, weight: .semibold))
                                    .foregroundStyle(Color(pastel: palette.accent))
                                    .padding(.horizontal, 11)
                                    .padding(.vertical, 6)
                                    .background(Color(pastel: palette.accentSoft), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                            }
                            .buttonStyle(.nookTactile)
                            .nookControl("Add Secret Field", hint: "Adds a masked key-value secret row")

                            Button {
                                viewModel.addTOTPSecretRow(to: note.id)
                            } label: {
                                Label("Add 2FA Code", systemImage: "clock.badge.checkmark")
                                    .font(.nook(size: 12, weight: .medium))
                                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                                    .padding(.horizontal, 11)
                                    .padding(.vertical, 6)
                                    .background(Color(pastel: palette.idleCard), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                                    .overlay(
                                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                                            .stroke(Color(pastel: palette.border).opacity(0.65), lineWidth: 0.9)
                                    )
                            }
                            .buttonStyle(.nookTactile)
                            .nookControl("Add 2FA Code", hint: "Adds a live 6-digit TOTP authenticator field")
                        }
                        if !note.attachments.isEmpty {
                            attachmentsSection
                        }
                    }

                    // Quiet timestamps footer (matches 01-workspace.png)
                    HStack(spacing: 28) {
                        VStack(alignment: .leading, spacing: 2) {
                            Text("Created")
                                .font(.nook(size: 11))
                                .foregroundStyle(Color(pastel: palette.secondaryInk))
                            Text(note.createdAt.formatted(date: .abbreviated, time: .shortened))
                                .font(.nook(size: 11.5, weight: .medium))
                                .foregroundStyle(Color(pastel: palette.primaryInk).opacity(0.85))
                        }
                        VStack(alignment: .leading, spacing: 2) {
                            Text("Last modified")
                                .font(.nook(size: 11))
                                .foregroundStyle(Color(pastel: palette.secondaryInk))
                            Text(note.updatedAt.formatted(date: .abbreviated, time: .shortened))
                                .font(.nook(size: 11.5, weight: .medium))
                                .foregroundStyle(Color(pastel: palette.primaryInk).opacity(0.85))
                        }
                        Spacer()
                    }
                    .padding(.top, 6)
                }
                .padding(.horizontal, 20)
                .padding(.vertical, 16)
                .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: note.mode)
                .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: isPreviewMode)
                .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: note.secrets.map(\.id))
                .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: note.attachments.map(\.id))
            }
        }
        .background(Color(pastel: palette.editorBackground))
        .overlay(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .fill(Color(pastel: palette.accentSoft).opacity(isDropTargeted ? 0.22 : 0))
                .overlay(
                    RoundedRectangle(cornerRadius: 10, style: .continuous)
                        .stroke(Color(pastel: palette.accent).opacity(isDropTargeted ? 0.95 : 0), style: StrokeStyle(lineWidth: 2, dash: [6, 4]))
                )
                .padding(4)
                .allowsHitTesting(false)
                .animation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion), value: isDropTargeted)
        )
        .onDrop(of: [.fileURL], isTargeted: $isDropTargeted) { providers in
            let targetNoteID = note.id
            for provider in providers where provider.hasItemConformingToTypeIdentifier(UTType.fileURL.identifier) {
                provider.loadItem(forTypeIdentifier: UTType.fileURL.identifier, options: nil) { item, _ in
                    let resolvedURL: URL?
                    if let data = item as? Data {
                        resolvedURL = URL(dataRepresentation: data, relativeTo: nil)
                    } else if let url = item as? URL {
                        resolvedURL = url
                    } else {
                        resolvedURL = nil
                    }
                    if let resolvedURL {
                        Task { @MainActor in
                            viewModel.attachFiles(urls: [resolvedURL], to: targetNoteID)
                        }
                    }
                }
            }
            return true
        }
    }

    // MARK: - Subviews

    private var notesBodyCard: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 6) {
                Image(systemName: "doc.text")
                    .font(.system(size: 11.5, weight: .medium))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                Text("Notes")
                    .font(.nook(size: 11.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                Spacer()
            }

            if isPreviewMode {
                markdownPreviewCanvas
                    .transition(reduceMotion ? .opacity : .opacity.combined(with: .scale(scale: 0.99)))
            } else {
                ZStack(alignment: .topLeading) {
                    if note.body.isEmpty {
                        Text(note.mode == .credentialPaste ? bodyPlaceholder : "Add a note…")
                            .font(.nook(size: 13))
                            .foregroundStyle(Color(pastel: palette.secondaryInk).opacity(0.65))
                            .padding(.top, 3)
                            .padding(.leading, 4)
                            .allowsHitTesting(false)
                    }

                    TextEditor(
                        text: Binding(
                            get: { note.body },
                            set: { newBody in
                                viewModel.handleNoteBodyEdited(noteID: note.id, newBody: newBody)
                            }
                        )
                    )
                    .font(
                        note.mode == .credentialPaste
                            ? .system(size: 12, design: .monospaced)
                            : .nook(size: 13)
                    )
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .scrollContentBackground(.hidden)
                    .frame(
                        minHeight: (note.secrets.isEmpty || note.mode == .credentialPaste) ? 180 : 72,
                        maxHeight: (note.secrets.isEmpty || note.mode == .credentialPaste) ? 300 : 160
                    )
                    .padding(.horizontal, -3)
                }
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 11)
        .background(
            Color(pastel: palette.secretRowBackground),
            in: RoundedRectangle(cornerRadius: 11, style: .continuous)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 11, style: .continuous)
                .stroke(Color(pastel: palette.border).opacity(0.65), lineWidth: 0.9)
        )
    }

    private var noteMoreActionsMenu: some View {
        Menu {
            Button {
                let next: NoteMode = note.mode == .basic ? .credentialPaste : .basic
                withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                    viewModel.setNoteMode(next, for: note.id)
                }
            } label: {
                Label(
                    note.mode == .basic ? "Enable Credential Paste Mode" : "Switch to Basic Note Mode",
                    systemImage: note.mode == .basic ? "sparkles" : "doc.plaintext"
                )
            }

            Divider()

            if AutoTypeSequenceParser.buildLoginSteps(for: note) != nil || note.autoTypeSequence != nil {
                Button {
                    viewModel.autoTypeNote(note)
                } label: {
                    Label("Auto-Type into Previous App", systemImage: "keyboard")
                }

                Button {
                    autoTypeDraft = note.autoTypeSequence ?? AutoTypeSequenceParser.defaultLoginTemplate
                    isShowingAutoTypePopover = true
                } label: {
                    Label("Customize Auto-Type Sequence…", systemImage: "slider.horizontal.3")
                }
            }

            if MacAutoTypeService.inferSshCommand(for: note) != nil || note.normalizedFolder != nil {
                Button {
                    viewModel.launchSshForNote(note)
                } label: {
                    Label(
                        MacAutoTypeService.inferSshCommand(for: note) != nil ? "Open SSH Session in Terminal" : "Open Terminal with Folder Env",
                        systemImage: "terminal"
                    )
                }
            }

            if !note.revisions.isEmpty {
                Button {
                    isShowingRevisionsPopover = true
                } label: {
                    Label("Revision History (\(note.revisions.count))…", systemImage: "clock.arrow.circlepath")
                }
            }

            Button {
                viewModel.presentAttachFileDialog(for: note.id)
            } label: {
                Label("Attach Encrypted File…", systemImage: "paperclip")
            }

            Menu("Import 2FA from QR") {
                Button {
                    scanQRFromClipboard()
                } label: {
                    Label("Scan QR from Clipboard", systemImage: "doc.on.clipboard")
                }
                Button {
                    scanQRFromImageFile()
                } label: {
                    Label("Scan QR from Image File…", systemImage: "photo")
                }
            }

            if !note.secrets.isEmpty && !note.asDotEnvLines(includeEmpty: false).isEmpty {
                Button {
                    viewModel.copyNoteAsDotEnv(note)
                } label: {
                    Label("Copy Secrets as .env", systemImage: "doc.on.doc")
                }
            }

            Menu("Export Note") {
                Button {
                    viewModel.presentExportNoteDialog(for: note, format: .markdown, redactSecrets: false)
                } label: {
                    Label("Export as Markdown (.md)…", systemImage: "doc.richtext")
                }
                Button {
                    viewModel.presentExportNoteDialog(for: note, format: .plainText, redactSecrets: false)
                } label: {
                    Label("Export as Plain Text (.txt)…", systemImage: "doc.plaintext")
                }
                if !note.secrets.isEmpty {
                    Divider()
                    Button {
                        viewModel.presentExportNoteDialog(for: note, format: .markdown, redactSecrets: true)
                    } label: {
                        Label("Export Redacted Markdown (.md)…", systemImage: "eye.slash")
                    }
                    Button {
                        viewModel.presentExportNoteDialog(for: note, format: .plainText, redactSecrets: true)
                    } label: {
                        Label("Export Redacted Plain Text (.txt)…", systemImage: "eye.slash")
                    }
                }
                Divider()
                Button {
                    viewModel.copyNoteExport(note, format: .markdown, redactSecrets: false)
                } label: {
                    Label("Copy as Markdown", systemImage: "doc.on.clipboard")
                }
                Button {
                    viewModel.copyNoteExport(note, format: .plainText, redactSecrets: false)
                } label: {
                    Label("Copy as Plain Text", systemImage: "text.alignleft")
                }
            }

            if !note.isTrashed {
                Divider()
                Button(role: .destructive) {
                    withAnimation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion)) {
                        viewModel.deleteNote(note.id)
                    }
                } label: {
                    Label("Move to Trash", systemImage: "trash")
                }
            }
        } label: {
            Image(systemName: "ellipsis")
                .font(.system(size: 13, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.secondaryInk))
                .frame(width: 32, height: 32)
                .background(Color(pastel: palette.idleCard), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 0.9)
                )
        }
        .menuStyle(.borderlessButton)
        .fixedSize()
        .accessibilityLabel("More actions for this item")
        .help("Auto-Type, Terminal, Revisions, Attachments, Export & Trash")
        .popover(isPresented: $isShowingRevisionsPopover, arrowEdge: .bottom) {
            revisionsPopover
        }
        .popover(isPresented: $isShowingAutoTypePopover, arrowEdge: .bottom) {
            autoTypeSequencePopover
        }
    }

    private var modeSelector: some View {
        HStack(spacing: 2) {
            ForEach(NoteMode.allCases) { mode in
                let isSelected = note.mode == mode
                Button {
                    withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                        viewModel.setNoteMode(mode, for: note.id)
                    }
                } label: {
                    HStack(spacing: 4) {
                        if mode == .credentialPaste {
                            Image(systemName: "sparkles")
                                .font(.system(size: 9.5, weight: .semibold))
                        }
                        Text(mode.displayName)
                            .font(.system(size: 11, weight: isSelected ? .semibold : .medium))
                    }
                    .foregroundStyle(Color(pastel: isSelected ? palette.accent : palette.secondaryInk))
                    .padding(.horizontal, 8)
                    .padding(.vertical, 3.5)
                    .background {
                        if isSelected {
                            Capsule()
                                .fill(Color(pastel: palette.accentSoft))
                                .matchedGeometryEffect(id: "noteModePill", in: modePillNamespace)
                        }
                    }
                }
                .buttonStyle(.nookTactile)
                .help(
                    mode == .basic
                        ? "Basic: plain text note with no automatic formatting"
                        : "Credential Paste: auto-sorts pasted credentials into '\(viewModel.effectiveFolderName(for: note))' folder"
                )
            }
        }
        .padding(2)
        .background(Color(pastel: palette.idleCard), in: Capsule())
        .overlay(
            Capsule().stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 0.9)
        )
    }

    private var credentialPasteBanner: some View {
        HStack(spacing: 8) {
            Image(systemName: "sparkles")
                .font(.system(size: 12, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.accent))

            VStack(alignment: .leading, spacing: 1) {
                Text("Credential Paste Active → '\(viewModel.effectiveFolderName(for: note))' folder")
                    .font(.system(size: 11.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                Text("Paste a .env, key-value, or login dump below to auto-sort into pastel cards.")
                    .font(.system(size: 11))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
            }

            Spacer(minLength: 4)

            Toggle("Include empty", isOn: $viewModel.smartSortIncludeEmptyGroups)
                .toggleStyle(.checkbox)
                .font(.system(size: 11))
                .foregroundStyle(Color(pastel: palette.secondaryInk))

            if !note.body.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                Button("Sort Now") {
                    viewModel.sortNoteNow(note.id)
                }
                .buttonStyle(.plain)
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.accent))
                .padding(.horizontal, 9)
                .padding(.vertical, 4)
                .background(Color(pastel: palette.secretRowBackground), in: Capsule())
                .overlay(Capsule().stroke(Color(pastel: palette.accent).opacity(0.4), lineWidth: 1))
            }
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 8)
        .background(
            Color(pastel: palette.accentSoft).opacity(0.75),
            in: RoundedRectangle(cornerRadius: 10, style: .continuous)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .stroke(Color(pastel: palette.border), lineWidth: 1)
        )
    }

    private var bodyPlaceholder: String {
        if note.mode == .credentialPaste {
            return "Paste .env, API keys, or login credentials here — auto-sorts into '\(viewModel.effectiveFolderName(for: note))' folder…"
        }
        return "Plain text note — no automatic formatting…"
    }

    private var secretsSection: some View {
        let reusedSet = viewModel.reusedSecretIDs
        let hasActiveSearch = !viewModel.searchQuery.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        let quickTargetID = hasActiveSearch ? viewModel.quickPasteTargetSecret?.id : nil

        return VStack(alignment: .leading, spacing: 9) {
            VStack(spacing: 8) {
                ForEach(note.secrets) { entry in
                    SecretRowView(
                        entry: entry,
                        palette: palette,
                        isRevealed: viewModel.isSecretRevealed(entry),
                        isQuickPasteTarget: quickTargetID == entry.id,
                        isReused: reusedSet.contains(entry.id),
                        labelBinding: Binding(
                            get: { entry.label },
                            set: { newLabel in
                                viewModel.updateSecret(entry.id, in: note.id) { $0.label = newLabel }
                            }
                        ),
                        valueBinding: Binding(
                            get: { entry.value },
                            set: { newValue in
                                viewModel.updateSecret(entry.id, in: note.id) { $0.value = newValue }
                            }
                        ),
                        onToggleVisibility: {
                            viewModel.toggleSecretVisibility(entry, in: note.id)
                        },
                        onCopy: {
                            viewModel.copySecret(entry)
                        },
                        onCopyRawSeed: {
                            viewModel.copySecret(entry, forceRawSeed: true)
                        },
                        onGenerate: {
                            viewModel.generateSecret(for: entry.id, in: note.id)
                        },
                        onSetExpiry: { date in
                            viewModel.setSecretExpiry(date, for: entry.id, in: note.id)
                        },
                        onRestoreHistory: { historyItem in
                            viewModel.restorePreviousSecretValue(historyItem, for: entry.id, in: note.id)
                        },
                        onClearHistory: {
                            viewModel.clearSecretHistory(for: entry.id, in: note.id)
                        },
                        onCopyRawValue: { val, label in
                            viewModel.copyRawValue(val, label: label)
                        },
                        onAutoType: {
                            viewModel.autoTypeSecret(entry)
                        },
                        onDelete: {
                            viewModel.removeSecretRow(entry.id, from: note.id)
                        }
                    )
                }
            }

            HStack(spacing: 8) {
                Button {
                    viewModel.addSecretRow(to: note.id)
                } label: {
                    Label("Add Secret", systemImage: "plus")
                        .font(.nook(size: 11.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.accent))
                        .padding(.horizontal, 10)
                        .padding(.vertical, 5)
                        .background(Color(pastel: palette.accentSoft), in: RoundedRectangle(cornerRadius: 7, style: .continuous))
                }
                .buttonStyle(.nookTactile)
                .nookControl("Add Secret", hint: "Adds a new secret field")

                Button {
                    viewModel.addTOTPSecretRow(to: note.id)
                } label: {
                    Label("Add 2FA", systemImage: "clock.badge.checkmark")
                        .font(.nook(size: 11.5, weight: .medium))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                        .padding(.horizontal, 10)
                        .padding(.vertical, 5)
                        .background(Color(pastel: palette.idleCard), in: RoundedRectangle(cornerRadius: 7, style: .continuous))
                        .overlay(
                            RoundedRectangle(cornerRadius: 7, style: .continuous)
                                .stroke(Color(pastel: palette.border).opacity(0.65), lineWidth: 0.9)
                        )
                }
                .buttonStyle(.nookTactile)
                .nookControl("Add 2FA", hint: "Adds a live 6-digit TOTP field")
            }
        }
    }

    @ViewBuilder
    private var deleteControls: some View {
        if confirmDelete {
            HStack(spacing: 6) {
                Button("Delete") {
                    withAnimation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion)) {
                        confirmDelete = false
                        viewModel.deleteNote(note.id)
                    }
                }
                .buttonStyle(.nookTactile)
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(Color.red)
                .padding(.horizontal, 8)
                .padding(.vertical, 4)
                .background(Color.red.opacity(0.12), in: Capsule())

                Button("Cancel") {
                    withAnimation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion)) {
                        confirmDelete = false
                    }
                }
                .buttonStyle(.nookTactile)
                .font(.system(size: 11))
                .foregroundStyle(Color(pastel: palette.secondaryInk))
            }
            .transition(reduceMotion ? .opacity : .scale(scale: 0.88).combined(with: .opacity))
        } else {
            Button {
                withAnimation(NookMotion.resolve(NookMotion.snappy, reduceMotion: reduceMotion)) {
                    confirmDelete = true
                }
            } label: {
                Image(systemName: "trash")
                    .font(.system(size: 11.5))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .frame(width: 24, height: 24)
            }
            .buttonStyle(.nookTactile)
            .transition(.opacity)
            .help("Delete note")
        }
    }

    private var folderPickerPopover: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Assign Folder")
                .font(.system(size: 12, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.primaryInk))

            HStack(spacing: 6) {
                TextField("Folder name…", text: $folderDraft, onCommit: applyFolderDraft)
                    .textFieldStyle(.roundedBorder)
                    .font(.system(size: 12))
                    .frame(width: 150)
                Button("Apply", action: applyFolderDraft)
                    .buttonStyle(.borderedProminent)
                    .controlSize(.small)
            }

            if !viewModel.allFolderNames.isEmpty {
                Divider()
                ForEach(viewModel.allFolderNames, id: \.self) { folder in
                    Button {
                        viewModel.updateNote(id: note.id) { $0.folder = folder }
                        isEditingFolderPopover = false
                    } label: {
                        HStack {
                            Image(systemName: "folder.fill")
                                .font(.system(size: 11))
                            Text(folder)
                                .font(.system(size: 12))
                            Spacer()
                            if note.normalizedFolder == folder {
                                Image(systemName: "checkmark")
                                    .font(.system(size: 10.5, weight: .bold))
                            }
                        }
                    }
                    .buttonStyle(.plain)
                }
            }

            if note.normalizedFolder != nil {
                Divider()
                Button("Remove from Folder") {
                    viewModel.updateNote(id: note.id) { $0.folder = nil }
                    isEditingFolderPopover = false
                }
                .buttonStyle(.plain)
                .font(.system(size: 11.5))
                .foregroundStyle(Color.red)
            }
        }
        .padding(12)
        .frame(minWidth: 210)
    }

    private var exportNoteMenu: some View {
        Menu {
            Button {
                viewModel.presentExportNoteDialog(for: note, format: .markdown, redactSecrets: false)
            } label: {
                Label("Export as Markdown (.md)…", systemImage: "doc.richtext")
            }

            Button {
                viewModel.presentExportNoteDialog(for: note, format: .plainText, redactSecrets: false)
            } label: {
                Label("Export as Plain Text (.txt)…", systemImage: "doc.plaintext")
            }

            if !note.secrets.isEmpty {
                Divider()
                Button {
                    viewModel.presentExportNoteDialog(for: note, format: .markdown, redactSecrets: true)
                } label: {
                    Label("Export Redacted Markdown (.md)…", systemImage: "eye.slash")
                }

                Button {
                    viewModel.presentExportNoteDialog(for: note, format: .plainText, redactSecrets: true)
                } label: {
                    Label("Export Redacted Plain Text (.txt)…", systemImage: "eye.slash")
                }
            }

            Divider()

            Button {
                viewModel.copyNoteExport(note, format: .markdown, redactSecrets: false)
            } label: {
                Label("Copy as Markdown", systemImage: "doc.on.clipboard")
            }

            Button {
                viewModel.copyNoteExport(note, format: .plainText, redactSecrets: false)
            } label: {
                Label("Copy as Plain Text", systemImage: "text.alignleft")
            }
        } label: {
            HStack(spacing: 4) {
                Image(systemName: "square.and.arrow.up")
                    .font(.system(size: 10))
                Text("Export")
                    .font(.system(size: 11, weight: .medium))
            }
            .foregroundStyle(Color(pastel: palette.secondaryInk))
            .padding(.horizontal, 8)
            .padding(.vertical, 3)
            .background(Color(pastel: palette.idleCard), in: Capsule())
            .overlay(Capsule().stroke(Color(pastel: palette.border).opacity(0.65), lineWidth: 0.8))
        }
        .menuStyle(.borderlessButton)
        .fixedSize()
        .help("Export this note as Markdown (.md) or Plain Text (.txt)")
    }

    private var qr2FAMenu: some View {
        Menu {
            Button {
                scanQRFromClipboard()
            } label: {
                Label("Scan QR from Clipboard", systemImage: "doc.on.clipboard")
            }

            Button {
                scanQRFromImageFile()
            } label: {
                Label("Scan QR from Image File…", systemImage: "photo")
            }
        } label: {
            HStack(spacing: 4) {
                Image(systemName: "qrcode.viewfinder")
                    .font(.system(size: 10.5, weight: .semibold))
                Text("QR 2FA")
                    .font(.system(size: 11, weight: .medium))
            }
            .foregroundStyle(Color(pastel: palette.secondaryInk))
            .padding(.horizontal, 8)
            .padding(.vertical, 3.5)
            .background(Color(pastel: palette.idleCard), in: Capsule())
            .overlay(Capsule().stroke(Color(pastel: palette.border).opacity(0.7), lineWidth: 0.8))
        }
        .menuStyle(.borderlessButton)
        .fixedSize()
        .help("Import a 2FA TOTP seed from a QR code screenshot or image file")
    }

    private func scanQRFromClipboard() {
        guard let payload = QrTotpImporter.decodeFromPasteboard() else {
            viewModel.vaultError = "No QR code found in clipboard image. Copy a 2FA QR screenshot first."
            return
        }
        _ = viewModel.importQR2FA(decodedPayload: payload, into: note.id)
    }

    private func scanQRFromImageFile() {
        let panel = NSOpenPanel()
        panel.title = "Select 2FA QR Code Image"
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false
        panel.allowedContentTypes = [.image]

        viewModel.isPresentingFileDialog = true
        let response = panel.runModal()
        viewModel.isPresentingFileDialog = false

        guard response == .OK, let url = panel.url else { return }
        guard let payload = QrTotpImporter.decode(fromFileURL: url) else {
            viewModel.vaultError = "Could not detect a QR code in \(url.lastPathComponent)."
            return
        }
        _ = viewModel.importQR2FA(decodedPayload: payload, into: note.id)
    }

    private var markdownPreviewCanvas: some View {
        let blocks = MarkdownNoteRenderer.parseBlocks(note.body)
        return VStack(alignment: .leading, spacing: 8) {
            if blocks.isEmpty {
                Text("Nothing to preview yet. Switch to Edit to write Markdown, `- [ ]` checklists, or ```code``` blocks.")
                    .font(.system(size: 12))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
            } else {
                ForEach(blocks) { block in
                    switch block {
                    case .heading(_, let level, let text):
                        Text(text)
                            .font(.system(size: level == 1 ? 16 : (level == 2 ? 14 : 13), weight: .bold, design: .rounded))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                            .padding(.top, 2)

                    case .checklist(_, let lineIndex, let isChecked, let text):
                        Button {
                            withAnimation(NookMotion.resolve(NookMotion.bouncy, reduceMotion: reduceMotion)) {
                                viewModel.toggleChecklistItem(in: note.id, lineIndex: lineIndex)
                            }
                        } label: {
                            HStack(alignment: .top, spacing: 7) {
                                Image(systemName: isChecked ? "checkmark.square.fill" : "square")
                                    .font(.system(size: 13))
                                    .foregroundStyle(Color(pastel: isChecked ? palette.accent : palette.secondaryInk))
                                    .contentTransition(.symbolEffect(.replace))
                                Text(text)
                                    .font(.system(size: 12.5))
                                    .strikethrough(isChecked)
                                    .foregroundStyle(Color(pastel: isChecked ? palette.secondaryInk : palette.primaryInk))
                                    .multilineTextAlignment(.leading)
                            }
                        }
                        .buttonStyle(.nookCard)

                    case .bullet(_, let text):
                        HStack(alignment: .top, spacing: 6) {
                            Text("•")
                                .font(.system(size: 12.5, weight: .bold))
                                .foregroundStyle(Color(pastel: palette.accent))
                            Text(text)
                                .font(.system(size: 12.5))
                                .foregroundStyle(Color(pastel: palette.primaryInk))
                                .textSelection(.enabled)
                        }

                    case .codeBlock(_, let lang, let code):
                        VStack(alignment: .leading, spacing: 4) {
                            HStack {
                                Text((lang?.isEmpty == false ? lang! : "code").uppercased())
                                    .font(.system(size: 9.5, weight: .bold, design: .monospaced))
                                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                                Spacer()
                                Button("Copy") {
                                    viewModel.copyRawValue(code, label: lang ?? "Code block")
                                }
                                .buttonStyle(.plain)
                                .font(.system(size: 10.5, weight: .semibold))
                                .foregroundStyle(Color(pastel: palette.accent))
                            }
                            Text(code)
                                .font(.system(size: 11.5, design: .monospaced))
                                .foregroundStyle(Color(pastel: palette.primaryInk))
                                .textSelection(.enabled)
                                .frame(maxWidth: .infinity, alignment: .leading)
                        }
                        .padding(9)
                        .background(Color(pastel: palette.headerBackground).opacity(0.85), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                        .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous).stroke(Color(pastel: palette.border).opacity(0.65), lineWidth: 0.9))

                    case .divider:
                        Divider().overlay(Color(pastel: palette.border).opacity(0.6))

                    case .paragraph(_, let text):
                        VStack(alignment: .leading, spacing: 4) {
                            Text(text)
                                .font(.system(size: 12.5))
                                .foregroundStyle(Color(pastel: palette.primaryInk))
                                .textSelection(.enabled)
                            let links = MarkdownNoteRenderer.extractLinks(in: text)
                            if !links.isEmpty {
                                HStack(spacing: 6) {
                                    ForEach(links, id: \.absoluteString) { link in
                                        Button {
                                            NSWorkspace.shared.open(link)
                                        } label: {
                                            Label(link.host ?? link.absoluteString, systemImage: "arrow.up.right.square")
                                                .font(.system(size: 10.5, weight: .medium))
                                                .foregroundStyle(Color(pastel: palette.accent))
                                                .padding(.horizontal, 7)
                                                .padding(.vertical, 2)
                                                .background(Color(pastel: palette.accentSoft), in: Capsule())
                                        }
                                        .buttonStyle(.plain)
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(10)
        .background(Color(pastel: palette.secretRowBackground).opacity(0.75), in: RoundedRectangle(cornerRadius: 10, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).stroke(Color(pastel: palette.border).opacity(0.55), lineWidth: 0.9))
    }

    private var attachmentsSection: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack {
                Text("ENCRYPTED FILES & CERTIFICATES")
                    .font(.system(size: 10, weight: .semibold))
                    .tracking(0.6)
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                Spacer()
                Button("+ Attach File") {
                    viewModel.presentAttachFileDialog(for: note.id)
                }
                .buttonStyle(.plain)
                .font(.system(size: 10.5, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.accent))
            }

            ForEach(note.attachments) { att in
                HStack(spacing: 8) {
                    Image(systemName: "doc.badge.lock")
                        .font(.system(size: 12))
                        .foregroundStyle(Color(pastel: palette.accent))
                    VStack(alignment: .leading, spacing: 1) {
                        Text(att.filename)
                            .font(.system(size: 11.5, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                            .lineLimit(1)
                        Text("\(att.formattedSize) · SHA256 \(att.sha256.prefix(12))…")
                            .font(.system(size: 10, design: .monospaced))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                    }
                    Spacer()
                    Button("Copy") {
                        viewModel.copyAttachmentText(att)
                    }
                    .buttonStyle(.plain)
                    .font(.system(size: 10.5, weight: .medium))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .padding(.horizontal, 7)
                    .padding(.vertical, 3)
                    .background(Color(pastel: palette.idleCard), in: Capsule())

                    Button("Save…") {
                        viewModel.exportAttachment(att)
                    }
                    .buttonStyle(.plain)
                    .font(.system(size: 10.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.accent))
                    .padding(.horizontal, 7)
                    .padding(.vertical, 3)
                    .background(Color(pastel: palette.accentSoft), in: Capsule())

                    Button {
                        viewModel.removeAttachment(att.id, from: note.id)
                    } label: {
                        Image(systemName: "xmark")
                            .font(.system(size: 10, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                    }
                    .buttonStyle(.plain)
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 6)
                .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: 9, style: .continuous).stroke(Color(pastel: palette.border).opacity(0.65), lineWidth: 0.9))
            }
        }
    }

    private var revisionsPopover: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Note Revision History (\(note.revisions.count))")
                .font(.system(size: 12.5, weight: .semibold))
            ScrollView {
                VStack(alignment: .leading, spacing: 6) {
                    ForEach(note.revisions) { rev in
                        HStack {
                            VStack(alignment: .leading, spacing: 2) {
                                Text(rev.title.isEmpty ? "Untitled" : rev.title)
                                    .font(.system(size: 11.5, weight: .semibold))
                                    .lineLimit(1)
                                Text("\(rev.savedAt.formatted(date: .abbreviated, time: .shortened)) · \(rev.body.count) chars")
                                    .font(.system(size: 10))
                                    .foregroundStyle(.secondary)
                            }
                            Spacer()
                            Button("Restore") {
                                viewModel.restoreRevision(rev, for: note.id)
                                isShowingRevisionsPopover = false
                            }
                            .buttonStyle(.borderedProminent)
                            .controlSize(.mini)
                        }
                        .padding(6)
                        .background(
                            palette.isDark ? Color.white.opacity(0.08) : Color.black.opacity(0.04),
                            in: RoundedRectangle(cornerRadius: 7)
                        )
                    }
                }
            }
            .frame(maxHeight: 210)
        }
        .padding(12)
        .frame(width: 280)
    }

    private var autoTypeSequencePopover: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Custom Auto-Type Sequence")
                .font(.system(size: 12.5, weight: .semibold))
            Text("Tokens: {USERNAME}, {PASSWORD}, {TOTP}, {SECRET:label}, {TAB}, {ENTER}, {DELAY 500}")
                .font(.system(size: 10))
                .foregroundStyle(.secondary)
            TextField("{USERNAME}{TAB}{PASSWORD}{ENTER}", text: $autoTypeDraft)
                .textFieldStyle(.roundedBorder)
                .font(.system(size: 11.5, design: .monospaced))

            VStack(alignment: .leading, spacing: 4) {
                ForEach(AutoTypeSequenceParser.presetTemplates, id: \.sequence) { preset in
                    Button(preset.label) {
                        autoTypeDraft = preset.sequence
                    }
                    .buttonStyle(.plain)
                    .font(.system(size: 10.5))
                    .foregroundStyle(Color(pastel: palette.accent))
                }
            }

            HStack {
                Button("Reset Default") {
                    viewModel.setAutoTypeSequence(nil, for: note.id)
                    isShowingAutoTypePopover = false
                }
                .buttonStyle(.plain)
                .font(.system(size: 11))
                Spacer()
                Button("Save") {
                    viewModel.setAutoTypeSequence(autoTypeDraft, for: note.id)
                    isShowingAutoTypePopover = false
                }
                .buttonStyle(.borderedProminent)
                .controlSize(.small)
            }
        }
        .padding(12)
        .frame(width: 320)
    }

    private func applyFolderDraft() {
        let trimmed = folderDraft.trimmingCharacters(in: .whitespacesAndNewlines)
        viewModel.updateNote(id: note.id) { $0.folder = trimmed.isEmpty ? nil : trimmed }
        if !trimmed.isEmpty {
            viewModel.collapsedFolders.remove(trimmed)
        }
        isEditingFolderPopover = false
    }
}
