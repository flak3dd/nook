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
        var readOnly = false;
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
                case "--readonly":
                case "--read-only":
                    readOnly = true;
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
                if (readOnly && rest.Skip(1).Any(a => a is "-o" or "--out")) { Console.Error.WriteLine("error: --readonly blocks writing export files (-o/--out)."); return 2; }
                return RunExportNoteCommand(rest.Skip(1).ToList(), workspace, vaultPath, keyfilePath, canUseAgent, agentVaultPath);

            case "export-folder":
                if (readOnly && rest.Skip(1).Any(a => a is "-o" or "--out")) { Console.Error.WriteLine("error: --readonly blocks writing export files (-o/--out)."); return 2; }
                return RunExportFolderCommand(rest.Skip(1).ToList(), workspace, vaultPath, keyfilePath, canUseAgent, agentVaultPath);

            case "import-vault":
                if (readOnly) { Console.Error.WriteLine("error: --readonly blocks vault mutations (import-vault)."); return 2; }
                return RunImportVaultCommand(rest.Skip(1).ToList(), vaultPath, keyfilePath);

            case "recovery-sheet":
                if (readOnly) { Console.Error.WriteLine("error: --readonly blocks file writes (recovery-sheet)."); return 2; }
                return RunRecoverySheetCommand(rest.Skip(1).ToList(), workspace, vaultPath, keyfilePath, canUseAgent, agentVaultPath);

            case "diff-env":
                return RunDiffEnvCommand(rest.Skip(1).ToList(), workspace, vaultPath, keyfilePath, canUseAgent, agentVaultPath);

            case "ssh-keygen":
                if (readOnly && rest.Skip(1).Contains("--save")) { Console.Error.WriteLine("error: --readonly blocks saving SSH keys to the vault."); return 2; }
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
                if (readOnly) { Console.Error.WriteLine("error: --readonly blocks vault mutations (import-dotenv)."); return 2; }
                return RunImportDotEnv(rest.Skip(1).ToList(), vaultPath, keyfilePath);

            case "export-backup":
                if (readOnly) { Console.Error.WriteLine("error: --readonly blocks file writes (export-backup)."); return 2; }
                return RunExportBackup(rest.Skip(1).ToList(), vaultPath, keyfilePath);

            case "scan":
                if (readOnly && !rest.Skip(1).Contains("--dry-run"))
                {
                    Console.Error.WriteLine("error: --readonly blocks saving scan results; re-run with --dry-run.");
                    return 2;
                }
                return RunScanCommand(rest.Skip(1).ToList(), vaultPath, keyfilePath, jsonOut);

            case "inject":
                return RunInjectCommand(rest.Skip(1).ToList(), vaultPath, keyfilePath, jsonOut, readOnly);

            case "guard":
                return RunGuardCommand(rest.Skip(1).ToList(), jsonOut, readOnly);

            case "mcp":
                return RunMcpCommand(rest.Skip(1).ToList(), workspace, vaultPath, useDefaultVault, keyfilePath);

            case "proxy":
                return RunProxyCommand(rest.Skip(1).ToList(), workspace, vaultPath, keyfilePath, jsonOut);

            case "cloud":
                return RunCloudCommand(rest.Skip(1).ToList(), workspace, vaultPath, keyfilePath, jsonOut, readOnly);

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

    private static int RunInjectCommand(List<string> args, string vaultPath, string? keyfilePath, bool jsonOut, bool readOnly)
    {
        string? templatePath = null;
        string? outPath = null;
        var dryRun = false;
        var allowMissing = false;
        List<string>? allowFolders = null;

        for (var i = 0; i < args.Count;)
        {
            switch (args[i])
            {
                case "--out":
                case "-o":
                    if (i + 1 >= args.Count) { Console.Error.WriteLine("error: --out requires a file path"); return 2; }
                    outPath = Path.GetFullPath(args[i + 1]);
                    i += 2;
                    break;
                case "--dry-run": dryRun = true; i++; break;
                case "--allow-missing": allowMissing = true; i++; break;
                case "--allow-folders":
                    if (i + 1 >= args.Count) { Console.Error.WriteLine("error: --allow-folders requires a comma-separated list"); return 2; }
                    allowFolders = ParseCsvList(args[i + 1]);
                    i += 2;
                    break;
                default:
                    if (templatePath is null && (args[i] == "-" || !args[i].StartsWith('-'))) { templatePath = args[i]; i++; }
                    else { Console.Error.WriteLine($"error: unknown inject option '{args[i]}'"); return 2; }
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(templatePath))
        {
            Console.Error.WriteLine("usage: nook-portable-cli inject <template-file|-> [--out <path>] [--dry-run] [--allow-missing] [--allow-folders <a,b>]");
            return 2;
        }

        if (readOnly && outPath is not null)
        {
            Console.Error.WriteLine("error: --readonly blocks writing rendered output files (-o/--out). Stream to stdout or pass --dry-run.");
            return 2;
        }

        string templateContent;
        if (templatePath == "-")
        {
            templateContent = Console.In.ReadToEnd();
        }
        else
        {
            var fullTemplate = Path.GetFullPath(templatePath);
            if (!File.Exists(fullTemplate)) { Console.Error.WriteLine($"error: template file not found: {fullTemplate}"); return 1; }
            templateContent = File.ReadAllText(fullTemplate);
        }

        var doc = UnlockPortableVault(vaultPath, keyfilePath);
        if (doc is null) return 1;

        if (dryRun)
        {
            var preview = TemplateInjectionEngine.DryRun(templateContent, doc, allowedFolders: allowFolders);
            if (jsonOut)
            {
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    dryRun = true,
                    complete = preview.IsComplete,
                    totalReferences = preview.References.Count,
                    resolved = preview.Resolved.Select(r => new { path = r.Reference.ReferencePath, line = r.Reference.LineNumber, source = r.ResolvedSource, isTotp = r.IsTotp }).ToList(),
                    missing = preview.Missing.Select(m => new { path = m.ReferencePath, line = m.LineNumber }).ToList()
                }, PrettyJson));
            }
            else
            {
                Console.WriteLine($"Template dry-run: {preview.Resolved.Count} resolved, {preview.Missing.Count} missing (zero secret values printed)");
                foreach (var r in preview.Resolved)
                    Console.WriteLine($"  [OK]      line {r.Reference.LineNumber}: nook://{r.Reference.ReferencePath} -> {r.ResolvedSource}{(r.IsTotp ? " (live TOTP)" : "")}");
                foreach (var m in preview.Missing)
                    Console.WriteLine($"  [MISSING] line {m.LineNumber}: nook://{m.ReferencePath}");
            }
            return preview.IsComplete || allowMissing ? 0 : 1;
        }

        try
        {
            var rendered = TemplateInjectionEngine.Render(templateContent, doc, allowMissing: allowMissing, maskValues: false, allowedFolders: allowFolders);
            if (outPath is not null)
            {
                var dir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(outPath, rendered.RenderedText, new UTF8Encoding(false));
                Console.Error.WriteLine($"Injected {rendered.Resolved.Count} reference(s) -> {outPath}");
            }
            else
            {
                Console.Write(rendered.RenderedText);
            }
            return 0;
        }
        catch (TemplateInjectionException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    private static int RunGuardCommand(List<string> args, bool jsonOut, bool readOnly)
    {
        var staged = false;
        var installHook = false;
        var force = false;
        string? targetPath = null;
        string? suggestedFolder = null;

        for (var i = 0; i < args.Count;)
        {
            switch (args[i])
            {
                case "--staged": staged = true; i++; break;
                case "--install-hook": installHook = true; i++; break;
                case "--force": force = true; i++; break;
                case "--folder":
                    if (i + 1 >= args.Count) { Console.Error.WriteLine("error: --folder requires a name"); return 2; }
                    suggestedFolder = args[i + 1];
                    i += 2;
                    break;
                default:
                    if (targetPath is null && !args[i].StartsWith('-')) { targetPath = Path.GetFullPath(args[i]); i++; }
                    else { Console.Error.WriteLine($"error: unknown guard option '{args[i]}'"); return 2; }
                    break;
            }
        }

        var root = targetPath ?? Directory.GetCurrentDirectory();

        if (installHook)
        {
            if (readOnly)
            {
                Console.Error.WriteLine("error: --readonly blocks installing git pre-commit hooks.");
                return 2;
            }
            var hookRes = RepoSecretGuard.InstallPreCommitHook(root, force: force, preferredCliBinary: "nook-portable-cli");
            if (jsonOut) Console.WriteLine(JsonSerializer.Serialize(hookRes, PrettyJson));
            else if (hookRes.Installed) Console.WriteLine(hookRes.Message);
            else Console.Error.WriteLine($"error: {hookRes.Message}");
            return hookRes.Installed ? 0 : 1;
        }

        var report = staged
            ? RepoSecretGuard.ScanStagedGitFiles(root, suggestedFolder)
            : RepoSecretGuard.ScanPath(root, suggestedFolder);

        if (jsonOut)
        {
            Console.WriteLine(JsonSerializer.Serialize(report, PrettyJson));
        }
        else if (!report.HasLeaks)
        {
            Console.WriteLine($"nook guard ({report.Mode}): clean — 0 leaks across {report.ScannedFileCount} file(s).");
        }
        else
        {
            Console.Error.WriteLine($"nook guard ({report.Mode}): BLOCKED — {report.Findings.Count} potential secret leak(s) in {report.ScannedFileCount} file(s):");
            foreach (var f in report.Findings)
            {
                Console.Error.WriteLine($"  • {f.FilePath}:{f.LineNumber} [{f.RuleId}] {f.RedactedPreview}  -> store in nook://{f.SuggestedFolder}/{f.SuggestedKey}");
            }
        }

        return report.HasLeaks ? 2 : 0;
    }

    private static int RunMcpCommand(List<string> args, PortableWorkspace workspace, string vaultPath, bool useDefaultVault, string? keyfilePath)
    {
        List<string>? cliFolders = null;
        var configJson = false;
        var optIn = false;

        for (var i = 0; i < args.Count;)
        {
            switch (args[i])
            {
                case "--allow-folders":
                    if (i + 1 >= args.Count) { Console.Error.WriteLine("error: --allow-folders requires a comma-separated list"); return 2; }
                    cliFolders = ParseCsvList(args[i + 1]);
                    i += 2;
                    break;
                case "--config-json": configJson = true; i++; break;
                case "--opt-in": optIn = true; i++; break;
                default:
                    Console.Error.WriteLine($"error: unknown mcp option '{args[i]}'");
                    return 2;
            }
        }

        var settings = workspace.CreateSettingsStore().Load();
        var effectiveFolders = cliFolders is { Count: > 0 } ? cliFolders : settings.Integrations.AllowedMcpFolders;

        if (configJson)
        {
            Console.WriteLine(BlindMcpServer.BuildClientConfigJson("nook-portable-cli.exe", effectiveFolders, useDefaultVault ? null : vaultPath));
            return 0;
        }

        if (!settings.Integrations.AllowMcpServer && !optIn)
        {
            Console.Error.WriteLine("error: MCP server is disabled by default (opt-in). Enable in Nook Portable -> Tools -> Integrations & Bridges, or pass --opt-in.");
            return 1;
        }

        var doc = UnlockPortableVault(vaultPath, keyfilePath);
        if (doc is null) return 1;

        var server = new BlindMcpServer(doc, new McpServerOptions(
            AllowedFolders: effectiveFolders,
            IntegrationSettings: settings.Integrations,
            WorkspaceRoot: Directory.GetCurrentDirectory()));

        server.RunStdioLoop(Console.In, Console.Out);
        return 0;
    }

    private static int RunProxyCommand(List<string> args, PortableWorkspace workspace, string vaultPath, string? keyfilePath, bool jsonOut)
    {
        var port = 0;
        var ttlSeconds = 900;
        var allowNoteHosts = false;
        var optIn = false;
        var hosts = new List<string>();
        List<string>? allowFolders = null;

        for (var i = 0; i < args.Count;)
        {
            switch (args[i])
            {
                case "--port":
                    if (i + 1 >= args.Count || !int.TryParse(args[i + 1], out port) || port < 0 || port > 65535)
                    {
                        Console.Error.WriteLine("error: --port requires a valid TCP port (0-65535)");
                        return 2;
                    }
                    i += 2;
                    break;
                case "--ttl":
                    if (i + 1 >= args.Count || !int.TryParse(args[i + 1], out ttlSeconds) || ttlSeconds < 10 || ttlSeconds > 86_400)
                    {
                        Console.Error.WriteLine("error: --ttl requires seconds between 10 and 86400");
                        return 2;
                    }
                    i += 2;
                    break;
                case "--allow-host":
                    if (i + 1 >= args.Count) { Console.Error.WriteLine("error: --allow-host requires a hostname"); return 2; }
                    hosts.AddRange(ParseCsvList(args[i + 1]));
                    i += 2;
                    break;
                case "--allow-note-hosts": allowNoteHosts = true; i++; break;
                case "--allow-folders":
                    if (i + 1 >= args.Count) { Console.Error.WriteLine("error: --allow-folders requires a comma-separated list"); return 2; }
                    allowFolders = ParseCsvList(args[i + 1]);
                    i += 2;
                    break;
                case "--opt-in": optIn = true; i++; break;
                default:
                    Console.Error.WriteLine($"error: unknown proxy option '{args[i]}'");
                    return 2;
            }
        }

        var settings = workspace.CreateSettingsStore().Load();
        if (!settings.Integrations.AllowCredentialProxy && !optIn)
        {
            Console.Error.WriteLine("error: Credential proxy is disabled by default (opt-in). Enable in Nook Portable -> Tools -> Integrations & Bridges, or pass --opt-in.");
            return 1;
        }

        var combinedHosts = hosts.Concat(settings.Integrations.PinnedProxyHosts)
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (combinedHosts.Count == 0 && !allowNoteHosts)
        {
            Console.Error.WriteLine("error: proxy requires explicit host pinning (--allow-host <host> or --allow-note-hosts).");
            return 2;
        }

        var doc = UnlockPortableVault(vaultPath, keyfilePath);
        if (doc is null) return 1;

        var token = HostPinnedCredentialProxy.GenerateProxyToken();
        var expiresAt = DateTimeOffset.UtcNow.AddSeconds(ttlSeconds);
        var policy = new ProxyPolicy(
            Token: token,
            ExpiresAt: expiresAt,
            AllowedHosts: combinedHosts,
            AllowNoteEndpointHosts: allowNoteHosts,
            AllowLoopbackHttp: true,
            AllowedFolders: allowFolders);

        using var cts = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; cts.Cancel(); };
        Console.CancelKeyPress += handler;
        try
        {
            using var serverHolder = new AsyncDisposableSyncAdapter(new HostPinnedCredentialProxyServer(doc, policy, port));
            serverHolder.Server.Start();

            if (jsonOut)
            {
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    url = serverHolder.Server.BaseUrl,
                    tokenHeader = HostPinnedCredentialProxy.TokenHeaderName,
                    token,
                    expiresAt,
                    allowedHosts = combinedHosts,
                    allowNoteHosts
                }, PrettyJson));
            }
            else
            {
                Console.WriteLine($"Nook Portable Host-Pinned Blind Credential Proxy listening on {serverHolder.Server.BaseUrl}");
                Console.WriteLine($"  Header:  {HostPinnedCredentialProxy.TokenHeaderName}: {token}");
                Console.WriteLine($"  Target:  {HostPinnedCredentialProxy.TargetUrlHeaderName}: https://<pinned-host>/...");
                Console.WriteLine($"  Pinned:  {(combinedHosts.Count > 0 ? string.Join(", ", combinedHosts) : "(note URL/Endpoint hosts only)")}");
                Console.WriteLine($"  Expires: {expiresAt.ToLocalTime():T} ({ttlSeconds}s TTL) — press Ctrl+C to stop");
            }
            Console.Out.Flush();

            var wait = expiresAt - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                try { Task.Delay(wait, cts.Token).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { }
            }
            return 0;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    private static int RunCloudCommand(List<string> args, PortableWorkspace workspace, string vaultPath, string? keyfilePath, bool jsonOut, bool readOnly)
    {
        if (args.Count == 0)
        {
            Console.Error.WriteLine("usage: nook-portable-cli cloud <list|add|remove|diff|push> ...");
            return 2;
        }

        var settingsStore = workspace.CreateSettingsStore();
        var settings = settingsStore.Load();
        var action = args[0].ToLowerInvariant();
        var rest = args.Skip(1).ToList();

        switch (action)
        {
            case "list":
            {
                var targets = settings.Integrations.CloudTargets;
                if (jsonOut) Console.WriteLine(JsonSerializer.Serialize(targets, PrettyJson));
                else if (targets.Count == 0) Console.WriteLine("No cloud bridge targets configured.");
                else
                {
                    foreach (var t in targets)
                    {
                        var prodTag = CloudSecretBridge.IsProductionStage(t.Stage, t.ProviderEnvironment) ? " [PROD]" : "";
                        Console.WriteLine($"  • {t.Name} ({t.Provider.DisplayName()}) folder='{t.VaultFolder}' stage='{t.Stage}'{prodTag} tracked={t.LastPushedFingerprints.Count}");
                    }
                }
                return 0;
            }

            case "add":
            {
                if (readOnly) { Console.Error.WriteLine("error: --readonly blocks saving cloud bridge targets."); return 2; }
                string? name = null;
                CloudProviderKind? provider = null;
                string? folder = null;
                var stage = "dev";
                var projectOrRepo = string.Empty;
                string? serviceOrWorker = null;
                string? providerEnv = null;
                string? cwd = null;

                for (var i = 0; i < rest.Count;)
                {
                    switch (rest[i])
                    {
                        case "--provider":
                            if (i + 1 >= rest.Count) { Console.Error.WriteLine("error: --provider requires cloudflare, github, or railway"); return 2; }
                            provider = CloudProviderKindExtensions.Parse(rest[i + 1]);
                            if (provider is null) { Console.Error.WriteLine($"error: unsupported provider '{rest[i + 1]}'"); return 2; }
                            i += 2;
                            break;
                        case "--folder":
                            if (i + 1 >= rest.Count) { Console.Error.WriteLine("error: --folder requires a vault folder name"); return 2; }
                            folder = rest[i + 1];
                            i += 2;
                            break;
                        case "--stage":
                            if (i + 1 >= rest.Count) { Console.Error.WriteLine("error: --stage requires a value"); return 2; }
                            stage = rest[i + 1];
                            i += 2;
                            break;
                        case "--project":
                        case "--repo":
                            if (i + 1 >= rest.Count) { Console.Error.WriteLine($"error: {rest[i]} requires a value"); return 2; }
                            projectOrRepo = rest[i + 1];
                            i += 2;
                            break;
                        case "--service":
                        case "--worker":
                            if (i + 1 >= rest.Count) { Console.Error.WriteLine($"error: {rest[i]} requires a value"); return 2; }
                            serviceOrWorker = rest[i + 1];
                            i += 2;
                            break;
                        case "--env":
                            if (i + 1 >= rest.Count) { Console.Error.WriteLine("error: --env requires a value"); return 2; }
                            providerEnv = rest[i + 1];
                            i += 2;
                            break;
                        case "--cwd":
                            if (i + 1 >= rest.Count) { Console.Error.WriteLine("error: --cwd requires a directory"); return 2; }
                            cwd = Path.GetFullPath(rest[i + 1]);
                            i += 2;
                            break;
                        default:
                            if (name is null && !rest[i].StartsWith('-')) { name = rest[i]; i++; }
                            else { Console.Error.WriteLine($"error: unknown cloud add option '{rest[i]}'"); return 2; }
                            break;
                    }
                }

                if (string.IsNullOrWhiteSpace(name) || provider is null || string.IsNullOrWhiteSpace(folder))
                {
                    Console.Error.WriteLine("usage: nook-portable-cli cloud add <name> --provider <cloudflare|github|railway> --folder <folder> [--stage <dev|staging|prod>]");
                    return 2;
                }

                settings.Integrations.CloudTargets.RemoveAll(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
                settings.Integrations.CloudTargets.Add(new CloudBridgeTarget
                {
                    Name = name.Trim(),
                    Provider = provider.Value,
                    VaultFolder = folder.Trim(),
                    Stage = stage.Trim(),
                    ProjectOrRepo = projectOrRepo.Trim(),
                    ServiceOrWorker = serviceOrWorker?.Trim(),
                    ProviderEnvironment = providerEnv?.Trim(),
                    WorkingDirectory = cwd
                });
                settingsStore.Save(settings);
                Console.WriteLine($"Saved portable cloud bridge target '{name.Trim()}' ({provider.Value.DisplayName()} <- folder '{folder.Trim()}').");
                return 0;
            }

            case "remove":
            {
                if (readOnly) { Console.Error.WriteLine("error: --readonly blocks modifying cloud bridge targets."); return 2; }
                if (rest.Count < 1) { Console.Error.WriteLine("usage: nook-portable-cli cloud remove <name>"); return 2; }
                var removed = settings.Integrations.CloudTargets.RemoveAll(t => string.Equals(t.Name, rest[0], StringComparison.OrdinalIgnoreCase));
                if (removed == 0) { Console.Error.WriteLine($"error: target '{rest[0]}' not found"); return 1; }
                settingsStore.Save(settings);
                Console.WriteLine($"Removed cloud bridge target '{rest[0]}'.");
                return 0;
            }

            case "diff":
            case "push":
            {
                string? targetName = null;
                var apply = false;
                string? confirmProd = null;
                var optIn = false;

                for (var i = 0; i < rest.Count;)
                {
                    switch (rest[i])
                    {
                        case "--apply": apply = true; i++; break;
                        case "--dry-run": apply = false; i++; break;
                        case "--opt-in": optIn = true; i++; break;
                        case "--confirm-prod":
                            if (i + 1 >= rest.Count) { Console.Error.WriteLine("error: --confirm-prod requires the exact target name"); return 2; }
                            confirmProd = rest[i + 1];
                            i += 2;
                            break;
                        default:
                            if (targetName is null && !rest[i].StartsWith('-')) { targetName = rest[i]; i++; }
                            else { Console.Error.WriteLine($"error: unknown cloud {action} option '{rest[i]}'"); return 2; }
                            break;
                    }
                }

                if (string.IsNullOrWhiteSpace(targetName))
                {
                    Console.Error.WriteLine($"usage: nook-portable-cli cloud {action} <target-name>{(action == "push" ? " [--apply] [--confirm-prod <target-name>]" : "")}");
                    return 2;
                }

                if (action == "push" && apply && readOnly)
                {
                    Console.Error.WriteLine("error: --readonly blocks pushing secrets to cloud providers (run without --apply for dry-run diff).");
                    return 2;
                }

                if (!settings.Integrations.AllowCloudBridges && !optIn)
                {
                    Console.Error.WriteLine("error: Cloud bridges are disabled by default (opt-in). Enable in Nook Portable -> Tools -> Integrations & Bridges, or pass --opt-in.");
                    return 1;
                }

                var target = settings.Integrations.CloudTargets.FirstOrDefault(t => string.Equals(t.Name, targetName, StringComparison.OrdinalIgnoreCase));
                if (target is null) { Console.Error.WriteLine($"error: cloud target '{targetName}' not found."); return 1; }

                if (action == "push" && apply)
                {
                    var pre = CloudSecretBridge.ValidatePushPreconditions(target, apply: true, confirmProd, isReadOnly: readOnly);
                    if (!pre.CanExecutePush) { Console.Error.WriteLine($"error: {pre.BlockingReason}"); return 2; }
                }

                var doc = UnlockPortableVault(vaultPath, keyfilePath);
                if (doc is null) return 1;
                var vars = VaultStore.ResolveEnvironment(target.VaultFolder, doc)?.Variables ?? new Dictionary<string, string>();

                try
                {
                    if (action == "diff")
                    {
                        var plan = CloudSecretBridge.RunDiffAsync(target, vars).GetAwaiter().GetResult();
                        PrintCloudDiffPlan(plan, jsonOut);
                        return 0;
                    }

                    var execRes = CloudSecretBridge.ExecutePushAsync(target, vars, apply: apply, confirmProdTarget: confirmProd, isReadOnly: readOnly).GetAwaiter().GetResult();
                    if (execRes.Succeeded && !execRes.WasDryRun && execRes.PushedKeyCount > 0 && !readOnly)
                    {
                        settingsStore.Save(settings);
                    }
                    if (jsonOut) Console.WriteLine(JsonSerializer.Serialize(execRes, PrettyJson));
                    else
                    {
                        PrintCloudDiffPlan(execRes.Plan, jsonOut: false);
                        Console.WriteLine($"\n{execRes.Message}");
                    }
                    return execRes.Succeeded ? 0 : 1;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"error: {ex.Message}");
                    return 1;
                }
            }

            default:
                Console.Error.WriteLine($"error: unknown cloud subcommand '{action}'");
                return 2;
        }
    }

    private static void PrintCloudDiffPlan(CloudDiffPlan plan, bool jsonOut)
    {
        if (jsonOut) { Console.WriteLine(JsonSerializer.Serialize(plan, PrettyJson)); return; }
        var prodBanner = plan.IsProductionStage ? " [PRODUCTION]" : string.Empty;
        Console.WriteLine($"Cloud Diff Plan: {plan.TargetName} ({plan.Provider.DisplayName()}, stage={plan.Stage}{prodBanner}) <- folder '{plan.VaultFolder}'");
        Console.WriteLine($"  Added: {plan.AddedCount} | Changed: {plan.ChangedCount} | Unchanged: {plan.UnchangedCount} | Remote Drift: {plan.RemoteDriftCount} | Remote Only: {plan.RemoteOnlyCount}");
        foreach (var item in plan.Items)
        {
            var fp = item.LocalFingerprintPrefix is not null ? $" sha256:{item.LocalFingerprintPrefix}" : "";
            Console.WriteLine($"  [{item.Kind}] {item.Key}{fp} — {item.Message}");
        }
    }

    private static List<string> ParseCsvList(string raw) =>
        raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private sealed class AsyncDisposableSyncAdapter(HostPinnedCredentialProxyServer server) : IDisposable
    {
        public HostPinnedCredentialProxyServer Server { get; } = server;
        public void Dispose() => Server.DisposeAsync().AsTask().GetAwaiter().GetResult();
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
              nook-portable-cli inject <template-file|-> [--out <path>] [--dry-run] [--allow-missing] [--allow-folders <a,b>]
              nook-portable-cli guard [--staged] [<path>] [--folder <name>] [--install-hook] [--force] [--json]
              nook-portable-cli mcp [--allow-folders <a,b>] [--config-json] [--opt-in]
              nook-portable-cli proxy [--allow-host <host>]... [--allow-note-hosts] [--port <port>] [--ttl <sec>] [--opt-in]
              nook-portable-cli cloud <list|add|remove|diff|push> ...
              nook-portable-cli import-dotenv <file> [--folder <name>]
              nook-portable-cli export-backup <output.nookbackup>
              nook-portable-cli doctor [--json]

            GLOBAL OPTIONS:
              --vault <path>      Target a specific vault.nook or .nookbackup
              --keyfile <path>    Supply 2FA keyfile for Keyfile-protected vaults (or env NOOK_KEYFILE)
              --no-agent          Bypass the unlocked NookPortable.exe local named-pipe bridge
              --readonly          Enforce read-only mode (blocks vault/settings writes, hooks, cloud pushes)
              --json              Output machine-readable JSON
            """);
    }
}
