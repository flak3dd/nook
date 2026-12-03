using System.Security.Cryptography;
using Nook.Core.Models;
using Nook.Core.Security;
using Nook.Core.Services;
using Nook.Core.Storage;
using Xunit;

namespace Nook.Core.Tests;

public sealed class NookCoreTests
{
    [Fact]
    public void NookV2_EncryptDecrypt_Roundtrip_And_TamperRejection()
    {
        var crypto = new VaultCrypto();
        var key = RandomNumberGenerator.GetBytes(32);
        var doc = new VaultDocument
        {
            Notes = VaultStore.StarterNotes(),
            QuickLaunchItems = VaultStore.StarterQuickLaunchItems()
        };

        var encrypted = crypto.Encrypt(doc, key);
        Assert.Equal("NOOKv2"u8.ToArray(), encrypted[..6]);

        var header = crypto.InspectHeader(encrypted);
        Assert.Equal(2, header.Version);
        Assert.Equal(VaultProtectionMode.Keychain, header.Protection);

        var decrypted = crypto.Decrypt(encrypted, key);
        Assert.Equal(doc.Notes.Count, decrypted.Notes.Count);
        Assert.Equal(doc.QuickLaunchItems.Count, decrypted.QuickLaunchItems.Count);

        encrypted[^1] ^= 0xFF;
        Assert.Throws<VaultCryptoException>(() => crypto.Decrypt(encrypted, key));
    }

    [Fact]
    public void Passphrase_ZeroKey_Lifecycle_And_BackupMerge()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"nook-win-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var vaultPath = Path.Combine(tempDir, "vault.nook");
            var keyStore = new InMemoryMasterKeyStore();
            var store = new VaultStore(vaultPath, keyStore);

            var initial = store.LoadOrInitialize();
            Assert.True(keyStore.HasStoredKey);

            using var session = store.EnablePassphraseProtection("correct-horse-battery", initial, iterations: 10_000);
            Assert.False(keyStore.HasStoredKey);
            Assert.Equal(VaultProtectionMode.Passphrase, store.CurrentProtectionMode());

            Assert.Throws<VaultCryptoException>(() => store.UnlockWithPassphrase("wrong-password"));

            var unlocked = store.UnlockWithPassphrase("correct-horse-battery");
            unlocked.Session.Dispose();
            Assert.Equal(3, unlocked.Document.Notes.Count);

            var backupBytes = store.ExportEncryptedBackup(unlocked.Document, "backup-secret-123", iterations: 10_000);
            var restored = store.ImportEncryptedBackup(backupBytes, "backup-secret-123");
            Assert.Equal(unlocked.Document.Notes.Count, restored.Notes.Count);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SmartVaultParser_Groups_Wealthclaw_DotEnv_Cleanly()
    {
        const string sample = """
            # social-ops credentials
            # --- open tier ---
            MASTODON_BASE_URL=https://mastodon.social
            MASTODON_TOKEN=OeJCmUvzyiKBgm_yDUkgw0DRVOi7mlJc8S9diO_W0p4
            BSKY_HANDLE=xbrainapp.bsky.social
            BSKY_APP_PASSWORD=Plentyon1!
            REDDIT_USERNAME=andrew098710@gmail.com
            REDDIT_PASSWORD=Plentyon1!
            """;

        Assert.True(SmartVaultParser.LooksLikeAutoSortable(sample));
        var preview = SmartVaultParser.Parse(sample, "wealthclaw");
        Assert.Equal("wealthclaw", preview.FolderName);
        Assert.Contains(preview.Notes, n => n.Title == "Mastodon" && n.NormalizedFolder == "wealthclaw");
        Assert.Contains(preview.Notes, n => n.Title == "Bluesky");
        Assert.Contains(preview.Notes, n => n.Title == "Reddit");

        var reused = VaultHygiene.ReusedSecretIds(preview.Notes);
        Assert.Equal(2, reused.Count);
    }

    [Fact]
    public void Totp_Rfc6238_Vector_And_QuickPaste_Search()
    {
        const string rfcUri = "otpauth://totp/Example:alice@google.com?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&issuer=Example&digits=8&period=30&algorithm=SHA1";
        var entry = new SecretEntry { Label = "2FA", Value = rfcUri };
        var snap = TotpGenerator.SnapshotFor(entry, DateTimeOffset.FromUnixTimeSeconds(59));
        Assert.NotNull(snap);
        Assert.Equal("94287082", snap.Value.Code);

        var mastodon = new NoteItem
        {
            Title = "Mastodon",
            Folder = "wealthclaw",
            Category = NoteCategory.ApiKey,
            Secrets =
            [
                new SecretEntry { Label = "MASTODON_BASE_URL", Value = "https://mastodon.social", IsMaskedByDefault = false },
                new SecretEntry { Label = "MASTODON_TOKEN", Value = "tok_123", IsMaskedByDefault = true }
            ]
        };

        Assert.True(mastodon.Matches("wealthclaw mastodon token"));
        Assert.Equal("MASTODON_TOKEN", mastodon.BestMatchingSecret("wealthclaw mastodon token")?.Label);
    }

    [Fact]
    public void QuickLaunch_Resolves_Ips_Ports_Ssh_And_Domains()
    {
        Assert.Equal("http://192.168.1.44:5001/", new QuickLaunchItem { Title = "NAS", Address = "192.168.1.44:5001", Kind = QuickLaunchKind.Server }.ResolvedUri?.AbsoluteUri);
        Assert.Equal("https://dash.cloudflare.com/", new QuickLaunchItem { Title = "CF", Address = "dash.cloudflare.com", Kind = QuickLaunchKind.Cloud }.ResolvedUri?.AbsoluteUri);
        Assert.Equal("ssh://root@10.0.0.5", new QuickLaunchItem { Title = "SSH", Address = "root@10.0.0.5", Kind = QuickLaunchKind.Terminal }.ResolvedUri?.OriginalString);
    }

    [Fact]
    public void QuickLaunchColor_Roundtrips_And_Handles_Legacy_Or_Unknown_Json()
    {
        var item = new QuickLaunchItem
        {
            Title = "Prod API",
            Address = "api.example.com",
            Kind = QuickLaunchKind.Cloud,
            Color = QuickLaunchColor.Rose
        };
        var json = System.Text.Json.JsonSerializer.Serialize(item);
        Assert.Contains("\"color\":\"rose\"", json);

        var decoded = System.Text.Json.JsonSerializer.Deserialize<QuickLaunchItem>(json);
        Assert.NotNull(decoded);
        Assert.Equal(QuickLaunchColor.Rose, decoded.Color);
        Assert.NotEqual(QuickLaunchColor.Rose.VisualStyle().Background, QuickLaunchColor.Mint.VisualStyle().Background);

        // Legacy JSON without color property
        const string legacyJson = """{"id":"e621e1f8-c36c-495a-93fc-0c247a3e6e5f","title":"Router","address":"192.168.1.1","kind":"server"}""";
        var legacy = System.Text.Json.JsonSerializer.Deserialize<QuickLaunchItem>(legacyJson);
        Assert.NotNull(legacy);
        Assert.Null(legacy.Color);

        // Unknown future color tag degrades safely to null
        const string futureJson = """{"id":"e621e1f8-c36c-495a-93fc-0c247a3e6e5f","title":"Future","address":"localhost:8080","kind":"web","color":"ultraviolet"}""";
        var future = System.Text.Json.JsonSerializer.Deserialize<QuickLaunchItem>(futureJson);
        Assert.NotNull(future);
        Assert.Null(future.Color);
    }

    [Fact]
    public void DirectorySecretScanner_Extracts_DotEnv_Configs_Keys_And_Skips_Vendor_Dirs()
    {
        var root = Path.Combine(Path.GetTempPath(), $"nook-win-scan-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "backend"));
        Directory.CreateDirectory(Path.Combine(root, "deploy"));
        Directory.CreateDirectory(Path.Combine(root, "node_modules", "fake"));
        Directory.CreateDirectory(Path.Combine(root, ".git"));

        try
        {
            File.WriteAllText(Path.Combine(root, ".env"), """
                # --- AI ---
                OPENAI_API_KEY=sk-proj-abc123456789012345678901234567890 # dev key
                STRIPE_SECRET_KEY="sk_test_1234567890abcdef123456"
                STRIPE_PUBLIC_URL=https://dashboard.stripe.com
                """);
            File.WriteAllText(Path.Combine(root, ".env.production"), "STRIPE_SECRET_KEY=sk_test_prod9876543210fedcba987654\n");
            File.WriteAllText(Path.Combine(root, ".env.example"), "EXAMPLE_ONLY_TOKEN=\n");
            File.WriteAllText(Path.Combine(root, "backend", "wrangler.jsonc"), """
                {
                  // Wrangler config
                  "vars": {
                    "CF_ACCOUNT_ID": "acct_12345",
                    "CF_API_TOKEN": "cf_tok_supersecret_9988776655",
                  },
                }
                """);
            File.WriteAllText(Path.Combine(root, "deploy", "service-account.json"), """
                {
                  "type": "service_account",
                  "project_id": "nook-demo-proj",
                  "private_key_id": "keyid_42",
                  "private_key": "-----BEGIN PRIVATE KEY-----\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSj\n-----END PRIVATE KEY-----\n",
                  "client_email": "bot@nook-demo-proj.iam.gserviceaccount.com"
                }
                """);
            File.WriteAllText(Path.Combine(root, "deploy", "id_ed25519"), """
                -----BEGIN OPENSSH PRIVATE KEY-----
                b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAMwAAAAtzc2gtZW
                -----END OPENSSH PRIVATE KEY-----
                """);
            File.WriteAllText(Path.Combine(root, "backend", "client.ts"), """
                const gh = "ghp_1234567890abcdef1234567890abcdef1234";
                const db = "postgresql://admin:s3cr3tPass@db.internal.local:5432/appdb";
                """);
            File.WriteAllText(Path.Combine(root, "node_modules", "fake", ".env"), "TRAP_KEY=sk_test_nodeModulesTrap1234567890\n");
            File.WriteAllText(Path.Combine(root, ".git", "config"), "GIT_TRAP=ghp_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n");

            var result = DirectorySecretScanner.Scan(root, "acme-monorepo");
            Assert.Equal("acme-monorepo", result.FolderName);
            Assert.True(result.SkippedDirectoriesCount >= 2);
            Assert.All(result.Notes, n => Assert.Equal("acme-monorepo", n.NormalizedFolder));

            var allSecrets = result.Notes.SelectMany(n => n.Secrets).ToList();
            Assert.DoesNotContain(allSecrets, s => s.Value.Contains("nodeModulesTrap"));
            Assert.DoesNotContain(allSecrets, s => s.Value.Contains("ghp_aaaa"));
            Assert.DoesNotContain(allSecrets, s => s.Label == "EXAMPLE_ONLY_TOKEN");

            Assert.Contains(result.Notes, n => n.Title == "OpenAI" && n.Secrets.Any(s => s.Value == "sk-proj-abc123456789012345678901234567890"));
            Assert.Contains(result.Notes, n => n.Title == "Stripe" && n.Secrets.Count(s => s.Value.StartsWith("sk_test_")) == 2);
            Assert.Contains(result.Notes, n => n.Title == "Cloudflare" && n.Secrets.Any(s => s.Value == "cf_tok_supersecret_9988776655"));
            Assert.Contains(result.Notes, n => n.Title.Contains("GCP Service Account") && n.Secrets.Any(s => s.Label == "CLIENT_EMAIL"));
            Assert.Contains(result.Notes, n => n.Title == "SSH & Private Keys" && n.Category == NoteCategory.Secret);
            Assert.Contains(result.Notes, n => n.Title == "GitHub" && n.Secrets.Any(s => s.Value == "ghp_1234567890abcdef1234567890abcdef1234"));
            Assert.Contains(result.Notes, n => n.Title == "Database" && n.Secrets.Any(s => s.Value.Contains("postgresql://admin:s3cr3tPass@")));

            var withExamples = DirectorySecretScanner.Scan(root, "acme-monorepo", new DirectoryScanOptions(IncludeExampleTemplates: true));
            Assert.Contains(withExamples.Notes.SelectMany(n => n.Secrets), s => s.Label == "EXAMPLE_ONLY_TOKEN");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Argon2id_Rfc9106_Vector_And_NookV3_Keyfile_Sync_Health_Travel_AutoType_Qr()
    {
        // 1. Official RFC 9106 Section 5.3 Argon2id test vector
        var p = Enumerable.Repeat((byte)0x01, 32).ToArray();
        var s = Enumerable.Repeat((byte)0x02, 16).ToArray();
        var k = Enumerable.Repeat((byte)0x03, 8).ToArray();
        var x = Enumerable.Repeat((byte)0x04, 12).ToArray();
        var tag = Argon2id.DeriveKey(p, s, memoryKiB: 32, timeCost: 3, parallelism: 4, secret: k, associatedData: x, tagLength: 32);
        Assert.Equal("0d640df58d78766c08c037a34a8b53c9d01ef0452d75b65eb52520e96b01e659", Convert.ToHexString(tag).ToLowerInvariant());

        // 2. NOOKv3 Argon2id + Keyfile 2FA + SyncGuard + HealthAuditor + TravelVault
        var tempDir = Path.Combine(Path.GetTempPath(), $"nook-v3-win-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var vaultPath = Path.Combine(tempDir, "vault.nook");
            var store = new VaultStore(vaultPath, new InMemoryMasterKeyStore());
            var crypto = new VaultCrypto();
            var keyfile = crypto.GenerateKeyfileBytes();
            var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

            var workNote = new NoteItem
            {
                Title = "Work Portal",
                Folder = "work-trip",
                Category = NoteCategory.Login,
                Secrets =
                [
                    new SecretEntry { Label = "Username", Value = "alice@acme.io", IsMaskedByDefault = false },
                    new SecretEntry { Label = "Password", Value = "short", IsMaskedByDefault = true, ExpiresAt = now.AddDays(-2) }
                ],
                CreatedAt = now,
                UpdatedAt = now
            };
            var personalNote = new NoteItem
            {
                Title = "Personal",
                Folder = "personal",
                Category = NoteCategory.Finance,
                Secrets = [new SecretEntry { Label = "Vault PIN", Value = "Strong!Passphrase#2026", IsMaskedByDefault = true }],
                CreatedAt = now,
                UpdatedAt = now
            };
            var doc = new VaultDocument { Notes = [workNote, personalNote], QuickLaunchItems = VaultStore.StarterQuickLaunchItems() };

            using var session = store.EnablePassphraseProtection("matcha-river-2026", doc, kdf: VaultKdfAlgorithm.Argon2id, keyfileBytes: keyfile, argon2MemoryKiB: 1024, argon2TimeCost: 2);
            var header = store.InspectCurrentHeader();
            Assert.Equal(3, header?.Version);
            Assert.Equal(VaultKdfAlgorithm.Argon2id, header?.EffectiveKdf);
            Assert.True(header?.IsKeyfileRequired);

            Assert.Throws<VaultCryptoException>(() => store.UnlockWithPassphrase("matcha-river-2026"));
            var unlocked = store.UnlockWithPassphrase("matcha-river-2026", keyfile);
            unlocked.Session.Dispose();
            Assert.Equal(2, unlocked.Document.Notes.Count);

            // A stale local document must not overwrite the remote edit. Keep an encrypted local copy.
            var syncGuard = new VaultSyncGuard();
            syncGuard.RecordKnownDiskState(vaultPath);
            var remoteNote = new NoteItem { Title = "Remote Note", Folder = "work-trip", Body = "from Mac", CreatedAt = now.AddMinutes(1), UpdatedAt = now.AddMinutes(1) };
            store.Save(new VaultDocument { Notes = [workNote, personalNote, remoteNote], QuickLaunchItems = doc.QuickLaunchItems }, session);

            var localNote = new NoteItem { Title = "Local Note", Folder = "personal", Body = "from PC", CreatedAt = now.AddMinutes(2), UpdatedAt = now.AddMinutes(2) };
            var remoteBytes = File.ReadAllBytes(vaultPath);
            var error = Assert.Throws<VaultStoreException>(() => syncGuard.SaveWithSyncMerge(store, new VaultDocument { Notes = [workNote, personalNote, localNote], QuickLaunchItems = doc.QuickLaunchItems }, session));
            Assert.Equal(VaultStoreErrorKind.SyncConflict, error.Kind);
            Assert.Equal(remoteBytes, File.ReadAllBytes(vaultPath));
            var conflict = Assert.Single(Directory.GetFiles(tempDir, "vault.conflict-local-*.nook"));
            var localCopy = store.DecryptRaw(File.ReadAllBytes(conflict), session);
            Assert.Contains(localCopy.Notes, n => n.Id == localNote.Id);

            // Security Health Audit
            var report = VaultHealthAuditor.Audit([workNote, personalNote], header, now);
            Assert.Equal(1, report.ExpiredCount);
            Assert.Equal(1, report.WeakCount);
            Assert.Equal(1, report.LoginsWithout2FACount);
            Assert.True(report.KeyfileEnabled);
            Assert.True(report.Score < 90);

            // Travel Vault export
            var travelBytes = store.ExportTravelVault(doc, ["work-trip"], "travel-secret-2026", includeQuickLaunch: false, argon2MemoryKiB: 512, argon2TimeCost: 1);
            var travelDoc = store.ImportEncryptedBackup(travelBytes, "travel-secret-2026");
            Assert.Single(travelDoc.Notes);
            Assert.Equal("work-trip", travelDoc.Notes[0].NormalizedFolder);
            Assert.Empty(travelDoc.QuickLaunchItems);

            // Auto-Type sequence builder
            var steps = AutoTypeSequenceParser.BuildLoginSteps(workNote);
            Assert.NotNull(steps);
            Assert.Equal(3, steps.Count);
            Assert.Equal("alice@acme.io", steps[0].Text);
            Assert.Equal(AutoTypeActionKind.Tab, steps[1].Kind);
            Assert.Equal("short", steps[2].Text);

            // Pure C# QR Code encode + grayscale rasterize + decode roundtrip for otpauth:// URI
            const string otpUri = "otpauth://totp/GitHub:alice@acme.io?secret=JBSWY3DPEHPK3PXP&issuer=GitHub&digits=6&period=30";
            var matrix = QrCodeCodec.EncodeByteMode(otpUri, QrCodeCodec.EcLevel.M);
            Assert.Equal(otpUri, QrCodeCodec.DecodeMatrix(matrix));

            // Render QR matrix to a scaled grayscale bitmap with quiet zone and decode via Finder locator
            var dim = matrix.GetLength(0);
            const int scale = 6;
            const int quiet = 4;
            var imgSize = (dim + quiet * 2) * scale;
            var lum = new byte[imgSize * imgSize];
            Array.Fill(lum, (byte)255);
            for (var r = 0; r < dim; r++)
            for (var c = 0; c < dim; c++)
            {
                if (!matrix[r, c]) continue;
                for (var dy = 0; dy < scale; dy++)
                for (var dx = 0; dx < scale; dx++)
                {
                    var y = (r + quiet) * scale + dy;
                    var xPx = (c + quiet) * scale + dx;
                    lum[y * imgSize + xPx] = 0;
                }
            }
            Assert.Equal(otpUri, QrCodeCodec.DecodeFromGrayscale(lum, imgSize, imgSize));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void CrossPlatform_WindowsCSharp_Vault_Is_Decrypted_By_MacOSSwift_Cli()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var swiftCli = Path.Combine(repoRoot, "build", "nook-cli");
        if (!File.Exists(swiftCli)) return; // Skips gracefully when running on a pure Windows machine without macOS build

        var tempFile = Path.Combine(Path.GetTempPath(), $"nook-interop-{Guid.NewGuid():N}.nookbackup");
        try
        {
            var store = new VaultStore(tempFile, new InMemoryMasterKeyStore());
            var doc = new VaultDocument
            {
                Notes =
                [
                    new NoteItem
                    {
                        Title = "Mastodon",
                        Folder = "wealthclaw",
                        Category = NoteCategory.ApiKey,
                        Secrets = [new SecretEntry { Label = "MASTODON_TOKEN", Value = "cross_platform_verified_2026" }]
                    }
                ],
                QuickLaunchItems = [new QuickLaunchItem { Title = "Router", Address = "192.168.1.1", Kind = QuickLaunchKind.Server, Color = QuickLaunchColor.Mint }]
            };

            var bytes = store.ExportEncryptedBackup(doc, "interop-pass-999", iterations: 15_000);
            File.WriteAllBytes(tempFile, bytes);

            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = swiftCli,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            psi.ArgumentList.Add("--vault");
            psi.ArgumentList.Add(tempFile);
            psi.ArgumentList.Add("env");
            psi.ArgumentList.Add("wealthclaw");
            psi.ArgumentList.Add("--");
            psi.ArgumentList.Add("/usr/bin/printenv");
            psi.ArgumentList.Add("MASTODON_TOKEN");
            psi.Environment["NOOK_MASTER_PASSWORD"] = "interop-pass-999";

            using var proc = System.Diagnostics.Process.Start(psi)!;
            var stdout = proc.StandardOutput.ReadToEnd().Trim();
            proc.WaitForExit();

            Assert.Equal(0, proc.ExitCode);
            Assert.Equal("cross_platform_verified_2026", stdout);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void CrossPlatform_WindowsCSharp_NookV3_Argon2id_And_Keyfile_Is_Decrypted_By_MacOSSwift_Cli()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var swiftCli = Path.Combine(repoRoot, "build", "nook-cli");
        if (!File.Exists(swiftCli)) return;

        var tempDir = Path.Combine(Path.GetTempPath(), $"nook-v3-interop-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var vaultFile = Path.Combine(tempDir, "vault.nook");
            var keyfilePath = Path.Combine(tempDir, "vault.nookkey");
            var keyfile = new VaultCrypto().GenerateKeyfileBytes();
            File.WriteAllBytes(keyfilePath, keyfile);

            var store = new VaultStore(vaultFile, new InMemoryMasterKeyStore());
            var doc = new VaultDocument
            {
                Notes =
                [
                    new NoteItem
                    {
                        Title = "Mastodon",
                        Folder = "wealthclaw",
                        Category = NoteCategory.ApiKey,
                        Secrets = [new SecretEntry { Label = "MASTODON_TOKEN", Value = "argon2id_keyfile_cross_os_ok" }]
                    }
                ]
            };

            using var session = store.EnablePassphraseProtection(
                "matcha-argon2-interop",
                doc,
                kdf: VaultKdfAlgorithm.Argon2id,
                keyfileBytes: keyfile,
                argon2MemoryKiB: 1024,
                argon2TimeCost: 2);

            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = swiftCli,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            psi.ArgumentList.Add("--vault");
            psi.ArgumentList.Add(vaultFile);
            psi.ArgumentList.Add("--keyfile");
            psi.ArgumentList.Add(keyfilePath);
            psi.ArgumentList.Add("get");
            psi.ArgumentList.Add("wealthclaw");
            psi.ArgumentList.Add("MASTODON_TOKEN");
            psi.Environment["NOOK_MASTER_PASSWORD"] = "matcha-argon2-interop";

            using var proc = System.Diagnostics.Process.Start(psi)!;
            var stdout = proc.StandardOutput.ReadToEnd().Trim();
            var stderr = proc.StandardError.ReadToEnd().Trim();
            proc.WaitForExit();

            Assert.True(proc.ExitCode == 0, $"nook-cli exited {proc.ExitCode}: {stderr}");
            Assert.Equal("argon2id_keyfile_cross_os_ok", stdout);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void NoteExporter_Renders_Markdown_And_PlainText_With_Redaction_And_Safe_Filenames()
    {
        var fixedDate = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var expiry = DateTimeOffset.FromUnixTimeSeconds(1_810_000_000);
        var note = new NoteItem
        {
            Title = "Prod / API: Keys*",
            Folder = "wealthclaw",
            Category = NoteCategory.ApiKey,
            Body = "Rotate quarterly.\nUsed by worker pipeline.",
            Secrets =
            [
                new SecretEntry { Label = "ENDPOINT", Value = "https://api.example.com", IsMaskedByDefault = false },
                new SecretEntry { Label = "API|KEY", Value = "sk_live_abc123", IsMaskedByDefault = true, ExpiresAt = expiry },
                new SecretEntry { Label = "SSH_KEY", Value = "-----BEGIN OPENSSH PRIVATE KEY-----\nLINE1\n-----END OPENSSH PRIVATE KEY-----", IsMaskedByDefault = true }
            ],
            IsPinned = true,
            CreatedAt = fixedDate,
            UpdatedAt = fixedDate
        };

        Assert.Equal("Prod-API-Keys.md", NoteExporter.SuggestedFilename(note, NoteExportFormat.Markdown));
        Assert.Equal("Prod-API-Keys-redacted.txt", NoteExporter.SuggestedFilename(note, NoteExportFormat.PlainText, redacted: true));
        Assert.Equal("nook-note.md", NoteExporter.SuggestedFilename(new NoteItem { Title = "   " }, NoteExportFormat.Markdown));

        var md = NoteExporter.Render(note, NoteExportFormat.Markdown, redactSecrets: false);
        Assert.Contains("# Prod / API: Keys*", md);
        Assert.Contains("- **Folder:** wealthclaw", md);
        Assert.Contains("- **Pinned:** Yes", md);
        Assert.Contains("Rotate quarterly.", md);
        Assert.Contains("| API\\|KEY | `sk_live_abc123` | Expires ", md);
        Assert.Contains("### SSH_KEY", md);
        Assert.Contains("```text\n-----BEGIN OPENSSH PRIVATE KEY-----", md);

        var mdRedacted = NoteExporter.Render(note, NoteExportFormat.Markdown, redactSecrets: true);
        Assert.Contains("https://api.example.com", mdRedacted);
        Assert.DoesNotContain("sk_live_abc123", mdRedacted);
        Assert.DoesNotContain("BEGIN OPENSSH PRIVATE KEY", mdRedacted);
        Assert.Contains("•••••••• (redacted)", mdRedacted);

        var txt = NoteExporter.Render(note, NoteExportFormat.PlainText, redactSecrets: false);
        Assert.Contains("Prod / API: Keys*\n=================", txt);
        Assert.Contains("Folder:   wealthclaw", txt);
        Assert.Contains("--- Secrets & Keys ---", txt);
        Assert.Contains("API|KEY: sk_live_abc123 [Expires ", txt);
        Assert.Contains("SSH_KEY:\n  -----BEGIN OPENSSH PRIVATE KEY-----", txt);

        var txtRedacted = NoteExporter.Render(note, NoteExportFormat.PlainText, redactSecrets: true);
        Assert.Contains("ENDPOINT: https://api.example.com", txtRedacted);
        Assert.DoesNotContain("sk_live_abc123", txtRedacted);
        Assert.Contains("API|KEY: •••••••• (redacted)", txtRedacted);
    }

    [Fact]
    public void Pallets_DarkThemes_Attachments_Markdown_AutoType_Trash_Importer_Recovery_EnvDiff_And_Rfc8032_Ed25519_Jwt_Hibp()
    {
        // 1. Pallets & Dark Pastel auto-switch
        var workProfile = new VaultProfile { Name = "Work", VaultPath = "/tmp/work.nook", Theme = PastelTheme.Matcha, Icon = "💼" };
        var settings = new AppSettings
        {
            Theme = PastelTheme.Sakura,
            FollowSystemAppearance = true,
            VaultProfiles = [VaultProfile.CreateDefaultPrimary(), workProfile],
            ActiveProfileId = workProfile.Id
        };
        Assert.Equal(PastelTheme.Matcha, settings.EffectiveTheme(isSystemDark: false));
        Assert.Equal(PastelTheme.EspressoMatcha, settings.EffectiveTheme(isSystemDark: true));
        settings.ActiveProfileId = VaultProfile.DefaultPrimaryId;
        Assert.Equal(PastelTheme.MidnightSakura, settings.EffectiveTheme(isSystemDark: true));

        // 2. Attachments, Markdown Checklists, Custom Auto-Type, Revisions & 30d Trash
        var pemBytes = "-----BEGIN CERTIFICATE-----\nDEMO\n-----END CERTIFICATE-----\n"u8.ToArray();
        var att = NoteAttachment.Create("/etc/ssl/demo.pem", pemBytes);
        Assert.Equal("demo.pem", att.Filename);
        Assert.Equal(pemBytes, att.DecodedBytes());

        var mdBody = "# Deploy\n- [ ] Build\n- [x] Test\n```bash\necho ok\n```\nhttps://example.com";
        var blocks = MarkdownNoteRenderer.ParseBlocks(mdBody);
        Assert.Contains(blocks, b => b.Kind == MarkdownBlockKind.Heading && b.Text == "Deploy");
        Assert.Contains(blocks, b => b.Kind == MarkdownBlockKind.Checklist && b.LineIndex == 1 && !b.IsChecked);
        Assert.Contains(blocks, b => b.Kind == MarkdownBlockKind.CodeBlock && b.Text == "echo ok");
        Assert.Contains("- [x] Build", MarkdownNoteRenderer.ToggleChecklistItem(mdBody, 1));

        var t0 = DateTimeOffset.FromUnixTimeSeconds(59);
        var note = new NoteItem
        {
            Title = "Portal",
            Folder = "ops",
            Category = NoteCategory.Login,
            Body = mdBody,
            Secrets =
            [
                new SecretEntry { Label = "Username", Value = "alice", IsMaskedByDefault = false },
                new SecretEntry { Label = "Password", Value = "s3cr3t", IsMaskedByDefault = true },
                new SecretEntry { Label = "PIN", Value = "9090", IsMaskedByDefault = true },
                new SecretEntry { Label = "2FA", Value = "otpauth://totp/Ex:a?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&digits=8&period=30", IsMaskedByDefault = true }
            ],
            Attachments = [att],
            AutoTypeSequence = "{USERNAME}{TAB}{PASSWORD}{DELAY 250}{TAB}{TOTP}{TAB}{SECRET:PIN}{ENTER}"
        };
        var steps = AutoTypeSequenceParser.BuildLoginSteps(note, now: t0);
        Assert.NotNull(steps);
        Assert.Equal("alice", steps[0].Text);
        Assert.Equal(AutoTypeActionKind.DelayMs, steps[3].Kind);
        Assert.Equal("94287082", steps[5].Text);
        Assert.Equal("9090", steps[7].Text);

        note.Title = "Portal v2";
        note.RecordRevision("Portal", mdBody, "ops");
        Assert.Single(note.Revisions);
        note.RestoreRevision(note.Revisions[0]);
        Assert.Equal("Portal", note.Title);

        var doc = new VaultDocument
        {
            Notes =
            [
                note,
                new NoteItem { Title = "Recent Trash", Folder = "ops", DeletedAt = t0.AddDays(-5) },
                new NoteItem { Title = "Old Trash", Folder = "ops", DeletedAt = t0.AddDays(-35) }
            ]
        };
        Assert.Equal(1, doc.PurgeExpiredTrash(30, t0));
        Assert.Equal(2, doc.Notes.Count);
        Assert.Equal(1, VaultStore.ResolveEnvironment("ops", doc, t0)?.NoteCount);

        // 3. VaultImporter (Bitwarden JSON + dedup + KeePass XML + Browser CSV)
        const string bwJson = """{"folders":[{"id":"f1","name":"Work"}],"items":[{"type":1,"name":"GitHub","folderId":"f1","notes":"Main","login":{"username":"dev@acme.io","password":"Strong!Password99","totp":"JBSWY3DPEHPK3PXP","uris":[{"uri":"https://github.com"}]}}]}""";
        var bw = VaultImporter.ImportContent(bwJson);
        Assert.Equal(VaultImportFormat.BitwardenJson, bw.DetectedFormat);
        Assert.Single(bw.Notes);
        Assert.Equal(1, VaultImporter.ImportContent(bwJson, existingNotes: bw.Notes).SkippedDuplicates);

        const string kpXml = """<KeePassFile><Root><Group><Name>Root</Name><Group><Name>Servers</Name><Entry><String><Key>Title</Key><Value>Bastion</Value></String><String><Key>UserName</Key><Value>ops</Value></String><String><Key>Password</Key><Value>Pass!1234</Value></String></Entry></Group><Group><Name>Recycle Bin</Name><Entry><String><Key>Title</Key><Value>Ignored</Value></String></Entry></Group></Group></Root></KeePassFile>""";
        var kp = VaultImporter.ImportContent(kpXml);
        Assert.Equal(VaultImportFormat.KeePassXml, kp.DetectedFormat);
        Assert.Single(kp.Notes);

        // 4. Bulk Folder Export & Emergency Recovery Sheet HTML + inline SVG QR
        var folderMd = NoteExporter.RenderFolderBundle(bw.Notes, "Work", FolderExportFormat.Markdown);
        Assert.Contains("# Folder: Work", folderMd);
        var html = NoteExporter.RenderEmergencyRecoverySheetHtml(new VaultDocument { Notes = bw.Notes }, null, "C:\\vault.nook", "kf"u8.ToArray(), includeTotpQrCodes: true);
        Assert.Contains("Nook Vault — Emergency Recovery Sheet", html);
        Assert.Contains("<svg xmlns=\"http://www.w3.org/2000/svg\"", html);

        // 5. .env Drift Diff & Patch
        const string localEnv = "# keep\nA=1\nB=old\nLOCAL_ONLY=xyz\n";
        var vaultVars = new Dictionary<string, string> { ["A"] = "1", ["B"] = "new", ["MISSING_LOCAL"] = "hello world" };
        var diff = DotEnvDiffEngine.Diff("app", vaultVars, localEnv);
        Assert.Equal(1, diff.MatchingCount);
        Assert.Single(diff.MissingInLocal);
        Assert.Single(diff.DifferentValues);
        Assert.Single(diff.MissingInVault);
        var patched = DotEnvDiffEngine.PatchDotEnvContent(localEnv, vaultVars);
        Assert.Contains("# keep", patched);
        Assert.Contains("B=new", patched);
        Assert.Contains("MISSING_LOCAL=\"hello world\"", patched);

        // 6. Official RFC 8032 Section 7.1 Ed25519 Test Vector 1 + real OpenSSH PEM verification
        var rfcSeed = Convert.FromHexString("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60");
        var rfcPub = DevCryptoToolkit.DeriveEd25519PublicKey(rfcSeed);
        Assert.Equal("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a", Convert.ToHexString(rfcPub).ToLowerInvariant());

        var ssh = DevCryptoToolkit.GenerateEd25519SshKeypair("nook-cs-test");
        Assert.StartsWith("ssh-ed25519 ", ssh.PublicKeyAuthorizedLine);
        Assert.StartsWith("SHA256:", ssh.FingerprintSha256);
        if (File.Exists("/usr/bin/ssh-keygen"))
        {
            var keyPath = Path.Combine(Path.GetTempPath(), $"nook-cs-ed25519-{Guid.NewGuid():N}");
            try
            {
                File.WriteAllText(keyPath, ssh.PrivateKeyOpenSshPem);
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(keyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                var psi = new System.Diagnostics.ProcessStartInfo("/usr/bin/ssh-keygen", $"-l -f \"{keyPath}\"")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false
                };
                using var proc = System.Diagnostics.Process.Start(psi)!;
                var stdout = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit();
                Assert.Equal(0, proc.ExitCode);
                Assert.Contains(ssh.FingerprintSha256, stdout);
            }
            finally { if (File.Exists(keyPath)) File.Delete(keyPath); }
        }

        // 7. Offline JWT Inspector & k-Anonymity SHA-1 HIBP range parser
        var hB64 = Convert.ToBase64String("{\"alg\":\"HS256\",\"typ\":\"JWT\"}"u8.ToArray()).TrimEnd('=');
        var pB64 = Convert.ToBase64String("{\"iss\":\"nook\",\"sub\":\"user_42\",\"exp\":1900000000}"u8.ToArray()).TrimEnd('=');
        var jwt = DevCryptoToolkit.InspectJwt($"{hB64}.{pB64}.sig");
        Assert.NotNull(jwt);
        Assert.Equal("HS256", jwt.Algorithm);
        Assert.Equal("nook", jwt.Issuer);
        Assert.False(jwt.IsExpired(DateTimeOffset.FromUnixTimeSeconds(1_800_000_000)));
        Assert.True(jwt.IsExpired(DateTimeOffset.FromUnixTimeSeconds(2_000_000_000)));

        var sha1 = DevCryptoToolkit.Sha1UpperHex("password");
        Assert.Equal("5BAA61E4C9B93F3F0682250B6CF8331B7EE68FD8", sha1);
        Assert.Equal(9_545_824, DevCryptoToolkit.ParseHibpRangeResponse("1E4C9B93F3F0682250B6CF8331B7EE68FD8:9545824\n", sha1[5..]));
    }

    [Fact]
    public void DeflateCompression_RollingBakRecovery_And_SessionWipe_WorkCleanly()
    {
        var crypto = new VaultCrypto();
        var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);

        var bigPem = System.Text.Encoding.UTF8.GetBytes(
            string.Concat(Enumerable.Repeat("-----BEGIN CERTIFICATE-----\nMIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8A\n", 2000)));
        var att = NoteAttachment.Create("bundle.pem", bigPem);
        var doc = new VaultDocument { Notes = [new NoteItem { Title = "Certs", Folder = "ops", Body = "TLS bundle", Attachments = [att] }] };

        var compressed = crypto.Encrypt(doc, key, enableCompression: true);
        var uncompressed = crypto.Encrypt(doc, key, enableCompression: false);
        Assert.True(crypto.InspectHeader(compressed).IsCompressed);
        Assert.False(crypto.InspectHeader(uncompressed).IsCompressed);
        Assert.True(compressed.Length * 2 < uncompressed.Length);

        Assert.Equal(bigPem, crypto.Decrypt(compressed, key).Notes[0].Attachments[0].DecodedBytes());
        Assert.Equal(bigPem, crypto.Decrypt(uncompressed, key).Notes[0].Attachments[0].DecodedBytes());

        var tempDir = Path.Combine(Path.GetTempPath(), $"nook-bak-cs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var vaultPath = Path.Combine(tempDir, "vault.nook");
            var store = new VaultStore(vaultPath, new InMemoryMasterKeyStore());
            var session = store.EnablePassphraseProtection("rolling-bak-pass-2026", doc, kdf: VaultKdfAlgorithm.Argon2id, argon2MemoryKiB: 256, argon2TimeCost: 1);
            store.Save(new VaultDocument { Notes = [new NoteItem { Title = "Updated", Folder = "ops", Body = "v2" }] }, session);
            Assert.True(store.HasBackupVault);

            // A corrupt primary is not silently replaced. An operator can authenticate
            // the separate backup without changing either file.
            var backupBytes = File.ReadAllBytes(vaultPath + ".bak");
            var truncated = "TRUNCATED"u8.ToArray();
            File.WriteAllBytes(vaultPath, truncated);
            Assert.Throws<VaultCryptoException>(() => store.UnlockWithPassphrase("rolling-bak-pass-2026"));
            Assert.Equal(truncated, File.ReadAllBytes(vaultPath));
            Assert.Equal(backupBytes, File.ReadAllBytes(vaultPath + ".bak"));
            var backupStore = new VaultStore(vaultPath + ".bak", new InMemoryMasterKeyStore());
            var recovered = backupStore.UnlockWithPassphrase("rolling-bak-pass-2026");
            Assert.Equal("Certs", recovered.Document.Notes[0].Title);
            recovered.Session.Wipe();
            Assert.True(recovered.Session.IsWiped);
            session.Wipe();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void PasswordHeuristicWarningsDoNotClaimMeasuredEntropy()
    {
        var assessment = PasswordStrengthMeter.Evaluate("This-Is-A-Long-But-Predictable-Phrase-123!");
        Assert.Contains("cannot establish predictability", assessment.Feedback);
        var note = new NoteItem
        {
            Title = "Synthetic",
            Secrets = [new SecretEntry { Label = "Password", Value = "weak", IsMaskedByDefault = true }]
        };
        var finding = Assert.Single(VaultHealthAuditor.Audit([note]).Findings, f => f.Kind == VaultHealthFindingKind.WeakSecret);
        Assert.Contains("heuristic", finding.Message);
        Assert.DoesNotContain("bits", finding.Message);
    }

    [Fact]
    public void RedactedDotEnvFolderExport_IsRejectedRatherThanReturningSecrets()
    {
        var notes = new[]
        {
            new NoteItem { Title = "Synthetic", Folder = "test", Secrets = [new SecretEntry { Label = "TOKEN", Value = "synthetic-secret" }] }
        };
        Assert.Throws<NotSupportedException>(() => NoteExporter.RenderFolderBundle(notes, "test", FolderExportFormat.DotEnv, redactSecrets: true));
        Assert.Contains("synthetic-secret", NoteExporter.RenderFolderBundle(notes, "test", FolderExportFormat.DotEnv));
    }

    [Fact]
    public void WipedSession_RejectsSaveAndDecrypt_WithoutChangingVaultOrBackup()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"nook-wiped-session-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "vault.nook");
            var store = new VaultStore(path, new InMemoryMasterKeyStore());
            var document = new VaultDocument { Notes = [new NoteItem { Title = "Synthetic" }] };
            using var session = store.EnablePassphraseProtection("fixture-passphrase", document,
                iterations: 10_000, kdf: VaultKdfAlgorithm.Pbkdf2);
            store.Save(document, session);
            var primary = File.ReadAllBytes(path);
            var backup = File.ReadAllBytes(path + ".bak");

            session.Wipe();
            Assert.True(session.IsWiped);
            Assert.Throws<ObjectDisposedException>(() => store.Save(new VaultDocument(), session));
            Assert.Throws<ObjectDisposedException>(() => store.DecryptRaw(primary, session));
            Assert.Equal(primary, File.ReadAllBytes(path));
            Assert.Equal(backup, File.ReadAllBytes(path + ".bak"));

            var unlocked = store.UnlockWithPassphrase("fixture-passphrase");
            using (unlocked.Session) Assert.Equal("Synthetic", unlocked.Document.Notes[0].Title);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task ConcurrentWipeAndSave_LeavesVaultDecryptable()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"nook-session-race-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "vault.nook");
            var store = new VaultStore(path, new InMemoryMasterKeyStore());
            var document = new VaultDocument { Notes = [new NoteItem { Title = "Synthetic" }] };
            using var initial = store.EnablePassphraseProtection("fixture-passphrase", document,
                iterations: 10_000, kdf: VaultKdfAlgorithm.Pbkdf2);
            initial.Wipe();

            for (var i = 0; i < 12; i++)
            {
                var unlocked = store.UnlockWithPassphrase("fixture-passphrase");
                using var session = unlocked.Session;
                using var start = new ManualResetEventSlim(false);
                var save = Task.Run(() =>
                {
                    start.Wait();
                    try { store.Save(document, session); }
                    catch (ObjectDisposedException) { }
                });
                var wipe = Task.Run(() => { start.Wait(); session.Wipe(); });
                start.Set();
                await Task.WhenAll(save, wipe);

                var verification = store.UnlockWithPassphrase("fixture-passphrase");
                using (verification.Session) Assert.Equal("Synthetic", verification.Document.Notes[0].Title);
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void VerifyEncryptedBackup_ReturnsNonSecretCounts_WithoutTouchingLiveVault_AndRejectsTamperOrWrongPassphrase()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"nook-verify-backup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var livePath = Path.Combine(dir, "vault.nook");
            var store = new VaultStore(livePath, new InMemoryMasterKeyStore());
            var liveDoc = new VaultDocument { Notes = [new NoteItem { Title = "Live Only" }] };
            using var session = store.EnablePassphraseProtection(
                "live-vault-pass-2026",
                liveDoc,
                iterations: 10_000,
                kdf: VaultKdfAlgorithm.Pbkdf2);
            var liveBefore = File.ReadAllBytes(livePath);

            var backupDoc = new VaultDocument
            {
                Notes =
                [
                    new NoteItem
                    {
                        Title = "Active One",
                        Folder = "prod",
                        Secrets =
                        [
                            new SecretEntry { Label = "API_KEY", Value = "sk_live_verify_1" },
                            new SecretEntry { Label = "API_SECRET", Value = "sk_live_verify_2" }
                        ]
                    },
                    new NoteItem
                    {
                        Title = "Active Two",
                        Secrets = [new SecretEntry { Label = "TOKEN", Value = "tok_verify_3" }]
                    },
                    new NoteItem
                    {
                        Title = "Trashed Entry",
                        DeletedAt = DateTimeOffset.UtcNow.AddDays(-2),
                        Secrets = [new SecretEntry { Label = "OLD_KEY", Value = "old_val" }]
                    }
                ],
                QuickLaunchItems =
                [
                    new QuickLaunchItem { Title = "Admin", Address = "10.0.0.1", Kind = QuickLaunchKind.Server },
                    new QuickLaunchItem { Title = "Docs", Address = "docs.example.com", Kind = QuickLaunchKind.Web }
                ]
            };

            // PBKDF2 backup verification (including from a read-only VaultStore)
            var pbkdf2Bytes = store.ExportEncryptedBackup(backupDoc, "backup-verify-pass", iterations: 10_000, kdf: VaultKdfAlgorithm.Pbkdf2);
            var readOnlyStore = store.WithReadOnly(true);
            var pbkdf2Result = readOnlyStore.VerifyEncryptedBackup(pbkdf2Bytes, "backup-verify-pass");
            Assert.Equal(3, pbkdf2Result.NoteCount);
            Assert.Equal(2, pbkdf2Result.ActiveNoteCount);
            Assert.Equal(1, pbkdf2Result.TrashedNoteCount);
            Assert.Equal(3, pbkdf2Result.SecretCount);
            Assert.Equal(2, pbkdf2Result.QuickLaunchCount);
            Assert.Equal("NOOKv2 PBKDF2", pbkdf2Result.KdfName);
            Assert.True(pbkdf2Result.VerifiedAt <= DateTimeOffset.UtcNow.AddSeconds(5));

            // Argon2id + keyfile backup verification
            var keyfile = new VaultCrypto().GenerateKeyfileBytes();
            var argon2Bytes = store.ExportEncryptedBackup(
                backupDoc,
                "argon-backup-pass",
                kdf: VaultKdfAlgorithm.Argon2id,
                keyfileBytes: keyfile,
                argon2MemoryKiB: 512,
                argon2TimeCost: 1);
            var argonResult = readOnlyStore.VerifyEncryptedBackup(argon2Bytes, "argon-backup-pass", keyfile);
            Assert.Equal(3, argonResult.NoteCount);
            Assert.Equal(2, argonResult.ActiveNoteCount);
            Assert.Equal(1, argonResult.TrashedNoteCount);
            Assert.Equal(3, argonResult.SecretCount);
            Assert.Equal(2, argonResult.QuickLaunchCount);
            Assert.Equal("NOOKv3 Argon2id", argonResult.KdfName);

            // Wrong passphrase, missing keyfile, and corrupted ciphertext must throw
            Assert.Throws<VaultCryptoException>(() => readOnlyStore.VerifyEncryptedBackup(pbkdf2Bytes, "wrong-password"));
            Assert.Throws<VaultCryptoException>(() => readOnlyStore.VerifyEncryptedBackup(argon2Bytes, "argon-backup-pass"));

            var tampered = pbkdf2Bytes.ToArray();
            tampered[^1] ^= 0xFF;
            Assert.Throws<VaultCryptoException>(() => readOnlyStore.VerifyEncryptedBackup(tampered, "backup-verify-pass"));
            Assert.Throws<VaultCryptoException>(() => readOnlyStore.VerifyEncryptedBackup("not-a-valid-vault"u8, "backup-verify-pass"));

            // Live vault file on disk was completely untouched
            Assert.Equal(liveBefore, File.ReadAllBytes(livePath));
            Assert.Single(Directory.GetFiles(dir, "*.nook"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void VaultSavePhase_Navigation_Filters_Sort_And_SettingsCompat_ResolveAccurately()
    {
        // All 5 save phases
        var saved = VaultSavePhase.Resolve(isSaving: false, hasUnsavedEdits: false, lastError: null);
        Assert.Equal(VaultSavePhaseKind.Saved, saved.Kind);
        Assert.Equal("Saved", saved.Label);

        var saving = VaultSavePhase.Resolve(isSaving: true, hasUnsavedEdits: true, lastError: null);
        Assert.Equal(VaultSavePhaseKind.Saving, saving.Kind);
        Assert.Equal("Saving…", saving.Label);

        var unsaved = VaultSavePhase.Resolve(isSaving: false, hasUnsavedEdits: true, lastError: null);
        Assert.Equal(VaultSavePhaseKind.Unsaved, unsaved.Kind);
        Assert.Equal("Unsaved changes", unsaved.Label);

        var paused = VaultSavePhase.Resolve(isSaving: false, hasUnsavedEdits: true, lastError: "Vault changed on disk; sync conflict detected. Preserve both files.");
        Assert.Equal(VaultSavePhaseKind.Paused, paused.Kind);
        Assert.Equal("Saving paused", paused.Label);
        Assert.True(paused.IsConflictPaused);

        var failed = VaultSavePhase.Resolve(isSaving: false, hasUnsavedEdits: true, lastError: "Disk full (ERROR_DISK_FULL).");
        Assert.Equal(VaultSavePhaseKind.Failed, failed.Kind);
        Assert.Equal("Couldn't save", failed.Label);
        Assert.True(failed.IsErrorOrPaused);
        Assert.False(failed.IsConflictPaused);

        // Layout width breakpoints
        Assert.Equal(WorkspaceColumnLayout.ThreeColumn, WorkspaceColumnLayoutHelper.ForWidth(1024));
        Assert.Equal(WorkspaceColumnLayout.ThreeColumn, WorkspaceColumnLayoutHelper.ForWidth(960));
        Assert.Equal(WorkspaceColumnLayout.ListAndDetail, WorkspaceColumnLayoutHelper.ForWidth(959));
        Assert.Equal(WorkspaceColumnLayout.ListAndDetail, WorkspaceColumnLayoutHelper.ForWidth(760));
        Assert.Equal(WorkspaceColumnLayout.SinglePane, WorkspaceColumnLayoutHelper.ForWidth(759));
        Assert.Equal(WorkspaceColumnLayout.SinglePane, WorkspaceColumnLayoutHelper.ForWidth(680));

        // Navigation, filtering & sorting
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var n1 = new NoteItem
        {
            Title = "Zeta Login",
            Folder = "Work",
            Category = NoteCategory.Login,
            IsPinned = true,
            UpdatedAt = now.AddMinutes(-5),
            Secrets =
            [
                new SecretEntry { Label = "Password", Value = "SharedSecret123!", IsMaskedByDefault = true },
                new SecretEntry { Label = "2FA", Value = "otpauth://totp/Zeta:a?secret=JBSWY3DPEHPK3PXP", IsMaskedByDefault = true }
            ]
        };
        var n2 = new NoteItem
        {
            Title = "Alpha API",
            Folder = "Work",
            Category = NoteCategory.ApiKey,
            UpdatedAt = now,
            Secrets =
            [
                new SecretEntry { Label = "Token", Value = "SharedSecret123!", IsMaskedByDefault = true, ExpiresAt = now.AddDays(3) }
            ]
        };
        var n3 = new NoteItem { Title = "Deleted", DeletedAt = now.AddDays(-1) };
        var all = new[] { n1, n2, n3 };
        var reused = VaultHygiene.ReusedSecretIds(all);

        Assert.Single(VaultNoteListQuery.FilterAndSort(all, VaultNavigation.Favorites, "", NoteListFilter.All, NoteListSortOrder.UpdatedDescending, reused, now));
        Assert.Single(VaultNoteListQuery.FilterAndSort(all, VaultNavigation.Trash, "", NoteListFilter.All, NoteListSortOrder.UpdatedDescending, reused, now));
        Assert.Equal(2, VaultNoteListQuery.FilterAndSort(all, VaultNavigation.ForFolder("work"), "", NoteListFilter.All, NoteListSortOrder.UpdatedDescending, reused, now).Count);
        Assert.Single(VaultNoteListQuery.FilterAndSort(all, VaultNavigation.All, "", NoteListFilter.Has2FA, NoteListSortOrder.UpdatedDescending, reused, now));
        Assert.Single(VaultNoteListQuery.FilterAndSort(all, VaultNavigation.All, "", NoteListFilter.Expiring, NoteListSortOrder.UpdatedDescending, reused, now));
        Assert.Equal(2, VaultNoteListQuery.FilterAndSort(all, VaultNavigation.All, "", NoteListFilter.Reused, NoteListSortOrder.UpdatedDescending, reused, now).Count);

        // AppSettings backwards compatibility for legacy JSON missing new properties
        const string legacySettingsJson = """{"Theme":"matcha","HideOnOutsideClick":true}""";
        var decoded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(legacySettingsJson);
        Assert.NotNull(decoded);
        Assert.Equal(PastelTheme.Matcha, decoded.Theme);
        Assert.False(decoded.RequireBiometricUnlock);
        Assert.False(decoded.IsQuickLaunchCollapsed);

        decoded.RequireBiometricUnlock = true;
        decoded.IsQuickLaunchCollapsed = true;
        var roundtripped = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(
            System.Text.Json.JsonSerializer.Serialize(decoded));
        Assert.NotNull(roundtripped);
        Assert.True(roundtripped.RequireBiometricUnlock);
        Assert.True(roundtripped.IsQuickLaunchCollapsed);
    }

    [Fact]
    public void PastelThemes_AllNinePalettes_MeetWcagAaContrastRequirements()
    {
        var themes = Enum.GetValues<PastelTheme>();
        Assert.Equal(9, themes.Length);

        foreach (var theme in themes)
        {
            var p = theme.Palette();
            var baseCanvas = new PastelColor(p.WindowBackground.R, p.WindowBackground.G, p.WindowBackground.B, 255);
            var surfaces = new (string Name, PastelColor Color)[]
            {
                ("WindowBackground", baseCanvas),
                ("HeaderBackground", p.HeaderBackground.CompositeOver(baseCanvas)),
                ("SidebarBackground", p.SidebarBackground.CompositeOver(baseCanvas)),
                ("EditorBackground", p.EditorBackground.CompositeOver(baseCanvas)),
                ("IdleCard", p.IdleCard.CompositeOver(baseCanvas)),
                ("SelectedCard", p.SelectedCard.CompositeOver(baseCanvas)),
                ("SecretRowBackground", p.SecretRowBackground.CompositeOver(baseCanvas))
            };

            foreach (var (name, bg) in surfaces)
            {
                var primaryRatio = PastelColor.ContrastRatio(p.PrimaryInk, bg);
                Assert.True(primaryRatio >= 7.0, $"{theme}: PrimaryInk on {name} was {primaryRatio:0.00}:1 (< 7.0:1)");

                var secondaryRatio = PastelColor.ContrastRatio(p.SecondaryInk, bg);
                Assert.True(secondaryRatio >= 4.5, $"{theme}: SecondaryInk on {name} was {secondaryRatio:0.00}:1 (< 4.5:1)");
            }

            var accentOnEditor = PastelColor.ContrastRatio(p.Accent, p.EditorBackground.CompositeOver(baseCanvas));
            Assert.True(accentOnEditor >= 4.5, $"{theme}: Accent on EditorBackground was {accentOnEditor:0.00}:1 (< 4.5:1)");

            var accentOnSoft = PastelColor.ContrastRatio(p.Accent, p.AccentSoft.CompositeOver(baseCanvas));
            Assert.True(accentOnSoft >= 4.5, $"{theme}: Accent on AccentSoft was {accentOnSoft:0.00}:1 (< 4.5:1)");

            var accentOnSelected = PastelColor.ContrastRatio(p.Accent, p.SelectedCard.CompositeOver(baseCanvas));
            Assert.True(accentOnSelected >= 4.5, $"{theme}: Accent on SelectedCard was {accentOnSelected:0.00}:1 (< 4.5:1)");

            var onAccentFg = theme.IsDark() ? baseCanvas : PastelColor.FromHex(0xFFFFFF);
            var onAccentRatio = PastelColor.ContrastRatio(onAccentFg, p.Accent);
            Assert.True(onAccentRatio >= 4.5, $"{theme}: Foreground on solid Accent was {onAccentRatio:0.00}:1 (< 4.5:1)");
        }
    }
}
