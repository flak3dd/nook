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

    [Fact]
    public void TemplateInjectionEngine_Extracts_Resolves_Totp_And_FailsClosedOnMissing()
    {
        var at = DateTimeOffset.FromUnixTimeSeconds(59);
        const string rfcTotpUri = "otpauth://totp/Example:alice@google.com?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&issuer=Example&digits=6&period=30&algorithm=SHA1";
        var notes = new List<NoteItem>
        {
            new()
            {
                Title = "Stripe Prod",
                Folder = "payments",
                Category = NoteCategory.ApiKey,
                Secrets =
                [
                    new SecretEntry { Label = "API_KEY", Value = "sk_live_supersecret_9911", IsMaskedByDefault = true },
                    new SecretEntry { Label = "2FA", Value = rfcTotpUri, IsMaskedByDefault = true }
                ]
            },
            new()
            {
                Title = "Standalone Note",
                Folder = null,
                Category = NoteCategory.Secret,
                Secrets =
                [
                    new SecretEntry { Label = "DB_PASS", Value = "UltraSecretDb!42", IsMaskedByDefault = true }
                ]
            }
        };

        const string validTemplate = """
            STRIPE={{ nook://payments/Stripe Prod/API_KEY }}
            FOLDER_FORM={{ nook://payments/API_KEY }}
            NOTE_FORM={{ nook://Standalone Note/DB_PASS }}
            OTP={{ nook://payments/Stripe Prod/2FA }}
            OTP_ALIAS={{ nook://payments/Stripe Prod/TOTP }}
            """;

        var extracted = TemplateInjectionEngine.ExtractReferences(validTemplate);
        Assert.Equal(5, extracted.Count);
        Assert.Equal(1, extracted[0].LineNumber);
        Assert.Equal(5, extracted[4].LineNumber);

        var rendered = TemplateInjectionEngine.Render(validTemplate, notes, allowMissing: false, now: at);
        Assert.True(rendered.IsComplete);
        Assert.Equal(5, rendered.Resolved.Count);
        Assert.Empty(rendered.Missing);
        Assert.Contains("STRIPE=sk_live_supersecret_9911", rendered.RenderedText);
        Assert.Contains("FOLDER_FORM=sk_live_supersecret_9911", rendered.RenderedText);
        Assert.Contains("NOTE_FORM=UltraSecretDb!42", rendered.RenderedText);
        // RFC 6238 6-digit SHA1 vector at t=59 is 287082
        Assert.Contains("OTP=287082", rendered.RenderedText);
        Assert.Contains("OTP_ALIAS=287082", rendered.RenderedText);

        // Dry-run reports resolved/missing metadata with ZERO raw secret values
        const string templateWithMissing = "OK={{ nook://payments/Stripe Prod/API_KEY }}\nBAD={{ nook://payments/DOES_NOT_EXIST }}";
        var dry = TemplateInjectionEngine.DryRun(templateWithMissing, notes, now: at);
        Assert.False(dry.IsComplete);
        Assert.Single(dry.Resolved);
        Assert.Single(dry.Missing);
        Assert.DoesNotContain("sk_live_supersecret_9911", dry.RenderedText);
        Assert.Contains(TemplateInjectionEngine.MaskedPlaceholder, dry.RenderedText);

        // Fail-closed by default when missing references exist (and error message leaks zero secrets)
        var ex = Assert.Throws<TemplateInjectionException>(() =>
            TemplateInjectionEngine.Render(templateWithMissing, notes, allowMissing: false, now: at));
        Assert.Single(ex.MissingReferences);
        Assert.DoesNotContain("sk_live_supersecret_9911", ex.Message);

        // --allow-missing preserves missing placeholder while resolving valid references
        var partial = TemplateInjectionEngine.Render(templateWithMissing, notes, allowMissing: true, now: at);
        Assert.False(partial.IsComplete);
        Assert.Contains("OK=sk_live_supersecret_9911", partial.RenderedText);
        Assert.Contains("BAD={{ nook://payments/DOES_NOT_EXIST }}", partial.RenderedText);
    }

    [Fact]
    public void RepoSecretGuard_DetectsLeaksWithRedactedPreviewsOnly_IgnoresPlaceholders_AndInstallsHookSafely()
    {
        var tempRepo = Path.Combine(Path.GetTempPath(), $"nook-guard-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempRepo, ".git", "hooks"));
        Directory.CreateDirectory(Path.Combine(tempRepo, "src"));
        try
        {
            var rawStripe = string.Concat("sk_", "live_", "51H9xYzAbCdEfGhIjKlMnOpQr9a2f");
            var rawGithub = string.Concat("ghp_", "1234567890abcdef1234567890abcdef1234");
            var rawAws = string.Concat("AKIA", "778899AABBCCDDEE");
            const string rawJwt = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiJ1c2VyXzQ5MSIsInJvbGUiOiJhZG1pbiJ9.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c";

            File.WriteAllText(Path.Combine(tempRepo, "src", "leaks.ts"), $$"""
                const stripe = "{{rawStripe}}";
                const gh = "{{rawGithub}}";
                const aws = "{{rawAws}}";
                const jwt = "{{rawJwt}}";
                const pem = "-----BEGIN RSA PRIVATE KEY-----";
                """);

            File.WriteAllText(Path.Combine(tempRepo, ".env.example"), """
                STRIPE_SECRET_KEY=YOUR_API_KEY
                OTHER_KEY=sk_live_example_placeholder_1234567890
                AWS_ACCESS_KEY_ID=AKIAIOSFODNN7EXAMPLE
                TEMPLATED={{ nook://payments/Stripe/API_KEY }}
                PASS=changeme
                """);

            var report = RepoSecretGuard.ScanPath(tempRepo, suggestedFolder: "acme");
            Assert.True(report.HasLeaks);
            Assert.Contains(report.Findings, f => f.RuleId == "stripe-key" && f.RedactedPreview == "sk_live_••••9a2f" && f.SuggestedFolder == "acme");
            Assert.Contains(report.Findings, f => f.RuleId == "github-token");
            Assert.Contains(report.Findings, f => f.RuleId == "aws-access-key");
            Assert.Contains(report.Findings, f => f.RuleId == "jwt-token");
            Assert.Contains(report.Findings, f => f.RuleId == "pem-private-key");
            Assert.DoesNotContain(report.Findings, f => f.FilePath.EndsWith(".env.example", StringComparison.OrdinalIgnoreCase));

            // Raw secret values must NEVER appear anywhere in the serialized guard report
            var serialized = System.Text.Json.JsonSerializer.Serialize(report);
            Assert.DoesNotContain(rawStripe, serialized, StringComparison.Ordinal);
            Assert.DoesNotContain(rawGithub, serialized, StringComparison.Ordinal);
            Assert.DoesNotContain(rawAws, serialized, StringComparison.Ordinal);
            Assert.DoesNotContain(rawJwt, serialized, StringComparison.Ordinal);

            // Non-destructive git pre-commit hook installation
            var hookPath = Path.Combine(tempRepo, ".git", "hooks", "pre-commit");
            File.WriteAllText(hookPath, "#!/usr/bin/env sh\necho custom-hook\n");

            var refused = RepoSecretGuard.InstallPreCommitHook(tempRepo, force: false);
            Assert.False(refused.Installed);
            Assert.True(refused.RefusedExistingNonNookHook);
            Assert.Contains("custom-hook", File.ReadAllText(hookPath));

            var forced = RepoSecretGuard.InstallPreCommitHook(tempRepo, force: true);
            Assert.True(forced.Installed);
            Assert.Contains(RepoSecretGuard.HookMarker, File.ReadAllText(hookPath));

            // Updating an already-Nook-managed hook succeeds without --force
            var updated = RepoSecretGuard.InstallPreCommitHook(tempRepo, force: false);
            Assert.True(updated.Installed);
        }
        finally
        {
            if (Directory.Exists(tempRepo)) Directory.Delete(tempRepo, recursive: true);
        }
    }

    [Fact]
    public void BlindMcpServer_SchemaOnly_NeverLeaksSecretValues_AndEnforcesFolderScope()
    {
        const string secretStripe = "sk_live_NEVER_LEAK_THIS_99887766";
        const string secretRotated = "sk_live_OLD_ROTATED_SECRET_554433";
        const string secretPersonal = "my_private_bank_pin_99441122";
        const string bodySecret = "body_sensitive_note_token_776655";

        var doc = new VaultDocument
        {
            Notes =
            [
                new NoteItem
                {
                    Title = "Stripe",
                    Folder = "work",
                    Category = NoteCategory.ApiKey,
                    Body = $"Internal note containing {bodySecret}",
                    Secrets =
                    [
                        new SecretEntry
                        {
                            Label = "STRIPE_SECRET_KEY",
                            Value = secretStripe,
                            IsMaskedByDefault = true,
                            PreviousValues = [new SecretHistoryItem { Value = secretRotated }]
                        },
                        new SecretEntry
                        {
                            Label = "STRIPE_URL",
                            Value = "https://api.stripe.com",
                            IsMaskedByDefault = false
                        }
                    ]
                },
                new NoteItem
                {
                    Title = "Bank Login",
                    Folder = "personal",
                    Category = NoteCategory.Finance,
                    Secrets =
                    [
                        new SecretEntry { Label = "PIN", Value = secretPersonal, IsMaskedByDefault = true }
                    ]
                }
            ]
        };

        var integ = new IntegrationSettings
        {
            AllowMcpServer = true,
            AllowedMcpFolders = ["work"],
            PinnedProxyHosts = ["api.stripe.com"]
        };

        var server = new BlindMcpServer(doc, new McpServerOptions(AllowedFolders: ["work"], IntegrationSettings: integ));

        var responses = new List<string>();

        var initResp = server.HandleJsonRpcLine("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
        Assert.NotNull(initResp);
        Assert.Contains(BlindMcpServer.ProtocolVersion, initResp);
        responses.Add(initResp);

        // Notifications return null
        Assert.Null(server.HandleJsonRpcLine("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));

        var pingResp = server.HandleJsonRpcLine("""{"jsonrpc":"2.0","id":2,"method":"ping"}""");
        Assert.NotNull(pingResp);
        responses.Add(pingResp);

        var toolsResp = server.HandleJsonRpcLine("""{"jsonrpc":"2.0","id":3,"method":"tools/list"}""");
        Assert.NotNull(toolsResp);
        foreach (var tool in new[] { "nook_list_folders", "nook_list_items", "nook_check_env_schema", "nook_scan_leaks", "nook_cloud_diff_plan", "nook_proxy_status" })
        {
            Assert.Contains(tool, toolsResp);
        }
        responses.Add(toolsResp);

        var foldersResp = server.HandleJsonRpcLine("""{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"nook_list_folders","arguments":{}}}""");
        Assert.NotNull(foldersResp);
        Assert.Contains("work", foldersResp);
        Assert.DoesNotContain("personal", foldersResp);
        responses.Add(foldersResp);

        var itemsResp = server.HandleJsonRpcLine("""{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"nook_list_items","arguments":{"folder":"work"}}}""");
        Assert.NotNull(itemsResp);
        Assert.Contains("STRIPE_SECRET_KEY", itemsResp);
        responses.Add(itemsResp);

        // Disallowed folder is blocked cleanly
        var blockedItemsResp = server.HandleJsonRpcLine("""{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"nook_list_items","arguments":{"folder":"personal"}}}""");
        Assert.NotNull(blockedItemsResp);
        Assert.Contains("\"isError\":true", blockedItemsResp);
        Assert.DoesNotContain("Bank Login", blockedItemsResp);
        responses.Add(blockedItemsResp);

        var envSchemaResp = server.HandleJsonRpcLine("""{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"nook_check_env_schema","arguments":{"folder":"work","requiredKeys":["STRIPE_SECRET_KEY","MISSING_VAR"]}}}""");
        Assert.NotNull(envSchemaResp);
        Assert.Contains("STRIPE_SECRET_KEY", envSchemaResp);
        Assert.Contains("MISSING_VAR", envSchemaResp);
        responses.Add(envSchemaResp);

        var diffResp = server.HandleJsonRpcLine("""{"jsonrpc":"2.0","id":8,"method":"tools/call","params":{"name":"nook_cloud_diff_plan","arguments":{"folder":"work","provider":"cloudflare","remoteKeys":[]}}}""");
        Assert.NotNull(diffResp);
        Assert.Contains("STRIPE_SECRET_KEY", diffResp);
        responses.Add(diffResp);

        var proxyResp = server.HandleJsonRpcLine("""{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":"nook_proxy_status","arguments":{}}}""");
        Assert.NotNull(proxyResp);
        Assert.Contains("api.stripe.com", proxyResp);
        responses.Add(proxyResp);

        // CRITICAL INVARIANT: ZERO raw secret values, rotated history values, or note body secrets in ANY MCP response
        foreach (var resp in responses)
        {
            Assert.DoesNotContain(secretStripe, resp, StringComparison.Ordinal);
            Assert.DoesNotContain(secretRotated, resp, StringComparison.Ordinal);
            Assert.DoesNotContain(secretPersonal, resp, StringComparison.Ordinal);
            Assert.DoesNotContain(bodySecret, resp, StringComparison.Ordinal);
        }

        var cfg = BlindMcpServer.BuildClientConfigJson("nook-cli.exe", ["work"]);
        Assert.Contains("--allow-folders", cfg);
        Assert.Contains("work", cfg);
    }

    [Fact]
    public async Task HostPinnedCredentialProxy_EnforcesAuthHostPinTtl_AndScrubsEncodedSecretEchoes()
    {
        const string rawSecret = "sk_live_proxy+secret/99=88";
        var doc = new VaultDocument
        {
            Notes =
            [
                new NoteItem
                {
                    Title = "Stripe",
                    Folder = "payments",
                    Category = NoteCategory.ApiKey,
                    Secrets =
                    [
                        new SecretEntry { Label = "ENDPOINT", Value = "https://api.stripe.com/v1", IsMaskedByDefault = false },
                        new SecretEntry { Label = "API_KEY", Value = rawSecret, IsMaskedByDefault = true }
                    ]
                }
            ]
        };

        var token = HostPinnedCredentialProxy.GenerateProxyToken();
        Assert.Equal(64, token.Length);

        var now = DateTimeOffset.UtcNow;
        var policy = new ProxyPolicy(
            Token: token,
            ExpiresAt: now.AddMinutes(10),
            AllowedHosts: ["api.stripe.com"],
            AllowNoteEndpointHosts: false);

        var authHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Authorization"] = "Bearer {{ nook://payments/Stripe/API_KEY }}"
        };

        // 1. Missing token -> 401 without resolving secrets
        var noTok = HostPinnedCredentialProxy.EvaluateRequest(policy, doc.Notes, "https://api.stripe.com/v1/charges", authHeaders, now);
        Assert.False(noTok.Allowed);
        Assert.Equal(401, noTok.StatusCode);
        Assert.False(noTok.SecretsResolved);
        Assert.Empty(noTok.ResolvedHeaders);

        // 2. Wrong token -> 401 without resolving secrets
        var badTokHeaders = new Dictionary<string, string>(authHeaders) { [HostPinnedCredentialProxy.TokenHeaderName] = "wrong-token" };
        var badTok = HostPinnedCredentialProxy.EvaluateRequest(policy, doc.Notes, "https://api.stripe.com/v1/charges", badTokHeaders, now);
        Assert.False(badTok.Allowed);
        Assert.Equal(401, badTok.StatusCode);
        Assert.False(badTok.SecretsResolved);

        // 3. Expired TTL -> 401 without resolving secrets
        var validHeaders = new Dictionary<string, string>(authHeaders) { [HostPinnedCredentialProxy.TokenHeaderName] = token };
        var expired = HostPinnedCredentialProxy.EvaluateRequest(policy, doc.Notes, "https://api.stripe.com/v1/charges", validHeaders, now.AddMinutes(15));
        Assert.False(expired.Allowed);
        Assert.Equal(401, expired.StatusCode);
        Assert.False(expired.SecretsResolved);

        // 4. Unpinned host -> 403 BEFORE resolving any placeholder
        var unpinned = HostPinnedCredentialProxy.EvaluateRequest(policy, doc.Notes, "https://evil.example.com/steal", validHeaders, now);
        Assert.False(unpinned.Allowed);
        Assert.Equal(403, unpinned.StatusCode);
        Assert.False(unpinned.SecretsResolved);
        Assert.Empty(unpinned.SubstitutedSecrets);

        // 5. Non-HTTPS remote host -> 403 even if host is pinned
        var plainHttp = HostPinnedCredentialProxy.EvaluateRequest(policy, doc.Notes, "http://api.stripe.com/v1/charges", validHeaders, now);
        Assert.False(plainHttp.Allowed);
        Assert.Equal(403, plainHttp.StatusCode);
        Assert.False(plainHttp.SecretsResolved);

        // 6. Pinned HTTPS host + valid token -> allowed, header resolved, proxy token stripped
        var allowed = HostPinnedCredentialProxy.EvaluateRequest(policy, doc.Notes, "https://api.stripe.com/v1/charges", validHeaders, now);
        Assert.True(allowed.Allowed);
        Assert.Equal(200, allowed.StatusCode);
        Assert.True(allowed.SecretsResolved);
        Assert.Equal($"Bearer {rawSecret}", allowed.ResolvedHeaders["Authorization"]);
        Assert.False(allowed.ResolvedHeaders.ContainsKey(HostPinnedCredentialProxy.TokenHeaderName));

        // 7. Response scrubbing covers raw, Base64, Base64Url, and URL-encoded copies
        var b64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(rawSecret));
        var b64Url = b64.TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var urlEnc = Uri.EscapeDataString(rawSecret);
        var echoed = $"raw={rawSecret} b64={b64} b64url={b64Url} url={urlEnc}";
        var scrubbed = HostPinnedCredentialProxy.ScrubSecrets(echoed, allowed.SubstitutedSecrets);
        Assert.DoesNotContain(rawSecret, scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain(b64, scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain(b64Url, scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain(urlEnc, scrubbed, StringComparison.Ordinal);
        Assert.Contains(HostPinnedCredentialProxy.RedactionMarker, scrubbed);

        // 8. End-to-end loopback TcpListener proxy server test with echoing mock upstream
        string? capturedUpstreamAuth = null;
        var upstreamInvocations = 0;
        using var mockHandler = new FakeEchoUpstreamHandler(req =>
        {
            upstreamInvocations++;
            capturedUpstreamAuth = req.Headers.TryGetValues("Authorization", out var vals) ? string.Join(",", vals) : null;
            var payload = $"echo raw={rawSecret} b64={b64} url={urlEnc}";
            return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new System.Net.Http.StringContent(payload, System.Text.Encoding.UTF8, "text/plain")
            };
        });

        await using var proxyServer = new HostPinnedCredentialProxyServer(doc, policy, port: 0, upstreamHandler: mockHandler);
        proxyServer.Start();
        Assert.True(proxyServer.BoundPort > 0);

        using var client = new System.Net.Http.HttpClient();

        // Unpinned host over loopback server -> 403, upstream NEVER called
        using (var badReq = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, $"{proxyServer.BaseUrl}/proxy"))
        {
            badReq.Headers.Add(HostPinnedCredentialProxy.TokenHeaderName, token);
            badReq.Headers.Add(HostPinnedCredentialProxy.TargetUrlHeaderName, "https://attacker.invalid/exfil");
            badReq.Headers.TryAddWithoutValidation("Authorization", "Bearer {{ nook://payments/Stripe/API_KEY }}");
            using var badResp = await client.SendAsync(badReq);
            Assert.Equal(System.Net.HttpStatusCode.Forbidden, badResp.StatusCode);
            Assert.Equal(0, upstreamInvocations);
        }

        // Pinned host over loopback server -> 200, upstream receives secret, client response has ALL copies scrubbed
        using (var okReq = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, $"{proxyServer.BaseUrl}/proxy"))
        {
            okReq.Headers.Add(HostPinnedCredentialProxy.TokenHeaderName, token);
            okReq.Headers.Add(HostPinnedCredentialProxy.TargetUrlHeaderName, "https://api.stripe.com/v1/charges");
            okReq.Headers.TryAddWithoutValidation("Authorization", "Bearer {{ nook://payments/Stripe/API_KEY }}");
            using var okResp = await client.SendAsync(okReq);
            Assert.Equal(System.Net.HttpStatusCode.OK, okResp.StatusCode);
            Assert.Equal(1, upstreamInvocations);
            Assert.Equal($"Bearer {rawSecret}", capturedUpstreamAuth);

            var clientBody = await okResp.Content.ReadAsStringAsync();
            Assert.DoesNotContain(rawSecret, clientBody, StringComparison.Ordinal);
            Assert.DoesNotContain(b64, clientBody, StringComparison.Ordinal);
            Assert.DoesNotContain(urlEnc, clientBody, StringComparison.Ordinal);
            Assert.Contains(HostPinnedCredentialProxy.RedactionMarker, clientBody);
        }
    }

    [Fact]
    public void CloudSecretBridge_ComputesSha256Diff_EnforcesProdAndApplyGuards_AndNeverUsesArgvForSecrets()
    {
        var lastPushedAt = DateTimeOffset.Parse("2026-06-01T12:00:00Z");
        const string unchangedSecret = "unchanged-secret-value-1111";
        const string changedSecret = "rotated-secret-value-2222";
        const string driftSecret = "drifted-secret-value-3333";
        const string addedSecret = "brand-new-secret-value-4444";

        var target = new CloudBridgeTarget
        {
            Name = "payments-prod",
            Provider = CloudProviderKind.GitHub,
            VaultFolder = "payments",
            Stage = "prod",
            ProjectOrRepo = "acme/payments",
            LastPushedAt = lastPushedAt,
            LastPushedFingerprints = new Dictionary<string, string>
            {
                ["UNCHANGED_KEY"] = CloudSecretBridge.ComputeFingerprint(unchangedSecret),
                ["CHANGED_KEY"] = CloudSecretBridge.ComputeFingerprint("old-value-before-rotation"),
                ["DRIFT_KEY"] = CloudSecretBridge.ComputeFingerprint(driftSecret)
            }
        };

        var vaultVars = new Dictionary<string, string>
        {
            ["UNCHANGED_KEY"] = unchangedSecret,
            ["CHANGED_KEY"] = changedSecret,
            ["DRIFT_KEY"] = driftSecret,
            ["ADDED_KEY"] = addedSecret
        };

        var remote = new List<RemoteCloudSecretInfo>
        {
            new("UNCHANGED_KEY", lastPushedAt.AddMinutes(-5)),
            new("CHANGED_KEY", lastPushedAt.AddMinutes(-5)),
            new("DRIFT_KEY", lastPushedAt.AddHours(2)), // Modified remotely AFTER LastPushedAt!
            new("REMOTE_ONLY_KEY", lastPushedAt.AddDays(-1))
        };

        var plan = CloudSecretBridge.ComputeDiffPlan(target, vaultVars, remote);
        Assert.True(plan.IsProductionStage);
        Assert.Equal(1, plan.AddedCount);
        Assert.Equal(1, plan.ChangedCount);
        Assert.Equal(1, plan.UnchangedCount);
        Assert.Equal(1, plan.RemoteDriftCount);
        Assert.Equal(1, plan.RemoteOnlyCount);
        Assert.Contains(plan.Items, i => i.Key == "ADDED_KEY" && i.Kind == CloudSecretDiffKind.Added);
        Assert.Contains(plan.Items, i => i.Key == "CHANGED_KEY" && i.Kind == CloudSecretDiffKind.Changed);
        Assert.Contains(plan.Items, i => i.Key == "UNCHANGED_KEY" && i.Kind == CloudSecretDiffKind.Unchanged);
        Assert.Contains(plan.Items, i => i.Key == "DRIFT_KEY" && i.Kind == CloudSecretDiffKind.RemoteDrift);
        Assert.Contains(plan.Items, i => i.Key == "REMOTE_ONLY_KEY" && i.Kind == CloudSecretDiffKind.RemoteOnly);

        // Zero plaintext secret values in diff plan or target metadata
        var planJson = System.Text.Json.JsonSerializer.Serialize(plan);
        foreach (var raw in new[] { unchangedSecret, changedSecret, driftSecret, addedSecret })
        {
            Assert.DoesNotContain(raw, planJson, StringComparison.Ordinal);
        }

        // Dry-run-first and production confirmation preconditions
        var dryOnly = CloudSecretBridge.ValidatePushPreconditions(target, apply: false, confirmProdTarget: null);
        Assert.False(dryOnly.CanExecutePush);
        Assert.True(dryOnly.IsDryRunOnly);

        var prodMissingConfirm = CloudSecretBridge.ValidatePushPreconditions(target, apply: true, confirmProdTarget: null);
        Assert.False(prodMissingConfirm.CanExecutePush);
        Assert.True(prodMissingConfirm.RequiresProdConfirmation);

        var prodWrongConfirm = CloudSecretBridge.ValidatePushPreconditions(target, apply: true, confirmProdTarget: "wrong-name");
        Assert.False(prodWrongConfirm.CanExecutePush);

        var prodReadOnly = CloudSecretBridge.ValidatePushPreconditions(target, apply: true, confirmProdTarget: "payments-prod", isReadOnly: true);
        Assert.False(prodReadOnly.CanExecutePush);

        var prodOk = CloudSecretBridge.ValidatePushPreconditions(target, apply: true, confirmProdTarget: "payments-prod");
        Assert.True(prodOk.CanExecutePush);

        // Stdin-only CLI command construction across all 3 providers — ZERO secret values in argv!
        var pushSecrets = new Dictionary<string, string> { ["API_SECRET"] = addedSecret };
        foreach (var provider in new[] { CloudProviderKind.Cloudflare, CloudProviderKind.GitHub, CloudProviderKind.Railway })
        {
            var t = new CloudBridgeTarget { Name = "t", Provider = provider, VaultFolder = "payments", Stage = "dev", ProjectOrRepo = "acme/app", ServiceOrWorker = "api" };
            var cmds = CloudSecretBridge.BuildPushCommands(t, pushSecrets);
            Assert.NotEmpty(cmds);
            foreach (var cmd in cmds)
            {
                Assert.All(cmd.Arguments, arg => Assert.DoesNotContain(addedSecret, arg, StringComparison.Ordinal));
                Assert.NotNull(cmd.StdinPayload);
                Assert.Contains(addedSecret, cmd.StdinPayload, StringComparison.Ordinal);
            }
        }

        // ParseRemoteListJson discards Railway values and parses GitHub updatedAt
        var ghParsed = CloudSecretBridge.ParseRemoteListJson(CloudProviderKind.GitHub, """[{"name":"STRIPE_KEY","updatedAt":"2026-06-02T10:00:00Z"}]""");
        Assert.Single(ghParsed);
        Assert.Equal("STRIPE_KEY", ghParsed[0].Key);
        Assert.NotNull(ghParsed[0].UpdatedAt);

        var rwParsed = CloudSecretBridge.ParseRemoteListJson(CloudProviderKind.Railway, """{"DB_URL":"secret_should_be_discarded"}""");
        Assert.Single(rwParsed);
        Assert.Equal("DB_URL", rwParsed[0].Key);
    }

    [Fact]
    public void AppSettings_LegacyJson_DefaultsAllIntegrationSettingsToOptInOff()
    {
        const string legacyJson = """{"Theme":"sakura","HideFromScreenShare":true}""";
        var decoded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(legacyJson);
        Assert.NotNull(decoded);
        Assert.NotNull(decoded.Integrations);
        Assert.False(decoded.Integrations.AllowMcpServer);
        Assert.False(decoded.Integrations.AllowCredentialProxy);
        Assert.False(decoded.Integrations.AllowCloudBridges);
        Assert.Empty(decoded.Integrations.AllowedMcpFolders);
        Assert.Empty(decoded.Integrations.PinnedProxyHosts);
        Assert.Empty(decoded.Integrations.CloudTargets);

        // Explicit null Integrations in JSON degrades safely to default OFF object
        const string nullIntegJson = """{"Theme":"matcha","Integrations":null}""";
        var decodedNull = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(nullIntegJson);
        Assert.NotNull(decodedNull);
        Assert.NotNull(decodedNull.Integrations);
        Assert.False(decodedNull.Integrations.AllowMcpServer);

        // Roundtrip persistence of IntegrationSettings including SHA-256 fingerprint targets
        decoded.Integrations.AllowMcpServer = true;
        decoded.Integrations.AllowedMcpFolders = ["work", "staging"];
        decoded.Integrations.PinnedProxyHosts = ["api.stripe.com"];
        decoded.Integrations.CloudTargets =
        [
            new CloudBridgeTarget
            {
                Name = "cf-prod",
                Provider = CloudProviderKind.Cloudflare,
                VaultFolder = "work",
                Stage = "prod",
                LastPushedFingerprints = new Dictionary<string, string> { ["API_KEY"] = CloudSecretBridge.ComputeFingerprint("demo") }
            }
        ];

        var roundtripped = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(
            System.Text.Json.JsonSerializer.Serialize(decoded));
        Assert.NotNull(roundtripped);
        Assert.True(roundtripped.Integrations.AllowMcpServer);
        Assert.False(roundtripped.Integrations.AllowCredentialProxy);
        Assert.Equal(["work", "staging"], roundtripped.Integrations.AllowedMcpFolders);
        Assert.Equal(["api.stripe.com"], roundtripped.Integrations.PinnedProxyHosts);
        Assert.Single(roundtripped.Integrations.CloudTargets);
        Assert.Equal(CloudProviderKind.Cloudflare, roundtripped.Integrations.CloudTargets[0].Provider);
    }

    private sealed class FakeEchoUpstreamHandler(Func<System.Net.Http.HttpRequestMessage, System.Net.Http.HttpResponseMessage> responder)
        : System.Net.Http.HttpMessageHandler
    {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(
            System.Net.Http.HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
