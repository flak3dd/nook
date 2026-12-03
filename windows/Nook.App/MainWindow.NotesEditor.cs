using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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

namespace Nook.App;

internal sealed partial class MainWindow : Window
{

    // MARK: - Responsive 3-Column Workspace (Navigation Rail | Item List | Detail)

    private UIElement BuildWorkspaceCanvas()
    {
        var p = Palette;
        var effectiveWidth = ActualWidth > 0 ? ActualWidth : Width;
        _currentLayout = WorkspaceColumnLayoutHelper.ForWidth(effectiveWidth);
        var split = new Grid();

        if (_currentLayout == WorkspaceColumnLayout.ThreeColumn)
        {
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(258) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _railHost = new Border { Child = BuildNavigationRail() };
            Grid.SetColumn(_railHost, 0);
            split.Children.Add(_railHost);

            var div1 = new Border { Background = BrushOf(p.Border, 0.65) };
            Grid.SetColumn(div1, 1);
            split.Children.Add(div1);

            _listHost = new Border { Child = BuildItemList(showRailToggle: false) };
            Grid.SetColumn(_listHost, 2);
            split.Children.Add(_listHost);

            var div2 = new Border { Background = BrushOf(p.Border, 0.65) };
            Grid.SetColumn(div2, 3);
            split.Children.Add(div2);

            _editorHost = new Border { Child = BuildDetailContent(showBackButton: false) };
            Grid.SetColumn(_editorHost, 4);
            split.Children.Add(_editorHost);
            return split;
        }

        if (_currentLayout == WorkspaceColumnLayout.ListAndDetail)
        {
            var col = 0;
            if (_isRailDrawerOpen)
            {
                split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(182) });
                split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
                _railHost = new Border { Child = BuildNavigationRail() };
                Grid.SetColumn(_railHost, col++);
                split.Children.Add(_railHost);

                var railDiv = new Border { Background = BrushOf(p.Border, 0.65) };
                Grid.SetColumn(railDiv, col++);
                split.Children.Add(railDiv);
            }

            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(246) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _listHost = new Border { Child = BuildItemList(showRailToggle: true) };
            Grid.SetColumn(_listHost, col++);
            split.Children.Add(_listHost);

            var listDiv = new Border { Background = BrushOf(p.Border, 0.65) };
            Grid.SetColumn(listDiv, col++);
            split.Children.Add(listDiv);

            _editorHost = new Border { Child = BuildDetailContent(showBackButton: false) };
            Grid.SetColumn(_editorHost, col);
            split.Children.Add(_editorHost);
            return split;
        }

        // SinglePane (< 760px): switch cleanly between Results List (with optional collapsible rail) and Detail with Back button.
        if (_narrowShowsDetail && SelectedNote is not null)
        {
            _editorHost = new Border { Child = BuildDetailContent(showBackButton: true) };
            split.Children.Add(_editorHost);
            return split;
        }

        if (_isRailDrawerOpen)
        {
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _railHost = new Border { Child = BuildNavigationRail() };
            Grid.SetColumn(_railHost, 0);
            split.Children.Add(_railHost);

            var div = new Border { Background = BrushOf(p.Border, 0.65) };
            Grid.SetColumn(div, 1);
            split.Children.Add(div);

            _listHost = new Border { Child = BuildItemList(showRailToggle: true) };
            Grid.SetColumn(_listHost, 2);
            split.Children.Add(_listHost);
            return split;
        }

        _listHost = new Border { Child = BuildItemList(showRailToggle: true) };
        split.Children.Add(_listHost);
        return split;
    }

    private UIElement BuildDetailContent(bool showBackButton)
    {
        var p = Palette;
        var inner = SelectedNote is { } note ? BuildNoteEditor(note) : BuildEmptyEditor();
        if (!showBackButton) return inner;

        var dock = new DockPanel();
        var backBar = new Border
        {
            Background = BrushOf(p.HeaderBackground, 0.9),
            BorderBrush = BrushOf(p.Border, 0.6),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 6, 12, 6)
        };
        var backBtn = MakePillButton("← Back to results", p.AccentSoft, p.Accent, () =>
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
        var canAccessVault = !_isLocked && !MustConcealVault;
        var dock = new DockPanel { Background = BrushOf(p.SidebarBackground) };

        // Pinned top CTAs
        var topStack = new StackPanel { Margin = new Thickness(9, 9, 9, 6) };
        var newNoteBtn = SharedVaultUiBuilders.MakeProminentNoteButton(
            "+ New Note",
            EffectiveTheme,
            p,
            () => { _overlay = OverlayMode.None; CreateNewNote(); },
            canAccessVault,
            "New Note (Ctrl+N)");
        newNoteBtn.Margin = new Thickness(0, 0, 0, 6);
        newNoteBtn.HorizontalAlignment = WpfHorizontalAlignment.Stretch;
        topStack.Children.Add(newNoteBtn);

        var newFolderBtn = SharedVaultUiBuilders.MakeProminentFolderButton(
            "+ Folder",
            p,
            PromptCreateFolder,
            canAccessVault,
            "New Folder (Ctrl+Shift+F)");
        newFolderBtn.Margin = new Thickness(0, 0, 0, 6);
        newFolderBtn.HorizontalAlignment = WpfHorizontalAlignment.Stretch;
        topStack.Children.Add(newFolderBtn);

        topStack.Children.Add(new Border { Height = 1, Background = BrushOf(p.Border, 0.55), Margin = new Thickness(0, 2, 0, 4) });
        topStack.Children.Add(BuildRailNavButton("All items", "📥", ActiveNotes.Count, VaultNavigation.All));
        topStack.Children.Add(BuildRailNavButton("Favorites", "📌", ActiveNotes.Count(n => n.IsPinned), VaultNavigation.Favorites));

        // Folders header with inline + Add button
        var folderHdr = new DockPanel { Margin = new Thickness(2, 8, 2, 4) };
        var addFolderChip = MakePillButton("+ Add", p.AccentSoft, p.Accent, PromptCreateFolder);
        addFolderChip.IsEnabled = canAccessVault;
        addFolderChip.Padding = new Thickness(7, 2, 7, 2);
        addFolderChip.FontSize = 10.5;
        addFolderChip.Margin = new Thickness(0);
        addFolderChip.ToolTip = "New Folder (Ctrl+Shift+F)";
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

        // Pinned bottom Trash section
        var trashWrap = new StackPanel { Margin = new Thickness(9, 4, 9, 9) };
        trashWrap.Children.Add(new Border { Height = 1, Background = BrushOf(p.Border, 0.5), Margin = new Thickness(0, 0, 0, 5) });
        trashWrap.Children.Add(BuildRailNavButton("Trash", "🗑", TrashedNotes.Count, VaultNavigation.Trash));
        DockPanel.SetDock(trashWrap, Dock.Bottom);
        dock.Children.Add(trashWrap);

        // Scrollable folders list
        var foldersStack = new StackPanel { Margin = new Thickness(9, 0, 9, 4) };
        var folders = AllFolderNames;
        if (folders.Count == 0)
        {
            var emptyFolderBtn = MakePillButton("+ Add your first folder", p.AccentSoft, p.Accent, PromptCreateFolder);
            emptyFolderBtn.IsEnabled = canAccessVault;
            emptyFolderBtn.HorizontalAlignment = WpfHorizontalAlignment.Stretch;
            emptyFolderBtn.Margin = new Thickness(0, 4, 0, 4);
            foldersStack.Children.Add(emptyFolderBtn);
        }
        else
        {
            foreach (var folder in folders)
            {
                var folderName = folder;
                var count = ActiveNotes.Count(n => string.Equals(n.NormalizedFolder, folderName, StringComparison.OrdinalIgnoreCase));
                var btn = BuildRailNavButton(folderName, "📁", count, VaultNavigation.ForFolder(folderName));
                var ctx = new WpfContextMenu();
                AddMenuItem(ctx, $"New Note in '{folderName}'", () => CreateNewNote(folderName));
                AddMenuItem(ctx, "Rename Folder…", () => RenameFolder(folderName));
                AddMenuItem(ctx, "Open Terminal Shell with Folder Env", () => LaunchFolderTerminal(folderName));
                AddMenuItem(ctx, "Diff Against Local .env…", () => { _diffFolder = folderName; OpenSmartImportTab(SmartImportTab.EnvDiff); });
                ctx.Items.Add(new Separator());
                AddMenuItem(ctx, "Copy Folder as .env", () => CopyFolderDotEnv(folderName));
                AddMenuItem(ctx, "Export Folder as Markdown (.md)…", () => PromptExportFolder(folderName, FolderExportFormat.Markdown));
                AddMenuItem(ctx, "Export Folder as Plain Text (.txt)…", () => PromptExportFolder(folderName, FolderExportFormat.PlainText));
                AddMenuItem(ctx, "Export Folder as .env File…", () => PromptExportFolder(folderName, FolderExportFormat.DotEnv));
                ctx.Items.Add(new Separator());
                AddMenuItem(ctx, "Move Folder to Trash", () =>
                {
                    var now = DateTimeOffset.UtcNow;
                    foreach (var n in _notes.Where(n => !n.IsTrashed && string.Equals(n.NormalizedFolder, folderName, StringComparison.OrdinalIgnoreCase)))
                    {
                        n.DeletedAt = now;
                        n.IsPinned = false;
                        n.UpdatedAt = now;
                    }
                    if (_navigation == VaultNavigation.ForFolder(folderName)) _navigation = VaultNavigation.All;
                    InvalidateVaultCaches();
                    if (SelectedNote is null || SelectedNote.IsTrashed) _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
                    ScheduleSave();
                    _smartBanner = $"Moved folder '{folderName}' to Trash";
                    RebuildAll();
                });
                btn.ContextMenu = ctx;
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
            UpdateQuickPasteChip();
            RebuildMainContent();
        };
        return border;
    }

    private UIElement BuildItemList(bool showRailToggle)
    {
        var p = Palette;
        var reusedSet = ReusedSecretIds;
        var filtered = FilteredNotes;
        var canAccessVault = !_isLocked && !MustConcealVault;
        var container = new DockPanel { Background = BrushOf(p.WindowBackground, 0.72) };

        // Top section bar: [☰] Section Heading + Count + Sort + (+ Note / Empty Trash)
        var topBlock = new StackPanel();
        var headerBar = new DockPanel { Margin = new Thickness(10, 8, 10, 5) };

        var rightControls = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (IsViewingTrash)
        {
            if (TrashedNotes.Count > 0)
            {
                var emptyBtn = MakePillButton("Empty Trash", PastelColor.FromHex(0xFCE0E4), PastelColor.FromHex(0x9E1E2E), EmptyTrash);
                emptyBtn.Padding = new Thickness(8, 3, 8, 3);
                rightControls.Children.Add(emptyBtn);
            }
        }
        else
        {
            var addBtn = MakePillButton("+ Note", p.Accent, SharedVaultUiBuilders.AccentForegroundFor(EffectiveTheme, p), () => CreateNewNote());
            addBtn.IsEnabled = canAccessVault;
            addBtn.BorderBrush = BrushOf(p.Accent);
            addBtn.Padding = new Thickness(8, 3, 8, 3);
            addBtn.ToolTip = $"New Note in {_navigation.DisplayTitle} (Ctrl+N)";
            rightControls.Children.Add(addBtn);
        }
        DockPanel.SetDock(rightControls, Dock.Right);
        headerBar.Children.Add(rightControls);

        var leftHeader = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (showRailToggle)
        {
            var railBtn = MakePillButton("☰", _isRailDrawerOpen ? p.AccentSoft : p.IdleCard, _isRailDrawerOpen ? p.Accent : p.PrimaryInk, () =>
            {
                _isRailDrawerOpen = !_isRailDrawerOpen;
                RebuildMainContent();
            });
            railBtn.Padding = new Thickness(7, 2.5, 7, 2.5);
            railBtn.Margin = new Thickness(0, 0, 6, 0);
            railBtn.ToolTip = "Toggle Folders & Sections Rail";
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

        // Sort & Filter strip (for non-trash views)
        if (!IsViewingTrash)
        {
            var filterDock = new DockPanel { Margin = new Thickness(10, 0, 10, 7) };

            WpfButton? sortBtn = null;
            sortBtn = MakePillButton($"↕ {_sortOrder.DisplayName()} ▾", p.IdleCard, p.SecondaryInk, () =>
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
            });
            sortBtn.Padding = new Thickness(7, 2, 7, 2);
            sortBtn.FontSize = 10.5;
            sortBtn.Margin = new Thickness(4, 0, 0, 0);
            sortBtn.ToolTip = "Sort items";
            DockPanel.SetDock(sortBtn, Dock.Right);
            filterDock.Children.Add(sortBtn);

            var chips = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var f in Enum.GetValues<NoteListFilter>())
            {
                var opt = f;
                var active = _listFilter == opt;
                var chip = MakePillButton(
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

        var listStack = new StackPanel { Margin = new Thickness(9) };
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
                        : "Create a note or organize with a folder."),
                FontSize = 11.2,
                Foreground = BrushOf(p.SecondaryInk),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 10)
            });
            if (!string.IsNullOrWhiteSpace(_searchQuery) || _listFilter != NoteListFilter.All)
            {
                var resetBtn = MakePillButton("Clear search & filter", p.AccentSoft, p.Accent, () =>
                {
                    _searchQuery = string.Empty;
                    _listFilter = NoteListFilter.All;
                    _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
                    RebuildAll();
                });
                resetBtn.HorizontalAlignment = WpfHorizontalAlignment.Center;
                empty.Children.Add(resetBtn);
            }
            else if (!IsViewingTrash && canAccessVault)
            {
                var ctaBtn = SharedVaultUiBuilders.MakeProminentNoteButton("+ New Note", EffectiveTheme, p, () => CreateNewNote(), true);
                ctaBtn.HorizontalAlignment = WpfHorizontalAlignment.Center;
                empty.Children.Add(ctaBtn);
            }
            listStack.Children.Add(empty);
        }
        else
        {
            var showFolderChip = _navigation.Kind != VaultNavigationKind.Folder;
            foreach (var note in filtered)
            {
                var current = note;
                var card = SharedVaultUiBuilders.BuildRichNoteCard(
                    current,
                    selected: current.Id == _selectedNoteId,
                    showFolderChip: showFolderChip,
                    reusedSet: reusedSet,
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
                        CaptureSecretBaselines();
                        UpdateQuickPasteChip();
                        RebuildMainContent();
                    },
                    contextMenu: BuildNoteExportContextMenu(current));
                listStack.Children.Add(card);
            }
        }

        container.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = listStack });
        return container;
    }

    private WpfContextMenu BuildNoteExportContextMenu(NoteItem note) =>
        SharedVaultUiBuilders.BuildNoteExportContextMenu(
            note,
            (n, fmt, redact) => PromptExportNote(n, fmt, redact),
            (n, fmt, redact) => CopyNoteExport(n, fmt, redact));

    private void PromptExportNote(NoteItem note, NoteExportFormat format, bool redactSecrets = false)
    {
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

    private UIElement BuildEmptyEditor()
    {
        var p = Palette;
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = WpfHorizontalAlignment.Center };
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
        var ctaRow = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            HorizontalAlignment = WpfHorizontalAlignment.Center
        };
        var canAccessVault = !_isLocked && !MustConcealVault;
        ctaRow.Children.Add(SharedVaultUiBuilders.MakeProminentNoteButton(
            "+ New Note",
            EffectiveTheme,
            p,
            () => CreateNewNote(),
            canAccessVault,
            "New Note (Ctrl+N)"));
        ctaRow.Children.Add(SharedVaultUiBuilders.MakeProminentFolderButton(
            "+ New Folder",
            p,
            PromptCreateFolder,
            canAccessVault,
            "New Folder (Ctrl+Shift+F)"));
        s.Children.Add(ctaRow);
        return new Border { Background = BrushOf(p.EditorBackground), Child = s };
    }

    private UIElement BuildNoteEditor(NoteItem note)
    {
        _liveTotpBindings.Clear();
        var p = Palette;
        var root = new DockPanel { Background = BrushOf(p.EditorBackground) };

        // Top Header: Title + Basic/Credential Paste Toggle + Category + Pin + Delete
        var topStack = new StackPanel { Margin = new Thickness(16, 12, 16, 8) };
        var row1 = new Grid();
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleBox = new WpfTextBox
        {
            Text = note.Title,
            FontSize = 15.5,
            FontWeight = FontWeights.SemiBold,
            BorderThickness = new Thickness(0),
            Background = WpfBrushes.Transparent,
            Foreground = BrushOf(p.PrimaryInk),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        titleBox.TextChanged += (_, _) =>
        {
            note.Title = titleBox.Text;
            note.UpdatedAt = DateTimeOffset.UtcNow;
            ScheduleSave();
        };
        Grid.SetColumn(titleBox, 0);
        row1.Children.Add(titleBox);

        var controls = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        // Segmented Basic vs Credential Paste toggle
        var modeWrap = new Border
        {
            Background = BrushOf(p.IdleCard),
            BorderBrush = BrushOf(p.Border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(2),
            Margin = new Thickness(6, 0, 6, 0)
        };
        var modeRow = new StackPanel { Orientation = WpfOrientation.Horizontal };
        modeRow.Children.Add(MakePillButton(
            "Basic",
            note.Mode == NoteMode.Basic ? p.AccentSoft : PastelColor.FromHex(0xFFFFFF, 0.0),
            note.Mode == NoteMode.Basic ? p.Accent : p.SecondaryInk,
            () => SetNoteMode(note, NoteMode.Basic)));
        modeRow.Children.Add(MakePillButton(
            "✨ Credential Paste",
            note.Mode == NoteMode.CredentialPaste ? p.AccentSoft : PastelColor.FromHex(0xFFFFFF, 0.0),
            note.Mode == NoteMode.CredentialPaste ? p.Accent : p.SecondaryInk,
            () => SetNoteMode(note, NoteMode.CredentialPaste)));
        modeWrap.Child = modeRow;
        controls.Children.Add(modeWrap);

        // Category Cycle Button
        var catStyle = note.Category.CategoryStyle();
        controls.Children.Add(MakePillButton(note.Category.DisplayName(), catStyle.BadgeBg, p.PrimaryInk, () =>
        {
            var cats = Enum.GetValues<NoteCategory>();
            note.Category = cats[((int)note.Category + 1) % cats.Length];
            note.UpdatedAt = DateTimeOffset.UtcNow;
            ScheduleSave();
            RebuildMainContent();
        }));

        controls.Children.Add(MakeActionButton(note.IsPinned ? "📌" : "📍", note.IsPinned ? p.AccentSoft : p.IdleCard, p.Accent, () =>
        {
            note.IsPinned = !note.IsPinned;
            note.UpdatedAt = DateTimeOffset.UtcNow;
            ScheduleSave();
            RebuildMainContent();
        }, true, "Pin / Unpin Note"));

        controls.Children.Add(MakeActionButton("🗑", p.IdleCard, p.SecondaryInk, () =>
        {
            if (note.IsTrashed)
            {
                if (!PromptTypedConfirmation(
                        title: $"Permanently Delete \"{note.Title}\"?",
                        message: "This note and its secrets will be removed from the vault forever. Trash recovery does not apply.",
                        requiredText: "DELETE",
                        confirmLabel: "Delete Forever"))
                {
                    return;
                }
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
        }, true, note.IsTrashed ? "Delete Permanently" : "Move Note to Trash"));

        Grid.SetColumn(controls, 1);
        row1.Children.Add(controls);
        topStack.Children.Add(row1);

        // Row 2: Folder input + .env copy + +2FA + +Secret
        var row2 = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var folderBox = new WpfTextBox
        {
            Text = note.NormalizedFolder ?? string.Empty,
            Width = 140,
            FontSize = 11.5,
            Padding = new Thickness(6, 2, 6, 2),
            Background = BrushOf(p.IdleCard),
            BorderBrush = BrushOf(p.Border),
            Foreground = BrushOf(p.PrimaryInk),
            ToolTip = "Folder name (leave empty for unfiled)"
        };
        folderBox.LostFocus += (_, _) =>
        {
            note.Folder = string.IsNullOrWhiteSpace(folderBox.Text) ? null : folderBox.Text.Trim();
            note.UpdatedAt = DateTimeOffset.UtcNow;
            ScheduleSave();
            RebuildMainContent();
        };
        row2.Children.Add(new TextBlock { Text = "📁 ", VerticalAlignment = VerticalAlignment.Center, Foreground = BrushOf(p.Accent) });
        row2.Children.Add(folderBox);

        var rightQuick = new StackPanel { Orientation = WpfOrientation.Horizontal, HorizontalAlignment = WpfHorizontalAlignment.Right };
        DockPanel.SetDock(rightQuick, Dock.Right);

        rightQuick.Children.Add(MakeActionButton(_isPreviewMode ? "✎ Edit" : "☑ Preview", _isPreviewMode ? p.AccentSoft : p.IdleCard, _isPreviewMode ? p.Accent : p.SecondaryInk, () =>
        {
            _isPreviewMode = !_isPreviewMode;
            RebuildMainContent();
        }, true, "Toggle Markdown Preview, Interactive Checklists & Copyable Code Blocks"));

        if (AutoTypeSequenceParser.BuildLoginSteps(note) is { Count: > 0 })
        {
            rightQuick.Children.Add(MakeActionButton("⌨ Auto-Type", p.AccentSoft, p.Accent, () =>
            {
                _smartBanner = null;
                _vaultError = WindowsAutoTypeService.DisabledMessage;
                RebuildFooter();
            }, true, WindowsAutoTypeService.DisabledMessage));

            rightQuick.Children.Add(MakeActionButton("⚙", p.IdleCard, p.SecondaryInk, () =>
            {
                _isPresentingDialog = true;
                var edited = WindowsPromptHelper.PromptText(
                    this,
                    "Custom Auto-Type Sequence",
                    "Tokens: {USERNAME}, {PASSWORD}, {TOTP}, {SECRET:label}, {TAB}, {ENTER}, {DELAY 500} (leave blank for default):",
                    note.AutoTypeSequence ?? AutoTypeSequenceParser.DefaultLoginTemplate);
                _isPresentingDialog = false;
                if (edited is null) return;
                note.AutoTypeSequence = string.IsNullOrWhiteSpace(edited) ? null : edited.Trim();
                note.UpdatedAt = DateTimeOffset.UtcNow;
                FlushSave();
                RebuildMainContent();
            }, true, "Configure custom Auto-Type sequence for this note"));
        }
        if (WindowsTerminalLauncher.InferSshTarget(note) is not null || note.NormalizedFolder is not null)
        {
            rightQuick.Children.Add(MakeActionButton(">_", p.IdleCard, p.SecondaryInk, () =>
            {
                if (WindowsTerminalLauncher.InferSshTarget(note) is { } target)
                {
                    var started = WindowsTerminalLauncher.LaunchSsh(target);
                    _smartBanner = started ? "SSH process started" : null;
                    _vaultError = started ? null : "Could not start SSH. Check that Windows OpenSSH is installed.";
                }
                else if (note.NormalizedFolder is { } fn)
                {
                    LaunchFolderTerminal(fn);
                }
                RebuildFooter();
            }, true, "Launch SSH or Terminal shell with folder secrets"));
        }
        if (note.Revisions.Count > 0)
        {
            WpfButton? revBtn = null;
            revBtn = MakeActionButton($"🕒 {note.Revisions.Count}", p.IdleCard, p.SecondaryInk, () =>
            {
                if (revBtn is null) return;
                var menu = new WpfContextMenu();
                foreach (var rev in note.Revisions)
                {
                    var snap = rev;
                    AddMenuItem(menu, $"Restore: {snap.SavedAt.ToLocalTime():MMM d HH:mm} — {snap.Title} ({snap.Body.Length} chars)", () =>
                    {
                        note.RestoreRevision(snap);
                        CaptureSecretBaselines();
                        FlushSave();
                        _smartBanner = "Restored previous note revision";
                        RebuildAll();
                    });
                }
                menu.PlacementTarget = revBtn;
                menu.IsOpen = true;
            }, true, "View & restore note revision history");
            rightQuick.Children.Add(revBtn);
        }
        rightQuick.Children.Add(MakeActionButton("📎", note.Attachments.Count > 0 ? p.AccentSoft : p.IdleCard, note.Attachments.Count > 0 ? p.Accent : p.SecondaryInk, () => PromptAttachFileToNote(note), true, "Attach encrypted file or certificate (max 5 MB)"));
        if (!string.IsNullOrEmpty(note.AsDotEnvLines()))
        {
            rightQuick.Children.Add(MakePillButton("Copy .env", p.IdleCard, p.SecondaryInk, () =>
                _clipboard.CopySecret(note.AsDotEnvLines(), $"{note.Title} .env", _settings.ClipboardClear)));
        }
        WpfButton? exportBtn = null;
        exportBtn = MakeActionButton("⤴ Export ▾", p.IdleCard, p.SecondaryInk, () =>
        {
            if (exportBtn is null) return;
            var menu = BuildNoteExportContextMenu(note);
            menu.PlacementTarget = exportBtn;
            menu.IsOpen = true;
        }, true, "Export this note as Markdown (.md) or Plain Text (.txt)");
        rightQuick.Children.Add(exportBtn);
        rightQuick.Children.Add(MakeActionButton("📷 QR 2FA", p.IdleCard, p.Accent, () => ImportQr2FaIntoNote(note), true, "Decode otpauth:// QR from clipboard, live screen, or screenshot file"));
        rightQuick.Children.Add(MakePillButton("+ 2FA", p.IdleCard, p.SecondaryInk, () =>
        {
            var entry = new SecretEntry { Label = "2FA (TOTP)", Value = string.Empty, IsMaskedByDefault = true };
            _revealedSecretIds.Add(entry.Id);
            note.Secrets.Add(entry);
            note.UpdatedAt = DateTimeOffset.UtcNow;
            ScheduleSave();
            RebuildMainContent();
        }));
        rightQuick.Children.Add(MakePillButton("+ Secret", p.AccentSoft, p.Accent, () =>
        {
            var entry = new SecretEntry { Label = "Secret", Value = string.Empty, IsMaskedByDefault = true };
            _revealedSecretIds.Add(entry.Id);
            note.Secrets.Add(entry);
            note.UpdatedAt = DateTimeOffset.UtcNow;
            ScheduleSave();
            RebuildMainContent();
        }));
        row2.Children.Add(rightQuick);
        topStack.Children.Add(row2);

        DockPanel.SetDock(topStack, Dock.Top);
        root.Children.Add(topStack);

        // Scrollable Body + Encrypted Attachments + Secret Rows
        var bodyStack = new StackPanel { Margin = new Thickness(16, 4, 16, 16) };

        if (note.IsTrashed)
        {
            var trashBanner = new Border
            {
                Background = BrushOf(PastelColor.FromHex(0xFCE0E4)),
                BorderBrush = BrushOf(PastelColor.FromHex(0xE89AA6)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 10)
            };
            var tbDock = new DockPanel();
            var tbBtns = new StackPanel { Orientation = WpfOrientation.Horizontal };
            tbBtns.Children.Add(MakePillButton("Restore Note", p.AccentSoft, p.Accent, () =>
            {
                note.DeletedAt = null;
                note.UpdatedAt = DateTimeOffset.UtcNow;
                FlushSave();
                _smartBanner = $"Restored \"{note.Title}\" from Trash";
                RebuildAll();
            }));
            tbBtns.Children.Add(MakePillButton("Delete Forever", p.IdleCard, PastelColor.FromHex(0xB82638), () =>
            {
                _notes.RemoveAll(x => x.Id == note.Id);
                _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
                FlushSave();
                RebuildAll();
            }));
            DockPanel.SetDock(tbBtns, Dock.Right);
            tbDock.Children.Add(tbBtns);
            tbDock.Children.Add(new TextBlock { Text = "🗑 This note is in Trash (auto-purged after 30 days).", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(PastelColor.FromHex(0x9E2030)), VerticalAlignment = VerticalAlignment.Center });
            trashBanner.Child = tbDock;
            bodyStack.Children.Add(trashBanner);
        }

        if (note.Mode == NoteMode.CredentialPaste)
        {
            var folderTarget = EffectiveFolderName(note);
            var banner = new Border
            {
                Background = BrushOf(p.AccentSoft, 0.8),
                BorderBrush = BrushOf(p.Border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var bDock = new DockPanel();
            var sortNowBtn = MakePillButton("Sort Now", p.SecretRowBackground, p.Accent, () => SmartSortNote(note, note.Body));
            DockPanel.SetDock(sortNowBtn, Dock.Right);
            bDock.Children.Add(sortNowBtn);
            bDock.Children.Add(new TextBlock
            {
                Text = $"✨ Credential Paste Active → auto-sorts pasted .env / credentials into '{folderTarget}' folder",
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = BrushOf(p.PrimaryInk),
                VerticalAlignment = VerticalAlignment.Center
            });
            banner.Child = bDock;
            bodyStack.Children.Add(banner);
        }

        if (_isPreviewMode)
        {
            bodyStack.Children.Add(BuildMarkdownPreviewBox(note));
        }
        else
        {
            var bodyEditor = new WpfTextBox
            {
                Text = note.Body,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = note.Secrets.Count == 0 || note.Mode == NoteMode.CredentialPaste ? 170 : 74,
                MaxHeight = 250,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = note.Mode == NoteMode.CredentialPaste ? MonoFont : UiFont,
                FontSize = 12.5,
                Padding = new Thickness(8),
                Background = BrushOf(p.SecretRowBackground, 0.72),
                BorderBrush = BrushOf(p.Border, 0.65),
                BorderThickness = new Thickness(1),
                Foreground = BrushOf(p.PrimaryInk)
            };
            bodyEditor.TextChanged += (_, _) =>
            {
                var prevLen = note.Body.Length;
                note.Body = bodyEditor.Text;
                note.UpdatedAt = DateTimeOffset.UtcNow;
                ScheduleSave();

                if (note.Mode == NoteMode.CredentialPaste &&
                    bodyEditor.Text.Length - prevLen >= 10 &&
                    SmartVaultParser.LooksLikeAutoSortable(bodyEditor.Text, minAssignmentCount: 2))
                {
                    SmartSortNote(note, bodyEditor.Text);
                }
            };
            bodyStack.Children.Add(bodyEditor);
        }

        if (note.Attachments.Count > 0)
        {
            bodyStack.Children.Add(BuildAttachmentsPanel(note));
        }

        root.AllowDrop = true;
        root.Drop += (_, e) =>
        {
            if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
                e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
            {
                AttachFilesToNote(note, files);
            }
        };

        if (note.Secrets.Count > 0)
        {
            bodyStack.Children.Add(new TextBlock
            {
                Text = "SECRETS, KEYS & 2FA",
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                Foreground = BrushOf(p.SecondaryInk),
                Margin = new Thickness(0, 12, 0, 6)
            });

            var reusedSet = VaultHygiene.ReusedSecretIds(_notes);
            var quickTargetId = !string.IsNullOrWhiteSpace(_searchQuery) ? note.BestMatchingSecret(_searchQuery)?.Id : null;
            _secretsStackHost = new StackPanel();
            foreach (var entry in note.Secrets)
            {
                _secretsStackHost.Children.Add(BuildSecretRow(note, entry, reusedSet.Contains(entry.Id), quickTargetId == entry.Id));
            }
            bodyStack.Children.Add(_secretsStackHost);
        }

        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = bodyStack });
        return root;
    }

    private Border BuildSecretRow(NoteItem note, SecretEntry entry, bool isReused, bool isQuickTarget)
    {
        var p = Palette;
        var revealed = !entry.IsMaskedByDefault || _revealedSecretIds.Contains(entry.Id);
        var totpSnap = !revealed ? TotpGenerator.SnapshotFor(entry) : null;

        var rowBorder = new Border
        {
            Background = BrushOf(p.SecretRowBackground),
            BorderBrush = BrushOf(isQuickTarget ? p.Accent : p.Border, isQuickTarget ? 1.0 : 0.75),
            BorderThickness = new Thickness(isQuickTarget ? 1.5 : 1.0),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(9, 6, 9, 6),
            Margin = new Thickness(0, 0, 0, 6)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var labelBox = new WpfTextBox
        {
            Text = entry.Label,
            FontFamily = MonoFont,
            FontSize = 11.5,
            BorderThickness = new Thickness(0),
            Background = WpfBrushes.Transparent,
            Foreground = BrushOf(p.SecondaryInk),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        labelBox.TextChanged += (_, _) => { entry.Label = labelBox.Text; note.UpdatedAt = DateTimeOffset.UtcNow; ScheduleSave(); };
        Grid.SetColumn(labelBox, 0);
        grid.Children.Add(labelBox);

        // Value / Masked / Live TOTP cell
        UIElement centerCell;
        if (revealed)
        {
            var valBox = new WpfTextBox
            {
                Text = entry.Value,
                FontFamily = MonoFont,
                FontSize = 12.5,
                BorderThickness = new Thickness(0),
                Background = WpfBrushes.Transparent,
                Foreground = BrushOf(p.PrimaryInk),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            valBox.TextChanged += (_, _) => { entry.Value = valBox.Text; note.UpdatedAt = DateTimeOffset.UtcNow; ScheduleSave(); };
            centerCell = valBox;
        }
        else if (totpSnap is { } snap)
        {
            var totpPanel = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Cursor = WpfCursors.Hand };
            var codeTb = new TextBlock
            {
                Text = $"⏱ {snap.FormattedCode}",
                FontFamily = MonoFont,
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = BrushOf(p.PrimaryInk),
                Margin = new Thickness(0, 0, 8, 0)
            };
            var countdownTb = new TextBlock
            {
                Text = $"{snap.SecondsRemaining}s",
                FontFamily = MonoFont,
                FontSize = 11,
                Foreground = snap.SecondsRemaining <= 5 ? WpfBrushes.DarkOrange : BrushOf(p.SecondaryInk),
                VerticalAlignment = VerticalAlignment.Center
            };
            _liveTotpBindings.Add((entry, codeTb, countdownTb));
            totpPanel.Children.Add(codeTb);
            totpPanel.Children.Add(countdownTb);
            totpPanel.MouseLeftButtonUp += (_, _) => CopySecretEntry(entry);
            centerCell = totpPanel;
        }
        else
        {
            var maskText = new TextBlock
            {
                Text = string.IsNullOrEmpty(entry.Value) ? "Empty secret" : "••••••••••••",
                FontFamily = MonoFont,
                FontSize = 12.5,
                Foreground = BrushOf(string.IsNullOrEmpty(entry.Value) ? p.SecondaryInk : p.PrimaryInk),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = WpfCursors.Hand
            };
            maskText.MouseLeftButtonUp += (_, _) => CopySecretEntry(entry);
            centerCell = maskText;
        }
        Grid.SetColumn(centerCell, 1);
        grid.Children.Add(centerCell);

        // Badges + Row Action Buttons
        var right = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (DevCryptoToolkit.InspectJwt(entry.Value) is { } jwtInfo)
        {
            var expired = jwtInfo.IsExpired();
            right.Children.Add(MakeActionButton(expired ? "JWT!" : "JWT", expired ? PastelColor.FromHex(0xFCE0E4) : p.AccentSoft, expired ? PastelColor.FromHex(0xB82638) : p.Accent, () =>
            {
                _isPresentingDialog = true;
                WindowsPromptHelper.ShowJwtInspectorDialog(this, jwtInfo, entry.Label);
                _isPresentingDialog = false;
            }, true, $"Inspect JWT claims locally ({jwtInfo.Algorithm} · {jwtInfo.ExpirySummary()})"));
        }
        if (isReused)
        {
            right.Children.Add(MakePill("Reused", PastelColor.FromHex(0xEFE0FA), PastelColor.FromHex(0x8842A8)));
        }
        if (entry.GetExpiryState() is { } exp)
        {
            var bg = exp.Kind == SecretExpiryKind.Expired ? PastelColor.FromHex(0xFCE0E4) : PastelColor.FromHex(0xFDEFD4);
            var fg = exp.Kind == SecretExpiryKind.Expired ? PastelColor.FromHex(0xB82638) : PastelColor.FromHex(0xA86012);
            right.Children.Add(MakePill(exp.BadgeLabel, bg, fg));
        }

        right.Children.Add(MakeActionButton("🕒", p.IdleCard, p.SecondaryInk, () =>
        {
            _lifecycleTarget = (note.Id, entry.Id);
            _overlay = OverlayMode.SecretLifecycle;
            RebuildMainContent();
        }, true, "Token Expiry & Rotation History"));

        if (TotpGenerator.ConfigurationFor(entry) is null)
        {
            right.Children.Add(MakeActionButton("✨", p.IdleCard, p.SecondaryInk, () =>
            {
                var prev = entry.Value;
                entry.Value = VaultStore.GenerateRandomSecret(24, includeSymbols: true);
                entry.RecordRotation(prev);
                _baselineSecretValues[entry.Id] = entry.Value;
                _revealedSecretIds.Add(entry.Id);
                FlushSave();
                RebuildMainContent();
            }, true, "Generate & rotate strong random secret"));
        }

        right.Children.Add(MakeActionButton(revealed ? "🙈" : "👁", p.IdleCard, p.SecondaryInk, () =>
        {
            if (!entry.IsMaskedByDefault)
            {
                entry.IsMaskedByDefault = true;
                _revealedSecretIds.Remove(entry.Id);
            }
            else if (!_revealedSecretIds.Add(entry.Id))
            {
                _revealedSecretIds.Remove(entry.Id);
            }
            RebuildMainContent();
        }, true, revealed ? "Mask secret" : "Reveal / edit secret"));

        right.Children.Add(MakePillButton(totpSnap is not null ? "Copy 2FA" : "Copy", p.AccentSoft, p.PrimaryInk, () => CopySecretEntry(entry)));

        right.Children.Add(MakeActionButton("✕", p.IdleCard, p.SecondaryInk, () =>
        {
            note.Secrets.RemoveAll(s => s.Id == entry.Id);
            note.UpdatedAt = DateTimeOffset.UtcNow;
            ScheduleSave();
            RebuildMainContent();
        }, true, "Remove secret row"));

        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        rowBorder.Child = grid;
        return rowBorder;
    }

    // MARK: - Smart Credential Sorting

    private static string EffectiveFolderName(NoteItem note)
    {
        var t = note.Title.Trim();
        if (!string.IsNullOrEmpty(t) && t is not "New Note" and not "Untitled Note") return t;
        return note.NormalizedFolder ?? "Imported Credentials";
    }

    private void SetNoteMode(NoteItem note, NoteMode mode)
    {
        note.Mode = mode;
        note.UpdatedAt = DateTimeOffset.UtcNow;
        ScheduleSave();
        if (mode == NoteMode.CredentialPaste && SmartVaultParser.LooksLikeAutoSortable(note.Body, minAssignmentCount: 2))
        {
            SmartSortNote(note, note.Body);
            return;
        }
        RebuildMainContent();
    }

    private void SmartSortNote(NoteItem replacingNote, string rawText)
    {
        var folder = EffectiveFolderName(replacingNote);
        var preview = SmartVaultParser.Parse(rawText, folder, _smartSortIncludeEmpty);
        if (preview.Notes.Count == 0) return;

        _undoPreviousNote = replacingNote.Clone();
        _undoCreatedIds = preview.Notes.Select(n => n.Id).ToList();

        _notes.RemoveAll(n => n.Id == replacingNote.Id);
        _notes.InsertRange(0, preview.Notes);
        _collapsedFolders.Remove(preview.FolderName);
        _selectedNoteId = preview.Notes[0].Id;
        _smartBanner = $"Sorted {preview.Notes.Count} notes into '{preview.FolderName}'";
        CaptureSecretBaselines();
        FlushSave();
        RebuildAll();
    }

    private void UndoSmartSort()
    {
        if (_isLocked || !_hasLoadedVault || _undoCreatedIds is null) return;
        var set = _undoCreatedIds.ToHashSet();
        _notes.RemoveAll(n => set.Contains(n.Id));
        if (_undoPreviousNote is { } restored)
        {
            restored.Mode = NoteMode.Basic;
            _notes.Insert(0, restored);
            _selectedNoteId = restored.Id;
        }
        _undoCreatedIds = null;
        _undoPreviousNote = null;
        _smartBanner = null;
        CaptureSecretBaselines();
        FlushSave();
        RebuildAll();
    }

    private void CopyFolderDotEnv(string folder)
    {
        var blocks = _notes
            .Where(n => string.Equals(n.NormalizedFolder, folder, StringComparison.OrdinalIgnoreCase))
            .Select(n => (n.Title, Env: n.AsDotEnvLines()))
            .Where(x => !string.IsNullOrEmpty(x.Env))
            .Select(x => $"# {x.Title}\n{x.Env}");
        var joined = string.Join("\n\n", blocks);
        if (!string.IsNullOrEmpty(joined)) _clipboard.CopySecret(joined, $"{folder} .env", _settings.ClipboardClear);
    }

    private void EmptyTrash()
    {
        var count = TrashedNotes.Count;
        if (count == 0) return;
        var noun = count == 1 ? "note" : "notes";
        if (!PromptTypedConfirmation(
                title: $"Permanently Delete {count} Trashed {noun}?",
                message: "Emptying the trash erases these notes and all their secrets from the encrypted vault file forever.",
                requiredText: count.ToString(),
                confirmLabel: "Empty Trash"))
        {
            return;
        }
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

    /// Modal confirmation that requires typing `requiredText` (e.g. the note count or DELETE) before confirming.
    private bool PromptTypedConfirmation(string title, string message, string requiredText, string confirmLabel)
    {
        var confirmed = false;
        var dialog = new Window
        {
            Title = title,
            Width = 380,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Background = BrushOf(Palette.WindowBackground),
            Owner = this
        };

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Foreground = BrushOf(Palette.PrimaryInk)
        });
        panel.Children.Add(new TextBlock
        {
            Text = $"Type {requiredText} to confirm",
            FontSize = 11,
            Margin = new Thickness(0, 8, 0, 4),
            Foreground = BrushOf(Palette.SecondaryInk)
        });

        var input = new WpfTextBox { FontSize = 13, Padding = new Thickness(6, 4, 6, 4) };
        panel.Children.Add(input);

        var buttons = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            HorizontalAlignment = WpfHorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var cancelButton = new WpfButton { Content = "Cancel", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        var confirmButton = new WpfButton
        {
            Content = confirmLabel,
            Padding = new Thickness(12, 4, 12, 4),
            IsEnabled = false,
            Background = BrushOf(PastelColor.FromHex(0xB82638)),
            Foreground = WpfBrushes.White
        };
        cancelButton.Click += (_, _) => dialog.Close();
        confirmButton.Click += (_, _) => { confirmed = true; dialog.Close(); };
        input.TextChanged += (_, _) => confirmButton.IsEnabled = input.Text.Trim() == requiredText;
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Return && confirmButton.IsEnabled) { confirmed = true; dialog.Close(); }
            if (e.Key == Key.Escape) dialog.Close();
        };
        buttons.Children.Add(cancelButton);
        buttons.Children.Add(confirmButton);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.Loaded += (_, _) => input.Focus();
        _isPresentingDialog = true;
        dialog.ShowDialog();
        _isPresentingDialog = false;
        return confirmed;
    }

    private UIElement BuildMarkdownPreviewBox(NoteItem note) =>
        SharedVaultUiBuilders.BuildMarkdownPreviewBox(
            note,
            Palette,
            MonoFont,
            isReadOnly: false,
            onToggleChecklist: lineIdx =>
            {
                note.Body = MarkdownNoteRenderer.ToggleChecklistItem(note.Body, lineIdx);
                note.UpdatedAt = DateTimeOffset.UtcNow;
                FlushSave();
                RebuildMainContent();
            },
            onCopyCode: (codeText, lang) => _clipboard.CopySecret(codeText, lang, _settings.ClipboardClear));

    private UIElement BuildAttachmentsPanel(NoteItem note) =>
        SharedVaultUiBuilders.BuildAttachmentsPanel(
            note,
            Palette,
            isReadOnly: false,
            onSaveAttachment: file =>
            {
                var bytes = file.DecodedBytes();
                if (bytes is null) return;
                var dlg = new Microsoft.Win32.SaveFileDialog { Title = "Save Decrypted Attachment", FileName = file.Filename };
                _isPresentingDialog = true;
                var ok = dlg.ShowDialog(this) == true;
                _isPresentingDialog = false;
                if (!ok) return;
                File.WriteAllBytes(dlg.FileName, bytes);
                _smartBanner = $"Saved \"{Path.GetFileName(dlg.FileName)}\"";
                RebuildFooter();
            },
            onRemoveAttachment: file =>
            {
                note.Attachments.RemoveAll(a => a.Id == file.Id);
                note.UpdatedAt = DateTimeOffset.UtcNow;
                FlushSave();
                RebuildMainContent();
            },
            showSha256: true);

    private void PromptAttachFileToNote(NoteItem note)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Attach Encrypted File or Certificate (max 5 MB)", Multiselect = true };
        _isPresentingDialog = true;
        var ok = dlg.ShowDialog(this) == true;
        _isPresentingDialog = false;
        if (!ok) return;
        AttachFilesToNote(note, dlg.FileNames);
    }

    private void AttachFilesToNote(NoteItem note, string[] filePaths)
    {
        var added = 0;
        foreach (var path in filePaths)
        {
            try
            {
                var bytes = File.ReadAllBytes(path);
                note.Attachments.Add(NoteAttachment.Create(Path.GetFileName(path), bytes));
                added++;
            }
            catch (Exception ex) { _vaultError = ex.Message; }
        }
        if (added > 0)
        {
            note.UpdatedAt = DateTimeOffset.UtcNow;
            FlushSave();
            _smartBanner = $"🔒 Encrypted & attached {added} file(s)";
        }
        RebuildAll();
    }

    private void PromptExportFolder(string folder, FolderExportFormat format)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = $"Export Folder '{folder}' ({format.DisplayName()})",
            FileName = NoteExporter.SuggestedFolderFilename(folder, format),
            Filter = $"{format.DisplayName()}|*.{format.FileExtension()}|All Files (*.*)|*.*"
        };
        _isPresentingDialog = true;
        var ok = dlg.ShowDialog(this) == true;
        _isPresentingDialog = false;
        if (!ok) return;
        var content = NoteExporter.RenderFolderBundle(ActiveNotes, folder, format);
        File.WriteAllText(dlg.FileName, content, new System.Text.UTF8Encoding(false));
        _smartBanner = $"Exported folder '{folder}' → {Path.GetFileName(dlg.FileName)}";
        RebuildFooter();
    }

    private void LaunchFolderTerminal(string folder)
    {
        _smartBanner = null;
        _vaultError = WindowsTerminalLauncher.FolderDisabledMessage;
        RebuildFooter();
    }

    private void PromptEmergencyRecoverySheet()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save Printable Emergency Recovery Sheet (HTML + QR)",
            FileName = "Nook-Emergency-Recovery-Sheet.html",
            Filter = "HTML Document (*.html)|*.html"
        };
        _isPresentingDialog = true;
        var ok = dlg.ShowDialog(this) == true;
        _isPresentingDialog = false;
        if (!ok) return;
        var doc = new VaultDocument { Notes = ActiveNotes, QuickLaunchItems = _quickLaunchItems };
        var html = NoteExporter.RenderEmergencyRecoverySheetHtml(doc, _sessionKey?.Header ?? _vaultStore.InspectCurrentHeader(), _vaultStore.VaultPath, _selectedKeyfileBytes, includeTotpQrCodes: true);
        File.WriteAllText(dlg.FileName, html, new System.Text.UTF8Encoding(false));
        try { Process.Start(new ProcessStartInfo { FileName = dlg.FileName, UseShellExecute = true }); } catch { }
        _smartBanner = $"🖨 Saved Emergency Recovery Sheet ({Path.GetFileName(dlg.FileName)})";
        RebuildFooter();
    }

    private void GenerateSshKeyNote(string? folder)
    {
        var active = _settings.EnsureActiveProfile();
        var note = DevCryptoToolkit.MakeSshKeyNote("Ed25519 SSH Key", folder, $"nook-{active.Name.ToLowerInvariant()}");
        _notes.Insert(0, note);
        _navigation = string.IsNullOrWhiteSpace(folder) ? VaultNavigation.All : VaultNavigation.ForFolder(folder);
        _selectedNoteId = note.Id;
        _overlay = OverlayMode.None;
        CaptureSecretBaselines();
        FlushSave();
        _smartBanner = $"🔑 Generated Ed25519 SSH key ({note.Secrets[0].Value})";
        RebuildAll();
    }

}
