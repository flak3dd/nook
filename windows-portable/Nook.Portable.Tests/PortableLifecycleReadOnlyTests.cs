using System.Security.Cryptography;
using Nook.Core.Models;
using Nook.Core.Security;
using Nook.Core.Storage;
using Nook.Portable.Core;
using Xunit;

namespace Nook.Portable.Tests;

public sealed class PortableLifecycleReadOnlyTests
{
    private static string[] SnapshotDirectory(string dir) => Directory.Exists(dir)
        ? Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
            .Select(path => $"{Path.GetRelativePath(dir, path)}:{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))}")
            .OrderBy(entry => entry, StringComparer.Ordinal)
            .ToArray()
        : [];

    [Fact]
    public void ReadOnlyStore_EnforcesStorageBoundary_WithoutCreatingDirectoriesOrWritingFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), $"nook-ro-empty-{Guid.NewGuid():N}");
        try
        {
            var ws = new PortableWorkspace(root);
            var roStore = ws.CreateVaultStore(readOnly: true);
            Assert.True(roStore.IsReadOnly);

            var loadEx = Assert.Throws<VaultStoreException>(() => roStore.LoadOrInitialize());
            Assert.Equal(VaultStoreErrorKind.ReadOnly, loadEx.Kind);

            var saveEx = Assert.Throws<VaultStoreException>(() => roStore.Save(new VaultDocument()));
            Assert.Equal(VaultStoreErrorKind.ReadOnly, saveEx.Kind);

            var enableEx = Assert.Throws<VaultStoreException>(() =>
                roStore.EnablePassphraseProtection("synthetic-passphrase", new VaultDocument(), kdf: VaultKdfAlgorithm.Pbkdf2, iterations: 1_000));
            Assert.Equal(VaultStoreErrorKind.ReadOnly, enableEx.Kind);

            var disableEx = Assert.Throws<VaultStoreException>(() => roStore.DisablePassphraseProtection(new VaultDocument()));
            Assert.Equal(VaultStoreErrorKind.ReadOnly, disableEx.Kind);

            var decryptEx = Assert.Throws<VaultStoreException>(() => roStore.DecryptRaw(ReadOnlySpan<byte>.Empty, session: null));
            Assert.Equal(VaultStoreErrorKind.ReadOnly, decryptEx.Kind);

            Assert.False(Directory.Exists(ws.DataDirectory));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ReadOnlyStore_AllowsUnlock_PreservesAuthenticatedDigestAcrossModeSwitches_AndBlocksAllWrites()
    {
        var root = Path.Combine(Path.GetTempPath(), $"nook-ro-switch-{Guid.NewGuid():N}");
        try
        {
            var ws = new PortableWorkspace(root);
            var (_, initSession) = ws.InitializeNewPortableVault("synthetic-passphrase", pbkdf2Iterations: 1_000, kdf: VaultKdfAlgorithm.Pbkdf2);
            initSession.Dispose();

            var roStore = ws.CreateVaultStore(readOnly: true);
            var unlocked = roStore.UnlockWithPassphrase("synthetic-passphrase");
            using (unlocked.Session)
            {
                var before = SnapshotDirectory(ws.DataDirectory);
                unlocked.Document.Notes[0].Body = "unsaved read-only mutation";

                var saveEx = Assert.Throws<VaultStoreException>(() => roStore.Save(unlocked.Document, unlocked.Session));
                Assert.Equal(VaultStoreErrorKind.ReadOnly, saveEx.Kind);

                var rekeyEx = Assert.Throws<VaultStoreException>(() =>
                    roStore.EnablePassphraseProtection("replacement-pass", unlocked.Document, kdf: VaultKdfAlgorithm.Pbkdf2, iterations: 1_000));
                Assert.Equal(VaultStoreErrorKind.ReadOnly, rekeyEx.Kind);

                Assert.Equal(before, SnapshotDirectory(ws.DataDirectory));

                // Transient read-only -> read-write preserves the authenticated revision without weakening the guard.
                var writableStore = roStore.WithReadOnly(false);
                Assert.False(writableStore.IsReadOnly);
                unlocked.Document.Notes[0].Body = "saved after leaving transient read-only";
                writableStore.Save(unlocked.Document, unlocked.Session);

                var backToRo = writableStore.WithReadOnly(true);
                Assert.True(backToRo.IsReadOnly);
                var afterWrite = SnapshotDirectory(ws.DataDirectory);
                Assert.Throws<VaultStoreException>(() => backToRo.Save(unlocked.Document, unlocked.Session));
                Assert.Equal(afterWrite, SnapshotDirectory(ws.DataDirectory));
            }

            var verifyStore = ws.CreateVaultStore(readOnly: true);
            var reopened = verifyStore.UnlockWithPassphrase("synthetic-passphrase");
            using (reopened.Session)
            {
                Assert.Equal("saved after leaving transient read-only", reopened.Document.Notes[0].Body);
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void StartupInitialization_DifferentStoreMustAuthenticateBeforeSaving_DirectUiStoreIsAuthenticated()
    {
        var root = Path.Combine(Path.GetTempPath(), $"nook-init-auth-{Guid.NewGuid():N}");
        try
        {
            // 1. Workspace-created VaultStore differs from a separately instantiated UI store.
            var ws1 = new PortableWorkspace(Path.Combine(root, "workspace-init"));
            var (doc1, session1) = ws1.InitializeNewPortableVault("synthetic-passphrase", pbkdf2Iterations: 1_000, kdf: VaultKdfAlgorithm.Pbkdf2);
            using (session1)
            {
                var unauthenticatedUiStore = ws1.CreateVaultStore();
                doc1.Notes[0].Body = "edited without authenticating ui store";

                var ex = Assert.Throws<VaultStoreException>(() => unauthenticatedUiStore.Save(doc1, session1));
                Assert.Equal(VaultStoreErrorKind.SyncConflict, ex.Kind);
                Assert.False(session1.IsWiped);

                // Authenticating the UI store first allows safe subsequent saves without weakening VaultStore.
                var authenticated = unauthenticatedUiStore.UnlockWithPassphrase("synthetic-passphrase");
                using (authenticated.Session)
                {
                    authenticated.Document.Notes[0].Body = "authenticated save";
                    unauthenticatedUiStore.Save(authenticated.Document, authenticated.Session);
                }
            }

            // 2. Initializing directly on the active UI store authenticates its revision immediately.
            var ws2 = new PortableWorkspace(Path.Combine(root, "direct-ui-init"));
            var uiStore = ws2.CreateVaultStore();
            Assert.Null(uiStore.InspectCurrentHeader());

            var starter = PortableWorkspace.CreateStarterDocument();
            Assert.Contains("may retain traces", starter.Notes[0].Body, StringComparison.OrdinalIgnoreCase);

            using var directSession = uiStore.EnablePassphraseProtection(
                "synthetic-passphrase",
                starter,
                iterations: 1_000,
                kdf: VaultKdfAlgorithm.Pbkdf2);
            var syncGuard = new VaultSyncGuard();
            syncGuard.RecordKnownDiskState(uiStore.VaultPath);

            starter.Notes[0].Body = "first edit immediately after first-run setup";
            syncGuard.SaveWithSyncMerge(uiStore, starter, directSession);

            var verified = ws2.CreateVaultStore(readOnly: true).UnlockWithPassphrase("synthetic-passphrase");
            using (verified.Session)
            {
                Assert.Equal("first edit immediately after first-run setup", verified.Document.Notes[0].Body);
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("vault.nook.bak")]
    [InlineData("vault.nook.revision-20260101")]
    [InlineData("vault.nook.pending-abc.tmp")]
    [InlineData("vault.nook.corrupt-1")]
    [InlineData("vault.conflict-local-123.nook")]
    public void MissingPrimary_WithBackupOrRetainedRevision_BlocksInitializationAndPreservesFiles(string retainedFilename)
    {
        var root = Path.Combine(Path.GetTempPath(), $"nook-missing-primary-{Guid.NewGuid():N}");
        try
        {
            var ws = new PortableWorkspace(root);
            Directory.CreateDirectory(ws.DataDirectory);
            File.WriteAllText(Path.Combine(ws.DataDirectory, retainedFilename), "synthetic-retained-ciphertext");
            var before = SnapshotDirectory(ws.DataDirectory);

            var inspectEx = Assert.Throws<VaultStoreException>(() => ws.CreateVaultStore().InspectCurrentHeader());
            Assert.Equal(VaultStoreErrorKind.SyncConflict, inspectEx.Kind);

            var initEx = Assert.Throws<VaultStoreException>(() =>
                ws.InitializeNewPortableVault("synthetic-passphrase", pbkdf2Iterations: 1_000, kdf: VaultKdfAlgorithm.Pbkdf2));
            Assert.Equal(VaultStoreErrorKind.SyncConflict, initEx.Kind);

            var roDirectEx = Assert.Throws<VaultStoreException>(() =>
                ws.CreateVaultStore(readOnly: true).EnablePassphraseProtection("synthetic-passphrase", new VaultDocument(), iterations: 1_000, kdf: VaultKdfAlgorithm.Pbkdf2));
            Assert.Equal(VaultStoreErrorKind.ReadOnly, roDirectEx.Kind);

            Assert.False(File.Exists(ws.VaultFilePath));
            Assert.Equal(before, SnapshotDirectory(ws.DataDirectory));

            var directEx = Assert.Throws<VaultStoreException>(() =>
                ws.CreateVaultStore().EnablePassphraseProtection("synthetic-passphrase", new VaultDocument(), iterations: 1_000, kdf: VaultKdfAlgorithm.Pbkdf2));
            Assert.Equal(VaultStoreErrorKind.SyncConflict, directEx.Kind);

            Assert.False(File.Exists(ws.VaultFilePath));
            Assert.Equal("synthetic-retained-ciphertext", File.ReadAllText(Path.Combine(ws.DataDirectory, retainedFilename)));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SyncGuardConflict_PreservesPrimaryAndInMemoryState_AndReadOnlyWritesNoConflictCopy()
    {
        var root = Path.Combine(Path.GetTempPath(), $"nook-sync-conflict-{Guid.NewGuid():N}");
        try
        {
            var ws = new PortableWorkspace(root);
            var (_, initSession) = ws.InitializeNewPortableVault("synthetic-passphrase", pbkdf2Iterations: 1_000, kdf: VaultKdfAlgorithm.Pbkdf2);
            initSession.Dispose();

            var localStore = ws.CreateVaultStore();
            var localOpen = localStore.UnlockWithPassphrase("synthetic-passphrase");
            using (localOpen.Session)
            {
                var guard = new VaultSyncGuard();
                guard.RecordKnownDiskState(localStore.VaultPath);

                // External writer updates primary vault on disk.
                var remoteStore = ws.CreateVaultStore();
                var remoteOpen = remoteStore.UnlockWithPassphrase("synthetic-passphrase");
                using (remoteOpen.Session)
                {
                    remoteOpen.Document.Notes[0].Body = "remote change";
                    remoteStore.Save(remoteOpen.Document, remoteOpen.Session);
                }

                var remoteBytes = File.ReadAllBytes(localStore.VaultPath);
                localOpen.Document.Notes[0].Body = "local unsaved change";

                // Read-only store detects conflict and refuses to write even a local conflict copy.
                var roStore = localStore.WithReadOnly(true);
                var beforeRo = SnapshotDirectory(ws.DataDirectory);
                var roConflict = Assert.Throws<VaultStoreException>(() =>
                    guard.SaveWithSyncMerge(roStore, localOpen.Document, localOpen.Session));
                Assert.Equal(VaultStoreErrorKind.ReadOnly, roConflict.Kind);
                Assert.Equal(beforeRo, SnapshotDirectory(ws.DataDirectory));

                // Writable store preserves remote primary and writes a unique encrypted local conflict copy.
                var conflict = Assert.Throws<VaultStoreException>(() =>
                    guard.SaveWithSyncMerge(localStore, localOpen.Document, localOpen.Session));
                Assert.Equal(VaultStoreErrorKind.SyncConflict, conflict.Kind);
                Assert.Contains("resolve", conflict.Message, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(remoteBytes, File.ReadAllBytes(localStore.VaultPath));
                Assert.Equal("local unsaved change", localOpen.Document.Notes[0].Body);
                Assert.False(localOpen.Session.IsWiped);
                Assert.Single(Directory.GetFiles(ws.DataDirectory, "vault.conflict-local-*.nook"));

                // Watcher/unlock conflict scan reports existing conflict copies without altering them.
                var scanEx = Assert.Throws<VaultStoreException>(() =>
                    guard.ScanAndMergeConflictCopies(roStore, localOpen.Document, localOpen.Session));
                Assert.Equal(VaultStoreErrorKind.SyncConflict, scanEx.Kind);
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ReadOnlyPortableStore_AllowsInMemoryBackupVerification_WithoutWritingAnyFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), $"nook-ro-verify-{Guid.NewGuid():N}");
        try
        {
            var ws = new PortableWorkspace(root);
            var (doc, session) = ws.InitializeNewPortableVault("synthetic-passphrase", pbkdf2Iterations: 1_000, kdf: VaultKdfAlgorithm.Pbkdf2);
            byte[] backupBytes;
            using (session)
            {
                var rwStore = ws.CreateVaultStore();
                backupBytes = rwStore.ExportEncryptedBackup(doc, "backup-verify-pw", iterations: 1_000, kdf: VaultKdfAlgorithm.Pbkdf2);
            }

            var before = SnapshotDirectory(ws.DataDirectory);
            var roStore = ws.CreateVaultStore(readOnly: true);
            var verified = roStore.VerifyEncryptedBackup(backupBytes, "backup-verify-pw");
            Assert.Equal(doc.Notes.Count, verified.NoteCount);
            Assert.Equal(doc.Notes.Count(n => !n.IsTrashed), verified.ActiveNoteCount);
            Assert.Equal(doc.QuickLaunchItems.Count, verified.QuickLaunchCount);
            Assert.Equal("NOOKv2 PBKDF2", verified.KdfName);
            Assert.Equal(before, SnapshotDirectory(ws.DataDirectory));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SafeEjectProgressState_And_UsbDriveHelper_ReportBlockedOrNonWindowsHonestly()
    {
        var state = new SafeEjectProgressState();
        Assert.Equal(4, state.AllStages.Count);
        Assert.False(state.VaultIsLocked);
        Assert.False(state.IsBlockedOnOsEject);

        // Failure on stage 1 aborts before locking
        state.FlushVault = new SafeEjectStageItem(1, "1. Flush vault", SafeEjectStageStatus.Failed, "Disk error");
        Assert.True(state.IsAbortedBeforeLock);
        Assert.False(state.VaultIsLocked);

        // After stage 2 succeeds and stage 4 blocks, vault remains locked and retry/exit state is active
        state.FlushVault = new SafeEjectStageItem(1, "1. Flush vault", SafeEjectStageStatus.Succeeded, "Flushed");
        state.LockAndWipeKeys = new SafeEjectStageItem(2, "2. Lock & wipe keys", SafeEjectStageStatus.Succeeded, "Wiped");
        state.CloseHandles = new SafeEjectStageItem(3, "3. Close handles", SafeEjectStageStatus.Succeeded, "Closed");
        state.OsUsbEject = new SafeEjectStageItem(4, "4. OS USB Eject", SafeEjectStageStatus.Blocked, "Handle busy");
        Assert.True(state.VaultIsLocked);
        Assert.True(state.IsBlockedOnOsEject);
        Assert.False(state.IsAbortedBeforeLock);

        var result = UsbDriveHelper.TryEjectVolumeSynchronously('E');
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UsbEjectOutcomeKind.UnsupportedPlatform, result.Kind);
        }
    }

    [Fact]
    public void ReadOnlyPortableMode_AllowsSchemaPreviewDryRunScanAndCloudDiff_WhileBlockingCloudPush()
    {
        var root = Path.Combine(Path.GetTempPath(), $"nook-ro-integ-{Guid.NewGuid():N}");
        try
        {
            var ws = new PortableWorkspace(root);
            var (_, initSession) = ws.InitializeNewPortableVault("synthetic-passphrase", pbkdf2Iterations: 1_000, kdf: VaultKdfAlgorithm.Pbkdf2);
            initSession.Dispose();

            var before = SnapshotDirectory(ws.DataDirectory);
            var roStore = ws.CreateVaultStore(readOnly: true);
            var unlocked = roStore.UnlockWithPassphrase("synthetic-passphrase");
            using (unlocked.Session)
            {
                // 1. Schema-only MCP works in read-only mode and returns zero secret values
                var mcp = new Nook.Core.Services.BlindMcpServer(unlocked.Document);
                var itemsJson = mcp.HandleJsonRpcLine("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"nook_list_items","arguments":{}}}""");
                Assert.NotNull(itemsJson);
                Assert.DoesNotContain("portable-argon2id-aes256", itemsJson, StringComparison.Ordinal);

                // 2. Template DryRun masks secret values without disk writes
                var dry = Nook.Core.Services.TemplateInjectionEngine.DryRun(
                    "S={{ nook://Welcome to Nook Portable/Sample Secret }}",
                    unlocked.Document);
                Assert.True(dry.IsComplete);
                Assert.DoesNotContain("portable-argon2id-aes256", dry.RenderedText, StringComparison.Ordinal);

                // 3. Cloud dry-run diff allowed, while cloud push is strictly blocked in read-only mode
                var target = new Nook.Core.Services.CloudBridgeTarget
                {
                    Name = "portable-prod",
                    Provider = Nook.Core.Services.CloudProviderKind.Cloudflare,
                    VaultFolder = "Welcome to Nook Portable",
                    Stage = "prod"
                };
                var vars = VaultStore.ResolveEnvironment("Welcome to Nook Portable", unlocked.Document)?.Variables
                    ?? new Dictionary<string, string>();
                var plan = Nook.Core.Services.CloudSecretBridge.ComputeDiffPlan(target, vars, []);
                Assert.True(plan.AddedCount > 0);

                var pushCheck = Nook.Core.Services.CloudSecretBridge.ValidatePushPreconditions(
                    target,
                    apply: true,
                    confirmProdTarget: "portable-prod",
                    isReadOnly: true);
                Assert.False(pushCheck.CanExecutePush);
                Assert.Contains("read-only", pushCheck.BlockingReason ?? "", StringComparison.OrdinalIgnoreCase);

                // Disk remained 100% untouched
                Assert.Equal(before, SnapshotDirectory(ws.DataDirectory));
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
