using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;

namespace Nook.Setup;

internal sealed class InstallOptions
{
    public string InstallDir { get; set; } = InstallerEngine.DefaultInstallDirectory();
    public bool CreateStartMenuShortcut { get; set; } = true;
    public bool CreateDesktopShortcut { get; set; } = true;
    public bool LaunchAtStartup { get; set; } = true;
    public bool AddCliToUserPath { get; set; } = true;
    public bool LaunchAfterInstall { get; set; } = true;
}

internal static class InstallerEngine
{
    public const string AppVersion = "1.1.0";
    private const string UninstallRegKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Nook";
    private const string RunRegKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string EnvRegKeyPath = @"Environment";
    private const uint WmSettingChange = 0x001A;
    private const uint SmtoAbortIfHung = 0x0002;

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint msg,
        IntPtr wParam,
        string lParam,
        uint fuFlags,
        uint uTimeout,
        out IntPtr lpdwResult);

    public static string DefaultInstallDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local");
        }
        return Path.Combine(localAppData, "Programs", "Nook");
    }

    public static string VaultDataDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Nook");
    }

    public static async Task RunInstallAsync(InstallOptions options, IProgress<(double Percent, string Message)>? progress = null)
    {
        progress?.Report((5, "Stopping any running Nook background process…"));
        await Task.Run(StopRunningNookProcesses);

        Directory.CreateDirectory(options.InstallDir);

        progress?.Report((15, "Extracting Nook application & CLI binaries…"));
        long totalBytes = await Task.Run(() => ExtractEmbeddedPayload(options.InstallDir, progress));

        // Copy running setup binary as Uninstall-Nook.exe inside install directory
        progress?.Report((78, "Installing uninstaller…"));
        var selfExe = Environment.ProcessPath;
        var uninstallerPath = Path.Combine(options.InstallDir, "Uninstall-Nook.exe");
        if (!string.IsNullOrWhiteSpace(selfExe) && File.Exists(selfExe) &&
            !string.Equals(Path.GetFullPath(selfExe), Path.GetFullPath(uninstallerPath), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(selfExe, uninstallerPath, overwrite: true);
        }

        var mainExe = Path.Combine(options.InstallDir, "Nook.exe");
        var iconPath = Path.Combine(options.InstallDir, "Nook.ico");
        if (!File.Exists(iconPath)) iconPath = mainExe;

        if (options.CreateStartMenuShortcut)
        {
            progress?.Report((84, "Creating Start Menu shortcut…"));
            var startMenuDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            Directory.CreateDirectory(startMenuDir);
            CreateShortcut(
                Path.Combine(startMenuDir, "Nook.lnk"),
                mainExe,
                options.InstallDir,
                "Nook — Pastel Notes & Encrypted Secrets Vault",
                iconPath);
        }

        if (options.CreateDesktopShortcut)
        {
            progress?.Report((88, "Creating Desktop shortcut…"));
            var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (!string.IsNullOrWhiteSpace(desktopDir))
            {
                CreateShortcut(
                    Path.Combine(desktopDir, "Nook.lnk"),
                    mainExe,
                    options.InstallDir,
                    "Nook — Pastel Notes & Encrypted Secrets Vault",
                    iconPath);
            }
        }

        progress?.Report((92, "Configuring startup & PATH integration…"));
        SetRunAtStartup(options.LaunchAtStartup ? mainExe : null);
        UpdateUserPath(options.InstallDir, add: options.AddCliToUserPath);

        progress?.Report((96, "Registering in Windows Installed Apps…"));
        RegisterUninstaller(options.InstallDir, mainExe, uninstallerPath, totalBytes);

        progress?.Report((100, "Installation complete!"));

        if (options.LaunchAfterInstall && File.Exists(mainExe))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = mainExe,
                WorkingDirectory = options.InstallDir,
                UseShellExecute = true
            });
        }
    }

    public static void RunUninstall(string? explicitInstallDir = null, bool removeVaultData = false)
    {
        var installDir = explicitInstallDir;
        if (string.IsNullOrWhiteSpace(installDir))
        {
            using var reg = Registry.CurrentUser.OpenSubKey(UninstallRegKeyPath, writable: false);
            installDir = reg?.GetValue("InstallLocation") as string;
        }
        if (string.IsNullOrWhiteSpace(installDir))
        {
            var selfDir = Path.GetDirectoryName(Environment.ProcessPath);
            installDir = !string.IsNullOrWhiteSpace(selfDir) ? selfDir : DefaultInstallDirectory();
        }

        StopRunningNookProcesses();

        // Remove shortcuts
        TryDeleteFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Nook.lnk"));
        TryDeleteFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Nook.lnk"));

        // Clean startup, PATH, and Uninstall registry entries
        SetRunAtStartup(null);
        UpdateUserPath(installDir, add: false);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallRegKeyPath, throwOnMissingSubKey: false);

        if (removeVaultData)
        {
            var dataDir = VaultDataDirectory();
            if (Directory.Exists(dataDir))
            {
                try { Directory.Delete(dataDir, recursive: true); } catch { }
            }
        }

        // Schedule delayed removal of install directory so Uninstall-Nook.exe can exit cleanly first
        if (Directory.Exists(installDir))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c ping 127.0.0.1 -n 2 > nul & rmdir /s /q \"{installDir}\"",
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
    }

    private static long ExtractEmbeddedPayload(string installDir, IProgress<(double Percent, string Message)>? progress)
    {
        var asm = Assembly.GetExecutingAssembly();
        var resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("payload.zip", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Installer payload.zip resource was not found inside this setup executable.");

        using var stream = asm.GetManifestResourceStream(resName)!;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

        long totalBytes = 0;
        var count = Math.Max(1, archive.Entries.Count);
        var index = 0;

        foreach (var entry in archive.Entries)
        {
            index++;
            var destPath = Path.GetFullPath(Path.Combine(installDir, entry.FullName));
            if (!destPath.StartsWith(Path.GetFullPath(installDir), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(destPath);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            entry.ExtractToFile(destPath, overwrite: true);
            totalBytes += entry.Length;

            var pct = 15.0 + (60.0 * index / count);
            progress?.Report((pct, $"Extracting {entry.Name}…"));
        }

        return totalBytes;
    }

    public static void StopRunningNookProcesses()
    {
        var currentPid = Environment.ProcessId;
        foreach (var name in new[] { "Nook", "nook-cli" })
        {
            foreach (var proc in Process.GetProcessesByName(name))
            {
                try
                {
                    if (proc.Id == currentPid) continue;
                    if (proc.CloseMainWindow())
                    {
                        proc.WaitForExit(1500);
                    }
                    if (!proc.HasExited)
                    {
                        proc.Kill();
                        proc.WaitForExit(1500);
                    }
                }
                catch
                {
                    // Process already exited or belongs to another session
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
    }

    private static void SetRunAtStartup(string? exePath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegKeyPath, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunRegKeyPath, writable: true);
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                key.SetValue("Nook", $"\"{exePath}\" --background");
            }
            else
            {
                key.DeleteValue("Nook", throwOnMissingValue: false);
            }
        }
        catch { }
    }

    private static void UpdateUserPath(string installDir, bool add)
    {
        try
        {
            using var envKey = Registry.CurrentUser.OpenSubKey(EnvRegKeyPath, writable: true)
                               ?? Registry.CurrentUser.CreateSubKey(EnvRegKeyPath, writable: true);
            var existing = envKey.GetValue("Path", string.Empty, RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? string.Empty;
            var parts = existing.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

            var normalizedTarget = installDir.TrimEnd('\\');
            parts.RemoveAll(p => string.Equals(p.TrimEnd('\\'), normalizedTarget, StringComparison.OrdinalIgnoreCase));

            if (add)
            {
                parts.Add(installDir);
            }

            var updated = string.Join(";", parts);
            envKey.SetValue("Path", updated, RegistryValueKind.ExpandString);

            // Notify Explorer & open shells that HKCU\Environment changed
            _ = SendMessageTimeout(new IntPtr(0xFFFF), WmSettingChange, IntPtr.Zero, "Environment", SmtoAbortIfHung, 1500, out _);
        }
        catch { }
    }

    private static void RegisterUninstaller(string installDir, string mainExe, string uninstallerPath, long totalBytes)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallRegKeyPath, writable: true);
        key.SetValue("DisplayName", "Nook — Pastel Notes & Secrets Vault");
        key.SetValue("DisplayVersion", AppVersion);
        key.SetValue("Publisher", "Nook");
        key.SetValue("DisplayIcon", $"{mainExe},0");
        key.SetValue("InstallLocation", installDir);
        key.SetValue("UninstallString", $"\"{uninstallerPath}\" --uninstall-ui");
        key.SetValue("QuietUninstallString", $"\"{uninstallerPath}\" --uninstall --silent");
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)Math.Max(1024, totalBytes / 1024), RegistryValueKind.DWord);
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void CreateShortcut(string lnkPath, string targetPath, string workingDir, string description, string iconPath)
    {
        var link = (IShellLinkW)new ShellLink();
        link.SetPath(targetPath);
        link.SetWorkingDirectory(workingDir);
        link.SetDescription(description);
        link.SetIconLocation(iconPath, 0);
        ((IPersistFile)link).Save(lnkPath, fRemember: true);
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}
