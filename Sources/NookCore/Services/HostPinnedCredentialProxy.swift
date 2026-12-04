import Darwin
import Foundation
import Security

/// Strict capability policy governing Nook's local host-pinned blind credential proxy (`nook proxy`).
public struct CredentialProxyPolicy: Equatable, Sendable {
    public let sessionToken: String
    public let allowedHosts: Set<String>
    public let allowedFolders: Set<String>?
    public let allowLocalhostHTTP: Bool
    public let expiresAt: Date

    public init(
        sessionToken: String,
        allowedHosts: Set<String>,
        allowedFolders: Set<String>? = nil,
        allowLocalhostHTTP: Bool = false,
        expiresAt: Date
    ) {
        self.sessionToken = sessionToken
        self.allowedHosts = Set(allowedHosts.map { $0.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() }.filter { !$0.isEmpty })
        self.allowedFolders = allowedFolders.map { Set($0.map { $0.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() }.filter { !$0.isEmpty }) }
        self.allowLocalhostHTTP = allowLocalhostHTTP
        self.expiresAt = expiresAt
    }

    public static func generateSessionToken() -> String {
        var bytes = [UInt8](repeating: 0, count: 32)
        _ = SecRandomCopyBytes(kSecRandomDefault, bytes.count, &bytes)
        return bytes.map { String(format: "%02x", $0) }.joined()
    }
}

/// Result of evaluating an incoming blind-proxy request against the policy BEFORE releasing any secrets.
public enum CredentialProxyEvaluation: Equatable, Sendable {
    case allowed(targetURL: URL, resolvedHeaders: [String: String], substitutedValues: [String])
    case rejected(statusCode: Int, reason: String)
}

/// Host-pinned blind credential proxy engine:
/// 1. Verifies per-session 256-bit `X-Nook-Proxy-Token` in constant time (`401`).
/// 2. Verifies lease TTL hasn't expired (`401`).
/// 3. Verifies target scheme (`https`, or explicit localhost `http`) and pinned destination hostname (`403`) BEFORE resolving any secret!
/// 4. Substitutes `{{ nook://... }}` placeholders in headers within `allowedFolders` scope only.
/// 5. Scrubs raw, Base64, and URL-encoded echoes of substituted secrets from upstream responses.
public enum HostPinnedCredentialProxy {
    public static func constantTimeEquals(_ lhs: String, _ rhs: String) -> Bool {
        let a = Array(lhs.utf8)
        let b = Array(rhs.utf8)
        guard a.count == b.count, !a.isEmpty else { return false }
        var diff: UInt8 = 0
        for i in 0..<a.count {
            diff |= a[i] ^ b[i]
        }
        return diff == 0
    }

    public static func evaluateRequest(
        proxyToken: String?,
        targetURLString: String?,
        headers: [String: String],
        document: VaultDocument,
        policy: CredentialProxyPolicy,
        now: Date = Date()
    ) -> CredentialProxyEvaluation {
        if now >= policy.expiresAt {
            return .rejected(statusCode: 401, reason: "Nook proxy lease expired. Restart nook proxy to issue a fresh session.")
        }
        guard let proxyToken, constantTimeEquals(proxyToken, policy.sessionToken) else {
            return .rejected(statusCode: 401, reason: "Missing or invalid X-Nook-Proxy-Token.")
        }
        guard let targetURLString,
              let targetURL = URL(string: targetURLString.trimmingCharacters(in: .whitespacesAndNewlines)),
              let scheme = targetURL.scheme?.lowercased(),
              let host = targetURL.host?.lowercased(),
              !host.isEmpty else {
            return .rejected(statusCode: 400, reason: "Missing or malformed X-Nook-Target-URL.")
        }

        let isLocalhost = host == "localhost" || host == "127.0.0.1" || host == "::1"
        if scheme != "https" {
            if !(scheme == "http" && isLocalhost && policy.allowLocalhostHTTP) {
                return .rejected(statusCode: 403, reason: "Refused non-HTTPS destination '\(host)'. Credential proxy requires HTTPS.")
            }
        }

        // Gather placeholders first (without resolving values!) to inspect note-level pinned hosts if configured
        let allHeaderRefs = headers.values.flatMap { TemplateInjectionEngine.extractReferences(from: $0) }
        let notePinnedHosts = TemplateInjectionEngine.pinnedHosts(for: allHeaderRefs, in: document)
        let effectiveAllowedHosts = policy.allowedHosts.union(notePinnedHosts)

        guard !effectiveAllowedHosts.isEmpty, hostMatchesPin(host, pinnedHosts: effectiveAllowedHosts) else {
            return .rejected(
                statusCode: 403,
                reason: "Blocked exfiltration attempt: destination host '\(host)' is not pinned for this proxy session."
            )
        }

        // Now safe to substitute placeholders in headers strictly within folder scope
        var resolvedHeaders: [String: String] = [:]
        var substituted: [String] = []
        var seenSecrets = Set<String>()

        for (key, value) in headers {
            let lowerKey = key.lowercased()
            // Never forward Nook control headers upstream
            if lowerKey == "x-nook-proxy-token" || lowerKey == "x-nook-target-url" || lowerKey == "host" {
                continue
            }
            if value.contains("nook://") {
                do {
                    let rendered = try TemplateInjectionEngine.render(
                        template: value,
                        document: document,
                        allowedFolders: policy.allowedFolders,
                        allowMissing: false,
                        dryRun: false,
                        now: now
                    )
                    resolvedHeaders[key] = rendered.renderedText ?? value
                    for secret in rendered.substitutedValues where seenSecrets.insert(secret).inserted {
                        substituted.append(secret)
                    }
                } catch {
                    return .rejected(statusCode: 403, reason: error.localizedDescription)
                }
            } else {
                resolvedHeaders[key] = value
            }
        }

        return .allowed(targetURL: targetURL, resolvedHeaders: resolvedHeaders, substitutedValues: substituted)
    }

    /// Scrubs raw, Base64, and URL-percent-encoded forms of substituted secrets from response payloads.
    public static func scrubSecrets(in text: String, secrets: [String]) -> String {
        guard !secrets.isEmpty, !text.isEmpty else { return text }
        var output = text
        let marker = "[REDACTED_BY_NOOK_PROXY]"

        for secret in secrets where secret.count >= 4 {
            output = output.replacingOccurrences(of: secret, with: marker)
            let b64 = Data(secret.utf8).base64EncodedString()
            if b64.count >= 6 {
                output = output.replacingOccurrences(of: b64, with: marker)
            }
            if let pct = secret.addingPercentEncoding(withAllowedCharacters: .alphanumerics), pct != secret {
                output = output.replacingOccurrences(of: pct, with: marker)
            }
        }
        return output
    }

    private static func hostMatchesPin(_ host: String, pinnedHosts: Set<String>) -> Bool {
        if pinnedHosts.contains(host) { return true }
        for pin in pinnedHosts where pin.hasPrefix("*.") {
            let suffix = String(pin.dropFirst(1)) // ".example.com"
            if host.hasSuffix(suffix) && host.count > suffix.count {
                return true
            }
        }
        return false
    }
}

/// URLSession delegate that blocks automatic HTTP redirects so injected Authorization headers can never be redirected off-pin.
private final class NoRedirectSessionDelegate: NSObject, URLSessionTaskDelegate, Sendable {
    func urlSession(
        _ session: URLSession,
        task: URLSessionTask,
        willPerformHTTPRedirection response: HTTPURLResponse,
        newRequest request: URLRequest,
        completionHandler: @escaping (URLRequest?) -> Void
    ) {
        completionHandler(nil)
    }
}

/// Lightweight loopback-only (`127.0.0.1`) HTTP/1.1 blind credential proxy server using POSIX sockets + URLSession.
public final class LoopbackCredentialProxyServer: @unchecked Sendable {
    private let document: VaultDocument
    private let policy: CredentialProxyPolicy
    private let noRedirectDelegate = NoRedirectSessionDelegate()
    private lazy var upstreamSession: URLSession = {
        let config = URLSessionConfiguration.ephemeral
        config.httpShouldSetCookies = false
        config.urlCache = nil
        return URLSession(configuration: config, delegate: noRedirectDelegate, delegateQueue: nil)
    }()
    private var listenFD: Int32 = -1
    private let lock = NSLock()
    private var isRunning = false
    public private(set) var boundPort: UInt16 = 0

    public init(document: VaultDocument, policy: CredentialProxyPolicy) {
        self.document = document
        self.policy = policy
    }

    deinit {
        stop()
    }

    public func start(preferredPort: UInt16 = 0) throws -> UInt16 {
        let fd = socket(AF_INET, SOCK_STREAM, 0)
        guard fd >= 0 else {
            throw NSError(domain: NSPOSIXErrorDomain, code: Int(errno))
        }
        var reuse: Int32 = 1
        setsockopt(fd, SOL_SOCKET, SO_REUSEADDR, &reuse, socklen_t(MemoryLayout<Int32>.size))

        var addr = sockaddr_in()
        addr.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
        addr.sin_family = sa_family_t(AF_INET)
        addr.sin_port = preferredPort.bigEndian
        addr.sin_addr = in_addr(s_addr: inet_addr("127.0.0.1"))

        let bindResult = withUnsafePointer(to: &addr) { ptr in
            ptr.withMemoryRebound(to: sockaddr.self, capacity: 1) { sockPtr in
                bind(fd, sockPtr, socklen_t(MemoryLayout<sockaddr_in>.size))
            }
        }
        guard bindResult == 0 else {
            let code = Int(errno)
            close(fd)
            throw NSError(domain: NSPOSIXErrorDomain, code: code)
        }
        guard listen(fd, 16) == 0 else {
            let code = Int(errno)
            close(fd)
            throw NSError(domain: NSPOSIXErrorDomain, code: code)
        }

        var boundAddr = sockaddr_in()
        var len = socklen_t(MemoryLayout<sockaddr_in>.size)
        withUnsafeMutablePointer(to: &boundAddr) { ptr in
            ptr.withMemoryRebound(to: sockaddr.self, capacity: 1) { sockPtr in
                _ = getsockname(fd, sockPtr, &len)
            }
        }

        lock.lock()
        listenFD = fd
        boundPort = UInt16(bigEndian: boundAddr.sin_port)
        isRunning = true
        lock.unlock()

        let port = boundPort
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            self?.acceptLoop()
        }
        return port
    }

    public func stop() {
        lock.lock()
        isRunning = false
        let fd = listenFD
        listenFD = -1
        lock.unlock()
        if fd >= 0 {
            close(fd)
        }
    }

    private func acceptLoop() {
        while true {
            lock.lock()
            let active = isRunning
            let fd = listenFD
            lock.unlock()
            if !active || fd < 0 { break }

            var clientAddr = sockaddr_in()
            var clientLen = socklen_t(MemoryLayout<sockaddr_in>.size)
            let clientFD = withUnsafeMutablePointer(to: &clientAddr) { ptr in
                ptr.withMemoryRebound(to: sockaddr.self, capacity: 1) { sockPtr in
                    accept(fd, sockPtr, &clientLen)
                }
            }
            if clientFD < 0 {
                if errno == EINTR { continue }
                break
            }
            DispatchQueue.global(qos: .userInitiated).async { [weak self] in
                self?.handleClient(clientFD)
            }
        }
    }

    private func handleClient(_ fd: Int32) {
        defer { close(fd) }
        guard let rawRequest = readHTTPRequest(fd: fd) else { return }
        let parsed = parseHTTPRequest(rawRequest)
        guard let method = parsed.method else {
            sendResponse(fd: fd, status: 400, body: "Malformed HTTP request")
            return
        }

        let token = parsed.header("x-nook-proxy-token")
        let targetHeader = parsed.header("x-nook-target-url") ?? parsed.queryTarget

        let evaluation = HostPinnedCredentialProxy.evaluateRequest(
            proxyToken: token,
            targetURLString: targetHeader,
            headers: parsed.headers,
            document: document,
            policy: policy
        )

        switch evaluation {
        case .rejected(let code, let reason):
            sendResponse(fd: fd, status: code, body: "{\"error\":\"\(reason.replacingOccurrences(of: "\"", with: "\\\""))\"}")
        case .allowed(let targetURL, let resolvedHeaders, let substitutedValues):
            var req = URLRequest(url: targetURL, timeoutInterval: 30)
            req.httpMethod = method
            for (k, v) in resolvedHeaders {
                req.setValue(v, forHTTPHeaderField: k)
            }
            if !parsed.body.isEmpty {
                req.httpBody = parsed.body
            }

            let sem = DispatchSemaphore(value: 0)
            final class Box: @unchecked Sendable {
                var status = 502
                var contentType = "application/json"
                var body = Data()
            }
            let box = Box()

            let task = upstreamSession.dataTask(with: req) { data, response, error in
                defer { sem.signal() }
                if let error {
                    box.status = 502
                    box.body = Data("{\"error\":\"Upstream error: \(error.localizedDescription)\"}".utf8)
                    return
                }
                if let http = response as? HTTPURLResponse {
                    box.status = http.statusCode
                    box.contentType = http.value(forHTTPHeaderField: "Content-Type") ?? "application/octet-stream"
                } else {
                    box.status = 200
                }
                if let data {
                    if let text = String(data: data, encoding: .utf8) {
                        let scrubbed = HostPinnedCredentialProxy.scrubSecrets(in: text, secrets: substitutedValues)
                        box.body = Data(scrubbed.utf8)
                    } else {
                        box.body = data
                    }
                }
            }
            task.resume()
            sem.wait()

            sendRawResponse(fd: fd, status: box.status, contentType: box.contentType, body: box.body)
        }
    }

    private func readHTTPRequest(fd: Int32) -> Data? {
        var buffer = Data()
        var chunk = [UInt8](repeating: 0, count: 4096)
        var headerEndIndex: Int?
        var expectedBodyLength = 0

        while buffer.count < 2 * 1024 * 1024 {
            let n = recv(fd, &chunk, chunk.count, 0)
            if n <= 0 { break }
            buffer.append(contentsOf: chunk[0..<n])

            if headerEndIndex == nil, let range = buffer.range(of: Data("\r\n\r\n".utf8)) {
                headerEndIndex = range.upperBound
                if let headerStr = String(data: buffer[..<range.lowerBound], encoding: .utf8) {
                    for line in headerStr.components(separatedBy: "\r\n") {
                        if line.lowercased().hasPrefix("content-length:"),
                           let len = Int(line.split(separator: ":", maxSplits: 1).last?.trimmingCharacters(in: .whitespaces) ?? "") {
                            expectedBodyLength = max(0, len)
                        }
                    }
                }
            }
            if let end = headerEndIndex, buffer.count >= end + expectedBodyLength {
                break
            }
        }
        return buffer.isEmpty ? nil : buffer
    }

    private struct ParsedHTTP {
        let method: String?
        let path: String
        let headers: [String: String]
        let body: Data

        func header(_ lowerName: String) -> String? {
            headers.first { $0.key.lowercased() == lowerName }?.value
        }

        var queryTarget: String? {
            guard let comps = URLComponents(string: "http://localhost" + path) else { return nil }
            return comps.queryItems?.first(where: { $0.name == "target" })?.value
        }
    }

    private func parseHTTPRequest(_ data: Data) -> ParsedHTTP {
        guard let sep = data.range(of: Data("\r\n\r\n".utf8)),
              let headerText = String(data: data[..<sep.lowerBound], encoding: .utf8) else {
            return ParsedHTTP(method: nil, path: "/", headers: [:], body: Data())
        }
        let lines = headerText.components(separatedBy: "\r\n")
        let requestLineParts = (lines.first ?? "").split(separator: " ")
        let method = requestLineParts.first.map(String.init)
        let path = requestLineParts.count > 1 ? String(requestLineParts[1]) : "/"
        var headers: [String: String] = [:]
        for line in lines.dropFirst() {
            let parts = line.split(separator: ":", maxSplits: 1)
            if parts.count == 2 {
                headers[String(parts[0]).trimmingCharacters(in: .whitespaces)] =
                    String(parts[1]).trimmingCharacters(in: .whitespaces)
            }
        }
        return ParsedHTTP(method: method, path: path, headers: headers, body: Data(data[sep.upperBound...]))
    }

    private func sendResponse(fd: Int32, status: Int, body: String) {
        sendRawResponse(fd: fd, status: status, contentType: "application/json", body: Data(body.utf8))
    }

    private func sendRawResponse(fd: Int32, status: Int, contentType: String, body: Data) {
        let header = "HTTP/1.1 \(status) \(statusText(status))\r\nContent-Type: \(contentType)\r\nContent-Length: \(body.count)\r\nConnection: close\r\n\r\n"
        var payload = Data(header.utf8)
        payload.append(body)
        payload.withUnsafeBytes { raw in
            guard let base = raw.baseAddress else { return }
            var sent = 0
            while sent < payload.count {
                let n = send(fd, base.advanced(by: sent), payload.count - sent, 0)
                if n <= 0 { break }
                sent += n
            }
        }
    }

    private func statusText(_ code: Int) -> String {
        switch code {
        case 200: return "OK"
        case 400: return "Bad Request"
        case 401: return "Unauthorized"
        case 403: return "Forbidden"
        case 502: return "Bad Gateway"
        default: return "Response"
        }
    }
}
