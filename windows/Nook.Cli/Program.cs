using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Nook.Core.Models;
using Nook.Core.Security;
using Nook.Core.Services;
using Nook.Core.Storage;

namespace Nook.Cli;

internal static class Program
{
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    public static int Main(string[] args)
    {
        var rest = new List<string>();
        string? customVaultPath = null;
        string? keyfilePath = null;
        var jsonOut = false;

        for (var i = 0; i < args.Length;)
        {
            switch (args[i])
            {
                case "--vault":
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("error: --vault requires a file path"); return 2; }
                    customVaultPath = Path.GetFullPath(args[i + 1]);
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
                default:
                    rest.Add(args[i]);
                    i++;
                    break;
            }
        }

        if (rest.Count == 0) { PrintUsage(); return 0; }

        var sub = rest[0];
        switch (sub)
        {
            case "-v":
            case "--version":
            case "version":
                Console.WriteLine($"nook {AppSettings.AppVersion} (Windows / Cross-Platform CLI)");
                return 0;

            case "-h":
            case "--help":
            case "help":
                PrintUsage();
                return 0;

            case "folders":
            case "list":
            {
                var doc = UnlockVault(new VaultStore(customVaultPath), keyfilePath);
                if (doc is null) return 1;
                if (jsonOut)
                {
                    var folders = doc.Notes.Where(n => n.NormalizedFolder is not null)
                        .GroupBy(n => n.NormalizedFolder!, StringComparer.OrdinalIgnoreCase)
                        .Select(g => new { name = g.Key, notes = g.Count(), keys = g.Sum(x => x.EnvPairs().Count) }).ToList();
                    Console.WriteLine(JsonSerializer.Serialize(new { notes = doc.Notes.Count, quickLaunch = doc.QuickLaunchItems.Count, folders }, PrettyJson));
                }
                else PrintSummary(doc);
                return 0;
            }

            case "env":
            {
                if (rest.Count < 2 || rest[1] == "--")
                {
                    Console.Error.WriteLine("usage: nook env <folder-or-note> -- <command> [args...]");
                    return 2;
                }
                var target = rest[1];
                var cmdStart = 2;
                if (cmdStart < rest.Count && rest[cmdStart] == "--") cmdStart++;
                var cmdTokens = rest.Skip(cmdStart).ToList();
                if (cmdTokens.Count == 0)
                {
                    Console.Error.WriteLine($"error: missing command after '--'\nusage: nook env {target} -- <command> [args...]");
                    return 2;
                }
                var doc = UnlockVault(new VaultStore(customVaultPath), keyfilePath);
                if (doc is null) return 1;
                var resolved = VaultStore.ResolveEnvironment(target, doc);
                if (resolved is null) { Console.Error.WriteLine($"error: no folder or note named '{target}' found in Nook vault"); return 1; }
                return SpawnWithEnvironment(resolved, cmdTokens);
            }

            case "print-env":
            {
                if (rest.Count < 2) { Console.Error.WriteLine("usage: nook print-env <folder-or-note>"); return 2; }
                var doc = UnlockVault(new VaultStore(customVaultPath), keyfilePath);
                if (doc is null) return 1;
                var resolved = VaultStore.ResolveEnvironment(rest[1], doc);
                if (resolved is null) { Console.Error.WriteLine($"error: no folder or note named '{rest[1]}' found in Nook vault"); return 1; }
                if (jsonOut) Console.WriteLine(JsonSerializer.Serialize(resolved.Variables, PrettyJson));
                else foreach (var key in resolved.Variables.Keys.OrderBy(k => k, StringComparer.Ordinal)) Console.WriteLine($"{key}={resolved.Variables[key]}");
                return 0;
            }

            case "get":
            {
                if (rest.Count < 3) { Console.Error.WriteLine("usage: nook get <folder-or-note> <label>"); return 2; }
                var doc = UnlockVault(new VaultStore(customVaultPath), keyfilePath);
                if (doc is null) return 1;
                var match = doc.Notes
                    .Where(n => string.Equals(n.NormalizedFolder, rest[1], StringComparison.OrdinalIgnoreCase) || string.Equals(n.Title.Trim(), rest[1], StringComparison.OrdinalIgnoreCase))
                    .SelectMany(n => n.Secrets)
                    .FirstOrDefault(s => string.Equals(s.Label.Trim(), rest[2], StringComparison.OrdinalIgnoreCase) || s.Label.Contains(rest[2], StringComparison.OrdinalIgnoreCase));
                if (match is null) { Console.Error.WriteLine($"error: secret '{rest[2]}' not found in '{rest[1]}'"); return 1; }
                if (jsonOut) Console.WriteLine(JsonSerializer.Serialize(new { target = rest[1], label = match.Label, value = match.Value }, PrettyJson));
                else Console.WriteLine(match.Value);
                return 0;
            }

            case "totp":
            {
                if (rest.Count < 2) { Console.Error.WriteLine("usage: nook totp <folder-or-note> [label]"); return 2; }
                var doc = UnlockVault(new VaultStore(customVaultPath), keyfilePath);
                if (doc is null) return 1;
                var labelFilter = rest.Count >= 3 ? rest[2] : null;
                var entry = doc.Notes
                    .Where(n => string.Equals(n.NormalizedFolder, rest[1], StringComparison.OrdinalIgnoreCase) || string.Equals(n.Title.Trim(), rest[1], StringComparison.OrdinalIgnoreCase))
                    .SelectMany(n => n.Secrets)
                    .FirstOrDefault(s => (labelFilter is null || s.Label.Contains(labelFilter, StringComparison.OrdinalIgnoreCase)) && TotpGenerator.SnapshotFor(s) is not null);
                if (entry is null || TotpGenerator.SnapshotFor(entry) is not { } snap)
                {
                    Console.Error.WriteLine($"error: no TOTP seed found in '{rest[1]}'");
                    return 1;
                }
                if (jsonOut) Console.WriteLine(JsonSerializer.Serialize(new { label = entry.Label, code = snap.Code, secondsRemaining = snap.SecondsRemaining }, PrettyJson));
                else Console.WriteLine(snap.Code);
                return 0;
            }

            case "search":
            {
                if (rest.Count < 2) { Console.Error.WriteLine("usage: nook search <query>"); return 2; }
                var query = string.Join(" ", rest.Skip(1));
                var doc = UnlockVault(new VaultStore(customVaultPath), keyfilePath);
                if (doc is null) return 1;
                var hits = doc.Notes.Where(n => n.Matches(query)).ToList();
                if (jsonOut) Console.WriteLine(JsonSerializer.Serialize(hits.Select(n => new { n.Title, folder = n.NormalizedFolder, labels = n.Secrets.Select(s => s.Label).ToList() }), PrettyJson));
                else foreach (var n in hits) Console.WriteLine($"  • {(n.NormalizedFolder is not null ? $"[{n.NormalizedFolder}] " : "")}{n.Title}");
                return 0;
            }

            case "doctor":
            {
                var store = new VaultStore(customVaultPath);
                var unlocked = UnlockVaultForWrite(store, keyfilePath);
                if (unlocked is null) return 1;
                try
                {
                    var rep = VaultHealthAuditor.Audit(unlocked.Value.Document.Notes, unlocked.Value.Session?.Header ?? store.InspectCurrentHeader());
                    if (jsonOut) Console.WriteLine(JsonSerializer.Serialize(rep, PrettyJson));
                    else
                    {
                        Console.WriteLine($"Nook Security Health Score: {rep.Score}/100 ({rep.KdfSummary})");
                        foreach (var f in rep.Findings) Console.WriteLine($"  [{f.Severity}] {f.NoteTitle}: {f.Message}");
                    }
                    return 0;
                }
                finally { unlocked.Value.Session?.Dispose(); }
            }

            case "export-note":
                return RunExportNoteCommand(rest.Skip(1).ToList(), customVaultPath, keyfilePath);

            case "export-folder":
                return RunExportFolderCommand(rest.Skip(1).ToList(), customVaultPath, keyfilePath);

            case "import-vault":
                return RunImportVaultCommand(rest.Skip(1).ToList(), customVaultPath, keyfilePath);

            case "recovery-sheet":
                return RunRecoverySheetCommand(rest.Skip(1).ToList(), customVaultPath, keyfilePath);

            case "diff-env":
                return RunDiffEnvCommand(rest.Skip(1).ToList(), customVaultPath, keyfilePath);

            case "ssh-keygen":
                return RunSshKeygenCommand(rest.Skip(1).ToList(), customVaultPath, keyfilePath);

            case "jwt-inspect":
            {
                if (rest.Count < 2 || DevCryptoToolkit.InspectJwt(rest[1]) is not { } jwt)
                {
                    Console.Error.WriteLine("usage: nook jwt-inspect <jwt-token>");
                    return 2;
                }
                Console.WriteLine($"Algorithm: {jwt.Algorithm}  |  Status: {jwt.ExpirySummary()}");
                if (jwt.Issuer is not null) Console.WriteLine($"Issuer:    {jwt.Issuer}");
                if (jwt.Subject is not null) Console.WriteLine($"Subject:   {jwt.Subject}");
                Console.WriteLine($"\nPayload:\n{jwt.PayloadJson}");
                return 0;
            }

            case "scan":
                return RunScanCommand(rest.Skip(1).ToList(), customVaultPath, keyfilePath);

            default:
                Console.Error.WriteLine($"error: unknown command '{sub}'");
                PrintUsage();
                return 2;
        }
    }

    private static int RunExportNoteCommand(List<string> args, string? customVaultPath, string? keyfilePath)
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
            Console.Error.WriteLine("usage: nook export-note <note-title> [--format md|txt] [--out <path>] [--redact]");
            return 2;
        }

        var format = explicitFormat ?? (outPath is not null && outPath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
            ? NoteExportFormat.PlainText
            : NoteExportFormat.Markdown);

        var doc = UnlockVault(new VaultStore(customVaultPath), keyfilePath);
        if (doc is null) return 1;

        var note = doc.Notes.FirstOrDefault(n => string.Equals(n.Title.Trim(), noteQuery, StringComparison.OrdinalIgnoreCase))
            ?? doc.Notes.FirstOrDefault(n => n.Title.Contains(noteQuery, StringComparison.OrdinalIgnoreCase))
            ?? doc.Notes.FirstOrDefault(n => n.Matches(noteQuery));

        if (note is null)
        {
            Console.Error.WriteLine($"error: no note matching '{noteQuery}' found in Nook vault");
            return 1;
        }

        var rendered = NoteExporter.Render(note, format, redact);
        if (outPath is not null)
        {
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, rendered, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            Console.WriteLine($"Exported '{note.Title}' -> {outPath} ({format.DisplayName()}{(redact ? ", redacted" : "")})");
        }
        else
        {
            Console.Write(rendered);
        }
        return 0;
    }

    private static int RunExportFolderCommand(List<string> args, string? customVaultPath, string? keyfilePath)
    {
        string? folder = null;
        var fmt = FolderExportFormat.Markdown;
        string? outPath = null;
        var redact = false;
        for (var i = 0; i < args.Count;)
        {
            if (args[i] is "--format" or "-f" && i + 1 < args.Count)
            {
                fmt = args[i + 1].Trim().TrimStart('.').ToLowerInvariant() switch
                {
                    "txt" or "text" => FolderExportFormat.PlainText,
                    "env" or "dotenv" => FolderExportFormat.DotEnv,
                    _ => FolderExportFormat.Markdown
                };
                i += 2;
            }
            else if (args[i] is "--out" or "-o" && i + 1 < args.Count) { outPath = Path.GetFullPath(args[i + 1]); i += 2; }
            else if (args[i] == "--redact") { redact = true; i++; }
            else if (folder is null && !args[i].StartsWith('-')) { folder = args[i]; i++; }
            else i++;
        }
        if (string.IsNullOrWhiteSpace(folder)) { Console.Error.WriteLine("usage: nook export-folder <folder> [--format md|txt|env] [--out <path>] [--redact]"); return 2; }
        if (redact && fmt == FolderExportFormat.DotEnv) { Console.Error.WriteLine("Redacted dotenv exports are not supported; no file was exported."); return 2; }
        var doc = UnlockVault(new VaultStore(customVaultPath), keyfilePath);
        if (doc is null) return 1;
        var rendered = NoteExporter.RenderFolderBundle(doc.Notes, folder, fmt, redact);
        if (outPath is not null) { File.WriteAllText(outPath, rendered, new UTF8Encoding(false)); Console.WriteLine($"Exported folder '{folder}' -> {outPath}"); }
        else Console.Write(rendered);
        return 0;
    }

    private static int RunImportVaultCommand(List<string> args, string? customVaultPath, string? keyfilePath)
    {
        string? filePath = null; string? folder = null;
        for (var i = 0; i < args.Count;)
        {
            if (args[i] == "--folder" && i + 1 < args.Count) { folder = args[i + 1]; i += 2; }
            else if (filePath is null && !args[i].StartsWith('-')) { filePath = Path.GetFullPath(args[i]); i++; }
            else i++;
        }
        if (string.IsNullOrWhiteSpace(filePath)) { Console.Error.WriteLine("usage: nook import-vault <export-file> [--folder <name>]"); return 2; }
        var store = new VaultStore(customVaultPath);
        var unlocked = UnlockVaultForWrite(store, keyfilePath);
        if (unlocked is null) return 1;
        try
        {
            var res = VaultImporter.ImportFile(filePath, folder, unlocked.Value.Document.Notes);
            unlocked.Value.Document.Notes.InsertRange(0, res.Notes);
            store.Save(unlocked.Value.Document, unlocked.Value.Session);
            Console.WriteLine($"Imported {res.Notes.Count} card(s) from {res.DetectedFormat.DisplayName()} ({res.SkippedDuplicates} duplicate(s) skipped).");
            return 0;
        }
        finally { unlocked.Value.Session?.Dispose(); }
    }

    private static int RunRecoverySheetCommand(List<string> args, string? customVaultPath, string? keyfilePath)
    {
        string? outPath = null;
        for (var i = 0; i < args.Count;)
        {
            if (args[i] is "--out" or "-o" && i + 1 < args.Count) { outPath = Path.GetFullPath(args[i + 1]); i += 2; }
            else i++;
        }
        if (string.IsNullOrWhiteSpace(outPath)) { Console.Error.WriteLine("usage: nook recovery-sheet --out <path.html>"); return 2; }
        var store = new VaultStore(customVaultPath);
        var unlocked = UnlockVaultForWrite(store, keyfilePath);
        if (unlocked is null) return 1;
        try
        {
            var kfBytes = !string.IsNullOrWhiteSpace(keyfilePath) && File.Exists(keyfilePath) ? File.ReadAllBytes(keyfilePath) : null;
            var html = NoteExporter.RenderEmergencyRecoverySheetHtml(unlocked.Value.Document, unlocked.Value.Session?.Header ?? store.InspectCurrentHeader(), store.VaultPath, kfBytes, includeTotpQrCodes: true);
            File.WriteAllText(outPath, html, new UTF8Encoding(false));
            Console.WriteLine($"Saved Emergency Recovery Sheet -> {outPath}");
            return 0;
        }
        finally { unlocked.Value.Session?.Dispose(); }
    }

    private static int RunDiffEnvCommand(List<string> args, string? customVaultPath, string? keyfilePath)
    {
        if (args.Count < 2) { Console.Error.WriteLine("usage: nook diff-env <folder> <dotenv-file>"); return 2; }
        var doc = UnlockVault(new VaultStore(customVaultPath), keyfilePath);
        if (doc is null) return 1;
        var vaultVars = VaultStore.ResolveEnvironment(args[0], doc)?.Variables ?? new Dictionary<string, string>();
        var envPath = Path.GetFullPath(args[1]);
        var local = File.Exists(envPath) ? File.ReadAllText(envPath) : string.Empty;
        var rep = DotEnvDiffEngine.Diff(args[0], vaultVars, local);
        Console.WriteLine($"Diff '{args[0]}' vs {envPath} — Matching: {rep.MatchingCount}, Missing local: {rep.MissingInLocal.Count}, Changed: {rep.DifferentValues.Count}, Local only: {rep.MissingInVault.Count}");
        foreach (var d in rep.AllDrifts) Console.WriteLine($"  [{d.Status}] {d.Key}");
        return rep.TotalDriftCount == 0 ? 0 : 3;
    }

    private static int RunSshKeygenCommand(List<string> args, string? customVaultPath, string? keyfilePath)
    {
        var comment = "nook-vault"; string? saveFolder = null;
        for (var i = 0; i < args.Count;)
        {
            if (args[i] == "--comment" && i + 1 < args.Count) { comment = args[i + 1]; i += 2; }
            else if (args[i] == "--save" && i + 1 < args.Count) { saveFolder = args[i + 1]; i += 2; }
            else i++;
        }
        if (saveFolder is not null)
        {
            var store = new VaultStore(customVaultPath);
            var unlocked = UnlockVaultForWrite(store, keyfilePath);
            if (unlocked is null) return 1;
            try
            {
                var note = DevCryptoToolkit.MakeSshKeyNote($"SSH Key ({comment})", saveFolder, comment);
                unlocked.Value.Document.Notes.Insert(0, note);
                store.Save(unlocked.Value.Document, unlocked.Value.Session);
                Console.WriteLine($"Saved Ed25519 SSH key to folder '{saveFolder}'");
                Console.WriteLine($"Fingerprint: {note.Secrets[0].Value}");
                Console.WriteLine($"Public Key:  {note.Secrets[1].Value}");
                return 0;
            }
            finally { unlocked.Value.Session?.Dispose(); }
        }
        var kp = DevCryptoToolkit.GenerateEd25519SshKeypair(comment);
        Console.WriteLine($"Fingerprint: {kp.FingerprintSha256}");
        Console.WriteLine($"Public Key:  {kp.PublicKeyAuthorizedLine}");
        Console.WriteLine($"\n{kp.PrivateKeyOpenSshPem}");
        return 0;
    }

    private static int RunScanCommand(List<string> args, string? customVaultPath, string? keyfilePath)
    {
        if (args.Count == 0)
        {
            Console.Error.WriteLine("usage: nook scan <directory> [--folder <name>] [--include-examples] [--no-code] [--dry-run]");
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

        Console.WriteLine($"Scanned {result.ScannedFileCount} files in {result.RootPath} (skipped {result.SkippedDirectoriesCount} build/vendor dirs)");
        if (result.Notes.Count == 0) { Console.WriteLine("No keys, API tokens, or .env configs discovered."); return 0; }

        Console.WriteLine($"Found {result.PopulatedSecretCount} keys across {result.MatchedFiles.Count} files -> {result.Notes.Count} cards for folder '{result.FolderName}':");
        foreach (var note in result.Notes)
        {
            var labels = string.Join(", ", note.Secrets.Take(5).Select(s => s.Label));
            var more = note.Secrets.Count > 5 ? $" +{note.Secrets.Count - 5}" : string.Empty;
            Console.WriteLine($"  • {note.Title} [{note.Category.DisplayName()}] ({note.Secrets.Count} keys): {labels}{more}");
        }

        if (dryRun) { Console.WriteLine("\nDry run complete (vault not modified)."); return 0; }

        var store = new VaultStore(customVaultPath);
        var unlocked = UnlockVaultForWrite(store, keyfilePath);
        if (unlocked is null) return 1;

        try
        {
            unlocked.Value.Document.Notes.InsertRange(0, result.Notes);
            store.Save(unlocked.Value.Document, unlocked.Value.Session);
            Console.WriteLine($"\nLoaded {result.Notes.Count} organized cards into folder '{result.FolderName}' in {store.VaultPath}.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine($"error: failed to save vault: {ex.Message}"); return 1; }
        finally { unlocked.Value.Session?.Dispose(); }
    }

    private static (VaultDocument Document, VaultSessionKey? Session)? UnlockVaultForWrite(VaultStore store, string? keyfilePath)
    {
        if (!File.Exists(store.VaultPath))
        {
            Console.Error.WriteLine($"error: Nook vault not found at {store.VaultPath}");
            return null;
        }

        byte[] keyfileBytes = [];
        if (!string.IsNullOrWhiteSpace(keyfilePath) && File.Exists(keyfilePath)) keyfileBytes = File.ReadAllBytes(keyfilePath);
        else if (Environment.GetEnvironmentVariable("NOOK_KEYFILE") is { Length: > 0 } envKf && File.Exists(envKf)) keyfileBytes = File.ReadAllBytes(envKf);

        try
        {
            var mode = store.CurrentProtectionMode();
            if (mode == VaultProtectionMode.Keychain) return (store.LoadOrInitialize(), null);

            var password = ReadMasterPassword();
            if (string.IsNullOrEmpty(password)) { Console.Error.WriteLine("error: master password required to unlock Zero-Key vault"); return null; }

            var unlocked = store.UnlockWithPassphrase(password, keyfileBytes);
            return (unlocked.Document, unlocked.Session);
        }
        catch (Exception ex) { Console.Error.WriteLine($"error: {ex.Message}"); return null; }
    }

    private static VaultDocument? UnlockVault(VaultStore store, string? keyfilePath)
    {
        var unlocked = UnlockVaultForWrite(store, keyfilePath);
        if (unlocked is null) return null;
        unlocked.Value.Session?.Dispose();
        return unlocked.Value.Document;
    }

    private static string? ReadMasterPassword()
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

        Console.Error.Write("Nook Master Password: ");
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

    private static int SpawnWithEnvironment(ResolvedVaultEnvironment resolved, List<string> commandTokens)
    {
        var psi = new ProcessStartInfo { FileName = commandTokens[0], UseShellExecute = false };
        foreach (var arg in commandTokens.Skip(1)) psi.ArgumentList.Add(arg);
        psi.Environment.Remove("NOOK_MASTER_PASSWORD");
        psi.Environment.Remove("NOOK_MASTER_PASSWORD_FILE");
        foreach (var (k, v) in resolved.Variables) psi.Environment[k] = v;

        try
        {
            using var proc = Process.Start(psi);
            if (proc is null) return 127;
            proc.WaitForExit();
            return proc.ExitCode;
        }
        catch (Exception ex) { Console.Error.WriteLine($"error: failed to launch '{commandTokens[0]}': {ex.Message}"); return 127; }
    }

    private static void PrintSummary(VaultDocument doc)
    {
        Console.WriteLine($"Nook Vault ({doc.Notes.Count} notes, {doc.QuickLaunchItems.Count} quick-launch endpoints)");
        var folders = doc.Notes.Where(n => n.NormalizedFolder is not null).GroupBy(n => n.NormalizedFolder!, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToList();
        if (folders.Count > 0)
        {
            Console.WriteLine("\nFolders:");
            foreach (var g in folders) Console.WriteLine($"  • {g.Key}  ({g.Count()} notes, {g.Sum(n => n.EnvPairs().Count)} env keys)");
        }
        var unfiled = doc.Notes.Where(n => n.NormalizedFolder is null).ToList();
        if (unfiled.Count > 0)
        {
            Console.WriteLine("\nUnfiled Notes:");
            foreach (var n in unfiled) Console.WriteLine($"  • {n.Title}  ({n.EnvPairs().Count} keys)");
        }
    }

    private static void PrintUsage()
    {
        Console.WriteLine(
            $"""
            nook {AppSettings.AppVersion} — Zero-disk secret runner for Nook Vault (Windows)

            USAGE:
              nook folders [--json]
              nook env <folder-or-note> -- <command> [args...]
              nook print-env <folder-or-note> [--json]
              nook get <folder-or-note> <label> [--json]
              nook totp <folder-or-note> [label] [--json]
              nook search <query> [--json]
              nook export-note <note-title> [--format md|txt] [--out <path>] [--redact]
              nook export-folder <folder> [--format md|txt|env] [--out <path>] [--redact]
              nook import-vault <export-file> [--folder <name>]
              nook recovery-sheet --out <path.html>
              nook diff-env <folder> <dotenv-file>
              nook ssh-keygen [--comment <text>] [--save <folder>]
              nook jwt-inspect <jwt-token>
              nook scan <directory> [--folder <name>] [--include-examples] [--no-code] [--dry-run]
              nook doctor [--json]

            OPTIONS:
              --vault <path>    Use a custom vault.nook or .nookbackup file
              --keyfile <path>  Supply 2FA keyfile for Keyfile-protected vaults (or env NOOK_KEYFILE)
              --json            Output machine-readable JSON
              -v, --version     Show CLI version
              -h, --help        Show this help
            """);
    }
}
