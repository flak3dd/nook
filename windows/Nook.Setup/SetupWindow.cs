using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Nook.Setup;

internal sealed class SetupWindow : Window
{
    private readonly bool _uninstallMode;
    private readonly InstallOptions _options = new();
    private readonly Border _cardHost = new();
    private ProgressBar? _progressBar;
    private TextBlock? _statusLabel;

    private static readonly SolidColorBrush BgBrush = new(Color.FromRgb(0xFF, 0xF6, 0xF9));
    private static readonly SolidColorBrush HeaderBrush = new(Color.FromRgb(0xFF, 0xEC, 0xF2));
    private static readonly SolidColorBrush CardBrush = new(Color.FromRgb(0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush BorderPink = new(Color.FromRgb(0xF3, 0xC5, 0xD5));
    private static readonly SolidColorBrush PrimaryInk = new(Color.FromRgb(0x24, 0x20, 0x2E));
    private static readonly SolidColorBrush SecondaryInk = new(Color.FromRgb(0x61, 0x5A, 0x70));
    private static readonly SolidColorBrush AccentBrush = new(Color.FromRgb(0xC2, 0x3B, 0x72));
    private static readonly SolidColorBrush AccentSoftBrush = new(Color.FromRgb(0xFC, 0xE0, 0xEB));

    public SetupWindow(bool uninstallMode)
    {
        _uninstallMode = uninstallMode;
        Title = uninstallMode ? "Uninstall Nook" : $"Nook Setup v{InstallerEngine.AppVersion}";
        Width = 540;
        Height = uninstallMode ? 330 : 475;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");

        var outer = new Border
        {
            Margin = new Thickness(12),
            CornerRadius = new CornerRadius(18),
            Background = BgBrush,
            BorderBrush = BorderPink,
            BorderThickness = new Thickness(1.2),
            Effect = new DropShadowEffect
            {
                BlurRadius = 22,
                ShadowDepth = 5,
                Opacity = 0.18,
                Color = Color.FromRgb(42, 24, 52)
            }
        };

        var root = new DockPanel();
        var header = BuildHeaderBar();
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(_cardHost);

        outer.Child = root;
        Content = outer;

        _cardHost.Child = uninstallMode ? BuildUninstallPage() : BuildWelcomeInstallPage();
    }

    private UIElement BuildHeaderBar()
    {
        var bar = new Border
        {
            Background = HeaderBrush,
            CornerRadius = new CornerRadius(18, 18, 0, 0),
            BorderBrush = BorderPink,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 13, 18, 13)
        };
        bar.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 1) { try { DragMove(); } catch { } } };

        var dock = new DockPanel();
        var closeBtn = MakePillButton("✕", Brushes.White, SecondaryInk, () => Close());
        DockPanel.SetDock(closeBtn, Dock.Right);
        dock.Children.Add(closeBtn);

        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(new SetupBrandMark(36));
        var titles = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock
        {
            Text = _uninstallMode ? "Uninstall Nook" : $"Install Nook v{InstallerEngine.AppVersion}",
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Foreground = PrimaryInk
        });
        titles.Children.Add(new TextBlock
        {
            Text = "Pastel notes & AES-256-GCM encrypted secrets vault for Windows",
            FontSize = 11.5,
            Foreground = SecondaryInk
        });
        left.Children.Add(titles);
        dock.Children.Add(left);

        bar.Child = dock;
        return bar;
    }

    private UIElement BuildWelcomeInstallPage()
    {
        var stack = new StackPanel { Margin = new Thickness(22, 16, 22, 18) };

        stack.Children.Add(new TextBlock
        {
            Text = "Install Location (no Administrator elevation required)",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = SecondaryInk,
            Margin = new Thickness(0, 0, 0, 5)
        });

        var dirBox = new TextBox
        {
            Text = _options.InstallDir,
            Padding = new Thickness(9, 6, 9, 6),
            FontSize = 12,
            Background = CardBrush,
            BorderBrush = BorderPink,
            Foreground = PrimaryInk,
            Margin = new Thickness(0, 0, 0, 14)
        };
        dirBox.TextChanged += (_, _) => _options.InstallDir = dirBox.Text.Trim();
        stack.Children.Add(dirBox);

        var optsCard = new Border
        {
            Background = CardBrush,
            BorderBrush = BorderPink,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 12, 14, 8),
            Margin = new Thickness(0, 0, 0, 16)
        };
        var optsStack = new StackPanel();
        AddCheck(optsStack, "Create Start Menu shortcut", _options.CreateStartMenuShortcut, v => _options.CreateStartMenuShortcut = v);
        AddCheck(optsStack, "Create Desktop shortcut", _options.CreateDesktopShortcut, v => _options.CreateDesktopShortcut = v);
        AddCheck(optsStack, "Start Nook quietly in the System Tray when Windows starts", _options.LaunchAtStartup, v => _options.LaunchAtStartup = v);
        AddCheck(optsStack, "Add 'nook-cli' zero-disk secret runner to my user PATH", _options.AddCliToUserPath, v => _options.AddCliToUserPath = v);
        AddCheck(optsStack, "Launch Nook immediately when installation finishes", _options.LaunchAfterInstall, v => _options.LaunchAfterInstall = v);
        optsCard.Child = optsStack;
        stack.Children.Add(optsCard);

        var actions = new DockPanel();
        var installBtn = MakePillButton("Install Nook  →", AccentBrush, Brushes.White, () => _ = StartInstallingAsync());
        installBtn.Padding = new Thickness(18, 8, 18, 8);
        DockPanel.SetDock(installBtn, Dock.Right);
        actions.Children.Add(installBtn);

        var cancelBtn = MakePillButton("Cancel", Brushes.White, SecondaryInk, () => Close());
        cancelBtn.Padding = new Thickness(14, 8, 14, 8);
        DockPanel.SetDock(cancelBtn, Dock.Right);
        actions.Children.Add(cancelBtn);

        actions.Children.Add(new TextBlock
        {
            Text = "Includes Nook.exe + nook-cli.exe",
            FontSize = 11.5,
            Foreground = SecondaryInk,
            VerticalAlignment = VerticalAlignment.Center
        });
        stack.Children.Add(actions);

        return stack;
    }

    private async Task StartInstallingAsync()
    {
        var stack = new StackPanel
        {
            Margin = new Thickness(26, 48, 26, 26),
            VerticalAlignment = VerticalAlignment.Center
        };
        _statusLabel = new TextBlock
        {
            Text = "Preparing installation…",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryInk,
            Margin = new Thickness(0, 0, 0, 12)
        };
        _progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 4,
            Height = 12,
            Foreground = AccentBrush,
            Background = AccentSoftBrush
        };
        stack.Children.Add(_statusLabel);
        stack.Children.Add(_progressBar);
        _cardHost.Child = stack;

        var progress = new Progress<(double Percent, string Message)>(report =>
        {
            if (_progressBar is not null) _progressBar.Value = report.Percent;
            if (_statusLabel is not null) _statusLabel.Text = report.Message;
        });

        try
        {
            await InstallerEngine.RunInstallAsync(_options, progress);
            ShowSuccessPage();
        }
        catch (Exception ex)
        {
            _statusLabel.Text = $"Installation failed: {ex.Message}";
            _statusLabel.Foreground = Brushes.Crimson;
            stack.Children.Add(MakePillButton("Close", AccentSoftBrush, AccentBrush, () => Close()));
        }
    }

    private void ShowSuccessPage()
    {
        var stack = new StackPanel
        {
            Margin = new Thickness(26, 38, 26, 26),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        stack.Children.Add(new TextBlock
        {
            Text = "✨ Nook v1.1.0 is Ready!",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = PrimaryInk,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8)
        });
        stack.Children.Add(new TextBlock
        {
            Text = "Press Alt + Space anytime from any Windows app to summon your pastel notes & secrets vault.",
            FontSize = 12.5,
            Foreground = SecondaryInk,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 400,
            Margin = new Thickness(0, 0, 0, 22)
        });

        var doneBtn = MakePillButton("Finish", AccentBrush, Brushes.White, () => Close());
        doneBtn.Padding = new Thickness(24, 8, 24, 8);
        doneBtn.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(doneBtn);

        _cardHost.Child = stack;
    }

    private UIElement BuildUninstallPage()
    {
        var removeVault = false;
        var stack = new StackPanel { Margin = new Thickness(22, 22, 22, 20) };
        stack.Children.Add(new TextBlock
        {
            Text = "Remove Nook from your computer?",
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryInk,
            Margin = new Thickness(0, 0, 0, 8)
        });
        stack.Children.Add(new TextBlock
        {
            Text = "This removes Nook.exe, nook-cli.exe, shortcuts, and startup entries.",
            FontSize = 12,
            Foreground = SecondaryInk,
            Margin = new Thickness(0, 0, 0, 14)
        });

        AddCheck(
            stack,
            "Also permanently delete my encrypted vault (%LOCALAPPDATA%\\Nook\\vault.nook)",
            isChecked: false,
            v => removeVault = v);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        btns.Children.Add(MakePillButton("Cancel", Brushes.White, SecondaryInk, () => Close()));
        var unBtn = MakePillButton("Uninstall Nook", new SolidColorBrush(Color.FromRgb(0xC9, 0x2A, 0x3E)), Brushes.White, () =>
        {
            InstallerEngine.RunUninstall(removeVaultData: removeVault);
            Close();
        });
        unBtn.Padding = new Thickness(16, 7, 16, 7);
        btns.Children.Add(unBtn);
        stack.Children.Add(btns);

        return stack;
    }

    private static void AddCheck(Panel parent, string text, bool isChecked, Action<bool> onChange)
    {
        var cb = new CheckBox
        {
            Content = text,
            IsChecked = isChecked,
            Foreground = PrimaryInk,
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        };
        cb.Checked += (_, _) => onChange(true);
        cb.Unchecked += (_, _) => onChange(false);
        parent.Children.Add(cb);
    }

    private static Button MakePillButton(string text, Brush bg, Brush fg, Action onClick)
    {
        var btn = new Button
        {
            Content = text,
            Background = bg,
            Foreground = fg,
            BorderBrush = BorderPink,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(4, 0, 0, 0),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Cursor = Cursors.Hand
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }
}

internal sealed class SetupBrandMark : FrameworkElement
{
    public SetupBrandMark(double size)
    {
        Width = size;
        Height = size;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var s = Width;
        var bg = new LinearGradientBrush(Color.FromRgb(0xFC, 0xE0, 0xEB), Color.FromRgb(0xE6, 0xDF, 0xFF), new Point(0, 0), new Point(1, 1));
        dc.DrawRoundedRectangle(bg, new Pen(new SolidColorBrush(Color.FromRgb(0xF3, 0xC5, 0xD5)), 1.2), new Rect(0, 0, s, s), s * 0.23, s * 0.23);
        dc.DrawRoundedRectangle(Brushes.White, null, new Rect(s * 0.22, s * 0.16, s * 0.56, s * 0.66), s * 0.08, s * 0.08);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0xC2, 0x3B, 0x72)), null, new Rect(s * 0.18, s * 0.48, s * 0.64, s * 0.37), s * 0.09, s * 0.09);
        dc.DrawEllipse(Brushes.White, null, new Point(s * 0.5, s * 0.67), s * 0.12, s * 0.12);
        dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x24, 0x20, 0x2E)), null, new Point(s * 0.5, s * 0.66), s * 0.045, s * 0.045);
    }
}
