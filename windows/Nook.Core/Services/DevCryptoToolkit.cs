using System.Buffers.Binary;
using System.Globalization;
using System.Net.Http;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nook.Core.Models;

namespace Nook.Core.Services;

public sealed record SshKeypairResult(
    string Comment,
    string PublicKeyAuthorizedLine,
    string PrivateKeyOpenSshPem,
    string FingerprintSha256);

public sealed record JwtInspectionResult(
    string Algorithm,
    string? TokenType,
    string? KeyId,
    string? Issuer,
    string? Subject,
    string? Audience,
    DateTimeOffset? IssuedAt,
    DateTimeOffset? NotBefore,
    DateTimeOffset? ExpiresAt,
    string HeaderJson,
    string PayloadJson)
{
    public bool IsExpired(DateTimeOffset? now = null) =>
        ExpiresAt.HasValue && ExpiresAt.Value <= (now ?? DateTimeOffset.UtcNow);

    public string ExpirySummary(DateTimeOffset? now = null)
    {
        if (!ExpiresAt.HasValue) return "No expiration (exp) claim";
        var delta = ExpiresAt.Value - (now ?? DateTimeOffset.UtcNow);
        if (delta <= TimeSpan.Zero)
        {
            var daysAgo = (int)Math.Abs(delta.TotalDays);
            return daysAgo > 0 ? $"Expired {daysAgo}d ago" : "Expired";
        }
        if (delta.TotalDays >= 1) return $"Valid ({(int)delta.TotalDays}d remaining)";
        if (delta.TotalHours >= 1) return $"Valid ({(int)delta.TotalHours}h remaining)";
        return $"Valid ({Math.Max(1, (int)delta.TotalMinutes)}m remaining)";
    }
}

public sealed record BreachCheckFinding(
    Guid NoteId,
    string NoteTitle,
    Guid SecretId,
    string SecretLabel,
    int BreachCount);

/// <summary>
/// Built-in zero-dependency developer crypto toolkit:
/// - Pure RFC 8032 Ed25519 SSH Keypair Generator (OpenSSH PEM + authorized_keys + SHA256 fingerprint)
/// - Offline JWT Inspector (header/payload claims + expiry countdown)
/// - k-Anonymity SHA-1 Prefix Breach Checker (HIBP range API; never transmits plaintext passwords)
/// </summary>
public static class DevCryptoToolkit
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(8) };

    // MARK: - Pure RFC 8032 Ed25519 Public Key Derivation (Zero External Dependencies)

    private static readonly BigInteger EdP = (BigInteger.One << 255) - 19;
    private static readonly BigInteger EdD = Mod(
        (EdP - 121665) * BigInteger.ModPow(121666, EdP - 2, EdP));
    private static readonly BigInteger Ed2D = Mod(2 * EdD);
    private static readonly BigInteger BaseX = BigInteger.Parse("15112221349535400772501151409588531511454012693041857206046113283949847762202", CultureInfo.InvariantCulture);
    private static readonly BigInteger BaseY = BigInteger.Parse("46316835694926478169428394003475163141307993866256225615783033603165251855960", CultureInfo.InvariantCulture);

    private readonly record struct ExtPoint(BigInteger X, BigInteger Y, BigInteger Z, BigInteger T);

    private static BigInteger Mod(BigInteger v)
    {
        var r = v % EdP;
        return r.Sign < 0 ? r + EdP : r;
    }

    private static ExtPoint PointAdd(ExtPoint p1, ExtPoint p2)
    {
        var a = Mod((p1.Y - p1.X) * (p2.Y - p2.X));
        var b = Mod((p1.Y + p1.X) * (p2.Y + p2.X));
        var c = Mod(p1.T * Ed2D * p2.T);
        var d = Mod(2 * p1.Z * p2.Z);
        var e = Mod(b - a);
        var f = Mod(d - c);
        var g = Mod(d + c);
        var h = Mod(b + a);
        return new ExtPoint(Mod(e * f), Mod(g * h), Mod(f * g), Mod(e * h));
    }

    private static ExtPoint ScalarMultBase(BigInteger scalar)
    {
        var result = new ExtPoint(BigInteger.Zero, BigInteger.One, BigInteger.One, BigInteger.Zero);
        var addend = new ExtPoint(BaseX, BaseY, BigInteger.One, Mod(BaseX * BaseY));
        var k = scalar;
        while (k > 0)
        {
            if (!k.IsEven) result = PointAdd(result, addend);
            addend = PointAdd(addend, addend);
            k >>= 1;
        }
        return result;
    }

    /// <summary>Derives the 32-byte RFC 8032 Ed25519 public key from a 32-byte private seed.</summary>
    public static byte[] DeriveEd25519PublicKey(ReadOnlySpan<byte> seed32)
    {
        if (seed32.Length != 32) throw new ArgumentException("Ed25519 seed must be 32 bytes.");
        var hash = SHA512.HashData(seed32);
        hash[0] &= 248;
        hash[31] &= 127;
        hash[31] |= 64;
        var s = new BigInteger(hash.AsSpan(0, 32), isUnsigned: true, isBigEndian: false);
        var pt = ScalarMultBase(s);
        var zInv = BigInteger.ModPow(pt.Z, EdP - 2, EdP);
        var x = Mod(pt.X * zInv);
        var y = Mod(pt.Y * zInv);

        var encoded = new byte[32];
        var yBytes = y.ToByteArray(isUnsigned: true, isBigEndian: false);
        Array.Copy(yBytes, encoded, Math.Min(yBytes.Length, 32));
        if (!x.IsEven) encoded[31] |= 0x80;
        return encoded;
    }

    public static SshKeypairResult GenerateEd25519SshKeypair(string comment = "nook-vault")
    {
        var seed = RandomNumberGenerator.GetBytes(32);
        try
        {
            var pub = DeriveEd25519PublicKey(seed);
            return FormatEd25519SshKeypair(seed, pub, comment);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(seed);
        }
    }

    public static SshKeypairResult FormatEd25519SshKeypair(
        ReadOnlySpan<byte> seed32,
        ReadOnlySpan<byte> publicKey32,
        string comment = "nook-vault",
        uint? checkInt = null)
    {
        var cleanComment = string.IsNullOrWhiteSpace(comment) ? "nook-vault" : comment.Trim();

        using var pubStream = new MemoryStream();
        WriteSshString(pubStream, "ssh-ed25519"u8);
        WriteSshString(pubStream, publicKey32);
        var pubBlob = pubStream.ToArray();

        var pubLine = $"ssh-ed25519 {Convert.ToBase64String(pubBlob)} {cleanComment}";
        var fp = "SHA256:" + Convert.ToBase64String(SHA256.HashData(pubBlob)).TrimEnd('=');

        var check = checkInt ?? BinaryPrimitives.ReadUInt32BigEndian(RandomNumberGenerator.GetBytes(4));
        using var privBlockStream = new MemoryStream();
        WriteUInt32BE(privBlockStream, check);
        WriteUInt32BE(privBlockStream, check);
        WriteSshString(privBlockStream, "ssh-ed25519"u8);
        WriteSshString(privBlockStream, publicKey32);

        var combinedSecret = new byte[64];
        seed32.CopyTo(combinedSecret.AsSpan(0, 32));
        publicKey32.CopyTo(combinedSecret.AsSpan(32, 32));
        WriteSshString(privBlockStream, combinedSecret);
        CryptographicOperations.ZeroMemory(combinedSecret);

        WriteSshString(privBlockStream, Encoding.UTF8.GetBytes(cleanComment));
        byte pad = 1;
        while (privBlockStream.Length % 8 != 0) privBlockStream.WriteByte(pad++);
        var privBlock = privBlockStream.ToArray();

        using var env = new MemoryStream();
        env.Write("openssh-key-v1\0"u8);
        WriteSshString(env, "none"u8);
        WriteSshString(env, "none"u8);
        WriteSshString(env, ReadOnlySpan<byte>.Empty);
        WriteUInt32BE(env, 1);
        WriteSshString(env, pubBlob);
        WriteSshString(env, privBlock);

        var wrapped = WrapLines(Convert.ToBase64String(env.ToArray()), 70);
        var pem = $"-----BEGIN OPENSSH PRIVATE KEY-----\n{wrapped}\n-----END OPENSSH PRIVATE KEY-----\n";

        return new SshKeypairResult(cleanComment, pubLine, pem, fp);
    }

    public static NoteItem MakeSshKeyNote(string title, string? folder = null, string comment = "nook-vault")
    {
        var kp = GenerateEd25519SshKeypair(comment);
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? $"SSH Key ({kp.Comment})" : title.Trim();
        return new NoteItem
        {
            Title = cleanTitle,
            Folder = folder,
            Category = NoteCategory.Secret,
            Body = $"Generated Ed25519 SSH keypair inside Nook.\nFingerprint: {kp.FingerprintSha256}",
            Secrets =
            [
                new SecretEntry { Label = "FINGERPRINT", Value = kp.FingerprintSha256, IsMaskedByDefault = false },
                new SecretEntry { Label = "PUBLIC_KEY", Value = kp.PublicKeyAuthorizedLine, IsMaskedByDefault = false },
                new SecretEntry { Label = "PRIVATE_KEY", Value = kp.PrivateKeyOpenSshPem, IsMaskedByDefault = true }
            ]
        };
    }

    // MARK: - Offline JWT Inspector

    public static bool LooksLikeJwt(string raw) => InspectJwt(raw) is not null;

    public static JwtInspectionResult? InspectJwt(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var token = raw.Trim();
        if (token.StartsWith("bearer ", StringComparison.OrdinalIgnoreCase))
        {
            token = token["bearer ".Length..].Trim();
        }
        var parts = token.Split('.');
        if (parts.Length != 3 || string.IsNullOrEmpty(parts[0]) || string.IsNullOrEmpty(parts[1])) return null;

        try
        {
            var headerBytes = Base64UrlDecode(parts[0]);
            var payloadBytes = Base64UrlDecode(parts[1]);
            using var hDoc = JsonDocument.Parse(headerBytes);
            using var pDoc = JsonDocument.Parse(payloadBytes);
            if (hDoc.RootElement.ValueKind != JsonValueKind.Object || pDoc.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            var h = hDoc.RootElement;
            var p = pDoc.RootElement;
            var alg = GetStr(h, "alg") ?? "unknown";
            var typ = GetStr(h, "typ");
            var kid = GetStr(h, "kid");
            var iss = GetStr(p, "iss");
            var sub = GetStr(p, "sub");
            string? aud = null;
            if (p.TryGetProperty("aud", out var audEl))
            {
                if (audEl.ValueKind == JsonValueKind.String) aud = audEl.GetString();
                else if (audEl.ValueKind == JsonValueKind.Array)
                    aud = string.Join(", ", audEl.EnumerateArray().Select(e => e.GetString()).Where(s => s is not null));
            }

            var prettyOpts = new JsonSerializerOptions { WriteIndented = true };
            return new JwtInspectionResult(
                alg,
                typ,
                kid,
                iss,
                sub,
                aud,
                GetNumericDate(p, "iat"),
                GetNumericDate(p, "nbf"),
                GetNumericDate(p, "exp"),
                JsonSerializer.Serialize(h, prettyOpts),
                JsonSerializer.Serialize(p, prettyOpts));
        }
        catch
        {
            return null;
        }
    }

    // MARK: - k-Anonymity SHA-1 Breach Check

    public static string Sha1UpperHex(string secret) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(secret)));

    public static int ParseHibpRangeResponse(string body, string suffix)
    {
        var target = suffix.ToUpperInvariant();
        foreach (var raw in (body ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = raw.IndexOf(':');
            if (idx <= 0) continue;
            if (string.Equals(raw[..idx].Trim(), target, StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(raw[(idx + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
            {
                return count;
            }
        }
        return 0;
    }

    public static async Task<List<BreachCheckFinding>> CheckVaultBreachesAsync(IEnumerable<NoteItem> notes, CancellationToken ct = default)
    {
        var cache = new Dictionary<string, string>(StringComparer.Ordinal);
        var findings = new List<BreachCheckFinding>();

        foreach (var note in notes.Where(n => !n.IsTrashed))
        {
            var title = string.IsNullOrWhiteSpace(note.Title) ? "Untitled Note" : note.Title;
            foreach (var entry in note.Secrets.Where(s => s.IsMaskedByDefault))
            {
                var val = (entry.Value ?? string.Empty).Trim();
                if (val.Length < 6 || val.Contains('\n') || TotpGenerator.ConfigurationFor(entry) is not null || LooksLikeJwt(val))
                    continue;

                var hash = Sha1UpperHex(val);
                var prefix = hash[..5];
                var suffix = hash[5..];

                if (!cache.TryGetValue(prefix, out var body))
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.pwnedpasswords.com/range/{prefix}");
                    req.Headers.TryAddWithoutValidation("Add-Padding", "true");
                    req.Headers.TryAddWithoutValidation("User-Agent", $"Nook-Vault/{AppSettings.AppVersion}");
                    using var resp = await SharedHttp.SendAsync(req, ct);
                    if (!resp.IsSuccessStatusCode) continue;
                    body = await resp.Content.ReadAsStringAsync(ct);
                    cache[prefix] = body;
                }

                var count = ParseHibpRangeResponse(body, suffix);
                if (count > 0)
                {
                    findings.Add(new BreachCheckFinding(note.Id, title, entry.Id, entry.Label, count));
                }
            }
        }
        return findings;
    }

    // MARK: - Helpers

    private static void WriteUInt32BE(Stream s, uint val)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buf, val);
        s.Write(buf);
    }

    private static void WriteSshString(Stream s, ReadOnlySpan<byte> payload)
    {
        WriteUInt32BE(s, (uint)payload.Length);
        s.Write(payload);
    }

    private static string WrapLines(string s, int width)
    {
        var sb = new StringBuilder(s.Length + s.Length / width + 2);
        for (var i = 0; i < s.Length; i += width)
        {
            if (i > 0) sb.Append('\n');
            sb.Append(s.AsSpan(i, Math.Min(width, s.Length - i)));
        }
        return sb.ToString();
    }

    private static byte[] Base64UrlDecode(string input)
    {
        var s = input.Replace('-', '+').Replace('_', '/');
        var rem = s.Length % 4;
        if (rem > 0) s += new string('=', 4 - rem);
        return Convert.FromBase64String(s);
    }

    private static string? GetStr(JsonElement el, string key) =>
        el.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static DateTimeOffset? GetNumericDate(JsonElement el, string key)
    {
        if (!el.TryGetProperty(key, out var p) || p.ValueKind != JsonValueKind.Number) return null;
        return p.TryGetInt64(out var secs) ? DateTimeOffset.FromUnixTimeSeconds(secs) : null;
    }
}
