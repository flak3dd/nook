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
        WpfButton? palletBtn = null;
        palletBtn = MakeBtn($"{activeProfile.Icon} {activeProfile.Name} ▾", p.IdleCard, p.PrimaryInk, () =>
        {
            if (palletBtn is null) return;
            var menu = BuildPortablePalletSwitcherMenu();
            menu.PlacementTarget = palletBtn;
            menu.IsOpen = true;
        }, true, "Nook Pallet selector — switch isolated portable vaults inside .\\NookData\\pallets\\");
        palletBtn.Margin = new Thickness(6, 0, 4, 0);
        brand.Children.Add(palletBtn);
        brand.Children.Add(MakePill(_isReadOnly ? "👁 READ-ONLY" : "🎒 PORTABLE", _isReadOnly ? PastelColor.FromHex(0xFCE4D6) : p.AccentSoft, _isReadOnly ? PastelColor.FromHex(0xA8430E) : p.Accent, mono: true));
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

            if (_overlay == OverlayMode.None && !_isLocked && !_needsFirstRunSetup && _sidebarHost is not null && _editorHost is not null)
            {
                _sidebarHost.Child = BuildPortableSidebar();
                if (_selectedNoteId != prevSelected)
                {
                    _editorHost.Child = SelectedNote is { } active ? BuildEditor(active, ReusedSecretIds) : BuildPortableEmptyEditor();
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
        actions.Children.Add(MakeBtn("✨", _overlay == OverlayMode.SmartImport && !_smartImportDirTab ? p.AccentSoft : p.IdleCard, p.Accent, () => OpenSmartImport(directoryTab: false), unlocked && !_isReadOnly, "Smart Credential Import (Ctrl+Shift+N)"));
        actions.Children.Add(MakeBtn("📂", _overlay == OverlayMode.SmartImport && _smartImportDirTab ? p.AccentSoft : p.IdleCard, p.Accent, () => OpenSmartImport(directoryTab: true), unlocked && !_isReadOnly, "Scan Directory for Keys, APIs & .env Configs (Ctrl+Shift+D)"));
        actions.Children.Add(MakeBtn("🛡", _overlay == OverlayMode.SecurityHealth ? p.AccentSoft : p.IdleCard, p.Accent, () => { _overlay = _overlay == OverlayMode.SecurityHealth ? OverlayMode.None : OverlayMode.SecurityHealth; RebuildAll(); }, unlocked, "Security Health Dashboard & Expiry Alerts"));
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
        actions.Children.Add(MakeBtn("⏏ Eject", PastelColor.FromHex(0xFDEFD4), PastelColor.FromHex(0xA86012), () => SafeEjectAndExit(scheduleOsEject: true), true, "Flush vault, wipe clipboard, eject USB & exit safely"));
        actions.Children.Add(MakeBtn("✕", p.IdleCard, p.SecondaryInk, () => HidePanel(true), true, "Hide to System Tray"));
        Grid.SetColumn(actions, 2);
        grid.Children.Add(actions);

        _toolbarHost.Child = grid;
    }

    private void RebuildMainContent()
    {
        InvalidateVaultCaches();
        _liveTotpBindings.Clear();
        _sidebarHost = null;
        _editorHost = null;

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
            _ => BuildSplitNotesView()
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
        _quickLaunchHost.Padding = new Thickness(14, 6, 14, 6);

        var dock = new DockPanel();
        var add = MakeBtn("+ Endpoint", p.AccentSoft, p.Accent, () => OpenEndpointEditor(null), !_isReadOnly);
        DockPanel.SetDock(add, Dock.Right);
        dock.Children.Add(add);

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
        var right = new TextBlock { Text = $"{activeProfile.Icon} {activeProfile.Name} · {ActiveVaultDisplayPath} · {ActiveNotes.Count} notes", FontSize = 11, Foreground = BrushOf(p.Accent), FontWeight = FontWeights.Medium };
        DockPanel.SetDock(right, Dock.Right);
        dock.Children.Add(right);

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

    private WpfContextMenu BuildPortablePalletSwitcherMenu()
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
            AddMenuItem(menu, "+ New Portable Pallet (inside .\\NookData\\pallets\\)…", () =>
            {
                if (_isReadOnly) return;
                if (!FlushSave()) { ExplainAbortedTransition("Create profile"); return; }
                _isPresentingDialog = true;
                var name = WindowsPromptHelper.PromptText(this, "New Portable Nook Pallet", "Enter pallet name (stored inside .\\NookData\\pallets\\; Windows may retain host traces):", "Work");
                _isPresentingDialog = false;
                if (string.IsNullOrWhiteSpace(name)) return;
                var id = Guid.NewGuid();
                var relPath = Path.Combine("pallets", $"{id:N}.nook");
                var prof = new VaultProfile { Id = id, Name = name.Trim(), VaultPath = relPath, Icon = "💼" };
                _settings.VaultProfiles.Add(prof);
                if (!TrySaveSettings("Create profile"))
                {
                    _settings.VaultProfiles.Remove(prof);
                    return;
                }
                SwitchPortableProfile(prof);
            });
            AddMenuItem(menu, "📂 Open Existing .nook Vault as Pallet…", () =>
            {
                if (_isReadOnly) return;
                if (!FlushSave()) { ExplainAbortedTransition("Open profile"); return; }
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Open Existing .nook Vault", Filter = "Nook Vault (*.nook;*.nookbackup)|*.nook;*.nookbackup|All Files (*.*)|*.*" };
                _isPresentingDialog = true;
                var ok = dlg.ShowDialog(this) == true;
                _isPresentingDialog = false;
                if (!ok) return;
                var prof = new VaultProfile { Name = Path.GetFileNameWithoutExtension(dlg.FileName), VaultPath = dlg.FileName, Icon = "🔐" };
                _settings.VaultProfiles.Add(prof);
                if (!TrySaveSettings("Open profile"))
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
                var renamed = WindowsPromptHelper.PromptText(this, "Rename Nook Pallet", "New name:", active.Name);
                _isPresentingDialog = false;
                if (string.IsNullOrWhiteSpace(renamed)) return;
                var previousName = active.Name;
                active.Name = renamed.Trim();
                if (!TrySaveSettings("Rename profile"))
                {
                    active.Name = previousName;
                    return;
                }
                RebuildToolbar();
            });
            AddMenuItem(menu, "🎨 Pin Current Theme to This Pallet", () =>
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
                    if (!FlushSave()) { ExplainAbortedTransition("Remove profile"); return; }
                    var fallback = _settings.VaultProfiles.First(x => x.Id != active.Id);
                    SwitchPortableProfile(fallback);
                    if (_settings.ActiveProfileId != fallback.Id) return;
                    _settings.VaultProfiles.RemoveAll(x => x.Id == active.Id);
                    TrySaveSettings("Remove profile");
                    RebuildAll();
                });
            }
        }
        return menu;
    }

    private void SwitchPortableProfile(VaultProfile profile)
    {
        if (profile.Id == _settings.ActiveProfileId && _hasLoadedVault) return;
        if (!FlushSave()) { ExplainAbortedTransition("Switch profile"); return; }
        var previousProfileId = _settings.ActiveProfileId;
        try
        {
            _settings.ActiveProfileId = profile.Id;
            if (!_isReadOnly) _settingsStore.Save(_settings);
        }
        catch (Exception ex)
        {
            _settings.ActiveProfileId = previousProfileId;
            _vaultError = $"Profile switch aborted: settings could not be saved ({ex.Message}). The current session remains open and is not cryptographically locked.";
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
        _isViewingTrash = false;
        _isPreviewMode = false;
        _overlay = OverlayMode.None;
        _hasLoadedVault = false;
        _unlockError = null;
        _vaultError = null;

        _vaultStore = CreatePortableStoreForProfile(profile);
        _syncGuard = new VaultSyncGuard();
        _persistedDocumentDigest = null;
        ConfigureVaultStartup();
        _smartBanner = $"Switched to {profile.Icon} {profile.Name} portable pallet";
        RebuildAll();
    }

    private static void AddMenuItem(WpfContextMenu menu, string header, Action onClick) =>
        SharedVaultUiBuilders.AddMenuItem(menu, header, onClick);

    private Border MakePill(string text, PastelColor bg, PastelColor fg, bool mono = false) =>
        SharedVaultUiBuilders.MakePill(text, bg, fg, UiFont, MonoFont, mono);

    private WpfButton MakeBtn(string label, PastelColor bg, PastelColor fg, Action onClick, bool enabled = true, string? tip = null) =>
        SharedVaultUiBuilders.MakeStyledButton(label, bg, fg, Palette.Border, onClick, enabled, tip);
}
