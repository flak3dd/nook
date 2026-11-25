using System.Security.Cryptography;
using Nook.Core.Models;
using Nook.Core.Security;
using Nook.Core.Storage;
using Xunit;

namespace Nook.Core.Tests;

public sealed class SyncSafetyTests
{
    private static VaultDocument Doc(string title) => new() { Notes = [new NoteItem { Title = title }] };

    private sealed class Fixture : IDisposable
    {
        public readonly string Dir = Path.Combine(Path.GetTempPath(), "nook-sync-safety-" + Guid.NewGuid().ToString("N"));
        public string PathName => Path.Combine(Dir, "vault.nook");
        public VaultStore Store { get; }
        public VaultSessionKey Session { get; }
        public VaultSyncGuard Guard { get; } = new();

        public Fixture()
        {
            Directory.CreateDirectory(Dir);
            Store = new VaultStore(PathName, new InMemoryMasterKeyStore());
            Session = Store.EnablePassphraseProtection("synthetic-passphrase", Doc("original"),
                iterations: 10_000, kdf: VaultKdfAlgorithm.Pbkdf2);
            Store.Save(Doc("baseline"), Session); // also creates a backup
            Guard.RecordKnownDiskState(PathName);
        }

        public void Dispose()
        {
            Session.Dispose();
            Directory.Delete(Dir, recursive: true);
        }
    }

    [Fact]
    public void UnchangedSaveWorksAndNeverOverwritesExistingBackup()
    {
        using var f = new Fixture();
        var backup = File.ReadAllBytes(f.PathName + ".bak");
        f.Guard.SaveWithSyncMerge(f.Store, Doc("local"), f.Session);
        Assert.Equal(backup, File.ReadAllBytes(f.PathName + ".bak"));
        Assert.Equal("local", f.Store.DecryptRaw(File.ReadAllBytes(f.PathName), f.Session).Notes[0].Title);
        Assert.NotEmpty(Directory.GetFiles(f.Dir, "vault.nook.revision-*"));
    }

    [Theory]
    [InlineData("corrupt")]
    [InlineData("wrong-key")]
    [InlineData("authenticated-remote")]
    [InlineData("missing")]
    [InlineData("unreadable")]
    public void ExternalRevisionConflictPreservesCiphertextAndEncryptedLocalEdits(string scenario)
    {
        using var f = new Fixture();
        var backup = File.ReadAllBytes(f.PathName + ".bak");
        byte[]? external = null;
        switch (scenario)
        {
            case "corrupt":
                external = "synthetic-truncated"u8.ToArray();
                File.WriteAllBytes(f.PathName, external);
                break;
            case "wrong-key":
                external = new VaultCrypto().Encrypt(Doc("other key"), RandomNumberGenerator.GetBytes(32), f.Session.Header);
                File.WriteAllBytes(f.PathName, external);
                break;
            case "authenticated-remote":
                var other = new VaultStore(f.PathName, new InMemoryMasterKeyStore());
                var unlocked = other.UnlockWithPassphrase("synthetic-passphrase");
                using (unlocked.Session) other.Save(Doc("remote"), unlocked.Session);
                external = File.ReadAllBytes(f.PathName);
                break;
            case "missing":
                File.Delete(f.PathName);
                break;
            case "unreadable":
                File.Delete(f.PathName);
                Directory.CreateDirectory(f.PathName); // opening a directory as a file fails, including when tests run as an administrator
                break;
        }

        var local = Doc("unsaved local edit");
        var error = Assert.Throws<VaultStoreException>(() => f.Guard.SaveWithSyncMerge(f.Store, local, f.Session));
        Assert.Equal(VaultStoreErrorKind.SyncConflict, error.Kind);
        Assert.Contains("encrypted", error.Message);
        Assert.Equal("unsaved local edit", local.Notes[0].Title);
        Assert.Equal(backup, File.ReadAllBytes(f.PathName + ".bak"));
        if (external is not null) Assert.Equal(external, File.ReadAllBytes(f.PathName));
        if (scenario == "missing") Assert.False(File.Exists(f.PathName));
        if (scenario == "unreadable") Assert.True(Directory.Exists(f.PathName));
        var pending = Assert.Single(Directory.GetFiles(f.Dir, "vault.conflict-local-*.nook"));
        Assert.Equal("unsaved local edit", f.Store.DecryptRaw(File.ReadAllBytes(pending), f.Session).Notes[0].Title);
    }

    [Fact]
    public void RecordingExternalFileDoesNotBlessAnUnauthenticatedRevision()
    {
        using var f = new Fixture();
        var external = "not a vault"u8.ToArray();
        File.WriteAllBytes(f.PathName, external);
        f.Guard.RecordKnownDiskState(f.PathName);
        Assert.False(f.Guard.HasExternalChange(f.PathName));
        Assert.Equal(VaultStoreErrorKind.SyncConflict, Assert.Throws<VaultStoreException>(() => f.Guard.PullExternalUpdatesIfChanged(f.Store, Doc("local"), f.Session)).Kind);
        var error = Assert.Throws<VaultStoreException>(() => f.Guard.SaveWithSyncMerge(f.Store, Doc("local"), f.Session));
        Assert.Equal(VaultStoreErrorKind.SyncConflict, error.Kind);
        Assert.Equal(external, File.ReadAllBytes(f.PathName));
    }

    [Fact]
    public void DirectStoreSaveRejectsStaleOrWrongSessionAndDoesNotModifyPrimary()
    {
        using var f = new Fixture();
        var other = new VaultStore(f.PathName, new InMemoryMasterKeyStore());
        var unlocked = other.UnlockWithPassphrase("synthetic-passphrase");
        using (unlocked.Session) other.Save(Doc("remote"), unlocked.Session);
        var remote = File.ReadAllBytes(f.PathName);
        Assert.Equal(VaultStoreErrorKind.SyncConflict, Assert.Throws<VaultStoreException>(() => f.Store.Save(Doc("stale"), f.Session)).Kind);
        Assert.Equal(remote, File.ReadAllBytes(f.PathName));

        using var wrong = new Fixture();
        var now = f.Store.UnlockWithPassphrase("synthetic-passphrase");
        using (now.Session)
        {
            Assert.Equal(VaultStoreErrorKind.SyncConflict, Assert.Throws<VaultStoreException>(() => f.Store.Save(Doc("wrong key"), wrong.Session)).Kind);
            Assert.Equal(remote, File.ReadAllBytes(f.PathName));
        }
    }

    [Fact]
    public void ConflictCopiesAreReportedWithoutMovingOrOverwritingThem()
    {
        using var f = new Fixture();
        var conflict = Path.Combine(f.Dir, "vault (conflicted copy).nook");
        var archiveDir = Path.Combine(f.Dir, "merged-conflicts");
        Directory.CreateDirectory(archiveDir);
        var archive = Path.Combine(archiveDir, Path.GetFileName(conflict));
        var primary = File.ReadAllBytes(f.PathName);
        var copy = "synthetic conflict"u8.ToArray();
        var oldArchive = "previous archive"u8.ToArray();
        File.WriteAllBytes(conflict, copy);
        File.WriteAllBytes(archive, oldArchive);
        var local = Doc("local");
        var error = Assert.Throws<VaultStoreException>(() => f.Guard.ScanAndMergeConflictCopies(f.Store, local, f.Session));
        Assert.Equal(VaultStoreErrorKind.SyncConflict, error.Kind);
        Assert.Contains("conflicted copy", error.Message);
        Assert.Equal(copy, File.ReadAllBytes(conflict));
        Assert.Equal(oldArchive, File.ReadAllBytes(archive));
        Assert.Equal(primary, File.ReadAllBytes(f.PathName));
        Assert.Equal("local", local.Notes[0].Title);
    }

    [Fact]
    public void NoAutomaticRestoreOrInitializationOnCorruptOrMissingBackedUpVault()
    {
        using var f = new Fixture();
        var backup = File.ReadAllBytes(f.PathName + ".bak");
        var broken = "bad-header"u8.ToArray();
        File.WriteAllBytes(f.PathName, broken);
        Assert.Throws<VaultCryptoException>(() => f.Store.UnlockWithPassphrase("synthetic-passphrase"));
        Assert.Equal(VaultStoreErrorKind.SyncConflict, Assert.Throws<VaultStoreException>(() => f.Store.RestoreFromBackup()).Kind);
        Assert.Equal(broken, File.ReadAllBytes(f.PathName));
        Assert.Equal(backup, File.ReadAllBytes(f.PathName + ".bak"));
        File.Delete(f.PathName);
        var newStore = new VaultStore(f.PathName, new InMemoryMasterKeyStore());
        Assert.Equal(VaultStoreErrorKind.SyncConflict, Assert.Throws<VaultStoreException>(() => newStore.LoadOrInitialize()).Kind);
        Assert.False(File.Exists(f.PathName));
        Assert.Equal(backup, File.ReadAllBytes(f.PathName + ".bak"));
    }

    [Fact]
    public void MissingVaultWithOnlyRetainedRevisionIsNotInitialized()
    {
        using var f = new Fixture();
        File.Delete(f.PathName);
        File.Delete(f.PathName + ".bak");
        var revisions = Directory.GetFiles(f.Dir, "vault.nook.revision-*");
        Assert.NotEmpty(revisions);
        var newStore = new VaultStore(f.PathName, new InMemoryMasterKeyStore());
        Assert.Equal(VaultStoreErrorKind.SyncConflict, Assert.Throws<VaultStoreException>(() => newStore.LoadOrInitialize()).Kind);
        Assert.Equal(VaultStoreErrorKind.SyncConflict, Assert.Throws<VaultStoreException>(() => newStore.InspectCurrentHeader()).Kind);
        Assert.False(File.Exists(f.PathName));
        Assert.All(revisions, file => Assert.True(File.Exists(file)));
    }

    [Fact]
    public void PullAndKeyChangeRejectExternalRevisionWithoutChangingFiles()
    {
        using var f = new Fixture();
        var primary = "changed elsewhere"u8.ToArray();
        var backup = File.ReadAllBytes(f.PathName + ".bak");
        File.WriteAllBytes(f.PathName, primary);
        var local = Doc("local");
        Assert.Equal(VaultStoreErrorKind.SyncConflict, Assert.Throws<VaultStoreException>(() => f.Guard.PullExternalUpdatesIfChanged(f.Store, local, f.Session)).Kind);
        Assert.Equal(VaultStoreErrorKind.SyncConflict, Assert.Throws<VaultStoreException>(() => f.Store.EnablePassphraseProtection("new synthetic password", local, iterations: 10_000, kdf: VaultKdfAlgorithm.Pbkdf2)).Kind);
        Assert.Equal(primary, File.ReadAllBytes(f.PathName));
        Assert.Equal(backup, File.ReadAllBytes(f.PathName + ".bak"));
        Assert.Equal("local", local.Notes[0].Title);
    }

    [Fact]
    public async Task ConcurrentGuardedWritersKeepBothEncryptedDocuments()
    {
        for (var iteration = 0; iteration < 12; iteration++)
        {
            using var f = new Fixture();
            var otherStore = new VaultStore(f.PathName, new InMemoryMasterKeyStore());
            var other = otherStore.UnlockWithPassphrase("synthetic-passphrase");
            using var otherSession = other.Session;
            var otherGuard = new VaultSyncGuard();
            otherGuard.RecordKnownDiskState(f.PathName);
            using var start = new ManualResetEventSlim(false);
            var errors = new System.Collections.Concurrent.ConcurrentBag<VaultStoreException>();
            Task Writer(VaultSyncGuard guard, VaultStore store, VaultSessionKey key, string title) => Task.Run(() =>
            {
                start.Wait();
                try { guard.SaveWithSyncMerge(store, Doc(title), key); }
                catch (VaultStoreException ex) { errors.Add(ex); }
            });
            var first = Writer(f.Guard, f.Store, f.Session, "writer A");
            var second = Writer(otherGuard, otherStore, otherSession, "writer B");
            start.Set();
            await Task.WhenAll(first, second);
            Assert.All(errors, ex => Assert.Equal(VaultStoreErrorKind.SyncConflict, ex.Kind));
            var documents = new List<string>();
            foreach (var file in Directory.GetFiles(f.Dir))
            {
                try { documents.Add(f.Store.DecryptRaw(File.ReadAllBytes(file), f.Session).Notes[0].Title); }
                catch (VaultCryptoException) { }
            }
            var diagnostic = $"iteration={iteration}, documents=[{string.Join(", ", documents)}], files=[{string.Join(", ", Directory.GetFiles(f.Dir).Select(Path.GetFileName))}], errors=[{string.Join(" | ", errors.Select(e => e.Message))}]";
            Assert.True(documents.Contains("writer A"), diagnostic);
            Assert.True(documents.Contains("writer B"), diagnostic);
        }
    }
}
