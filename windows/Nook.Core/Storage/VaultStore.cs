using System.Security.Cryptography;
using Nook.Core.Models;
using Nook.Core.Security;
using Nook.Core.Services;

namespace Nook.Core.Storage;

public enum VaultStoreErrorKind
{
    RequiresMasterPassphrase,
    MissingVaultFile,
    InvalidPassphraseHeader,
    WeakBackupPassphrase,
    SyncConflict,
    ReadOnly,
    MissingMasterKey
}

public sealed class VaultStoreException(VaultStoreErrorKind kind, string message) : Exception(message)
{
    public VaultStoreErrorKind Kind { get; } = kind;
}

public sealed record VaultBackupMergeSummary(
    VaultDocument Document,
    int AddedNotes,
    int UpdatedNotes,
    int AddedEndpoints);

public sealed record ResolvedVaultEnvironment(
    string MatchedName,
    bool IsFolder,
    int NoteCount,
    Dictionary<string, string> Variables);

public sealed record BackupVerificationResult(
    int NoteCount,
    int ActiveNoteCount,
    int TrashedNoteCount,
    int SecretCount,
    int QuickLaunchCount,
    string KdfName,
    DateTimeOffset VerifiedAt);

public sealed record VaultDiskConflictSummary(
    string VaultPath,
    bool PrimaryExists,
    long? PrimarySizeBytes,
    DateTimeOffset? PrimaryModifiedUtc,
    string? PrimaryHeaderSummary,
    string? ReadError,
    IReadOnlyList<string> ConflictCopies);

public sealed class VaultSessionKey : IDisposable
{
    private readonly object _gate = new();
    private readonly byte[] _key;
    private bool _disposed;
    public VaultEnvelopeHeader Header { get; }
    public bool IsWiped { get { lock (_gate) return _disposed; } }

    internal VaultSessionKey(byte[] key, VaultEnvelopeHeader header)
    {
        _key = key;
        Header = header;
    }

    internal void UseKey(Action<byte[]> action)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            action(_key);
        }
    }

    internal VaultDocument Decrypt(VaultCrypto crypto, ReadOnlySpan<byte> ciphertext)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return crypto.Decrypt(ciphertext, _key);
        }
    }

    public void Wipe() => Dispose();

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            CryptographicOperations.ZeroMemory(_key);
        }
        GC.SuppressFinalize(this);
    }

    ~VaultSessionKey()
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                _disposed = true;
                CryptographicOperations.ZeroMemory(_key);
            }
        }
    }
}

public sealed class VaultStore
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> PathWriteGates =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    public string VaultPath { get; }
    public string BackupVaultPath => VaultPath + ".bak";
    public bool HasBackupVault => File.Exists(BackupVaultPath);
    public bool IsReadOnly { get; }
    private readonly IMasterKeyStore _keyStore;
    private readonly VaultCrypto _crypto;
    private readonly object _ioGate = new();
    // Only set from bytes successfully decrypted, or the exact ciphertext just written.
    private string? _authenticatedDigest;

    public VaultStore(string? vaultPath = null, IMasterKeyStore? keyStore = null, VaultCrypto? crypto = null, bool readOnly = false)
    {
        VaultPath = vaultPath ?? DefaultVaultPath();
        _keyStore = keyStore ?? new DpapiMasterKeyStore();
        _crypto = crypto ?? new VaultCrypto();
        IsReadOnly = readOnly;
    }

    // Preserve only this instance's authenticated revision, not an unauthenticated disk state.
    public VaultStore WithReadOnly(bool readOnly)
    {
        lock (_ioGate)
        {
            return new VaultStore(VaultPath, _keyStore, _crypto, readOnly) { _authenticatedDigest = _authenticatedDigest };
        }
    }

    private void RequireWritable()
    {
        if (IsReadOnly)
            throw new VaultStoreException(VaultStoreErrorKind.ReadOnly, "This vault store is read-only; no changes were written.");
    }

    public static string DefaultVaultPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local");
        }
        return Path.Combine(localAppData, "Nook", "vault.nook");
    }

    /// <summary>
    /// Automatic restoration is disabled: a valid header does not authenticate a backup,
    /// and replacing the primary could destroy a newer cloud revision.
    /// </summary>
    public bool RestoreFromBackup()
    {
        if (ReadOptionalBytes(BackupVaultPath) is null) return false;
        throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
            "Automatic backup restoration is disabled. Preserve the primary and backup and recover manually after authenticating the backup.");
    }

    private static byte[]? ReadOptionalBytes(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                $"Vault file cannot be read: '{path}'. Nothing was replaced. ({ex.Message})");
        }
    }

    private (byte[] Bytes, VaultEnvelopeHeader Header) ReadValidatedVaultBytes()
    {
        var bytes = ReadOptionalBytes(VaultPath)
            ?? throw new VaultStoreException(VaultStoreErrorKind.MissingVaultFile, "Encrypted vault file does not exist.");
        return (bytes, _crypto.InspectHeader(bytes));
    }

    public VaultEnvelopeHeader? InspectCurrentHeader()
    {
        var bytes = ReadOptionalBytes(VaultPath);
        if (bytes is not null) return _crypto.InspectHeader(bytes);
        if (ReadOptionalBytes(BackupVaultPath) is not null || HasRetainedRevision())
            throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                "Vault is missing but a backup or retained revision exists. No automatic restore was performed.");
        return null;
    }

    private bool HasRetainedRevision()
    {
        var dir = Path.GetDirectoryName(VaultPath);
        if (string.IsNullOrEmpty(dir)) dir = ".";
        var name = Path.GetFileName(VaultPath);
        var stem = Path.GetFileNameWithoutExtension(VaultPath);
        try
        {
            return Directory.EnumerateFiles(dir).Select(Path.GetFileName).Any(file => file is not null &&
                (file.StartsWith(name + ".revision-", StringComparison.OrdinalIgnoreCase) ||
                 file.StartsWith(name + ".pending-", StringComparison.OrdinalIgnoreCase) ||
                 file.StartsWith(name + ".corrupt", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(file, name + ".restore.tmp", StringComparison.OrdinalIgnoreCase) ||
                 (file.StartsWith(stem + ".conflict-", StringComparison.OrdinalIgnoreCase) && file.EndsWith(".nook", StringComparison.OrdinalIgnoreCase))));
        }
        catch (DirectoryNotFoundException) { return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                $"Could not check the vault directory for retained revisions. ({ex.Message})");
        }
    }

    public VaultProtectionMode CurrentProtectionMode() =>
        InspectCurrentHeader()?.Protection ?? VaultProtectionMode.Keychain;

    public VaultDocument LoadOrInitialize()
    {
        lock (_ioGate) return LoadOrInitializeCore();
    }

    private VaultDocument LoadOrInitializeCore()
    {
        var currentBytes = ReadOptionalBytes(VaultPath);
        if (currentBytes is null)
        {
            RequireWritable();
            if (_authenticatedDigest is not null || ReadOptionalBytes(BackupVaultPath) is not null || HasRetainedRevision())
            {
                throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                    "Vault is missing after it was opened, or a backup or retained revision exists. Nothing was initialized or restored.");
            }
            var key = _keyStore.LoadOrCreateKey();
            try
            {
                var initial = new VaultDocument
                {
                    Notes = StarterNotes(),
                    QuickLaunchItems = StarterQuickLaunchItems()
                };
                SaveWithKey(initial, key, new VaultEnvelopeHeader { Version = 2, Protection = VaultProtectionMode.Keychain });
                return initial;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }

        var ciphertext = currentBytes;
        var header = _crypto.InspectHeader(ciphertext);
        if (header.Protection != VaultProtectionMode.Keychain)
        {
            throw new VaultStoreException(VaultStoreErrorKind.RequiresMasterPassphrase, "Vault is encrypted with a Master Password.");
        }

        RequireWritable();
        var masterKey = _keyStore.TryLoadKey() ?? throw new VaultStoreException(
            VaultStoreErrorKind.MissingMasterKey,
            "The device key for this vault is missing. A new key was not created, and the vault was not replaced.");
        try
        {
            var doc = _crypto.Decrypt(ciphertext, masterKey);
            _authenticatedDigest = Digest(ciphertext);
            if (header.Version < 2 && !IsReadOnly)
            {
                SaveWithKey(doc, masterKey, new VaultEnvelopeHeader { Version = 2, Protection = VaultProtectionMode.Keychain });
            }
            return doc;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(masterKey);
        }
    }

    public (VaultDocument Document, VaultSessionKey Session) UnlockWithPassphrase(string passphrase, ReadOnlySpan<byte> keyfileBytes = default)
    {
        lock (_ioGate)
        {
            var (ciphertext, header) = ReadValidatedVaultBytes();
            if (header.Protection != VaultProtectionMode.Passphrase || header.Salt is null)
            {
                throw new VaultStoreException(VaultStoreErrorKind.InvalidPassphraseHeader, "Vault header is missing key derivation parameters.");
            }

            var derived = _crypto.DeriveKeyForHeader(header, passphrase, keyfileBytes);
            try
            {
                var doc = _crypto.Decrypt(ciphertext, derived);
                _authenticatedDigest = Digest(ciphertext);
                return (doc, new VaultSessionKey(derived, header));
            }
            catch
            {
                CryptographicOperations.ZeroMemory(derived);
                throw;
            }
        }
    }

    public VaultDocument DecryptRaw(ReadOnlySpan<byte> ciphertext, VaultSessionKey? session)
    {
        if (session is not null)
        {
            return session.Decrypt(_crypto, ciphertext);
        }
        RequireWritable();
        var key = _keyStore.TryLoadKey() ?? throw new VaultStoreException(
            VaultStoreErrorKind.MissingMasterKey,
            "The device key for this vault is missing. A new key was not created, and the vault was not replaced.");
        try
        {
            return _crypto.Decrypt(ciphertext, key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public VaultSessionKey EnablePassphraseProtection(
        string passphrase,
        VaultDocument document,
        int iterations = VaultCrypto.DefaultPbkdf2Iterations,
        VaultKdfAlgorithm kdf = VaultKdfAlgorithm.Argon2id,
        ReadOnlySpan<byte> keyfileBytes = default,
        int argon2MemoryKiB = VaultCrypto.DefaultArgon2MemoryKiB,
        int argon2TimeCost = VaultCrypto.DefaultArgon2TimeCost)
    {
        RequireWritable();
        var salt = _crypto.GenerateRandomSalt();
        var hasKeyfile = !keyfileBytes.IsEmpty;
        byte[] derived;
        VaultEnvelopeHeader header;

        if (kdf == VaultKdfAlgorithm.Argon2id)
        {
            derived = _crypto.DeriveArgon2idKey(
                passphrase,
                salt,
                argon2MemoryKiB,
                argon2TimeCost,
                VaultCrypto.DefaultArgon2Parallelism,
                keyfileBytes);
            header = new VaultEnvelopeHeader
            {
                Version = 3,
                Protection = VaultProtectionMode.Passphrase,
                Kdf = VaultKdfAlgorithm.Argon2id,
                Salt = salt,
                MemoryKiB = argon2MemoryKiB,
                TimeCost = argon2TimeCost,
                Parallelism = VaultCrypto.DefaultArgon2Parallelism,
                RequiresKeyfile = hasKeyfile ? true : null
            };
        }
        else
        {
            derived = _crypto.DeriveKey(passphrase, salt, iterations, keyfileBytes);
            header = new VaultEnvelopeHeader
            {
                Version = hasKeyfile ? 3 : 2,
                Protection = VaultProtectionMode.Passphrase,
                Kdf = VaultKdfAlgorithm.Pbkdf2,
                Salt = salt,
                Iterations = iterations,
                RequiresKeyfile = hasKeyfile ? true : null
            };
        }

        try
        {
            SaveWithKey(document, derived, header);
            _keyStore.DeleteKey();
            return new VaultSessionKey(derived, header);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(derived);
            throw;
        }
    }

    public void DisablePassphraseProtection(VaultDocument document)
    {
        RequireWritable();
        var key = _keyStore.LoadOrCreateKey();
        try
        {
            SaveWithKey(document, key, new VaultEnvelopeHeader { Version = 2, Protection = VaultProtectionMode.Keychain });
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public byte[] ExportEncryptedBackup(
        VaultDocument document,
        string passphrase,
        int iterations = VaultCrypto.DefaultPbkdf2Iterations,
        VaultKdfAlgorithm kdf = VaultKdfAlgorithm.Pbkdf2,
        ReadOnlySpan<byte> keyfileBytes = default,
        int argon2MemoryKiB = VaultCrypto.DefaultArgon2MemoryKiB,
        int argon2TimeCost = VaultCrypto.DefaultArgon2TimeCost)
    {
        if (passphrase.Trim().Length < 6)
        {
            throw new VaultStoreException(VaultStoreErrorKind.WeakBackupPassphrase, "Backup password must be at least 6 characters.");
        }
        var salt = _crypto.GenerateRandomSalt();
        var hasKeyfile = !keyfileBytes.IsEmpty;
        byte[] key;
        VaultEnvelopeHeader header;

        if (kdf == VaultKdfAlgorithm.Argon2id)
        {
            key = _crypto.DeriveArgon2idKey(passphrase, salt, argon2MemoryKiB, argon2TimeCost, VaultCrypto.DefaultArgon2Parallelism, keyfileBytes);
            header = new VaultEnvelopeHeader
            {
                Version = 3,
                Protection = VaultProtectionMode.Passphrase,
                Kdf = VaultKdfAlgorithm.Argon2id,
                Salt = salt,
                MemoryKiB = argon2MemoryKiB,
                TimeCost = argon2TimeCost,
                Parallelism = VaultCrypto.DefaultArgon2Parallelism,
                RequiresKeyfile = hasKeyfile ? true : null
            };
        }
        else
        {
            key = _crypto.DeriveKey(passphrase, salt, iterations, keyfileBytes);
            header = new VaultEnvelopeHeader
            {
                Version = hasKeyfile ? 3 : 2,
                Protection = VaultProtectionMode.Passphrase,
                Kdf = VaultKdfAlgorithm.Pbkdf2,
                Salt = salt,
                Iterations = iterations,
                RequiresKeyfile = hasKeyfile ? true : null
            };
        }

        try
        {
            return _crypto.Encrypt(document, key, header);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public VaultDocument ImportEncryptedBackup(ReadOnlySpan<byte> data, string passphrase, ReadOnlySpan<byte> keyfileBytes = default)
    {
        var header = _crypto.InspectHeader(data);
        if (header.Protection != VaultProtectionMode.Passphrase || header.Salt is null)
        {
            throw new VaultStoreException(VaultStoreErrorKind.InvalidPassphraseHeader, "Backup header is missing key derivation parameters.");
        }
        var key = _crypto.DeriveKeyForHeader(header, passphrase, keyfileBytes);
        try
        {
            return _crypto.Decrypt(data, key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// Performs a real non-destructive restore test strictly in memory without touching any disk file
    /// or mutating this VaultStore's authenticated revision. Safe to call even in read-only mode.
    /// </summary>
    public BackupVerificationResult VerifyEncryptedBackup(
        ReadOnlySpan<byte> data,
        string passphrase,
        ReadOnlySpan<byte> keyfileBytes = default)
    {
        var header = _crypto.InspectHeader(data);
        if (header.Protection != VaultProtectionMode.Passphrase || header.Salt is null)
        {
            throw new VaultStoreException(VaultStoreErrorKind.InvalidPassphraseHeader, "Backup header is missing key derivation parameters.");
        }
        var key = _crypto.DeriveKeyForHeader(header, passphrase, keyfileBytes);
        try
        {
            var document = _crypto.Decrypt(data, key);
            var activeCount = 0;
            var trashedCount = 0;
            var secretCount = 0;
            foreach (var note in document.Notes)
            {
                if (note.IsTrashed)
                {
                    trashedCount++;
                }
                else
                {
                    activeCount++;
                    secretCount += note.Secrets.Count;
                }
            }
            var kdfName = header.EffectiveKdf == VaultKdfAlgorithm.Argon2id ? "NOOKv3 Argon2id" : "NOOKv2 PBKDF2";
            return new BackupVerificationResult(
                NoteCount: document.Notes.Count,
                ActiveNoteCount: activeCount,
                TrashedNoteCount: trashedCount,
                SecretCount: secretCount,
                QuickLaunchCount: document.QuickLaunchItems.Count,
                KdfName: kdfName,
                VerifiedAt: DateTimeOffset.UtcNow);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// Collects non-secret metadata about the primary vault file and any sibling conflict copies for recovery UI.
    /// Never decrypts secret values or modifies any file on disk.
    /// </summary>
    public VaultDiskConflictSummary InspectDiskConflictSummary()
    {
        var exists = File.Exists(VaultPath);
        long? sizeBytes = null;
        DateTimeOffset? modifiedUtc = null;
        string? headerSummary = null;
        string? readError = null;

        if (exists)
        {
            try
            {
                var info = new FileInfo(VaultPath);
                sizeBytes = info.Length;
                modifiedUtc = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
            }
            catch (Exception ex)
            {
                readError = ex.Message;
            }

            try
            {
                var bytes = File.ReadAllBytes(VaultPath);
                var header = _crypto.InspectHeader(bytes);
                var modeLabel = header.Protection == VaultProtectionMode.Passphrase
                    ? (header.EffectiveKdf == VaultKdfAlgorithm.Argon2id ? "Master Password (NOOKv3 Argon2id)" : "Master Password (NOOKv2 PBKDF2)")
                    : $"Device DPAPI (NOOKv{header.Version})";
                headerSummary = header.IsKeyfileRequired ? $"{modeLabel} + Keyfile" : modeLabel;
            }
            catch (Exception ex)
            {
                readError = ex.Message;
            }
        }
        else
        {
            readError = "Primary vault file is missing or currently inaccessible.";
        }

        var copies = new List<string>();
        try
        {
            var dir = Path.GetDirectoryName(VaultPath);
            if (string.IsNullOrEmpty(dir)) dir = ".";
            if (Directory.Exists(dir))
            {
                var primaryName = Path.GetFileName(VaultPath);
                var stem = Path.GetFileNameWithoutExtension(VaultPath);
                copies.AddRange(Directory.EnumerateFiles(dir, "*.nook", SearchOption.TopDirectoryOnly)
                    .Where(path =>
                    {
                        var name = Path.GetFileName(path);
                        return !string.Equals(name, primaryName, StringComparison.OrdinalIgnoreCase) &&
                               (name.Contains("conflict", StringComparison.OrdinalIgnoreCase) ||
                                name.StartsWith($"{stem}-", StringComparison.OrdinalIgnoreCase) ||
                                name.StartsWith($"{stem} (", StringComparison.OrdinalIgnoreCase));
                    })
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
            }
        }
        catch
        {
            // Keep metadata inspection best-effort without hiding primary status.
        }

        return new VaultDiskConflictSummary(
            VaultPath: VaultPath,
            PrimaryExists: exists,
            PrimarySizeBytes: sizeBytes,
            PrimaryModifiedUtc: modifiedUtc,
            PrimaryHeaderSummary: headerSummary,
            ReadError: readError,
            ConflictCopies: copies);
    }

    public static VaultDocument CreateTravelDocument(
        VaultDocument source,
        IEnumerable<string> selectedFolders,
        bool includeUnfiled = false,
        bool includeQuickLaunch = false)
    {
        var folderSet = selectedFolders
            .Select(f => f.Trim())
            .Where(f => !string.IsNullOrEmpty(f))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var filteredNotes = source.Notes
            .Where(n => !n.IsTrashed && (n.NormalizedFolder is { } f ? folderSet.Contains(f) : includeUnfiled))
            .Select(n => n.Clone())
            .ToList();

        return new VaultDocument
        {
            Notes = filteredNotes,
            QuickLaunchItems = includeQuickLaunch ? source.QuickLaunchItems.ToList() : []
        };
    }

    public byte[] ExportTravelVault(
        VaultDocument source,
        IEnumerable<string> selectedFolders,
        string passphrase,
        bool includeUnfiled = false,
        bool includeQuickLaunch = false,
        ReadOnlySpan<byte> keyfileBytes = default,
        int argon2MemoryKiB = VaultCrypto.DefaultArgon2MemoryKiB,
        int argon2TimeCost = VaultCrypto.DefaultArgon2TimeCost)
    {
        var travelDoc = CreateTravelDocument(source, selectedFolders, includeUnfiled, includeQuickLaunch);
        return ExportEncryptedBackup(
            travelDoc,
            passphrase,
            kdf: VaultKdfAlgorithm.Argon2id,
            keyfileBytes: keyfileBytes,
            argon2MemoryKiB: argon2MemoryKiB,
            argon2TimeCost: argon2TimeCost);
    }

    public static VaultBackupMergeSummary MergeBackup(VaultDocument current, VaultDocument imported)
    {
        var mergedNotes = current.Notes.Select(n => n.Clone()).ToList();
        var addedNotes = 0;
        var updatedNotes = 0;

        var purgedIds = current.PurgedNoteIds.Concat(imported.PurgedNoteIds).Distinct().ToList();
        var purged = purgedIds.ToHashSet();
        foreach (var incoming in imported.Notes)
        {
            if (purged.Contains(incoming.Id)) continue;
            var idx = mergedNotes.FindIndex(x => x.Id == incoming.Id);
            if (idx >= 0)
            {
                if (incoming.UpdatedAt > mergedNotes[idx].UpdatedAt)
                {
                    mergedNotes[idx] = incoming.Clone();
                    updatedNotes++;
                }
            }
            else
            {
                mergedNotes.Add(incoming.Clone());
                addedNotes++;
            }
        }
        mergedNotes.RemoveAll(n => purged.Contains(n.Id));

        var mergedEndpoints = current.QuickLaunchItems.ToList();
        var addedEndpoints = 0;
        foreach (var ep in imported.QuickLaunchItems)
        {
            var dup = mergedEndpoints.Any(x =>
                x.Id == ep.Id ||
                (string.Equals(x.Address, ep.Address, StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(x.Title, ep.Title, StringComparison.OrdinalIgnoreCase)));
            if (!dup)
            {
                mergedEndpoints.Add(ep);
                addedEndpoints++;
            }
        }

        return new VaultBackupMergeSummary(
            new VaultDocument { Notes = mergedNotes, QuickLaunchItems = mergedEndpoints, PurgedNoteIds = purgedIds },
            addedNotes,
            updatedNotes,
            addedEndpoints);
    }

    public static ResolvedVaultEnvironment? ResolveEnvironment(string target, VaultDocument document, DateTimeOffset? now = null)
    {
        var trimmed = target.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;

        var activeNotes = document.Notes.Where(n => !n.IsTrashed).ToList();
        var folderMatches = activeNotes
            .Where(n => string.Equals(n.NormalizedFolder, trimmed, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.UpdatedAt)
            .ToList();

        if (folderMatches.Count > 0)
        {
            var canonical = folderMatches[^1].NormalizedFolder ?? trimmed;
            return new ResolvedVaultEnvironment(canonical, true, folderMatches.Count, CollectEnv(folderMatches, now));
        }

        var noteMatches = activeNotes
            .Where(n => string.Equals(n.Title.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.UpdatedAt)
            .ToList();

        if (noteMatches.Count > 0)
        {
            var best = noteMatches[^1];
            return new ResolvedVaultEnvironment(best.Title, false, 1, CollectEnv([best], now));
        }

        return null;
    }

    private static Dictionary<string, string> CollectEnv(IEnumerable<NoteItem> notes, DateTimeOffset? now)
    {
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var note in notes)
        {
            foreach (var (k, v) in note.EnvPairs(includeEmpty: false))
            {
                env[k] = v;
            }
            foreach (var entry in note.Secrets)
            {
                if (TotpGenerator.SnapshotFor(entry, now) is { } snap)
                {
                    var raw = entry.Label.Trim();
                    var norm = string.IsNullOrEmpty(raw) ? "NOOK_TOTP" : raw.ToUpperInvariant().Replace(' ', '_');
                    env[$"{norm}_CODE"] = snap.Code;
                }
            }
        }
        return env;
    }

    public void Save(VaultDocument document, VaultSessionKey? session = null)
    {
        RequireWritable();
        lock (_ioGate)
        {
            var current = RequireExpectedRevision();
            if (session is not null)
            {
                session.UseKey(key =>
                {
                    AuthenticateCurrentForSave(current, key);
                    SaveWithKey(document, key, session.Header);
                });
                return;
            }
            if (current is not null && _crypto.InspectHeader(current).Protection == VaultProtectionMode.Passphrase)
            {
                throw new VaultStoreException(VaultStoreErrorKind.RequiresMasterPassphrase, "Vault is encrypted with a Master Password.");
            }
            var key = current is null
                ? _keyStore.LoadOrCreateKey()
                : _keyStore.TryLoadKey() ?? throw new VaultStoreException(
                    VaultStoreErrorKind.MissingMasterKey,
                    "The device key for this vault is missing. A new key was not created, and the vault was not replaced.");
            try
            {
                AuthenticateCurrentForSave(current, key);
                SaveWithKey(document, key, new VaultEnvelopeHeader { Version = 2, Protection = VaultProtectionMode.Keychain });
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
    }

    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    internal void VerifyExpectedRevision()
    {
        lock (_ioGate) { _ = RequireExpectedRevision(); }
    }

    private byte[]? RequireExpectedRevision(bool ignoreOwnNewRevision = false)
    {
        var current = ReadOptionalBytes(VaultPath);
        if (_authenticatedDigest is null)
        {
            if (current is null && ReadOptionalBytes(BackupVaultPath) is null &&
                (ignoreOwnNewRevision || !HasRetainedRevision())) return null;
            throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                "Vault revision is not authenticated, or a backup exists. Nothing was replaced.");
        }
        if (current is null || !string.Equals(_authenticatedDigest, Digest(current), StringComparison.Ordinal))
            throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                "Vault changed or is missing since it was authenticated. Nothing was replaced.");
        return current;
    }

    private void AuthenticateCurrentForSave(byte[]? current, byte[] key)
    {
        if (current is null) return;
        try { _ = _crypto.Decrypt(current, key); }
        catch (VaultCryptoException)
        {
            throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                "The current vault cannot be authenticated with this session. Nothing was replaced.");
        }
    }

    private void SaveWithKey(VaultDocument document, ReadOnlySpan<byte> key, VaultEnvelopeHeader header)
    {
        RequireWritable();
        lock (_ioGate)
        {
            var dir = Path.GetDirectoryName(VaultPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var gate = PathWriteGates.GetOrAdd(Path.GetFullPath(VaultPath), _ => new object());
            lock (gate)
            {
                using var writeLock = AcquireWriteLock();
                var expected = RequireExpectedRevision();
                var encrypted = _crypto.Encrypt(document, key, header);
                var id = Guid.NewGuid().ToString("N");
                var tmp = VaultPath + ".pending-" + id + ".tmp";
                WriteNewDurably(tmp, encrypted);
                // Preserve our own ciphertext even if a non-cooperating writer replaces the
                // primary immediately after our save. This file is never overwritten.
                WriteNewDurably(VaultPath + ".revision-new-" + id, encrypted);

                // Recheck after encryption and flush. File.Replace backs up the displaced
                // path, but its behavior with unrelated writers or cloud filesystems is not
                // a compare-and-swap guarantee.
                _ = RequireExpectedRevision(ignoreOwnNewRevision: expected is null);
                if (expected is null)
                {
                    try { File.Move(tmp, VaultPath, overwrite: false); }
                    catch (IOException ex)
                    {
                        throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                            $"Vault creation conflicted; pending ciphertext remains at '{tmp}'. ({ex.Message})");
                    }
                    _authenticatedDigest = Digest(encrypted);
                    return;
                }

                var displaced = VaultPath + ".revision-" + id;
                try
                {
                    File.Replace(tmp, VaultPath, displaced);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
                {
                    throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                        $"Vault replacement failed or is unsupported. Preserve the primary and pending ciphertext '{tmp}'. ({ex.Message})");
                }

                var actualDisplaced = ReadOptionalBytes(displaced);
                if (actualDisplaced is null || !string.Equals(Digest(expected), Digest(actualDisplaced), StringComparison.Ordinal))
                {
                    throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                        $"Vault changed during replacement. The displaced ciphertext is at '{displaced}' and the local ciphertext is at '{VaultPath}'; preserve both and resolve manually.");
                }
                _authenticatedDigest = Digest(encrypted);

                // Never overwrite an existing backup. Further revisions remain in unique files.
                try { File.Move(displaced, BackupVaultPath, overwrite: false); }
                catch (IOException) { /* The unique displaced revision remains in place. */ }
                catch (UnauthorizedAccessException) { /* The unique displaced revision remains in place. */ }
            }
        }
    }

    private FileStream AcquireWriteLock()
    {
        try
        {
            // Do not delete this sidecar after use: deleting a lock file can split writers
            // between different file objects. Only cooperating Nook writers honor it.
            return new FileStream(VaultPath + ".write-lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                $"Could not acquire the vault write lock. No vault was replaced. ({ex.Message})");
        }
    }

    private static void WriteNewDurably(string path, byte[] bytes)
    {
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, FileOptions.WriteThrough);
        fs.Write(bytes, 0, bytes.Length);
        fs.Flush(flushToDisk: true);
    }

    public string PreservePendingConflict(VaultDocument document, VaultSessionKey? session)
    {
        RequireWritable();
        lock (_ioGate)
        {
            if (_authenticatedDigest is null)
                throw new IOException("No authenticated vault revision is available for an encrypted copy.");
            byte[] encrypted;
            if (session is not null)
            {
                byte[]? result = null;
                session.UseKey(key => result = _crypto.Encrypt(document, key, session.Header));
                encrypted = result!;
            }
            else
            {
                var key = _keyStore.TryLoadKey() ?? throw new VaultStoreException(
                    VaultStoreErrorKind.MissingMasterKey,
                    "The device key for this vault is missing. A new key was not created, and the vault was not replaced.");
                try { encrypted = _crypto.Encrypt(document, key, new VaultEnvelopeHeader { Version = 2, Protection = VaultProtectionMode.Keychain }); }
                finally { CryptographicOperations.ZeroMemory(key); }
            }
            var dir = Path.GetDirectoryName(VaultPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var copy = Path.Combine(dir ?? "", Path.GetFileNameWithoutExtension(VaultPath) + ".conflict-local-" + Guid.NewGuid().ToString("N") + ".nook");
            WriteNewDurably(copy, encrypted);
            return copy;
        }
    }

    public static string GenerateMemorablePassphrase(int wordCount = 6, string separator = "-", bool includeNumber = false)
    {
        var words = EffWordlist.Words;
        var count = Math.Max(6, wordCount);
        var parts = new List<string>(count + 1);
        for (var i = 0; i < count; i++)
        {
            parts.Add(words[RandomNumberGenerator.GetInt32(words.Length)]);
        }
        if (includeNumber) parts.Add(RandomNumberGenerator.GetInt32(10, 100).ToString());
        return string.Join(separator, parts);
    }

    public static string GenerateRandomSecret(int length = 24, bool includeSymbols = true)
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnopqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "!@#$%^&*-_=+";
        var alphabet = includeSymbols ? upper + lower + digits + symbols : upper + lower + digits;

        var chars = new List<char>(Math.Max(length, 4));
        if (length >= 4)
        {
            chars.Add(upper[RandomNumberGenerator.GetInt32(upper.Length)]);
            chars.Add(lower[RandomNumberGenerator.GetInt32(lower.Length)]);
            chars.Add(digits[RandomNumberGenerator.GetInt32(digits.Length)]);
            var extraPool = includeSymbols ? symbols : digits;
            chars.Add(extraPool[RandomNumberGenerator.GetInt32(extraPool.Length)]);
        }
        while (chars.Count < length)
        {
            chars.Add(alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]);
        }

        // Fisher-Yates CSPRNG shuffle
        for (var i = chars.Count - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        return new string(chars.ToArray());
    }

    public static List<NoteItem> StarterNotes(DateTimeOffset? now = null)
    {
        var ts = now ?? DateTimeOffset.UtcNow;
        return
        [
            new NoteItem
            {
                Title = "Welcome to Nook",
                Category = NoteCategory.Note,
                Body = "Press Alt + Space anytime to summon Nook above all Windows apps. Click any secret row below to copy it, or press Enter in search for Quick-Paste.",
                Secrets =
                [
                    new SecretEntry { Label = "Tip", Value = "Press Alt + Space to toggle Nook", IsMaskedByDefault = false },
                    new SecretEntry { Label = "Sample Secret", Value = "nook-pastel-vault-demo", IsMaskedByDefault = true }
                ],
                IsPinned = true,
                CreatedAt = ts,
                UpdatedAt = ts
            },
            new NoteItem
            {
                Title = "Production API Keys",
                Category = NoteCategory.ApiKey,
                Body = "Example API credentials note. Replace with your own tokens or import a .nookbackup from macOS.",
                Secrets =
                [
                    new SecretEntry { Label = "Endpoint", Value = "https://api.example.com/v1", IsMaskedByDefault = false },
                    new SecretEntry { Label = "API Key", Value = "sk_live_demo_9941pastel7720", IsMaskedByDefault = true }
                ],
                CreatedAt = ts.AddMinutes(-1),
                UpdatedAt = ts.AddMinutes(-1)
            },
            new NoteItem
            {
                Title = "Personal Login & 2FA",
                Category = NoteCategory.Login,
                Body = "Store logins, PINs, Wi-Fi passphrases, and live TOTP 2FA codes in one encrypted pastel vault.",
                Secrets =
                [
                    new SecretEntry { Label = "Username", Value = "you@example.com", IsMaskedByDefault = false },
                    new SecretEntry { Label = "Password", Value = "Mochi-Pastel-2026!", IsMaskedByDefault = true },
                    new SecretEntry { Label = "Backup Code", Value = "4910-8832-7104", IsMaskedByDefault = true }
                ],
                CreatedAt = ts.AddMinutes(-2),
                UpdatedAt = ts.AddMinutes(-2)
            }
        ];
    }

    public static List<QuickLaunchItem> StarterQuickLaunchItems() =>
    [
        new QuickLaunchItem { Title = "Local Dev", Address = "localhost:3000", Kind = QuickLaunchKind.Web },
        new QuickLaunchItem { Title = "Router / NAS", Address = "192.168.1.1", Kind = QuickLaunchKind.Server }
    ];
}
