using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Nook.Core.Models;

namespace Nook.Core.Security;

[JsonConverter(typeof(JsonStringEnumConverter<VaultProtectionMode>))]
public enum VaultProtectionMode
{
    /// <summary>Device-bound random 256-bit key stored in macOS Keychain / Windows DPAPI.</summary>
    [JsonStringEnumMemberName("keychain")] Keychain,
    /// <summary>256-bit key derived solely from Master Password via 600,000-round PBKDF2-SHA256.</summary>
    [JsonStringEnumMemberName("passphrase")] Passphrase
}

[JsonConverter(typeof(JsonStringEnumConverter<VaultKdfAlgorithm>))]
public enum VaultKdfAlgorithm
{
    [JsonStringEnumMemberName("pbkdf2")] Pbkdf2,
    [JsonStringEnumMemberName("argon2id")] Argon2id
}

public sealed class VaultEnvelopeHeader
{
    [JsonPropertyName("version")]
    public int Version { get; set; } = 2;

    [JsonPropertyName("protection")]
    public VaultProtectionMode Protection { get; set; } = VaultProtectionMode.Keychain;

    [JsonPropertyName("kdf")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public VaultKdfAlgorithm? Kdf { get; set; }

    [JsonPropertyName("salt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? Salt { get; set; }

    [JsonPropertyName("iterations")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Iterations { get; set; }

    [JsonPropertyName("memoryKiB")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MemoryKiB { get; set; }

    [JsonPropertyName("timeCost")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TimeCost { get; set; }

    [JsonPropertyName("parallelism")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Parallelism { get; set; }

    [JsonPropertyName("requiresKeyfile")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RequiresKeyfile { get; set; }

    [JsonPropertyName("compression")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Compression { get; set; }

    [JsonIgnore]
    public VaultKdfAlgorithm EffectiveKdf => Kdf ?? (Version >= 3 ? VaultKdfAlgorithm.Argon2id : VaultKdfAlgorithm.Pbkdf2);

    [JsonIgnore]
    public bool IsKeyfileRequired => RequiresKeyfile == true;

    [JsonIgnore]
    public bool IsCompressed => string.Equals(Compression, "deflate", StringComparison.OrdinalIgnoreCase);

    public VaultEnvelopeHeader WithCompression(string? algorithm) => new()
    {
        Version = Version,
        Protection = Protection,
        Kdf = Kdf,
        Salt = Salt,
        Iterations = Iterations,
        MemoryKiB = MemoryKiB,
        TimeCost = TimeCost,
        Parallelism = Parallelism,
        RequiresKeyfile = RequiresKeyfile,
        Compression = algorithm
    };
}

public enum VaultCryptoErrorKind
{
    InvalidHeader,
    CorruptedCiphertext,
    InvalidPassphraseOrCorrupted,
    KeyDerivationFailed,
    KeyfileRequired
}

public sealed class VaultCryptoException(VaultCryptoErrorKind kind, string message) : Exception(message)
{
    public VaultCryptoErrorKind Kind { get; } = kind;
}

/// <summary>
/// Byte-for-byte compatible with macOS Nook's NOOKv3 (Argon2id + optional Keyfile 2FA),
/// NOOKv2 (PBKDF2-SHA256), and legacy NOOKv1 AES-256-GCM formats.
/// </summary>
public sealed class VaultCrypto
{
    public const int DefaultPbkdf2Iterations = 600_000;
    public const int DefaultArgon2MemoryKiB = Argon2id.DefaultMemoryKiB;
    public const int DefaultArgon2TimeCost = Argon2id.DefaultTimeCost;
    public const int DefaultArgon2Parallelism = Argon2id.DefaultParallelism;

    // Local resource policy, not a change to the NOOK file format. macOS and older
    // releases may accept higher custom costs; such vaults must be re-encrypted
    // with supported costs on a trusted machine before opening here.
    public const int MaxPbkdf2Iterations = 10_000_000;
    public const int MaxArgon2MemoryKiB = 262_144; // 256 MiB
    public const int MaxArgon2TimeCost = 10;
    public const int MaxArgon2Parallelism = 16;
    public const int MaxArgon2MemoryTimeKiB = 1_048_576; // KiB * passes

    private static readonly byte[] V1Magic = "NOOKv1"u8.ToArray();
    private static readonly byte[] V2Magic = "NOOKv2"u8.ToArray();
    private static readonly byte[] V3Magic = "NOOKv3"u8.ToArray();
    private const int MaxHeaderBytes = 16_384;
    private const int MaxDecompressedBytes = 128 * 1024 * 1024;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = null,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public byte[] GenerateRandomSalt(int byteCount = 32) =>
        RandomNumberGenerator.GetBytes(byteCount);

    public byte[] GenerateKeyfileBytes()
    {
        var raw = RandomNumberGenerator.GetBytes(64);
        var payload = Encoding.UTF8.GetBytes($"NOOK-KEYFILE-v1\n{Convert.ToBase64String(raw)}\n");
        CryptographicOperations.ZeroMemory(raw);
        return payload;
    }

    public byte[] CombinePassphraseAndKeyfile(string passphrase, ReadOnlySpan<byte> keyfileBytes)
    {
        var passBytes = Encoding.UTF8.GetBytes(passphrase);
        if (keyfileBytes.IsEmpty) return passBytes;
        var keyfileHash = SHA256.HashData(keyfileBytes);
        try
        {
            return HMACSHA256.HashData(keyfileHash, passBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passBytes);
            CryptographicOperations.ZeroMemory(keyfileHash);
        }
    }

    public byte[] DeriveKey(string passphrase, byte[] salt, int iterations = DefaultPbkdf2Iterations, ReadOnlySpan<byte> keyfileBytes = default)
    {
        ValidatePbkdf2Parameters(salt, iterations);
        var material = CombinePassphraseAndKeyfile(passphrase, keyfileBytes);
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(material, salt, iterations, HashAlgorithmName.SHA256, 32);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(material);
        }
    }

    public byte[] DeriveArgon2idKey(
        string passphrase,
        byte[] salt,
        int memoryKiB = DefaultArgon2MemoryKiB,
        int timeCost = DefaultArgon2TimeCost,
        int parallelism = DefaultArgon2Parallelism,
        ReadOnlySpan<byte> keyfileBytes = default)
    {
        ValidateArgon2Parameters(salt, memoryKiB, timeCost, parallelism);
        var material = CombinePassphraseAndKeyfile(passphrase, keyfileBytes);
        try
        {
            return Argon2id.DeriveKey(material, salt, memoryKiB, timeCost, parallelism, tagLength: 32);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(material);
        }
    }

    public byte[] DeriveKeyForHeader(VaultEnvelopeHeader header, string passphrase, ReadOnlySpan<byte> keyfileBytes = default)
    {
        if (header.Protection != VaultProtectionMode.Passphrase || header.Salt is null || header.Salt.Length == 0)
        {
            throw new VaultCryptoException(VaultCryptoErrorKind.InvalidHeader, "Vault header is missing salt/KDF parameters.");
        }

        // Check costs before preparing password material or invoking either KDF.
        // Unsupported costs are not structural corruption and must not trigger
        // InvalidHeader-based automatic backup recovery.
        if (header.EffectiveKdf == VaultKdfAlgorithm.Argon2id)
        {
            ValidateArgon2Parameters(header.Salt,
                header.MemoryKiB ?? DefaultArgon2MemoryKiB,
                header.TimeCost ?? DefaultArgon2TimeCost,
                header.Parallelism ?? DefaultArgon2Parallelism);
        }
        else if (header.EffectiveKdf == VaultKdfAlgorithm.Pbkdf2)
        {
            if (header.Iterations is null or <= 0)
            {
                throw new VaultCryptoException(VaultCryptoErrorKind.InvalidHeader, "PBKDF2 iteration count is missing or invalid.");
            }
            ValidatePbkdf2Parameters(header.Salt, header.Iterations.Value);
        }
        else
        {
            throw new VaultCryptoException(VaultCryptoErrorKind.KeyDerivationFailed, "Unsupported vault KDF algorithm.");
        }

        if (header.IsKeyfileRequired && keyfileBytes.IsEmpty)
        {
            throw new VaultCryptoException(VaultCryptoErrorKind.KeyfileRequired, "This vault requires its 2FA Keyfile in addition to the Master Password.");
        }
        if (header.EffectiveKdf == VaultKdfAlgorithm.Argon2id)
        {
            return DeriveArgon2idKey(
                passphrase,
                header.Salt,
                header.MemoryKiB ?? DefaultArgon2MemoryKiB,
                header.TimeCost ?? DefaultArgon2TimeCost,
                header.Parallelism ?? DefaultArgon2Parallelism,
                keyfileBytes);
        }
        return DeriveKey(passphrase, header.Salt, header.Iterations!.Value, keyfileBytes);
    }

    private static void ValidatePbkdf2Parameters(byte[] salt, int iterations)
    {
        if (salt.Length == 0 || iterations <= 0 || iterations > MaxPbkdf2Iterations)
        {
            throw new VaultCryptoException(VaultCryptoErrorKind.KeyDerivationFailed,
                $"Invalid or unsupported PBKDF2 parameters: salt must be nonempty and iterations must be 1..{MaxPbkdf2Iterations}.");
        }
    }

    private static void ValidateArgon2Parameters(byte[] salt, int memoryKiB, int timeCost, int parallelism)
    {
        if (salt.Length == 0 || memoryKiB < 8 || memoryKiB > MaxArgon2MemoryKiB ||
            timeCost < 1 || timeCost > MaxArgon2TimeCost ||
            parallelism < 1 || parallelism > MaxArgon2Parallelism)
        {
            throw new VaultCryptoException(VaultCryptoErrorKind.KeyDerivationFailed,
                $"Invalid or unsupported Argon2id parameters: salt must be nonempty; memoryKiB must be 8..{MaxArgon2MemoryKiB}, timeCost 1..{MaxArgon2TimeCost}, and parallelism 1..{MaxArgon2Parallelism}.");
        }

        // Both implementations historically clamp memory to 8 KiB per lane.
        // Retain that behavior and bound the resulting allocation and work.
        var effectiveMemoryKiB = Math.Max(memoryKiB, 8 * parallelism);
        if ((long)effectiveMemoryKiB * timeCost > MaxArgon2MemoryTimeKiB)
        {
            throw new VaultCryptoException(VaultCryptoErrorKind.KeyDerivationFailed,
                $"Unsupported Argon2id work factor: effective memoryKiB multiplied by timeCost must not exceed {MaxArgon2MemoryTimeKiB}.");
        }
    }

    public VaultEnvelopeHeader InspectHeader(ReadOnlySpan<byte> data)
    {
        if (StartsWith(data, V1Magic))
        {
            return new VaultEnvelopeHeader { Version = 1, Protection = VaultProtectionMode.Keychain };
        }
        var parsed = ParseEnvelopeLayout(data);
        return parsed.Header;
    }

    public byte[] Encrypt(VaultDocument document, ReadOnlySpan<byte> key, VaultEnvelopeHeader? header = null, bool enableCompression = true)
    {
        if (key.Length != 32)
        {
            throw new VaultCryptoException(VaultCryptoErrorKind.KeyDerivationFailed, "AES-256 requires a 32-byte key.");
        }

        header ??= new VaultEnvelopeHeader { Version = 2, Protection = VaultProtectionMode.Keychain };
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(document, JsonOptions);
        byte[]? compressed = null;
        var payloadToSeal = plaintext;
        var effectiveHeader = header.WithCompression(null);

        try
        {
            if (enableCompression && plaintext.Length >= 256)
            {
                compressed = CompressDeflate(plaintext);
                if (compressed.Length + 26 < plaintext.Length)
                {
                    payloadToSeal = compressed;
                    effectiveHeader = header.WithCompression("deflate");
                }
            }

            var magic = (effectiveHeader.Version >= 3 || effectiveHeader.Kdf == VaultKdfAlgorithm.Argon2id || effectiveHeader.RequiresKeyfile == true)
                ? V3Magic
                : V2Magic;

            var headerJson = JsonSerializer.SerializeToUtf8Bytes(effectiveHeader, JsonOptions);

            if (headerJson.Length == 0 || headerJson.Length > MaxHeaderBytes)
            {
                throw new VaultCryptoException(VaultCryptoErrorKind.InvalidHeader, "NOOK envelope header exceeds the 16384-byte limit.");
            }

            var aadLen = magic.Length + 4 + headerJson.Length;
            var aad = new byte[aadLen];
            magic.CopyTo(aad, 0);
            BinaryPrimitives.WriteUInt32BigEndian(aad.AsSpan(magic.Length, 4), (uint)headerJson.Length);
            headerJson.CopyTo(aad, magic.Length + 4);

            var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
            var ciphertext = new byte[payloadToSeal.Length];
            var tag = new byte[TagBytes];

            using (var aes = new AesGcm(key, TagBytes))
            {
                aes.Encrypt(nonce, payloadToSeal, ciphertext, tag, aad);
            }

            var output = new byte[aad.Length + NonceBytes + ciphertext.Length + TagBytes];
            var cursor = 0;
            aad.CopyTo(output, cursor); cursor += aad.Length;
            nonce.CopyTo(output, cursor); cursor += NonceBytes;
            ciphertext.CopyTo(output, cursor); cursor += ciphertext.Length;
            tag.CopyTo(output, cursor);
            return output;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            if (compressed is not null) CryptographicOperations.ZeroMemory(compressed);
        }
    }

    public VaultDocument Decrypt(ReadOnlySpan<byte> data, ReadOnlySpan<byte> key)
    {
        if (StartsWith(data, V1Magic))
        {
            return DecryptV1(data, key);
        }

        if (!StartsWith(data, V2Magic) && !StartsWith(data, V3Magic))
        {
            throw new VaultCryptoException(VaultCryptoErrorKind.InvalidHeader, "Vault file does not begin with a valid Nook header.");
        }

        var (header, headerEnd) = ParseEnvelopeLayout(data);
        var aad = data[..headerEnd];
        var combined = data[headerEnd..];
        if (combined.Length < NonceBytes + TagBytes)
        {
            throw new VaultCryptoException(
                header.Protection == VaultProtectionMode.Passphrase
                    ? VaultCryptoErrorKind.InvalidPassphraseOrCorrupted
                    : VaultCryptoErrorKind.CorruptedCiphertext,
                "Vault ciphertext is truncated.");
        }

        var nonce = combined[..NonceBytes];
        var cipherLen = combined.Length - NonceBytes - TagBytes;
        var ciphertext = combined.Slice(NonceBytes, cipherLen);
        var tag = combined.Slice(NonceBytes + cipherLen, TagBytes);
        var plaintext = new byte[cipherLen];
        byte[]? inflated = null;

        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, aad);
            var jsonBytes = plaintext;
            if (header.IsCompressed)
            {
                inflated = DecompressDeflate(plaintext, MaxDecompressedBytes);
                jsonBytes = inflated;
            }
            return JsonSerializer.Deserialize<VaultDocument>(jsonBytes, JsonOptions)
                ?? throw new VaultCryptoException(VaultCryptoErrorKind.CorruptedCiphertext, "Decoded vault document was null.");
        }
        catch (VaultCryptoException)
        {
            throw;
        }
        catch
        {
            if (header.Protection == VaultProtectionMode.Passphrase)
            {
                throw new VaultCryptoException(
                    VaultCryptoErrorKind.InvalidPassphraseOrCorrupted,
                    "Incorrect master password, wrong keyfile, or corrupted vault data.");
            }
            throw new VaultCryptoException(
                VaultCryptoErrorKind.CorruptedCiphertext,
                "Vault could not be decrypted or failed integrity verification.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            if (inflated is not null) CryptographicOperations.ZeroMemory(inflated);
        }
    }

    /// <summary>Raw RFC 1951 DEFLATE compression (byte-for-byte compatible with macOS Compression framework COMPRESSION_ZLIB).</summary>
    public static byte[] CompressDeflate(ReadOnlySpan<byte> input)
    {
        using var ms = new MemoryStream();
        using (var deflate = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(input);
        }
        return ms.ToArray();
    }

    public static byte[] DecompressDeflate(byte[] input, int maxOutputBytes = MaxDecompressedBytes)
    {
        using var src = new MemoryStream(input, writable: false);
        using var deflate = new DeflateStream(src, CompressionMode.Decompress);
        using var dst = new MemoryStream();
        var buffer = new byte[65_536];
        try
        {
            int read;
            while ((read = deflate.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (dst.Length + read > maxOutputBytes)
                {
                    throw new VaultCryptoException(VaultCryptoErrorKind.CorruptedCiphertext, "Decompressed vault payload exceeds safety limit.");
                }
                dst.Write(buffer, 0, read);
            }
            return dst.ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    private static VaultDocument DecryptV1(ReadOnlySpan<byte> data, ReadOnlySpan<byte> key)
    {
        var combined = data[V1Magic.Length..];
        if (combined.Length < NonceBytes + TagBytes)
        {
            throw new VaultCryptoException(VaultCryptoErrorKind.CorruptedCiphertext, "Truncated NOOKv1 payload.");
        }

        var nonce = combined[..NonceBytes];
        var cipherLen = combined.Length - NonceBytes - TagBytes;
        var ciphertext = combined.Slice(NonceBytes, cipherLen);
        var tag = combined.Slice(NonceBytes + cipherLen, TagBytes);
        var plaintext = new byte[cipherLen];

        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, V1Magic);
            return JsonSerializer.Deserialize<VaultDocument>(plaintext, JsonOptions)
                ?? throw new VaultCryptoException(VaultCryptoErrorKind.CorruptedCiphertext, "Null document.");
        }
        catch (VaultCryptoException)
        {
            throw;
        }
        catch
        {
            throw new VaultCryptoException(VaultCryptoErrorKind.CorruptedCiphertext, "Vault could not be decrypted.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static (VaultEnvelopeHeader Header, int HeaderEnd) ParseEnvelopeLayout(ReadOnlySpan<byte> data)
    {
        byte[] magic;
        if (StartsWith(data, V3Magic)) magic = V3Magic;
        else if (StartsWith(data, V2Magic)) magic = V2Magic;
        else throw new VaultCryptoException(VaultCryptoErrorKind.InvalidHeader, "Vault file does not begin with a valid Nook header.");

        if (data.Length < magic.Length + 4)
        {
            throw new VaultCryptoException(VaultCryptoErrorKind.InvalidHeader, "Vault file header is truncated.");
        }

        var headerLen = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(magic.Length, 4));
        var headerStart = magic.Length + 4;

        if (headerLen == 0 || headerLen > MaxHeaderBytes || headerLen > (uint)(data.Length - headerStart))
        {
            throw new VaultCryptoException(VaultCryptoErrorKind.InvalidHeader, "Invalid NOOK envelope header length.");
        }
        var headerLength = (int)headerLen;
        var headerEnd = headerStart + headerLength;

        VaultEnvelopeHeader? header;
        try
        {
            header = JsonSerializer.Deserialize<VaultEnvelopeHeader>(data.Slice(headerStart, headerLength), JsonOptions);
        }
        catch
        {
            throw new VaultCryptoException(VaultCryptoErrorKind.InvalidHeader, "Malformed NOOK envelope JSON or unrepresentable header field.");
        }

        if (header is null)
        {
            throw new VaultCryptoException(VaultCryptoErrorKind.InvalidHeader, "Null NOOK envelope header.");
        }

        return (header, headerEnd);
    }

    private static bool StartsWith(ReadOnlySpan<byte> source, ReadOnlySpan<byte> prefix) =>
        source.Length >= prefix.Length && source[..prefix.Length].SequenceEqual(prefix);
}
