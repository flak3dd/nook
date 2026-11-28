namespace Nook.Core.Security;

/// <summary>EFF large wordlist (7,776 words), shared with the Swift passphrase generator.</summary>
public static class EffWordlist
{
    public static string[] Words { get; } = Load();

    private static string[] Load()
    {
        var stream = typeof(EffWordlist).Assembly.GetManifestResourceStream("Nook.Core.eff-large-wordlist.txt")
            ?? throw new InvalidOperationException("EFF large wordlist resource is missing.");
        using var reader = new StreamReader(stream);
        var words = reader.ReadToEnd()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length != 7776)
            throw new InvalidOperationException($"EFF large wordlist must contain 7776 words, found {words.Length}.");
        return words;
    }
}
