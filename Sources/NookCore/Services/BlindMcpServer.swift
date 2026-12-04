import Foundation

/// Runtime configuration for Nook's schema-only Blind MCP Server (`nook mcp`).
public struct BlindMcpOptions: Equatable, Sendable {
    public let allowedFolders: Set<String>?
    public let proxyActive: Bool
    public let pinnedProxyHosts: [String]
    public let cloudTargets: [CloudBridgeTarget]

    public init(
        allowedFolders: Set<String>? = nil,
        proxyActive: Bool = false,
        pinnedProxyHosts: [String] = [],
        cloudTargets: [CloudBridgeTarget] = []
    ) {
        self.allowedFolders = allowedFolders.map { Set($0.map { $0.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() }.filter { !$0.isEmpty }) }
        self.proxyActive = proxyActive
        self.pinnedProxyHosts = pinnedProxyHosts
        self.cloudTargets = cloudTargets
    }
}

/// Schema-only Model Context Protocol (MCP) JSON-RPC 2.0 server over stdio.
/// Hardened security invariant: NEVER returns any raw secret value in any tool output, error, or log.
public enum BlindMcpServer {
    public static let protocolVersion = "2024-11-05"

    /// Generates a ready-to-paste MCP client configuration JSON snippet for Claude Code, Cursor, Antigravity, or Codex.
    public static func buildClientConfigJson(
        cliPath: String,
        allowedFolders: [String] = [],
        vaultPath: String? = nil
    ) -> String {
        var args: [String] = []
        if let vaultPath, !vaultPath.isEmpty {
            args += ["--vault", vaultPath]
        }
        args.append("mcp")
        if !allowedFolders.isEmpty {
            args += ["--allow-folders", allowedFolders.joined(separator: ",")]
        }
        let serverObj: [String: Any] = [
            "command": cliPath,
            "args": args
        ]
        let root: [String: Any] = [
            "mcpServers": [
                "nook": serverObj
            ]
        ]
        guard let data = try? JSONSerialization.data(withJSONObject: root, options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]),
              let str = String(data: data, encoding: .utf8) else {
            return "{}"
        }
        return str
    }

    /// Processes a single JSON-RPC 2.0 line and returns the JSON response line (or `nil` for notifications).
    public static func handleJsonRpcLine(
        _ line: String,
        document: VaultDocument,
        options: BlindMcpOptions = BlindMcpOptions(),
        now: Date = Date()
    ) -> String? {
        let trimmed = line.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        guard let data = trimmed.data(using: .utf8),
              let req = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            return encodeJsonRpcError(id: NSNull(), code: -32700, message: "Parse error")
        }

        let id = req["id"]
        guard let method = req["method"] as? String else {
            return id.map { encodeJsonRpcError(id: $0, code: -32600, message: "Invalid Request") }
        }

        // JSON-RPC notifications have no id and require no reply
        if method.hasPrefix("notifications/") || id == nil {
            return nil
        }

        let requestID = id!
        let params = req["params"] as? [String: Any] ?? [:]

        switch method {
        case "initialize":
            let result: [String: Any] = [
                "protocolVersion": protocolVersion,
                "capabilities": [
                    "tools": [:]
                ],
                "serverInfo": [
                    "name": "nook-blind-mcp",
                    "version": AppSettings.appVersion
                ]
            ]
            return encodeJsonRpcResult(id: requestID, result: result)

        case "ping":
            return encodeJsonRpcResult(id: requestID, result: [:])

        case "tools/list":
            return encodeJsonRpcResult(id: requestID, result: ["tools": toolDefinitions()])

        case "tools/call":
            guard let toolName = params["name"] as? String else {
                return encodeJsonRpcError(id: requestID, code: -32602, message: "Missing tool name")
            }
            let toolArgs = params["arguments"] as? [String: Any] ?? [:]
            let toolPayload = executeTool(name: toolName, arguments: toolArgs, document: document, options: options, now: now)
            return encodeJsonRpcResult(id: requestID, result: toolPayload)

        default:
            return encodeJsonRpcError(id: requestID, code: -32601, message: "Method not found: \(method)")
        }
    }

    private static func scopedActiveNotes(in document: VaultDocument, options: BlindMcpOptions) -> [NoteItem] {
        document.notes.filter { note in
            guard !note.isTrashed else { return false }
            guard let allowed = options.allowedFolders else { return true }
            guard let folder = note.normalizedFolder?.lowercased() else { return false }
            return allowed.contains(folder)
        }
    }

    private static func executeTool(
        name: String,
        arguments: [String: Any],
        document: VaultDocument,
        options: BlindMcpOptions,
        now: Date
    ) -> [String: Any] {
        let notes = scopedActiveNotes(in: document, options: options)

        switch name {
        case "nook_list_folders":
            var counts: [String: (notes: Int, secrets: Int)] = [:]
            for note in notes {
                let key = note.normalizedFolder ?? "(unfiled)"
                let prev = counts[key] ?? (0, 0)
                counts[key] = (prev.notes + 1, prev.secrets + note.secrets.count)
            }
            let rows: [[String: Any]] = counts.keys.sorted().map { folder in
                [
                    "folder": folder,
                    "noteCount": counts[folder]?.notes ?? 0,
                    "secretCount": counts[folder]?.secrets ?? 0
                ]
            }
            return wrapToolJson(["folders": rows, "scopeRestricted": options.allowedFolders != nil])

        case "nook_list_items":
            let folderFilter = (arguments["folder"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines)
            let query = (arguments["query"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            let filtered = notes.filter { note in
                if let folderFilter, !folderFilter.isEmpty {
                    guard (note.normalizedFolder ?? "").caseInsensitiveCompare(folderFilter) == .orderedSame else { return false }
                }
                return query.isEmpty || note.matches(query: query)
            }

            let items: [[String: Any]] = filtered.map { note in
                let fieldSchema: [[String: Any]] = note.secrets.map { entry in
                    [
                        "label": entry.label,
                        "populated": !entry.value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
                        "is2FA": TOTPGenerator.configuration(for: entry) != nil,
                        "expiryStatus": entry.expiryState(now: now).map { $0.badgeLabel } ?? "ok"
                    ]
                }
                return [
                    "title": note.title,
                    "folder": note.normalizedFolder ?? "",
                    "category": note.category.displayName,
                    "fields": fieldSchema,
                    "templatePrefix": note.normalizedFolder.map { "nook://\($0)/\(note.title)/" } ?? "nook://\(note.title)/"
                ]
            }
            return wrapToolJson(["items": items, "note": "Metadata only. Raw secret values are never exposed by nook mcp."])

        case "nook_check_env_schema":
            guard let folder = (arguments["folder"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines), !folder.isEmpty else {
                return wrapToolError("Missing required 'folder' argument.")
            }
            if let allowed = options.allowedFolders, !allowed.contains(folder.lowercased()) {
                return wrapToolError("Folder '\(folder)' is outside the allowed MCP scope.")
            }
            let requiredKeys = (arguments["requiredKeys"] as? [String] ?? [])
                .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
                .filter { !$0.isEmpty }
            let templateText = arguments["template"] as? String

            let folderNotes = notes.filter { ($0.normalizedFolder ?? "").caseInsensitiveCompare(folder) == .orderedSame }
            let presentMap: Set<String> = Set(folderNotes.flatMap { note in
                note.envPairs(includeEmpty: false).map { $0.key.uppercased() }
            })

            var checkedKeys = requiredKeys
            if let templateText, !templateText.isEmpty {
                let refs = TemplateInjectionEngine.extractReferences(from: templateText)
                for ref in refs {
                    if let last = ref.segments.last {
                        checkedKeys.append(last)
                    }
                }
            }

            let uniqueChecked = Array(Set(checkedKeys)).sorted()
            let present = uniqueChecked.filter { presentMap.contains($0.uppercased()) }
            let missing = uniqueChecked.filter { !presentMap.contains($0.uppercased()) }
            let expired = folderNotes.flatMap(\.secrets)
                .filter { $0.expiryState(now: now) != nil }
                .map(\.label)

            return wrapToolJson([
                "folder": folder,
                "presentKeys": present,
                "missingKeys": missing,
                "expiringOrExpiredKeys": expired,
                "availableKeyCount": presentMap.count
            ])

        case "nook_scan_leaks":
            guard let path = (arguments["path"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines), !path.isEmpty else {
                return wrapToolError("Missing required 'path' argument.")
            }
            let expanded = (path as NSString).expandingTildeInPath
            let report = RepoSecretGuard.scanDirectory(URL(fileURLWithPath: expanded))
            let findingRows: [[String: Any]] = report.findings.map { f in
                [
                    "file": f.filePath,
                    "line": f.lineNumber,
                    "rule": f.ruleName,
                    "suggestedKey": f.suggestedKey,
                    "redactedPreview": f.redactedPreview
                ]
            }
            return wrapToolJson([
                "scannedFileCount": report.scannedFileCount,
                "passed": report.passed,
                "findings": findingRows
            ])

        case "nook_cloud_diff_plan":
            let targetName = (arguments["target"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines)
            let targets = options.cloudTargets.filter { target in
                if let targetName, !targetName.isEmpty {
                    return target.name.caseInsensitiveCompare(targetName) == .orderedSame
                }
                return true
            }
            let plans: [[String: Any]] = targets.map { target in
                let plan = CloudSecretBridge.computeDiffPlan(target: target, document: document, remoteKeys: nil, now: now)
                return [
                    "target": target.name,
                    "provider": target.provider.displayName,
                    "folder": target.folder,
                    "stage": target.stage,
                    "requiresProdConfirmation": plan.requiresProdConfirmation,
                    "summary": plan.summaryText,
                    "keys": plan.items.map { ["key": $0.key, "status": $0.status.rawValue, "detail": $0.detail] }
                ]
            }
            return wrapToolJson(["plans": plans])

        case "nook_proxy_status":
            return wrapToolJson([
                "proxyActive": options.proxyActive,
                "pinnedHosts": options.pinnedProxyHosts.sorted(),
                "allowedFolders": options.allowedFolders.map { Array($0).sorted() } ?? [],
                "usageHint": "Send requests to http://127.0.0.1:<port>/proxy with X-Nook-Proxy-Token, X-Nook-Target-URL, and Authorization: Bearer {{nook://folder/KEY}}"
            ])

        default:
            return wrapToolError("Unknown tool: \(name)")
        }
    }

    private static func toolDefinitions() -> [[String: Any]] {
        [
            [
                "name": "nook_list_folders",
                "description": "List accessible Nook vault folders with note and secret counts (metadata only; never returns secret values).",
                "inputSchema": ["type": "object", "properties": [:]]
            ],
            [
                "name": "nook_list_items",
                "description": "List note titles, categories, field labels, 2FA/expiry metadata, and nook:// placeholder prefixes (never returns secret values).",
                "inputSchema": [
                    "type": "object",
                    "properties": [
                        "folder": ["type": "string", "description": "Optional folder name filter"],
                        "query": ["type": "string", "description": "Optional metadata search query"]
                    ]
                ]
            ],
            [
                "name": "nook_check_env_schema",
                "description": "Compare required key names or a {{ nook://... }} template against a Nook folder, returning present, missing, and expiring key names only.",
                "inputSchema": [
                    "type": "object",
                    "properties": [
                        "folder": ["type": "string", "description": "Target Nook folder name"],
                        "requiredKeys": ["type": "array", "items": ["type": "string"]],
                        "template": ["type": "string", "description": "Optional template text containing {{ nook://... }} placeholders"]
                    ],
                    "required": ["folder"]
                ]
            ],
            [
                "name": "nook_scan_leaks",
                "description": "Scan a local file or repository directory for hardcoded secret leaks and return redacted previews only.",
                "inputSchema": [
                    "type": "object",
                    "properties": [
                        "path": ["type": "string", "description": "Local file or directory path to scan"]
                    ],
                    "required": ["path"]
                ]
            ],
            [
                "name": "nook_cloud_diff_plan",
                "description": "Preview non-secret dry-run diff plans for configured Cloudflare, GitHub Actions, and Railway cloud bridge targets.",
                "inputSchema": [
                    "type": "object",
                    "properties": [
                        "target": ["type": "string", "description": "Optional configured cloud target name"]
                    ]
                ]
            ],
            [
                "name": "nook_proxy_status",
                "description": "Inspect the host-pinned credential proxy status, allowed destination domains, and folder scope.",
                "inputSchema": ["type": "object", "properties": [:]]
            ]
        ]
    }

    private static func wrapToolJson(_ object: [String: Any]) -> [String: Any] {
        let jsonString: String = {
            guard let data = try? JSONSerialization.data(withJSONObject: object, options: [.sortedKeys]),
                  let str = String(data: data, encoding: .utf8) else {
                return "{}"
            }
            return str
        }()
        return [
            "content": [
                ["type": "text", "text": jsonString]
            ],
            "isError": false
        ]
    }

    private static func wrapToolError(_ message: String) -> [String: Any] {
        [
            "content": [
                ["type": "text", "text": message]
            ],
            "isError": true
        ]
    }

    private static func encodeJsonRpcResult(id: Any, result: Any) -> String {
        let obj: [String: Any] = ["jsonrpc": "2.0", "id": id, "result": result]
        guard let data = try? JSONSerialization.data(withJSONObject: obj, options: [.sortedKeys]),
              let str = String(data: data, encoding: .utf8) else {
            return "{\"jsonrpc\":\"2.0\",\"error\":{\"code\":-32603,\"message\":\"Serialization error\"}}"
        }
        return str
    }

    private static func encodeJsonRpcError(id: Any, code: Int, message: String) -> String {
        let obj: [String: Any] = [
            "jsonrpc": "2.0",
            "id": id,
            "error": ["code": code, "message": message]
        ]
        guard let data = try? JSONSerialization.data(withJSONObject: obj, options: [.sortedKeys]),
              let str = String(data: data, encoding: .utf8) else {
            return "{\"jsonrpc\":\"2.0\",\"error\":{\"code\":-32603,\"message\":\"Serialization error\"}}"
        }
        return str
    }
}
