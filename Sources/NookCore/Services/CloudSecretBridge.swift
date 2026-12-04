import CryptoKit
import Foundation

/// Supported cloud and CI/CD secret targets bridged by `nook cloud`.
public enum CloudProviderKind: String, Codable, CaseIterable, Identifiable, Sendable {
    case cloudflare
    case github
    case railway

    public var id: String { rawValue }

    public var displayName: String {
        switch self {
        case .cloudflare: return "Cloudflare Workers"
        case .github: return "GitHub Actions"
        case .railway: return "Railway"
        }
    }

    public var cliBinaryName: String {
        switch self {
        case .cloudflare: return "wrangler"
        case .github: return "gh"
        case .railway: return "railway"
        }
    }
}

/// Persisted binding from a Nook folder to a remote cloud/CI deployment target.
/// Stores ONLY non-secret SHA-256 value fingerprints—never plaintext secrets.
public struct CloudBridgeTarget: Identifiable, Codable, Equatable, Hashable, Sendable {
    public var id: UUID
    public var name: String
    public var provider: CloudProviderKind
    public var folder: String
    public var stage: String
    /// Cloudflare worker name / GitHub `owner/repo` / Railway service name.
    public var projectOrRepo: String
    /// Optional Cloudflare `--env`, GitHub `--env`, or Railway `--environment`.
    public var environment: String?
    public var lastPushedAt: Date?
    /// Map of `ENV_KEY -> sha256(value)` recorded at last successful push for drift detection.
    public var pushedFingerprints: [String: String]

    public init(
        id: UUID = UUID(),
        name: String,
        provider: CloudProviderKind,
        folder: String,
        stage: String = "staging",
        projectOrRepo: String,
        environment: String? = nil,
        lastPushedAt: Date? = nil,
        pushedFingerprints: [String: String] = [:]
    ) {
        self.id = id
        self.name = name
        self.provider = provider
        self.folder = folder
        self.stage = stage
        self.projectOrRepo = projectOrRepo
        self.environment = environment
        self.lastPushedAt = lastPushedAt
        self.pushedFingerprints = pushedFingerprints
    }
}

/// Non-secret remote key metadata fetched from a write-only provider CLI (`gh`, `wrangler`, `railway`).
public struct CloudRemoteKeyMetadata: Equatable, Codable, Sendable {
    public let name: String
    public let updatedAt: Date?

    public init(name: String, updatedAt: Date? = nil) {
        self.name = name
        self.updatedAt = updatedAt
    }
}

public enum CloudSecretDiffStatus: String, Codable, Equatable, Sendable {
    case added
    case changed
    case unchanged
    case remoteDriftWarning
    case remoteOnly
}

public struct CloudSecretDiffItem: Equatable, Codable, Sendable, Identifiable {
    public var id: String { key }
    public let key: String
    public let status: CloudSecretDiffStatus
    public let detail: String

    public init(key: String, status: CloudSecretDiffStatus, detail: String) {
        self.key = key
        self.status = status
        self.detail = detail
    }
}

public struct CloudDiffPlan: Equatable, Codable, Sendable {
    public let target: CloudBridgeTarget
    public let items: [CloudSecretDiffItem]
    public let hasRemoteDrift: Bool
    public let requiresProdConfirmation: Bool

    public var pendingPushCount: Int {
        items.filter { $0.status == .added || $0.status == .changed || $0.status == .remoteDriftWarning }.count
    }

    public var summaryText: String {
        let added = items.filter { $0.status == .added }.count
        let changed = items.filter { $0.status == .changed }.count
        let drifted = items.filter { $0.status == .remoteDriftWarning }.count
        let unchanged = items.filter { $0.status == .unchanged }.count
        return "+\(added) new · ~\(changed) changed · \(drifted) drift · \(unchanged) unchanged"
    }
}

public struct CloudPushResult: Equatable, Sendable {
    public let pushedKeys: [String]
    public let updatedTarget: CloudBridgeTarget
    public let outputMessage: String
}

public enum CloudBridgeError: LocalizedError, Equatable, Sendable {
    case dryRunOnly
    case prodConfirmationRequired(targetName: String)
    case folderNotFound(String)
    case noSecretsToPush(String)
    case cliUnavailable(String)
    case providerCommandFailed(String)

    public var errorDescription: String? {
        switch self {
        case .dryRunOnly:
            return "Dry-run mode active. Pass --apply to push secrets to the remote provider."
        case .prodConfirmationRequired(let name):
            return "Target '\(name)' is a production stage. Pass --confirm-prod \"\(name)\" to confirm pushing."
        case .folderNotFound(let folder):
            return "No folder or note named '\(folder)' found in this vault."
        case .noSecretsToPush(let folder):
            return "Folder '\(folder)' has no populated secrets to push."
        case .cliUnavailable(let binary):
            return "Required provider CLI '\(binary)' was not found on PATH. Install and authenticate it first."
        case .providerCommandFailed(let msg):
            return "Remote provider CLI failed: \(msg)"
        }
    }
}

/// Dry-run-first, stdin-streaming bridge to Cloudflare Workers, GitHub Actions, and Railway.
/// Delegates auth to provider CLIs (`wrangler`, `gh`, `railway`) and tracks SHA-256 drift fingerprints locally.
public enum CloudSecretBridge {
    public static func fingerprint(of value: String) -> String {
        SHA256.hash(data: Data(value.utf8)).map { String(format: "%02x", $0) }.joined()
    }

    public static func isProductionStage(_ stage: String, environment: String?) -> Bool {
        let candidates = [stage, environment ?? ""].map { $0.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() }
        return candidates.contains { value in
            value == "prod" || value == "production" || value == "live" || value == "main" || value.hasPrefix("prod-")
        }
    }

    /// Computes a non-secret diff plan comparing local folder secrets against stored SHA-256 fingerprints and optional remote metadata.
    public static func computeDiffPlan(
        target: CloudBridgeTarget,
        document: VaultDocument,
        remoteKeys: [CloudRemoteKeyMetadata]? = nil,
        now: Date = Date()
    ) -> CloudDiffPlan {
        let localVars = VaultStore.resolveEnvironment(for: target.folder, in: document, now: now)?.variables ?? [:]
        var remoteByKey: [String: CloudRemoteKeyMetadata] = [:]
        for item in remoteKeys ?? [] {
            remoteByKey[item.name.uppercased()] = item
        }

        var items: [CloudSecretDiffItem] = []
        var seenUpper = Set<String>()

        for key in localVars.keys.sorted() {
            guard let val = localVars[key] else { continue }
            let upper = key.uppercased()
            seenUpper.insert(upper)
            let localDigest = fingerprint(of: val)
            let previousDigest = target.pushedFingerprints[key] ?? target.pushedFingerprints[upper]
            let remoteMeta = remoteByKey[upper]

            let remoteChangedOutOfBand: Bool = {
                guard let remoteUpdated = remoteMeta?.updatedAt,
                      let lastPushed = target.lastPushedAt else { return false }
                return remoteUpdated.timeIntervalSince(lastPushed) > 5
            }()

            if remoteChangedOutOfBand {
                items.append(CloudSecretDiffItem(
                    key: key,
                    status: .remoteDriftWarning,
                    detail: "Remote secret was updated after Nook's last push (possible out-of-band rotation)."
                ))
            } else if let previousDigest {
                if previousDigest == localDigest {
                    if remoteKeys != nil && remoteMeta == nil {
                        items.append(CloudSecretDiffItem(
                            key: key,
                            status: .added,
                            detail: "Missing on remote provider (present locally)."
                        ))
                    } else {
                        items.append(CloudSecretDiffItem(
                            key: key,
                            status: .unchanged,
                            detail: "Matches last pushed SHA-256 fingerprint."
                        ))
                    }
                } else {
                    items.append(CloudSecretDiffItem(
                        key: key,
                        status: .changed,
                        detail: "Local value changed since last push."
                    ))
                }
            } else if remoteMeta != nil {
                items.append(CloudSecretDiffItem(
                    key: key,
                    status: .remoteDriftWarning,
                    detail: "Exists remotely with no prior Nook fingerprint — verify before overwriting."
                ))
            } else {
                items.append(CloudSecretDiffItem(
                    key: key,
                    status: .added,
                    detail: "New secret to create on \(target.provider.displayName)."
                ))
            }
        }

        for remote in (remoteKeys ?? []).sorted(by: { $0.name < $1.name }) {
            if !seenUpper.contains(remote.name.uppercased()) {
                items.append(CloudSecretDiffItem(
                    key: remote.name,
                    status: .remoteOnly,
                    detail: "Present remotely only (Nook never auto-deletes remote keys)."
                ))
            }
        }

        let hasDrift = items.contains { $0.status == .remoteDriftWarning }
        return CloudDiffPlan(
            target: target,
            items: items,
            hasRemoteDrift: hasDrift,
            requiresProdConfirmation: isProductionStage(target.stage, environment: target.environment)
        )
    }

    public static func validatePushPreconditions(
        plan: CloudDiffPlan,
        apply: Bool,
        confirmProdToken: String?
    ) throws {
        guard apply else {
            throw CloudBridgeError.dryRunOnly
        }
        if plan.requiresProdConfirmation {
            let trimmed = confirmProdToken?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            guard trimmed == plan.target.name else {
                throw CloudBridgeError.prodConfirmationRequired(targetName: plan.target.name)
            }
        }
    }

    /// Queries non-secret remote key metadata using the user's authenticated provider CLI (`wrangler`, `gh`, `railway`).
    public static func fetchRemoteKeyMetadata(for target: CloudBridgeTarget) throws -> [CloudRemoteKeyMetadata] {
        switch target.provider {
        case .github:
            var args = ["secret", "list", "--repo", target.projectOrRepo, "--json", "name,updatedAt"]
            if let env = target.environment, !env.isEmpty {
                args += ["--env", env]
            }
            let out = try runProviderCLI("gh", arguments: args, stdinData: nil)
            return parseGitHubSecretList(out)

        case .cloudflare:
            var args = ["secret", "list", "--format", "json"]
            if !target.projectOrRepo.isEmpty {
                args += ["--name", target.projectOrRepo]
            }
            if let env = target.environment, !env.isEmpty {
                args += ["--env", env]
            }
            let out = try runProviderCLI("wrangler", arguments: args, stdinData: nil)
            return parseCloudflareSecretList(out)

        case .railway:
            var args = ["variables", "--json"]
            if !target.projectOrRepo.isEmpty {
                args += ["--service", target.projectOrRepo]
            }
            if let env = target.environment, !env.isEmpty {
                args += ["--environment", env]
            }
            let out = try runProviderCLI("railway", arguments: args, stdinData: nil)
            return parseRailwayVariablesKeysOnly(out)
        }
    }

    /// Pushes folder secrets to the configured provider strictly via `stdin` (never passing raw secrets in `argv`).
    public static func pushSecrets(
        target: CloudBridgeTarget,
        document: VaultDocument,
        apply: Bool,
        confirmProdToken: String?,
        now: Date = Date()
    ) throws -> CloudPushResult {
        guard let resolved = VaultStore.resolveEnvironment(for: target.folder, in: document, now: now) else {
            throw CloudBridgeError.folderNotFound(target.folder)
        }
        guard !resolved.variables.isEmpty else {
            throw CloudBridgeError.noSecretsToPush(target.folder)
        }

        let plan = computeDiffPlan(target: target, document: document, remoteKeys: nil, now: now)
        try validatePushPreconditions(plan: plan, apply: apply, confirmProdToken: confirmProdToken)

        let sortedKeys = resolved.variables.keys.sorted()

        switch target.provider {
        case .cloudflare:
            var args = ["secret", "bulk"]
            if !target.projectOrRepo.isEmpty {
                args += ["--name", target.projectOrRepo]
            }
            if let env = target.environment, !env.isEmpty {
                args += ["--env", env]
            }
            let jsonData = try JSONSerialization.data(withJSONObject: resolved.variables, options: [.sortedKeys])
            _ = try runProviderCLI("wrangler", arguments: args, stdinData: jsonData)

        case .github:
            for key in sortedKeys {
                guard let val = resolved.variables[key] else { continue }
                var args = ["secret", "set", key, "--repo", target.projectOrRepo, "--body", "-"]
                if let env = target.environment, !env.isEmpty {
                    args += ["--env", env]
                }
                _ = try runProviderCLI("gh", arguments: args, stdinData: Data(val.utf8))
            }

        case .railway:
            for key in sortedKeys {
                guard let val = resolved.variables[key] else { continue }
                var args = ["variables", "--set-from-stdin", key]
                if !target.projectOrRepo.isEmpty {
                    args += ["--service", target.projectOrRepo]
                }
                if let env = target.environment, !env.isEmpty {
                    args += ["--environment", env]
                }
                _ = try runProviderCLI("railway", arguments: args, stdinData: Data(val.utf8))
            }
        }

        var updated = target
        updated.lastPushedAt = now
        for key in sortedKeys {
            if let val = resolved.variables[key] {
                updated.pushedFingerprints[key] = fingerprint(of: val)
            }
        }

        return CloudPushResult(
            pushedKeys: sortedKeys,
            updatedTarget: updated,
            outputMessage: "Pushed \(sortedKeys.count) secret(s) to \(target.provider.displayName) (\(target.projectOrRepo))."
        )
    }

    // MARK: - Provider Output Parsers (Metadata Only)

    static func parseGitHubSecretList(_ json: String) -> [CloudRemoteKeyMetadata] {
        guard let data = json.data(using: .utf8),
              let arr = try? JSONSerialization.jsonObject(with: data) as? [[String: Any]] else {
            return []
        }
        let iso = ISO8601DateFormatter()
        return arr.compactMap { row in
            guard let name = row["name"] as? String else { return nil }
            let updated = (row["updatedAt"] as? String).flatMap { iso.date(from: $0) }
            return CloudRemoteKeyMetadata(name: name, updatedAt: updated)
        }
    }

    static func parseCloudflareSecretList(_ json: String) -> [CloudRemoteKeyMetadata] {
        guard let data = json.data(using: .utf8),
              let arr = try? JSONSerialization.jsonObject(with: data) as? [[String: Any]] else {
            return []
        }
        return arr.compactMap { row in
            guard let name = row["name"] as? String else { return nil }
            return CloudRemoteKeyMetadata(name: name, updatedAt: nil)
        }
    }

    static func parseRailwayVariablesKeysOnly(_ json: String) -> [CloudRemoteKeyMetadata] {
        guard let data = json.data(using: .utf8),
              let dict = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            return []
        }
        // Discard values immediately; retain key names only.
        return dict.keys.sorted().map { CloudRemoteKeyMetadata(name: $0, updatedAt: nil) }
    }

    private static func runProviderCLI(_ binary: String, arguments: [String], stdinData: Data?) throws -> String {
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/usr/bin/env")
        proc.arguments = [binary] + arguments
        let outPipe = Pipe()
        let errPipe = Pipe()
        proc.standardOutput = outPipe
        proc.standardError = errPipe

        if let stdinData {
            let inPipe = Pipe()
            proc.standardInput = inPipe
            try proc.run()
            inPipe.fileHandleForWriting.write(stdinData)
            try? inPipe.fileHandleForWriting.close()
        } else {
            try proc.run()
        }

        let outData = outPipe.fileHandleForReading.readDataToEndOfFile()
        let errData = errPipe.fileHandleForReading.readDataToEndOfFile()
        proc.waitUntilExit()

        if proc.terminationStatus == 127 {
            throw CloudBridgeError.cliUnavailable(binary)
        }
        if proc.terminationStatus != 0 {
            let errText = String(data: errData, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines)
                ?? "exit code \(proc.terminationStatus)"
            if errText.lowercased().contains("no such file") || errText.lowercased().contains("not found") {
                throw CloudBridgeError.cliUnavailable(binary)
            }
            throw CloudBridgeError.providerCommandFailed(errText)
        }
        return String(data: outData, encoding: .utf8) ?? ""
    }
}
