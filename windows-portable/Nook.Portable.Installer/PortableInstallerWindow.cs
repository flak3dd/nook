using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Nook.Core.Security;

using Forms = System.Windows.Forms;
using MediaColor = System.Windows.Media.Color;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfButton = System.Windows.Controls.Button;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfCursors = System.Windows.Input.Cursors;
using WpfFontFamily = System.Windows.Media.FontFamily;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfPanel = System.Windows.Controls.Panel;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace Nook.Portable.Installer;

/// <summary>
/// Matcha-Mist pastel Portable App Extractor Wizard (.paf.exe style) with live USB Refresh,
/// free-space checks, SHA-256 verification, and Desktop Vault -> USB NOOKv3 Argon2id migration.
/// </summary>
internal sealed class PortableInstallerWindow : Window
{
    private readonly Border _cardHost = new();
    private string _destinationDir;
    private bool _launchWhenDone = true;
    private bool _openFolderWhenDone;
    private bool _migrateDesktopVault;
    private string _desktopPassphrase = string.Empty;
    private string _newPortablePassphrase = string.Empty;

    private static readonly SolidColorBrush BgBrush = new(MediaColor.FromRgb(0xF3, 0xFB, 0xF6));
    private static readonly SolidColorBrush HeaderBrush = new(MediaColor.FromRgb(0xE7, 0xF7, 0xED));
    private static readonly SolidColorBrush CardBrush = new(MediaColor.FromRgb(0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush BorderMint = new(MediaColor.FromRgb(0xBB, 0xE3, 0xCA));
    private static readonly SolidColorBrush PrimaryInk = new(MediaColor.FromRgb(0x1E, 0x29, 0x23));
    private static readonly SolidColorBrush SecondaryInk = new(MediaColor.FromRgb(0x55, 0x68, 0x5D));
    private static readonly SolidColorBrush AccentGreen = new(MediaColor.FromRgb(0x2B, 0x82, 0x53));
    private static readonly SolidColorBrush AccentSoft = new(MediaColor.FromRgb(0xD7, 0xF2, 0xE2));

    public PortableInstallerWindow()
    {
        var suggestions = PortableExtractorEngine.DetectSuggestedDestinations();
        _destinationDir = suggestions[0].TargetPath;

        Title = $"Nook Portable Installer v{PortableExtractorEngine.AppVersion}";
        Width = 590;
        Height = 540;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = WpfBrushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new WpfFontFamily("Segoe UI Variable Display, Segoe UI");

        var outer = new Border
        {
            Margin = new Thickness(12),
            CornerRadius = new CornerRadius(18),
            Background = BgBrush,
            BorderBrush = BorderMint,
            BorderThickness = new Thickness(1.2),
            Effect = new DropShadowEffect
            {
                BlurRadius = 22,
                ShadowDepth = 5,
                Opacity = 0.18,
                Color = MediaColor.FromRgb(20, 42, 30)
            }
        };

        var root = new DockPanel();
        var header = BuildHeader();
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(_cardHost);

        outer.Child = root;
        Content = outer;

        _cardHost.Child = BuildDestinationPage(suggestions);
    }

    private UIElement BuildHeader()
    {
        var bar = new Border
        {
            Background = HeaderBrush,
            CornerRadius = new CornerRadius(18, 18, 0, 0),
            BorderBrush = BorderMint,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 13, 18, 13)
        };
        bar.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 1) { try { DragMove(); } catch { } } };

        var dock = new DockPanel();
        var closeBtn = MakeButton("✕", WpfBrushes.White, SecondaryInk, Close);
        DockPanel.SetDock(closeBtn, Dock.Right);
        dock.Children.Add(closeBtn);

        var left = new StackPanel { Orientation = WpfOrientation.Horizontal };
        left.Children.Add(new MatchaPortableMark(38));
        var titles = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock
        {
            Text = $"Nook Portable App Installer  ·  v{PortableExtractorEngine.AppVersion}",
            FontSize = 15.5,
            FontWeight = FontWeights.Bold,
            Foreground = PrimaryInk
        });
        titles.Children.Add(new TextBlock
        {
            Text = "USB / External SSD / Synced Folder Edition · NOOKv3 Argon2id · Host traces may remain",
            FontSize = 11.5,
            Foreground = SecondaryInk
        });
        left.Children.Add(titles);
        dock.Children.Add(left);
        bar.Child = dock;
        return bar;
    }

    private UIElement BuildDestinationPage(List<SuggestedDestination> suggestions)
    {
        var stack = new StackPanel { Margin = new Thickness(22, 14, 22, 16) };

        var labelRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var refreshBtn = MakeButton("🔄 Refresh USB Drives", WpfBrushes.White, AccentGreen, () =>
        {
            var fresh = PortableExtractorEngine.DetectSuggestedDestinations();
            if (fresh.Any(x => x.IsRemovable) && !suggestions.Any(x => x.IsRemovable))
            {
                _destinationDir = fresh[0].TargetPath;
            }
            _cardHost.Child = BuildDestinationPage(fresh);
        });
        DockPanel.SetDock(refreshBtn, Dock.Right);
        labelRow.Children.Add(refreshBtn);
        labelRow.Children.Add(new TextBlock
        {
            Text = "Choose Portable Folder or Removable USB Drive",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryInk,
            VerticalAlignment = VerticalAlignment.Center
        });
        stack.Children.Add(labelRow);

        var destGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        destGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        destGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var pathBox = new WpfTextBox
        {
            Text = _destinationDir,
            Padding = new Thickness(9, 6, 9, 6),
            FontSize = 12,
            Background = CardBrush,
            BorderBrush = BorderMint,
            Foreground = PrimaryInk
        };
        pathBox.TextChanged += (_, _) => _destinationDir = pathBox.Text.Trim();
        Grid.SetColumn(pathBox, 0);
        destGrid.Children.Add(pathBox);

        var browseBtn = MakeButton("Browse…", WpfBrushes.White, PrimaryInk, () =>
        {
            using var dlg = new Forms.FolderBrowserDialog
            {
                Description = "Select a USB drive or folder for NookPortable",
                UseDescriptionForTitle = true
            };
            if (dlg.ShowDialog() == Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
            {
                var chosen = dlg.SelectedPath.EndsWith("NookPortable", StringComparison.OrdinalIgnoreCase)
                    ? dlg.SelectedPath
                    : Path.Combine(dlg.SelectedPath, "NookPortable");
                pathBox.Text = chosen;
            }
        });
        browseBtn.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(browseBtn, 1);
        destGrid.Children.Add(browseBtn);
        stack.Children.Add(destGrid);

        // Quick-select destination chips (USB drives with free space first!)
        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var dest in suggestions)
        {
            var t = dest.TargetPath;
            var chip = MakeButton(dest.Label, dest.IsRemovable ? AccentSoft : WpfBrushes.White, dest.IsRemovable ? AccentGreen : PrimaryInk, () => pathBox.Text = t);
            chip.Margin = new Thickness(0, 0, 6, 4);
            chips.Children.Add(chip);
        }
        stack.Children.Add(chips);

        // Info, Guarantees & Optional Desktop Vault Migration Card
        var card = new Border
        {
            Background = CardBrush,
            BorderBrush = BorderMint,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var cStack = new StackPanel();
        cStack.Children.Add(new TextBlock
        {
            Text = "✓  Vault & settings stay strictly inside <Target>\\NookData\\vault.nook (SHA-256 verified)\n✓  NOOKv3 Argon2id Zero-Key encryption works across Windows x64/ARM64 & macOS\n✓  Generates Portable-Shell.ps1 (PowerShell tab completion) + Launch-Nook-Portable.bat\n✓  Preserves any existing NookData\\vault.nook automatically during upgrades",
            FontSize = 11.2,
            Foreground = SecondaryInk,
            LineHeight = 17.5,
            Margin = new Thickness(0, 0, 0, 8)
        });
        AddCheck(cStack, "Launch NookPortable.exe when extraction finishes", _launchWhenDone, v => _launchWhenDone = v);
        AddCheck(cStack, "Open portable folder in Windows Explorer", _openFolderWhenDone, v => _openFolderWhenDone = v);

        if (PortableExtractorEngine.DesktopVaultExists())
        {
            var mode = PortableExtractorEngine.DesktopVaultProtectionMode();
            var migratePanel = new StackPanel { Margin = new Thickness(18, 2, 0, 4), Visibility = _migrateDesktopVault ? Visibility.Visible : Visibility.Collapsed };

            var migrateCb = new WpfCheckBox
            {
                Content = "Migrate my existing Desktop Nook vault onto this USB drive (re-encrypted as NOOKv3 Argon2id)",
                IsChecked = _migrateDesktopVault,
                Foreground = AccentGreen,
                FontWeight = FontWeights.SemiBold,
                FontSize = 11.5,
                Margin = new Thickness(0, 2, 0, 4)
            };
            migrateCb.Checked += (_, _) => { _migrateDesktopVault = true; migratePanel.Visibility = Visibility.Visible; };
            migrateCb.Unchecked += (_, _) => { _migrateDesktopVault = false; migratePanel.Visibility = Visibility.Collapsed; };
            cStack.Children.Add(migrateCb);

            if (mode == VaultProtectionMode.Passphrase)
            {
                migratePanel.Children.Add(new TextBlock { Text = "Existing Desktop Master Password:", FontSize = 10.5, Foreground = SecondaryInk });
                var oldPw = new PasswordBox { Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 2, 0, 4), MaxWidth = 280, HorizontalAlignment = WpfHorizontalAlignment.Left };
                oldPw.PasswordChanged += (_, _) => _desktopPassphrase = oldPw.Password;
                migratePanel.Children.Add(oldPw);
            }
            migratePanel.Children.Add(new TextBlock { Text = "New Portable Master Password (min 6 chars):", FontSize = 10.5, Foreground = SecondaryInk });
            var newPw = new PasswordBox { Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 2, 0, 2), MaxWidth = 280, HorizontalAlignment = WpfHorizontalAlignment.Left };
            newPw.PasswordChanged += (_, _) => _newPortablePassphrase = newPw.Password;
            migratePanel.Children.Add(newPw);
            cStack.Children.Add(migratePanel);
        }

        card.Child = cStack;
        stack.Children.Add(card);

        var footer = new DockPanel();
        var extractBtn = MakeButton("Install Portable App  →", AccentGreen, WpfBrushes.White, () => _ = RunExtractAsync());
        extractBtn.Padding = new Thickness(18, 8, 18, 8);
        DockPanel.SetDock(extractBtn, Dock.Right);
        footer.Children.Add(extractBtn);

        var cancelBtn = MakeButton("Cancel", WpfBrushes.White, SecondaryInk, Close);
        cancelBtn.Padding = new Thickness(14, 8, 14, 8);
        DockPanel.SetDock(cancelBtn, Dock.Right);
        footer.Children.Add(cancelBtn);

        footer.Children.Add(new TextBlock
        {
            Text = "Includes NookPortable.exe + nook-portable-cli.exe + PowerShell shell",
            FontSize = 11,
            Foreground = SecondaryInk,
            VerticalAlignment = VerticalAlignment.Center
        });
        stack.Children.Add(footer);

        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = stack };
    }

    private async Task RunExtractAsync()
    {
        var stack = new StackPanel { Margin = new Thickness(26, 56, 26, 26), VerticalAlignment = VerticalAlignment.Center };
        var status = new TextBlock { Text = "Checking drive space & preparing portable folder…", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = PrimaryInk, Margin = new Thickness(0, 0, 0, 12) };
        var bar = new System.Windows.Controls.ProgressBar { Minimum = 0, Maximum = 100, Value = 5, Height = 12, Foreground = AccentGreen, Background = AccentSoft };
        stack.Children.Add(status);
        stack.Children.Add(bar);
        _cardHost.Child = stack;

        var prog = new Progress<(double Percent, string Message)>(r =>
        {
            bar.Value = r.Percent;
            status.Text = r.Message;
        });

        try
        {
            var summary = await PortableExtractorEngine.ExtractPortableBundleAsync(
                _destinationDir,
                _launchWhenDone,
                _migrateDesktopVault,
                _desktopPassphrase,
                _newPortablePassphrase,
                prog);

            if (_openFolderWhenDone && Directory.Exists(_destinationDir))
            {
                Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{_destinationDir}\"", UseShellExecute = true });
            }
            ShowDone(summary);
        }
        catch (Exception ex)
        {
            status.Text = $"Extraction failed: {ex.Message}";
            status.Foreground = WpfBrushes.Crimson;
            var retryRow = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            retryRow.Children.Add(MakeButton("← Back", AccentSoft, AccentGreen, () => _cardHost.Child = BuildDestinationPage(PortableExtractorEngine.DetectSuggestedDestinations())));
            retryRow.Children.Add(MakeButton("Close", WpfBrushes.White, SecondaryInk, Close));
            stack.Children.Add(retryRow);
        }
    }

    private void ShowDone(PortableExtractSummary summary)
    {
        var stack = new StackPanel { Margin = new Thickness(26, 40, 26, 26), HorizontalAlignment = WpfHorizontalAlignment.Center };
        stack.Children.Add(new TextBlock
        {
            Text = "🎒 Nook Portable is Ready!",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = PrimaryInk,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8)
        });
        var detail = summary.PreservedExistingVault
            ? $"Updated binaries in {_destinationDir} — your existing NookData\\vault.nook was kept untouched."
            : summary.MigratedDesktopVault
                ? $"Extracted to {_destinationDir} and migrated your Desktop vault into NookData\\vault.nook (NOOKv3 Argon2id)."
                : $"Extracted to {_destinationDir}\nUse '⏏ Eject' in the toolbar before unplugging your USB drive.";
        stack.Children.Add(new TextBlock
        {
            Text = $"{detail}\n\n✓ Integrity: {summary.VerificationNote}",
            FontSize = 12,
            Foreground = SecondaryInk,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 450,
            Margin = new Thickness(0, 0, 0, 22)
        });
        var finish = MakeButton("Finish", AccentGreen, WpfBrushes.White, Close);
        finish.Padding = new Thickness(24, 8, 24, 8);
        finish.HorizontalAlignment = WpfHorizontalAlignment.Center;
        stack.Children.Add(finish);
        _cardHost.Child = stack;
    }

    private static void AddCheck(WpfPanel parent, string label, bool initial, Action<bool> onChanged)
    {
        var cb = new WpfCheckBox { Content = label, IsChecked = initial, Foreground = PrimaryInk, FontSize = 11.8, Margin = new Thickness(0, 0, 0, 5) };
        cb.Checked += (_, _) => onChanged(true);
        cb.Unchecked += (_, _) => onChanged(false);
        parent.Children.Add(cb);
    }

    private static WpfButton MakeButton(string text, System.Windows.Media.Brush bg, System.Windows.Media.Brush fg, Action onClick)
    {
        var btn = new WpfButton
        {
            Content = text,
            Background = bg,
            Foreground = fg,
            BorderBrush = BorderMint,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(11, 5, 11, 5),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Cursor = WpfCursors.Hand
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }
}

internal sealed class MatchaPortableMark : FrameworkElement
{
    public MatchaPortableMark(double size) { Width = size; Height = size; }

    protected override void OnRender(DrawingContext dc)
    {
        var s = Width;
        var bg = new LinearGradientBrush(MediaColor.FromRgb(0xDC, 0xF5, 0xE5), MediaColor.FromRgb(0xC8, 0xED, 0xD6), new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));
        dc.DrawRoundedRectangle(bg, new System.Windows.Media.Pen(new SolidColorBrush(MediaColor.FromRgb(0xBB, 0xE3, 0xCA)), 1.2), new Rect(0, 0, s, s), s * 0.23, s * 0.23);
        dc.DrawRoundedRectangle(WpfBrushes.White, null, new Rect(s * 0.22, s * 0.16, s * 0.56, s * 0.66), s * 0.08, s * 0.08);
        dc.DrawRoundedRectangle(new SolidColorBrush(MediaColor.FromRgb(0x2B, 0x82, 0x53)), null, new Rect(s * 0.18, s * 0.48, s * 0.64, s * 0.37), s * 0.09, s * 0.09);
        dc.DrawEllipse(WpfBrushes.White, null, new System.Windows.Point(s * 0.5, s * 0.67), s * 0.12, s * 0.12);
        dc.DrawEllipse(new SolidColorBrush(MediaColor.FromRgb(0x1E, 0x29, 0x23)), null, new System.Windows.Point(s * 0.5, s * 0.66), s * 0.045, s * 0.045);
    }
}
