using System.Security.Cryptography;
using System.Text;
using Nook.Core.Models;
using Nook.Core.Security;
using Nook.Core.Storage;

namespace Nook.Portable.Core;

/// <summary>
/// Key store used in Portable Mode that refuses machine-bound DPAPI keys by default,
/// ensuring vaults created on USB drives or cloud folders remain 100% decryptable on any PC or Mac.
/// </summary>
public sealed class PortableZeroKeyStore : IMasterKeyStore
{
    public byte[] LoadOrCreateKey() =>
        throw new VaultStoreException(
            VaultStoreErrorKind.RequiresMasterPassphrase,
            "Portable vaults use Zero-Key Master Password encryption so they work across any computer.");

    public byte[]? TryLoadKey() =>
        throw new VaultStoreException(
            VaultStoreErrorKind.RequiresMasterPassphrase,
            "Portable vaults use Zero-Key Master Password encryption so they work across any computer.");

    public void DeleteKey()
    {
        // Zero keys are stored on the host machine in Portable Mode.
    }
}

/// <summary>
/// Resolves self-contained portable data paths (.\NookData\ next to the executable) without writing to
/// %LOCALAPPDATA% or the Windows Registry. Windows and other host software may still retain traces.
/// </summary>
public sealed class PortableWorkspace
{
    public const string DataFolderName = "NookData";
    public string AppRootDirectory { get; }
    public string DataDirectory { get; }
    public string VaultFilePath { get; }
    public string SettingsFilePath { get; }
    public string WorkspaceHash { get; }
    public string IpcPipeName { get; }

    public PortableWorkspace(string? explicitRootDirectory = null)
    {
        var envOverride = Environment.GetEnvironmentVariable("NOOK_PORTABLE_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(explicitRootDirectory))
        {
            AppRootDirectory = Path.GetFullPath(explicitRootDirectory);
            DataDirectory = Path.Combine(AppRootDirectory, DataFolderName);
        }
        else if (!string.IsNullOrWhiteSpace(envOverride))
        {
            DataDirectory = Path.GetFullPath(envOverride);
            AppRootDirectory = Path.GetDirectoryName(DataDirectory) ?? AppContext.BaseDirectory;
        }
        else
        {
            // Environment.ProcessPath points to the real .exe on the USB/portable folder
            // even when PublishSingleFile extracts native DLLs internally.
            var exeDir = Path.GetDirectoryName(Environment.ProcessPath);
            var baseDir = !string.IsNullOrWhiteSpace(exeDir) ? exeDir : AppContext.BaseDirectory;
            var dirName = Path.GetFileName(baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var parentDir = Path.GetDirectoryName(baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

            // Support clean shared-runtime layout where binaries live inside .\bin\, .\win-x64\, or .\win-arm64\
            // while .\NookData\ stays cleanly in the parent portable/USB root folder.
            if (!string.IsNullOrWhiteSpace(parentDir) &&
                (dirName.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                 dirName.Equals("win-x64", StringComparison.OrdinalIgnoreCase) ||
                 dirName.Equals("win-arm64", StringComparison.OrdinalIgnoreCase)))
            {
                AppRootDirectory = parentDir;
            }
            else
            {
                AppRootDirectory = baseDir;
            }
            DataDirectory = Path.Combine(AppRootDirectory, DataFolderName);
        }

        VaultFilePath = Path.Combine(DataDirectory, "vault.nook");
        SettingsFilePath = Path.Combine(DataDirectory, "settings.json");
        WorkspaceHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(DataDirectory.ToLowerInvariant())))[..16];
        IpcPipeName = $"Nook.Portable.Agent.{WorkspaceHash}";
    }

    public bool VaultExists => File.Exists(VaultFilePath);

    public void EnsureDataDirectory()
    {
        Directory.CreateDirectory(DataDirectory);
    }

    public VaultStore CreateVaultStore(bool readOnly = false) =>
        new(VaultFilePath, new PortableZeroKeyStore(), readOnly: readOnly);

    public SettingsStore CreateSettingsStore() =>
        new(SettingsFilePath);

    public static VaultDocument CreateStarterDocument() => new()
    {
        Notes =
        [
            new NoteItem
            {
                Title = "Welcome to Nook Portable",
                Category = NoteCategory.Note,
                Body = "This vault lives inside .\\NookData\\vault.nook using NOOKv3 Argon2id + AES-256-GCM encryption. Windows and other host software may retain traces, caches, or logs.",
                Secrets =
                [
                    new SecretEntry { Label = "Shortcut", Value = "Alt + Space to summon Nook", IsMaskedByDefault = false },
                    new SecretEntry { Label = "Safe Eject", Value = "Click '⏏ Eject' before unplugging USB", IsMaskedByDefault = false },
                    new SecretEntry { Label = "Sample Secret", Value = "portable-argon2id-aes256", IsMaskedByDefault = true }
                ],
                IsPinned = true
            },
            .. VaultStore.StarterNotes().Skip(1)
        ],
        QuickLaunchItems = VaultStore.StarterQuickLaunchItems()
    };

    /// <summary>
    /// Initializes a brand-new cross-machine portable vault encrypted with NOOKv3 Argon2id (+ optional 2FA Keyfile).
    /// </summary>
    public (VaultDocument Document, VaultSessionKey Session) InitializeNewPortableVault(
        string masterPassword,
        int pbkdf2Iterations = VaultCrypto.DefaultPbkdf2Iterations,
        VaultKdfAlgorithm kdf = VaultKdfAlgorithm.Argon2id,
        ReadOnlySpan<byte> keyfileBytes = default,
        int argon2MemoryKiB = VaultCrypto.DefaultArgon2MemoryKiB,
        int argon2TimeCost = VaultCrypto.DefaultArgon2TimeCost)
    {
        if (string.IsNullOrWhiteSpace(masterPassword) || masterPassword.Trim().Length < 6)
        {
            throw new VaultStoreException(
                VaultStoreErrorKind.WeakBackupPassphrase,
                "Portable Master Password must be at least 6 characters.");
        }

        var store = CreateVaultStore();
        if (store.InspectCurrentHeader() is not null)
            throw new VaultStoreException(VaultStoreErrorKind.SyncConflict, "Vault already exists; it was not initialized or replaced.");
        EnsureDataDirectory();
        var doc = CreateStarterDocument();

        var session = store.EnablePassphraseProtection(
            masterPassword,
            doc,
            iterations: pbkdf2Iterations,
            kdf: kdf,
            keyfileBytes: keyfileBytes,
            argon2MemoryKiB: argon2MemoryKiB,
            argon2TimeCost: argon2TimeCost);
        return (doc, session);
    }
}
