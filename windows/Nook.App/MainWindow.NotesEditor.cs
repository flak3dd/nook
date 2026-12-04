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

            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(268) });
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

        // Single prominent home for + New Note and + New Folder
        var topStack = new StackPanel { Margin = new Thickness(10, 12, 10, 4) };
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
            "+ New Folder",
            p,
            PromptCreateFolder,
            canAccessVault,
            "New Folder (Ctrl+Shift+F)");
        newFolderBtn.Margin = new Thickness(0, 0, 0, 10);
        newFolderBtn.HorizontalAlignment = WpfHorizontalAlignment.Stretch;
        topStack.Children.Add(newFolderBtn);

        topStack.Children.Add(new TextBlock
        {
            Text = "VAULT",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushOf(p.SecondaryInk),
            Margin = new Thickness(8, 2, 8, 4)
        });
        topStack.Children.Add(BuildRailNavButton("All items", "📥", ActiveNotes.Count, VaultNavigation.All));
        topStack.Children.Add(BuildRailNavButton("Favorites", "★", ActiveNotes.Count(n => n.IsPinned), VaultNavigation.Favorites));

        topStack.Children.Add(new TextBlock
        {
            Text = "FOLDERS",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushOf(p.SecondaryInk),
            Margin = new Thickness(8, 12, 8, 4)
        });

        DockPanel.SetDock(topStack, Dock.Top);
        dock.Children.Add(topStack);

        // Pinned bottom Trash section
        var trashWrap = new StackPanel { Margin = new Thickness(10, 4, 10, 10) };
        trashWrap.Children.Add(new Border { Height = 1, Background = BrushOf(p.Border, 0.45), Margin = new Thickness(0, 0, 0, 6) });
        trashWrap.Children.Add(BuildRailNavButton("Trash", "🗑", TrashedNotes.Count, VaultNavigation.Trash));
        DockPanel.SetDock(trashWrap, Dock.Bottom);
        dock.Children.Add(trashWrap);

        // Scrollable folders list
        var foldersStack = new StackPanel { Margin = new Thickness(10, 0, 10, 4) };
        var folders = AllFolderNames;
        if (folders.Count == 0)
        {
            foldersStack.Children.Add(new TextBlock
            {
                Text = "No folders yet",
                FontSize = 11.5,
                Foreground = BrushOf(p.SecondaryInk, 0.78),
                Margin = new Thickness(8, 4, 8, 4)
            });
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
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = BrushOf(selected ? p.Accent : p.SecondaryInk),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            DockPanel.SetDock(badge, Dock.Right);
            row.Children.Add(badge);
        }
        row.Children.Add(new TextBlock
        {
            Text = $"{icon}  {title}",
            FontSize = 12.5,
            FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = BrushOf(selected ? p.Accent : p.PrimaryInk),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });

        var idleBg = MediaColor.FromArgb(0, 0, 0, 0);
        var hoverBg = MediaColor.FromArgb(
            (byte)Math.Clamp((int)Math.Round(p.AccentSoft.A * 0.45), 0, 255),
            p.AccentSoft.R, p.AccentSoft.G, p.AccentSoft.B);
        var selectedBg = MediaColor.FromArgb(p.SelectedCard.A, p.SelectedCard.R, p.SelectedCard.G, p.SelectedCard.B);
        var bgBrush = new SolidColorBrush(selected ? selectedBg : idleBg);

        var border = new Border
        {
            Background = bgBrush,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 6.5, 9, 6.5),
            Margin = new Thickness(0, 1, 0, 1),
            Cursor = WpfCursors.Hand,
            Child = row
        };
        System.Windows.Automation.AutomationProperties.SetName(border, title);
        if (!selected)
        {
            border.MouseEnter += (_, _) => bgBrush.Color = hoverBg;
            border.MouseLeave += (_, _) => bgBrush.Color = idleBg;
        }
        border.MouseLeftButtonUp += (_, _) =>
        {
            FlushSave();
            _navigation = target;
            if (target == VaultNavigation.Trash) _listFilter = NoteListFilter.All;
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

    private int SectionFilterCount(NoteListFilter filter)
    {
        var reused = ReusedSecretIds;
        return _notes.Count(n => _navigation.Includes(n) && filter.Matches(n, reused));
    }

    private UIElement BuildItemList(bool showRailToggle)
    {
        var p = Palette;
        var reusedSet = ReusedSecretIds;
        var filtered = FilteredNotes;
        var canAccessVault = !_isLocked && !MustConcealVault;
        var railVisible = _currentLayout == WorkspaceColumnLayout.ThreeColumn || _isRailDrawerOpen;
        var showCompactCreate = !railVisible && !IsViewingTrash;
        var container = new DockPanel { Background = BrushOf(p.WindowBackground, 0.82) };

        // Calm single header row: [☰] Section Heading  |  Sort & Filter ▾  [+ Note  + Folder only when rail collapsed]
        var topBlock = new StackPanel();
        var headerBar = new DockPanel { Margin = new Thickness(12, 10, 12, 8) };

        var rightControls = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (IsViewingTrash)
        {
            if (TrashedNotes.Count > 0)
            {
                var emptyBtn = MakeActionButton("Empty Trash", PastelColor.FromHex(0xFCE0E4), PastelColor.FromHex(0x9E1E2E), EmptyTrash, canAccessVault, "Permanently delete all items in Trash");
                emptyBtn.MinHeight = 26;
                emptyBtn.Padding = new Thickness(9, 3, 9, 3);
                rightControls.Children.Add(emptyBtn);
            }
        }
        else
        {
            var filterActive = _listFilter != NoteListFilter.All;
            WpfButton? sortFilterBtn = null;
            sortFilterBtn = SharedVaultUiBuilders.MakeCalmButton(
                showCompactCreate ? "Sort ▾" : "Sort & Filter ▾",
                filterActive ? p.AccentSoft : PastelColor.FromHex(0x000000, 0.0),
                filterActive ? p.Accent : p.SecondaryInk,
                p.AccentSoft,
                () =>
                {
                    if (sortFilterBtn is null) return;
                    var menu = new WpfContextMenu();
                    SharedVaultUiBuilders.AddMenuHeader(menu, "Sort by");
                    foreach (var order in Enum.GetValues<NoteListSortOrder>())
                    {
                        var opt = order;
                        AddMenuItem(menu, (_sortOrder == opt ? "✓ " : "   ") + opt.DisplayName(), () =>
                        {
                            _sortOrder = opt;
                            RebuildMainContent();
                        });
                    }
                    menu.Items.Add(new Separator());
                    SharedVaultUiBuilders.AddMenuHeader(menu, "Filter");
                    foreach (var f in Enum.GetValues<NoteListFilter>())
                    {
                        var opt = f;
                        var label = opt == NoteListFilter.All
                            ? "All items"
                            : $"{opt.DisplayName()} ({SectionFilterCount(opt)})";
                        AddMenuItem(menu, (_listFilter == opt ? "✓ " : "   ") + label, () =>
                        {
                            _listFilter = opt;
                            var m = FilteredNotes;
                            if (_selectedNoteId is null || m.All(n => n.Id != _selectedNoteId))
                            {
                                _selectedNoteId = m.FirstOrDefault()?.Id;
                            }
                            UpdateQuickPasteChip();
                            RebuildMainContent();
                        });
                    }
                    menu.PlacementTarget = sortFilterBtn;
                    menu.IsOpen = true;
                },
                true,
                $"Sort ({_sortOrder.DisplayName()}) & Filter ({_listFilter.DisplayName()})",
                new Thickness(7, 3, 7, 3),
                minHeight: 26,
                minWidth: 26,
                fontSize: 11);
            System.Windows.Automation.AutomationProperties.SetName(sortFilterBtn, "Sort and filter items");
            rightControls.Children.Add(sortFilterBtn);

            if (showCompactCreate)
            {
                var addNoteBtn = SharedVaultUiBuilders.MakeProminentNoteButton(
                    "+ Note",
                    EffectiveTheme,
                    p,
                    () => CreateNewNote(),
                    canAccessVault,
                    $"New Note in {_navigation.DisplayTitle} (Ctrl+N)");
                addNoteBtn.MinHeight = 26;
                addNoteBtn.MinWidth = 26;
                addNoteBtn.Padding = new Thickness(7, 2.5, 7, 2.5);
                addNoteBtn.FontSize = 10.5;
                rightControls.Children.Add(addNoteBtn);

                var addFolderBtn = SharedVaultUiBuilders.MakeProminentFolderButton(
                    "+ Folder",
                    p,
                    PromptCreateFolder,
                    canAccessVault,
                    "New Folder (Ctrl+Shift+F)");
                addFolderBtn.MinHeight = 26;
                addFolderBtn.MinWidth = 26;
                addFolderBtn.Padding = new Thickness(7, 2.5, 7, 2.5);
                addFolderBtn.FontSize = 10.5;
                rightControls.Children.Add(addFolderBtn);
            }
        }
        DockPanel.SetDock(rightControls, Dock.Right);
        headerBar.Children.Add(rightControls);

        var leftHeader = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (showRailToggle)
        {
            var railBtn = SharedVaultUiBuilders.MakeCalmButton(
                "☰",
                _isRailDrawerOpen ? p.AccentSoft : PastelColor.FromHex(0x000000, 0.0),
                _isRailDrawerOpen ? p.Accent : p.PrimaryInk,
                p.AccentSoft,
                () =>
                {
                    _isRailDrawerOpen = !_isRailDrawerOpen;
                    RebuildMainContent();
                },
                true,
                "Toggle Folders & Sections Rail",
                new Thickness(6, 2.5, 6, 2.5),
                minHeight: 26,
                minWidth: 26,
                fontSize: 12);
            railBtn.Margin = new Thickness(0, 0, 5, 0);
            leftHeader.Children.Add(railBtn);
        }
        leftHeader.Children.Add(new TextBlock
        {
            Text = _navigation.DisplayTitle,
            FontWeight = FontWeights.Bold,
            FontSize = 13.8,
            Foreground = BrushOf(p.PrimaryInk),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = showCompactCreate ? 86 : 132,
            VerticalAlignment = VerticalAlignment.Center
        });
        headerBar.Children.Add(leftHeader);
        topBlock.Children.Add(headerBar);

        // Dismissible active-filter chip ONLY when a non-All filter is active
        if (!IsViewingTrash && _listFilter != NoteListFilter.All)
        {
            var chipBar = new DockPanel { Margin = new Thickness(12, 0, 12, 8) };
            var clearBtn = SharedVaultUiBuilders.MakeCalmButton(
                "✕ Clear",
                PastelColor.FromHex(0x000000, 0.0),
                p.SecondaryInk,
                p.AccentSoft,
                () =>
                {
                    _listFilter = NoteListFilter.All;
                    var m = FilteredNotes;
                    if (_selectedNoteId is null || m.All(n => n.Id != _selectedNoteId))
                    {
                        _selectedNoteId = m.FirstOrDefault()?.Id;
                    }
                    UpdateQuickPasteChip();
                    RebuildMainContent();
                },
                true,
                "Clear active filter",
                new Thickness(6, 1.5, 6, 1.5),
                minHeight: 22,
                minWidth: 22,
                fontSize: 10.5);
            DockPanel.SetDock(clearBtn, Dock.Right);
            chipBar.Children.Add(clearBtn);

            var activePill = MakePill($"Filter: {_listFilter.DisplayName()}", p.AccentSoft, p.Accent);
            activePill.HorizontalAlignment = WpfHorizontalAlignment.Left;
            chipBar.Children.Add(activePill);
            topBlock.Children.Add(chipBar);
        }

        DockPanel.SetDock(topBlock, Dock.Top);
        container.Children.Add(topBlock);

        var listStack = new StackPanel { Margin = new Thickness(8, 2, 8, 10) };
        if (filtered.Count == 0)
        {
            var empty = new StackPanel { Margin = new Thickness(10, 32, 10, 12), HorizontalAlignment = WpfHorizontalAlignment.Center };
            empty.Children.Add(new TextBlock
            {
                Text = IsViewingTrash
                    ? "Trash is empty"
                    : (!string.IsNullOrWhiteSpace(_searchQuery) || _listFilter != NoteListFilter.All ? "No matching items" : "No items yet"),
                FontWeight = FontWeights.SemiBold,
                FontSize = 13.5,
                Foreground = BrushOf(p.PrimaryInk),
                HorizontalAlignment = WpfHorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4)
            });
            empty.Children.Add(new TextBlock
            {
                Text = IsViewingTrash
                    ? "Deleted notes stay here for 30 days."
                    : (!string.IsNullOrWhiteSpace(_searchQuery) || _listFilter != NoteListFilter.All
                        ? "Try clearing your search or active filter."
                        : "Create a note or folder to get started."),
                FontSize = 11.5,
                Foreground = BrushOf(p.SecondaryInk),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 10)
            });
            if (!string.IsNullOrWhiteSpace(_searchQuery) || _listFilter != NoteListFilter.All)
            {
                var resetBtn = MakeActionButton("Clear search & filter", p.AccentSoft, p.Accent, () =>
                {
                    _searchQuery = string.Empty;
                    _listFilter = NoteListFilter.All;
                    _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
                    RebuildAll();
                });
                resetBtn.HorizontalAlignment = WpfHorizontalAlignment.Center;
                empty.Children.Add(resetBtn);
            }
            else if (showCompactCreate && canAccessVault)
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

    private void TriggerAutoTypeUnavailable()
    {
        var btn = MakeActionButton("⌨ Auto-Type", Palette.AccentSoft, Palette.Accent, () =>
        {
            _smartBanner = null;
            _vaultError = WindowsAutoTypeService.DisabledMessage;
            RebuildFooter();
        }, true, WindowsAutoTypeService.DisabledMessage);
        btn.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    private void DeleteOrTrashNote(NoteItem note)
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
    }

    private UIElement BuildNoteEditor(NoteItem note)
    {
        _liveTotpBindings.Clear();
        var p = Palette;
        var root = new DockPanel { Background = BrushOf(p.EditorBackground) };

        // Calm Title Block Header: Bold 18pt Title + Quiet Metadata Strip  |  Preview/Edit, Pin, •••
        var headerGrid = new Grid { Margin = new Thickness(20, 16, 20, 10) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleBlock = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleBox = new WpfTextBox
        {
            Text = note.Title,
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            BorderThickness = new Thickness(0),
            Background = WpfBrushes.Transparent,
            Foreground = BrushOf(p.PrimaryInk),
            CaretBrush = BrushOf(p.Accent),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        System.Windows.Automation.AutomationProperties.SetName(titleBox, "Note title");
        titleBox.TextChanged += (_, _) =>
        {
            note.Title = titleBox.Text;
            note.UpdatedAt = DateTimeOffset.UtcNow;
            ScheduleSave();
        };
        titleBlock.Children.Add(titleBox);

        // Quiet inline metadata strip: 📁 Folder · Category ▾ · Mode
        var metaStrip = new WrapPanel { Margin = new Thickness(0, 4, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        metaStrip.Children.Add(new TextBlock
        {
            Text = "📁",
            FontSize = 11,
            Foreground = BrushOf(p.SecondaryInk),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0)
        });

        var folderHost = new Grid { MinWidth = 66, MaxWidth = 140, VerticalAlignment = VerticalAlignment.Center };
        var folderPlaceholder = new TextBlock
        {
            Text = "Add folder…",
            FontSize = 11.8,
            Foreground = BrushOf(p.SecondaryInk, 0.65),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Visibility = string.IsNullOrWhiteSpace(note.NormalizedFolder) ? Visibility.Visible : Visibility.Collapsed
        };
        var folderBox = new WpfTextBox
        {
            Text = note.NormalizedFolder ?? string.Empty,
            FontSize = 11.8,
            Padding = new Thickness(0),
            Background = WpfBrushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = BrushOf(p.SecondaryInk),
            CaretBrush = BrushOf(p.Accent),
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Folder name (leave empty for unfiled)"
        };
        System.Windows.Automation.AutomationProperties.SetName(folderBox, "Folder");
        folderBox.TextChanged += (_, _) =>
        {
            folderPlaceholder.Visibility = string.IsNullOrWhiteSpace(folderBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        };
        void CommitFolderEdit()
        {
            var next = string.IsNullOrWhiteSpace(folderBox.Text) ? null : folderBox.Text.Trim();
            if (string.Equals(next, note.NormalizedFolder, StringComparison.Ordinal)) return;
            note.Folder = next;
            note.UpdatedAt = DateTimeOffset.UtcNow;
            ScheduleSave();
            RebuildMainContent();
        }
        folderBox.LostFocus += (_, _) => CommitFolderEdit();
        folderBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitFolderEdit(); e.Handled = true; } };
        folderHost.Children.Add(folderPlaceholder);
        folderHost.Children.Add(folderBox);
        metaStrip.Children.Add(folderHost);

        metaStrip.Children.Add(new TextBlock
        {
            Text = " · ",
            FontSize = 11.8,
            Foreground = BrushOf(p.SecondaryInk, 0.7),
            VerticalAlignment = VerticalAlignment.Center
        });

        WpfButton? catBtn = null;
        catBtn = SharedVaultUiBuilders.MakeCalmButton(
            $"{note.Category.DisplayName()} ▾",
            PastelColor.FromHex(0x000000, 0.0),
            p.SecondaryInk,
            p.AccentSoft,
            () =>
            {
                if (catBtn is null) return;
                var menu = new WpfContextMenu();
                foreach (var c in Enum.GetValues<NoteCategory>())
                {
                    var opt = c;
                    AddMenuItem(menu, (note.Category == opt ? "✓ " : "   ") + opt.DisplayName(), () =>
                    {
                        note.Category = opt;
                        note.UpdatedAt = DateTimeOffset.UtcNow;
                        ScheduleSave();
                        RebuildMainContent();
                    });
                }
                menu.PlacementTarget = catBtn;
                menu.IsOpen = true;
            },
            true,
            "Change note category",
            new Thickness(5, 1.5, 5, 1.5),
            minHeight: 22,
            minWidth: 22,
            fontSize: 11.8);
        catBtn.FontWeight = FontWeights.Normal;
        catBtn.Margin = new Thickness(0);
        metaStrip.Children.Add(catBtn);

        metaStrip.Children.Add(new TextBlock
        {
            Text = " · ",
            FontSize = 11.8,
            Foreground = BrushOf(p.SecondaryInk, 0.7),
            VerticalAlignment = VerticalAlignment.Center
        });

        WpfButton? modeBtn = null;
        modeBtn = SharedVaultUiBuilders.MakeCalmButton(
            note.Mode == NoteMode.Basic ? "Basic ▾" : "✨ Credential Paste ▾",
            note.Mode == NoteMode.CredentialPaste ? p.AccentSoft : PastelColor.FromHex(0x000000, 0.0),
            note.Mode == NoteMode.CredentialPaste ? p.Accent : p.SecondaryInk,
            p.AccentSoft,
            () =>
            {
                if (modeBtn is null) return;
                var menu = new WpfContextMenu();
                AddMenuItem(menu, (note.Mode == NoteMode.Basic ? "✓ " : "   ") + "Basic Note", () => SetNoteMode(note, NoteMode.Basic));
                AddMenuItem(menu, (note.Mode == NoteMode.CredentialPaste ? "✓ " : "   ") + "✨ Credential Paste (Auto-Sort)", () => SetNoteMode(note, NoteMode.CredentialPaste));
                menu.PlacementTarget = modeBtn;
                menu.IsOpen = true;
            },
            true,
            "Switch note mode (Basic or Credential Paste)",
            new Thickness(5, 1.5, 5, 1.5),
            minHeight: 22,
            minWidth: 22,
            fontSize: 11.8);
        modeBtn.FontWeight = note.Mode == NoteMode.CredentialPaste ? FontWeights.SemiBold : FontWeights.Normal;
        modeBtn.Margin = new Thickness(0);
        metaStrip.Children.Add(modeBtn);

        titleBlock.Children.Add(metaStrip);
        Grid.SetColumn(titleBlock, 0);
        headerGrid.Children.Add(titleBlock);

        // Right: ONLY 3 clean buttons (Preview/Edit, Pin, •••)
        var rightBtns = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(12, 2, 0, 0)
        };
        rightBtns.Children.Add(MakeActionButton(
            _isPreviewMode ? "✎ Edit" : "Preview",
            _isPreviewMode ? p.AccentSoft : p.IdleCard,
            _isPreviewMode ? p.Accent : p.PrimaryInk,
            () =>
            {
                _isPreviewMode = !_isPreviewMode;
                RebuildMainContent();
            },
            true,
            _isPreviewMode ? "Switch back to editing" : "Toggle Markdown Preview & Interactive Checklists"));

        rightBtns.Children.Add(MakeActionButton(
            note.IsPinned ? "★" : "☆",
            note.IsPinned ? p.AccentSoft : p.IdleCard,
            note.IsPinned ? p.Accent : p.SecondaryInk,
            () =>
            {
                note.IsPinned = !note.IsPinned;
                note.UpdatedAt = DateTimeOffset.UtcNow;
                ScheduleSave();
                RebuildMainContent();
            },
            true,
            note.IsPinned ? "Remove from Favorites" : "Pin to Favorites"));

        WpfButton? moreBtn = null;
        moreBtn = MakeActionButton("•••", p.IdleCard, p.PrimaryInk, () =>
        {
            if (moreBtn is null) return;
            var menu = new WpfContextMenu();

            if (AutoTypeSequenceParser.BuildLoginSteps(note) is { Count: > 0 })
            {
                AddMenuItem(menu, "⌨ Auto-Type", TriggerAutoTypeUnavailable);
                AddMenuItem(menu, "⚙ Customize Auto-Type Sequence…", () =>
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
                });
            }

            if (WindowsTerminalLauncher.InferSshTarget(note) is not null || note.NormalizedFolder is not null)
            {
                AddMenuItem(menu, ">_ Open SSH / Terminal", () =>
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
                });
            }

            if (note.Revisions.Count > 0)
            {
                var revMenu = new System.Windows.Controls.MenuItem { Header = $"🕒 Revisions ({note.Revisions.Count})" };
                foreach (var rev in note.Revisions)
                {
                    var snap = rev;
                    SharedVaultUiBuilders.AddMenuItem(revMenu, $"Restore: {snap.SavedAt.ToLocalTime():MMM d HH:mm} — {snap.Title} ({snap.Body.Length} chars)", () =>
                    {
                        note.RestoreRevision(snap);
                        CaptureSecretBaselines();
                        FlushSave();
                        _smartBanner = "Restored previous note revision";
                        RebuildAll();
                    });
                }
                menu.Items.Add(revMenu);
            }

            var attachLabel = note.Attachments.Count > 0
                ? $"📎 Attach Encrypted File… ({note.Attachments.Count})"
                : "📎 Attach Encrypted File…";
            AddMenuItem(menu, attachLabel, () => PromptAttachFileToNote(note));
            AddMenuItem(menu, "📷 Import QR 2FA…", () => ImportQr2FaIntoNote(note));

            menu.Items.Add(new Separator());
            if (!string.IsNullOrEmpty(note.AsDotEnvLines()))
            {
                AddMenuItem(menu, "Copy as .env", () =>
                    _clipboard.CopySecret(note.AsDotEnvLines(), $"{note.Title} .env", _settings.ClipboardClear));
            }
            menu.Items.Add(SharedVaultUiBuilders.BuildNoteExportSubMenu(
                note,
                isReadOnly: false,
                (n, fmt, redact) => PromptExportNote(n, fmt, redact),
                (n, fmt, redact) => CopyNoteExport(n, fmt, redact)));

            menu.Items.Add(new Separator());
            if (note.IsTrashed)
            {
                AddMenuItem(menu, "Restore Note from Trash", () =>
                {
                    note.DeletedAt = null;
                    note.UpdatedAt = DateTimeOffset.UtcNow;
                    FlushSave();
                    _smartBanner = $"Restored \"{note.Title}\" from Trash";
                    RebuildAll();
                });
                AddMenuItem(menu, "🗑 Delete Permanently…", () => DeleteOrTrashNote(note));
            }
            else
            {
                AddMenuItem(menu, "🗑 Move to Trash", () => DeleteOrTrashNote(note));
            }

            menu.PlacementTarget = moreBtn;
            menu.IsOpen = true;
        }, true, "More note actions");
        rightBtns.Children.Add(moreBtn);

        Grid.SetColumn(rightBtns, 1);
        headerGrid.Children.Add(rightBtns);

        DockPanel.SetDock(headerGrid, Dock.Top);
        root.Children.Add(headerGrid);

        // Scrollable Body: Secrets above Notes (when present & not CredentialPaste), quiet bottom timestamps
        var bodyStack = new StackPanel { Margin = new Thickness(20, 4, 20, 18) };

        if (note.IsTrashed)
        {
            var trashBanner = new Border
            {
                Background = BrushOf(PastelColor.FromHex(0xFCE0E4)),
                BorderBrush = BrushOf(PastelColor.FromHex(0xE89AA6)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(11, 8, 11, 8),
                Margin = new Thickness(0, 0, 0, 12)
            };
            var tbDock = new DockPanel();
            var tbBtns = new StackPanel { Orientation = WpfOrientation.Horizontal };
            tbBtns.Children.Add(MakeActionButton("Restore Note", p.AccentSoft, p.Accent, () =>
            {
                note.DeletedAt = null;
                note.UpdatedAt = DateTimeOffset.UtcNow;
                FlushSave();
                _smartBanner = $"Restored \"{note.Title}\" from Trash";
                RebuildAll();
            }));
            tbBtns.Children.Add(MakeActionButton("Delete Forever", p.IdleCard, PastelColor.FromHex(0xB82638), () => DeleteOrTrashNote(note)));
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
                Padding = new Thickness(11, 8, 11, 8),
                Margin = new Thickness(0, 0, 0, 10)
            };
            var bDock = new DockPanel();
            var sortNowBtn = MakeActionButton("Sort Now", p.SecretRowBackground, p.Accent, () => SmartSortNote(note, note.Body));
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

        UIElement BuildAddSecretControls()
        {
            var row = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(SharedVaultUiBuilders.MakeCalmButton(
                "+ Add Secret",
                PastelColor.FromHex(0x000000, 0.0),
                p.Accent,
                p.AccentSoft,
                () =>
                {
                    var entry = new SecretEntry { Label = "Secret", Value = string.Empty, IsMaskedByDefault = true };
                    _revealedSecretIds.Add(entry.Id);
                    note.Secrets.Add(entry);
                    note.UpdatedAt = DateTimeOffset.UtcNow;
                    ScheduleSave();
                    RebuildMainContent();
                },
                true,
                "Add a masked secret field",
                new Thickness(7, 2.5, 7, 2.5),
                minHeight: 24,
                minWidth: 24,
                fontSize: 11));
            row.Children.Add(SharedVaultUiBuilders.MakeCalmButton(
                "+ Add 2FA",
                PastelColor.FromHex(0x000000, 0.0),
                p.SecondaryInk,
                p.AccentSoft,
                () =>
                {
                    var entry = new SecretEntry { Label = "2FA (TOTP)", Value = string.Empty, IsMaskedByDefault = true };
                    _revealedSecretIds.Add(entry.Id);
                    note.Secrets.Add(entry);
                    note.UpdatedAt = DateTimeOffset.UtcNow;
                    ScheduleSave();
                    RebuildMainContent();
                },
                true,
                "Add a 2FA (TOTP) authenticator field",
                new Thickness(7, 2.5, 7, 2.5),
                minHeight: 24,
                minWidth: 24,
                fontSize: 11));
            return row;
        }

        UIElement BuildSecretsSection()
        {
            var secPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var secHdr = new DockPanel { Margin = new Thickness(2, 0, 0, 6) };
            var addBtns = BuildAddSecretControls();
            DockPanel.SetDock(addBtns, Dock.Right);
            secHdr.Children.Add(addBtns);
            secHdr.Children.Add(new TextBlock
            {
                Text = "SECRETS",
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushOf(p.SecondaryInk),
                VerticalAlignment = VerticalAlignment.Center
            });
            secPanel.Children.Add(secHdr);

            var reusedSet = VaultHygiene.ReusedSecretIds(_notes);
            var quickTargetId = !string.IsNullOrWhiteSpace(_searchQuery) ? note.BestMatchingSecret(_searchQuery)?.Id : null;
            _secretsStackHost = new StackPanel();
            foreach (var entry in note.Secrets)
            {
                _secretsStackHost.Children.Add(BuildSecretRow(note, entry, reusedSet.Contains(entry.Id), quickTargetId == entry.Id));
            }
            secPanel.Children.Add(_secretsStackHost);
            return secPanel;
        }

        UIElement BuildNotesCard(bool compact)
        {
            if (_isPreviewMode)
            {
                return BuildMarkdownPreviewBox(note);
            }

            var cardStack = new StackPanel();
            cardStack.Children.Add(new TextBlock
            {
                Text = note.Mode == NoteMode.CredentialPaste ? "Credential Paste" : "Notes",
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = BrushOf(p.SecondaryInk),
                Margin = new Thickness(0, 0, 0, 4)
            });

            var editorHost = new Grid();
            var bodyPlaceholder = new TextBlock
            {
                Text = note.Mode == NoteMode.CredentialPaste ? "Paste .env lines or credentials to auto-sort…" : "Add a note…",
                FontSize = 12.5,
                Foreground = BrushOf(p.SecondaryInk, 0.65),
                IsHitTestVisible = false,
                Margin = new Thickness(2, 1, 0, 0),
                Visibility = string.IsNullOrEmpty(note.Body) ? Visibility.Visible : Visibility.Collapsed
            };
            var bodyEditor = new WpfTextBox
            {
                Text = note.Body,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = compact ? 64 : 168,
                MaxHeight = 250,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = note.Mode == NoteMode.CredentialPaste ? MonoFont : UiFont,
                FontSize = 12.5,
                Padding = new Thickness(0),
                Background = WpfBrushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = BrushOf(p.PrimaryInk),
                CaretBrush = BrushOf(p.Accent)
            };
            System.Windows.Automation.AutomationProperties.SetName(bodyEditor, "Note body");
            bodyEditor.TextChanged += (_, _) =>
            {
                bodyPlaceholder.Visibility = string.IsNullOrEmpty(bodyEditor.Text) ? Visibility.Visible : Visibility.Collapsed;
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
            editorHost.Children.Add(bodyPlaceholder);
            editorHost.Children.Add(bodyEditor);
            cardStack.Children.Add(editorHost);

            return new Border
            {
                Background = BrushOf(p.SecretRowBackground, 0.9),
                BorderBrush = BrushOf(p.Border, 0.65),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 9, 12, 10),
                Margin = new Thickness(0, 0, 0, 10),
                Child = cardStack
            };
        }

        var secretsFirst = note.Secrets.Count > 0 && note.Mode != NoteMode.CredentialPaste;
        if (secretsFirst)
        {
            bodyStack.Children.Add(BuildSecretsSection());
            bodyStack.Children.Add(BuildNotesCard(compact: true));
        }
        else
        {
            bodyStack.Children.Add(BuildNotesCard(compact: false));
            if (note.Secrets.Count > 0)
            {
                bodyStack.Children.Add(BuildSecretsSection());
            }
            else
            {
                var emptySecretsBar = new StackPanel
                {
                    Orientation = WpfOrientation.Horizontal,
                    Margin = new Thickness(0, 0, 0, 8)
                };
                emptySecretsBar.Children.Add(BuildAddSecretControls());
                bodyStack.Children.Add(emptySecretsBar);
            }
        }

        if (note.Attachments.Count > 0)
        {
            bodyStack.Children.Add(BuildAttachmentsPanel(note));
        }

        // Quiet Created · Last modified timestamps at bottom
        var metaGrid = new Grid { Margin = new Thickness(2, 10, 2, 4) };
        metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var createdStack = new StackPanel();
        createdStack.Children.Add(new TextBlock { Text = "Created", FontSize = 10.5, Foreground = BrushOf(p.SecondaryInk, 0.75) });
        createdStack.Children.Add(new TextBlock { Text = note.CreatedAt.ToLocalTime().ToString("MMM d, yyyy 'at' h:mm tt"), FontSize = 11, Foreground = BrushOf(p.SecondaryInk), Margin = new Thickness(0, 1, 0, 0) });
        Grid.SetColumn(createdStack, 0);
        metaGrid.Children.Add(createdStack);

        var updatedStack = new StackPanel();
        updatedStack.Children.Add(new TextBlock { Text = "Last modified", FontSize = 10.5, Foreground = BrushOf(p.SecondaryInk, 0.75) });
        updatedStack.Children.Add(new TextBlock { Text = note.UpdatedAt.ToLocalTime().ToString("MMM d, yyyy 'at' h:mm tt"), FontSize = 11, Foreground = BrushOf(p.SecondaryInk), Margin = new Thickness(0, 1, 0, 0) });
        Grid.SetColumn(updatedStack, 1);
        metaGrid.Children.Add(updatedStack);
        bodyStack.Children.Add(metaGrid);

        root.AllowDrop = true;
        root.Drop += (_, e) =>
        {
            if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
                e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
            {
                AttachFilesToNote(note, files);
            }
        };

        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = bodyStack });
        return root;
    }

    private Border BuildSecretRow(NoteItem note, SecretEntry entry, bool isReused, bool isQuickTarget)
    {
        var p = Palette;
        var revealed = !entry.IsMaskedByDefault || _revealedSecretIds.Contains(entry.Id);
        var isTotpField = TotpGenerator.ConfigurationFor(entry) is not null;
        var totpSnap = !revealed ? TotpGenerator.SnapshotFor(entry) : null;
        var jwtInfo = DevCryptoToolkit.InspectJwt(entry.Value);

        var rowBorder = new Border
        {
            Background = BrushOf(p.SecretRowBackground),
            BorderBrush = BrushOf(isQuickTarget ? p.Accent : p.Border, isQuickTarget ? 0.95 : 0.65),
            BorderThickness = new Thickness(isQuickTarget ? 1.4 : 1.0),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 8)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Stacked Field Label above monospaced Value / Dots / Live 2FA code
        var fieldStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };

        var labelRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var labelBox = new WpfTextBox
        {
            Text = entry.Label,
            FontFamily = UiFont,
            FontSize = 11.2,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Background = WpfBrushes.Transparent,
            Foreground = BrushOf(p.SecondaryInk),
            CaretBrush = BrushOf(p.Accent),
            MinWidth = 70,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        System.Windows.Automation.AutomationProperties.SetName(labelBox, "Secret field label");
        labelBox.TextChanged += (_, _) => { entry.Label = labelBox.Text; note.UpdatedAt = DateTimeOffset.UtcNow; ScheduleSave(); };
        labelRow.Children.Add(labelBox);

        if (isReused)
        {
            labelRow.Children.Add(MakePill("Reused", PastelColor.FromHex(0xEFE0FA), PastelColor.FromHex(0x8842A8)));
        }
        if (entry.GetExpiryState() is { } exp)
        {
            var bg = exp.Kind == SecretExpiryKind.Expired ? PastelColor.FromHex(0xFCE0E4) : PastelColor.FromHex(0xFDEFD4);
            var fg = exp.Kind == SecretExpiryKind.Expired ? PastelColor.FromHex(0xB82638) : PastelColor.FromHex(0xA86012);
            labelRow.Children.Add(MakePill(exp.BadgeLabel, bg, fg));
        }
        if (jwtInfo is not null)
        {
            var expired = jwtInfo.IsExpired();
            labelRow.Children.Add(MakePill(
                expired ? "JWT!" : "JWT",
                expired ? PastelColor.FromHex(0xFCE0E4) : p.AccentSoft,
                expired ? PastelColor.FromHex(0xB82638) : p.Accent,
                mono: true));
        }
        fieldStack.Children.Add(labelRow);

        UIElement valueCell;
        if (revealed)
        {
            var valBox = new WpfTextBox
            {
                Text = entry.Value,
                FontFamily = MonoFont,
                FontSize = 13,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Background = WpfBrushes.Transparent,
                Foreground = BrushOf(p.PrimaryInk),
                CaretBrush = BrushOf(p.Accent),
                Margin = new Thickness(0, 3, 0, 0),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            System.Windows.Automation.AutomationProperties.SetName(valBox, $"{entry.Label} value");
            valBox.TextChanged += (_, _) => { entry.Value = valBox.Text; note.UpdatedAt = DateTimeOffset.UtcNow; ScheduleSave(); };
            valueCell = valBox;
        }
        else if (totpSnap is { } snap)
        {
            var totpPanel = new StackPanel
            {
                Orientation = WpfOrientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 3, 0, 0),
                Cursor = WpfCursors.Hand
            };
            var codeTb = new TextBlock
            {
                Text = $"⏱ {snap.FormattedCode}",
                FontFamily = MonoFont,
                FontSize = 14,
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
            valueCell = totpPanel;
        }
        else
        {
            var maskText = new TextBlock
            {
                Text = string.IsNullOrEmpty(entry.Value) ? "Empty secret" : "••••••••••••",
                FontFamily = MonoFont,
                FontSize = 13,
                Foreground = BrushOf(string.IsNullOrEmpty(entry.Value) ? p.SecondaryInk : p.PrimaryInk),
                Margin = new Thickness(0, 3, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = WpfCursors.Hand
            };
            maskText.MouseLeftButtonUp += (_, _) => CopySecretEntry(entry);
            valueCell = maskText;
        }
        fieldStack.Children.Add(valueCell);
        Grid.SetColumn(fieldStack, 0);
        grid.Children.Add(fieldStack);

        // Right: ONLY 3 calm controls (Reveal 👁, Copy, ••• menu)
        var right = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var revealBtn = SharedVaultUiBuilders.MakeCalmButton(
            revealed ? "🙈" : "👁",
            PastelColor.FromHex(0x000000, 0.0),
            p.SecondaryInk,
            p.AccentSoft,
            () =>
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
            },
            true,
            revealed ? $"Hide {entry.Label}" : $"Reveal / edit {entry.Label}",
            new Thickness(7, 4, 7, 4),
            minHeight: 30,
            minWidth: 30,
            fontSize: 12);
        right.Children.Add(revealBtn);

        var copyBtn = SharedVaultUiBuilders.MakeCalmButton(
            totpSnap is not null ? "Copy 2FA" : "Copy",
            p.AccentSoft,
            p.Accent,
            p.SelectedCard,
            () => CopySecretEntry(entry),
            true,
            totpSnap is not null ? $"Copy live 2FA code for {entry.Label}" : $"Copy {entry.Label}",
            new Thickness(10, 4, 10, 4),
            minHeight: 30,
            minWidth: 30,
            fontSize: 11.2);
        right.Children.Add(copyBtn);

        WpfButton? rowMoreBtn = null;
        rowMoreBtn = SharedVaultUiBuilders.MakeCalmButton(
            "•••",
            PastelColor.FromHex(0x000000, 0.0),
            p.SecondaryInk,
            p.AccentSoft,
            () =>
            {
                if (rowMoreBtn is null) return;
                var menu = new WpfContextMenu();
                SharedVaultUiBuilders.AddMenuItem(menu, "⌨ Auto-Type", TriggerAutoTypeUnavailable, !string.IsNullOrEmpty(entry.Value));
                if (!isTotpField)
                {
                    AddMenuItem(menu, "✨ Generate & Rotate Random Secret", () =>
                    {
                        var prev = entry.Value;
                        entry.Value = VaultStore.GenerateRandomSecret(24, includeSymbols: true);
                        entry.RecordRotation(prev);
                        _baselineSecretValues[entry.Id] = entry.Value;
                        _revealedSecretIds.Add(entry.Id);
                        FlushSave();
                        RebuildMainContent();
                    });
                    AddMenuItem(menu, "🎲 Generate Memorable Passphrase", () =>
                    {
                        var prev = entry.Value;
                        entry.Value = VaultStore.GenerateMemorablePassphrase();
                        entry.RecordRotation(prev);
                        _baselineSecretValues[entry.Id] = entry.Value;
                        _revealedSecretIds.Add(entry.Id);
                        FlushSave();
                        RebuildMainContent();
                    });
                }
                else
                {
                    AddMenuItem(menu, "Copy Raw 2FA Seed", () => CopySecretEntry(entry, forceRawSeed: true));
                }

                AddMenuItem(menu, "🕒 Expiry & Rotation History…", () =>
                {
                    _lifecycleTarget = (note.Id, entry.Id);
                    _overlay = OverlayMode.SecretLifecycle;
                    RebuildMainContent();
                });

                if (jwtInfo is not null)
                {
                    AddMenuItem(menu, $"🔍 Inspect JWT Claims… ({jwtInfo.Algorithm} · {jwtInfo.ExpirySummary()})", () =>
                    {
                        _isPresentingDialog = true;
                        WindowsPromptHelper.ShowJwtInspectorDialog(this, jwtInfo, entry.Label);
                        _isPresentingDialog = false;
                    });
                }

                menu.Items.Add(new Separator());
                AddMenuItem(menu, "🗑 Remove Field", () =>
                {
                    note.Secrets.RemoveAll(s => s.Id == entry.Id);
                    note.UpdatedAt = DateTimeOffset.UtcNow;
                    ScheduleSave();
                    RebuildMainContent();
                });

                menu.PlacementTarget = rowMoreBtn;
                menu.IsOpen = true;
            },
            true,
            $"More actions for {entry.Label}",
            new Thickness(7, 4, 7, 4),
            minHeight: 30,
            minWidth: 30,
            fontSize: 11.5);
        right.Children.Add(rowMoreBtn);

        Grid.SetColumn(right, 1);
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
