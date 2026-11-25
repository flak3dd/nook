using System.Text.RegularExpressions;

namespace Nook.Core.Services;

public enum MarkdownBlockKind
{
    Heading,
    Checklist,
    Bullet,
    CodeBlock,
    Divider,
    Paragraph
}

public sealed record MarkdownBlock(
    MarkdownBlockKind Kind,
    string Text,
    int Level = 0,
    int LineIndex = -1,
    bool IsChecked = false,
    string? Language = null);

/// <summary>
/// Zero-dependency Markdown parser &amp; interactive checklist toggle helper shared across Windows apps and tests.
/// </summary>
public static partial class MarkdownNoteRenderer
{
    [GeneratedRegex(@"https?://[^\s\)\]>]+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    public static List<MarkdownBlock> ParseBlocks(string markdown)
    {
        var normalized = (markdown ?? string.Empty).Replace("\r\n", "\n");
        var lines = normalized.Split('\n');
        var blocks = new List<MarkdownBlock>();

        var i = 0;
        while (i < lines.Length)
        {
            var line = lines[i];
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                i++;
                continue;
            }

            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                var fence = trimmed[..3];
                var lang = trimmed[3..].Trim();
                i++;
                var codeLines = new List<string>();
                while (i < lines.Length)
                {
                    if (lines[i].Trim().StartsWith(fence, StringComparison.Ordinal))
                    {
                        i++;
                        break;
                    }
                    codeLines.Add(lines[i]);
                    i++;
                }
                blocks.Add(new MarkdownBlock(
                    MarkdownBlockKind.CodeBlock,
                    string.Join("\n", codeLines),
                    Language: string.IsNullOrEmpty(lang) ? null : lang));
                continue;
            }

            if (trimmed is "---" or "***" or "___")
            {
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Divider, string.Empty));
                i++;
                continue;
            }

            if (trimmed.StartsWith('#'))
            {
                var level = 0;
                while (level < trimmed.Length && trimmed[level] == '#') level++;
                if (level is >= 1 and <= 3 && trimmed.Length > level && trimmed[level] == ' ')
                {
                    blocks.Add(new MarkdownBlock(MarkdownBlockKind.Heading, trimmed[(level + 1)..].Trim(), Level: level));
                    i++;
                    continue;
                }
            }

            if (TryParseChecklist(trimmed, out var isChecked, out var chkText))
            {
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Checklist, chkText, LineIndex: i, IsChecked: isChecked));
                i++;
                continue;
            }

            if ((trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal) || trimmed.StartsWith("• ", StringComparison.Ordinal)) && trimmed.Length > 2)
            {
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Bullet, trimmed[2..].Trim()));
                i++;
                continue;
            }

            var para = new List<string> { line };
            i++;
            while (i < lines.Length)
            {
                var nextTrim = lines[i].Trim();
                if (string.IsNullOrEmpty(nextTrim) ||
                    nextTrim.StartsWith('#') ||
                    nextTrim.StartsWith("```", StringComparison.Ordinal) ||
                    nextTrim.StartsWith("~~~", StringComparison.Ordinal) ||
                    nextTrim.StartsWith("- ", StringComparison.Ordinal) ||
                    nextTrim.StartsWith("* ", StringComparison.Ordinal) ||
                    nextTrim is "---" or "***")
                {
                    break;
                }
                para.Add(lines[i]);
                i++;
            }
            blocks.Add(new MarkdownBlock(MarkdownBlockKind.Paragraph, string.Join("\n", para)));
        }

        return blocks;
    }

    public static string ToggleChecklistItem(string markdown, int lineIndex)
    {
        var useCrlf = markdown.Contains("\r\n", StringComparison.Ordinal);
        var normalized = markdown.Replace("\r\n", "\n");
        var lines = normalized.Split('\n');
        if (lineIndex < 0 || lineIndex >= lines.Length) return markdown;

        var line = lines[lineIndex];
        var idxUnchecked = line.IndexOf("[ ]", StringComparison.Ordinal);
        if (idxUnchecked >= 0)
        {
            lines[lineIndex] = string.Concat(line.AsSpan(0, idxUnchecked), "[x]", line.AsSpan(idxUnchecked + 3));
        }
        else
        {
            var idxChecked = line.IndexOf("[x]", StringComparison.OrdinalIgnoreCase);
            if (idxChecked >= 0)
            {
                lines[lineIndex] = string.Concat(line.AsSpan(0, idxChecked), "[ ]", line.AsSpan(idxChecked + 3));
            }
        }

        var joined = string.Join("\n", lines);
        return useCrlf ? joined.Replace("\n", "\r\n") : joined;
    }

    public static List<string> ExtractLinks(string text)
    {
        var list = new List<string>();
        foreach (Match m in UrlRegex().Matches(text ?? string.Empty))
        {
            list.Add(m.Value.TrimEnd('.', ',', ';'));
        }
        return list;
    }

    private static bool TryParseChecklist(string trimmed, out bool isChecked, out string text)
    {
        (string Prefix, bool Checked)[] prefixes =
        [
            ("- [ ] ", false), ("* [ ] ", false),
            ("- [x] ", true), ("- [X] ", true),
            ("* [x] ", true), ("* [X] ", true),
            ("- [ ]", false), ("- [x]", true), ("- [X]", true)
        ];
        foreach (var (prefix, chk) in prefixes)
        {
            if (trimmed.StartsWith(prefix, StringComparison.Ordinal))
            {
                isChecked = chk;
                text = trimmed[prefix.Length..].Trim();
                return true;
            }
        }
        isChecked = false;
        text = string.Empty;
        return false;
    }
}
