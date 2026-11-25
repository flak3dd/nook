using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Nook.Core.Security;
using Nook.Core.Storage;
using Nook.Portable.Core;

namespace Nook.Portable.Installer;

internal sealed record SuggestedDestination(
    string Label,
    string TargetPath,
    bool IsRemovable,
    long? FreeBytes);

internal sealed record PortableExtractSummary(
    bool PreservedExistingVault,
    bool MigratedDesktopVault,
    int VerifiedFileCount,
    string VerificationNote);

internal static class PortableExtractorEngine
{
    public const string AppVersion = "1.1.0";
    public const long MinimumRequiredBytes = 150L * 1024 * 1024; // 150 MB safety floor

    public static List<SuggestedDestination> DetectSuggestedDestinations()
    {
        var list = new List<SuggestedDestination>();

        // 1. Prioritize Removable USB Drives first with free-space readout
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Removable) continue;
                var vol = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "USB Drive" : drive.VolumeLabel;
                var path = Path.Combine(drive.RootDirectory.FullName, "NookPortable");
                var freeText = FormatBytes(drive.AvailableFreeSpace);
                list.Add(new SuggestedDestination($"💾 {vol} ({drive.Name.TrimEnd('\\')}) · {freeText} free", path, true, drive.AvailableFreeSpace));
            }
        }
        catch { }

        // 2. Folder beside the installer executable itself
        var exeDir = Path.GetDirectoryName(Environment.ProcessPath) ?? Environment.CurrentDirectory;
        list.Add(new SuggestedDestination("📁 Current Folder", Path.Combine(exeDir, "NookPortable"), false, TryGetFreeBytes(exeDir)));

        // 3. User Desktop
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!string.IsNullOrWhiteSpace(desktop))
        {
            list.Add(new SuggestedDestination("🖥 Desktop", Path.Combine(desktop, "NookPortable"), false, TryGetFreeBytes(desktop)));
        }

        return list;
    }

    public static bool DesktopVaultExists() => File.Exists(VaultStore.DefaultVaultPath());

    public static VaultProtectionMode? DesktopVaultProtectionMode()
    {
        if (!DesktopVaultExists()) return null;
        try { return new VaultStore().CurrentProtectionMode(); }
        catch { return null; }
    }

    public static long? TryGetFreeBytes(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root)) return null;
            var di = new DriveInfo(root);
            return di.IsReady ? di.AvailableFreeSpace : null;
        }
        catch { return null; }
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024 * 1024):0.0} GB";
        if (bytes >= 1024L * 1024) return $"{bytes / (1024.0 * 1024):0} MB";
        return $"{bytes / 1024.0:0} KB";
    }

    public static async Task<PortableExtractSummary> ExtractPortableBundleAsync(
        string destinationDir,
        bool launchAfterExtract,
        bool migrateDesktopVault = false,
        string? desktopPassphrase = null,
        string? newPortablePassphrase = null,
        IProgress<(double Percent, string Message)>? progress = null)
    {
        var fullDest = Path.GetFullPath(destinationDir);
        var dataDir = Path.Combine(fullDest, "NookData");
        var preservedExistingVault = File.Exists(Path.Combine(dataDir, "vault.nook"));

        // Free-space preflight check
        if (TryGetFreeBytes(fullDest) is { } freeBytes && freeBytes < MinimumRequiredBytes)
        {
            throw new IOException($"Not enough free space on target drive ({FormatBytes(freeBytes)} available, need at least {FormatBytes(MinimumRequiredBytes)}).");
        }

        progress?.Report((6, "Closing any running NookPortable instance in target folder…"));
        await Task.Run(() => StopPortableInstanceInDirectory(fullDest));

        Directory.CreateDirectory(fullDest);
        Directory.CreateDirectory(dataDir);

        progress?.Report((16, "Extracting self-contained Portable App module…"));
        var extractedFiles = new List<string>();
        await Task.Run(() =>
        {
            var asm = Assembly.GetExecutingAssembly();
            var resName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("portable-payload.zip", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("Embedded portable-payload.zip resource was not found.");

            using var stream = asm.GetManifestResourceStream(resName)!;
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

            var total = Math.Max(1, archive.Entries.Count);
            var idx = 0;

            foreach (var entry in archive.Entries)
            {
                idx++;
                var targetPath = Path.GetFullPath(Path.Combine(fullDest, entry.FullName));
                if (!targetPath.StartsWith(fullDest, StringComparison.OrdinalIgnoreCase)) continue;

                // Never overwrite user's existing NookData\vault.nook or NookData\settings.json during an upgrade!
                if (targetPath.StartsWith(dataDir, StringComparison.OrdinalIgnoreCase) && File.Exists(targetPath))
                {
                    continue;
                }

                if (string.IsNullOrEmpty(entry.Name))
                {
                    Directory.CreateDirectory(targetPath);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                entry.ExtractToFile(targetPath, overwrite: true);
                extractedFiles.Add(entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                progress?.Report((16.0 + (62.0 * idx / total), $"Unpacking {entry.Name}…"));
            }
        });

        WritePortableHelperScripts(fullDest);

        // Post-extract SHA-256 verification
        progress?.Report((84, "Verifying SHA-256 integrity of extracted binaries…"));
        var (verifiedCount, verifyNote) = await Task.Run(() => VerifyAndWriteManifest(fullDest, extractedFiles));

        // Optional Desktop Vault Migration -> NOOKv3 Argon2id Portable Vault
        var migrated = false;
        if (migrateDesktopVault && !preservedExistingVault && DesktopVaultExists())
        {
            progress?.Report((92, "Migrating Desktop Nook vault to Zero-Key NOOKv3 Argon2id…"));
            await Task.Run(() => MigrateDesktopVaultToPortable(fullDest, desktopPassphrase, newPortablePassphrase));
            migrated = true;
        }

        progress?.Report((100, preservedExistingVault
            ? $"Updated binaries ({verifyNote}) — existing NookData\\vault.nook preserved!"
            : migrated
                ? $"Installed & migrated Desktop vault to NOOKv3 Argon2id ({verifyNote})!"
                : $"Portable installation complete ({verifyNote})!"));

        var appExe = Path.Combine(fullDest, "NookPortable.exe");
        if (launchAfterExtract && File.Exists(appExe))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = appExe,
                WorkingDirectory = fullDest,
                UseShellExecute = true
            });
        }

        return new PortableExtractSummary(preservedExistingVault, migrated, verifiedCount, verifyNote);
    }

    private static (int Count, string Note) VerifyAndWriteManifest(string fullDest, List<string> extractedRelPaths)
    {
        var manifestPath = Path.Combine(fullDest, "manifest.sha256");
        if (File.Exists(manifestPath))
        {
            var checkedCount = 0;
            foreach (var rawLine in File.ReadAllLines(manifestPath))
            {
                var line = rawLine.Trim();
                if (string.IsNullOrEmpty(line)) continue;
                var parts = line.Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2) continue;
                var expectedHash = parts[0].Trim();
                var rel = parts[1].Trim().TrimStart('*').Replace('/', Path.DirectorySeparatorChar);
                var filePath = Path.Combine(fullDest, rel);
                if (!File.Exists(filePath)) continue;

                var actualHash = ComputeSha256Hex(filePath);
                if (!string.Equals(expectedHash, actualHash, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"SHA-256 integrity mismatch for {rel}. Expected {expectedHash}, got {actualHash}.");
                }
                checkedCount++;
            }
            return (checkedCount, $"SHA-256 verified ({checkedCount} files)");
        }

        // Write a fresh NookPortable.sha256 manifest for key binaries
        var sb = new StringBuilder();
        var count = 0;
        foreach (var fileName in new[] { "NookPortable.exe", "nook-portable-cli.exe" })
        {
            var fp = Path.Combine(fullDest, fileName);
            if (!File.Exists(fp)) continue;
            sb.AppendLine($"{ComputeSha256Hex(fp)}  {fileName}");
            count++;
        }
        File.WriteAllText(Path.Combine(fullDest, "NookPortable.sha256"), sb.ToString());
        return (count, $"SHA-256 checksummed ({count} binaries)");
    }

    private static string ComputeSha256Hex(string filePath)
    {
        using var fs = File.OpenRead(filePath);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    private static void MigrateDesktopVaultToPortable(string portableDestDir, string? desktopPassphrase, string? newPortablePassphrase)
    {
        var portablePass = string.IsNullOrWhiteSpace(newPortablePassphrase) ? desktopPassphrase : newPortablePassphrase;
        if (string.IsNullOrWhiteSpace(portablePass) || portablePass.Trim().Length < 6)
        {
            throw new InvalidOperationException("Enter a Portable Master Password (at least 6 characters) to migrate your Desktop vault.");
        }

        var desktopStore = new VaultStore();
        var mode = desktopStore.CurrentProtectionMode();
        Nook.Core.Models.VaultDocument doc;
        if (mode == VaultProtectionMode.Passphrase)
        {
            if (string.IsNullOrEmpty(desktopPassphrase))
            {
                throw new InvalidOperationException("Enter your existing Desktop Master Password to migrate the vault.");
            }
            var unlocked = desktopStore.UnlockWithPassphrase(desktopPassphrase);
            unlocked.Session.Dispose();
            doc = unlocked.Document;
        }
        else
        {
            doc = desktopStore.LoadOrInitialize();
        }

        var ws = new PortableWorkspace(portableDestDir);
        ws.EnsureDataDirectory();
        var portableStore = ws.CreateVaultStore();
        using var session = portableStore.EnablePassphraseProtection(portablePass, doc, kdf: VaultKdfAlgorithm.Argon2id);
    }

    public static void WritePortableHelperScripts(string fullDest)
    {
        File.WriteAllText(
            Path.Combine(fullDest, "Launch-Nook-Portable.bat"),
            "@echo off\r\ncd /d \"%~dp0\"\r\nstart \"\" \"%~dp0NookPortable.exe\" %*\r\n");

        File.WriteAllText(
            Path.Combine(fullDest, "Portable-Shell.bat"),
            "@echo off\r\nset \"PATH=%~dp0;%PATH%\"\r\necho Nook Portable CLI ready! Try: nook-portable-cli folders ^| env ^<folder^> -- ^<cmd^> ^| doctor\r\ncmd /k \"cd /d %~dp0\"\r\n");

        File.WriteAllText(
            Path.Combine(fullDest, "Portable-Shell.ps1"),
            """
            # Nook Portable PowerShell Launcher with Tab Completion
            $NookRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
            $env:PATH = "$NookRoot;$env:PATH"
            $env:NOOK_PORTABLE_DATA_DIR = Join-Path $NookRoot "NookData"

            $subcommands = @('folders', 'list', 'env', 'print-env', 'get', 'totp', 'search', 'scan', 'import-dotenv', 'export-backup', 'doctor', 'version', 'help')
            Register-ArgumentCompleter -Native -CommandName 'nook-portable-cli','nook-portable-cli.exe' -ScriptBlock {
                param($wordToComplete, $commandAst, $cursorPosition)
                $subcommands | Where-Object { $_ -like "$wordToComplete*" } | ForEach-Object {
                    [System.Management.Automation.CompletionResult]::new($_, $_, 'ParameterValue', $_)
                }
            }

            Write-Host "🎒 Nook Portable PowerShell Ready ($NookRoot)" -ForegroundColor Green
            Write-Host "   Commands: nook-portable-cli folders | env <folder> -- <cmd> | get | totp | search | scan | doctor" -ForegroundColor DarkGray
            """);
    }

    private static void StopPortableInstanceInDirectory(string targetDir)
    {
        foreach (var proc in Process.GetProcessesByName("NookPortable"))
        {
            try
            {
                var exe = proc.MainModule?.FileName;
                if (exe is not null && exe.StartsWith(targetDir, StringComparison.OrdinalIgnoreCase))
                {
                    if (proc.CloseMainWindow()) proc.WaitForExit(1200);
                    if (!proc.HasExited) { proc.Kill(); proc.WaitForExit(1200); }
                }
            }
            catch { }
            finally { proc.Dispose(); }
        }
    }
}
