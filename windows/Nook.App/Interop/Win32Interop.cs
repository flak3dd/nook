using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Nook.Core.Models;

namespace Nook.App.Interop;

internal static class Win32Interop
{
    public const int WmHotkey = 0x0312;
    public const int HotkeyId = 0x4E4F; // "NO"
    private const uint ModNoRepeat = 0x4000;
    private const uint WdaNone = 0x00000000;
    private const uint WdaExcludeFromCapture = 0x00000011;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;
    private const int SwRestore = 9;
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppRegistryValueName = "Nook";

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint CbSize;
        public uint DwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo plii);

    /// <summary>Returns OS-wide elapsed time since the last keyboard or mouse input event.</summary>
    public static TimeSpan GetSystemIdleTime()
    {
        var info = new LastInputInfo { CbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;
        var elapsedMs = unchecked((uint)Environment.TickCount - info.DwTime);
        return TimeSpan.FromMilliseconds(elapsedMs);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static bool TryRegisterShortcut(IntPtr hwnd, WinHotKeyShortcut shortcut, out string? error)
    {
        UnregisterHotKey(hwnd, HotkeyId);
        var ok = RegisterHotKey(hwnd, HotkeyId, (uint)shortcut.Modifiers | ModNoRepeat, shortcut.VirtualKey);
        error = ok ? null : $"Shortcut '{shortcut.DisplayString}' is already in use by another Windows app.";
        return ok;
    }

    public static void ApplyScreenCaptureProtection(IntPtr hwnd, bool excludeFromCapture)
    {
        if (hwnd == IntPtr.Zero) return;
        _ = SetWindowDisplayAffinity(hwnd, excludeFromCapture ? WdaExcludeFromCapture : WdaNone);
    }

    public static void ApplyRoundedCornersIfSupported(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            var pref = DwmwcpRound;
            _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref pref, sizeof(int));
        }
        catch
        {
            // Older Windows 10 builds ignore DWMWA_WINDOW_CORNER_PREFERENCE safely.
        }
    }

    public static void ForceForegroundWindow(Window window)
    {
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        var fgHwnd = GetForegroundWindow();
        var currentThread = GetCurrentThreadId();
        var fgThread = fgHwnd != IntPtr.Zero ? GetWindowThreadProcessId(fgHwnd, out _) : 0;

        var attached = false;
        if (fgThread != 0 && fgThread != currentThread)
        {
            attached = AttachThreadInput(currentThread, fgThread, true);
        }

        try
        {
            if (IsIconic(hwnd)) ShowWindow(hwnd, SwRestore);
            window.Show();
            window.Activate();
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached) AttachThreadInput(currentThread, fgThread, false);
        }
    }

    public static void RestorePreviousWindow(IntPtr previousHwnd)
    {
        if (previousHwnd == IntPtr.Zero) return;
        _ = SetForegroundWindow(previousHwnd);
    }

    public static bool IsLaunchAtStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
            return key?.GetValue(AppRegistryValueName) is string s && !string.IsNullOrWhiteSpace(s);
        }
        catch
        {
            return false;
        }
    }

    public static bool SetLaunchAtStartup(bool enabled, out string? error)
    {
        error = null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunRegistryPath, writable: true);
            if (enabled)
            {
                var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    error = "Could not determine executable path for startup registration.";
                    return false;
                }
                key.SetValue(AppRegistryValueName, $"\"{exePath}\" --background");
            }
            else
            {
                key.DeleteValue(AppRegistryValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}

/// <summary>
/// Copies secrets to the Windows Clipboard with Windows 10/11 Clipboard History &amp; Cloud Sync exclusion flags,
/// plus automatic countdown clearing.
/// </summary>
internal sealed class WindowsClipboardService
{
    private readonly DispatcherTimer _clearTimer;
    private readonly DispatcherTimer _bannerTimer;
    private string? _lastCopiedSecret;

    public string? StatusBanner { get; private set; }
    public event Action? StatusChanged;

    public WindowsClipboardService()
    {
        _clearTimer = new DispatcherTimer();
        _clearTimer.Tick += (_, _) =>
        {
            _clearTimer.Stop();
            ClearIfStillMatching();
        };

        _bannerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        _bannerTimer.Tick += (_, _) =>
        {
            _bannerTimer.Stop();
            StatusBanner = null;
            StatusChanged?.Invoke();
        };
    }

    public void CopySecret(string value, string label, ClipboardClearDuration clearAfter)
    {
        if (string.IsNullOrEmpty(value)) return;

        var dataObj = new System.Windows.DataObject();
        dataObj.SetData(System.Windows.DataFormats.UnicodeText, value);
        dataObj.SetData(System.Windows.DataFormats.Text, value);

        // Exclude secrets from Windows Win+V Clipboard History & Cloud Clipboard sync
        // Sensitivity is independent of the automatic clearing timer.
        var zeroDword = BitConverter.GetBytes(0);
        dataObj.SetData("CanIncludeInClipboardHistory", new System.IO.MemoryStream(zeroDword));
        dataObj.SetData("CanUploadToCloudClipboard", new System.IO.MemoryStream(zeroDword));
        dataObj.SetData("ExcludeClipboardContentFromMonitorProcessing", new System.IO.MemoryStream(zeroDword));

        System.Windows.Clipboard.SetDataObject(dataObj, copy: true);
        _lastCopiedSecret = value;

        _clearTimer.Stop();
        if (clearAfter != ClipboardClearDuration.Off)
        {
            _clearTimer.Interval = TimeSpan.FromSeconds((int)clearAfter);
            _clearTimer.Start();
            StatusBanner = $"Copied {label} · clears in {(int)clearAfter}s";
        }
        else
        {
            StatusBanner = $"Copied {label}";
        }

        _bannerTimer.Stop();
        _bannerTimer.Start();
        StatusChanged?.Invoke();
    }

    private void ClearIfStillMatching()
    {
        try
        {
            if (_lastCopiedSecret is not null &&
                System.Windows.Clipboard.ContainsText() &&
                System.Windows.Clipboard.GetText() == _lastCopiedSecret)
            {
                System.Windows.Clipboard.Clear();
            }
        }
        catch
        {
            // Ignore clipboard contention from external apps.
        }
        finally
        {
            _lastCopiedSecret = null;
        }
    }
}
