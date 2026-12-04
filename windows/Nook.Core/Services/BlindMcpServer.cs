using System.Text.Json;
using System.Text.Json.Nodes;
using Nook.Core.Models;
using Nook.Core.Storage;

namespace Nook.Core.Services;

public sealed record McpServerOptions(
    IReadOnlyList<string>? AllowedFolders = null,
    IntegrationSettings? IntegrationSettings = null,
    string? WorkspaceRoot = null);

/// <summary>
/// Schema-only Model Context Protocol (MCP) server speaking JSON-RPC 2.0 over stdin/stdout.
/// <para>
/// <b>SECURITY INVARIANT:</b> NEVER returns any raw secret value in any tool response or error.
/// Enforces <c>--allow-folders</c> scope when provided, and runs a final paranoia redaction sweep
/// over every serialized response.
/// </para>
/// </summary>
public sealed class BlindMcpServer
{
    public const string ProtocolVersion = "2024-11-05";
    public const string ServerName = "nook-vault-mcp";

    private static readonly JsonSerializerOptions CompactJson = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions PrettyJson = new()
    {
        WriteIndented = true
    };

    private readonly VaultDocument _document;
    private readonly McpServerOptions _options;
    private readonly HashSet<string>? _allowedFolderSet;
    private readonly List<string> _nonTrivialSecretValues;

    public BlindMcpServer(VaultDocument document, McpServerOptions? options = null)
    {
        _document = document;
        _options = options ?? new McpServerOptions();

        var scopeList = _options.AllowedFolders?
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => f.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        _allowedFolderSet = scopeList is { Count: > 0 }
            ? new HashSet<string>(scopeList, StringComparer.OrdinalIgnoreCase)
            : null;

        // Defense-in-depth redaction index: collect all non-trivial secret values (and history)
        // so NO serialized response or error can ever accidentally echo a secret value.
        var secrets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var note in _document.Notes)
        {
            foreach (var entry in note.Secrets)
            {
                if (!string.IsNullOrWhiteSpace(entry.Value) && entry.Value.Trim().Length >= 6)
                {
                    secrets.Add(entry.Value);
                    secrets.Add(entry.Value.Trim());
                }
                foreach (var hist in entry.PreviousValues)
                {
                    if (!string.IsNullOrWhiteSpace(hist.Value) && hist.Value.Trim().Length >= 6)
                    {
                        secrets.Add(hist.Value);
                        secrets.Add(hist.Value.Trim());
                    }
                }
            }
        }
        _nonTrivialSecretValues = secrets.OrderByDescending(s => s.Length).ToList();
    }

    public static string BuildClientConfigJson(
        string cliCommand = "nook-cli.exe",
        IReadOnlyList<string>? allowedFolders = null,
        string? customVaultPath = null)
    {
        var args = new List<string> { "mcp" };
        var folders = allowedFolders?
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => f.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (folders is { Count: > 0 })
        {
            args.Add("--allow-folders");
            args.Add(string.Join(",", folders));
        }
        if (!string.IsNullOrWhiteSpace(customVaultPath))
        {
            args.Add("--vault");
            args.Add(customVaultPath.Trim());
        }

        var config = new
        {
            mcpServers = new Dictionary<string, object>
            {
                ["nook"] = new
                {
                    command = string.IsNullOrWhiteSpace(cliCommand) ? "nook-cli.exe" : cliCommand.Trim(),
                    args
                }
            }
        };
        return JsonSerializer.Serialize(config, PrettyJson);
    }

    public void RunStdioLoop(TextReader input, TextWriter output)
    {
        while (input.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var response = HandleJsonRpcLine(line);
            if (response is not null)
            {
                output.WriteLine(response);
                output.Flush();
            }
        }
    }

    /// <summary>
    /// Handles a single JSON-RPC 2.0 request line. Returns <c>null</c> for notifications (such as <c>notifications/initialized</c>).
    /// </summary>
    public string? HandleJsonRpcLine(string line)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(line);
        }
        catch
        {
            return SanitizeOutput(BuildErrorResponse(null, -32700, "Parse error: invalid JSON."));
        }

        if (root is not JsonObject reqObj)
        {
            return SanitizeOutput(BuildErrorResponse(null, -32600, "Invalid Request: expected JSON object."));
        }

        var hasId = reqObj.TryGetPropertyValue("id", out var idNode);
        var idClone = idNode?.DeepClone();
        var method = reqObj["method"]?.GetValue<string>()?.Trim();

        if (string.IsNullOrEmpty(method))
        {
            return hasId ? SanitizeOutput(BuildErrorResponse(idClone, -32600, "Invalid Request: missing method.")) : null;
        }

        if (method == "notifications/initialized" || method.StartsWith("notifications/", StringComparison.Ordinal))
        {
            return null;
        }

        if (!hasId)
        {
            // JSON-RPC 2.0 notifications without an id never receive a response.
            return null;
        }

        try
        {
            var resultObj = method switch
            {
                "initialize" => HandleInitialize(),
                "ping" => new JsonObject(),
                "tools/list" => HandleToolsList(),
                "tools/call" => HandleToolsCall(reqObj["params"] as JsonObject),
                _ => null
            };

            if (resultObj is null)
            {
                return SanitizeOutput(BuildErrorResponse(idClone, -32601, $"Method not found: {method}"));
            }

            return SanitizeOutput(BuildSuccessResponse(idClone, resultObj));
        }
        catch (Exception ex)
        {
            return SanitizeOutput(BuildErrorResponse(idClone, -32603, $"Internal error: {ex.Message}"));
        }
    }

    private static JsonObject HandleInitialize() => new()
    {
        ["protocolVersion"] = ProtocolVersion,
        ["capabilities"] = new JsonObject
        {
            ["tools"] = new JsonObject()
        },
        ["serverInfo"] = new JsonObject
        {
            ["name"] = ServerName,
            ["version"] = AppSettings.AppVersion
        }
    };

    private static JsonObject HandleToolsList()
    {
        var tools = new JsonArray
        {
            BuildToolDef(
                "nook_list_folders",
                "List vault folder names, note counts, and key counts (schema metadata only; never returns secret values).",
                new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() }),

            BuildToolDef(
                "nook_list_items",
                "List vault notes and their secret field labels/metadata (never returns secret values or note body content).",
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["folder"] = new JsonObject { ["type"] = "string", ["description"] = "Optional folder filter" },
                        ["query"] = new JsonObject { ["type"] = "string", ["description"] = "Optional title/label filter" }
                    }
                }),

            BuildToolDef(
                "nook_check_env_schema",
                "Check which required environment variable names exist in a vault folder (returns key names only; zero secret values).",
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["folder"] = new JsonObject { ["type"] = "string", ["description"] = "Vault folder name" },
                        ["requiredKeys"] = new JsonObject
                        {
                            ["type"] = "array",
                            ["items"] = new JsonObject { ["type"] = "string" },
                            ["description"] = "Required env var key names"
                        }
                    },
                    ["required"] = new JsonArray("folder", "requiredKeys")
                }),

            BuildToolDef(
                "nook_scan_leaks",
                "Scan a repository path or staged git files for leaked plaintext secrets. Returns ONLY redacted previews, file, line, rule, and suggested Nook folder/key.",
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["path"] = new JsonObject { ["type"] = "string", ["description"] = "File or directory path to scan" },
                        ["staged"] = new JsonObject { ["type"] = "boolean", ["description"] = "When true, scan staged git files in path" }
                    }
                }),

            BuildToolDef(
                "nook_cloud_diff_plan",
                "Compute a dry-run Cloud/CI secret diff plan using SHA-256 fingerprints only (zero plaintext secret values).",
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["targetName"] = new JsonObject { ["type"] = "string", ["description"] = "Configured cloud bridge target name" },
                        ["folder"] = new JsonObject { ["type"] = "string", ["description"] = "Vault folder name (when not using targetName)" },
                        ["provider"] = new JsonObject { ["type"] = "string", ["description"] = "cloudflare | github | railway" },
                        ["remoteKeys"] = new JsonObject
                        {
                            ["type"] = "array",
                            ["items"] = new JsonObject { ["type"] = "string" },
                            ["description"] = "Optional list of remote key names for offline diff planning"
                        }
                    }
                }),

            BuildToolDef(
                "nook_proxy_status",
                "Return host-pinned credential proxy opt-in status and pinned host allowlist (never returns tokens or secrets).",
                new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() })
        };

        return new JsonObject { ["tools"] = tools };
    }

    private static JsonObject BuildToolDef(string name, string description, JsonObject inputSchema) => new()
    {
        ["name"] = name,
        ["description"] = description,
        ["inputSchema"] = inputSchema
    };

    private JsonObject HandleToolsCall(JsonObject? paramsObj)
    {
        var toolName = paramsObj?["name"]?.GetValue<string>()?.Trim();
        var args = paramsObj?["arguments"] as JsonObject ?? new JsonObject();

        if (string.IsNullOrEmpty(toolName))
        {
            return BuildToolResult(new { error = "Missing tool name." }, isError: true);
        }

        return toolName switch
        {
            "nook_list_folders" => ToolListFolders(),
            "nook_list_items" => ToolListItems(args),
            "nook_check_env_schema" => ToolCheckEnvSchema(args),
            "nook_scan_leaks" => ToolScanLeaks(args),
            "nook_cloud_diff_plan" => ToolCloudDiffPlan(args),
            "nook_proxy_status" => ToolProxyStatus(),
            _ => BuildToolResult(new { error = $"Unknown tool '{toolName}'." }, isError: true)
        };
    }

    private JsonObject ToolListFolders()
    {
        var scoped = ScopedActiveNotes();
        var folders = scoped
            .Where(n => n.NormalizedFolder is not null)
            .GroupBy(n => n.NormalizedFolder!, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new
            {
                name = g.Key,
                noteCount = g.Count(),
                keyCount = g.Sum(n => n.Secrets.Count(s => !string.IsNullOrWhiteSpace(s.Value)))
            })
            .ToList();

        return BuildToolResult(new
        {
            schemaOnly = true,
            scopedFolders = _allowedFolderSet?.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList() ?? [],
            folders
        });
    }

    private JsonObject ToolListItems(JsonObject args)
    {
        var requestedFolder = args["folder"]?.GetValue<string>()?.Trim();
        var query = args["query"]?.GetValue<string>()?.Trim();

        if (!string.IsNullOrEmpty(requestedFolder) && !IsFolderAllowed(requestedFolder))
        {
            return BuildToolResult(new
            {
                error = $"Folder '{requestedFolder}' is outside the configured --allow-folders MCP scope."
            }, isError: true);
        }

        var notes = ScopedActiveNotes();
        if (!string.IsNullOrEmpty(requestedFolder))
        {
            notes = notes.Where(n => string.Equals(n.NormalizedFolder, requestedFolder, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        if (!string.IsNullOrEmpty(query))
        {
            var q = query.ToLowerInvariant();
            notes = notes.Where(n =>
                n.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (n.NormalizedFolder?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                n.Secrets.Any(s => s.Label.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
        }

        // Metadata ONLY — never include SecretEntry.Value, PreviousValues, or NoteItem.Body!
        var items = notes.Select(n => new
        {
            id = n.Id,
            title = n.Title,
            folder = n.NormalizedFolder,
            category = n.Category.DisplayName(),
            isPinned = n.IsPinned,
            updatedAt = n.UpdatedAt,
            fields = n.Secrets.Select(s => new
            {
                label = s.Label,
                hasValue = !string.IsNullOrWhiteSpace(s.Value),
                isMasked = s.IsMaskedByDefault,
                isTotp = TotpGenerator.ConfigurationFor(s) is not null,
                expiryStatus = s.GetExpiryState()?.BadgeLabel
            }).ToList(),
            attachments = n.Attachments.Select(a => new { a.Filename, a.MimeType, a.FormattedSize }).ToList()
        }).ToList();

        return BuildToolResult(new { schemaOnly = true, count = items.Count, items });
    }

    private JsonObject ToolCheckEnvSchema(JsonObject args)
    {
        var folder = args["folder"]?.GetValue<string>()?.Trim();
        if (string.IsNullOrEmpty(folder))
        {
            return BuildToolResult(new { error = "Parameter 'folder' is required." }, isError: true);
        }

        if (!IsFolderAllowed(folder))
        {
            return BuildToolResult(new
            {
                error = $"Folder '{folder}' is outside the configured --allow-folders MCP scope."
            }, isError: true);
        }

        var requiredKeys = new List<string>();
        if (args["requiredKeys"] is JsonArray arr)
        {
            foreach (var item in arr)
            {
                var k = item?.GetValue<string>()?.Trim();
                if (!string.IsNullOrEmpty(k)) requiredKeys.Add(k);
            }
        }

        var scopedDoc = new VaultDocument { Notes = ScopedActiveNotes() };
        var resolved = VaultStore.ResolveEnvironment(folder, scopedDoc);
        var presentKeySet = resolved is not null
            ? new HashSet<string>(resolved.Variables.Keys, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var present = requiredKeys.Where(presentKeySet.Contains).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var missing = requiredKeys.Where(k => !presentKeySet.Contains(k)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var extra = presentKeySet.Where(k => !requiredKeys.Contains(k, StringComparer.OrdinalIgnoreCase)).OrderBy(k => k, StringComparer.Ordinal).ToList();

        return BuildToolResult(new
        {
            schemaOnly = true,
            folder,
            complete = missing.Count == 0,
            presentKeys = present,
            missingKeys = missing,
            extraVaultKeys = extra
        });
    }

    private JsonObject ToolScanLeaks(JsonObject args)
    {
        var pathArg = args["path"]?.GetValue<string>()?.Trim();
        var staged = args["staged"]?.GetValue<bool>() ?? false;
        var targetPath = !string.IsNullOrWhiteSpace(pathArg)
            ? Path.GetFullPath(pathArg)
            : (!string.IsNullOrWhiteSpace(_options.WorkspaceRoot) ? Path.GetFullPath(_options.WorkspaceRoot) : Directory.GetCurrentDirectory());

        var report = staged
            ? RepoSecretGuard.ScanStagedGitFiles(targetPath)
            : RepoSecretGuard.ScanPath(targetPath);

        return BuildToolResult(new
        {
            schemaOnly = true,
            rootPath = report.RootPath,
            mode = report.Mode,
            scannedFileCount = report.ScannedFileCount,
            hasLeaks = report.HasLeaks,
            findingCount = report.Findings.Count,
            findings = report.Findings.Select(f => new
            {
                file = f.FilePath,
                line = f.LineNumber,
                rule = f.RuleId,
                provider = f.Provider,
                redactedPreview = f.RedactedPreview,
                suggestedFolder = f.SuggestedFolder,
                suggestedKey = f.SuggestedKey
            }).ToList()
        });
    }

    private JsonObject ToolCloudDiffPlan(JsonObject args)
    {
        var targetName = args["targetName"]?.GetValue<string>()?.Trim();
        var folderArg = args["folder"]?.GetValue<string>()?.Trim();
        var providerArg = args["provider"]?.GetValue<string>()?.Trim();

        CloudBridgeTarget? target = null;
        if (!string.IsNullOrEmpty(targetName))
        {
            target = _options.IntegrationSettings?.CloudTargets
                .FirstOrDefault(t => string.Equals(t.Name.Trim(), targetName, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return BuildToolResult(new { error = $"Cloud bridge target '{targetName}' not found." }, isError: true);
            }
        }
        else if (!string.IsNullOrEmpty(folderArg))
        {
            var provider = CloudProviderKindExtensions.Parse(providerArg) ?? CloudProviderKind.Cloudflare;
            target = new CloudBridgeTarget
            {
                Name = $"{folderArg}-{provider.ToString().ToLowerInvariant()}",
                Provider = provider,
                VaultFolder = folderArg,
                Stage = "dev"
            };
        }
        else
        {
            var targets = (_options.IntegrationSettings?.CloudTargets ?? [])
                .Where(t => IsFolderAllowed(t.VaultFolder))
                .Select(t => new
                {
                    t.Name,
                    provider = t.Provider.DisplayName(),
                    t.VaultFolder,
                    t.Stage,
                    isProduction = CloudSecretBridge.IsProductionStage(t.Stage, t.ProviderEnvironment),
                    t.LastPushedAt,
                    trackedFingerprints = t.LastPushedFingerprints.Count
                })
                .ToList();
            return BuildToolResult(new { schemaOnly = true, configuredTargets = targets });
        }

        if (!IsFolderAllowed(target.VaultFolder))
        {
            return BuildToolResult(new
            {
                error = $"Target vault folder '{target.VaultFolder}' is outside the configured --allow-folders MCP scope."
            }, isError: true);
        }

        var remoteKeys = new List<RemoteCloudSecretInfo>();
        if (args["remoteKeys"] is JsonArray remoteArr)
        {
            foreach (var elem in remoteArr)
            {
                var k = elem?.GetValue<string>()?.Trim();
                if (!string.IsNullOrEmpty(k)) remoteKeys.Add(new RemoteCloudSecretInfo(k, null));
            }
        }
        else
        {
            // Fall back to previously pushed fingerprint keys for offline schema diff planning
            foreach (var k in target.LastPushedFingerprints.Keys)
            {
                remoteKeys.Add(new RemoteCloudSecretInfo(k, target.LastPushedAt));
            }
        }

        var scopedDoc = new VaultDocument { Notes = ScopedActiveNotes() };
        var vars = VaultStore.ResolveEnvironment(target.VaultFolder, scopedDoc)?.Variables ?? new Dictionary<string, string>();
        var plan = CloudSecretBridge.ComputeDiffPlan(target, vars, remoteKeys);

        return BuildToolResult(new
        {
            schemaOnly = true,
            dryRunOnly = true,
            plan
        });
    }

    private JsonObject ToolProxyStatus()
    {
        var integ = _options.IntegrationSettings ?? new IntegrationSettings();
        return BuildToolResult(new
        {
            schemaOnly = true,
            proxyOptInEnabled = integ.AllowCredentialProxy,
            mcpOptInEnabled = integ.AllowMcpServer,
            cloudBridgesOptInEnabled = integ.AllowCloudBridges,
            pinnedHosts = integ.PinnedProxyHosts,
            allowedMcpFolders = _allowedFolderSet?.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList()
                ?? integ.AllowedMcpFolders,
            bindAddress = "127.0.0.1",
            requiresConstantTimeToken = true,
            exampleCliCommand = HostPinnedCredentialProxy.BuildCliCommand(integ.PinnedProxyHosts)
        });
    }

    private List<NoteItem> ScopedActiveNotes() =>
        _document.Notes
            .Where(n => !n.IsTrashed)
            .Where(n => _allowedFolderSet is null || (n.NormalizedFolder is not null && _allowedFolderSet.Contains(n.NormalizedFolder)))
            .ToList();

    private bool IsFolderAllowed(string? folder)
    {
        if (_allowedFolderSet is null) return true;
        return !string.IsNullOrWhiteSpace(folder) && _allowedFolderSet.Contains(folder.Trim());
    }

    private static JsonObject BuildToolResult(object payload, bool isError = false)
    {
        var text = JsonSerializer.Serialize(payload, CompactJson);
        return new JsonObject
        {
            ["content"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = text
                }
            },
            ["isError"] = isError
        };
    }

    private static string BuildSuccessResponse(JsonNode? id, JsonObject result)
    {
        var resp = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["result"] = result
        };
        return resp.ToJsonString(CompactJson);
    }

    private static string BuildErrorResponse(JsonNode? id, int code, string message)
    {
        var resp = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message
            }
        };
        return resp.ToJsonString(CompactJson);
    }

    private string SanitizeOutput(string json)
    {
        var sanitized = json;
        foreach (var secret in _nonTrivialSecretValues)
        {
            if (sanitized.Contains(secret, StringComparison.Ordinal))
            {
                sanitized = sanitized.Replace(secret, "[REDACTED_BY_NOOK_MCP]", StringComparison.Ordinal);
            }
        }
        return sanitized;
    }
}
