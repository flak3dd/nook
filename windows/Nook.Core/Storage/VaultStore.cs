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
    WeakBackupPassphrase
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

public sealed class VaultSessionKey : IDisposable
{
    private bool _disposed;
    internal byte[] Key { get; }
    public VaultEnvelopeHeader Header { get; }
    public bool IsWiped => _disposed;

    internal VaultSessionKey(byte[] key, VaultEnvelopeHeader header)
    {
        Key = key;
        Header = header;
    }

    public void Wipe() => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CryptographicOperations.ZeroMemory(Key);
        GC.SuppressFinalize(this);
    }

    ~VaultSessionKey()
    {
        if (!_disposed)
        {
            _disposed = true;
            CryptographicOperations.ZeroMemory(Key);
        }
    }
}

public sealed class VaultStore
{
    public string VaultPath { get; }
    public string BackupVaultPath => VaultPath + ".bak";
    public bool HasBackupVault => File.Exists(BackupVaultPath);
    private readonly IMasterKeyStore _keyStore;
    private readonly VaultCrypto _crypto;

    public VaultStore(string? vaultPath = null, IMasterKeyStore? keyStore = null, VaultCrypto? crypto = null)
    {
        VaultPath = vaultPath ?? DefaultVaultPath();
        _keyStore = keyStore ?? new DpapiMasterKeyStore();
        _crypto = crypto ?? new VaultCrypto();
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
    /// Verifies vault.nook.bak has a valid Nook envelope header and restores it over vault.nook,
    /// preserving any damaged primary file as vault.nook.corrupt for safety.
    /// </summary>
    public bool RestoreFromBackup()
    {
        if (!File.Exists(BackupVaultPath)) return false;
        var backupBytes = File.ReadAllBytes(BackupVaultPath);
        _ = _crypto.InspectHeader(backupBytes);

        if (File.Exists(VaultPath))
        {
            try { File.Copy(VaultPath, VaultPath + ".corrupt", overwrite: true); } catch { }
        }

        var tmp = VaultPath + ".restore.tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 8192, FileOptions.WriteThrough))
        {
            fs.Write(backupBytes, 0, backupBytes.Length);
            fs.Flush(flushToDisk: true);
        }
        File.Move(tmp, VaultPath, overwrite: true);
        return true;
    }

    private (byte[] Bytes, VaultEnvelopeHeader Header) ReadValidatedVaultBytes()
    {
        var bytes = File.ReadAllBytes(VaultPath);
        try
        {
            var header = _crypto.InspectHeader(bytes);
            return (bytes, header);
        }
        catch (VaultCryptoException ex) when (ex.Kind == VaultCryptoErrorKind.InvalidHeader && HasBackupVault)
        {
            if (RestoreFromBackup())
            {
                var recovered = File.ReadAllBytes(VaultPath);
                return (recovered, _crypto.InspectHeader(recovered));
            }
            throw;
        }
    }

    public VaultEnvelopeHeader? InspectCurrentHeader()
    {
        if (!File.Exists(VaultPath))
        {
            if (HasBackupVault && TryRestoreBackupQuietly())
            {
                return ReadValidatedVaultBytes().Header;
            }
            return null;
        }
        return ReadValidatedVaultBytes().Header;
    }

    private bool TryRestoreBackupQuietly()
    {
        try { return RestoreFromBackup(); } catch { return false; }
    }

    public VaultProtectionMode CurrentProtectionMode() =>
        InspectCurrentHeader()?.Protection ?? VaultProtectionMode.Keychain;

    public VaultDocument LoadOrInitialize()
    {
        if (!File.Exists(VaultPath))
        {
            if (!(HasBackupVault && TryRestoreBackupQuietly()))
            {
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
        }

        var (ciphertext, header) = ReadValidatedVaultBytes();
        if (header.Protection != VaultProtectionMode.Keychain)
        {
            throw new VaultStoreException(VaultStoreErrorKind.RequiresMasterPassphrase, "Vault is encrypted with a Master Password.");
        }

        var masterKey = _keyStore.LoadOrCreateKey();
        try
        {
            VaultDocument doc;
            try
            {
                doc = _crypto.Decrypt(ciphertext, masterKey);
            }
            catch (VaultCryptoException ex) when (ex.Kind == VaultCryptoErrorKind.CorruptedCiphertext && HasBackupVault)
            {
                if (TryRestoreBackupQuietly())
                {
                    var recovered = File.ReadAllBytes(VaultPath);
                    doc = _crypto.Decrypt(recovered, masterKey);
                }
                else
                {
                    throw;
                }
            }
            if (header.Version < 2)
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
        if (!File.Exists(VaultPath) && !(HasBackupVault && TryRestoreBackupQuietly()))
        {
            throw new VaultStoreException(VaultStoreErrorKind.MissingVaultFile, "Encrypted vault file does not exist.");
        }
        var (ciphertext, header) = ReadValidatedVaultBytes();
        if (header.Protection != VaultProtectionMode.Passphrase || header.Salt is null)
        {
            throw new VaultStoreException(VaultStoreErrorKind.InvalidPassphraseHeader, "Vault header is missing key derivation parameters.");
        }

        var derived = _crypto.DeriveKeyForHeader(header, passphrase, keyfileBytes);
        try
        {
            var doc = _crypto.Decrypt(ciphertext, derived);
            return (doc, new VaultSessionKey(derived, header));
        }
        catch
        {
            CryptographicOperations.ZeroMemory(derived);
            throw;
        }
    }

    public VaultDocument DecryptRaw(ReadOnlySpan<byte> ciphertext, VaultSessionKey? session)
    {
        if (session is not null)
        {
            return _crypto.Decrypt(ciphertext, session.Key);
        }
        var key = _keyStore.LoadOrCreateKey();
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

        SaveWithKey(document, derived, header);
        _keyStore.DeleteKey();
        return new VaultSessionKey(derived, header);
    }

    public void DisablePassphraseProtection(VaultDocument document)
    {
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

        foreach (var incoming in imported.Notes)
        {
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
            new VaultDocument { Notes = mergedNotes, QuickLaunchItems = mergedEndpoints },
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
        if (session is not null)
        {
            SaveWithKey(document, session.Key, session.Header);
            return;
        }
        if (CurrentProtectionMode() == VaultProtectionMode.Passphrase)
        {
            throw new VaultStoreException(VaultStoreErrorKind.RequiresMasterPassphrase, "Vault is encrypted with a Master Password.");
        }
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

    private void SaveWithKey(VaultDocument document, ReadOnlySpan<byte> key, VaultEnvelopeHeader header)
    {
        var dir = Path.GetDirectoryName(VaultPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var encrypted = _crypto.Encrypt(document, key, header);

        // Maintain crash-safe rolling backup of the previous valid encrypted vault before swapping
        if (File.Exists(VaultPath))
        {
            try
            {
                var existing = File.ReadAllBytes(VaultPath);
                if (existing.Length > 0)
                {
                    _ = _crypto.InspectHeader(existing);
                    var bakTmp = BackupVaultPath + ".tmp";
                    using (var bfs = new FileStream(bakTmp, FileMode.Create, FileAccess.Write, FileShare.None, 8192, FileOptions.WriteThrough))
                    {
                        bfs.Write(existing, 0, existing.Length);
                        bfs.Flush(flushToDisk: true);
                    }
                    File.Move(bakTmp, BackupVaultPath, overwrite: true);
                }
            }
            catch
            {
                // Ignore if existing primary is unreadable; proceed with atomic write of fresh valid vault.
            }
        }

        var tmp = VaultPath + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 8192, FileOptions.WriteThrough))
        {
            fs.Write(encrypted, 0, encrypted.Length);
            fs.Flush(flushToDisk: true);
        }
        File.Move(tmp, VaultPath, overwrite: true);
    }

    public static string GenerateMemorablePassphrase(int wordCount = 4, string separator = "-", bool includeNumber = true)
    {
        string[] words =
        [
            "amber", "anchor", "apricot", "atlas", "aurora", "bamboo", "banyan", "basil",
            "beacon", "berry", "birch", "blossom", "breeze", "canyon", "cedar", "celadon",
            "cinder", "citrus", "clover", "cobalt", "comet", "coral", "cosmos", "cypress",
            "dahlia", "dawn", "delta", "drizzle", "dune", "echo", "ember", "emerald",
            "falcon", "fern", "fjord", "flint", "forest", "frost", "garden", "garnet",
            "glacier", "grove", "harbor", "hazel", "horizon", "indigo", "iris", "island",
            "ivory", "jade", "jasmine", "juniper", "kelp", "kestrel", "lagoon", "lantern",
            "larch", "laurel", "lavender", "lemon", "lichen", "lilac", "lotus", "lunar",
            "mango", "maple", "marigold", "matcha", "meadow", "meteor", "mist", "mochi",
            "monarch", "moss", "nectar", "nebula", "nutmeg", "oasis", "obsidian", "olive",
            "onyx", "opal", "orchid", "osprey", "otter", "papaya", "peach", "pebble",
            "peony", "petal", "pine", "plum", "polaris", "poplar", "prism", "quartz",
            "quince", "rain", "raven", "redwood", "reef", "ridge", "river", "robin",
            "saffron", "sage", "sakura", "sandal", "sapphire", "sequoia", "sierra", "silk",
            "silver", "solstice", "sorbet", "sparrow", "spruce", "starling", "summit", "sunbeam",
            "thistle", "timber", "topaz", "tulip", "valley", "velvet", "verbena", "willow"
        ];
        var parts = new List<string>(Math.Max(3, wordCount) + 1);
        for (var i = 0; i < Math.Max(3, wordCount); i++)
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
