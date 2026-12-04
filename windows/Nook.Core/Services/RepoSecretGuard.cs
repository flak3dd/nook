using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Nook.Core.Services;

public sealed record SecretLeakFinding(
    string FilePath,
    int LineNumber,
    string RuleId,
    string Provider,
    string RedactedPreview,
    string SuggestedFolder,
    string SuggestedKey);

public sealed record SecretGuardReport(
    string RootPath,
    string Mode,
    int ScannedFileCount,
    List<SecretLeakFinding> Findings)
{
    public bool HasLeaks => Findings.Count > 0;
}

public sealed record PreCommitHookInstallResult(
    bool Installed,
    bool RefusedExistingNonNookHook,
    string HookPath,
    string Message);

/// <summary>
/// Pre-commit and repository secret leak guard. Scans staged git files or arbitrary paths/directories
/// and emits ONLY redacted previews (e.g. <c>sk_live_••••9a2f</c>) — never plaintext secret values.
/// </summary>
public static class RepoSecretGuard
{
    public const string HookMarker = "# nook-secret-guard-hook";
    private const int MaxFileSizeBytes = 512 * 1024;
    private const int MaxFilesToScan = 4_000;

    private sealed record LeakRule(string RuleId, string Provider, string DefaultKey, Regex Regex);

    private static readonly RegexOptions RxOpts = RegexOptions.Compiled | RegexOptions.CultureInvariant;

    private static readonly List<LeakRule> TokenRules =
    [
        new("anthropic-api-key", "Anthropic", "ANTHROPIC_API_KEY", new(@"sk-ant-[A-Za-z0-9_-]{20,}", RxOpts)),
        new("openai-api-key", "OpenAI", "OPENAI_API_KEY", new(@"sk-(?:proj-|svcacct-)?[A-Za-z0-9_-]{24,}", RxOpts)),
        new("github-token", "GitHub", "GITHUB_TOKEN", new(@"(?:ghp|gho|ghu|ghs)_[A-Za-z0-9]{36}\b|github_pat_[A-Za-z0-9_]{22,}", RxOpts)),
        new("aws-access-key", "AWS", "AWS_ACCESS_KEY_ID", new(@"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b", RxOpts)),
        new("stripe-key", "Stripe", "STRIPE_SECRET_KEY", new(@"\b(?:sk_live|sk_test|rk_live|rk_test|whsec)_[A-Za-z0-9]{16,}\b", RxOpts)),
        new("google-api-key", "Google / Gemini", "GOOGLE_API_KEY", new(@"\bAIza[0-9A-Za-z_-]{35}\b", RxOpts)),
        new("slack-token", "Slack", "SLACK_TOKEN", new(@"\bxox[baprs]-[0-9A-Za-z-]{10,}\b", RxOpts)),
        new("slack-webhook", "Slack", "SLACK_WEBHOOK_URL", new(@"https://hooks\.slack\.com/services/[A-Za-z0-9/_-]{16,}", RxOpts)),
        new("discord-webhook", "Discord", "DISCORD_WEBHOOK_URL", new(@"https://discord(?:app)?\.com/api/webhooks/[0-9]+/[A-Za-z0-9_-]{20,}", RxOpts)),
        new("sendgrid-api-key", "SendGrid", "SENDGRID_API_KEY", new(@"\bSG\.[A-Za-z0-9_-]{16,}\.[A-Za-z0-9_-]{16,}\b", RxOpts)),
        new("resend-api-key", "Resend", "RESEND_API_KEY", new(@"\bre_[A-Za-z0-9_]{20,}\b", RxOpts)),
        new("huggingface-token", "Hugging Face", "HF_TOKEN", new(@"\bhf_[A-Za-z0-9]{25,}\b", RxOpts)),
        new("groq-api-key", "Groq", "GROQ_API_KEY", new(@"\bgsk_[A-Za-z0-9]{25,}\b", RxOpts)),
        new("perplexity-api-key", "Perplexity", "PERPLEXITY_API_KEY", new(@"\bpplx-[A-Za-z0-9]{25,}\b", RxOpts)),
        new("linear-api-key", "Linear", "LINEAR_API_KEY", new(@"\blin_api_[A-Za-z0-9]{25,}\b", RxOpts)),
        new("replicate-token", "Replicate", "REPLICATE_API_TOKEN", new(@"\br8_[A-Za-z0-9]{25,}\b", RxOpts)),
        new("supabase-secret", "Supabase", "SUPABASE_KEY", new(@"\b(?:sbp_[A-Za-z0-9]{20,}|sb_secret_[A-Za-z0-9_-]{20,})\b", RxOpts)),
        new("npm-token", "npm", "NPM_TOKEN", new(@"\bnpm_[A-Za-z0-9]{30,}\b", RxOpts)),
        new("pypi-token", "PyPI", "PYPI_TOKEN", new(@"\bpypi-AgEI[A-Za-z0-9_-]{20,}\b", RxOpts)),
        new("digitalocean-token", "DigitalOcean", "DIGITALOCEAN_TOKEN", new(@"\bdop_v1_[a-f0-9]{64}\b", RxOpts)),
        new("database-uri-credentials", "Database", "DATABASE_URL", new(@"\b(?:postgres|postgresql|mysql|mongodb(?:\+srv)?|redis|rediss|amqp|amqps)://[^:\s""'<>`]+:[^@\s""'<>`]+@[^\s""'<>`]+", RxOpts)),
        new("totp-seed-uri", "2FA (TOTP)", "TOTP_URI", new(@"otpauth://totp/[^\s""'<>`]+", RxOpts))
    ];

    private static readonly Regex PemPrivateKeyRegex = new(
        @"-----BEGIN (?:RSA |EC |DSA |OPENSSH |PGP |ENCRYPTED )?PRIVATE KEY-----|PuTTY-User-Key-File-\d+:",
        RxOpts);

    private static readonly Regex JwtRegex = new(
        @"\beyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{16,}\b",
        RxOpts);

    private static readonly Regex AssignmentRegex = new(
        @"(?:export\s+|\$env:|set\s+|const\s+|let\s+|var\s+)?[""']?([A-Za-z_][A-Za-z0-9_]{2,64})[""']?\s*[:=]\s*[""']?([^""'\r\n#;,}\]]{12,256})[""']?",
        RxOpts);

    private static readonly string[] SensitiveKeyTokens =
    [
        "TOKEN", "SECRET", "PASSWORD", "PASSWD", "API_KEY", "APIKEY", "ACCESS_KEY",
        "PRIVATE_KEY", "AUTH_KEY", "AUTH_TOKEN", "CLIENT_SECRET", "SIGNING_KEY",
        "ENCRYPTION_KEY", "MASTER_KEY", "WEBHOOK", "BEARER", "CREDENTIAL",
        "DATABASE_URL", "CONNECTION_STRING", "SERVICE_KEY", "ANON_KEY", "CF_API_TOKEN"
    ];

    private static readonly HashSet<string> IgnoredDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".svn", ".hg", "node_modules", ".pnpm-store", ".yarn", "bower_components",
        ".build", "build", "dist", "out", "target", "bin", "obj", "vendor", "pods",
        ".venv", "venv", "__pycache__", ".pytest_cache", ".mypy_cache", ".ruff_cache",
        ".next", ".nuxt", ".turbo", ".cache", ".gradle", ".idea", ".vs", "coverage",
        ".terraform", ".direnv", "nookdata", ".nuget"
    };

    private static readonly HashSet<string> IgnoredBinaryExts = new(StringComparer.OrdinalIgnoreCase)
    {
        "png", "jpg", "jpeg", "gif", "webp", "svg", "ico", "icns", "bmp", "tiff",
        "pdf", "zip", "tar", "gz", "tgz", "bz2", "xz", "7z", "rar",
        "exe", "dll", "dylib", "so", "a", "o", "class", "jar", "war", "wasm",
        "sqlite", "sqlite3", "db", "lock", "nook", "nookbackup", "nookkey",
        "woff", "woff2", "ttf", "otf", "eot", "mp3", "mp4", "mov", "avi", "mkv",
        "dmg", "pkg", "msi", "pdb", "nupkg", "map", "pub"
    };

    private static readonly HashSet<string> IgnoredLockNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "package-lock.json", "yarn.lock", "pnpm-lock.yaml", "cargo.lock",
        "package.resolved", "composer.lock", "gemfile.lock", "poetry.lock", "bun.lockb"
    };

    private static readonly HashSet<string> KnownDocExampleValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "AKIAIOSFODNN7EXAMPLE",
        "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY"
    };

    public static string RedactSecret(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "••••••••";
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("-----BEGIN ", StringComparison.Ordinal))
        {
            var endIdx = trimmed.IndexOf("PRIVATE KEY-----", StringComparison.Ordinal);
            return endIdx >= 0 ? "-----BEGIN••••PRIVATE KEY-----" : "-----BEGIN••••KEY-----";
        }

        if (trimmed.Length <= 8) return "••••••••";
        if (trimmed.Length < 14) return $"{trimmed[..2]}••••{trimmed[^2..]}";

        var prefixLen = Math.Min(8, trimmed.Length - 8);
        return $"{trimmed[..prefixLen]}••••{trimmed[^4..]}";
    }

    public static SecretGuardReport ScanPath(string targetPath, string? suggestedFolder = null)
    {
        var fullPath = Path.GetFullPath(targetPath);
        if (File.Exists(fullPath))
        {
            var parent = Path.GetDirectoryName(fullPath) ?? fullPath;
            var folder = ResolveFolderName(parent, suggestedFolder);
            return ScanFiles(parent, [fullPath], folder);
        }

        if (!Directory.Exists(fullPath))
        {
            return new SecretGuardReport(fullPath, "path", 0, []);
        }

        var files = new List<string>();
        CollectCandidateFiles(fullPath, files, depth: 0);
        var cleanFolder = ResolveFolderName(fullPath, suggestedFolder);
        return ScanFiles(fullPath, files, cleanFolder);
    }

    public static SecretGuardReport ScanFiles(
        string rootPath,
        IEnumerable<string> filePaths,
        string? suggestedFolder = null)
    {
        var fullRoot = Path.GetFullPath(rootPath);
        var cleanFolder = ResolveFolderName(fullRoot, suggestedFolder);
        var findings = new List<SecretLeakFinding>();
        var scannedCount = 0;

        foreach (var rawPath in filePaths)
        {
            if (scannedCount >= MaxFilesToScan) break;
            var fullFile = Path.IsPathRooted(rawPath) ? rawPath : Path.Combine(fullRoot, rawPath);
            if (!File.Exists(fullFile)) continue;

            FileInfo info;
            try
            {
                info = new FileInfo(fullFile);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (info.Length == 0 || info.Length > MaxFileSizeBytes) continue;
            }
            catch
            {
                continue;
            }

            if (ShouldSkipFileName(info.Name, info.Extension)) continue;

            byte[] bytes;
            try { bytes = File.ReadAllBytes(fullFile); }
            catch { continue; }

            if (LooksBinary(bytes)) continue;

            scannedCount++;
            var relPath = Path.GetRelativePath(fullRoot, fullFile).Replace('\\', '/');
            var content = Encoding.UTF8.GetString(bytes);
            findings.AddRange(ScanContent(relPath, content, cleanFolder));
        }

        return new SecretGuardReport(fullRoot, "path", scannedCount, findings);
    }

    public static SecretGuardReport ScanStagedGitFiles(string repoRoot, string? suggestedFolder = null)
    {
        var fullRoot = Path.GetFullPath(repoRoot);
        var cleanFolder = ResolveFolderName(fullRoot, suggestedFolder);
        var findings = new List<SecretLeakFinding>();
        var scannedCount = 0;

        var listOut = RunGit(fullRoot, ["diff", "--cached", "--name-only", "--diff-filter=ACMR"]);
        if (listOut is null)
        {
            return new SecretGuardReport(fullRoot, "staged", 0, []);
        }

        var stagedPaths = listOut
            .Replace("\r\n", "\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var relPath in stagedPaths)
        {
            if (scannedCount >= MaxFilesToScan) break;
            var fileName = Path.GetFileName(relPath);
            var ext = Path.GetExtension(relPath);
            if (ShouldSkipFileName(fileName, ext)) continue;

            var blobBytes = RunGitBytes(fullRoot, ["show", $":{relPath}"]);
            if (blobBytes is null || blobBytes.Length == 0 || blobBytes.Length > MaxFileSizeBytes) continue;
            if (LooksBinary(blobBytes)) continue;

            scannedCount++;
            var content = Encoding.UTF8.GetString(blobBytes);
            findings.AddRange(ScanContent(relPath.Replace('\\', '/'), content, cleanFolder));
        }

        return new SecretGuardReport(fullRoot, "staged", scannedCount, findings);
    }

    public static List<SecretLeakFinding> ScanContent(string relativePath, string content, string suggestedFolder)
    {
        var findings = new List<SecretLeakFinding>();
        if (string.IsNullOrEmpty(content)) return findings;

        var fileName = Path.GetFileName(relativePath).ToLowerInvariant();
        var isExampleFile = IsExampleFileName(fileName);
        var lines = content.Replace("\r\n", "\n").Split('\n');
        var dedup = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < lines.Length; i++)
        {
            var lineNum = i + 1;
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.Contains("nook-guard:ignore", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.Contains("nook://", StringComparison.OrdinalIgnoreCase)) continue;

            // 1. PEM Private Key headers
            var pemMatch = PemPrivateKeyRegex.Match(line);
            if (pemMatch.Success)
            {
                var sig = $"{lineNum}:pem-private-key:{pemMatch.Value}";
                if (dedup.Add(sig))
                {
                    findings.Add(new SecretLeakFinding(
                        relativePath,
                        lineNum,
                        "pem-private-key",
                        "Private Key",
                        RedactSecret(pemMatch.Value),
                        suggestedFolder,
                        "PRIVATE_KEY"));
                }
                continue;
            }

            var lineMatchedRaw = new HashSet<string>(StringComparer.Ordinal);

            // 2. High-confidence provider token patterns
            foreach (var rule in TokenRules)
            {
                foreach (Match match in rule.Regex.Matches(line))
                {
                    var raw = match.Value.Trim('.', ',', ';', ')', ']', '}', '\'', '"');
                    if (raw.Length == 0 || IsPlaceholderOrExample(raw)) continue;
                    lineMatchedRaw.Add(raw);

                    var sig = $"{lineNum}:{rule.RuleId}:{raw}";
                    if (!dedup.Add(sig)) continue;

                    findings.Add(new SecretLeakFinding(
                        relativePath,
                        lineNum,
                        rule.RuleId,
                        rule.Provider,
                        RedactSecret(raw),
                        suggestedFolder,
                        rule.DefaultKey));
                }
            }

            // 3. JWT tokens
            foreach (Match match in JwtRegex.Matches(line))
            {
                var raw = match.Value;
                if (IsPlaceholderOrExample(raw) || lineMatchedRaw.Contains(raw)) continue;
                if (!LooksLikeValidJwtStructure(raw)) continue;
                lineMatchedRaw.Add(raw);

                var sig = $"{lineNum}:jwt-token:{raw}";
                if (!dedup.Add(sig)) continue;

                findings.Add(new SecretLeakFinding(
                    relativePath,
                    lineNum,
                    "jwt-token",
                    "JWT",
                    RedactSecret(raw),
                    suggestedFolder,
                    "JWT_TOKEN"));
            }

            // 4. Sensitive assignments (skip example templates unless matched by explicit provider token above)
            if (!isExampleFile)
            {
                foreach (Match match in AssignmentRegex.Matches(line))
                {
                    var key = match.Groups[1].Value.Trim();
                    var val = match.Groups[2].Value.Trim().Trim('"', '\'', ',', ';');
                    if (lineMatchedRaw.Contains(val)) continue;
                    if (!IsSensitiveKeyName(key) || IsPlaceholderOrExample(val) || !LooksLikeRealSecretLiteral(val)) continue;

                    var sig = $"{lineNum}:sensitive-assignment:{key}:{val}";
                    if (!dedup.Add(sig)) continue;

                    findings.Add(new SecretLeakFinding(
                        relativePath,
                        lineNum,
                        "sensitive-assignment",
                        "Secret",
                        RedactSecret(val),
                        suggestedFolder,
                        key.ToUpperInvariant()));
                }
            }
        }

        return findings;
    }

    public static PreCommitHookInstallResult InstallPreCommitHook(
        string repoRoot,
        bool force = false,
        string preferredCliBinary = "nook")
    {
        var fullRoot = Path.GetFullPath(repoRoot);
        var gitDir = ResolveGitDirectory(fullRoot);
        if (gitDir is null)
        {
            return new PreCommitHookInstallResult(
                Installed: false,
                RefusedExistingNonNookHook: false,
                HookPath: Path.Combine(fullRoot, ".git", "hooks", "pre-commit"),
                Message: $"No .git repository found at '{fullRoot}'.");
        }

        var hooksDir = Path.Combine(gitDir, "hooks");
        var hookPath = Path.Combine(hooksDir, "pre-commit");

        if (File.Exists(hookPath))
        {
            var existing = File.ReadAllText(hookPath);
            var isNookManaged = existing.Contains(HookMarker, StringComparison.Ordinal);
            if (!isNookManaged && !force)
            {
                return new PreCommitHookInstallResult(
                    Installed: false,
                    RefusedExistingNonNookHook: true,
                    HookPath: hookPath,
                    Message: $"Refusing to overwrite existing non-Nook pre-commit hook at '{hookPath}'. Re-run with --force to replace it.");
            }
        }

        Directory.CreateDirectory(hooksDir);
        var safeBin = string.IsNullOrWhiteSpace(preferredCliBinary) ? "nook" : preferredCliBinary.Trim();
        var script = BuildPreCommitHookScript(safeBin);
        File.WriteAllText(hookPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        if (!OperatingSystem.IsWindows())
        {
            try
            {
                File.SetUnixFileMode(
                    hookPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }
            catch
            {
                // Best effort on non-POSIX filesystems
            }
        }

        return new PreCommitHookInstallResult(
            Installed: true,
            RefusedExistingNonNookHook: false,
            HookPath: hookPath,
            Message: $"Installed Nook pre-commit secret guard at '{hookPath}'.");
    }

    private static string BuildPreCommitHookScript(string preferredCliBinary)
    {
        var sb = new StringBuilder();
        sb.Append("#!/usr/bin/env sh\n");
        sb.Append(HookMarker).Append('\n');
        sb.Append("# Managed by Nook Vault — blocks commits containing leaked plaintext secrets.\n");
        if (!string.Equals(preferredCliBinary, "nook", StringComparison.Ordinal) &&
            !string.Equals(preferredCliBinary, "nook-cli", StringComparison.Ordinal))
        {
            sb.Append($"if command -v {preferredCliBinary} >/dev/null 2>&1; then\n");
            sb.Append($"  exec {preferredCliBinary} guard --staged\n");
            sb.Append("elif command -v nook >/dev/null 2>&1; then\n");
        }
        else
        {
            sb.Append("if command -v nook >/dev/null 2>&1; then\n");
        }
        sb.Append("  exec nook guard --staged\n");
        sb.Append("elif command -v nook-cli >/dev/null 2>&1; then\n");
        sb.Append("  exec nook-cli guard --staged\n");
        sb.Append("elif command -v nook-cli.exe >/dev/null 2>&1; then\n");
        sb.Append("  exec nook-cli.exe guard --staged\n");
        sb.Append("else\n");
        sb.Append("  echo \"nook guard: Nook CLI not found on PATH; skipping pre-commit scan.\" >&2\n");
        sb.Append("  exit 0\n");
        sb.Append("fi\n");
        return sb.ToString();
    }

    private static string? ResolveGitDirectory(string repoRoot)
    {
        var dotGit = Path.Combine(repoRoot, ".git");
        if (Directory.Exists(dotGit)) return dotGit;
        if (File.Exists(dotGit))
        {
            var text = File.ReadAllText(dotGit).Trim();
            if (text.StartsWith("gitdir:", StringComparison.OrdinalIgnoreCase))
            {
                var target = text["gitdir:".Length..].Trim();
                var resolved = Path.IsPathRooted(target) ? target : Path.GetFullPath(Path.Combine(repoRoot, target));
                if (Directory.Exists(resolved)) return resolved;
            }
        }
        return null;
    }

    private static void CollectCandidateFiles(string currentDir, List<string> files, int depth)
    {
        if (depth > 8 || files.Count >= MaxFilesToScan) return;

        IEnumerable<string> dirFiles;
        IEnumerable<string> subDirs;
        try
        {
            dirFiles = Directory.EnumerateFiles(currentDir).OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
            subDirs = Directory.EnumerateDirectories(currentDir).OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return;
        }

        foreach (var f in dirFiles)
        {
            if (files.Count >= MaxFilesToScan) return;
            files.Add(f);
        }

        foreach (var d in subDirs)
        {
            if (files.Count >= MaxFilesToScan) return;
            try
            {
                var di = new DirectoryInfo(d);
                if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (IgnoredDirs.Contains(di.Name)) continue;
                CollectCandidateFiles(d, files, depth + 1);
            }
            catch
            {
                // Skip unreadable directory
            }
        }
    }

    private static string ResolveFolderName(string rootPath, string? suggestedFolder)
    {
        if (!string.IsNullOrWhiteSpace(suggestedFolder)) return suggestedFolder.Trim();
        var dirName = Path.GetFileName(rootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return string.IsNullOrWhiteSpace(dirName) ? "Project" : dirName;
    }

    private static bool ShouldSkipFileName(string name, string extension)
    {
        var lower = name.ToLowerInvariant();
        if (IgnoredLockNames.Contains(lower)) return true;
        if (lower.EndsWith(".min.js", StringComparison.Ordinal) || lower.EndsWith(".min.css", StringComparison.Ordinal)) return true;
        var ext = extension.TrimStart('.').ToLowerInvariant();
        return IgnoredBinaryExts.Contains(ext);
    }

    private static bool IsExampleFileName(string lowerName) =>
        lowerName.Contains(".example", StringComparison.Ordinal) ||
        lowerName.Contains(".sample", StringComparison.Ordinal) ||
        lowerName.Contains(".template", StringComparison.Ordinal) ||
        lowerName.Contains(".dist", StringComparison.Ordinal) ||
        lowerName.StartsWith("example.", StringComparison.Ordinal);

    private static bool LooksBinary(byte[] data)
    {
        var len = Math.Min(data.Length, 4096);
        for (var i = 0; i < len; i++)
        {
            if (data[i] == 0) return true;
        }
        return false;
    }

    private static bool IsSensitiveKeyName(string key)
    {
        var upper = key.ToUpperInvariant();
        if (upper.EndsWith("_PATH", StringComparison.Ordinal) ||
            upper.EndsWith("_FILE", StringComparison.Ordinal) ||
            upper.EndsWith("_DIR", StringComparison.Ordinal) ||
            upper.EndsWith("_COUNT", StringComparison.Ordinal) ||
            upper.EndsWith("_EXAMPLE", StringComparison.Ordinal))
        {
            return false;
        }
        return SensitiveKeyTokens.Any(tok => upper.Contains(tok, StringComparison.Ordinal));
    }

    private static bool IsPlaceholderOrExample(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0) return true;
        if (KnownDocExampleValues.Contains(trimmed)) return true;

        var lower = trimmed.ToLowerInvariant();
        if ((trimmed.StartsWith("${", StringComparison.Ordinal) && trimmed.EndsWith('}')) ||
            (trimmed.StartsWith("{{", StringComparison.Ordinal) && trimmed.EndsWith("}}", StringComparison.Ordinal)) ||
            (trimmed.StartsWith('<') && trimmed.EndsWith('>')))
        {
            return true;
        }

        if (trimmed.StartsWith('$') && !trimmed.Contains(' ') && trimmed.Length < 40 &&
            trimmed[1..].All(c => char.IsLetterOrDigit(c) || c == '_'))
        {
            return true;
        }

        string[] placeholderMarkers =
        [
            "example", "placeholder", "changeme", "change_me", "replace_me", "replace-me",
            "your_api_key", "your-api-key", "your_token", "your-token", "your_secret",
            "dummy", "sample_key", "fake_key", "insert_here", "redact"
        ];
        if (placeholderMarkers.Any(m => lower.Contains(m, StringComparison.Ordinal))) return true;
        if (lower.StartsWith("your_", StringComparison.Ordinal) || lower.StartsWith("your-", StringComparison.Ordinal)) return true;

        // Repeated dummy characters like xxxxxxxxxxxxxxxx or 0000000000000000
        var core = trimmed.Contains('_') ? trimmed[(trimmed.LastIndexOf('_') + 1)..] : trimmed;
        if (core.Length >= 8 && core.Distinct().Count() <= 2) return true;
        if (trimmed.All(c => c is 'x' or 'X' or '*' or '.' or '-' or '•')) return true;

        return false;
    }

    private static bool LooksLikeRealSecretLiteral(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length < 12) return false;
        if (trimmed.Contains(' ') || trimmed.Contains('\t')) return false;
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed.Contains("webhook", StringComparison.OrdinalIgnoreCase) || trimmed.Contains('@');
        }
        var hasLetter = trimmed.Any(char.IsLetter);
        var hasDigitOrSym = trimmed.Any(c => char.IsDigit(c) || "-_./+!@#$%^&*".Contains(c));
        return hasLetter && hasDigitOrSym;
    }

    private static bool LooksLikeValidJwtStructure(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3) return false;
        return TryDecodeJsonObject(parts[0]) && TryDecodeJsonObject(parts[1]);
    }

    private static bool TryDecodeJsonObject(string base64Url)
    {
        try
        {
            var s = base64Url.Replace('-', '+').Replace('_', '/');
            switch (s.Length % 4)
            {
                case 2: s += "=="; break;
                case 3: s += "="; break;
            }
            var bytes = Convert.FromBase64String(s);
            using var doc = JsonDocument.Parse(bytes);
            return doc.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch
        {
            return false;
        }
    }

    private static string? RunGit(string workingDir, IReadOnlyList<string> args)
    {
        var bytes = RunGitBytes(workingDir, args);
        return bytes is null ? null : Encoding.UTF8.GetString(bytes);
    }

    private static byte[]? RunGitBytes(string workingDir, IReadOnlyList<string> args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "git",
                WorkingDirectory = workingDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.Environment.Remove("NOOK_MASTER_PASSWORD");
            psi.Environment.Remove("NOOK_MASTER_PASSWORD_FILE");
            foreach (var a in args) psi.ArgumentList.Add(a);

            using var proc = Process.Start(psi);
            if (proc is null) return null;

            using var ms = new MemoryStream();
            proc.StandardOutput.BaseStream.CopyTo(ms);
            if (!proc.WaitForExit(15_000))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return null;
            }
            return proc.ExitCode == 0 ? ms.ToArray() : null;
        }
        catch
        {
            return null;
        }
    }
}
