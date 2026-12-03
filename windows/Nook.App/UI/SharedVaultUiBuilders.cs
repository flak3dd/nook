using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Nook.Core.Models;
using Nook.Core.Services;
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
}
