import Foundation
import CoreServices

public struct FileChange: Sendable {
    public let path: String
    public let isFile, created: Bool
}

// Create the stream off the UI thread, then deliver callbacks and manage its
// lifetime on the main queue. The worker hands the handle over exactly once.
@MainActor
public final class FileEvents {
    private struct StartedStream: @unchecked Sendable {
        let ref: FSEventStreamRef
    }
    private var stream: FSEventStreamRef?
    private let receive: ([FileChange], Bool) -> Void

    public init?(roots: [String], receive: @escaping ([FileChange], Bool) -> Void) async {
        self.receive = receive
        guard !roots.isEmpty else { return nil }
        let started = await Task.detached(priority: .userInitiated) { [self] in
            start(roots)
        }.value
        guard let started else { return nil }
        stream = started.ref
    }

    private nonisolated func start(_ roots: [String]) -> StartedStream? {
        var context = FSEventStreamContext(version: 0, info: Unmanaged.passUnretained(self).toOpaque(),
                                           retain: nil, release: nil, copyDescription: nil)
        // WatchRoot opens every ancestor, including protected folders outside
        // the user's selection. DiskIndex verifies the root identity itself.
        let flags = kFSEventStreamCreateFlagFileEvents
        let callback: FSEventStreamCallback = { _, info, count, raw, flags, _ in
            guard let info else { return }
            let paths = raw.assumingMemoryBound(to: UnsafePointer<CChar>.self)
            var changes = [FileChange]()
            var lost = count > 4000
            for i in 0..<min(count, 4000) {
                let f = Int(flags[i])
                if f & (kFSEventStreamEventFlagMustScanSubDirs | kFSEventStreamEventFlagRootChanged |
                        kFSEventStreamEventFlagUserDropped | kFSEventStreamEventFlagKernelDropped) != 0 { lost = true }
                if f & (kFSEventStreamEventFlagItemCreated | kFSEventStreamEventFlagItemRemoved |
                        kFSEventStreamEventFlagItemRenamed | kFSEventStreamEventFlagItemModified) == 0 { continue }
                changes.append(FileChange(path: String(cString: paths[i]),
                                          isFile: f & kFSEventStreamEventFlagItemIsFile != 0,
                                          created: f & kFSEventStreamEventFlagItemCreated != 0))
            }
            MainActor.assumeIsolated {
                let owner = Unmanaged<FileEvents>.fromOpaque(info).takeUnretainedValue()
                if !changes.isEmpty || lost { owner.receive(changes, lost) }
            }
        }
        guard let created = FSEventStreamCreate(nil, callback, &context, roots as CFArray,
                                                 FSEventStreamEventId(kFSEventStreamEventIdSinceNow),
                                                 1.2, FSEventStreamCreateFlags(flags)) else { return nil }
        FSEventStreamSetDispatchQueue(created, .main)
        guard FSEventStreamStart(created) else {
            FSEventStreamInvalidate(created)
            FSEventStreamRelease(created)
            return nil
        }
        return StartedStream(ref: created)
    }

    public func flushPending() {
        // Waiting synchronously here would block delivery on the main queue.
        if let stream { FSEventStreamFlushAsync(stream) }
    }

    deinit {
        if let stream {
            FSEventStreamStop(stream)
            FSEventStreamInvalidate(stream)
            FSEventStreamRelease(stream)
        }
    }
}

public struct GrowthAlert: Sendable {
    public let path: String
    public let bytes: Int64
}

// Count positive changes to observed file sizes, never charge pre-existing
// file contents to the first change. Keep a bounded, in-memory 10 minute window.
public actor GrowthTracker {
    private var sizes = [String: Int64]()
    private var totals = [String: Int64]()
    private var window: Date
    private let home: String

    public init(home: String = NSHomeDirectory(), now: Date = Date()) {
        self.home = home
        window = now
    }

    public func record(_ changes: [FileChange], threshold: Int64, now: Date = Date()) -> [GrowthAlert] {
        if now.timeIntervalSince(window) >= 600 || sizes.count > 50_000 {
            totals.removeAll()
            sizes.removeAll()
            window = now
        }
        var alerts = [GrowthAlert]()
        for change in changes where change.isFile {
            let path = change.path
            guard path.hasPrefix(home + "/"), !path.hasPrefix(home + "/.Trash/") else { continue }
            var s = stat()
            guard lstat(path, &s) == 0, s.st_mode & S_IFMT == S_IFREG, s.st_flags & UInt32(SF_DATALESS) == 0 else {
                sizes.removeValue(forKey: path)
                continue
            }
            let fresh = change.created && s.st_birthtimespec.tv_sec >= Int(window.timeIntervalSince1970)
            let size = s.st_blocks * 512
            let previous = sizes.updateValue(size, forKey: path) ?? (fresh ? 0 : size)
            guard size > previous else { continue }
            let pieces = path.dropFirst(home.count + 1).split(separator: "/")
            let depth = pieces.first == "Library" ? 3 : 1
            let folder = home + "/" + pieces.prefix(depth).joined(separator: "/")
            totals[folder, default: 0] += size - previous
            if let bytes = totals[folder], bytes >= threshold {
                alerts.append(GrowthAlert(path: folder, bytes: bytes))
                totals[folder] = 0
            }
        }
        return alerts
    }
}
