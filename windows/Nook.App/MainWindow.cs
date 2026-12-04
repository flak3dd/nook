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
    private enum OverlayMode { None, Settings, SmartImport, EndpointEditor, SecretLifecycle, SecurityHealth, ConflictRecovery, Integrations }
    private enum SmartImportTab { Paste, DirectoryScan, VaultImport, EnvDiff }
    private enum SettingsTab { General, Appearance, Security, BackupRecovery, Advanced }

    private VaultStore _vaultStore = new();
    private readonly SettingsStore _settingsStore = new();
    private readonly WindowsClipboardService _clipboard = new();
    private readonly EndpointProbeService _prober = new();
    private VaultSyncGuard _syncGuard = new();
    private readonly UnlockRateLimiter _rateLimiter = new();
    private readonly EventWaitHandle _summonEvent;

    private AppSettings _settings;
    private VaultProtectionMode _protectionMode;
    private VaultSessionKey? _sessionKey;
    private string? _selectedKeyfilePath;
    private byte[]? _selectedKeyfileBytes;
    private readonly HashSet<string> _travelSelectedFolders = new(StringComparer.OrdinalIgnoreCase);
    private bool _travelIncludeQuickLaunch;
    private List<NoteItem> _notes = [];
    private List<QuickLaunchItem> _quickLaunchItems = [];
    private readonly List<Guid> _purgedNoteIds = [];
    private readonly Dictionary<Guid, EndpointHealthStatus> _endpointStatuses = [];
    private readonly Dictionary<Guid, string> _baselineSecretValues = [];
    private readonly Dictionary<Guid, (string Title, string Body, string? Folder)> _baselineNoteSnapshots = [];
    private readonly HashSet<Guid> _revealedSecretIds = [];
    private readonly HashSet<string> _collapsedFolders = new(StringComparer.OrdinalIgnoreCase);

    private Guid? _selectedNoteId;
    private string _searchQuery = string.Empty;
    private VaultNavigation _navigation = VaultNavigation.All;
    private NoteListSortOrder _sortOrder = NoteListSortOrder.UpdatedDescending;
    private NoteListFilter _listFilter = NoteListFilter.All;
    private WorkspaceColumnLayout _currentLayout = WorkspaceColumnLayout.ThreeColumn;
    private bool _isRailDrawerOpen;
    private bool _narrowShowsDetail;
    private SettingsTab _settingsTab = SettingsTab.General;
    private bool _isLocked;
    // A failed save prevents a real lock. The document and session key remain in memory.
    private bool _lockBlockedBySaveFailure;
    private bool _lockDeferredByDialog;
    private bool MustConcealVault => _lockBlockedBySaveFailure || _lockDeferredByDialog;
    private string? _lockSaveError;
    private bool _isSaving;
    private bool _hasUnsavedEdits;
    private bool _isBiometricVerifying;
    private BackupVerificationResult? _lastBackupVerification;
    private string? _lastBackupVerificationError;
    private bool _isQuitting;
    private bool _isPinned;
    private bool _isPreviewMode;
    private bool _isRecordingHotKey;
    private bool _isPresentingDialog;
    private bool _hasLoadedVault;
    private bool _smartSortIncludeEmpty = true;
    private OverlayMode _overlay = OverlayMode.None;
    private string? _hotKeyError;
    private string? _vaultError;
    private string? _unlockError;
    private string? _syncWarning;
    private bool _syncCheckInProgress;
    private string? _smartBanner;
    private bool IsViewingTrash => _navigation.Kind == VaultNavigationKind.Trash;

    // Breach check & .env diff state
    private List<BreachCheckFinding> _breachFindings = [];
    private bool _isCheckingBreaches;
    private string? _breachError;
    private string _diffFolder = string.Empty;
    private string _diffEnvPath = string.Empty;
    private DotEnvDiffReport? _diffReport;
    private string? _diffStatus;
    private string _importFolderOverride = string.Empty;
    private string? _importStatus;
    private readonly IntegrationsOverlayState _integrationsState = new();

    private NoteItem? _undoPreviousNote;
    private List<Guid>? _undoCreatedIds;

    // Context for inline modal sheets
    private QuickLaunchItem? _editingEndpoint;
    private string _editingEndpointTitle = string.Empty;
    private string _editingEndpointAddress = string.Empty;
    private QuickLaunchKind _editingEndpointKind = QuickLaunchKind.Server;
    private QuickLaunchColor? _editingEndpointColor;
    private (Guid NoteId, Guid SecretId)? _lifecycleTarget;

    // Smart Import overlay state
    private SmartImportTab _smartImportTab = SmartImportTab.Paste;
    private bool _smartImportDirTab => _smartImportTab == SmartImportTab.DirectoryScan;
    private string _scanDirPath = string.Empty;
    private string _scanFolderName = string.Empty;
    private bool _scanCodeForApiKeys = true;
    private bool _scanIncludeExamples;
    private bool _isScanningDir;
    private DirectoryScanResult? _scanResult;
    private HashSet<Guid> _selectedScannedIds = [];
    private string? _scanError;

    private IntPtr _hwnd;
    private IntPtr _previousForegroundHwnd;
    private DateTimeOffset? _lastHiddenAt;
    private long? _hiddenAtTickCount;
    private Forms.NotifyIcon? _trayIcon;
    private CancellationTokenSource? _probeCts;
    private readonly DispatcherTimer _saveDebounceTimer;
    private readonly DispatcherTimer _totpTickTimer;
    private readonly DispatcherTimer _idleLockTimer;
    private readonly DispatcherTimer _syncCheckTimer;
    private readonly List<(SecretEntry Entry, TextBlock CodeText, TextBlock CountdownText)> _liveTotpBindings = [];

    // Memoized derived vault indices (invalidated via InvalidateVaultCaches)
    private int _vaultVersion;
    private int _cachedActiveVer = -1;
    private List<NoteItem> _cachedActiveNotes = [];
    private int _cachedTrashedVer = -1;
    private List<NoteItem> _cachedTrashedNotes = [];
    private int _cachedReusedVer = -1;
    private HashSet<Guid> _cachedReusedIds = [];

    // Root UI containers rebuilt/styled dynamically
    private readonly Border _outerFrame = new();
    private readonly Grid _rootGrid = new();
    private readonly Border _toolbarHost = new();
    private readonly Border _recoveryBannerHost = new();
    private readonly Border _mainContentHost = new();
    private readonly Border _quickLaunchHost = new();
    private readonly Border _footerHost = new();
    private Border? _railHost;
    private Border? _listHost;
    private Border? _editorHost;
    private WpfTextBox? _searchBox;
    private TextBlock? _quickPasteChipText;
    private Border? _quickPasteChipBorder;
    private StackPanel? _secretsStackHost;

    private static readonly WpfFontFamily MonoFont = new("Cascadia Mono, Consolas, Courier New");
    private static readonly WpfFontFamily UiFont = new("Segoe UI Variable Display, Segoe UI");

    private PastelTheme EffectiveTheme => _settings.EffectiveTheme(WindowsSystemThemeHelper.IsSystemDarkMode());
    private PastelPalette Palette => EffectiveTheme.Palette();

    private static VaultStore CreateVaultStoreForProfile(VaultProfile profile)
    {
        if (!string.IsNullOrWhiteSpace(profile.VaultPath))
        {
            var fullVault = Path.GetFullPath(profile.VaultPath);
            var keyPath = fullVault + ".dpapikey";
            return new VaultStore(fullVault, new DpapiMasterKeyStore(keyPath));
        }
        return new VaultStore();
    }

    public MainWindow(EventWaitHandle summonEvent, bool startHidden)
    {
        _summonEvent = summonEvent;
        _settings = _settingsStore.Load();
        var activeProfile = _settings.EnsureActiveProfile();
        _vaultStore = CreateVaultStoreForProfile(activeProfile);
        _protectionMode = SafeDetectProtectionMode();
        _isLocked = _protectionMode == VaultProtectionMode.Passphrase ||
            (_protectionMode == VaultProtectionMode.Keychain && _settings.RequireBiometricUnlock && WindowsHelloService.CheckAvailability().IsAvailable);

        Title = "Nook";
        Width = 1024;
        Height = 660;
        MinWidth = 680;
        MinHeight = 410;
        _currentLayout = WorkspaceColumnLayoutHelper.ForWidth(Width);
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = WpfBrushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        FontFamily = UiFont;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _saveDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        _saveDebounceTimer.Tick += (_, _) =>
        {
            _saveDebounceTimer.Stop();
            FlushSave();
        };

        _totpTickTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _totpTickTimer.Tick += (_, _) =>
        {
            if (IsVisible && !_isLocked && _overlay == OverlayMode.None)
            {
                RefreshLiveTotpLabelsInPlace();
            }
        };

        _idleLockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _idleLockTimer.Tick += (_, _) =>
        {
            if (!_isLocked && _lockDeferredByDialog && !_isPresentingDialog)
            {
                LockNow();
            }
            else if (!_isLocked && !MustConcealVault && _hasLoadedVault && (int)_settings.AutoLock > 0)
            {
                var timeout = (int)_settings.AutoLock;
                var hiddenDeadlineReached = !IsVisible && HiddenDeadlineReached(timeout, _lastHiddenAt,
                    _hiddenAtTickCount, DateTimeOffset.UtcNow, Environment.TickCount64);
                if (hiddenDeadlineReached || Win32Interop.GetSystemIdleTime().TotalSeconds >= timeout)
                {
                    LockNow();
                }
            }
        };
        _idleLockTimer.Start();

        // This desktop has no FileSystemWatcher. Poll off the UI thread instead; this
        // reports changes only and never merges or replaces a vault automatically.
        _syncCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _syncCheckTimer.Tick += (_, _) => CheckVaultSyncInBackground();
        _syncCheckTimer.Start();

        _clipboard.StatusChanged += RebuildFooter;

        BuildWindowSkeleton();
        if (!_isLocked) LoadVaultIfNeeded();
        RebuildAll();

        Loaded += OnWindowLoaded;
        SizeChanged += OnWindowSizeChanged;
        Deactivated += OnWindowDeactivated;
        PreviewKeyDown += OnPreviewKeyDown;
        Closing += (_, e) =>
        {
            if (_isQuitting) return;
            e.Cancel = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(QuitApplication));
        };

        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        InitializeSystemTray();
        ListenForExternalSummon();

        if (!startHidden)
        {
            ShowSummonedPanel();
        }
        else
        {
            MarkHidden();
            if (_settings.AutoLock == AutoLockDuration.Immediately && !_isLocked) LockNow();
            // Ensure HWND exists for global RegisterHotKey even when starting hidden in system tray
            var helper = new WindowInteropHelper(this);
            _hwnd = helper.EnsureHandle();
            AttachWndProcHook();
            RegisterConfiguredHotKey();
            Win32Interop.ApplyScreenCaptureProtection(_hwnd, _settings.HideFromScreenShare);
        }
    }

    private VaultProtectionMode SafeDetectProtectionMode()
    {
        try { return _vaultStore.CurrentProtectionMode(); }
        catch { return VaultProtectionMode.Keychain; }
    }

    private void InvalidateVaultCaches() => _vaultVersion++;

    private void RefreshLiveTotpLabelsInPlace()
    {
        if (_liveTotpBindings.Count == 0) return;
        var p = Palette;
        foreach (var (entry, codeTb, countdownTb) in _liveTotpBindings)
        {
            if (TotpGenerator.SnapshotFor(entry) is { } snap)
            {
                codeTb.Text = $"⏱ {snap.FormattedCode}";
                countdownTb.Text = $"{snap.SecondsRemaining}s";
                countdownTb.Foreground = snap.SecondsRemaining <= 5 ? WpfBrushes.DarkOrange : BrushOf(p.SecondaryInk);
            }
        }
    }

    private List<NoteItem> ActiveNotes
    {
        get
        {
            if (_cachedActiveVer != _vaultVersion)
            {
                _cachedActiveNotes = _notes.Where(n => !n.IsTrashed).ToList();
                _cachedActiveVer = _vaultVersion;
            }
            return _cachedActiveNotes;
        }
    }

    private List<NoteItem> TrashedNotes
    {
        get
        {
            if (_cachedTrashedVer != _vaultVersion)
            {
                _cachedTrashedNotes = _notes.Where(n => n.IsTrashed).OrderByDescending(n => n.DeletedAt).ToList();
                _cachedTrashedVer = _vaultVersion;
            }
            return _cachedTrashedNotes;
        }
    }

    private HashSet<Guid> ReusedSecretIds
    {
        get
        {
            if (_cachedReusedVer != _vaultVersion)
            {
                _cachedReusedIds = VaultHygiene.ReusedSecretIds(ActiveNotes);
                _cachedReusedVer = _vaultVersion;
            }
            return _cachedReusedIds;
        }
    }

    private List<NoteItem> FilteredNotes => VaultNoteListQuery.FilterAndSort(
        _notes,
        _navigation,
        _searchQuery,
        _listFilter,
        _sortOrder,
        ReusedSecretIds);

    private List<string> AllFolderNames => ActiveNotes
        .Select(n => n.NormalizedFolder)
        .Where(f => !string.IsNullOrWhiteSpace(f))
        .Cast<string>()
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
        .ToList();

    private VaultSavePhase CurrentSavePhase() =>
        VaultSavePhase.Resolve(_isSaving, _hasUnsavedEdits, _vaultError ?? _syncWarning);

    private NoteItem? SelectedNote => _selectedNoteId.HasValue
        ? _notes.FirstOrDefault(n => n.Id == _selectedNoteId.Value)
        : null;

    // MARK: - Window & Win32 Lifecycle

    private void BuildWindowSkeleton()
    {
        _outerFrame.CornerRadius = new CornerRadius(18);
        _outerFrame.BorderThickness = new Thickness(1.2);
        _outerFrame.Margin = new Thickness(10);
        _outerFrame.Effect = new DropShadowEffect
        {
            BlurRadius = 22,
            ShadowDepth = 6,
            Opacity = 0.20,
            Color = MediaColor.FromRgb(38, 24, 48)
        };

        _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Grid.SetRow(_toolbarHost, 0);
        Grid.SetRow(_recoveryBannerHost, 1);
        Grid.SetRow(_mainContentHost, 2);
        Grid.SetRow(_quickLaunchHost, 3);
        Grid.SetRow(_footerHost, 4);

        _rootGrid.Children.Add(_toolbarHost);
        _rootGrid.Children.Add(_recoveryBannerHost);
        _rootGrid.Children.Add(_mainContentHost);
        _rootGrid.Children.Add(_quickLaunchHost);
        _rootGrid.Children.Add(_footerHost);

        _outerFrame.Child = _rootGrid;
        Content = _outerFrame;

        _toolbarHost.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 1) { try { DragMove(); } catch { } }
        };
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var nextLayout = WorkspaceColumnLayoutHelper.ForWidth(e.NewSize.Width);
        if (nextLayout != _currentLayout)
        {
            _currentLayout = nextLayout;
            if (nextLayout == WorkspaceColumnLayout.ThreeColumn)
            {
                _isRailDrawerOpen = false;
                _narrowShowsDetail = false;
            }
            if (!_isLocked && !MustConcealVault && _overlay == OverlayMode.None)
            {
                RebuildMainContent();
            }
        }
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        AttachWndProcHook();
        RegisterConfiguredHotKey();
        Win32Interop.ApplyScreenCaptureProtection(_hwnd, _settings.HideFromScreenShare);
        Win32Interop.ApplyRoundedCornersIfSupported(_hwnd);
        _totpTickTimer.Start();
        FocusSearchBox();
    }

    private bool _wndProcHooked;
    private void AttachWndProcHook()
    {
        if (_wndProcHooked || _hwnd == IntPtr.Zero) return;
        if (HwndSource.FromHwnd(_hwnd) is { } src)
        {
            src.AddHook(WndProc);
            _wndProcHooked = true;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Interop.WmHotkey && wParam.ToInt32() == Win32Interop.HotkeyId && !_isRecordingHotKey)
        {
            TogglePanel();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void RegisterConfiguredHotKey()
    {
        if (_hwnd == IntPtr.Zero) return;
        Win32Interop.TryRegisterShortcut(_hwnd, _settings.SummonShortcut, out _hotKeyError);
    }

    private void ListenForExternalSummon()
    {
        Task.Run(() =>
        {
            while (true)
            {
                _summonEvent.WaitOne();
                Dispatcher.Invoke(ShowSummonedPanel);
            }
        });
    }

    private void InitializeSystemTray()
    {
        _trayIcon = new Forms.NotifyIcon
        {
            Text = $"Nook ({_settings.SummonShortcut.DisplayString})",
            Visible = true,
            Icon = LoadEmbeddedAppIcon()
        };

        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                Dispatcher.Invoke(TogglePanel);
            }
        };

        var menu = new Forms.ContextMenuStrip();
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            var header = new Forms.ToolStripMenuItem($"Nook v{AppSettings.AppVersion}") { Enabled = false };
            menu.Items.Add(header);
            menu.Items.Add(new Forms.ToolStripSeparator());

            var toggleLabel = IsVisible
                ? $"Hide Nook ({_settings.SummonShortcut.DisplayString})"
                : $"Show Nook ({_settings.SummonShortcut.DisplayString})";
            menu.Items.Add(toggleLabel, null, (_, _) => Dispatcher.Invoke(TogglePanel));
            if (!_isLocked && !MustConcealVault)
            {
                menu.Items.Add("New Note (Ctrl+N)", null, (_, _) => Dispatcher.Invoke(() => { ShowSummonedPanel(); CreateNewNote(); }));
                menu.Items.Add("Smart Credential Import… (Ctrl+Shift+N)", null, (_, _) => Dispatcher.Invoke(() => { ShowSummonedPanel(); if (!_isLocked && !MustConcealVault) { _overlay = OverlayMode.SmartImport; RebuildAll(); } }));
                menu.Items.Add("Preferences, Backups & CLI… (Ctrl+,)", null, (_, _) => Dispatcher.Invoke(() => { ShowSummonedPanel(); if (!_isLocked && !MustConcealVault) { _overlay = OverlayMode.Settings; RebuildAll(); } }));
            }
            if (!_isLocked)
            {
                menu.Items.Add(MustConcealVault ? "Retry Save and Lock" : "Lock Vault (Ctrl+L)", null, (_, _) => Dispatcher.Invoke(LockNow));
            }
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Quit Nook", null, (_, _) => Dispatcher.Invoke(QuitApplication));
        };
        _trayIcon.ContextMenuStrip = menu;
    }

    private static System.Drawing.Icon LoadEmbeddedAppIcon()
    {
        var asm = Assembly.GetExecutingAssembly();
        var resName = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("Nook.ico", StringComparison.OrdinalIgnoreCase));
        if (resName is not null)
        {
            using var stream = asm.GetManifestResourceStream(resName);
            if (stream is not null) return new System.Drawing.Icon(stream);
        }
        return System.Drawing.SystemIcons.Shield;
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff)
        {
            Dispatcher.Invoke(() =>
            {
                LockNow();
                HidePanel(restoreFocus: false);
            });
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
        {
            Dispatcher.Invoke(() =>
            {
                LockNow();
                HidePanel(restoreFocus: false);
            });
        }
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (IsVisible &&
            _settings.HideOnOutsideClick &&
            !_isPinned &&
            !_isRecordingHotKey &&
            !_isPresentingDialog &&
            _overlay is not OverlayMode.EndpointEditor and not OverlayMode.SecretLifecycle)
        {
            HidePanel(restoreFocus: false);
        }
    }

    public void TogglePanel()
    {
        if (IsVisible) HidePanel(restoreFocus: true);
        else ShowSummonedPanel();
    }

    private void MarkHidden()
    {
        _lastHiddenAt = DateTimeOffset.UtcNow;
        _hiddenAtTickCount = Environment.TickCount64;
    }

    private static bool HiddenDeadlineReached(int timeoutSeconds, DateTimeOffset? hiddenAt, long? hiddenAtTicks, DateTimeOffset now, long nowTicks)
    {
        if (!hiddenAt.HasValue || timeoutSeconds < 0) return false;
        if (timeoutSeconds == 0) return true;
        return (now - hiddenAt.Value).TotalSeconds >= timeoutSeconds ||
            (hiddenAtTicks.HasValue && nowTicks - hiddenAtTicks.Value >= (long)timeoutSeconds * 1000);
    }

    public void ShowSummonedPanel()
    {
        var fg = Win32Interop.GetForegroundWindow();
        if (fg != IntPtr.Zero && fg != _hwnd)
        {
            _previousForegroundHwnd = fg;
        }

        if (!_isLocked && !MustConcealVault && _lastHiddenAt.HasValue)
        {
            var timeout = (int)_settings.AutoLock;
            if (HiddenDeadlineReached(timeout, _lastHiddenAt, _hiddenAtTickCount, DateTimeOffset.UtcNow, Environment.TickCount64))
            {
                LockNow();
            }
        }

        _lastHiddenAt = null;
        _hiddenAtTickCount = null;
        if (!_isLocked && !MustConcealVault)
        {
            LoadVaultIfNeeded();
            if (SelectedNote is null) _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
            _ = RefreshEndpointHealthAsync();
        }

        Win32Interop.ForceForegroundWindow(this);
        _totpTickTimer.Start();
        RebuildAll();
        FocusSearchBox();
    }

    public void HidePanel(bool restoreFocus)
    {
        if (!IsVisible) return;
        if (!_isLocked && !MustConcealVault)
        {
            if (_settings.AutoLock == AutoLockDuration.Immediately) LockNow();
            else FlushSave();
        }
        _probeCts?.Cancel();
        _revealedSecretIds.Clear();
        _overlay = OverlayMode.None;
        _isRecordingHotKey = false;
        MarkHidden();

        Hide();
        if (restoreFocus && _previousForegroundHwnd != IntPtr.Zero)
        {
            var target = _previousForegroundHwnd;
            _previousForegroundHwnd = IntPtr.Zero;
            Win32Interop.RestorePreviousWindow(target);
        }
    }

    private void QuitApplication()
    {
        if (_isPresentingDialog)
        {
            try { _trayIcon?.ShowBalloonTip(5000, "Quit cancelled", "Close the open dialog before quitting Nook.", Forms.ToolTipIcon.Warning); }
            catch { }
            return;
        }
        if (!FlushSave())
        {
            ShowSaveFailure("Quit cancelled", "Nook is still running and your changes remain in memory. Fix the save error and try again. A forced exit or system shutdown may lose these changes.");
            return;
        }

        _isQuitting = true;
        _idleLockTimer.Stop();
        _totpTickTimer.Stop();
        _syncCheckTimer.Stop();
        if (_hwnd != IntPtr.Zero) Win32Interop.UnregisterHotKey(_hwnd, Win32Interop.HotkeyId);
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _sessionKey?.Wipe();
        if (_selectedKeyfileBytes is not null) CryptographicOperations.ZeroMemory(_selectedKeyfileBytes);
        System.Windows.Application.Current.Shutdown();
    }

    private void ShowSaveFailure(string title, string explanation)
    {
        var wasPresentingDialog = _isPresentingDialog;
        _isPresentingDialog = true;
        try
        {
            System.Windows.MessageBox.Show($"{explanation}\n\n{_vaultError}", title,
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _isPresentingDialog = wasPresentingDialog; }
    }

    // MARK: - Vault & Security Operations

    private static string? InspectSyncWarning(VaultStore store, VaultSyncGuard guard)
    {
        try
        {
            // These APIs only inspect the disk; they do not consume the document or key.
            var placeholder = new VaultDocument();
            guard.PullExternalUpdatesIfChanged(store, placeholder, null);
            guard.ScanAndMergeConflictCopies(store, placeholder, null);
            return null;
        }
        catch (Exception ex)
        {
            return $"{ex.Message}\n\nAutomatic merging is disabled. Preserve all vault files and resolve the conflict manually. Until then, keep Nook open: unsaved changes and key material remain in memory.";
        }
    }

    private static string? RecordAndInspectSyncWarning(VaultStore store, VaultSyncGuard guard)
    {
        try { guard.RecordKnownDiskState(store.VaultPath); }
        catch (Exception ex)
        {
            return $"Could not record the vault revision: {ex.Message} Keep Nook open and preserve all vault files.";
        }
        return InspectSyncWarning(store, guard);
    }

    private async void CheckVaultSyncInBackground()
    {
        if (_syncCheckInProgress || _isQuitting || _isLocked || !_hasLoadedVault) return;
        _syncCheckInProgress = true;
        var store = _vaultStore;
        var guard = _syncGuard;
        try
        {
            var warning = await Task.Run(() => InspectSyncWarning(store, guard));
            // A lock or profile switch may have happened while the disk was being checked.
            if (_isQuitting || _isLocked || !_hasLoadedVault ||
                !ReferenceEquals(store, _vaultStore) || !ReferenceEquals(guard, _syncGuard)) return;
            if (_syncWarning != warning)
            {
                _syncWarning = warning;
                RebuildRecoveryBanner();
                RebuildFooter();
            }
        }
        catch (Exception ex)
        {
            if (!_isQuitting && !_isLocked && _hasLoadedVault && ReferenceEquals(store, _vaultStore))
            {
                _syncWarning = $"Could not check vault synchronization: {ex.Message} Keep Nook open and preserve all vault files.";
                RebuildRecoveryBanner();
                RebuildFooter();
            }
        }
        finally { _syncCheckInProgress = false; }
    }

    private void EnsureSyncSafeBeforeWrite(VaultDocument document)
    {
        _syncGuard.PullExternalUpdatesIfChanged(_vaultStore, document, _sessionKey);
        _syncGuard.ScanAndMergeConflictCopies(_vaultStore, document, _sessionKey);
    }

    private void LoadVaultIfNeeded()
    {
        if (_hasLoadedVault) return;
        if (_protectionMode == VaultProtectionMode.Passphrase && _sessionKey is null)
        {
            _isLocked = true;
            return;
        }

        try
        {
            var doc = _vaultStore.LoadOrInitialize();
            _notes = doc.Notes;
            _quickLaunchItems = doc.QuickLaunchItems;
            _hasLoadedVault = true;
            _syncWarning = RecordAndInspectSyncWarning(_vaultStore, _syncGuard);
            InvalidateVaultCaches();
            _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
            CaptureSecretBaselines();
            _vaultError = null;
            _unlockError = null;
            // Do not mutate the loaded document while a conflict is unresolved.
            var purged = _syncWarning is null ? doc.PurgeExpiredTrash(30) : 0;
            _purgedNoteIds.Clear();
            _purgedNoteIds.AddRange(doc.PurgedNoteIds);
            if (purged > 0) ScheduleSave();
            try { NotifyExpiringTokensIfNeeded(); } catch { /* A changed header is reported by the sync check. */ }
            _ = RefreshEndpointHealthAsync();
        }
        catch (VaultStoreException ex) when (ex.Kind == VaultStoreErrorKind.RequiresMasterPassphrase)
        {
            _protectionMode = VaultProtectionMode.Passphrase;
            _isLocked = true;
        }
        catch (Exception ex)
        {
            _vaultError = $"Vault could not be loaded: {ex.Message} Preserve all vault files and resolve the problem before retrying.";
            if (_hasLoadedVault)
            {
                // A decrypted document is already in memory: do not pretend it is locked.
                _isLocked = false;
                _lockBlockedBySaveFailure = true;
                _lockSaveError = _vaultError;
            }
            else
            {
                _isLocked = true;
                _unlockError = _vaultError;
            }
        }
    }

    private void NotifyExpiringTokensIfNeeded()
    {
        var report = VaultHealthAuditor.Audit(_notes, _sessionKey?.Header ?? _vaultStore.InspectCurrentHeader());
        if (report.UrgentExpiry7DaysCount > 0 && _trayIcon is not null)
        {
            try
            {
                _trayIcon.ShowBalloonTip(
                    4500,
                    "Nook Security Alert",
                    $"{report.UrgentExpiry7DaysCount} token(s) expired or expiring within 7 days. Open 🛡 Health to review.",
                    Forms.ToolTipIcon.Warning);
            }
            catch { }
        }
    }

    private void LockNow()
    {
        if (_isLocked) return;
        if (_isPresentingDialog)
        {
            // A modal operation can resume and mutate the vault after its nested dispatcher returns.
            _lockDeferredByDialog = true;
            _probeCts?.Cancel();
            _revealedSecretIds.Clear();
            RebuildAll();
            try { _trayIcon?.ShowBalloonTip(5000, "Nook is not locked", "Close the open dialog so Nook can save and lock. Key material remains in memory.", Forms.ToolTipIcon.Warning); }
            catch { }
            return;
        }
        _lockDeferredByDialog = false;
        if (!FlushSave())
        {
            // This privacy screen is not a lock: the key and edits remain in memory.
            _lockBlockedBySaveFailure = true;
            _lockSaveError = _vaultError;
            _probeCts?.Cancel();
            _revealedSecretIds.Clear();
            _overlay = OverlayMode.None;
            RebuildAll();
            try
            {
                _trayIcon?.ShowBalloonTip(5000, "Nook could not lock",
                    "Save failed. Changes and key material remain in memory. Open Nook to retry.", Forms.ToolTipIcon.Warning);
            }
            catch { }
            return;
        }

        _lockBlockedBySaveFailure = false;
        _lockSaveError = null;
        _probeCts?.Cancel();
        _endpointStatuses.Clear();
        _revealedSecretIds.Clear();
        _baselineSecretValues.Clear();
        _baselineNoteSnapshots.Clear();
        _undoPreviousNote = null;
        _undoCreatedIds = null;
        _smartBanner = null;
        _notes.Clear();
        _quickLaunchItems.Clear();
        _liveTotpBindings.Clear();
        _cachedActiveNotes.Clear();
        _cachedTrashedNotes.Clear();
        InvalidateVaultCaches();
        _selectedNoteId = null;
        _searchQuery = string.Empty;
        _sessionKey?.Wipe();
        _sessionKey = null;
        if (_selectedKeyfileBytes is not null) CryptographicOperations.ZeroMemory(_selectedKeyfileBytes);
        _selectedKeyfileBytes = null;
        _selectedKeyfilePath = null;
        _hasLoadedVault = false;
        _isLocked = true;
        _hasUnsavedEdits = false;
        _isSaving = false;
        _syncWarning = null;
        _overlay = OverlayMode.None;
        RebuildAll();
    }

    private async Task UnlockWithWindowsHelloAsync()
    {
        if (_isBiometricVerifying || !_isLocked || _protectionMode != VaultProtectionMode.Keychain) return;
        var status = WindowsHelloService.CheckAvailability();
        if (!status.IsAvailable)
        {
            _unlockError = status.Detail;
            RebuildMainContent();
            return;
        }

        _isBiometricVerifying = true;
        _unlockError = null;
        RebuildMainContent();
        try
        {
            _isPresentingDialog = true;
            var result = await WindowsHelloService.VerifyUserAsync(
                _hwnd,
                $"Verify your identity to unlock your Nook vault ({_settings.EnsureActiveProfile().Name}).");
            _isPresentingDialog = false;

            if (!result.Verified)
            {
                _unlockError = result.Message;
                RebuildMainContent();
                return;
            }

            UnlockLockedVault(passwordInput: null, biometricVerified: true);
        }
        finally
        {
            _isPresentingDialog = false;
            _isBiometricVerifying = false;
            if (_isLocked) RebuildMainContent();
        }
    }

    private void UnlockLockedVault(string? passwordInput, bool biometricVerified = false)
    {
        var cooldown = _rateLimiter.RemainingCooldownSeconds();
        if (cooldown > 0)
        {
            _unlockError = $"Too many failed attempts. Try again in {cooldown}s.";
            RebuildMainContent();
            return;
        }

        if (_protectionMode == VaultProtectionMode.Passphrase)
        {
            if (string.IsNullOrEmpty(passwordInput)) return;
            (VaultDocument Document, VaultSessionKey Session) unlocked;
            try
            {
                unlocked = _vaultStore.UnlockWithPassphrase(passwordInput, _selectedKeyfileBytes ?? ReadOnlySpan<byte>.Empty);
            }
            catch (VaultCryptoException ex) when (ex.Kind == VaultCryptoErrorKind.InvalidPassphraseOrCorrupted)
            {
                var penalty = _rateLimiter.RecordFailure();
                _unlockError = penalty > 0 ? $"{ex.Message} (locked {penalty}s)" : ex.Message;
                RebuildMainContent();
                return;
            }
            catch (Exception ex)
            {
                _unlockError = $"Could not open the vault: {ex.Message} Preserve all vault files and retry after resolving the problem.";
                RebuildMainContent();
                return;
            }

            _rateLimiter.RecordSuccess();
            _sessionKey?.Dispose();
            _sessionKey = unlocked.Session;
            _notes = unlocked.Document.Notes;
            _quickLaunchItems = unlocked.Document.QuickLaunchItems;
            _purgedNoteIds.Clear();
            _purgedNoteIds.AddRange(unlocked.Document.PurgedNoteIds);
            _hasLoadedVault = true;
            _hasUnsavedEdits = false;
            try
            {
                _syncWarning = RecordAndInspectSyncWarning(_vaultStore, _syncGuard);
                InvalidateVaultCaches();
                _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
                CaptureSecretBaselines();
                _vaultError = null;
                try { NotifyExpiringTokensIfNeeded(); } catch { /* A changed header is reported by the sync check. */ }
            }
            catch (Exception ex)
            {
                _isLocked = false;
                _lockBlockedBySaveFailure = true;
                _lockSaveError = _vaultError = $"The vault opened, but initialization failed: {ex.Message} Changes and key material remain in memory.";
                RebuildAll();
                return;
            }
        }
        else
        {
            if (_settings.RequireBiometricUnlock && !biometricVerified && WindowsHelloService.CheckAvailability().IsAvailable)
            {
                _ = UnlockWithWindowsHelloAsync();
                return;
            }
            _hasLoadedVault = false;
            LoadVaultIfNeeded();
            if (!_hasLoadedVault || MustConcealVault) { RebuildAll(); return; }
            _hasUnsavedEdits = false;
        }

        _isLocked = false;
        _lastHiddenAt = null;
        _unlockError = null;
        _ = RefreshEndpointHealthAsync();
        RebuildAll();
        FocusSearchBox();
    }

    private void CaptureSecretBaselines()
    {
        _baselineSecretValues.Clear();
        _baselineNoteSnapshots.Clear();
        foreach (var n in _notes)
        {
            _baselineNoteSnapshots[n.Id] = (n.Title, n.Body, n.Folder);
            foreach (var s in n.Secrets.Where(s => !string.IsNullOrWhiteSpace(s.Value)))
            {
                _baselineSecretValues[s.Id] = s.Value;
            }
        }
    }

    private void CommitPendingRotations()
    {
        foreach (var note in _notes)
        {
            if (_baselineNoteSnapshots.TryGetValue(note.Id, out var snap) &&
                (snap.Title != note.Title || snap.Body != note.Body))
            {
                if (!string.IsNullOrWhiteSpace(snap.Body) || (snap.Title != "New Note" && snap.Title != "Untitled Note" && snap.Title != note.Title))
                {
                    if (Math.Abs(snap.Body.Trim().Length - note.Body.Trim().Length) >= 4 || snap.Title != note.Title)
                    {
                        note.RecordRevision(snap.Title, snap.Body, snap.Folder);
                    }
                }
            }
            _baselineNoteSnapshots[note.Id] = (note.Title, note.Body, note.Folder);

            foreach (var entry in note.Secrets)
            {
                var trimmed = entry.Value.Trim();
                if (_baselineSecretValues.TryGetValue(entry.Id, out var prev) &&
                    !string.IsNullOrWhiteSpace(prev) &&
                    !string.IsNullOrEmpty(trimmed) &&
                    prev != entry.Value)
                {
                    entry.RecordRotation(prev);
                }
                if (!string.IsNullOrEmpty(trimmed)) _baselineSecretValues[entry.Id] = entry.Value;
                else _baselineSecretValues.Remove(entry.Id);
            }
        }
    }

    private VaultDocument CurrentVaultDocument() => new()
    {
        Notes = _notes,
        QuickLaunchItems = _quickLaunchItems,
        PurgedNoteIds = _purgedNoteIds.ToList()
    };

    private void ScheduleSave()
    {
        if (!_hasLoadedVault) return;
        _hasUnsavedEdits = true;
        _saveDebounceTimer.Stop();
        _saveDebounceTimer.Start();
        RebuildFooter();
    }

    private bool FlushSave()
    {
        _saveDebounceTimer.Stop();
        if (!_hasLoadedVault)
        {
            if (_notes.Count == 0 && _quickLaunchItems.Count == 0) return true;
            _vaultError = "The vault is not loaded, so the in-memory changes cannot be saved. Keep Nook open.";
            RebuildRecoveryBanner();
            RebuildFooter();
            return false;
        }
        _isSaving = true;
        try
        {
            var document = CurrentVaultDocument();
            // Do not overwrite the primary while a conflict copy is unresolved. If
            // only the primary changed, SaveWithSyncMerge preserves pending ciphertext.
            _syncGuard.ScanAndMergeConflictCopies(_vaultStore, document, _sessionKey);
            CommitPendingRotations();
            var merged = _syncGuard.SaveWithSyncMerge(_vaultStore, document, _sessionKey);
            if (merged.DidMergeRemoteChanges)
            {
                _notes = merged.MergedDocument.Notes;
                _quickLaunchItems = merged.MergedDocument.QuickLaunchItems;
                _purgedNoteIds.Clear();
                _purgedNoteIds.AddRange(merged.MergedDocument.PurgedNoteIds);
                _smartBanner = $"🔄 Sync merged remote changes (+{merged.AddedNotes} new, ~{merged.UpdatedNotes} updated)";
            }
            _hasUnsavedEdits = false;
            _vaultError = null;
            _syncWarning = null;
            RebuildRecoveryBanner();
            RebuildFooter();
            return true;
        }
        catch (Exception ex)
        {
            _vaultError = ex.Message;
            RebuildRecoveryBanner();
            RebuildFooter();
            return false;
        }
        finally
        {
            _isSaving = false;
        }
    }

    private void ExportEncryptedRecoveryCopy()
    {
        if (_isLocked || MustConcealVault || !_hasLoadedVault) return;
        _isPresentingDialog = true;
        var password = WindowsPromptHelper.PromptPassword(
            this,
            "Export Encrypted Recovery Copy",
            "Enter a password (min 6 chars) to encrypt a standalone .nookbackup recovery copy of your in-memory vault without touching the primary vault file:");
        _isPresentingDialog = false;
        if (string.IsNullOrWhiteSpace(password)) return;

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save Encrypted Recovery Copy",
            FileName = $"nook-recovery-{DateTime.Now:yyyy-MM-dd-HHmmss}.nookbackup",
            Filter = "Nook Encrypted Backup (*.nookbackup)|*.nookbackup"
        };
        _isPresentingDialog = true;
        var ok = dlg.ShowDialog(this) == true;
        _isPresentingDialog = false;
        if (!ok) return;

        try
        {
            var bytes = _vaultStore.ExportEncryptedBackup(
                CurrentVaultDocument(),
                password,
                kdf: VaultKdfAlgorithm.Argon2id,
                keyfileBytes: _selectedKeyfileBytes ?? ReadOnlySpan<byte>.Empty);
            File.WriteAllBytes(dlg.FileName, bytes);
            _smartBanner = $"Exported encrypted recovery copy: {Path.GetFileName(dlg.FileName)}";
            RebuildFooter();
        }
        catch (Exception ex)
        {
            _vaultError = $"Recovery copy export failed: {ex.Message}";
            RebuildRecoveryBanner();
            RebuildFooter();
        }
    }

    private void KeepBothAndReloadDiskVault()
    {
        if (_isLocked || MustConcealVault || !_hasLoadedVault) return;
        string preservedPath;
        try
        {
            // Fail-closed: preserve encrypted local conflict copy BEFORE reloading or releasing in-memory edits.
            preservedPath = _vaultStore.PreservePendingConflict(CurrentVaultDocument(), _sessionKey);
        }
        catch (Exception ex)
        {
            _vaultError = $"Could not preserve encrypted local conflict copy ({ex.Message}). Your in-memory edits were kept open.";
            RebuildRecoveryBanner();
            RebuildFooter();
            return;
        }

        var preservedName = Path.GetFileName(preservedPath);
        if (_protectionMode == VaultProtectionMode.Keychain)
        {
            try
            {
                var activeProfile = _settings.EnsureActiveProfile();
                var freshStore = CreateVaultStoreForProfile(activeProfile);
                var freshDoc = freshStore.LoadOrInitialize();
                _vaultStore = freshStore;
                _syncGuard = new VaultSyncGuard();
                _notes = freshDoc.Notes;
                _quickLaunchItems = freshDoc.QuickLaunchItems;
                _purgedNoteIds.Clear();
                _purgedNoteIds.AddRange(freshDoc.PurgedNoteIds);
                _hasUnsavedEdits = false;
                _vaultError = null;
                _syncWarning = RecordAndInspectSyncWarning(_vaultStore, _syncGuard);
                InvalidateVaultCaches();
                _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
                CaptureSecretBaselines();
                _overlay = OverlayMode.None;
                _smartBanner = $"Preserved local copy '{preservedName}' and reloaded disk vault";
                RebuildAll();
            }
            catch (Exception ex)
            {
                _vaultError = $"Saved local copy '{preservedName}', but reloading disk vault failed: {ex.Message}";
                RebuildRecoveryBanner();
                RebuildFooter();
            }
            return;
        }

        // For Master Password vaults, safely lock after preserving the encrypted local copy so re-entering the passphrase authenticates the on-disk revision cleanly.
        _probeCts?.Cancel();
        _endpointStatuses.Clear();
        _revealedSecretIds.Clear();
        _baselineSecretValues.Clear();
        _baselineNoteSnapshots.Clear();
        _undoPreviousNote = null;
        _undoCreatedIds = null;
        _notes.Clear();
        _quickLaunchItems.Clear();
        _liveTotpBindings.Clear();
        InvalidateVaultCaches();
        _selectedNoteId = null;
        _searchQuery = string.Empty;
        _sessionKey?.Wipe();
        _sessionKey = null;
        _hasLoadedVault = false;
        _hasUnsavedEdits = false;
        _isLocked = true;
        _vaultError = null;
        _syncWarning = null;
        _overlay = OverlayMode.None;
        _vaultStore = CreateVaultStoreForProfile(_settings.EnsureActiveProfile());
        _syncGuard = new VaultSyncGuard();
        _unlockError = $"Preserved local edits to '{preservedName}'. Unlock to open the vault on disk.";
        RebuildAll();
    }

    // MARK: - Keyboard Shortcuts & Quick-Paste

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (MustConcealVault)
        {
            if (e.Key == Key.Escape) HidePanel(restoreFocus: true);
            else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.L) LockNow();
            else return; // Let the privacy-screen buttons receive normal keyboard input.
            e.Handled = true;
            return;
        }

        if (_isRecordingHotKey)
        {
            HandleHotKeyRecordingKeyDown(e);
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (_overlay != OverlayMode.None) { _overlay = OverlayMode.None; RebuildAll(); }
            else if (!string.IsNullOrEmpty(_searchQuery)) { _searchQuery = string.Empty; RebuildAll(); FocusSearchBox(); }
            else HidePanel(restoreFocus: true);
            e.Handled = true;
            return;
        }

        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

        if (ctrl && !shift && e.Key == Key.F) { FocusSearchBox(); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.F) { PromptCreateFolder(); e.Handled = true; }
        else if (ctrl && !shift && e.Key == Key.N) { _overlay = OverlayMode.None; CreateNewNote(); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.N) { OpenSmartImport(directoryTab: false); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.D) { OpenSmartImport(directoryTab: true); e.Handled = true; }
        else if (ctrl && e.Key == Key.OemComma) { _overlay = _overlay == OverlayMode.Settings ? OverlayMode.None : OverlayMode.Settings; RebuildAll(); e.Handled = true; }
        else if (ctrl && !shift && e.Key == Key.L) { LockNow(); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.C) { CopyPrimarySecret(); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.T) { CopyTotpSecret(); e.Handled = true; }
        else if (ctrl && !shift && e.Key is >= Key.D1 and <= Key.D9)
        {
            var idx = (int)e.Key - (int)Key.D1;
            if (!_isLocked && _overlay == OverlayMode.None && idx >= 0 && idx < _quickLaunchItems.Count)
            {
                OpenQuickLaunch(_quickLaunchItems[idx]);
                e.Handled = true;
            }
        }
    }

    private void PerformQuickPaste(bool keepOpen)
    {
        if (_isLocked || MustConcealVault) return;
        var note = SelectedNote ?? FilteredNotes.FirstOrDefault();
        if (note is null) return;

        if (note.BestMatchingSecret(_searchQuery) is { } secret)
        {
            CopySecretEntry(secret);
        }
        else if (!string.IsNullOrWhiteSpace(note.Body))
        {
            _clipboard.CopySecret(note.Body.Trim(), note.Title, _settings.ClipboardClear);
        }
        else return;

        if (_settings.QuickPasteAutoDismiss && !keepOpen)
        {
            _searchQuery = string.Empty;
            HidePanel(restoreFocus: true);
        }
    }

    private void CopySecretEntry(SecretEntry entry, bool forceRawSeed = false)
    {
        if (_isLocked || MustConcealVault || !_hasLoadedVault || string.IsNullOrEmpty(entry.Value)) return;
        var label = string.IsNullOrWhiteSpace(entry.Label) ? "Secret" : entry.Label;
        if (!forceRawSeed && TotpGenerator.SnapshotFor(entry) is { } snap)
        {
            _clipboard.CopySecret(snap.Code, $"{label} 2FA code", _settings.ClipboardClear);
            return;
        }
        _clipboard.CopySecret(entry.Value, label, _settings.ClipboardClear);
    }

    private void CopyPrimarySecret()
    {
        if (_isLocked || !_hasLoadedVault) return;
        if (SelectedNote?.BestMatchingSecret(_searchQuery) is { } s) CopySecretEntry(s);
    }

    private void CopyTotpSecret()
    {
        if (_isLocked || !_hasLoadedVault) return;
        if (SelectedNote?.Secrets.FirstOrDefault(s => TotpGenerator.ConfigurationFor(s) is not null) is { } totp)
        {
            CopySecretEntry(totp);
        }
    }

    private void CreateNewNote(string? folder = null)
    {
        if (_isLocked || MustConcealVault) return;
        var targetFolder = folder ?? (_navigation.Kind == VaultNavigationKind.Folder ? _navigation.FolderName : null);
        var now = DateTimeOffset.UtcNow;
        var note = new NoteItem
        {
            Title = "New Note",
            Folder = targetFolder,
            Mode = NoteMode.Basic,
            Category = NoteCategory.Note,
            IsPinned = folder is null && _navigation.Kind == VaultNavigationKind.Favorites,
            CreatedAt = now,
            UpdatedAt = now
        };
        _notes.Insert(0, note);
        if (note.NormalizedFolder is { } f)
        {
            _collapsedFolders.Remove(f);
            if (folder is not null) _navigation = VaultNavigation.ForFolder(f);
        }
        else if (_navigation.Kind == VaultNavigationKind.Trash)
        {
            _navigation = VaultNavigation.All;
        }
        _listFilter = NoteListFilter.All;
        _overlay = OverlayMode.None;
        _searchQuery = string.Empty;
        _selectedNoteId = note.Id;
        _narrowShowsDetail = true;
        _revealedSecretIds.Clear();
        ScheduleSave();
        RebuildAll();
    }

    private void PromptCreateFolder()
    {
        if (_isLocked || MustConcealVault) return;
        _isPresentingDialog = true;
        var rawName = WindowsPromptHelper.PromptText(
            this,
            "New Folder",
            "Enter a folder name (creates the folder with a starter note inside it):",
            string.Empty);
        _isPresentingDialog = false;
        var trimmed = rawName?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return;
        CreateNewNote(trimmed);
        _smartBanner = $"Created folder '{trimmed}'";
        RebuildFooter();
    }

    private void RenameFolder(string oldName)
    {
        if (_isLocked || MustConcealVault) return;
        _isPresentingDialog = true;
        var rawName = WindowsPromptHelper.PromptText(
            this,
            "Rename Folder",
            $"Enter a new name for folder '{oldName}':",
            oldName);
        _isPresentingDialog = false;
        var trimmed = rawName?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed) || string.Equals(trimmed, oldName, StringComparison.Ordinal)) return;

        var now = DateTimeOffset.UtcNow;
        foreach (var n in _notes.Where(n => !n.IsTrashed && string.Equals(n.NormalizedFolder, oldName, StringComparison.OrdinalIgnoreCase)))
        {
            n.Folder = trimmed;
            n.UpdatedAt = now;
        }
        if (_navigation.Kind == VaultNavigationKind.Folder &&
            string.Equals(_navigation.FolderName, oldName, StringComparison.OrdinalIgnoreCase))
        {
            _navigation = VaultNavigation.ForFolder(trimmed);
        }
        FlushSave();
        _smartBanner = $"Renamed folder '{oldName}' → '{trimmed}'";
        RebuildAll();
    }

    // MARK: - Quick Launch Health Probes

    private async Task RefreshEndpointHealthAsync()
    {
        if (!_hasLoadedVault || _isLocked || MustConcealVault) return;
        _probeCts?.Cancel();
        var cts = new CancellationTokenSource();
        _probeCts = cts;

        var snapshot = _quickLaunchItems.ToList();
        foreach (var item in snapshot) _endpointStatuses[item.Id] = EndpointHealthStatus.Checking();
        RebuildQuickLaunchBar();

        var tasks = snapshot.Select(async item =>
        {
            var st = await _prober.ProbeAsync(item, ct: cts.Token);
            if (!cts.Token.IsCancellationRequested)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    _endpointStatuses[item.Id] = st;
                    RebuildQuickLaunchBar();
                });
            }
        });
        await Task.WhenAll(tasks);
    }

    private void OpenQuickLaunch(QuickLaunchItem item)
    {
        var uri = item.ResolvedUri;
        if (uri is null)
        {
            _vaultError = $"Invalid IP or domain for '{item.Title}'.";
            RebuildFooter();
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo { FileName = uri.OriginalString, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _vaultError = ex.Message;
            RebuildFooter();
        }
    }

}
