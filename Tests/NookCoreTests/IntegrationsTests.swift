import Foundation
import Testing
@testable import NookCore

@Suite("Integrations: Inject, Guard, Blind MCP, Host-Pinned Proxy & Cloud Bridges")
struct IntegrationsTests {
    private func sampleDocument() -> VaultDocument {
        let stripeNote = NoteItem(
            title: "Stripe",
            folder: "payments",
            category: .apiKey,
            secrets: [
                SecretEntry(label: "API_BASE_URL", value: "https://api.stripe.com/v1", isMaskedByDefault: false),
                SecretEntry(label: "STRIPE_SECRET_KEY", value: "sk_live_nook_secret_9876543210abcdef", isMaskedByDefault: true)
            ]
        )
        let prodNote = NoteItem(
            title: "Production DB",
            folder: "prod",
            category: .server,
            secrets: [
                SecretEntry(label: "DATABASE_URL", value: "postgres://admin:UltraSecretProdPass99@db.internal/app", isMaskedByDefault: true),
                SecretEntry(label: "2FA", value: "JBSWY3DPEHPK3PXP", isMaskedByDefault: true)
            ]
        )
        let stagingNote = NoteItem(
            title: "Staging Worker",
            folder: "staging",
            category: .apiKey,
            secrets: [
                SecretEntry(label: "API_TOKEN", value: "tok_staging_alpha_11223344", isMaskedByDefault: true),
                SecretEntry(label: "WEBHOOK_SECRET", value: "whsec_staging_5566778899", isMaskedByDefault: true)
            ]
        )
        return VaultDocument(notes: [stripeNote, prodNote, stagingNote])
    }

    @Test("TemplateInjectionEngine resolves folder/note/field + live TOTP, fails closed on missing refs, and enforces folder scope")
    func templateInjectionEngine() throws {
        let doc = sampleDocument()
        let fixedDate = Date(timeIntervalSince1970: 59)
        let template = """
        stripe={{ nook://payments/Stripe/STRIPE_SECRET_KEY }}
        staging={{ nook://staging/API_TOKEN }}
        otp={{ nook://prod/Production DB/2FA }}
        """

        // Dry-run emits zero secret values
        let dry = try TemplateInjectionEngine.render(template: template, document: doc, dryRun: true, now: fixedDate)
        #expect(dry.renderedText == nil)
        #expect(dry.substitutedValues.isEmpty)
        #expect(dry.isComplete)
        #expect(dry.resolvedReferences.count == 3)
        #expect(dry.resolvedReferences.last?.isTOTP == true)

        // Full render substitutes exact values and live 6-digit TOTP
        let rendered = try TemplateInjectionEngine.render(template: template, document: doc, dryRun: false, now: fixedDate)
        let out = try #require(rendered.renderedText)
        #expect(out.contains("stripe=sk_live_nook_secret_9876543210abcdef"))
        #expect(out.contains("staging=tok_staging_alpha_11223344"))
        #expect(out.contains("otp="))
        #expect(!out.contains("JBSWY3DPEHPK3PXP"))

        // Missing reference fails closed by default
        #expect(throws: TemplateInjectionError.self) {
            _ = try TemplateInjectionEngine.render(template: "x={{ nook://staging/DOES_NOT_EXIST }}", document: doc)
        }

        // Folder scope blocks access to prod
        #expect(throws: TemplateInjectionError.folderNotAllowed("prod")) {
            _ = try TemplateInjectionEngine.render(
                template: "db={{ nook://prod/DATABASE_URL }}",
                document: doc,
                allowedFolders: ["staging"]
            )
        }
    }

    @Test("RepoSecretGuard detects leaked tokens with redacted previews only, skips placeholders, and safely installs hooks")
    func repoSecretGuard() throws {
        let leakedStripe = ["sk", "live", "4eC39HqLyjWDarjtT1zdp7dc"].joined(separator: "_")
        let leakedGitHub = ["ghp", "k9M2xP7qR4tW8vY1nL6cJ3bH5fD0sA2eU9zX"].joined(separator: "_")
        let sampleCode = """
        const stripe = "\(leakedStripe)";
        const gh = "\(leakedGitHub)";
        API_SECRET=live_nook_secret_token_z9x8c7v6b5
        SAFE_TEMPLATE={{ nook://payments/STRIPE_SECRET_KEY }}
        EXAMPLE_KEY=your_placeholder_secret_here
        """

        let findings = RepoSecretGuard.scanText(sampleCode, filePath: "src/config.ts")
        #expect(findings.count == 3)
        for finding in findings {
            #expect(!finding.redactedPreview.contains(leakedStripe))
            #expect(!finding.redactedPreview.contains(leakedGitHub))
            #expect(!finding.redactedPreview.contains("live_nook_secret_token_z9x8c7v6b5"))
            #expect(finding.redactedPreview.contains("••••"))
        }

        // Example files are skipped
        #expect(RepoSecretGuard.scanText(sampleCode, filePath: ".env.example").isEmpty)

        // Hook installation refuses to overwrite existing non-Nook hook unless forced
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("nook-guard-\(UUID().uuidString)")
        let gitHooks = dir.appendingPathComponent(".git/hooks", isDirectory: true)
        try FileManager.default.createDirectory(at: gitHooks, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }

        let existingHook = gitHooks.appendingPathComponent("pre-commit")
        try Data("#!/bin/sh\necho custom\n".utf8).write(to: existingHook)

        #expect(throws: RepoSecretGuardError.self) {
            _ = try RepoSecretGuard.installPreCommitHook(in: dir, cliPath: "/usr/local/bin/nook-cli", force: false)
        }
        let installed = try RepoSecretGuard.installPreCommitHook(in: dir, cliPath: "/usr/local/bin/nook-cli", force: true)
        let hookText = try String(contentsOf: installed, encoding: .utf8)
        #expect(hookText.contains("nook-guard-managed-hook"))
        #expect(hookText.contains("guard --staged"))
    }

    @Test("BlindMcpServer enforces folder scope and NEVER leaks raw secret values in any JSON-RPC response")
    func blindMcpServerZeroExposure() throws {
        let doc = sampleDocument()
        let rawSecrets = [
            "sk_live_nook_secret_9876543210abcdef",
            "UltraSecretProdPass99",
            "JBSWY3DPEHPK3PXP",
            "tok_staging_alpha_11223344",
            "whsec_staging_5566778899"
        ]
        let opts = BlindMcpOptions(
            allowedFolders: ["staging"],
            proxyActive: true,
            pinnedProxyHosts: ["api.stripe.com"]
        )

        let requests = [
            #"{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}"#,
            #"{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}"#,
            #"{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"nook_list_folders","arguments":{}}}"#,
            #"{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"nook_list_items","arguments":{}}}"#,
            #"{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"nook_check_env_schema","arguments":{"folder":"staging","requiredKeys":["API_TOKEN","MISSING_KEY"]}}}"#,
            #"{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"nook_check_env_schema","arguments":{"folder":"prod","requiredKeys":["DATABASE_URL"]}}}"#,
            #"{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"nook_proxy_status","arguments":{}}}"#
        ]

        var responses: [String] = []
        for req in requests {
            let reply = try #require(BlindMcpServer.handleJsonRpcLine(req, document: doc, options: opts))
            responses.append(reply)
            // Hardened invariant: NO raw secret value may ever appear in ANY MCP response
            for secret in rawSecrets {
                #expect(!reply.contains(secret), "Raw secret leaked in MCP response: \(reply)")
            }
        }

        // Folder scope hides prod items and rejects prod schema checks
        #expect(responses[2].contains("staging"))
        #expect(!responses[2].contains("\"prod\""))
        #expect(responses[4].contains("API_TOKEN"))
        #expect(responses[4].contains("MISSING_KEY"))
        #expect(responses[5].contains("outside the allowed MCP scope"))

        // Notifications return nil
        #expect(BlindMcpServer.handleJsonRpcLine(#"{"jsonrpc":"2.0","method":"notifications/initialized"}"#, document: doc, options: opts) == nil)
    }

    @Test("HostPinnedCredentialProxy blocks wrong tokens, unpinned exfiltration hosts, and scrubs secret echoes")
    func hostPinnedCredentialProxy() throws {
        let doc = sampleDocument()
        let token = CredentialProxyPolicy.generateSessionToken()
        let now = Date()
        let policy = CredentialProxyPolicy(
            sessionToken: token,
            allowedHosts: ["api.stripe.com"],
            allowedFolders: ["payments"],
            allowLocalhostHTTP: false,
            expiresAt: now.addingTimeInterval(300)
        )

        // 1. Missing/invalid token -> 401
        let badToken = HostPinnedCredentialProxy.evaluateRequest(
            proxyToken: "wrong-token",
            targetURLString: "https://api.stripe.com/v1/charges",
            headers: ["Authorization": "Bearer {{ nook://payments/STRIPE_SECRET_KEY }}"],
            document: doc,
            policy: policy,
            now: now
        )
        if case .rejected(let code, _) = badToken { #expect(code == 401) } else { Issue.record("Expected 401") }

        // 2. Prompt-injected attacker host -> 403 BEFORE resolving any secret!
        let exfil = HostPinnedCredentialProxy.evaluateRequest(
            proxyToken: token,
            targetURLString: "https://evil.attacker.example/steal",
            headers: ["Authorization": "Bearer {{ nook://payments/STRIPE_SECRET_KEY }}"],
            document: doc,
            policy: policy,
            now: now
        )
        if case .rejected(let code, let reason) = exfil {
            #expect(code == 403)
            #expect(!reason.contains("sk_live_nook_secret"))
        } else {
            Issue.record("Expected 403 for unpinned destination host")
        }

        // 3. Out-of-scope folder -> 403
        let wrongFolder = HostPinnedCredentialProxy.evaluateRequest(
            proxyToken: token,
            targetURLString: "https://api.stripe.com/v1/charges",
            headers: ["X-Leak": "{{ nook://prod/DATABASE_URL }}"],
            document: doc,
            policy: policy,
            now: now
        )
        if case .rejected(let code, _) = wrongFolder { #expect(code == 403) } else { Issue.record("Expected 403 for out-of-scope folder") }

        // 4. Valid pinned HTTPS host -> resolves header & strips control headers
        let ok = HostPinnedCredentialProxy.evaluateRequest(
            proxyToken: token,
            targetURLString: "https://api.stripe.com/v1/charges",
            headers: [
                "X-Nook-Proxy-Token": token,
                "X-Nook-Target-URL": "https://api.stripe.com/v1/charges",
                "Authorization": "Bearer {{ nook://payments/STRIPE_SECRET_KEY }}"
            ],
            document: doc,
            policy: policy,
            now: now
        )
        if case .allowed(let url, let headers, let subs) = ok {
            #expect(url.host == "api.stripe.com")
            #expect(headers["Authorization"] == "Bearer sk_live_nook_secret_9876543210abcdef")
            #expect(headers["X-Nook-Proxy-Token"] == nil)
            #expect(subs == ["sk_live_nook_secret_9876543210abcdef"])
        } else {
            Issue.record("Expected allowed evaluation for pinned host")
        }

        // 5. Response scrubber strips raw, Base64, and URL-encoded echoes
        let secret = "sk_live_nook_secret_9876543210abcdef"
        let b64 = Data(secret.utf8).base64EncodedString()
        let echoBody = "raw=\(secret) b64=\(b64)"
        let scrubbed = HostPinnedCredentialProxy.scrubSecrets(in: echoBody, secrets: [secret])
        #expect(!scrubbed.contains(secret))
        #expect(!scrubbed.contains(b64))
        #expect(scrubbed.contains("[REDACTED_BY_NOOK_PROXY]"))
    }

    @Test("CloudSecretBridge detects SHA-256 drift, enforces dry-run & prod confirmation, and IntegrationSettings defaults opt-in OFF")
    func cloudSecretBridgeAndOptInDefaults() throws {
        let doc = sampleDocument()
        let t0 = Date(timeIntervalSince1970: 1_700_000_000)
        let target = CloudBridgeTarget(
            name: "github-staging",
            provider: .github,
            folder: "staging",
            stage: "prod",
            projectOrRepo: "acme/api",
            environment: "production",
            lastPushedAt: t0,
            pushedFingerprints: [
                "API_TOKEN": CloudSecretBridge.fingerprint(of: "tok_staging_alpha_11223344"),
                "WEBHOOK_SECRET": CloudSecretBridge.fingerprint(of: "old_value_before_edit")
            ]
        )

        let remoteMeta = [
            CloudRemoteKeyMetadata(name: "API_TOKEN", updatedAt: t0.addingTimeInterval(600)), // rotated out-of-band!
            CloudRemoteKeyMetadata(name: "WEBHOOK_SECRET", updatedAt: t0.addingTimeInterval(-60)),
            CloudRemoteKeyMetadata(name: "CI_ONLY_KEY", updatedAt: t0)
        ]

        let plan = CloudSecretBridge.computeDiffPlan(target: target, document: doc, remoteKeys: remoteMeta, now: t0.addingTimeInterval(700))
        #expect(plan.hasRemoteDrift)
        #expect(plan.requiresProdConfirmation)
        #expect(plan.items.first(where: { $0.key == "API_TOKEN" })?.status == .remoteDriftWarning)
        #expect(plan.items.first(where: { $0.key == "WEBHOOK_SECRET" })?.status == .changed)
        #expect(plan.items.first(where: { $0.key == "CI_ONLY_KEY" })?.status == .remoteOnly)

        // Dry-run precondition rejects push without apply
        #expect(throws: CloudBridgeError.dryRunOnly) {
            try CloudSecretBridge.validatePushPreconditions(plan: plan, apply: false, confirmProdToken: nil)
        }
        // Prod precondition rejects push without exact target name confirmation
        #expect(throws: CloudBridgeError.prodConfirmationRequired(targetName: "github-staging")) {
            try CloudSecretBridge.validatePushPreconditions(plan: plan, apply: true, confirmProdToken: "wrong-name")
        }
        // Matching confirmation passes
        try CloudSecretBridge.validatePushPreconditions(plan: plan, apply: true, confirmProdToken: "github-staging")

        // Legacy AppSettings JSON decodes with ALL integrations OFF by default
        let legacy = try JSONDecoder().decode(AppSettings.self, from: Data("{\"theme\":\"sakura\"}".utf8))
        #expect(legacy.integrations.allowMcpServer == false)
        #expect(legacy.integrations.allowCredentialProxy == false)
        #expect(legacy.integrations.allowCloudBridges == false)
    }
}
