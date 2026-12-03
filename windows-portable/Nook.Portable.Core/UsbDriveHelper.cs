using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Nook.Portable.Core;

public enum UsbEjectOutcomeKind
{
    Ejected,
    BusyOrBlocked,
    NotRemovable,
    UnsupportedPlatform,
    Failed
}

public sealed record UsbEjectAttemptResult(
    UsbEjectOutcomeKind Kind,
    string Message,
    int? Win32Error = null);

public enum SafeEjectStageStatus
{
    Pending,
    InProgress,
    Succeeded,
    Blocked,
    Failed,
    Skipped
}

public sealed record SafeEjectStageItem(
    int StepNumber,
    string Title,
    SafeEjectStageStatus Status,
    string Detail);

public sealed class SafeEjectProgressState
{
    public SafeEjectStageItem FlushVault { get; set; } = new(1, "1. Flush vault", SafeEjectStageStatus.Pending, "Waiting to flush encrypted vault changes");
    public SafeEjectStageItem LockAndWipeKeys { get; set; } = new(2, "2. Lock & wipe keys", SafeEjectStageStatus.Pending, "Waiting to wipe in-memory keys and clipboard");
    public SafeEjectStageItem CloseHandles { get; set; } = new(3, "3. Close handles", SafeEjectStageStatus.Pending, "Waiting to close watchers, IPC, and directory handles");
    public SafeEjectStageItem OsUsbEject { get; set; } = new(4, "4. OS USB Eject", SafeEjectStageStatus.Pending, "Waiting to request OS removable media ejection");

    public bool VaultIsLocked => LockAndWipeKeys.Status == SafeEjectStageStatus.Succeeded;
    public bool IsBlockedOnOsEject => OsUsbEject.Status is SafeEjectStageStatus.Blocked or SafeEjectStageStatus.Failed;
    public bool IsAbortedBeforeLock => FlushVault.Status == SafeEjectStageStatus.Failed && !VaultIsLocked;
    public string? SummaryMessage { get; set; }

    public IReadOnlyList<SafeEjectStageItem> AllStages =>
        [FlushVault, LockAndWipeKeys, CloseHandles, OsUsbEject];
}

public sealed record PortableDriveContext(
    string RootPath,
    char? DriveLetter,
    bool IsRemovable,
    string VolumeLabel,
    long AvailableFreeBytes)
{
    public uint VolumeBitMask => DriveLetter is >= 'A' and <= 'Z'
        ? 1u << (DriveLetter.Value - 'A')
        : 0u;
}

/// <summary>
/// Detects removable USB media, matches Win32 WM_DEVICECHANGE volume bitmasks, and launches
/// a detached System32-hosted safe-eject command once NookPortable releases all USB handles.
/// </summary>
public static class UsbDriveHelper
{
    public const int WmDeviceChange = 0x0219;
    public const int DbtDeviceQueryRemove = 0x8001;
    public const int DbtDeviceRemoveComplete = 0x8004;
    public const int DbtDevTypVolume = 0x00000002;

    public static PortableDriveContext InspectDirectoryDrive(string directoryPath)
    {
        try
        {
            var full = Path.GetFullPath(directoryPath);
            var root = Path.GetPathRoot(full) ?? string.Empty;
            char? letter = root.Length >= 2 && root[1] == ':' && char.IsLetter(root[0])
                ? char.ToUpperInvariant(root[0])
                : null;

            if (letter is not null)
            {
                var info = new DriveInfo(root);
                if (info.IsReady)
                {
                    return new PortableDriveContext(
                        root,
                        letter,
                        info.DriveType == DriveType.Removable,
                        string.IsNullOrWhiteSpace(info.VolumeLabel) ? "USB Drive" : info.VolumeLabel,
                        info.AvailableFreeSpace);
                }
            }

            return new PortableDriveContext(root, letter, false, string.Empty, 0);
        }
        catch
        {
            return new PortableDriveContext(string.Empty, null, false, string.Empty, 0);
        }
    }

    public static bool IsDriveAffected(uint unitMask, char? driveLetter)
    {
        if (driveLetter is null) return false;
        var upper = char.ToUpperInvariant(driveLetter.Value);
        if (upper is < 'A' or > 'Z') return false;
        var bit = 1u << (upper - 'A');
        return (unitMask & bit) != 0;
    }

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint FsctlLockVolume = 0x00090018;
    private const uint FsctlDismountVolume = 0x00090020;
    private const uint IoctlStorageMediaRemoval = 0x002D4804;
    private const uint IoctlStorageEjectMedia = 0x002D4808;
    private const int ErrorAccessDenied = 5;
    private const int ErrorSharingViolation = 32;
    private const int ErrorLockViolation = 33;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        uint nInBufferSize,
        IntPtr lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice,
        uint dwIoControlCode,
        ref byte lpInBuffer,
        uint nInBufferSize,
        IntPtr lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    /// <summary>
    /// Attempts a real Win32 volume lock, dismount, and media eject so the UI can report honest
    /// completion or blocked/busy handles instead of assuming a fire-and-forget eject succeeded.
    /// </summary>
    public static UsbEjectAttemptResult TryEjectVolumeSynchronously(char? driveLetter)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new UsbEjectAttemptResult(
                UsbEjectOutcomeKind.UnsupportedPlatform,
                "Windows OS USB ejection is only available on Windows.");
        }

        if (driveLetter is null)
        {
            return new UsbEjectAttemptResult(
                UsbEjectOutcomeKind.NotRemovable,
                "No removable drive letter is associated with this workspace.");
        }

        var upper = char.ToUpperInvariant(driveLetter.Value);
        if (upper is < 'A' or > 'Z')
        {
            return new UsbEjectAttemptResult(
                UsbEjectOutcomeKind.NotRemovable,
                $"'{driveLetter}' is not a valid Windows drive letter.");
        }

        var devicePath = $@"\\.\{upper}:";
        var handle = CreateFileW(
            devicePath,
            GenericRead | GenericWrite,
            FileShareRead | FileShareWrite,
            IntPtr.Zero,
            OpenExisting,
            0,
            IntPtr.Zero);

        if (handle == IntPtr.Zero || handle == new IntPtr(-1))
        {
            var err = Marshal.GetLastWin32Error();
            if (err is ErrorAccessDenied or ErrorSharingViolation or ErrorLockViolation)
            {
                return new UsbEjectAttemptResult(
                    UsbEjectOutcomeKind.BusyOrBlocked,
                    $"Drive {upper}: cannot be locked right now (Win32 error {err}). Close open files, Explorer windows, terminals, or exit Nook Portable if it is running directly from {upper}:.",
                    err);
            }
            return new UsbEjectAttemptResult(
                UsbEjectOutcomeKind.Failed,
                $"Could not open volume {upper}: for safe eject (Win32 error {err}).",
                err);
        }

        try
        {
            if (!DeviceIoControl(handle, FsctlLockVolume, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero))
            {
                var err = Marshal.GetLastWin32Error();
                return new UsbEjectAttemptResult(
                    UsbEjectOutcomeKind.BusyOrBlocked,
                    $"Drive {upper}: still has open handles (Win32 error {err}). Close files/terminals on {upper}: or use \"Exit Without OS Eject\" (required when NookPortable.exe itself runs from {upper}:) and eject from Windows taskbar.",
                    err);
            }

            if (!DeviceIoControl(handle, FsctlDismountVolume, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero))
            {
                var err = Marshal.GetLastWin32Error();
                return new UsbEjectAttemptResult(
                    UsbEjectOutcomeKind.BusyOrBlocked,
                    $"Drive {upper}: could not be dismounted cleanly (Win32 error {err}).",
                    err);
            }

            byte preventRemoval = 0;
            _ = DeviceIoControl(handle, IoctlStorageMediaRemoval, ref preventRemoval, sizeof(byte), IntPtr.Zero, 0, out _, IntPtr.Zero);

            if (!DeviceIoControl(handle, IoctlStorageEjectMedia, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero))
            {
                var err = Marshal.GetLastWin32Error();
                return new UsbEjectAttemptResult(
                    UsbEjectOutcomeKind.BusyOrBlocked,
                    $"Drive {upper}: was dismounted, but Windows could not eject the removable device (Win32 error {err}). Retry or exit without OS eject.",
                    err);
            }

            return new UsbEjectAttemptResult(
                UsbEjectOutcomeKind.Ejected,
                $"Drive {upper}: was safely locked, dismounted, and ejected by Windows.");
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    /// <summary>
    /// Launches a detached Windows Shell Eject command running out of System32 after a short delay
    /// so NookPortable.exe can exit completely and release every directory/file handle first.
    /// </summary>
    public static bool TryScheduleWindowsUsbEject(char? driveLetter)
    {
        if (!OperatingSystem.IsWindows() || driveLetter is null) return false;
        var upper = char.ToUpperInvariant(driveLetter.Value);
        if (upper is < 'A' or > 'Z') return false;

        try
        {
            var sysDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var script = $"Start-Sleep -Milliseconds 450; (New-Object -ComObject Shell.Application).NameSpace(17).ParseName('{upper}:').InvokeVerb('Eject')";
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                WorkingDirectory = string.IsNullOrEmpty(sysDir) ? Environment.CurrentDirectory : sysDir,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-WindowStyle");
            psi.ArgumentList.Add("Hidden");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add(script);

            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
