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

    private UIElement BuildLockScreen()
    {
        var p = Palette;
        var stack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            Width = 320
        };

        var logo = new NookLogoControl(68, showLockBadge: true) { HorizontalAlignment = WpfHorizontalAlignment.Center };
        logo.Update(p, showLockBadge: true);
        stack.Children.Add(logo);

        stack.Children.Add(new TextBlock
        {
            Text = _protectionMode == VaultProtectionMode.Passphrase ? "Nook Vault is Encrypted" : "Nook Vault is Locked",
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushOf(p.PrimaryInk),
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            Margin = new Thickness(0, 12, 0, 4)
        });

        var helloStatus = WindowsHelloService.CheckAvailability();

        stack.Children.Add(new TextBlock
        {
            Text = _protectionMode == VaultProtectionMode.Passphrase
                ? "Enter your Master Password to decrypt notes in memory."
                : (_settings.RequireBiometricUnlock && helloStatus.IsAvailable
                    ? "Verify with Windows Hello / Windows Security before loading your DPAPI-protected vault."
                    : "Click Unlock to reload your DPAPI-protected vault."),
            FontSize = 12,
            Foreground = BrushOf(p.SecondaryInk),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 12)
        });

        PasswordBox? pwBox = null;
        if (_protectionMode == VaultProtectionMode.Passphrase)
        {
            VaultEnvelopeHeader? hdr = null;
            try { hdr = _vaultStore.InspectCurrentHeader(); } catch { }
            var needsKeyfile = hdr?.IsKeyfileRequired == true;
            var kdfBadge = hdr?.EffectiveKdf == VaultKdfAlgorithm.Argon2id ? "NOOKv3 Argon2id" : "NOOKv2 PBKDF2";
            var badgeRow = new WrapPanel { HorizontalAlignment = WpfHorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
            badgeRow.Children.Add(MakePill($"🛡 {kdfBadge}", p.AccentSoft, p.Accent, mono: true));
            if (needsKeyfile) badgeRow.Children.Add(MakePill("🔑 Keyfile Required", PastelColor.FromHex(0xFDEFD4), PastelColor.FromHex(0x8C4D0B), mono: true));
            stack.Children.Add(badgeRow);

            pwBox = new PasswordBox
            {
                Padding = new Thickness(10, 7, 10, 7),
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 8)
            };
            pwBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) UnlockLockedVault(pwBox.Password); };
            stack.Children.Add(pwBox);

            if (needsKeyfile || _selectedKeyfilePath is not null)
            {
                var kfRow = new WrapPanel { HorizontalAlignment = WpfHorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
                kfRow.Children.Add(MakePillButton(_selectedKeyfilePath is null ? "📎 Select Keyfile…" : $"🔑 {Path.GetFileName(_selectedKeyfilePath)}", p.IdleCard, p.PrimaryInk, PickDesktopKeyfile));
                if (_selectedKeyfilePath is not null)
                    kfRow.Children.Add(MakePillButton("✕", p.IdleCard, p.SecondaryInk, () => { _selectedKeyfilePath = null; _selectedKeyfileBytes = null; RebuildMainContent(); }));
                stack.Children.Add(kfRow);
            }
        }
        else if (_settings.RequireBiometricUnlock)
        {
            var badgeRow = new WrapPanel { HorizontalAlignment = WpfHorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
            badgeRow.Children.Add(MakePill($"🛡 Device DPAPI · {helloStatus.DisplayLabel}", p.AccentSoft, p.Accent, mono: true));
            stack.Children.Add(badgeRow);
        }

        if (!string.IsNullOrEmpty(_unlockError))
        {
            stack.Children.Add(new TextBlock
            {
                Text = _unlockError,
                Foreground = WpfBrushes.Crimson,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = WpfHorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            });
        }

        if (_protectionMode == VaultProtectionMode.Keychain && _settings.RequireBiometricUnlock && helloStatus.IsAvailable)
        {
            var helloBtn = SharedVaultUiBuilders.MakeProminentNoteButton(
                _isBiometricVerifying ? "Verifying Windows Hello…" : "🔐 Unlock with Windows Hello",
                EffectiveTheme,
                p,
                () => _ = UnlockWithWindowsHelloAsync(),
                !_isBiometricVerifying,
                "Verify local presence via Windows Hello / Windows Security before loading DPAPI vault");
            helloBtn.HorizontalAlignment = WpfHorizontalAlignment.Center;
            stack.Children.Add(helloBtn);
        }
        else
        {
            var btnRow = new WrapPanel { HorizontalAlignment = WpfHorizontalAlignment.Center };
            var unlockBtn = MakePillButton(
                _protectionMode == VaultProtectionMode.Passphrase ? "🔑 Decrypt & Unlock" : "🔓 Unlock Nook",
                p.AccentSoft,
                p.Accent,
                () => UnlockLockedVault(pwBox?.Password));
            btnRow.Children.Add(unlockBtn);

            if (_protectionMode == VaultProtectionMode.Keychain && helloStatus.IsAvailable)
            {
                var helloOpt = MakePillButton(
                    _isBiometricVerifying ? "Verifying…" : "🔐 Unlock with Windows Hello",
                    p.IdleCard,
                    p.PrimaryInk,
                    () => _ = UnlockWithWindowsHelloAsync());
                helloOpt.IsEnabled = !_isBiometricVerifying;
                btnRow.Children.Add(helloOpt);
            }
            stack.Children.Add(btnRow);
        }

        return new Border { Background = BrushOf(p.WindowBackground), Child = stack };
    }

    // MARK: - Overlays (Smart Import, Secret Lifecycle, Endpoint Editor, Settings)

    private void OpenSmartImport(bool directoryTab) =>
        OpenSmartImportTab(directoryTab ? SmartImportTab.DirectoryScan : SmartImportTab.Paste);

    private void OpenSmartImportTab(SmartImportTab tab)
    {
        if (_isLocked) return;
        if (_overlay == OverlayMode.SmartImport && _smartImportTab == tab)
        {
            _overlay = OverlayMode.None;
        }
        else
        {
            _smartImportTab = tab;
            _overlay = OverlayMode.SmartImport;
        }
        RebuildAll();
    }

    private void BrowseAndScanDirectory()
    {
        using var dlg = new Forms.FolderBrowserDialog
        {
            Description = "Choose a project or config folder to scan for keys, APIs & .env files",
            UseDescriptionForTitle = true
        };
        _isPresentingDialog = true;
        var ok = dlg.ShowDialog() == Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath);
        _isPresentingDialog = false;
        if (!ok) return;

        _scanDirPath = dlg.SelectedPath;
        _scanFolderName = Path.GetFileName(dlg.SelectedPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(_scanFolderName)) _scanFolderName = "Scanned Folder";
        _ = RunDirectoryScanAsync();
    }

    private async Task RunDirectoryScanAsync()
    {
        var path = _scanDirPath.Trim();
        if (string.IsNullOrEmpty(path)) return;
        if (!Directory.Exists(path))
        {
            _scanError = $"Directory does not exist: {path}";
            _scanResult = null;
            _selectedScannedIds.Clear();
            RebuildMainContent();
            return;
        }

        if (string.IsNullOrWhiteSpace(_scanFolderName))
        {
            _scanFolderName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }

        _scanError = null;
        _isScanningDir = true;
        RebuildMainContent();

        var folder = _scanFolderName;
        var opts = new DirectoryScanOptions(
            IncludeExampleTemplates: _scanIncludeExamples,
            ScanCodeFilesForApiKeys: _scanCodeForApiKeys);

        try
        {
            var result = await Task.Run(() => DirectorySecretScanner.Scan(path, folder, opts));
            _scanResult = result;
            _selectedScannedIds = result.Notes.Select(n => n.Id).ToHashSet();
        }
        catch (Exception ex)
        {
            _scanError = ex.Message;
            _scanResult = null;
            _selectedScannedIds.Clear();
        }
        finally
        {
            _isScanningDir = false;
            RebuildMainContent();
        }
    }

    private void ImportSelectedScannedNotes()
    {
        if (_scanResult is null) return;
        var chosen = _scanResult.Notes.Where(n => _selectedScannedIds.Contains(n.Id)).ToList();
        if (chosen.Count == 0) return;

        var targetFolder = string.IsNullOrWhiteSpace(_scanFolderName) ? _scanResult.FolderName : _scanFolderName.Trim();
        foreach (var note in chosen) note.Folder = targetFolder;

        _undoPreviousNote = null;
        _undoCreatedIds = chosen.Select(n => n.Id).ToList();

        _notes.InsertRange(0, chosen);
        _collapsedFolders.Remove(targetFolder);
        _selectedNoteId = chosen[0].Id;
        _overlay = OverlayMode.None;
        var keyCount = chosen.Sum(n => n.Secrets.Count);
        _smartBanner = $"Loaded {chosen.Count} cards ({keyCount} keys) into '{targetFolder}'";
        CaptureSecretBaselines();
        FlushSave();
        RebuildAll();
    }

    private UIElement BuildSmartImportOverlay()
    {
        var p = Palette;
        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };

        // Header + Mode Switcher
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var tabs = new StackPanel { Orientation = WpfOrientation.Horizontal };
        tabs.Children.Add(MakePillButton("✨ Paste", _smartImportTab == SmartImportTab.Paste ? p.AccentSoft : p.IdleCard, _smartImportTab == SmartImportTab.Paste ? p.Accent : p.SecondaryInk, () =>
        {
            _smartImportTab = SmartImportTab.Paste;
            RebuildMainContent();
            RebuildToolbar();
        }));
        tabs.Children.Add(MakePillButton("📂 Scan Dir", _smartImportTab == SmartImportTab.DirectoryScan ? p.AccentSoft : p.IdleCard, _smartImportTab == SmartImportTab.DirectoryScan ? p.Accent : p.SecondaryInk, () =>
        {
            _smartImportTab = SmartImportTab.DirectoryScan;
            RebuildMainContent();
            RebuildToolbar();
        }));
        tabs.Children.Add(MakePillButton("📥 Vaults", _smartImportTab == SmartImportTab.VaultImport ? p.AccentSoft : p.IdleCard, _smartImportTab == SmartImportTab.VaultImport ? p.Accent : p.SecondaryInk, () =>
        {
            _smartImportTab = SmartImportTab.VaultImport;
            RebuildMainContent();
            RebuildToolbar();
        }));
        tabs.Children.Add(MakePillButton("⇄ .env Diff", _smartImportTab == SmartImportTab.EnvDiff ? p.AccentSoft : p.IdleCard, _smartImportTab == SmartImportTab.EnvDiff ? p.Accent : p.SecondaryInk, () =>
        {
            _smartImportTab = SmartImportTab.EnvDiff;
            RebuildMainContent();
            RebuildToolbar();
        }));
        tabs.Children.Add(MakePillButton("Cancel", p.IdleCard, p.SecondaryInk, () => { _overlay = OverlayMode.None; RebuildAll(); }));
        DockPanel.SetDock(tabs, Dock.Right);
        header.Children.Add(tabs);

        var titleStack = new StackPanel();
        titleStack.Children.Add(new TextBlock
        {
            Text = _smartImportTab switch
            {
                SmartImportTab.DirectoryScan => "📂 Scan Directory for Keys, APIs & .env Configs",
                SmartImportTab.VaultImport => "📥 Import Password Manager Export (Bitwarden / 1Password / KeePass / Browser)",
                SmartImportTab.EnvDiff => "⇄ Local .env Drift Diff & Sync",
                _ => "✨ Smart Credential & .env Import"
            },
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushOf(p.PrimaryInk)
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = _smartImportTab switch
            {
                SmartImportTab.DirectoryScan => "Recursively extracts .env files, JSON/YAML/TOML/INI/XML configs, API tokens & private keys into an organized folder.",
                SmartImportTab.VaultImport => "100% offline import preserving 2FA TOTP seeds and skipping duplicates automatically.",
                SmartImportTab.EnvDiff => "Compare a local .env file against a Nook folder and sync drifted keys in either direction.",
                _ => "Enter a target folder (e.g. wealthclaw) and paste any .env, KEY=VALUE, or JSON dump."
            },
            FontSize = 11.5,
            Foreground = BrushOf(p.SecondaryInk),
            Margin = new Thickness(0, 2, 0, 0)
        });
        header.Children.Add(titleStack);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        if (_smartImportTab == SmartImportTab.VaultImport)
        {
            root.Children.Add(BuildExternalVaultImportTab());
            return new Border { Background = BrushOf(p.WindowBackground), Child = root };
        }
        if (_smartImportTab == SmartImportTab.EnvDiff)
        {
            root.Children.Add(BuildDotEnvDiffTab());
            return new Border { Background = BrushOf(p.WindowBackground), Child = root };
        }

        if (_smartImportTab == SmartImportTab.Paste)
        {
            var stack = new StackPanel();
            var folderBox = new WpfTextBox { Text = "wealthclaw", Padding = new Thickness(8, 5, 8, 5), FontSize = 12.5, Margin = new Thickness(0, 0, 0, 8) };
            var rawBox = new WpfTextBox
            {
                AcceptsReturn = true,
                Height = 220,
                FontFamily = MonoFont,
                FontSize = 12,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 0, 10)
            };
            stack.Children.Add(folderBox);
            stack.Children.Add(rawBox);

            var btns = new StackPanel { Orientation = WpfOrientation.Horizontal };
            btns.Children.Add(MakePillButton("Sort & Save into Folder", p.AccentSoft, p.Accent, () =>
            {
                var preview = SmartVaultParser.Parse(rawBox.Text, folderBox.Text, _smartSortIncludeEmpty);
                if (preview.Notes.Count == 0) return;
                _undoPreviousNote = null;
                _undoCreatedIds = preview.Notes.Select(n => n.Id).ToList();
                _notes.InsertRange(0, preview.Notes);
                _collapsedFolders.Remove(preview.FolderName);
                _selectedNoteId = preview.Notes[0].Id;
                _overlay = OverlayMode.None;
                _smartBanner = $"Imported {preview.Notes.Count} notes into '{preview.FolderName}'";
                CaptureSecretBaselines();
                FlushSave();
                RebuildAll();
            }));
            stack.Children.Add(btns);
            root.Children.Add(stack);
            return new Border { Background = BrushOf(p.WindowBackground), Child = root };
        }

        // Directory Scanner Tab UI
        var topControls = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };

        var pathRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var dirBox = new WpfTextBox
        {
            Text = _scanDirPath,
            FontFamily = MonoFont,
            FontSize = 11.5,
            Padding = new Thickness(8, 5, 8, 5),
            Background = BrushOf(p.SecretRowBackground),
            BorderBrush = BrushOf(p.Border),
            Foreground = BrushOf(p.PrimaryInk)
        };
        dirBox.TextChanged += (_, _) => _scanDirPath = dirBox.Text;
        dirBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = RunDirectoryScanAsync(); };
        Grid.SetColumn(dirBox, 0);
        pathRow.Children.Add(dirBox);

        var browseBtn = MakePillButton("📁 Choose Folder…", p.IdleCard, p.PrimaryInk, BrowseAndScanDirectory);
        browseBtn.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(browseBtn, 1);
        pathRow.Children.Add(browseBtn);

        var scanBtn = MakePillButton(_isScanningDir ? "Scanning…" : "🔍 Scan", p.AccentSoft, p.Accent, () => _ = RunDirectoryScanAsync());
        scanBtn.IsEnabled = !_isScanningDir && !string.IsNullOrWhiteSpace(_scanDirPath);
        dirBox.TextChanged += (_, _) => scanBtn.IsEnabled = !_isScanningDir && !string.IsNullOrWhiteSpace(dirBox.Text);
        scanBtn.Margin = new Thickness(4, 0, 0, 0);
        Grid.SetColumn(scanBtn, 2);
        pathRow.Children.Add(scanBtn);
        topControls.Children.Add(pathRow);

        var optRow = new Grid();
        optRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
        optRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var targetFolderBox = new WpfTextBox
        {
            Text = _scanFolderName,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(8, 4, 8, 4),
            Background = BrushOf(p.SecretRowBackground),
            BorderBrush = BrushOf(p.Border),
            Foreground = BrushOf(p.PrimaryInk),
            ToolTip = "Nook folder name where extracted cards will be saved"
        };
        targetFolderBox.TextChanged += (_, _) => _scanFolderName = targetFolderBox.Text;
        Grid.SetColumn(targetFolderBox, 0);
        optRow.Children.Add(targetFolderBox);

        var checks = new WrapPanel { Margin = new Thickness(10, 3, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var codeCb = new WpfCheckBox { Content = "Scan code for API keys", IsChecked = _scanCodeForApiKeys, Foreground = BrushOf(p.SecondaryInk), FontSize = 11.5, Margin = new Thickness(0, 0, 12, 0) };
        codeCb.Checked += (_, _) => { _scanCodeForApiKeys = true; if (_scanResult is not null) _ = RunDirectoryScanAsync(); };
        codeCb.Unchecked += (_, _) => { _scanCodeForApiKeys = false; if (_scanResult is not null) _ = RunDirectoryScanAsync(); };
        var exCb = new WpfCheckBox { Content = "Include .env.example", IsChecked = _scanIncludeExamples, Foreground = BrushOf(p.SecondaryInk), FontSize = 11.5 };
        exCb.Checked += (_, _) => { _scanIncludeExamples = true; if (_scanResult is not null) _ = RunDirectoryScanAsync(); };
        exCb.Unchecked += (_, _) => { _scanIncludeExamples = false; if (_scanResult is not null) _ = RunDirectoryScanAsync(); };
        checks.Children.Add(codeCb);
        checks.Children.Add(exCb);
        Grid.SetColumn(checks, 1);
        optRow.Children.Add(checks);
        topControls.Children.Add(optRow);

        DockPanel.SetDock(topControls, Dock.Top);
        root.Children.Add(topControls);

        // Footer CTA
        var footerBar = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var chosenCount = _scanResult?.Notes.Count(n => _selectedScannedIds.Contains(n.Id)) ?? 0;
        var chosenKeys = _scanResult?.Notes.Where(n => _selectedScannedIds.Contains(n.Id)).Sum(n => n.Secrets.Count) ?? 0;
        var folderPreview = string.IsNullOrWhiteSpace(_scanFolderName) ? (_scanResult?.FolderName ?? "Scanned Folder") : _scanFolderName.Trim();

        var importBtn = MakePillButton(
            chosenCount > 0 ? $"📥 Load {chosenCount} Cards into '{folderPreview}'" : "Load into Nook",
            p.AccentSoft,
            p.Accent,
            ImportSelectedScannedNotes);
        importBtn.IsEnabled = chosenCount > 0 && !_isScanningDir;
        DockPanel.SetDock(importBtn, Dock.Right);
        footerBar.Children.Add(importBtn);

        footerBar.Children.Add(new TextBlock
        {
            Text = chosenCount > 0
                ? $"Selected {chosenCount} cards ({chosenKeys} keys) · Skips node_modules, .git & build outputs"
                : "100% local scan · Discovers .env, JSON/YAML/TOML/INI/XML configs, API keys & SSH/PEM keys",
            FontSize = 11,
            Foreground = BrushOf(p.SecondaryInk),
            VerticalAlignment = VerticalAlignment.Center
        });
        DockPanel.SetDock(footerBar, Dock.Bottom);
        root.Children.Add(footerBar);

        // Preview Area
        var previewBorder = new Border
        {
            Background = BrushOf(p.SecretRowBackground),
            BorderBrush = BrushOf(p.Border, 0.8),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10)
        };

        if (_isScanningDir)
        {
            previewBorder.Child = new TextBlock
            {
                Text = "Scanning directory for .env configs, API tokens, and private keys…",
                FontSize = 12,
                Foreground = BrushOf(p.SecondaryInk),
                HorizontalAlignment = WpfHorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
        else if (!string.IsNullOrEmpty(_scanError))
        {
            previewBorder.Child = new TextBlock
            {
                Text = $"⚠ {_scanError}",
                FontSize = 12,
                Foreground = WpfBrushes.Crimson,
                HorizontalAlignment = WpfHorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
        else if (_scanResult is { } res)
        {
            if (res.Notes.Count == 0)
            {
                previewBorder.Child = new TextBlock
                {
                    Text = $"No keys, APIs, or .env configs found across {res.ScannedFileCount} scanned files (skipped {res.SkippedDirectoriesCount} build/vendor dirs).",
                    FontSize = 12,
                    Foreground = BrushOf(p.SecondaryInk),
                    TextWrapping = TextWrapping.Wrap,
                    HorizontalAlignment = WpfHorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(16)
                };
            }
            else
            {
                var pDock = new DockPanel();
                var summaryBar = new DockPanel { Background = BrushOf(p.HeaderBackground, 0.7), Margin = new Thickness(0) };
                var toggleAllBtn = MakePillButton(
                    _selectedScannedIds.Count == res.Notes.Count ? "Deselect All" : "Select All",
                    p.IdleCard,
                    p.Accent,
                    () =>
                    {
                        if (_selectedScannedIds.Count == res.Notes.Count) _selectedScannedIds.Clear();
                        else _selectedScannedIds = res.Notes.Select(n => n.Id).ToHashSet();
                        RebuildMainContent();
                    });
                DockPanel.SetDock(toggleAllBtn, Dock.Right);
                summaryBar.Children.Add(toggleAllBtn);
                summaryBar.Children.Add(new TextBlock
                {
                    Text = $"  Scanned {res.ScannedFileCount} files · {res.MatchedFiles.Count} matched · {res.PopulatedSecretCount} keys in {res.Notes.Count} cards",
                    FontSize = 11,
                    Foreground = BrushOf(p.SecondaryInk),
                    VerticalAlignment = VerticalAlignment.Center
                });
                DockPanel.SetDock(summaryBar, Dock.Top);
                pDock.Children.Add(summaryBar);

                var cardsStack = new StackPanel { Margin = new Thickness(8) };
                foreach (var note in res.Notes)
                {
                    var n = note;
                    var isChecked = _selectedScannedIds.Contains(n.Id);
                    var rowBorder = new Border
                    {
                        Background = BrushOf(isChecked ? p.IdleCard : p.WindowBackground),
                        BorderBrush = BrushOf(isChecked ? p.Accent : p.Border, isChecked ? 0.55 : 0.6),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(8, 6, 8, 6),
                        Margin = new Thickness(0, 0, 0, 5)
                    };
                    var rowDock = new DockPanel();
                    var cb = new WpfCheckBox { IsChecked = isChecked, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                    cb.Checked += (_, _) => { _selectedScannedIds.Add(n.Id); RebuildMainContent(); };
                    cb.Unchecked += (_, _) => { _selectedScannedIds.Remove(n.Id); RebuildMainContent(); };
                    DockPanel.SetDock(cb, Dock.Left);
                    rowDock.Children.Add(cb);

                    var countBadge = MakePill($"{n.Secrets.Count} keys", p.AccentSoft, p.Accent, mono: true);
                    countBadge.VerticalAlignment = VerticalAlignment.Center;
                    DockPanel.SetDock(countBadge, Dock.Right);
                    rowDock.Children.Add(countBadge);

                    var info = new StackPanel();
                    var labels = string.Join(" · ", n.Secrets.Take(5).Select(s => s.Label)) + (n.Secrets.Count > 5 ? $" +{n.Secrets.Count - 5}" : "");
                    info.Children.Add(new TextBlock { Text = $"{n.Title}  [{n.Category.DisplayName()}]", FontWeight = FontWeights.SemiBold, FontSize = 12, Foreground = BrushOf(p.PrimaryInk) });
                    info.Children.Add(new TextBlock { Text = labels, FontFamily = MonoFont, FontSize = 10.5, Foreground = BrushOf(p.SecondaryInk), TextTrimming = TextTrimming.CharacterEllipsis });
                    rowDock.Children.Add(info);

                    rowBorder.Child = rowDock;
                    cardsStack.Children.Add(rowBorder);
                }

                pDock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = cardsStack });
                previewBorder.Child = pDock;
            }
        }
        else
        {
            previewBorder.Child = new TextBlock
            {
                Text = "Click '📁 Choose Folder…' to scan any repository or directory.\nAutomatically extracts .env / .env.*, JSON/YAML/TOML/INI/XML configs, GCP service accounts, SSH/PEM keys, and OpenAI / Stripe / GitHub / AWS / Gemini / Slack / DB tokens.",
                FontSize = 11.5,
                Foreground = BrushOf(p.SecondaryInk),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = WpfHorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(24)
            };
        }

        root.Children.Add(previewBorder);
        return new Border { Background = BrushOf(p.WindowBackground), Child = root };
    }

    private UIElement BuildSecretLifecycleOverlay()
    {
        var p = Palette;
        var note = _lifecycleTarget.HasValue ? _notes.FirstOrDefault(n => n.Id == _lifecycleTarget.Value.NoteId) : null;
        var entry = note?.Secrets.FirstOrDefault(s => s.Id == _lifecycleTarget!.Value.SecretId);
        if (note is null || entry is null) { _overlay = OverlayMode.None; return BuildWorkspaceCanvas(); }

        var stack = new StackPanel { Margin = new Thickness(20), MaxWidth = 520 };
        stack.Children.Add(new TextBlock { Text = $"Token Expiry & Rotation History — {entry.Label}", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 0, 0, 10) });

        var presetRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
        foreach (var days in new[] { 7, 30, 60, 90 })
        {
            var d = days;
            presetRow.Children.Add(MakePillButton($"+{d}d Expiry", p.AccentSoft, p.Accent, () =>
            {
                entry.ExpiresAt = DateTimeOffset.UtcNow.AddDays(d);
                FlushSave();
                RebuildMainContent();
            }));
        }
        if (entry.ExpiresAt is not null)
        {
            presetRow.Children.Add(MakePillButton("Clear Expiry", p.IdleCard, p.SecondaryInk, () =>
            {
                entry.ExpiresAt = null;
                FlushSave();
                RebuildMainContent();
            }));
        }
        stack.Children.Add(presetRow);

        stack.Children.Add(new TextBlock { Text = $"Previous Rotated Values ({entry.PreviousValues.Count})", FontWeight = FontWeights.SemiBold, FontSize = 12.5, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 0, 0, 6) });
        if (entry.PreviousValues.Count == 0)
        {
            stack.Children.Add(new TextBlock { Text = "Up to 5 previous values are saved automatically whenever this secret is rotated or edited.", FontSize = 11.5, Foreground = BrushOf(p.SecondaryInk), Margin = new Thickness(0, 0, 0, 14) });
        }
        else
        {
            foreach (var hist in entry.PreviousValues.ToList())
            {
                var hRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var restoreBtn = MakePillButton("Restore", p.AccentSoft, p.PrimaryInk, () =>
                {
                    var cur = entry.Value;
                    entry.Value = hist.Value;
                    entry.RecordRotation(cur);
                    _baselineSecretValues[entry.Id] = entry.Value;
                    FlushSave();
                    _overlay = OverlayMode.None;
                    RebuildAll();
                });
                DockPanel.SetDock(restoreBtn, Dock.Right);
                hRow.Children.Add(restoreBtn);

                var copyBtn = MakePillButton("Copy", p.IdleCard, p.Accent, () => _clipboard.CopySecret(hist.Value, $"{entry.Label} (previous)", _settings.ClipboardClear));
                DockPanel.SetDock(copyBtn, Dock.Right);
                hRow.Children.Add(copyBtn);

                hRow.Children.Add(new TextBlock { Text = $"••••••••  ({hist.RotatedAt.LocalDateTime:g})", FontFamily = MonoFont, FontSize = 11.5, Foreground = BrushOf(p.PrimaryInk), VerticalAlignment = VerticalAlignment.Center });
                stack.Children.Add(hRow);
            }
        }

        stack.Children.Add(MakePillButton("Done", p.AccentSoft, p.Accent, () => { _overlay = OverlayMode.None; RebuildAll(); }));
        return new Border { Background = BrushOf(p.WindowBackground), Child = stack };
    }

    private void OpenEndpointEditor(QuickLaunchItem? existing)
    {
        _editingEndpoint = existing;
        _editingEndpointTitle = existing?.Title ?? string.Empty;
        _editingEndpointAddress = existing?.Address ?? string.Empty;
        _editingEndpointKind = existing?.Kind ?? QuickLaunchKind.Server;
        _editingEndpointColor = existing?.Color;
        _overlay = OverlayMode.EndpointEditor;
        RebuildAll();
    }

    private UIElement BuildEndpointEditorOverlay()
    {
        var p = Palette;
        var existing = _editingEndpoint;
        var stack = new StackPanel { Margin = new Thickness(20), MaxWidth = 480 };
        stack.Children.Add(new TextBlock { Text = existing is null ? "Add Quick Launch Endpoint" : "Edit Quick Launch Endpoint", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 0, 0, 12) });

        var titleBox = new WpfTextBox { Text = _editingEndpointTitle, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 8) };
        titleBox.TextChanged += (_, _) => _editingEndpointTitle = titleBox.Text;
        var addrBox = new WpfTextBox { Text = _editingEndpointAddress, FontFamily = MonoFont, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 8) };
        addrBox.TextChanged += (_, _) => _editingEndpointAddress = addrBox.Text;
        var kindCombo = new WpfComboBox { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var k in Enum.GetValues<QuickLaunchKind>()) kindCombo.Items.Add(k);
        kindCombo.SelectedItem = _editingEndpointKind;
        kindCombo.SelectionChanged += (_, _) => { if (kindCombo.SelectedItem is QuickLaunchKind k) _editingEndpointKind = k; };

        stack.Children.Add(new TextBlock { Text = "Label (e.g. NAS, Proxmox, Cloudflare)", FontSize = 11.5, Foreground = BrushOf(p.SecondaryInk) });
        stack.Children.Add(titleBox);
        stack.Children.Add(new TextBlock { Text = "IP Address, Host:Port, SSH Target, or Domain", FontSize = 11.5, Foreground = BrushOf(p.SecondaryInk) });
        stack.Children.Add(addrBox);
        stack.Children.Add(new TextBlock { Text = "Kind", FontSize = 11.5, Foreground = BrushOf(p.SecondaryInk) });
        stack.Children.Add(kindCombo);

        // Button Color Tag Picker
        var colorHeader = new DockPanel { Margin = new Thickness(0, 2, 0, 5) };
        var selectedColorLabel = new TextBlock
        {
            Text = _editingEndpointColor?.DisplayName() ?? "Theme Default",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushOf(_editingEndpointColor?.VisualStyle().Accent ?? p.Accent)
        };
        DockPanel.SetDock(selectedColorLabel, Dock.Right);
        colorHeader.Children.Add(selectedColorLabel);
        colorHeader.Children.Add(new TextBlock { Text = "Button Color Tag", FontSize = 11.5, Foreground = BrushOf(p.SecondaryInk) });
        stack.Children.Add(colorHeader);

        var swatchRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        void AddColorChip(QuickLaunchColor? option)
        {
            var isSelected = _editingEndpointColor == option;
            var style = option?.VisualStyle();
            var chip = new WpfButton
            {
                Content = (isSelected ? "✓ " : "● ") + (option?.DisplayName() ?? "Theme"),
                Background = BrushOf(style?.Background ?? p.IdleCard),
                Foreground = BrushOf(style?.Ink ?? p.PrimaryInk),
                BorderBrush = BrushOf(isSelected ? (style?.Accent ?? p.Accent) : (style?.Border ?? p.Border)),
                BorderThickness = new Thickness(isSelected ? 1.8 : 1),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 5, 5),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Cursor = WpfCursors.Hand
            };
            chip.Click += (_, _) =>
            {
                _editingEndpointColor = option;
                RebuildMainContent();
            };
            swatchRow.Children.Add(chip);
        }
        AddColorChip(null);
        foreach (var c in Enum.GetValues<QuickLaunchColor>()) AddColorChip(c);
        stack.Children.Add(swatchRow);

        var btns = new StackPanel { Orientation = WpfOrientation.Horizontal };
        btns.Children.Add(MakePillButton("Save Endpoint", p.AccentSoft, p.Accent, () =>
        {
            var addr = addrBox.Text.Trim();
            if (string.IsNullOrEmpty(addr)) return;
            var kind = kindCombo.SelectedItem is QuickLaunchKind k ? k : QuickLaunchKind.Web;
            var item = new QuickLaunchItem
            {
                Id = existing?.Id ?? Guid.NewGuid(),
                Title = string.IsNullOrWhiteSpace(titleBox.Text) ? addr : titleBox.Text.Trim(),
                Address = addr,
                Kind = kind,
                Color = _editingEndpointColor
            };
            if (existing is null)
            {
                _quickLaunchItems.Add(item);
                if (_settings.IsQuickLaunchCollapsed)
                {
                    _settings.IsQuickLaunchCollapsed = false;
                    _settingsStore.Save(_settings);
                }
            }
            else
            {
                var idx = _quickLaunchItems.FindIndex(x => x.Id == existing.Id);
                if (idx >= 0) _quickLaunchItems[idx] = item;
            }
            FlushSave();
            _overlay = OverlayMode.None;
            _ = RefreshEndpointHealthAsync();
            RebuildAll();
        }));

        if (existing is not null)
        {
            btns.Children.Add(MakePillButton("Delete", PastelColor.FromHex(0xFCE0E4), PastelColor.FromHex(0xB82638), () =>
            {
                _quickLaunchItems.RemoveAll(x => x.Id == existing.Id);
                FlushSave();
                _overlay = OverlayMode.None;
                RebuildAll();
            }));
        }
        btns.Children.Add(MakePillButton("Cancel", p.IdleCard, p.SecondaryInk, () => { _overlay = OverlayMode.None; RebuildAll(); }));
        stack.Children.Add(btns);

        return new Border { Background = BrushOf(p.WindowBackground), Child = stack };
    }

    private UIElement BuildConflictRecoveryOverlay()
    {
        var diskSummary = _vaultStore.InspectDiskConflictSummary();
        var activeCount = ActiveNotes.Count;
        var trashedCount = TrashedNotes.Count;
        var secretCount = ActiveNotes.Sum(n => n.Secrets.Count);
        var protectionLabel = _protectionMode == VaultProtectionMode.Passphrase
            ? (_sessionKey?.Header.EffectiveKdf == VaultKdfAlgorithm.Argon2id ? "Master Password (NOOKv3 Argon2id)" : "Master Password (NOOKv2 PBKDF2)")
            : "Device DPAPI (Windows login)";
        var reason = string.Join("\n", new[] { _vaultError, _syncWarning }.Where(s => !string.IsNullOrWhiteSpace(s)));

        return SharedVaultUiBuilders.BuildConflictRecoveryOverlay(
            diskSummary: diskSummary,
            conflictReason: reason,
            memoryActiveNotes: activeCount,
            memoryTrashedNotes: trashedCount,
            memorySecrets: secretCount,
            memoryQuickLaunch: _quickLaunchItems.Count,
            protectionLabel: protectionLabel,
            isReadOnly: false,
            theme: EffectiveTheme,
            p: Palette,
            monoFont: MonoFont,
            onExportRecovery: ExportEncryptedRecoveryCopy,
            onKeepBothAndReload: KeepBothAndReloadDiskVault,
            onKeepEditingInMemory: () =>
            {
                _overlay = OverlayMode.None;
                RebuildAll();
            });
    }

    private UIElement BuildSettingsOverlay()
    {
        var p = Palette;
        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };

        // Top Header + 5 Grouped Settings Tabs
        var headerStack = new StackPanel();
        var headerRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var doneBtn = MakePillButton("Done", p.AccentSoft, p.Accent, () => { _overlay = OverlayMode.None; RebuildAll(); });
        DockPanel.SetDock(doneBtn, Dock.Right);
        headerRow.Children.Add(doneBtn);
        headerRow.Children.Add(new TextBlock { Text = $"Nook Preferences (v{AppSettings.AppVersion} · Windows)", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.PrimaryInk), VerticalAlignment = VerticalAlignment.Center });
        headerStack.Children.Add(headerRow);

        var tabDefs = new (SettingsTab Tab, string Label)[]
        {
            (SettingsTab.General, "General"),
            (SettingsTab.Appearance, "Appearance"),
            (SettingsTab.Security, "Security"),
            (SettingsTab.BackupRecovery, "Backup & Recovery"),
            (SettingsTab.Advanced, "Advanced")
        };
        var tabBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var (tab, label) in tabDefs)
        {
            var t = tab;
            var active = _settingsTab == t;
            var btn = MakePillButton(
                label,
                active ? p.Accent : p.IdleCard,
                active ? SharedVaultUiBuilders.AccentForegroundFor(EffectiveTheme, p) : p.PrimaryInk,
                () =>
                {
                    _settingsTab = t;
                    RebuildMainContent();
                });
            if (active) btn.BorderBrush = BrushOf(p.Accent);
            btn.Padding = new Thickness(11, 5, 11, 5);
            tabBar.Children.Add(btn);
        }
        headerStack.Children.Add(tabBar);
        headerStack.Children.Add(new Border { Height = 1, Background = BrushOf(p.Border, 0.55), Margin = new Thickness(0, 0, 0, 10) });
        DockPanel.SetDock(headerStack, Dock.Top);
        root.Children.Add(headerStack);

        var stack = new StackPanel { Margin = new Thickness(2, 0, 8, 12) };

        if (_settingsTab == SettingsTab.General)
        {
            stack.Children.Add(new TextBlock { Text = "Global Summon Hotkey", FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 0, 0, 6) });
            var hkRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            hkRow.Children.Add(MakePillButton(
                _isRecordingHotKey ? "Press modifier + key…" : $"Global Shortcut: {_settings.SummonShortcut.DisplayString} (Click to Record)",
                p.AccentSoft,
                p.Accent,
                () => { _isRecordingHotKey = !_isRecordingHotKey; RebuildMainContent(); }));
            hkRow.Children.Add(MakePillButton("Preset: Alt+Space", p.IdleCard, p.PrimaryInk, () => ApplyShortcut(new WinHotKeyShortcut(0x20, WinHotKeyModifiers.Alt))));
            hkRow.Children.Add(MakePillButton("Preset: Ctrl+Shift+Space", p.IdleCard, p.PrimaryInk, () => ApplyShortcut(new WinHotKeyShortcut(0x20, WinHotKeyModifiers.Control | WinHotKeyModifiers.Shift))));
            stack.Children.Add(hkRow);
            if (!string.IsNullOrEmpty(_hotKeyError))
            {
                stack.Children.Add(new TextBlock { Text = _hotKeyError, Foreground = WpfBrushes.Crimson, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 8) });
            }

            stack.Children.Add(new TextBlock { Text = "Window & Quick-Paste Behavior", FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 6, 0, 6) });
            AddToggle(stack, "Quick-Paste on Enter (copies matched secret / 2FA code & restores previous app)", _settings.QuickPasteAutoDismiss, v => { _settings.QuickPasteAutoDismiss = v; _settingsStore.Save(_settings); });
            AddToggle(stack, "Launch Nook in System Tray at Windows Startup", Win32Interop.IsLaunchAtStartupEnabled(), v => { Win32Interop.SetLaunchAtStartup(v, out _); });
            AddToggle(stack, "Hide automatically when clicking outside", _settings.HideOnOutsideClick, v => { _settings.HideOnOutsideClick = v; _settingsStore.Save(_settings); });
            AddToggle(stack, "Collapse Quick Launch bar at bottom of workspace", _settings.IsQuickLaunchCollapsed, v => { _settings.IsQuickLaunchCollapsed = v; _settingsStore.Save(_settings); RebuildQuickLaunchBar(); RebuildFooter(); });
        }
        else if (_settingsTab == SettingsTab.Appearance)
        {
            stack.Children.Add(new TextBlock { Text = "Pastel Theme (Light & Dark · WCAG AA Verified)", FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 0, 0, 6) });
            AddToggle(stack, "Follow Windows Light / Dark appearance automatically", _settings.FollowSystemAppearance, v =>
            {
                _settings.FollowSystemAppearance = v;
                _settingsStore.Save(_settings);
                RebuildAll();
            });

            stack.Children.Add(new TextBlock { Text = "Light Pastels", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.SecondaryInk), Margin = new Thickness(0, 6, 0, 4) });
            var lightRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var t in PastelThemeExtensions.LightThemes)
            {
                var theme = t;
                var active = EffectiveTheme == theme;
                lightRow.Children.Add(MakePillButton(
                    theme.DisplayName(),
                    active ? p.SelectedCard : p.IdleCard,
                    active ? p.Accent : p.PrimaryInk,
                    () => ApplyThemeSelection(theme)));
            }
            stack.Children.Add(lightRow);

            stack.Children.Add(new TextBlock { Text = "Dark Pastels", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.SecondaryInk), Margin = new Thickness(0, 2, 0, 4) });
            var darkRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            foreach (var t in PastelThemeExtensions.DarkThemes)
            {
                var theme = t;
                var active = EffectiveTheme == theme;
                darkRow.Children.Add(MakePillButton(
                    "🌙 " + theme.DisplayName(),
                    active ? p.SelectedCard : p.IdleCard,
                    active ? p.Accent : p.PrimaryInk,
                    () => ApplyThemeSelection(theme)));
            }
            stack.Children.Add(darkRow);
        }
        else if (_settingsTab == SettingsTab.Security)
        {
            stack.Children.Add(new TextBlock { Text = "Screen Privacy, Biometrics & Auto-Lock", FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 0, 0, 6) });
            AddToggle(stack, "Hide window from Zoom / Teams / OBS screen capture (WDA_EXCLUDEFROMCAPTURE)", _settings.HideFromScreenShare, v =>
            {
                _settings.HideFromScreenShare = v;
                _settingsStore.Save(_settings);
                Win32Interop.ApplyScreenCaptureProtection(_hwnd, v);
            });

            var helloStatus = WindowsHelloService.CheckAvailability();
            var helloLabel = _protectionMode == VaultProtectionMode.Keychain
                ? $"Require Windows Hello / Windows Security to unlock ({helloStatus.DisplayLabel})"
                : "Require Windows Hello / Windows Security to unlock (applies to Device DPAPI vaults only)";
            var helloCb = new WpfCheckBox
            {
                Content = helloLabel,
                IsChecked = _settings.RequireBiometricUnlock,
                IsEnabled = helloStatus.IsAvailable || _settings.RequireBiometricUnlock,
                Foreground = BrushOf(p.PrimaryInk),
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 3)
            };
            helloCb.Checked += (_, _) => { _settings.RequireBiometricUnlock = true; _settingsStore.Save(_settings); RebuildMainContent(); };
            helloCb.Unchecked += (_, _) => { _settings.RequireBiometricUnlock = false; _settingsStore.Save(_settings); RebuildMainContent(); };
            stack.Children.Add(helloCb);
            stack.Children.Add(new TextBlock
            {
                Text = _protectionMode == VaultProtectionMode.Keychain
                    ? $"{helloStatus.Detail} For Zero-Key protection against offline disk theft, enable a Master Password below."
                    : "Active vault uses Zero-Key Master Password encryption; Windows Hello cannot replace your Master Password because the key is derived directly from your password.",
                FontSize = 11,
                Foreground = BrushOf(p.SecondaryInk),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(18, 0, 0, 8)
            });

            stack.Children.Add(SharedVaultUiBuilders.BuildSecurityDurationControls(p, _settings, () => _settingsStore.Save(_settings), canEdit: true));

            // Master Password Zero-Key Theft Protection (NOOKv3 Argon2id + Optional Keyfile 2FA)
            VaultEnvelopeHeader? currentHdr = _sessionKey?.Header;
            if (currentHdr is null)
            {
                try { currentHdr = _vaultStore.InspectCurrentHeader(); }
                catch (Exception ex) { _vaultError = $"Could not inspect the vault: {ex.Message}"; }
            }
            var kdfLabel = currentHdr?.EffectiveKdf == VaultKdfAlgorithm.Argon2id ? "NOOKv3 Argon2id (memory-hard)" : "NOOKv2 PBKDF2-SHA256";
            stack.Children.Add(new TextBlock
            {
                Text = _protectionMode == VaultProtectionMode.Passphrase
                    ? $"Encryption: AES-256-GCM + {kdfLabel} · Keyfile 2FA: {(currentHdr?.IsKeyfileRequired == true ? "Enabled" : "Off")}"
                    : "Encryption: AES-256-GCM + Windows DPAPI (bound to this Windows login)",
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5,
                Foreground = BrushOf(p.PrimaryInk),
                Margin = new Thickness(0, 8, 0, 6)
            });
            var masterPwBox = new PasswordBox { Width = 260, Padding = new Thickness(6, 4, 6, 4), HorizontalAlignment = WpfHorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 3) };
            var strengthText = new TextBlock { Text = "Strength: Enter at least 12 characters or a 4-word passphrase", FontSize = 10.5, Foreground = BrushOf(p.SecondaryInk), Margin = new Thickness(0, 0, 0, 6) };
            masterPwBox.PasswordChanged += (_, _) =>
            {
                var eval = PasswordStrengthMeter.Evaluate(masterPwBox.Password);
                strengthText.Text = $"Strength: {eval.Level.Label()} — {eval.Feedback}";
            };
            stack.Children.Add(masterPwBox);
            stack.Children.Add(strengthText);
            var encBtns = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            encBtns.Children.Add(MakePillButton("🔑 Create Keyfile 2FA…", p.IdleCard, p.PrimaryInk, GenerateDesktopKeyfile));
            encBtns.Children.Add(MakePillButton(_selectedKeyfilePath is null ? "📎 Attach Keyfile…" : $"✓ {Path.GetFileName(_selectedKeyfilePath)}", p.IdleCard, p.PrimaryInk, PickDesktopKeyfile));
            encBtns.Children.Add(MakePillButton("Set / Upgrade NOOKv3 Argon2id", p.AccentSoft, p.Accent, () =>
            {
                if (masterPwBox.Password.Trim().Length < 6) { _vaultError = "Master password must be at least 6 characters."; RebuildRecoveryBanner(); RebuildFooter(); return; }
                try
                {
                    var document = CurrentVaultDocument();
                    EnsureSyncSafeBeforeWrite(document);
                    var newSession = _vaultStore.EnablePassphraseProtection(masterPwBox.Password, document, kdf: VaultKdfAlgorithm.Argon2id, keyfileBytes: _selectedKeyfileBytes ?? ReadOnlySpan<byte>.Empty);
                    _sessionKey?.Dispose();
                    _sessionKey = newSession;
                    _protectionMode = VaultProtectionMode.Passphrase;
                    _syncGuard.RecordKnownDiskState(_vaultStore.VaultPath);
                    _hasUnsavedEdits = false;
                    _vaultError = null;
                    _syncWarning = InspectSyncWarning(_vaultStore, _syncGuard);
                    _smartBanner = "Re-encrypted vault with NOOKv3 Argon2id";
                    RebuildAll();
                }
                catch (Exception ex) { _vaultError = $"Could not change vault protection: {ex.Message} Keep Nook open and preserve all vault files."; RebuildRecoveryBanner(); RebuildFooter(); }
            }));
            if (_protectionMode == VaultProtectionMode.Passphrase)
            {
                encBtns.Children.Add(MakePillButton("Switch Back to Windows DPAPI", p.IdleCard, p.SecondaryInk, () =>
                {
                    try
                    {
                        var document = CurrentVaultDocument();
                        EnsureSyncSafeBeforeWrite(document);
                        _vaultStore.DisablePassphraseProtection(document);
                        _sessionKey?.Dispose();
                        _sessionKey = null;
                        _protectionMode = VaultProtectionMode.Keychain;
                        _syncGuard.RecordKnownDiskState(_vaultStore.VaultPath);
                        _hasUnsavedEdits = false;
                        _vaultError = null;
                        _syncWarning = InspectSyncWarning(_vaultStore, _syncGuard);
                        RebuildAll();
                    }
                    catch (Exception ex) { _vaultError = $"Could not change vault protection: {ex.Message} Keep Nook open and preserve all vault files."; RebuildRecoveryBanner(); RebuildFooter(); }
                }));
            }
            stack.Children.Add(encBtns);
        }
        else if (_settingsTab == SettingsTab.BackupRecovery)
        {
            stack.Children.Add(new TextBlock { Text = "Cross-Platform Encrypted Backup (.nookbackup) & Real Restore Test", FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 0, 0, 6) });
            stack.Children.Add(SharedVaultUiBuilders.BuildBackupVerificationStatusCard(
                _settings.BackupVerification,
                _lastBackupVerification,
                _lastBackupVerificationError,
                p,
                UiFont,
                MonoFont));

            stack.Children.Add(new TextBlock { Text = "Backup Password (used for Export, Verify, Merge, Restore & Travel Vault):", FontSize = 11.5, Foreground = BrushOf(p.SecondaryInk), Margin = new Thickness(0, 0, 0, 4) });
            var backupPw = new PasswordBox { Width = 260, Padding = new Thickness(6, 4, 6, 4), HorizontalAlignment = WpfHorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
            stack.Children.Add(backupPw);

            var bkBtns = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            bkBtns.Children.Add(MakePillButton("Export .nookbackup…", p.AccentSoft, p.Accent, () => ExportBackupDialog(backupPw.Password)));
            bkBtns.Children.Add(SharedVaultUiBuilders.MakeProminentNoteButton("✓ Verify Backup…", EffectiveTheme, p, () => VerifyBackupDialog(backupPw.Password), true, "Decrypt and verify a .nookbackup file in memory without modifying your live vault"));
            bkBtns.Children.Add(MakePillButton("Merge .nookbackup…", p.IdleCard, p.PrimaryInk, () => ImportBackupDialog(backupPw.Password, replace: false)));
            bkBtns.Children.Add(MakePillButton("Restore & Replace…", p.IdleCard, p.SecondaryInk, () => ImportBackupDialog(backupPw.Password, replace: true)));
            bkBtns.Children.Add(MakePillButton("🖨 Emergency Recovery Sheet (HTML + QR)…", p.AccentSoft, p.Accent, PromptEmergencyRecoverySheet));
            stack.Children.Add(bkBtns);

            // Travel Vault Filtered Export
            var allFolders = AllFolderNames;
            stack.Children.Add(new TextBlock { Text = "🧳 Travel Vault Export (selected folders only)", FontWeight = FontWeights.SemiBold, FontSize = 12.5, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 2, 0, 4) });
            if (allFolders.Count == 0)
            {
                stack.Children.Add(new TextBlock { Text = "Create or import folders first to export a filtered Travel Vault.", FontSize = 11.5, Foreground = BrushOf(p.SecondaryInk) });
            }
            else
            {
                var fWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
                foreach (var f in allFolders)
                {
                    var fname = f;
                    var cb = new WpfCheckBox { Content = fname, IsChecked = _travelSelectedFolders.Contains(fname), Foreground = BrushOf(p.PrimaryInk), FontSize = 11.5, Margin = new Thickness(0, 0, 10, 4) };
                    cb.Checked += (_, _) => _travelSelectedFolders.Add(fname);
                    cb.Unchecked += (_, _) => _travelSelectedFolders.Remove(fname);
                    fWrap.Children.Add(cb);
                }
                stack.Children.Add(fWrap);
                var incQlCb = new WpfCheckBox { Content = "Include Quick Launch dock items", IsChecked = _travelIncludeQuickLaunch, Foreground = BrushOf(p.SecondaryInk), FontSize = 11.5, Margin = new Thickness(0, 0, 0, 6) };
                incQlCb.Checked += (_, _) => _travelIncludeQuickLaunch = true;
                incQlCb.Unchecked += (_, _) => _travelIncludeQuickLaunch = false;
                stack.Children.Add(incQlCb);
                stack.Children.Add(MakePillButton("🧳 Export Travel vault.nook…", p.AccentSoft, p.Accent, () =>
                {
                    if (backupPw.Password.Trim().Length < 6) { _vaultError = "Enter a Travel Password (min 6 chars) in the backup box above."; RebuildRecoveryBanner(); RebuildFooter(); return; }
                    if (_travelSelectedFolders.Count == 0) { _vaultError = "Select at least one folder for the Travel Vault."; RebuildRecoveryBanner(); RebuildFooter(); return; }
                    var dlg = new Microsoft.Win32.SaveFileDialog { Title = "Export Travel Vault", FileName = "travel-vault.nook", Filter = "Nook Vault (*.nook)|*.nook" };
                    _isPresentingDialog = true;
                    var ok = dlg.ShowDialog(this) == true;
                    _isPresentingDialog = false;
                    if (!ok) return;
                    var bytes = _vaultStore.ExportTravelVault(CurrentVaultDocument(), _travelSelectedFolders, backupPw.Password, includeQuickLaunch: _travelIncludeQuickLaunch);
                    File.WriteAllBytes(dlg.FileName, bytes);
                    _smartBanner = $"🧳 Exported Travel Vault ({_travelSelectedFolders.Count} folder(s))";
                    RebuildFooter();
                }));
            }
        }
        else // Advanced
        {
            var activeProfile = _settings.EnsureActiveProfile();
            stack.Children.Add(new TextBlock { Text = "Vault Diagnostics & Developer Tools", FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 0, 0, 6) });
            stack.Children.Add(new TextBlock { Text = $"Active Vault: {activeProfile.Icon} {activeProfile.Name} ({_settings.VaultProfiles.Count} configured)", FontSize = 12, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 0, 0, 3) });
            stack.Children.Add(new TextBlock { Text = $"Vault Path: {_vaultStore.VaultPath}", FontFamily = MonoFont, FontSize = 11, Foreground = BrushOf(p.SecondaryInk), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            stack.Children.Add(new TextBlock { Text = "CLI Runner: nook-cli.exe env <folder> -- <command>", FontFamily = MonoFont, FontSize = 11, Foreground = BrushOf(p.SecondaryInk), Margin = new Thickness(0, 0, 0, 4) });
            var integ = _settings.Integrations;
            stack.Children.Add(new TextBlock
            {
                Text = $"Integrations (Opt-In): MCP {(integ.AllowMcpServer ? "ON" : "Off")} · Proxy {(integ.AllowCredentialProxy ? "ON" : "Off")} ({integ.PinnedProxyHosts.Count} host(s)) · Cloud Bridges {(integ.AllowCloudBridges ? "ON" : "Off")} ({integ.CloudTargets.Count} target(s))",
                FontFamily = MonoFont,
                FontSize = 10.8,
                Foreground = BrushOf(p.SecondaryInk),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });

            var advBtns = new WrapPanel();
            advBtns.Children.Add(MakePillButton("🔌 Integrations & Bridges…", p.AccentSoft, p.Accent, () => OpenIntegrationsOverlay(IntegrationsTab.AiAgentsMcp)));
            advBtns.Children.Add(MakePillButton("🔑 Generate Ed25519 SSH Keypair", p.IdleCard, p.PrimaryInk, () => GenerateSshKeyNote(null)));
            advBtns.Children.Add(MakePillButton("🛡 Open Security Health Dashboard", p.IdleCard, p.PrimaryInk, () => { _overlay = OverlayMode.SecurityHealth; RebuildAll(); }));
            advBtns.Children.Add(MakePillButton("Export Encrypted Recovery Copy…", p.IdleCard, p.PrimaryInk, ExportEncryptedRecoveryCopy));
            stack.Children.Add(advBtns);
        }

        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = stack });
        return new Border
        {
            Background = BrushOf(p.WindowBackground),
            Child = root
        };
    }

    private void VerifyBackupDialog(string password)
    {
        var pw = password;
        if (string.IsNullOrEmpty(pw))
        {
            _isPresentingDialog = true;
            pw = WindowsPromptHelper.PromptPassword(
                this,
                "Verify Encrypted Backup",
                "Enter the password used to encrypt the .nookbackup file (decrypted in memory only; your live vault is not changed):",
                minLength: 1) ?? string.Empty;
            _isPresentingDialog = false;
            if (string.IsNullOrEmpty(pw)) return;
        }

        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose Encrypted Backup to Verify",
            Filter = "Nook Encrypted Backup (*.nookbackup;*.nook)|*.nookbackup;*.nook|All Files (*.*)|*.*"
        };
        _isPresentingDialog = true;
        var ok = dlg.ShowDialog(this) == true;
        _isPresentingDialog = false;
        if (!ok) return;

        try
        {
            var bytes = File.ReadAllBytes(dlg.FileName);
            var verified = _vaultStore.VerifyEncryptedBackup(bytes, pw, _selectedKeyfileBytes ?? ReadOnlySpan<byte>.Empty);
            _lastBackupVerification = verified;
            _lastBackupVerificationError = null;
            _settings.BackupVerification = BackupVerificationState.RestoreTested;
            _settingsStore.Save(_settings);
            _smartBanner = $"Verified backup: {verified.ActiveNoteCount} active note(s), {verified.SecretCount} secret(s) ({verified.KdfName})";
            RebuildAll();
        }
        catch (Exception ex)
        {
            _lastBackupVerification = null;
            _lastBackupVerificationError = ex.Message;
            RebuildAll();
        }
    }

    private void PickDesktopKeyfile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Select 2FA Keyfile (.nookkey or any file)", Filter = "Nook Keyfile (*.nookkey)|*.nookkey|All Files (*.*)|*.*" };
        _isPresentingDialog = true;
        var ok = dlg.ShowDialog(this) == true;
        _isPresentingDialog = false;
        if (!ok) return;
        try
        {
            _selectedKeyfileBytes = File.ReadAllBytes(dlg.FileName);
            _selectedKeyfilePath = dlg.FileName;
            RebuildMainContent();
        }
        catch (Exception ex) { _vaultError = ex.Message; RebuildFooter(); }
    }

    private void GenerateDesktopKeyfile()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = "Save New 2FA Keyfile", FileName = "nook-2fa.nookkey", Filter = "Nook Keyfile (*.nookkey)|*.nookkey" };
        _isPresentingDialog = true;
        var ok = dlg.ShowDialog(this) == true;
        _isPresentingDialog = false;
        if (!ok) return;
        try
        {
            var bytes = new VaultCrypto().GenerateKeyfileBytes();
            File.WriteAllBytes(dlg.FileName, bytes);
            _selectedKeyfileBytes = bytes;
            _selectedKeyfilePath = dlg.FileName;
            _smartBanner = $"Created 2FA Keyfile: {Path.GetFileName(dlg.FileName)}";
            RebuildMainContent();
        }
        catch (Exception ex) { _vaultError = ex.Message; RebuildFooter(); }
    }

    private void ImportQr2FaIntoNote(NoteItem note)
    {
        var decoded = WindowsQrTotpImporter.DecodeFromClipboard() ?? WindowsQrTotpImporter.DecodeFromPrimaryScreen();
        if (decoded is null)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Select 2FA QR Code Screenshot", Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp" };
            _isPresentingDialog = true;
            var ok = dlg.ShowDialog(this) == true;
            _isPresentingDialog = false;
            if (ok) decoded = WindowsQrTotpImporter.DecodeFromFile(dlg.FileName);
        }
        if (string.IsNullOrWhiteSpace(decoded)) { _vaultError = "No QR code found in clipboard, screen, or selected image."; RebuildFooter(); return; }
        var entry = new SecretEntry { Label = "2FA (TOTP)", Value = decoded.Trim(), IsMaskedByDefault = true };
        if (TotpGenerator.ConfigurationFor(entry) is null) { _vaultError = "Decoded QR is not a valid otpauth://totp or Base32 seed."; RebuildFooter(); return; }
        note.Secrets.Add(entry);
        note.UpdatedAt = DateTimeOffset.UtcNow;
        _smartBanner = "📷 Imported 2FA (TOTP) from QR code!";
        FlushSave();
        RebuildAll();
    }

    private UIElement BuildSecurityHealthOverlay()
    {
        var p = Palette;
        var report = VaultHealthAuditor.Audit(_notes, _sessionKey?.Header ?? _vaultStore.InspectCurrentHeader());
        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var done = MakePillButton("Done", p.AccentSoft, p.Accent, () => { _overlay = OverlayMode.None; RebuildAll(); });
        DockPanel.SetDock(done, Dock.Right);
        header.Children.Add(done);
        var scoreColor = report.Score >= 85 ? PastelColor.FromHex(0x1E7B48)
            : report.Score >= 60 ? PastelColor.FromHex(0xB76E16)
            : PastelColor.FromHex(0xB82638);
        var titleStack = new StackPanel();
        titleStack.Children.Add(new TextBlock { Text = $"🛡 Vault Security Health — {report.Score}/100", FontSize = 15.5, FontWeight = FontWeights.Bold, Foreground = BrushOf(scoreColor) });
        titleStack.Children.Add(new TextBlock { Text = $"{report.KdfSummary}  ·  Keyfile 2FA: {(report.KeyfileEnabled ? "Enabled" : "Off")}  ·  {report.TotalSecrets} secrets across {report.TotalNotes} notes", FontSize = 11.2, Foreground = BrushOf(p.SecondaryInk) });
        header.Children.Add(titleStack);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var statsRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        statsRow.Children.Add(MakePill($"Expired: {report.ExpiredCount}", report.ExpiredCount > 0 ? PastelColor.FromHex(0xFCE0E4) : p.IdleCard, report.ExpiredCount > 0 ? PastelColor.FromHex(0xB82638) : p.SecondaryInk, mono: true));
        statsRow.Children.Add(MakePill($"Expiring ≤14d: {report.ExpiringSoonCount}", report.ExpiringSoonCount > 0 ? PastelColor.FromHex(0xFDEFD4) : p.IdleCard, report.ExpiringSoonCount > 0 ? PastelColor.FromHex(0xA86012) : p.SecondaryInk, mono: true));
        statsRow.Children.Add(MakePill($"Reused: {report.ReusedCount}", report.ReusedCount > 0 ? PastelColor.FromHex(0xEFE0FA) : p.IdleCard, report.ReusedCount > 0 ? PastelColor.FromHex(0x7A37A8) : p.SecondaryInk, mono: true));
        statsRow.Children.Add(MakePill($"Weak: {report.WeakCount}", report.WeakCount > 0 ? PastelColor.FromHex(0xFEEBD9) : p.IdleCard, report.WeakCount > 0 ? PastelColor.FromHex(0xA84C12) : p.SecondaryInk, mono: true));
        statsRow.Children.Add(MakePill($"Logins w/o 2FA: {report.LoginsWithout2FACount}", p.IdleCard, p.SecondaryInk, mono: true));
        statsRow.Children.Add(MakePillButton(
            _isCheckingBreaches ? "Checking…" : "📡 Breach Check (k-Anon)",
            p.AccentSoft,
            p.Accent,
            () => _ = RunBreachCheckAsync()));
        DockPanel.SetDock(statsRow, Dock.Top);
        root.Children.Add(statsRow);

        var listStack = new StackPanel { Margin = new Thickness(4) };
        if (!string.IsNullOrEmpty(_breachError))
        {
            listStack.Children.Add(new TextBlock { Text = _breachError, Foreground = WpfBrushes.Crimson, FontSize = 11.5, Margin = new Thickness(4, 0, 4, 8) });
        }
        foreach (var b in _breachFindings)
        {
            var breach = b;
            var bDock = new DockPanel();
            var rot = MakePillButton("Rotate →", PastelColor.FromHex(0xFCE0E4), PastelColor.FromHex(0xB82638), () =>
            {
                _selectedNoteId = breach.NoteId;
                _overlay = OverlayMode.None;
                RebuildAll();
            });
            DockPanel.SetDock(rot, Dock.Right);
            bDock.Children.Add(rot);
            bDock.Children.Add(new TextBlock
            {
                Text = $"⚠ BREACHED ({breach.BreachCount:N0}×): {breach.NoteTitle} · {breach.SecretLabel}",
                FontWeight = FontWeights.SemiBold,
                FontSize = 11.5,
                Foreground = BrushOf(PastelColor.FromHex(0xB82638)),
                VerticalAlignment = VerticalAlignment.Center
            });
            listStack.Children.Add(new Border
            {
                Background = BrushOf(PastelColor.FromHex(0xFFF0F2)),
                BorderBrush = BrushOf(PastelColor.FromHex(0xE89AA6)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 6),
                Child = bDock
            });
        }
        if (report.Findings.Count == 0)
        {
            listStack.Children.Add(new TextBlock { Text = "✓ No expired tokens, reused passwords, or weak secrets found.", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.Accent), Margin = new Thickness(8, 24, 8, 8) });
        }
        else
        {
            foreach (var f in report.Findings)
            {
                var finding = f;
                var rowBg = finding.Severity == VaultHealthSeverity.Critical ? PastelColor.FromHex(0xFFF0F2)
                    : finding.Severity == VaultHealthSeverity.Warning ? PastelColor.FromHex(0xFFF8EC)
                    : p.IdleCard;
                var badgeFg = finding.Severity == VaultHealthSeverity.Critical ? PastelColor.FromHex(0xB82638)
                    : finding.Severity == VaultHealthSeverity.Warning ? PastelColor.FromHex(0xA86012)
                    : p.Accent;

                var row = new DockPanel();
                if (finding.NoteId is { } targetNoteId)
                {
                    var jumpBtn = MakePillButton("Open →", p.AccentSoft, p.Accent, () =>
                    {
                        _selectedNoteId = targetNoteId;
                        _overlay = OverlayMode.None;
                        RebuildAll();
                    });
                    DockPanel.SetDock(jumpBtn, Dock.Right);
                    row.Children.Add(jumpBtn);
                }

                var info = new StackPanel();
                info.Children.Add(new TextBlock { Text = $"{finding.NoteTitle}{(finding.SecretLabel is not null ? $" · {finding.SecretLabel}" : "")}", FontWeight = FontWeights.SemiBold, FontSize = 12, Foreground = BrushOf(badgeFg) });
                info.Children.Add(new TextBlock { Text = finding.Message, FontSize = 11.2, Foreground = BrushOf(p.SecondaryInk), TextWrapping = TextWrapping.Wrap });
                row.Children.Add(info);

                listStack.Children.Add(new Border
                {
                    Background = BrushOf(rowBg),
                    BorderBrush = BrushOf(p.Border, 0.7),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 6),
                    Child = row
                });
            }
        }

        root.Children.Add(new Border
        {
            Background = BrushOf(p.SecretRowBackground),
            BorderBrush = BrushOf(p.Border, 0.8),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = listStack }
        });
        return new Border { Background = BrushOf(p.WindowBackground), Child = root };
    }

    private void HandleHotKeyRecordingKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;

        var mods = WinHotKeyModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= WinHotKeyModifiers.Control;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= WinHotKeyModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= WinHotKeyModifiers.Shift;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= WinHotKeyModifiers.Win;
        if (mods == WinHotKeyModifiers.None) return;

        var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        _isRecordingHotKey = false;
        ApplyShortcut(new WinHotKeyShortcut(vk, mods));
    }

    private void ApplyShortcut(WinHotKeyShortcut shortcut)
    {
        if (Win32Interop.TryRegisterShortcut(_hwnd, shortcut, out _hotKeyError))
        {
            _settings.SummonShortcut = shortcut;
            _settingsStore.Save(_settings);
            if (_trayIcon is not null) _trayIcon.Text = $"Nook ({shortcut.DisplayString})";
        }
        else
        {
            Win32Interop.TryRegisterShortcut(_hwnd, _settings.SummonShortcut, out _);
        }
        RebuildAll();
    }

    private void ExportBackupDialog(string password)
    {
        if (password.Trim().Length < 6) { _vaultError = "Enter a backup password (min 6 chars) first."; RebuildFooter(); return; }
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export Encrypted Nook Backup",
            FileName = $"nook-vault-{DateTime.Now:yyyy-MM-dd}.nookbackup",
            Filter = "Nook Encrypted Backup (*.nookbackup)|*.nookbackup"
        };
        _isPresentingDialog = true;
        var ok = dlg.ShowDialog(this) == true;
        _isPresentingDialog = false;
        if (!ok) return;

        try
        {
            FlushSave();
            var bytes = _vaultStore.ExportEncryptedBackup(CurrentVaultDocument(), password, kdf: VaultKdfAlgorithm.Argon2id);
            File.WriteAllBytes(dlg.FileName, bytes);
            _settings.BackupVerification = BackupVerificationState.CreatedNotTested;
            _settingsStore.Save(_settings);
            _lastBackupVerification = null;
            _lastBackupVerificationError = null;
            _smartBanner = $"Exported {Path.GetFileName(dlg.FileName)} — run Verify Backup to test restore";
            RebuildAll();
        }
        catch (Exception ex) { _vaultError = ex.Message; RebuildRecoveryBanner(); RebuildFooter(); }
    }

    private void ImportBackupDialog(string password, bool replace)
    {
        if (password.Trim().Length < 6) { _vaultError = "Enter the backup password first."; RebuildFooter(); return; }
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import Encrypted Nook Backup",
            Filter = "Nook Encrypted Backup (*.nookbackup;*.nook)|*.nookbackup;*.nook|All Files (*.*)|*.*"
        };
        _isPresentingDialog = true;
        var ok = dlg.ShowDialog(this) == true;
        _isPresentingDialog = false;
        if (!ok) return;

        try
        {
            var bytes = File.ReadAllBytes(dlg.FileName);
            var imported = _vaultStore.ImportEncryptedBackup(bytes, password);
            if (replace)
            {
                _notes = imported.Notes;
                _quickLaunchItems = imported.QuickLaunchItems;
                _purgedNoteIds.Clear();
                _purgedNoteIds.AddRange(imported.PurgedNoteIds);
                _smartBanner = $"Restored {_notes.Count} notes";
            }
            else
            {
                var merged = VaultStore.MergeBackup(CurrentVaultDocument(), imported);
                _notes = merged.Document.Notes;
                _quickLaunchItems = merged.Document.QuickLaunchItems;
                _purgedNoteIds.Clear();
                _purgedNoteIds.AddRange(merged.Document.PurgedNoteIds);
                _smartBanner = $"Merged {merged.AddedNotes} new, {merged.UpdatedNotes} updated notes";
            }
            _selectedNoteId ??= FilteredNotes.FirstOrDefault()?.Id;
            CaptureSecretBaselines();
            FlushSave();
            _overlay = OverlayMode.None;
            _ = RefreshEndpointHealthAsync();
            RebuildAll();
        }
        catch (Exception ex) { _vaultError = ex.Message; RebuildFooter(); }
    }

    private async Task RunBreachCheckAsync()
    {
        if (_isCheckingBreaches) return;
        _isCheckingBreaches = true;
        _breachError = null;
        RebuildMainContent();
        try
        {
            _breachFindings = await DevCryptoToolkit.CheckVaultBreachesAsync(ActiveNotes);
            if (_breachFindings.Count == 0) _smartBanner = "✓ k-Anonymity breach check: 0 breached passwords found";
        }
        catch (Exception ex) { _breachError = $"Breach check failed: {ex.Message}"; }
        finally
        {
            _isCheckingBreaches = false;
            RebuildAll();
        }
    }

    private UIElement BuildExternalVaultImportTab() =>
        SharedVaultUiBuilders.BuildExternalVaultImportTab(
            Palette,
            isReadOnly: false,
            _importFolderOverride,
            _importStatus,
            val => _importFolderOverride = val,
            () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Select Password Manager Export", Filter = "Password Exports (*.json;*.csv;*.xml;*.1pux)|*.json;*.csv;*.xml;*.1pux|All Files (*.*)|*.*" };
                _isPresentingDialog = true;
                var ok = dlg.ShowDialog(this) == true;
                _isPresentingDialog = false;
                if (!ok) return;
                try
                {
                    var res = VaultImporter.ImportFile(dlg.FileName, string.IsNullOrWhiteSpace(_importFolderOverride) ? null : _importFolderOverride.Trim(), ActiveNotes);
                    if (res.Notes.Count > 0)
                    {
                        _notes.InsertRange(0, res.Notes);
                        _selectedNoteId = res.Notes[0].Id;
                        CaptureSecretBaselines();
                        FlushSave();
                        _overlay = OverlayMode.None;
                    }
                    _importStatus = $"Detected {res.DetectedFormat.DisplayName()}: imported {res.Notes.Count}, skipped {res.SkippedDuplicates} duplicate(s).";
                    _smartBanner = _importStatus;
                    RebuildAll();
                }
                catch (Exception ex) { _importStatus = $"Error: {ex.Message}"; RebuildMainContent(); }
            },
            () => GenerateSshKeyNote(string.IsNullOrWhiteSpace(_importFolderOverride) ? null : _importFolderOverride.Trim()));

    private UIElement BuildDotEnvDiffTab()
    {
        var folders = ActiveNotes.Select(n => n.NormalizedFolder).Where(f => f is not null).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        if (string.IsNullOrEmpty(_diffFolder) && folders.Count > 0) _diffFolder = folders[0];
        return SharedVaultUiBuilders.BuildDotEnvDiffTab(
            Palette,
            UiFont,
            MonoFont,
            isReadOnly: false,
            folders,
            _diffFolder,
            _diffEnvPath,
            _diffStatus,
            _diffReport,
            s => _diffFolder = s,
            s => _diffEnvPath = s,
            () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Select Local .env File", Filter = "Env Files (.env*)|*.env*;*.env|All Files (*.*)|*.*" };
                _isPresentingDialog = true;
                var ok = dlg.ShowDialog(this) == true;
                _isPresentingDialog = false;
                if (!ok) return;
                _diffEnvPath = dlg.FileName;
                RunDotEnvDiff();
            },
            RunDotEnvDiff,
            PullDotEnvToFolder,
            rep =>
            {
                var doc = new VaultDocument { Notes = ActiveNotes, QuickLaunchItems = _quickLaunchItems };
                var vaultVars = VaultStore.ResolveEnvironment(rep.FolderName, doc)?.Variables ?? new Dictionary<string, string>();
                var existing = File.Exists(_diffEnvPath) ? File.ReadAllText(_diffEnvPath) : string.Empty;
                File.WriteAllText(_diffEnvPath, DotEnvDiffEngine.PatchDotEnvContent(existing, vaultVars), new System.Text.UTF8Encoding(false));
                _diffStatus = $"Synced {vaultVars.Count} keys → {Path.GetFileName(_diffEnvPath)}";
                RunDotEnvDiff();
            });
    }

    private void RunDotEnvDiff()
    {
        if (string.IsNullOrWhiteSpace(_diffFolder) || string.IsNullOrWhiteSpace(_diffEnvPath))
        {
            _diffStatus = "Choose both a Nook folder and a local .env file.";
            RebuildMainContent();
            return;
        }
        var doc = new VaultDocument { Notes = ActiveNotes, QuickLaunchItems = _quickLaunchItems };
        var vaultVars = VaultStore.ResolveEnvironment(_diffFolder, doc)?.Variables ?? new Dictionary<string, string>();
        var local = File.Exists(_diffEnvPath) ? File.ReadAllText(_diffEnvPath) : string.Empty;
        _diffReport = DotEnvDiffEngine.Diff(_diffFolder, vaultVars, local);
        RebuildMainContent();
    }

    private void PullDotEnvToFolder(DotEnvDiffReport rep)
    {
        var pullable = rep.MissingInVault.Concat(rep.DifferentValues).Where(e => e.LocalValue is not null).ToList();
        if (pullable.Count == 0) return;
        var target = _notes.FirstOrDefault(n => !n.IsTrashed && string.Equals(n.NormalizedFolder, rep.FolderName, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            target = new NoteItem { Title = $"{rep.FolderName} .env", Folder = rep.FolderName, Category = NoteCategory.ApiKey };
            _notes.Insert(0, target);
        }
        foreach (var entry in pullable)
        {
            var existing = _notes.Where(n => !n.IsTrashed && string.Equals(n.NormalizedFolder, rep.FolderName, StringComparison.OrdinalIgnoreCase))
                .SelectMany(n => n.Secrets)
                .FirstOrDefault(s => string.Equals(s.Label, entry.Key, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                var prev = existing.Value;
                existing.Value = entry.LocalValue!;
                existing.RecordRotation(prev);
            }
            else
            {
                target.Secrets.Add(new SecretEntry { Label = entry.Key, Value = entry.LocalValue!, IsMaskedByDefault = true });
            }
        }
        CaptureSecretBaselines();
        FlushSave();
        _diffStatus = $"Pulled {pullable.Count} key(s) from .env into '{rep.FolderName}'";
        RunDotEnvDiff();
    }

    private void OpenIntegrationsOverlay(IntegrationsTab tab)
    {
        if (_isLocked || MustConcealVault) return;
        _integrationsState.ActiveTab = tab;
        _overlay = OverlayMode.Integrations;
        RebuildAll();
    }

    private UIElement BuildIntegrationsOverlay()
    {
        var activeProfile = _settings.EnsureActiveProfile();
        return SharedVaultUiBuilders.BuildIntegrationsOverlay(
            state: _integrationsState,
            settings: _settings,
            activeNotes: ActiveNotes,
            allFolders: AllFolderNames,
            isReadOnly: false,
            cliBinaryName: "nook-cli.exe",
            customVaultPath: activeProfile.VaultPath,
            theme: EffectiveTheme,
            p: Palette,
            uiFont: UiFont,
            monoFont: MonoFont,
            onClose: () => { _overlay = OverlayMode.None; RebuildAll(); },
            onRefresh: RebuildMainContent,
            onSaveSettings: () => _settingsStore.Save(_settings),
            onCopyText: (text, label) =>
            {
                _clipboard.CopySecret(text, label, ClipboardClearDuration.Off);
                _smartBanner = $"Copied {label}";
                RebuildFooter();
            },
            onBrowseGuardRepo: BrowseGuardRepoFolder,
            onScanGuardRepo: () => _ = RunGuardRepoScanAsync(),
            onInstallGuardHook: InstallGuardPreCommitHook,
            onRunCloudDiff: target => _ = RunCloudBridgeDiffAsync(target),
            onRunCloudPush: target => _ = RunCloudBridgePushAsync(target));
    }

    private void BrowseGuardRepoFolder()
    {
        using var dlg = new Forms.FolderBrowserDialog
        {
            Description = "Select a Git repository or folder to scan for leaked secrets",
            UseDescriptionForTitle = true
        };
        _isPresentingDialog = true;
        var ok = dlg.ShowDialog() == Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath);
        _isPresentingDialog = false;
        if (!ok) return;

        _integrationsState.GuardRepoPath = dlg.SelectedPath;
        _ = RunGuardRepoScanAsync();
    }

    private async Task RunGuardRepoScanAsync()
    {
        var path = _integrationsState.GuardRepoPath.Trim();
        if (string.IsNullOrEmpty(path))
        {
            _integrationsState.GuardStatus = "Choose a repository or folder path first.";
            RebuildMainContent();
            return;
        }
        _integrationsState.IsScanningGuard = true;
        _integrationsState.GuardStatus = "Scanning repository for leaked secrets…";
        RebuildMainContent();
        try
        {
            var report = await Task.Run(() => RepoSecretGuard.ScanPath(path));
            _integrationsState.LastGuardReport = report;
            _integrationsState.GuardStatus = report.HasLeaks
                ? $"Found {report.Findings.Count} potential leak(s) across {report.ScannedFileCount} file(s) (previews redacted)."
                : $"Clean: 0 secret leaks across {report.ScannedFileCount} file(s).";
        }
        catch (Exception ex)
        {
            _integrationsState.GuardStatus = $"Scan failed: {ex.Message}";
        }
        finally
        {
            _integrationsState.IsScanningGuard = false;
            RebuildMainContent();
        }
    }

    private void InstallGuardPreCommitHook()
    {
        var path = _integrationsState.GuardRepoPath.Trim();
        if (string.IsNullOrEmpty(path))
        {
            _integrationsState.GuardStatus = "Select a Git repository path before installing the pre-commit hook.";
            RebuildMainContent();
            return;
        }
        var res = RepoSecretGuard.InstallPreCommitHook(path, force: false, preferredCliBinary: "nook-cli.exe");
        _integrationsState.GuardStatus = res.Message;
        if (res.Installed) _smartBanner = "Installed Nook pre-commit secret guard";
        RebuildAll();
    }

    private async Task RunCloudBridgeDiffAsync(CloudBridgeTarget target)
    {
        _integrationsState.IsRunningCloudOp = true;
        _integrationsState.CloudStatus = $"Running dry-run diff against {target.Provider.DisplayName()} ({target.Name})…";
        RebuildMainContent();
        try
        {
            var doc = new VaultDocument { Notes = ActiveNotes, QuickLaunchItems = _quickLaunchItems };
            var vars = VaultStore.ResolveEnvironment(target.VaultFolder, doc)?.Variables ?? new Dictionary<string, string>();
            var plan = await Task.Run(() => CloudSecretBridge.RunDiffAsync(target, vars));
            _integrationsState.LastCloudDiffPlan = plan;
            _integrationsState.CloudStatus = $"Dry-run diff complete for '{target.Name}': +{plan.AddedCount} added, ~{plan.ChangedCount} changed, {plan.UnchangedCount} unchanged, {plan.RemoteDriftCount} drift warning(s).";
        }
        catch (Exception ex)
        {
            var doc = new VaultDocument { Notes = ActiveNotes, QuickLaunchItems = _quickLaunchItems };
            var vars = VaultStore.ResolveEnvironment(target.VaultFolder, doc)?.Variables ?? new Dictionary<string, string>();
            var fallbackRemote = target.LastPushedFingerprints.Keys.Select(k => new RemoteCloudSecretInfo(k, target.LastPushedAt)).ToList();
            _integrationsState.LastCloudDiffPlan = CloudSecretBridge.ComputeDiffPlan(target, vars, fallbackRemote);
            _integrationsState.CloudStatus = $"Offline fingerprint preview shown ({target.Provider.CliBinaryName()} CLI unavailable: {ex.Message})";
        }
        finally
        {
            _integrationsState.IsRunningCloudOp = false;
            RebuildMainContent();
        }
    }

    private async Task RunCloudBridgePushAsync(CloudBridgeTarget target)
    {
        if (!_settings.Integrations.AllowCloudBridges)
        {
            _integrationsState.CloudStatus = "Enable Cloud & CI Secret Bridges first.";
            RebuildMainContent();
            return;
        }

        var isProd = CloudSecretBridge.IsProductionStage(target.Stage, target.ProviderEnvironment);
        string? confirmProd = null;
        if (isProd)
        {
            _isPresentingDialog = true;
            confirmProd = WindowsPromptHelper.PromptText(
                this,
                "Confirm Production Cloud Push",
                $"Target '{target.Name}' is a PRODUCTION stage ({target.Provider.DisplayName()}).\nType '{target.Name}' to confirm pushing secrets via stdin:",
                string.Empty);
            _isPresentingDialog = false;

            var pre = CloudSecretBridge.ValidatePushPreconditions(target, apply: true, confirmProd);
            if (!pre.CanExecutePush)
            {
                _integrationsState.CloudStatus = pre.BlockingReason ?? "Production push cancelled.";
                RebuildMainContent();
                return;
            }
        }
        else
        {
            _isPresentingDialog = true;
            var answer = System.Windows.MessageBox.Show(
                this,
                $"Push secrets from folder '{target.VaultFolder}' to {target.Provider.DisplayName()} target '{target.Name}' (stage: {target.Stage}) via stdin?",
                "Confirm Cloud Secret Push",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            _isPresentingDialog = false;
            if (answer != MessageBoxResult.Yes) return;
        }

        _integrationsState.IsRunningCloudOp = true;
        _integrationsState.CloudStatus = $"Pushing secrets to {target.Provider.DisplayName()} ({target.Name}) via stdin…";
        RebuildMainContent();
        try
        {
            var doc = new VaultDocument { Notes = ActiveNotes, QuickLaunchItems = _quickLaunchItems };
            var vars = VaultStore.ResolveEnvironment(target.VaultFolder, doc)?.Variables ?? new Dictionary<string, string>();
            var res = await Task.Run(() => CloudSecretBridge.ExecutePushAsync(target, vars, apply: true, confirmProdTarget: confirmProd));
            _integrationsState.LastCloudDiffPlan = res.Plan;
            _integrationsState.CloudStatus = res.Message;
            if (res.Succeeded && !res.WasDryRun && res.PushedKeyCount > 0)
            {
                _settingsStore.Save(_settings);
                _smartBanner = $"☁ Pushed {res.PushedKeyCount} secret(s) to {target.Name}";
            }
        }
        catch (Exception ex)
        {
            _integrationsState.CloudStatus = $"Push failed: {ex.Message}";
        }
        finally
        {
            _integrationsState.IsRunningCloudOp = false;
            RebuildAll();
        }
    }

}
