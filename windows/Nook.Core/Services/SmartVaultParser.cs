using System.Text.Json;
using Nook.Core.Models;

namespace Nook.Core.Services;

public sealed record SmartParsePreview(
    string FolderName,
    List<NoteItem> Notes,
    int TotalSecretCount,
    int PopulatedSecretCount,
    int PopulatedNoteCount,
    int EmptyTemplateNoteCount);

public static class SmartVaultParser
{
    private sealed record ParsedEntry(string Key, string Value, string Prefix);

    private sealed class Stanza
    {
        public string? Section { get; set; }
        public List<string> LeadingComments { get; } = [];
        public List<ParsedEntry> Entries { get; } = [];
        public List<string> InlineComments { get; } = [];
        public List<(string Prefix, string Line)> CommentedKeys { get; } = [];
    }

    private sealed class ServiceBucket(string displayTitle, string? section, List<string> notesText, List<ParsedEntry> entries)
    {
        public string DisplayTitle { get; } = displayTitle;
        public string? Section { get; } = section;
        public List<string> NotesText { get; } = notesText;
        public List<ParsedEntry> Entries { get; } = entries;

        public bool HasPopulatedEntry => Entries.Any(e => !string.IsNullOrWhiteSpace(e.Value));
    }

    private static readonly Dictionary<string, string> PrefixAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BSKY"] = "Bluesky",
        ["FB"] = "Facebook",
        ["IG"] = "Instagram",
        ["X"] = "X (Twitter)",
        ["AWS"] = "AWS",
        ["GCP"] = "GCP",
        ["GH"] = "GitHub",
        ["CF"] = "Cloudflare",
        ["OPENAI"] = "OpenAI",
        ["ANTHROPIC"] = "Anthropic",
        ["LINKEDIN"] = "LinkedIn",
        ["SOCIALOPS"] = "Social Ops",
        ["DB"] = "Database",
        ["SMTP"] = "Email / SMTP",
        ["SSH"] = "SSH",
        ["OAUTH"] = "OAuth",
        ["API"] = "API"
    };

    public static bool LooksLikeAutoSortable(string text, int minAssignmentCount = 3)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var lines = text.Replace("\r\n", "\n").Split('\n');
        if (lines.Length < Math.Min(2, minAssignmentCount)) return false;

        if (TryParseJsonRoot(text) is { } root && root.EnumerateObject().Count() >= minAssignmentCount)
        {
            return true;
        }

        var assignmentCount = 0;
        var commentedCount = 0;
        foreach (var raw in lines)
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0) continue;
            if (trimmed.StartsWith('#'))
            {
                var body = trimmed[1..].Trim();
                if (ParseKeyValueLine(body, allowColon: false) is not null) commentedCount++;
                continue;
            }
            if (ParseKeyValueLine(trimmed, allowColon: true) is not null) assignmentCount++;
        }

        return assignmentCount >= minAssignmentCount ||
               (assignmentCount >= Math.Max(1, minAssignmentCount - 1) && commentedCount >= 1);
    }

    public static SmartParsePreview Parse(
        string rawText,
        string folderName,
        bool includeEmptyGroups = true,
        DateTimeOffset? now = null)
    {
        var ts = now ?? DateTimeOffset.UtcNow;
        var cleanFolder = string.IsNullOrWhiteSpace(folderName) ? "Imported" : folderName.Trim();

        if (ParseJsonIntoBuckets(rawText) is { } jsonBuckets)
        {
            return FinalizePreview(jsonBuckets, [], cleanFolder, includeEmptyGroups, ts);
        }

        var lines = (rawText ?? string.Empty).Replace("\r\n", "\n").Split('\n');
        var stanzas = new List<Stanza>();
        var current = new Stanza();
        string? currentSection = null;
        var topHeaderComments = new List<string>();
        var trailingComments = new List<string>();
        var seenFirstEntry = false;

        void FlushCurrent()
        {
            if (current.Entries.Count > 0)
            {
                current.Section = currentSection;
                stanzas.Add(current);
            }
            else if (current.LeadingComments.Count > 0 || current.CommentedKeys.Count > 0)
            {
                var collected = current.LeadingComments.Concat(current.CommentedKeys.Select(c => c.Line)).ToList();
                if (!seenFirstEntry)
                {
                    topHeaderComments.AddRange(collected);
                }
                else if (currentSection is not null && stanzas.Count > 0 && stanzas[^1].Section == currentSection && current.CommentedKeys.Count == 0)
                {
                    stanzas[^1].InlineComments.AddRange(collected);
                }
                else
                {
                    if (currentSection is not null) trailingComments.Add($"[{currentSection}]");
                    trailingComments.AddRange(collected);
                }
            }
            current = new Stanza { Section = currentSection };
        }

        foreach (var raw in lines)
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0)
            {
                FlushCurrent();
                continue;
            }

            if (ExtractSectionHeader(trimmed) is { } secTitle)
            {
                FlushCurrent();
                currentSection = secTitle;
                current.Section = secTitle;
                continue;
            }

            if (trimmed.StartsWith('#') || trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                var commentContent = CleanCommentText(trimmed);
                if (commentContent.Length == 0) continue;

                if (ParseKeyValueLine(commentContent, allowColon: false) is { } commentedKv)
                {
                    var pfx = ExtractPrefix(commentedKv.Key);
                    if (current.Entries.Any(e => e.Prefix == pfx))
                    {
                        current.InlineComments.Add($"# {commentContent}");
                    }
                    else if (stanzas.Count > 0 && stanzas[^1].Entries.Any(e => e.Prefix == pfx))
                    {
                        stanzas[^1].InlineComments.Add($"# {commentContent}");
                    }
                    else
                    {
                        current.CommentedKeys.Add((pfx, $"# {commentContent}"));
                    }
                }
                else
                {
                    if (current.Entries.Count > 0) current.InlineComments.Add(commentContent);
                    else current.LeadingComments.Add(commentContent);
                }
                continue;
            }

            if (ParseKeyValueLine(trimmed, allowColon: true) is { } kv)
            {
                seenFirstEntry = true;
                current.Entries.Add(new ParsedEntry(kv.Key, kv.Value, ExtractPrefix(kv.Key)));
            }
            else
            {
                if (current.Entries.Count > 0) current.InlineComments.Add(trimmed);
                else current.LeadingComments.Add(trimmed);
            }
        }
        FlushCurrent();

        var buckets = GroupStanzasIntoBuckets(stanzas);
        var overview = new List<string>();
        if (topHeaderComments.Count > 0) overview.AddRange(topHeaderComments);
        if (trailingComments.Count > 0)
        {
            if (overview.Count > 0) overview.Add(string.Empty);
            overview.AddRange(trailingComments);
        }

        return FinalizePreview(buckets, overview, cleanFolder, includeEmptyGroups, ts);
    }

    private static List<ServiceBucket> GroupStanzasIntoBuckets(List<Stanza> stanzas)
    {
        var ordered = new List<ServiceBucket>();
        var prefixToIdx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var stanza in stanzas)
        {
            var distinctPrefixes = OrderedUnique(stanza.Entries.Select(e => e.Prefix));
            var counts = stanza.Entries.GroupBy(e => e.Prefix, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            var unify = distinctPrefixes.Count > 1 && distinctPrefixes.All(p => counts.GetValueOrDefault(p) == 1);
            if (unify)
            {
                var title = string.Join(" & ", distinctPrefixes.Select(HumanizePrefix));
                var text = new List<string>();
                if (stanza.Section is not null) text.Add($"Section: {stanza.Section}");
                text.AddRange(stanza.LeadingComments);
                text.AddRange(stanza.InlineComments);
                text.AddRange(stanza.CommentedKeys.Select(x => x.Line));
                ordered.Add(new ServiceBucket(title, stanza.Section, text, stanza.Entries.ToList()));
                continue;
            }

            foreach (var pfx in distinctPrefixes)
            {
                var matching = stanza.Entries.Where(e => string.Equals(e.Prefix, pfx, StringComparison.OrdinalIgnoreCase)).ToList();
                var text = new List<string>();
                if (stanza.Section is not null) text.Add($"Section: {stanza.Section}");
                if (distinctPrefixes.Count == 1)
                {
                    text.AddRange(stanza.LeadingComments);
                    text.AddRange(stanza.InlineComments);
                }
                text.AddRange(stanza.CommentedKeys.Where(c => string.Equals(c.Prefix, pfx, StringComparison.OrdinalIgnoreCase)).Select(c => c.Line));

                if (prefixToIdx.TryGetValue(pfx, out var idx))
                {
                    ordered[idx].Entries.AddRange(matching);
                    foreach (var line in text.Where(l => !ordered[idx].NotesText.Contains(l)))
                    {
                        ordered[idx].NotesText.Add(line);
                    }
                }
                else
                {
                    prefixToIdx[pfx] = ordered.Count;
                    ordered.Add(new ServiceBucket(HumanizePrefix(pfx), stanza.Section, text, matching));
                }
            }
        }
        return ordered;
    }

    private static SmartParsePreview FinalizePreview(
        List<ServiceBucket> buckets,
        List<string> overviewLines,
        string folderName,
        bool includeEmptyGroups,
        DateTimeOffset now)
    {
        var populated = buckets.Where(b => b.HasPopulatedEntry).ToList();
        var empty = buckets.Where(b => !b.HasPopulatedEntry).ToList();
        var resultNotes = new List<NoteItem>();
        var offsetSeconds = 0;

        NoteItem MakeNote(ServiceBucket bucket, int offset)
        {
            var stamp = now.AddSeconds(-offset);
            return new NoteItem
            {
                Title = bucket.DisplayTitle,
                Folder = folderName,
                Category = InferCategory(bucket.Entries),
                Body = string.Join("\n", bucket.NotesText),
                Secrets = bucket.Entries.Select(e => new SecretEntry
                {
                    Label = e.Key,
                    Value = e.Value,
                    IsMaskedByDefault = ShouldMask(e.Key, e.Value)
                }).ToList(),
                CreatedAt = stamp,
                UpdatedAt = stamp
            };
        }

        foreach (var b in populated) resultNotes.Add(MakeNote(b, offsetSeconds++));

        if (overviewLines.Count > 0)
        {
            var stamp = now.AddSeconds(-offsetSeconds++);
            resultNotes.Add(new NoteItem
            {
                Title = "Overview & Behaviour",
                Folder = folderName,
                Category = NoteCategory.Note,
                Body = string.Join("\n", overviewLines),
                CreatedAt = stamp,
                UpdatedAt = stamp
            });
        }

        if (includeEmptyGroups)
        {
            foreach (var b in empty) resultNotes.Add(MakeNote(b, offsetSeconds++));
        }

        var allSecrets = resultNotes.SelectMany(n => n.Secrets).ToList();
        var popSecrets = allSecrets.Count(s => !string.IsNullOrWhiteSpace(s.Value));

        return new SmartParsePreview(
            folderName,
            resultNotes,
            allSecrets.Count,
            popSecrets,
            populated.Count,
            empty.Count);
    }

    private static string? ExtractSectionHeader(string trimmed)
    {
        if (!trimmed.StartsWith('#')) return null;
        var stripped = CleanCommentText(trimmed);
        var clean = stripped.Trim('-', '=', '*', ' ');
        if (stripped.Contains("---", StringComparison.Ordinal) ||
            stripped.Contains("===", StringComparison.Ordinal) ||
            trimmed.StartsWith("##", StringComparison.Ordinal))
        {
            return clean.Length == 0 ? null : clean;
        }
        return null;
    }

    private static string CleanCommentText(string line) =>
        line.Trim().TrimStart('#', '/').Trim();

    private static (string Key, string Value)? ParseKeyValueLine(string line, bool allowColon)
    {
        var working = line.Trim();
        if (working.StartsWith("export ", StringComparison.Ordinal))
        {
            working = working["export ".Length..].Trim();
        }

        var eq = working.IndexOf('=');
        if (eq > 0)
        {
            var rawKey = working[..eq].Trim();
            if (IsValidKeyIdentifier(rawKey, allowSpaces: false))
            {
                var rawVal = working[(eq + 1)..].Trim();
                return (rawKey, StripQuotes(rawVal));
            }
        }

        if (allowColon)
        {
            var colon = working.IndexOf(':');
            if (colon > 0)
            {
                var rawKey = working[..colon].Trim();
                var after = working[(colon + 1)..].Trim();
                if (IsValidKeyIdentifier(rawKey, allowSpaces: true) && !after.StartsWith("//", StringComparison.Ordinal))
                {
                    return (rawKey, StripQuotes(after));
                }
            }
        }

        return null;
    }

    private static bool IsValidKeyIdentifier(string key, bool allowSpaces)
    {
        if (string.IsNullOrEmpty(key) || key.Length > 64) return false;
        return key.All(ch => char.IsLetterOrDigit(ch) || ch is '_' or '.' or '-' || (allowSpaces && ch == ' '));
    }

    private static string StripQuotes(string val)
    {
        if (val.Length >= 2 && ((val.StartsWith('"') && val.EndsWith('"')) || (val.StartsWith('\'') && val.EndsWith('\''))))
        {
            return val[1..^1];
        }
        return val;
    }

    private static JsonElement? TryParseJsonRoot(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.StartsWith('{') || !trimmed.EndsWith('}')) return null;
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
        }
        catch
        {
            return null;
        }
    }

    private static List<ServiceBucket>? ParseJsonIntoBuckets(string text)
    {
        if (TryParseJsonRoot(text) is not { } root) return null;
        var props = root.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
        if (props.Count == 0) return null;

        var buckets = new List<ServiceBucket>();
        var flat = new List<ParsedEntry>();

        foreach (var prop in props)
        {
            if (prop.Value.ValueKind == JsonValueKind.Object)
            {
                var subEntries = prop.Value.EnumerateObject()
                    .OrderBy(s => s.Name, StringComparer.Ordinal)
                    .Select(s => new ParsedEntry(s.Name, s.Value.ToString(), ExtractPrefix(prop.Name)))
                    .ToList();
                buckets.Add(new ServiceBucket(HumanizePrefix(prop.Name), null, [], subEntries));
            }
            else
            {
                flat.Add(new ParsedEntry(prop.Name, prop.Value.ToString(), ExtractPrefix(prop.Name)));
            }
        }

        if (flat.Count > 0)
        {
            var st = new Stanza();
            st.Entries.AddRange(flat);
            buckets.AddRange(GroupStanzasIntoBuckets([st]));
        }
        return buckets;
    }

    private static string ExtractPrefix(string key)
    {
        var upper = key.ToUpperInvariant();
        var us = upper.IndexOf('_');
        if (us > 0) return upper[..us];
        var sp = upper.IndexOf(' ');
        if (sp > 0) return upper[..sp];
        return upper;
    }

    private static string HumanizePrefix(string prefix)
    {
        if (PrefixAliases.TryGetValue(prefix, out var alias)) return alias;
        if (string.IsNullOrEmpty(prefix)) return "Imported";
        return char.ToUpperInvariant(prefix[0]) + prefix[1..].ToLowerInvariant();
    }

    private static bool ShouldMask(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var upper = key.ToUpperInvariant();
        string[] publicSuffixes = ["_URL", "_URI", "_HOST", "_PORT", "_HANDLE", "_USERNAME", "_EMAIL", "_URN", "_ID", "_REGION", "_ENV", "_USER"];
        string[] publicExact = ["URL", "URI", "HOST", "USERNAME", "EMAIL", "HANDLE", "ID"];
        if (publicSuffixes.Any(s => upper.EndsWith(s, StringComparison.Ordinal)) || publicExact.Contains(upper))
        {
            return false;
        }
        string[] sensitive = ["TOKEN", "SECRET", "PASSWORD", "PASS", "KEY", "AUTH", "PIN", "PRIVATE", "CREDENTIAL", "WEBHOOK", "RECOVERY", "BACKUP"];
        return sensitive.Any(s => upper.Contains(s, StringComparison.Ordinal));
    }

    private static NoteCategory InferCategory(List<ParsedEntry> entries)
    {
        var keys = entries.Select(e => e.Key.ToUpperInvariant()).ToList();
        if (keys.Any(k => k.Contains("PASSWORD") || k.Contains("PASS") || k.Contains("USERNAME") || k.Contains("HANDLE")))
            return NoteCategory.Login;
        if (keys.Any(k => k.Contains("TOKEN") || k.Contains("SECRET") || k.Contains("KEY") || k.Contains("AUTH")))
            return NoteCategory.ApiKey;
        if (keys.Any(k => k.Contains("HOST") || k.Contains("URL") || k.Contains("PORT") || k.Contains("URN")))
            return NoteCategory.Server;
        return NoteCategory.Note;
    }

    private static List<string> OrderedUnique(IEnumerable<string> items)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var res = new List<string>();
        foreach (var item in items)
        {
            if (seen.Add(item)) res.Add(item);
        }
        return res;
    }
}
