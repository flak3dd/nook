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

            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(268) });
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

        // Single prominent home for + New Note and + New Folder
        var topStack = new StackPanel { Margin = new Thickness(10, 12, 10, 4) };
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
            "+ New Folder",
            p,
            PromptCreateFolder,
            canEdit,
            _isReadOnly ? "Disabled in read-only mode" : "New Folder (Ctrl+Shift+F)");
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

        var trashWrap = new StackPanel { Margin = new Thickness(10, 4, 10, 10) };
        trashWrap.Children.Add(new Border { Height = 1, Background = BrushOf(p.Border, 0.45), Margin = new Thickness(0, 0, 0, 6) });
        trashWrap.Children.Add(BuildRailNavButton("Trash", "🗑", TrashedNotes.Count, VaultNavigation.Trash));
        DockPanel.SetDock(trashWrap, Dock.Bottom);
        dock.Children.Add(trashWrap);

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
        var reused = ReusedSecretIds;
        var filtered = FilteredNotes;
        var canEdit = !_isLocked && !_needsFirstRunSetup && !_isReadOnly;
        var railVisible = _currentLayout == WorkspaceColumnLayout.ThreeColumn || _isRailDrawerOpen;
        var showCompactCreate = !railVisible && !IsViewingTrash && !_isReadOnly;
        var container = new DockPanel { Background = BrushOf(p.WindowBackground, 0.82) };

        // Calm single header row: [☰] Section Heading  |  Sort & Filter ▾  [+ Note  + Folder only when rail collapsed]
        var topBlock = new StackPanel();
        var headerBar = new DockPanel { Margin = new Thickness(12, 10, 12, 8) };

        var rightControls = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (IsViewingTrash)
        {
            if (TrashedNotes.Count > 0 && !_isReadOnly)
            {
                var emptyBtn = MakeBtn("Empty Trash", PastelColor.FromHex(0xFCE0E4), PastelColor.FromHex(0x9E1E2E), EmptyTrash, canEdit, "Permanently delete all items in Trash");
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
                    canEdit,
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
                    canEdit,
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

        var sideStack = new StackPanel { Margin = new Thickness(8, 2, 8, 10) };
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
                        : (_isReadOnly ? "This section has no notes." : "Create a note or folder to get started.")),
                FontSize = 11.5,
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
            else if (showCompactCreate && canEdit)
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

    private void DeleteOrTrashNote(NoteItem note)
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
    }

    private UIElement BuildEditor(NoteItem note, HashSet<Guid> reused)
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
            IsReadOnly = _isReadOnly,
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
            if (_isReadOnly) return;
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
            Text = _isReadOnly ? "Unfiled" : "Add folder…",
            FontSize = 11.8,
            Foreground = BrushOf(p.SecondaryInk, 0.65),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Visibility = string.IsNullOrWhiteSpace(note.NormalizedFolder) ? Visibility.Visible : Visibility.Collapsed
        };
        var folderBox = new WpfTextBox
        {
            IsReadOnly = _isReadOnly,
            Text = note.NormalizedFolder ?? string.Empty,
            FontSize = 11.8,
            Padding = new Thickness(0),
            Background = WpfBrushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = BrushOf(p.SecondaryInk),
            CaretBrush = BrushOf(p.Accent),
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = _isReadOnly ? "Folder (read-only)" : "Folder name (leave empty for unfiled)"
        };
        System.Windows.Automation.AutomationProperties.SetName(folderBox, "Folder");
        folderBox.TextChanged += (_, _) =>
        {
            folderPlaceholder.Visibility = string.IsNullOrWhiteSpace(folderBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        };
        void CommitFolderEdit()
        {
            if (_isReadOnly) return;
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
            _isReadOnly ? note.Category.DisplayName() : $"{note.Category.DisplayName()} ▾",
            PastelColor.FromHex(0x000000, 0.0),
            p.SecondaryInk,
            p.AccentSoft,
            () =>
            {
                if (_isReadOnly || catBtn is null) return;
                var menu = new WpfContextMenu();
                foreach (var c in Enum.GetValues<NoteCategory>())
                {
                    var opt = c;
                    AddMenuItem(menu, (note.Category == opt ? "✓ " : "   ") + opt.DisplayName(), () =>
                    {
                        if (_isReadOnly) return;
                        note.Category = opt;
                        note.UpdatedAt = DateTimeOffset.UtcNow;
                        ScheduleSave();
                        RebuildMainContent();
                    });
                }
                menu.PlacementTarget = catBtn;
                menu.IsOpen = true;
            },
            !_isReadOnly,
            _isReadOnly ? "Category (read-only)" : "Change note category",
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
            note.Mode == NoteMode.Basic ? (_isReadOnly ? "Basic" : "Basic ▾") : (_isReadOnly ? "✨ Credential Paste" : "✨ Credential Paste ▾"),
            note.Mode == NoteMode.CredentialPaste ? p.AccentSoft : PastelColor.FromHex(0x000000, 0.0),
            note.Mode == NoteMode.CredentialPaste ? p.Accent : p.SecondaryInk,
            p.AccentSoft,
            () =>
            {
                if (_isReadOnly || modeBtn is null) return;
                var menu = new WpfContextMenu();
                AddMenuItem(menu, (note.Mode == NoteMode.Basic ? "✓ " : "   ") + "Basic Note", () =>
                {
                    if (_isReadOnly) return;
                    note.Mode = NoteMode.Basic;
                    note.UpdatedAt = DateTimeOffset.UtcNow;
                    ScheduleSave();
                    RebuildMainContent();
                });
                AddMenuItem(menu, (note.Mode == NoteMode.CredentialPaste ? "✓ " : "   ") + "✨ Credential Paste (Auto-Sort)", () =>
                {
                    if (_isReadOnly) return;
                    note.Mode = NoteMode.CredentialPaste;
                    note.UpdatedAt = DateTimeOffset.UtcNow;
                    ScheduleSave();
                    RebuildMainContent();
                });
                menu.PlacementTarget = modeBtn;
                menu.IsOpen = true;
            },
            !_isReadOnly,
            _isReadOnly ? "Note mode (read-only)" : "Switch note mode (Basic or Credential Paste)",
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
        rightBtns.Children.Add(MakeBtn(
            _isPreviewMode ? "✎ Edit" : "Preview",
            _isPreviewMode ? p.AccentSoft : p.IdleCard,
            _isPreviewMode ? p.Accent : p.PrimaryInk,
            () => { _isPreviewMode = !_isPreviewMode; RebuildMainContent(); },
            true,
            _isPreviewMode ? "Switch back to editing" : "Toggle Markdown Preview & Interactive Checklists"));

        rightBtns.Children.Add(MakeBtn(
            note.IsPinned ? "★" : "☆",
            note.IsPinned ? p.AccentSoft : p.IdleCard,
            note.IsPinned ? p.Accent : p.SecondaryInk,
            () =>
            {
                if (_isReadOnly) return;
                note.IsPinned = !note.IsPinned;
                note.UpdatedAt = DateTimeOffset.UtcNow;
                ScheduleSave();
                RebuildMainContent();
            },
            !_isReadOnly,
            _isReadOnly ? "Disabled in read-only mode" : (note.IsPinned ? "Remove from Favorites" : "Pin to Favorites")));

        WpfButton? moreBtn = null;
        moreBtn = MakeBtn("•••", p.IdleCard, p.PrimaryInk, () =>
        {
            if (moreBtn is null) return;
            var menu = new WpfContextMenu();

            if (AutoTypeSequenceParser.BuildLoginSteps(note) is { Count: > 0 })
            {
                AddMenuItem(menu, "⌨ Auto-Type", AutoTypeUnavailable);
                SharedVaultUiBuilders.AddMenuItem(menu, "⚙ Customize Auto-Type Sequence…", () =>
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
                }, !_isReadOnly);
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
                    else if (note.NormalizedFolder is { } fn) LaunchPortableFolderTerminal(fn);
                    RebuildFooter();
                });
            }

            if (note.Revisions.Count > 0)
            {
                var revMenu = new System.Windows.Controls.MenuItem { Header = $"🕒 Revisions ({note.Revisions.Count})", IsEnabled = !_isReadOnly };
                foreach (var rev in note.Revisions)
                {
                    var snap = rev;
                    SharedVaultUiBuilders.AddMenuItem(revMenu, $"Restore: {snap.SavedAt.ToLocalTime():MMM d HH:mm} — {snap.Title}", () =>
                    {
                        if (_isReadOnly) return;
                        note.RestoreRevision(snap);
                        CaptureNoteBaselines();
                        FlushSave();
                        _smartBanner = "Restored previous note revision";
                        RebuildAll();
                    }, !_isReadOnly);
                }
                menu.Items.Add(revMenu);
            }

            var attachLabel = note.Attachments.Count > 0
                ? $"📎 Attach Encrypted File… ({note.Attachments.Count})"
                : "📎 Attach Encrypted File…";
            SharedVaultUiBuilders.AddMenuItem(menu, attachLabel, () => PromptAttachFileToNote(note), !_isReadOnly);
            SharedVaultUiBuilders.AddMenuItem(menu, "📷 Import QR 2FA…", () => ImportQr2FaIntoNote(note), !_isReadOnly);

            menu.Items.Add(new Separator());
            if (!string.IsNullOrEmpty(note.AsDotEnvLines()))
            {
                AddMenuItem(menu, "Copy as .env", () =>
                    _clipboard.CopySecret(note.AsDotEnvLines(), $"{note.Title} .env", _settings.ClipboardClear));
            }
            menu.Items.Add(SharedVaultUiBuilders.BuildNoteExportSubMenu(
                note,
                isReadOnly: _isReadOnly,
                (n, fmt, redact) => PromptExportNote(n, fmt, redact),
                (n, fmt, redact) => CopyNoteExport(n, fmt, redact)));

            if (!_isReadOnly)
            {
                menu.Items.Add(new Separator());
                if (note.IsTrashed)
                {
                    AddMenuItem(menu, "Restore Note from Trash", () =>
                    {
                        if (_isReadOnly) return;
                        note.DeletedAt = null;
                        note.UpdatedAt = DateTimeOffset.UtcNow;
                        FlushSave();
                        _smartBanner = $"Restored \"{note.Title}\"";
                        RebuildAll();
                    });
                    AddMenuItem(menu, "🗑 Delete Permanently", () => DeleteOrTrashNote(note));
                }
                else
                {
                    AddMenuItem(menu, "🗑 Move to Trash", () => DeleteOrTrashNote(note));
                }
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
        var stack = new StackPanel { Margin = new Thickness(20, 4, 20, 18) };

        if (note.IsTrashed)
        {
            var tbDock = new DockPanel();
            var tbBtns = new StackPanel { Orientation = WpfOrientation.Horizontal };
            tbBtns.Children.Add(MakeBtn("Restore Note", p.AccentSoft, p.Accent, () => { if (_isReadOnly) return; note.DeletedAt = null; note.UpdatedAt = DateTimeOffset.UtcNow; FlushSave(); _smartBanner = $"Restored \"{note.Title}\""; RebuildAll(); }, !_isReadOnly));
            tbBtns.Children.Add(MakeBtn("Delete Forever", p.IdleCard, PastelColor.FromHex(0xB82638), () => DeleteOrTrashNote(note), !_isReadOnly));
            DockPanel.SetDock(tbBtns, Dock.Right);
            tbDock.Children.Add(tbBtns);
            tbDock.Children.Add(new TextBlock { Text = "🗑 In Trash (auto-purged after 30 days)", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(PastelColor.FromHex(0x9E2030)), VerticalAlignment = VerticalAlignment.Center });
            stack.Children.Add(new Border { Background = BrushOf(PastelColor.FromHex(0xFCE0E4)), CornerRadius = new CornerRadius(10), Padding = new Thickness(11, 8, 11, 8), Margin = new Thickness(0, 0, 0, 12), Child = tbDock });
        }

        UIElement BuildAddSecretControls()
        {
            var row = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (_isReadOnly) return row;
            row.Children.Add(SharedVaultUiBuilders.MakeCalmButton(
                "+ Add Secret",
                PastelColor.FromHex(0x000000, 0.0),
                p.Accent,
                p.AccentSoft,
                () =>
                {
                    if (_isReadOnly) return;
                    var e = new SecretEntry { Label = "Secret", IsMaskedByDefault = true };
                    _revealedSecretIds.Add(e.Id);
                    note.Secrets.Add(e);
                    note.UpdatedAt = DateTimeOffset.UtcNow;
                    ScheduleSave();
                    RebuildMainContent();
                },
                !_isReadOnly,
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
                    if (_isReadOnly) return;
                    var e = new SecretEntry { Label = "2FA (TOTP)", IsMaskedByDefault = true };
                    _revealedSecretIds.Add(e.Id);
                    note.Secrets.Add(e);
                    note.UpdatedAt = DateTimeOffset.UtcNow;
                    ScheduleSave();
                    RebuildMainContent();
                },
                !_isReadOnly,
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

            var quickTargetId = !string.IsNullOrWhiteSpace(_searchQuery) ? note.BestMatchingSecret(_searchQuery)?.Id : null;
            foreach (var entry in note.Secrets.ToList())
            {
                secPanel.Children.Add(BuildSecretRow(note, entry, reused.Contains(entry.Id), quickTargetId == entry.Id));
            }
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
                Text = _isReadOnly ? "No notes" : (note.Mode == NoteMode.CredentialPaste ? "Paste .env lines or credentials to auto-sort…" : "Add a note…"),
                FontSize = 12.5,
                Foreground = BrushOf(p.SecondaryInk, 0.65),
                IsHitTestVisible = false,
                Margin = new Thickness(2, 1, 0, 0),
                Visibility = string.IsNullOrEmpty(note.Body) ? Visibility.Visible : Visibility.Collapsed
            };
            var bodyBox = new WpfTextBox
            {
                Text = note.Body,
                IsReadOnly = _isReadOnly,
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
            System.Windows.Automation.AutomationProperties.SetName(bodyBox, "Note body");
            bodyBox.TextChanged += (_, _) =>
            {
                bodyPlaceholder.Visibility = string.IsNullOrEmpty(bodyBox.Text) ? Visibility.Visible : Visibility.Collapsed;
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
            editorHost.Children.Add(bodyPlaceholder);
            editorHost.Children.Add(bodyBox);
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
            stack.Children.Add(BuildSecretsSection());
            stack.Children.Add(BuildNotesCard(compact: true));
        }
        else
        {
            stack.Children.Add(BuildNotesCard(compact: false));
            if (note.Secrets.Count > 0)
            {
                stack.Children.Add(BuildSecretsSection());
            }
            else if (!_isReadOnly)
            {
                var emptySecretsBar = new StackPanel
                {
                    Orientation = WpfOrientation.Horizontal,
                    Margin = new Thickness(0, 0, 0, 8)
                };
                emptySecretsBar.Children.Add(BuildAddSecretControls());
                stack.Children.Add(emptySecretsBar);
            }
        }

        if (note.Attachments.Count > 0)
        {
            stack.Children.Add(BuildAttachmentsPanel(note));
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
        stack.Children.Add(metaGrid);

        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = stack });
        return root;
    }

    private Border BuildSecretRow(NoteItem note, SecretEntry entry, bool isReused, bool isQuickTarget)
    {
        var p = Palette;
        var rev = !entry.IsMaskedByDefault || _revealedSecretIds.Contains(entry.Id);
        var isTotpField = TotpGenerator.ConfigurationFor(entry) is not null;
        var snap = !rev ? TotpGenerator.SnapshotFor(entry) : null;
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
        var lbl = new WpfTextBox
        {
            IsReadOnly = _isReadOnly,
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
        System.Windows.Automation.AutomationProperties.SetName(lbl, "Secret field label");
        lbl.TextChanged += (_, _) => { if (_isReadOnly) return; entry.Label = lbl.Text; note.UpdatedAt = DateTimeOffset.UtcNow; ScheduleSave(); };
        labelRow.Children.Add(lbl);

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
        if (rev)
        {
            var val = new WpfTextBox
            {
                IsReadOnly = _isReadOnly,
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
            System.Windows.Automation.AutomationProperties.SetName(val, $"{entry.Label} value");
            val.TextChanged += (_, _) => { if (_isReadOnly) return; entry.Value = val.Text; note.UpdatedAt = DateTimeOffset.UtcNow; ScheduleSave(); };
            valueCell = val;
        }
        else if (snap is { } ts)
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
                Text = $"⏱ {ts.FormattedCode}",
                FontFamily = MonoFont,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = BrushOf(p.PrimaryInk),
                Margin = new Thickness(0, 0, 8, 0)
            };
            var countdownTb = new TextBlock
            {
                Text = $"{ts.SecondsRemaining}s",
                FontFamily = MonoFont,
                FontSize = 11,
                Foreground = ts.SecondsRemaining <= 5 ? WpfBrushes.DarkOrange : BrushOf(p.SecondaryInk),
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
        var rBtns = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        rBtns.Children.Add(SharedVaultUiBuilders.MakeCalmButton(
            rev ? "🙈" : "👁",
            PastelColor.FromHex(0x000000, 0.0),
            p.SecondaryInk,
            p.AccentSoft,
            () =>
            {
                if (!entry.IsMaskedByDefault)
                {
                    if (!_isReadOnly) entry.IsMaskedByDefault = true;
                    _revealedSecretIds.Remove(entry.Id);
                }
                else if (!_revealedSecretIds.Add(entry.Id))
                {
                    _revealedSecretIds.Remove(entry.Id);
                }
                RebuildMainContent();
            },
            true,
            rev ? $"Hide {entry.Label}" : $"Reveal {entry.Label}",
            new Thickness(7, 4, 7, 4),
            minHeight: 30,
            minWidth: 30,
            fontSize: 12));

        rBtns.Children.Add(SharedVaultUiBuilders.MakeCalmButton(
            snap is not null ? "Copy 2FA" : "Copy",
            p.AccentSoft,
            p.Accent,
            p.SelectedCard,
            () => CopySecretEntry(entry),
            true,
            snap is not null ? $"Copy live 2FA code for {entry.Label}" : $"Copy {entry.Label}",
            new Thickness(10, 4, 10, 4),
            minHeight: 30,
            minWidth: 30,
            fontSize: 11.2));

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
                SharedVaultUiBuilders.AddMenuItem(menu, "⌨ Auto-Type", AutoTypeUnavailable, !string.IsNullOrEmpty(entry.Value));

                if (!isTotpField)
                {
                    SharedVaultUiBuilders.AddMenuItem(menu, "✨ Generate & Rotate Random Secret", () =>
                    {
                        if (_isReadOnly) return;
                        var old = entry.Value;
                        entry.Value = VaultStore.GenerateRandomSecret(24, true);
                        entry.RecordRotation(old);
                        _revealedSecretIds.Add(entry.Id);
                        FlushSave();
                        RebuildMainContent();
                    }, !_isReadOnly);

                    SharedVaultUiBuilders.AddMenuItem(menu, "🎲 Generate Memorable Passphrase", () =>
                    {
                        if (_isReadOnly) return;
                        var old = entry.Value;
                        entry.Value = VaultStore.GenerateMemorablePassphrase();
                        entry.RecordRotation(old);
                        _revealedSecretIds.Add(entry.Id);
                        FlushSave();
                        RebuildMainContent();
                    }, !_isReadOnly);
                }
                else
                {
                    AddMenuItem(menu, "Copy Raw 2FA Seed", () => CopySecretEntry(entry, forceRawSeed: true));
                }

                if (!_isReadOnly)
                {
                    var expirySub = new System.Windows.Controls.MenuItem { Header = "🕒 Set Token Expiry" };
                    SharedVaultUiBuilders.AddMenuItem(expirySub, "Expires in 30 days", () => { if (_isReadOnly) return; entry.ExpiresAt = DateTimeOffset.UtcNow.AddDays(30); note.UpdatedAt = DateTimeOffset.UtcNow; FlushSave(); RebuildMainContent(); });
                    SharedVaultUiBuilders.AddMenuItem(expirySub, "Expires in 90 days", () => { if (_isReadOnly) return; entry.ExpiresAt = DateTimeOffset.UtcNow.AddDays(90); note.UpdatedAt = DateTimeOffset.UtcNow; FlushSave(); RebuildMainContent(); });
                    if (entry.ExpiresAt.HasValue)
                    {
                        expirySub.Items.Add(new Separator());
                        SharedVaultUiBuilders.AddMenuItem(expirySub, "Clear Expiry", () => { if (_isReadOnly) return; entry.ExpiresAt = null; note.UpdatedAt = DateTimeOffset.UtcNow; FlushSave(); RebuildMainContent(); });
                    }
                    menu.Items.Add(expirySub);
                }

                if (entry.PreviousValues.Count > 0)
                {
                    var histSub = new System.Windows.Controls.MenuItem { Header = $"🕒 Rotation History ({entry.PreviousValues.Count})" };
                    foreach (var h in entry.PreviousValues)
                    {
                        var hist = h;
                        SharedVaultUiBuilders.AddMenuItem(histSub, $"Copy rotated {hist.RotatedAt.ToLocalTime():MMM d HH:mm}", () =>
                            _clipboard.CopySecret(hist.Value, $"{entry.Label} (previous)", _settings.ClipboardClear));
                    }
                    menu.Items.Add(histSub);
                }

                if (jwtInfo is not null)
                {
                    AddMenuItem(menu, $"🔍 Inspect JWT Claims… ({jwtInfo.Algorithm} · {jwtInfo.ExpirySummary()})", () =>
                    {
                        _isPresentingDialog = true;
                        WindowsPromptHelper.ShowJwtInspectorDialog(this, jwtInfo, entry.Label);
                        _isPresentingDialog = false;
                    });
                }

                if (!_isReadOnly)
                {
                    menu.Items.Add(new Separator());
                    AddMenuItem(menu, "🗑 Remove Field", () =>
                    {
                        if (_isReadOnly) return;
                        note.Secrets.Remove(entry);
                        note.UpdatedAt = DateTimeOffset.UtcNow;
                        ScheduleSave();
                        RebuildMainContent();
                    });
                }

                menu.PlacementTarget = rowMoreBtn;
                menu.IsOpen = true;
            },
            true,
            $"More actions for {entry.Label}",
            new Thickness(7, 4, 7, 4),
            minHeight: 30,
            minWidth: 30,
            fontSize: 11.5);
        rBtns.Children.Add(rowMoreBtn);

        Grid.SetColumn(rBtns, 1);
        grid.Children.Add(rBtns);
        rowBorder.Child = grid;
        return rowBorder;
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
