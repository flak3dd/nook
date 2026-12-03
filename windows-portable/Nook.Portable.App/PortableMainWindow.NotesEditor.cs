using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Win32;
using Nook.App.Controls;
using Nook.App.Interop;
using Nook.App.UI;
using Nook.Core.Models;
using Nook.Core.Security;
using Nook.Core.Services;
using Nook.Core.Storage;
using Nook.Portable.Core;

using Forms = System.Windows.Forms;
using MediaColor = System.Windows.Media.Color;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfButton = System.Windows.Controls.Button;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfContextMenu = System.Windows.Controls.ContextMenu;
using WpfCursors = System.Windows.Input.Cursors;
using WpfFontFamily = System.Windows.Media.FontFamily;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfPanel = System.Windows.Controls.Panel;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace Nook.Portable.App;

/// <summary>
/// Self-contained Portable Windows Vault UI: stores all state strictly inside .\NookData\,
/// uses cross-machine Zero-Key Master Password encryption, never writes to the Windows Registry,
/// and provides 1-click USB Safe Eject.
/// </summary>
internal sealed partial class PortableMainWindow : Window
{

    private UIElement BuildWorkspaceCanvas()
    {
        var p = Palette;
        var effectiveWidth = ActualWidth > 0 ? ActualWidth : Width;
        _currentLayout = WorkspaceColumnLayoutHelper.ForWidth(effectiveWidth);
        var g = new Grid();

        if (_currentLayout == WorkspaceColumnLayout.ThreeColumn)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(258) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _railHost = new Border { Child = BuildNavigationRail() };
            Grid.SetColumn(_railHost, 0);
            g.Children.Add(_railHost);

            var div1 = new Border { Background = BrushOf(p.Border, 0.65) };
            Grid.SetColumn(div1, 1);
            g.Children.Add(div1);

            _listHost = new Border { Child = BuildItemList(showRailToggle: false) };
            Grid.SetColumn(_listHost, 2);
            g.Children.Add(_listHost);

            var div2 = new Border { Background = BrushOf(p.Border, 0.65) };
            Grid.SetColumn(div2, 3);
            g.Children.Add(div2);

            _editorHost = new Border { Child = BuildDetailContent(showBackButton: false) };
            Grid.SetColumn(_editorHost, 4);
            g.Children.Add(_editorHost);
            return g;
        }

        if (_currentLayout == WorkspaceColumnLayout.ListAndDetail)
        {
            var col = 0;
            if (_isRailDrawerOpen)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(182) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });

                _railHost = new Border { Child = BuildNavigationRail() };
                Grid.SetColumn(_railHost, col++);
                g.Children.Add(_railHost);

                var rDiv = new Border { Background = BrushOf(p.Border, 0.65) };
                Grid.SetColumn(rDiv, col++);
                g.Children.Add(rDiv);
            }

            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(246) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _listHost = new Border { Child = BuildItemList(showRailToggle: true) };
            Grid.SetColumn(_listHost, col++);
            g.Children.Add(_listHost);

            var lDiv = new Border { Background = BrushOf(p.Border, 0.65) };
            Grid.SetColumn(lDiv, col++);
            g.Children.Add(lDiv);

            _editorHost = new Border { Child = BuildDetailContent(showBackButton: false) };
            Grid.SetColumn(_editorHost, col);
            g.Children.Add(_editorHost);
            return g;
        }

        // SinglePane (< 760px)
        if (_narrowShowsDetail && SelectedNote is not null)
        {
            _editorHost = new Border { Child = BuildDetailContent(showBackButton: true) };
            g.Children.Add(_editorHost);
            return g;
        }

        if (_isRailDrawerOpen)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _railHost = new Border { Child = BuildNavigationRail() };
            Grid.SetColumn(_railHost, 0);
            g.Children.Add(_railHost);

            var div = new Border { Background = BrushOf(p.Border, 0.65) };
            Grid.SetColumn(div, 1);
            g.Children.Add(div);

            _listHost = new Border { Child = BuildItemList(showRailToggle: true) };
            Grid.SetColumn(_listHost, 2);
            g.Children.Add(_listHost);
            return g;
        }

        _listHost = new Border { Child = BuildItemList(showRailToggle: true) };
        g.Children.Add(_listHost);
        return g;
    }

    private UIElement BuildDetailContent(bool showBackButton)
    {
        var p = Palette;
        var inner = SelectedNote is { } active ? BuildEditor(active, ReusedSecretIds) : BuildPortableEmptyEditor();
        if (!showBackButton) return inner;

        var dock = new DockPanel();
        var backBar = new Border
        {
            Background = BrushOf(p.HeaderBackground, 0.9),
            BorderBrush = BrushOf(p.Border, 0.6),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 6, 12, 6)
        };
        var backBtn = MakeBtn("← Back to results", p.AccentSoft, p.Accent, () =>
        {
            _narrowShowsDetail = false;
            RebuildMainContent();
        });
        backBtn.HorizontalAlignment = WpfHorizontalAlignment.Left;
        backBar.Child = backBtn;
        DockPanel.SetDock(backBar, Dock.Top);
        dock.Children.Add(backBar);
        dock.Children.Add(inner);
        return dock;
    }

    private UIElement BuildNavigationRail()
    {
        var p = Palette;
        var canEdit = !_isLocked && !_needsFirstRunSetup && !_isReadOnly;
        var dock = new DockPanel { Background = BrushOf(p.SidebarBackground) };

        var topStack = new StackPanel { Margin = new Thickness(9, 9, 9, 6) };
        var newNoteBtn = SharedVaultUiBuilders.MakeProminentNoteButton(
            "+ New Note",
            EffectiveTheme,
            p,
            () => CreateNewNote(),
            canEdit,
            _isReadOnly ? "Disabled in read-only mode" : "New Note (Ctrl+N)");
        newNoteBtn.Margin = new Thickness(0, 0, 0, 6);
        newNoteBtn.HorizontalAlignment = WpfHorizontalAlignment.Stretch;
        topStack.Children.Add(newNoteBtn);

        var newFolderBtn = SharedVaultUiBuilders.MakeProminentFolderButton(
            "+ Folder",
            p,
            PromptCreateFolder,
            canEdit,
            _isReadOnly ? "Disabled in read-only mode" : "New Folder (Ctrl+Shift+F)");
        newFolderBtn.Margin = new Thickness(0, 0, 0, 6);
        newFolderBtn.HorizontalAlignment = WpfHorizontalAlignment.Stretch;
        topStack.Children.Add(newFolderBtn);

        topStack.Children.Add(new Border { Height = 1, Background = BrushOf(p.Border, 0.55), Margin = new Thickness(0, 2, 0, 4) });
        topStack.Children.Add(BuildRailNavButton("All items", "📥", ActiveNotes.Count, VaultNavigation.All));
        topStack.Children.Add(BuildRailNavButton("Favorites", "📌", ActiveNotes.Count(n => n.IsPinned), VaultNavigation.Favorites));

        var folderHdr = new DockPanel { Margin = new Thickness(2, 8, 2, 4) };
        var addFolderChip = MakeBtn("+ Add", p.AccentSoft, p.Accent, PromptCreateFolder, canEdit, _isReadOnly ? "Disabled in read-only mode" : "New Folder (Ctrl+Shift+F)");
        addFolderChip.Padding = new Thickness(7, 2, 7, 2);
        addFolderChip.MinHeight = 24;
        addFolderChip.MinWidth = 24;
        addFolderChip.FontSize = 10.5;
        addFolderChip.Margin = new Thickness(0);
        DockPanel.SetDock(addFolderChip, Dock.Right);
        folderHdr.Children.Add(addFolderChip);
        folderHdr.Children.Add(new TextBlock
        {
            Text = "Folders",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushOf(p.SecondaryInk),
            VerticalAlignment = VerticalAlignment.Center
        });
        topStack.Children.Add(folderHdr);

        DockPanel.SetDock(topStack, Dock.Top);
        dock.Children.Add(topStack);

        var trashWrap = new StackPanel { Margin = new Thickness(9, 4, 9, 9) };
        trashWrap.Children.Add(new Border { Height = 1, Background = BrushOf(p.Border, 0.5), Margin = new Thickness(0, 0, 0, 5) });
        trashWrap.Children.Add(BuildRailNavButton("Trash", "🗑", TrashedNotes.Count, VaultNavigation.Trash));
        DockPanel.SetDock(trashWrap, Dock.Bottom);
        dock.Children.Add(trashWrap);

        var foldersStack = new StackPanel { Margin = new Thickness(9, 0, 9, 4) };
        var folders = AllFolderNames;
        if (folders.Count == 0)
        {
            if (!_isReadOnly)
            {
                var emptyBtn = MakeBtn("+ Add your first folder", p.AccentSoft, p.Accent, PromptCreateFolder, canEdit);
                emptyBtn.HorizontalAlignment = WpfHorizontalAlignment.Stretch;
                emptyBtn.Margin = new Thickness(0, 4, 0, 4);
                foldersStack.Children.Add(emptyBtn);
            }
            else
            {
                foldersStack.Children.Add(new TextBlock
                {
                    Text = "No folders",
                    FontSize = 11,
                    Foreground = BrushOf(p.SecondaryInk),
                    Margin = new Thickness(6, 4, 6, 4)
                });
            }
        }
        else
        {
            foreach (var folder in folders)
            {
                var folderName = folder;
                var count = ActiveNotes.Count(n => string.Equals(n.NormalizedFolder, folderName, StringComparison.OrdinalIgnoreCase));
                var btn = BuildRailNavButton(folderName, "📁", count, VaultNavigation.ForFolder(folderName));
                var fCtx = new WpfContextMenu();
                AddMenuItem(fCtx, "Open Terminal Shell with Folder Env", () => LaunchPortableFolderTerminal(folderName));
                if (!_isReadOnly)
                {
                    AddMenuItem(fCtx, $"New Note in '{folderName}'", () => CreateNewNote(folderName));
                    AddMenuItem(fCtx, "Rename Folder…", () => RenameFolder(folderName));
                    AddMenuItem(fCtx, "Diff Against Local .env…", () => { if (_isReadOnly) return; _diffFolder = folderName; OpenSmartImportTab(SmartImportTab.EnvDiff); });
                    fCtx.Items.Add(new Separator());
                    AddMenuItem(fCtx, "Export Folder as Markdown (.md)…", () => PromptExportFolder(folderName, FolderExportFormat.Markdown));
                    AddMenuItem(fCtx, "Export Folder as Plain Text (.txt)…", () => PromptExportFolder(folderName, FolderExportFormat.PlainText));
                    AddMenuItem(fCtx, "Export Folder as .env File…", () => PromptExportFolder(folderName, FolderExportFormat.DotEnv));
                    fCtx.Items.Add(new Separator());
                    AddMenuItem(fCtx, "Move Folder to Trash", () =>
                    {
                        if (_isReadOnly) return;
                        var now = DateTimeOffset.UtcNow;
                        foreach (var x in _notes.Where(x => !x.IsTrashed && string.Equals(x.NormalizedFolder, folderName, StringComparison.OrdinalIgnoreCase)))
                        {
                            x.DeletedAt = now; x.IsPinned = false; x.UpdatedAt = now;
                        }
                        if (_navigation == VaultNavigation.ForFolder(folderName)) _navigation = VaultNavigation.All;
                        InvalidateVaultCaches();
                        if (SelectedNote is null || SelectedNote.IsTrashed) _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
                        ScheduleSave();
                        _smartBanner = $"Moved folder '{folderName}' to Trash";
                        RebuildAll();
                    });
                }
                btn.ContextMenu = fCtx;
                foldersStack.Children.Add(btn);
            }
        }

        dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = foldersStack });
        return dock;
    }

    private Border BuildRailNavButton(string title, string icon, int count, VaultNavigation target)
    {
        var p = Palette;
        var selected = _navigation == target;
        var row = new DockPanel();
        if (count > 0)
        {
            var badge = new TextBlock
            {
                Text = count.ToString(),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushOf(selected ? p.Accent : p.SecondaryInk),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            DockPanel.SetDock(badge, Dock.Right);
            row.Children.Add(badge);
        }
        row.Children.Add(new TextBlock
        {
            Text = $"{icon} {title}",
            FontSize = 12,
            FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = BrushOf(selected ? p.Accent : p.PrimaryInk),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });

        var border = new Border
        {
            Background = selected ? BrushOf(p.SelectedCard) : WpfBrushes.Transparent,
            BorderBrush = selected ? BrushOf(p.Border, 0.8) : WpfBrushes.Transparent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 1, 0, 1),
            Cursor = WpfCursors.Hand,
            Child = row
        };
        border.MouseLeftButtonUp += (_, _) =>
        {
            FlushSave();
            _navigation = target;
            _narrowShowsDetail = false;
            if (_currentLayout != WorkspaceColumnLayout.ThreeColumn) _isRailDrawerOpen = false;
            var matches = FilteredNotes;
            if (_selectedNoteId is null || matches.All(n => n.Id != _selectedNoteId))
            {
                _selectedNoteId = matches.FirstOrDefault()?.Id;
            }
            RebuildMainContent();
        };
        return border;
    }

    private UIElement BuildItemList(bool showRailToggle)
    {
        var p = Palette;
        var reused = ReusedSecretIds;
        var filtered = FilteredNotes;
        var canEdit = !_isLocked && !_needsFirstRunSetup && !_isReadOnly;
        var container = new DockPanel { Background = BrushOf(p.WindowBackground, 0.72) };

        var topBlock = new StackPanel();
        var headerBar = new DockPanel { Margin = new Thickness(10, 8, 10, 5) };

        var rightControls = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (IsViewingTrash)
        {
            if (TrashedNotes.Count > 0 && !_isReadOnly)
            {
                var emptyBtn = MakeBtn("Empty Trash", PastelColor.FromHex(0xFCE0E4), PastelColor.FromHex(0x9E1E2E), EmptyTrash, canEdit);
                emptyBtn.MinHeight = 26;
                emptyBtn.Padding = new Thickness(8, 3, 8, 3);
                rightControls.Children.Add(emptyBtn);
            }
        }
        else if (!_isReadOnly)
        {
            var addBtn = SharedVaultUiBuilders.MakeProminentNoteButton("+ Note", EffectiveTheme, p, () => CreateNewNote(), canEdit, $"New Note in {_navigation.DisplayTitle} (Ctrl+N)");
            addBtn.MinHeight = 26;
            addBtn.Padding = new Thickness(8, 3, 8, 3);
            rightControls.Children.Add(addBtn);
        }
        DockPanel.SetDock(rightControls, Dock.Right);
        headerBar.Children.Add(rightControls);

        var leftHeader = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (showRailToggle)
        {
            var railBtn = MakeBtn("☰", _isRailDrawerOpen ? p.AccentSoft : p.IdleCard, _isRailDrawerOpen ? p.Accent : p.PrimaryInk, () =>
            {
                _isRailDrawerOpen = !_isRailDrawerOpen;
                RebuildMainContent();
            }, true, "Toggle Folders & Sections Rail");
            railBtn.MinHeight = 26;
            railBtn.MinWidth = 28;
            railBtn.Padding = new Thickness(6, 2, 6, 2);
            railBtn.Margin = new Thickness(0, 0, 6, 0);
            leftHeader.Children.Add(railBtn);
        }
        leftHeader.Children.Add(new TextBlock
        {
            Text = _navigation.DisplayTitle,
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            Foreground = BrushOf(p.PrimaryInk),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 128,
            VerticalAlignment = VerticalAlignment.Center
        });
        leftHeader.Children.Add(MakePill(filtered.Count.ToString(), p.IdleCard, p.SecondaryInk, mono: true));
        headerBar.Children.Add(leftHeader);
        topBlock.Children.Add(headerBar);

        if (!IsViewingTrash)
        {
            var filterDock = new DockPanel { Margin = new Thickness(10, 0, 10, 7) };

            WpfButton? sortBtn = null;
            sortBtn = MakeBtn($"↕ {_sortOrder.DisplayName()} ▾", p.IdleCard, p.SecondaryInk, () =>
            {
                if (sortBtn is null) return;
                var menu = new WpfContextMenu();
                foreach (var order in Enum.GetValues<NoteListSortOrder>())
                {
                    var opt = order;
                    AddMenuItem(menu, (_sortOrder == opt ? "✓ " : "   ") + opt.DisplayName(), () =>
                    {
                        _sortOrder = opt;
                        RebuildMainContent();
                    });
                }
                menu.PlacementTarget = sortBtn;
                menu.IsOpen = true;
            }, true, "Sort items");
            sortBtn.MinHeight = 24;
            sortBtn.Padding = new Thickness(7, 2, 7, 2);
            sortBtn.FontSize = 10.5;
            sortBtn.Margin = new Thickness(4, 0, 0, 0);
            DockPanel.SetDock(sortBtn, Dock.Right);
            filterDock.Children.Add(sortBtn);

            var chips = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var f in Enum.GetValues<NoteListFilter>())
            {
                var opt = f;
                var active = _listFilter == opt;
                var chip = MakeBtn(
                    opt.DisplayName(),
                    active ? p.AccentSoft : p.IdleCard,
                    active ? p.Accent : p.SecondaryInk,
                    () =>
                    {
                        _listFilter = opt;
                        var m = FilteredNotes;
                        if (_selectedNoteId is null || m.All(n => n.Id != _selectedNoteId))
                        {
                            _selectedNoteId = m.FirstOrDefault()?.Id;
                        }
                        RebuildMainContent();
                    });
                chip.MinHeight = 24;
                chip.MinWidth = 24;
                chip.Padding = new Thickness(6.5, 2, 6.5, 2);
                chip.FontSize = 10;
                chip.Margin = new Thickness(0, 0, 3, 2);
                chips.Children.Add(chip);
            }
            filterDock.Children.Add(chips);
            topBlock.Children.Add(filterDock);
        }

        topBlock.Children.Add(new Border { Height = 1, Background = BrushOf(p.Border, 0.5) });
        DockPanel.SetDock(topBlock, Dock.Top);
        container.Children.Add(topBlock);

        var sideStack = new StackPanel { Margin = new Thickness(9) };
        if (filtered.Count == 0)
        {
            var empty = new StackPanel { Margin = new Thickness(8, 28, 8, 12), HorizontalAlignment = WpfHorizontalAlignment.Center };
            empty.Children.Add(new TextBlock
            {
                Text = IsViewingTrash
                    ? "Trash is empty"
                    : (!string.IsNullOrWhiteSpace(_searchQuery) || _listFilter != NoteListFilter.All ? "No matching items" : "No items yet"),
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                Foreground = BrushOf(p.PrimaryInk),
                HorizontalAlignment = WpfHorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4)
            });
            empty.Children.Add(new TextBlock
            {
                Text = IsViewingTrash
                    ? "Deleted notes stay here for 30 days."
                    : (!string.IsNullOrWhiteSpace(_searchQuery) || _listFilter != NoteListFilter.All
                        ? "Try clearing your search or filter chip."
                        : (_isReadOnly ? "This section has no notes." : "Create a note or organize with a folder.")),
                FontSize = 11.2,
                Foreground = BrushOf(p.SecondaryInk),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 10)
            });
            if (!string.IsNullOrWhiteSpace(_searchQuery) || _listFilter != NoteListFilter.All)
            {
                var resetBtn = MakeBtn("Clear search & filter", p.AccentSoft, p.Accent, () =>
                {
                    _searchQuery = string.Empty;
                    _listFilter = NoteListFilter.All;
                    _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
                    RebuildAll();
                });
                resetBtn.HorizontalAlignment = WpfHorizontalAlignment.Center;
                empty.Children.Add(resetBtn);
            }
            else if (!IsViewingTrash && canEdit)
            {
                var ctaBtn = SharedVaultUiBuilders.MakeProminentNoteButton("+ New Note", EffectiveTheme, p, () => CreateNewNote(), true);
                ctaBtn.HorizontalAlignment = WpfHorizontalAlignment.Center;
                empty.Children.Add(ctaBtn);
            }
            sideStack.Children.Add(empty);
        }
        else
        {
            var showFolderChip = _navigation.Kind != VaultNavigationKind.Folder;
            foreach (var n in filtered)
            {
                var current = n;
                var card = SharedVaultUiBuilders.BuildRichNoteCard(
                    current,
                    selected: current.Id == _selectedNoteId,
                    showFolderChip: showFolderChip,
                    reusedSet: reused,
                    theme: EffectiveTheme,
                    p: p,
                    uiFont: UiFont,
                    monoFont: MonoFont,
                    onSelect: () =>
                    {
                        FlushSave();
                        _selectedNoteId = current.Id;
                        _narrowShowsDetail = true;
                        _revealedSecretIds.Clear();
                        RebuildMainContent();
                    },
                    contextMenu: BuildNoteExportContextMenu(current));
                sideStack.Children.Add(card);
            }
        }

        container.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = sideStack });
        return container;
    }

    private UIElement BuildPortableEmptyEditor()
    {
        var p = Palette;
        var s = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = WpfHorizontalAlignment.Center
        };
        var logo = new NookLogoControl(52) { HorizontalAlignment = WpfHorizontalAlignment.Center };
        logo.Update(p);
        s.Children.Add(logo);
        s.Children.Add(new TextBlock
        {
            Text = "No note selected",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushOf(p.PrimaryInk),
            Margin = new Thickness(0, 10, 0, 10),
            HorizontalAlignment = WpfHorizontalAlignment.Center
        });
        if (!_isReadOnly)
        {
            var canEdit = !_isLocked && !_needsFirstRunSetup && !_isReadOnly;
            var ctaRow = new StackPanel
            {
                Orientation = WpfOrientation.Horizontal,
                HorizontalAlignment = WpfHorizontalAlignment.Center
            };
            ctaRow.Children.Add(SharedVaultUiBuilders.MakeProminentNoteButton(
                "+ New Note",
                EffectiveTheme,
                p,
                () => CreateNewNote(),
                canEdit,
                "New Note (Ctrl+N)"));
            ctaRow.Children.Add(SharedVaultUiBuilders.MakeProminentFolderButton(
                "+ New Folder",
                p,
                PromptCreateFolder,
                canEdit,
                "New Folder (Ctrl+Shift+F)"));
            s.Children.Add(ctaRow);
        }
        return new Border { Background = BrushOf(p.EditorBackground), Child = s };
    }

    private WpfContextMenu BuildNoteExportContextMenu(NoteItem note)
    {
        if (_isReadOnly)
        {
            var menu = new WpfContextMenu();
            AddMenuItem(menu, "Copy as Markdown", () => CopyNoteExport(note, NoteExportFormat.Markdown, false));
            AddMenuItem(menu, "Copy as Plain Text", () => CopyNoteExport(note, NoteExportFormat.PlainText, false));
            return menu;
        }
        return SharedVaultUiBuilders.BuildNoteExportContextMenu(
            note,
            (n, fmt, redact) => PromptExportNote(n, fmt, redact),
            (n, fmt, redact) => CopyNoteExport(n, fmt, redact));
    }

    private void PromptExportNote(NoteItem note, NoteExportFormat format, bool redactSecrets = false)
    {
        if (_isReadOnly)
        {
            _vaultError = "File export is disabled in read-only mode.";
            RebuildFooter();
            return;
        }
        var filter = format == NoteExportFormat.Markdown
            ? "Markdown (*.md)|*.md|Plain Text (*.txt)|*.txt|All Files (*.*)|*.*"
            : "Plain Text (*.txt)|*.txt|Markdown (*.md)|*.md|All Files (*.*)|*.*";
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = $"Export Note as {format.DisplayName()}",
            FileName = NoteExporter.SuggestedFilename(note, format, redactSecrets),
            Filter = filter,
            DefaultExt = $".{format.FileExtension()}"
        };
        _isPresentingDialog = true;
        var ok = dlg.ShowDialog(this) == true;
        _isPresentingDialog = false;
        if (!ok) return;

        try
        {
            var content = NoteExporter.Render(note, format, redactSecrets);
            File.WriteAllText(dlg.FileName, content, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            var suffix = redactSecrets ? " (redacted)" : string.Empty;
            _smartBanner = $"Exported \"{Path.GetFileName(dlg.FileName)}\"{suffix}";
            _vaultError = null;
            RebuildFooter();
        }
        catch (Exception ex)
        {
            _vaultError = $"Export failed: {ex.Message}";
            RebuildFooter();
        }
    }

    private void CopyNoteExport(NoteItem note, NoteExportFormat format, bool redactSecrets = false)
    {
        var content = NoteExporter.Render(note, format, redactSecrets);
        var hasSensitive = !redactSecrets && note.Secrets.Any(s => s.IsMaskedByDefault && !string.IsNullOrWhiteSpace(s.Value));
        _clipboard.CopySecret(
            content,
            $"{note.Title} (.{format.FileExtension()})",
            hasSensitive ? _settings.ClipboardClear : ClipboardClearDuration.Off);
    }

    private UIElement BuildEditor(NoteItem note, HashSet<Guid> reused)
    {
        _liveTotpBindings.Clear();
        var p = Palette;
        var stack = new StackPanel { Margin = new Thickness(16, 12, 16, 16) };

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var rightBtns = new StackPanel { Orientation = WpfOrientation.Horizontal };
        DockPanel.SetDock(rightBtns, Dock.Right);
        rightBtns.Children.Add(MakeBtn(_isPreviewMode ? "✎ Edit" : "☑ Preview", _isPreviewMode ? p.AccentSoft : p.IdleCard, _isPreviewMode ? p.Accent : p.SecondaryInk, () => { _isPreviewMode = !_isPreviewMode; RebuildMainContent(); }, true, "Toggle Markdown Preview & Interactive Checklists"));
        if (AutoTypeSequenceParser.BuildLoginSteps(note) is { Count: > 0 })
        {
            rightBtns.Children.Add(MakeBtn("⌨ Auto-Type", p.AccentSoft, p.Accent, AutoTypeUnavailable, true, WindowsAutoTypeService.DisabledMessage));
            rightBtns.Children.Add(MakeBtn("⚙", p.IdleCard, p.SecondaryInk, () =>
            {
                if (_isReadOnly) return;
                _isPresentingDialog = true;
                var edited = WindowsPromptHelper.PromptText(this, "Custom Auto-Type Sequence", "Tokens: {USERNAME}, {PASSWORD}, {TOTP}, {SECRET:label}, {TAB}, {ENTER}, {DELAY 500}:", note.AutoTypeSequence ?? AutoTypeSequenceParser.DefaultLoginTemplate);
                _isPresentingDialog = false;
                if (edited is null) return;
                note.AutoTypeSequence = string.IsNullOrWhiteSpace(edited) ? null : edited.Trim();
                note.UpdatedAt = DateTimeOffset.UtcNow;
                FlushSave();
                RebuildMainContent();
            }, !_isReadOnly, "Configure custom Auto-Type sequence"));
        }
        if (WindowsTerminalLauncher.InferSshTarget(note) is not null || note.NormalizedFolder is not null)
        {
            rightBtns.Children.Add(MakeBtn(">_", p.IdleCard, p.SecondaryInk, () =>
            {
                if (WindowsTerminalLauncher.InferSshTarget(note) is { } target)
                {
                    var started = WindowsTerminalLauncher.LaunchSsh(target);
                    _smartBanner = started ? "SSH process started" : null;
                    _vaultError = started ? null : "Could not start SSH. Check that Windows OpenSSH is installed.";
                }
                else if (note.NormalizedFolder is { } fn) LaunchPortableFolderTerminal(fn);
                RebuildFooter();
            }, true, "Launch SSH or Portable Terminal shell"));
        }
        if (note.Revisions.Count > 0)
        {
            WpfButton? revBtn = null;
            revBtn = MakeBtn($"🕒 {note.Revisions.Count}", p.IdleCard, p.SecondaryInk, () =>
            {
                if (_isReadOnly || revBtn is null) return;
                var menu = new WpfContextMenu();
                foreach (var rev in note.Revisions)
                {
                    var snap = rev;
                    AddMenuItem(menu, $"Restore: {snap.SavedAt.ToLocalTime():MMM d HH:mm} — {snap.Title}", () =>
                    {
                        if (_isReadOnly) return;
                        note.RestoreRevision(snap);
                        CaptureNoteBaselines();
                        FlushSave();
                        _smartBanner = "Restored previous note revision";
                        RebuildAll();
                    });
                }
                menu.PlacementTarget = revBtn;
                menu.IsOpen = true;
            }, !_isReadOnly, "View & restore note revision history");
            rightBtns.Children.Add(revBtn);
        }
        rightBtns.Children.Add(MakeBtn("📎", note.Attachments.Count > 0 ? p.AccentSoft : p.IdleCard, note.Attachments.Count > 0 ? p.Accent : p.SecondaryInk, () => PromptAttachFileToNote(note), !_isReadOnly, "Attach encrypted file or certificate (max 5 MB)"));
        rightBtns.Children.Add(MakeBtn(note.Mode == NoteMode.Basic ? "Mode: Basic" : "✨ Credential Paste", p.AccentSoft, p.Accent, () =>
        {
            if (_isReadOnly) return;
            note.Mode = note.Mode == NoteMode.Basic ? NoteMode.CredentialPaste : NoteMode.Basic;
            ScheduleSave();
            RebuildMainContent();
        }, !_isReadOnly));
        WpfButton? exportBtn = null;
        exportBtn = MakeBtn("⤴ Export ▾", p.IdleCard, p.SecondaryInk, () =>
        {
            if (exportBtn is null) return;
            var menu = BuildNoteExportContextMenu(note);
            menu.PlacementTarget = exportBtn;
            menu.IsOpen = true;
        }, true, _isReadOnly ? "Copy this note as Markdown or Plain Text (file export disabled in read-only mode)" : "Export this note as Markdown (.md) or Plain Text (.txt)");
        rightBtns.Children.Add(exportBtn);
        rightBtns.Children.Add(MakeBtn("📷 QR 2FA", p.IdleCard, p.Accent, () => ImportQr2FaIntoNote(note), !_isReadOnly, "Decode otpauth:// QR code from clipboard image, image file, or live screen"));
        rightBtns.Children.Add(MakeBtn("+ 2FA", p.IdleCard, p.SecondaryInk, () =>
        {
            if (_isReadOnly) return;
            var e = new SecretEntry { Label = "2FA (TOTP)", IsMaskedByDefault = true };
            _revealedSecretIds.Add(e.Id);
            note.Secrets.Add(e);
            ScheduleSave();
            RebuildMainContent();
        }, !_isReadOnly));
        rightBtns.Children.Add(MakeBtn("+ Secret", p.AccentSoft, p.Accent, () =>
        {
            if (_isReadOnly) return;
            var e = new SecretEntry { Label = "Secret", IsMaskedByDefault = true };
            _revealedSecretIds.Add(e.Id);
            note.Secrets.Add(e);
            ScheduleSave();
            RebuildMainContent();
        }, !_isReadOnly));
        rightBtns.Children.Add(MakeBtn("🗑", p.IdleCard, p.SecondaryInk, () =>
        {
            if (_isReadOnly) return;
            if (note.IsTrashed)
            {
                if (!_purgedNoteIds.Contains(note.Id)) _purgedNoteIds.Add(note.Id);
                _notes.RemoveAll(x => x.Id == note.Id);
                _smartBanner = $"Permanently deleted \"{note.Title}\"";
            }
            else
            {
                note.DeletedAt = DateTimeOffset.UtcNow;
                note.IsPinned = false;
                note.UpdatedAt = DateTimeOffset.UtcNow;
                _smartBanner = $"Moved \"{note.Title}\" to Trash (30-day recovery)";
            }
            _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
            ScheduleSave();
            RebuildAll();
        }, !_isReadOnly));
        header.Children.Add(rightBtns);

        var titleBox = new WpfTextBox { IsReadOnly = _isReadOnly, Text = note.Title, FontSize = 15, FontWeight = FontWeights.SemiBold, BorderThickness = new Thickness(0), Background = WpfBrushes.Transparent, Foreground = BrushOf(p.PrimaryInk) };
        titleBox.TextChanged += (_, _) => { if (_isReadOnly) return; note.Title = titleBox.Text; note.UpdatedAt = DateTimeOffset.UtcNow; ScheduleSave(); };
        header.Children.Add(titleBox);
        stack.Children.Add(header);

        if (note.IsTrashed)
        {
            var tbDock = new DockPanel();
            var tbBtns = new StackPanel { Orientation = WpfOrientation.Horizontal };
            tbBtns.Children.Add(MakeBtn("Restore Note", p.AccentSoft, p.Accent, () => { if (_isReadOnly) return; note.DeletedAt = null; note.UpdatedAt = DateTimeOffset.UtcNow; FlushSave(); _smartBanner = $"Restored \"{note.Title}\""; RebuildAll(); }, !_isReadOnly));
            tbBtns.Children.Add(MakeBtn("Delete Forever", p.IdleCard, PastelColor.FromHex(0xB82638), () => { if (_isReadOnly) return; if (!_purgedNoteIds.Contains(note.Id)) _purgedNoteIds.Add(note.Id); _notes.RemoveAll(x => x.Id == note.Id); _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id; FlushSave(); RebuildAll(); }, !_isReadOnly));
            DockPanel.SetDock(tbBtns, Dock.Right);
            tbDock.Children.Add(tbBtns);
            tbDock.Children.Add(new TextBlock { Text = "🗑 In Trash (auto-purged after 30 days)", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(PastelColor.FromHex(0x9E2030)), VerticalAlignment = VerticalAlignment.Center });
            stack.Children.Add(new Border { Background = BrushOf(PastelColor.FromHex(0xFCE0E4)), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 0, 8), Child = tbDock });
        }

        if (_isPreviewMode)
        {
            stack.Children.Add(BuildMarkdownPreviewBox(note));
        }
        else
        {
            var bodyBox = new WpfTextBox
            {
                Text = note.Body,
                IsReadOnly = _isReadOnly,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = note.Secrets.Count == 0 ? 180 : 75,
                MaxHeight = 230,
                FontFamily = note.Mode == NoteMode.CredentialPaste ? MonoFont : UiFont,
                Padding = new Thickness(8),
                Background = BrushOf(p.SecretRowBackground, 0.78),
                BorderBrush = BrushOf(p.Border),
                Foreground = BrushOf(p.PrimaryInk),
                Margin = new Thickness(0, 0, 0, 10)
            };
            bodyBox.TextChanged += (_, _) =>
            {
                if (_isReadOnly) return;
                var prev = note.Body.Length;
                note.Body = bodyBox.Text;
                note.UpdatedAt = DateTimeOffset.UtcNow;
                ScheduleSave();
                if (note.Mode == NoteMode.CredentialPaste && bodyBox.Text.Length - prev >= 10 && SmartVaultParser.LooksLikeAutoSortable(bodyBox.Text, 2))
                {
                    var folder = string.IsNullOrWhiteSpace(note.Title) || note.Title == "New Note" ? "Imported" : note.Title.Trim();
                    var parsed = SmartVaultParser.Parse(bodyBox.Text, folder);
                    if (parsed.Notes.Count > 0)
                    {
                        _notes.RemoveAll(x => x.Id == note.Id);
                        _notes.InsertRange(0, parsed.Notes);
                        _selectedNoteId = parsed.Notes[0].Id;
                        _smartBanner = $"Sorted {parsed.Notes.Count} notes into '{parsed.FolderName}'";
                        FlushSave();
                        RebuildAll();
                    }
                }
            };
            stack.Children.Add(bodyBox);
        }

        if (note.Attachments.Count > 0)
        {
            stack.Children.Add(BuildAttachmentsPanel(note));
        }

        foreach (var entry in note.Secrets.ToList())
        {
            var rev = !entry.IsMaskedByDefault || _revealedSecretIds.Contains(entry.Id);
            var snap = !rev ? TotpGenerator.SnapshotFor(entry) : null;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };

            var rBtns = new StackPanel { Orientation = WpfOrientation.Horizontal };
            DockPanel.SetDock(rBtns, Dock.Right);
            if (DevCryptoToolkit.InspectJwt(entry.Value) is { } jwtInfo)
            {
                var exp = jwtInfo.IsExpired();
                rBtns.Children.Add(MakeBtn(exp ? "JWT!" : "JWT", exp ? PastelColor.FromHex(0xFCE0E4) : p.AccentSoft, exp ? PastelColor.FromHex(0xB82638) : p.Accent, () =>
                {
                    _isPresentingDialog = true;
                    WindowsPromptHelper.ShowJwtInspectorDialog(this, jwtInfo, entry.Label);
                    _isPresentingDialog = false;
                }, true, $"Inspect JWT claims locally ({jwtInfo.Algorithm} · {jwtInfo.ExpirySummary()})"));
            }
            if (reused.Contains(entry.Id)) rBtns.Children.Add(MakePill("Reused", PastelColor.FromHex(0xEFE0FA), PastelColor.FromHex(0x8842A8)));
            rBtns.Children.Add(MakeBtn("⌨", p.IdleCard, p.Accent, AutoTypeUnavailable,
                !string.IsNullOrEmpty(entry.Value), WindowsAutoTypeService.DisabledMessage));
            rBtns.Children.Add(MakeBtn("🎲", p.IdleCard, p.SecondaryInk, () =>
            {
                if (_isReadOnly) return;
                var old = entry.Value;
                entry.Value = VaultStore.GenerateMemorablePassphrase();
                entry.RecordRotation(old);
                _revealedSecretIds.Add(entry.Id);
                FlushSave();
                RebuildMainContent();
            }, !_isReadOnly, "Generate memorable Diceware passphrase"));
            rBtns.Children.Add(MakeBtn("✨", p.IdleCard, p.SecondaryInk, () =>
            {
                if (_isReadOnly) return;
                var old = entry.Value;
                entry.Value = VaultStore.GenerateRandomSecret(24, true);
                entry.RecordRotation(old);
                _revealedSecretIds.Add(entry.Id);
                FlushSave();
                RebuildMainContent();
            }, !_isReadOnly, "Generate 24-char random secret"));
            rBtns.Children.Add(MakeBtn(rev ? "🙈" : "👁", p.IdleCard, p.SecondaryInk, () =>
            {
                if (!_revealedSecretIds.Add(entry.Id)) _revealedSecretIds.Remove(entry.Id);
                RebuildMainContent();
            }));
            rBtns.Children.Add(MakeBtn(snap is not null ? "Copy 2FA" : "Copy", p.AccentSoft, p.PrimaryInk, () => CopySecretEntry(entry)));
            rBtns.Children.Add(MakeBtn("✕", p.IdleCard, p.SecondaryInk, () => { if (_isReadOnly) return; note.Secrets.Remove(entry); ScheduleSave(); RebuildMainContent(); }, !_isReadOnly));
            row.Children.Add(rBtns);

            var lbl = new WpfTextBox { IsReadOnly = _isReadOnly, Text = entry.Label, Width = 148, FontFamily = MonoFont, FontSize = 11.5, BorderThickness = new Thickness(0), Background = WpfBrushes.Transparent, Foreground = BrushOf(p.SecondaryInk) };
            lbl.TextChanged += (_, _) => { if (_isReadOnly) return; entry.Label = lbl.Text; ScheduleSave(); };
            DockPanel.SetDock(lbl, Dock.Left);
            row.Children.Add(lbl);

            if (rev)
            {
                var val = new WpfTextBox { IsReadOnly = _isReadOnly, Text = entry.Value, FontFamily = MonoFont, FontSize = 12.5, BorderThickness = new Thickness(0), Background = WpfBrushes.Transparent, Foreground = BrushOf(p.PrimaryInk) };
                val.TextChanged += (_, _) => { if (_isReadOnly) return; entry.Value = val.Text; ScheduleSave(); };
                row.Children.Add(val);
            }
            else
            {
                var display = snap is { } ts ? $"⏱ {ts.FormattedCode} ({ts.SecondsRemaining}s)" : (string.IsNullOrEmpty(entry.Value) ? "Empty" : "••••••••••••");
                var tb = new TextBlock { Text = display, FontFamily = MonoFont, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.PrimaryInk), VerticalAlignment = VerticalAlignment.Center, Cursor = WpfCursors.Hand };
                if (snap is not null) _liveTotpBindings.Add((entry, tb));
                tb.MouseLeftButtonUp += (_, _) => CopySecretEntry(entry);
                row.Children.Add(tb);
            }

            stack.Children.Add(new Border
            {
                Background = BrushOf(p.SecretRowBackground),
                BorderBrush = BrushOf(p.Border, 0.75),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(8, 5, 8, 5),
                Child = row
            });
        }

        return new Border
        {
            Background = BrushOf(p.EditorBackground),
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = stack }
        };
    }

    private void EmptyTrash()
    {
        if (_isReadOnly) return;
        var count = TrashedNotes.Count;
        if (count == 0) return;
        foreach (var id in _notes.Where(n => n.IsTrashed).Select(n => n.Id))
        {
            if (!_purgedNoteIds.Contains(id)) _purgedNoteIds.Add(id);
        }
        _notes.RemoveAll(n => n.IsTrashed);
        _navigation = VaultNavigation.All;
        _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
        FlushSave();
        _smartBanner = $"Permanently emptied {count} trashed note(s)";
        RebuildAll();
    }

    private UIElement BuildMarkdownPreviewBox(NoteItem note) =>
        SharedVaultUiBuilders.BuildMarkdownPreviewBox(
            note,
            Palette,
            MonoFont,
            isReadOnly: _isReadOnly,
            onToggleChecklist: lineIdx =>
            {
                if (_isReadOnly) return;
                note.Body = MarkdownNoteRenderer.ToggleChecklistItem(note.Body, lineIdx);
                note.UpdatedAt = DateTimeOffset.UtcNow;
                FlushSave();
                RebuildMainContent();
            },
            onCopyCode: (codeText, lang) => _clipboard.CopySecret(codeText, lang, _settings.ClipboardClear),
            outerMargin: new Thickness(0, 0, 0, 10));

    private UIElement BuildAttachmentsPanel(NoteItem note) =>
        SharedVaultUiBuilders.BuildAttachmentsPanel(
            note,
            Palette,
            isReadOnly: _isReadOnly,
            onSaveAttachment: file =>
            {
                if (_isReadOnly)
                {
                    _vaultError = "Saving attachments to disk is disabled in read-only mode.";
                    RebuildFooter();
                    return;
                }
                var bytes = file.DecodedBytes();
                if (bytes is null) return;
                var dlg = new Microsoft.Win32.SaveFileDialog { Title = "Save Decrypted Attachment", FileName = file.Filename };
                _isPresentingDialog = true;
                var ok = dlg.ShowDialog(this) == true;
                _isPresentingDialog = false;
                if (!ok) return;
                try
                {
                    File.WriteAllBytes(dlg.FileName, bytes);
                    _smartBanner = $"Saved \"{Path.GetFileName(dlg.FileName)}\"";
                    _vaultError = null;
                }
                catch (Exception ex) { _vaultError = $"Attachment save failed: {ex.Message}"; }
                RebuildFooter();
            },
            onRemoveAttachment: file =>
            {
                if (_isReadOnly) return;
                note.Attachments.RemoveAll(a => a.Id == file.Id);
                note.UpdatedAt = DateTimeOffset.UtcNow;
                FlushSave();
                RebuildMainContent();
            },
            showSha256: false);

    private void PromptAttachFileToNote(NoteItem note)
    {
        if (_isReadOnly) return;
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Attach Encrypted File or Certificate (max 5 MB)", Multiselect = true };
        _isPresentingDialog = true;
        var ok = dlg.ShowDialog(this) == true;
        _isPresentingDialog = false;
        if (!ok) return;
        var added = 0;
        foreach (var path in dlg.FileNames)
        {
            try { note.Attachments.Add(NoteAttachment.Create(Path.GetFileName(path), File.ReadAllBytes(path))); added++; }
            catch (Exception ex) { _vaultError = ex.Message; }
        }
        if (added > 0) { note.UpdatedAt = DateTimeOffset.UtcNow; FlushSave(); _smartBanner = $"🔒 Encrypted & attached {added} file(s)"; }
        RebuildAll();
    }

    private void PromptExportFolder(string folder, FolderExportFormat format)
    {
        if (_isReadOnly)
        {
            _vaultError = "Folder export is disabled in read-only mode.";
            RebuildFooter();
            return;
        }
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = $"Export Folder '{folder}' ({format.DisplayName()})", FileName = NoteExporter.SuggestedFolderFilename(folder, format), Filter = $"{format.DisplayName()}|*.{format.FileExtension()}|All Files (*.*)|*.*" };
        _isPresentingDialog = true;
        var ok = dlg.ShowDialog(this) == true;
        _isPresentingDialog = false;
        if (!ok) return;
        try
        {
            File.WriteAllText(dlg.FileName, NoteExporter.RenderFolderBundle(ActiveNotes, folder, format), new System.Text.UTF8Encoding(false));
            _smartBanner = $"Exported folder '{folder}' → {Path.GetFileName(dlg.FileName)}";
            _vaultError = null;
        }
        catch (Exception ex) { _vaultError = $"Folder export failed: {ex.Message}"; }
        RebuildFooter();
    }

    private void LaunchPortableFolderTerminal(string folder)
    {
        _smartBanner = null;
        _vaultError = WindowsTerminalLauncher.FolderDisabledMessage;
        RebuildFooter();
    }

    private void PromptEmergencyRecoverySheet()
    {
        if (_isReadOnly)
        {
            _vaultError = "Emergency Recovery Sheet export is disabled in read-only mode.";
            RebuildFooter();
            return;
        }
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = "Save Printable Emergency Recovery Sheet (HTML + QR)", FileName = "Nook-Emergency-Recovery-Sheet.html", Filter = "HTML Document (*.html)|*.html" };
        _isPresentingDialog = true;
        var ok = dlg.ShowDialog(this) == true;
        _isPresentingDialog = false;
        if (!ok) return;
        try
        {
            var html = NoteExporter.RenderEmergencyRecoverySheetHtml(new VaultDocument { Notes = ActiveNotes, QuickLaunchItems = _quickLaunchItems }, _sessionKey?.Header, _vaultStore.VaultPath, _selectedKeyfileBytes, includeTotpQrCodes: true);
            File.WriteAllText(dlg.FileName, html, new System.Text.UTF8Encoding(false));
            try { Process.Start(new ProcessStartInfo { FileName = dlg.FileName, UseShellExecute = true }); } catch { }
            _smartBanner = $"🖨 Saved Emergency Recovery Sheet ({Path.GetFileName(dlg.FileName)})";
            _vaultError = null;
        }
        catch (Exception ex) { _vaultError = $"Recovery sheet export failed: {ex.Message}"; }
        RebuildFooter();
    }

    private void GenerateSshKeyNote(string? folder)
    {
        if (_isReadOnly) return;
        var note = DevCryptoToolkit.MakeSshKeyNote("Ed25519 SSH Key", folder, $"nook-{_settings.EnsureActiveProfile().Name.ToLowerInvariant()}");
        _notes.Insert(0, note);
        _navigation = string.IsNullOrWhiteSpace(folder) ? VaultNavigation.All : VaultNavigation.ForFolder(folder);
        _selectedNoteId = note.Id;
        _overlay = OverlayMode.None;
        CaptureNoteBaselines();
        FlushSave();
        _smartBanner = $"🔑 Generated Ed25519 SSH key ({note.Secrets[0].Value})";
        RebuildAll();
    }

}
