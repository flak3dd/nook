import Darwin
import Dispatch

/// Creates a directory watch source whose callbacks run on the main actor's queue.
/// The source owns the supplied descriptor after creation and closes it when cancelled.
public enum VaultDirectoryWatcher {
    @MainActor
    public static func makeSource(
        fileDescriptor: CInt,
        onChange: @escaping @MainActor @Sendable () -> Void
    ) -> DispatchSourceFileSystemObject {
        let source = DispatchSource.makeFileSystemObjectSource(
            fileDescriptor: fileDescriptor,
            eventMask: [.write, .rename, .extend, .attrib],
            queue: .main
        )
        source.setEventHandler {
            onChange()
        }
        source.setCancelHandler {
            close(fileDescriptor)
        }
        return source
    }
}
