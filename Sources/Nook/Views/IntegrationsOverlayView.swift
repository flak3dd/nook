import AppKit
import NookCore
import SwiftUI

/// Calm, strictly opt-in hub for AI Agent MCP, Host-Pinned Proxy, `nook inject`, `nook guard`, and Cloud/CI secret bridges.
struct IntegrationsOverlayView: View {
    @Bindable var viewModel: VaultViewModel

    @State private var activeTab: IntegrationsTab = .agents
    @State private var newPinnedHostDraft = ""

    // Inject & Guard state
    @State private var templateDraft = "STRIPE_KEY={{ nook://payments/STRIPE_SECRET_KEY }}\nOPENAI_KEY={{ nook://ai/OPENAI_API_KEY }}"
    @State private var selectedRepoPath: String = ""
    @State private var guardReport: SecretGuardReport?
    @State private var guardFeedback: String?
    @State private var guardIsError = false

    // Cloud Bridge state
    @State private var newProvider: CloudProviderKind = .cloudflare
    @State private var newTargetName = ""
    @State private var newTargetFolder = ""
    @State private var newTargetStage = "staging"
    @State private var newTargetProject = ""
    @State private var newTargetEnv = ""
    @State private var activeDiffPlan: CloudDiffPlan?
    @State private var prodConfirmTarget: CloudBridgeTarget?
    @State private var prodConfirmInput = ""
    @State private var cloudFeedback: String?
    @State private var cloudIsError = false

    private enum IntegrationsTab: String, CaseIterable, Identifiable {
        case agents = "AI Agents & MCP"
        case injectGuard = "Inject & Leak Guard"
        case cloud = "Cloud & CI Bridges"
        var id: String { rawValue }
    }

    private var palette: PastelPalette { viewModel.palette }
    private var integrations: IntegrationSettings { viewModel.settings.integrations }

    var body: some View {
        VStack(spacing: 0) {
            // Header
            HStack(spacing: 11) {
                ZStack {
                    RoundedRectangle(cornerRadius: 10, style: .continuous)
                        .fill(Color(pastel: palette.accentSoft))
                    Image(systemName: "point.3.connected.trianglepath.dotted")
                        .font(.system(size: 16, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.accent))
                }
                .frame(width: 36, height: 36)

                VStack(alignment: .leading, spacing: 2) {
                    Text("Integrations & Bridges")
                        .font(.nook(size: 15.5, weight: .bold, design: .rounded))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                    Text("All external integrations are opt-in, disabled by default, and fail closed.")
                        .font(.nook(size: 11.5))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                }
                Spacer()
                Button("Done") {
                    viewModel.isIntegrationsPresented = false
                }
                .buttonStyle(.nookTactile)
                .font(.nook(size: 12, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.accent))
                .padding(.horizontal, 12)
                .padding(.vertical, 6)
                .background(Color(pastel: palette.accentSoft), in: Capsule())
                .nookControl("Done", hint: "Returns to the vault workspace")
            }
            .padding(.horizontal, 18)
            .padding(.vertical, 12)
            .background(Color(pastel: palette.headerBackground))

            Divider().overlay(Color(pastel: palette.border).opacity(0.6))

            Picker("Integration section", selection: $activeTab) {
                ForEach(IntegrationsTab.allCases) { tab in
                    Text(tab.rawValue).tag(tab)
                }
            }
            .pickerStyle(.segmented)
            .padding(.horizontal, 18)
            .padding(.vertical, 9)

            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    switch activeTab {
                    case .agents:
                        agentsAndProxyTab
                    case .injectGuard:
                        injectAndGuardTab
                    case .cloud:
                        cloudBridgesTab
                    }
                }
                .padding(.horizontal, 18)
                .padding(.bottom, 18)
            }
        }
        .background(Color(pastel: palette.windowBackground))
        .onAppear {
            if newTargetFolder.isEmpty {
                newTargetFolder = viewModel.allFolderNames.first ?? ""
            }
        }
    }

    // MARK: - Tab 1: AI Agents & MCP + Host-Pinned Proxy

    private var agentsAndProxyTab: some View {
        let mcpConfig = BlindMcpServer.buildClientConfigJson(
            cliPath: viewModel.cliExecutablePath,
            allowedFolders: integrations.allowedMcpFolders,
            vaultPath: viewModel.activeProfile.vaultPath
        )

        return VStack(alignment: .leading, spacing: 14) {
            sectionCard(
                title: "Schema-Only Blind MCP Server (nook mcp)",
                subtitle: "Lets Claude Code, Cursor, Antigravity, or Codex inspect folder/field schemas and check missing keys without ever receiving raw secret values."
            ) {
                Toggle("Enable Blind MCP Server for this app (opt-in)", isOn: Binding(
                    get: { integrations.allowMcpServer },
                    set: { enabled in
                        viewModel.updateSettings { $0.integrations.allowMcpServer = enabled }
                    }
                ))
                .toggleStyle(.checkbox)
                .font(.nook(size: 12.5, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.primaryInk))

                if !viewModel.allFolderNames.isEmpty {
                    VStack(alignment: .leading, spacing: 6) {
                        Text("Allowed Folder Scope (leave empty for all folders, or pin to dev/staging):")
                            .font(.nook(size: 11.5))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                        FlowChipWrap(items: viewModel.allFolderNames) { folder in
                            let selected = integrations.allowedMcpFolders.contains { $0.caseInsensitiveCompare(folder) == .orderedSame }
                            Button {
                                viewModel.updateSettings { settings in
                                    if let idx = settings.integrations.allowedMcpFolders.firstIndex(where: { $0.caseInsensitiveCompare(folder) == .orderedSame }) {
                                        settings.integrations.allowedMcpFolders.remove(at: idx)
                                    } else {
                                        settings.integrations.allowedMcpFolders.append(folder)
                                    }
                                }
                            } label: {
                                HStack(spacing: 4) {
                                    Image(systemName: selected ? "checkmark.circle.fill" : "folder")
                                        .font(.system(size: 10))
                                    Text(folder)
                                        .font(.nook(size: 11.5, weight: selected ? .semibold : .medium))
                                }
                                .foregroundStyle(selected ? Color.nookOnAccent(for: palette) : Color(pastel: palette.primaryInk))
                                .padding(.horizontal, 9)
                                .padding(.vertical, 4)
                                .background(Color(pastel: selected ? palette.accent : palette.idleCard), in: Capsule())
                                .overlay(Capsule().stroke(Color(pastel: palette.border).opacity(0.65), lineWidth: 0.9))
                            }
                            .buttonStyle(.nookTactile)
                        }
                    }
                }

                VStack(alignment: .leading, spacing: 6) {
                    HStack {
                        Text("MCP Client Config JSON")
                            .font(.nook(size: 11.5, weight: .semibold))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                        Spacer()
                        Button("Copy MCP Config") {
                            viewModel.clipboardManager.copySecret(mcpConfig, label: "MCP config JSON", clearAfter: .off)
                        }
                        .buttonStyle(.nookTactile)
                        .font(.nook(size: 11.5, weight: .semibold))
                        .foregroundStyle(Color.nookOnAccent(for: palette))
                        .padding(.horizontal, 10)
                        .padding(.vertical, 4)
                        .background(Color(pastel: palette.accent), in: Capsule())
                        .nookControl("Copy MCP Config JSON", hint: "Copies the JSON configuration for Claude Code, Cursor, or Antigravity")
                    }

                    Text(mcpConfig)
                        .font(.system(size: 11, design: .monospaced))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                        .textSelection(.enabled)
                        .padding(10)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(Color(pastel: palette.headerBackground), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                }

                // Live blind schema preview (proves zero secret values leave Nook)
                let previewLines = buildBlindSchemaPreview()
                VStack(alignment: .leading, spacing: 4) {
                    Text("Live Agent-Visible Schema Preview (labels only — zero values):")
                        .font(.nook(size: 11.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                    ForEach(previewLines.prefix(6), id: \.self) { line in
                        Text(line)
                            .font(.system(size: 11, design: .monospaced))
                            .foregroundStyle(Color(pastel: palette.primaryInk))
                            .lineLimit(1)
                    }
                }
                .padding(9)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(Color(pastel: palette.windowBackground), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
            }

            sectionCard(
                title: "Host-Pinned Blind Credential Proxy (nook proxy)",
                subtitle: "Substitutes {{ nook://... }} into outbound HTTPS headers ONLY for pinned destination hostnames and scrubs secret echoes from responses."
            ) {
                Toggle("Enable Host-Pinned Credential Proxy (opt-in)", isOn: Binding(
                    get: { integrations.allowCredentialProxy },
                    set: { enabled in
                        viewModel.updateSettings { $0.integrations.allowCredentialProxy = enabled }
                    }
                ))
                .toggleStyle(.checkbox)
                .font(.nook(size: 12.5, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.primaryInk))

                HStack(spacing: 8) {
                    TextField("Pin destination host (e.g. api.stripe.com, *.cloudflare.com)…", text: $newPinnedHostDraft)
                        .textFieldStyle(.roundedBorder)
                        .font(.nook(size: 12))
                        .onSubmit { addPinnedHost() }
                    Button("Pin Host") { addPinnedHost() }
                        .buttonStyle(.nookTactile)
                        .font(.nook(size: 11.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.accent))
                        .padding(.horizontal, 10)
                        .padding(.vertical, 5)
                        .background(Color(pastel: palette.accentSoft), in: RoundedRectangle(cornerRadius: 7, style: .continuous))
                        .disabled(newPinnedHostDraft.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                }

                if !integrations.pinnedProxyHosts.isEmpty {
                    FlowChipWrap(items: integrations.pinnedProxyHosts) { host in
                        HStack(spacing: 5) {
                            Image(systemName: "lock.shield")
                                .font(.system(size: 10))
                            Text(host)
                                .font(.system(size: 11, weight: .medium, design: .monospaced))
                            Button {
                                viewModel.updateSettings { settings in
                                    settings.integrations.pinnedProxyHosts.removeAll { $0 == host }
                                }
                            } label: {
                                Image(systemName: "xmark")
                                    .font(.system(size: 8.5, weight: .bold))
                            }
                            .buttonStyle(.plain)
                        }
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                        .padding(.horizontal, 8)
                        .padding(.vertical, 4)
                        .background(Color(pastel: palette.idleCard), in: Capsule())
                        .overlay(Capsule().stroke(Color(pastel: palette.border), lineWidth: 0.9))
                    }
                }

                let hostsArg = integrations.pinnedProxyHosts.isEmpty ? "api.stripe.com" : integrations.pinnedProxyHosts.joined(separator: ",")
                let scopeArg = integrations.allowedMcpFolders.isEmpty ? "" : " --allow-folders \(integrations.allowedMcpFolders.joined(separator: ","))"
                let proxyCmd = "\"\(viewModel.cliExecutablePath)\" proxy --allow-host \(hostsArg)\(scopeArg) --ttl 900"
                HStack(spacing: 8) {
                    Text(proxyCmd)
                        .font(.system(size: 11, design: .monospaced))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                        .lineLimit(2)
                        .padding(8)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(Color(pastel: palette.headerBackground), in: RoundedRectangle(cornerRadius: 7, style: .continuous))
                    Button("Copy") {
                        viewModel.clipboardManager.copySecret(proxyCmd, label: "nook proxy command", clearAfter: .off)
                    }
                    .buttonStyle(.nookTactile)
                    .font(.nook(size: 11.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.accent))
                    .padding(.horizontal, 10)
                    .padding(.vertical, 6)
                    .background(Color(pastel: palette.accentSoft), in: Capsule())
                }
            }
        }
    }

    // MARK: - Tab 2: Inject & Pre-Commit Leak Guard

    private var injectAndGuardTab: some View {
        let currentDoc = VaultDocument(notes: viewModel.notes, quickLaunchItems: viewModel.quickLaunchItems, purgedNoteIDs: viewModel.purgedNoteIDs)
        let dryRun = try? TemplateInjectionEngine.render(template: templateDraft, document: currentDoc, allowMissing: true, dryRun: true)

        return VStack(alignment: .leading, spacing: 14) {
            sectionCard(
                title: "Zero-Disk Secret Template Injection (nook inject)",
                subtitle: "Test {{ nook://folder/FIELD }} or {{ nook://folder/note/FIELD }} references live. Dry-run never reveals secret values."
            ) {
                TextEditor(text: $templateDraft)
                    .font(.system(size: 12, design: .monospaced))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                    .scrollContentBackground(.hidden)
                    .frame(minHeight: 74, maxHeight: 110)
                    .padding(8)
                    .background(Color(pastel: palette.windowBackground), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                    .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous).stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 0.9))

                if let dryRun {
                    VStack(alignment: .leading, spacing: 4) {
                        Text("Dry-Run Preview: \(dryRun.resolvedReferences.count) resolved · \(dryRun.missingReferences.count) missing")
                            .font(.nook(size: 11.5, weight: .semibold))
                            .foregroundStyle(Color(pastel: dryRun.isComplete ? palette.accent : palette.primaryInk))
                        ForEach(dryRun.resolvedReferences, id: \.reference.rawPlaceholder) { r in
                            Label(
                                "nook://\(r.reference.rawURI) → \(r.matchedFolder ?? "Unfiled") / \(r.matchedNoteTitle) · \(r.matchedFieldLabel) (masked)",
                                systemImage: "checkmark.circle.fill"
                            )
                            .font(.system(size: 11, design: .monospaced))
                            .foregroundStyle(Color(pastel: palette.accent))
                        }
                        ForEach(dryRun.missingReferences, id: \.rawPlaceholder) { m in
                            Label("nook://\(m.rawURI) — not found in active vault", systemImage: "exclamationmark.triangle.fill")
                                .font(.system(size: 11, design: .monospaced))
                                .foregroundStyle(Color.orange)
                        }
                    }
                }

                let injectCmd = "\"\(viewModel.cliExecutablePath)\" inject -i config.tmpl.yaml"
                HStack(spacing: 8) {
                    Text(injectCmd)
                        .font(.system(size: 11, design: .monospaced))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                        .lineLimit(1)
                    Spacer()
                    Button("Copy CLI Command") {
                        viewModel.clipboardManager.copySecret(injectCmd, label: "nook inject command", clearAfter: .off)
                    }
                    .buttonStyle(.nookTactile)
                    .font(.nook(size: 11.5, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.accent))
                    .padding(.horizontal, 10)
                    .padding(.vertical, 5)
                    .background(Color(pastel: palette.accentSoft), in: Capsule())
                }
            }

            sectionCard(
                title: "Pre-Commit & Repository Leak Guard (nook guard)",
                subtitle: "Scan a local repo for hardcoded credentials (redacted previews only) or install a non-destructive .git/hooks/pre-commit guard."
            ) {
                HStack(spacing: 8) {
                    TextField("Repository path…", text: $selectedRepoPath)
                        .textFieldStyle(.roundedBorder)
                        .font(.nook(size: 12))
                    Button("Browse…") {
                        chooseRepoDirectory()
                    }
                    .buttonStyle(.nookTactile)
                    .font(.nook(size: 11.5, weight: .medium))
                    .padding(.horizontal, 10)
                    .padding(.vertical, 5)
                    .background(Color(pastel: palette.idleCard), in: RoundedRectangle(cornerRadius: 7, style: .continuous))
                    .overlay(RoundedRectangle(cornerRadius: 7, style: .continuous).stroke(Color(pastel: palette.border), lineWidth: 0.9))
                }

                HStack(spacing: 8) {
                    Button("Scan Repo for Leaks") {
                        runRepoLeakScan()
                    }
                    .buttonStyle(.nookTactile)
                    .font(.nook(size: 12, weight: .bold))
                    .foregroundStyle(Color.nookOnAccent(for: palette))
                    .padding(.horizontal, 12)
                    .padding(.vertical, 6)
                    .background(Color(pastel: palette.accent), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                    .disabled(selectedRepoPath.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)

                    Button("Install Git Pre-Commit Hook") {
                        installGitHook()
                    }
                    .buttonStyle(.nookTactile)
                    .font(.nook(size: 12, weight: .semibold))
                    .foregroundStyle(Color(pastel: palette.accent))
                    .padding(.horizontal, 12)
                    .padding(.vertical, 6)
                    .background(Color(pastel: palette.accentSoft), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                    .disabled(selectedRepoPath.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                }

                if let guardFeedback {
                    Text(guardFeedback)
                        .font(.nook(size: 11.5, weight: .medium))
                        .foregroundStyle(guardIsError ? Color.red : Color(pastel: palette.accent))
                }

                if let guardReport, !guardReport.findings.isEmpty {
                    VStack(alignment: .leading, spacing: 5) {
                        ForEach(guardReport.findings.prefix(12)) { f in
                            HStack(spacing: 6) {
                                Text("[\(f.ruleName)]")
                                    .font(.system(size: 10.5, weight: .bold, design: .monospaced))
                                    .foregroundStyle(Color.red)
                                Text("\(f.filePath):\(f.lineNumber)")
                                    .font(.system(size: 11, design: .monospaced))
                                    .foregroundStyle(Color(pastel: palette.primaryInk))
                                Spacer()
                                Text(f.redactedPreview)
                                    .font(.system(size: 10.5, design: .monospaced))
                                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                            }
                            .padding(.horizontal, 8)
                            .padding(.vertical, 4)
                            .background(Color(pastel: palette.windowBackground), in: RoundedRectangle(cornerRadius: 6, style: .continuous))
                        }
                    }
                }
            }
        }
    }

    // MARK: - Tab 3: Cloud & CI/CD Secret Bridges

    private var cloudBridgesTab: some View {
        VStack(alignment: .leading, spacing: 14) {
            sectionCard(
                title: "Cloud & CI/CD Secret Bridges (Cloudflare · GitHub Actions · Railway)",
                subtitle: "Dry-run-first diffing and stdin-streamed secret pushes using your local wrangler, gh, or railway CLI SSO sessions. Tracks SHA-256 fingerprints only."
            ) {
                Toggle("Enable Cloud & CI/CD Bridges (opt-in)", isOn: Binding(
                    get: { integrations.allowCloudBridges },
                    set: { enabled in
                        viewModel.updateSettings { $0.integrations.allowCloudBridges = enabled }
                    }
                ))
                .toggleStyle(.checkbox)
                .font(.nook(size: 12.5, weight: .semibold))
                .foregroundStyle(Color(pastel: palette.primaryInk))

                // Add Bridge Target form
                VStack(alignment: .leading, spacing: 8) {
                    HStack(spacing: 8) {
                        Picker("Provider", selection: $newProvider) {
                            ForEach(CloudProviderKind.allCases) { p in
                                Text(p.displayName).tag(p)
                            }
                        }
                        .frame(width: 175)

                        Picker("Stage", selection: $newTargetStage) {
                            Text("dev").tag("dev")
                            Text("staging").tag("staging")
                            Text("prod").tag("prod")
                        }
                        .frame(width: 115)

                        TextField("Target label (e.g. api-staging)", text: $newTargetName)
                            .textFieldStyle(.roundedBorder)
                            .font(.nook(size: 12))
                    }

                    HStack(spacing: 8) {
                        TextField("Vault folder (e.g. api)", text: $newTargetFolder)
                            .textFieldStyle(.roundedBorder)
                            .font(.nook(size: 12))
                        TextField(projectPlaceholder(for: newProvider), text: $newTargetProject)
                            .textFieldStyle(.roundedBorder)
                            .font(.nook(size: 12))
                        TextField("Env (optional)", text: $newTargetEnv)
                            .textFieldStyle(.roundedBorder)
                            .font(.nook(size: 12))
                            .frame(width: 115)

                        Button("Add Target") {
                            addCloudTarget()
                        }
                        .buttonStyle(.nookTactile)
                        .font(.nook(size: 12, weight: .bold))
                        .foregroundStyle(Color.nookOnAccent(for: palette))
                        .padding(.horizontal, 11)
                        .padding(.vertical, 6)
                        .background(Color(pastel: palette.accent), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                        .disabled(newTargetFolder.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                    }
                }

                if let cloudFeedback {
                    Text(cloudFeedback)
                        .font(.nook(size: 11.5, weight: .medium))
                        .foregroundStyle(cloudIsError ? Color.red : Color(pastel: palette.accent))
                }

                // Target Cards
                if integrations.cloudTargets.isEmpty {
                    Text("No cloud targets configured yet. Add a Cloudflare Worker, GitHub repo, or Railway service above.")
                        .font(.nook(size: 12))
                        .foregroundStyle(Color(pastel: palette.secondaryInk))
                } else {
                    VStack(spacing: 8) {
                        ForEach(integrations.cloudTargets) { target in
                            cloudTargetCard(target)
                        }
                    }
                }

                if let plan = activeDiffPlan {
                    VStack(alignment: .leading, spacing: 6) {
                        HStack {
                            Text("Dry-Run Diff: \(plan.target.name) (\(plan.summaryText))")
                                .font(.nook(size: 12, weight: .bold))
                                .foregroundStyle(Color(pastel: palette.primaryInk))
                            Spacer()
                            Button("Close") { activeDiffPlan = nil }
                                .buttonStyle(.plain)
                                .font(.nook(size: 11, weight: .semibold))
                                .foregroundStyle(Color(pastel: palette.secondaryInk))
                        }
                        ForEach(plan.items) { item in
                            HStack(spacing: 8) {
                                Text(item.status.rawValue.uppercased())
                                    .font(.system(size: 9.5, weight: .bold, design: .monospaced))
                                    .foregroundStyle(item.status == .remoteDriftWarning ? Color.orange : Color(pastel: palette.accent))
                                    .frame(width: 130, alignment: .leading)
                                Text(item.key)
                                    .font(.system(size: 11.5, weight: .semibold, design: .monospaced))
                                    .foregroundStyle(Color(pastel: palette.primaryInk))
                                Spacer()
                                Text(item.detail)
                                    .font(.nook(size: 11))
                                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                                    .lineLimit(1)
                            }
                        }
                    }
                    .padding(10)
                    .background(Color(pastel: palette.windowBackground), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
                    .overlay(RoundedRectangle(cornerRadius: 9, style: .continuous).stroke(Color(pastel: palette.border), lineWidth: 1))
                }

                if let pendingProd = prodConfirmTarget {
                    VStack(alignment: .leading, spacing: 8) {
                        Text("Confirm Production Push to '\(pendingProd.name)'")
                            .font(.nook(size: 12.5, weight: .bold))
                            .foregroundStyle(Color.red)
                        Text("Type '\(pendingProd.name)' below to confirm pushing folder '\(pendingProd.folder)' to \(pendingProd.provider.displayName).")
                            .font(.nook(size: 11.5))
                            .foregroundStyle(Color(pastel: palette.secondaryInk))
                        HStack(spacing: 8) {
                            TextField("Type \(pendingProd.name)", text: $prodConfirmInput)
                                .textFieldStyle(.roundedBorder)
                                .font(.system(size: 12, design: .monospaced))
                            Button("Cancel") {
                                prodConfirmTarget = nil
                                prodConfirmInput = ""
                            }
                            .buttonStyle(.nookTactile)
                            Button("Confirm Push") {
                                runCloudPush(pendingProd, confirmToken: prodConfirmInput)
                                prodConfirmTarget = nil
                                prodConfirmInput = ""
                            }
                            .buttonStyle(.nookTactile)
                            .font(.nook(size: 12, weight: .bold))
                            .foregroundStyle(Color.white)
                            .padding(.horizontal, 11)
                            .padding(.vertical, 5)
                            .background(Color.red, in: RoundedRectangle(cornerRadius: 7, style: .continuous))
                            .disabled(prodConfirmInput.trimmingCharacters(in: .whitespacesAndNewlines) != pendingProd.name)
                        }
                    }
                    .padding(11)
                    .background(Color.red.opacity(0.08), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
                    .overlay(RoundedRectangle(cornerRadius: 9, style: .continuous).stroke(Color.red.opacity(0.45), lineWidth: 1))
                }
            }
        }
    }

    private func cloudTargetCard(_ target: CloudBridgeTarget) -> some View {
        let isProd = CloudSecretBridge.isProductionStage(target.stage, environment: target.environment)
        return HStack(spacing: 10) {
            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 6) {
                    Text(target.name)
                        .font(.nook(size: 13, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.primaryInk))
                    Text(target.provider.displayName)
                        .font(.nook(size: 10.5, weight: .semibold))
                        .foregroundStyle(Color(pastel: palette.accent))
                        .padding(.horizontal, 6)
                        .padding(.vertical, 1.5)
                        .background(Color(pastel: palette.accentSoft), in: Capsule())
                    Text(target.stage.uppercased())
                        .font(.system(size: 9.5, weight: .bold, design: .monospaced))
                        .foregroundStyle(isProd ? Color.red : Color(pastel: palette.secondaryInk))
                        .padding(.horizontal, 6)
                        .padding(.vertical, 1.5)
                        .background(isProd ? Color.red.opacity(0.12) : Color(pastel: palette.idleCard), in: Capsule())
                }
                Text("Folder '\(target.folder)' → \(target.projectOrRepo.isEmpty ? "(default project)" : target.projectOrRepo)\(target.environment.map { " (\($0))" } ?? "")")
                    .font(.nook(size: 11.5))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
            }

            Spacer()

            Button("Dry-Run Diff") {
                runCloudDiff(target)
            }
            .buttonStyle(.nookTactile)
            .font(.nook(size: 11.5, weight: .semibold))
            .foregroundStyle(Color(pastel: palette.accent))
            .padding(.horizontal, 9)
            .padding(.vertical, 5)
            .background(Color(pastel: palette.accentSoft), in: RoundedRectangle(cornerRadius: 7, style: .continuous))

            Button("Push") {
                if isProd {
                    prodConfirmTarget = target
                    prodConfirmInput = ""
                } else {
                    runCloudPush(target, confirmToken: nil)
                }
            }
            .buttonStyle(.nookTactile)
            .font(.nook(size: 11.5, weight: .bold))
            .foregroundStyle(Color.nookOnAccent(for: palette))
            .padding(.horizontal, 10)
            .padding(.vertical, 5)
            .background(Color(pastel: palette.accent), in: RoundedRectangle(cornerRadius: 7, style: .continuous))
            .disabled(!integrations.allowCloudBridges)
            .opacity(integrations.allowCloudBridges ? 1.0 : 0.45)

            Button {
                viewModel.updateSettings { settings in
                    settings.integrations.cloudTargets.removeAll { $0.id == target.id }
                }
                if activeDiffPlan?.target.id == target.id { activeDiffPlan = nil }
            } label: {
                Image(systemName: "trash")
                    .font(.system(size: 11))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .frame(width: 26, height: 26)
            }
            .buttonStyle(.nookTactile)
            .accessibilityLabel("Remove cloud target \(target.name)")
        }
        .padding(10)
        .background(Color(pastel: palette.windowBackground), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 9, style: .continuous).stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 0.9))
    }

    // MARK: - Helpers

    private func sectionCard<Content: View>(title: String, subtitle: String, @ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(.nook(size: 13.5, weight: .bold, design: .rounded))
                    .foregroundStyle(Color(pastel: palette.primaryInk))
                Text(subtitle)
                    .font(.nook(size: 11.5))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
            }
            content()
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Color(pastel: palette.secretRowBackground), in: RoundedRectangle(cornerRadius: 12, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).stroke(Color(pastel: palette.border).opacity(0.75), lineWidth: 1))
    }

    private func buildBlindSchemaPreview() -> [String] {
        let scope = integrations.allowedMcpFolders.isEmpty ? nil : Set(integrations.allowedMcpFolders.map { $0.lowercased() })
        let scopedNotes = viewModel.activeNotes.filter { note in
            guard let scope else { return true }
            return note.normalizedFolder.map { scope.contains($0.lowercased()) } ?? false
        }
        if scopedNotes.isEmpty {
            return ["(No items visible under the active folder scope)"]
        }
        return scopedNotes.map { note in
            let labels = note.secrets.map(\.label).joined(separator: ", ")
            let prefix = note.normalizedFolder.map { "nook://\($0)/\(note.title)" } ?? "nook://\(note.title)"
            return "• \(prefix)  [\(labels.isEmpty ? "no fields" : labels)]"
        }
    }

    private func addPinnedHost() {
        let cleaned = newPinnedHostDraft.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        guard !cleaned.isEmpty else { return }
        viewModel.updateSettings { settings in
            if !settings.integrations.pinnedProxyHosts.contains(cleaned) {
                settings.integrations.pinnedProxyHosts.append(cleaned)
            }
        }
        newPinnedHostDraft = ""
    }

    private func chooseRepoDirectory() {
        let panel = NSOpenPanel()
        panel.title = "Select Local Repository Directory"
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.allowsMultipleSelection = false
        viewModel.isPresentingFileDialog = true
        let response = panel.runModal()
        viewModel.isPresentingFileDialog = false
        if response == .OK, let url = panel.url {
            selectedRepoPath = url.path
        }
    }

    private func runRepoLeakScan() {
        let path = selectedRepoPath.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !path.isEmpty else { return }
        let report = RepoSecretGuard.scanDirectory(URL(fileURLWithPath: path))
        guardReport = report
        guardIsError = !report.passed
        guardFeedback = report.passed
            ? "Clean: scanned \(report.scannedFileCount) files, 0 secret leaks detected."
            : "Found \(report.findings.count) potential secret leak(s) across \(report.scannedFileCount) files."
    }

    private func installGitHook() {
        let path = selectedRepoPath.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !path.isEmpty else { return }
        do {
            let hookURL = try RepoSecretGuard.installPreCommitHook(in: URL(fileURLWithPath: path), cliPath: viewModel.cliExecutablePath)
            guardIsError = false
            guardFeedback = "Installed pre-commit guard at \(hookURL.path)"
        } catch {
            guardIsError = true
            guardFeedback = error.localizedDescription
        }
    }

    private func projectPlaceholder(for provider: CloudProviderKind) -> String {
        switch provider {
        case .cloudflare: return "Worker name (e.g. my-worker)"
        case .github: return "owner/repo (e.g. acme/web)"
        case .railway: return "Railway service name"
        }
    }

    private func addCloudTarget() {
        let folder = newTargetFolder.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !folder.isEmpty else { return }
        let project = newTargetProject.trimmingCharacters(in: .whitespacesAndNewlines)
        let env = newTargetEnv.trimmingCharacters(in: .whitespacesAndNewlines)
        let label = newTargetName.trimmingCharacters(in: .whitespacesAndNewlines)
        let target = CloudBridgeTarget(
            name: label.isEmpty ? "\(newProvider.rawValue)-\(folder)-\(newTargetStage)" : label,
            provider: newProvider,
            folder: folder,
            stage: newTargetStage,
            projectOrRepo: project,
            environment: env.isEmpty ? nil : env
        )
        viewModel.updateSettings { settings in
            settings.integrations.cloudTargets.append(target)
        }
        newTargetName = ""
        newTargetProject = ""
        newTargetEnv = ""
        cloudIsError = false
        cloudFeedback = "Added cloud target '\(target.name)'."
    }

    private func runCloudDiff(_ target: CloudBridgeTarget) {
        let doc = VaultDocument(notes: viewModel.notes, quickLaunchItems: viewModel.quickLaunchItems, purgedNoteIDs: viewModel.purgedNoteIDs)
        var remote: [CloudRemoteKeyMetadata]?
        do {
            remote = try CloudSecretBridge.fetchRemoteKeyMetadata(for: target)
            cloudIsError = false
            cloudFeedback = "Diffed '\(target.name)' against live \(target.provider.displayName) metadata."
        } catch {
            cloudIsError = false
            cloudFeedback = "Local SHA-256 diff only (\(error.localizedDescription))."
        }
        activeDiffPlan = CloudSecretBridge.computeDiffPlan(target: target, document: doc, remoteKeys: remote)
    }

    private func runCloudPush(_ target: CloudBridgeTarget, confirmToken: String?) {
        let doc = VaultDocument(notes: viewModel.notes, quickLaunchItems: viewModel.quickLaunchItems, purgedNoteIDs: viewModel.purgedNoteIDs)
        do {
            let result = try CloudSecretBridge.pushSecrets(
                target: target,
                document: doc,
                apply: true,
                confirmProdToken: confirmToken
            )
            viewModel.updateSettings { settings in
                if let idx = settings.integrations.cloudTargets.firstIndex(where: { $0.id == target.id }) {
                    settings.integrations.cloudTargets[idx] = result.updatedTarget
                }
            }
            activeDiffPlan = CloudSecretBridge.computeDiffPlan(target: result.updatedTarget, document: doc, remoteKeys: nil)
            cloudIsError = false
            cloudFeedback = result.outputMessage
        } catch {
            cloudIsError = true
            cloudFeedback = error.localizedDescription
        }
    }
}

private struct FlowChipWrap<Item: Hashable, Content: View>: View {
    let items: [Item]
    @ViewBuilder let content: (Item) -> Content

    var body: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 6) {
                ForEach(items, id: \.self) { item in
                    content(item)
                }
            }
        }
    }
}
