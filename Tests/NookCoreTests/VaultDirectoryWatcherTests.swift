import Darwin
import Foundation
import Testing
@testable import NookCore

@MainActor
private final class WatcherTestState {
    var eventCount = 0
}

@Suite("Vault directory watcher")
struct VaultDirectoryWatcherTests {
    @Test("Directory events run safely on the main actor and cancellation closes the descriptor")
    @MainActor
    func directoryEventAndCancellation() async throws {
        let directory = FileManager.default.temporaryDirectory
            .appendingPathComponent("nook-watcher-test-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }

        let fd = open(directory.path, O_EVTONLY)
        #expect(fd >= 0)
        guard fd >= 0 else { return }
        let state = WatcherTestState()
        let source = VaultDirectoryWatcher.makeSource(fileDescriptor: fd) {
            MainActor.preconditionIsolated()
            state.eventCount += 1
        }
        source.resume()
        try Data("fictional test data".utf8).write(to: directory.appendingPathComponent("change.txt"))

        for _ in 0..<100 where state.eventCount == 0 {
            try await Task.sleep(for: .milliseconds(20))
        }
        #expect(state.eventCount > 0)

        source.cancel()
        var closed = false
        for _ in 0..<100 {
            if fcntl(fd, F_GETFD) == -1 && errno == EBADF {
                closed = true
                break
            }
            try await Task.sleep(for: .milliseconds(20))
        }
        #expect(closed)
    }
}
