using System.Diagnostics;

namespace Nook.Portable.Core;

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
