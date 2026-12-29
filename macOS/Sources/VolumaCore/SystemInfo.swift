import Foundation
import VolumaSystem

public struct MemorySample: Sendable {
    public let total, used, compressed, wired, swap: Int64
    public let pressure: Int

    public init() {
        let m = v_memory()
        (total, used, compressed) = (Int64(m.total), Int64(m.used), Int64(m.compressed))
        (wired, swap, pressure) = (Int64(m.wired), Int64(m.swap), Int(m.pressure))
    }
}

public struct ProcessInfoRow: Sendable {
    public let pid, parent: pid_t
    public let executable: String
    public let bytes: Int64

    public static func current() -> [ProcessInfoRow] {
        var rows = [ProcessInfoRow]()
        v_processes { pid, parent, path, bytes in
            rows.append(.init(pid: pid, parent: parent, executable: String(cString: path!), bytes: Int64(bytes)))
        }
        return rows
    }

    public static func openFiles() -> [pid_t: Set<String>] {
        var paths = [pid_t: Set<String>]()
        v_open_paths { pid, path in
            if let path, path.pointee == 47 { paths[pid, default: []].insert(String(cString: path)) }
        }
        return paths
    }
}

public struct Volume: Sendable {
    public static let dataURL = URL(fileURLWithPath: "/System/Volumes/Data", isDirectory: true)
    public let total, free: Int64
    public let name: String
    public var used: Int64 { max(total - free, 0) }
    public var fraction: Double { Double(used) / Double(max(1, total)) }

    public init(_ url: URL = FileManager.default.homeDirectoryForCurrentUser) {
        let attrs = try? url.resourceValues(forKeys: [.volumeNameKey, .volumeTotalCapacityKey, .volumeAvailableCapacityKey])
        total = Int64(attrs?.volumeTotalCapacity ?? 0)
        free = Int64(attrs?.volumeAvailableCapacity ?? 0)
        name = attrs?.volumeName ?? url.lastPathComponent
    }
}

extension URL {
    // Foundation may shorten /private/var back to /var. Use the physical path
    // for comparison with lstat, open file paths and FSEvents.
    var physicalURL: URL {
        guard let ptr = realpath(path, nil) else { return self }
        defer { free(ptr) }
        return URL(fileURLWithPath: String(cString: ptr), isDirectory: hasDirectoryPath)
    }
}
