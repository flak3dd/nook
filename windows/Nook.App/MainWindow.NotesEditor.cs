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

    // MARK: - Split Sidebar + Note Editor

    private UIElement BuildNotesSplitCanvas()
    {
        var p = Palette;
        var split = new Grid();
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(236) });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _sidebarHost = new Border { Child = BuildSidebar() };
        Grid.SetColumn(_sidebarHost, 0);
        split.Children.Add(_sidebarHost);

        var divider = new Border { Background = BrushOf(p.Border, 0.65) };
        Grid.SetColumn(divider, 1);
        split.Children.Add(divider);

        _editorHost = new Border { Child = SelectedNote is { } note ? BuildNoteEditor(note) : BuildEmptyEditor() };
        Grid.SetColumn(_editorHost, 2);
        split.Children.Add(_editorHost);

        return split;
    }

    private UIElement BuildSidebar()
    {
        var p = Palette;
        var reusedSet = ReusedSecretIds;
        var container = new DockPanel { Background = BrushOf(p.SidebarBackground) };

        if (_isViewingTrash)
        {
            var trashBar = new DockPanel { Margin = new Thickness(10, 8, 10, 4) };
            var rightTrash = new StackPanel { Orientation = WpfOrientation.Horizontal };
            if (TrashedNotes.Count > 0)
            {
                rightTrash.Children.Add(MakePillButton("Empty", PastelColor.FromHex(0xFCE0E4), PastelColor.FromHex(0xB82638), EmptyTrash));
            }
            rightTrash.Children.Add(MakePillButton("Back", p.AccentSoft, p.Accent, () =>
            {
                _isViewingTrash = false;
                _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
                RebuildMainContent();
            }));
            DockPanel.SetDock(rightTrash, Dock.Right);
            trashBar.Children.Add(rightTrash);
            trashBar.Children.Add(new TextBlock { Text = "🗑 Trash (30d)", FontWeight = FontWeights.SemiBold, FontSize = 12, Foreground = BrushOf(p.PrimaryInk), VerticalAlignment = VerticalAlignment.Center });
            DockPanel.SetDock(trashBar, Dock.Top);
            container.Children.Add(trashBar);
        }
        else
        {
            var createBar = new Grid { Margin = new Thickness(10, 9, 10, 7) };
            createBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            createBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            createBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var addNoteBtn = SharedVaultUiBuilders.MakeProminentNoteButton(
                "+ New Note",
                EffectiveTheme,
                p,
                () => { _overlay = OverlayMode.None; CreateNewNote(); },
                !_isLocked && !MustConcealVault,
                "New Note (Ctrl+N)");
            addNoteBtn.Margin = new Thickness(0);
            addNoteBtn.HorizontalAlignment = WpfHorizontalAlignment.Stretch;
            Grid.SetColumn(addNoteBtn, 0);
            createBar.Children.Add(addNoteBtn);

            var addFolderBtn = SharedVaultUiBuilders.MakeProminentFolderButton(
                "+ Folder",
                p,
                PromptCreateFolder,
                !_isLocked && !MustConcealVault,
                "New Folder (Ctrl+Shift+F)");
            addFolderBtn.Margin = new Thickness(0);
            Grid.SetColumn(addFolderBtn, 2);
            createBar.Children.Add(addFolderBtn);

            DockPanel.SetDock(createBar, Dock.Top);
            container.Children.Add(createBar);

            var createDivider = new Border { Height = 1, Background = BrushOf(p.Border, 0.5) };
            DockPanel.SetDock(createDivider, Dock.Top);
            container.Children.Add(createDivider);
        }

        if (TrashedNotes.Count > 0 || _isViewingTrash)
        {
            var trashToggle = MakePillButton(
                _isViewingTrash ? $"← Active Notes ({ActiveNotes.Count})" : $"🗑 Trash ({TrashedNotes.Count})",
                _isViewingTrash ? p.AccentSoft : p.IdleCard,
                _isViewingTrash ? p.Accent : p.SecondaryInk,
                () =>
                {
                    _isViewingTrash = !_isViewingTrash;
                    _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
                    RebuildMainContent();
                });
            trashToggle.Margin = new Thickness(10, 4, 10, 8);
            DockPanel.SetDock(trashToggle, Dock.Bottom);
            container.Children.Add(trashToggle);
        }

        var listStack = new StackPanel { Margin = new Thickness(10) };

        var filtered = FilteredNotes;
        if (filtered.Count == 0)
        {
            listStack.Children.Add(new TextBlock
            {
                Text = _isViewingTrash ? "Trash is empty" : "No matching notes",
                Foreground = BrushOf(p.SecondaryInk),
                HorizontalAlignment = WpfHorizontalAlignment.Center,
                Margin = new Thickness(0, 36, 0, 8)
            });
        }
        else if (_isViewingTrash)
        {
            foreach (var trashed in filtered)
            {
                listStack.Children.Add(BuildSidebarNoteCard(trashed, reusedSet));
            }
        }
        else
        {
            foreach (var unfiled in filtered.Where(n => n.NormalizedFolder is null))
            {
                listStack.Children.Add(BuildSidebarNoteCard(unfiled, reusedSet));
            }

            var folderGroups = filtered
                .Where(n => n.NormalizedFolder is not null)
                .GroupBy(n => n.NormalizedFolder!, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Any(x => x.IsPinned))
                .ThenByDescending(g => g.Max(x => x.UpdatedAt))
                .ToList();

            foreach (var grp in folderGroups)
            {
                var expanded = !string.IsNullOrWhiteSpace(_searchQuery) || !_collapsedFolders.Contains(grp.Key);
                var header = new Border
                {
                    Background = BrushOf(p.HeaderBackground, 0.8),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(8, 5, 8, 5),
                    Margin = new Thickness(0, 6, 0, 4),
                    Cursor = WpfCursors.Hand
                };
                var hRow = new DockPanel();
                hRow.Children.Add(new TextBlock
                {
                    Text = $"{(expanded ? "▾" : "▸")} 📁 {grp.Key}",
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 12,
                    Foreground = BrushOf(p.PrimaryInk)
                });
                var countBadge = MakePill(grp.Count().ToString(), p.AccentSoft, p.Accent);
                DockPanel.SetDock(countBadge, Dock.Right);
                hRow.Children.Add(countBadge);
                header.Child = hRow;

                var folderName = grp.Key;
                header.MouseLeftButtonUp += (_, _) =>
                {
                    if (!_collapsedFolders.Add(folderName)) _collapsedFolders.Remove(folderName);
                    RebuildMainContent();
                };

                var ctx = new WpfContextMenu();
                AddMenuItem(ctx, $"New Note in '{folderName}'", () => CreateNewNote(folderName));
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
                    if (SelectedNote is null || SelectedNote.IsTrashed) _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
                    ScheduleSave();
                    _smartBanner = $"Moved folder '{folderName}' to Trash";
                    RebuildAll();
                });
                header.ContextMenu = ctx;
                listStack.Children.Add(header);

                if (expanded)
                {
                    foreach (var n in grp)
                    {
                        var card = BuildSidebarNoteCard(n, reusedSet);
                        card.Margin = new Thickness(10, 0, 0, 5);
                        listStack.Children.Add(card);
                    }
                }
            }
        }

        container.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = listStack });
        return container;
    }

    private Border BuildSidebarNoteCard(NoteItem note, HashSet<Guid> reusedSet)
    {
        var p = Palette;
        var selected = note.Id == _selectedNoteId;
        var card = new Border
        {
            Background = BrushOf(selected ? p.SelectedCard : p.IdleCard),
            BorderBrush = BrushOf(p.Border, selected ? 1.0 : 0.55),
            BorderThickness = new Thickness(selected ? 1.3 : 1.0),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(0, 0, 0, 5),
            Cursor = WpfCursors.Hand
        };

        var vStack = new StackPanel { Margin = new Thickness(11, 7, 9, 7) };
        var titleRow = new DockPanel();

        if (note.Secrets.Any(s => TotpGenerator.ConfigurationFor(s) is not null))
        {
            var totpPill = MakePill("2FA", p.AccentSoft, p.Accent, mono: true);
            DockPanel.SetDock(totpPill, Dock.Right);
            titleRow.Children.Add(totpPill);
        }

        titleRow.Children.Add(new TextBlock
        {
            Text = (note.IsPinned ? "📌 " : "") + (string.IsNullOrWhiteSpace(note.Title) ? "Untitled Note" : note.Title),
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            Foreground = BrushOf(p.PrimaryInk),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        vStack.Children.Add(titleRow);

        // Category capsule + secret-count summary
        var (catDot, catBadgeBg) = note.Category.CategoryStyle();
        var subRow = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
        subRow.Children.Add(new Border
        {
            Background = BrushOf(catBadgeBg, EffectiveTheme.IsDark() ? 0.28 : 1.0),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6, 1, 6, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = note.Category.DisplayName(),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushOf(catDot)
            }
        });
        var populatedCount = note.Secrets.Count(s => !string.IsNullOrWhiteSpace(s.Value));
        var summaryText = note.Secrets.Count > 0
            ? $" · {populatedCount}/{note.Secrets.Count} secret{(note.Secrets.Count == 1 ? "" : "s")}"
            : (note.Mode == NoteMode.CredentialPaste ? " · Credential Paste" : "");
        if (summaryText.Length > 0)
        {
            subRow.Children.Add(new TextBlock
            {
                Text = summaryText,
                FontSize = 11,
                Foreground = BrushOf(p.SecondaryInk),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        vStack.Children.Add(subRow);

        var hasReused = note.Secrets.Any(s => reusedSet.Contains(s.Id));
        var urgent = note.UrgentExpiryState();
        if (hasReused || urgent is not null)
        {
            var badges = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            if (urgent is { } ex)
            {
                var bg = ex.Kind == SecretExpiryKind.Expired ? PastelColor.FromHex(0xFCE0E4) : PastelColor.FromHex(0xFDEFD4);
                var fg = ex.Kind == SecretExpiryKind.Expired ? PastelColor.FromHex(0xB82638) : PastelColor.FromHex(0xA86012);
                badges.Children.Add(MakePill(ex.BadgeLabel, bg, fg));
            }
            if (hasReused)
            {
                badges.Children.Add(MakePill("Reused", PastelColor.FromHex(0xEFE0FA), PastelColor.FromHex(0x8842A8)));
            }
            vStack.Children.Add(badges);
        }

        // Category-colored left stripe carries the category identity at a glance.
        var stripe = new Border
        {
            Width = 3.5,
            Background = BrushOf(catDot),
            HorizontalAlignment = WpfHorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            CornerRadius = new CornerRadius(8, 0, 0, 8)
        };
        var contentGrid = new Grid();
        contentGrid.Children.Add(vStack);
        contentGrid.Children.Add(stripe);
        card.Child = contentGrid;
        card.MouseLeftButtonUp += (_, _) =>
        {
            FlushSave();
            _selectedNoteId = note.Id;
            _revealedSecretIds.Clear();
            CaptureSecretBaselines();
            UpdateQuickPasteChip();
            RebuildMainContent();
        };
        card.ContextMenu = BuildNoteExportContextMenu(note);
        return card;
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
        _isViewingTrash = false;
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
        _isViewingTrash = false;
        _selectedNoteId = note.Id;
        _overlay = OverlayMode.None;
        CaptureSecretBaselines();
        FlushSave();
        _smartBanner = $"🔑 Generated Ed25519 SSH key ({note.Secrets[0].Value})";
        RebuildAll();
    }

}
