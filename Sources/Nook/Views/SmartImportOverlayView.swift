import AppKit
import NookCore
import SwiftUI

/// Unified Smart Importer supporting both Credential Paste and recursive Directory Secret & Config Scanning.
struct SmartImportOverlayView: View {
    @Bindable var viewModel: VaultViewModel

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Namespace private var tabPillNamespace

    // Paste tab state
    @State private var folderName: String = ""
    @State private var rawPasteText: String = ""
    @State private var includeEmptyGroups: Bool = true
    @FocusState private var isFolderFocused: Bool

    // Directory Scanner tab state
    @State private var scanDirectoryPath: String = ""
    @State private var scanFolderName: String = ""
    @State private var scanCodeForAPIKeys: Bool = true
    @State private var includeExampleTemplates: Bool = false
    @State private var isScanning: Bool = false
    @State private var scanResult: DirectoryScanResult?
    @State private var selectedNoteIDs: Set<UUID> = []
    @State private var scanError: String?

    // External Vault Import tab state
    @State private var importFolderOverride: String = ""
    @State private var importStatusMessage: String?
    @State private var importStatusIsError: Bool = false

    // .env Drift Diff tab state
    @State private var diffSelectedFolder: String = ""
    @State private var diffDotEnvPath: String = ""
    @State private var diffReport: DotEnvDiffReport?
    @State private var diffStatusMessage: String?

    private var palette: PastelPalette {
        viewModel.palette
    }

    private var pastePreview: SmartParsePreview? {
        guard !rawPasteText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            return nil
        }
        return SmartVaultParser.parse(
            rawPasteText,
            folderName: folderName,
            includeEmptyGroups: includeEmptyGroups
        )
    }

    private var selectedScannedNotes: [NoteItem] {
        guard let scanResult else { return [] }
        return scanResult.notes.filter { selectedNoteIDs.contains($0.id) }
    }

    var body: some View {
        VStack(spacing: 0) {
            // Header + Mode Switcher
            HStack(spacing: 12) {
                VStack(alignment: .leading, spacing: 2) {
                    Text(headerTitle)
                        .font(.system(size: 15, weight: .semibold, design: .rounded))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                    Text(headerSubtitle)
                        .font(.system(size: 11.5))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                }

                Spacer()

                // Segmented Mode Pills
                HStack(spacing: 3) {
                    modeTabButton(title: "Paste", icon: "sparkles", mode: .paste)
                    modeTabButton(title: "Scan Dir", icon: "folder.badge.gearshape", mode: .directoryScan)
                    modeTabButton(title: "Vaults", icon: "square.and.arrow.down", mode: .vaultImport)
                    modeTabButton(title: ".env Diff", icon: "arrow.left.arrow.right", mode: .envDiff)
                }
                .padding(3)
                .background(Color(pastel: palette.idleCard), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 9, style: .continuous)
                        .stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 1)
                )

                Button("Cancel") {
                    viewModel.isSmartImportPresented = false
                }
                .buttonStyle(.nookTactile)
                .font(.system(size: 12, weight: .medium))
                .foregroundStyle(Color(pastel: palette.secondaryInk))
                .padding(.horizontal, 10)
                .padding(.vertical, 5)
            }
            .padding(.horizontal, 18)
            .padding(.vertical, 11)
            .background(Color(pastel: palette.headerBackground))

            Divider()
                .overlay(Color(pastel: palette.border).opacity(0.65))

            Group {
                switch viewModel.smartImportMode {
                case .paste:
                    pasteImportBody
                        .transition(.opacity)
                case .directoryScan:
                    directoryScanBody
                        .transition(.opacity)
                case .vaultImport:
                    externalVaultImportBody
                        .transition(.opacity)
                case .envDiff:
                    dotEnvDiffBody
                        .transition(.opacity)
                }
            }
            .animation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion), value: viewModel.smartImportMode)
        }
        .background(Color(pastel: palette.windowBackground))
        .onAppear {
            if viewModel.smartImportMode == .paste {
                isFolderFocused = true
            }
            if diffSelectedFolder.isEmpty {
                diffSelectedFolder = viewModel.allFolderNames.first ?? ""
            }
        }
    }

    private var headerTitle: String {
        switch viewModel.smartImportMode {
        case .paste: return "Smart Credential Import"
        case .directoryScan: return "Scan Directory for Keys & Configs"
        case .vaultImport: return "Import Password Manager Export"
        case .envDiff: return "Local .env Drift Diff & Sync"
        }
    }

    private var headerSubtitle: String {
        switch viewModel.smartImportMode {
        case .paste: return "Enter a folder name and paste a .env, key-value, or login dump to auto-sort."
        case .directoryScan: return "Recursively extracts .env files, JSON/YAML/TOML configs, API tokens & private keys."
        case .vaultImport: return "Offline import for Bitwarden JSON/CSV, 1Password CSV/.1pux, KeePass XML & Browser CSVs."
        case .envDiff: return "Compare a local .env file against a Nook folder and sync drifted keys in either direction."
        }
    }

    @ViewBuilder
    private func modeTabButton(title: String, icon: String, mode: SmartImportMode) -> some View {
        let active = viewModel.smartImportMode == mode
        Button {
            withAnimation(NookMotion.resolve(NookMotion.smooth, reduceMotion: reduceMotion)) {
                viewModel.smartImportMode = mode
            }
        } label: {
            HStack(spacing: 4) {
                Image(systemName: icon)
                    .font(.system(size: 10.5, weight: .semibold))
                Text(title)
                    .font(.system(size: 11, weight: .semibold))
            }
            .foregroundStyle(Color(pastel: active ? palette.accent : palette.secondaryInk))
            .padding(.horizontal, 9)
            .padding(.vertical, 4)
            .background {
                if active {
                    RoundedRectangle(cornerRadius: 6.5, style: .continuous)
                        .fill(Color(pastel: palette.accentSoft))
                        .matchedGeometryEffect(id: "smartImportTab", in: tabPillNamespace)
                }
            }
        }
        .buttonStyle(.nookTactile)
    }

    // MARK: - Paste Import Body

    private var pasteImportBody: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 10) {
                HStack(spacing: 6) {
                    Image(systemName: "folder.fill")
                        .font(.system(size: 12))
                        .foregroundStyle(Color(pastel: palette.accent))
                    TextField("Folder name (e.g. wealthclaw)", text: $folderName)
                        .textFieldStyle(.plain)
                        .focused($isFolderFocused)
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 7)
                .background(
                    Color(pastel: palette.secretRowBackground),
                    in: RoundedRectangle(cornerRadius: 9, style: .continuous)
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 9, style: .continuous)
                        .stroke(Color(pastel: palette.border), lineWidth: 1)
                )

                Toggle("Include empty slots", isOn: $includeEmptyGroups)
                    .toggleStyle(.checkbox)
                    .font(.system(size: 11.5))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
            }

            ZStack(alignment: .topLeading) {
                if rawPasteText.isEmpty {
                    Text("Paste .env, API tokens, or account credentials here…")
                        .font(.system(size: 12, design: .monospaced))
                        .foregroundStyle(Color(pastel: palette.secondaryInk).opacity(0.65))
                        .padding(.top, 10)
                        .padding(.leading, 10)
                        .allowsHitTesting(false)
                }

                TextEditor(text: $rawPasteText)
                    .font(.system(size: 11.5, design: .monospaced))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .scrollContentBackground(.hidden)
                    .padding(6)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(
                Color(pastel: palette.secretRowBackground),
                in: RoundedRectangle(cornerRadius: 11, style: .continuous)
            )
            .overlay(
                RoundedRectangle(cornerRadius: 11, style: .continuous)
                    .stroke(Color(pastel: palette.border).opacity(0.8), lineWidth: 1)
            )

            HStack(spacing: 10) {
                if let preview = pastePreview, !preview.notes.isEmpty {
                    ScrollView(.horizontal, showsIndicators: false) {
                        HStack(spacing: 6) {
                            ForEach(preview.notes.prefix(8)) { item in
                                HStack(spacing: 4) {
                                    Circle()
                                        .fill(Color(pastel: item.category.pastelStyle.dot))
                                        .frame(width: 6, height: 6)
                                    Text(item.title)
                                        .font(.system(size: 11, weight: .medium))
                                    if !item.secrets.isEmpty {
                                        Text("(\(item.secrets.count))")
                                            .font(.system(size: 10.5))
                                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                                    }
                                }
                                .foregroundStyle(Color(pastel: palette.primaryInk))
                                .padding(.horizontal, 8)
                                .padding(.vertical, 3.5)
                                .background(Color(pastel: palette.idleCard), in: Capsule())
                                .overlay(Capsule().stroke(Color(pastel: palette.border).opacity(0.7), lineWidth: 0.8))
                            }
                            if preview.notes.count > 8 {
                                Text("+\(preview.notes.count - 8) more")
                                    .font(.system(size: 11))
                                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                            }
                        }
                    }
                } else {
                    Text("Groups by service prefix, preserves comments, and masks tokens automatically.")
                        .font(.system(size: 11.5))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                }

                Spacer(minLength: 4)

                Button {
                    _ = viewModel.smartCreateFromPaste(
                        rawPasteText,
                        folderName: folderName,
                        includeEmptyGroups: includeEmptyGroups
                    )
                } label: {
                    HStack(spacing: 5) {
                        Image(systemName: "sparkles")
                            .font(.system(size: 11, weight: .semibold))
                        Text(pastePreview.map { "Sort \($0.notes.count) Cards" } ?? "Create Folder")
                            .font(.system(size: 12, weight: .semibold))
                    }
                    .foregroundStyle(Color(pastel: palette.accent))
                    .padding(.horizontal, 14)
                    .padding(.vertical, 7)
                    .background(Color(pastel: palette.accentSoft), in: Capsule())
                    .overlay(Capsule().stroke(Color(pastel: palette.accent).opacity(0.35), lineWidth: 1))
                }
                .buttonStyle(.plain)
                .disabled((pastePreview?.notes.isEmpty ?? true))
                .opacity((pastePreview?.notes.isEmpty ?? true) ? 0.45 : 1)
            }
        }
        .padding(16)
    }

    // MARK: - Directory Scanner Body

    private var directoryScanBody: some View {
        VStack(alignment: .leading, spacing: 11) {
            // Directory Path + Browse + Scan Button
            HStack(spacing: 8) {
                HStack(spacing: 6) {
                    Image(systemName: "folder.badge.magnifyingglass")
                        .font(.system(size: 12))
                        .foregroundStyle(Color(pastel: palette.accent))
                    TextField("Choose a project or config directory (e.g. ~/projects/myapp)", text: $scanDirectoryPath)
                        .textFieldStyle(.plain)
                        .font(.system(size: 12, design: .monospaced))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                        .onSubmit {
                            runDirectoryScan()
                        }
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 6.5)
                .background(
                    Color(pastel: palette.secretRowBackground),
                    in: RoundedRectangle(cornerRadius: 9, style: .continuous)
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 9, style: .continuous)
                        .stroke(Color(pastel: palette.border), lineWidth: 1)
                )

                Button {
                    pickDirectoryAndScan()
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "folder")
                            .font(.system(size: 11, weight: .semibold))
                        Text("Choose Folder…")
                            .font(.system(size: 11.5, weight: .semibold))
                    }
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .padding(.horizontal, 11)
                    .padding(.vertical, 6.5)
                    .background(Color(pastel: palette.idleCard), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                            .stroke(Color(pastel: palette.border), lineWidth: 1)
                    )
                }
                .buttonStyle(.plain)

                Button {
                    runDirectoryScan()
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "magnifyingglass")
                            .font(.system(size: 11, weight: .bold))
                        Text(isScanning ? "Scanning…" : "Scan")
                            .font(.system(size: 11.5, weight: .semibold))
                    }
                    .foregroundStyle(Color(pastel: palette.accent))
                    .padding(.horizontal, 12)
                    .padding(.vertical, 6.5)
                    .background(Color(pastel: palette.accentSoft), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                            .stroke(Color(pastel: palette.accent).opacity(0.35), lineWidth: 1)
                    )
                }
                .buttonStyle(.plain)
                .disabled(scanDirectoryPath.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || isScanning)
                .opacity(scanDirectoryPath.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || isScanning ? 0.5 : 1)
            }

            // Target Nook Folder Name + Scan Toggles
            HStack(spacing: 10) {
                HStack(spacing: 6) {
                    Image(systemName: "tray.full.fill")
                        .font(.system(size: 11.5))
                        .foregroundStyle(Color(pastel: palette.accent))
                    TextField("Nook folder name (auto-filled from directory)", text: $scanFolderName)
                        .textFieldStyle(.plain)
                        .font(.system(size: 12.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 6)
                .background(
                    Color(pastel: palette.secretRowBackground),
                    in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .stroke(Color(pastel: palette.border).opacity(0.9), lineWidth: 1)
                )

                Toggle("Scan code for API keys", isOn: $scanCodeForAPIKeys)
                    .toggleStyle(.checkbox)
                    .font(.system(size: 11))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .onChange(of: scanCodeForAPIKeys) { _, _ in
                        if scanResult != nil { runDirectoryScan() }
                    }

                Toggle("Include .env.example", isOn: $includeExampleTemplates)
                    .toggleStyle(.checkbox)
                    .font(.system(size: 11))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .onChange(of: includeExampleTemplates) { _, _ in
                        if scanResult != nil { runDirectoryScan() }
                    }
            }

            // Preview / Results Canvas
            ZStack {
                RoundedRectangle(cornerRadius: 11, style: .continuous)
                    .fill(Color(pastel: palette.secretRowBackground))
                RoundedRectangle(cornerRadius: 11, style: .continuous)
                    .stroke(Color(pastel: palette.border).opacity(0.8), lineWidth: 1)

                if isScanning {
                    VStack(spacing: 8) {
                        ProgressView()
                            .controlSize(.small)
                        Text("Scanning directory for .env configs, API keys, and private keys…")
                            .font(.system(size: 12, weight: .medium))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                    }
                } else if let scanError {
                    VStack(spacing: 6) {
                        Image(systemName: "exclamationmark.triangle.fill")
                            .font(.system(size: 20))
                            .foregroundStyle(Color.orange)
                        Text(scanError)
                            .font(.system(size: 12, weight: .medium))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                    }
                    .padding()
                } else if let result = scanResult {
                    if result.notes.isEmpty {
                        VStack(spacing: 6) {
                            Image(systemName: "checkmark.shield")
                                .font(.system(size: 22))
                                .foregroundStyle(Color(pastel: palette.secondaryInk))
                            Text("No keys, API tokens, or .env configs found")
                                .font(.system(size: 13, weight: .semibold))
                                .foregroundStyle(Color(pastel: palette.primaryInk))
                            Text("Scanned \(result.scannedFileCount) files (skipped \(result.skippedDirectoriesCount) build/vendor folders).")
                                .font(.system(size: 11.5))
                                .foregroundStyle(Color(pastel: palette.secondaryInk))
                        }
                        .padding()
                    } else {
                        VStack(spacing: 0) {
                            // Summary strip + select all toggle
                            HStack(spacing: 8) {
                                Text("Scanned \(result.scannedFileCount) files · \(result.matchedFiles.count) matched · \(result.populatedSecretCount) keys in \(result.notes.count) cards")
                                    .font(.system(size: 11, weight: .medium))
                                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                                if result.hitFileLimit {
                                    Text("(file cap reached)")
                                        .font(.system(size: 10.5, weight: .semibold))
                                        .foregroundStyle(Color.orange)
                                }
                                Spacer()
                                Button(selectedNoteIDs.count == result.notes.count ? "Deselect All" : "Select All") {
                                    if selectedNoteIDs.count == result.notes.count {
                                        selectedNoteIDs.removeAll()
                                    } else {
                                        selectedNoteIDs = Set(result.notes.map(\.id))
                                    }
                                }
                                .buttonStyle(.plain)
                                .font(.system(size: 11, weight: .semibold))
                                .foregroundStyle(Color(pastel: palette.accent))
                            }
                            .padding(.horizontal, 12)
                            .padding(.vertical, 7)
                            .background(Color(pastel: palette.headerBackground).opacity(0.75))

                            Divider().overlay(Color(pastel: palette.border).opacity(0.5))

                            ScrollView {
                                LazyVStack(spacing: 6) {
                                    ForEach(result.notes) { item in
                                        scannedCardRow(item: item)
                                    }
                                }
                                .padding(10)
                            }
                        }
                        .clipShape(RoundedRectangle(cornerRadius: 11, style: .continuous))
                    }
                } else {
                    VStack(spacing: 7) {
                        Image(systemName: "folder.badge.magnifyingglass")
                            .font(.system(size: 26))
                            .foregroundStyle(Color(pastel: palette.accent).opacity(0.8))
                        Text("Select a project folder to auto-extract secrets & configs")
                            .font(.system(size: 13, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                        Text("Finds .env / .env.* / .dev.vars, JSON/YAML/TOML/INI/XML configs, GCP service accounts, SSH/PEM keys, and API tokens (OpenAI, Stripe, GitHub, AWS, Gemini, Slack, DB URIs). Automatically skips node_modules, .git, and build folders.")
                            .font(.system(size: 11))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                            .multilineTextAlignment(.center)
                            .frame(maxWidth: 520)
                    }
                    .padding(18)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)

            // Bottom Action Bar
            HStack(spacing: 10) {
                let selectedCount = selectedScannedNotes.count
                let selectedKeyCount = selectedScannedNotes.reduce(0) { $0 + $1.secrets.count }
                Text(
                    selectedCount > 0
                        ? "Ready to load \(selectedCount) organized cards (\(selectedKeyCount) keys) into folder '\(effectiveScanFolderName)'"
                        : "All scanning runs 100% locally in memory — nothing leaves your device."
                )
                .font(.system(size: 11.5))
                .foregroundStyle(Color(pastel: palette.secondaryInk))
                .lineLimit(1)

                Spacer(minLength: 4)

                Button {
                    viewModel.importDirectoryScanNotes(selectedScannedNotes, folderName: effectiveScanFolderName)
                } label: {
                    HStack(spacing: 5) {
                        Image(systemName: "tray.and.arrow.down.fill")
                            .font(.system(size: 11, weight: .semibold))
                        Text(selectedCount > 0 ? "Load \(selectedCount) Cards into Folder" : "Load into Nook")
                            .font(.system(size: 12, weight: .semibold))
                    }
                    .foregroundStyle(Color(pastel: palette.accent))
                    .padding(.horizontal, 14)
                    .padding(.vertical, 7)
                    .background(Color(pastel: palette.accentSoft), in: Capsule())
                    .overlay(Capsule().stroke(Color(pastel: palette.accent).opacity(0.35), lineWidth: 1))
                }
                .buttonStyle(.plain)
                .disabled(selectedCount == 0 || isScanning)
                .opacity(selectedCount == 0 || isScanning ? 0.45 : 1)
            }
        }
        .padding(16)
    }

    private var effectiveScanFolderName: String {
        let trimmed = scanFolderName.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmed.isEmpty { return trimmed }
        if let result = scanResult, !result.folderName.isEmpty { return result.folderName }
        let base = URL(fileURLWithPath: (scanDirectoryPath as NSString).expandingTildeInPath).lastPathComponent
        return base.isEmpty ? "Scanned Folder" : base
    }

    @ViewBuilder
    private func scannedCardRow(item: NoteItem) -> some View {
        let isSelected = selectedNoteIDs.contains(item.id)
        let sourceLine = item.body
            .components(separatedBy: "\n")
            .dropFirst()
            .prefix(2)
            .map { $0.replacingOccurrences(of: "• ", with: "") }
            .joined(separator: ", ")

        HStack(alignment: .top, spacing: 9) {
            Button {
                if isSelected {
                    selectedNoteIDs.remove(item.id)
                } else {
                    selectedNoteIDs.insert(item.id)
                }
            } label: {
                Image(systemName: isSelected ? "checkmark.circle.fill" : "circle")
                    .font(.system(size: 14))
                    .foregroundStyle(Color(pastel: isSelected ? palette.accent : palette.secondaryInk))
            }
            .buttonStyle(.plain)
            .padding(.top, 1)

            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 6) {
                    Circle()
                        .fill(Color(pastel: item.category.pastelStyle.dot))
                        .frame(width: 7, height: 7)
                    Text(item.title)
                        .font(.system(size: 12.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                    Text(item.category.displayName)
                        .font(.system(size: 10, weight: .medium))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                        .padding(.horizontal, 6)
                        .padding(.vertical, 1.5)
                        .background(Color(pastel: item.category.pastelStyle.badgeBackground), in: Capsule())
                    Spacer()
                    Text("\(item.secrets.count) \(item.secrets.count == 1 ? "key" : "keys")")
                        .font(.system(size: 10.5, weight: .semibold, design: .monospaced))
                        .foregroundStyle(Color(pastel: palette.accent))
                }

                // Show discovered key labels (never expose secret values in preview)
                let labels = item.secrets.prefix(5).map(\.label).joined(separator: " · ")
                let overflow = item.secrets.count > 5 ? " +\(item.secrets.count - 5)" : ""
                Text(labels + overflow)
                    .font(.system(size: 10.5, design: .monospaced))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .lineLimit(1)

                if !sourceLine.isEmpty {
                    Text(sourceLine)
                        .font(.system(size: 10))
                        .foregroundStyle(Color(pastel: palette.secondaryInk).opacity(0.8))
                        .lineLimit(1)
                }
            }
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 7)
        .background(
            Color(pastel: isSelected ? palette.idleCard : palette.windowBackground).opacity(isSelected ? 1.0 : 0.65),
            in: RoundedRectangle(cornerRadius: 9, style: .continuous)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 9, style: .continuous)
                .stroke(Color(pastel: isSelected ? palette.accent : palette.border).opacity(isSelected ? 0.55 : 0.55), lineWidth: 1)
        )
        .contentShape(Rectangle())
        .onTapGesture {
            if isSelected {
                selectedNoteIDs.remove(item.id)
            } else {
                selectedNoteIDs.insert(item.id)
            }
        }
    }

    private func pickDirectoryAndScan() {
        let panel = NSOpenPanel()
        panel.title = "Choose Directory to Scan for Keys, APIs & .env Configs"
        panel.prompt = "Scan Folder"
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.allowsMultipleSelection = false
        panel.showsHiddenFiles = true

        viewModel.isPresentingFileDialog = true
        let response = panel.runModal()
        viewModel.isPresentingFileDialog = false

        guard response == .OK, let url = panel.url else { return }
        scanDirectoryPath = url.path
        scanFolderName = url.lastPathComponent
        runDirectoryScan()
    }

    private func runDirectoryScan() {
        let expanded = (scanDirectoryPath.trimmingCharacters(in: .whitespacesAndNewlines) as NSString).expandingTildeInPath
        guard !expanded.isEmpty else { return }
        let url = URL(fileURLWithPath: expanded, isDirectory: true)

        var isDir: ObjCBool = false
        guard FileManager.default.fileExists(atPath: url.path, isDirectory: &isDir), isDir.boolValue else {
            scanError = "Directory does not exist: \(expanded)"
            scanResult = nil
            selectedNoteIDs.removeAll()
            return
        }

        if scanFolderName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            scanFolderName = url.lastPathComponent
        }

        scanError = nil
        isScanning = true
        let targetFolder = scanFolderName
        let opts = DirectoryScanOptions(
            includeExampleTemplates: includeExampleTemplates,
            scanCodeFilesForAPIKeys: scanCodeForAPIKeys
        )

        Task.detached(priority: .userInitiated) {
            let result = DirectorySecretScanner.scan(directoryURL: url, folderName: targetFolder, options: opts)
            await MainActor.run {
                self.scanResult = result
                self.selectedNoteIDs = Set(result.notes.map(\.id))
                self.isScanning = false
            }
        }
    }

    // MARK: - Tab 3: External Password Manager Importer

    private var externalVaultImportBody: some View {
        VStack(alignment: .leading, spacing: 14) {
            VStack(alignment: .leading, spacing: 8) {
                Text("Supported Formats (100% Offline, Auto-Detected)")
                    .font(.system(size: 12.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.primaryInk))

                HStack(spacing: 6) {
                    ForEach(["Bitwarden JSON/CSV", "1Password CSV / .1pux", "KeePass 2.x XML", "Chrome / Edge / Firefox CSV"], id: \.self) { label in
                        Text(label)
                            .font(.system(size: 10.5, weight: .medium))
                            .foregroundStyle(Color(pastel: palette.accent))
                            .padding(.horizontal, 8)
                            .padding(.vertical, 4)
                            .background(Color(pastel: palette.accentSoft), in: Capsule())
                    }
                }

                HStack(spacing: 10) {
                    TextField("Optional target folder override (blank preserves original folders)…", text: $importFolderOverride)
                        .textFieldStyle(.roundedBorder)
                        .font(.system(size: 12))

                    Button {
                        pickAndImportExternalVault()
                    } label: {
                        Label("Choose Export File…", systemImage: "doc.badge.plus")
                            .font(.system(size: 12, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.accent))
                            .padding(.horizontal, 12)
                            .padding(.vertical, 6)
                            .background(Color(pastel: palette.accentSoft), in: Capsule())
                    }
                    .buttonStyle(.plain)
                }

                Text("Preserves usernames, passwords, URLs, custom fields, and 2FA TOTP seeds. Automatically skips duplicates already in your vault.")
                    .font(.system(size: 11))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
            }
            .padding(14)
            .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 11, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 11, style: .continuous).stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 1))

            if let msg = importStatusMessage {
                Text(msg)
                    .font(.system(size: 12, weight: .medium))
                    .foregroundStyle(importStatusIsError ? Color.red : Color(pastel: palette.accent))
            }

            Divider().overlay(Color(pastel: palette.border).opacity(0.45))

            HStack(spacing: 10) {
                VStack(alignment: .leading, spacing: 2) {
                    Text("Built-In Ed25519 SSH Keypair Generator")
                        .font(.system(size: 12.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                    Text("Generate an OpenSSH Ed25519 keypair directly into a new encrypted Nook card (public + private PEM + SHA-256 fingerprint).")
                        .font(.system(size: 11))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                }
                Spacer()
                Button("🔑 Generate Ed25519 Key") {
                    viewModel.createGeneratedSshKeyNote(
                        title: "Ed25519 SSH Key",
                        folder: importFolderOverride.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? nil : importFolderOverride,
                        comment: "nook-\(viewModel.activeProfile.name.lowercased())"
                    )
                }
                .buttonStyle(.plain)
                .font(.system(size: 11.5, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.accent))
                .padding(.horizontal, 11)
                .padding(.vertical, 6)
                .background(Color(pastel: palette.accentSoft), in: Capsule())
            }
            .padding(12)
            .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 11, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 11, style: .continuous).stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 1))

            Spacer()
        }
        .padding(16)
    }

    private func pickAndImportExternalVault() {
        let panel = NSOpenPanel()
        panel.title = "Select Password Manager Export (JSON, CSV, XML, or .1pux)"
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false

        viewModel.isPresentingFileDialog = true
        let response = panel.runModal()
        viewModel.isPresentingFileDialog = false

        guard response == .OK, let url = panel.url else { return }
        let overrideFolder = importFolderOverride.trimmingCharacters(in: .whitespacesAndNewlines)
        do {
            let res = try viewModel.importExternalVaultFile(
                at: url,
                targetFolder: overrideFolder.isEmpty ? nil : overrideFolder
            )
            importStatusIsError = false
            importStatusMessage = "Detected \(res.detectedFormat.rawValue): imported \(res.notes.count) card(s), skipped \(res.skippedDuplicates) duplicate(s)."
            if !res.notes.isEmpty {
                viewModel.isSmartImportPresented = false
            }
        } catch {
            importStatusIsError = true
            importStatusMessage = error.localizedDescription
        }
    }

    // MARK: - Tab 4: Local .env Drift Diff & Sync

    private var dotEnvDiffBody: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 8) {
                Picker("Folder:", selection: $diffSelectedFolder) {
                    if viewModel.allFolderNames.isEmpty {
                        Text("(No folders)").tag("")
                    } else {
                        ForEach(viewModel.allFolderNames, id: \.self) { folder in
                            Text(folder).tag(folder)
                        }
                    }
                }
                .frame(width: 190)

                TextField("Path to local .env file…", text: $diffDotEnvPath)
                    .textFieldStyle(.roundedBorder)
                    .font(.system(size: 12, design: .monospaced))

                Button("Browse…") {
                    let panel = NSOpenPanel()
                    panel.title = "Select Local .env File"
                    panel.canChooseFiles = true
                    panel.canChooseDirectories = false
                    panel.showsHiddenFiles = true

                    viewModel.isPresentingFileDialog = true
                    let resp = panel.runModal()
                    viewModel.isPresentingFileDialog = false

                    if resp == .OK, let url = panel.url {
                        diffDotEnvPath = url.path
                        runDotEnvDiff()
                    }
                }
                .buttonStyle(.plain)
                .font(.system(size: 11.5, weight: .medium))
                .padding(.horizontal, 9)
                .padding(.vertical, 5)
                .background(Color(pastel: palette.idleCard), in: Capsule())

                Button("Compare") {
                    runDotEnvDiff()
                }
                .buttonStyle(.plain)
                .font(.system(size: 11.5, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.accent))
                .padding(.horizontal, 10)
                .padding(.vertical, 5)
                .background(Color(pastel: palette.accentSoft), in: Capsule())
            }

            if let msg = diffStatusMessage {
                Text(msg)
                    .font(.system(size: 11.5, weight: .medium))
                    .foregroundStyle(Color(pastel: palette.accent))
            }

            if let report = diffReport {
                HStack(spacing: 8) {
                    Text("Matching: \(report.matchingCount)")
                        .font(.system(size: 11, weight: .semibold, design: .monospaced))
                        .foregroundStyle(Color(pastel: palette.accent))
                    Text("· Missing in .env: \(report.missingInLocal.count)")
                        .font(.system(size: 11, weight: .semibold, design: .monospaced))
                        .foregroundStyle(Color.orange)
                    Text("· Different: \(report.differentValues.count)")
                        .font(.system(size: 11, weight: .semibold, design: .monospaced))
                        .foregroundStyle(Color.red)
                    Text("· Local-only: \(report.missingInVault.count)")
                        .font(.system(size: 11, weight: .semibold, design: .monospaced))
                        .foregroundStyle(Color.purple)

                    Spacer()

                    if !report.missingInVault.isEmpty || !report.differentValues.isEmpty {
                        Button("Pull .env → Nook") {
                            viewModel.pullDotEnvDriftIntoFolder(
                                folder: report.folderName,
                                entries: report.missingInVault + report.differentValues
                            )
                            runDotEnvDiff()
                        }
                        .buttonStyle(.plain)
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                        .padding(.horizontal, 9)
                        .padding(.vertical, 4)
                        .background(Color(pastel: palette.idleCard), in: Capsule())
                    }

                    if !report.missingInLocal.isEmpty || !report.differentValues.isEmpty {
                        Button("Sync Nook → .env") {
                            let url = URL(fileURLWithPath: (diffDotEnvPath as NSString).expandingTildeInPath)
                            do {
                                try viewModel.syncVaultFolderToDotEnv(folder: report.folderName, dotEnvURL: url)
                                diffStatusMessage = "Synced Nook folder '\(report.folderName)' into \(url.lastPathComponent)."
                                runDotEnvDiff()
                            } catch {
                                diffStatusMessage = error.localizedDescription
                            }
                        }
                        .buttonStyle(.plain)
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.accent))
                        .padding(.horizontal, 9)
                        .padding(.vertical, 4)
                        .background(Color(pastel: palette.accentSoft), in: Capsule())
                    }
                }

                if report.allDrifts.isEmpty {
                    Text("Zero drift! Local .env and Nook folder '\(report.folderName)' are 100% in sync.")
                        .font(.system(size: 12, weight: .medium))
                        .foregroundStyle(Color(pastel: palette.accent))
                        .padding(14)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 10))
                } else {
                    ScrollView {
                        LazyVStack(spacing: 6) {
                            ForEach(report.allDrifts) { drift in
                                HStack {
                                    Text(driftBadge(drift.status))
                                        .font(.system(size: 9.5, weight: .bold, design: .monospaced))
                                        .foregroundStyle(driftColor(drift.status))
                                        .padding(.horizontal, 6)
                                        .padding(.vertical, 2)
                                        .background(driftColor(drift.status).opacity(0.14), in: Capsule())
                                    Text(drift.key)
                                        .font(.system(size: 11.5, weight: .semibold, design: .monospaced))
                                        .foregroundStyle(Color(pastel: palette.primaryInk))
                                    Spacer()
                                    Text(drift.status == .missingInLocal ? "Present in Nook only" : (drift.status == .missingInVault ? "Present in .env only" : "Values differ"))
                                        .font(.system(size: 10.5))
                                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                                }
                                .padding(.horizontal, 10)
                                .padding(.vertical, 7)
                                .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 8))
                            }
                        }
                    }
                }
            } else {
                Spacer()
            }
        }
        .padding(16)
    }

    private func runDotEnvDiff() {
        guard !diffSelectedFolder.isEmpty else {
            diffStatusMessage = "Select a Nook folder to compare."
            return
        }
        let expanded = (diffDotEnvPath.trimmingCharacters(in: .whitespacesAndNewlines) as NSString).expandingTildeInPath
        guard !expanded.isEmpty else {
            diffStatusMessage = "Select or enter a local .env path."
            return
        }
        do {
            diffReport = try viewModel.diffFolderAgainstDotEnv(folder: diffSelectedFolder, dotEnvURL: URL(fileURLWithPath: expanded))
            diffStatusMessage = nil
        } catch {
            diffStatusMessage = error.localizedDescription
        }
    }

    private func driftBadge(_ status: DotEnvDriftEntry.Status) -> String {
        switch status {
        case .missingInLocal: return "MISSING LOCAL"
        case .missingInVault: return "LOCAL ONLY"
        case .differentValue: return "CHANGED"
        }
    }

    private func driftColor(_ status: DotEnvDriftEntry.Status) -> Color {
        switch status {
        case .missingInLocal: return Color.orange
        case .missingInVault: return Color.purple
        case .differentValue: return Color.red
        }
    }
}
