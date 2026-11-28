using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Nook.Core.Services;

namespace Nook.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter<NoteCategory>))]
public enum NoteCategory
{
    [JsonStringEnumMemberName("login")] Login,
    [JsonStringEnumMemberName("apiKey")] ApiKey,
    [JsonStringEnumMemberName("secret")] Secret,
    [JsonStringEnumMemberName("server")] Server,
    [JsonStringEnumMemberName("finance")] Finance,
    [JsonStringEnumMemberName("note")] Note
}

public static class NoteCategoryExtensions
{
    public static string DisplayName(this NoteCategory cat) => cat switch
    {
        NoteCategory.Login => "Login",
        NoteCategory.ApiKey => "API Key",
        NoteCategory.Secret => "Secret",
        NoteCategory.Server => "Server",
        NoteCategory.Finance => "Finance",
        NoteCategory.Note => "Note",
        _ => "Note"
    };
}

public sealed class SecretHistoryItem
{
    [JsonPropertyName("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [JsonPropertyName("value")]
    public string Value { get; set; } = string.Empty;

    [JsonPropertyName("rotatedAt")]
    [JsonConverter(typeof(AppleEpochDateJsonConverter))]
    public DateTimeOffset RotatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum SecretExpiryKind
{
    Expired,
    ExpiringSoon,
    Valid
}

public readonly record struct SecretExpiryState(SecretExpiryKind Kind, int Days)
{
    public bool IsUrgent => Kind is SecretExpiryKind.Expired or SecretExpiryKind.ExpiringSoon;

    public string BadgeLabel => Kind switch
    {
        SecretExpiryKind.Expired => Days <= 0 ? "Expired today" : $"Expired {Days}d ago",
        SecretExpiryKind.ExpiringSoon => Days == 0 ? "Expires today" : $"Expires in {Days}d",
        _ => $"Exp {Days}d"
    };
}

public sealed class SecretEntry
{
    [JsonPropertyName("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [JsonPropertyName("label")]
    public string Label { get; set; } = "Secret";

    [JsonPropertyName("value")]
    public string Value { get; set; } = string.Empty;

    [JsonPropertyName("isMaskedByDefault")]
    public bool IsMaskedByDefault { get; set; } = true;

    [JsonPropertyName("expiresAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(NullableAppleEpochDateJsonConverter))]
    public DateTimeOffset? ExpiresAt { get; set; }

    [JsonPropertyName("previousValues")]
    public List<SecretHistoryItem> PreviousValues { get; set; } = [];

    public SecretExpiryState? GetExpiryState(DateTimeOffset? now = null, int soonThresholdDays = 14)
    {
        if (ExpiresAt is null) return null;
        var current = now ?? DateTimeOffset.UtcNow;
        var seconds = (ExpiresAt.Value - current).TotalSeconds;
        if (seconds < 0)
        {
            var daysAgo = (int)(Math.Abs(seconds) / 86_400.0);
            return new SecretExpiryState(SecretExpiryKind.Expired, daysAgo);
        }
        var daysLeft = (int)Math.Ceiling(seconds / 86_400.0);
        return daysLeft <= soonThresholdDays
            ? new SecretExpiryState(SecretExpiryKind.ExpiringSoon, daysLeft)
            : new SecretExpiryState(SecretExpiryKind.Valid, daysLeft);
    }

    public void RecordRotation(string previousValue, DateTimeOffset? rotatedAt = null, int maxHistory = 5)
    {
        var trimmed = previousValue.Trim();
        if (string.IsNullOrEmpty(trimmed) || previousValue == Value) return;
        if (PreviousValues.Count > 0 && PreviousValues[0].Value == previousValue) return;

        PreviousValues.RemoveAll(x => x.Value == previousValue);
        PreviousValues.Insert(0, new SecretHistoryItem
        {
            Id = Guid.NewGuid(),
            Value = previousValue,
            RotatedAt = rotatedAt ?? DateTimeOffset.UtcNow
        });

        if (PreviousValues.Count > maxHistory)
        {
            PreviousValues.RemoveRange(maxHistory, PreviousValues.Count - maxHistory);
        }
    }

    public SecretEntry Clone() => new()
    {
        Id = Id,
        Label = Label,
        Value = Value,
        IsMaskedByDefault = IsMaskedByDefault,
        ExpiresAt = ExpiresAt,
        PreviousValues = PreviousValues.Select(p => new SecretHistoryItem
        {
            Id = p.Id,
            Value = p.Value,
            RotatedAt = p.RotatedAt
        }).ToList()
    };
}

public sealed class NoteAttachment
{
    public const int MaxSingleFileBytes = 5 * 1024 * 1024;

    [JsonPropertyName("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [JsonPropertyName("filename")]
    public string Filename { get; set; } = string.Empty;

    [JsonPropertyName("mimeType")]
    public string MimeType { get; set; } = "application/octet-stream";

    [JsonPropertyName("byteSize")]
    public int ByteSize { get; set; }

    [JsonPropertyName("dataBase64")]
    public string DataBase64 { get; set; } = string.Empty;

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;

    [JsonPropertyName("addedAt")]
    [JsonConverter(typeof(AppleEpochDateJsonConverter))]
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.UtcNow;

    public static NoteAttachment Create(string filename, byte[] data, DateTimeOffset? now = null)
    {
        if (data.Length > MaxSingleFileBytes)
        {
            throw new InvalidOperationException($"Attachment exceeds the {MaxSingleFileBytes / (1024 * 1024)} MB encrypted vault limit.");
        }
        var cleanName = Path.GetFileName(filename)?.Trim();
        if (string.IsNullOrWhiteSpace(cleanName)) cleanName = "attachment.bin";
        var sha = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        return new NoteAttachment
        {
            Id = Guid.NewGuid(),
            Filename = cleanName,
            MimeType = InferMimeType(cleanName),
            ByteSize = data.Length,
            DataBase64 = Convert.ToBase64String(data),
            Sha256 = sha,
            AddedAt = now ?? DateTimeOffset.UtcNow
        };
    }

    public byte[]? DecodedBytes()
    {
        try { return Convert.FromBase64String(DataBase64); }
        catch { return null; }
    }

    [JsonIgnore]
    public string FormattedSize => ByteSize >= 1024 * 1024
        ? $"{ByteSize / (1024.0 * 1024.0):0.0} MB"
        : ByteSize >= 1024
            ? $"{ByteSize / 1024.0:0.0} KB"
            : $"{ByteSize} B";

    public static string InferMimeType(string filename) => Path.GetExtension(filename).ToLowerInvariant() switch
    {
        ".pem" or ".crt" or ".cer" or ".key" or ".pub" => "application/x-pem-file",
        ".p12" or ".pfx" => "application/x-pkcs12",
        ".ovpn" or ".conf" or ".cfg" or ".ini" or ".env" or ".txt" or ".log" => "text/plain",
        ".md" => "text/markdown",
        ".json" or ".jsonc" => "application/json",
        ".yaml" or ".yml" => "application/x-yaml",
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        _ => "application/octet-stream"
    };

    public NoteAttachment Clone() => new()
    {
        Id = Id,
        Filename = Filename,
        MimeType = MimeType,
        ByteSize = ByteSize,
        DataBase64 = DataBase64,
        Sha256 = Sha256,
        AddedAt = AddedAt
    };
}

public sealed class NoteRevision
{
    [JsonPropertyName("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("body")]
    public string Body { get; set; } = string.Empty;

    [JsonPropertyName("folder")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Folder { get; set; }

    [JsonPropertyName("savedAt")]
    [JsonConverter(typeof(AppleEpochDateJsonConverter))]
    public DateTimeOffset SavedAt { get; set; } = DateTimeOffset.UtcNow;

    public NoteRevision Clone() => new()
    {
        Id = Id,
        Title = Title,
        Body = Body,
        Folder = Folder,
        SavedAt = SavedAt
    };
}

[JsonConverter(typeof(JsonStringEnumConverter<NoteMode>))]
public enum NoteMode
{
    [JsonStringEnumMemberName("basic")] Basic,
    [JsonStringEnumMemberName("credentialPaste")] CredentialPaste
}

public sealed class NoteItem
{
    [JsonPropertyName("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [JsonPropertyName("title")]
    public string Title { get; set; } = "Untitled Note";

    [JsonPropertyName("folder")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Folder { get; set; }

    [JsonPropertyName("mode")]
    public NoteMode Mode { get; set; } = NoteMode.Basic;

    [JsonPropertyName("category")]
    public NoteCategory Category { get; set; } = NoteCategory.Note;

    [JsonPropertyName("body")]
    public string Body { get; set; } = string.Empty;

    [JsonPropertyName("secrets")]
    public List<SecretEntry> Secrets { get; set; } = [];

    [JsonPropertyName("attachments")]
    public List<NoteAttachment> Attachments { get; set; } = [];

    [JsonPropertyName("revisions")]
    public List<NoteRevision> Revisions { get; set; } = [];

    [JsonPropertyName("deletedAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(NullableAppleEpochDateJsonConverter))]
    public DateTimeOffset? DeletedAt { get; set; }

    [JsonPropertyName("autoTypeSequence")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AutoTypeSequence { get; set; }

    [JsonPropertyName("isPinned")]
    public bool IsPinned { get; set; }

    [JsonPropertyName("createdAt")]
    [JsonConverter(typeof(AppleEpochDateJsonConverter))]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("updatedAt")]
    [JsonConverter(typeof(AppleEpochDateJsonConverter))]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    [JsonIgnore]
    public bool IsTrashed => DeletedAt.HasValue;

    public void RecordRevision(string previousTitle, string previousBody, string? previousFolder, DateTimeOffset? savedAt = null, int maxRevisions = 10)
    {
        if (previousTitle == Title && previousBody == Body && previousFolder == Folder) return;
        if (Revisions.Count > 0 && Revisions[0].Title == previousTitle && Revisions[0].Body == previousBody) return;
        Revisions.Insert(0, new NoteRevision
        {
            Title = previousTitle,
            Body = previousBody,
            Folder = previousFolder,
            SavedAt = savedAt ?? DateTimeOffset.UtcNow
        });
        if (Revisions.Count > maxRevisions)
        {
            Revisions = Revisions.Take(maxRevisions).ToList();
        }
    }

    public void RestoreRevision(NoteRevision revision, DateTimeOffset? now = null)
    {
        var ts = now ?? DateTimeOffset.UtcNow;
        RecordRevision(Title, Body, Folder, ts);
        Title = revision.Title;
        Body = revision.Body;
        Folder = revision.Folder;
        UpdatedAt = ts;
    }

    [JsonIgnore]
    public string? NormalizedFolder
    {
        get
        {
            var trimmed = Folder?.Trim();
            return string.IsNullOrEmpty(trimmed) ? null : trimmed;
        }
    }

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var tokens = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.ToLowerInvariant())
            .ToArray();
        if (tokens.Length == 0) return true;

        var lowerTitle = Title.ToLowerInvariant();
        var lowerFolder = NormalizedFolder?.ToLowerInvariant() ?? string.Empty;
        var lowerCat = Category.DisplayName().ToLowerInvariant();
        var lowerBody = Body.ToLowerInvariant();
        var lowerLabels = Secrets.Select(s => s.Label.ToLowerInvariant()).ToArray();

        return tokens.All(token =>
            lowerTitle.Contains(token) ||
            lowerFolder.Contains(token) ||
            lowerCat.Contains(token) ||
            lowerBody.Contains(token) ||
            lowerLabels.Any(l => l.Contains(token)));
    }

    public SecretEntry? BestMatchingSecret(string query)
    {
        var nonEmpty = Secrets.Where(s => !string.IsNullOrWhiteSpace(s.Value)).ToList();
        if (nonEmpty.Count == 0) return null;

        var tokens = (query ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.ToLowerInvariant())
            .ToArray();

        if (tokens.Length > 0)
        {
            SecretEntry? best = null;
            var bestScore = 0;

            foreach (var entry in nonEmpty)
            {
                var lower = entry.Label.ToLowerInvariant();
                var words = lower.Split(['_', '-', ' ', '.', '/'], StringSplitOptions.RemoveEmptyEntries);
                var score = 0;
                foreach (var tok in tokens)
                {
                    if (lower == tok || words.Contains(tok)) score += 10;
                    else if (lower.Contains(tok)) score += 5;
                }
                if (score > bestScore)
                {
                    bestScore = score;
                    best = entry;
                }
            }

            if (best is not null && bestScore > 0) return best;
        }

        return nonEmpty.FirstOrDefault(s => s.IsMaskedByDefault) ?? nonEmpty[0];
    }

    public SecretExpiryState? UrgentExpiryState(DateTimeOffset? now = null)
    {
        int? soonestDays = null;
        foreach (var s in Secrets)
        {
            var st = s.GetExpiryState(now);
            if (st is { Kind: SecretExpiryKind.Expired }) return st;
            if (st is { Kind: SecretExpiryKind.ExpiringSoon, Days: var d })
            {
                if (soonestDays is null || d < soonestDays.Value) soonestDays = d;
            }
        }
        return soonestDays.HasValue ? new SecretExpiryState(SecretExpiryKind.ExpiringSoon, soonestDays.Value) : null;
    }

    public List<(string Key, string Value)> EnvPairs(bool includeEmpty = false)
    {
        var list = new List<(string, string)>();
        foreach (var entry in Secrets)
        {
            var cleanKey = entry.Label.Trim();
            if (string.IsNullOrEmpty(cleanKey)) continue;
            if (!includeEmpty && string.IsNullOrWhiteSpace(entry.Value)) continue;

            var envKey = cleanKey.Contains(' ')
                ? cleanKey.ToUpperInvariant().Replace(' ', '_')
                : cleanKey;
            list.Add((envKey, entry.Value));
        }
        return list;
    }

    public string AsDotEnvLines(bool includeEmpty = false) =>
        string.Join("\n", EnvPairs(includeEmpty).Select(p => $"{p.Key}={p.Value}"));

    public NoteItem Clone() => new()
    {
        Id = Id,
        Title = Title,
        Folder = Folder,
        Mode = Mode,
        Category = Category,
        Body = Body,
        Secrets = Secrets.Select(s => s.Clone()).ToList(),
        Attachments = Attachments.Select(a => a.Clone()).ToList(),
        Revisions = Revisions.Select(r => r.Clone()).ToList(),
        DeletedAt = DeletedAt,
        AutoTypeSequence = AutoTypeSequence,
        IsPinned = IsPinned,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt
    };
}

public static class VaultHygiene
{
    public static HashSet<Guid> ReusedSecretIds(IEnumerable<NoteItem> notes)
    {
        var byValue = new Dictionary<string, List<(Guid NoteId, Guid SecretId)>>(StringComparer.Ordinal);
        foreach (var note in notes.Where(n => !n.IsTrashed))
        {
            foreach (var entry in note.Secrets.Where(s => s.IsMaskedByDefault))
            {
                var trimmed = entry.Value.Trim();
                if (trimmed.Length < 6) continue;
                if (TotpGenerator.ConfigurationFor(entry) is not null) continue;

                if (!byValue.TryGetValue(trimmed, out var bucket))
                {
                    bucket = [];
                    byValue[trimmed] = bucket;
                }
                bucket.Add((note.Id, entry.Id));
            }
        }

        var reused = new HashSet<Guid>();
        foreach (var occurrences in byValue.Values)
        {
            if (occurrences.Select(x => x.NoteId).Distinct().Count() >= 2)
            {
                foreach (var item in occurrences) reused.Add(item.SecretId);
            }
        }
        return reused;
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<QuickLaunchKind>))]
public enum QuickLaunchKind
{
    [JsonStringEnumMemberName("web")] Web,
    [JsonStringEnumMemberName("server")] Server,
    [JsonStringEnumMemberName("terminal")] Terminal,
    [JsonStringEnumMemberName("database")] Database,
    [JsonStringEnumMemberName("cloud")] Cloud
}

public static class QuickLaunchKindExtensions
{
    public static string DisplayName(this QuickLaunchKind k) => k switch
    {
        QuickLaunchKind.Web => "Web",
        QuickLaunchKind.Server => "Server / IP",
        QuickLaunchKind.Terminal => "SSH / Term",
        QuickLaunchKind.Database => "Database",
        QuickLaunchKind.Cloud => "Cloud",
        _ => "Web"
    };

    public static string Glyph(this QuickLaunchKind k) => k switch
    {
        QuickLaunchKind.Web => "🌐",
        QuickLaunchKind.Server => "🖥",
        QuickLaunchKind.Terminal => "⌘",
        QuickLaunchKind.Database => "🗄",
        QuickLaunchKind.Cloud => "☁",
        _ => "🌐"
    };
}

public enum QuickLaunchColor
{
    Rose,
    Peach,
    Butter,
    Mint,
    Sky,
    Lavender,
    Teal,
    Slate
}

public static class QuickLaunchColorExtensions
{
    public static string DisplayName(this QuickLaunchColor color) => color switch
    {
        QuickLaunchColor.Rose => "Rose",
        QuickLaunchColor.Peach => "Peach",
        QuickLaunchColor.Butter => "Butter",
        QuickLaunchColor.Mint => "Mint",
        QuickLaunchColor.Sky => "Sky",
        QuickLaunchColor.Lavender => "Lavender",
        QuickLaunchColor.Teal => "Teal",
        QuickLaunchColor.Slate => "Slate",
        _ => "Slate"
    };

    public static string WireValue(this QuickLaunchColor color) => color switch
    {
        QuickLaunchColor.Rose => "rose",
        QuickLaunchColor.Peach => "peach",
        QuickLaunchColor.Butter => "butter",
        QuickLaunchColor.Mint => "mint",
        QuickLaunchColor.Sky => "sky",
        QuickLaunchColor.Lavender => "lavender",
        QuickLaunchColor.Teal => "teal",
        QuickLaunchColor.Slate => "slate",
        _ => "slate"
    };

    public static QuickLaunchColor? ParseWireValue(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "rose" => QuickLaunchColor.Rose,
        "peach" => QuickLaunchColor.Peach,
        "butter" => QuickLaunchColor.Butter,
        "mint" => QuickLaunchColor.Mint,
        "sky" => QuickLaunchColor.Sky,
        "lavender" => QuickLaunchColor.Lavender,
        "teal" => QuickLaunchColor.Teal,
        "slate" => QuickLaunchColor.Slate,
        _ => null
    };
}

/// <summary>
/// Forward-compatible JSON converter for optional QuickLaunchColor tags (unknown future names safely decode as null).
/// </summary>
public sealed class NullableQuickLaunchColorJsonConverter : JsonConverter<QuickLaunchColor?>
{
    public override QuickLaunchColor? Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        if (reader.TokenType == System.Text.Json.JsonTokenType.Null) return null;
        if (reader.TokenType == System.Text.Json.JsonTokenType.String)
        {
            return QuickLaunchColorExtensions.ParseWireValue(reader.GetString());
        }
        return null;
    }

    public override void Write(System.Text.Json.Utf8JsonWriter writer, QuickLaunchColor? value, System.Text.Json.JsonSerializerOptions options)
    {
        if (value is null) writer.WriteNullValue();
        else writer.WriteStringValue(value.Value.WireValue());
    }
}

public sealed class QuickLaunchItem
{
    [JsonPropertyName("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("address")]
    public string Address { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public QuickLaunchKind Kind { get; set; } = QuickLaunchKind.Web;

    [JsonPropertyName("color")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(NullableQuickLaunchColorJsonConverter))]
    public QuickLaunchColor? Color { get; set; }

    [JsonIgnore]
    public string CompactAddressLabel
    {
        get
        {
            var s = Address.Trim();
            foreach (var prefix in new[] { "https://", "http://" })
            {
                if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    s = s[prefix.Length..];
                }
            }
            return s.EndsWith('/') ? s[..^1] : s;
        }
    }

    [JsonIgnore]
    public Uri? ResolvedUri
    {
        get
        {
            var trimmed = Address.Trim();
            if (string.IsNullOrEmpty(trimmed)) return null;

            if (trimmed.Contains("://", StringComparison.Ordinal))
            {
                return Uri.TryCreate(trimmed, UriKind.Absolute, out var explicitUri) ? explicitUri : null;
            }

            if (Kind == QuickLaunchKind.Terminal || trimmed.Contains('@'))
            {
                return Uri.TryCreate($"ssh://{trimmed}", UriKind.Absolute, out var sshUri) ? sshUri : null;
            }

            var hostPortPart = trimmed.Split('/', 2)[0];
            var hostOnly = ExtractHost(hostPortPart);
            var explicitPort = ExtractPort(hostPortPart);

            var useHttp = explicitPort switch
            {
                443 or 8443 => false,
                not null => true,
                null => hostOnly == "localhost" || hostOnly == "::1" || hostOnly.EndsWith(".local", StringComparison.Ordinal) || IsIPv4(hostOnly)
            };

            var scheme = useHttp ? "http" : "https";
            return Uri.TryCreate($"{scheme}://{trimmed}", UriKind.Absolute, out var built) ? built : null;
        }
    }

    [JsonIgnore]
    public (string Host, int Port)? ProbeEndpoint
    {
        get
        {
            var uri = ResolvedUri;
            if (uri is null || string.IsNullOrEmpty(uri.Host)) return null;
            if (!uri.IsDefaultPort && uri.Port is >= 1 and <= 65535)
            {
                return (uri.Host, uri.Port);
            }
            var defaultPort = uri.Scheme.ToLowerInvariant() switch
            {
                "https" => 443,
                "http" => 80,
                "ssh" or "sftp" => 22,
                "postgres" or "postgresql" => 5432,
                "mysql" => 3306,
                "redis" => 6379,
                _ => Kind == QuickLaunchKind.Terminal ? 22 : (Kind == QuickLaunchKind.Database ? 5432 : 443)
            };
            return (uri.Host, defaultPort);
        }
    }

    private static string ExtractHost(string hostPort)
    {
        if (hostPort.StartsWith('[') && hostPort.IndexOf(']') is var close and > 0)
        {
            return hostPort[1..close].ToLowerInvariant();
        }
        return hostPort.Split(':', 2)[0].ToLowerInvariant();
    }

    private static int? ExtractPort(string hostPort)
    {
        if (hostPort.StartsWith('[') && hostPort.IndexOf(']') is var close and > 0)
        {
            var rest = hostPort[(close + 1)..];
            return rest.StartsWith(':') && int.TryParse(rest[1..], out var p) ? p : null;
        }
        var parts = hostPort.Split(':', 2);
        return parts.Length == 2 && int.TryParse(parts[1], out var port) ? port : null;
    }

    private static bool IsIPv4(string host)
    {
        var octets = host.Split('.');
        if (octets.Length != 4) return false;
        return octets.All(part => int.TryParse(part, out var v) && v is >= 0 and <= 255);
    }
}

public sealed class VaultDocument
{
    public const int CurrentSchemaVersion = 2;

    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    [JsonPropertyName("notes")]
    public List<NoteItem> Notes { get; set; } = [];

    [JsonPropertyName("quickLaunchItems")]
    public List<QuickLaunchItem> QuickLaunchItems { get; set; } = [];

    /// <summary>Notes permanently deleted from this vault. Merges must not resurrect them.</summary>
    [JsonPropertyName("purgedNoteIds")]
    public List<Guid> PurgedNoteIds { get; set; } = [];

    public void RecordPurge(IEnumerable<Guid> ids)
    {
        foreach (var id in ids)
        {
            if (!PurgedNoteIds.Contains(id)) PurgedNoteIds.Add(id);
        }
    }

    public int PurgeExpiredTrash(int retentionDays = 30, DateTimeOffset? now = null)
    {
        var cutoff = (now ?? DateTimeOffset.UtcNow).AddDays(-retentionDays);
        var removed = Notes.Where(n => n.DeletedAt.HasValue && n.DeletedAt.Value < cutoff).Select(n => n.Id).ToList();
        RecordPurge(removed);
        return Notes.RemoveAll(n => removed.Contains(n.Id));
    }
}
