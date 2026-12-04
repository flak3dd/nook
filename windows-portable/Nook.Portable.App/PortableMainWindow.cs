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
    private enum OverlayMode { None, Settings, SmartImport, EndpointEditor, SecurityHealth, ConflictRecovery, SafeEject, Integrations }
    private enum SmartImportTab { Paste, DirectoryScan, VaultImport, EnvDiff }
    private enum SettingsTab { General, Appearance, Security, BackupRecovery, Advanced }

    private readonly PortableWorkspace _workspace;
    private VaultStore _vaultStore;
    private readonly SettingsStore _settingsStore;
    private readonly WindowsClipboardService _clipboard = new();
    private readonly EndpointProbeService _prober = new();
    private VaultSyncGuard _syncGuard = new();
    private readonly UnlockRateLimiter _rateLimiter = new();
    private readonly PortableDriveContext _driveContext;
    private readonly EventWaitHandle _summonEvent;

    private AppSettings _settings;
    private VaultSessionKey? _sessionKey;
    private PortableIpcServer? _ipcServer;
    private FileSystemWatcher? _vaultWatcher;
    private bool _ipcAgentEnabled;
    private long _ipcGeneration;
    private int _osSessionLocked;
    private int _systemSuspending;
    private bool _isReadOnly;
    private readonly bool _commandLineReadOnly;
    private string? _persistedDocumentDigest;
    private string? _selectedKeyfilePath;
    private byte[]? _selectedKeyfileBytes;
    private readonly HashSet<string> _travelSelectedFolders = new(StringComparer.OrdinalIgnoreCase);
    private bool _travelIncludeQuickLaunch;
    private List<NoteItem> _notes = [];
    private List<QuickLaunchItem> _quickLaunchItems = [];
    private readonly List<Guid> _purgedNoteIds = [];
    private readonly Dictionary<Guid, EndpointHealthStatus> _endpointStatuses = [];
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
    private bool _needsFirstRunSetup;
    private bool _isLocked;
    private bool _isSaving;
    private bool _hasUnsavedEdits;
    private bool _isPinned;
    private bool _isPreviewMode;
    private bool _isRecordingHotKey;
    private bool _isPresentingDialog;
    private bool _hasLoadedVault;
    private bool _idleLockFailureNotified;
    private BackupVerificationResult? _lastBackupVerification;
    private string? _lastBackupVerificationError;
    private SafeEjectProgressState? _safeEjectState;
    private bool _safeEjectBusy;
    private OverlayMode _overlay = OverlayMode.None;
    private QuickLaunchItem? _editingEndpoint;
    private string _editingEndpointTitle = string.Empty;
    private string _editingEndpointAddress = string.Empty;
    private QuickLaunchKind _editingEndpointKind = QuickLaunchKind.Server;
    private QuickLaunchColor? _editingEndpointColor;
    private string? _hotKeyError;
    private string? _vaultError;
    private string? _unlockError;
    private string? _smartBanner;
    private List<Guid>? _undoImportedIds;
    private bool IsViewingTrash => _navigation.Kind == VaultNavigationKind.Trash;

    // Breach check, Vault Import & .env Diff state
    private List<BreachCheckFinding> _breachFindings = [];
    private bool _isCheckingBreaches;
    private string? _breachError;
    private string _importFolderOverride = string.Empty;
    private string? _importStatus;
    private string _diffFolder = string.Empty;
    private string _diffEnvPath = string.Empty;
    private DotEnvDiffReport? _diffReport;
    private string? _diffStatus;
    private readonly IntegrationsOverlayState _integrationsState = new();

    // Smart Import & Directory Scanner state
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
    private Forms.NotifyIcon? _trayIcon;
    private CancellationTokenSource? _probeCts;
    private readonly DispatcherTimer _saveDebounceTimer;
    private readonly DispatcherTimer _totpTickTimer;
    private readonly DispatcherTimer _idleLockTimer;
    private readonly List<(SecretEntry Entry, TextBlock CodeText, TextBlock CountdownText)> _liveTotpBindings = [];

    // Memoized derived vault indices (invalidated via InvalidateVaultCaches)
    private int _vaultVersion;
    private int _cachedActiveVer = -1;
    private List<NoteItem> _cachedActiveNotes = [];
    private int _cachedTrashedVer = -1;
    private List<NoteItem> _cachedTrashedNotes = [];
    private int _cachedReusedVer = -1;
    private HashSet<Guid> _cachedReusedIds = [];

    private readonly Border _outerFrame = new();
    private readonly Grid _rootGrid = new();
    private readonly Border _toolbarHost = new();
    private readonly Border _statusBannerHost = new();
    private readonly Border _mainContentHost = new();
    private readonly Border _quickLaunchHost = new();
    private readonly Border _footerHost = new();
    private Border? _railHost;
    private Border? _listHost;
    private Border? _editorHost;
    private WpfTextBox? _searchBox;
    private TextBlock? _quickPasteChipText;
    private Border? _quickPasteChipBorder;

    private static readonly WpfFontFamily MonoFont = new("Cascadia Mono, Consolas, Courier New");
    private static readonly WpfFontFamily UiFont = new("Segoe UI Variable Display, Segoe UI");

    private PastelTheme EffectiveTheme => _settings.EffectiveTheme(WindowsSystemThemeHelper.IsSystemDarkMode());
    private PastelPalette Palette => EffectiveTheme.Palette();

    private string ActiveVaultDisplayPath
    {
        get
        {
            var full = Path.GetFullPath(_vaultStore.VaultPath);
            var dataRoot = Path.GetFullPath(_workspace.DataDirectory);
            if (full.StartsWith(dataRoot, StringComparison.OrdinalIgnoreCase))
            {
                var rel = Path.GetRelativePath(dataRoot, full);
                return $".\\NookData\\{rel}";
            }
            return Path.GetFileName(full);
        }
    }

    private VaultStore CreatePortableStoreForProfile(VaultProfile profile)
    {
        if (!string.IsNullOrWhiteSpace(profile.VaultPath))
        {
            var resolved = Path.IsPathRooted(profile.VaultPath)
                ? profile.VaultPath
                : Path.Combine(_workspace.DataDirectory, profile.VaultPath);
            return new VaultStore(resolved, new PortableZeroKeyStore(), readOnly: _isReadOnly);
        }
        return _workspace.CreateVaultStore(readOnly: _isReadOnly);
    }

    public PortableMainWindow(PortableWorkspace workspace, EventWaitHandle summonEvent, bool startHidden, bool readOnlyMode = false)
    {
        _workspace = workspace;
        _summonEvent = summonEvent;
        _commandLineReadOnly = readOnlyMode;
        _isReadOnly = readOnlyMode;
        _driveContext = UsbDriveHelper.InspectDirectoryDrive(_workspace.AppRootDirectory);
        if (!_isReadOnly) _workspace.EnsureDataDirectory();
        _settingsStore = _workspace.CreateSettingsStore();

        if (File.Exists(_workspace.SettingsFilePath))
        {
            _settings = _settingsStore.Load();
        }
        else
        {
            _settings = new AppSettings { Theme = PastelTheme.Matcha };
            if (!_isReadOnly) _settingsStore.Save(_settings);
        }

        _vaultStore = CreatePortableStoreForProfile(_settings.EnsureActiveProfile());
        ConfigureVaultStartup();

        Title = "Nook Portable";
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
        _saveDebounceTimer.Tick += (_, _) => { _saveDebounceTimer.Stop(); FlushSave(); };

        _totpTickTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _totpTickTimer.Tick += (_, _) =>
        {
            if (IsVisible && !_isLocked && !_needsFirstRunSetup && _overlay == OverlayMode.None)
            {
                RefreshLiveTotpLabelsInPlace();
            }
        };

        _idleLockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _idleLockTimer.Tick += (_, _) =>
        {
            if (!_isLocked && !_needsFirstRunSetup && _hasLoadedVault && (int)_settings.AutoLock > 0)
            {
                var timeout = (int)_settings.AutoLock;
                var hiddenDeadline = !IsVisible && _lastHiddenAt.HasValue &&
                    (DateTimeOffset.UtcNow - _lastHiddenAt.Value).TotalSeconds >= timeout;
                if (hiddenDeadline || Win32Interop.GetSystemIdleTime().TotalSeconds >= timeout)
                {
                    HandleIdleAutoLock();
                }
            }
        };
        _idleLockTimer.Start();

        _clipboard.StatusChanged += RebuildFooter;

        BuildSkeleton();
        RebuildAll();

        Loaded += OnWindowLoaded;
        SizeChanged += OnWindowSizeChanged;
        Deactivated += OnWindowDeactivated;
        PreviewKeyDown += OnPreviewKeyDown;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        InitializeSystemTray();
        ListenForExternalSummon();

        if (!startHidden) ShowSummonedPanel();
        else
        {
            _hwnd = new WindowInteropHelper(this).EnsureHandle();
            AttachWndProcHook();
            Win32Interop.TryRegisterShortcut(_hwnd, _settings.SummonShortcut, out _hotKeyError);
            Win32Interop.ApplyScreenCaptureProtection(_hwnd, _settings.HideFromScreenShare);
        }
    }

    private void InvalidateVaultCaches() => _vaultVersion++;

    private void RefreshLiveTotpLabelsInPlace()
    {
        if (_liveTotpBindings.Count == 0) return;
        var p = Palette;
        foreach (var (entry, codeTb, countdownTb) in _liveTotpBindings)
        {
            if (TotpGenerator.SnapshotFor(entry) is { } ts)
            {
                codeTb.Text = $"⏱ {ts.FormattedCode}";
                countdownTb.Text = $"{ts.SecondsRemaining}s";
                countdownTb.Foreground = ts.SecondsRemaining <= 5 ? WpfBrushes.DarkOrange : BrushOf(p.SecondaryInk);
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
        VaultSavePhase.Resolve(_isSaving, _hasUnsavedEdits, _vaultError);

    private NoteItem? SelectedNote => _selectedNoteId.HasValue
        ? _notes.FirstOrDefault(n => n.Id == _selectedNoteId.Value)
        : null;

    private void BuildSkeleton()
    {
        _outerFrame.CornerRadius = new CornerRadius(18);
        _outerFrame.BorderThickness = new Thickness(1.2);
        _outerFrame.Margin = new Thickness(10);
        _outerFrame.Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 6, Opacity = 0.20, Color = MediaColor.FromRgb(22, 38, 28) };

        _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Grid.SetRow(_toolbarHost, 0);
        Grid.SetRow(_statusBannerHost, 1);
        Grid.SetRow(_mainContentHost, 2);
        Grid.SetRow(_quickLaunchHost, 3);
        Grid.SetRow(_footerHost, 4);

        _rootGrid.Children.Add(_toolbarHost);
        _rootGrid.Children.Add(_statusBannerHost);
        _rootGrid.Children.Add(_mainContentHost);
        _rootGrid.Children.Add(_quickLaunchHost);
        _rootGrid.Children.Add(_footerHost);

        _outerFrame.Child = _rootGrid;
        Content = _outerFrame;
        _toolbarHost.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 1) { try { DragMove(); } catch { } } };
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
            if (!_isLocked && !_needsFirstRunSetup && _overlay == OverlayMode.None)
            {
                RebuildMainContent();
            }
        }
    }

    private bool _wndProcHooked;
    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        AttachWndProcHook();
        Win32Interop.TryRegisterShortcut(_hwnd, _settings.SummonShortcut, out _hotKeyError);
        Win32Interop.ApplyScreenCaptureProtection(_hwnd, _settings.HideFromScreenShare);
        Win32Interop.ApplyRoundedCornersIfSupported(_hwnd);
        _totpTickTimer.Start();
    }

    private void AttachWndProcHook()
    {
        if (_wndProcHooked || _hwnd == IntPtr.Zero) return;
        if (HwndSource.FromHwnd(_hwnd) is { } src)
        {
            src.AddHook((IntPtr _, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                if (msg == Win32Interop.WmHotkey && wParam.ToInt32() == Win32Interop.HotkeyId && !_isRecordingHotKey)
                {
                    TogglePanel();
                    handled = true;
                    return IntPtr.Zero;
                }

                // #1 True Windows USB Safe-Eject & Drive-Removal Auto-Lock
                if (msg == UsbDriveHelper.WmDeviceChange)
                {
                    var evt = wParam.ToInt32();
                    if (evt == UsbDriveHelper.DbtDeviceQueryRemove)
                    {
                        var mask = UsbDeviceMessageHelper.TryExtractVolumeUnitMask(lParam);
                        if (mask is null || UsbDriveHelper.IsDriveAffected(mask.Value, _driveContext.DriveLetter))
                        {
                            var safe = SafeEjectAndExit(scheduleOsEject: false);
                            handled = true;
                            // BROADCAST_QUERY_DENY prevents a query-removal after save failure.
                            return safe ? new IntPtr(1) : new IntPtr(0x424D5144);
                        }
                    }
                    else if (evt == UsbDriveHelper.DbtDeviceRemoveComplete)
                    {
                        var mask = UsbDeviceMessageHelper.TryExtractVolumeUnitMask(lParam);
                        if (mask.HasValue && UsbDriveHelper.IsDriveAffected(mask.Value, _driveContext.DriveLetter))
                        {
                            EmergencyPurgeOnUsbPull();
                            handled = true;
                        }
                    }
                }
                return IntPtr.Zero;
            });
            _wndProcHooked = true;
        }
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
            Text = $"Nook Portable ({_settings.SummonShortcut.DisplayString})",
            Visible = true,
            Icon = LoadEmbeddedIcon()
        };
        _trayIcon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Dispatcher.Invoke(TogglePanel); };

        var menu = new Forms.ContextMenuStrip();
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            menu.Items.Add(new Forms.ToolStripMenuItem($"Nook Portable v{AppSettings.AppVersion} ({(_isReadOnly ? "Read-Only" : _driveContext.IsRemovable ? $"USB {_driveContext.DriveLetter}:" : "Folder")})") { Enabled = false });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(IsVisible ? "Hide Nook" : $"Show Nook ({_settings.SummonShortcut.DisplayString})", null, (_, _) => Dispatcher.Invoke(TogglePanel));
            menu.Items.Add("Open NookData Folder", null, (_, _) => Dispatcher.Invoke(OpenNookDataFolder));
            var readOnlyItem = new Forms.ToolStripMenuItem(_commandLineReadOnly ? "✓ Read-Only (command-line enforced)" : _isReadOnly ? "Disable Read-Only Mode" : "Enable Read-Only Mode", null, (_, _) => Dispatcher.Invoke(ToggleReadOnlyMode))
            {
                Enabled = !_commandLineReadOnly
            };
            menu.Items.Add(readOnlyItem);
            menu.Items.Add(_ipcAgentEnabled ? "Disable CLI agent (on until lock)" : "Enable CLI agent… (off by default)", null, (_, _) => Dispatcher.Invoke(ToggleIpcAgent));
            if (!_isLocked && !_needsFirstRunSetup)
            {
                menu.Items.Add("🛡 Security Health Dashboard", null, (_, _) => Dispatcher.Invoke(() => { ShowSummonedPanel(); _overlay = OverlayMode.SecurityHealth; RebuildAll(); }));
                menu.Items.Add("Lock Portable Vault (Ctrl+L)", null, (_, _) => Dispatcher.Invoke(LockNow));
            }
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(_driveContext.IsRemovable ? $"⏏ Safe Eject USB ({_driveContext.DriveLetter}:) & Exit" : "⏏ Safe Eject & Exit (Flush + Wipe Clipboard)", null, (_, _) => Dispatcher.Invoke(() => { ShowSummonedPanel(); BeginStagedSafeEject(); }));
        };
        _trayIcon.ContextMenuStrip = menu;
    }

    private static System.Drawing.Icon LoadEmbeddedIcon()
    {
        var asm = Assembly.GetExecutingAssembly();
        var res = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("Nook.ico", StringComparison.OrdinalIgnoreCase));
        if (res is not null)
        {
            using var s = asm.GetManifestResourceStream(res);
            if (s is not null) return new System.Drawing.Icon(s);
        }
        return System.Drawing.SystemIcons.Shield;
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff)
        {
            Interlocked.Exchange(ref _osSessionLocked, 1);
            Interlocked.Increment(ref _ipcGeneration);
            Dispatcher.Invoke(HideAndTryLockForOsEvent);
        }
        else if (e.Reason == SessionSwitchReason.SessionUnlock)
        {
            Interlocked.Exchange(ref _osSessionLocked, 0);
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
        {
            Interlocked.Exchange(ref _systemSuspending, 1);
            Interlocked.Increment(ref _ipcGeneration);
            Dispatcher.Invoke(HideAndTryLockForOsEvent);
        }
        else if (e.Mode == PowerModes.Resume)
        {
            Interlocked.Exchange(ref _systemSuspending, 0);
        }
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (IsVisible && _settings.HideOnOutsideClick && !_isPinned && !_isRecordingHotKey && !_isPresentingDialog && _overlay is not OverlayMode.EndpointEditor and not OverlayMode.SafeEject)
        {
            HidePanel(false);
        }
    }

    public void TogglePanel()
    {
        if (IsVisible) HidePanel(true);
        else ShowSummonedPanel();
    }

    public void ShowSummonedPanel()
    {
        if (Volatile.Read(ref _osSessionLocked) != 0 || Volatile.Read(ref _systemSuspending) != 0) return;
        var fg = Win32Interop.GetForegroundWindow();
        if (fg != IntPtr.Zero && fg != _hwnd) _previousForegroundHwnd = fg;

        if (_lastHiddenAt.HasValue && !_isLocked && !_needsFirstRunSetup)
        {
            var timeout = (int)_settings.AutoLock;
            if (timeout == 0 || (timeout > 0 && (DateTimeOffset.UtcNow - _lastHiddenAt.Value).TotalSeconds >= timeout))
                LockNow();
        }

        if (!_isLocked && !_needsFirstRunSetup) _ = RefreshEndpointHealthAsync();

        Win32Interop.ForceForegroundWindow(this);
        RebuildAll();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _searchBox?.Focus());
    }

    public void HidePanel(bool restoreFocus)
    {
        if (!IsVisible) return;
        var saved = FlushSave();
        _probeCts?.Cancel();
        _revealedSecretIds.Clear();
        _overlay = OverlayMode.None;
        _isRecordingHotKey = false;
        _lastHiddenAt = DateTimeOffset.UtcNow;

        if (_settings.AutoLock == AutoLockDuration.Immediately && !_needsFirstRunSetup)
        {
            if (!saved || !TryLockNow(notify: true))
            {
                _ipcAgentEnabled = false;
                StopIpcServer();
                RebuildAll();
                return;
            }
        }
        Hide();

        if (restoreFocus && _previousForegroundHwnd != IntPtr.Zero)
        {
            var t = _previousForegroundHwnd;
            _previousForegroundHwnd = IntPtr.Zero;
            Win32Interop.RestorePreviousWindow(t);
        }
    }

    private bool SafeEjectAndExit(bool scheduleOsEject = true)
    {
        if (scheduleOsEject)
        {
            BeginStagedSafeEject();
            return true;
        }

        // Synchronous path for Win32 WM_DEVICECHANGE (DBT_DEVICEQUERYREMOVE): must return BROADCAST_QUERY_DENY if flush fails.
        if (!FlushSave())
        {
            ExplainAbortedTransition("Eject or quit");
            return false;
        }
        LockAndWipeForEject();
        CloseHandlesForEject();
        FinishExitApplication();
        return true;
    }

    private void BeginStagedSafeEject()
    {
        if (_safeEjectBusy) return;
        _safeEjectState = new SafeEjectProgressState();
        _overlay = OverlayMode.SafeEject;
        RebuildAll();
        _ = RunStagedSafeEjectAsync();
    }

    private async Task RunStagedSafeEjectAsync()
    {
        if (_safeEjectBusy) return;
        _safeEjectBusy = true;
        var state = _safeEjectState ?? new SafeEjectProgressState();
        _safeEjectState = state;
        try
        {
            // Stage 1: Flush vault
            state.FlushVault = new SafeEjectStageItem(1, "1. Flush vault", SafeEjectStageStatus.InProgress, "Flushing encrypted vault state to disk…");
            RebuildMainContent();
            await Task.Yield();

            if (!_isLocked && !_needsFirstRunSetup && _hasLoadedVault)
            {
                if (_isReadOnly)
                {
                    state.FlushVault = new SafeEjectStageItem(1, "1. Flush vault", SafeEjectStageStatus.Skipped, "Read-only session — no vault writes performed.");
                }
                else if (!FlushSave())
                {
                    var err = _vaultError ?? "Unsaved changes could not be flushed.";
                    state.FlushVault = new SafeEjectStageItem(1, "1. Flush vault", SafeEjectStageStatus.Failed, err);
                    state.SummaryMessage = "Safe Eject stopped before locking so your unsaved edits and keys stay preserved in memory. Fix the save error or export an encrypted recovery copy first.";
                    RebuildAll();
                    return;
                }
                else
                {
                    state.FlushVault = new SafeEjectStageItem(1, "1. Flush vault", SafeEjectStageStatus.Succeeded, "Encrypted vault flushed cleanly to disk.");
                }
            }
            else
            {
                state.FlushVault = new SafeEjectStageItem(1, "1. Flush vault", SafeEjectStageStatus.Skipped, "Vault is already locked.");
            }
            RebuildMainContent();

            // Stage 2: Lock & wipe keys
            state.LockAndWipeKeys = new SafeEjectStageItem(2, "2. Lock & wipe keys", SafeEjectStageStatus.InProgress, "Zeroing session keys, notes, and clipboard…");
            RebuildMainContent();
            await Task.Yield();

            LockAndWipeForEject();
            state.LockAndWipeKeys = new SafeEjectStageItem(2, "2. Lock & wipe keys", SafeEjectStageStatus.Succeeded, "Session keys zeroed, decrypted notes cleared, clipboard wiped.");
            RebuildAll();

            // Stage 3: Close handles
            state.CloseHandles = new SafeEjectStageItem(3, "3. Close handles", SafeEjectStageStatus.InProgress, "Stopping watchers, IPC server, timers, and releasing working directory…");
            RebuildMainContent();
            await Task.Yield();

            CloseHandlesForEject();
            state.CloseHandles = new SafeEjectStageItem(3, "3. Close handles", SafeEjectStageStatus.Succeeded, "IPC bridge, file watcher, hotkey, and working directory handles released.");
            RebuildMainContent();

            // Stage 4: OS USB Eject
            await RunOsUsbEjectStageAsync(state);
        }
        finally
        {
            _safeEjectBusy = false;
            if (_overlay == OverlayMode.SafeEject) RebuildMainContent();
        }
    }

    private async Task RetryOsEjectAsync()
    {
        if (_safeEjectBusy || _safeEjectState is null || !_safeEjectState.VaultIsLocked) return;
        _safeEjectBusy = true;
        try
        {
            await RunOsUsbEjectStageAsync(_safeEjectState);
        }
        finally
        {
            _safeEjectBusy = false;
            if (_overlay == OverlayMode.SafeEject) RebuildMainContent();
        }
    }

    private async Task RunOsUsbEjectStageAsync(SafeEjectProgressState state)
    {
        if (!_driveContext.IsRemovable || _driveContext.DriveLetter is null)
        {
            state.OsUsbEject = new SafeEjectStageItem(4, "4. OS USB Eject", SafeEjectStageStatus.Skipped, "Not running from removable USB media — safe to exit.");
            state.SummaryMessage = "Vault locked and handles closed. Exiting Nook Portable…";
            RebuildMainContent();
            await Task.Delay(180);
            FinishExitApplication();
            return;
        }

        state.OsUsbEject = new SafeEjectStageItem(4, "4. OS USB Eject", SafeEjectStageStatus.InProgress, $"Requesting Windows lock, dismount, and eject for drive {_driveContext.DriveLetter}:…");
        state.SummaryMessage = null;
        RebuildMainContent();

        var driveLetter = _driveContext.DriveLetter;
        var ejectResult = await Task.Run(() => UsbDriveHelper.TryEjectVolumeSynchronously(driveLetter));

        if (ejectResult.Kind == UsbEjectOutcomeKind.Ejected)
        {
            state.OsUsbEject = new SafeEjectStageItem(4, "4. OS USB Eject", SafeEjectStageStatus.Succeeded, ejectResult.Message);
            state.SummaryMessage = "USB drive safely ejected. Exiting Nook Portable…";
            RebuildMainContent();
            await Task.Delay(220);
            FinishExitApplication();
            return;
        }

        // Honest fail-closed reporting: keep vault LOCKED, explain blocked handles, and offer explicit Retry / Exit Without OS Eject.
        state.OsUsbEject = new SafeEjectStageItem(4, "4. OS USB Eject", SafeEjectStageStatus.Blocked, ejectResult.Message);
        state.SummaryMessage = "Your vault remains cryptographically locked and keys have been wiped, but Windows could not eject the USB drive while handles remain open. Close any apps/Explorer windows using this drive and retry, or exit Nook Portable first and use Windows Safely Remove Hardware.";
        RebuildMainContent();
    }

    private void LockAndWipeForEject()
    {
        _idleLockTimer.Stop();
        _totpTickTimer.Stop();
        StopBackgroundServices();
        _probeCts?.Cancel();
        try { System.Windows.Clipboard.Clear(); } catch { }
        _sessionKey?.Wipe();
        _sessionKey = null;
        if (_selectedKeyfileBytes is not null) CryptographicOperations.ZeroMemory(_selectedKeyfileBytes);
        _selectedKeyfileBytes = null;
        _selectedKeyfilePath = null;
        _notes.Clear();
        _quickLaunchItems.Clear();
        _revealedSecretIds.Clear();
        _liveTotpBindings.Clear();
        _endpointStatuses.Clear();
        InvalidateVaultCaches();
        _selectedNoteId = null;
        _searchQuery = string.Empty;
        _hasLoadedVault = false;
        _hasUnsavedEdits = false;
        _isSaving = false;
        _isLocked = true;
        _persistedDocumentDigest = null;
    }

    private void CloseHandlesForEject()
    {
        if (_hwnd != IntPtr.Zero) Win32Interop.UnregisterHotKey(_hwnd, Win32Interop.HotkeyId);
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        // Reset working directory away from USB drive so Windows can release directory handles
        try { Environment.CurrentDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System); } catch { }
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    private void ExitWithoutOsEject()
    {
        if (!_isLocked) LockAndWipeForEject();
        CloseHandlesForEject();
        FinishExitApplication();
    }

    private void FinishExitApplication()
    {
        if (_trayIcon is not null)
        {
            try
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            catch { }
            _trayIcon = null;
        }
        System.Windows.Application.Current.Shutdown();
    }

    private void EmergencyPurgeOnUsbPull()
    {
        // The medium is already gone: preservation and safe rejection are no longer possible.
        // Wipe UI, IPC, clipboard, and in-memory keys immediately before showing the limitation notice.
        try { Hide(); } catch { }
        _idleLockTimer.Stop();
        _totpTickTimer.Stop();
        StopBackgroundServices();
        _probeCts?.Cancel();
        if (_hwnd != IntPtr.Zero) Win32Interop.UnregisterHotKey(_hwnd, Win32Interop.HotkeyId);
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        try { System.Windows.Clipboard.Clear(); } catch { }
        _sessionKey?.Wipe();
        _sessionKey = null;
        if (_selectedKeyfileBytes is not null) CryptographicOperations.ZeroMemory(_selectedKeyfileBytes);
        _selectedKeyfileBytes = null;
        _selectedKeyfilePath = null;
        _notes.Clear();
        _quickLaunchItems.Clear();
        _revealedSecretIds.Clear();
        _liveTotpBindings.Clear();
        _endpointStatuses.Clear();
        _hasLoadedVault = false;
        _isLocked = true;
        _persistedDocumentDigest = null;
        try { Environment.CurrentDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System); } catch { }
        _isPresentingDialog = true;
        try { System.Windows.MessageBox.Show("The drive was physically removed. Unsaved edits may be lost; the session has been wiped.", "Nook Portable", MessageBoxButton.OK, MessageBoxImage.Warning); }
        catch { }
        finally { _isPresentingDialog = false; }
        if (_trayIcon is not null) { _trayIcon.Visible = false; _trayIcon.Dispose(); }
        System.Windows.Application.Current.Shutdown();
    }

    private void ToggleReadOnlyMode()
    {
        if (_commandLineReadOnly)
        {
            _smartBanner = "Read-only was requested on the command line and cannot be disabled in this session.";
            RebuildAll();
            return;
        }
        if (!_isReadOnly && !FlushSave())
        {
            ExplainAbortedTransition("Enter read-only mode");
            return;
        }
        _isReadOnly = !_isReadOnly;
        _vaultStore = _vaultStore.WithReadOnly(_isReadOnly);
        _isRecordingHotKey = false;
        _overlay = OverlayMode.None;
        if (!_hasLoadedVault) ConfigureVaultStartup();
        _smartBanner = _isReadOnly ? "Nook read-only mode active; Windows and other host software may still leave traces." : "Read-write mode restored";
        RebuildAll();
    }

    private void ToggleIpcAgent()
    {
        if (_ipcAgentEnabled)
        {
            _ipcAgentEnabled = false;
            StopIpcServer();
            _smartBanner = "CLI agent disabled";
            RebuildAll();
            return;
        }

        if (_isLocked || _needsFirstRunSetup || !_hasLoadedVault || _sessionKey is null ||
            Volatile.Read(ref _osSessionLocked) != 0 || Volatile.Read(ref _systemSuspending) != 0)
        {
            _isPresentingDialog = true;
            try { System.Windows.MessageBox.Show(this, "Unlock the vault before enabling the CLI agent.", "CLI agent", MessageBoxButton.OK, MessageBoxImage.Information); }
            finally { _isPresentingDialog = false; }
            return;
        }

        var consentGeneration = Volatile.Read(ref _ipcGeneration);
        var consentSession = _sessionKey;
        MessageBoxResult consent;
        _isPresentingDialog = true;
        try
        {
            consent = System.Windows.MessageBox.Show(this,
                "Enable CLI access until this vault is locked or changed?\n\n" +
                "Other processes running as your Windows user can use or impersonate this agent and may obtain secrets while it is enabled. " +
                "The named pipe does not verify that a client is the Nook CLI. Enable it only on a trusted system.",
                "Enable CLI agent?", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        }
        finally { _isPresentingDialog = false; }
        if (consent != MessageBoxResult.Yes) return;
        if (consentGeneration != Volatile.Read(ref _ipcGeneration) || !ReferenceEquals(consentSession, _sessionKey) ||
            _isLocked || _needsFirstRunSetup || !_hasLoadedVault || _sessionKey is null ||
            Volatile.Read(ref _osSessionLocked) != 0 || Volatile.Read(ref _systemSuspending) != 0)
        {
            _smartBanner = "CLI agent was not enabled because the vault session changed";
            RebuildAll();
            return;
        }
        _ipcAgentEnabled = true;
        StartIpcServer();
        _smartBanner = "CLI agent enabled until lock — same-user processes can access it";
        RebuildAll();
    }

    private void StartBackgroundServices()
    {
        if (_ipcAgentEnabled && !_isLocked && !_needsFirstRunSetup && _hasLoadedVault && _sessionKey is not null) StartIpcServer();
        StartVaultSyncWatcher();
    }

    private void StopBackgroundServices()
    {
        _ipcAgentEnabled = false;
        StopIpcServer();
        StopVaultSyncWatcher();
    }

    private void StartIpcServer()
    {
        StopIpcServer();
        var generation = Volatile.Read(ref _ipcGeneration);
        _ipcServer = new PortableIpcServer(_workspace.IpcPipeName, req => HandleIpcRequest(req, generation));
        _ipcServer.Start();
    }

    private void StopIpcServer()
    {
        // Invalidates queued requests even if the agent is subsequently enabled again.
        Interlocked.Increment(ref _ipcGeneration);
        _ipcServer?.Dispose();
        _ipcServer = null;
    }

    private PortableIpcResponse HandleIpcRequest(PortableIpcRequest req, long generation)
    {
        return Dispatcher.Invoke(() =>
        {
            // Check on the UI thread immediately before touching vault data. A request
            // queued before lock, profile switch, or disable must not revive after re-enable.
            if (generation != Volatile.Read(ref _ipcGeneration) || !_ipcAgentEnabled || _isLocked || _needsFirstRunSetup || !_hasLoadedVault || _sessionKey is null ||
                Volatile.Read(ref _osSessionLocked) != 0 || Volatile.Read(ref _systemSuspending) != 0)
                return PortableIpcResponse.Failure("CLI agent session is unavailable or revoked.");
            if (string.IsNullOrWhiteSpace(req.Action)) return PortableIpcResponse.Failure("Missing action.");
            if (_isReadOnly && (req.Action.Equals("export-note", StringComparison.OrdinalIgnoreCase) ||
                                req.Action.Equals("export-folder", StringComparison.OrdinalIgnoreCase) ||
                                req.Action.Equals("recovery-sheet", StringComparison.OrdinalIgnoreCase)))
                return PortableIpcResponse.Failure("File export through the agent is disabled in read-only mode.");

            // Verify requested --vault matches the currently active unlocked Pallet when explicitly specified
            if (!string.IsNullOrWhiteSpace(req.VaultPath))
            {
                var requestedFull = Path.GetFullPath(req.VaultPath);
                var activeFull = Path.GetFullPath(_vaultStore.VaultPath);
                if (!string.Equals(requestedFull, activeFull, StringComparison.OrdinalIgnoreCase))
                {
                    return PortableIpcResponse.Failure("Requested --vault differs from the active unlocked vault.");
                }
            }

            var activeProfile = _settings.EnsureActiveProfile();
            var doc = new VaultDocument { Notes = ActiveNotes, QuickLaunchItems = _quickLaunchItems };
            switch (req.Action.ToLowerInvariant())
            {
                case "ping":
                    return PortableIpcResponse.Success(new
                    {
                        status = "unlocked",
                        readOnly = _isReadOnly,
                        notes = ActiveNotes.Count,
                        palletName = activeProfile.Name,
                        vaultPath = _vaultStore.VaultPath
                    });

                case "list":
                    NotifyCliAccess("list");
                    return PortableIpcResponse.Success(PortableIpcListProjection.Create(doc));

                case "env":
                {
                    if (string.IsNullOrWhiteSpace(req.Target)) return PortableIpcResponse.Failure("Missing target.");
                    var resolved = VaultStore.ResolveEnvironment(req.Target, doc);
                    if (resolved is null) return PortableIpcResponse.Failure($"Target '{req.Target}' not found.");
                    NotifyCliAccess("env");
                    return PortableIpcResponse.Success(resolved.Variables);
                }

                case "get":
                {
                    if (string.IsNullOrWhiteSpace(req.Target) || string.IsNullOrWhiteSpace(req.Label))
                        return PortableIpcResponse.Failure("Missing target or label.");
                    var match = ActiveNotes
                        .Where(n => string.Equals(n.NormalizedFolder, req.Target, StringComparison.OrdinalIgnoreCase) || string.Equals(n.Title.Trim(), req.Target, StringComparison.OrdinalIgnoreCase))
                        .SelectMany(n => n.Secrets)
                        .FirstOrDefault(s => string.Equals(s.Label.Trim(), req.Label, StringComparison.OrdinalIgnoreCase) || s.Label.Contains(req.Label, StringComparison.OrdinalIgnoreCase));
                    if (match is null) return PortableIpcResponse.Failure($"Secret '{req.Label}' not found in '{req.Target}'.");
                    NotifyCliAccess("get");
                    return PortableIpcResponse.Success(new Dictionary<string, string> { ["label"] = match.Label, ["value"] = match.Value });
                }

                case "totp":
                {
                    if (string.IsNullOrWhiteSpace(req.Target)) return PortableIpcResponse.Failure("Missing target.");
                    var entry = ActiveNotes
                        .Where(n => string.Equals(n.NormalizedFolder, req.Target, StringComparison.OrdinalIgnoreCase) || string.Equals(n.Title.Trim(), req.Target, StringComparison.OrdinalIgnoreCase))
                        .SelectMany(n => n.Secrets)
                        .FirstOrDefault(s => (string.IsNullOrWhiteSpace(req.Label) || s.Label.Contains(req.Label, StringComparison.OrdinalIgnoreCase)) && TotpGenerator.SnapshotFor(s) is not null);
                    if (entry is null || TotpGenerator.SnapshotFor(entry) is not { } snap)
                        return PortableIpcResponse.Failure($"No TOTP seed found in '{req.Target}'.");
                    NotifyCliAccess("totp");
                    return PortableIpcResponse.Success(new { label = entry.Label, code = snap.Code, secondsRemaining = snap.SecondsRemaining });
                }

                case "search":
                {
                    var q = req.Target ?? string.Empty;
                    var hits = ActiveNotes.Where(n => n.Matches(q)).Select(n => new
                    {
                        id = n.Id,
                        title = n.Title,
                        folder = n.NormalizedFolder,
                        category = n.Category.DisplayName(),
                        labels = n.Secrets.Select(s => s.Label).ToList()
                    }).ToList();
                    NotifyCliAccess("search");
                    return PortableIpcResponse.Success(hits);
                }

                case "export-note":
                {
                    if (string.IsNullOrWhiteSpace(req.Target)) return PortableIpcResponse.Failure("Missing note title/query.");
                    var note = ActiveNotes.FirstOrDefault(n => string.Equals(n.Title.Trim(), req.Target, StringComparison.OrdinalIgnoreCase))
                        ?? ActiveNotes.FirstOrDefault(n => n.Title.Contains(req.Target, StringComparison.OrdinalIgnoreCase))
                        ?? ActiveNotes.FirstOrDefault(n => n.Matches(req.Target));
                    if (note is null) return PortableIpcResponse.Failure($"Note '{req.Target}' not found.");
                    var fmt = string.Equals(req.Format, "txt", StringComparison.OrdinalIgnoreCase)
                        ? NoteExportFormat.PlainText
                        : NoteExportFormat.Markdown;
                    var rendered = NoteExporter.Render(note, fmt, req.Redact == true);
                    NotifyCliAccess("export-note");
                    return PortableIpcResponse.Success(new { title = note.Title, format = fmt.FileExtension(), content = rendered });
                }

                case "export-folder":
                {
                    if (string.IsNullOrWhiteSpace(req.Target)) return PortableIpcResponse.Failure("Missing folder name.");
                    var fmt = req.Format?.ToLowerInvariant() switch
                    {
                        "txt" => FolderExportFormat.PlainText,
                        "env" => FolderExportFormat.DotEnv,
                        _ => FolderExportFormat.Markdown
                    };
                    if (req.Redact == true && fmt == FolderExportFormat.DotEnv)
                        return PortableIpcResponse.Failure("Redacted dotenv exports are not supported; no data was exported.");
                    var rendered = NoteExporter.RenderFolderBundle(ActiveNotes, req.Target, fmt, req.Redact == true);
                    NotifyCliAccess("export-folder");
                    return PortableIpcResponse.Success(new { folder = req.Target, format = fmt.FileExtension(), content = rendered });
                }

                case "diff-env":
                {
                    if (string.IsNullOrWhiteSpace(req.Target)) return PortableIpcResponse.Failure("Missing folder name.");
                    var vars = VaultStore.ResolveEnvironment(req.Target, doc)?.Variables ?? new Dictionary<string, string>();
                    var rep = DotEnvDiffEngine.Diff(req.Target, vars, req.LocalContent ?? string.Empty);
                    NotifyCliAccess("diff-env");
                    return PortableIpcResponse.Success(rep);
                }

                case "recovery-sheet":
                {
                    var html = NoteExporter.RenderEmergencyRecoverySheetHtml(
                        doc,
                        _sessionKey?.Header,
                        _vaultStore.VaultPath,
                        _selectedKeyfileBytes,
                        includeTotpQrCodes: req.IncludeQr ?? true);
                    NotifyCliAccess("recovery-sheet");
                    return PortableIpcResponse.Success(new { html, vaultPath = _vaultStore.VaultPath });
                }

                case "doctor":
                {
                    var rep = VaultHealthAuditor.Audit(_notes, _sessionKey?.Header);
                    NotifyCliAccess("doctor");
                    return PortableIpcResponse.Success(rep);
                }

                default:
                    return PortableIpcResponse.Failure($"Unknown action '{req.Action}'.");
            }
        });
    }

    private void NotifyCliAccess(string summary)
    {
        _smartBanner = $"⚡ CLI Agent fulfilled: {summary}";
        RebuildFooter();
    }

    private void StartVaultSyncWatcher()
    {
        StopVaultSyncWatcher();
        try
        {
            var watchDir = Path.GetDirectoryName(Path.GetFullPath(_vaultStore.VaultPath)) ?? _workspace.DataDirectory;
            if (!Directory.Exists(watchDir)) return;
            _vaultWatcher = new FileSystemWatcher(watchDir, "*.nook")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            _vaultWatcher.Changed += OnVaultDirectoryChanged;
            _vaultWatcher.Created += OnVaultDirectoryChanged;
            _vaultWatcher.Renamed += OnVaultDirectoryChanged;
        }
        catch { }
    }

    private void StopVaultSyncWatcher()
    {
        if (_vaultWatcher is null) return;
        try
        {
            _vaultWatcher.EnableRaisingEvents = false;
            _vaultWatcher.Changed -= OnVaultDirectoryChanged;
            _vaultWatcher.Created -= OnVaultDirectoryChanged;
            _vaultWatcher.Renamed -= OnVaultDirectoryChanged;
            _vaultWatcher.Dispose();
        }
        catch { }
        _vaultWatcher = null;
    }

    private DateTimeOffset _lastWatchEvent = DateTimeOffset.MinValue;
    private void OnVaultDirectoryChanged(object sender, FileSystemEventArgs e)
    {
        if (!_hasLoadedVault || _isLocked || _sessionKey is null) return;
        var now = DateTimeOffset.UtcNow;
        if ((now - _lastWatchEvent).TotalMilliseconds < 650) return;
        _lastWatchEvent = now;

        _ = Task.Delay(500).ContinueWith(_ =>
        {
            try
            {
                if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                Dispatcher.Invoke(() =>
                {
                    if (!_hasLoadedVault || _isLocked || _sessionKey is null) return;
                    try
                    {
                        var cur = new VaultDocument { Notes = _notes, QuickLaunchItems = _quickLaunchItems };
                        var pulled = _syncGuard.PullExternalUpdatesIfChanged(_vaultStore, cur, _sessionKey);
                        var conflictMerged = _syncGuard.ScanAndMergeConflictCopies(_vaultStore, pulled.MergedDocument, _sessionKey);

                        if (pulled.DidMergeRemoteChanges || conflictMerged.DidMergeRemoteChanges)
                        {
                            _notes = conflictMerged.MergedDocument.Notes;
                            _quickLaunchItems = conflictMerged.MergedDocument.QuickLaunchItems;
                            var totalAdd = pulled.AddedNotes + conflictMerged.AddedNotes;
                            var totalUpd = pulled.UpdatedNotes + conflictMerged.UpdatedNotes;
                            _smartBanner = conflictMerged.MergedConflictFiles.Count > 0
                                ? $"🔄 Merged {conflictMerged.MergedConflictFiles.Count} cloud conflict file(s) (+{totalAdd}, ~{totalUpd})"
                                : $"🔄 Cloud sync auto-merged (+{totalAdd} new, ~{totalUpd} updated)";
                            RebuildAll();
                        }
                    }
                    catch (Exception ex)
                    {
                        _vaultError = $"Sync conflict: {ex.Message} Keep this session open and preserve all vault versions; resolve manually.";
                        RebuildStatusBanners();
                        RebuildFooter();
                    }
                });
            }
            catch { }
        }, TaskScheduler.Default);
    }

    private void OpenNookDataFolder()
    {
        try
        {
            if (!Directory.Exists(_workspace.DataDirectory))
            {
                if (_isReadOnly) { _vaultError = "The data folder does not exist; read-only mode cannot create it."; RebuildFooter(); return; }
                _workspace.EnsureDataDirectory();
            }
            Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{_workspace.DataDirectory}\"", UseShellExecute = true });
        }
        catch { }
    }

    // MARK: - Portable Vault Lifecycle

    private void LockNow() => TryLockNow(notify: true);

    private void HandleIdleAutoLock()
    {
        if (TryLockNow(notify: false))
        {
            _idleLockFailureNotified = false;
            return;
        }
        _ipcAgentEnabled = false;
        StopIpcServer();
        _revealedSecretIds.Clear();
        _vaultError = $"Idle auto-lock aborted: {_vaultError ?? "Unsaved changes could not be saved."} Edits and keys remain in memory; the vault is NOT cryptographically locked. Resolve the error and lock manually.";
        RebuildAll();
        if (!_idleLockFailureNotified)
        {
            _idleLockFailureNotified = true;
            try { _trayIcon?.ShowBalloonTip(7000, "Nook is not cryptographically locked", _vaultError, Forms.ToolTipIcon.Warning); } catch { }
        }
    }

    private bool TryLockNow(bool notify)
    {
        if (!FlushSave())
        {
            if (notify) ExplainAbortedTransition("Lock");
            return false;
        }
        StopBackgroundServices();
        _probeCts?.Cancel();
        _endpointStatuses.Clear();
        _revealedSecretIds.Clear();
        _notes.Clear();
        _quickLaunchItems.Clear();
        _liveTotpBindings.Clear();
        InvalidateVaultCaches();
        _selectedNoteId = null;
        _searchQuery = string.Empty;
        _sessionKey?.Wipe();
        _sessionKey = null;
        if (_selectedKeyfileBytes is not null) CryptographicOperations.ZeroMemory(_selectedKeyfileBytes);
        _selectedKeyfileBytes = null;
        _selectedKeyfilePath = null;
        _hasLoadedVault = false;
        _hasUnsavedEdits = false;
        _isSaving = false;
        _isLocked = true;
        _overlay = OverlayMode.None;
        _persistedDocumentDigest = null;
        RebuildAll();
        return true;
    }

    private void HideAndTryLockForOsEvent()
    {
        StopBackgroundServices(); // revoke IPC before trying a potentially failing save
        _revealedSecretIds.Clear();
        _probeCts?.Cancel();
        if (!TryLockNow(notify: false))
        {
            _vaultError = "Could not save before OS lock/suspend. Secret UI is hidden, but edits and keys remain in memory: NOT cryptographically locked. Reopen Nook after resuming and resolve the save error.";
            try { _trayIcon?.ShowBalloonTip(7000, "Nook is not cryptographically locked", _vaultError, Forms.ToolTipIcon.Warning); } catch { }
        }
        _lastHiddenAt = DateTimeOffset.UtcNow;
        Hide();
    }

    private void ExplainAbortedTransition(string operation)
    {
        var detail = _vaultError ?? "Unsaved changes could not be saved.";
        _vaultError = $"{operation} aborted: {detail} Edits and keys remain in memory; the vault is NOT cryptographically locked. Resolve the error and retry.";
        RebuildFooter();
        _isPresentingDialog = true;
        try { System.Windows.MessageBox.Show(this, _vaultError, "Nook — transition aborted", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { _isPresentingDialog = false; }
    }

    private bool TrySaveSettings(string operation)
    {
        if (_isReadOnly) return false;
        try
        {
            _settingsStore.Save(_settings);
            return true;
        }
        catch (Exception ex)
        {
            _vaultError = $"{operation} failed: settings could not be saved ({ex.Message}).";
            RebuildFooter();
            return false;
        }
    }

    private void ConfigureVaultStartup()
    {
        _needsFirstRunSetup = false;
        _isLocked = true;
        try
        {
            if (_vaultStore.InspectCurrentHeader() is null)
            {
                if (_isReadOnly) _unlockError = "No vault exists. Read-only mode cannot initialize or import a vault.";
                else { _needsFirstRunSetup = true; _isLocked = false; }
            }
        }
        catch (Exception ex)
        {
            _unlockError = $"Vault cannot be initialized: {ex.Message} Preserve the backup and all retained revisions and recover manually.";
        }
    }

    private void UnlockPortableVault(string password)
    {
        if (string.IsNullOrEmpty(password)) return;
        var cooldown = _rateLimiter.RemainingCooldownSeconds();
        if (cooldown > 0)
        {
            _unlockError = $"Too many failed attempts. Try again in {cooldown}s.";
            RebuildMainContent();
            return;
        }

        (VaultDocument Document, VaultSessionKey Session) unlocked;
        try
        {
            unlocked = _vaultStore.UnlockWithPassphrase(password, _selectedKeyfileBytes ?? ReadOnlySpan<byte>.Empty);
        }
        catch (VaultCryptoException ex)
        {
            var penalty = _rateLimiter.RecordFailure();
            _unlockError = penalty > 0 ? $"{ex.Message} (locked {penalty}s)" : ex.Message;
            RebuildMainContent();
            return;
        }
        catch (Exception ex)
        {
            _unlockError = $"Unable to open vault: {ex.Message} Preserve all vault versions.";
            RebuildMainContent();
            return;
        }
        _rateLimiter.RecordSuccess();
        try
        {
            _sessionKey?.Dispose();
            _sessionKey = unlocked.Session;
            _notes = unlocked.Document.Notes;
            _purgedNoteIds.Clear();
            _purgedNoteIds.AddRange(unlocked.Document.PurgedNoteIds);
            _quickLaunchItems = unlocked.Document.QuickLaunchItems;
            CaptureNoteBaselines();
            RecordPersistedDocument();
            _syncGuard.RecordKnownDiskState(_vaultStore.VaultPath);
            try { _syncGuard.ScanAndMergeConflictCopies(_vaultStore, CurrentDocument(), _sessionKey); }
            catch (Exception ex) { _vaultError = $"Sync conflict: {ex.Message} Preserve all versions and resolve manually."; }

            _selectedNoteId = FilteredNotes.FirstOrDefault()?.Id;
            _hasLoadedVault = true;
            _isLocked = false;
            _needsFirstRunSetup = false;
            _unlockError = null;
            _idleLockFailureNotified = false;
            StartBackgroundServices();
            NotifyExpiringTokensIfNeeded();
            _ = RefreshEndpointHealthAsync();
            RebuildAll();
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _searchBox?.Focus());
        }
        catch (Exception ex)
        {
            // Authentication already succeeded: never count a post-authentication error as a failed password.
            _hasLoadedVault = true;
            _isLocked = false;
            _vaultError = $"Vault opened, but setup reported: {ex.Message} Keep this session open and preserve all versions.";
            RebuildAll();
        }
    }

    private void NotifyExpiringTokensIfNeeded()
    {
        var report = VaultHealthAuditor.Audit(_notes, _sessionKey?.Header);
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

    private void ScheduleSave()
    {
        if (!_hasLoadedVault || _isReadOnly) return;
        _hasUnsavedEdits = true;
        _saveDebounceTimer.Stop();
        _saveDebounceTimer.Start();
        RebuildFooter();
    }

    private void CaptureNoteBaselines()
    {
        _baselineNoteSnapshots.Clear();
        foreach (var n in _notes) _baselineNoteSnapshots[n.Id] = (n.Title, n.Body, n.Folder);
    }

    private void CommitPendingNoteRevisions()
    {
        foreach (var note in _notes)
        {
            if (_baselineNoteSnapshots.TryGetValue(note.Id, out var snap) && (snap.Title != note.Title || snap.Body != note.Body))
            {
                if (!string.IsNullOrWhiteSpace(snap.Body) || (snap.Title != "New Note" && snap.Title != "Untitled Note" && snap.Title != note.Title))
                {
                    if (Math.Abs(snap.Body.Trim().Length - note.Body.Trim().Length) >= 4 || snap.Title != note.Title)
                        note.RecordRevision(snap.Title, snap.Body, snap.Folder);
                }
            }
            _baselineNoteSnapshots[note.Id] = (note.Title, note.Body, note.Folder);
        }
    }

    private VaultDocument CurrentDocument() => new()
    {
        Notes = _notes,
        QuickLaunchItems = _quickLaunchItems,
        PurgedNoteIds = _purgedNoteIds.ToList()
    };
    private string CurrentDocumentDigest()
    {
        var serialized = JsonSerializer.SerializeToUtf8Bytes(CurrentDocument());
        try { return Convert.ToHexString(SHA256.HashData(serialized)); }
        finally { CryptographicOperations.ZeroMemory(serialized); }
    }
    private void RecordPersistedDocument() => _persistedDocumentDigest = CurrentDocumentDigest();

    private bool FlushSave()
    {
        _saveDebounceTimer.Stop();
        if (!_hasLoadedVault) return true;
        _isSaving = true;
        try
        {
            if (_persistedDocumentDigest is not null && _persistedDocumentDigest == CurrentDocumentDigest())
            {
                _hasUnsavedEdits = false;
                return true;
            }
            if (_sessionKey is null || _isReadOnly)
                throw new InvalidOperationException("Unsaved changes cannot be saved in this session.");
            CommitPendingNoteRevisions();
            _syncGuard.ScanAndMergeConflictCopies(_vaultStore, CurrentDocument(), _sessionKey);
            var report = _syncGuard.SaveWithSyncMerge(_vaultStore, CurrentDocument(), _sessionKey);
            if (report.DidMergeRemoteChanges)
            {
                _notes = report.MergedDocument.Notes;
                _quickLaunchItems = report.MergedDocument.QuickLaunchItems;
                _smartBanner = $"🔄 Sync merged remote changes (+{report.AddedNotes} new, ~{report.UpdatedNotes} updated)";
            }
            RecordPersistedDocument();
            _hasUnsavedEdits = false;
            _vaultError = null;
            _idleLockFailureNotified = false;
            RebuildStatusBanners();
            RebuildFooter();
            return true;
        }
        catch (Exception ex)
        {
            _vaultError = $"Save failed: {ex.Message} Keep this session open and preserve all vault versions.";
            RebuildStatusBanners();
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
        if (_isReadOnly)
        {
            _vaultError = "File export is disabled in read-only mode.";
            RebuildStatusBanners();
            RebuildFooter();
            return;
        }
        if (_isLocked || _needsFirstRunSetup || !_hasLoadedVault) return;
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
            FileName = $"nook-portable-recovery-{DateTime.Now:yyyy-MM-dd-HHmmss}.nookbackup",
            Filter = "Nook Encrypted Backup (*.nookbackup)|*.nookbackup"
        };
        _isPresentingDialog = true;
        var ok = dlg.ShowDialog(this) == true;
        _isPresentingDialog = false;
        if (!ok) return;

        try
        {
            var bytes = _vaultStore.ExportEncryptedBackup(
                CurrentDocument(),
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
            RebuildStatusBanners();
            RebuildFooter();
        }
    }

    private void KeepBothAndReloadDiskVault()
    {
        if (_isReadOnly)
        {
            _vaultError = "Cannot preserve conflict copy or write to disk in read-only mode.";
            RebuildStatusBanners();
            RebuildFooter();
            return;
        }
        if (_isLocked || _needsFirstRunSetup || !_hasLoadedVault) return;

        string preservedPath;
        try
        {
            // Fail-closed: preserve encrypted local conflict copy BEFORE locking/reloading disk vault.
            preservedPath = _vaultStore.PreservePendingConflict(CurrentDocument(), _sessionKey);
        }
        catch (Exception ex)
        {
            _vaultError = $"Could not preserve encrypted local conflict copy ({ex.Message}). Your in-memory edits were kept open.";
            RebuildStatusBanners();
            RebuildFooter();
            return;
        }

        var preservedName = Path.GetFileName(preservedPath);
        // Safely wipe & lock so re-entering Master Password authenticates the exact on-disk revision cleanly.
        StopBackgroundServices();
        _probeCts?.Cancel();
        _endpointStatuses.Clear();
        _revealedSecretIds.Clear();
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
        _isSaving = false;
        _isLocked = true;
        _overlay = OverlayMode.None;
        _vaultError = null;
        _persistedDocumentDigest = null;
        _vaultStore = CreatePortableStoreForProfile(_settings.EnsureActiveProfile());
        _syncGuard = new VaultSyncGuard();
        _unlockError = $"Preserved local edits to '{preservedName}'. Unlock to open the vault on disk.";
        RebuildAll();
    }

    private async Task RefreshEndpointHealthAsync()
    {
        if (!_hasLoadedVault || _isLocked) return;
        _probeCts?.Cancel();
        var cts = new CancellationTokenSource();
        _probeCts = cts;
        var snap = _quickLaunchItems.ToList();
        foreach (var ep in snap) _endpointStatuses[ep.Id] = EndpointHealthStatus.Checking();
        RebuildQuickLaunchBar();

        await Task.WhenAll(snap.Select(async ep =>
        {
            var st = await _prober.ProbeAsync(ep, ct: cts.Token);
            if (!cts.Token.IsCancellationRequested)
            {
                await Dispatcher.InvokeAsync(() => { _endpointStatuses[ep.Id] = st; RebuildQuickLaunchBar(); });
            }
        }));
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_isRecordingHotKey)
        {
            e.Handled = true;
            if (_isReadOnly) { _isRecordingHotKey = false; return; }
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            var mods = WinHotKeyModifiers.None;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= WinHotKeyModifiers.Control;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= WinHotKeyModifiers.Alt;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= WinHotKeyModifiers.Shift;
            if (mods == WinHotKeyModifiers.None) return;
            var sc = new WinHotKeyShortcut((uint)KeyInterop.VirtualKeyFromKey(key), mods);
            _isRecordingHotKey = false;
            if (Win32Interop.TryRegisterShortcut(_hwnd, sc, out _hotKeyError))
            {
                _settings.SummonShortcut = sc;
                TrySaveSettings("Save shortcut");
            }
            RebuildAll();
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (_overlay == OverlayMode.SafeEject)
            {
                if (!_isLocked && !_safeEjectBusy) { _overlay = OverlayMode.None; RebuildAll(); }
                e.Handled = true;
                return;
            }
            if (_overlay != OverlayMode.None) { _overlay = OverlayMode.None; RebuildAll(); }
            else if (!string.IsNullOrEmpty(_searchQuery)) { _searchQuery = string.Empty; RebuildAll(); }
            else HidePanel(true);
            e.Handled = true;
            return;
        }

        if (_isLocked || _needsFirstRunSetup) return;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

        if (ctrl && !shift && e.Key == Key.F) { _searchBox?.Focus(); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.F) { PromptCreateFolder(); e.Handled = true; }
        else if (ctrl && !shift && e.Key == Key.N) { CreateNewNote(); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.N) { OpenSmartImport(directoryTab: false); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.D) { OpenSmartImport(directoryTab: true); e.Handled = true; }
        else if (ctrl && e.Key == Key.OemComma) { _overlay = OverlayMode.Settings; RebuildAll(); e.Handled = true; }
        else if (ctrl && !shift && e.Key == Key.L) { LockNow(); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.T)
        {
            if (SelectedNote?.Secrets.FirstOrDefault(s => TotpGenerator.ConfigurationFor(s) is not null) is { } totp)
                CopySecretEntry(totp);
            e.Handled = true;
        }
        else if (ctrl && !shift && e.Key is >= Key.D1 and <= Key.D9)
        {
            var idx = (int)e.Key - (int)Key.D1;
            if (idx >= 0 && idx < _quickLaunchItems.Count) OpenQuickLaunch(_quickLaunchItems[idx]);
            e.Handled = true;
        }
    }

    private void CreateNewNote(string? folder = null)
    {
        if (_isLocked || _needsFirstRunSetup || _isReadOnly) return;
        var targetFolder = folder ?? (_navigation.Kind == VaultNavigationKind.Folder ? _navigation.FolderName : null);
        var n = new NoteItem
        {
            Title = "New Note",
            Folder = targetFolder,
            Mode = NoteMode.Basic,
            Category = NoteCategory.Note,
            IsPinned = folder is null && _navigation.Kind == VaultNavigationKind.Favorites
        };
        _notes.Insert(0, n);
        if (n.NormalizedFolder is { } f)
        {
            _collapsedFolders.Remove(f);
            if (folder is not null) _navigation = VaultNavigation.ForFolder(f);
        }
        else if (_navigation.Kind == VaultNavigationKind.Trash)
        {
            _navigation = VaultNavigation.All;
        }
        _listFilter = NoteListFilter.All;
        _searchQuery = string.Empty;
        _selectedNoteId = n.Id;
        _narrowShowsDetail = true;
        _overlay = OverlayMode.None;
        ScheduleSave();
        RebuildAll();
    }

    private void PromptCreateFolder()
    {
        if (_isLocked || _needsFirstRunSetup || _isReadOnly) return;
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
        if (_isLocked || _needsFirstRunSetup || _isReadOnly) return;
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

    private void CopySecretEntry(SecretEntry entry, bool forceRawSeed = false)
    {
        if (string.IsNullOrEmpty(entry.Value)) return;
        var label = string.IsNullOrWhiteSpace(entry.Label) ? "Secret" : entry.Label;
        if (!forceRawSeed && TotpGenerator.SnapshotFor(entry) is { } snap)
            _clipboard.CopySecret(snap.Code, $"{label} 2FA code", _settings.ClipboardClear);
        else
            _clipboard.CopySecret(entry.Value, label, _settings.ClipboardClear);
    }

    private void OpenQuickLaunch(QuickLaunchItem item)
    {
        if (item.ResolvedUri is { } uri)
        {
            try { Process.Start(new ProcessStartInfo { FileName = uri.OriginalString, UseShellExecute = true }); }
            catch (Exception ex) { _vaultError = ex.Message; RebuildFooter(); }
        }
    }

}
