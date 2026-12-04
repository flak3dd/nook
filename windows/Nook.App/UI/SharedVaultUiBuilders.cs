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

    public static void AddMenuItem(ItemsControl parent, string header, Action onClick, bool isEnabled = true)
    {
        var item = new System.Windows.Controls.MenuItem { Header = header, IsEnabled = isEnabled };
        item.Click += (_, _) => onClick();
        parent.Items.Add(item);
    }

    public static void AddMenuHeader(ItemsControl parent, string header)
    {
        var item = new System.Windows.Controls.MenuItem
        {
            Header = header,
            IsEnabled = false,
            FontWeight = FontWeights.SemiBold,
            FontSize = 10.5
        };
        parent.Items.Add(item);
    }

    public static string FormatRelativeTime(DateTimeOffset timestamp, DateTimeOffset? now = null)
    {
        var span = (now ?? DateTimeOffset.UtcNow) - timestamp;
        if (span.TotalSeconds < 60) return "now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}m ago";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours}h ago";
        if (span.TotalDays < 7) return $"{(int)span.TotalDays}d ago";
        return timestamp.ToLocalTime().ToString("MMM d");
    }

    public static string CategoryIconGlyph(NoteCategory category) => category switch
    {
        NoteCategory.Login => "🔑",
        NoteCategory.ApiKey => "⚡",
        NoteCategory.Secret => "🔒",
        NoteCategory.Server => "🖥",
        NoteCategory.Finance => "💳",
        _ => "📄"
    };

    public static WpfButton MakeCalmButton(
        string label,
        PastelColor bg,
        PastelColor fg,
        PastelColor hoverBgColor,
        Action onClick,
        bool enabled = true,
        string? tooltip = null,
        Thickness? padding = null,
        double minHeight = 30,
        double minWidth = 30,
        double fontSize = 11.5,
        PastelColor? border = null)
    {
        var baseBg = MediaColor.FromArgb(bg.A, bg.R, bg.G, bg.B);
        var hoverBg = MediaColor.FromArgb(hoverBgColor.A, hoverBgColor.R, hoverBgColor.G, hoverBgColor.B);
        var pressedBg = ShiftBrightness(hoverBg, 0.94);
        var hasBorder = border.HasValue;
        var baseBorder = hasBorder
            ? MediaColor.FromArgb((byte)Math.Clamp((int)Math.Round(border!.Value.A * 0.7), 0, 255), border.Value.R, border.Value.G, border.Value.B)
            : MediaColor.FromArgb(0, 0, 0, 0);
        var hoverBorder = hasBorder
            ? MediaColor.FromArgb(border!.Value.A, border.Value.R, border.Value.G, border.Value.B)
            : MediaColor.FromArgb(0, 0, 0, 0);

        var bgBrush = new SolidColorBrush(baseBg);
        var borderBrush = new SolidColorBrush(baseBorder);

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
            BorderThickness = new Thickness(hasBorder ? 1 : 0),
            Padding = padding ?? new Thickness(9, 4, 9, 4),
            Margin = new Thickness(2, 0, 2, 0),
            FontSize = fontSize,
            FontWeight = FontWeights.SemiBold,
            IsEnabled = enabled,
            Opacity = enabled ? 1.0 : 0.48,
            ToolTip = tooltip,
            MinHeight = minHeight,
            MinWidth = minWidth,
            Cursor = WpfCursors.Hand,
            Template = template
        };
        System.Windows.Automation.AutomationProperties.SetName(btn, string.IsNullOrWhiteSpace(tooltip) ? label : tooltip);

        btn.MouseEnter += (_, _) =>
        {
            if (!btn.IsEnabled) return;
            bgBrush.Color = hoverBg;
            borderBrush.Color = hoverBorder;
        };
        btn.MouseLeave += (_, _) =>
        {
            bgBrush.Color = baseBg;
            borderBrush.Color = baseBorder;
        };
        btn.PreviewMouseLeftButtonDown += (_, _) =>
        {
            if (!btn.IsEnabled) return;
            bgBrush.Color = pressedBg;
        };
        btn.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (!btn.IsEnabled) return;
            bgBrush.Color = btn.IsMouseOver ? hoverBg : baseBg;
        };
        btn.IsEnabledChanged += (_, _) => { btn.Opacity = btn.IsEnabled ? 1.0 : 0.48; };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    public static System.Windows.Controls.MenuItem BuildNoteExportSubMenu(
        NoteItem note,
        bool isReadOnly,
        Action<NoteItem, NoteExportFormat, bool> onExportFile,
        Action<NoteItem, NoteExportFormat, bool> onCopyExport)
    {
        var exportMenu = new System.Windows.Controls.MenuItem { Header = "⤴ Export / Copy Note" };
        if (!isReadOnly)
        {
            AddMenuItem(exportMenu, "Export as Markdown (.md)…", () => onExportFile(note, NoteExportFormat.Markdown, false));
            AddMenuItem(exportMenu, "Export as Plain Text (.txt)…", () => onExportFile(note, NoteExportFormat.PlainText, false));
            if (note.Secrets.Count > 0)
            {
                exportMenu.Items.Add(new Separator());
                AddMenuItem(exportMenu, "Export Redacted Markdown (.md)…", () => onExportFile(note, NoteExportFormat.Markdown, true));
                AddMenuItem(exportMenu, "Export Redacted Plain Text (.txt)…", () => onExportFile(note, NoteExportFormat.PlainText, true));
            }
            exportMenu.Items.Add(new Separator());
        }
        AddMenuItem(exportMenu, "Copy as Markdown", () => onCopyExport(note, NoteExportFormat.Markdown, false));
        AddMenuItem(exportMenu, "Copy as Plain Text", () => onCopyExport(note, NoteExportFormat.PlainText, false));
        return exportMenu;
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
        var idleBg = MediaColor.FromArgb(0, 0, 0, 0);
        var hoverBg = MediaColor.FromArgb(
            (byte)Math.Clamp((int)Math.Round(p.AccentSoft.A * 0.45), 0, 255),
            p.AccentSoft.R,
            p.AccentSoft.G,
            p.AccentSoft.B);
        var selectedBg = MediaColor.FromArgb(p.SelectedCard.A, p.SelectedCard.R, p.SelectedCard.G, p.SelectedCard.B);
        var bgBrush = new SolidColorBrush(selected ? selectedBg : idleBg);

        var displayTitle = string.IsNullOrWhiteSpace(note.Title) ? "Untitled Note" : note.Title.Trim();
        var card = new Border
        {
            Background = bgBrush,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(11, 9, 11, 9),
            Margin = new Thickness(0, 0, 0, 3),
            Cursor = WpfCursors.Hand
        };
        System.Windows.Automation.AutomationProperties.SetName(card, $"{displayTitle}, {note.Category.DisplayName()}");

        if (!selected)
        {
            card.MouseEnter += (_, _) => bgBrush.Color = hoverBg;
            card.MouseLeave += (_, _) => bgBrush.Color = idleBg;
        }

        var (catDot, catBadgeBg) = note.Category.CategoryStyle();
        var rowGrid = new Grid();
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var iconBadge = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(8),
            Background = BrushOf(theme.IsDark() ? catDot : catBadgeBg, theme.IsDark() ? 0.22 : 1.0),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = CategoryIconGlyph(note.Category),
                FontSize = 13,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetColumn(iconBadge, 0);
        rowGrid.Children.Add(iconBadge);

        var vStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

        // Line 1: Title + subtle relative timestamp
        var titleRow = new DockPanel();
        var relTime = new TextBlock
        {
            Text = FormatRelativeTime(note.UpdatedAt),
            FontFamily = uiFont,
            FontSize = 10.5,
            Foreground = BrushOf(p.SecondaryInk),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0)
        };
        DockPanel.SetDock(relTime, Dock.Right);
        titleRow.Children.Add(relTime);

        titleRow.Children.Add(new TextBlock
        {
            Text = (note.IsPinned ? "★ " : string.Empty) + displayTitle,
            FontFamily = uiFont,
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.8,
            Foreground = BrushOf(selected ? p.Accent : p.PrimaryInk),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });
        vStack.Children.Add(titleRow);

        // Line 2: Folder / Category · N secrets + compact badges only when present
        var subRow = new DockPanel { Margin = new Thickness(0, 2.5, 0, 0) };

        var hasTotp = note.Secrets.Any(s => TotpGenerator.ConfigurationFor(s) is not null);
        var hasReused = note.Secrets.Any(s => reusedSet.Contains(s.Id));
        var urgent = note.UrgentExpiryState();
        if (hasTotp || hasReused || urgent is not null)
        {
            var badges = new StackPanel
            {
                Orientation = WpfOrientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            if (hasTotp)
            {
                var totpPill = MakePill("2FA", p.AccentSoft, p.Accent, uiFont, monoFont, mono: true);
                totpPill.Padding = new Thickness(5, 0.5, 5, 0.5);
                totpPill.Margin = new Thickness(2, 0, 0, 0);
                badges.Children.Add(totpPill);
            }
            if (urgent is { } ex)
            {
                var fg = theme.IsDark()
                    ? (ex.Kind == SecretExpiryKind.Expired ? PastelColor.FromHex(0xFF9EA8) : PastelColor.FromHex(0xFFD180))
                    : (ex.Kind == SecretExpiryKind.Expired ? PastelColor.FromHex(0xB82638) : PastelColor.FromHex(0x9E570A));
                badges.Children.Add(new TextBlock
                {
                    Text = ex.BadgeLabel,
                    FontFamily = uiFont,
                    FontSize = 9.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = BrushOf(fg),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(5, 0, 0, 0)
                });
            }
            if (hasReused)
            {
                var fg = theme.IsDark() ? PastelColor.FromHex(0xD9B5FA) : PastelColor.FromHex(0x7A3399);
                badges.Children.Add(new TextBlock
                {
                    Text = "Reused",
                    FontFamily = uiFont,
                    FontSize = 9.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = BrushOf(fg),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(5, 0, 0, 0)
                });
            }
            DockPanel.SetDock(badges, Dock.Right);
            subRow.Children.Add(badges);
        }

        var subParts = new List<string>(3);
        if (showFolderChip && note.NormalizedFolder is { } folderName)
        {
            subParts.Add(folderName);
        }
        subParts.Add(note.Category.DisplayName());
        var leftPrefix = string.Join(" / ", subParts);
        var subtitle = note.Secrets.Count > 0
            ? $"{leftPrefix} · {note.Secrets.Count} {(note.Secrets.Count == 1 ? "secret" : "secrets")}"
            : (note.Mode == NoteMode.CredentialPaste ? $"{leftPrefix} · Paste" : leftPrefix);

        subRow.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontFamily = uiFont,
            FontSize = 11.2,
            Foreground = BrushOf(p.SecondaryInk),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });
        vStack.Children.Add(subRow);

        Grid.SetColumn(vStack, 1);
        rowGrid.Children.Add(vStack);

        card.Child = rowGrid;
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
            return new Border
            {
                Background = System.Windows.Media.Brushes.Transparent,
                Padding = new Thickness(4, 1, 4, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "Read-only",
                    FontFamily = uiFont,
                    FontSize = 11,
                    FontWeight = FontWeights.Medium,
                    Foreground = BrushOf(p.SecondaryInk)
                }
            };
        }

        return phase.Kind switch
        {
            VaultSavePhaseKind.Paused => MakePill($"⚠ {phase.Label}", PastelColor.FromHex(0xFDEFD4), PastelColor.FromHex(0x8C4D0B), uiFont, monoFont),
            VaultSavePhaseKind.Failed => MakePill($"⚠ {phase.Label}", PastelColor.FromHex(0xFCE0E4), PastelColor.FromHex(0x9E1E2E), uiFont, monoFont),
            VaultSavePhaseKind.Saving => new Border
            {
                Background = System.Windows.Media.Brushes.Transparent,
                Padding = new Thickness(4, 1, 4, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = phase.Label,
                    FontFamily = uiFont,
                    FontSize = 11,
                    FontWeight = FontWeights.Medium,
                    Foreground = BrushOf(p.Accent)
                }
            },
            VaultSavePhaseKind.Unsaved => new Border
            {
                Background = System.Windows.Media.Brushes.Transparent,
                Padding = new Thickness(4, 1, 4, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = $"● {phase.Label}",
                    FontFamily = uiFont,
                    FontSize = 11,
                    FontWeight = FontWeights.Medium,
                    Foreground = BrushOf(p.Accent)
                }
            },
            _ => new Border
            {
                Background = System.Windows.Media.Brushes.Transparent,
                Padding = new Thickness(4, 1, 4, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = $"✓ {phase.Label}",
                    FontFamily = uiFont,
                    FontSize = 11,
                    FontWeight = FontWeights.Medium,
                    Foreground = BrushOf(p.SecondaryInk)
                }
            }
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

    public static UIElement BuildIntegrationsOverlay(
        IntegrationsOverlayState state,
        AppSettings settings,
        IReadOnlyList<NoteItem> activeNotes,
        IReadOnlyList<string> allFolders,
        bool isReadOnly,
        string cliBinaryName,
        string? customVaultPath,
        PastelTheme theme,
        PastelPalette p,
        WpfFontFamily uiFont,
        WpfFontFamily monoFont,
        Action onClose,
        Action onRefresh,
        Action onSaveSettings,
        Action<string, string> onCopyText,
        Action onBrowseGuardRepo,
        Action onScanGuardRepo,
        Action onInstallGuardHook,
        Action<CloudBridgeTarget> onRunCloudDiff,
        Action<CloudBridgeTarget> onRunCloudPush)
    {
        var integ = settings.Integrations;
        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };

        // Top header + 3 tabs
        var headerStack = new StackPanel();
        var topRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var doneBtn = MakeStyledButton("Done", p.AccentSoft, p.Accent, p.Border, onClose);
        DockPanel.SetDock(doneBtn, Dock.Right);
        topRow.Children.Add(doneBtn);

        var titleStack = new StackPanel();
        titleStack.Children.Add(new TextBlock
        {
            Text = "🔌 Integrations & Cloud Bridges",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushOf(p.PrimaryInk)
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = isReadOnly
                ? "Read-only session: Schema Preview, Template Dry-Run, Repo Leak Scan & Cloud Diff are available. Saving settings, git hooks & cloud pushes are blocked."
                : "Opt-in developer, AI-agent, pre-commit leak guard, and Cloud/CI workflows. Every integration starts OFF by default.",
            FontSize = 11.2,
            Foreground = BrushOf(isReadOnly ? PastelColor.FromHex(0x8C4D0B) : p.SecondaryInk),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        });
        topRow.Children.Add(titleStack);
        headerStack.Children.Add(topRow);

        var tabDefs = new (IntegrationsTab Tab, string Label)[]
        {
            (IntegrationsTab.AiAgentsMcp, "🤖 AI Agents & MCP"),
            (IntegrationsTab.InjectLeakGuard, "🧪 Inject & Leak Guard"),
            (IntegrationsTab.CloudCiBridges, "☁ Cloud & CI Bridges")
        };
        var tabBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var (tab, label) in tabDefs)
        {
            var t = tab;
            var active = state.ActiveTab == t;
            var btn = MakeStyledButton(
                label,
                active ? p.Accent : p.IdleCard,
                active ? AccentForegroundFor(theme, p) : p.PrimaryInk,
                active ? p.Accent : p.Border,
                () => { state.ActiveTab = t; onRefresh(); },
                padding: new Thickness(11, 5, 11, 5));
            tabBar.Children.Add(btn);
        }
        headerStack.Children.Add(tabBar);
        headerStack.Children.Add(new Border { Height = 1, Background = BrushOf(p.Border, 0.55), Margin = new Thickness(0, 0, 0, 10) });
        DockPanel.SetDock(headerStack, Dock.Top);
        root.Children.Add(headerStack);

        var body = new StackPanel { Margin = new Thickness(2, 0, 8, 14) };

        if (state.ActiveTab == IntegrationsTab.AiAgentsMcp)
        {
            BuildAiAgentsMcpTab(body, state, integ, activeNotes, allFolders, isReadOnly, cliBinaryName, customVaultPath, p, uiFont, monoFont, onRefresh, onSaveSettings, onCopyText);
        }
        else if (state.ActiveTab == IntegrationsTab.InjectLeakGuard)
        {
            BuildInjectAndLeakGuardTab(body, state, activeNotes, isReadOnly, cliBinaryName, p, uiFont, monoFont, onCopyText, onBrowseGuardRepo, onScanGuardRepo, onInstallGuardHook);
        }
        else
        {
            BuildCloudBridgesTab(body, state, integ, allFolders, isReadOnly, theme, p, uiFont, monoFont, onRefresh, onSaveSettings, onRunCloudDiff, onRunCloudPush);
        }

        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body });
        return new Border
        {
            Background = BrushOf(p.WindowBackground),
            Child = root
        };
    }

    private static void BuildAiAgentsMcpTab(
        StackPanel body,
        IntegrationsOverlayState state,
        IntegrationSettings integ,
        IReadOnlyList<NoteItem> activeNotes,
        IReadOnlyList<string> allFolders,
        bool isReadOnly,
        string cliBinaryName,
        string? customVaultPath,
        PastelPalette p,
        WpfFontFamily uiFont,
        WpfFontFamily monoFont,
        Action onRefresh,
        Action onSaveSettings,
        Action<string, string> onCopyText)
    {
        body.Children.Add(new TextBlock
        {
            Text = "Opt-In Controls (All OFF by Default)",
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            Foreground = BrushOf(p.PrimaryInk),
            Margin = new Thickness(0, 0, 0, 6)
        });

        void AddOptInToggle(string label, bool isChecked, Action<bool> setter)
        {
            var cb = new WpfCheckBox
            {
                Content = label,
                IsChecked = isChecked,
                IsEnabled = !isReadOnly,
                Foreground = BrushOf(p.PrimaryInk),
                FontSize = 11.8,
                Margin = new Thickness(0, 0, 0, 5)
            };
            cb.Checked += (_, _) => { if (isReadOnly) return; setter(true); onSaveSettings(); onRefresh(); };
            cb.Unchecked += (_, _) => { if (isReadOnly) return; setter(false); onSaveSettings(); onRefresh(); };
            body.Children.Add(cb);
        }

        AddOptInToggle($"Enable Schema-Only MCP Server ({cliBinaryName} mcp — zero raw secret values ever returned)", integ.AllowMcpServer, v => integ.AllowMcpServer = v);
        AddOptInToggle($"Enable Host-Pinned Blind Credential Proxy ({cliBinaryName} proxy — 127.0.0.1 + 256-bit token + HTTPS pin)", integ.AllowCredentialProxy, v => integ.AllowCredentialProxy = v);
        AddOptInToggle($"Enable Cloud & CI Secret Bridges ({cliBinaryName} cloud — dry-run first, stdin-only)", integ.AllowCloudBridges, v => integ.AllowCloudBridges = v);

        // MCP Folder Scope
        body.Children.Add(new TextBlock
        {
            Text = "MCP Folder Scope (--allow-folders; leave all unchecked to expose all non-trashed folder schemas)",
            FontWeight = FontWeights.SemiBold,
            FontSize = 12,
            Foreground = BrushOf(p.PrimaryInk),
            Margin = new Thickness(0, 10, 0, 4)
        });
        if (allFolders.Count == 0)
        {
            body.Children.Add(new TextBlock { Text = "No folders in this vault yet.", FontSize = 11, Foreground = BrushOf(p.SecondaryInk), Margin = new Thickness(0, 0, 0, 8) });
        }
        else
        {
            var folderWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var folder in allFolders)
            {
                var fname = folder;
                var selected = integ.AllowedMcpFolders.Any(f => string.Equals(f, fname, StringComparison.OrdinalIgnoreCase));
                var cb = new WpfCheckBox
                {
                    Content = fname,
                    IsChecked = selected,
                    IsEnabled = !isReadOnly,
                    Foreground = BrushOf(p.PrimaryInk),
                    FontSize = 11.5,
                    Margin = new Thickness(0, 0, 12, 4)
                };
                cb.Checked += (_, _) =>
                {
                    if (isReadOnly) return;
                    if (!integ.AllowedMcpFolders.Any(f => string.Equals(f, fname, StringComparison.OrdinalIgnoreCase)))
                        integ.AllowedMcpFolders.Add(fname);
                    onSaveSettings();
                    onRefresh();
                };
                cb.Unchecked += (_, _) =>
                {
                    if (isReadOnly) return;
                    integ.AllowedMcpFolders.RemoveAll(f => string.Equals(f, fname, StringComparison.OrdinalIgnoreCase));
                    onSaveSettings();
                    onRefresh();
                };
                folderWrap.Children.Add(cb);
            }
            body.Children.Add(folderWrap);
        }

        // 1-click Copy MCP Config JSON
        var mcpConfigJson = BlindMcpServer.BuildClientConfigJson(cliBinaryName, integ.AllowedMcpFolders, customVaultPath);
        var mcpRow = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        var copyMcpBtn = MakeStyledButton("📋 Copy MCP Config JSON", p.AccentSoft, p.Accent, p.Border, () => onCopyText(mcpConfigJson, "MCP Config JSON"));
        DockPanel.SetDock(copyMcpBtn, Dock.Right);
        mcpRow.Children.Add(copyMcpBtn);
        mcpRow.Children.Add(new TextBlock
        {
            Text = "MCP Client Config (Claude Desktop / Cursor / VS Code)",
            FontWeight = FontWeights.SemiBold,
            FontSize = 12,
            Foreground = BrushOf(p.PrimaryInk),
            VerticalAlignment = VerticalAlignment.Center
        });
        body.Children.Add(mcpRow);

        body.Children.Add(new WpfTextBox
        {
            Text = mcpConfigJson,
            IsReadOnly = true,
            FontFamily = monoFont,
            FontSize = 11,
            Background = BrushOf(p.SecretRowBackground),
            Foreground = BrushOf(p.PrimaryInk),
            BorderBrush = BrushOf(p.Border, 0.75),
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 0, 0, 10),
            TextWrapping = TextWrapping.Wrap
        });

        // Live Schema Preview (Labels Only — Zero Secret Values)
        var scopeSet = integ.AllowedMcpFolders.Count > 0
            ? new HashSet<string>(integ.AllowedMcpFolders, StringComparer.OrdinalIgnoreCase)
            : null;
        var scopedNotes = activeNotes
            .Where(n => scopeSet is null || (n.NormalizedFolder is not null && scopeSet.Contains(n.NormalizedFolder)))
            .ToList();

        body.Children.Add(new TextBlock
        {
            Text = $"Live Schema Preview ({scopedNotes.Count} note(s) visible to MCP · Labels Only, Zero Values)",
            FontWeight = FontWeights.SemiBold,
            FontSize = 12,
            Foreground = BrushOf(p.PrimaryInk),
            Margin = new Thickness(0, 2, 0, 4)
        });

        var schemaStack = new StackPanel();
        if (scopedNotes.Count == 0)
        {
            schemaStack.Children.Add(new TextBlock { Text = "No notes match the current MCP folder scope.", FontSize = 11, Foreground = BrushOf(p.SecondaryInk) });
        }
        else
        {
            foreach (var note in scopedNotes.Take(12))
            {
                var folderPrefix = note.NormalizedFolder is not null ? $"[{note.NormalizedFolder}] " : "";
                var labels = note.Secrets.Count > 0
                    ? string.Join(" · ", note.Secrets.Select(s => TotpGenerator.ConfigurationFor(s) is not null ? $"{s.Label} (2FA)" : s.Label))
                    : "(no fields)";
                schemaStack.Children.Add(new TextBlock
                {
                    Text = $"• {folderPrefix}{note.Title} [{note.Category.DisplayName()}]  →  {labels}",
                    FontFamily = monoFont,
                    FontSize = 10.8,
                    Foreground = BrushOf(p.PrimaryInk),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 1, 0, 2)
                });
            }
            if (scopedNotes.Count > 12)
            {
                schemaStack.Children.Add(new TextBlock { Text = $"… +{scopedNotes.Count - 12} more note(s)", FontSize = 10.5, Foreground = BrushOf(p.SecondaryInk) });
            }
        }
        body.Children.Add(new Border
        {
            Background = BrushOf(p.SecretRowBackground),
            BorderBrush = BrushOf(p.Border, 0.75),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 6, 9, 6),
            Margin = new Thickness(0, 0, 0, 12),
            Child = schemaStack
        });

        // Host-Pinned Credential Proxy Command Builder
        body.Children.Add(new TextBlock
        {
            Text = "Host-Pinned Blind Credential Proxy Builder (127.0.0.1)",
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            Foreground = BrushOf(p.PrimaryInk),
            Margin = new Thickness(0, 0, 0, 4)
        });

        var hostInputRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        var hostBox = new WpfTextBox
        {
            Text = state.NewPinnedHost,
            Width = 220,
            IsEnabled = !isReadOnly,
            FontFamily = monoFont,
            FontSize = 11.5,
            Padding = new Thickness(7, 4, 7, 4),
            Margin = new Thickness(0, 0, 6, 4),
            ToolTip = "Hostname to pin (e.g. api.stripe.com)"
        };
        hostBox.TextChanged += (_, _) => state.NewPinnedHost = hostBox.Text;
        hostInputRow.Children.Add(hostBox);

        hostInputRow.Children.Add(MakeStyledButton("+ Pin Host", p.AccentSoft, p.Accent, p.Border, () =>
        {
            if (isReadOnly) return;
            var clean = state.NewPinnedHost.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(clean)) return;
            if (!integ.PinnedProxyHosts.Any(h => string.Equals(h, clean, StringComparison.OrdinalIgnoreCase)))
            {
                integ.PinnedProxyHosts.Add(clean);
                onSaveSettings();
            }
            state.NewPinnedHost = string.Empty;
            onRefresh();
        }, !isReadOnly, isReadOnly ? "Disabled in read-only mode" : "Add pinned HTTPS destination host"));

        var ttlCombo = new WpfComboBox { Width = 140, Margin = new Thickness(8, 0, 0, 4) };
        var ttlOptions = new (string Label, int Seconds)[]
        {
            ("TTL: 5 min", 300),
            ("TTL: 15 min", 900),
            ("TTL: 30 min", 1800),
            ("TTL: 60 min", 3600)
        };
        foreach (var opt in ttlOptions) ttlCombo.Items.Add(new ComboBoxItem { Content = opt.Label, Tag = opt.Seconds });
        ttlCombo.SelectedIndex = Math.Max(0, Array.FindIndex(ttlOptions, o => o.Seconds == state.ProxyTtlSeconds));
        ttlCombo.SelectionChanged += (_, _) =>
        {
            if (ttlCombo.SelectedItem is ComboBoxItem { Tag: int secs })
            {
                state.ProxyTtlSeconds = secs;
                onRefresh();
            }
        };
        hostInputRow.Children.Add(ttlCombo);
        body.Children.Add(hostInputRow);

        if (integ.PinnedProxyHosts.Count > 0)
        {
            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var host in integ.PinnedProxyHosts.ToList())
            {
                var h = host;
                if (isReadOnly)
                {
                    chips.Children.Add(MakePill($"🔒 {h}", p.IdleCard, p.PrimaryInk, uiFont, monoFont, mono: true));
                }
                else
                {
                    chips.Children.Add(MakeStyledButton($"🔒 {h} ✕", p.IdleCard, p.PrimaryInk, p.Border, () =>
                    {
                        integ.PinnedProxyHosts.RemoveAll(x => string.Equals(x, h, StringComparison.OrdinalIgnoreCase));
                        onSaveSettings();
                        onRefresh();
                    }, true, $"Remove pinned host {h}"));
                }
            }
            body.Children.Add(chips);
        }

        var proxyHostsForCmd = integ.PinnedProxyHosts.Count > 0 ? integ.PinnedProxyHosts : (IReadOnlyList<string>)["api.example.com"];
        var proxyCmd = HostPinnedCredentialProxy.BuildCliCommand(proxyHostsForCmd, state.ProxyTtlSeconds, port: 0, cliBinary: cliBinaryName);
        var proxyCmdRow = new DockPanel();
        var copyProxyBtn = MakeStyledButton("📋 Copy Proxy Command", p.AccentSoft, p.Accent, p.Border, () => onCopyText(proxyCmd, "Proxy CLI command"));
        DockPanel.SetDock(copyProxyBtn, Dock.Right);
        proxyCmdRow.Children.Add(copyProxyBtn);
        proxyCmdRow.Children.Add(new WpfTextBox
        {
            Text = proxyCmd,
            IsReadOnly = true,
            FontFamily = monoFont,
            FontSize = 11,
            Background = BrushOf(p.SecretRowBackground),
            Foreground = BrushOf(p.PrimaryInk),
            BorderBrush = BrushOf(p.Border, 0.75),
            Padding = new Thickness(8, 5, 8, 5),
            Margin = new Thickness(0, 0, 6, 0)
        });
        body.Children.Add(proxyCmdRow);
    }

    private static void BuildInjectAndLeakGuardTab(
        StackPanel body,
        IntegrationsOverlayState state,
        IReadOnlyList<NoteItem> activeNotes,
        bool isReadOnly,
        string cliBinaryName,
        PastelPalette p,
        WpfFontFamily uiFont,
        WpfFontFamily monoFont,
        Action<string, string> onCopyText,
        Action onBrowseGuardRepo,
        Action onScanGuardRepo,
        Action onInstallGuardHook)
    {
        if (string.IsNullOrEmpty(state.TemplateText))
        {
            var firstNote = activeNotes.FirstOrDefault(n => n.Secrets.Any(s => !string.IsNullOrWhiteSpace(s.Value)));
            var firstSecret = firstNote?.Secrets.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.Value));
            if (firstNote is not null && firstSecret is not null)
            {
                var refPath = firstNote.NormalizedFolder is not null
                    ? $"{firstNote.NormalizedFolder}/{firstNote.Title.Trim()}/{firstSecret.Label.Trim()}"
                    : $"{firstNote.Title.Trim()}/{firstSecret.Label.Trim()}";
                state.TemplateText = $"# Zero-disk template preview (secret values stay masked)\nSECRET_VALUE={{{{ nook://{refPath} }}}}\nMISSING_KEY={{{{ nook://example/MISSING_KEY }}}}";
            }
            else
            {
                state.TemplateText = "# Paste any config template with {{ nook://folder/note/FIELD }}\nAPI_KEY={{ nook://work/Stripe/API_KEY }}";
            }
        }

        var tplHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
        var copyInjectCmd = MakeStyledButton("📋 Copy CLI", p.IdleCard, p.PrimaryInk, p.Border, () =>
            onCopyText($"{cliBinaryName} inject config.tpl --dry-run", "Inject dry-run command"));
        DockPanel.SetDock(copyInjectCmd, Dock.Right);
        tplHeader.Children.Add(copyInjectCmd);
        tplHeader.Children.Add(new TextBlock
        {
            Text = "Zero-Disk Template Injection Preview ({{ nook://... }} · Values Masked)",
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            Foreground = BrushOf(p.PrimaryInk),
            VerticalAlignment = VerticalAlignment.Center
        });
        body.Children.Add(tplHeader);

        var templateBox = new WpfTextBox
        {
            Text = state.TemplateText,
            AcceptsReturn = true,
            Height = 96,
            FontFamily = monoFont,
            FontSize = 11.2,
            Background = BrushOf(p.SecretRowBackground),
            Foreground = BrushOf(p.PrimaryInk),
            BorderBrush = BrushOf(p.Border),
            Padding = new Thickness(8, 6, 8, 6),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 0, 0, 6)
        };

        var previewHost = new Border
        {
            Background = BrushOf(p.SecretRowBackground),
            BorderBrush = BrushOf(p.Border, 0.75),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 6, 9, 6),
            Margin = new Thickness(0, 0, 0, 14)
        };

        void UpdateTemplatePreview(string text)
        {
            // DryRun ALWAYS masks values with •••••••• — zero plaintext secrets displayed!
            var dry = TemplateInjectionEngine.DryRun(text, activeNotes);
            var sp = new StackPanel();
            var badges = new WrapPanel { Margin = new Thickness(0, 0, 0, 5) };
            badges.Children.Add(MakePill($"Resolved: {dry.Resolved.Count}", PastelColor.FromHex(0xDCF5E6), PastelColor.FromHex(0x165E37), uiFont, monoFont, mono: true));
            badges.Children.Add(MakePill($"Missing: {dry.Missing.Count}", dry.Missing.Count > 0 ? PastelColor.FromHex(0xFCE0E4) : p.IdleCard, dry.Missing.Count > 0 ? PastelColor.FromHex(0x9E1E2E) : p.SecondaryInk, uiFont, monoFont, mono: true));
            badges.Children.Add(MakePill("Values Masked", p.AccentSoft, p.Accent, uiFont, monoFont, mono: true));
            sp.Children.Add(badges);

            foreach (var r in dry.Resolved.Take(8))
            {
                sp.Children.Add(new TextBlock
                {
                    Text = $"  ✓ line {r.Reference.LineNumber}: nook://{r.Reference.ReferencePath} → {r.ResolvedSource}{(r.IsTotp ? " (live TOTP)" : "")} = {TemplateInjectionEngine.MaskedPlaceholder}",
                    FontFamily = monoFont,
                    FontSize = 10.5,
                    Foreground = BrushOf(PastelColor.FromHex(0x165E37)),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            foreach (var m in dry.Missing.Take(8))
            {
                sp.Children.Add(new TextBlock
                {
                    Text = $"  ✗ line {m.LineNumber}: nook://{m.ReferencePath} (missing — fail-closed unless --allow-missing)",
                    FontFamily = monoFont,
                    FontSize = 10.5,
                    Foreground = BrushOf(PastelColor.FromHex(0x9E1E2E)),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            previewHost.Child = sp;
        }

        UpdateTemplatePreview(state.TemplateText);
        templateBox.TextChanged += (_, _) =>
        {
            state.TemplateText = templateBox.Text;
            UpdateTemplatePreview(templateBox.Text);
        };
        body.Children.Add(templateBox);
        body.Children.Add(previewHost);

        // Pre-commit Repo Leak Guard
        body.Children.Add(new TextBlock
        {
            Text = "Pre-Commit Repo Secret Leak Guard (Redacted Previews Only)",
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            Foreground = BrushOf(p.PrimaryInk),
            Margin = new Thickness(0, 0, 0, 5)
        });

        var repoRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        var repoBox = new WpfTextBox
        {
            Text = state.GuardRepoPath,
            Width = 260,
            FontFamily = monoFont,
            FontSize = 11.2,
            Padding = new Thickness(7, 4, 7, 4),
            Margin = new Thickness(0, 0, 6, 4),
            ToolTip = "Repository or directory path to scan for leaked secrets"
        };
        repoBox.TextChanged += (_, _) => state.GuardRepoPath = repoBox.Text;
        repoRow.Children.Add(repoBox);

        repoRow.Children.Add(MakeStyledButton("📁 Browse Repo…", p.IdleCard, p.PrimaryInk, p.Border, onBrowseGuardRepo));
        repoRow.Children.Add(MakeStyledButton(state.IsScanningGuard ? "Scanning…" : "🔍 Scan for Leaks", p.AccentSoft, p.Accent, p.Border, onScanGuardRepo, !state.IsScanningGuard));
        repoRow.Children.Add(MakeStyledButton(
            "🪝 Install Git Pre-Commit Hook",
            p.IdleCard,
            p.PrimaryInk,
            p.Border,
            onInstallGuardHook,
            !isReadOnly && !string.IsNullOrWhiteSpace(state.GuardRepoPath),
            isReadOnly ? "Installing git hooks is blocked in read-only mode" : "Safely install .git/hooks/pre-commit (refuses to overwrite non-Nook hooks)"));
        body.Children.Add(repoRow);

        if (!string.IsNullOrWhiteSpace(state.GuardStatus))
        {
            body.Children.Add(new TextBlock
            {
                Text = state.GuardStatus,
                FontSize = 11.2,
                Foreground = BrushOf(p.Accent),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            });
        }

        if (state.LastGuardReport is { } rep)
        {
            var findingsStack = new StackPanel();
            if (!rep.HasLeaks)
            {
                findingsStack.Children.Add(new TextBlock
                {
                    Text = $"✓ Clean: 0 secret leaks across {rep.ScannedFileCount} scanned file(s).",
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = BrushOf(PastelColor.FromHex(0x165E37))
                });
            }
            else
            {
                findingsStack.Children.Add(new TextBlock
                {
                    Text = $"⚠ Found {rep.Findings.Count} potential leak(s) across {rep.ScannedFileCount} file(s):",
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = BrushOf(PastelColor.FromHex(0x9E1E2E)),
                    Margin = new Thickness(0, 0, 0, 4)
                });
                foreach (var f in rep.Findings.Take(20))
                {
                    findingsStack.Children.Add(new TextBlock
                    {
                        Text = $"  • {f.FilePath}:{f.LineNumber} [{f.RuleId}] {f.RedactedPreview}  →  nook://{f.SuggestedFolder}/{f.SuggestedKey}",
                        FontFamily = monoFont,
                        FontSize = 10.6,
                        Foreground = BrushOf(p.PrimaryInk),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 1, 0, 2)
                    });
                }
            }
            body.Children.Add(new Border
            {
                Background = BrushOf(p.SecretRowBackground),
                BorderBrush = BrushOf(p.Border, 0.75),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9, 6, 9, 6),
                Child = findingsStack
            });
        }
    }

    private static void BuildCloudBridgesTab(
        StackPanel body,
        IntegrationsOverlayState state,
        IntegrationSettings integ,
        IReadOnlyList<string> allFolders,
        bool isReadOnly,
        PastelTheme theme,
        PastelPalette p,
        WpfFontFamily uiFont,
        WpfFontFamily monoFont,
        Action onRefresh,
        Action onSaveSettings,
        Action<CloudBridgeTarget> onRunCloudDiff,
        Action<CloudBridgeTarget> onRunCloudPush)
    {
        if (!integ.AllowCloudBridges)
        {
            body.Children.Add(new Border
            {
                Background = BrushOf(PastelColor.FromHex(0xFDEFD4)),
                BorderBrush = BrushOf(PastelColor.FromHex(0xD9A25F)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 10),
                Child = new TextBlock
                {
                    Text = "Cloud & CI Bridges are currently OFF (opt-in). Enable them on the '🤖 AI Agents & MCP' tab to allow pushing secrets. Dry-run diffs can still be configured below.",
                    FontSize = 11.2,
                    Foreground = BrushOf(PastelColor.FromHex(0x7A3208)),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        // Add New Bridge Target form
        body.Children.Add(new TextBlock
        {
            Text = "Configure Cloud / CI Bridge Target (Stores SHA-256 Fingerprints Only)",
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            Foreground = BrushOf(p.PrimaryInk),
            Margin = new Thickness(0, 0, 0, 5)
        });

        if (string.IsNullOrEmpty(state.NewTargetFolder) && allFolders.Count > 0)
        {
            state.NewTargetFolder = allFolders[0];
        }

        var row1 = new WrapPanel { Margin = new Thickness(0, 0, 0, 5) };
        var nameBox = new WpfTextBox
        {
            Text = state.NewTargetName,
            Width = 140,
            IsEnabled = !isReadOnly,
            Padding = new Thickness(6, 4, 6, 4),
            Margin = new Thickness(0, 0, 6, 4),
            ToolTip = "Target name (e.g. api-prod)"
        };
        nameBox.TextChanged += (_, _) => state.NewTargetName = nameBox.Text;
        row1.Children.Add(nameBox);

        var providerCombo = new WpfComboBox { Width = 155, IsEnabled = !isReadOnly, Margin = new Thickness(0, 0, 6, 4) };
        foreach (var kind in Enum.GetValues<CloudProviderKind>())
        {
            providerCombo.Items.Add(new ComboBoxItem { Content = kind.DisplayName(), Tag = kind });
        }
        providerCombo.SelectedIndex = (int)state.NewTargetProvider;
        providerCombo.SelectionChanged += (_, _) =>
        {
            if (providerCombo.SelectedItem is ComboBoxItem { Tag: CloudProviderKind k }) state.NewTargetProvider = k;
        };
        row1.Children.Add(providerCombo);

        var folderCombo = new WpfComboBox { Width = 140, IsEnabled = !isReadOnly, IsEditable = true, Text = state.NewTargetFolder, Margin = new Thickness(0, 0, 6, 4), ToolTip = "Source Nook folder" };
        foreach (var f in allFolders) folderCombo.Items.Add(f);
        folderCombo.SelectionChanged += (_, _) => { if (folderCombo.SelectedItem is string s) state.NewTargetFolder = s; };
        folderCombo.LostFocus += (_, _) => state.NewTargetFolder = folderCombo.Text;
        row1.Children.Add(folderCombo);

        var stageCombo = new WpfComboBox { Width = 95, IsEnabled = !isReadOnly, IsEditable = true, Text = state.NewTargetStage, Margin = new Thickness(0, 0, 6, 4), ToolTip = "Stage (dev, staging, prod)" };
        foreach (var st in new[] { "dev", "staging", "prod" }) stageCombo.Items.Add(st);
        stageCombo.SelectionChanged += (_, _) => { if (stageCombo.SelectedItem is string s) state.NewTargetStage = s; };
        stageCombo.LostFocus += (_, _) => state.NewTargetStage = stageCombo.Text;
        row1.Children.Add(stageCombo);
        body.Children.Add(row1);

        var row2 = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        var projBox = new WpfTextBox
        {
            Text = state.NewTargetProjectOrRepo,
            Width = 175,
            IsEnabled = !isReadOnly,
            FontFamily = monoFont,
            FontSize = 11,
            Padding = new Thickness(6, 4, 6, 4),
            Margin = new Thickness(0, 0, 6, 4),
            ToolTip = "GitHub owner/repo or project (optional)"
        };
        projBox.TextChanged += (_, _) => state.NewTargetProjectOrRepo = projBox.Text;
        row2.Children.Add(projBox);

        var svcBox = new WpfTextBox
        {
            Text = state.NewTargetServiceOrWorker,
            Width = 145,
            IsEnabled = !isReadOnly,
            FontFamily = monoFont,
            FontSize = 11,
            Padding = new Thickness(6, 4, 6, 4),
            Margin = new Thickness(0, 0, 6, 4),
            ToolTip = "Cloudflare Worker / Railway Service (optional)"
        };
        svcBox.TextChanged += (_, _) => state.NewTargetServiceOrWorker = svcBox.Text;
        row2.Children.Add(svcBox);

        var envBox = new WpfTextBox
        {
            Text = state.NewTargetProviderEnv,
            Width = 110,
            IsEnabled = !isReadOnly,
            FontFamily = monoFont,
            FontSize = 11,
            Padding = new Thickness(6, 4, 6, 4),
            Margin = new Thickness(0, 0, 6, 4),
            ToolTip = "Provider env (optional)"
        };
        envBox.TextChanged += (_, _) => state.NewTargetProviderEnv = envBox.Text;
        row2.Children.Add(envBox);

        row2.Children.Add(MakeProminentNoteButton("+ Add Target", theme, p, () =>
        {
            if (isReadOnly) return;
            var targetName = state.NewTargetName.Trim();
            var folder = state.NewTargetFolder.Trim();
            if (string.IsNullOrEmpty(targetName) || string.IsNullOrEmpty(folder))
            {
                state.CloudStatus = "Enter both a target name and a vault folder.";
                onRefresh();
                return;
            }
            integ.CloudTargets.RemoveAll(t => string.Equals(t.Name, targetName, StringComparison.OrdinalIgnoreCase));
            integ.CloudTargets.Add(new CloudBridgeTarget
            {
                Name = targetName,
                Provider = state.NewTargetProvider,
                VaultFolder = folder,
                Stage = string.IsNullOrWhiteSpace(state.NewTargetStage) ? "dev" : state.NewTargetStage.Trim(),
                ProjectOrRepo = state.NewTargetProjectOrRepo.Trim(),
                ServiceOrWorker = string.IsNullOrWhiteSpace(state.NewTargetServiceOrWorker) ? null : state.NewTargetServiceOrWorker.Trim(),
                ProviderEnvironment = string.IsNullOrWhiteSpace(state.NewTargetProviderEnv) ? null : state.NewTargetProviderEnv.Trim()
            });
            state.NewTargetName = string.Empty;
            state.CloudStatus = $"Saved cloud bridge target '{targetName}'.";
            onSaveSettings();
            onRefresh();
        }, !isReadOnly, isReadOnly ? "Saving cloud targets is blocked in read-only mode" : "Save Cloud/CI bridge target"));
        body.Children.Add(row2);

        // Configured targets list
        body.Children.Add(new TextBlock
        {
            Text = $"Configured Targets ({integ.CloudTargets.Count})",
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            Foreground = BrushOf(p.PrimaryInk),
            Margin = new Thickness(0, 0, 0, 5)
        });

        if (integ.CloudTargets.Count == 0)
        {
            body.Children.Add(new TextBlock
            {
                Text = "No cloud targets configured yet. Add a Cloudflare Workers, GitHub Actions, or Railway target above to run dry-run SHA-256 fingerprint diffs.",
                FontSize = 11.2,
                Foreground = BrushOf(p.SecondaryInk),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });
        }
        else
        {
            foreach (var target in integ.CloudTargets.ToList())
            {
                var t = target;
                var isProd = CloudSecretBridge.IsProductionStage(t.Stage, t.ProviderEnvironment);
                var dock = new DockPanel();
                var btns = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                btns.Children.Add(MakeStyledButton("⇄ Dry-Run Diff", p.AccentSoft, p.Accent, p.Border, () => onRunCloudDiff(t), !state.IsRunningCloudOp));
                btns.Children.Add(MakeStyledButton(
                    isProd ? "☁ Push (PROD)…" : "☁ Push…",
                    isProd ? PastelColor.FromHex(0xFCE0E4) : p.IdleCard,
                    isProd ? PastelColor.FromHex(0x9E1E2E) : p.PrimaryInk,
                    p.Border,
                    () => onRunCloudPush(t),
                    !isReadOnly && integ.AllowCloudBridges && !state.IsRunningCloudOp,
                    isReadOnly
                        ? "Cloud pushes are blocked in read-only mode"
                        : !integ.AllowCloudBridges
                            ? "Enable Cloud & CI Secret Bridges on the AI Agents & MCP tab first"
                            : isProd
                                ? "Production stage requires typed confirmation of target name before pushing via stdin"
                                : "Push added/changed secrets via stdin (never argv)"));
                btns.Children.Add(MakeStyledButton("✕", p.IdleCard, p.SecondaryInk, p.Border, () =>
                {
                    if (isReadOnly) return;
                    integ.CloudTargets.RemoveAll(x => x.Id == t.Id);
                    onSaveSettings();
                    onRefresh();
                }, !isReadOnly, "Remove cloud bridge target"));
                DockPanel.SetDock(btns, Dock.Right);
                dock.Children.Add(btns);

                var info = new StackPanel();
                var topLine = new WrapPanel();
                topLine.Children.Add(new TextBlock { Text = t.Name, FontWeight = FontWeights.SemiBold, FontSize = 12, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                topLine.Children.Add(MakePill(t.Provider.DisplayName(), p.IdleCard, p.PrimaryInk, uiFont, monoFont));
                topLine.Children.Add(MakePill(
                    isProd ? $"PROD · {t.Stage}" : t.Stage,
                    isProd ? PastelColor.FromHex(0xFCE0E4) : p.AccentSoft,
                    isProd ? PastelColor.FromHex(0x9E1E2E) : p.Accent,
                    uiFont,
                    monoFont,
                    mono: true));
                info.Children.Add(topLine);

                var pushedDesc = t.LastPushedAt.HasValue ? $"Last push: {t.LastPushedAt.Value.LocalDateTime:g}" : "Never pushed";
                info.Children.Add(new TextBlock
                {
                    Text = $"Folder: {t.VaultFolder} · {t.LastPushedFingerprints.Count} SHA-256 fingerprint(s) · {pushedDesc}",
                    FontSize = 10.8,
                    Foreground = BrushOf(p.SecondaryInk),
                    Margin = new Thickness(0, 2, 0, 0)
                });
                dock.Children.Add(info);

                body.Children.Add(new Border
                {
                    Background = BrushOf(p.SecretRowBackground),
                    BorderBrush = BrushOf(isProd ? PastelColor.FromHex(0xE89AA6) : p.Border, 0.8),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 6),
                    Child = dock
                });
            }
        }

        if (!string.IsNullOrWhiteSpace(state.CloudStatus))
        {
            body.Children.Add(new TextBlock
            {
                Text = state.CloudStatus,
                FontSize = 11.3,
                Foreground = BrushOf(p.Accent),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 6)
            });
        }

        if (state.LastCloudDiffPlan is { } plan)
        {
            var planStack = new StackPanel();
            var pills = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            pills.Children.Add(MakePill($"Added: {plan.AddedCount}", PastelColor.FromHex(0xDCF5E6), PastelColor.FromHex(0x165E37), uiFont, monoFont, mono: true));
            pills.Children.Add(MakePill($"Changed: {plan.ChangedCount}", PastelColor.FromHex(0xFDEFD4), PastelColor.FromHex(0x8C4D0B), uiFont, monoFont, mono: true));
            pills.Children.Add(MakePill($"Unchanged: {plan.UnchangedCount}", p.IdleCard, p.SecondaryInk, uiFont, monoFont, mono: true));
            pills.Children.Add(MakePill($"Remote Drift: {plan.RemoteDriftCount}", plan.RemoteDriftCount > 0 ? PastelColor.FromHex(0xFCE0E4) : p.IdleCard, plan.RemoteDriftCount > 0 ? PastelColor.FromHex(0x9E1E2E) : p.SecondaryInk, uiFont, monoFont, mono: true));
            planStack.Children.Add(pills);

            foreach (var item in plan.Items)
            {
                var fp = item.LocalFingerprintPrefix is not null ? $" (sha256:{item.LocalFingerprintPrefix})" : "";
                planStack.Children.Add(new TextBlock
                {
                    Text = $"  [{item.Kind}] {item.Key}{fp} — {item.Message}",
                    FontFamily = monoFont,
                    FontSize = 10.6,
                    Foreground = BrushOf(item.Kind == CloudSecretDiffKind.RemoteDrift ? PastelColor.FromHex(0x9E1E2E) : p.PrimaryInk),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 1, 0, 2)
                });
            }

            body.Children.Add(new Border
            {
                Background = BrushOf(p.SecretRowBackground),
                BorderBrush = BrushOf(p.Border, 0.75),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9, 6, 9, 6),
                Child = planStack
            });
        }
    }
}

internal enum IntegrationsTab
{
    AiAgentsMcp,
    InjectLeakGuard,
    CloudCiBridges
}

internal sealed class IntegrationsOverlayState
{
    public IntegrationsTab ActiveTab { get; set; } = IntegrationsTab.AiAgentsMcp;
    public string NewPinnedHost { get; set; } = string.Empty;
    public int ProxyTtlSeconds { get; set; } = 900;
    public string TemplateText { get; set; } = string.Empty;
    public string GuardRepoPath { get; set; } = string.Empty;
    public SecretGuardReport? LastGuardReport { get; set; }
    public string? GuardStatus { get; set; }
    public bool IsScanningGuard { get; set; }

    public string NewTargetName { get; set; } = string.Empty;
    public CloudProviderKind NewTargetProvider { get; set; } = CloudProviderKind.Cloudflare;
    public string NewTargetFolder { get; set; } = string.Empty;
    public string NewTargetStage { get; set; } = "dev";
    public string NewTargetProjectOrRepo { get; set; } = string.Empty;
    public string NewTargetServiceOrWorker { get; set; } = string.Empty;
    public string NewTargetProviderEnv { get; set; } = string.Empty;

    public CloudDiffPlan? LastCloudDiffPlan { get; set; }
    public string? CloudStatus { get; set; }
    public bool IsRunningCloudOp { get; set; }
}
