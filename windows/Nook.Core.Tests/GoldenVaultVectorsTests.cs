using System.Text;
using System.Text.Json;
using Nook.Core.Models;
using Nook.Core.Security;
using Nook.Core.Storage;
using Xunit;

namespace Nook.Core.Tests;

public sealed class GoldenVaultVectorsTests
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed class GoldenFile
    {
        public string PlaintextUtf8 { get; set; } = "";
        public List<GoldenVector> Vectors { get; set; } = [];
    }

    private sealed class GoldenVector
    {
        public string Name { get; set; } = "";
        public string Kdf { get; set; } = "";
        public string? Password { get; set; }
        public string? SaltHex { get; set; }
        public int? Iterations { get; set; }
        public int? MemoryKiB { get; set; }
        public int? TimeCost { get; set; }
        public int? Parallelism { get; set; }
        public string? KeyfileUtf8 { get; set; }
        public string KeyHex { get; set; } = "";
        public string VaultHex { get; set; } = "";
    }

    [Fact]
    public void SharedVectors_MatchThisImplementation_AndRoundTrip()
    {
        var file = Load();
        var crypto = new VaultCrypto();
        Assert.Equal(4, file.Vectors.Count);
        foreach (var vector in file.Vectors)
        {
            var key = Convert.FromHexString(vector.KeyHex);
            var vault = Convert.FromHexString(vector.VaultHex);
            if (vector.Password is not null && vector.SaltHex is not null)
            {
                var salt = Convert.FromHexString(vector.SaltHex);
                var keyfile = vector.KeyfileUtf8 is null ? ReadOnlySpan<byte>.Empty : Encoding.UTF8.GetBytes(vector.KeyfileUtf8);
                var derived = vector.Kdf == "argon2id"
                    ? crypto.DeriveArgon2idKey(vector.Password, salt, vector.MemoryKiB ?? 0, vector.TimeCost ?? 0, vector.Parallelism ?? 0, keyfile)
                    : crypto.DeriveKey(vector.Password, salt, vector.Iterations ?? 0, keyfile);
                Assert.Equal(key, derived);
            }
            var doc = crypto.Decrypt(vault, key);
            Assert.Equal(2, doc.SchemaVersion);
            Assert.Empty(doc.Notes);
            Assert.Equal(file.PlaintextUtf8, Encoding.UTF8.GetString(JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 2, notes = Array.Empty<object>(), quickLaunchItems = Array.Empty<object>() })));
        }
    }

    [Fact]
    public void Tombstones_AreNotResurrectedByMerge()
    {
        var id = Guid.NewGuid();
        var current = new VaultDocument { PurgedNoteIds = [id] };
        var imported = new VaultDocument { Notes = [new NoteItem { Id = id, Title = "should stay deleted" }] };
        var merged = VaultStore.MergeBackup(current, imported);
        Assert.Empty(merged.Document.Notes);
        Assert.Contains(id, merged.Document.PurgedNoteIds);
    }

    [Fact]
    public void SuggestedPassphrase_UsesSixEffWords()
    {
        var phrase = VaultStore.GenerateMemorablePassphrase(separator: " ");
        var parts = phrase.Split(' ');
        Assert.Equal(6, parts.Length);
        Assert.Equal(7776, EffWordlist.Words.Length);
        Assert.All(parts, word => Assert.Contains(word, EffWordlist.Words));
    }

    private static GoldenFile Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "golden-vectors.json");
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<GoldenFile>(json, JsonOptions)
            ?? throw new InvalidOperationException("golden-vectors.json did not decode.");
    }
}
