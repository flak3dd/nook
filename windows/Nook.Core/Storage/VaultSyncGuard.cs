using System.Security.Cryptography;
using Nook.Core.Models;

namespace Nook.Core.Storage;

public sealed record VaultSyncMergeReport(
    VaultDocument MergedDocument,
    bool DidMergeRemoteChanges,
    int AddedNotes,
    int UpdatedNotes,
    int AddedEndpoints,
    List<string> MergedConflictFiles);

/// <summary>
/// Detects external changes. Timestamp-based merging is deliberately disabled: it cannot
/// reliably preserve concurrent edits, deletions, and cloud-provider conflict copies.
/// </summary>
public sealed class VaultSyncGuard
{
    private readonly object _sync = new();
    private string? _lastKnownDigestHex;

    public static string? ComputeFileSha256Hex(string filePath)
    {
        try
        {
            return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(filePath)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void RecordKnownDiskState(string vaultPath)
    {
        var digest = ComputeFileSha256Hex(vaultPath);
        lock (_sync)
        {
            _lastKnownDigestHex = digest;
        }
    }

    public bool HasExternalChange(string vaultPath)
    {
        var current = ComputeFileSha256Hex(vaultPath);
        lock (_sync)
        {
            // Unknown, missing and unreadable states are conflicts, not unchanged revisions.
            return current is null || _lastKnownDigestHex is null ||
                   !string.Equals(_lastKnownDigestHex, current, StringComparison.OrdinalIgnoreCase);
        }
    }

    public VaultSyncMergeReport SaveWithSyncMerge(VaultStore store, VaultDocument document, VaultSessionKey? session)
    {
        try
        {
            if (HasExternalChange(store.VaultPath))
            {
                throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                    "Vault changed, is missing, or cannot be read. Automatic sync is disabled.");
            }

            // VaultStore independently verifies the revision that it actually authenticated on load.
            store.Save(document, session);
            RecordKnownDiskState(store.VaultPath);
            return new VaultSyncMergeReport(document, false, 0, 0, 0, []);
        }
        catch (VaultStoreException ex) when (ex.Kind == VaultStoreErrorKind.SyncConflict)
        {
            try
            {
                var copy = store.PreservePendingConflict(document, session);
                throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                    $"{ex.Message} Unsaved edits were encrypted to '{copy}'. Keep both vault files and resolve the conflict manually.");
            }
            catch (VaultStoreException preserveException) when (preserveException.Kind == VaultStoreErrorKind.SyncConflict)
            {
                throw;
            }
            catch (Exception preserveException) when (preserveException is IOException or UnauthorizedAccessException or CryptographicException or ObjectDisposedException)
            {
                throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                    $"{ex.Message} Could not write an encrypted copy of the pending edits; keep this session open and resolve the conflict manually. ({preserveException.Message})");
            }
        }
    }

    /// <summary>Reports a changed or inaccessible primary without modifying the current document.</summary>
    public VaultSyncMergeReport PullExternalUpdatesIfChanged(VaultStore store, VaultDocument current, VaultSessionKey? session)
    {
        if (HasExternalChange(store.VaultPath))
        {
            throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                "Vault changed, is missing, or cannot be read. Automatic merging is disabled; keep both versions and resolve the conflict manually.");
        }
        store.VerifyExpectedRevision();
        return new VaultSyncMergeReport(current, false, 0, 0, 0, []);
    }

    /// <summary>Reports conflict copies without decrypting, moving, replacing, or deleting them.</summary>
    public VaultSyncMergeReport ScanAndMergeConflictCopies(VaultStore store, VaultDocument current, VaultSessionKey? session)
    {
        var dir = Path.GetDirectoryName(store.VaultPath);
        if (string.IsNullOrEmpty(dir)) dir = ".";
        if (!Directory.Exists(dir))
        {
            throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                "Vault directory is missing or inaccessible; conflict copies cannot be checked.");
        }

        var primaryName = Path.GetFileName(store.VaultPath);
        var stem = Path.GetFileNameWithoutExtension(store.VaultPath);
        var conflictFiles = Directory.EnumerateFiles(dir, "*.nook", SearchOption.TopDirectoryOnly)
            .Where(path =>
            {
                var name = Path.GetFileName(path);
                return !string.Equals(name, primaryName, StringComparison.OrdinalIgnoreCase) &&
                       (name.Contains("conflict", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith($"{stem}-", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith($"{stem} (", StringComparison.OrdinalIgnoreCase));
            })
            .Select(Path.GetFileName)
            .ToList();

        if (conflictFiles.Count > 0)
        {
            throw new VaultStoreException(VaultStoreErrorKind.SyncConflict,
                $"Cloud conflict copies were found ({string.Join(", ", conflictFiles)}). They have not been merged or moved; resolve them manually.");
        }
        return new VaultSyncMergeReport(current, false, 0, 0, 0, []);
    }
}
