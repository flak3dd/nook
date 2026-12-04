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

    // MARK: - UI Rendering Helpers

    private static SolidColorBrush BrushOf(PastelColor c, double opacityMultiplier = 1.0) =>
        SharedVaultUiBuilders.BrushOf(c, opacityMultiplier);

    private void RebuildAll()
    {
        InvalidateVaultCaches();
        var p = Palette;
        _outerFrame.Background = BrushOf(p.WindowBackground);
        _outerFrame.BorderBrush = BrushOf(p.Border);

        RebuildToolbar();
        RebuildRecoveryBanner();
        RebuildMainContent();
        RebuildQuickLaunchBar();
        RebuildFooter();
    }

    private void FocusSearchBox()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _searchBox?.Focus());
    }

    private void RebuildToolbar()
    {
        var p = Palette;
        _toolbarHost.Background = BrushOf(p.HeaderBackground);
        _toolbarHost.BorderBrush = BrushOf(p.Border, 0.6);
        _toolbarHost.BorderThickness = new Thickness(0, 0, 0, 1);
        _toolbarHost.Padding = new Thickness(14, 10, 14, 10);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Left: Logo + clean Vault selector pill
        var brand = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var logo = new NookLogoControl(24)
        {
            ToolTip = $"Nook ({_settings.SummonShortcut.DisplayString})"
        };
        logo.Update(p);
        brand.Children.Add(logo);

        var activeProfile = _settings.EnsureActiveProfile();
        WpfButton? vaultBtn = null;
        vaultBtn = MakeActionButton($"{activeProfile.Icon} {activeProfile.Name} ▾", p.IdleCard, p.PrimaryInk, () =>
        {
            if (vaultBtn is null) return;
            var menu = BuildVaultSwitcherContextMenu();
            menu.PlacementTarget = vaultBtn;
            menu.IsOpen = true;
        }, !MustConcealVault, $"Vault selector — switch isolated encrypted vaults (Summon: {_settings.SummonShortcut.DisplayString})");
        vaultBtn.Margin = new Thickness(8, 0, 0, 0);
        brand.Children.Add(vaultBtn);

        Grid.SetColumn(brand, 0);
        grid.Children.Add(brand);

        // Center: Generous centered Search bar with placeholder
        var searchBorder = new Border
        {
            Background = BrushOf(p.SecretRowBackground),
            BorderBrush = BrushOf(p.Border, 0.72),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(11, 5, 11, 5),
            Margin = new Thickness(16, 0, 16, 0),
            MaxWidth = 440,
            HorizontalAlignment = WpfHorizontalAlignment.Stretch,
            IsEnabled = !_isLocked && !MustConcealVault
        };
        var searchGrid = new Grid();
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        searchGrid.Children.Add(new TextBlock
        {
            Text = "🔍",
            FontSize = 11.5,
            Opacity = 0.75,
            Foreground = BrushOf(p.SecondaryInk),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0)
        });

        var initialSearch = MustConcealVault ? string.Empty : _searchQuery;
        var inputHost = new Grid();
        var placeholder = new TextBlock
        {
            Text = "Search vault…",
            FontSize = 12.5,
            Foreground = BrushOf(p.SecondaryInk, 0.72),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Visibility = string.IsNullOrEmpty(initialSearch) ? Visibility.Visible : Visibility.Collapsed
        };
        var sb = new WpfTextBox
        {
            Text = initialSearch,
            BorderThickness = new Thickness(0),
            Background = WpfBrushes.Transparent,
            Foreground = BrushOf(p.PrimaryInk),
            FontSize = 12.5,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        System.Windows.Automation.AutomationProperties.SetName(sb, "Search vault");
        sb.CaretBrush = BrushOf(p.Accent);
        sb.TextChanged += (_, _) =>
        {
            _searchQuery = sb.Text;
            placeholder.Visibility = string.IsNullOrEmpty(sb.Text) ? Visibility.Visible : Visibility.Collapsed;
            var prevSelected = _selectedNoteId;
            var matches = FilteredNotes;
            if (_selectedNoteId is null || matches.All(n => n.Id != _selectedNoteId))
            {
                _selectedNoteId = matches.FirstOrDefault()?.Id;
            }
            UpdateQuickPasteChip();
            if (_overlay == OverlayMode.None && !_isLocked && !MustConcealVault && _listHost is not null)
            {
                _listHost.Child = BuildItemList(showRailToggle: _currentLayout != WorkspaceColumnLayout.ThreeColumn);
                if (_editorHost is not null && _selectedNoteId != prevSelected)
                {
                    _editorHost.Child = BuildDetailContent(showBackButton: _currentLayout == WorkspaceColumnLayout.SinglePane);
                }
            }
            else
            {
                RebuildMainContent();
            }
        };
        sb.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                PerformQuickPaste(keepOpen: Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                e.Handled = true;
            }
            else if (e.Key == Key.Down) { StepSelection(1); e.Handled = true; }
            else if (e.Key == Key.Up) { StepSelection(-1); e.Handled = true; }
        };
        _searchBox = sb;
        inputHost.Children.Add(placeholder);
        inputHost.Children.Add(sb);
        Grid.SetColumn(inputHost, 1);
        searchGrid.Children.Add(inputHost);

        _quickPasteChipText = new TextBlock { FontFamily = MonoFont, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.Accent) };
        _quickPasteChipBorder = new Border
        {
            Background = BrushOf(p.AccentSoft),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(6, 0, 0, 0),
            Cursor = WpfCursors.Hand,
            Child = _quickPasteChipText
        };
        _quickPasteChipBorder.MouseLeftButtonUp += (_, _) => PerformQuickPaste(keepOpen: false);
        Grid.SetColumn(_quickPasteChipBorder, 2);
        searchGrid.Children.Add(_quickPasteChipBorder);
        UpdateQuickPasteChip();

        searchBorder.Child = searchGrid;
        Grid.SetColumn(searchBorder, 1);
        grid.Children.Add(searchBorder);

        // Right: Calm essential controls (Tools ▾, Lock, Settings, Hide)
        var actions = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var canAccessVault = !_isLocked && !MustConcealVault;

        var toolsActive = _overlay is OverlayMode.SmartImport or OverlayMode.SecurityHealth or OverlayMode.Integrations;
        WpfButton? toolsBtn = null;
        toolsBtn = MakeActionButton("Tools ▾", toolsActive ? p.AccentSoft : p.IdleCard, toolsActive ? p.Accent : p.PrimaryInk, () =>
        {
            if (toolsBtn is null) return;
            var menu = new WpfContextMenu();
            if (canAccessVault)
            {
                AddMenuItem(menu, "✨ Smart Credential Import…  (Ctrl+Shift+N)", () => OpenSmartImportTab(SmartImportTab.Paste));
                AddMenuItem(menu, "📂 Scan Directory for Secrets…  (Ctrl+Shift+D)", () => OpenSmartImportTab(SmartImportTab.DirectoryScan));
                AddMenuItem(menu, "📥 Import Password Manager Vault…", () => OpenSmartImportTab(SmartImportTab.VaultImport));
                AddMenuItem(menu, "⇄ .env Drift Diff & Sync…", () => OpenSmartImportTab(SmartImportTab.EnvDiff));
                menu.Items.Add(new Separator());
                AddMenuItem(menu, "🛡 Security Health Dashboard", () =>
                {
                    _overlay = _overlay == OverlayMode.SecurityHealth ? OverlayMode.None : OverlayMode.SecurityHealth;
                    RebuildAll();
                });
                AddMenuItem(menu, "🔌 Integrations & Bridges…", () => OpenIntegrationsOverlay(IntegrationsTab.AiAgentsMcp));
                menu.Items.Add(new Separator());
            }

            var themeSub = new System.Windows.Controls.MenuItem { Header = $"🎨 Switch Theme ({EffectiveTheme.DisplayName()})" };
            foreach (var t in PastelThemeExtensions.LightThemes)
            {
                var theme = t;
                SharedVaultUiBuilders.AddMenuItem(themeSub, (EffectiveTheme == theme ? "✓ " : "   ") + theme.DisplayName(), () => ApplyThemeSelection(theme));
            }
            themeSub.Items.Add(new Separator());
            foreach (var t in PastelThemeExtensions.DarkThemes)
            {
                var theme = t;
                SharedVaultUiBuilders.AddMenuItem(themeSub, (EffectiveTheme == theme ? "✓ " : "   ") + "🌙 " + theme.DisplayName(), () => ApplyThemeSelection(theme));
            }
            themeSub.Items.Add(new Separator());
            SharedVaultUiBuilders.AddMenuItem(themeSub, EffectiveTheme.IsDark() ? "☀ Switch to Light Pastel" : "🌙 Switch to Dark Pastel", () =>
            {
                _settings.FollowSystemAppearance = false;
                ApplyThemeSelection(EffectiveTheme.IsDark() ? EffectiveTheme.LightCounterpart() : EffectiveTheme.DarkCounterpart());
            });
            SharedVaultUiBuilders.AddMenuItem(themeSub, (_settings.FollowSystemAppearance ? "✓ " : "   ") + "Follow Windows Light / Dark", () =>
            {
                _settings.FollowSystemAppearance = !_settings.FollowSystemAppearance;
                _settingsStore.Save(_settings);
                RebuildAll();
            });
            menu.Items.Add(themeSub);

            AddMenuItem(menu, (_isPinned ? "✓ " : "   ") + "📌 Pin Window Above Apps", () =>
            {
                _isPinned = !_isPinned;
                RebuildToolbar();
            });

            if (canAccessVault)
            {
                menu.Items.Add(new Separator());
                if (_quickLaunchItems.Count > 0)
                {
                    var qlVisible = !_settings.IsQuickLaunchCollapsed;
                    AddMenuItem(menu, (qlVisible ? "✓ " : "   ") + "⚡ Show Quick Launch Bar", () =>
                    {
                        _settings.IsQuickLaunchCollapsed = !_settings.IsQuickLaunchCollapsed;
                        _settingsStore.Save(_settings);
                        RebuildQuickLaunchBar();
                        RebuildFooter();
                    });
                }
                AddMenuItem(menu, "⚡ Quick Launch: Add Endpoint…", () => OpenEndpointEditor(null));
            }

            menu.PlacementTarget = toolsBtn;
            menu.IsOpen = true;
        }, !MustConcealVault, "Vault tools, themes, window pin & Quick Launch");
        actions.Children.Add(toolsBtn);

        if (!_isLocked)
        {
            actions.Children.Add(MakeActionButton(
                "🔒 Lock",
                p.IdleCard,
                p.PrimaryInk,
                LockNow,
                true,
                MustConcealVault ? "Retry Save and Lock" : "Lock Vault (Ctrl+L)"));
        }

        actions.Children.Add(MakeActionButton("⚙", _overlay == OverlayMode.Settings ? p.AccentSoft : p.IdleCard, p.PrimaryInk, () =>
        {
            _overlay = _overlay == OverlayMode.Settings ? OverlayMode.None : OverlayMode.Settings;
            RebuildAll();
        }, canAccessVault, "Preferences, Backups & CLI (Ctrl+,)"));

        actions.Children.Add(MakeActionButton("✕", p.IdleCard, p.SecondaryInk, () => HidePanel(restoreFocus: true), true, "Hide Nook (Esc)"));
        Grid.SetColumn(actions, 2);
        grid.Children.Add(actions);

        _toolbarHost.Child = grid;
    }

    private void UpdateQuickPasteChip()
    {
        if (_quickPasteChipBorder is null || _quickPasteChipText is null) return;
        if (_isLocked || MustConcealVault)
        {
            _quickPasteChipBorder.Visibility = Visibility.Collapsed;
            return;
        }
        if (!string.IsNullOrWhiteSpace(_searchQuery) && SelectedNote?.BestMatchingSecret(_searchQuery) is { } target)
        {
            var isTotp = TotpGenerator.ConfigurationFor(target) is not null;
            _quickPasteChipText.Text = isTotp ? "⏎ Copy 2FA" : $"⏎ {target.Label}";
            _quickPasteChipBorder.Visibility = Visibility.Visible;
        }
        else
        {
            _quickPasteChipBorder.Visibility = Visibility.Collapsed;
        }
    }

    private void StepSelection(int delta)
    {
        var list = FilteredNotes;
        if (list.Count == 0) return;
        var curIdx = _selectedNoteId.HasValue ? list.FindIndex(n => n.Id == _selectedNoteId.Value) : -1;
        var nextIdx = Math.Clamp(curIdx + delta, 0, list.Count - 1);
        FlushSave();
        _selectedNoteId = list[nextIdx].Id;
        _revealedSecretIds.Clear();
        CaptureSecretBaselines();
        UpdateQuickPasteChip();
        RebuildMainContent();
    }

    // MARK: - Persistent Recovery Banner & Main Content Switcher

    private void RebuildRecoveryBanner()
    {
        if (_isLocked || MustConcealVault || (string.IsNullOrEmpty(_vaultError) && string.IsNullOrEmpty(_syncWarning)))
        {
            _recoveryBannerHost.Visibility = Visibility.Collapsed;
            _recoveryBannerHost.Child = null;
            return;
        }

        var detail = string.Join(" · ", new[] { _vaultError, _syncWarning }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var phase = CurrentSavePhase();
        _recoveryBannerHost.Visibility = Visibility.Visible;
        _recoveryBannerHost.Child = SharedVaultUiBuilders.BuildPersistentRecoveryBanner(
            phase: phase,
            detailMessage: detail,
            canRetrySave: _hasLoadedVault,
            canExportRecovery: _hasLoadedVault,
            theme: EffectiveTheme,
            p: Palette,
            onRetrySave: () =>
            {
                FlushSave();
                if (_vaultError is null)
                {
                    _syncWarning = InspectSyncWarning(_vaultStore, _syncGuard);
                }
                RebuildAll();
            },
            onExportRecovery: ExportEncryptedRecoveryCopy,
            onReviewConflict: phase.IsConflictPaused || !string.IsNullOrEmpty(_syncWarning)
                ? () =>
                {
                    _overlay = OverlayMode.ConflictRecovery;
                    RebuildAll();
                }
                : null);
    }

    private void RebuildMainContent()
    {
        InvalidateVaultCaches();
        _liveTotpBindings.Clear();
        _railHost = null;
        _listHost = null;
        _editorHost = null;

        if (MustConcealVault)
        {
            _mainContentHost.Child = BuildSaveBlockedPrivacyScreen();
            return;
        }

        if (_isLocked)
        {
            _mainContentHost.Child = BuildLockScreen();
            return;
        }

        _mainContentHost.Child = _overlay switch
        {
            OverlayMode.Settings => BuildSettingsOverlay(),
            OverlayMode.SmartImport => BuildSmartImportOverlay(),
            OverlayMode.EndpointEditor => BuildEndpointEditorOverlay(),
            OverlayMode.SecretLifecycle => BuildSecretLifecycleOverlay(),
            OverlayMode.SecurityHealth => BuildSecurityHealthOverlay(),
            OverlayMode.ConflictRecovery => BuildConflictRecoveryOverlay(),
            OverlayMode.Integrations => BuildIntegrationsOverlay(),
            _ => BuildWorkspaceCanvas()
        };
    }

    private UIElement BuildSaveBlockedPrivacyScreen()
    {
        var p = Palette;
        var stack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            MaxWidth = 500,
            Margin = new Thickness(20)
        };
        stack.Children.Add(new TextBlock
        {
            Text = _lockDeferredByDialog ? "Nook has not locked" : "Nook could not lock",
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfBrushes.Crimson,
            TextAlignment = TextAlignment.Center
        });
        stack.Children.Add(new TextBlock
        {
            Text = _lockDeferredByDialog
                ? "Nook is NOT locked. Close the open dialog so Nook can save and lock. Changes and key material remain in memory."
                : "Saving failed, so Nook is NOT locked. Unsaved changes and key material remain in memory. Restore access to the vault, then retry. Forced exit or system shutdown may lose changes.",
            FontSize = 12,
            Foreground = BrushOf(p.PrimaryInk),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 10, 0, 8)
        });
        stack.Children.Add(new TextBlock
        {
            Text = _lockDeferredByDialog ? "Lock is deferred until the dialog closes." : _lockSaveError ?? "Could not save the vault.",
            FontSize = 11,
            Foreground = WpfBrushes.Crimson,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 10)
        });
        var retry = MakePillButton("Retry Save and Lock", p.AccentSoft, p.Accent, LockNow);
        retry.HorizontalAlignment = WpfHorizontalAlignment.Center;
        stack.Children.Add(retry);
        return new Border { Background = BrushOf(p.WindowBackground), Child = stack };
    }

    // MARK: - Bottom Quick Launch Dock & Footer

    private void RebuildQuickLaunchBar()
    {
        if (_isLocked || MustConcealVault || _overlay != OverlayMode.None || _settings.IsQuickLaunchCollapsed || _quickLaunchItems.Count == 0)
        {
            _quickLaunchHost.Visibility = Visibility.Collapsed;
            _quickLaunchHost.Child = null;
            return;
        }
        _quickLaunchHost.Visibility = Visibility.Visible;

        var p = Palette;
        _quickLaunchHost.Background = BrushOf(p.SidebarBackground, 0.9);
        _quickLaunchHost.BorderBrush = BrushOf(p.Border, 0.55);
        _quickLaunchHost.BorderThickness = new Thickness(0, 1, 0, 0);
        _quickLaunchHost.Padding = new Thickness(14, 6, 14, 6);

        var dock = new DockPanel();
        var addBtn = MakePillButton("+ Endpoint", p.AccentSoft, p.Accent, () => OpenEndpointEditor(null));
        DockPanel.SetDock(addBtn, Dock.Right);
        dock.Children.Add(addBtn);

        var leftControls = new StackPanel { Orientation = WpfOrientation.Horizontal };
        leftControls.Children.Add(MakeActionButton("▾", p.IdleCard, p.SecondaryInk, () =>
        {
            _settings.IsQuickLaunchCollapsed = true;
            _settingsStore.Save(_settings);
            RebuildQuickLaunchBar();
            RebuildFooter();
        }, true, "Hide Quick Launch bar"));
        leftControls.Children.Add(MakeActionButton("⚡ Quick ↻", p.AccentSoft, p.SecondaryInk, () => _ = RefreshEndpointHealthAsync(), true, "Probe endpoint reachability"));
        DockPanel.SetDock(leftControls, Dock.Left);
        dock.Children.Add(leftControls);

        var strip = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(6, 0, 6, 0) };
        for (var i = 0; i < _quickLaunchItems.Count; i++)
        {
            var idx = i;
            var item = _quickLaunchItems[i];
            var st = _endpointStatuses.TryGetValue(item.Id, out var h) ? h : (EndpointHealthStatus?)null;
            var colorStyle = item.Color?.VisualStyle();

            var dot = st?.State switch
            {
                EndpointReachability.Online => "🟢",
                EndpointReachability.Checking => "🟡",
                EndpointReachability.Offline => "🔴",
                _ => "⚪"
            };
            var latency = st is { State: EndpointReachability.Online, LatencyMs: var ms } ? $" {ms}ms" : "";
            var shortcut = idx < 9 ? $" Ctrl+{idx + 1}" : "";

            var pill = MakePillButton(
                $"{dot} {item.Title} ({item.CompactAddressLabel}){latency}{shortcut}",
                colorStyle?.Background ?? p.IdleCard,
                colorStyle?.Ink ?? p.PrimaryInk,
                () =>
                {
                    if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
                        _clipboard.CopySecret(item.Address, item.Title, ClipboardClearDuration.Off);
                    else
                        OpenQuickLaunch(item);
                });
            if (colorStyle is not null)
            {
                pill.BorderBrush = BrushOf(colorStyle.Border);
                pill.BorderThickness = new Thickness(1.2);
            }

            var ctx = new WpfContextMenu();
            AddMenuItem(ctx, "Open Endpoint", () => OpenQuickLaunch(item));
            AddMenuItem(ctx, "Copy Address", () => _clipboard.CopySecret(item.Address, item.Title, ClipboardClearDuration.Off));

            var colorMenu = new System.Windows.Controls.MenuItem { Header = "Color Tag" };
            var defaultColorItem = new System.Windows.Controls.MenuItem { Header = (item.Color is null ? "✓ " : "   ") + "Theme Default" };
            defaultColorItem.Click += (_, _) => { item.Color = null; FlushSave(); RebuildQuickLaunchBar(); };
            colorMenu.Items.Add(defaultColorItem);
            foreach (var c in Enum.GetValues<QuickLaunchColor>())
            {
                var opt = c;
                var sub = new System.Windows.Controls.MenuItem { Header = (item.Color == opt ? "✓ " : "   ") + opt.DisplayName() };
                sub.Click += (_, _) => { item.Color = opt; FlushSave(); RebuildQuickLaunchBar(); };
                colorMenu.Items.Add(sub);
            }
            ctx.Items.Add(colorMenu);

            AddMenuItem(ctx, "Edit…", () => OpenEndpointEditor(item));
            if (idx > 0) AddMenuItem(ctx, "Move Left", () => { (_quickLaunchItems[idx - 1], _quickLaunchItems[idx]) = (_quickLaunchItems[idx], _quickLaunchItems[idx - 1]); FlushSave(); RebuildQuickLaunchBar(); });
            if (idx < _quickLaunchItems.Count - 1) AddMenuItem(ctx, "Move Right", () => { (_quickLaunchItems[idx + 1], _quickLaunchItems[idx]) = (_quickLaunchItems[idx], _quickLaunchItems[idx + 1]); FlushSave(); RebuildQuickLaunchBar(); });
            AddMenuItem(ctx, "Remove", () => { _quickLaunchItems.RemoveAt(idx); FlushSave(); RebuildQuickLaunchBar(); RebuildFooter(); });
            pill.ContextMenu = ctx;
            strip.Children.Add(pill);
        }

        dock.Children.Add(new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = strip
        });
        _quickLaunchHost.Child = dock;
    }

    private void RebuildFooter()
    {
        var p = Palette;
        _footerHost.Background = BrushOf(p.HeaderBackground, 0.9);
        _footerHost.BorderBrush = BrushOf(p.Border, 0.45);
        _footerHost.BorderThickness = new Thickness(0, 1, 0, 0);
        _footerHost.CornerRadius = new CornerRadius(0, 0, 18, 18);
        _footerHost.Padding = new Thickness(14, 7, 14, 7);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Left: Status dot + Vault unlocked · DPAPI/Zero-Key + subtle ⚡ Quick toggle
        var left = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var dotColor = MustConcealVault
            ? WpfBrushes.Crimson
            : _isLocked
                ? BrushOf(p.SecondaryInk, 0.65)
                : BrushOf(PastelColor.FromHex(0x28A75B));
        left.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 7.5,
            Height = 7.5,
            Fill = dotColor,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0)
        });
        var leftLabel = MustConcealVault
            ? "NOT LOCKED"
            : _isLocked
                ? "Vault locked"
                : (_protectionMode == VaultProtectionMode.Passphrase ? "Vault unlocked · Zero-Key" : "Vault unlocked · DPAPI");
        left.Children.Add(new TextBlock
        {
            Text = leftLabel,
            FontSize = 11.2,
            FontWeight = MustConcealVault ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = MustConcealVault ? WpfBrushes.Crimson : BrushOf(p.SecondaryInk)
        });

        if (!MustConcealVault && !_isLocked && _overlay == OverlayMode.None)
        {
            var qlOpen = !_settings.IsQuickLaunchCollapsed && _quickLaunchItems.Count > 0;
            var qlLabel = _quickLaunchItems.Count > 0 ? $"⚡ Quick ({_quickLaunchItems.Count})" : "⚡ Quick";
            var qlBtn = SharedVaultUiBuilders.MakeCalmButton(
                qlLabel,
                PastelColor.FromHex(0x000000, 0.0),
                qlOpen ? p.Accent : p.SecondaryInk,
                p.AccentSoft,
                () =>
                {
                    if (_quickLaunchItems.Count == 0)
                    {
                        OpenEndpointEditor(null);
                    }
                    else
                    {
                        _settings.IsQuickLaunchCollapsed = !_settings.IsQuickLaunchCollapsed;
                        _settingsStore.Save(_settings);
                        RebuildQuickLaunchBar();
                        RebuildFooter();
                    }
                },
                true,
                _quickLaunchItems.Count == 0 ? "Add Quick Launch endpoint" : (qlOpen ? "Hide Quick Launch bar" : "Show Quick Launch bar"),
                new Thickness(6, 2, 6, 2),
                minHeight: 22,
                minWidth: 22,
                fontSize: 10.8);
            qlBtn.Margin = new Thickness(8, 0, 0, 0);
            left.Children.Add(qlBtn);
        }
        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        // Center: Empty when idle; shows only active toast, Smart Sort + Undo, or error
        UIElement? centerContent = null;
        if (MustConcealVault)
        {
            centerContent = new TextBlock
            {
                Text = _lockDeferredByDialog ? "Close the dialog to save and lock; key material remains in memory." : "Save failed; changes and key material remain in memory.",
                FontSize = 11,
                Foreground = WpfBrushes.Crimson,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = WpfHorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
        }
        else if (!string.IsNullOrEmpty(_vaultError) || !string.IsNullOrEmpty(_syncWarning))
        {
            var warning = new StackPanel { Orientation = WpfOrientation.Horizontal, HorizontalAlignment = WpfHorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            warning.Children.Add(new TextBlock
            {
                Text = !string.IsNullOrEmpty(_vaultError) ? "⚠ Vault operation failed" : "⚠ Vault sync needs attention",
                FontSize = 11,
                Foreground = WpfBrushes.Crimson,
                VerticalAlignment = VerticalAlignment.Center
            });
            warning.Children.Add(MakePillButton("Details…", p.IdleCard, p.PrimaryInk, () =>
            {
                var details = string.Join("\n\n", new[] { _vaultError, _syncWarning }.Where(s => !string.IsNullOrEmpty(s)));
                if (!string.IsNullOrEmpty(_vaultError))
                    details += "\n\nIf saving failed, keep Nook open: unsaved changes and key material remain in memory. Preserve all vault files and resolve any conflict manually before retrying.";
                var wasPresentingDialog = _isPresentingDialog;
                _isPresentingDialog = true;
                try { System.Windows.MessageBox.Show(details, "Vault warning", MessageBoxButton.OK, MessageBoxImage.Warning); }
                finally { _isPresentingDialog = wasPresentingDialog; }
            }));
            centerContent = warning;
        }
        else if (!string.IsNullOrEmpty(_clipboard.StatusBanner))
        {
            centerContent = new TextBlock
            {
                Text = $"✓ {_clipboard.StatusBanner}",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushOf(p.Accent),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = WpfHorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
        }
        else if (!string.IsNullOrEmpty(_smartBanner))
        {
            var sp = new StackPanel { Orientation = WpfOrientation.Horizontal, HorizontalAlignment = WpfHorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock
            {
                Text = $"✨ {_smartBanner}",
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = BrushOf(p.Accent),
                VerticalAlignment = VerticalAlignment.Center
            });
            if (!_isLocked && _hasLoadedVault && _undoCreatedIds is not null)
            {
                var undoBtn = MakePillButton("Undo", p.AccentSoft, p.PrimaryInk, UndoSmartSort);
                undoBtn.Margin = new Thickness(6, 0, 0, 0);
                sp.Children.Add(undoBtn);
            }
            centerContent = sp;
        }
        if (centerContent is not null)
        {
            var centerWrap = new Border { Margin = new Thickness(12, 0, 12, 0), Child = centerContent };
            Grid.SetColumn(centerWrap, 1);
            grid.Children.Add(centerWrap);
        }

        // Right: Clean save status
        if (!MustConcealVault && !_isLocked && _hasLoadedVault)
        {
            var phaseBadge = SharedVaultUiBuilders.BuildSavePhaseBadge(CurrentSavePhase(), isReadOnly: false, p, UiFont, MonoFont);
            Grid.SetColumn(phaseBadge, 2);
            grid.Children.Add(phaseBadge);
        }

        _footerHost.Child = grid;
    }

    // MARK: - Micro Control Builders

    private Border MakePill(string text, PastelColor bg, PastelColor fg, bool mono = false) =>
        SharedVaultUiBuilders.MakePill(text, bg, fg, UiFont, MonoFont, mono);

    private WpfButton MakePillButton(string label, PastelColor bg, PastelColor fg, Action onClick)
    {
        var btn = new WpfButton
        {
            Content = label,
            Background = BrushOf(bg),
            Foreground = BrushOf(fg),
            BorderBrush = BrushOf(Palette.Border, 0.7),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 3.5, 9, 3.5),
            Margin = new Thickness(2, 0, 3, 0),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Cursor = WpfCursors.Hand
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private WpfButton MakeActionButton(string label, PastelColor bg, PastelColor fg, Action onClick, bool enabled = true, string? tooltip = null) =>
        SharedVaultUiBuilders.MakeStyledButton(label, bg, fg, Palette.Border, onClick, enabled, tooltip);

    private void AddToggle(WpfPanel parent, string label, bool isChecked, Action<bool> onChanged)
    {
        var cb = new WpfCheckBox
        {
            Content = label,
            IsChecked = isChecked,
            Foreground = BrushOf(Palette.PrimaryInk),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 6)
        };
        cb.Checked += (_, _) => onChanged(true);
        cb.Unchecked += (_, _) => onChanged(false);
        parent.Children.Add(cb);
    }

    // MARK: - Nook Pallets, Dark Themes, Trash, Markdown Preview, Attachments, Vault Importer, .env Diff & Dev Toolkit

    private void ApplyThemeSelection(PastelTheme theme)
    {
        _settings.Theme = theme;
        var active = _settings.EnsureActiveProfile();
        if (active.Theme.HasValue) active.Theme = theme;
        _settingsStore.Save(_settings);
        RebuildAll();
    }

    private WpfContextMenu BuildVaultSwitcherContextMenu()
    {
        var menu = new WpfContextMenu();
        var active = _settings.EnsureActiveProfile();
        foreach (var prof in _settings.VaultProfiles)
        {
            var target = prof;
            var themeHint = target.Theme.HasValue ? $" · {target.Theme.Value.DisplayName()}" : "";
            AddMenuItem(menu, $"{(target.Id == active.Id ? "✓ " : "   ")}{target.Icon} {target.Name}{themeHint}", () => SwitchVaultProfile(target));
        }

        menu.Items.Add(new Separator());
        AddMenuItem(menu, "+ New Vault (Isolated)…", () =>
        {
            _isPresentingDialog = true;
            var name = WindowsPromptHelper.PromptText(this, "New Vault", "Enter a name for this isolated vault (e.g. Work, Client A, Travel):", "Work");
            _isPresentingDialog = false;
            if (string.IsNullOrWhiteSpace(name)) return;
            var id = Guid.NewGuid();
            var baseDir = Path.GetDirectoryName(VaultStore.DefaultVaultPath()) ?? Environment.CurrentDirectory;
            var palletsDir = Path.Combine(baseDir, "pallets");
            Directory.CreateDirectory(palletsDir);
            var profile = new VaultProfile
            {
                Id = id,
                Name = name.Trim(),
                VaultPath = Path.Combine(palletsDir, $"{id:N}.nook"),
                Icon = "💼"
            };
            _settings.VaultProfiles.Add(profile);
            _settingsStore.Save(_settings);
            SwitchVaultProfile(profile);
        });
        AddMenuItem(menu, "📂 Open Existing .nook Vault…", () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Open Existing .nook Vault", Filter = "Nook Vault (*.nook;*.nookbackup)|*.nook;*.nookbackup|All Files (*.*)|*.*" };
            _isPresentingDialog = true;
            var ok = dlg.ShowDialog(this) == true;
            _isPresentingDialog = false;
            if (!ok) return;
            var existing = _settings.VaultProfiles.FirstOrDefault(x => string.Equals(x.VaultPath, dlg.FileName, StringComparison.OrdinalIgnoreCase));
            if (existing is not null) { SwitchVaultProfile(existing); return; }
            var prof = new VaultProfile
            {
                Name = Path.GetFileNameWithoutExtension(dlg.FileName),
                VaultPath = dlg.FileName,
                Icon = "🔐"
            };
            _settings.VaultProfiles.Add(prof);
            _settingsStore.Save(_settings);
            SwitchVaultProfile(prof);
        });
        AddMenuItem(menu, $"✎ Rename '{active.Name}'…", () =>
        {
            _isPresentingDialog = true;
            var renamed = WindowsPromptHelper.PromptText(this, "Rename Vault", "New name for this Vault:", active.Name);
            _isPresentingDialog = false;
            if (string.IsNullOrWhiteSpace(renamed)) return;
            active.Name = renamed.Trim();
            _settingsStore.Save(_settings);
            RebuildToolbar();
        });
        AddMenuItem(menu, "🎨 Pin Current Theme to This Vault", () =>
        {
            active.Theme = _settings.Theme;
            _settingsStore.Save(_settings);
            _smartBanner = $"Pinned {_settings.Theme.DisplayName()} theme to '{active.Name}' vault";
            RebuildAll();
        });
        if (active.Id != VaultProfile.DefaultPrimaryId && _settings.VaultProfiles.Count > 1)
        {
            menu.Items.Add(new Separator());
            AddMenuItem(menu, $"Remove '{active.Name}' from List", () =>
            {
                var fallback = _settings.VaultProfiles.First(x => x.Id != active.Id);
                if (!SwitchVaultProfile(fallback)) return;
                _settings.VaultProfiles.RemoveAll(x => x.Id == active.Id);
                _settingsStore.Save(_settings);
                RebuildToolbar();
            });
        }
        return menu;
    }

    private bool SwitchVaultProfile(VaultProfile profile)
    {
        if (MustConcealVault) return false;
        if (profile.Id == _settings.ActiveProfileId && _hasLoadedVault) return true;
        if (!FlushSave())
        {
            ShowSaveFailure("Vault switch cancelled", "Nook is still using the current vault and your changes remain in memory. Fix the save error and try again.");
            return false;
        }
        _probeCts?.Cancel();

        _settings.ActiveProfileId = profile.Id;
        _settingsStore.Save(_settings);

        _sessionKey?.Dispose();
        _sessionKey = null;
        if (_selectedKeyfileBytes is not null) CryptographicOperations.ZeroMemory(_selectedKeyfileBytes);
        _selectedKeyfileBytes = null;
        _selectedKeyfilePath = null;
        _notes = [];
        _quickLaunchItems = [];
        _endpointStatuses.Clear();
        _baselineSecretValues.Clear();
        _baselineNoteSnapshots.Clear();
        _revealedSecretIds.Clear();
        _undoPreviousNote = null;
        _undoCreatedIds = null;
        _cachedActiveNotes.Clear();
        _cachedTrashedNotes.Clear();
        InvalidateVaultCaches();
        _breachFindings = [];
        _breachError = null;
        _selectedNoteId = null;
        _searchQuery = string.Empty;
        _navigation = VaultNavigation.All;
        _listFilter = NoteListFilter.All;
        _narrowShowsDetail = false;
        _isPreviewMode = false;
        _overlay = OverlayMode.None;
        _hasLoadedVault = false;
        _hasUnsavedEdits = false;
        _isSaving = false;
        _unlockError = null;
        _vaultError = null;
        _syncWarning = null;
        _lastBackupVerification = null;
        _lastBackupVerificationError = null;

        _vaultStore = CreateVaultStoreForProfile(profile);
        _syncGuard = new VaultSyncGuard();
        _protectionMode = SafeDetectProtectionMode();
        _isLocked = _protectionMode == VaultProtectionMode.Passphrase ||
            (_protectionMode == VaultProtectionMode.Keychain && _settings.RequireBiometricUnlock && WindowsHelloService.CheckAvailability().IsAvailable);

        if (!_isLocked) LoadVaultIfNeeded();
        _smartBanner = $"Switched to {profile.Icon} {profile.Name} vault";
        RebuildAll();
        return true;
    }

    private static void AddMenuItem(WpfContextMenu menu, string header, Action onClick) =>
        SharedVaultUiBuilders.AddMenuItem(menu, header, onClick);
}
