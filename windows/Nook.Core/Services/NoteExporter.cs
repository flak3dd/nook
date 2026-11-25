using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Nook.Core.Models;
using Nook.Core.Security;

namespace Nook.Core.Services;

public enum NoteExportFormat
{
    Markdown,
    PlainText
}

public enum FolderExportFormat
{
    Markdown,
    PlainText,
    DotEnv
}

public static class FolderExportFormatExtensions
{
    public static string FileExtension(this FolderExportFormat format) => format switch
    {
        FolderExportFormat.Markdown => "md",
        FolderExportFormat.PlainText => "txt",
        FolderExportFormat.DotEnv => "env",
        _ => "md"
    };

    public static string DisplayName(this FolderExportFormat format) => format switch
    {
        FolderExportFormat.Markdown => "Markdown Bundle (.md)",
        FolderExportFormat.PlainText => "Plain Text Bundle (.txt)",
        FolderExportFormat.DotEnv => "Environment File (.env)",
        _ => "Markdown Bundle (.md)"
    };
}

public static class NoteExportFormatExtensions
{
    public static string FileExtension(this NoteExportFormat format) => format switch
    {
        NoteExportFormat.Markdown => "md",
        NoteExportFormat.PlainText => "txt",
        _ => "txt"
    };

    public static string DisplayName(this NoteExportFormat format) => format switch
    {
        NoteExportFormat.Markdown => "Markdown (.md)",
        NoteExportFormat.PlainText => "Plain Text (.txt)",
        _ => "Plain Text (.txt)"
    };
}

/// <summary>
/// Renders a <see cref="NoteItem"/> into clean Markdown (.md) or Plain Text (.txt)
/// with optional redaction of masked secrets and safe filename sanitization.
/// </summary>
public static class NoteExporter
{
    public static string Render(NoteItem note, NoteExportFormat format, bool redactSecrets = false) => format switch
    {
        NoteExportFormat.Markdown => RenderMarkdown(note, redactSecrets),
        NoteExportFormat.PlainText => RenderPlainText(note, redactSecrets),
        _ => RenderPlainText(note, redactSecrets)
    };

    public static string SuggestedFilename(NoteItem note, NoteExportFormat format, bool redacted = false)
    {
        var raw = (note.Title ?? string.Empty).Trim();
        var sb = new StringBuilder(raw.Length);
        var prevDash = false;

        foreach (var ch in raw)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch) || ch is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
            {
                if (!prevDash && sb.Length > 0)
                {
                    sb.Append('-');
                    prevDash = true;
                }
            }
            else
            {
                sb.Append(ch);
                prevDash = false;
            }
        }

        var sanitized = sb.ToString().Trim('-', '.', ' ');
        if (sanitized.Length > 80)
        {
            sanitized = sanitized[..80].Trim('-', '.', ' ');
        }
        if (string.IsNullOrEmpty(sanitized))
        {
            sanitized = "nook-note";
        }
        if (redacted)
        {
            sanitized += "-redacted";
        }
        return $"{sanitized}.{format.FileExtension()}";
    }

    private static string RenderMarkdown(NoteItem note, bool redactSecrets)
    {
        var lines = new List<string>();
        var title = string.IsNullOrWhiteSpace(note.Title) ? "Untitled Note" : note.Title.Trim();

        lines.Add($"# {title}");
        lines.Add(string.Empty);
        lines.Add($"- **Category:** {note.Category.DisplayName()}");
        if (note.NormalizedFolder is { } folder)
        {
            lines.Add($"- **Folder:** {folder}");
        }
        if (note.IsPinned)
        {
            lines.Add("- **Pinned:** Yes");
        }
        lines.Add($"- **Updated:** {FormatUtc(note.UpdatedAt)}");

        var trimmedBody = (note.Body ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(trimmedBody))
        {
            lines.Add(string.Empty);
            lines.Add(trimmedBody);
        }

        if (note.Secrets.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("## Secrets & Keys");

            var singleLine = new List<(string Label, string Value, string Details)>();
            var multiLine = new List<(string Label, string Value, string Details)>();

            foreach (var entry in note.Secrets)
            {
                var label = string.IsNullOrWhiteSpace(entry.Label) ? "Secret" : entry.Label.Trim();
                var value = DisplayValue(entry, redactSecrets);
                var details = entry.ExpiresAt.HasValue ? $"Expires {FormatDateOnly(entry.ExpiresAt.Value)}" : string.Empty;

                if (value.Contains('\n') || value.Contains('\r'))
                {
                    multiLine.Add((label, value, details));
                }
                else
                {
                    singleLine.Add((label, value, details));
                }
            }

            if (singleLine.Count > 0)
            {
                var includeDetails = singleLine.Any(s => !string.IsNullOrEmpty(s.Details));
                lines.Add(string.Empty);
                if (includeDetails)
                {
                    lines.Add("| Label | Value | Details |");
                    lines.Add("| --- | --- | --- |");
                    foreach (var item in singleLine)
                    {
                        lines.Add($"| {EscapeTableCell(item.Label)} | {MarkdownCodeSpan(item.Value)} | {EscapeTableCell(item.Details)} |");
                    }
                }
                else
                {
                    lines.Add("| Label | Value |");
                    lines.Add("| --- | --- |");
                    foreach (var item in singleLine)
                    {
                        lines.Add($"| {EscapeTableCell(item.Label)} | {MarkdownCodeSpan(item.Value)} |");
                    }
                }
            }

            foreach (var item in multiLine)
            {
                lines.Add(string.Empty);
                var suffix = string.IsNullOrEmpty(item.Details) ? string.Empty : $" ({item.Details})";
                lines.Add($"### {item.Label}{suffix}");
                lines.Add(string.Empty);
                var fence = item.Value.Contains("```", StringComparison.Ordinal) ? "~~~~" : "```";
                lines.Add($"{fence}text");
                lines.Add(item.Value);
                lines.Add(fence);
            }
        }

        return string.Join("\n", lines) + "\n";
    }

    private static string RenderPlainText(NoteItem note, bool redactSecrets)
    {
        var lines = new List<string>();
        var title = string.IsNullOrWhiteSpace(note.Title) ? "Untitled Note" : note.Title.Trim();

        lines.Add(title);
        lines.Add(new string('=', Math.Max(title.Length, 16)));
        lines.Add($"Category: {note.Category.DisplayName()}");
        if (note.NormalizedFolder is { } folder)
        {
            lines.Add($"Folder:   {folder}");
        }
        if (note.IsPinned)
        {
            lines.Add("Pinned:   Yes");
        }
        lines.Add($"Updated:  {FormatUtc(note.UpdatedAt)}");

        var trimmedBody = (note.Body ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(trimmedBody))
        {
            lines.Add(string.Empty);
            lines.Add(trimmedBody);
        }

        if (note.Secrets.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("--- Secrets & Keys ---");
            foreach (var entry in note.Secrets)
            {
                var label = string.IsNullOrWhiteSpace(entry.Label) ? "Secret" : entry.Label.Trim();
                var value = DisplayValue(entry, redactSecrets);
                var expiryTag = entry.ExpiresAt.HasValue ? $" [Expires {FormatDateOnly(entry.ExpiresAt.Value)}]" : string.Empty;

                if (value.Contains('\n') || value.Contains('\r'))
                {
                    lines.Add($"{label}:{expiryTag}");
                    foreach (var sub in value.Replace("\r\n", "\n").Split('\n'))
                    {
                        lines.Add($"  {sub}");
                    }
                }
                else
                {
                    lines.Add($"{label}: {value}{expiryTag}");
                }
            }
        }

        return string.Join("\n", lines) + "\n";
    }

    private static string DisplayValue(SecretEntry entry, bool redactSecrets)
    {
        if (string.IsNullOrWhiteSpace(entry.Value))
        {
            return "(empty)";
        }
        if (redactSecrets && entry.IsMaskedByDefault)
        {
            return "•••••••• (redacted)";
        }
        return entry.Value;
    }

    private static string EscapeTableCell(string text) => text.Replace("|", "\\|");

    private static string MarkdownCodeSpan(string value)
    {
        var escaped = EscapeTableCell(value);
        return escaped.Contains('`') ? $"`` {escaped} ``" : $"`{escaped}`";
    }

    private static string FormatUtc(DateTimeOffset date) =>
        date.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    private static string FormatDateOnly(DateTimeOffset date) =>
        date.ToUniversalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string RenderFolderBundle(
        IEnumerable<NoteItem> notes,
        string folderName,
        FolderExportFormat format,
        bool redactSecrets = false)
    {
        if (redactSecrets && format == FolderExportFormat.DotEnv)
            throw new NotSupportedException("Redacted dotenv exports are not supported; no file was exported.");

        var active = notes
            .Where(n => !n.IsTrashed && string.Equals(n.NormalizedFolder, folderName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(n => n.UpdatedAt)
            .ToList();

        var nowText = FormatUtc(DateTimeOffset.UtcNow);
        if (format == FolderExportFormat.Markdown)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"# Folder: {folderName}");
            sb.AppendLine();
            sb.AppendLine($"- **Notes:** {active.Count}");
            sb.AppendLine($"- **Exported:** {nowText}");
            sb.AppendLine();
            sb.AppendLine("---");
            foreach (var note in active)
            {
                sb.AppendLine();
                sb.AppendLine(Render(note, NoteExportFormat.Markdown, redactSecrets).TrimEnd());
                sb.AppendLine();
                sb.AppendLine("---");
            }
            return sb.ToString();
        }
        if (format == FolderExportFormat.PlainText)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"FOLDER: {folderName}");
            sb.AppendLine(new string('#', Math.Max(folderName.Length + 8, 24)));
            sb.AppendLine($"Notes: {active.Count} | Exported: {nowText}");
            sb.AppendLine();
            foreach (var note in active)
            {
                sb.AppendLine(Render(note, NoteExportFormat.PlainText, redactSecrets).TrimEnd());
                sb.AppendLine();
                sb.AppendLine("----------------------------------------");
                sb.AppendLine();
            }
            return sb.ToString();
        }

        var envSb = new StringBuilder();
        envSb.AppendLine($"# Nook Folder Export: {folderName} ({nowText})");
        foreach (var note in active)
        {
            var lines = note.AsDotEnvLines(includeEmpty: false);
            if (string.IsNullOrWhiteSpace(lines)) continue;
            envSb.AppendLine();
            envSb.AppendLine($"# {note.Title}");
            envSb.AppendLine(lines);
        }
        return envSb.ToString();
    }

    public static string SuggestedFolderFilename(string folderName, FolderExportFormat format, bool redacted = false)
    {
        var stem = Path.GetFileNameWithoutExtension(SuggestedFilename(new NoteItem { Title = folderName }, NoteExportFormat.PlainText, redacted));
        return $"{stem}.{format.FileExtension()}";
    }

    public static string RenderEmergencyRecoverySheetHtml(
        VaultDocument document,
        VaultEnvelopeHeader? header,
        string vaultPath,
        byte[]? keyfileBytes = null,
        bool includeTotpQrCodes = true,
        DateTimeOffset? now = null)
    {
        var stamp = now ?? DateTimeOffset.UtcNow;
        var activeNotes = document.Notes.Where(n => !n.IsTrashed).ToList();

        var kdfLabel = header is null
            ? "AES-256-GCM"
            : header.Protection == VaultProtectionMode.Keychain
                ? "AES-256-GCM (Windows DPAPI)"
                : header.EffectiveKdf == VaultKdfAlgorithm.Argon2id
                    ? $"NOOKv{header.Version} Argon2id ({header.MemoryKiB ?? VaultCrypto.DefaultArgon2MemoryKiB} KiB, t={header.TimeCost ?? VaultCrypto.DefaultArgon2TimeCost}, p={header.Parallelism ?? 1})"
                    : $"NOOKv{header.Version} PBKDF2-SHA256 ({header.Iterations ?? VaultCrypto.DefaultPbkdf2Iterations} iterations)";

        var keyfileFp = keyfileBytes is { Length: > 0 }
            ? $"Required · SHA-256: {Convert.ToHexString(SHA256.HashData(keyfileBytes)).ToLowerInvariant()}"
            : header?.IsKeyfileRequired == true ? "Required (load keyfile to display fingerprint)" : "Not enabled";

        var totpSb = new StringBuilder();
        if (includeTotpQrCodes)
        {
            foreach (var note in activeNotes)
            {
                foreach (var entry in note.Secrets)
                {
                    var cfg = TotpGenerator.ConfigurationFor(entry);
                    if (cfg is null) continue;
                    var raw = entry.Value.Trim();
                    string otpUri;
                    if (raw.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase))
                    {
                        otpUri = raw;
                    }
                    else
                    {
                        var issuer = Uri.EscapeDataString(string.IsNullOrWhiteSpace(note.Title) ? "Nook" : note.Title);
                        var label = Uri.EscapeDataString(string.IsNullOrWhiteSpace(entry.Label) ? "2FA" : entry.Label);
                        otpUri = $"otpauth://totp/{issuer}:{label}?secret={raw.Replace(" ", string.Empty)}&issuer={issuer}&digits={cfg.Digits}&period={cfg.Period}";
                    }

                    string svg;
                    try { svg = QrCodeCodec.RenderSvg(otpUri, pixelSize: 120); }
                    catch { svg = "<div class='qr-fallback'>QR unavailable</div>"; }

                    var folderSuffix = note.NormalizedFolder is not null ? $" · {WebUtility.HtmlEncode(note.NormalizedFolder)}" : string.Empty;
                    totpSb.Append($"""
                    <div class="qr-card">
                      <div class="qr-box">{svg}</div>
                      <div class="qr-meta">
                        <div class="qr-title">{WebUtility.HtmlEncode(note.Title)}</div>
                        <div class="qr-label">{WebUtility.HtmlEncode(entry.Label)}{folderSuffix}</div>
                        <div class="qr-uri">{WebUtility.HtmlEncode(otpUri)}</div>
                      </div>
                    </div>
                    """);
                }
            }
        }

        var rowsSb = new StringBuilder();
        foreach (var grp in activeNotes.GroupBy(n => n.NormalizedFolder ?? "(Unfiled)", StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var items = grp.ToList();
            var secCount = items.Sum(x => x.Secrets.Count);
            var fileCount = items.Sum(x => x.Attachments.Count);
            var titles = string.Join(", ", items.Take(6).Select(x => x.Title));
            rowsSb.AppendLine($"<tr><td><strong>{WebUtility.HtmlEncode(grp.Key)}</strong></td><td>{items.Count}</td><td>{secCount}</td><td>{fileCount}</td><td>{WebUtility.HtmlEncode(titles)}</td></tr>");
        }

        var totpSection = totpSb.Length > 0
            ? $"<h2>2FA Authenticator Backup QR Codes</h2><div class=\"qr-grid\">{totpSb}</div>"
            : string.Empty;

        return $$"""
        <!DOCTYPE html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <title>Nook Emergency Recovery Sheet</title>
        <style>
          body { font-family: "Segoe UI", -apple-system, BlinkMacSystemFont, sans-serif; color: #1f1b24; max-width: 860px; margin: 28px auto; padding: 0 20px; line-height: 1.45; }
          .header { border-bottom: 2px solid #d46a92; padding-bottom: 12px; margin-bottom: 18px; display: flex; justify-content: space-between; align-items: baseline; }
          .header h1 { margin: 0; font-size: 22px; color: #8c234d; }
          .stamp { font-size: 12px; color: #665e70; }
          .warning { background: #fff4f7; border: 1px solid #f0b8cb; border-left: 4px solid #c23b72; padding: 10px 14px; border-radius: 6px; font-size: 12.5px; margin-bottom: 18px; }
          .grid { display: grid; grid-template-columns: 1fr 1fr; gap: 12px; margin-bottom: 18px; }
          .box { border: 1px solid #dfd6e3; border-radius: 8px; padding: 11px 14px; background: #faf8fc; }
          .box h3 { margin: 0 0 6px 0; font-size: 12px; text-transform: uppercase; letter-spacing: 0.6px; color: #615a70; }
          .mono { font-family: Consolas, ui-monospace, monospace; font-size: 11.5px; word-break: break-all; }
          .write-line { border-bottom: 1px dashed #9e92aa; height: 26px; margin-top: 6px; }
          table { width: 100%; border-collapse: collapse; font-size: 12.5px; margin-bottom: 20px; }
          th, td { border: 1px solid #e2dae8; padding: 7px 9px; text-align: left; }
          th { background: #f6eff8; font-weight: 600; }
          .qr-grid { display: grid; grid-template-columns: 1fr 1fr; gap: 12px; }
          .qr-card { display: flex; gap: 10px; border: 1px solid #dfd6e3; border-radius: 8px; padding: 10px; break-inside: avoid; align-items: center; }
          .qr-box svg { display: block; border: 1px solid #eee; }
          .qr-title { font-weight: 600; font-size: 13px; }
          .qr-label { font-size: 11.5px; color: #615a70; margin-bottom: 4px; }
          .qr-uri { font-family: Consolas, monospace; font-size: 9.5px; color: #555; word-break: break-all; }
          @media print { body { margin: 0; } }
        </style>
        </head>
        <body>
          <div class="header">
            <h1>Nook Vault — Emergency Recovery Sheet</h1>
            <span class="stamp">Generated {{WebUtility.HtmlEncode(FormatUtc(stamp))}} · Nook v{{AppSettings.AppVersion}}</span>
          </div>
          <div class="warning">
            <strong>Store Offline Only:</strong> Print this sheet and place it in a physical safe or fireproof folder. Delete the temporary HTML file after printing if it contains 2FA QR recovery seeds.
          </div>
          <div class="grid">
            <div class="box">
              <h3>Vault Location &amp; Encryption</h3>
              <div><strong>Path:</strong> <span class="mono">{{WebUtility.HtmlEncode(vaultPath)}}</span></div>
              <div><strong>Cipher / KDF:</strong> <span class="mono">{{WebUtility.HtmlEncode(kdfLabel)}}</span></div>
              <div><strong>2FA Keyfile:</strong> <span class="mono">{{WebUtility.HtmlEncode(keyfileFp)}}</span></div>
            </div>
            <div class="box">
              <h3>Master Password Hint (Handwritten)</h3>
              <div style="font-size:11.5px;color:#615a70;">Write your password hint or split recovery phrase by hand after printing:</div>
              <div class="write-line"></div>
              <div class="write-line"></div>
            </div>
          </div>
          <h2>Vault Inventory ({{activeNotes.Count}} active notes)</h2>
          <table>
            <thead><tr><th>Folder</th><th>Notes</th><th>Secrets</th><th>Files</th><th>Cards</th></tr></thead>
            <tbody>{{rowsSb}}</tbody>
          </table>
          {{totpSection}}
        </body>
        </html>
        """;
    }
}
