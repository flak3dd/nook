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

    // MARK: - UI Builders

    private static SolidColorBrush BrushOf(PastelColor c, double alphaScale = 1.0) =>
        SharedVaultUiBuilders.BrushOf(c, alphaScale);

    private void RebuildAll()
    {
        InvalidateVaultCaches();
        var p = Palette;
        _outerFrame.Background = BrushOf(p.WindowBackground);
        _outerFrame.BorderBrush = BrushOf(p.Border);
        RebuildToolbar();
        RebuildStatusBanners();
        RebuildMainContent();
        RebuildQuickLaunchBar();
        RebuildFooter();
    }

    private void RebuildToolbar()
    {
        var p = Palette;
        _toolbarHost.Background = BrushOf(p.HeaderBackground);
        _toolbarHost.BorderBrush = BrushOf(p.Border, 0.7);
        _toolbarHost.BorderThickness = new Thickness(0, 0, 0, 1);
        _toolbarHost.Padding = new Thickness(14, 9, 14, 9);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var brand = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var logo = new NookLogoControl(24);
        logo.Update(p);
        brand.Children.Add(logo);
        var activeProfile = _settings.EnsureActiveProfile();
        WpfButton? vaultBtn = null;
        vaultBtn = MakeBtn($"{activeProfile.Icon} {activeProfile.Name} ▾", p.IdleCard, p.PrimaryInk, () =>
        {
            if (vaultBtn is null) return;
            var menu = BuildPortableVaultSwitcherMenu();
            menu.PlacementTarget = vaultBtn;
            menu.IsOpen = true;
        }, _overlay != OverlayMode.SafeEject, "Vault selector — switch isolated portable vaults inside .\\NookData\\pallets\\");
        vaultBtn.Margin = new Thickness(6, 0, 4, 0);
        brand.Children.Add(vaultBtn);
        brand.Children.Add(MakePill(_isReadOnly ? "👁 READ-ONLY" : "🎒 PORTABLE", _isReadOnly ? PastelColor.FromHex(0xFCE4D6) : p.AccentSoft, _isReadOnly ? PastelColor.FromHex(0x8F3609) : p.Accent, mono: true));
        brand.Children.Add(MakePill(_settings.SummonShortcut.DisplayString, p.IdleCard, p.SecondaryInk, mono: true));
        Grid.SetColumn(brand, 0);
        grid.Children.Add(brand);

        var unlocked = !_isLocked && !_needsFirstRunSetup;
        var searchBorder = new Border
        {
            Background = BrushOf(p.SecretRowBackground),
            BorderBrush = BrushOf(p.Border, 0.85),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(9, 4, 9, 4),
            Margin = new Thickness(10, 0, 10, 0),
            IsEnabled = unlocked
        };
        var sDock = new DockPanel();
        _quickPasteChipText = new TextBlock { FontFamily = MonoFont, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.Accent) };
        _quickPasteChipBorder = new Border { Background = BrushOf(p.AccentSoft), CornerRadius = new CornerRadius(10), Padding = new Thickness(7, 2, 7, 2), Visibility = Visibility.Collapsed, Child = _quickPasteChipText };
        DockPanel.SetDock(_quickPasteChipBorder, Dock.Right);
        sDock.Children.Add(_quickPasteChipBorder);

        var sb = new WpfTextBox
        {
            Text = _searchQuery,
            BorderThickness = new Thickness(0),
            Background = WpfBrushes.Transparent,
            Foreground = BrushOf(p.PrimaryInk),
            FontSize = 12.5,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        sb.TextChanged += (_, _) =>
        {
            _searchQuery = sb.Text;
            var prevSelected = _selectedNoteId;
            var matches = FilteredNotes;
            if (_selectedNoteId is null || matches.All(x => x.Id != _selectedNoteId))
                _selectedNoteId = matches.FirstOrDefault()?.Id;
            if (!string.IsNullOrWhiteSpace(_searchQuery) && SelectedNote?.BestMatchingSecret(_searchQuery) is { } t)
            {
                _quickPasteChipText.Text = $"⏎ {t.Label}";
                _quickPasteChipBorder.Visibility = Visibility.Visible;
            }
            else _quickPasteChipBorder.Visibility = Visibility.Collapsed;

            if (_overlay == OverlayMode.None && !_isLocked && !_needsFirstRunSetup && _listHost is not null)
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
            if (e.Key == Key.Enter && SelectedNote?.BestMatchingSecret(_searchQuery) is { } s)
            {
                CopySecretEntry(s);
                if (_settings.QuickPasteAutoDismiss && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                {
                    _searchQuery = string.Empty;
                    HidePanel(true);
                }
                e.Handled = true;
            }
        };
        _searchBox = sb;
        sDock.Children.Add(sb);
        searchBorder.Child = sDock;
        Grid.SetColumn(searchBorder, 1);
        grid.Children.Add(searchBorder);

        var actions = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(SharedVaultUiBuilders.MakeProminentNoteButton(
            "+ New Note",
            EffectiveTheme,
            p,
            () => CreateNewNote(),
            unlocked && !_isReadOnly,
            "New Note (Ctrl+N)"));
        actions.Children.Add(SharedVaultUiBuilders.MakeProminentFolderButton(
            "+ Folder",
            p,
            PromptCreateFolder,
            unlocked && !_isReadOnly,
            "New Folder (Ctrl+Shift+F)"));
        actions.Children.Add(new Border
        {
            Width = 1,
            Height = 20,
            Background = BrushOf(p.Border, 0.7),
            Margin = new Thickness(5, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        var toolsActive = _overlay is OverlayMode.SmartImport or OverlayMode.SecurityHealth;
        WpfButton? toolsBtn = null;
        toolsBtn = MakeBtn("Tools ▾", toolsActive ? p.AccentSoft : p.IdleCard, toolsActive ? p.Accent : p.PrimaryInk, () =>
        {
            if (toolsBtn is null) return;
            var menu = new WpfContextMenu();
            if (!_isReadOnly)
            {
                AddMenuItem(menu, "✨ Smart Credential Import…  (Ctrl+Shift+N)", () => OpenSmartImportTab(SmartImportTab.Paste));
                AddMenuItem(menu, "📂 Scan Directory for Secrets…  (Ctrl+Shift+D)", () => OpenSmartImportTab(SmartImportTab.DirectoryScan));
                AddMenuItem(menu, "📥 Import Password Manager Vault…", () => OpenSmartImportTab(SmartImportTab.VaultImport));
                AddMenuItem(menu, "⇄ .env Drift Diff & Sync…", () => OpenSmartImportTab(SmartImportTab.EnvDiff));
                menu.Items.Add(new Separator());
            }
            AddMenuItem(menu, "🛡 Security Health Dashboard", () =>
            {
                _overlay = _overlay == OverlayMode.SecurityHealth ? OverlayMode.None : OverlayMode.SecurityHealth;
                RebuildAll();
            });
            menu.PlacementTarget = toolsBtn;
            menu.IsOpen = true;
        }, unlocked && _overlay != OverlayMode.SafeEject, "Vault tools: Smart Import, Directory Scan, .env Diff & Security Health");
        actions.Children.Add(toolsBtn);
        WpfButton? themeBtn = null;
        themeBtn = MakeBtn(EffectiveTheme.IsDark() ? "🌙" : "🎨", p.IdleCard, p.PrimaryInk, () =>
        {
            if (themeBtn is null) return;
            var menu = new WpfContextMenu();
            foreach (var t in PastelThemeExtensions.LightThemes)
            {
                var theme = t;
                AddMenuItem(menu, (EffectiveTheme == theme ? "✓ " : "   ") + theme.DisplayName(), () => ApplyThemeSelection(theme));
            }
            menu.Items.Add(new Separator());
            foreach (var t in PastelThemeExtensions.DarkThemes)
            {
                var theme = t;
                AddMenuItem(menu, (EffectiveTheme == theme ? "✓ " : "   ") + "🌙 " + theme.DisplayName(), () => ApplyThemeSelection(theme));
            }
            menu.Items.Add(new Separator());
            AddMenuItem(menu, EffectiveTheme.IsDark() ? "☀ Switch to Light Pastel" : "🌙 Switch to Dark Pastel", () =>
            {
                _settings.FollowSystemAppearance = false;
                ApplyThemeSelection(EffectiveTheme.IsDark() ? EffectiveTheme.LightCounterpart() : EffectiveTheme.DarkCounterpart());
            });
            AddMenuItem(menu, (_settings.FollowSystemAppearance ? "✓ " : "   ") + "Follow Windows Light / Dark", () =>
            {
                _settings.FollowSystemAppearance = !_settings.FollowSystemAppearance;
                TrySaveSettings("Save appearance setting");
                RebuildAll();
            });
            menu.PlacementTarget = themeBtn;
            menu.IsOpen = true;
        }, true, $"Switch Light / Dark Pastel Theme ({EffectiveTheme.DisplayName()})");
        actions.Children.Add(themeBtn);
        actions.Children.Add(MakeBtn(_isPinned ? "📌" : "📍", _isPinned ? p.AccentSoft : p.IdleCard, _isPinned ? p.Accent : p.SecondaryInk, () => { _isPinned = !_isPinned; RebuildToolbar(); }, true, "Pin window above all apps"));
        if (unlocked) actions.Children.Add(MakeBtn("🔒", p.IdleCard, p.SecondaryInk, LockNow, true, "Lock Portable Vault"));
        actions.Children.Add(MakeBtn("⚙", _overlay == OverlayMode.Settings ? p.AccentSoft : p.IdleCard, p.PrimaryInk, () => { _overlay = _overlay == OverlayMode.Settings ? OverlayMode.None : OverlayMode.Settings; RebuildAll(); }, unlocked, "Portable Preferences, Travel Vault & Backups"));
        actions.Children.Add(MakeBtn("⏏ Eject", PastelColor.FromHex(0xFDEFD4), PastelColor.FromHex(0x8C4D0B), BeginStagedSafeEject, !_safeEjectBusy, "Flush vault, wipe keys, close handles, eject USB & exit safely"));
        actions.Children.Add(MakeBtn("✕", p.IdleCard, p.SecondaryInk, () => HidePanel(true), true, "Hide to System Tray"));
        Grid.SetColumn(actions, 2);
        grid.Children.Add(actions);

        _toolbarHost.Child = grid;
    }

    private void RebuildStatusBanners()
    {
        var banners = new StackPanel();
        var p = Palette;

        // 1. Prominent persistent Read-Only session banner
        if (_isReadOnly)
        {
            var bg = EffectiveTheme.IsDark() ? PastelColor.FromHex(0x3B2618) : PastelColor.FromHex(0xFDECE0);
            var border = EffectiveTheme.IsDark() ? PastelColor.FromHex(0xB86D3A) : PastelColor.FromHex(0xE09C6E);
            var fg = EffectiveTheme.IsDark() ? PastelColor.FromHex(0xFFE0C7) : PastelColor.FromHex(0x7A3208);

            var roDock = new DockPanel();
            roDock.Children.Add(new TextBlock
            {
                Text = "👁 Read-only session — Browsing and copying secrets are available. Editing, vault creation, imports, settings saves, and file exports are blocked at the storage boundary.",
                FontSize = 11.4,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushOf(fg),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            });
            banners.Children.Add(new Border
            {
                Background = BrushOf(bg),
                BorderBrush = BrushOf(border),
                BorderThickness = new Thickness(0, 0, 0, 1.2),
                Padding = new Thickness(14, 7, 14, 7),
                Child = roDock
            });
        }

        // 2. Persistent Save-Failure & Conflict Recovery banner
        if (!_isLocked && !_needsFirstRunSetup && _overlay != OverlayMode.SafeEject && !string.IsNullOrEmpty(_vaultError))
        {
            var phase = CurrentSavePhase();
            banners.Children.Add(SharedVaultUiBuilders.BuildPersistentRecoveryBanner(
                phase: phase,
                detailMessage: _vaultError,
                canRetrySave: !_isReadOnly && _hasLoadedVault,
                canExportRecovery: !_isReadOnly && _hasLoadedVault,
                theme: EffectiveTheme,
                p: p,
                onRetrySave: () =>
                {
                    if (_isReadOnly) return;
                    FlushSave();
                    RebuildAll();
                },
                onExportRecovery: ExportEncryptedRecoveryCopy,
                onReviewConflict: phase.IsConflictPaused
                    ? () =>
                    {
                        _overlay = OverlayMode.ConflictRecovery;
                        RebuildAll();
                    }
                    : null));
        }

        if (banners.Children.Count == 0)
        {
            _statusBannerHost.Visibility = Visibility.Collapsed;
            _statusBannerHost.Child = null;
        }
        else
        {
            _statusBannerHost.Visibility = Visibility.Visible;
            _statusBannerHost.Child = banners;
        }
    }

    private void RebuildMainContent()
    {
        InvalidateVaultCaches();
        _liveTotpBindings.Clear();
        _railHost = null;
        _listHost = null;
        _editorHost = null;

        if (_overlay == OverlayMode.SafeEject)
        {
            _mainContentHost.Child = BuildSafeEjectView();
            return;
        }
        if (_needsFirstRunSetup)
        {
            _mainContentHost.Child = BuildFirstRunPortableSetup();
            return;
        }
        if (_isLocked)
        {
            _mainContentHost.Child = BuildUnlockView();
            return;
        }
        _mainContentHost.Child = _overlay switch
        {
            OverlayMode.Settings => BuildSettingsView(),
            OverlayMode.SmartImport => BuildSmartImportView(),
            OverlayMode.EndpointEditor => BuildEndpointEditorView(),
            OverlayMode.SecurityHealth => BuildSecurityHealthView(),
            OverlayMode.ConflictRecovery => BuildConflictRecoveryView(),
            _ => BuildWorkspaceCanvas()
        };
    }

    private void RebuildQuickLaunchBar()
    {
        if (_isLocked || _needsFirstRunSetup || _overlay != OverlayMode.None)
        {
            _quickLaunchHost.Visibility = Visibility.Collapsed;
            return;
        }
        _quickLaunchHost.Visibility = Visibility.Visible;
        var p = Palette;
        _quickLaunchHost.Background = BrushOf(p.SidebarBackground, 0.9);
        _quickLaunchHost.BorderBrush = BrushOf(p.Border, 0.6);
        _quickLaunchHost.BorderThickness = new Thickness(0, 1, 0, 1);
        _quickLaunchHost.Padding = new Thickness(14, _settings.IsQuickLaunchCollapsed ? 4 : 6, 14, _settings.IsQuickLaunchCollapsed ? 4 : 6);

        var dock = new DockPanel();
        var add = MakeBtn("+ Endpoint", p.AccentSoft, p.Accent, () => OpenEndpointEditor(null), !_isReadOnly);
        DockPanel.SetDock(add, Dock.Right);
        dock.Children.Add(add);

        if (_settings.IsQuickLaunchCollapsed)
        {
            var expandBtn = MakeBtn(
                $"▸ ⚡ Quick Launch ({_quickLaunchItems.Count} endpoint{(_quickLaunchItems.Count == 1 ? "" : "s")})",
                p.IdleCard,
                p.SecondaryInk,
                () =>
                {
                    _settings.IsQuickLaunchCollapsed = false;
                    TrySaveSettings("Save Quick Launch bar state");
                    RebuildQuickLaunchBar();
                });
            expandBtn.HorizontalAlignment = WpfHorizontalAlignment.Left;
            dock.Children.Add(expandBtn);
            _quickLaunchHost.Child = dock;
            return;
        }

        var leftControls = new StackPanel { Orientation = WpfOrientation.Horizontal };
        leftControls.Children.Add(MakeBtn("▾", p.IdleCard, p.SecondaryInk, () =>
        {
            _settings.IsQuickLaunchCollapsed = true;
            TrySaveSettings("Save Quick Launch bar state");
            RebuildQuickLaunchBar();
        }, true, "Collapse Quick Launch bar"));
        leftControls.Children.Add(MakeBtn("⚡ Quick ↻", p.AccentSoft, p.SecondaryInk, () => _ = RefreshEndpointHealthAsync(), true, "Probe endpoint reachability"));
        DockPanel.SetDock(leftControls, Dock.Left);
        dock.Children.Add(leftControls);

        var strip = new StackPanel { Orientation = WpfOrientation.Horizontal };
        for (var i = 0; i < _quickLaunchItems.Count; i++)
        {
            var idx = i;
            var ep = _quickLaunchItems[i];
            var st = _endpointStatuses.TryGetValue(ep.Id, out var h) ? h : (EndpointHealthStatus?)null;
            var colorStyle = ep.Color?.VisualStyle();
            var dot = st?.State switch { EndpointReachability.Online => "🟢", EndpointReachability.Checking => "🟡", EndpointReachability.Offline => "🔴", _ => "⚪" };
            var ms = st is { State: EndpointReachability.Online, LatencyMs: var l } ? $" {l}ms" : "";
            var shortcut = idx < 9 ? $" Ctrl+{idx + 1}" : "";

            var pill = MakeBtn(
                $"{dot} {ep.Title} ({ep.CompactAddressLabel}){ms}{shortcut}",
                colorStyle?.Background ?? p.IdleCard,
                colorStyle?.Ink ?? p.PrimaryInk,
                () =>
                {
                    if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
                        _clipboard.CopySecret(ep.Address, ep.Title, ClipboardClearDuration.Off);
                    else
                        OpenQuickLaunch(ep);
                });
            if (colorStyle is not null)
            {
                pill.BorderBrush = BrushOf(colorStyle.Border);
                pill.BorderThickness = new Thickness(1.2);
            }

            var ctx = new WpfContextMenu();
            AddMenuItem(ctx, "Open Endpoint", () => OpenQuickLaunch(ep));
            AddMenuItem(ctx, "Copy Address", () => _clipboard.CopySecret(ep.Address, ep.Title, ClipboardClearDuration.Off));

            if (!_isReadOnly)
            {
            var colorMenu = new System.Windows.Controls.MenuItem { Header = "Color Tag" };
            var defItem = new System.Windows.Controls.MenuItem { Header = (ep.Color is null ? "✓ " : "   ") + "Theme Default" };
            defItem.Click += (_, _) => { if (_isReadOnly) return; ep.Color = null; FlushSave(); RebuildQuickLaunchBar(); };
            colorMenu.Items.Add(defItem);
            foreach (var c in Enum.GetValues<QuickLaunchColor>())
            {
                var opt = c;
                var sub = new System.Windows.Controls.MenuItem { Header = (ep.Color == opt ? "✓ " : "   ") + opt.DisplayName() };
                sub.Click += (_, _) => { if (_isReadOnly) return; ep.Color = opt; FlushSave(); RebuildQuickLaunchBar(); };
                colorMenu.Items.Add(sub);
            }
            ctx.Items.Add(colorMenu);

            AddMenuItem(ctx, "Edit…", () => { if (!_isReadOnly) OpenEndpointEditor(ep); });
            if (idx > 0) AddMenuItem(ctx, "Move Left", () => { if (_isReadOnly) return; (_quickLaunchItems[idx - 1], _quickLaunchItems[idx]) = (_quickLaunchItems[idx], _quickLaunchItems[idx - 1]); FlushSave(); RebuildQuickLaunchBar(); });
            if (idx < _quickLaunchItems.Count - 1) AddMenuItem(ctx, "Move Right", () => { if (_isReadOnly) return; (_quickLaunchItems[idx + 1], _quickLaunchItems[idx]) = (_quickLaunchItems[idx], _quickLaunchItems[idx + 1]); FlushSave(); RebuildQuickLaunchBar(); });
            AddMenuItem(ctx, "Remove", () => { if (_isReadOnly) return; _quickLaunchItems.RemoveAt(idx); FlushSave(); RebuildQuickLaunchBar(); });
            }
            pill.ContextMenu = ctx;
            strip.Children.Add(pill);
        }
        dock.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = strip });
        _quickLaunchHost.Child = dock;
    }

    private void RebuildFooter()
    {
        var p = Palette;
        _footerHost.Background = BrushOf(p.HeaderBackground, 0.9);
        _footerHost.CornerRadius = new CornerRadius(0, 0, 18, 18);
        _footerHost.Padding = new Thickness(14, 6, 14, 6);

        var dock = new DockPanel();
        var activeProfile = _settings.EnsureActiveProfile();
        var rightStack = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (!_isLocked && !_needsFirstRunSetup && _hasLoadedVault)
        {
            var phaseBadge = SharedVaultUiBuilders.BuildSavePhaseBadge(CurrentSavePhase(), isReadOnly: _isReadOnly, p, UiFont, MonoFont);
            phaseBadge.Margin = new Thickness(0, 0, 8, 0);
            rightStack.Children.Add(phaseBadge);
        }
        rightStack.Children.Add(new TextBlock
        {
            Text = $"{activeProfile.Icon} {activeProfile.Name} · {ActiveVaultDisplayPath} · {ActiveNotes.Count} notes",
            FontSize = 11,
            Foreground = BrushOf(p.Accent),
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center
        });
        DockPanel.SetDock(rightStack, Dock.Right);
        dock.Children.Add(rightStack);

        if (!string.IsNullOrEmpty(_vaultError))
        {
            dock.Children.Add(new TextBlock { Text = $"⚠ {_vaultError}", FontSize = 11, Foreground = WpfBrushes.Crimson });
        }
        else if (!string.IsNullOrEmpty(_clipboard.StatusBanner))
        {
            dock.Children.Add(new TextBlock { Text = $"✓ {_clipboard.StatusBanner}", FontSize = 11, Foreground = BrushOf(p.Accent), FontWeight = FontWeights.SemiBold });
        }
        else if (!string.IsNullOrEmpty(_smartBanner))
        {
            var sp = new StackPanel { Orientation = WpfOrientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = $"✨ {_smartBanner}", FontSize = 11, Foreground = BrushOf(p.Accent), FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center });
            if (_undoImportedIds is not null && !_isReadOnly)
            {
                sp.Children.Add(MakeBtn("Undo", p.AccentSoft, p.PrimaryInk, UndoLastImport));
            }
            dock.Children.Add(sp);
        }
        else
        {
            dock.Children.Add(new TextBlock { Text = "Windows and host software may retain traces  ·  Enter Quick-Paste  ·  Eject before unplugging USB", FontSize = 11, Foreground = BrushOf(p.SecondaryInk) });
        }
        _footerHost.Child = dock;
    }

    // MARK: - Portable Nook Pallets, Themes, Trash, Markdown Preview, Attachments, Importer, .env Diff & Dev Toolkit

    private void ApplyThemeSelection(PastelTheme theme)
    {
        _settings.Theme = theme;
        var active = _settings.EnsureActiveProfile();
        if (active.Theme.HasValue) active.Theme = theme;
        TrySaveSettings("Save theme");
        RebuildAll();
    }

    private WpfContextMenu BuildPortableVaultSwitcherMenu()
    {
        var menu = new WpfContextMenu();
        var active = _settings.EnsureActiveProfile();
        foreach (var prof in _settings.VaultProfiles)
        {
            var target = prof;
            var themeHint = target.Theme.HasValue ? $" · {target.Theme.Value.DisplayName()}" : "";
            AddMenuItem(menu, $"{(target.Id == active.Id ? "✓ " : "   ")}{target.Icon} {target.Name}{themeHint}", () => SwitchPortableProfile(target));
        }

        if (!_isReadOnly)
        {
            menu.Items.Add(new Separator());
            AddMenuItem(menu, "+ New Portable Vault (inside .\\NookData\\pallets\\)…", () =>
            {
                if (_isReadOnly) return;
                if (!FlushSave()) { ExplainAbortedTransition("Create vault"); return; }
                _isPresentingDialog = true;
                var name = WindowsPromptHelper.PromptText(this, "New Portable Vault", "Enter vault name (stored inside .\\NookData\\pallets\\; Windows may retain host traces):", "Work");
                _isPresentingDialog = false;
                if (string.IsNullOrWhiteSpace(name)) return;
                var id = Guid.NewGuid();
                var relPath = Path.Combine("pallets", $"{id:N}.nook");
                var prof = new VaultProfile { Id = id, Name = name.Trim(), VaultPath = relPath, Icon = "💼" };
                _settings.VaultProfiles.Add(prof);
                if (!TrySaveSettings("Create vault"))
                {
                    _settings.VaultProfiles.Remove(prof);
                    return;
                }
                SwitchPortableProfile(prof);
            });
            AddMenuItem(menu, "📂 Open Existing .nook Vault…", () =>
            {
                if (_isReadOnly) return;
                if (!FlushSave()) { ExplainAbortedTransition("Open vault"); return; }
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Open Existing .nook Vault", Filter = "Nook Vault (*.nook;*.nookbackup)|*.nook;*.nookbackup|All Files (*.*)|*.*" };
                _isPresentingDialog = true;
                var ok = dlg.ShowDialog(this) == true;
                _isPresentingDialog = false;
                if (!ok) return;
                var prof = new VaultProfile { Name = Path.GetFileNameWithoutExtension(dlg.FileName), VaultPath = dlg.FileName, Icon = "🔐" };
                _settings.VaultProfiles.Add(prof);
                if (!TrySaveSettings("Open vault"))
                {
                    _settings.VaultProfiles.Remove(prof);
                    return;
                }
                SwitchPortableProfile(prof);
            });
            AddMenuItem(menu, $"✎ Rename '{active.Name}'…", () =>
            {
                if (_isReadOnly) return;
                _isPresentingDialog = true;
                var renamed = WindowsPromptHelper.PromptText(this, "Rename Vault", "New name:", active.Name);
                _isPresentingDialog = false;
                if (string.IsNullOrWhiteSpace(renamed)) return;
                var previousName = active.Name;
                active.Name = renamed.Trim();
                if (!TrySaveSettings("Rename vault"))
                {
                    active.Name = previousName;
                    return;
                }
                RebuildToolbar();
            });
            AddMenuItem(menu, "🎨 Pin Current Theme to This Vault", () =>
            {
                if (_isReadOnly) return;
                var previousTheme = active.Theme;
                active.Theme = _settings.Theme;
                if (!TrySaveSettings("Pin theme"))
                {
                    active.Theme = previousTheme;
                    return;
                }
                _smartBanner = $"Pinned {_settings.Theme.DisplayName()} to '{active.Name}'";
                RebuildAll();
            });
            if (active.Id != VaultProfile.DefaultPrimaryId && _settings.VaultProfiles.Count > 1)
            {
                menu.Items.Add(new Separator());
                AddMenuItem(menu, $"Remove '{active.Name}' from List", () =>
                {
                    if (_isReadOnly) return;
                    if (!FlushSave()) { ExplainAbortedTransition("Remove vault"); return; }
                    var fallback = _settings.VaultProfiles.First(x => x.Id != active.Id);
                    SwitchPortableProfile(fallback);
                    if (_settings.ActiveProfileId != fallback.Id) return;
                    _settings.VaultProfiles.RemoveAll(x => x.Id == active.Id);
                    TrySaveSettings("Remove vault");
                    RebuildAll();
                });
            }
        }
        return menu;
    }

    private void SwitchPortableProfile(VaultProfile profile)
    {
        if (profile.Id == _settings.ActiveProfileId && _hasLoadedVault) return;
        if (!FlushSave()) { ExplainAbortedTransition("Switch vault"); return; }
        var previousProfileId = _settings.ActiveProfileId;
        try
        {
            _settings.ActiveProfileId = profile.Id;
            if (!_isReadOnly) _settingsStore.Save(_settings);
        }
        catch (Exception ex)
        {
            _settings.ActiveProfileId = previousProfileId;
            _vaultError = $"Vault switch aborted: settings could not be saved ({ex.Message}). The current session remains open and is not cryptographically locked.";
            RebuildStatusBanners();
            RebuildFooter();
            return;
        }
        StopBackgroundServices();
        _probeCts?.Cancel();

        _sessionKey?.Dispose();
        _sessionKey = null;
        if (_selectedKeyfileBytes is not null) CryptographicOperations.ZeroMemory(_selectedKeyfileBytes);
        _selectedKeyfileBytes = null;
        _selectedKeyfilePath = null;
        _idleLockFailureNotified = false;
        _notes = [];
        _quickLaunchItems = [];
        _endpointStatuses.Clear();
        _baselineNoteSnapshots.Clear();
        _revealedSecretIds.Clear();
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
        _lastBackupVerification = null;
        _lastBackupVerificationError = null;

        _vaultStore = CreatePortableStoreForProfile(profile);
        _syncGuard = new VaultSyncGuard();
        _persistedDocumentDigest = null;
        ConfigureVaultStartup();
        _smartBanner = $"Switched to {profile.Icon} {profile.Name} portable vault";
        RebuildAll();
    }

    private static void AddMenuItem(WpfContextMenu menu, string header, Action onClick) =>
        SharedVaultUiBuilders.AddMenuItem(menu, header, onClick);

    private Border MakePill(string text, PastelColor bg, PastelColor fg, bool mono = false) =>
        SharedVaultUiBuilders.MakePill(text, bg, fg, UiFont, MonoFont, mono);

    private WpfButton MakeBtn(string label, PastelColor bg, PastelColor fg, Action onClick, bool enabled = true, string? tip = null) =>
        SharedVaultUiBuilders.MakeStyledButton(label, bg, fg, Palette.Border, onClick, enabled, tip);
}
