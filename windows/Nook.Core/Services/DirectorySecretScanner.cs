using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Nook.Core.Models;

namespace Nook.Core.Services;

public sealed record DirectoryScanOptions(
    bool IncludeExampleTemplates = false,
    bool ScanCodeFilesForApiKeys = true,
    int MaxDepth = 8,
    int MaxFileSizeBytes = 512 * 1024,
    int MaxFilesToScan = 4_000);

public enum DirectoryScanHitKind
{
    DotEnv,
    Config,
    PrivateKey,
    ApiPattern
}

public static class DirectoryScanHitKindExtensions
{
    public static string DisplayName(this DirectoryScanHitKind kind) => kind switch
    {
        DirectoryScanHitKind.DotEnv => ".env",
        DirectoryScanHitKind.Config => "Config",
        DirectoryScanHitKind.PrivateKey => "Private Key",
        DirectoryScanHitKind.ApiPattern => "API / Key",
        _ => "Config"
    };
}

public sealed record DirectoryScanFileHit(
    string RelativePath,
    DirectoryScanHitKind Kind,
    int ExtractedCount);

public sealed record DirectoryScanResult(
    string RootPath,
    string FolderName,
    int ScannedFileCount,
    int SkippedDirectoriesCount,
    List<DirectoryScanFileHit> MatchedFiles,
    List<NoteItem> Notes,
    int TotalSecretCount,
    int PopulatedSecretCount,
    bool HitFileLimit);

/// <summary>
/// Recursively scans a directory tree for .env files, structured configs (JSON/JSONC/YAML/TOML/INI/XML/.netrc),
/// private keys, and high-confidence API tokens, organizing everything into a clean Nook folder.
/// </summary>
public static partial class DirectorySecretScanner
{
    private sealed record ExtractedItem(
        string? GroupHint,
        string Key,
        string Value,
        string SourcePath,
        DirectoryScanHitKind Kind,
        NoteCategory? CategoryHint,
        bool? ForceMasked,
        string? Comment);

    private sealed record TokenPattern(
        string Provider,
        string DefaultLabel,
        NoteCategory Category,
        Regex Regex);

    private static readonly HashSet<string> IgnoredDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".svn", ".hg", "node_modules", ".pnpm-store", ".yarn", "bower_components",
        ".build", "build", "dist", "out", "target", "bin", "obj", "vendor", "pods",
        ".venv", "venv", "__pycache__", ".pytest_cache", ".mypy_cache", ".ruff_cache",
        ".next", ".nuxt", ".turbo", ".cache", ".gradle", ".idea", ".vs", ".vscode-test",
        "deriveddata", "coverage", ".terraform", ".direnv", "nookdata", "carthage", ".nuget"
    };

    private static readonly HashSet<string> IgnoredBinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "png", "jpg", "jpeg", "gif", "webp", "svg", "ico", "icns", "bmp", "tiff",
        "pdf", "zip", "tar", "gz", "tgz", "bz2", "xz", "7z", "rar",
        "exe", "dll", "dylib", "so", "a", "o", "class", "jar", "war", "wasm",
        "sqlite", "sqlite3", "db", "lock", "nook", "nookbackup",
        "woff", "woff2", "ttf", "otf", "eot",
        "mp3", "mp4", "mov", "avi", "mkv", "wav", "flac",
        "dmg", "pkg", "msi", "pdb", "nupkg", "map", "pub"
    };

    private static readonly HashSet<string> IgnoredLockFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "package-lock.json", "yarn.lock", "pnpm-lock.yaml", "cargo.lock",
        "package.resolved", "composer.lock", "gemfile.lock", "poetry.lock", "bun.lockb"
    };

    private static readonly HashSet<string> ConfigExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "json", "jsonc", "yaml", "yml", "toml", "ini", "cfg", "conf",
        "properties", "tfvars", "config", "xml", "hcl"
    };

    private static readonly HashSet<string> CodeAndDocExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "ts", "tsx", "js", "jsx", "mjs", "cjs", "py", "swift", "cs", "go",
        "rb", "rs", "php", "java", "kt", "kts", "scala", "dart", "ex", "exs",
        "sh", "zsh", "bash", "fish", "ps1", "bat", "cmd",
        "md", "txt", "http", "rest", "sql", "dockerfile", "makefile"
    };

    private static readonly HashSet<string> PrivateKeyExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "pem", "key", "p8", "ppk", "asc"
    };

    private static readonly HashSet<string> PrivateKeyExactNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "id_rsa", "id_ed25519", "id_ecdsa", "id_dsa"
    };

    private static readonly string[] SensitiveKeyTokens =
    [
        "TOKEN", "SECRET", "PASSWORD", "PASSWD", "API_KEY", "APIKEY", "ACCESS_KEY",
        "PRIVATE_KEY", "AUTH_KEY", "AUTH_TOKEN", "CLIENT_SECRET", "SIGNING_KEY",
        "ENCRYPTION_KEY", "MASTER_KEY", "WEBHOOK", "BEARER", "CREDENTIAL",
        "CONNECTION_STRING", "CONNECTIONSTRING", "DATABASE_URL", "DB_PASS", "DSN",
        "APP_KEY", "JWT", "OAUTH", "SERVICE_KEY", "ANON_KEY", "AUTHTOKEN", "PASS"
    ];

    private static readonly string[] ContextKeyTokens =
    [
        "URL", "URI", "ENDPOINT", "HOST", "PORT", "REGION", "PROJECT_ID", "CLIENT_ID",
        "APP_ID", "ACCOUNT_ID", "USERNAME", "USER", "EMAIL", "HANDLE", "BUCKET",
        "DATABASE", "DB_NAME", "ORG", "TENANT", "ISSUER", "DOMAIN", "BASE_URL"
    ];

    private static readonly string[] PublicSuffixes =
    [
        "_URL", "_URI", "_HOST", "_PORT", "_HANDLE", "_USERNAME", "_EMAIL",
        "_URN", "_ID", "_REGION", "_ENV", "_USER", "_DOMAIN", "_ENDPOINT", "_BUCKET", "_NAME"
    ];

    private static readonly HashSet<string> PublicExactKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "URL", "URI", "HOST", "PORT", "USERNAME", "EMAIL", "HANDLE", "ID", "REGION", "ENV", "DOMAIN", "ENDPOINT"
    };

    private static readonly Dictionary<string, string> KnownServiceAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["OPENAI"] = "OpenAI",
        ["ANTHROPIC"] = "Anthropic",
        ["CLAUDE"] = "Anthropic",
        ["GEMINI"] = "Google / Gemini",
        ["GOOGLE"] = "Google / Gemini",
        ["GCP"] = "Google / Gemini",
        ["FIREBASE"] = "Firebase",
        ["STRIPE"] = "Stripe",
        ["AWS"] = "AWS",
        ["GITHUB"] = "GitHub",
        ["GH"] = "GitHub",
        ["CLOUDFLARE"] = "Cloudflare",
        ["CF"] = "Cloudflare",
        ["SUPABASE"] = "Supabase",
        ["SLACK"] = "Slack",
        ["DISCORD"] = "Discord",
        ["SENDGRID"] = "SendGrid",
        ["RESEND"] = "Resend",
        ["SMTP"] = "Email / SMTP",
        ["MAIL"] = "Email / SMTP",
        ["MAILGUN"] = "Email / SMTP",
        ["POSTMARK"] = "Email / SMTP",
        ["DATABASE"] = "Database",
        ["DB"] = "Database",
        ["POSTGRES"] = "Database",
        ["POSTGRESQL"] = "Database",
        ["PG"] = "Database",
        ["MYSQL"] = "Database",
        ["MONGO"] = "Database",
        ["MONGODB"] = "Database",
        ["REDIS"] = "Redis",
        ["TWILIO"] = "Twilio",
        ["SENTRY"] = "Sentry",
        ["DATADOG"] = "Datadog",
        ["DD"] = "Datadog",
        ["VERCEL"] = "Vercel",
        ["RAILWAY"] = "Railway",
        ["CLERK"] = "Clerk",
        ["AUTH0"] = "Auth0",
        ["JWT"] = "Auth / JWT",
        ["OAUTH"] = "OAuth",
        ["NEXTAUTH"] = "Auth / JWT",
        ["LINEAR"] = "Linear",
        ["GROQ"] = "Groq",
        ["HF"] = "Hugging Face",
        ["HUGGINGFACE"] = "Hugging Face",
        ["REPLICATE"] = "Replicate",
        ["PERPLEXITY"] = "Perplexity",
        ["PPLX"] = "Perplexity",
        ["DO"] = "DigitalOcean",
        ["DIGITALOCEAN"] = "DigitalOcean",
        ["NPM"] = "npm",
        ["PYPI"] = "PyPI",
        ["MASTODON"] = "Mastodon",
        ["BSKY"] = "Bluesky",
        ["REDDIT"] = "Reddit",
        ["THREADS"] = "Threads",
        ["LINKEDIN"] = "LinkedIn",
        ["IG"] = "Instagram",
        ["META"] = "Meta",
        ["FB"] = "Facebook",
        ["X"] = "X (Twitter)",
        ["TWITTER"] = "X (Twitter)",
        ["PAYPAL"] = "PayPal",
        ["TELEGRAM"] = "Telegram",
        ["SOCIALOPS"] = "Social Ops",
        ["SSH"] = "SSH"
    };

    private static readonly RegexOptions RxOpts = RegexOptions.Compiled | RegexOptions.CultureInvariant;

    private static readonly List<TokenPattern> TokenPatterns =
    [
        new("Anthropic", "ANTHROPIC_API_KEY", NoteCategory.ApiKey, new(@"sk-ant-[A-Za-z0-9_-]{20,}", RxOpts)),
        new("OpenAI", "OPENAI_API_KEY", NoteCategory.ApiKey, new(@"sk-(?:proj-|svcacct-)?[A-Za-z0-9_-]{24,}", RxOpts)),
        new("GitHub", "GITHUB_TOKEN", NoteCategory.ApiKey, new(@"(?:ghp|gho|ghu|ghs)_[A-Za-z0-9]{36}\b|github_pat_[A-Za-z0-9_]{22,}", RxOpts)),
        new("AWS", "AWS_ACCESS_KEY_ID", NoteCategory.ApiKey, new(@"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b", RxOpts)),
        new("Stripe", "STRIPE_KEY", NoteCategory.ApiKey, new(@"\b(?:sk_live|sk_test|rk_live|rk_test|whsec)_[A-Za-z0-9]{16,}\b", RxOpts)),
        new("Google / Gemini", "GOOGLE_API_KEY", NoteCategory.ApiKey, new(@"\bAIza[0-9A-Za-z_-]{35}\b", RxOpts)),
        new("Slack", "SLACK_TOKEN", NoteCategory.ApiKey, new(@"\bxox[baprs]-[0-9A-Za-z-]{10,}\b", RxOpts)),
        new("Slack", "SLACK_WEBHOOK_URL", NoteCategory.ApiKey, new(@"https://hooks\.slack\.com/services/[A-Za-z0-9/_-]{16,}", RxOpts)),
        new("Discord", "DISCORD_WEBHOOK_URL", NoteCategory.ApiKey, new(@"https://discord(?:app)?\.com/api/webhooks/[0-9]+/[A-Za-z0-9_-]{20,}", RxOpts)),
        new("SendGrid", "SENDGRID_API_KEY", NoteCategory.ApiKey, new(@"\bSG\.[A-Za-z0-9_-]{16,}\.[A-Za-z0-9_-]{16,}\b", RxOpts)),
        new("Resend", "RESEND_API_KEY", NoteCategory.ApiKey, new(@"\bre_[A-Za-z0-9_]{20,}\b", RxOpts)),
        new("Hugging Face", "HF_TOKEN", NoteCategory.ApiKey, new(@"\bhf_[A-Za-z0-9]{25,}\b", RxOpts)),
        new("Groq", "GROQ_API_KEY", NoteCategory.ApiKey, new(@"\bgsk_[A-Za-z0-9]{25,}\b", RxOpts)),
        new("Perplexity", "PERPLEXITY_API_KEY", NoteCategory.ApiKey, new(@"\bpplx-[A-Za-z0-9]{25,}\b", RxOpts)),
        new("Linear", "LINEAR_API_KEY", NoteCategory.ApiKey, new(@"\blin_api_[A-Za-z0-9]{25,}\b", RxOpts)),
        new("Replicate", "REPLICATE_API_TOKEN", NoteCategory.ApiKey, new(@"\br8_[A-Za-z0-9]{25,}\b", RxOpts)),
        new("Supabase", "SUPABASE_KEY", NoteCategory.ApiKey, new(@"\b(?:sbp_[A-Za-z0-9]{20,}|sb_secret_[A-Za-z0-9_-]{20,})\b", RxOpts)),
        new("npm", "NPM_TOKEN", NoteCategory.ApiKey, new(@"\bnpm_[A-Za-z0-9]{30,}\b", RxOpts)),
        new("PyPI", "PYPI_TOKEN", NoteCategory.ApiKey, new(@"\bpypi-AgEI[A-Za-z0-9_-]{20,}\b", RxOpts)),
        new("DigitalOcean", "DIGITALOCEAN_TOKEN", NoteCategory.ApiKey, new(@"\bdop_v1_[a-f0-9]{64}\b", RxOpts)),
        new("Database", "DATABASE_URL", NoteCategory.Server, new(@"\b(?:postgres|postgresql|mysql|mongodb(?:\+srv)?|redis|rediss|amqp|amqps)://[^:\s""'<>`]+:[^@\s""'<>`]+@[^\s""'<>`]+", RxOpts)),
        new("2FA (TOTP)", "TOTP_URI", NoteCategory.Secret, new(@"otpauth://totp/[^\s""'<>`]+", RxOpts))
    ];

    private static readonly Regex CodeAssignmentRegex = new(
        @"(?:export\s+|\$env:|set\s+|const\s+|let\s+|var\s+)?([A-Za-z_][A-Za-z0-9_]{2,56})\s*[:=]\s*[""']([^""'\r\n]{10,256})[""']",
        RxOpts);

    private static readonly Regex XmlKeyValueRegex = new(
        @"<add\s+[^>]*key\s*=\s*""([^""]+)""[^>]*value\s*=\s*""([^""]+)""[^>]*/?>",
        RxOpts | RegexOptions.IgnoreCase);

    private static readonly Regex XmlConnStringRegex = new(
        @"<add\s+[^>]*name\s*=\s*""([^""]+)""[^>]*connectionString\s*=\s*""([^""]+)""[^>]*/?>",
        RxOpts | RegexOptions.IgnoreCase);

    public static DirectoryScanResult Scan(
        string directoryPath,
        string? folderName = null,
        DirectoryScanOptions? options = null,
        DateTimeOffset? now = null)
    {
        options ??= new DirectoryScanOptions();
        var ts = now ?? DateTimeOffset.UtcNow;
        var rootPath = Path.GetFullPath(directoryPath);
        var defaultFolder = Path.GetFileName(rootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var cleanFolder = !string.IsNullOrWhiteSpace(folderName)
            ? folderName.Trim()
            : (string.IsNullOrWhiteSpace(defaultFolder) ? "Scanned Folder" : defaultFolder);

        if (!Directory.Exists(rootPath))
        {
            return new DirectoryScanResult(rootPath, cleanFolder, 0, 0, [], [], 0, 0, false);
        }

        var scannedFiles = 0;
        var skippedDirs = 0;
        var hitLimit = false;
        var allExtracted = new List<ExtractedItem>();
        var fileHits = new List<DirectoryScanFileHit>();

        void Walk(string currentDir, string relativePrefix, int depth)
        {
            if (depth > options.MaxDepth || hitLimit) return;

            IEnumerable<string> subDirs;
            IEnumerable<string> files;
            try
            {
                subDirs = Directory.EnumerateDirectories(currentDir).OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
                files = Directory.EnumerateFiles(currentDir).OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                return;
            }

            foreach (var filePath in files)
            {
                if (scannedFiles >= options.MaxFilesToScan)
                {
                    hitLimit = true;
                    return;
                }

                FileInfo info;
                try
                {
                    info = new FileInfo(filePath);
                    if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (info.Length == 0 || info.Length > options.MaxFileSizeBytes) continue;
                }
                catch
                {
                    continue;
                }

                var name = info.Name;
                var lowerName = name.ToLowerInvariant();
                if (IgnoredLockFileNames.Contains(lowerName)) continue;

                var ext = info.Extension.TrimStart('.').ToLowerInvariant();
                if (IgnoredBinaryExtensions.Contains(ext)) continue;
                if (lowerName.EndsWith(".min.js", StringComparison.Ordinal) || lowerName.EndsWith(".min.css", StringComparison.Ordinal)) continue;

                var isDotEnv = IsDotEnvFile(lowerName);
                var isExample = IsExampleTemplateFile(lowerName);
                if (isDotEnv && isExample && !options.IncludeExampleTemplates) continue;

                var isPrivKey = IsPrivateKeyCandidate(lowerName, ext);
                var isConfig = IsConfigFile(lowerName, ext);
                var isCodeOrDoc = CodeAndDocExtensions.Contains(ext) || lowerName is "dockerfile" or "makefile";

                if (!isDotEnv && !isPrivKey && !isConfig && !(options.ScanCodeFilesForApiKeys && isCodeOrDoc))
                {
                    continue;
                }

                scannedFiles++;
                var relPath = string.IsNullOrEmpty(relativePrefix) ? name : $"{relativePrefix}/{name}";

                byte[] bytes;
                try
                {
                    bytes = File.ReadAllBytes(filePath);
                }
                catch
                {
                    continue;
                }

                if (LooksBinary(bytes)) continue;
                var content = Encoding.UTF8.GetString(bytes);

                var fileItems = new List<ExtractedItem>();
                var primaryKind = DirectoryScanHitKind.ApiPattern;

                if (isDotEnv)
                {
                    primaryKind = DirectoryScanHitKind.DotEnv;
                    fileItems.AddRange(ExtractDotEnv(content, relPath, options.IncludeExampleTemplates));
                }
                else if (isPrivKey)
                {
                    if (ExtractPrivateKey(content, relPath) is { } keyItem)
                    {
                        primaryKind = DirectoryScanHitKind.PrivateKey;
                        fileItems.Add(keyItem);
                    }
                }
                else if (isConfig)
                {
                    primaryKind = DirectoryScanHitKind.Config;
                    fileItems.AddRange(ExtractConfigFile(content, lowerName, ext, relPath));
                }

                if (options.ScanCodeFilesForApiKeys && !isPrivKey)
                {
                    var existingVals = fileItems.Select(x => x.Value).ToHashSet(StringComparer.Ordinal);
                    var patternItems = ExtractPatternMatches(content, relPath, existingVals, isCodeFile: !isDotEnv && !isConfig);
                    if (patternItems.Count > 0)
                    {
                        if (fileItems.Count == 0) primaryKind = DirectoryScanHitKind.ApiPattern;
                        fileItems.AddRange(patternItems);
                    }
                }

                if (fileItems.Count > 0)
                {
                    allExtracted.AddRange(fileItems);
                    fileHits.Add(new DirectoryScanFileHit(relPath, primaryKind, fileItems.Count));
                }
            }

            foreach (var dirPath in subDirs)
            {
                if (hitLimit) return;
                try
                {
                    var di = new DirectoryInfo(dirPath);
                    if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (IgnoredDirectoryNames.Contains(di.Name))
                    {
                        skippedDirs++;
                        continue;
                    }
                    var relDir = string.IsNullOrEmpty(relativePrefix) ? di.Name : $"{relativePrefix}/{di.Name}";
                    Walk(dirPath, relDir, depth + 1);
                }
                catch
                {
                    // Skip unreadable directory safely
                }
            }
        }

        Walk(rootPath, string.Empty, 0);

        var organizedNotes = OrganizeIntoNotes(allExtracted, cleanFolder, ts);
        var allSecrets = organizedNotes.SelectMany(n => n.Secrets).ToList();
        var populatedCount = allSecrets.Count(s => !string.IsNullOrWhiteSpace(s.Value));

        return new DirectoryScanResult(
            rootPath,
            cleanFolder,
            scannedFiles,
            skippedDirs,
            fileHits,
            organizedNotes,
            allSecrets.Count,
            populatedCount,
            hitLimit);
    }

    // MARK: - File Heuristics

    private static bool IsDotEnvFile(string lowerName) =>
        lowerName == ".env" ||
        lowerName.StartsWith(".env.", StringComparison.Ordinal) ||
        lowerName.EndsWith(".env", StringComparison.Ordinal) ||
        lowerName is ".dev.vars" or ".flaskenv" or "env.local";

    private static bool IsExampleTemplateFile(string lowerName) =>
        lowerName.Contains(".example", StringComparison.Ordinal) ||
        lowerName.Contains(".sample", StringComparison.Ordinal) ||
        lowerName.Contains(".template", StringComparison.Ordinal) ||
        lowerName.Contains(".dist", StringComparison.Ordinal) ||
        lowerName.Contains(".default", StringComparison.Ordinal) ||
        lowerName.StartsWith("example.", StringComparison.Ordinal);

    private static bool IsPrivateKeyCandidate(string lowerName, string ext) =>
        !lowerName.EndsWith(".pub", StringComparison.Ordinal) &&
        (PrivateKeyExtensions.Contains(ext) || PrivateKeyExactNames.Contains(lowerName));

    private static bool IsConfigFile(string lowerName, string ext) =>
        ConfigExtensions.Contains(ext) ||
        lowerName is ".npmrc" or ".pypirc" or ".netrc" or "credentials" ||
        lowerName.EndsWith("credentials", StringComparison.Ordinal) ||
        lowerName.EndsWith(".secrets", StringComparison.Ordinal);

    private static bool LooksBinary(byte[] data)
    {
        var len = Math.Min(data.Length, 4096);
        for (var i = 0; i < len; i++)
        {
            if (data[i] == 0) return true;
        }
        return false;
    }

    // MARK: - Tier 1: .env Extraction

    private static List<ExtractedItem> ExtractDotEnv(string content, string relativePath, bool includeEmpty)
    {
        var results = new List<ExtractedItem>();
        var lines = content.Replace("\r\n", "\n").Split('\n');
        string? currentSection = null;

        foreach (var raw in lines)
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0) continue;

            if (trimmed.StartsWith('#'))
            {
                var body = trimmed.TrimStart('#').Trim();
                if (body.Contains("---", StringComparison.Ordinal) ||
                    body.Contains("===", StringComparison.Ordinal) ||
                    trimmed.StartsWith("##", StringComparison.Ordinal))
                {
                    var clean = body.Trim('-', '=', '*', ' ');
                    if (clean.Length > 0) currentSection = clean;
                }
                continue;
            }

            if (ParseEnvAssignment(trimmed) is not { } kv) continue;
            if (string.IsNullOrWhiteSpace(kv.Value) && !includeEmpty) continue;

            results.Add(new ExtractedItem(null, kv.Key, kv.Value, relativePath, DirectoryScanHitKind.DotEnv, null, null, currentSection));
        }

        return results;
    }

    private static (string Key, string Value)? ParseEnvAssignment(string line)
    {
        var working = line.Trim();
        if (working.StartsWith("export ", StringComparison.Ordinal))
        {
            working = working["export ".Length..].Trim();
        }
        var eq = working.IndexOf('=');
        if (eq <= 0) return null;
        var rawKey = working[..eq].Trim();
        if (!IsValidKeyName(rawKey)) return null;
        var rawVal = working[(eq + 1)..].Trim();
        return (rawKey, StripQuotesAndInlineComment(rawVal));
    }

    private static string StripQuotesAndInlineComment(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        if (raw[0] == '"')
        {
            var sb = new StringBuilder();
            var escaped = false;
            for (var i = 1; i < raw.Length; i++)
            {
                var ch = raw[i];
                if (escaped) { sb.Append(ch); escaped = false; }
                else if (ch == '\\') escaped = true;
                else if (ch == '"') return sb.ToString();
                else sb.Append(ch);
            }
            return raw.Trim('"');
        }
        if (raw[0] == '\'')
        {
            var close = raw.IndexOf('\'', 1);
            return close > 0 ? raw[1..close] : raw.Trim('\'');
        }
        var commentIdx = raw.IndexOf(" #", StringComparison.Ordinal);
        if (commentIdx < 0) commentIdx = raw.IndexOf("\t#", StringComparison.Ordinal);
        return commentIdx >= 0 ? raw[..commentIdx].Trim() : raw;
    }

    // MARK: - Tier 2: Private Keys

    private static ExtractedItem? ExtractPrivateKey(string content, string relativePath)
    {
        var trimmed = content.Trim();
        if (!(trimmed.Contains("-----BEGIN ", StringComparison.Ordinal) && trimmed.Contains("PRIVATE KEY-----", StringComparison.Ordinal)) &&
            !trimmed.Contains("PuTTY-User-Key-File", StringComparison.Ordinal))
        {
            return null;
        }
        var label = Path.GetFileName(relativePath);
        return new ExtractedItem("SSH & Private Keys", label, trimmed, relativePath, DirectoryScanHitKind.PrivateKey, NoteCategory.Secret, true, null);
    }

    // MARK: - Tier 3: Structured Configs

    private static List<ExtractedItem> ExtractConfigFile(string content, string lowerName, string ext, string relativePath)
    {
        if (ext is "json" or "jsonc") return ExtractJsonConfig(content, relativePath);
        if (lowerName == ".netrc") return ExtractNetrc(content, relativePath);
        if (ext is "xml" or "config") return ExtractXmlConfig(content, relativePath);
        return ExtractKeyValueConfig(content, lowerName, relativePath);
    }

    private static List<ExtractedItem> ExtractJsonConfig(string content, string relativePath)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(content, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
        }
        catch
        {
            return [];
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return [];
            var root = doc.RootElement;

            // Detect GCP / Firebase Service Account JSON
            if (root.TryGetProperty("type", out var typeProp) &&
                typeProp.ValueKind == JsonValueKind.String &&
                typeProp.GetString() == "service_account" &&
                root.TryGetProperty("private_key", out var pkProp) &&
                pkProp.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(pkProp.GetString()))
            {
                var project = root.TryGetProperty("project_id", out var projProp) && projProp.ValueKind == JsonValueKind.String
                    ? projProp.GetString() ?? "GCP"
                    : "GCP";
                var groupTitle = $"GCP Service Account ({project})";
                string[] fields = ["project_id", "client_email", "client_id", "private_key_id", "private_key", "token_uri"];
                var saItems = new List<ExtractedItem>();
                foreach (var field in fields)
                {
                    if (root.TryGetProperty(field, out var fProp) && fProp.ValueKind == JsonValueKind.String)
                    {
                        var val = fProp.GetString();
                        if (!string.IsNullOrEmpty(val))
                        {
                            saItems.Add(new ExtractedItem(
                                groupTitle,
                                field.ToUpperInvariant(),
                                val,
                                relativePath,
                                DirectoryScanHitKind.Config,
                                NoteCategory.ApiKey,
                                field is "private_key" or "private_key_id",
                                null));
                        }
                    }
                }
                return saItems;
            }

            var items = new List<ExtractedItem>();

            void WalkObj(JsonElement obj, List<string> path)
            {
                var localSecrets = new List<(string K, string V)>();
                var localContext = new List<(string K, string V)>();

                foreach (var prop in obj.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    if (prop.Value.ValueKind == JsonValueKind.Object)
                    {
                        WalkObj(prop.Value, [.. path, prop.Name]);
                        continue;
                    }
                    if (prop.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number)) continue;

                    var strVal = prop.Value.ValueKind == JsonValueKind.String
                        ? (prop.Value.GetString() ?? string.Empty).Trim()
                        : prop.Value.GetRawText().Trim();
                    if (string.IsNullOrEmpty(strVal) || IsPlaceholderValue(strVal)) continue;

                    var combinedKey = NormalizeConfigKey(path, prop.Name);
                    var matchesToken = MatchesAnyTokenPattern(strVal) is not null;
                    if (IsSensitiveKeyName(prop.Name) || IsSensitiveKeyName(combinedKey) || matchesToken)
                    {
                        localSecrets.Add((combinedKey, strVal));
                    }
                    else if (IsContextKeyName(prop.Name))
                    {
                        localContext.Add((combinedKey, strVal));
                    }
                }

                if (localSecrets.Count > 0)
                {
                    var sectionHint = path.Count > 0 ? KnownAliasOrCleanSection(path[^1]) : null;
                    foreach (var (k, v) in localContext)
                    {
                        items.Add(new ExtractedItem(sectionHint, k, v, relativePath, DirectoryScanHitKind.Config, null, false, null));
                    }
                    foreach (var (k, v) in localSecrets)
                    {
                        items.Add(new ExtractedItem(sectionHint, k, v, relativePath, DirectoryScanHitKind.Config, null, true, null));
                    }
                }
            }

            WalkObj(root, []);
            return items;
        }
    }

    private sealed class SectionBucket(string? name)
    {
        public string? Name { get; } = name;
        public List<(string K, string V)> Secrets { get; } = [];
        public List<(string K, string V)> Context { get; } = [];
    }

    private static List<ExtractedItem> ExtractKeyValueConfig(string content, string lowerName, string relativePath)
    {
        var lines = content.Replace("\r\n", "\n").Split('\n');
        var isExplicitSecretFile =
            lowerName.Contains("secret", StringComparison.Ordinal) ||
            lowerName.Contains("cred", StringComparison.Ordinal) ||
            lowerName is ".npmrc" or ".pypirc" or "credentials";

        var buckets = new List<SectionBucket> { new(null) };
        string? yamlParent = null;
        var inDockerEnvBlock = false;
        var dockerEnvIndent = 0;

        foreach (var raw in lines)
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#') || trimmed.StartsWith(';') || trimmed.StartsWith("//", StringComparison.Ordinal))
                continue;

            var indent = 0;
            while (indent < raw.Length && raw[indent] is ' ' or '\t') indent++;

            if (trimmed.StartsWith('[') && trimmed.EndsWith(']') && !trimmed.Contains('='))
            {
                var sec = trimmed[1..^1].Trim('[', ']', ' ', '"', '\'');
                if (sec.Length > 0)
                {
                    buckets.Add(new SectionBucket(sec));
                    yamlParent = null;
                    inDockerEnvBlock = false;
                }
                continue;
            }

            if (trimmed.EndsWith(':') && !trimmed.Contains('='))
            {
                var headerKey = trimmed[..^1].Trim();
                if (IsValidKeyName(headerKey))
                {
                    var lowerHeader = headerKey.ToLowerInvariant();
                    if (lowerHeader is "environment" or "env" or "vars")
                    {
                        inDockerEnvBlock = true;
                        dockerEnvIndent = indent;
                    }
                    else
                    {
                        inDockerEnvBlock = false;
                        if (indent == 0) buckets.Add(new SectionBucket(headerKey));
                        yamlParent = headerKey;
                    }
                    continue;
                }
            }

            if (inDockerEnvBlock && indent <= dockerEnvIndent && !trimmed.StartsWith('-'))
            {
                inDockerEnvBlock = false;
            }

            var candidate = trimmed.StartsWith("- ", StringComparison.Ordinal) ? trimmed[2..].Trim() : trimmed;
            if (ParseConfigKvLine(candidate) is not { } kv) continue;
            var cleanVal = kv.Value.Trim();
            if (cleanVal.Length == 0 || IsPlaceholderValue(cleanVal)) continue;

            var keyName = (yamlParent is not null && indent > 0 && !kv.Key.Contains('_') &&
                           !yamlParent.Contains("vars", StringComparison.OrdinalIgnoreCase) &&
                           !yamlParent.Contains("env", StringComparison.OrdinalIgnoreCase))
                ? NormalizeConfigKey([yamlParent], kv.Key)
                : kv.Key;

            var matchesToken = MatchesAnyTokenPattern(cleanVal) is not null;
            var lowerKey = kv.Key.ToLowerInvariant();
            var isSensitive = IsSensitiveKeyName(kv.Key) ||
                              IsSensitiveKeyName(keyName) ||
                              matchesToken ||
                              (isExplicitSecretFile && (lowerKey.Contains("auth") || lowerKey.Contains("key") || lowerKey.Contains("pass") || lowerKey.Contains("token")));

            var bucket = buckets[^1];
            if (isSensitive)
            {
                bucket.Secrets.Add((keyName, cleanVal));
            }
            else if (inDockerEnvBlock || IsContextKeyName(kv.Key))
            {
                bucket.Context.Add((keyName, cleanVal));
            }
        }

        var results = new List<ExtractedItem>();
        foreach (var b in buckets.Where(x => x.Secrets.Count > 0))
        {
            var hint = b.Name is not null ? KnownAliasOrCleanSection(b.Name) : null;
            foreach (var (k, v) in b.Context)
            {
                results.Add(new ExtractedItem(hint, k, v, relativePath, DirectoryScanHitKind.Config, null, false, b.Name));
            }
            foreach (var (k, v) in b.Secrets)
            {
                results.Add(new ExtractedItem(hint, k, v, relativePath, DirectoryScanHitKind.Config, null, true, b.Name));
            }
        }
        return results;
    }

    private static List<ExtractedItem> ExtractNetrc(string content, string relativePath)
    {
        var results = new List<ExtractedItem>();
        var tokens = content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string? machine = null;
        for (var i = 0; i < tokens.Length;)
        {
            var tok = tokens[i].ToLowerInvariant();
            if (tok == "machine" && i + 1 < tokens.Length)
            {
                machine = tokens[i + 1];
                i += 2;
            }
            else if (tok is "login" or "password" or "account" && i + 1 < tokens.Length)
            {
                var host = machine ?? "netrc";
                results.Add(new ExtractedItem(host, tok.ToUpperInvariant(), tokens[i + 1], relativePath, DirectoryScanHitKind.Config, NoteCategory.Login, tok == "password", $"Host: {host}"));
                i += 2;
            }
            else
            {
                i++;
            }
        }
        return results;
    }

    private static List<ExtractedItem> ExtractXmlConfig(string content, string relativePath)
    {
        var results = new List<ExtractedItem>();
        foreach (Match m in XmlKeyValueRegex.Matches(content))
        {
            var key = m.Groups[1].Value.Trim();
            var val = m.Groups[2].Value.Trim();
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(val) || IsPlaceholderValue(val)) continue;
            if (IsSensitiveKeyName(key) || MatchesAnyTokenPattern(val) is not null)
            {
                results.Add(new ExtractedItem(null, key, val, relativePath, DirectoryScanHitKind.Config, NoteCategory.ApiKey, true, null));
            }
        }
        foreach (Match m in XmlConnStringRegex.Matches(content))
        {
            var key = m.Groups[1].Value.Trim();
            var val = m.Groups[2].Value.Trim();
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(val) || IsPlaceholderValue(val)) continue;
            results.Add(new ExtractedItem("Database", key, val, relativePath, DirectoryScanHitKind.Config, NoteCategory.Server, true, null));
        }
        return results;
    }

    // MARK: - Tier 4: Pattern & Code Assignment Scanner

    private static List<ExtractedItem> ExtractPatternMatches(
        string content,
        string relativePath,
        HashSet<string> existingValues,
        bool isCodeFile)
    {
        var results = new List<ExtractedItem>();
        var seen = new HashSet<string>(existingValues, StringComparer.Ordinal);

        foreach (var pat in TokenPatterns)
        {
            foreach (Match m in pat.Regex.Matches(content))
            {
                var raw = m.Value.Trim('.', ',', ';', ')', ']', '}', '\'', '"');
                if (raw.Length == 0 || !seen.Add(raw) || IsPlaceholderValue(raw)) continue;
                results.Add(new ExtractedItem(pat.Provider, pat.DefaultLabel, raw, relativePath, DirectoryScanHitKind.ApiPattern, pat.Category, true, null));
            }
        }

        if (isCodeFile)
        {
            foreach (Match m in CodeAssignmentRegex.Matches(content))
            {
                var key = m.Groups[1].Value.Trim();
                var val = m.Groups[2].Value.Trim();
                if (!IsSensitiveKeyName(key) || !LooksLikeRealSecretLiteral(val) || !seen.Add(val)) continue;
                results.Add(new ExtractedItem(null, key, val, relativePath, DirectoryScanHitKind.ApiPattern, NoteCategory.ApiKey, true, null));
            }
        }

        return results;
    }

    // MARK: - Grouping into Organized Nook Folder Notes

    private sealed class GroupAccumulator(string title)
    {
        public string Title { get; } = title;
        public List<string> Sources { get; } = [];
        public HashSet<string> SourceSet { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(string Label, string Value, bool Masked, string Source)> Entries { get; } = [];
        public List<NoteCategory> CategoryHints { get; } = [];
    }

    private static List<NoteItem> OrganizeIntoNotes(List<ExtractedItem> items, string folderName, DateTimeOffset now)
    {
        if (items.Count == 0) return [];

        var prefixCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items.Where(x => x.GroupHint is null))
        {
            var pfx = ExtractPrefix(item.Key);
            prefixCounts[pfx] = prefixCounts.GetValueOrDefault(pfx) + 1;
        }

        var groups = new Dictionary<string, GroupAccumulator>(StringComparer.OrdinalIgnoreCase);
        var groupOrder = new List<string>();

        foreach (var item in items)
        {
            var title = ResolveGroupTitle(item, prefixCounts);
            if (!groups.TryGetValue(title, out var acc))
            {
                acc = new GroupAccumulator(title);
                groups[title] = acc;
                groupOrder.Add(title);
            }

            if (acc.SourceSet.Add(item.SourcePath)) acc.Sources.Add(item.SourcePath);
            if (item.CategoryHint is { } hint) acc.CategoryHints.Add(hint);

            if (acc.Entries.Any(e => e.Value == item.Value &&
                (string.Equals(e.Label, item.Key, StringComparison.OrdinalIgnoreCase) || item.Kind == DirectoryScanHitKind.ApiPattern)))
            {
                continue;
            }

            var finalLabel = item.Key;
            if (acc.Entries.Any(e => string.Equals(e.Label, finalLabel, StringComparison.OrdinalIgnoreCase)))
            {
                var fileName = Path.GetFileName(item.SourcePath);
                var candidate = $"{item.Key} ({fileName})";
                finalLabel = acc.Entries.Any(e => string.Equals(e.Label, candidate, StringComparison.OrdinalIgnoreCase))
                    ? $"{item.Key} ({item.SourcePath})"
                    : candidate;
            }

            var masked = item.ForceMasked ?? ShouldMask(item.Key, item.Value);
            acc.Entries.Add((finalLabel, item.Value, masked, item.SourcePath));
        }

        var sortedTitles = groupOrder
            .OrderByDescending(t => groups[t].Entries.Any(e => !string.IsNullOrWhiteSpace(e.Value)))
            .ThenByDescending(t => groups[t].Entries.Count(e => !string.IsNullOrWhiteSpace(e.Value)))
            .ThenBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var notes = new List<NoteItem>();
        for (var i = 0; i < sortedTitles.Count; i++)
        {
            var acc = groups[sortedTitles[i]];
            if (acc.Entries.Count == 0) continue;

            var stamp = now.AddSeconds(-i);
            var bodyLines = new List<string> { "Extracted from:" };
            foreach (var src in acc.Sources.Take(12)) bodyLines.Add($"• {src}");
            if (acc.Sources.Count > 12) bodyLines.Add($"• +{acc.Sources.Count - 12} more files");

            notes.Add(new NoteItem
            {
                Title = acc.Title,
                Folder = folderName,
                Mode = NoteMode.Basic,
                Category = InferCategory(acc.Entries, acc.CategoryHints),
                Body = string.Join("\n", bodyLines),
                Secrets = acc.Entries.Select(e => new SecretEntry
                {
                    Label = e.Label,
                    Value = e.Value,
                    IsMaskedByDefault = e.Masked
                }).ToList(),
                IsPinned = false,
                CreatedAt = stamp,
                UpdatedAt = stamp
            });
        }

        return notes;
    }

    private static string ResolveGroupTitle(ExtractedItem item, Dictionary<string, int> prefixCounts)
    {
        if (!string.IsNullOrWhiteSpace(item.GroupHint)) return item.GroupHint;

        var prefix = ExtractPrefix(item.Key);
        if (KnownServiceAliases.TryGetValue(prefix, out var alias)) return alias;

        var parts = item.Key.ToUpperInvariant().Split('_', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && KnownServiceAliases.TryGetValue(parts[1], out var alias2)) return alias2;
        if (parts.Length >= 3 && KnownServiceAliases.TryGetValue(parts[2], out var alias3)) return alias3;

        string[] genericPrefixes = ["APP", "NEXT", "VITE", "REACT", "PUBLIC", "LOCAL", "DEV", "PROD", "NODE", "SERVER", "PORT"];
        if (prefix.Length >= 2 && prefixCounts.GetValueOrDefault(prefix) >= 2 && !genericPrefixes.Contains(prefix))
        {
            return char.ToUpperInvariant(prefix[0]) + prefix[1..].ToLowerInvariant();
        }

        var fileName = Path.GetFileName(item.SourcePath);
        var dirName = Path.GetDirectoryName(item.SourcePath.Replace('/', Path.DirectorySeparatorChar));
        var parentDir = string.IsNullOrEmpty(dirName) ? string.Empty : Path.GetFileName(dirName);
        if (!string.IsNullOrEmpty(parentDir) && parentDir != ".")
        {
            var pretty = char.ToUpperInvariant(parentDir[0]) + parentDir[1..];
            return $"{pretty} ({fileName})";
        }
        return $"App Config ({fileName})";
    }

    // MARK: - Helpers

    private static (string Key, string Value)? ParseConfigKvLine(string line)
    {
        var eq = line.IndexOf('=');
        if (eq > 0 && !line[..eq].Contains(':'))
        {
            var rawKey = line[..eq].Trim();
            if (IsValidConfigKey(rawKey))
            {
                return (rawKey, StripQuotesAndInlineComment(line[(eq + 1)..].Trim()));
            }
        }
        var colon = line.IndexOf(':');
        if (colon > 0)
        {
            var rawKey = line[..colon].Trim();
            var after = line[(colon + 1)..].Trim();
            if (IsValidConfigKey(rawKey) && after.Length > 0 && !after.StartsWith("//", StringComparison.Ordinal))
            {
                return (rawKey, StripQuotesAndInlineComment(after));
            }
        }
        return null;
    }

    private static bool IsValidKeyName(string key) =>
        key.Length is > 0 and <= 80 &&
        key.All(ch => char.IsLetterOrDigit(ch) || ch is '_' or '.' or '-');

    private static bool IsValidConfigKey(string key) =>
        key.Length is > 0 and <= 96 &&
        key.All(ch => char.IsLetterOrDigit(ch) || ch is '_' or '.' or '-' or ':' or '/');

    private static string NormalizeConfigKey(List<string> path, string leaf)
    {
        var all = path.Where(p => !string.IsNullOrEmpty(p)).Append(leaf).ToList();
        if (all.Count <= 1) return leaf;
        var tail = string.Join("_", all.TakeLast(2));
        return tail.Replace('-', '_').Replace(' ', '_');
    }

    private static string? KnownAliasOrCleanSection(string raw)
    {
        var cleaned = raw.Trim();
        if (cleaned.Length == 0) return null;
        if (KnownServiceAliases.TryGetValue(cleaned, out var alias)) return alias;
        var upper = cleaned.ToUpperInvariant();
        if (upper is "ENV" or "VARS" or "SECRETS" or "CONFIG" or "SETTINGS" or "APPSETTINGS" or "DEFAULT" or "ENVIRONMENT" or "SERVICES")
            return null;
        return char.ToUpperInvariant(cleaned[0]) + cleaned[1..];
    }

    private static string ExtractPrefix(string key)
    {
        var upper = key.ToUpperInvariant();
        var us = upper.IndexOf('_');
        return us > 0 ? upper[..us] : upper;
    }

    private static bool IsSensitiveKeyName(string key)
    {
        var upper = key.ToUpperInvariant();
        if (upper.EndsWith("_PATH", StringComparison.Ordinal) ||
            upper.EndsWith("_FILE", StringComparison.Ordinal) ||
            upper.EndsWith("_DIR", StringComparison.Ordinal) ||
            upper.EndsWith("_COUNT", StringComparison.Ordinal))
        {
            return false;
        }
        return SensitiveKeyTokens.Any(tok => upper.Contains(tok, StringComparison.Ordinal));
    }

    private static bool IsContextKeyName(string key)
    {
        var upper = key.ToUpperInvariant();
        return ContextKeyTokens.Any(tok => upper == tok || upper.EndsWith($"_{tok}", StringComparison.Ordinal));
    }

    private static bool ShouldMask(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (MatchesAnyTokenPattern(value) is not null) return true;
        var upper = key.ToUpperInvariant();
        if (PublicSuffixes.Any(s => upper.EndsWith(s, StringComparison.Ordinal)) || PublicExactKeys.Contains(upper))
        {
            return value.Contains("://", StringComparison.Ordinal) && value.Contains('@');
        }
        return SensitiveKeyTokens.Any(t => upper.Contains(t, StringComparison.Ordinal)) ||
               upper.Contains("KEY", StringComparison.Ordinal) ||
               upper.Contains("AUTH", StringComparison.Ordinal);
    }

    private static TokenPattern? MatchesAnyTokenPattern(string value) =>
        TokenPatterns.FirstOrDefault(p => p.Regex.IsMatch(value));

    private static bool IsPlaceholderValue(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0) return true;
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

        string[] exact =
        [
            "your_api_key", "your-api-key", "your_token", "your-token", "your_secret",
            "changeme", "change_me", "replace_me", "replace-me", "placeholder",
            "insert_here", "example", "dummy", "todo", "fixme", "none", "null", "undefined", "false", "true"
        ];
        if (exact.Contains(lower)) return true;
        if (lower.StartsWith("your_", StringComparison.Ordinal) ||
            lower.StartsWith("your-", StringComparison.Ordinal) ||
            lower.StartsWith("replace_", StringComparison.Ordinal))
        {
            return true;
        }
        if (trimmed.All(c => c is 'x' or 'X' or '*' or '.' or '-')) return true;
        return false;
    }

    private static bool LooksLikeRealSecretLiteral(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length < 12 || IsPlaceholderValue(trimmed)) return false;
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

    private static NoteCategory InferCategory(
        List<(string Label, string Value, bool Masked, string Source)> entries,
        List<NoteCategory> hints)
    {
        if (hints.Contains(NoteCategory.Secret)) return NoteCategory.Secret;
        var keys = entries.Select(e => e.Label.ToUpperInvariant()).ToList();
        if (keys.Any(k => k.Contains("PASSWORD") || k.Contains("PASSWD") || k.Contains("USERNAME") || k.Contains("HANDLE")))
            return NoteCategory.Login;
        if (keys.Any(k => k.Contains("TOKEN") || k.Contains("SECRET") || k.Contains("KEY") || k.Contains("AUTH")))
            return NoteCategory.ApiKey;
        if (keys.Any(k => k.Contains("DATABASE") || k.Contains("HOST") || k.Contains("URL") || k.Contains("PORT")))
            return NoteCategory.Server;
        return hints.FirstOrDefault(NoteCategory.ApiKey);
    }
}
