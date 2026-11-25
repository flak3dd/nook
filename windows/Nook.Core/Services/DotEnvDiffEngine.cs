using System.Text;

namespace Nook.Core.Services;

public enum DotEnvDriftStatus
{
    MissingInLocal,
    MissingInVault,
    DifferentValue
}

public sealed record DotEnvDriftEntry(
    string Key,
    DotEnvDriftStatus Status,
    string? VaultValue,
    string? LocalValue);

public sealed record DotEnvDiffReport(
    string FolderName,
    List<DotEnvDriftEntry> MissingInLocal,
    List<DotEnvDriftEntry> MissingInVault,
    List<DotEnvDriftEntry> DifferentValues,
    int MatchingCount)
{
    public int TotalDriftCount => MissingInLocal.Count + MissingInVault.Count + DifferentValues.Count;
    public IEnumerable<DotEnvDriftEntry> AllDrifts => MissingInLocal.Concat(DifferentValues).Concat(MissingInVault);
}

/// <summary>
/// Compares local .env files against Nook vault folders and syncs drifted keys in either direction.
/// </summary>
public static class DotEnvDiffEngine
{
    public static Dictionary<string, string> ParseDotEnv(string content)
    {
        var vars = new Dictionary<string, string>(StringComparer.Ordinal);
        var normalized = (content ?? string.Empty).Replace("\r\n", "\n");
        foreach (var rawLine in normalized.Split('\n'))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#')) continue;
            if (line.StartsWith("export ", StringComparison.Ordinal))
            {
                line = line["export ".Length..].Trim();
            }
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            if (string.IsNullOrEmpty(key)) continue;
            var val = line[(eq + 1)..].Trim();
            if ((val.StartsWith('"') && val.EndsWith('"') && val.Length >= 2) ||
                (val.StartsWith('\'') && val.EndsWith('\'') && val.Length >= 2))
            {
                val = val[1..^1];
            }
            else if (val.IndexOf(" #", StringComparison.Ordinal) is var cIdx and >= 0)
            {
                val = val[..cIdx].Trim();
            }
            vars[key] = val;
        }
        return vars;
    }

    public static DotEnvDiffReport Diff(string folderName, IReadOnlyDictionary<string, string> vaultVars, string localDotEnvContent)
    {
        var localVars = ParseDotEnv(localDotEnvContent);
        var allKeys = vaultVars.Keys.Union(localVars.Keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal);

        var missingLocal = new List<DotEnvDriftEntry>();
        var missingVault = new List<DotEnvDriftEntry>();
        var diffVals = new List<DotEnvDriftEntry>();
        var matching = 0;

        foreach (var key in allKeys)
        {
            var inVault = vaultVars.TryGetValue(key, out var vVal);
            var inLocal = localVars.TryGetValue(key, out var lVal);
            if (inVault && !inLocal) missingLocal.Add(new DotEnvDriftEntry(key, DotEnvDriftStatus.MissingInLocal, vVal, null));
            else if (!inVault && inLocal) missingVault.Add(new DotEnvDriftEntry(key, DotEnvDriftStatus.MissingInVault, null, lVal));
            else if (inVault && inLocal)
            {
                if (string.Equals(vVal, lVal, StringComparison.Ordinal)) matching++;
                else diffVals.Add(new DotEnvDriftEntry(key, DotEnvDriftStatus.DifferentValue, vVal, lVal));
            }
        }

        return new DotEnvDiffReport(folderName, missingLocal, missingVault, diffVals, matching);
    }

    public static string PatchDotEnvContent(string existingContent, IReadOnlyDictionary<string, string> vaultVars)
    {
        var normalized = (existingContent ?? string.Empty).Replace("\r\n", "\n");
        var lines = string.IsNullOrEmpty(normalized) ? new List<string>() : normalized.Split('\n').ToList();
        var updatedKeys = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#')) continue;
            var hadExport = false;
            if (trimmed.StartsWith("export ", StringComparison.Ordinal))
            {
                hadExport = true;
                trimmed = trimmed["export ".Length..].Trim();
            }
            var eq = trimmed.IndexOf('=');
            if (eq <= 0) continue;
            var key = trimmed[..eq].Trim();
            if (vaultVars.TryGetValue(key, out var newVal))
            {
                lines[i] = $"{(hadExport ? "export " : string.Empty)}{key}={FormatEnvValue(newVal)}";
                updatedKeys.Add(key);
            }
        }

        var remaining = vaultVars.Keys.Where(k => !updatedKeys.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (remaining.Count > 0)
        {
            if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1])) lines.Add(string.Empty);
            lines.Add("# Synced from Nook");
            foreach (var key in remaining)
            {
                lines.Add($"{key}={FormatEnvValue(vaultVars[key])}");
            }
        }

        return string.Join("\n", lines).TrimEnd('\r', '\n') + "\n";
    }

    private static string FormatEnvValue(string value)
    {
        if (value.Contains(' ') || value.Contains('#') || value.Contains('"'))
        {
            return $"\"{value.Replace("\"", "\\\"")}\"";
        }
        return value;
    }
}
