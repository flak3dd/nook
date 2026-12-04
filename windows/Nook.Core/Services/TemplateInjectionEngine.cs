using System.Text;
using System.Text.RegularExpressions;
using Nook.Core.Models;

namespace Nook.Core.Services;

public sealed record SecretTemplateReference(
    string RawToken,
    string ReferencePath,
    string? Folder,
    string? NoteTitle,
    string Field,
    int LineNumber);

public sealed record ResolvedTemplateReference(
    SecretTemplateReference Reference,
    string ResolvedSource,
    bool IsTotp);

public sealed record TemplateRenderResult(
    string RenderedText,
    List<SecretTemplateReference> References,
    List<ResolvedTemplateReference> Resolved,
    List<SecretTemplateReference> Missing)
{
    public bool IsComplete => Missing.Count == 0;
}

/// <summary>
/// Thrown by <see cref="TemplateInjectionEngine.Render(string, IEnumerable{NoteItem}, bool, bool, DateTimeOffset?, IReadOnlyCollection{string}?)"/>
/// when one or more template references cannot be resolved and <c>allowMissing</c> is false.
/// Never includes resolved secret values in its message.
/// </summary>
public sealed class TemplateInjectionException : InvalidOperationException
{
    public IReadOnlyList<SecretTemplateReference> MissingReferences { get; }

    public TemplateInjectionException(IReadOnlyList<SecretTemplateReference> missingReferences)
        : base(BuildSafeMessage(missingReferences))
    {
        MissingReferences = missingReferences;
    }

    private static string BuildSafeMessage(IReadOnlyList<SecretTemplateReference> missing)
    {
        var paths = string.Join(", ", missing.Select(m => $"nook://{m.ReferencePath} (line {m.LineNumber})"));
        return $"Failed to resolve {missing.Count} secret reference(s): {paths}. Pass --allow-missing to leave unresolved placeholders intact.";
    }
}

/// <summary>
/// Zero-disk secret template injection engine supporting:
/// <list type="bullet">
///   <item><description><c>{{ nook://folder/note/FIELD }}</c></description></item>
///   <item><description><c>{{ nook://folder/FIELD }}</c></description></item>
///   <item><description><c>{{ nook://note/FIELD }}</c></description></item>
/// </list>
/// Supports live TOTP code substitution and fail-closed missing-reference enforcement.
/// </summary>
public static class TemplateInjectionEngine
{
    public const string MaskedPlaceholder = "••••••••";

    private static readonly Regex ReferenceRegex = new(
        @"\{\{\s*nook://([^\}\r\n]+?)\s*\}\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static List<SecretTemplateReference> ExtractReferences(string template)
    {
        var refs = new List<SecretTemplateReference>();
        if (string.IsNullOrEmpty(template)) return refs;

        foreach (Match match in ReferenceRegex.Matches(template))
        {
            var rawPath = match.Groups[1].Value.Trim();
            var lineNumber = CountLineNumber(template, match.Index);
            refs.Add(ParseReference(match.Value, rawPath, lineNumber));
        }

        return refs;
    }

    public static TemplateRenderResult DryRun(
        string template,
        VaultDocument document,
        DateTimeOffset? now = null,
        IReadOnlyCollection<string>? allowedFolders = null) =>
        Render(template, document.Notes, allowMissing: true, maskValues: true, now: now, allowedFolders: allowedFolders);

    public static TemplateRenderResult DryRun(
        string template,
        IEnumerable<NoteItem> notes,
        DateTimeOffset? now = null,
        IReadOnlyCollection<string>? allowedFolders = null) =>
        Render(template, notes, allowMissing: true, maskValues: true, now: now, allowedFolders: allowedFolders);

    public static TemplateRenderResult Render(
        string template,
        VaultDocument document,
        bool allowMissing = false,
        bool maskValues = false,
        DateTimeOffset? now = null,
        IReadOnlyCollection<string>? allowedFolders = null) =>
        Render(template, document.Notes, allowMissing, maskValues, now, allowedFolders);

    public static TemplateRenderResult Render(
        string template,
        IEnumerable<NoteItem> notes,
        bool allowMissing = false,
        bool maskValues = false,
        DateTimeOffset? now = null,
        IReadOnlyCollection<string>? allowedFolders = null)
    {
        template ??= string.Empty;
        var activeNotes = FilterActiveNotes(notes, allowedFolders);

        var references = new List<SecretTemplateReference>();
        var resolved = new List<ResolvedTemplateReference>();
        var missing = new List<SecretTemplateReference>();

        var output = new StringBuilder(template.Length);
        var lastIndex = 0;

        foreach (Match match in ReferenceRegex.Matches(template))
        {
            output.Append(template, lastIndex, match.Index - lastIndex);
            lastIndex = match.Index + match.Length;

            var rawPath = match.Groups[1].Value.Trim();
            var lineNumber = CountLineNumber(template, match.Index);
            var reference = ParseReference(match.Value, rawPath, lineNumber);
            references.Add(reference);

            if (TryResolveReference(reference, activeNotes, now, out var secretValue, out var resolvedSource, out var isTotp))
            {
                resolved.Add(new ResolvedTemplateReference(reference, resolvedSource, isTotp));
                output.Append(maskValues ? MaskedPlaceholder : secretValue);
            }
            else
            {
                missing.Add(reference);
                output.Append(match.Value);
            }
        }

        output.Append(template, lastIndex, template.Length - lastIndex);

        if (!allowMissing && missing.Count > 0)
        {
            throw new TemplateInjectionException(missing);
        }

        return new TemplateRenderResult(output.ToString(), references, resolved, missing);
    }

    internal static bool TryResolveSingleReference(
        string rawReference,
        IEnumerable<NoteItem> notes,
        DateTimeOffset? now,
        IReadOnlyCollection<string>? allowedFolders,
        out string secretValue,
        out string resolvedSource,
        out bool isTotp,
        out NoteItem? matchedNote)
    {
        var activeNotes = FilterActiveNotes(notes, allowedFolders);
        var trimmed = rawReference.Trim();
        if (trimmed.StartsWith("{{", StringComparison.Ordinal) && trimmed.EndsWith("}}", StringComparison.Ordinal))
        {
            var m = ReferenceRegex.Match(trimmed);
            if (!m.Success)
            {
                secretValue = string.Empty;
                resolvedSource = string.Empty;
                isTotp = false;
                matchedNote = null;
                return false;
            }
            trimmed = m.Groups[1].Value.Trim();
        }
        else if (trimmed.StartsWith("nook://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["nook://".Length..].Trim();
        }

        var reference = ParseReference(rawReference, trimmed, 1);
        return TryResolveReferenceCore(reference, activeNotes, now, out secretValue, out resolvedSource, out isTotp, out matchedNote);
    }

    internal static List<NoteItem> FindCandidateNotesForReference(
        SecretTemplateReference reference,
        IEnumerable<NoteItem> notes,
        IReadOnlyCollection<string>? allowedFolders = null)
    {
        var activeNotes = FilterActiveNotes(notes, allowedFolders);
        if (string.IsNullOrWhiteSpace(reference.Field)) return [];

        if (reference.Folder is not null && reference.NoteTitle is not null)
        {
            return activeNotes
                .Where(n => string.Equals(n.NormalizedFolder, reference.Folder, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(n.Title.Trim(), reference.NoteTitle, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (reference.Folder is not null)
        {
            var folderMatches = activeNotes
                .Where(n => string.Equals(n.NormalizedFolder, reference.Folder, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (folderMatches.Count > 0) return folderMatches;

            return activeNotes
                .Where(n => string.Equals(n.Title.Trim(), reference.Folder, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (reference.NoteTitle is not null)
        {
            return activeNotes
                .Where(n => string.Equals(n.Title.Trim(), reference.NoteTitle, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        return [];
    }

    private static List<NoteItem> FilterActiveNotes(IEnumerable<NoteItem> notes, IReadOnlyCollection<string>? allowedFolders)
    {
        HashSet<string>? folderScope = allowedFolders is { Count: > 0 }
            ? new HashSet<string>(allowedFolders.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.Trim()), StringComparer.OrdinalIgnoreCase)
            : null;

        return notes
            .Where(n => !n.IsTrashed)
            .Where(n => folderScope is null || (n.NormalizedFolder is not null && folderScope.Contains(n.NormalizedFolder)))
            .OrderByDescending(n => n.UpdatedAt)
            .ToList();
    }

    private static SecretTemplateReference ParseReference(string rawToken, string rawPath, int lineNumber)
    {
        var segments = rawPath
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(UnescapeSegment)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToArray();

        if (segments.Length >= 3)
        {
            var field = string.Join("/", segments.Skip(2));
            return new SecretTemplateReference(rawToken, rawPath, segments[0], segments[1], field, lineNumber);
        }

        if (segments.Length == 2)
        {
            // Two-segment form can match folder/FIELD or note/FIELD.
            return new SecretTemplateReference(rawToken, rawPath, segments[0], null, segments[1], lineNumber);
        }

        return new SecretTemplateReference(
            rawToken,
            rawPath,
            Folder: null,
            NoteTitle: null,
            Field: segments.Length == 1 ? segments[0] : string.Empty,
            LineNumber: lineNumber);
    }

    private static string UnescapeSegment(string segment)
    {
        if (!segment.Contains('%', StringComparison.Ordinal)) return segment.Trim();
        try { return Uri.UnescapeDataString(segment).Trim(); }
        catch { return segment.Trim(); }
    }

    private static bool TryResolveReference(
        SecretTemplateReference reference,
        List<NoteItem> activeNotes,
        DateTimeOffset? now,
        out string secretValue,
        out string resolvedSource,
        out bool isTotp) =>
        TryResolveReferenceCore(reference, activeNotes, now, out secretValue, out resolvedSource, out isTotp, out _);

    private static bool TryResolveReferenceCore(
        SecretTemplateReference reference,
        List<NoteItem> activeNotes,
        DateTimeOffset? now,
        out string secretValue,
        out string resolvedSource,
        out bool isTotp,
        out NoteItem? matchedNote)
    {
        secretValue = string.Empty;
        resolvedSource = string.Empty;
        isTotp = false;
        matchedNote = null;

        if (string.IsNullOrWhiteSpace(reference.Field)) return false;

        // 3-segment form: folder/note/FIELD
        if (reference.Folder is not null && reference.NoteTitle is not null)
        {
            var exactNotes = activeNotes.Where(n =>
                string.Equals(n.NormalizedFolder, reference.Folder, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(n.Title.Trim(), reference.NoteTitle, StringComparison.OrdinalIgnoreCase));
            return TryResolveFieldInNotes(exactNotes, reference.Field, now, out secretValue, out resolvedSource, out isTotp, out matchedNote);
        }

        // 2-segment form: try folder/FIELD first, then note/FIELD
        if (reference.Folder is not null)
        {
            var folderNotes = activeNotes.Where(n =>
                string.Equals(n.NormalizedFolder, reference.Folder, StringComparison.OrdinalIgnoreCase));
            if (TryResolveFieldInNotes(folderNotes, reference.Field, now, out secretValue, out resolvedSource, out isTotp, out matchedNote))
            {
                return true;
            }

            var titleNotes = activeNotes.Where(n =>
                string.Equals(n.Title.Trim(), reference.Folder, StringComparison.OrdinalIgnoreCase));
            if (TryResolveFieldInNotes(titleNotes, reference.Field, now, out secretValue, out resolvedSource, out isTotp, out matchedNote))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryResolveFieldInNotes(
        IEnumerable<NoteItem> candidateNotes,
        string field,
        DateTimeOffset? now,
        out string secretValue,
        out string resolvedSource,
        out bool isTotp,
        out NoteItem? matchedNote)
    {
        var normalizedField = NormalizeEnvKey(field);
        var wantsExplicitTotpCode = field.EndsWith("_CODE", StringComparison.OrdinalIgnoreCase);
        var baseCodeField = wantsExplicitTotpCode ? field[..^5] : field;
        var normalizedBaseCodeField = NormalizeEnvKey(baseCodeField);
        var isGenericTotpField = normalizedField is "TOTP" or "OTP" or "2FA" or "MFA" or "TOTP_CODE" or "2FA_CODE" or "OTP_CODE";

        var notesList = candidateNotes.ToList();

        // Pass 1: exact label match or env-normalized label match
        foreach (var note in notesList)
        {
            foreach (var entry in note.Secrets)
            {
                if (string.IsNullOrWhiteSpace(entry.Value)) continue;
                var label = entry.Label.Trim();
                var normLabel = NormalizeEnvKey(label);

                if (string.Equals(label, field, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(normLabel, normalizedField, StringComparison.OrdinalIgnoreCase))
                {
                    if (TotpGenerator.SnapshotFor(entry, now) is { } snap)
                    {
                        secretValue = snap.Code;
                        resolvedSource = FormatSource(note, entry.Label);
                        isTotp = true;
                        matchedNote = note;
                        return true;
                    }

                    secretValue = entry.Value;
                    resolvedSource = FormatSource(note, entry.Label);
                    isTotp = false;
                    matchedNote = note;
                    return true;
                }
            }
        }

        // Pass 2: explicit *_CODE suffix targeting a TOTP entry (matching VaultStore.CollectEnv convention)
        if (wantsExplicitTotpCode)
        {
            foreach (var note in notesList)
            {
                foreach (var entry in note.Secrets)
                {
                    if (string.IsNullOrWhiteSpace(entry.Value)) continue;
                    var label = entry.Label.Trim();
                    var normLabel = NormalizeEnvKey(label);
                    if ((string.Equals(label, baseCodeField, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(normLabel, normalizedBaseCodeField, StringComparison.OrdinalIgnoreCase)) &&
                        TotpGenerator.SnapshotFor(entry, now) is { } snap)
                    {
                        secretValue = snap.Code;
                        resolvedSource = FormatSource(note, entry.Label);
                        isTotp = true;
                        matchedNote = note;
                        return true;
                    }
                }
            }
        }

        // Pass 3: generic TOTP / 2FA / OTP field resolving any TOTP seed in the matched note(s)
        if (isGenericTotpField)
        {
            foreach (var note in notesList)
            {
                foreach (var entry in note.Secrets)
                {
                    if (TotpGenerator.SnapshotFor(entry, now) is { } snap)
                    {
                        secretValue = snap.Code;
                        resolvedSource = FormatSource(note, entry.Label);
                        isTotp = true;
                        matchedNote = note;
                        return true;
                    }
                }
            }
        }

        secretValue = string.Empty;
        resolvedSource = string.Empty;
        isTotp = false;
        matchedNote = null;
        return false;
    }

    private static string NormalizeEnvKey(string key)
    {
        var trimmed = key.Trim();
        return trimmed.Contains(' ', StringComparison.Ordinal)
            ? trimmed.ToUpperInvariant().Replace(' ', '_')
            : trimmed.ToUpperInvariant();
    }

    private static string FormatSource(NoteItem note, string label) =>
        note.NormalizedFolder is not null
            ? $"{note.NormalizedFolder}/{note.Title.Trim()}/{label.Trim()}"
            : $"{note.Title.Trim()}/{label.Trim()}";

    private static int CountLineNumber(string text, int index)
    {
        var line = 1;
        var limit = Math.Min(index, text.Length);
        for (var i = 0; i < limit; i++)
        {
            if (text[i] == '\n') line++;
        }
        return line;
    }
}
