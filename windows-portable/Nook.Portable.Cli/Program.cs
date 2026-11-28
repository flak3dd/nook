using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Nook.Core.Models;
using Nook.Core.Security;
using Nook.Core.Services;
using Nook.Core.Storage;
using Nook.Portable.Core;

namespace Nook.Portable.Cli;

internal static class Program
{
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    public static int Main(string[] args)
    {
        var workspace = new PortableWorkspace();
        var vaultPath = workspace.VaultFilePath;
        var useDefaultVault = true;
        string? keyfilePath = null;
        var jsonOut = false;
        var noAgent = false;
        var rest = new List<string>();

        for (var i = 0; i < args.Length;)
        {
            switch (args[i])
            {
                case "--vault":
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("error: --vault requires a file path"); return 2; }
                    vaultPath = Path.GetFullPath(args[i + 1]);
                    useDefaultVault = false;
                    i += 2;
                    break;
                case "--keyfile":
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("error: --keyfile requires a file path"); return 2; }
                    keyfilePath = Path.GetFullPath(args[i + 1]);
                    i += 2;
                    break;
                case "--json":
                    jsonOut = true;
                    i++;
                    break;
                case "--no-agent":
                    noAgent = true;
                    i++;
                    break;
                default:
                    rest.Add(args[i]);
                    i++;
                    break;
            }
        }

        if (rest.Count == 0)
        {
            PrintUsage(workspace);
            return 0;
        }

        var canUseAgent = !noAgent;
        var agentVaultPath = useDefaultVault ? null : vaultPath;

        switch (rest[0])
        {
            case "-v":
            case "--version":
            case "version":
                Console.WriteLine($"nook-portable-cli {AppSettings.AppVersion} (vault: {vaultPath})");
                return 0;

            case "-h":
            case "--help":
            case "help":
                PrintUsage(workspace);
                return 0;

            case "folders":
            case "list":
            {
                if (canUseAgent && TryAgent(workspace, new PortableIpcRequest { Action = "list", VaultPath = agentVaultPath }) is { Ok: true, PayloadJson: { } pj })
                {
                    if (jsonOut) { Console.WriteLine(pj); return 0; }
                    var docFromAgent = JsonSerializer.Deserialize<VaultDocument>(pj);
                    if (docFromAgent is not null) { PrintSummary(docFromAgent, vaultPath, fromAgent: true); return 0; }
                }
                var doc = UnlockPortableVault(vaultPath, keyfilePath);
                if (doc is null) return 1;
                if (jsonOut)
                {
                    Console.WriteLine(JsonSerializer.Serialize(BuildListJson(doc), PrettyJson));
                }
                else PrintSummary(doc, vaultPath, fromAgent: false);
                return 0;
            }

            case "env":
            {
                if (rest.Count < 2 || rest[1] == "--")
                {
                    Console.Error.WriteLine("usage: nook-portable-cli env <folder-or-note> -- <command> [args...]");
                    return 2;
                }
                var target = rest[1];
                var cmdStart = 2;
                if (cmdStart < rest.Count && rest[cmdStart] == "--") cmdStart++;
                var cmdTokens = rest.Skip(cmdStart).ToList();
                if (cmdTokens.Count == 0)
                {
                    Console.Error.WriteLine("error: missing command after '--'");
                    return 2;
                }

                Dictionary<string, string>? vars = null;
                if (canUseAgent && TryAgent(workspace, new PortableIpcRequest { Action = "env", Target = target, VaultPath = agentVaultPath }) is { Ok: true, PayloadJson: { } pj })
                {
                    vars = JsonSerializer.Deserialize<Dictionary<string, string>>(pj);
                }
                if (vars is null)
                {
                    var doc = UnlockPortableVault(vaultPath, keyfilePath);
                    if (doc is null) return 1;
                    var resolved = VaultStore.ResolveEnvironment(target, doc);
                    if (resolved is null)
                    {
                        Console.Error.WriteLine($"error: no folder or note named '{target}' in portable vault");
                        return 1;
                    }
                    vars = resolved.Variables;
                }
                return SpawnChild(vars, cmdTokens);
            }

            case "print-env":
            {
                if (rest.Count < 2)
                {
                    Console.Error.WriteLine("usage: nook-portable-cli print-env <folder-or-note>");
                    return 2;
                }
                var target = rest[1];
                Dictionary<string, string>? vars = null;
                if (canUseAgent && TryAgent(workspace, new PortableIpcRequest { Action = "env", Target = target, VaultPath = agentVaultPath }) is { Ok: true, PayloadJson: { } pj })
                {
                    vars = JsonSerializer.Deserialize<Dictionary<string, string>>(pj);
                }
                if (vars is null)
                {
                    var doc = UnlockPortableVault(vaultPath, keyfilePath);
                    if (doc is null) return 1;
                    var resolved = VaultStore.ResolveEnvironment(target, doc);
                    if (resolved is null)
                    {
                        Console.Error.WriteLine($"error: no folder or note named '{target}' in portable vault");
                        return 1;
                    }
                    vars = resolved.Variables;
                }
                if (jsonOut) Console.WriteLine(JsonSerializer.Serialize(vars, PrettyJson));
                else foreach (var k in vars.Keys.OrderBy(x => x, StringComparer.Ordinal)) Console.WriteLine($"{k}={vars[k]}");
                return 0;
            }

            case "get":
            {
                if (rest.Count < 3)
                {
                    Console.Error.WriteLine("usage: nook-portable-cli get <folder-or-note> <secret-label>");
                    return 2;
                }
                var target = rest[1];
                var label = rest[2];
                if (canUseAgent && TryAgent(workspace, new PortableIpcRequest { Action = "get", Target = target, Label = label, VaultPath = agentVaultPath }) is { Ok: true, PayloadJson: { } pj })
                {
                    if (jsonOut) { Console.WriteLine(pj); return 0; }
                    var obj = JsonSerializer.Deserialize<Dictionary<string, string>>(pj);
                    if (obj is not null && obj.TryGetValue("value", out var v)) { Console.WriteLine(v); return 0; }
                }
                var doc = UnlockPortableVault(vaultPath, keyfilePath);
                if (doc is null) return 1;
                var found = ResolveSingleSecret(doc, target, label);
                if (found is null)
                {
                    Console.Error.WriteLine($"error: secret '{label}' not found in '{target}'");
                    return 1;
                }
                if (jsonOut) Console.WriteLine(JsonSerializer.Serialize(new { target, label = found.Label, value = found.Value }, PrettyJson));
                else Console.WriteLine(found.Value);
                return 0;
            }

            case "totp":
            {
                if (rest.Count < 2)
                {
                    Console.Error.WriteLine("usage: nook-portable-cli totp <folder-or-note> [label]");
                    return 2;
                }
                var target = rest[1];
                var label = rest.Count >= 3 ? rest[2] : null;
                if (canUseAgent && TryAgent(workspace, new PortableIpcRequest { Action = "totp", Target = target, Label = label, VaultPath = agentVaultPath }) is { Ok: true, PayloadJson: { } pj })
                {
                    if (jsonOut) { Console.WriteLine(pj); return 0; }
                    using var jd = JsonDocument.Parse(pj);
                    if (jd.RootElement.TryGetProperty("code", out var cp)) { Console.WriteLine(cp.GetString()); return 0; }
                }
                var doc = UnlockPortableVault(vaultPath, keyfilePath);
                if (doc is null) return 1;
                var snap = ResolveTotp(doc, target, label);
                if (snap is null)
                {
                    Console.Error.WriteLine($"error: no 2FA (TOTP) entry found for '{target}'");
                    return 1;
                }
                if (jsonOut)
                {
                    Console.WriteLine(JsonSerializer.Serialize(new { target, label = snap.Value.Label, code = snap.Value.Snap.Code, secondsRemaining = snap.Value.Snap.SecondsRemaining }, PrettyJson));
                }
                else Console.WriteLine(snap.Value.Snap.Code);
                return 0;
            }

            case "search":
            {
                if (rest.Count < 2)
                {
                    Console.Error.WriteLine("usage: nook-portable-cli search <query>");
                    return 2;
                }
                var query = string.Join(" ", rest.Skip(1));
                if (canUseAgent && TryAgent(workspace, new PortableIpcRequest { Action = "search", Target = query, VaultPath = agentVaultPath }) is { Ok: true, PayloadJson: { } pj })
                {
                    if (jsonOut) { Console.WriteLine(pj); return 0; }
                    PrintSearchJson(pj);
                    return 0;
                }
                var doc = UnlockPortableVault(vaultPath, keyfilePath);
                if (doc is null) return 1;
                var matches = doc.Notes.Where(n => n.Matches(query)).ToList();
                var payload = matches.Select(n => new
                {
                    id = n.Id,
                    title = n.Title,
                    folder = n.NormalizedFolder,
                    category = n.Category.DisplayName(),
                    labels = n.Secrets.Select(s => s.Label).ToList()
                }).ToList();
                if (jsonOut) Console.WriteLine(JsonSerializer.Serialize(payload, PrettyJson));
                else
                {
                    Console.WriteLine($"Found {matches.Count} matching notes for '{query}':");
                    foreach (var n in matches)
                    {
                        var folderPart = n.NormalizedFolder is not null ? $"[{n.NormalizedFolder}] " : "";
                        Console.WriteLine($"  • {folderPart}{n.Title} ({string.Join(", ", n.Secrets.Select(s => s.Label))})");
                    }
                }
                return 0;
            }

            case "export-note":
                return RunExportNoteCommand(rest.Skip(1).ToList(), workspace, vaultPath, keyfilePath, canUseAgent, agentVaultPath);

            case "export-folder":
                return RunExportFolderCommand(rest.Skip(1).ToList(), workspace, vaultPath, keyfilePath, canUseAgent, agentVaultPath);

            case "import-vault":
                return RunImportVaultCommand(rest.Skip(1).ToList(), vaultPath, keyfilePath);

            case "recovery-sheet":
                return RunRecoverySheetCommand(rest.Skip(1).ToList(), workspace, vaultPath, keyfilePath, canUseAgent, agentVaultPath);

            case "diff-env":
                return RunDiffEnvCommand(rest.Skip(1).ToList(), workspace, vaultPath, keyfilePath, canUseAgent, agentVaultPath);

            case "ssh-keygen":
                return RunSshKeygenCommand(rest.Skip(1).ToList(), vaultPath, keyfilePath);

            case "jwt-inspect":
            {
                if (rest.Count < 2 || DevCryptoToolkit.InspectJwt(rest[1]) is not { } jwt)
                {
                    Console.Error.WriteLine("usage: nook-portable-cli jwt-inspect <jwt-token>");
                    return 2;
                }
                Console.WriteLine($"Algorithm: {jwt.Algorithm}  |  Status: {jwt.ExpirySummary()}");
                if (jwt.Issuer is not null) Console.WriteLine($"Issuer:    {jwt.Issuer}");
                if (jwt.Subject is not null) Console.WriteLine($"Subject:   {jwt.Subject}");
                Console.WriteLine($"\nPayload:\n{jwt.PayloadJson}");
                return 0;
            }

            case "doctor":
            {
                if (canUseAgent && TryAgent(workspace, new PortableIpcRequest { Action = "doctor", VaultPath = agentVaultPath }) is { Ok: true, PayloadJson: { } pj })
                {
                    if (jsonOut) { Console.WriteLine(pj); return 0; }
                    var rep = JsonSerializer.Deserialize<VaultHealthReport>(pj);
                    if (rep is not null) { PrintDoctorReport(rep); return 0; }
                }
                var unlocked = UnlockPortableVaultForWrite(vaultPath, keyfilePath);
                if (unlocked is null) return 1;
                using (unlocked.Value.Session)
                {
                    var rep = VaultHealthAuditor.Audit(unlocked.Value.Document.Notes, unlocked.Value.Session.Header);
                    if (jsonOut) Console.WriteLine(JsonSerializer.Serialize(rep, PrettyJson));
                    else PrintDoctorReport(rep);
                    return 0;
                }
            }

            case "import-dotenv":
                return RunImportDotEnv(rest.Skip(1).ToList(), vaultPath, keyfilePath);

            case "export-backup":
                return RunExportBackup(rest.Skip(1).ToList(), vaultPath, keyfilePath);

            case "scan":
                return RunScanCommand(rest.Skip(1).ToList(), vaultPath, keyfilePath, jsonOut);

            default:
                Console.Error.WriteLine($"error: unknown command '{rest[0]}'");
                PrintUsage(workspace);
                return 2;
        }
    }

    private static PortableIpcResponse? TryAgent(PortableWorkspace ws, PortableIpcRequest req) =>
        PortableIpcClient.TrySend(ws.IpcPipeName, req);

    private static SecretEntry? ResolveSingleSecret(VaultDocument doc, string target, string label)
    {
        var matchingNotes = doc.Notes
            .Where(n => string.Equals(n.NormalizedFolder, target, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n.Title.Trim(), target, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(n => n.UpdatedAt)
            .ToList();
        foreach (var note in matchingNotes)
        {
            var exact = note.Secrets.FirstOrDefault(s => string.Equals(s.Label.Trim(), label, StringComparison.OrdinalIgnoreCase));
            if (exact is not null) return exact;
        }
        foreach (var note in matchingNotes)
        {
            var partial = note.Secrets.FirstOrDefault(s => s.Label.Contains(label, StringComparison.OrdinalIgnoreCase));
            if (partial is not null) return partial;
        }
        return null;
    }

    private static (string Label, TotpSnapshot Snap)? ResolveTotp(VaultDocument doc, string target, string? label)
    {
        var matchingNotes = doc.Notes
            .Where(n => string.Equals(n.NormalizedFolder, target, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n.Title.Trim(), target, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(n => n.UpdatedAt)
            .ToList();
        foreach (var note in matchingNotes)
        {
            foreach (var s in note.Secrets)
            {
                if (!string.IsNullOrWhiteSpace(label) && !s.Label.Contains(label, StringComparison.OrdinalIgnoreCase)) continue;
                if (TotpGenerator.SnapshotFor(s) is { } snap) return (s.Label, snap);
            }
        }
        return null;
    }

    private static int RunImportDotEnv(List<string> args, string vaultPath, string? keyfilePath)
    {
        if (args.Count == 0)
        {
            Console.Error.WriteLine("usage: nook-portable-cli import-dotenv <file> [--folder <name>]");
            return 2;
        }
        var file = Path.GetFullPath(args[0]);
        if (!File.Exists(file)) { Console.Error.WriteLine($"error: file not found: {file}"); return 1; }
        string? folder = null;
        for (var i = 1; i < args.Count; i++)
        {
            if (args[i] == "--folder" && i + 1 < args.Count) { folder = args[++i]; }
        }
        folder ??= Path.GetFileName(Path.GetDirectoryName(file) ?? "Imported");
        var raw = File.ReadAllText(file);
        var preview = SmartVaultParser.Parse(raw, folder);
        if (preview.Notes.Count == 0) { Console.WriteLine("No key-value entries found."); return 0; }

        var unlocked = UnlockPortableVaultForWrite(vaultPath, keyfilePath);
        if (unlocked is null) return 1;
        using (unlocked.Value.Session)
        {
            unlocked.Value.Document.Notes.InsertRange(0, preview.Notes);
            var store = new VaultStore(vaultPath, new PortableZeroKeyStore());
            store.Save(unlocked.Value.Document, unlocked.Value.Session);
        }
        Console.WriteLine($"Imported {preview.Notes.Count} cards ({preview.PopulatedSecretCount} secrets) into folder '{preview.FolderName}'.");
        return 0;
    }

    private static int RunExportBackup(List<string> args, string vaultPath, string? keyfilePath)
    {
        if (args.Count == 0)
        {
            Console.Error.WriteLine("usage: nook-portable-cli export-backup <output.nookbackup>");
            return 2;
        }
        var outPath = Path.GetFullPath(args[0]);
        var unlocked = UnlockPortableVaultForWrite(vaultPath, keyfilePath);
        if (unlocked is null) return 1;
        using (unlocked.Value.Session)
        {
            var backupPass = Environment.GetEnvironmentVariable("NOOK_BACKUP_PASSWORD") ?? ReadPassword("Backup Password (min 6 chars): ");
            if (string.IsNullOrEmpty(backupPass) || backupPass.Trim().Length < 6)
            {
                Console.Error.WriteLine("error: backup password must be at least 6 characters");
                return 2;
            }
            var store = new VaultStore(vaultPath, new PortableZeroKeyStore());
            var bytes = store.ExportEncryptedBackup(unlocked.Value.Document, backupPass, kdf: VaultKdfAlgorithm.Argon2id);
            File.WriteAllBytes(outPath, bytes);
            Console.WriteLine($"Exported NOOKv3 Argon2id encrypted backup ({bytes.Length} bytes) to {outPath}");
            return 0;
        }
    }

    private static int RunScanCommand(List<string> args, string vaultPath, string? keyfilePath, bool jsonOut)
    {
        if (args.Count == 0)
        {
            Console.Error.WriteLine("usage: nook-portable-cli scan <directory> [--folder <name>] [--include-examples] [--no-code] [--dry-run]");
            return 2;
        }

        string? dirPath = null;
        string? folderName = null;
        var includeExamples = false;
        var scanCode = true;
        var dryRun = false;

        for (var i = 0; i < args.Count;)
        {
            switch (args[i])
            {
                case "--folder":
                    if (i + 1 >= args.Count) { Console.Error.WriteLine("error: --folder requires a name"); return 2; }
                    folderName = args[i + 1];
                    i += 2;
                    break;
                case "--include-examples": includeExamples = true; i++; break;
                case "--no-code": scanCode = false; i++; break;
                case "--dry-run": dryRun = true; i++; break;
                default:
                    if (dirPath is null) { dirPath = Path.GetFullPath(args[i]); i++; }
                    else { Console.Error.WriteLine($"error: unexpected argument '{args[i]}'"); return 2; }
                    break;
            }
        }

        if (dirPath is null || !Directory.Exists(dirPath))
        {
            Console.Error.WriteLine($"error: directory not found at {dirPath ?? "(empty)"}");
            return 1;
        }

        var result = DirectorySecretScanner.Scan(
            dirPath,
            folderName,
            new DirectoryScanOptions(IncludeExampleTemplates: includeExamples, ScanCodeFilesForApiKeys: scanCode));

        if (jsonOut)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                result.RootPath,
                result.FolderName,
                result.ScannedFileCount,
                result.SkippedDirectoriesCount,
                matchedFiles = result.MatchedFiles,
                cards = result.Notes.Select(n => new { n.Title, category = n.Category.DisplayName(), keys = n.Secrets.Select(s => s.Label).ToList() }).ToList()
            }, PrettyJson));
        }
        else
        {
            Console.WriteLine($"Scanned {result.ScannedFileCount} files in {result.RootPath} (skipped {result.SkippedDirectoriesCount} build/vendor dirs)");
            if (result.Notes.Count == 0) { Console.WriteLine("No keys, API tokens, or .env configs discovered."); return 0; }
            Console.WriteLine($"Found {result.PopulatedSecretCount} keys across {result.MatchedFiles.Count} files -> {result.Notes.Count} cards for folder '{result.FolderName}':");
            foreach (var note in result.Notes)
            {
                var labels = string.Join(", ", note.Secrets.Take(5).Select(s => s.Label));
                var more = note.Secrets.Count > 5 ? $" +{note.Secrets.Count - 5}" : string.Empty;
                Console.WriteLine($"  • {note.Title} [{note.Category.DisplayName()}] ({note.Secrets.Count} keys): {labels}{more}");
            }
        }

        if (dryRun || result.Notes.Count == 0) return 0;

        var unlocked = UnlockPortableVaultForWrite(vaultPath, keyfilePath);
        if (unlocked is null) return 1;
        using (unlocked.Value.Session)
        {
            unlocked.Value.Document.Notes.InsertRange(0, result.Notes);
            var store = new VaultStore(vaultPath, new PortableZeroKeyStore());
            store.Save(unlocked.Value.Document, unlocked.Value.Session);
        }
        if (!jsonOut) Console.WriteLine($"\nLoaded {result.Notes.Count} organized cards into folder '{result.FolderName}' in {vaultPath}.");
        return 0;
    }

    private static VaultDocument? UnlockPortableVault(string vaultPath, string? keyfilePath)
    {
        var unlocked = UnlockPortableVaultForWrite(vaultPath, keyfilePath);
        if (unlocked is null) return null;
        unlocked.Value.Session.Dispose();
        return unlocked.Value.Document;
    }

    private static (VaultDocument Document, VaultSessionKey Session)? UnlockPortableVaultForWrite(string vaultPath, string? keyfilePath)
    {
        if (!File.Exists(vaultPath))
        {
            Console.Error.WriteLine($"error: portable vault not found at {vaultPath} (launch NookPortable.exe first to initialize)");
            return null;
        }

        byte[] keyfileBytes = [];
        if (!string.IsNullOrWhiteSpace(keyfilePath))
        {
            if (!File.Exists(keyfilePath)) { Console.Error.WriteLine($"error: keyfile not found: {keyfilePath}"); return null; }
            keyfileBytes = File.ReadAllBytes(keyfilePath);
        }
        else if (Environment.GetEnvironmentVariable("NOOK_KEYFILE") is { Length: > 0 } envKf && File.Exists(envKf))
        {
            keyfileBytes = File.ReadAllBytes(envKf);
        }

        var password = ReadPassword("Portable Vault Password: ");
        if (string.IsNullOrEmpty(password))
        {
            Console.Error.WriteLine("error: portable Master Password required");
            return null;
        }

        try
        {
            var store = new VaultStore(vaultPath, new PortableZeroKeyStore());
            return store.UnlockWithPassphrase(password, keyfileBytes);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return null;
        }
    }

    private static string? ReadPassword(string prompt)
    {
        if (prompt.Contains("Vault", StringComparison.OrdinalIgnoreCase))
        {
            var filePass = Environment.GetEnvironmentVariable("NOOK_MASTER_PASSWORD_FILE");
            if (!string.IsNullOrWhiteSpace(filePass))
            {
                try
                {
                    var text = File.ReadAllText(filePass).TrimEnd('\r', '\n');
                    if (text.Length > 0) return text;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"error: could not read NOOK_MASTER_PASSWORD_FILE ({ex.Message})");
                    return null;
                }
            }
            var envPass = Environment.GetEnvironmentVariable("NOOK_MASTER_PASSWORD");
            if (!string.IsNullOrEmpty(envPass))
            {
                Console.Error.WriteLine("warning: NOOK_MASTER_PASSWORD is visible to other processes and may be stored in shell history. Prefer a console prompt or NOOK_MASTER_PASSWORD_FILE.");
                return envPass;
            }
        }

        Console.Error.Write(prompt);
        var sb = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) { Console.Error.WriteLine(); break; }
            if (key.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; continue; }
            if (!char.IsControl(key.KeyChar)) sb.Append(key.KeyChar);
        }
        return sb.Length == 0 ? null : sb.ToString();
    }

    private static int SpawnChild(Dictionary<string, string> variables, List<string> commandTokens)
    {
        var psi = new ProcessStartInfo { FileName = commandTokens[0], UseShellExecute = false };
        foreach (var a in commandTokens.Skip(1)) psi.ArgumentList.Add(a);
        psi.Environment.Remove("NOOK_MASTER_PASSWORD");
        psi.Environment.Remove("NOOK_MASTER_PASSWORD_FILE");
        foreach (var (k, v) in variables) psi.Environment[k] = v;

        try
        {
            using var proc = Process.Start(psi);
            if (proc is null) return 127;
            proc.WaitForExit();
            return proc.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 127;
        }
    }

    private static object BuildListJson(VaultDocument doc) => new
    {
        noteCount = doc.Notes.Count,
        quickLaunchCount = doc.QuickLaunchItems.Count,
        folders = doc.Notes.Where(n => n.NormalizedFolder is not null)
            .GroupBy(n => n.NormalizedFolder!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new { name = g.Key, notes = g.Count(), keys = g.Sum(x => x.EnvPairs().Count) })
            .ToList()
    };

    private static void PrintSummary(VaultDocument doc, string vaultPath, bool fromAgent)
    {
        Console.WriteLine($"Nook Portable Vault: {vaultPath}{(fromAgent ? " (via unlocked IPC agent)" : "")}");
        Console.WriteLine($"Total: {doc.Notes.Count} notes, {doc.QuickLaunchItems.Count} quick-launch endpoints");
        foreach (var grp in doc.Notes.Where(n => n.NormalizedFolder is not null).GroupBy(n => n.NormalizedFolder!, StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"  • [{grp.Key}] ({grp.Count()} notes)");
        }
    }

    private static void PrintSearchJson(string json)
    {
        using var jd = JsonDocument.Parse(json);
        Console.WriteLine($"Found {jd.RootElement.GetArrayLength()} matching notes (via unlocked IPC agent):");
        foreach (var item in jd.RootElement.EnumerateArray())
        {
            var title = item.GetProperty("title").GetString();
            var folder = item.TryGetProperty("folder", out var fp) && fp.ValueKind == JsonValueKind.String ? $"[{fp.GetString()}] " : "";
            Console.WriteLine($"  • {folder}{title}");
        }
    }

    private static void PrintDoctorReport(VaultHealthReport rep)
    {
        Console.WriteLine($"Nook Security Health Score: {rep.Score}/100");
        Console.WriteLine($"Encryption: {rep.KdfSummary}  |  Keyfile 2FA: {(rep.KeyfileEnabled ? "Enabled" : "Off")}");
        Console.WriteLine($"Summary: {rep.TotalNotes} notes, {rep.TotalSecrets} secrets | Expired: {rep.ExpiredCount} | Expiring <=14d: {rep.ExpiringSoonCount} | Reused: {rep.ReusedCount} | Weak: {rep.WeakCount} | Logins w/o 2FA: {rep.LoginsWithout2FACount}");
        foreach (var f in rep.Findings)
        {
            var badge = f.Severity switch { VaultHealthSeverity.Critical => "[CRIT]", VaultHealthSeverity.Warning => "[WARN]", _ => "[INFO]" };
            Console.WriteLine($"  {badge} {f.NoteTitle}: {f.Message}");
        }
    }

    private static int RunExportNoteCommand(List<string> args, PortableWorkspace workspace, string vaultPath, string? keyfilePath, bool canUseAgent, string? agentVaultPath)
    {
        string? noteQuery = null;
        NoteExportFormat? explicitFormat = null;
        string? outPath = null;
        var redact = false;

        for (var i = 0; i < args.Count;)
        {
            switch (args[i])
            {
                case "--format":
                case "-f":
                    if (i + 1 >= args.Count) { Console.Error.WriteLine("error: --format requires md or txt"); return 2; }
                    var raw = args[i + 1].Trim().TrimStart('.').ToLowerInvariant();
                    explicitFormat = raw switch
                    {
                        "md" or "markdown" => NoteExportFormat.Markdown,
                        "txt" or "text" or "plaintext" => NoteExportFormat.PlainText,
                        _ => null
                    };
                    if (explicitFormat is null) { Console.Error.WriteLine($"error: unsupported format '{args[i + 1]}' (use md or txt)"); return 2; }
                    i += 2;
                    break;
                case "--out":
                case "-o":
                    if (i + 1 >= args.Count) { Console.Error.WriteLine("error: --out requires a file path"); return 2; }
                    outPath = Path.GetFullPath(args[i + 1]);
                    i += 2;
                    break;
                case "--redact":
                    redact = true;
                    i++;
                    break;
                default:
                    if (noteQuery is null && !args[i].StartsWith('-')) { noteQuery = args[i]; i++; }
                    else { Console.Error.WriteLine($"error: unknown export-note option '{args[i]}'"); return 2; }
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(noteQuery))
        {
            Console.Error.WriteLine("usage: nook-portable-cli export-note <note-title> [--format md|txt] [--out <path>] [--redact]");
            return 2;
        }

        var format = explicitFormat ?? (outPath is not null && outPath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
            ? NoteExportFormat.PlainText
            : NoteExportFormat.Markdown);

        string? rendered = null;
        string? matchedTitle = null;
        if (canUseAgent && TryAgent(workspace, new PortableIpcRequest
        {
            Action = "export-note",
            Target = noteQuery,
            Format = format == NoteExportFormat.PlainText ? "txt" : "md",
            Redact = redact,
            VaultPath = agentVaultPath
        }) is { Ok: true, PayloadJson: { } pj })
        {
            using var jd = JsonDocument.Parse(pj);
            if (jd.RootElement.TryGetProperty("content", out var cp))
            {
                rendered = cp.GetString();
                matchedTitle = jd.RootElement.TryGetProperty("title", out var tp) ? tp.GetString() : noteQuery;
            }
        }

        if (rendered is null)
        {
            var doc = UnlockPortableVault(vaultPath, keyfilePath);
            if (doc is null) return 1;

            var note = doc.Notes.FirstOrDefault(n => string.Equals(n.Title.Trim(), noteQuery, StringComparison.OrdinalIgnoreCase))
                ?? doc.Notes.FirstOrDefault(n => n.Title.Contains(noteQuery, StringComparison.OrdinalIgnoreCase))
                ?? doc.Notes.FirstOrDefault(n => n.Matches(noteQuery));

            if (note is null)
            {
                Console.Error.WriteLine($"error: no note matching '{noteQuery}' found in portable vault");
                return 1;
            }

            matchedTitle = note.Title;
            rendered = NoteExporter.Render(note, format, redact);
        }

        if (outPath is not null)
        {
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, rendered, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            Console.WriteLine($"Exported '{matchedTitle}' -> {outPath} ({format.DisplayName()}{(redact ? ", redacted" : "")})");
        }
        else
        {
            Console.Write(rendered);
        }
        return 0;
    }

    private static int RunExportFolderCommand(List<string> args, PortableWorkspace workspace, string vaultPath, string? keyfilePath, bool canUseAgent, string? agentVaultPath)
    {
        string? folder = null; var fmt = FolderExportFormat.Markdown; string? outPath = null; var redact = false;
        for (var i = 0; i < args.Count;)
        {
            if (args[i] is "--format" or "-f" && i + 1 < args.Count)
            {
                fmt = args[i + 1].Trim().TrimStart('.').ToLowerInvariant() switch { "txt" or "text" => FolderExportFormat.PlainText, "env" or "dotenv" => FolderExportFormat.DotEnv, _ => FolderExportFormat.Markdown };
                i += 2;
            }
            else if (args[i] is "--out" or "-o" && i + 1 < args.Count) { outPath = Path.GetFullPath(args[i + 1]); i += 2; }
            else if (args[i] == "--redact") { redact = true; i++; }
            else if (folder is null && !args[i].StartsWith('-')) { folder = args[i]; i++; }
            else i++;
        }
        if (string.IsNullOrWhiteSpace(folder)) { Console.Error.WriteLine("usage: nook-portable-cli export-folder <folder> [--format md|txt|env] [--out <path>] [--redact]"); return 2; }

        string? rendered = null;
        if (canUseAgent && TryAgent(workspace, new PortableIpcRequest
        {
            Action = "export-folder",
            Target = folder,
            Format = fmt switch { FolderExportFormat.PlainText => "txt", FolderExportFormat.DotEnv => "env", _ => "md" },
            Redact = redact,
            VaultPath = agentVaultPath
        }) is { Ok: true, PayloadJson: { } pj })
        {
            using var jd = JsonDocument.Parse(pj);
            if (jd.RootElement.TryGetProperty("content", out var cp)) rendered = cp.GetString();
        }

        if (rendered is null)
        {
            var doc = UnlockPortableVault(vaultPath, keyfilePath);
            if (doc is null) return 1;
            rendered = NoteExporter.RenderFolderBundle(doc.Notes, folder, fmt, redact);
        }

        if (outPath is not null)
        {
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, rendered, new UTF8Encoding(false));
            Console.WriteLine($"Exported folder '{folder}' -> {outPath}");
        }
        else Console.Write(rendered);
        return 0;
    }

    private static int RunImportVaultCommand(List<string> args, string vaultPath, string? keyfilePath)
    {
        string? filePath = null; string? folder = null;
        for (var i = 0; i < args.Count;)
        {
            if (args[i] == "--folder" && i + 1 < args.Count) { folder = args[i + 1]; i += 2; }
            else if (filePath is null && !args[i].StartsWith('-')) { filePath = Path.GetFullPath(args[i]); i++; }
            else i++;
        }
        if (string.IsNullOrWhiteSpace(filePath)) { Console.Error.WriteLine("usage: nook-portable-cli import-vault <export-file> [--folder <name>]"); return 2; }
        var unlocked = UnlockPortableVaultForWrite(vaultPath, keyfilePath);
        if (unlocked is null) return 1;
        using (unlocked.Value.Session)
        {
            var res = VaultImporter.ImportFile(filePath, folder, unlocked.Value.Document.Notes);
            unlocked.Value.Document.Notes.InsertRange(0, res.Notes);
            new VaultStore(vaultPath, new PortableZeroKeyStore()).Save(unlocked.Value.Document, unlocked.Value.Session);
            Console.WriteLine($"Imported {res.Notes.Count} card(s) from {res.DetectedFormat.DisplayName()} ({res.SkippedDuplicates} duplicate(s) skipped).");
            return 0;
        }
    }

    private static int RunRecoverySheetCommand(List<string> args, PortableWorkspace workspace, string vaultPath, string? keyfilePath, bool canUseAgent, string? agentVaultPath)
    {
        string? outPath = null;
        for (var i = 0; i < args.Count;)
        {
            if (args[i] is "--out" or "-o" && i + 1 < args.Count) { outPath = Path.GetFullPath(args[i + 1]); i += 2; }
            else i++;
        }
        if (string.IsNullOrWhiteSpace(outPath)) { Console.Error.WriteLine("usage: nook-portable-cli recovery-sheet --out <path.html>"); return 2; }

        if (canUseAgent && TryAgent(workspace, new PortableIpcRequest
        {
            Action = "recovery-sheet",
            IncludeQr = true,
            VaultPath = agentVaultPath
        }) is { Ok: true, PayloadJson: { } pj })
        {
            using var jd = JsonDocument.Parse(pj);
            if (jd.RootElement.TryGetProperty("html", out var hp) && hp.GetString() is { } htmlFromAgent)
            {
                var dir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(outPath, htmlFromAgent, new UTF8Encoding(false));
                Console.WriteLine($"Saved Emergency Recovery Sheet -> {outPath} (via unlocked IPC agent)");
                return 0;
            }
        }

        var unlocked = UnlockPortableVaultForWrite(vaultPath, keyfilePath);
        if (unlocked is null) return 1;
        using (unlocked.Value.Session)
        {
            var kfBytes = !string.IsNullOrWhiteSpace(keyfilePath) && File.Exists(keyfilePath) ? File.ReadAllBytes(keyfilePath) : null;
            var html = NoteExporter.RenderEmergencyRecoverySheetHtml(unlocked.Value.Document, unlocked.Value.Session.Header, vaultPath, kfBytes, includeTotpQrCodes: true);
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, html, new UTF8Encoding(false));
            Console.WriteLine($"Saved Emergency Recovery Sheet -> {outPath}");
            return 0;
        }
    }

    private static int RunDiffEnvCommand(List<string> args, PortableWorkspace workspace, string vaultPath, string? keyfilePath, bool canUseAgent, string? agentVaultPath)
    {
        if (args.Count < 2) { Console.Error.WriteLine("usage: nook-portable-cli diff-env <folder> <dotenv-file>"); return 2; }
        var envPath = Path.GetFullPath(args[1]);
        var local = File.Exists(envPath) ? File.ReadAllText(envPath) : string.Empty;

        DotEnvDiffReport? rep = null;
        if (canUseAgent && TryAgent(workspace, new PortableIpcRequest
        {
            Action = "diff-env",
            Target = args[0],
            LocalContent = local,
            VaultPath = agentVaultPath
        }) is { Ok: true, PayloadJson: { } pj })
        {
            rep = JsonSerializer.Deserialize<DotEnvDiffReport>(pj);
        }

        if (rep is null)
        {
            var doc = UnlockPortableVault(vaultPath, keyfilePath);
            if (doc is null) return 1;
            var vars = VaultStore.ResolveEnvironment(args[0], doc)?.Variables ?? new Dictionary<string, string>();
            rep = DotEnvDiffEngine.Diff(args[0], vars, local);
        }

        Console.WriteLine($"Diff '{args[0]}' vs {envPath} — Matching: {rep.MatchingCount}, Missing local: {rep.MissingInLocal.Count}, Changed: {rep.DifferentValues.Count}, Local only: {rep.MissingInVault.Count}");
        foreach (var d in rep.AllDrifts) Console.WriteLine($"  [{d.Status}] {d.Key}");
        return rep.TotalDriftCount == 0 ? 0 : 3;
    }

    private static int RunSshKeygenCommand(List<string> args, string vaultPath, string? keyfilePath)
    {
        var comment = "nook-portable"; string? saveFolder = null;
        for (var i = 0; i < args.Count;)
        {
            if (args[i] == "--comment" && i + 1 < args.Count) { comment = args[i + 1]; i += 2; }
            else if (args[i] == "--save" && i + 1 < args.Count) { saveFolder = args[i + 1]; i += 2; }
            else i++;
        }
        if (saveFolder is not null)
        {
            var unlocked = UnlockPortableVaultForWrite(vaultPath, keyfilePath);
            if (unlocked is null) return 1;
            using (unlocked.Value.Session)
            {
                var note = DevCryptoToolkit.MakeSshKeyNote($"SSH Key ({comment})", saveFolder, comment);
                unlocked.Value.Document.Notes.Insert(0, note);
                new VaultStore(vaultPath, new PortableZeroKeyStore()).Save(unlocked.Value.Document, unlocked.Value.Session);
                Console.WriteLine($"Saved Ed25519 SSH key to folder '{saveFolder}'");
                Console.WriteLine($"Fingerprint: {note.Secrets[0].Value}");
                Console.WriteLine($"Public Key:  {note.Secrets[1].Value}");
                return 0;
            }
        }
        var kp = DevCryptoToolkit.GenerateEd25519SshKeypair(comment);
        Console.WriteLine($"Fingerprint: {kp.FingerprintSha256}");
        Console.WriteLine($"Public Key:  {kp.PublicKeyAuthorizedLine}");
        Console.WriteLine($"\n{kp.PrivateKeyOpenSshPem}");
        return 0;
    }

    private static void PrintUsage(PortableWorkspace ws)
    {
        Console.WriteLine(
            $"""
            nook-portable-cli {AppSettings.AppVersion} — Zero-footprint portable secret runner (with IPC agent bridge)
            Default Vault: {ws.VaultFilePath}

            USAGE:
              nook-portable-cli folders [--json]
              nook-portable-cli env <folder-or-note> -- <command> [args...]
              nook-portable-cli print-env <folder-or-note> [--json]
              nook-portable-cli get <folder-or-note> <label> [--json]
              nook-portable-cli totp <folder-or-note> [label] [--json]
              nook-portable-cli search <query> [--json]
              nook-portable-cli export-note <note-title> [--format md|txt] [--out <path>] [--redact]
              nook-portable-cli export-folder <folder> [--format md|txt|env] [--out <path>] [--redact]
              nook-portable-cli import-vault <export-file> [--folder <name>]
              nook-portable-cli recovery-sheet --out <path.html>
              nook-portable-cli diff-env <folder> <dotenv-file>
              nook-portable-cli ssh-keygen [--comment <text>] [--save <folder>]
              nook-portable-cli jwt-inspect <jwt-token>
              nook-portable-cli scan <directory> [--folder <name>] [--include-examples] [--no-code] [--dry-run] [--json]
              nook-portable-cli import-dotenv <file> [--folder <name>]
              nook-portable-cli export-backup <output.nookbackup>
              nook-portable-cli doctor [--json]

            GLOBAL OPTIONS:
              --vault <path>      Target a specific vault.nook or .nookbackup
              --keyfile <path>    Supply 2FA keyfile for Keyfile-protected vaults (or env NOOK_KEYFILE)
              --no-agent          Bypass the unlocked NookPortable.exe local named-pipe bridge
              --json              Output machine-readable JSON
            """);
    }
}
