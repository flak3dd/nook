import NookCore
import SwiftUI

/// Left rail: All items, Favorites, folders and Trash. Vault files and profile IDs are unchanged.
struct VaultNavigationRail: View {
    @Bindable var viewModel: VaultViewModel

    private var palette: PastelPalette { viewModel.palette }

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            railButton("All items", systemImage: "tray.full", navigation: .all)
            railButton("Favorites", systemImage: "pin", navigation: .favorites)
            Text("Folders")
                .font(.nook(size: 12, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.secondaryInk))
                .padding(.top, 8)
                .accessibilityAddTraits(.isHeader)
            ScrollView {
                VStack(alignment: .leading, spacing: 2) {
                    ForEach(viewModel.allFolderNames, id: \.self) { folder in
                        railButton(folder, systemImage: "folder", navigation: .folder(folder))
                    }
                }
            }
            Spacer(minLength: 0)
            railButton("Trash", systemImage: "trash", navigation: .trash)
        }
        .padding(8)
        .frame(maxHeight: .infinity)
        .background(Color(pastel: palette.sidebarBackground))
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Vault navigation")
    }

    private func railButton(_ title: String, systemImage: String, navigation: VaultNavigation) -> some View {
        let selected = viewModel.navigation == navigation
        return Button {
            viewModel.navigation = navigation
            viewModel.isViewingTrash = navigation == .trash
            viewModel.narrowShowsDetail = false
            if viewModel.selectedNote.map({ navigation.includes($0) }) != true {
                viewModel.selectedNoteID = viewModel.listedNotes.first?.id
            }
        } label: {
            Label(title, systemImage: systemImage)
                .font(.nook(size: 13, weight: selected ? .semibold : .regular))
                .frame(maxWidth: .infinity, minHeight: 32, alignment: .leading)
                .padding(.horizontal, 8)
                .background(
                    selected ? Color(pastel: palette.selectedCard) : Color.clear,
                    in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                )
        }
        .buttonStyle(.plain)
        .accessibilityLabel(title)
        .accessibilityHint(selected ? "Selected" : "Show these items")
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

/// Middle column: search results for the selected navigation section.
struct VaultItemList: View {
    @Bindable var viewModel: VaultViewModel

    private var palette: PastelPalette { viewModel.palette }

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text(heading)
                    .font(.nook(size: 13, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                Spacer()
                Text("\(viewModel.listedNotes.count)")
                    .font(.nook(size: 12, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .accessibilityLabel("\(viewModel.listedNotes.count) items")
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 8)
            if viewModel.listedNotes.isEmpty {
                VStack(spacing: 8) {
                    Text(viewModel.searchQuery.isEmpty ? "No items yet" : "No items match this search")
                        .font(.nook(size: 15, weight: .semibold))
                    Text(viewModel.searchQuery.isEmpty ? "Create an item, or import from another vault." : "Try a different title, folder or label.")
                        .font(.nook(size: 12))
                        .multilineTextAlignment(.center)
                    if !viewModel.searchQuery.isEmpty {
                        Button("Clear search") { viewModel.updateSearchQuery("") }
                            .nookControl("Clear search", hint: "Shows every item in this section")
                    } else {
                        Button("Create item") { viewModel.createNewNote() }
                            .nookControl("Create item", hint: "Creates a new note in this vault")
                    }
                }
                .foregroundStyle(Color(pastel: palette.secondaryInk))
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
