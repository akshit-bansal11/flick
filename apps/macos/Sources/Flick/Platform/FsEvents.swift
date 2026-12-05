import CoreServices
import FlickCore
import Foundation

/// A running FSEvents stream. `stop` stops, invalidates and releases it; nothing of it survives.
private final class StreamHandle: FileWatchHandle, @unchecked Sendable {
    private let lock = NSLock()
    private var stream: FSEventStreamRef?
    private let box: Unmanaged<EventBox>
    private let queue: DispatchQueue

    init(stream: FSEventStreamRef, box: Unmanaged<EventBox>, queue: DispatchQueue) {
        self.stream = stream
        self.box = box
        self.queue = queue
    }

    func stop() {
        let live = lock.withLock { () -> FSEventStreamRef? in
            defer { stream = nil }
            return stream
        }
        guard let live else { return }
        FSEventStreamStop(live)
        FSEventStreamInvalidate(live)
        FSEventStreamRelease(live)
        // The stream ran its callbacks on this serial queue, so the box is released after the last of them.
        let owned = self.box
        queue.async { owned.release() }
    }

    deinit {
        stop()
    }
}

/// What the C callback reaches through its `info` pointer.
private final class EventBox {
    let onEvents: @Sendable ([FsEvent]) -> Void

    init(_ onEvents: @escaping @Sendable ([FsEvent]) -> Void) {
        self.onEvents = onEvents
    }
}

/// Reports file changes with FSEvents (no permission of its own: folders the user protected still need their
/// folder prompt). Events arrive on a utility queue, one second after they happen, per file.
struct FsEvents: FileWatcher {
    private static let queue = DispatchQueue(label: "flick.fsevents", qos: .utility)

    func watch(_ paths: [String], onEvents: @escaping @Sendable ([FsEvent]) -> Void) -> FileWatchHandle? {
        let box = Unmanaged.passRetained(EventBox(onEvents))
        var context = FSEventStreamContext(
            version: 0, info: box.toOpaque(), retain: nil, release: nil, copyDescription: nil)
        let callback: FSEventStreamCallback = { _, info, count, rawPaths, rawFlags, _ in
            guard let info else { return }
            let box = Unmanaged<EventBox>.fromOpaque(info).takeUnretainedValue()
            let found = unsafeBitCast(rawPaths, to: NSArray.self)
            let overflow = FSEventStreamEventFlags(
                kFSEventStreamEventFlagMustScanSubDirs | kFSEventStreamEventFlagUserDropped
                    | kFSEventStreamEventFlagKernelDropped)
            var events: [FsEvent] = []
            for at in 0..<count {
                guard let path = found[at] as? String else { continue }
                events.append(FsEvent(path: path, overflow: rawFlags[at] & overflow != 0))
            }
            box.onEvents(events)
        }
        let flags = FSEventStreamCreateFlags(kFSEventStreamCreateFlagFileEvents | kFSEventStreamCreateFlagNoDefer
                | kFSEventStreamCreateFlagUseCFTypes)
        guard
            let stream = FSEventStreamCreate(
                nil, callback, &context, paths as CFArray, FSEventStreamEventId(kFSEventStreamEventIdSinceNow), 1.0,
                flags)
        else {
            box.release()
            return nil
        }
        FSEventStreamSetDispatchQueue(stream, FsEvents.queue)
        guard FSEventStreamStart(stream) else {
            FSEventStreamInvalidate(stream)
            FSEventStreamRelease(stream)
            box.release()
            return nil
        }
        return StreamHandle(stream: stream, box: box, queue: FsEvents.queue)
    }
}
