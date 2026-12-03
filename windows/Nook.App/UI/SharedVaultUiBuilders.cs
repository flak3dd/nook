using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Nook.Core.Models;
using Nook.Core.Services;
using Nook.Core.Storage;
using WpfButton = System.Windows.Controls.Button;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfContextMenu = System.Windows.Controls.ContextMenu;
using WpfCursors = System.Windows.Input.Cursors;
using WpfFontFamily = System.Windows.Media.FontFamily;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfTextBox = System.Windows.Controls.TextBox;
using MediaColor = System.Windows.Media.Color;

namespace Nook.App.UI;

/// <summary>
/// Shared WPF UI builders deduplicated across Windows Desktop (`Nook.App`) and Windows Portable (`Nook.Portable.App`).
/// Keeps Markdown preview, Encrypted Attachments, External Vault Importer, .env Drift Diff, and Note Export menus
/// strictly in sync across both Windows editions.
/// </summary>
internal static class SharedVaultUiBuilders
{
    public static SolidColorBrush BrushOf(PastelColor c, double opacityMultiplier = 1.0)
    {
        var a = (byte)Math.Clamp((int)Math.Round(c.A * opacityMultiplier), 0, 255);
        return new SolidColorBrush(MediaColor.FromArgb(a, c.R, c.G, c.B));
    }

    public static void AddMenuItem(WpfContextMenu menu, string header, Action onClick)
    {
        var item = new System.Windows.Controls.MenuItem { Header = header };
        item.Click += (_, _) => onClick();
        menu.Items.Add(item);
    }

    public static UIElement BuildSecurityDurationControls(PastelPalette palette, AppSettings settings, Action save, bool canEdit)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 10) };
        var lockRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        lockRow.Children.Add(new TextBlock { Text = "Auto-lock:", Foreground = BrushOf(palette.PrimaryInk), VerticalAlignment = VerticalAlignment.Center, Width = 145 });
        var lockChoice = new WpfComboBox { MinWidth = 190, IsEnabled = canEdit };
        var lockOptions = new (string Label, AutoLockDuration Value)[]
        {
            ("Immediately on hide", AutoLockDuration.Immediately),
            ("After 1 minute", AutoLockDuration.OneMinute),
            ("After 5 minutes", AutoLockDuration.FiveMinutes),
            ("After 15 minutes", AutoLockDuration.FifteenMinutes),
            ("Never (except sleep / session lock)", AutoLockDuration.Never)
        };
        foreach (var option in lockOptions) lockChoice.Items.Add(new ComboBoxItem { Content = option.Label, Tag = option.Value });
        lockChoice.SelectedIndex = Array.FindIndex(lockOptions, option => option.Value == settings.AutoLock);
        System.Windows.Automation.AutomationProperties.SetName(lockChoice, "Auto-lock duration");
        lockChoice.SelectionChanged += (_, _) =>
        {
            if (lockChoice.SelectedItem is ComboBoxItem { Tag: AutoLockDuration value }) { settings.AutoLock = value; save(); }
        };
        lockRow.Children.Add(lockChoice);
        panel.Children.Add(lockRow);

        var clipboardRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        clipboardRow.Children.Add(new TextBlock { Text = "Clear copied secrets:", Foreground = BrushOf(palette.PrimaryInk), VerticalAlignment = VerticalAlignment.Center, Width = 145 });
        var clipboardChoice = new WpfComboBox { MinWidth = 190, IsEnabled = canEdit };
        var clipboardOptions = new (string Label, ClipboardClearDuration Value)[]
        {
            ("After 15 seconds", ClipboardClearDuration.FifteenSeconds),
            ("After 30 seconds", ClipboardClearDuration.ThirtySeconds),
            ("After 60 seconds", ClipboardClearDuration.SixtySeconds),
            ("Off — remains on clipboard", ClipboardClearDuration.Off)
        };
        foreach (var option in clipboardOptions) clipboardChoice.Items.Add(new ComboBoxItem { Content = option.Label, Tag = option.Value });
        clipboardChoice.SelectedIndex = Array.FindIndex(clipboardOptions, option => option.Value == settings.ClipboardClear);
        System.Windows.Automation.AutomationProperties.SetName(clipboardChoice, "Clear copied secrets after");
        clipboardChoice.SelectionChanged += (_, _) =>
        {
            if (clipboardChoice.SelectedItem is ComboBoxItem { Tag: ClipboardClearDuration value }) { settings.ClipboardClear = value; save(); }
        };
        clipboardRow.Children.Add(clipboardChoice);
        panel.Children.Add(clipboardRow);
        if (!canEdit)
            panel.Children.Add(new TextBlock { Text = "Duration settings cannot be changed in read-only mode.", Foreground = BrushOf(palette.SecondaryInk), FontSize = 11 });
        return panel;
    }

    public static Border MakePill(
        string text,
        PastelColor bg,
        PastelColor fg,
        WpfFontFamily uiFont,
        WpfFontFamily monoFont,
        bool mono = false) => new()
    {
        Background = BrushOf(bg),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(6, 1.5, 6, 1.5),
        Margin = new Thickness(2, 0, 2, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = text,
            FontFamily = mono ? monoFont : uiFont,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushOf(fg)
        }
    };

    public static PastelColor AccentForegroundFor(PastelTheme theme, PastelPalette palette) =>
        theme.IsDark()
            ? new PastelColor(palette.WindowBackground.R, palette.WindowBackground.G, palette.WindowBackground.B, 255)
            : PastelColor.FromHex(0xFFFFFF);

    public static WpfButton MakeProminentNoteButton(
        string label,
        PastelTheme theme,
        PastelPalette palette,
        Action onClick,
        bool enabled = true,
        string? tooltip = null)
    {
        var btn = MakeStyledButton(
            label,
            palette.Accent,
            AccentForegroundFor(theme, palette),
            palette.Accent,
            onClick,
            enabled,
            tooltip ?? "New Note (Ctrl+N)",
            new Thickness(12, 5, 12, 5));
        btn.FontSize = 11.5;
        btn.FontWeight = FontWeights.Bold;
        return btn;
    }

    public static WpfButton MakeProminentFolderButton(
        string label,
        PastelPalette palette,
        Action onClick,
        bool enabled = true,
        string? tooltip = null)
    {
        var btn = MakeStyledButton(
            label,
            palette.AccentSoft,
            palette.Accent,
            palette.Accent,
            onClick,
            enabled,
            tooltip ?? "New Folder (Ctrl+Shift+F)",
            new Thickness(11, 5, 11, 5));
        btn.FontSize = 11.5;
        btn.FontWeight = FontWeights.SemiBold;
        btn.BorderThickness = new Thickness(1.25);
        return btn;
    }

    public static WpfButton MakeStyledButton(
        string label,
        PastelColor bg,
        PastelColor fg,
        PastelColor border,
        Action onClick,
        bool enabled = true,
        string? tooltip = null,
        Thickness? padding = null)
    {
        var baseBg = MediaColor.FromArgb(bg.A, bg.R, bg.G, bg.B);
        var hoverBg = ShiftBrightness(baseBg, 1.055);
        var pressedBg = ShiftBrightness(baseBg, 0.94);
        var baseBorder = MediaColor.FromArgb((byte)Math.Clamp((int)Math.Round(border.A * 0.75), 0, 255), border.R, border.G, border.B);
        var hoverBorder = MediaColor.FromArgb(border.A, border.R, border.G, border.B);

        var bgBrush = new SolidColorBrush(baseBg);
        var borderBrush = new SolidColorBrush(baseBorder);
        var scale = new ScaleTransform(1.0, 1.0);

        var template = new ControlTemplate(typeof(WpfButton));
        var chrome = new FrameworkElementFactory(typeof(Border));
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        chrome.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(System.Windows.Controls.Control.BackgroundProperty));
        chrome.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(System.Windows.Controls.Control.BorderBrushProperty));
        chrome.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(System.Windows.Controls.Control.BorderThicknessProperty));
        chrome.SetValue(Border.PaddingProperty, new TemplateBindingExtension(System.Windows.Controls.Control.PaddingProperty));
        chrome.SetValue(Border.SnapsToDevicePixelsProperty, true);

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, System.Windows.VerticalAlignment.Center);
        chrome.AppendChild(presenter);
        template.VisualTree = chrome;

        var btn = new WpfButton
        {
            Content = label,
            Background = bgBrush,
            Foreground = BrushOf(fg),
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            Padding = padding ?? new Thickness(8, 3.5, 8, 3.5),
            Margin = new Thickness(2, 0, 2, 0),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            IsEnabled = enabled,
            Opacity = enabled ? 1.0 : 0.52,
            ToolTip = tooltip,
            MinHeight = 32,
            MinWidth = 32,
            Cursor = WpfCursors.Hand,
            Template = template,
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
            RenderTransform = scale
        };
        System.Windows.Automation.AutomationProperties.SetName(btn, string.IsNullOrWhiteSpace(tooltip) ? label : tooltip);

        void AnimateButton(MediaColor targetBg, MediaColor targetBorder, double targetScale, int durationMs)
        {
            if (!SystemParameters.ClientAreaAnimation)
            {
                bgBrush.Color = targetBg;
                borderBrush.Color = targetBorder;
                scale.ScaleX = targetScale;
                scale.ScaleY = targetScale;
                return;
            }
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(durationMs);
            bgBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(targetBg, dur) { EasingFunction = ease });
            borderBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(targetBorder, dur) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(targetScale, dur) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(targetScale, dur) { EasingFunction = ease });
        }

        btn.MouseEnter += (_, _) => { if (btn.IsEnabled) AnimateButton(hoverBg, hoverBorder, 1.018, 120); };
        btn.MouseLeave += (_, _) => { AnimateButton(baseBg, baseBorder, 1.0, 140); };
        btn.PreviewMouseLeftButtonDown += (_, _) => { if (btn.IsEnabled) AnimateButton(pressedBg, hoverBorder, 0.962, 70); };
        btn.PreviewMouseLeftButtonUp += (_, _) => { if (btn.IsEnabled) AnimateButton(btn.IsMouseOver ? hoverBg : baseBg, btn.IsMouseOver ? hoverBorder : baseBorder, btn.IsMouseOver ? 1.018 : 1.0, 120); };
        btn.IsEnabledChanged += (_, _) => { btn.Opacity = btn.IsEnabled ? 1.0 : 0.52; };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static MediaColor ShiftBrightness(MediaColor c, double factor) => MediaColor.FromArgb(
        c.A,
        (byte)Math.Clamp((int)Math.Round(c.R * factor), 0, 255),
        (byte)Math.Clamp((int)Math.Round(c.G * factor), 0, 255),
        (byte)Math.Clamp((int)Math.Round(c.B * factor), 0, 255));

    public static WpfContextMenu BuildNoteExportContextMenu(
        NoteItem note,
        Action<NoteItem, NoteExportFormat, bool> onExportFile,
        Action<NoteItem, NoteExportFormat, bool> onCopyExport)
    {
        var menu = new WpfContextMenu();
        AddMenuItem(menu, "Export as Markdown (.md)…", () => onExportFile(note, NoteExportFormat.Markdown, false));
        AddMenuItem(menu, "Export as Plain Text (.txt)…", () => onExportFile(note, NoteExportFormat.PlainText, false));

        if (note.Secrets.Count > 0)
        {
            menu.Items.Add(new Separator());
            AddMenuItem(menu, "Export Redacted Markdown (.md)…", () => onExportFile(note, NoteExportFormat.Markdown, true));
            AddMenuItem(menu, "Export Redacted Plain Text (.txt)…", () => onExportFile(note, NoteExportFormat.PlainText, true));
        }

        menu.Items.Add(new Separator());
        AddMenuItem(menu, "Copy as Markdown", () => onCopyExport(note, NoteExportFormat.Markdown, false));
        AddMenuItem(menu, "Copy as Plain Text", () => onCopyExport(note, NoteExportFormat.PlainText, false));
        return menu;
    }

    public static UIElement BuildMarkdownPreviewBox(
        NoteItem note,
        PastelPalette p,
        WpfFontFamily monoFont,
        bool isReadOnly,
        Action<int> onToggleChecklist,
        Action<string, string> onCopyCode,
        Thickness? outerMargin = null)
    {
        var blocks = MarkdownNoteRenderer.ParseBlocks(note.Body);
        var stack = new StackPanel();
        if (blocks.Count == 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "Nothing to preview yet. Switch to Edit to write Markdown, - [ ] checklists, or ```code``` blocks.",
                FontSize = 12,
                Foreground = BrushOf(p.SecondaryInk),
                TextWrapping = TextWrapping.Wrap
            });
        }
        else
        {
            foreach (var block in blocks)
            {
                switch (block.Kind)
                {
                    case MarkdownBlockKind.Heading:
                        stack.Children.Add(new TextBlock
                        {
                            Text = block.Text,
                            FontSize = block.Level == 1 ? 16 : block.Level == 2 ? 14 : 13,
                            FontWeight = FontWeights.Bold,
                            Foreground = BrushOf(p.PrimaryInk),
                            Margin = new Thickness(0, 4, 0, 4)
                        });
                        break;

                    case MarkdownBlockKind.Checklist:
                        var lineIdx = block.LineIndex;
                        var cb = new WpfCheckBox
                        {
                            Content = block.Text,
                            IsChecked = block.IsChecked,
                            IsEnabled = !isReadOnly,
                            Foreground = BrushOf(block.IsChecked ? p.SecondaryInk : p.PrimaryInk),
                            FontSize = 12.5,
                            Margin = new Thickness(0, 2, 0, 2)
                        };
                        cb.Click += (_, _) => onToggleChecklist(lineIdx);
                        stack.Children.Add(cb);
                        break;

                    case MarkdownBlockKind.Bullet:
                        stack.Children.Add(new TextBlock
                        {
                            Text = $"• {block.Text}",
                            FontSize = 12.5,
                            Foreground = BrushOf(p.PrimaryInk),
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(4, 1, 0, 2)
                        });
                        break;

                    case MarkdownBlockKind.CodeBlock:
                        var codeText = block.Text;
                        var codeLang = block.Language ?? "Code";
                        var cDock = new DockPanel();
                        var cpBtn = MakeStyledButton("Copy", p.AccentSoft, p.Accent, p.Border, () => onCopyCode(codeText, codeLang));
                        DockPanel.SetDock(cpBtn, Dock.Right);
                        cDock.Children.Add(cpBtn);
                        cDock.Children.Add(new TextBlock
                        {
                            Text = codeText,
                            FontFamily = monoFont,
                            FontSize = 11.5,
                            Foreground = BrushOf(p.PrimaryInk),
                            TextWrapping = TextWrapping.Wrap
                        });
                        stack.Children.Add(new Border
                        {
                            Background = BrushOf(p.HeaderBackground, 0.9),
                            BorderBrush = BrushOf(p.Border, 0.7),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(8),
                            Padding = new Thickness(9, 6, 9, 6),
                            Margin = new Thickness(0, 4, 0, 4),
                            Child = cDock
                        });
                        break;

                    case MarkdownBlockKind.Divider:
                        stack.Children.Add(new Border
                        {
                            Height = 1,
                            Background = BrushOf(p.Border, 0.6),
                            Margin = new Thickness(0, 6, 0, 6)
                        });
                        break;

                    case MarkdownBlockKind.Paragraph:
                        stack.Children.Add(new TextBlock
                        {
                            Text = block.Text,
                            FontSize = 12.5,
                            Foreground = BrushOf(p.PrimaryInk),
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 2, 0, 4)
                        });
                        foreach (var link in MarkdownNoteRenderer.ExtractLinks(block.Text))
                        {
                            var url = link;
                            stack.Children.Add(MakeStyledButton($"↗ {url}", p.AccentSoft, p.Accent, p.Border, () =>
                            {
                                try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); } catch { }
                            }));
                        }
                        break;
                }
            }
        }

        return new Border
        {
            Background = BrushOf(p.SecretRowBackground, 0.8),
            BorderBrush = BrushOf(p.Border, 0.65),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(10),
            Margin = outerMargin ?? new Thickness(0),
            Child = stack
        };
    }

    public static UIElement BuildAttachmentsPanel(
        NoteItem note,
        PastelPalette p,
        bool isReadOnly,
        Action<NoteAttachment> onSaveAttachment,
        Action<NoteAttachment> onRemoveAttachment,
        bool showSha256 = true)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 8, 0, 6) };
        sp.Children.Add(new TextBlock
        {
            Text = "ENCRYPTED FILES & CERTIFICATES",
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = BrushOf(p.SecondaryInk),
            Margin = new Thickness(0, 0, 0, 5)
        });

        foreach (var att in note.Attachments)
        {
            var file = att;
            var dock = new DockPanel();
            var btns = new StackPanel { Orientation = WpfOrientation.Horizontal };
            btns.Children.Add(MakeStyledButton("Save…", p.AccentSoft, p.Accent, p.Border, () => onSaveAttachment(file)));
            if (!isReadOnly)
            {
                btns.Children.Add(MakeStyledButton("✕", p.IdleCard, p.SecondaryInk, p.Border, () => onRemoveAttachment(file), true, "Remove attachment"));
            }
            DockPanel.SetDock(btns, Dock.Right);
            dock.Children.Add(btns);

            var meta = showSha256
                ? $"🔒 {file.Filename}  ({file.FormattedSize} · SHA256 {file.Sha256[..Math.Min(12, file.Sha256.Length)]}…)"
                : $"🔒 {file.Filename} ({file.FormattedSize})";
            dock.Children.Add(new TextBlock
            {
                Text = meta,
                FontSize = 11.5,
                Foreground = BrushOf(p.PrimaryInk),
                VerticalAlignment = VerticalAlignment.Center
            });

            sp.Children.Add(new Border
            {
                Background = BrushOf(p.SecretRowBackground),
                BorderBrush = BrushOf(p.Border, 0.7),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9, 5, 9, 5),
                Margin = new Thickness(0, 0, 0, 5),
                Child = dock
            });
        }
        return sp;
    }

    public static UIElement BuildExternalVaultImportTab(
        PastelPalette p,
        bool isReadOnly,
        string folderOverride,
        string? status,
        Action<string> onFolderChanged,
        Action onBrowseFile,
        Action onGenerateSsh)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = "Supported formats: Bitwarden JSON/CSV · 1Password CSV / .1pux · KeePass 2.x XML · Chrome / Edge / Firefox CSV",
            FontSize = 11.5,
            Foreground = BrushOf(p.SecondaryInk),
            Margin = new Thickness(0, 0, 0, 8),
            TextWrapping = TextWrapping.Wrap
        });

        var folderBox = new WpfTextBox
        {
            Text = folderOverride,
            Padding = new Thickness(8, 5, 8, 5),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8),
            ToolTip = "Optional target folder override"
        };
        folderBox.TextChanged += (_, _) => onFolderChanged(folderBox.Text);
        stack.Children.Add(folderBox);

        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        row.Children.Add(MakeStyledButton("📥 Choose Export File (.json, .csv, .xml, .1pux)…", p.AccentSoft, p.Accent, p.Border, onBrowseFile, !isReadOnly));
        row.Children.Add(MakeStyledButton("🔑 Generate Ed25519 SSH Keypair", p.IdleCard, p.PrimaryInk, p.Border, onGenerateSsh, !isReadOnly));
        stack.Children.Add(row);

        if (!string.IsNullOrEmpty(status))
        {
            stack.Children.Add(new TextBlock
            {
                Text = status,
                FontSize = 12,
                Foreground = BrushOf(p.Accent),
                TextWrapping = TextWrapping.Wrap
            });
        }
        return stack;
    }

    public static UIElement BuildDotEnvDiffTab(
        PastelPalette p,
        WpfFontFamily uiFont,
        WpfFontFamily monoFont,
        bool isReadOnly,
        List<string> folders,
        string selectedFolder,
        string envPath,
        string? status,
        DotEnvDiffReport? report,
        Action<string> onFolderSelected,
        Action<string> onEnvPathChanged,
        Action onBrowseEnv,
        Action onCompare,
        Action<DotEnvDiffReport> onPullToVault,
        Action<DotEnvDiffReport> onSyncToEnv)
    {
        var dock = new DockPanel();
        var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };

        var combo = new WpfComboBox
        {
            Width = 150,
            ItemsSource = folders,
            SelectedItem = selectedFolder,
            Margin = new Thickness(0, 0, 6, 4)
        };
        combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is string s) onFolderSelected(s); };
        top.Children.Add(combo);

        var pathBox = new WpfTextBox
        {
            Text = envPath,
            Width = 240,
            Padding = new Thickness(6, 4, 6, 4),
            FontFamily = monoFont,
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 6, 4)
        };
        pathBox.TextChanged += (_, _) => onEnvPathChanged(pathBox.Text);
        top.Children.Add(pathBox);

        top.Children.Add(MakeStyledButton("Browse .env…", p.IdleCard, p.PrimaryInk, p.Border, onBrowseEnv));
        top.Children.Add(MakeStyledButton("Compare", p.AccentSoft, p.Accent, p.Border, onCompare));
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);

        var body = new StackPanel();
        if (!string.IsNullOrEmpty(status))
        {
            body.Children.Add(new TextBlock
            {
                Text = status,
                FontSize = 11.5,
                Foreground = BrushOf(p.Accent),
                Margin = new Thickness(0, 0, 0, 6)
            });
        }

        if (report is { } rep)
        {
            var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            bar.Children.Add(MakePill($"Match: {rep.MatchingCount}", p.IdleCard, p.Accent, uiFont, monoFont, mono: true));
            bar.Children.Add(MakePill($"Missing Local: {rep.MissingInLocal.Count}", PastelColor.FromHex(0xFDEFD4), PastelColor.FromHex(0xA86012), uiFont, monoFont, mono: true));
            bar.Children.Add(MakePill($"Changed: {rep.DifferentValues.Count}", PastelColor.FromHex(0xFCE0E4), PastelColor.FromHex(0xB82638), uiFont, monoFont, mono: true));
            bar.Children.Add(MakePill($"Local Only: {rep.MissingInVault.Count}", PastelColor.FromHex(0xEFE0FA), PastelColor.FromHex(0x7A37A8), uiFont, monoFont, mono: true));

            if (!isReadOnly && (rep.MissingInVault.Count > 0 || rep.DifferentValues.Count > 0))
            {
                bar.Children.Add(MakeStyledButton("Pull .env → Nook", p.IdleCard, p.PrimaryInk, p.Border, () => onPullToVault(rep)));
            }
            if (rep.MissingInLocal.Count > 0 || rep.DifferentValues.Count > 0)
            {
                bar.Children.Add(MakeStyledButton("Sync Nook → .env", p.AccentSoft, p.Accent, p.Border, () => onSyncToEnv(rep)));
            }

            body.Children.Add(bar);
            foreach (var d in rep.AllDrifts)
            {
                body.Children.Add(new TextBlock
                {
                    Text = $"[{d.Status}] {d.Key}",
                    FontFamily = monoFont,
                    FontSize = 11.5,
                    Foreground = BrushOf(p.PrimaryInk),
                    Margin = new Thickness(2)
                });
            }
        }

        dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body });
        return dock;
    }

    public static Border BuildRichNoteCard(
        NoteItem note,
        bool selected,
        bool showFolderChip,
        HashSet<Guid> reusedSet,
        PastelTheme theme,
        PastelPalette p,
        WpfFontFamily uiFont,
        WpfFontFamily monoFont,
        Action onSelect,
        WpfContextMenu contextMenu)
    {
        var card = new Border
        {
            Background = BrushOf(selected ? p.SelectedCard : p.IdleCard),
            BorderBrush = BrushOf(selected ? p.Accent : p.Border, selected ? 0.8 : 0.55),
            BorderThickness = new Thickness(selected ? 1.3 : 1.0),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(0, 0, 0, 5),
            Cursor = WpfCursors.Hand
        };

        var vStack = new StackPanel { Margin = new Thickness(11, 7, 9, 7) };
        var titleRow = new DockPanel();

        if (note.Secrets.Any(s => TotpGenerator.ConfigurationFor(s) is not null))
        {
            var totpPill = MakePill("2FA", p.AccentSoft, p.Accent, uiFont, monoFont, mono: true);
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

        var (catDot, catBadgeBg) = note.Category.CategoryStyle();
        var subRow = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
        subRow.Children.Add(new Border
        {
            Background = BrushOf(catBadgeBg, theme.IsDark() ? 0.28 : 1.0),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(6, 1, 6, 1),
            Margin = new Thickness(0, 0, 4, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = note.Category.DisplayName(),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushOf(theme.IsDark() ? p.PrimaryInk : catDot)
            }
        });

        var populatedCount = note.Secrets.Count(s => !string.IsNullOrWhiteSpace(s.Value));
        var summaryText = note.Secrets.Count > 0
            ? $"{populatedCount}/{note.Secrets.Count} secret{(note.Secrets.Count == 1 ? "" : "s")}"
            : (note.Mode == NoteMode.CredentialPaste ? "Credential Paste" : string.Empty);
        if (summaryText.Length > 0)
        {
            subRow.Children.Add(new TextBlock
            {
                Text = summaryText,
                FontSize = 10.8,
                Foreground = BrushOf(p.SecondaryInk),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 5, 2)
            });
        }

        if (showFolderChip && note.NormalizedFolder is { } folderName)
        {
            subRow.Children.Add(new Border
            {
                Background = BrushOf(p.HeaderBackground, 0.9),
                BorderBrush = BrushOf(p.Border, 0.65),
                BorderThickness = new Thickness(0.8),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 4, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = $"📁 {folderName}",
                    FontSize = 10,
                    Foreground = BrushOf(p.SecondaryInk),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 110
                }
            });
        }
        vStack.Children.Add(subRow);

        var hasReused = note.Secrets.Any(s => reusedSet.Contains(s.Id));
        var urgent = note.UrgentExpiryState();
        if (hasReused || urgent is not null)
        {
            var badges = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
            if (urgent is { } ex)
            {
                var bg = ex.Kind == SecretExpiryKind.Expired ? PastelColor.FromHex(0xFCE0E4) : PastelColor.FromHex(0xFDEFD4);
                var fg = ex.Kind == SecretExpiryKind.Expired ? PastelColor.FromHex(0x9E1E2E) : PastelColor.FromHex(0x8C4D0B);
                badges.Children.Add(MakePill(ex.BadgeLabel, bg, fg, uiFont, monoFont));
            }
            if (hasReused)
            {
                badges.Children.Add(MakePill("Reused", PastelColor.FromHex(0xEFE0FA), PastelColor.FromHex(0x6E2E8F), uiFont, monoFont));
            }
            vStack.Children.Add(badges);
        }

        var stripe = new Border
        {
            Width = 3.5,
            Background = BrushOf(catDot),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            CornerRadius = new CornerRadius(8, 0, 0, 8)
        };
        var contentGrid = new Grid();
        contentGrid.Children.Add(vStack);
        contentGrid.Children.Add(stripe);
        card.Child = contentGrid;
        card.MouseLeftButtonUp += (_, _) => onSelect();
        card.ContextMenu = contextMenu;
        return card;
    }

    public static Border BuildSavePhaseBadge(
        VaultSavePhase phase,
        bool isReadOnly,
        PastelPalette p,
        WpfFontFamily uiFont,
        WpfFontFamily monoFont)
    {
        if (isReadOnly)
        {
            return MakePill("Read-only", PastelColor.FromHex(0xFCE4D6), PastelColor.FromHex(0x8F3609), uiFont, monoFont, mono: true);
        }

        return phase.Kind switch
        {
            VaultSavePhaseKind.Paused => MakePill($"⚠ {phase.Label}", PastelColor.FromHex(0xFDEFD4), PastelColor.FromHex(0x8C4D0B), uiFont, monoFont, mono: true),
            VaultSavePhaseKind.Failed => MakePill($"⚠ {phase.Label}", PastelColor.FromHex(0xFCE0E4), PastelColor.FromHex(0x9E1E2E), uiFont, monoFont, mono: true),
            VaultSavePhaseKind.Saving => MakePill(phase.Label, p.AccentSoft, p.Accent, uiFont, monoFont, mono: true),
            VaultSavePhaseKind.Unsaved => MakePill(phase.Label, p.IdleCard, p.Accent, uiFont, monoFont, mono: true),
            _ => MakePill($"✓ {phase.Label}", p.IdleCard, p.SecondaryInk, uiFont, monoFont, mono: true)
        };
    }

    public static UIElement BuildPersistentRecoveryBanner(
        VaultSavePhase phase,
        string detailMessage,
        bool canRetrySave,
        bool canExportRecovery,
        PastelTheme theme,
        PastelPalette p,
        Action onRetrySave,
        Action onExportRecovery,
        Action? onReviewConflict)
    {
        var isConflict = phase.IsConflictPaused;
        var bg = theme.IsDark()
            ? (isConflict ? PastelColor.FromHex(0x3B2B14) : PastelColor.FromHex(0x3F1B22))
            : (isConflict ? PastelColor.FromHex(0xFFF3D9) : PastelColor.FromHex(0xFDE8EC));
        var border = theme.IsDark()
            ? (isConflict ? PastelColor.FromHex(0xA67428) : PastelColor.FromHex(0xB84758))
            : (isConflict ? PastelColor.FromHex(0xD99B3B) : PastelColor.FromHex(0xD66B7B));
        var fg = theme.IsDark()
            ? (isConflict ? PastelColor.FromHex(0xFFE6B5) : PastelColor.FromHex(0xFFD5DC))
            : (isConflict ? PastelColor.FromHex(0x754106) : PastelColor.FromHex(0x8A1A29));

        var dock = new DockPanel();
        var btns = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (canRetrySave)
        {
            btns.Children.Add(MakeStyledButton("Retry Save", p.IdleCard, p.PrimaryInk, border, onRetrySave, true, "Attempt saving in-memory changes to disk"));
        }
        if (canExportRecovery)
        {
            btns.Children.Add(MakeStyledButton("Export Encrypted Recovery Copy…", p.IdleCard, p.PrimaryInk, border, onExportRecovery, true, "Write an encrypted .nookbackup copy of in-memory changes without altering the primary vault"));
        }
        if (isConflict && onReviewConflict is not null)
        {
            btns.Children.Add(MakeStyledButton("Review & Resolve…", p.Accent, AccentForegroundFor(theme, p), p.Accent, onReviewConflict, true, "Inspect masked conflict details and choose how to recover safely"));
        }
        DockPanel.SetDock(btns, Dock.Right);
        dock.Children.Add(btns);

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        textStack.Children.Add(new TextBlock
        {
            Text = isConflict
                ? "⚠ Saving paused — External vault change or conflict copy detected"
                : "⚠ Couldn't save vault — Your changes remain safely in memory",
            FontWeight = FontWeights.Bold,
            FontSize = 11.8,
            Foreground = BrushOf(fg)
        });
        textStack.Children.Add(new TextBlock
        {
            Text = detailMessage,
            FontSize = 11,
            Foreground = BrushOf(fg),
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 36,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        dock.Children.Add(textStack);

        return new Border
        {
            Background = BrushOf(bg),
            BorderBrush = BrushOf(border),
            BorderThickness = new Thickness(0, 0, 0, 1.2),
            Padding = new Thickness(14, 7, 14, 7),
            Child = dock
        };
    }

    public static UIElement BuildConflictRecoveryOverlay(
        VaultDiskConflictSummary diskSummary,
        string? conflictReason,
        int memoryActiveNotes,
        int memoryTrashedNotes,
        int memorySecrets,
        int memoryQuickLaunch,
        string protectionLabel,
        bool isReadOnly,
        PastelTheme theme,
        PastelPalette p,
        WpfFontFamily monoFont,
        Action onExportRecovery,
        Action onKeepBothAndReload,
        Action onKeepEditingInMemory)
    {
        var stack = new StackPanel { Margin = new Thickness(20), MaxWidth = 680 };

        stack.Children.Add(new TextBlock
        {
            Text = "⚠ Vault Conflict Recovery",
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Foreground = BrushOf(p.PrimaryInk),
            Margin = new Thickness(0, 0, 0, 4)
        });
        stack.Children.Add(new TextBlock
        {
            Text = "Automatic overwriting and timestamp merging are disabled so concurrent edits or cloud sync copies are never lost. All secret values stay masked below.",
            FontSize = 11.5,
            Foreground = BrushOf(p.SecondaryInk),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });

        if (!string.IsNullOrWhiteSpace(conflictReason))
        {
            stack.Children.Add(new Border
            {
                Background = BrushOf(p.HeaderBackground),
                BorderBrush = BrushOf(p.Border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 12),
                Child = new TextBlock
                {
                    Text = conflictReason,
                    FontSize = 11.5,
                    Foreground = BrushOf(p.PrimaryInk),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        // Masked side-by-side summary grid
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var memStack = new StackPanel();
        memStack.Children.Add(new TextBlock { Text = "IN-MEMORY SESSION (MASKED)", FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = BrushOf(p.Accent), Margin = new Thickness(0, 0, 0, 5) });
        memStack.Children.Add(new TextBlock { Text = $"• {memoryActiveNotes} active note(s), {memoryTrashedNotes} trashed", FontSize = 11.5, Foreground = BrushOf(p.PrimaryInk) });
        memStack.Children.Add(new TextBlock { Text = $"• {memorySecrets} secret field(s) (values masked)", FontSize = 11.5, Foreground = BrushOf(p.PrimaryInk) });
        memStack.Children.Add(new TextBlock { Text = $"• {memoryQuickLaunch} Quick Launch endpoint(s)", FontSize = 11.5, Foreground = BrushOf(p.PrimaryInk) });
        memStack.Children.Add(new TextBlock { Text = $"• Protection: {protectionLabel}", FontSize = 11, Foreground = BrushOf(p.SecondaryInk), Margin = new Thickness(0, 4, 0, 0) });

        var memCard = new Border
        {
            Background = BrushOf(p.SecretRowBackground),
            BorderBrush = BrushOf(p.Border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12),
            Child = memStack
        };
        Grid.SetColumn(memCard, 0);
        grid.Children.Add(memCard);

        var diskStack = new StackPanel();
        diskStack.Children.Add(new TextBlock { Text = "ON-DISK VAULT METADATA", FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = BrushOf(p.Accent), Margin = new Thickness(0, 0, 0, 5) });
        diskStack.Children.Add(new TextBlock { Text = diskSummary.VaultPath, FontFamily = monoFont, FontSize = 10.5, Foreground = BrushOf(p.SecondaryInk), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
        if (diskSummary.PrimaryExists)
        {
            var sizeStr = diskSummary.PrimarySizeBytes.HasValue ? $"{diskSummary.PrimarySizeBytes.Value:N0} bytes" : "Unknown size";
            var modStr = diskSummary.PrimaryModifiedUtc.HasValue ? diskSummary.PrimaryModifiedUtc.Value.LocalDateTime.ToString("g") : "Unknown";
            diskStack.Children.Add(new TextBlock { Text = $"• File size: {sizeStr}", FontSize = 11.5, Foreground = BrushOf(p.PrimaryInk) });
            diskStack.Children.Add(new TextBlock { Text = $"• Last modified: {modStr}", FontSize = 11.5, Foreground = BrushOf(p.PrimaryInk) });
            if (!string.IsNullOrWhiteSpace(diskSummary.PrimaryHeaderSummary))
            {
                diskStack.Children.Add(new TextBlock { Text = $"• Header: {diskSummary.PrimaryHeaderSummary}", FontSize = 11.5, Foreground = BrushOf(p.PrimaryInk) });
            }
        }
        if (!string.IsNullOrWhiteSpace(diskSummary.ReadError))
        {
            diskStack.Children.Add(new TextBlock { Text = $"• Status: {diskSummary.ReadError}", FontSize = 11, Foreground = System.Windows.Media.Brushes.Crimson, TextWrapping = TextWrapping.Wrap });
        }
        if (diskSummary.ConflictCopies.Count > 0)
        {
            diskStack.Children.Add(new TextBlock { Text = $"• Sibling conflict copies ({diskSummary.ConflictCopies.Count}):", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 4, 0, 2) });
            foreach (var copy in diskSummary.ConflictCopies.Take(4))
            {
                diskStack.Children.Add(new TextBlock { Text = $"  - {Path.GetFileName(copy)}", FontFamily = monoFont, FontSize = 10.5, Foreground = BrushOf(p.SecondaryInk), TextTrimming = TextTrimming.CharacterEllipsis });
            }
        }

        var diskCard = new Border
        {
            Background = BrushOf(p.SecretRowBackground),
            BorderBrush = BrushOf(p.Border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12),
            Child = diskStack
        };
        Grid.SetColumn(diskCard, 2);
        grid.Children.Add(diskCard);
        stack.Children.Add(grid);

        var actionRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
        actionRow.Children.Add(MakeStyledButton(
            "Export Encrypted Recovery Copy…",
            p.Accent,
            AccentForegroundFor(theme, p),
            p.Accent,
            onExportRecovery,
            !isReadOnly,
            isReadOnly ? "File exports are disabled in read-only mode" : "Export an encrypted .nookbackup snapshot of your in-memory edits"));

        actionRow.Children.Add(MakeStyledButton(
            "Keep Both & Reload Disk Vault",
            p.AccentSoft,
            p.Accent,
            p.Accent,
            onKeepBothAndReload,
            !isReadOnly && diskSummary.PrimaryExists,
            isReadOnly
                ? "Disabled in read-only mode"
                : "Writes your in-memory edits to a unique encrypted .conflict-local-*.nook copy first, then reloads the disk vault"));

        actionRow.Children.Add(MakeStyledButton(
            "Keep Editing in Memory",
            p.IdleCard,
            p.PrimaryInk,
            p.Border,
            onKeepEditingInMemory,
            true,
            "Return to your workspace with saving paused until the conflict is resolved"));
        stack.Children.Add(actionRow);

        stack.Children.Add(new TextBlock
        {
            Text = "Note: \"Keep Both & Reload Disk Vault\" always writes an encrypted local conflict copy first via PreservePendingConflict. If writing that encrypted copy fails, your in-memory session is kept open and nothing is discarded.",
            FontSize = 10.8,
            Foreground = BrushOf(p.SecondaryInk),
            TextWrapping = TextWrapping.Wrap
        });

        return new Border
        {
            Background = BrushOf(p.WindowBackground),
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = stack }
        };
    }

    public static UIElement BuildBackupVerificationStatusCard(
        BackupVerificationState state,
        BackupVerificationResult? lastResult,
        string? lastError,
        PastelPalette p,
        WpfFontFamily uiFont,
        WpfFontFamily monoFont)
    {
        var (badgeBg, badgeFg) = state switch
        {
            BackupVerificationState.RestoreTested => (PastelColor.FromHex(0xDCF5E6), PastelColor.FromHex(0x165E37)),
            BackupVerificationState.CreatedNotTested => (PastelColor.FromHex(0xFDEFD4), PastelColor.FromHex(0x8C4D0B)),
            _ => (p.IdleCard, p.SecondaryInk)
        };

        var sp = new StackPanel();
        var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        top.Children.Add(new TextBlock
        {
            Text = "Backup Restore Status: ",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushOf(p.PrimaryInk),
            VerticalAlignment = VerticalAlignment.Center
        });
        top.Children.Add(MakePill(state.DisplayLabel(), badgeBg, badgeFg, uiFont, monoFont));
        sp.Children.Add(top);

        if (lastResult is { } r)
        {
            sp.Children.Add(new TextBlock
            {
                Text = $"✓ Verified {r.ActiveNoteCount} active note(s), {r.TrashedNoteCount} trashed, {r.SecretCount} secret(s), {r.QuickLaunchCount} Quick Launch item(s) · {r.KdfName} · {r.VerifiedAt.LocalDateTime:g}",
                FontSize = 11,
                Foreground = BrushOf(p.Accent),
                TextWrapping = TextWrapping.Wrap
            });
        }
        else if (!string.IsNullOrWhiteSpace(lastError))
        {
            sp.Children.Add(new TextBlock
            {
                Text = $"⚠ Verification failed: {lastError}",
                FontSize = 11,
                Foreground = System.Windows.Media.Brushes.Crimson,
                TextWrapping = TextWrapping.Wrap
            });
        }
        else
        {
            sp.Children.Add(new TextBlock
            {
                Text = "Use \"Verify Backup…\" to decrypt a .nookbackup file in memory and confirm your password and payload integrity without changing your live vault.",
                FontSize = 11,
                Foreground = BrushOf(p.SecondaryInk),
                TextWrapping = TextWrapping.Wrap
            });
        }

        return new Border
        {
            Background = BrushOf(p.SecretRowBackground),
            BorderBrush = BrushOf(p.Border, 0.75),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 8),
            Child = sp
        };
    }
}
