# Nook: Production Readiness and Launch Roadmap

**Assessment date:** 22 November 2026  
**Scope:** `/Users/adminuser/veryimportant`, including the macOS Swift application and CLI, Windows desktop and CLI, Windows portable edition and installer, tests, build scripts, and existing release artifacts.  
**Decision:** **Not ready for a public production release or for storage of irreplaceable secrets.** This is a functional, feature-rich pre-production product, not an empty prototype. Its principal blockers are vault data-loss scenarios, delayed auto-lock, weak generated master passphrases, a portable read-only bypass, and untrusted distribution artifacts.

This is a targeted code and artifact assessment, not a full security audit or a guarantee that other defects do not exist. Findings marked as source observations have not all been reproduced through the GUI. No real vault was opened or modified during this review.

## 1. What exists today

| Area | What is present | Readiness assessment |
|---|---|---|
| macOS | Swift 6 package for macOS 14+, AppKit/SwiftUI menu-bar app, `NookCore`, CLI, app-bundling script. | Runnable Apple Silicon build exists; hardening and distribution remain. |
| Windows desktop | .NET 10 core, WPF app, CLI and graphical setup, with x64 and ARM64 packages. | Core tests run on macOS; Windows UI and installer behavior were not exercised on Windows. |
| Windows portable | Separate WPF app, portable CLI, USB support and installer, sharing Windows core. | Substantial implementation exists; read-only and IPC guarantees need correction and real-device tests. |
| Vault | AES-GCM envelope, passphrase/optional keyfile mode, macOS Keychain and Windows DPAPI modes, encrypted backup, legacy support. | Important foundations and test vectors exist; custom KDF, recovery and security boundaries require independent review. |
| Sync | Digest detection, timestamp-based merge and conflict-copy handling. | **Not safe to market as non-destructive multi-device sync in its current form.** |
| Releases | Existing macOS app, Windows installers, portable archives and SHA-256 manifests. | Artifacts exist, but macOS is ad-hoc signed and the checked Windows installers have no embedded Authenticode certificate table. |
| Project control | Source, tests and scripts are present; no Git repository or CI configuration was found within the inspected directory. | Establish version control, a known baseline, automated gates and release provenance before publishing. |

**What “live production” means here:** Nook is principally an offline desktop product, not a server application. A credible first production release needs trusted installers, safe local storage and recovery, validated platform support, secure update/distribution, user support and incident response. A backend or cloud account system is **not required** unless you explicitly choose to build one. Cloud-folder sync is a separate, higher-risk feature and should not be treated as equivalent to a hosted sync service.

## 2. Evidence from this review

- Swift suite: **29 tests passed** across five suites on this Apple Silicon Mac. An initial run failed its loopback-network test because local networking was blocked by the execution environment; the same suite passed when the test was allowed local networking. A fresh isolated Swift scratch build was used.
- Windows shared core: **12 tests passed** on macOS using .NET 10, including the available C#-to-macOS-CLI backup tests. The interop tests call the already-built `build/nook-cli`, so they are not proof that every artifact was built from the current sources. In the test code those interop checks return early if the Swift CLI is absent; future CI must make the missing prerequisite a visible failure, not an apparent pass.
- Portable shared core: **5 tests passed** on macOS, including a named-pipe round-trip. These are not Windows GUI, device-removal or installer tests.
- Existing release checksums: both Windows desktop installer hashes and all five portable release hashes matched their local `SHA256SUMS.txt` files. This checks local consistency, **not publisher authenticity**.
- `build/Nook.app` passes local `codesign --verify`, but its signature is **ad hoc**, with no Team ID, and its executable is **arm64 only**. Passing local signature verification does not establish Developer ID signing, notarization, or Gatekeeper acceptance.
- The four checked Windows desktop and portable installer executables have no embedded PE certificate table. Catalog signing was not investigated; no evidence of a release signing pipeline was found in the inspected files.
- Windows WPF apps, Windows x64/ARM64 installers, physical USB removal/ejection, OS screen-capture behavior, and clean-machine installation were **not** tested in this review. Neither public distribution nor user acceptance has been verified.

## 3. Launch blockers: fix before a real-user pilot

### P0-1 — Vault sync can overwrite an unreadable or concurrently updated version

**Evidence.** In `Sources/NookCore/Storage/VaultSyncGuard.swift:59–70`, a changed disk vault is merged only if reading and decrypting succeed, but the local save proceeds otherwise. `windows/Nook.Core/Storage/VaultSyncGuard.cs:65–85` explicitly catches a read/decrypt failure and then saves. Both versions use a check-then-write sequence without a compare-and-swap or cross-process exclusion spanning the whole operation. Their merge functions replace a same-ID note with the newer timestamp (`VaultStore.swift:334–343`; `VaultStore.cs:361–375`), so independent edits to the same note can be discarded. Endpoint edits and deletions are not handled as a complete multi-writer conflict protocol. Conflict copies are moved to an archive before the merged primary save completes, and an existing same-name archived copy can be replaced.

**Impact.** Sync interruption, a changed password/key, corrupt or partial cloud data, simultaneous writers, clock skew or same-note edits can result in missed edits or overwrites. The current tests exercise a successful additive merge, not these failure cases.

**Action.** For the first pilot, disable automatic multi-device writes and conflict merging, or explicitly require a single writer and present sync as unsupported until repaired. Redesign saving to fail closed: preserve the current disk bytes and unsaved edits on any unexpected change or decryption error; write a recoverable encrypted snapshot; lock or use an appropriate compare-and-swap strategy where supported; recheck the revision at commit; and provide an explicit conflict resolution path that preserves both versions, including edits and deletions. Design for cloud providers that do not honor local locks. Save and verify the merged primary before archiving conflict inputs, and never overwrite the only archived copy.

**Exit tests.** Concurrent two-process saves; same-note edit/edit and edit/delete; key change; clock skew; partial file; disk full; failed rename; process kill between each step; cloud conflict copies; offline/reconnect; backup restore. Assert that all versions remain recoverable and that errors are visible.

### P0-2 — Delayed auto-lock does not necessarily lock when the timer expires

**Evidence.** macOS `Sources/Nook/ViewModels/VaultViewModel.swift:261–291` checks elapsed hidden time when the panel is shown and locks immediately on hide only for the immediate setting. Windows desktop has the same pattern in `windows/Nook.App/MainWindow.cs:435–469`; portable does so in `windows-portable/Nook.Portable.App/PortableMainWindow.cs:413–437`.

**Impact.** With a delayed timeout, an app left hidden can keep decrypted material and the session key in memory beyond the advertised timeout, until the next show or another lock trigger. Portable IPC remains available until `LockNow` stops it, increasing the significance of this behavior.

**Action.** Schedule a real deadline-based lock when hidden/inactive, cancel and reset it correctly, and also handle system lock, sleep, user switching, app termination and clock changes. Define whether visible-but-idle windows lock; test and document the chosen policy. Stop IPC and clear accessible session state before confirming lock. Test at the actual timeout without reopening the window.

### P0-3 — Default suggested passphrase is weak for an offline vault

**Evidence.** Both `Sources/NookCore/Storage/VaultStore.swift:493–520` and `windows/Nook.Core/Storage/VaultStore.cs:490–517` select four words from a 128-word list and append a number from 10–99. With independent uniform choices that is `log2(128^4 × 90)`, approximately **34.5 bits**. The portable first-run screen offers this as a master-passphrase suggestion (`PortableMainWindow.cs:1191–1201`); the UI calls the generator Diceware-style. Six-character master and backup passwords are also accepted in several paths, e.g. `VaultViewModel.swift:365–369` and `VaultStore.cs:246–249`.

**Impact.** Vault files can be copied and attacked offline; a UI rate limiter does not constrain an attacker who has a copy. A long-looking four-word phrase from this small, known list can have far less search space than users expect. The optional keyfile only helps if its secrecy and independent storage are maintained.

**Action.** Replace the default with a cryptographically secure generator based on a vetted, appropriately licensed large word list and enough independently chosen words for the chosen security target; review the strength meter so it does not overstate generated-phrase strength. Improve guidance and the minimum policy without locking existing users out. Clearly distinguish optional keyfile protection from an independently protected second factor. Provide a tested path to change existing passwords and re-encrypt safely; do not silently change keys or discard recovery access.

**Exit tests.** Verify the complete word list, randomness and expected entropy calculation, enforce the chosen master/backup policy in all editions, and test password/keyfile change, interruption and restore across platforms.

### P0-4 — Portable `--readonly` does not cover first-run creation/import

**Evidence.** Startup avoids creating the directory when `_isReadOnly` is set (`PortableMainWindow.cs:155–175`), but if no vault exists, the first-run **Create Portable Vault** and **Import .nookbackup** handlers call directory creation and `EnablePassphraseProtection` without checking `_isReadOnly` (`:1222–1266`). `OpenNookDataFolder` also calls `EnsureDataDirectory` (`:680–687`). This is a source-code finding; the Windows GUI path was not exercised here.

**Impact.** The advertised “zero USB/disk writes” guarantee can be violated on an empty or missing workspace. The UI also allows the user to toggle read-only off, which is different from an immutable command-line enforcement mode.

**Action.** Enforce read-only at the storage and filesystem boundary, not just by disabling UI controls. In `--readonly` mode, block creation, imports, settings writes, archive moves, first-run initialization and other writes, and make the mode non-overridable for the lifetime of that process. Audit each export and helper path; clearly distinguish writes to a user-selected export location from writes to the vault. Clarify that an OS, runtime, clipboard, swap or a compromised host may still leave traces; do not promise zero footprint or safety on untrusted machines.

**Exit tests.** Run every relevant UI and CLI action on a write-protected volume and assert no app writes to the workspace; verify first-run, import, existing vault, conflict files, safe eject and export paths.

### P0-5 — Local portable agent exposes the unlocked document to same-user processes

**Evidence.** Portable IPC is enabled by default (`PortableMainWindow.cs:61`); the pipe uses `PipeOptions.CurrentUserOnly` (`PortableIpcBridge.cs:80–85`), and its `list` action returns the full document (`PortableMainWindow.cs:528–542`). The pipe name is derived from the data-directory path (`PortableWorkspace.cs:62–65`).

**Impact.** Same-user isolation prevents other local users from connecting but does **not** distinguish the Nook CLI from another process running as that user. While unlocked, such a process may request the vault or individual secrets. A hostile same-user process may also attack through other OS mechanisms; this feature expands the easy-access surface rather than creating the entire threat.

**Action.** Make the agent opt-in and off by default until its security design is reviewed. Remove full-document responses where unnecessary, restrict operations and duration, enforce lock state at request handling, bound message sizes/timeouts, and make access visible. If per-client authorization or approval is added, assess realistic same-user spoofing limits instead of claiming perfect local-process isolation. Document the threat model and offer `--no-agent` behavior prominently.

**Exit tests.** Same-user unauthorized client, other-user client, lock/timeout race, malformed and oversized messages, agent shutdown, and Windows permission-boundary tests.

### P0-6 — Cryptography and hostile-file handling need independent assurance

**Evidence.** Nook has separate custom Swift and C# Argon2id/BLAKE2b implementations (`Sources/NookCore/Security/Argon2id.swift`; `windows/Nook.Core/Security/Argon2id.cs`). Both test suites include the RFC 9106 known-answer vector, which is positive but not a full audit. The default KDF uses 16 MiB, three passes and one lane. `VaultCrypto.swift:161–181,186–208` derives using KDF parameters read from the unauthenticated header before the GCM tag can be verified; only lower bounds are apparent in this path. The Windows `VaultCrypto.cs` follows the same general design.

**Impact.** Custom crypto implementations and attacker-controlled memory/time parameters add correctness and denial-of-service risk. These observations do not prove that the implementation is cryptographically broken. Existing legacy files need to remain decryptable.

**Action.** Commission independent cryptographic and application-security review. Prefer established, maintained, independently reviewed Argon2 implementations if they can be safely integrated on all target platforms; prove compatibility with current vaults before migration. Bound and validate KDF/header/file-size parameters before allocating work, reject impossible or unsupported versions, and benchmark/tune parameters against the intended device matrix and security policy. Build a versioned migration and rollback mechanism preserving original encrypted files.

**Exit tests.** Many published KDF vectors and randomized differential tests against an independent implementation; malformed/fuzzed headers and files; resource exhaustion limits; v1/v2/v3 fixtures; wrong passwords/keyfiles; tamper tests; independent audit remediation and retest.

### P0-7 — Current artifacts do not establish a trustworthy public release

**Evidence.** `scripts/build-app.sh:13,102–104` defaults to ad-hoc signing; the existing app is ad-hoc signed. The four checked Windows installer binaries have no embedded Authenticode certificate. Existing checksums match locally but are stored with the artifacts. No CI pipeline, release signing, notarization, provenance record, or update verification was identified in the inspected workspace.

**Action.** Establish protected source control and a reproducible build/release pipeline. Sign macOS binaries with the correct Developer ID, enable appropriate hardened runtime settings, notarize and staple the distributable, and test Gatekeeper on a clean Mac. Sign and timestamp Windows executables/installers with an appropriate code-signing certificate and verify on clean Windows systems. Publish checksums via an authenticated channel and protect signing keys. Design a signed update/rollback mechanism or a clearly documented manual update process before enabling automated updates. Rebuild rather than treating current binaries as verified source-matched releases.

**Exit tests.** Clean-machine install, signature/notarization checks, tampered installer/update rejection, upgrade, rollback, uninstall and preservation of the user's vault; documented release approval and recovery.

## 4. Other important gaps and product decisions

1. **Recovery and device binding.** macOS Keychain and Windows DPAPI protection are device/user-bound, so they are not the same portability promise as a passphrase-protected vault or backup. Document that a lost master password or keyfile cannot necessarily be recovered. Test backup creation, independent restore on another machine, password change and a lost-keyfile scenario. Make backup onboarding explicit before users store important data.
2. **Format and feature claims.** The README describes a shared NOOKv3 backup format, but default backup export in `VaultStore.swift:218–225` and `VaultStore.cs:237–244` is PBKDF2/NOOKv2; some portable UI exports explicitly select Argon2id. Device-bound keychain vaults are not automatically cross-machine portable. Align documentation with actual protection mode and default output. The README's desktop ZIP output paths also differ from the current setup-oriented script outputs. Validate each claim per edition and remove absolutes such as “never overwrite,” “zero footprint,” and universal screen-capture protection until demonstrated.
3. **Cross-platform compatibility.** Add fixtures for both directions: Swift writes/C# reads and C# writes/Swift reads, every supported format and protection mode, keyfiles, attachments, dates, Unicode, TOTP, trash/revisions, malformed files, and upgrade/rollback. Run on clean macOS and Windows, not only by invoking an old bundled CLI.
4. **Leakage and permissions.** Review decrypted data lifecycle, clipboard/history behavior, export/recovery sheets, temp files, crash dumps, screen-sharing limitations, logs and command-line environment inheritance. Make plaintext export intentional and unmistakable. Some test fixtures contain realistic-looking credential strings; verify whether any are real, rotate any real credential before publishing, replace with clearly synthetic fixtures, and run a secret scan without placing values in reports or logs.
5. **Operational baseline.** Add source control, `.gitignore` for generated binaries, caches, vaults, keyfiles and exports; protected branches; pinned SDKs and dependency lock/audit policy; CI on actual OS runners; license and dependency inventory/SBOM; release notes, privacy and security policies; vulnerability disclosure and incident contacts. Avoid checking in existing `dist`, caches or potentially sensitive files indiscriminately.
6. **Maintainability.** Windows UI concentrates much behavior in `windows/Nook.App/MainWindow.cs` (~4,045 lines) and `windows-portable/Nook.Portable.App/PortableMainWindow.cs` (~3,190 lines). Split storage, lifecycle, UI and portable-device boundaries as changes are made, add targeted tests, and share safe code where possible. Refactoring should not delay the P0 fixes or be combined with a vault-format migration unless necessary.
7. **Performance and accessibility.** Measure real unlock and save times with realistic vaults and attachments on supported low-end devices; perform accessibility, keyboard, high-DPI and localization checks. Record battery/memory behavior and OS permission prompts. Do not infer responsiveness from unit-test timing.

## 5. Recommended route to launch

**Recommended initial scope:** release a reliable **offline, single-writer** desktop vault first. Run a limited invite-only pilot on macOS Apple Silicon and Windows x64, subject to actual device access. Hold portable, ARM64 Windows, Intel macOS and cloud-sync capability behind explicit gates until each has been validated; include them in the first release only if business priorities justify the extra testing. These are recommendations, not a claim that other platforms cannot work. The existing macOS binary is Apple Silicon only; an Intel build requires an explicit decision and validation.

| Phase | Work and dependencies | Exit / go-no-go gate | Illustrative duration* |
|---|---|---|---|
| **0. Baseline and scope** | Confirm ownership, desired editions, security model, supported OS/architectures, release channel and backup expectations. Snapshot source and existing encrypted artifacts safely; establish Git and a secret-free baseline. | Versioned baseline, owners, threat model and a freeze on feature expansion. | 2–5 working days |
| **1. Stop data loss and unsafe access** | Fix P0-1 through P0-5. Disable unsupported sync/agent surfaces for the pilot. Add deadline auto-lock and enforced read-only. Change passphrase generation and recovery flows. | Fault-injection and security regression tests pass; no unresolved known data-loss path in pilot scope. | 2–4 weeks |
| **2. Crypto and interoperability assurance** | Bound hostile headers, evaluate migration from custom KDF, build immutable fixture corpus, run independent security review, fix findings; perform recovery and backup drills. | Cross-platform and legacy fixtures pass; critical/high audit findings remediated and retested; recovery documented. | 2–4 weeks, may overlap phase 1 |
| **3. Trusted build and real-device QA** | CI, signed/notarized release candidates, Windows signing, clean installs and uninstall/upgrade tests, platform matrix, tamper checks, support docs and incident procedure. | Every advertised platform passes clean-machine release checklist; artifacts trace to a known commit; rollback verified. | 1–3 weeks |
| **4. Private pilot** | Small invited group using synthetic or non-critical secrets first, then voluntary real use only after recovery is proven. Provide an easy support route, track issues without collecting secrets, and test backup restoration. | No unresolved P0/P1 issues; no unexplained data loss; signed candidate passes a full restore/upgrade cycle; owners approve. | 1–2 weeks |
| **5. Public launch and operation** | Publish verified downloads, signatures, documentation and security/privacy contact; release gradually; watch crash/support signals without collecting secrets; execute incident and rollback plans if needed. | Named product and security owners sign off; continue staged rollout and patching. | 1 week initial rollout, then ongoing |

\* **Planning estimate, not a commitment:** roughly **8–14 weeks elapsed** with one experienced cross-platform engineer plus part-time security/release/QA support, access to Windows hardware, signing credentials and an independent auditor. Phases can overlap. The estimate excludes certificate procurement, auditor scheduling, newly discovered vulnerabilities and major product changes; any of these can extend it. A single developer working part-time should expect longer.

## 6. First ten working days: concrete sequence

**Days 1–2**
- Name a product owner and technical/security owner. Decide which editions and platforms are in the first pilot.
- Preserve a safe, restorable copy of current work and any existing vaults; do not use production credentials as test data. Establish a private repository and exclude secrets, build output and vault data.
- Remove or disable automatic sync and default portable IPC for the pilot until their fixes are validated. Correct documentation that could otherwise overpromise protection.

**Days 3–5**
- Add regression tests demonstrating the actual sync failure and same-note conflict scenarios before changing logic; implement fail-closed saving and explicit recovery.
- Implement real auto-lock deadlines and ensure lock closes the agent. Add timer tests that do not reopen the window.
- Block portable first-run write paths in read-only mode at the storage layer; test against an actual write-protected workspace.

**Days 6–10**
- Replace the short-list suggested passphrase generator and verify master/backup policy consistently; test change/restore without modifying existing vaults until explicitly requested.
- Add header/KDF resource bounds and a hostile-file test corpus. Select a crypto reviewer and agree on an audit scope.
- Produce a first CI matrix and signed-release plan. Reserve clean macOS and Windows machines or VMs; separately schedule physical USB tests.

At the end of this period, re-evaluate scope and estimate based on demonstrated fixes—not merely completed tickets.

## 7. Production acceptance checklist

A release candidate is **go** only when every applicable item is evidenced:

- [ ] Every P0 issue above is fixed or the affected feature is genuinely disabled and not marketed as supported.
- [ ] No known unresolved critical/high security issue or data-loss defect for the supported scope; independent review is completed, remediated and retested.
- [ ] Encrypted backup restores on a separate clean machine; loss of password/keyfile and device-bound key limitations are explained before use.
- [ ] Concurrency, corruption, disk-full, interruption, power loss, failed writes and recovery tests preserve user data. Sync remains unsupported unless its own gate is passed.
- [ ] macOS and Windows CI passes; cross-platform fixtures are executed in both directions and report missing prerequisites as failures.
- [ ] All claimed OS/architecture combinations pass clean install, update, rollback, uninstall, lock, clipboard, import/export and accessibility smoke tests. USB claims require physical-device and write-protection tests.
- [ ] Distributables are signed, macOS notarized, signatures and hashes independently verified, and each release is traceable to the reviewed source commit. The update channel verifies authenticity.
- [ ] Privacy, support contact, vulnerability disclosure, incident response, patch ownership and end-of-support policy are published.
- [ ] A release owner records the candidate version, test evidence, outstanding risks and explicit go/no-go decision.

## 8. Decisions needed from the owner

1. **Initial platforms:** macOS Apple Silicon and Windows x64 only, or also Intel macOS, Windows ARM64 and portable USB at launch?
2. **Sync:** is single-writer offline usage acceptable for v1, or must multi-device cloud-folder editing be production-ready on day one?
3. **Distribution:** direct downloads, app stores, managed enterprise deployment, or a combination? This affects signing, permissions and release tooling.
4. **Security and recovery:** should a master password be required by default, should the local IPC agent ever be enabled by default, and what backup/recovery flow is acceptable?
5. **Delivery resources:** who owns engineering, independent security review, signing certificates, Windows/USB testing, and post-launch support?

## Appendix: Reproduction and review limits

Typical project commands, on appropriately provisioned machines:

```bash
# macOS
swift test

# Shared Windows core (can also run on macOS with .NET 10)
dotnet test windows/Nook.Core.Tests/Nook.Core.Tests.csproj -c Release

# Portable shared core
dotnet test windows-portable/Nook.Portable.Tests/Nook.Portable.Tests.csproj -c Release

# Check local release checksums; these do not authenticate the publisher
(cd dist/windows/v1.1.0 && shasum -a 256 -c SHA256SUMS.txt)
(cd dist/windows-portable/v1.1.0 && shasum -a 256 -c SHA256SUMS.txt)

# Inspect the existing macOS app's signature and architectures
codesign -dvvv build/Nook.app
codesign --verify --deep --strict --verbose=2 build/Nook.app
file build/Nook.app/Contents/MacOS/Nook
```

The test runner needs local socket access; a restrictive local execution policy can abort .NET tests or the Swift loopback test. Build scripts can replace existing generated output and may stop/relaunch a running app; review them before running. Test results establish only the tested behavior on the machine used, not general security, real Windows compatibility, or production readiness.
