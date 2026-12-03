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

    private UIElement BuildSplitNotesView()
    {
        var p = Palette;
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(232) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _sidebarHost = new Border { Child = BuildPortableSidebar() };
        Grid.SetColumn(_sidebarHost, 0);
        g.Children.Add(_sidebarHost);

        var div = new Border { Background = BrushOf(p.Border, 0.65) };
        Grid.SetColumn(div, 1);
        g.Children.Add(div);

        _editorHost = new Border
        {
            Child = SelectedNote is { } active ? BuildEditor(active, ReusedSecretIds) : BuildPortableEmptyEditor()
        };
        Grid.SetColumn(_editorHost, 2);
        g.Children.Add(_editorHost);
        return g;
    }

    private UIElement BuildPortableSidebar()
    {
        var p = Palette;
        var sideContainer = new DockPanel { Background = BrushOf(p.SidebarBackground) };
        if (_isViewingTrash)
        {
            var tb = new DockPanel { Margin = new Thickness(10, 8, 10, 4) };
            var tbRight = new StackPanel { Orientation = WpfOrientation.Horizontal };
            if (TrashedNotes.Count > 0 && !_isReadOnly)
            {
                tbRight.Children.Add(MakeBtn("Empty", PastelColor.FromHex(0xFCE0E4), PastelColor.FromHex(0xB82638), EmptyTrash));
            }
            tbRight.Children.Add(MakeBtn("Back", p.AccentSoft, p.Accent, () => { _isViewingTrash = false; _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id; RebuildMainContent(); }));
            DockPanel.SetDock(tbRight, Dock.Right);
            tb.Children.Add(tbRight);
            tb.Children.Add(new TextBlock { Text = "🗑 Trash (30d)", FontWeight = FontWeights.SemiBold, FontSize = 11.5, Foreground = BrushOf(p.PrimaryInk), VerticalAlignment = VerticalAlignment.Center });
            DockPanel.SetDock(tb, Dock.Top);
            sideContainer.Children.Add(tb);
        }
        else
        {
            var createBar = new Grid { Margin = new Thickness(10, 9, 10, 7) };
            createBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            createBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            createBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var canEdit = !_isLocked && !_needsFirstRunSetup && !_isReadOnly;
            var addNoteBtn = SharedVaultUiBuilders.MakeProminentNoteButton(
                "+ New Note",
                EffectiveTheme,
                p,
                () => CreateNewNote(),
                canEdit,
                "New Note (Ctrl+N)");
            addNoteBtn.Margin = new Thickness(0);
            addNoteBtn.HorizontalAlignment = WpfHorizontalAlignment.Stretch;
            Grid.SetColumn(addNoteBtn, 0);
            createBar.Children.Add(addNoteBtn);

            var addFolderBtn = SharedVaultUiBuilders.MakeProminentFolderButton(
                "+ Folder",
                p,
                PromptCreateFolder,
                canEdit,
                "New Folder (Ctrl+Shift+F)");
            addFolderBtn.Margin = new Thickness(0);
            Grid.SetColumn(addFolderBtn, 2);
            createBar.Children.Add(addFolderBtn);

            DockPanel.SetDock(createBar, Dock.Top);
            sideContainer.Children.Add(createBar);

            var createDivider = new Border { Height = 1, Background = BrushOf(p.Border, 0.5) };
            DockPanel.SetDock(createDivider, Dock.Top);
            sideContainer.Children.Add(createDivider);
        }
        if (TrashedNotes.Count > 0 || _isViewingTrash)
        {
            var trashBtn = MakeBtn(
                _isViewingTrash ? $"← Active ({ActiveNotes.Count})" : $"🗑 Trash ({TrashedNotes.Count})",
                _isViewingTrash ? p.AccentSoft : p.IdleCard,
                _isViewingTrash ? p.Accent : p.SecondaryInk,
                () => { _isViewingTrash = !_isViewingTrash; _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id; RebuildMainContent(); });
            trashBtn.Margin = new Thickness(10, 4, 10, 8);
            DockPanel.SetDock(trashBtn, Dock.Bottom);
            sideContainer.Children.Add(trashBtn);
        }

        var sideStack = new StackPanel { Margin = new Thickness(10) };
        var reused = ReusedSecretIds;
        if (_isViewingTrash)
        {
            foreach (var n in FilteredNotes) sideStack.Children.Add(BuildNoteCard(n, reused));
        }
        else
        {
            foreach (var n in FilteredNotes.Where(x => x.NormalizedFolder is null))
                sideStack.Children.Add(BuildNoteCard(n, reused));

            foreach (var grp in FilteredNotes.Where(x => x.NormalizedFolder is not null).GroupBy(x => x.NormalizedFolder!, StringComparer.OrdinalIgnoreCase))
            {
                var folderName = grp.Key;
                var open = !_collapsedFolders.Contains(folderName);
                var h = MakeBtn($"{(open ? "▾" : "▸")} 📁 {folderName} ({grp.Count()})", p.HeaderBackground, p.PrimaryInk, () =>
                {
                    if (!_collapsedFolders.Add(folderName)) _collapsedFolders.Remove(folderName);
                    RebuildMainContent();
                });
                h.HorizontalContentAlignment = WpfHorizontalAlignment.Left;
                h.Margin = new Thickness(0, 6, 0, 4);
                var fCtx = new WpfContextMenu();
                AddMenuItem(fCtx, "Open Terminal Shell with Folder Env", () => LaunchPortableFolderTerminal(folderName));
                if (!_isReadOnly)
                {
                    AddMenuItem(fCtx, $"New Note in '{folderName}'", () => CreateNewNote(folderName));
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
                        InvalidateVaultCaches();
                        if (SelectedNote is null || SelectedNote.IsTrashed) _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
                        ScheduleSave();
                        _smartBanner = $"Moved folder '{folderName}' to Trash";
                        RebuildAll();
                    });
                }
                h.ContextMenu = fCtx;
                sideStack.Children.Add(h);
                if (open)
                {
                    foreach (var n in grp)
                    {
                        var card = BuildNoteCard(n, reused);
                        card.Margin = new Thickness(10, 0, 0, 5);
                        sideStack.Children.Add(card);
                    }
                }
            }
        }

        sideContainer.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = sideStack });
        return sideContainer;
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

    private Border BuildNoteCard(NoteItem n, HashSet<Guid> reused)
    {
        var p = Palette;
        var sel = n.Id == _selectedNoteId;
        var b = new Border
        {
            Background = BrushOf(sel ? p.SelectedCard : p.IdleCard),
            BorderBrush = BrushOf(p.Border, sel ? 1.0 : 0.55),
            BorderThickness = new Thickness(sel ? 1.3 : 1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(9, 7, 9, 7),
            Margin = new Thickness(0, 0, 0, 5),
            Cursor = WpfCursors.Hand
        };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(n.Title) ? "Untitled" : n.Title, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Foreground = BrushOf(p.PrimaryInk) });
        var meta = $"{n.Category.DisplayName()} · {n.Secrets.Count} secrets" + (n.Secrets.Any(s => reused.Contains(s.Id)) ? " · Reused" : "");
        sp.Children.Add(new TextBlock { Text = meta, FontSize = 11, Foreground = BrushOf(p.SecondaryInk) });
        b.Child = sp;
        b.MouseLeftButtonUp += (_, _) => { FlushSave(); _selectedNoteId = n.Id; _revealedSecretIds.Clear(); RebuildMainContent(); };
        b.ContextMenu = BuildNoteExportContextMenu(n);
        return b;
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
        _isViewingTrash = false;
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
        _isViewingTrash = false;
        _selectedNoteId = note.Id;
        _overlay = OverlayMode.None;
        CaptureNoteBaselines();
        FlushSave();
        _smartBanner = $"🔑 Generated Ed25519 SSH key ({note.Secrets[0].Value})";
        RebuildAll();
    }

}
