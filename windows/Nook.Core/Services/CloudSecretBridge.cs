using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Nook.Core.Services;

[JsonConverter(typeof(JsonStringEnumConverter<CloudProviderKind>))]
public enum CloudProviderKind
{
    [JsonStringEnumMemberName("cloudflare")] Cloudflare,
    [JsonStringEnumMemberName("github")] GitHub,
    [JsonStringEnumMemberName("railway")] Railway
}

public static class CloudProviderKindExtensions
{
    public static string DisplayName(this CloudProviderKind kind) => kind switch
    {
        CloudProviderKind.Cloudflare => "Cloudflare Workers",
        CloudProviderKind.GitHub => "GitHub Actions",
        CloudProviderKind.Railway => "Railway",
        _ => kind.ToString()
    };

    public static string CliBinaryName(this CloudProviderKind kind) => kind switch
    {
        CloudProviderKind.Cloudflare => "wrangler",
        CloudProviderKind.GitHub => "gh",
        CloudProviderKind.Railway => "railway",
        _ => "wrangler"
    };

    public static CloudProviderKind? Parse(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "cloudflare" or "cf" or "wrangler" or "workers" => CloudProviderKind.Cloudflare,
        "github" or "gh" or "github-actions" => CloudProviderKind.GitHub,
        "railway" or "rw" => CloudProviderKind.Railway,
        _ => null
    };
}

/// <summary>
/// Configured Cloud/CI deployment bridge target.
/// Stores ONLY per-key SHA-256 fingerprints and push timestamps — NEVER plaintext secret values.
/// </summary>
public sealed class CloudBridgeTarget
{
    private Dictionary<string, string> _lastPushedFingerprints = new(StringComparer.Ordinal);

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public CloudProviderKind Provider { get; set; } = CloudProviderKind.Cloudflare;
    public string VaultFolder { get; set; } = string.Empty;
    public string Stage { get; set; } = "dev";
    public string ProjectOrRepo { get; set; } = string.Empty;
    public string? ServiceOrWorker { get; set; }
    public string? ProviderEnvironment { get; set; }
    public string? WorkingDirectory { get; set; }
    public DateTimeOffset? LastPushedAt { get; set; }

    /// <summary>
    /// Per-key lowercase SHA-256 hex fingerprints of values last pushed by Nook. Never stores plaintext values.
    /// </summary>
    public Dictionary<string, string> LastPushedFingerprints
    {
        get => _lastPushedFingerprints;
        set => _lastPushedFingerprints = value is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(value, StringComparer.Ordinal);
    }
}

public sealed record RemoteCloudSecretInfo(string Key, DateTimeOffset? UpdatedAt = null);

[JsonConverter(typeof(JsonStringEnumConverter<CloudSecretDiffKind>))]
public enum CloudSecretDiffKind
{
    [JsonStringEnumMemberName("added")] Added,
    [JsonStringEnumMemberName("changed")] Changed,
    [JsonStringEnumMemberName("unchanged")] Unchanged,
    [JsonStringEnumMemberName("remoteDrift")] RemoteDrift,
    [JsonStringEnumMemberName("remoteOnly")] RemoteOnly
}

/// <summary>
/// Diff item for a single secret key. Contains ONLY key name, status, timestamps, and short SHA-256 prefixes — zero plaintext values.
/// </summary>
public sealed record CloudSecretDiffItem(
    string Key,
    CloudSecretDiffKind Kind,
    string? LocalFingerprintPrefix,
    string? LastPushedFingerprintPrefix,
    DateTimeOffset? RemoteUpdatedAt,
    string Message);

public sealed record CloudDiffPlan(
    string TargetName,
    CloudProviderKind Provider,
    string VaultFolder,
    string Stage,
    bool IsProductionStage,
    List<CloudSecretDiffItem> Items,
    DateTimeOffset ComputedAt)
{
    public int AddedCount => Items.Count(i => i.Kind == CloudSecretDiffKind.Added);
    public int ChangedCount => Items.Count(i => i.Kind == CloudSecretDiffKind.Changed);
    public int UnchangedCount => Items.Count(i => i.Kind == CloudSecretDiffKind.Unchanged);
    public int RemoteDriftCount => Items.Count(i => i.Kind == CloudSecretDiffKind.RemoteDrift);
    public int RemoteOnlyCount => Items.Count(i => i.Kind == CloudSecretDiffKind.RemoteOnly);
    public bool HasPendingPushChanges => AddedCount + ChangedCount + RemoteDriftCount > 0;
}

public sealed record CloudPushPreconditionResult(
    bool CanExecutePush,
    bool IsDryRunOnly,
    bool RequiresProdConfirmation,
    string? BlockingReason);

public sealed record CloudCliInvocation(
    string FileName,
    IReadOnlyList<string> Arguments,
    string? StdinPayload,
    string? WorkingDirectory);

public sealed record CloudPushExecutionResult(
    bool Succeeded,
    bool WasDryRun,
    int PushedKeyCount,
    CloudDiffPlan Plan,
    string Message);

/// <summary>
/// Dry-run-first Cloud & CI secret bridge for Cloudflare Workers (<c>wrangler</c>),
/// GitHub Actions (<c>gh</c>), and Railway (<c>railway</c>).
/// Never passes secret values on process argv (streams via stdin only) and stores ONLY SHA-256 fingerprints.
/// </summary>
public static class CloudSecretBridge
{
    private static readonly Regex SafeKeyRegex = new(@"^[A-Za-z_][A-Za-z0-9_]{0,127}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string ComputeFingerprint(string secretValue)
    {
        var bytes = Encoding.UTF8.GetBytes(secretValue ?? string.Empty);
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    public static bool IsProductionStage(string? stage, string? providerEnvironment = null) =>
        MatchesProdToken(stage) || MatchesProdToken(providerEnvironment);

    private static bool MatchesProdToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var norm = value.Trim().ToLowerInvariant();
        return norm is "prod" or "production" or "main" or "live" ||
               norm.StartsWith("prod-", StringComparison.Ordinal) ||
               norm.StartsWith("prod_", StringComparison.Ordinal) ||
               norm.EndsWith("-prod", StringComparison.Ordinal) ||
               norm.EndsWith("_prod", StringComparison.Ordinal);
    }

    public static CloudDiffPlan ComputeDiffPlan(
        CloudBridgeTarget target,
        IReadOnlyDictionary<string, string> vaultVars,
        IReadOnlyList<RemoteCloudSecretInfo> remoteSecrets,
        DateTimeOffset? now = null)
    {
        var ts = now ?? DateTimeOffset.UtcNow;
        var remoteMap = new Dictionary<string, RemoteCloudSecretInfo>(StringComparer.Ordinal);
        foreach (var r in remoteSecrets)
        {
            if (!string.IsNullOrWhiteSpace(r.Key)) remoteMap[r.Key.Trim()] = r;
        }

        var items = new List<CloudSecretDiffItem>();

        foreach (var key in vaultVars.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var localFp = ComputeFingerprint(vaultVars[key]);
            var localPrefix = ShortPrefix(localFp);
            var hasLastFp = target.LastPushedFingerprints.TryGetValue(key, out var lastFp) && !string.IsNullOrEmpty(lastFp);
            var lastPrefix = hasLastFp ? ShortPrefix(lastFp!) : null;

            if (!remoteMap.TryGetValue(key, out var remoteInfo))
            {
                items.Add(new CloudSecretDiffItem(
                    key,
                    CloudSecretDiffKind.Added,
                    localPrefix,
                    lastPrefix,
                    RemoteUpdatedAt: null,
                    Message: "Missing on remote provider; will be created on push."));
                continue;
            }

            var hasRemoteDrift = remoteInfo.UpdatedAt.HasValue &&
                                 target.LastPushedAt.HasValue &&
                                 remoteInfo.UpdatedAt.Value > target.LastPushedAt.Value.AddSeconds(5);

            if (hasRemoteDrift)
            {
                var localChanged = !hasLastFp || !string.Equals(localFp, lastFp, StringComparison.OrdinalIgnoreCase);
                items.Add(new CloudSecretDiffItem(
                    key,
                    CloudSecretDiffKind.RemoteDrift,
                    localPrefix,
                    lastPrefix,
                    remoteInfo.UpdatedAt,
                    localChanged
                        ? $"Remote updated at {remoteInfo.UpdatedAt:u} after last Nook push ({target.LastPushedAt:u}) AND local vault value changed."
                        : $"Remote updated at {remoteInfo.UpdatedAt:u} after last Nook push ({target.LastPushedAt:u}); pushing will overwrite remote changes."));
                continue;
            }

            if (!hasLastFp)
            {
                items.Add(new CloudSecretDiffItem(
                    key,
                    CloudSecretDiffKind.Changed,
                    localPrefix,
                    LastPushedFingerprintPrefix: null,
                    remoteInfo.UpdatedAt,
                    Message: "Exists remotely with no prior Nook fingerprint; will update on push."));
            }
            else if (!string.Equals(localFp, lastFp, StringComparison.OrdinalIgnoreCase))
            {
                items.Add(new CloudSecretDiffItem(
                    key,
                    CloudSecretDiffKind.Changed,
                    localPrefix,
                    lastPrefix,
                    remoteInfo.UpdatedAt,
                    Message: "Local vault value changed since last push."));
            }
            else
            {
                items.Add(new CloudSecretDiffItem(
                    key,
                    CloudSecretDiffKind.Unchanged,
                    localPrefix,
                    lastPrefix,
                    remoteInfo.UpdatedAt,
                    Message: "Fingerprint matches last push."));
            }
        }

        foreach (var key in remoteMap.Keys.Where(k => !vaultVars.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal))
        {
            items.Add(new CloudSecretDiffItem(
                key,
                CloudSecretDiffKind.RemoteOnly,
                LocalFingerprintPrefix: null,
                LastPushedFingerprintPrefix: target.LastPushedFingerprints.TryGetValue(key, out var lp) ? ShortPrefix(lp) : null,
                RemoteUpdatedAt: remoteMap[key].UpdatedAt,
                Message: "Exists only on remote provider (Nook never auto-deletes remote keys)."));
        }

        return new CloudDiffPlan(
            target.Name,
            target.Provider,
            target.VaultFolder,
            target.Stage,
            IsProductionStage(target.Stage, target.ProviderEnvironment),
            items,
            ts);
    }

    public static CloudPushPreconditionResult ValidatePushPreconditions(
        CloudBridgeTarget target,
        bool apply,
        string? confirmProdTarget,
        bool isReadOnly = false)
    {
        if (isReadOnly)
        {
            return new CloudPushPreconditionResult(
                CanExecutePush: false,
                IsDryRunOnly: !apply,
                RequiresProdConfirmation: false,
                BlockingReason: "Read-only mode is active; pushing secrets to cloud providers is blocked.");
        }

        var isProd = IsProductionStage(target.Stage, target.ProviderEnvironment);

        if (!apply)
        {
            return new CloudPushPreconditionResult(
                CanExecutePush: false,
                IsDryRunOnly: true,
                RequiresProdConfirmation: isProd,
                BlockingReason: "Cloud push defaults to dry-run. Pass --apply to write secrets to the remote provider.");
        }

        if (isProd)
        {
            var expected = target.Name.Trim();
            if (string.IsNullOrWhiteSpace(confirmProdTarget) ||
                !string.Equals(confirmProdTarget.Trim(), expected, StringComparison.Ordinal))
            {
                return new CloudPushPreconditionResult(
                    CanExecutePush: false,
                    IsDryRunOnly: false,
                    RequiresProdConfirmation: true,
                    BlockingReason: $"Production target '{expected}' requires explicit confirmation: --confirm-prod {expected}");
            }
        }

        return new CloudPushPreconditionResult(
            CanExecutePush: true,
            IsDryRunOnly: false,
            RequiresProdConfirmation: isProd,
            BlockingReason: null);
    }

    public static CloudCliInvocation BuildListCommand(CloudBridgeTarget target)
    {
        var args = new List<string>();
        switch (target.Provider)
        {
            case CloudProviderKind.Cloudflare:
                args.AddRange(["secret", "list", "--format", "json"]);
                AppendSafeOption(args, "--name", target.ServiceOrWorker);
                AppendSafeOption(args, "--env", target.ProviderEnvironment);
                return new CloudCliInvocation("wrangler", args, StdinPayload: null, target.WorkingDirectory);

            case CloudProviderKind.GitHub:
                args.AddRange(["secret", "list", "--json", "name,updatedAt"]);
                AppendSafeOption(args, "--repo", target.ProjectOrRepo);
                AppendSafeOption(args, "--env", target.ProviderEnvironment);
                return new CloudCliInvocation("gh", args, StdinPayload: null, target.WorkingDirectory);

            case CloudProviderKind.Railway:
                args.AddRange(["variables", "--json"]);
                AppendSafeOption(args, "--service", target.ServiceOrWorker);
                AppendSafeOption(args, "--environment", target.ProviderEnvironment);
                return new CloudCliInvocation("railway", args, StdinPayload: null, target.WorkingDirectory);

            default:
                throw new NotSupportedException($"Unsupported cloud provider: {target.Provider}");
        }
    }

    /// <summary>
    /// Builds CLI push invocations that ALWAYS stream secret values via stdin and NEVER place secret values in process arguments.
    /// </summary>
    public static List<CloudCliInvocation> BuildPushCommands(
        CloudBridgeTarget target,
        IReadOnlyDictionary<string, string> secretsToPush)
    {
        var validated = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in secretsToPush.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (!SafeKeyRegex.IsMatch(key))
            {
                throw new InvalidOperationException($"Refusing to push invalid secret key name '{key}'.");
            }
            validated[key] = value;
        }

        if (validated.Count == 0) return [];

        switch (target.Provider)
        {
            case CloudProviderKind.Cloudflare:
            {
                var args = new List<string> { "secret", "bulk" };
                AppendSafeOption(args, "--name", target.ServiceOrWorker);
                AppendSafeOption(args, "--env", target.ProviderEnvironment);
                var jsonPayload = JsonSerializer.Serialize(validated);
                return [new CloudCliInvocation("wrangler", args, StdinPayload: jsonPayload, target.WorkingDirectory)];
            }

            case CloudProviderKind.GitHub:
            {
                var list = new List<CloudCliInvocation>(validated.Count);
                foreach (var (key, value) in validated)
                {
                    var args = new List<string> { "secret", "set", key, "--body", "-" };
                    AppendSafeOption(args, "--repo", target.ProjectOrRepo);
                    AppendSafeOption(args, "--env", target.ProviderEnvironment);
                    list.Add(new CloudCliInvocation("gh", args, StdinPayload: value, target.WorkingDirectory));
                }
                return list;
            }

            case CloudProviderKind.Railway:
            {
                var list = new List<CloudCliInvocation>(validated.Count);
                foreach (var (key, value) in validated)
                {
                    var args = new List<string> { "variables", "--set-from-stdin", key };
                    AppendSafeOption(args, "--service", target.ServiceOrWorker);
                    AppendSafeOption(args, "--environment", target.ProviderEnvironment);
                    list.Add(new CloudCliInvocation("railway", args, StdinPayload: value, target.WorkingDirectory));
                }
                return list;
            }

            default:
                throw new NotSupportedException($"Unsupported cloud provider: {target.Provider}");
        }
    }

    public static List<RemoteCloudSecretInfo> ParseRemoteListJson(CloudProviderKind provider, string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var results = new List<RemoteCloudSecretInfo>();

        switch (provider)
        {
            case CloudProviderKind.Cloudflare:
            case CloudProviderKind.GitHub:
                if (root.ValueKind != JsonValueKind.Array) return results;
                foreach (var elem in root.EnumerateArray())
                {
                    if (elem.ValueKind != JsonValueKind.Object) continue;
                    if (!elem.TryGetProperty("name", out var nameProp) || nameProp.ValueKind != JsonValueKind.String) continue;
                    var name = nameProp.GetString()?.Trim();
                    if (string.IsNullOrEmpty(name)) continue;

                    DateTimeOffset? updatedAt = null;
                    if (elem.TryGetProperty("updatedAt", out var updProp) && updProp.ValueKind == JsonValueKind.String &&
                        DateTimeOffset.TryParse(updProp.GetString(), out var parsedUpd))
                    {
                        updatedAt = parsedUpd.ToUniversalTime();
                    }
                    results.Add(new RemoteCloudSecretInfo(name, updatedAt));
                }
                break;

            case CloudProviderKind.Railway:
                if (root.ValueKind == JsonValueKind.Object)
                {
                    // Extract ONLY variable names — discard any remote values immediately!
                    foreach (var prop in root.EnumerateObject())
                    {
                        if (!string.IsNullOrWhiteSpace(prop.Name))
                        {
                            results.Add(new RemoteCloudSecretInfo(prop.Name.Trim(), UpdatedAt: null));
                        }
                    }
                }
                else if (root.ValueKind == JsonValueKind.Array)
                {
                    foreach (var elem in root.EnumerateArray())
                    {
                        if (elem.ValueKind == JsonValueKind.Object &&
                            elem.TryGetProperty("name", out var np) && np.ValueKind == JsonValueKind.String)
                        {
                            var name = np.GetString()?.Trim();
                            if (!string.IsNullOrEmpty(name)) results.Add(new RemoteCloudSecretInfo(name, null));
                        }
                    }
                }
                break;
        }

        return results;
    }

    public static async Task<List<RemoteCloudSecretInfo>> FetchRemoteSecretsAsync(
        CloudBridgeTarget target,
        CancellationToken cancellationToken = default)
    {
        var inv = BuildListCommand(target);
        var (exitCode, stdout, stderr) = await ExecuteInvocationAsync(inv, cancellationToken);
        if (exitCode != 0)
        {
            var errText = string.IsNullOrWhiteSpace(stderr) ? $"exit code {exitCode}" : stderr.Trim();
            throw new InvalidOperationException($"{inv.FileName} failed while listing remote secrets: {errText}");
        }
        return ParseRemoteListJson(target.Provider, stdout);
    }

    public static async Task<CloudDiffPlan> RunDiffAsync(
        CloudBridgeTarget target,
        IReadOnlyDictionary<string, string> vaultVars,
        CancellationToken cancellationToken = default)
    {
        var remote = await FetchRemoteSecretsAsync(target, cancellationToken);
        return ComputeDiffPlan(target, vaultVars, remote);
    }

    public static async Task<CloudPushExecutionResult> ExecutePushAsync(
        CloudBridgeTarget target,
        IReadOnlyDictionary<string, string> vaultVars,
        bool apply,
        string? confirmProdTarget,
        bool isReadOnly = false,
        CancellationToken cancellationToken = default)
    {
        var remote = await FetchRemoteSecretsAsync(target, cancellationToken);
        var plan = ComputeDiffPlan(target, vaultVars, remote);

        var check = ValidatePushPreconditions(target, apply, confirmProdTarget, isReadOnly);
        if (!check.CanExecutePush)
        {
            return new CloudPushExecutionResult(
                Succeeded: check.IsDryRunOnly && !isReadOnly,
                WasDryRun: true,
                PushedKeyCount: 0,
                Plan: plan,
                Message: check.BlockingReason ?? "Dry-run complete (no changes pushed).");
        }

        var keysToPush = plan.Items
            .Where(i => i.Kind is CloudSecretDiffKind.Added or CloudSecretDiffKind.Changed or CloudSecretDiffKind.RemoteDrift)
            .Select(i => i.Key)
            .Where(vaultVars.ContainsKey)
            .ToDictionary(k => k, k => vaultVars[k], StringComparer.Ordinal);

        if (keysToPush.Count == 0)
        {
            return new CloudPushExecutionResult(
                Succeeded: true,
                WasDryRun: false,
                PushedKeyCount: 0,
                Plan: plan,
                Message: "All secrets are already up to date; nothing pushed.");
        }

        var commands = BuildPushCommands(target, keysToPush);
        foreach (var cmd in commands)
        {
            var (exitCode, _, stderr) = await ExecuteInvocationAsync(cmd, cancellationToken);
            if (exitCode != 0)
            {
                var errText = string.IsNullOrWhiteSpace(stderr) ? $"exit code {exitCode}" : stderr.Trim();
                return new CloudPushExecutionResult(
                    Succeeded: false,
                    WasDryRun: false,
                    PushedKeyCount: 0,
                    Plan: plan,
                    Message: $"{cmd.FileName} push failed: {errText}");
            }
        }

        // Persist ONLY SHA-256 fingerprints + timestamp — NEVER plaintext values!
        var pushedAt = DateTimeOffset.UtcNow;
        target.LastPushedAt = pushedAt;
        foreach (var (key, val) in keysToPush)
        {
            target.LastPushedFingerprints[key] = ComputeFingerprint(val);
        }

        return new CloudPushExecutionResult(
            Succeeded: true,
            WasDryRun: false,
            PushedKeyCount: keysToPush.Count,
            Plan: plan,
            Message: $"Pushed {keysToPush.Count} secret(s) to {target.Provider.DisplayName()} ({target.Name}). Saved SHA-256 fingerprints only.");
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> ExecuteInvocationAsync(
        CloudCliInvocation invocation,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = invocation.FileName,
            RedirectStandardInput = invocation.StdinPayload is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (!string.IsNullOrWhiteSpace(invocation.WorkingDirectory) && Directory.Exists(invocation.WorkingDirectory))
        {
            psi.WorkingDirectory = invocation.WorkingDirectory;
        }

        psi.Environment.Remove("NOOK_MASTER_PASSWORD");
        psi.Environment.Remove("NOOK_MASTER_PASSWORD_FILE");

        foreach (var arg in invocation.Arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Could not launch '{invocation.FileName}'. Ensure it is installed on PATH.");

        if (invocation.StdinPayload is not null)
        {
            var bytes = Encoding.UTF8.GetBytes(invocation.StdinPayload);
            await proc.StandardInput.BaseStream.WriteAsync(bytes, cancellationToken);
            await proc.StandardInput.BaseStream.FlushAsync(cancellationToken);
            proc.StandardInput.Close();
        }

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = proc.StandardError.ReadToEndAsync(cancellationToken);
        await proc.WaitForExitAsync(cancellationToken);

        return (proc.ExitCode, await stdoutTask, await stderrTask);
    }

    private static void AppendSafeOption(List<string> args, string flag, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var clean = value.Trim();
        if (clean.StartsWith('-'))
        {
            throw new InvalidOperationException($"Refusing unsafe CLI option value '{clean}' for {flag}.");
        }
        args.Add(flag);
        args.Add(clean);
    }

    private static string ShortPrefix(string sha256Hex) =>
        sha256Hex.Length <= 12 ? sha256Hex : sha256Hex[..12];
}
