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

    private void PickExistingKeyfile()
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
            _unlockError = null;
            RebuildMainContent();
        }
        catch (Exception ex) { _unlockError = ex.Message; RebuildMainContent(); }
    }

    private void GenerateNewKeyfile()
    {
        if (_isReadOnly) return;
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = "Save New 2FA Keyfile (keep separately from USB!)", FileName = "nook-2fa.nookkey", Filter = "Nook Keyfile (*.nookkey)|*.nookkey" };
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
        catch (Exception ex) { _unlockError = ex.Message; RebuildMainContent(); }
    }

    private static (PastelColor Bg, PastelColor Fg) StrengthColors(PasswordStrengthLevel lvl) => lvl switch
    {
        PasswordStrengthLevel.VeryWeak => (PastelColor.FromHex(0xFCE0E4), PastelColor.FromHex(0xB82638)),
        PasswordStrengthLevel.Weak => (PastelColor.FromHex(0xFEEBD9), PastelColor.FromHex(0xB35212)),
        PasswordStrengthLevel.Fair => (PastelColor.FromHex(0xFDF4CE), PastelColor.FromHex(0x8F680E)),
        PasswordStrengthLevel.Strong => (PastelColor.FromHex(0xDCF5E6), PastelColor.FromHex(0x1E6E42)),
        _ => (PastelColor.FromHex(0xD6EEFD), PastelColor.FromHex(0x15548F))
    };

    private UIElement BuildFirstRunPortableSetup()
    {
        var p = Palette;
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = WpfHorizontalAlignment.Center, Width = 420 };
        var logo = new NookLogoControl(56) { HorizontalAlignment = WpfHorizontalAlignment.Center };
        logo.Update(p);
        stack.Children.Add(logo);
        stack.Children.Add(new TextBlock { Text = "Initialize Your Portable Vault (NOOKv3 Argon2id)", FontSize = 15.5, FontWeight = FontWeights.Bold, Foreground = BrushOf(p.PrimaryInk), HorizontalAlignment = WpfHorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 3) });
        stack.Children.Add(new TextBlock
        {
            Text = "Protected with memory-hard RFC 9106 Argon2id + AES-256-GCM (+ optional Keyfile 2FA). Unlocks seamlessly on Windows & macOS.",
            FontSize = 11.2,
            Foreground = BrushOf(p.SecondaryInk),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 10)
        });

        var pw1 = new PasswordBox { Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 0, 0, 4) };
        var pw2 = new PasswordBox { Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 0, 0, 6) };
        var strengthText = new TextBlock { Text = "Strength: Enter at least 12 chars or a 4-word passphrase", FontSize = 10.5, Foreground = BrushOf(p.SecondaryInk), Margin = new Thickness(0, 0, 0, 6) };
        pw1.PasswordChanged += (_, _) =>
        {
            var eval = PasswordStrengthMeter.Evaluate(pw1.Password);
            var (_, fg) = StrengthColors(eval.Level);
            strengthText.Text = $"Strength: {eval.Level.Label()} ({eval.EntropyBits:0} bits) — {eval.Feedback}";
            strengthText.Foreground = BrushOf(fg);
        };

        var pwHeader = new DockPanel();
        var genPassBtn = MakeBtn("🎲 Suggest Passphrase", p.IdleCard, p.Accent, () =>
        {
            var phrase = VaultStore.GenerateMemorablePassphrase();
            pw1.Password = phrase;
            pw2.Password = phrase;
        });
        DockPanel.SetDock(genPassBtn, Dock.Right);
        pwHeader.Children.Add(genPassBtn);
        pwHeader.Children.Add(new TextBlock { Text = "Master Password (min 6 chars)", FontSize = 11, Foreground = BrushOf(p.SecondaryInk), VerticalAlignment = VerticalAlignment.Center });
        stack.Children.Add(pwHeader);
        stack.Children.Add(pw1);
        stack.Children.Add(strengthText);
        stack.Children.Add(new TextBlock { Text = "Confirm Password", FontSize = 11, Foreground = BrushOf(p.SecondaryInk) });
        stack.Children.Add(pw2);

        // Optional Keyfile 2FA strip
        var kfRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 8), HorizontalAlignment = WpfHorizontalAlignment.Center };
        kfRow.Children.Add(MakeBtn("🔑 New Keyfile 2FA…", p.IdleCard, p.PrimaryInk, GenerateNewKeyfile, !_isReadOnly));
        kfRow.Children.Add(MakeBtn("📎 Attach Keyfile…", p.IdleCard, p.PrimaryInk, PickExistingKeyfile));
        if (_selectedKeyfilePath is not null)
        {
            kfRow.Children.Add(MakePill($"✓ {Path.GetFileName(_selectedKeyfilePath)}", p.AccentSoft, p.Accent, mono: true));
            kfRow.Children.Add(MakeBtn("✕", p.IdleCard, p.SecondaryInk, () => { _selectedKeyfilePath = null; _selectedKeyfileBytes = null; RebuildMainContent(); }));
        }
        stack.Children.Add(kfRow);

        if (!string.IsNullOrEmpty(_unlockError))
            stack.Children.Add(new TextBlock { Text = _unlockError, Foreground = WpfBrushes.Crimson, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = WpfHorizontalAlignment.Center });

        var btns = new StackPanel { Orientation = WpfOrientation.Horizontal, HorizontalAlignment = WpfHorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
        btns.Children.Add(MakeBtn("Create Portable Vault", p.AccentSoft, p.Accent, () =>
        {
            if (_isReadOnly) return;
            try
            {
                if (pw1.Password.Trim().Length < 6) { _unlockError = "Use at least 6 characters."; RebuildMainContent(); return; }
                if (pw1.Password != pw2.Password) { _unlockError = "Passwords do not match."; RebuildMainContent(); return; }
                if (_vaultStore.InspectCurrentHeader() is not null) throw new InvalidOperationException("A vault already exists; it was not replaced.");
                var starterDoc = PortableWorkspace.CreateStarterDocument();
                var createdSession = _vaultStore.EnablePassphraseProtection(
                    pw1.Password,
                    starterDoc,
                    kdf: VaultKdfAlgorithm.Argon2id,
                    keyfileBytes: _selectedKeyfileBytes ?? ReadOnlySpan<byte>.Empty);
                _sessionKey?.Dispose();
                _sessionKey = createdSession;
                _notes = starterDoc.Notes;
                _quickLaunchItems = starterDoc.QuickLaunchItems;
                CaptureNoteBaselines();
                _syncGuard.RecordKnownDiskState(_vaultStore.VaultPath);
                _selectedNoteId = _notes.FirstOrDefault()?.Id;
                _hasLoadedVault = true;
                _needsFirstRunSetup = false;
                _isLocked = false;
                _unlockError = null;
                _idleLockFailureNotified = false;
                RecordPersistedDocument();
                StartBackgroundServices();
                _ = RefreshEndpointHealthAsync();
                RebuildAll();
            }
            catch (Exception ex) { _unlockError = $"Initialization failed: {ex.Message} Preserve all vault files."; RebuildMainContent(); }
        }, !_isReadOnly));
        btns.Children.Add(MakeBtn("Import .nookbackup…", p.IdleCard, p.PrimaryInk, () =>
        {
            if (_isReadOnly) return;
            if (pw1.Password.Trim().Length < 6) { _unlockError = "Enter your backup password above first."; RebuildMainContent(); return; }
            try
            {
                if (_vaultStore.InspectCurrentHeader() is not null)
                    throw new InvalidOperationException("A vault, backup, or retained revision already exists; it was not replaced.");
            }
            catch (Exception ex) { _unlockError = $"Import blocked: {ex.Message} Preserve all vault files."; RebuildMainContent(); return; }
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Nook Backup (*.nookbackup;*.nook)|*.nookbackup;*.nook" };
            _isPresentingDialog = true;
            var ok = dlg.ShowDialog(this) == true;
            _isPresentingDialog = false;
            if (!ok) return;
            try
            {
                var doc = _vaultStore.ImportEncryptedBackup(File.ReadAllBytes(dlg.FileName), pw1.Password, _selectedKeyfileBytes ?? ReadOnlySpan<byte>.Empty);
                _sessionKey?.Dispose();
                _sessionKey = _vaultStore.EnablePassphraseProtection(pw1.Password, doc, kdf: VaultKdfAlgorithm.Argon2id, keyfileBytes: _selectedKeyfileBytes ?? ReadOnlySpan<byte>.Empty);
                _notes = doc.Notes;
                _quickLaunchItems = doc.QuickLaunchItems;
                _syncGuard.RecordKnownDiskState(_vaultStore.VaultPath);
                _selectedNoteId = _notes.FirstOrDefault()?.Id;
                _hasLoadedVault = true;
                _needsFirstRunSetup = false;
                _isLocked = false;
                _unlockError = null;
                _idleLockFailureNotified = false;
                CaptureNoteBaselines();
                RecordPersistedDocument();
                StartBackgroundServices();
                _ = RefreshEndpointHealthAsync();
                RebuildAll();
            }
            catch (Exception ex) { _unlockError = ex.Message; RebuildMainContent(); }
        }, !_isReadOnly));
        stack.Children.Add(btns);

        return new Border { Background = BrushOf(p.WindowBackground), Child = stack };
    }

    private UIElement BuildUnlockView()
    {
        var p = Palette;
        VaultEnvelopeHeader? header = null;
        try { header = _vaultStore.InspectCurrentHeader(); } catch { }
        var needsKeyfile = header?.IsKeyfileRequired == true;
        var kdfBadge = header?.EffectiveKdf == VaultKdfAlgorithm.Argon2id ? "NOOKv3 Argon2id" : "NOOKv2 PBKDF2";

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = WpfHorizontalAlignment.Center, Width = 350 };
        var logo = new NookLogoControl(62, showLockBadge: true) { HorizontalAlignment = WpfHorizontalAlignment.Center };
        logo.Update(p, showLockBadge: true);
        stack.Children.Add(logo);
        stack.Children.Add(new TextBlock { Text = "Portable Vault Locked", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.PrimaryInk), HorizontalAlignment = WpfHorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 4) });

        var badges = new WrapPanel { HorizontalAlignment = WpfHorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
        badges.Children.Add(MakePill($"🛡 {kdfBadge}", p.AccentSoft, p.Accent, mono: true));
        if (needsKeyfile) badges.Children.Add(MakePill("🔑 Keyfile 2FA Required", PastelColor.FromHex(0xFDEFD4), PastelColor.FromHex(0xA86012), mono: true));
        if (_isReadOnly) badges.Children.Add(MakePill("👁 Read-Only", PastelColor.FromHex(0xFCE4D6), PastelColor.FromHex(0xA8430E), mono: true));
        stack.Children.Add(badges);

        stack.Children.Add(new TextBlock { Text = _workspace.VaultFilePath, FontFamily = MonoFont, FontSize = 10, Foreground = BrushOf(p.SecondaryInk), TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = WpfHorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) });

        var pw = new PasswordBox { Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 8) };
        pw.KeyDown += (_, e) => { if (e.Key == Key.Enter) UnlockPortableVault(pw.Password); };
        stack.Children.Add(pw);

        if (needsKeyfile || _selectedKeyfilePath is not null)
        {
            var kfRow = new WrapPanel { HorizontalAlignment = WpfHorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
            kfRow.Children.Add(MakeBtn(_selectedKeyfilePath is null ? "📎 Select Keyfile…" : $"🔑 {Path.GetFileName(_selectedKeyfilePath)}", p.IdleCard, p.PrimaryInk, PickExistingKeyfile));
            if (_selectedKeyfilePath is not null)
                kfRow.Children.Add(MakeBtn("✕", p.IdleCard, p.SecondaryInk, () => { _selectedKeyfilePath = null; _selectedKeyfileBytes = null; RebuildMainContent(); }));
            stack.Children.Add(kfRow);
        }

        if (!string.IsNullOrEmpty(_unlockError))
            stack.Children.Add(new TextBlock { Text = _unlockError, Foreground = WpfBrushes.Crimson, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 8) });

        var btn = MakeBtn("🔑 Unlock Portable Vault", p.AccentSoft, p.Accent, () => UnlockPortableVault(pw.Password));
        btn.HorizontalAlignment = WpfHorizontalAlignment.Center;
        stack.Children.Add(btn);
        return new Border { Background = BrushOf(p.WindowBackground), Child = stack };
    }

    private void OpenSmartImport(bool directoryTab) =>
        OpenSmartImportTab(directoryTab ? SmartImportTab.DirectoryScan : SmartImportTab.Paste);

    private void OpenSmartImportTab(SmartImportTab tab)
    {
        if (_isReadOnly || _isLocked || _needsFirstRunSetup) return;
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
        if (_isReadOnly || _scanResult is null) return;
        var chosen = _scanResult.Notes.Where(n => _selectedScannedIds.Contains(n.Id)).ToList();
        if (chosen.Count == 0) return;

        var targetFolder = string.IsNullOrWhiteSpace(_scanFolderName) ? _scanResult.FolderName : _scanFolderName.Trim();
        foreach (var note in chosen) note.Folder = targetFolder;

        _undoImportedIds = chosen.Select(n => n.Id).ToList();
        _notes.InsertRange(0, chosen);
        _collapsedFolders.Remove(targetFolder);
        _selectedNoteId = chosen[0].Id;
        _overlay = OverlayMode.None;
        var keyCount = chosen.Sum(n => n.Secrets.Count);
        _smartBanner = $"Loaded {chosen.Count} cards ({keyCount} keys) into '{targetFolder}'";
        FlushSave();
        RebuildAll();
    }

    private void UndoLastImport()
    {
        if (_isReadOnly || _undoImportedIds is null) return;
        var set = _undoImportedIds.ToHashSet();
        _notes.RemoveAll(n => set.Contains(n.Id));
        _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
        _undoImportedIds = null;
        _smartBanner = null;
        FlushSave();
        RebuildAll();
    }

    private void OpenEndpointEditor(QuickLaunchItem? existing)
    {
        if (_isReadOnly) return;
        _editingEndpoint = existing;
        _editingEndpointTitle = existing?.Title ?? string.Empty;
        _editingEndpointAddress = existing?.Address ?? string.Empty;
        _editingEndpointKind = existing?.Kind ?? QuickLaunchKind.Server;
        _editingEndpointColor = existing?.Color;
        _overlay = OverlayMode.EndpointEditor;
        RebuildAll();
    }

    private UIElement BuildSmartImportView()
    {
        var p = Palette;
        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var tabs = new StackPanel { Orientation = WpfOrientation.Horizontal };
        tabs.Children.Add(MakeBtn("✨ Paste", _smartImportTab == SmartImportTab.Paste ? p.AccentSoft : p.IdleCard, _smartImportTab == SmartImportTab.Paste ? p.Accent : p.SecondaryInk, () => { _smartImportTab = SmartImportTab.Paste; RebuildMainContent(); RebuildToolbar(); }));
        tabs.Children.Add(MakeBtn("📂 Scan Dir", _smartImportTab == SmartImportTab.DirectoryScan ? p.AccentSoft : p.IdleCard, _smartImportTab == SmartImportTab.DirectoryScan ? p.Accent : p.SecondaryInk, () => { _smartImportTab = SmartImportTab.DirectoryScan; RebuildMainContent(); RebuildToolbar(); }));
        tabs.Children.Add(MakeBtn("📥 Vaults", _smartImportTab == SmartImportTab.VaultImport ? p.AccentSoft : p.IdleCard, _smartImportTab == SmartImportTab.VaultImport ? p.Accent : p.SecondaryInk, () => { _smartImportTab = SmartImportTab.VaultImport; RebuildMainContent(); RebuildToolbar(); }));
        tabs.Children.Add(MakeBtn("⇄ .env Diff", _smartImportTab == SmartImportTab.EnvDiff ? p.AccentSoft : p.IdleCard, _smartImportTab == SmartImportTab.EnvDiff ? p.Accent : p.SecondaryInk, () => { _smartImportTab = SmartImportTab.EnvDiff; RebuildMainContent(); RebuildToolbar(); }));
        tabs.Children.Add(MakeBtn("Cancel", p.IdleCard, p.SecondaryInk, () => { _overlay = OverlayMode.None; RebuildAll(); }));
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
                _ => "✨ Smart Credential Import (Portable)"
            },
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushOf(p.PrimaryInk)
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = _smartImportTab switch
            {
                SmartImportTab.DirectoryScan => "Recursively extracts .env files, JSON/YAML/TOML/INI/XML configs, API tokens & private keys into a folder.",
                SmartImportTab.VaultImport => "100% offline import preserving 2FA TOTP seeds and skipping duplicates automatically.",
                SmartImportTab.EnvDiff => "Compare a local .env file against a Nook folder and sync drifted keys in either direction.",
                _ => "Enter a folder name and paste a .env, KEY=VALUE, or JSON dump."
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
            var sp = new StackPanel();
            var folder = new WpfTextBox { Text = "wealthclaw", Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 8) };
            var raw = new WpfTextBox { AcceptsReturn = true, Height = 220, FontFamily = MonoFont, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, 10) };
            sp.Children.Add(folder);
            sp.Children.Add(raw);
            var btns = new StackPanel { Orientation = WpfOrientation.Horizontal };
            btns.Children.Add(MakeBtn("Sort & Save", p.AccentSoft, p.Accent, () =>
            {
                if (_isReadOnly) return;
                var res = SmartVaultParser.Parse(raw.Text, folder.Text);
                if (res.Notes.Count == 0) return;
                _undoImportedIds = res.Notes.Select(n => n.Id).ToList();
                _notes.InsertRange(0, res.Notes);
                _collapsedFolders.Remove(res.FolderName);
                _selectedNoteId = res.Notes[0].Id;
                _overlay = OverlayMode.None;
                _smartBanner = $"Imported {res.Notes.Count} notes into '{res.FolderName}'";
                FlushSave();
                RebuildAll();
            }, !_isReadOnly));
            sp.Children.Add(btns);
            root.Children.Add(sp);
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

        var browseBtn = MakeBtn("📁 Choose Folder…", p.IdleCard, p.PrimaryInk, BrowseAndScanDirectory);
        browseBtn.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(browseBtn, 1);
        pathRow.Children.Add(browseBtn);

        var scanBtn = MakeBtn(_isScanningDir ? "Scanning…" : "🔍 Scan", p.AccentSoft, p.Accent, () => _ = RunDirectoryScanAsync(), !_isScanningDir && !string.IsNullOrWhiteSpace(_scanDirPath));
        scanBtn.Margin = new Thickness(4, 0, 0, 0);
        Grid.SetColumn(scanBtn, 2);
        pathRow.Children.Add(scanBtn);
        topControls.Children.Add(pathRow);

        var optRow = new Grid();
        optRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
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

        var footerBar = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var chosenCount = _scanResult?.Notes.Count(n => _selectedScannedIds.Contains(n.Id)) ?? 0;
        var chosenKeys = _scanResult?.Notes.Where(n => _selectedScannedIds.Contains(n.Id)).Sum(n => n.Secrets.Count) ?? 0;
        var folderPreview = string.IsNullOrWhiteSpace(_scanFolderName) ? (_scanResult?.FolderName ?? "Scanned Folder") : _scanFolderName.Trim();

        var importBtn = MakeBtn(
            chosenCount > 0 ? $"📥 Load {chosenCount} Cards into '{folderPreview}'" : "Load into Nook",
            p.AccentSoft,
            p.Accent,
            ImportSelectedScannedNotes,
            !_isReadOnly && chosenCount > 0 && !_isScanningDir);
        DockPanel.SetDock(importBtn, Dock.Right);
        footerBar.Children.Add(importBtn);

        footerBar.Children.Add(new TextBlock
        {
            Text = chosenCount > 0
                ? $"Selected {chosenCount} cards ({chosenKeys} keys) · Saved inside {ActiveVaultDisplayPath}"
                : "100% local scan · Discovers .env, JSON/YAML/TOML/INI/XML configs, API keys & SSH/PEM keys",
            FontSize = 11,
            Foreground = BrushOf(p.SecondaryInk),
            VerticalAlignment = VerticalAlignment.Center
        });
        DockPanel.SetDock(footerBar, Dock.Bottom);
        root.Children.Add(footerBar);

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
                var summaryBar = new DockPanel { Background = BrushOf(p.HeaderBackground, 0.7) };
                var toggleAll = MakeBtn(
                    _selectedScannedIds.Count == res.Notes.Count ? "Deselect All" : "Select All",
                    p.IdleCard,
                    p.Accent,
                    () =>
                    {
                        if (_selectedScannedIds.Count == res.Notes.Count) _selectedScannedIds.Clear();
                        else _selectedScannedIds = res.Notes.Select(n => n.Id).ToHashSet();
                        RebuildMainContent();
                    });
                DockPanel.SetDock(toggleAll, Dock.Right);
                summaryBar.Children.Add(toggleAll);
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

    private UIElement BuildEndpointEditorView()
    {
        var p = Palette;
        var existing = _editingEndpoint;
        var sp = new StackPanel { Margin = new Thickness(20), MaxWidth = 480 };
        sp.Children.Add(new TextBlock { Text = existing is null ? "Add Quick Launch IP / Domain" : "Edit Quick Launch Endpoint", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 0, 0, 10) });

        var tBox = new WpfTextBox { Text = _editingEndpointTitle, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 8) };
        tBox.TextChanged += (_, _) => _editingEndpointTitle = tBox.Text;
        var aBox = new WpfTextBox { Text = _editingEndpointAddress, FontFamily = MonoFont, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 8) };
        aBox.TextChanged += (_, _) => _editingEndpointAddress = aBox.Text;
        var kindCombo = new WpfComboBox { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var k in Enum.GetValues<QuickLaunchKind>()) kindCombo.Items.Add(k);
        kindCombo.SelectedItem = _editingEndpointKind;
        kindCombo.SelectionChanged += (_, _) => { if (kindCombo.SelectedItem is QuickLaunchKind k) _editingEndpointKind = k; };

        sp.Children.Add(new TextBlock { Text = "Label", FontSize = 11.5, Foreground = BrushOf(p.SecondaryInk) });
        sp.Children.Add(tBox);
        sp.Children.Add(new TextBlock { Text = "IP Address or Domain", FontSize = 11.5, Foreground = BrushOf(p.SecondaryInk) });
        sp.Children.Add(aBox);
        sp.Children.Add(new TextBlock { Text = "Kind", FontSize = 11.5, Foreground = BrushOf(p.SecondaryInk) });
        sp.Children.Add(kindCombo);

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
        sp.Children.Add(colorHeader);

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
        sp.Children.Add(swatchRow);

        var btns = new StackPanel { Orientation = WpfOrientation.Horizontal };
        btns.Children.Add(MakeBtn("Save Endpoint", p.AccentSoft, p.Accent, () =>
        {
            if (_isReadOnly) return;
            var addr = aBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(addr)) return;
            var kind = kindCombo.SelectedItem is QuickLaunchKind k ? k : QuickLaunchKind.Server;
            var item = new QuickLaunchItem
            {
                Id = existing?.Id ?? Guid.NewGuid(),
                Title = string.IsNullOrWhiteSpace(tBox.Text) ? addr : tBox.Text.Trim(),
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
                    TrySaveSettings("Save Quick Launch bar state");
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
        }, !_isReadOnly));
        if (existing is not null)
        {
            btns.Children.Add(MakeBtn("Delete", PastelColor.FromHex(0xFCE0E4), PastelColor.FromHex(0xB82638), () =>
            {
                if (_isReadOnly) return;
                _quickLaunchItems.RemoveAll(x => x.Id == existing.Id);
                FlushSave();
                _overlay = OverlayMode.None;
                RebuildAll();
            }, !_isReadOnly));
        }
        btns.Children.Add(MakeBtn("Cancel", p.IdleCard, p.SecondaryInk, () => { _overlay = OverlayMode.None; RebuildAll(); }));
        sp.Children.Add(btns);
        return new Border { Background = BrushOf(p.WindowBackground), Child = sp };
    }

    private void AutoTypeUnavailable()
    {
        _smartBanner = null;
        _vaultError = WindowsAutoTypeService.DisabledMessage;
        RebuildFooter();
    }

    private void ImportQr2FaIntoNote(NoteItem note)
    {
        if (_isReadOnly) return;
        // 1. Try clipboard image first
        var decoded = WindowsQrTotpImporter.DecodeFromClipboard();
        // 2. Try primary screen scan (Nook is already hidden from capture via WDA_EXCLUDEFROMCAPTURE)
        decoded ??= WindowsQrTotpImporter.DecodeFromPrimaryScreen();
        // 3. Fallback: pick PNG/JPG screenshot file
        if (decoded is null)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Select 2FA QR Code Screenshot", Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp" };
            _isPresentingDialog = true;
            var ok = dlg.ShowDialog(this) == true;
            _isPresentingDialog = false;
            if (ok) decoded = WindowsQrTotpImporter.DecodeFromFile(dlg.FileName);
        }

        if (string.IsNullOrWhiteSpace(decoded))
        {
            _vaultError = "No QR code found in clipboard, screen, or selected image.";
            RebuildFooter();
            return;
        }

        var entry = new SecretEntry { Label = "2FA (TOTP)", Value = decoded.Trim(), IsMaskedByDefault = true };
        if (TotpGenerator.ConfigurationFor(entry) is null)
        {
            _vaultError = "QR code decoded, but it is not a valid otpauth://totp or Base32 seed.";
            RebuildFooter();
            return;
        }

        note.Secrets.Add(entry);
        note.UpdatedAt = DateTimeOffset.UtcNow;
        _vaultError = null;
        _smartBanner = "📷 Imported 2FA (TOTP) seed from QR code!";
        FlushSave();
        RebuildAll();
    }

    private UIElement BuildSecurityHealthView()
    {
        var p = Palette;
        var report = VaultHealthAuditor.Audit(_notes, _sessionKey?.Header);
        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var done = MakeBtn("Done", p.AccentSoft, p.Accent, () => { _overlay = OverlayMode.None; RebuildAll(); });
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
        statsRow.Children.Add(MakeBtn(_isCheckingBreaches ? "Checking…" : "📡 Breach Check (k-Anon)", p.AccentSoft, p.Accent, () => _ = RunBreachCheckAsync(), !_isCheckingBreaches));
        DockPanel.SetDock(statsRow, Dock.Top);
        root.Children.Add(statsRow);

        var listStack = new StackPanel { Margin = new Thickness(4) };
        if (!string.IsNullOrEmpty(_breachError))
            listStack.Children.Add(new TextBlock { Text = _breachError, Foreground = WpfBrushes.Crimson, FontSize = 11.5, Margin = new Thickness(4, 0, 4, 8) });
        foreach (var b in _breachFindings)
        {
            var breach = b;
            var bDock = new DockPanel();
            var rot = MakeBtn("Rotate →", PastelColor.FromHex(0xFCE0E4), PastelColor.FromHex(0xB82638), () => { _selectedNoteId = breach.NoteId; _overlay = OverlayMode.None; RebuildAll(); });
            DockPanel.SetDock(rot, Dock.Right);
            bDock.Children.Add(rot);
            bDock.Children.Add(new TextBlock { Text = $"⚠ BREACHED ({breach.BreachCount:N0}×): {breach.NoteTitle} · {breach.SecretLabel}", FontWeight = FontWeights.SemiBold, FontSize = 11.5, Foreground = BrushOf(PastelColor.FromHex(0xB82638)), VerticalAlignment = VerticalAlignment.Center });
            listStack.Children.Add(new Border { Background = BrushOf(PastelColor.FromHex(0xFFF0F2)), BorderBrush = BrushOf(PastelColor.FromHex(0xE89AA6)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 0, 6), Child = bDock });
        }
        if (report.Findings.Count == 0)
        {
            listStack.Children.Add(new TextBlock
            {
                Text = "✓ Everything looks great! No expired tokens, reused passwords, or weak secrets found.",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushOf(p.Accent),
                Margin = new Thickness(8, 24, 8, 8)
            });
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
                    var jumpBtn = MakeBtn("Open →", p.AccentSoft, p.Accent, () =>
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

    private UIElement BuildConflictRecoveryView()
    {
        var diskSummary = _vaultStore.InspectDiskConflictSummary();
        var activeCount = ActiveNotes.Count;
        var trashedCount = TrashedNotes.Count;
        var secretCount = ActiveNotes.Sum(n => n.Secrets.Count);
        var protectionLabel = _sessionKey?.Header.EffectiveKdf == VaultKdfAlgorithm.Argon2id
            ? "Master Password (NOOKv3 Argon2id)"
            : "Master Password (NOOKv2 PBKDF2)";

        return SharedVaultUiBuilders.BuildConflictRecoveryOverlay(
            diskSummary: diskSummary,
            conflictReason: _vaultError,
            memoryActiveNotes: activeCount,
            memoryTrashedNotes: trashedCount,
            memorySecrets: secretCount,
            memoryQuickLaunch: _quickLaunchItems.Count,
            protectionLabel: protectionLabel,
            isReadOnly: _isReadOnly,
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

    private UIElement BuildSafeEjectView()
    {
        var p = Palette;
        var state = _safeEjectState ?? new SafeEjectProgressState();
        var stack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            Width = 540,
            Margin = new Thickness(20)
        };

        var headerRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        headerRow.Children.Add(new TextBlock
        {
            Text = _driveContext.IsRemovable && _driveContext.DriveLetter is { } dl
                ? $"⏏ Safe Eject USB ({dl}:)"
                : "⏏ Safe Eject & Exit",
            FontSize = 17,
            FontWeight = FontWeights.Bold,
            Foreground = BrushOf(p.PrimaryInk),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        });
        if (state.VaultIsLocked)
        {
            headerRow.Children.Add(MakePill("🔒 Vault Locked & Keys Wiped", PastelColor.FromHex(0xDCF5E6), PastelColor.FromHex(0x165E37), mono: true));
        }
        stack.Children.Add(headerRow);

        stack.Children.Add(new TextBlock
        {
            Text = "Each stage completes in order before hardware ejection is reported.",
            FontSize = 11.5,
            Foreground = BrushOf(p.SecondaryInk),
            Margin = new Thickness(0, 0, 0, 12)
        });

        foreach (var stage in state.AllStages)
        {
            var (glyph, fg, bg) = stage.Status switch
            {
                SafeEjectStageStatus.Succeeded => ("✓", PastelColor.FromHex(0x165E37), PastelColor.FromHex(0xDCF5E6)),
                SafeEjectStageStatus.InProgress => ("⏳", p.Accent, p.AccentSoft),
                SafeEjectStageStatus.Blocked => ("⚠", PastelColor.FromHex(0x8C4D0B), PastelColor.FromHex(0xFDEFD4)),
                SafeEjectStageStatus.Failed => ("✕", PastelColor.FromHex(0x9E1E2E), PastelColor.FromHex(0xFCE0E4)),
                SafeEjectStageStatus.Skipped => ("–", p.SecondaryInk, p.IdleCard),
                _ => ("○", p.SecondaryInk, p.IdleCard)
            };

            var rowDock = new DockPanel();
            var badge = MakePill(glyph, bg, fg, mono: true);
            badge.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(badge, Dock.Left);
            rowDock.Children.Add(badge);

            var info = new StackPanel();
            info.Children.Add(new TextBlock
            {
                Text = stage.Title,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushOf(p.PrimaryInk)
            });
            info.Children.Add(new TextBlock
            {
                Text = stage.Detail,
                FontSize = 11,
                Foreground = BrushOf(stage.Status is SafeEjectStageStatus.Blocked or SafeEjectStageStatus.Failed ? fg : p.SecondaryInk),
                TextWrapping = TextWrapping.Wrap
            });
            rowDock.Children.Add(info);

            stack.Children.Add(new Border
            {
                Background = BrushOf(p.SecretRowBackground),
                BorderBrush = BrushOf(stage.Status is SafeEjectStageStatus.Blocked or SafeEjectStageStatus.Failed ? fg : p.Border, 0.75),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 7),
                Child = rowDock
            });
        }

        if (!string.IsNullOrWhiteSpace(state.SummaryMessage))
        {
            stack.Children.Add(new TextBlock
            {
                Text = state.SummaryMessage,
                FontSize = 11.5,
                Foreground = BrushOf(p.PrimaryInk),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 6, 2, 10)
            });
        }

        var btnRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        if (state.IsAbortedBeforeLock)
        {
            btnRow.Children.Add(SharedVaultUiBuilders.MakeProminentNoteButton("Return to Vault", EffectiveTheme, p, () =>
            {
                _overlay = OverlayMode.None;
                RebuildAll();
            }, !_safeEjectBusy));
            if (!_isReadOnly)
            {
                btnRow.Children.Add(MakeBtn("Export Encrypted Recovery Copy…", p.IdleCard, p.PrimaryInk, ExportEncryptedRecoveryCopy, !_safeEjectBusy));
            }
        }
        else if (state.IsBlockedOnOsEject)
        {
            btnRow.Children.Add(SharedVaultUiBuilders.MakeProminentNoteButton(
                _safeEjectBusy ? "Retrying OS Eject…" : "Retry OS Eject",
                EffectiveTheme,
                p,
                () => _ = RetryOsEjectAsync(),
                !_safeEjectBusy,
                "Retry locking, dismounting, and ejecting the removable USB volume"));
            btnRow.Children.Add(MakeBtn(
                "Exit Without OS Eject",
                p.IdleCard,
                p.PrimaryInk,
                ExitWithoutOsEject,
                !_safeEjectBusy,
                "Exit Nook Portable cleanly (vault stays locked) so Windows can release executable handles before you eject from the taskbar"));
        }

        if (btnRow.Children.Count > 0)
        {
            stack.Children.Add(btnRow);
        }

        return new Border
        {
            Background = BrushOf(p.WindowBackground),
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = stack }
        };
    }

    private UIElement BuildSettingsView()
    {
        var p = Palette;
        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };

        var headerStack = new StackPanel();
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var done = MakeBtn("Done", p.AccentSoft, p.Accent, () => { _overlay = OverlayMode.None; RebuildAll(); });
        DockPanel.SetDock(done, Dock.Right);
        top.Children.Add(done);
        top.Children.Add(new TextBlock { Text = $"Nook Portable Preferences (v{AppSettings.AppVersion})", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.PrimaryInk), VerticalAlignment = VerticalAlignment.Center });
        headerStack.Children.Add(top);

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
            var btn = MakeBtn(
                label,
                active ? p.Accent : p.IdleCard,
                active ? SharedVaultUiBuilders.AccentForegroundFor(EffectiveTheme, p) : p.PrimaryInk,
                () => { _settingsTab = t; RebuildMainContent(); });
            if (active) btn.BorderBrush = BrushOf(p.Accent);
            btn.Padding = new Thickness(11, 5, 11, 5);
            tabBar.Children.Add(btn);
        }
        headerStack.Children.Add(tabBar);
        headerStack.Children.Add(new Border { Height = 1, Background = BrushOf(p.Border, 0.55), Margin = new Thickness(0, 0, 0, 10) });
        DockPanel.SetDock(headerStack, Dock.Top);
        root.Children.Add(headerStack);

        var sp = new StackPanel { Margin = new Thickness(2, 0, 8, 12) };

        if (_settingsTab == SettingsTab.General)
        {
            sp.Children.Add(new TextBlock { Text = "Portable Workspace & Shortcuts", FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 0, 0, 6) });
            var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            tools.Children.Add(MakeBtn("📂 Open NookData", p.AccentSoft, p.Accent, OpenNookDataFolder));
            tools.Children.Add(MakeBtn(_isRecordingHotKey ? "Press new shortcut…" : $"Shortcut: {_settings.SummonShortcut.DisplayString}", p.IdleCard, p.PrimaryInk, () => { if (_isReadOnly) return; _isRecordingHotKey = !_isRecordingHotKey; RebuildMainContent(); }, !_isReadOnly));
            tools.Children.Add(MakeBtn(_commandLineReadOnly ? "👁 Read-Only: ON (CLI)" : _isReadOnly ? "👁 Read-Only: ON" : "👁 Read-Only: OFF", _isReadOnly ? PastelColor.FromHex(0xFCE4D6) : p.IdleCard, _isReadOnly ? PastelColor.FromHex(0x8F3609) : p.PrimaryInk, ToggleReadOnlyMode, !_commandLineReadOnly, _commandLineReadOnly ? "Read-only was set via --readonly and cannot be disabled in this session." : "Toggle transient read-only mode"));
            sp.Children.Add(tools);

            var qpCb = new WpfCheckBox { Content = "Quick-Paste on Enter (copies matched secret / 2FA code & restores previous app)", IsChecked = _settings.QuickPasteAutoDismiss, IsEnabled = !_isReadOnly, Foreground = BrushOf(p.PrimaryInk), FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
            qpCb.Checked += (_, _) => { if (_isReadOnly) return; _settings.QuickPasteAutoDismiss = true; TrySaveSettings("Save quick-paste setting"); };
            qpCb.Unchecked += (_, _) => { if (_isReadOnly) return; _settings.QuickPasteAutoDismiss = false; TrySaveSettings("Save quick-paste setting"); };
            sp.Children.Add(qpCb);

            var hideCb = new WpfCheckBox { Content = "Hide automatically when clicking outside", IsChecked = _settings.HideOnOutsideClick, IsEnabled = !_isReadOnly, Foreground = BrushOf(p.PrimaryInk), FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
            hideCb.Checked += (_, _) => { if (_isReadOnly) return; _settings.HideOnOutsideClick = true; TrySaveSettings("Save hide setting"); };
            hideCb.Unchecked += (_, _) => { if (_isReadOnly) return; _settings.HideOnOutsideClick = false; TrySaveSettings("Save hide setting"); };
            sp.Children.Add(hideCb);

            var qlCb = new WpfCheckBox { Content = "Collapse Quick Launch bar at bottom of workspace", IsChecked = _settings.IsQuickLaunchCollapsed, Foreground = BrushOf(p.PrimaryInk), FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
            qlCb.Checked += (_, _) => { _settings.IsQuickLaunchCollapsed = true; TrySaveSettings("Save Quick Launch bar state"); RebuildQuickLaunchBar(); RebuildFooter(); };
            qlCb.Unchecked += (_, _) => { _settings.IsQuickLaunchCollapsed = false; TrySaveSettings("Save Quick Launch bar state"); RebuildQuickLaunchBar(); RebuildFooter(); };
            sp.Children.Add(qlCb);
        }
        else if (_settingsTab == SettingsTab.Appearance)
        {
            sp.Children.Add(new TextBlock { Text = "Pastel Theme (Light & Dark · WCAG AA Verified)", FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 0, 0, 6) });
            var followSys = new WpfCheckBox { Content = "Follow Windows Light / Dark appearance automatically", IsChecked = _settings.FollowSystemAppearance, Foreground = BrushOf(p.PrimaryInk), FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            followSys.Checked += (_, _) => { _settings.FollowSystemAppearance = true; TrySaveSettings("Save appearance setting"); RebuildAll(); };
            followSys.Unchecked += (_, _) => { _settings.FollowSystemAppearance = false; TrySaveSettings("Save appearance setting"); RebuildAll(); };
            sp.Children.Add(followSys);

            sp.Children.Add(new TextBlock { Text = "Light Pastels", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.SecondaryInk), Margin = new Thickness(0, 2, 0, 4) });
            var lightThemes = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var t in PastelThemeExtensions.LightThemes)
            {
                var th = t;
                lightThemes.Children.Add(MakeBtn(th.DisplayName(), EffectiveTheme == th ? p.SelectedCard : p.IdleCard, EffectiveTheme == th ? p.Accent : p.PrimaryInk, () => ApplyThemeSelection(th)));
            }
            sp.Children.Add(lightThemes);

            sp.Children.Add(new TextBlock { Text = "Dark Pastels", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.SecondaryInk), Margin = new Thickness(0, 2, 0, 4) });
            var darkThemes = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var t in PastelThemeExtensions.DarkThemes)
            {
                var th = t;
                darkThemes.Children.Add(MakeBtn("🌙 " + th.DisplayName(), EffectiveTheme == th ? p.SelectedCard : p.IdleCard, EffectiveTheme == th ? p.Accent : p.PrimaryInk, () => ApplyThemeSelection(th)));
            }
            sp.Children.Add(darkThemes);
        }
        else if (_settingsTab == SettingsTab.Security)
        {
            sp.Children.Add(new TextBlock { Text = "Privacy, Auto-Lock & CLI Agent", FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 0, 0, 6) });
            var capCb = new WpfCheckBox { Content = "Hide window from Zoom / Teams / OBS screen capture (WDA_EXCLUDEFROMCAPTURE)", IsChecked = _settings.HideFromScreenShare, IsEnabled = !_isReadOnly, Foreground = BrushOf(p.PrimaryInk), FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            capCb.Checked += (_, _) => { if (_isReadOnly) return; _settings.HideFromScreenShare = true; TrySaveSettings("Save capture setting"); Win32Interop.ApplyScreenCaptureProtection(_hwnd, true); };
            capCb.Unchecked += (_, _) => { if (_isReadOnly) return; _settings.HideFromScreenShare = false; TrySaveSettings("Save capture setting"); Win32Interop.ApplyScreenCaptureProtection(_hwnd, false); };
            sp.Children.Add(capCb);

            sp.Children.Add(SharedVaultUiBuilders.BuildSecurityDurationControls(p, _settings, () => TrySaveSettings("Save security duration"), canEdit: !_isReadOnly));

            var agentRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            agentRow.Children.Add(MakeBtn(_ipcAgentEnabled ? "⚡ CLI IPC Agent: ON (until lock)" : "⚡ CLI IPC Agent: OFF", _ipcAgentEnabled ? p.AccentSoft : p.IdleCard, _ipcAgentEnabled ? p.Accent : p.SecondaryInk, ToggleIpcAgent));
            sp.Children.Add(agentRow);

            // NOOKv3 Argon2id Master Password + Keyfile 2FA
            sp.Children.Add(new TextBlock { Text = "Change Master Password (NOOKv3 Argon2id + Optional Keyfile 2FA):", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.PrimaryInk) });
            var pw = new PasswordBox { Width = 260, Padding = new Thickness(6, 4, 6, 4), HorizontalAlignment = WpfHorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 3), IsEnabled = !_isReadOnly };
            var pwStrength = new TextBlock { Text = _isReadOnly ? "Password changes are disabled in read-only mode." : "Enter a new password to check strength", FontSize = 10.5, Foreground = BrushOf(p.SecondaryInk), Margin = new Thickness(0, 0, 0, 6) };
            pw.PasswordChanged += (_, _) =>
            {
                var ev = PasswordStrengthMeter.Evaluate(pw.Password);
                var (_, fg) = StrengthColors(ev.Level);
                pwStrength.Text = $"Strength: {ev.Level.Label()} — {ev.Feedback}";
                pwStrength.Foreground = BrushOf(fg);
            };
            sp.Children.Add(pw);
            sp.Children.Add(pwStrength);

            var encRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            encRow.Children.Add(MakeBtn("🔑 New Keyfile…", p.IdleCard, p.PrimaryInk, GenerateNewKeyfile, !_isReadOnly));
            encRow.Children.Add(MakeBtn(_selectedKeyfilePath is null ? "📎 Attach Keyfile…" : $"✓ {Path.GetFileName(_selectedKeyfilePath)}", p.IdleCard, p.PrimaryInk, PickExistingKeyfile));
            encRow.Children.Add(MakeBtn("Upgrade / Update Password", p.AccentSoft, p.Accent, () =>
            {
                if (_isReadOnly || pw.Password.Trim().Length < 6) return;
                if (!FlushSave()) { ExplainAbortedTransition("Change password"); return; }
                try
                {
                    var replacement = _vaultStore.EnablePassphraseProtection(pw.Password, CurrentDocument(), kdf: VaultKdfAlgorithm.Argon2id, keyfileBytes: _selectedKeyfileBytes ?? ReadOnlySpan<byte>.Empty);
                    var oldSession = _sessionKey;
                    _sessionKey = replacement;
                    oldSession?.Dispose();
                    _syncGuard.RecordKnownDiskState(_vaultStore.VaultPath);
                    RecordPersistedDocument();
                    _hasUnsavedEdits = false;
                    _smartBanner = "Re-encrypted vault with NOOKv3 Argon2id";
                    RebuildAll();
                }
                catch (Exception ex) { _vaultError = $"Password change failed: {ex.Message} The existing session remains open; preserve all versions."; RebuildStatusBanners(); RebuildFooter(); }
            }, !_isReadOnly));
            sp.Children.Add(encRow);
        }
        else if (_settingsTab == SettingsTab.BackupRecovery)
        {
            sp.Children.Add(new TextBlock { Text = "Encrypted Backup (.nookbackup) & Real Restore Verification", FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 0, 0, 6) });
            sp.Children.Add(SharedVaultUiBuilders.BuildBackupVerificationStatusCard(
                _settings.BackupVerification,
                _lastBackupVerification,
                _lastBackupVerificationError,
                p,
                UiFont,
                MonoFont));

            sp.Children.Add(new TextBlock { Text = "Backup Password (used for Verify, Export & Travel Vault):", FontSize = 11.5, Foreground = BrushOf(p.SecondaryInk), Margin = new Thickness(0, 0, 0, 4) });
            var backupPw = new PasswordBox { Width = 260, Padding = new Thickness(6, 4, 6, 4), HorizontalAlignment = WpfHorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
            sp.Children.Add(backupPw);

            var bk = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            bk.Children.Add(SharedVaultUiBuilders.MakeProminentNoteButton(
                "✓ Verify Backup…",
                EffectiveTheme,
                p,
                () => VerifyPortableBackupDialog(backupPw.Password),
                true,
                "Decrypt and verify a .nookbackup file in memory without writing to disk (works in read-only mode)"));
            bk.Children.Add(MakeBtn("Export .nookbackup…", p.AccentSoft, p.Accent, () =>
            {
                if (_isReadOnly) return;
                if (backupPw.Password.Trim().Length < 6) { _vaultError = "Enter a backup password (min 6 chars) first."; RebuildStatusBanners(); RebuildFooter(); return; }
                var dlg = new Microsoft.Win32.SaveFileDialog { FileName = "nook-portable.nookbackup", Filter = "Nook Backup (*.nookbackup)|*.nookbackup" };
                _isPresentingDialog = true;
                var ok = dlg.ShowDialog(this) == true;
                _isPresentingDialog = false;
                if (!ok) return;
                try
                {
                    File.WriteAllBytes(dlg.FileName, _vaultStore.ExportEncryptedBackup(CurrentDocument(), backupPw.Password, kdf: VaultKdfAlgorithm.Argon2id));
                    _settings.BackupVerification = BackupVerificationState.CreatedNotTested;
                    TrySaveSettings("Record backup export state");
                    _lastBackupVerification = null;
                    _lastBackupVerificationError = null;
                    _smartBanner = $"Exported encrypted backup ({Path.GetFileName(dlg.FileName)}) — run Verify Backup to test restore";
                    _vaultError = null;
                    RebuildAll();
                }
                catch (Exception ex) { _vaultError = $"Backup export failed: {ex.Message}"; RebuildStatusBanners(); RebuildFooter(); }
            }, !_isReadOnly));
            bk.Children.Add(MakeBtn("🖨 Emergency Recovery Sheet…", p.IdleCard, p.PrimaryInk, PromptEmergencyRecoverySheet, !_isReadOnly));
            sp.Children.Add(bk);

            // Travel Vault Filtered Exporter
            var folders = AllFolderNames;
            sp.Children.Add(new TextBlock { Text = "🧳 Travel Vault Export (Filtered Folder-Only Encrypted Vault):", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 2, 0, 4) });
            var folderWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            if (folders.Count == 0)
            {
                folderWrap.Children.Add(new TextBlock { Text = "Create or scan folders first to export a filtered Travel Vault.", FontSize = 11, Foreground = BrushOf(p.SecondaryInk) });
            }
            else
            {
                foreach (var f in folders)
                {
                    var fname = f;
                    var cb = new WpfCheckBox { Content = fname, IsChecked = _travelSelectedFolders.Contains(fname), IsEnabled = !_isReadOnly, Foreground = BrushOf(p.PrimaryInk), FontSize = 11.5, Margin = new Thickness(0, 0, 10, 4) };
                    cb.Checked += (_, _) => _travelSelectedFolders.Add(fname);
                    cb.Unchecked += (_, _) => _travelSelectedFolders.Remove(fname);
                    folderWrap.Children.Add(cb);
                }
            }
            sp.Children.Add(folderWrap);

            var travelRow = new WrapPanel();
            var incEp = new WpfCheckBox { Content = "Include Quick Launch", IsChecked = _travelIncludeQuickLaunch, IsEnabled = !_isReadOnly, Foreground = BrushOf(p.SecondaryInk), FontSize = 11.2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            incEp.Checked += (_, _) => _travelIncludeQuickLaunch = true;
            incEp.Unchecked += (_, _) => _travelIncludeQuickLaunch = false;
            travelRow.Children.Add(incEp);
            travelRow.Children.Add(MakeBtn("🧳 Export Travel vault.nook…", p.AccentSoft, p.Accent, () =>
            {
                if (_isReadOnly) return;
                if (backupPw.Password.Trim().Length < 6) { _vaultError = "Enter a Travel Password (min 6 chars) in the backup password box above first."; RebuildStatusBanners(); RebuildFooter(); return; }
                if (_travelSelectedFolders.Count == 0) { _vaultError = "Select at least one folder for the Travel Vault."; RebuildStatusBanners(); RebuildFooter(); return; }
                var dlg = new Microsoft.Win32.SaveFileDialog { Title = "Export Filtered Travel Vault", FileName = "travel-vault.nook", Filter = "Nook Vault (*.nook)|*.nook" };
                _isPresentingDialog = true;
                var ok = dlg.ShowDialog(this) == true;
                _isPresentingDialog = false;
                if (!ok) return;
                try
                {
                    var bytes = _vaultStore.ExportTravelVault(
                        CurrentDocument(),
                        _travelSelectedFolders,
                        backupPw.Password,
                        includeQuickLaunch: _travelIncludeQuickLaunch);
                    File.WriteAllBytes(dlg.FileName, bytes);
                    _smartBanner = $"🧳 Exported Travel Vault ({_travelSelectedFolders.Count} folder(s))";
                    _vaultError = null;
                }
                catch (Exception ex) { _vaultError = $"Travel Vault export failed: {ex.Message}"; }
                RebuildStatusBanners();
                RebuildFooter();
            }, !_isReadOnly));
            sp.Children.Add(travelRow);
        }
        else // Advanced
        {
            var kdfDesc = _sessionKey?.Header.EffectiveKdf == VaultKdfAlgorithm.Argon2id ? "NOOKv3 Argon2id" : "NOOKv2 PBKDF2";
            var driveSummary = _driveContext.IsRemovable && _driveContext.DriveLetter is { } dl
                ? $"Removable USB ({dl}: · {_driveContext.VolumeLabel})"
                : "Local / External Folder";
            sp.Children.Add(new TextBlock { Text = "Portable Diagnostics & Tools", FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = BrushOf(p.PrimaryInk), Margin = new Thickness(0, 0, 0, 6) });
            sp.Children.Add(new TextBlock { Text = $"Data Directory: {_workspace.DataDirectory}", FontFamily = MonoFont, FontSize = 10.8, Foreground = BrushOf(p.SecondaryInk), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 3) });
            sp.Children.Add(new TextBlock { Text = $"Active Vault: {_vaultStore.VaultPath}", FontFamily = MonoFont, FontSize = 10.8, Foreground = BrushOf(p.SecondaryInk), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 3) });
            sp.Children.Add(new TextBlock { Text = $"Drive: {driveSummary}  ·  KDF: {kdfDesc}  ·  Keyfile 2FA: {(_sessionKey?.Header.IsKeyfileRequired == true ? "On" : "Off")}", FontFamily = MonoFont, FontSize = 10.8, Foreground = BrushOf(p.SecondaryInk), Margin = new Thickness(0, 0, 0, 4) });
            var integ = _settings.Integrations;
            sp.Children.Add(new TextBlock
            {
                Text = $"Integrations (Opt-In): MCP {(integ.AllowMcpServer ? "ON" : "Off")} · Proxy {(integ.AllowCredentialProxy ? "ON" : "Off")} ({integ.PinnedProxyHosts.Count} host(s)) · Cloud Bridges {(integ.AllowCloudBridges ? "ON" : "Off")} ({integ.CloudTargets.Count} target(s))",
                FontFamily = MonoFont,
                FontSize = 10.8,
                Foreground = BrushOf(p.SecondaryInk),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });

            var adv = new WrapPanel();
            adv.Children.Add(MakeBtn("🔌 Integrations & Bridges…", p.AccentSoft, p.Accent, () => OpenIntegrationsOverlay(IntegrationsTab.AiAgentsMcp)));
            adv.Children.Add(MakeBtn("📂 Open NookData", p.IdleCard, p.PrimaryInk, OpenNookDataFolder));
            adv.Children.Add(MakeBtn("🔑 Ed25519 SSH Key", p.IdleCard, p.PrimaryInk, () => GenerateSshKeyNote(null), !_isReadOnly));
            adv.Children.Add(MakeBtn("Export Encrypted Recovery Copy…", p.IdleCard, p.PrimaryInk, ExportEncryptedRecoveryCopy, !_isReadOnly));
            adv.Children.Add(MakeBtn("⏏ Staged Safe Eject…", PastelColor.FromHex(0xFDEFD4), PastelColor.FromHex(0x8C4D0B), BeginStagedSafeEject, !_safeEjectBusy));
            sp.Children.Add(adv);
        }

        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = sp });
        return new Border
        {
            Background = BrushOf(p.WindowBackground),
            Child = root
        };
    }

    private void VerifyPortableBackupDialog(string password)
    {
        var pw = password;
        if (string.IsNullOrEmpty(pw))
        {
            _isPresentingDialog = true;
            pw = WindowsPromptHelper.PromptPassword(
                this,
                "Verify Encrypted Backup",
                "Enter the password used to encrypt the .nookbackup file (decrypted strictly in memory; nothing is written to disk):",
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
            // Allowed even in read-only mode: strictly in-memory verification without mutating live vault or disk.
            var verified = _vaultStore.VerifyEncryptedBackup(bytes, pw, _selectedKeyfileBytes ?? ReadOnlySpan<byte>.Empty);
            _lastBackupVerification = verified;
            _lastBackupVerificationError = null;
            _settings.BackupVerification = BackupVerificationState.RestoreTested;
            if (!_isReadOnly)
            {
                TrySaveSettings("Save backup verification state");
            }
            _smartBanner = _isReadOnly
                ? $"Verified backup in memory: {verified.ActiveNoteCount} active note(s), {verified.SecretCount} secret(s) (read-only: settings.json untouched)"
                : $"Verified backup: {verified.ActiveNoteCount} active note(s), {verified.SecretCount} secret(s) ({verified.KdfName})";
            RebuildAll();
        }
        catch (Exception ex)
        {
            _lastBackupVerification = null;
            _lastBackupVerificationError = ex.Message;
            RebuildAll();
        }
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
        finally { _isCheckingBreaches = false; RebuildAll(); }
    }

    private UIElement BuildExternalVaultImportTab() =>
        SharedVaultUiBuilders.BuildExternalVaultImportTab(
            Palette,
            isReadOnly: _isReadOnly,
            _importFolderOverride,
            _importStatus,
            val => _importFolderOverride = val,
            () =>
            {
                if (_isReadOnly) return;
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Select Password Manager Export", Filter = "Password Exports (*.json;*.csv;*.xml;*.1pux)|*.json;*.csv;*.xml;*.1pux|All Files (*.*)|*.*" };
                _isPresentingDialog = true;
                var ok = dlg.ShowDialog(this) == true;
                _isPresentingDialog = false;
                if (!ok) return;
                try
                {
                    var res = VaultImporter.ImportFile(dlg.FileName, string.IsNullOrWhiteSpace(_importFolderOverride) ? null : _importFolderOverride.Trim(), ActiveNotes);
                    if (res.Notes.Count > 0) { _notes.InsertRange(0, res.Notes); _selectedNoteId = res.Notes[0].Id; CaptureNoteBaselines(); FlushSave(); _overlay = OverlayMode.None; }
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
            isReadOnly: _isReadOnly,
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
                if (_isReadOnly) return;
                try
                {
                    var vars = VaultStore.ResolveEnvironment(rep.FolderName, new VaultDocument { Notes = ActiveNotes, QuickLaunchItems = _quickLaunchItems })?.Variables ?? new Dictionary<string, string>();
                    var existing = File.Exists(_diffEnvPath) ? File.ReadAllText(_diffEnvPath) : string.Empty;
                    File.WriteAllText(_diffEnvPath, DotEnvDiffEngine.PatchDotEnvContent(existing, vars), new System.Text.UTF8Encoding(false));
                    _diffStatus = $"Synced {vars.Count} keys → {Path.GetFileName(_diffEnvPath)}";
                }
                catch (Exception ex) { _diffStatus = $"Sync failed: {ex.Message}"; }
                RunDotEnvDiff();
            });
    }

    private void RunDotEnvDiff()
    {
        if (string.IsNullOrWhiteSpace(_diffFolder) || string.IsNullOrWhiteSpace(_diffEnvPath)) { _diffStatus = "Choose both a Nook folder and a local .env file."; RebuildMainContent(); return; }
        var vars = VaultStore.ResolveEnvironment(_diffFolder, new VaultDocument { Notes = ActiveNotes, QuickLaunchItems = _quickLaunchItems })?.Variables ?? new Dictionary<string, string>();
        var local = File.Exists(_diffEnvPath) ? File.ReadAllText(_diffEnvPath) : string.Empty;
        _diffReport = DotEnvDiffEngine.Diff(_diffFolder, vars, local);
        RebuildMainContent();
    }

    private void PullDotEnvToFolder(DotEnvDiffReport rep)
    {
        if (_isReadOnly) return;
        var pullable = rep.MissingInVault.Concat(rep.DifferentValues).Where(e => e.LocalValue is not null).ToList();
        if (pullable.Count == 0) return;
        var target = _notes.FirstOrDefault(n => !n.IsTrashed && string.Equals(n.NormalizedFolder, rep.FolderName, StringComparison.OrdinalIgnoreCase));
        if (target is null) { target = new NoteItem { Title = $"{rep.FolderName} .env", Folder = rep.FolderName, Category = NoteCategory.ApiKey }; _notes.Insert(0, target); }
        foreach (var entry in pullable)
        {
            var existing = _notes.Where(n => !n.IsTrashed && string.Equals(n.NormalizedFolder, rep.FolderName, StringComparison.OrdinalIgnoreCase))
                .SelectMany(n => n.Secrets).FirstOrDefault(s => string.Equals(s.Label, entry.Key, StringComparison.OrdinalIgnoreCase));
            if (existing is not null) { var prev = existing.Value; existing.Value = entry.LocalValue!; existing.RecordRotation(prev); }
            else target.Secrets.Add(new SecretEntry { Label = entry.Key, Value = entry.LocalValue!, IsMaskedByDefault = true });
        }
        CaptureNoteBaselines();
        FlushSave();
        _diffStatus = $"Pulled {pullable.Count} key(s) from .env into '{rep.FolderName}'";
        RunDotEnvDiff();
    }

    private void OpenIntegrationsOverlay(IntegrationsTab tab)
    {
        if (_isLocked || _needsFirstRunSetup || _overlay == OverlayMode.SafeEject) return;
        _integrationsState.ActiveTab = tab;
        _overlay = OverlayMode.Integrations;
        RebuildAll();
    }

    private UIElement BuildIntegrationsView()
    {
        var activeProfile = _settings.EnsureActiveProfile();
        return SharedVaultUiBuilders.BuildIntegrationsOverlay(
            state: _integrationsState,
            settings: _settings,
            activeNotes: ActiveNotes,
            allFolders: AllFolderNames,
            isReadOnly: _isReadOnly,
            cliBinaryName: "nook-portable-cli.exe",
            customVaultPath: activeProfile.VaultPath,
            theme: EffectiveTheme,
            p: Palette,
            uiFont: UiFont,
            monoFont: MonoFont,
            onClose: () => { _overlay = OverlayMode.None; RebuildAll(); },
            onRefresh: RebuildMainContent,
            onSaveSettings: () =>
            {
                if (_isReadOnly) return;
                TrySaveSettings("Save integration settings");
            },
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
        if (_isReadOnly)
        {
            _integrationsState.GuardStatus = "Installing git pre-commit hooks is blocked in read-only mode.";
            RebuildMainContent();
            return;
        }
        var path = _integrationsState.GuardRepoPath.Trim();
        if (string.IsNullOrEmpty(path))
        {
            _integrationsState.GuardStatus = "Select a Git repository path before installing the pre-commit hook.";
            RebuildMainContent();
            return;
        }
        var res = RepoSecretGuard.InstallPreCommitHook(path, force: false, preferredCliBinary: "nook-portable-cli.exe");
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
        if (_isReadOnly)
        {
            _integrationsState.CloudStatus = "Pushing secrets to cloud providers is blocked in read-only mode.";
            RebuildMainContent();
            return;
        }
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

            var pre = CloudSecretBridge.ValidatePushPreconditions(target, apply: true, confirmProd, isReadOnly: _isReadOnly);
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
            var res = await Task.Run(() => CloudSecretBridge.ExecutePushAsync(target, vars, apply: true, confirmProdTarget: confirmProd, isReadOnly: _isReadOnly));
            _integrationsState.LastCloudDiffPlan = res.Plan;
            _integrationsState.CloudStatus = res.Message;
            if (res.Succeeded && !res.WasDryRun && res.PushedKeyCount > 0 && !_isReadOnly)
            {
                TrySaveSettings("Save cloud bridge SHA-256 fingerprints");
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
