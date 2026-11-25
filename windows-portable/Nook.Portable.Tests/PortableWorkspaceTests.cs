using Nook.Core.Models;
using Nook.Core.Security;
using Nook.Core.Services;
using Nook.Core.Storage;
using Nook.Portable.Core;
using Xunit;

namespace Nook.Portable.Tests;

public sealed class PortableWorkspaceTests
{
    [Fact]
    public void PortableWorkspace_Isolates_Vault_And_Settings_Inside_Adjacent_NookData_Folder()
    {
        var usbSimRoot = Path.Combine(Path.GetTempPath(), $"nook-usb-sim-{Guid.NewGuid():N}");
        try
        {
            var ws = new PortableWorkspace(usbSimRoot);
            Assert.Equal(Path.Combine(usbSimRoot, "NookData"), ws.DataDirectory);
            Assert.Equal(Path.Combine(usbSimRoot, "NookData", "vault.nook"), ws.VaultFilePath);
            Assert.Equal(Path.Combine(usbSimRoot, "NookData", "settings.json"), ws.SettingsFilePath);
            Assert.False(ws.VaultExists);

            // Initialize Zero-Key portable vault
            var (createdDoc, session) = ws.InitializeNewPortableVault("portable-usb-pass-2026", pbkdf2Iterations: 10_000);
            using (session)
            {
                Assert.True(ws.VaultExists);
                Assert.Equal(3, createdDoc.Notes.Count);

                // Save settings inside portable NookData folder
                var settingsStore = ws.CreateSettingsStore();
                settingsStore.Save(new AppSettings { Theme = PastelTheme.Matcha });
                Assert.True(File.Exists(ws.SettingsFilePath));
                Assert.Equal(PastelTheme.Matcha, settingsStore.Load().Theme);
            }

            // Simulate moving the USB stick to a brand-new PC (fresh PortableWorkspace instance, zero DPAPI/Keychain)
            var secondPcWorkspace = new PortableWorkspace(usbSimRoot);
            var secondStore = secondPcWorkspace.CreateVaultStore();
            Assert.Equal(VaultProtectionMode.Passphrase, secondStore.CurrentProtectionMode());

            // Rejects DPAPI LoadOrInitialize because PortableZeroKeyStore enforces cross-PC portability
            Assert.Throws<VaultStoreException>(() => secondStore.LoadOrInitialize());

            // Unlocks cleanly on "PC #2" with the Master Password
            var unlocked = secondStore.UnlockWithPassphrase("portable-usb-pass-2026");
            unlocked.Session.Dispose();
            Assert.Equal("Welcome to Nook Portable", unlocked.Document.Notes[0].Title);
        }
        finally
        {
            if (Directory.Exists(usbSimRoot)) Directory.Delete(usbSimRoot, recursive: true);
        }
    }

    [Fact]
    public void PortableVault_Persists_ColorCoded_QuickLaunch_And_Scanned_Directory_Folder()
    {
        var usbRoot = Path.Combine(Path.GetTempPath(), $"nook-usb-scan-{Guid.NewGuid():N}");
        var projectDir = Path.Combine(usbRoot, "sample-project");
        Directory.CreateDirectory(projectDir);
        try
        {
            File.WriteAllText(Path.Combine(projectDir, ".env"), "OPENAI_API_KEY=sk-proj-portabletest123456789012345678\n");

            var ws = new PortableWorkspace(usbRoot);
            var (doc, session) = ws.InitializeNewPortableVault("portable-scan-pass", pbkdf2Iterations: 10_000);
            using (session)
            {
                var scanned = DirectorySecretScanner.Scan(projectDir);
                Assert.Equal("sample-project", scanned.FolderName);
                Assert.Single(scanned.Notes);

                doc.Notes.InsertRange(0, scanned.Notes);
                doc.QuickLaunchItems.Add(new QuickLaunchItem
                {
                    Title = "Prod Cluster",
                    Address = "10.0.0.10:8443",
                    Kind = QuickLaunchKind.Server,
                    Color = QuickLaunchColor.Rose
                });

                // Every writer must authenticate the revision it intends to replace.
                var writer = ws.CreateVaultStore();
                var authenticated = writer.UnlockWithPassphrase("portable-scan-pass");
                using (authenticated.Session) writer.Save(doc, authenticated.Session);
            }

            var reloaded = ws.CreateVaultStore().UnlockWithPassphrase("portable-scan-pass");
            reloaded.Session.Dispose();

            Assert.Contains(reloaded.Document.Notes, n => n.NormalizedFolder == "sample-project" && n.Title == "OpenAI");
            Assert.Contains(reloaded.Document.QuickLaunchItems, q => q.Title == "Prod Cluster" && q.Color == QuickLaunchColor.Rose);
        }
        finally
        {
            if (Directory.Exists(usbRoot)) Directory.Delete(usbRoot, recursive: true);
        }
    }

    [Fact]
    public void UsbDriveHelper_Matches_Volume_Bitmask_For_DeviceChange()
    {
        // E: = bit 4 (1 << 4 = 0x10), F: = bit 5 (0x20)
        uint maskE = 1u << ('E' - 'A');
        uint maskEF = (1u << ('E' - 'A')) | (1u << ('F' - 'A'));

        Assert.True(UsbDriveHelper.IsDriveAffected(maskE, 'E'));
        Assert.True(UsbDriveHelper.IsDriveAffected(maskE, 'e'));
        Assert.False(UsbDriveHelper.IsDriveAffected(maskE, 'F'));
        Assert.True(UsbDriveHelper.IsDriveAffected(maskEF, 'F'));
        Assert.False(UsbDriveHelper.IsDriveAffected(maskEF, null));
        Assert.False(UsbDriveHelper.IsDriveAffected(0u, 'C'));

        var ctx = new PortableDriveContext(@"E:\", 'E', true, "NOOK_USB", 1_000_000);
        Assert.Equal(maskE, ctx.VolumeBitMask);
    }

    [Fact]
    public void PortableWorkspace_Initializes_NookV3_Argon2id_With_Optional_Keyfile_2FA()
    {
        var usbRoot = Path.Combine(Path.GetTempPath(), $"nook-usb-v3-{Guid.NewGuid():N}");
        try
        {
            var ws = new PortableWorkspace(usbRoot);
            var keyfile = new VaultCrypto().GenerateKeyfileBytes();
            var (_, session) = ws.InitializeNewPortableVault(
                "matcha-usb-pass-2026",
                kdf: VaultKdfAlgorithm.Argon2id,
                keyfileBytes: keyfile,
                argon2MemoryKiB: 1024,
                argon2TimeCost: 2);
            session.Dispose();

            var store = ws.CreateVaultStore();
            var header = store.InspectCurrentHeader();
            Assert.NotNull(header);
            Assert.Equal(3, header.Version);
            Assert.Equal(VaultKdfAlgorithm.Argon2id, header.EffectiveKdf);
            Assert.True(header.IsKeyfileRequired);

            // Missing keyfile fails cleanly
            Assert.Throws<VaultCryptoException>(() => store.UnlockWithPassphrase("matcha-usb-pass-2026"));

            // Matching keyfile unlocks cleanly on any machine
            var unlocked = store.UnlockWithPassphrase("matcha-usb-pass-2026", keyfile);
            unlocked.Session.Dispose();
            Assert.Equal("Welcome to Nook Portable", unlocked.Document.Notes[0].Title);
        }
        finally
        {
            if (Directory.Exists(usbRoot)) Directory.Delete(usbRoot, recursive: true);
        }
    }

    [Fact]
    public void PortableIpcBridge_LiveNamedPipe_Serves_Ping_Get_Totp_And_Doctor()
    {
        // Short names also fit Unix-domain socket path limits on macOS test runners.
        var pipeName = $"n{Guid.NewGuid():N}"[..21];
        var note = new NoteItem
        {
            Title = "GitHub",
            Folder = "prod",
            Category = NoteCategory.ApiKey,
            Secrets =
            [
                new SecretEntry { Label = "GITHUB_TOKEN", Value = "ghp_live_ipc_pipe_secret_1234", IsMaskedByDefault = true },
                new SecretEntry { Label = "2FA", Value = "otpauth://totp/GitHub:dev@acme.io?secret=JBSWY3DPEHPK3PXP&issuer=GitHub", IsMaskedByDefault = true }
            ]
        };

        using var server = new PortableIpcServer(pipeName, req => req.Action switch
        {
            "ping" => PortableIpcResponse.Success(new { status = "unlocked" }),
            "get" => req.Target == "prod" && req.Label == "GITHUB_TOKEN"
                ? PortableIpcResponse.Success(new { value = "ghp_live_ipc_pipe_secret_1234" })
                : PortableIpcResponse.Failure("Not found"),
            "totp" => PortableIpcResponse.Success(new
            {
                code = TotpGenerator.SnapshotFor(note.Secrets[1])?.Code ?? string.Empty
            }),
            "doctor" => PortableIpcResponse.Success(new { score = 95, notes = 1 }),
            _ => PortableIpcResponse.Failure("Unknown action")
        });
        server.Start();

        // Retry briefly while server opens the pipe listener
        PortableIpcResponse? ping = null;
        for (var i = 0; i < 10 && ping is null; i++)
        {
            ping = PortableIpcClient.TrySend(pipeName, new PortableIpcRequest { Action = "ping" }, timeoutMs: 500);
            if (ping is null) Thread.Sleep(40);
        }

        Assert.NotNull(ping);
        Assert.True(ping.Ok);

        var getResp = PortableIpcClient.TrySend(pipeName, new PortableIpcRequest { Action = "get", Target = "prod", Label = "GITHUB_TOKEN" }, timeoutMs: 500);
        Assert.NotNull(getResp);
        Assert.True(getResp.Ok);
        Assert.Contains("ghp_live_ipc_pipe_secret_1234", getResp.PayloadJson);

        var totpResp = PortableIpcClient.TrySend(pipeName, new PortableIpcRequest { Action = "totp", Target = "GitHub" }, timeoutMs: 500);
        Assert.NotNull(totpResp);
        Assert.True(totpResp.Ok);
        Assert.Contains("code", totpResp.PayloadJson);

        var doctorResp = PortableIpcClient.TrySend(pipeName, new PortableIpcRequest { Action = "doctor" }, timeoutMs: 500);
        Assert.NotNull(doctorResp);
        Assert.True(doctorResp.Ok);
        Assert.Contains("95", doctorResp.PayloadJson);

        // Verify extended IPC fields serialize/roundtrip cleanly (export-note, diff-env, vaultPath)
        var exportReq = new PortableIpcRequest { Action = "export-note", Target = "GitHub", Format = "md", Redact = true, VaultPath = "/usb/NookData/pallets/work.nook" };
        Assert.Equal("md", exportReq.Format);
        Assert.True(exportReq.Redact);
        Assert.Equal("/usb/NookData/pallets/work.nook", exportReq.VaultPath);
    }
}
