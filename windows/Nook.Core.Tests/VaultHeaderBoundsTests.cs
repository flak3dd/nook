using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Nook.Core.Models;
using Nook.Core.Security;
using Xunit;

namespace Nook.Core.Tests;

public sealed class VaultHeaderBoundsTests
{
    private static readonly byte[] Salt = "salt"u8.ToArray();
    private readonly VaultCrypto _crypto = new();

    [Theory]
    [InlineData("memoryKiB", 2147483647)]
    [InlineData("memoryKiB", 262145)]
    [InlineData("memoryKiB", 7)]
    [InlineData("timeCost", 2147483647)]
    [InlineData("timeCost", 11)]
    [InlineData("timeCost", 0)]
    [InlineData("parallelism", 2147483647)]
    [InlineData("parallelism", 17)]
    [InlineData("parallelism", 0)]
    public void UntrustedArgon2ParametersAreRejectedBeforeWork(string field, int value)
    {
        var header = _crypto.InspectHeader(Envelope($$"""
            {"version":3,"protection":"passphrase","salt":"c2FsdA==","{{field}}":{{value}}}
            """, version: 3));
        var error = Assert.Throws<VaultCryptoException>(() => _crypto.DeriveKeyForHeader(header, "password"));
        Assert.Equal(VaultCryptoErrorKind.KeyDerivationFailed, error.Kind);
        Assert.Contains("Argon2id parameters", error.Message);
    }

    [Fact]
    public void IndividuallyValidArgon2CostsCannotExceedCombinedWorkLimit()
    {
        var header = _crypto.InspectHeader(Envelope("""
            {"version":3,"protection":"passphrase","salt":"c2FsdA==","memoryKiB":262144,"timeCost":5,"parallelism":1}
            """, version: 3));
        var error = Assert.Throws<VaultCryptoException>(() => _crypto.DeriveKeyForHeader(header, "password"));
        Assert.Equal(VaultCryptoErrorKind.KeyDerivationFailed, error.Kind);
        Assert.Contains("work factor", error.Message);
    }

    [Theory]
    [InlineData(10000001)]
    [InlineData(2147483647)]
    public void UntrustedPbkdf2IterationsAreRejectedBeforeWork(int iterations)
    {
        var header = _crypto.InspectHeader(Envelope($$"""
            {"version":2,"protection":"passphrase","salt":"c2FsdA==","iterations":{{iterations}}}
            """));
        var error = Assert.Throws<VaultCryptoException>(() => _crypto.DeriveKeyForHeader(header, "password"));
        Assert.Equal(VaultCryptoErrorKind.KeyDerivationFailed, error.Kind);
        Assert.Contains("iterations", error.Message);
    }

    [Fact]
    public void DirectKdfApisAlsoEnforceLimitsBeforeDerivation()
    {
        Assert.Equal(VaultCryptoErrorKind.KeyDerivationFailed,
            Assert.Throws<VaultCryptoException>(() => _crypto.DeriveKey("password", Salt, int.MaxValue)).Kind);
        Assert.Equal(VaultCryptoErrorKind.KeyDerivationFailed,
            Assert.Throws<VaultCryptoException>(() => _crypto.DeriveArgon2idKey("password", Salt, parallelism: int.MaxValue)).Kind);
        Assert.Equal(VaultCryptoErrorKind.KeyDerivationFailed,
            Assert.Throws<VaultCryptoException>(() => _crypto.DeriveArgon2idKey("password", Salt, memoryKiB: 262144, timeCost: 5)).Kind);
    }

    [Fact]
    public void BoundaryCostsAndAbsentV3ParametersAreAcceptedWithoutRunningExpensiveKdf()
    {
        // Required keyfile makes the method stop after validating costs, before a KDF runs.
        var cases = new[]
        {
            """{"version":2,"protection":"passphrase","salt":"c2FsdA==","iterations":10000000,"requiresKeyfile":true}""",
            """{"version":3,"protection":"passphrase","salt":"c2FsdA==","memoryKiB":262144,"timeCost":4,"parallelism":16,"requiresKeyfile":true}""",
            """{"version":3,"protection":"passphrase","salt":"c2FsdA==","memoryKiB":8,"timeCost":10,"parallelism":16,"requiresKeyfile":true}""",
            """{"version":3,"protection":"passphrase","salt":"c2FsdA==","requiresKeyfile":true}"""
        };
        foreach (var json in cases)
        {
            var header = _crypto.InspectHeader(Envelope(json, json.Contains("\"version\":3") ? 3 : 2));
            var error = Assert.Throws<VaultCryptoException>(() => _crypto.DeriveKeyForHeader(header, "password"));
            Assert.Equal(VaultCryptoErrorKind.KeyfileRequired, error.Kind);
        }
    }

    [Fact]
    public void UnknownNumericKdfDoesNotSilentlyBecomePbkdf2()
    {
        var header = _crypto.InspectHeader(Envelope("""
            {"version":2,"protection":"passphrase","kdf":99,"salt":"c2FsdA==","iterations":10000}
            """));
        var error = Assert.Throws<VaultCryptoException>(() => _crypto.DeriveKeyForHeader(header, "password"));
        Assert.Equal(VaultCryptoErrorKind.KeyDerivationFailed, error.Kind);
        Assert.Contains("Unsupported vault KDF", error.Message);
    }

    [Theory]
    [InlineData("iterations", "2147483648", 2)]
    [InlineData("memoryKiB", "2147483648", 3)]
    [InlineData("timeCost", "999999999999999999999999999999", 3)]
    [InlineData("parallelism", "-2147483649", 3)]
    public void UnrepresentableJsonNumbersAreRejectedAsInvalidHeaders(string field, string value, int version)
    {
        var data = Envelope($$"""
            {"version":{{version}},"protection":"passphrase","salt":"c2FsdA==","{{field}}":{{value}}}
            """, version);
        var error = Assert.Throws<VaultCryptoException>(() => _crypto.InspectHeader(data));
        Assert.Equal(VaultCryptoErrorKind.InvalidHeader, error.Kind);
        Assert.Contains("unrepresentable header field", error.Message);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(16385u)]
    [InlineData(2147483647u)]
    [InlineData(2147483648u)]
    [InlineData(4294967295u)]
    public void MaliciousHeaderLengthsAreRejectedWithoutLargeBuffers(uint length)
    {
        var bytes = new byte[10];
        "NOOKv3"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(6), length);
        Assert.Equal(VaultCryptoErrorKind.InvalidHeader,
            Assert.Throws<VaultCryptoException>(() => _crypto.InspectHeader(bytes)).Kind);
        Assert.Equal(VaultCryptoErrorKind.InvalidHeader,
            Assert.Throws<VaultCryptoException>(() => _crypto.Decrypt(bytes, new byte[32])).Kind);
    }

    [Fact]
    public void TruncatedAndMaximumSizeHeadersAreHandled()
    {
        var truncated = new byte[10];
        "NOOKv2"u8.CopyTo(truncated);
        BinaryPrimitives.WriteUInt32BigEndian(truncated.AsSpan(6), 16384);
        Assert.Equal(VaultCryptoErrorKind.InvalidHeader,
            Assert.Throws<VaultCryptoException>(() => _crypto.InspectHeader(truncated)).Kind);

        const string validJson = """{"version":2,"protection":"keychain"}""";
        var padded = validJson + new string(' ', 16384 - Encoding.UTF8.GetByteCount(validJson));
        Assert.Equal(VaultProtectionMode.Keychain, _crypto.InspectHeader(Envelope(padded)).Protection);
    }

    [Fact]
    public void EncryptionRejectsAnOversizedHeaderRatherThanWritingAnUnreadableEnvelope()
    {
        var header = new VaultEnvelopeHeader { Salt = new byte[13000] };
        var error = Assert.Throws<VaultCryptoException>(() => _crypto.Encrypt(new VaultDocument(), new byte[32], header));
        Assert.Equal(VaultCryptoErrorKind.InvalidHeader, error.Kind);
        Assert.Contains("16384-byte limit", error.Message);
    }

    [Fact]
    public void HeaderInspectionDoesNotCopyTheCiphertext()
    {
        var prefix = Envelope("""{"version":2,"protection":"keychain"}""");
        var data = new byte[prefix.Length + 2 * 1024 * 1024];
        prefix.CopyTo(data, 0);
        _crypto.InspectHeader(data); // Warm JSON metadata before measuring.
        var before = GC.GetAllocatedBytesForCurrentThread();
        _crypto.InspectHeader(data);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 65536, $"InspectHeader allocated {allocated} bytes for a small header.");
    }

    [Fact]
    public void LegacyV1AndV2AndV3FixturesRemainReadable()
    {
        var key = new byte[32];
        var plaintext = """{"schemaVersion":2,"notes":[],"quickLaunchItems":[]}"""u8.ToArray();
        var nonce = new byte[12];
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, 16))
            aes.Encrypt(nonce, plaintext, ciphertext, tag, "NOOKv1"u8);
        var legacy = "NOOKv1"u8.ToArray().Concat(nonce).Concat(ciphertext).Concat(tag).ToArray();
        Assert.Equal(1, _crypto.InspectHeader(legacy).Version);
        Assert.Empty(_crypto.Decrypt(legacy, key).Notes);

        var v2Header = _crypto.InspectHeader(Envelope("""
            {"version":2,"protection":"passphrase","salt":"c2FsdA==","iterations":10000}
            """)); // omitted kdf is the legacy PBKDF2 default
        var v2Key = _crypto.DeriveKeyForHeader(v2Header, "legacy-pass");
        Assert.Equal("DC27F74EFD4DA21C2184507751796C4A2B6C29950F1BAF81658C813918763B7A", Convert.ToHexString(v2Key));
        var v2 = _crypto.Encrypt(new VaultDocument(), v2Key, v2Header, enableCompression: false);
        Assert.Empty(_crypto.Decrypt(v2, v2Key).Notes);

        // The legacy implementations clamp memory below 8 KiB per lane in the same way.
        var v3Header = _crypto.InspectHeader(Envelope("""
            {"version":3,"protection":"passphrase","salt":"c2FsdA==","memoryKiB":8,"timeCost":2,"parallelism":4}
            """, version: 3));
        var v3Key = _crypto.DeriveKeyForHeader(v3Header, "legacy-pass");
        // Produced independently with the macOS Swift Argon2id implementation.
        Assert.Equal("F3555A39726AC53F63564CC1E5EA95129663DC71DD756525BC3769ABC1B3A013", Convert.ToHexString(v3Key));
        Assert.Equal(Argon2id.DeriveKey("legacy-pass"u8, Salt, memoryKiB: 8, timeCost: 2, parallelism: 4), v3Key);
        var v3 = _crypto.Encrypt(new VaultDocument(), v3Key, v3Header, enableCompression: false);
        Assert.Empty(_crypto.Decrypt(v3, v3Key).Notes);
    }

    private static byte[] Envelope(string json, int version = 2)
    {
        var header = Encoding.UTF8.GetBytes(json);
        var result = new byte[10 + header.Length];
        (version == 3 ? "NOOKv3"u8 : "NOOKv2"u8).CopyTo(result);
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(6), (uint)header.Length);
        header.CopyTo(result, 10);
        return result;
    }
}
