using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Nook.Core.Models;

namespace Nook.Core.Services;

public enum VaultImportFormat
{
    BitwardenJson,
    BitwardenCsv,
    OnePassword1Pux,
    OnePasswordCsv,
    KeePassXml,
    BrowserCsv
}

public static class VaultImportFormatExtensions
{
    public static string DisplayName(this VaultImportFormat fmt) => fmt switch
    {
        VaultImportFormat.BitwardenJson => "Bitwarden JSON",
        VaultImportFormat.BitwardenCsv => "Bitwarden CSV",
        VaultImportFormat.OnePassword1Pux => "1Password (.1pux)",
        VaultImportFormat.OnePasswordCsv => "1Password CSV",
        VaultImportFormat.KeePassXml => "KeePass 2.x XML",
        VaultImportFormat.BrowserCsv => "Browser CSV (Chrome / Edge / Firefox)",
        _ => "Unknown"
    };
}

public sealed record VaultImportResult(
    VaultImportFormat DetectedFormat,
    List<NoteItem> Notes,
    int SkippedDuplicates,
    int TotalParsed);

/// <summary>
/// Offline zero-dependency importer for Bitwarden JSON/CSV, 1Password CSV/.1pux, KeePass 2.x XML, and Chrome/Edge/Firefox CSV.
/// </summary>
public static class VaultImporter
{
    public static VaultImportResult ImportFile(string filePath, string? targetFolder = null, IEnumerable<NoteItem>? existingNotes = null)
    {
        if (filePath.EndsWith(".1pux", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(filePath);
            var entry = zip.GetEntry("export.data")
                ?? throw new InvalidDataException("1Password .1pux archive does not contain export.data.");
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            return ImportContent(reader.ReadToEnd(), targetFolder, existingNotes);
        }

        var text = File.ReadAllText(filePath, Encoding.UTF8);
        return ImportContent(text, targetFolder, existingNotes);
    }

    public static VaultImportResult ImportContent(string rawText, string? targetFolder = null, IEnumerable<NoteItem>? existingNotes = null)
    {
        var cleaned = (rawText ?? string.Empty).TrimStart('\uFEFF').Trim();
        if (string.IsNullOrEmpty(cleaned))
        {
            throw new InvalidDataException("Import file is empty.");
        }

        VaultImportFormat format;
        List<NoteItem> parsed;

        if (cleaned.StartsWith('{'))
        {
            using var jd = JsonDocument.Parse(cleaned);
            var root = jd.RootElement;
            if (root.TryGetProperty("accounts", out _))
            {
                format = VaultImportFormat.OnePassword1Pux;
                parsed = Parse1PuxJson(root, targetFolder);
            }
            else if (root.TryGetProperty("items", out _))
            {
                format = VaultImportFormat.BitwardenJson;
                parsed = ParseBitwardenJson(root, targetFolder);
            }
            else
            {
                throw new InvalidDataException("Unrecognized JSON password export format.");
            }
        }
        else if (cleaned.StartsWith('<') && cleaned.Contains("KeePassFile", StringComparison.Ordinal))
        {
            format = VaultImportFormat.KeePassXml;
            parsed = ParseKeePassXml(cleaned, targetFolder);
        }
        else
        {
            var rows = ParseCsv(cleaned);
            if (rows.Count < 2)
            {
                throw new InvalidDataException("CSV file does not contain header + data rows.");
            }
            var headers = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
            if (headers.Contains("login_username") || headers.Contains("login_password"))
                format = VaultImportFormat.BitwardenCsv;
            else if (headers.Contains("onetimepassword") || headers.Contains("one-time password") || (headers.Contains("title") && headers.Contains("website")))
                format = VaultImportFormat.OnePasswordCsv;
            else if (headers.Contains("username") || headers.Contains("password") || headers.Contains("url"))
                format = VaultImportFormat.BrowserCsv;
            else
                throw new InvalidDataException("Could not detect password CSV headers (Bitwarden, 1Password, or Chrome/Edge/Firefox).");

            var defaultFolder = !string.IsNullOrWhiteSpace(targetFolder) ? targetFolder.Trim() : DefaultFolder(format);
            parsed = ParseCsvRows(rows, headers, defaultFolder);
        }

        var (kept, skipped) = Deduplicate(parsed, existingNotes ?? []);
        return new VaultImportResult(format, kept, skipped, parsed.Count);
    }

    private static string DefaultFolder(VaultImportFormat fmt) => fmt switch
    {
        VaultImportFormat.BitwardenJson or VaultImportFormat.BitwardenCsv => "Bitwarden Import",
        VaultImportFormat.OnePassword1Pux or VaultImportFormat.OnePasswordCsv => "1Password Import",
        VaultImportFormat.KeePassXml => "KeePass Import",
        _ => "Browser Passwords"
    };

    private static List<NoteItem> Parse1PuxJson(JsonElement root, string? defaultFolder)
    {
        var list = new List<NoteItem>();
        if (!root.TryGetProperty("accounts", out var accounts) || accounts.ValueKind != JsonValueKind.Array) return list;
        foreach (var acct in accounts.EnumerateArray())
        {
            if (!acct.TryGetProperty("vaults", out var vaults) || vaults.ValueKind != JsonValueKind.Array) continue;
            foreach (var vault in vaults.EnumerateArray())
            {
                var vaultName = vault.TryGetProperty("attrs", out var attrs) ? GetStr(attrs, "name") : null;
                var folder = NonEmpty(defaultFolder) ?? NonEmpty(vaultName) ?? "1Password Import";
                if (!vault.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) continue;

                foreach (var item in items.EnumerateArray())
                {
                    var overview = item.TryGetProperty("overview", out var ov) ? ov : default;
                    var details = item.TryGetProperty("details", out var dt) ? dt : default;
                    var title = NonEmpty(GetStr(overview, "title")) ?? "1Password Item";
                    var url = NonEmpty(GetStr(overview, "url"));
                    var body = GetStr(details, "notesPlain") ?? string.Empty;

                    var secrets = new List<SecretEntry>();
                    if (url is not null) secrets.Add(new SecretEntry { Label = "URL", Value = url, IsMaskedByDefault = false });

                    if (details.ValueKind == JsonValueKind.Object && details.TryGetProperty("loginFields", out var lf) && lf.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var f in lf.EnumerateArray())
                        {
                            var val = GetStr(f, "value");
                            if (string.IsNullOrEmpty(val)) continue;
                            var desig = (GetStr(f, "designation") ?? string.Empty).ToLowerInvariant();
                            var name = NonEmpty(GetStr(f, "name")) ?? (desig == "password" ? "Password" : "Username");
                            var label = desig == "username" ? "Username" : desig == "password" ? "Password" : name;
                            var masked = desig == "password" || GetStr(f, "fieldType") == "P";
                            secrets.Add(new SecretEntry { Label = label, Value = val, IsMaskedByDefault = masked });
                        }
                    }

                    if (details.ValueKind == JsonValueKind.Object && details.TryGetProperty("sections", out var secs) && secs.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var sec in secs.EnumerateArray())
                        {
                            if (!sec.TryGetProperty("fields", out var flds) || flds.ValueKind != JsonValueKind.Array) continue;
                            foreach (var fld in flds.EnumerateArray())
                            {
                                var label = NonEmpty(GetStr(fld, "title")) ?? "Field";
                                if (!fld.TryGetProperty("value", out var vo) || vo.ValueKind != JsonValueKind.Object) continue;
                                if (NonEmpty(GetStr(vo, "totp")) is { } totp)
                                    secrets.Add(new SecretEntry { Label = "2FA (TOTP)", Value = totp, IsMaskedByDefault = true });
                                else if (NonEmpty(GetStr(vo, "concealed")) is { } c)
                                    secrets.Add(new SecretEntry { Label = label, Value = c, IsMaskedByDefault = true });
                                else if (NonEmpty(GetStr(vo, "string")) is { } s)
                                    secrets.Add(new SecretEntry { Label = label, Value = s, IsMaskedByDefault = false });
                            }
                        }
                    }

                    list.Add(new NoteItem
                    {
                        Title = title,
                        Folder = folder,
                        Category = secrets.Count == 0 ? NoteCategory.Note : NoteCategory.Login,
                        Body = body,
                        Secrets = secrets
                    });
                }
            }
        }
        return list;
    }

    private static List<NoteItem> ParseBitwardenJson(JsonElement root, string? defaultFolder)
    {
        var folders = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("folders", out var fArr) && fArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in fArr.EnumerateArray())
            {
                var id = GetStr(f, "id");
                var name = GetStr(f, "name");
                if (id is not null && name is not null) folders[id] = name;
            }
        }

        var list = new List<NoteItem>();
        if (!root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return list;

        foreach (var item in items.EnumerateArray())
        {
            var title = NonEmpty(GetStr(item, "name")) ?? "Bitwarden Item";
            var folderId = GetStr(item, "folderId");
            var folder = NonEmpty(defaultFolder) ?? (folderId is not null && folders.TryGetValue(folderId, out var fn) ? fn : null) ?? "Bitwarden Import";
            var body = GetStr(item, "notes") ?? string.Empty;
            var secrets = new List<SecretEntry>();

            if (item.TryGetProperty("login", out var login) && login.ValueKind == JsonValueKind.Object)
            {
                if (login.TryGetProperty("uris", out var uris) && uris.ValueKind == JsonValueKind.Array)
                {
                    var firstUri = uris.EnumerateArray().Select(u => NonEmpty(GetStr(u, "uri"))).FirstOrDefault(u => u is not null);
                    if (firstUri is not null) secrets.Add(new SecretEntry { Label = "URL", Value = firstUri, IsMaskedByDefault = false });
                }
                if (NonEmpty(GetStr(login, "username")) is { } u) secrets.Add(new SecretEntry { Label = "Username", Value = u, IsMaskedByDefault = false });
                if (NonEmpty(GetStr(login, "password")) is { } p) secrets.Add(new SecretEntry { Label = "Password", Value = p, IsMaskedByDefault = true });
                if (NonEmpty(GetStr(login, "totp")) is { } t) secrets.Add(new SecretEntry { Label = "2FA (TOTP)", Value = t, IsMaskedByDefault = true });
            }

            if (item.TryGetProperty("card", out var card) && card.ValueKind == JsonValueKind.Object)
            {
                if (NonEmpty(GetStr(card, "number")) is { } num) secrets.Add(new SecretEntry { Label = "Card Number", Value = num, IsMaskedByDefault = true });
                if (NonEmpty(GetStr(card, "code")) is { } cvv) secrets.Add(new SecretEntry { Label = "CVV", Value = cvv, IsMaskedByDefault = true });
            }

            if (item.TryGetProperty("fields", out var flds) && flds.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in flds.EnumerateArray())
                {
                    var name = NonEmpty(GetStr(f, "name"));
                    var val = NonEmpty(GetStr(f, "value"));
                    if (name is null || val is null) continue;
                    var isHidden = f.TryGetProperty("type", out var tp) && tp.ValueKind == JsonValueKind.Number && tp.GetInt32() == 1;
                    secrets.Add(new SecretEntry { Label = name, Value = val, IsMaskedByDefault = isHidden });
                }
            }

            var typeCode = item.TryGetProperty("type", out var tc) && tc.ValueKind == JsonValueKind.Number ? tc.GetInt32() : 1;
            var cat = typeCode == 3 ? NoteCategory.Finance : typeCode == 2 ? NoteCategory.Note : NoteCategory.Login;
            list.Add(new NoteItem { Title = title, Folder = folder, Category = cat, Body = body, Secrets = secrets });
        }
        return list;
    }

    private static List<NoteItem> ParseKeePassXml(string xml, string? defaultFolder)
    {
        var list = new List<NoteItem>();
        var doc = XDocument.Parse(xml);
        var rootGroup = doc.Root?.Element("Root")?.Element("Group");
        if (rootGroup is null) return list;

        void WalkGroup(XElement group)
        {
            var gName = group.Element("Name")?.Value?.Trim() ?? "KeePass Import";
            if (gName.Contains("recycle bin", StringComparison.OrdinalIgnoreCase)) return;

            foreach (var entry in group.Elements("Entry"))
            {
                var fields = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var strEl in entry.Elements("String"))
                {
                    var k = strEl.Element("Key")?.Value?.Trim();
                    var v = strEl.Element("Value")?.Value;
                    if (!string.IsNullOrEmpty(k) && v is not null) fields[k] = v;
                }

                var title = NonEmpty(fields.GetValueOrDefault("Title")) ?? NonEmpty(fields.GetValueOrDefault("URL")) ?? "KeePass Entry";
                var folder = NonEmpty(defaultFolder) ?? gName;
                var body = fields.GetValueOrDefault("Notes") ?? string.Empty;
                var secrets = new List<SecretEntry>();

                if (NonEmpty(fields.GetValueOrDefault("URL")) is { } url) secrets.Add(new SecretEntry { Label = "URL", Value = url, IsMaskedByDefault = false });
                if (NonEmpty(fields.GetValueOrDefault("UserName")) is { } u) secrets.Add(new SecretEntry { Label = "Username", Value = u, IsMaskedByDefault = false });
                if (NonEmpty(fields.GetValueOrDefault("Password")) is { } p) secrets.Add(new SecretEntry { Label = "Password", Value = p, IsMaskedByDefault = true });
                var otp = NonEmpty(fields.GetValueOrDefault("otp")) ?? NonEmpty(fields.GetValueOrDefault("TOTP Seed"));
                if (otp is not null) secrets.Add(new SecretEntry { Label = "2FA (TOTP)", Value = otp, IsMaskedByDefault = true });

                foreach (var kv in fields.OrderBy(k => k.Key, StringComparer.Ordinal))
                {
                    if (kv.Key is "Title" or "UserName" or "Password" or "URL" or "Notes" or "otp" or "TOTP Seed") continue;
                    if (NonEmpty(kv.Value) is { } cv) secrets.Add(new SecretEntry { Label = kv.Key, Value = cv, IsMaskedByDefault = true });
                }

                list.Add(new NoteItem
                {
                    Title = title,
                    Folder = folder,
                    Category = secrets.Count == 0 ? NoteCategory.Note : NoteCategory.Login,
                    Body = body,
                    Secrets = secrets
                });
            }

            foreach (var sub in group.Elements("Group")) WalkGroup(sub);
        }

        WalkGroup(rootGroup);
        return list;
    }

    private static List<NoteItem> ParseCsvRows(List<List<string>> rows, List<string> headers, string defaultFolder)
    {
        string? Col(List<string> row, params string[] names)
        {
            foreach (var n in names)
            {
                var idx = headers.IndexOf(n);
                if (idx >= 0 && idx < row.Count && NonEmpty(row[idx]) is { } val) return val;
            }
            return null;
        }

        var list = new List<NoteItem>();
        for (var r = 1; r < rows.Count; r++)
        {
            var row = rows[r];
            if (row.All(string.IsNullOrWhiteSpace)) continue;

            var url = Col(row, "login_uri", "url", "website", "origin");
            var user = Col(row, "login_username", "username", "user", "email");
            var pass = Col(row, "login_password", "password");
            var totp = Col(row, "login_totp", "totp", "otp", "onetimepassword", "one-time password");
            var body = Col(row, "notes", "note") ?? string.Empty;
            var folder = Col(row, "folder", "grouping", "vault") ?? defaultFolder;

            var title = Col(row, "name", "title")
                ?? (url is not null && Uri.TryCreate(url, UriKind.Absolute, out var u) && !string.IsNullOrEmpty(u.Host) ? u.Host : null)
                ?? url
                ?? user
                ?? "Imported Login";

            var secrets = new List<SecretEntry>();
            if (url is not null) secrets.Add(new SecretEntry { Label = "URL", Value = url, IsMaskedByDefault = false });
            if (user is not null) secrets.Add(new SecretEntry { Label = "Username", Value = user, IsMaskedByDefault = false });
            if (pass is not null) secrets.Add(new SecretEntry { Label = "Password", Value = pass, IsMaskedByDefault = true });
            if (totp is not null) secrets.Add(new SecretEntry { Label = "2FA (TOTP)", Value = totp, IsMaskedByDefault = true });

            if (secrets.Count == 0 && string.IsNullOrWhiteSpace(body)) continue;
            list.Add(new NoteItem { Title = title, Folder = folder, Category = secrets.Count == 0 ? NoteCategory.Note : NoteCategory.Login, Body = body, Secrets = secrets });
        }
        return list;
    }

    public static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else field.Append(ch);
            }
            else
            {
                if (ch == '"' && field.Length == 0) inQuotes = true;
                else if (ch == ',') { row.Add(field.ToString()); field.Clear(); }
                else if (ch == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                    row.Add(field.ToString()); field.Clear();
                    rows.Add(row); row = [];
                }
                else if (ch == '\n')
                {
                    row.Add(field.ToString()); field.Clear();
                    rows.Add(row); row = [];
                }
                else field.Append(ch);
            }
        }
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row);
        }
        return rows;
    }

    private static (List<NoteItem> Kept, int Skipped) Deduplicate(List<NoteItem> incoming, IEnumerable<NoteItem> existing)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in existing.Where(n => !n.IsTrashed)) seen.Add(Fingerprint(e));
        var kept = new List<NoteItem>();
        var skipped = 0;
        foreach (var n in incoming)
        {
            var fp = Fingerprint(n);
            if (!seen.Add(fp)) skipped++;
            else kept.Add(n);
        }
        return (kept, skipped);
    }

    private static string Fingerprint(NoteItem n)
    {
        var t = (n.Title ?? string.Empty).Trim().ToLowerInvariant();
        var u = n.Secrets.FirstOrDefault(s => s.Label.Contains("user", StringComparison.OrdinalIgnoreCase))?.Value.ToLowerInvariant() ?? string.Empty;
        var p = n.Secrets.FirstOrDefault(s => s.Label.Contains("pass", StringComparison.OrdinalIgnoreCase))?.Value ?? string.Empty;
        return $"{t}|{u}|{p}";
    }

    private static string? GetStr(JsonElement el, string prop) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.String
            ? val.GetString()
            : null;

    private static string? NonEmpty(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
