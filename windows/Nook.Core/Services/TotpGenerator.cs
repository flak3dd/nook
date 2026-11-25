using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Web;
using Nook.Core.Models;

namespace Nook.Core.Services;

public enum TotpAlgorithm
{
    Sha1,
    Sha256,
    Sha512
}

public sealed record TotpConfiguration(
    byte[] Secret,
    int Digits = 6,
    int Period = 30,
    TotpAlgorithm Algorithm = TotpAlgorithm.Sha1,
    string? Issuer = null,
    string? AccountName = null);

public readonly record struct TotpSnapshot(string Code, string FormattedCode, int SecondsRemaining, int Period, double Progress);

public static class TotpGenerator
{
    private static readonly string[] Keywords =
    [
        "totp", "2fa", "mfa", "otp", "authenticator", "two-factor", "two_factor"
    ];

    public static TotpConfiguration? ConfigurationFor(SecretEntry entry) =>
        ConfigurationFor(entry.Label, entry.Value);

    public static TotpConfiguration? ConfigurationFor(string label, string rawValue)
    {
        var trimmed = rawValue.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;

        if (trimmed.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase))
        {
            return ParseOtpAuthUri(trimmed);
        }

        var lowerLabel = label.Trim().ToLowerInvariant();
        if (!Keywords.Any(k => lowerLabel.Contains(k, StringComparison.Ordinal)))
        {
            return null;
        }

        var decoded = DecodeBase32(trimmed);
        return decoded is { Length: >= 5 } ? new TotpConfiguration(decoded) : null;
    }

    public static TotpSnapshot? SnapshotFor(SecretEntry entry, DateTimeOffset? at = null)
    {
        var cfg = ConfigurationFor(entry);
        return cfg is null ? null : SnapshotFor(cfg, at);
    }

    public static TotpSnapshot SnapshotFor(TotpConfiguration config, DateTimeOffset? at = null)
    {
        var timestamp = at ?? DateTimeOffset.UtcNow;
        var unixSeconds = Math.Max(0L, timestamp.ToUnixTimeSeconds());
        var period = Math.Max(10, config.Period);
        var counter = (ulong)(unixSeconds / period);
        var elapsed = (int)(unixSeconds % period);
        var remaining = period - elapsed;
        var digits = Math.Clamp(config.Digits, 6, 8);
        var code = GenerateHotp(config.Secret, counter, digits, config.Algorithm);

        var formatted = code.Length switch
        {
            6 => $"{code[..3]} {code[3..]}",
            8 => $"{code[..4]} {code[4..]}",
            _ => code
        };

        return new TotpSnapshot(code, formatted, remaining, period, (double)remaining / period);
    }

    public static string GenerateHotp(byte[] secret, ulong counter, int digits = 6, TotpAlgorithm algorithm = TotpAlgorithm.Sha1)
    {
        Span<byte> counterBytes = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(counterBytes, counter);

        byte[] mac = algorithm switch
        {
            TotpAlgorithm.Sha256 => HMACSHA256.HashData(secret, counterBytes),
            TotpAlgorithm.Sha512 => HMACSHA512.HashData(secret, counterBytes),
            _ => HMACSHA1.HashData(secret, counterBytes)
        };

        var offset = mac[^1] & 0x0F;
        uint binary =
            ((uint)(mac[offset] & 0x7F) << 24) |
            ((uint)mac[offset + 1] << 16) |
            ((uint)mac[offset + 2] << 8) |
            mac[offset + 3];

        uint mod = 1;
        var clampedDigits = Math.Clamp(digits, 6, 8);
        for (var i = 0; i < clampedDigits; i++) mod *= 10;

        var otp = binary % mod;
        return otp.ToString().PadLeft(clampedDigits, '0');
    }

    public static TotpConfiguration? ParseOtpAuthUri(string uriString)
    {
        if (!Uri.TryCreate(uriString, UriKind.Absolute, out var uri)) return null;
        if (!uri.Scheme.Equals("otpauth", StringComparison.OrdinalIgnoreCase)) return null;
        if (!uri.Host.Equals("totp", StringComparison.OrdinalIgnoreCase)) return null;

        var query = HttpUtility.ParseQueryString(uri.Query);
        var secretRaw = query["secret"];
        if (string.IsNullOrWhiteSpace(secretRaw)) return null;

        var secretBytes = DecodeBase32(secretRaw);
        if (secretBytes is null || secretBytes.Length == 0) return null;

        var digits = int.TryParse(query["digits"], out var d) ? Math.Clamp(d, 6, 8) : 6;
        var period = int.TryParse(query["period"], out var p) ? Math.Max(10, p) : 30;
        var algo = (query["algorithm"] ?? "SHA1").ToUpperInvariant() switch
        {
            "SHA256" => TotpAlgorithm.Sha256,
            "SHA512" => TotpAlgorithm.Sha512,
            _ => TotpAlgorithm.Sha1
        };

        var account = Uri.UnescapeDataString(uri.AbsolutePath.Trim('/'));
        return new TotpConfiguration(
            secretBytes,
            digits,
            period,
            algo,
            query["issuer"],
            string.IsNullOrEmpty(account) ? null : account);
    }

    public static byte[]? DecodeBase32(string input)
    {
        var cleaned = input
            .ToUpperInvariant()
            .Replace(" ", string.Empty)
            .Replace("-", string.Empty)
            .Trim('=');

        if (cleaned.Length == 0) return null;

        uint buffer = 0;
        var bitsLeft = 0;
        var output = new List<byte>((cleaned.Length * 5) / 8);

        foreach (var ch in cleaned)
        {
            uint fiveBit;
            if (ch is >= 'A' and <= 'Z') fiveBit = (uint)(ch - 'A');
            else if (ch is >= '2' and <= '7') fiveBit = (uint)(ch - '2' + 26);
            else return null;

            buffer = (buffer << 5) | fiveBit;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                bitsLeft -= 8;
                output.Add((byte)((buffer >> bitsLeft) & 0xFF));
            }
        }

        return output.Count == 0 ? null : output.ToArray();
    }
}
