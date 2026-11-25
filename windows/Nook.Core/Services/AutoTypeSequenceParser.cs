using System.Text;
using Nook.Core.Models;

namespace Nook.Core.Services;

public enum AutoTypeActionKind
{
    Text,
    Tab,
    Enter,
    DelayMs
}

public sealed record AutoTypeStep(AutoTypeActionKind Kind, string? Text = null, int DelayMs = 0);

/// <summary>
/// Parses Auto-Type sequences ({USERNAME}, {PASSWORD}, {TOTP}, {TAB}, {ENTER}, {DELAY ms}) into ordered keystroke steps
/// for zero-clipboard credential entry.
/// </summary>
public static class AutoTypeSequenceParser
{
    public const string DefaultLoginTemplate = "{USERNAME}{TAB}{PASSWORD}";

    public static List<AutoTypeStep> Parse(string sequence)
    {
        var steps = new List<AutoTypeStep>();
        if (string.IsNullOrEmpty(sequence)) return steps;

        var buf = new StringBuilder();
        void FlushText()
        {
            if (buf.Length > 0)
            {
                steps.Add(new AutoTypeStep(AutoTypeActionKind.Text, buf.ToString()));
                buf.Clear();
            }
        }

        for (var i = 0; i < sequence.Length; i++)
        {
            if (sequence[i] == '{')
            {
                var close = sequence.IndexOf('}', i + 1);
                if (close > i)
                {
                    var token = sequence[(i + 1)..close].Trim();
                    var upper = token.ToUpperInvariant();
                    if (upper == "TAB")
                    {
                        FlushText();
                        steps.Add(new AutoTypeStep(AutoTypeActionKind.Tab));
                        i = close;
                        continue;
                    }
                    if (upper is "ENTER" or "RETURN")
                    {
                        FlushText();
                        steps.Add(new AutoTypeStep(AutoTypeActionKind.Enter));
                        i = close;
                        continue;
                    }
                    if (upper.StartsWith("DELAY ", StringComparison.Ordinal) &&
                        int.TryParse(upper["DELAY ".Length..].Trim(), out var ms) &&
                        ms is > 0 and <= 10_000)
                    {
                        FlushText();
                        steps.Add(new AutoTypeStep(AutoTypeActionKind.DelayMs, DelayMs: ms));
                        i = close;
                        continue;
                    }
                }
            }
            buf.Append(sequence[i]);
        }

        FlushText();
        return steps;
    }

    public static readonly (string Label, string Sequence)[] PresetTemplates =
    [
        ("Username → Tab → Password", "{USERNAME}{TAB}{PASSWORD}"),
        ("Username → Tab → Password → Enter", "{USERNAME}{TAB}{PASSWORD}{ENTER}"),
        ("Username → Tab → Password → Tab → 2FA → Enter", "{USERNAME}{TAB}{PASSWORD}{TAB}{TOTP}{ENTER}"),
        ("Username → Enter → Delay → Password → Enter", "{USERNAME}{ENTER}{DELAY 800}{PASSWORD}{ENTER}"),
        ("Password → Enter", "{PASSWORD}{ENTER}")
    ];

    /// <summary>
    /// Builds a zero-clipboard login Auto-Type sequence from a NoteItem's custom AutoTypeSequence or default username/password
    /// (plus live 6-digit TOTP and {SECRET:label} placeholders).
    /// </summary>
    public static List<AutoTypeStep>? BuildLoginSteps(
        NoteItem note,
        string? template = null,
        DateTimeOffset? now = null)
    {
        var userEntry = FindUsernameSecret(note);
        var passEntry = FindPasswordSecret(note);
        var explicitTemplate = !string.IsNullOrWhiteSpace(template) ? template.Trim() : note.AutoTypeSequence?.Trim();

        if (string.IsNullOrWhiteSpace(explicitTemplate) && userEntry is null && passEntry is null) return null;

        var totpCode = note.Secrets
            .Select(s => TotpGenerator.SnapshotFor(s, now))
            .FirstOrDefault(s => s is not null)?.Code ?? string.Empty;

        string effectiveTemplate;
        if (!string.IsNullOrWhiteSpace(explicitTemplate))
        {
            effectiveTemplate = explicitTemplate;
        }
        else if (userEntry is null && passEntry is not null)
        {
            effectiveTemplate = "{PASSWORD}";
        }
        else if (userEntry is not null && passEntry is null)
        {
            effectiveTemplate = "{USERNAME}";
        }
        else
        {
            effectiveTemplate = DefaultLoginTemplate;
        }

        var parts = ParseRawWithPlaceholders(effectiveTemplate, note, userEntry?.Value ?? string.Empty, passEntry?.Value ?? string.Empty, totpCode);
        return parts.Count > 0 ? parts : null;
    }

    public static SecretEntry? FindUsernameSecret(NoteItem note) =>
        note.Secrets.FirstOrDefault(s =>
            !string.IsNullOrWhiteSpace(s.Value) &&
            TotpGenerator.ConfigurationFor(s) is null &&
            MatchesAny(s.Label, "USERNAME", "USER", "EMAIL", "LOGIN", "HANDLE", "ACCOUNT"));

    public static SecretEntry? FindPasswordSecret(NoteItem note) =>
        note.Secrets.FirstOrDefault(s =>
            !string.IsNullOrWhiteSpace(s.Value) &&
            TotpGenerator.ConfigurationFor(s) is null &&
            MatchesAny(s.Label, "PASSWORD", "PASSWD", "PASS", "PIN"))
        ?? note.Secrets.FirstOrDefault(s =>
            !string.IsNullOrWhiteSpace(s.Value) &&
            s.IsMaskedByDefault &&
            TotpGenerator.ConfigurationFor(s) is null);

    private static List<AutoTypeStep> ParseRawWithPlaceholders(string template, NoteItem note, string username, string password, string totp)
    {
        var steps = new List<AutoTypeStep>();
        var buf = new StringBuilder();
        void Flush()
        {
            if (buf.Length > 0)
            {
                steps.Add(new AutoTypeStep(AutoTypeActionKind.Text, buf.ToString()));
                buf.Clear();
            }
        }

        for (var i = 0; i < template.Length; i++)
        {
            if (template[i] == '{')
            {
                var close = template.IndexOf('}', i + 1);
                if (close > i)
                {
                    var rawTok = template[(i + 1)..close].Trim();
                    var tok = rawTok.ToUpperInvariant();
                    switch (tok)
                    {
                        case "USERNAME":
                            buf.Append(username);
                            i = close;
                            continue;
                        case "PASSWORD":
                            buf.Append(password);
                            i = close;
                            continue;
                        case "TOTP":
                            buf.Append(totp);
                            i = close;
                            continue;
                        case "TAB":
                            Flush();
                            steps.Add(new AutoTypeStep(AutoTypeActionKind.Tab));
                            i = close;
                            continue;
                        case "ENTER":
                        case "RETURN":
                            Flush();
                            steps.Add(new AutoTypeStep(AutoTypeActionKind.Enter));
                            i = close;
                            continue;
                    }
                    if (tok.StartsWith("SECRET:", StringComparison.Ordinal))
                    {
                        var wanted = rawTok["SECRET:".Length..].Trim();
                        var found = note.Secrets.FirstOrDefault(s => string.Equals(s.Label.Trim(), wanted, StringComparison.OrdinalIgnoreCase));
                        if (found is not null) buf.Append(found.Value);
                        i = close;
                        continue;
                    }
                    if (tok.StartsWith("DELAY ", StringComparison.Ordinal) &&
                        int.TryParse(tok["DELAY ".Length..].Trim(), out var ms) && ms is > 0 and <= 10_000)
                    {
                        Flush();
                        steps.Add(new AutoTypeStep(AutoTypeActionKind.DelayMs, DelayMs: ms));
                        i = close;
                        continue;
                    }
                }
            }
            buf.Append(template[i]);
        }

        Flush();
        return steps;
    }

    private static bool MatchesAny(string label, params string[] needles)
    {
        var upper = label.ToUpperInvariant();
        return needles.Any(n => upper.Contains(n, StringComparison.Ordinal));
    }
}
