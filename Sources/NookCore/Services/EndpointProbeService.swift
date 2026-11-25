import Foundation
import Network

/// Live TCP reachability and latency state for Quick Launch endpoints.
public enum EndpointHealthStatus: Equatable, Sendable {
    case checking
    case online(latencyMs: Int)
    case offline
}

/// Lightweight, non-blocking TCP handshake probe for Quick Launch IP addresses, localhost ports, SSH targets, and domains.
public struct EndpointProbeService: Sendable {
    public init() {}

    public func probe(
        _ item: QuickLaunchItem,
        timeoutSeconds: Double = 2.2
    ) async -> EndpointHealthStatus {
        guard let target = item.probeEndpoint,
              let nwPort = NWEndpoint.Port(rawValue: target.port) else {
            return .offline
        }
        return await probeTCP(host: target.host, port: nwPort, timeoutSeconds: timeoutSeconds)
    }

    public func probeTCP(
        host: String,
        port: NWEndpoint.Port,
        timeoutSeconds: Double = 2.2
    ) async -> EndpointHealthStatus {
        let connection = NWConnection(host: NWEndpoint.Host(host), port: port, using: .tcp)
        let queue = DispatchQueue(label: "com.nook.endpoint-probe.\(UUID().uuidString)")
        let start = ContinuousClock.now
        let gate = ContinuationGate()

        return await withTaskCancellationHandler {
            await withCheckedContinuation { (continuation: CheckedContinuation<EndpointHealthStatus, Never>) in
                connection.stateUpdateHandler = { state in
                    switch state {
                    case .ready:
                        let elapsed = ContinuousClock.now - start
                        let ms = max(1, Int(elapsed.components.seconds * 1_000) + Int(elapsed.components.attoseconds / 1_000_000_000_000_000))
                        if gate.tryClaim() {
                            connection.cancel()
                            continuation.resume(returning: .online(latencyMs: ms))
                        }
                    case .failed, .cancelled:
                        if gate.tryClaim() {
                            connection.cancel()
                            continuation.resume(returning: .offline)
                        }
                    case .waiting:
                        // Immediately treat unreachable / refused network route as offline without stalling.
                        if gate.tryClaim() {
                            connection.cancel()
                            continuation.resume(returning: .offline)
                        }
                    default:
                        break
                    }
                }

                connection.start(queue: queue)

                queue.asyncAfter(deadline: .now() + timeoutSeconds) {
                    if gate.tryClaim() {
                        connection.cancel()
                        continuation.resume(returning: .offline)
                    }
                }
            }
        } onCancel: {
            connection.cancel()
        }
    }
}

private final class ContinuationGate: @unchecked Sendable {
    private let lock = NSLock()
    private var resumed = false

    func tryClaim() -> Bool {
        lock.lock()
        defer { lock.unlock() }
        if resumed { return false }
        resumed = true
        return true
    }
}
