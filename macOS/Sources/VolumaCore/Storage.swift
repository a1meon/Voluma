import Foundation
import VolumaSystem

public enum FileGroup: String, CaseIterable, Sendable {
    case apps = "应用程序", appData = "应用数据", developer = "开发与 AI"
    case media = "影音图片", games = "游戏", files = "用户文件", system = "系统"

    public static func classify(_ path: String) -> Self {
        let name = (path as NSString).lastPathComponent.lowercased()
        let lower = path.lowercased()
        let ext = (name as NSString).pathExtension
        if lower.contains("/steamapps") || lower.contains("/steam/") || ["steam","games","epic games"].contains(name) { return .games }
        if lower.contains("/developer/") || [".codex", ".claude", ".claude-cage", ".gemini", ".cache", ".cargo",
            ".gradle", ".rustup", ".npm", ".ollama", ".lmstudio", ".venv", ".build", ".swiftpm", ".vscode",
            "developer", "deriveddata", "node_modules", "xcode.app", "huggingface", "coresimulator", "homebrew",
            "docker", "com.docker.docker"].contains(name)
            || ["swift","rs","go","py","cs","js","ts","cpp","safetensors","gguf","onnx","ckpt","pt","pth","mlmodel","mlpackage","xcodeproj","xcarchive"].contains(ext) { return .developer }
        if ext == "app" || lower == "/applications" || lower.hasPrefix("/applications/") { return .apps }
        if lower == "/library" { return .system }
        if ["movies","pictures","music"].contains(name) || ["mp4","mov","mkv","avi","mxf","m4v","webm","mp3","flac","wav","m4a","aiff","heic","jpg","jpeg","png","webp","psd","raw","dng","photoslibrary","fcpbundle"].contains(ext) { return .media }
        if lower.contains("/library/") || name == "library" {
            if lower.hasPrefix("/system/") || lower.hasPrefix("/library/") { return .system }
            return .appData
        }
        if ["/private", "/usr", "/system", "/cores", "/.spotlight-v100"].contains(where: { lower == $0 || lower.hasPrefix($0 + "/") }) { return .system }
        return .files
    }
}

public struct DiskItem: Identifiable, Sendable {
    public let id: Int
    public let path: String
    public let name: String
    public let group: FileGroup
    public let bytes, modified: Int64
    public let files: Int
    public let isDirectory, denied: Bool
    public var url: URL { URL(fileURLWithPath: path, isDirectory: isDirectory) }
    public var label: String {
        switch name {
        case "Downloads": return "下载"
        case "Documents": return "文稿"
        case "Desktop": return "桌面"
        case "Movies": return "影片"
        case "Music": return "音乐"
        case "Pictures": return "图片"
        case "Applications": return "应用程序"
        case "Caches": return "缓存"
        case "Application Support": return "应用支持"
        case "Library": return "资源库"
        case "Containers": return "应用容器"
        case "Group Containers": return "共享容器"
        case ".Trash": return "废纸篓"
        default: return name.hasSuffix(".app") ? String(name.dropLast(4)) : name
        }
    }
}

public struct ScanStats: Sendable {
    public var objects = 0, skipped = 0
    public var bytes: Int64 = 0
    public var current = ""
    public init() {}
}

public struct DiskPage: Sendable {
    public let rows: [DiskItem]
    public let trail: [DiskItem]
    public let total: Int
    public let stats: ScanStats
    public let needsRefresh: Bool
}

struct DirectoryEntry: Sendable {
    let name: String
    let directory: Bool
    let inode: ino_t
    let modified, bytes: Int64
    let linked: Bool

    init(_ name: String, directory: Bool, inode: ino_t, modified: Int64, bytes: Int64, linked: Bool) {
        self.name = name
        self.directory = directory
        self.inode = inode
        self.modified = modified
        self.bytes = max(0, bytes)
        self.linked = linked
    }

    init(_ name: String, stat s: stat) {
        let dir = s.st_mode & S_IFMT == S_IFDIR
        self.init(name, directory: dir, inode: s.st_ino, modified: Int64(s.st_mtimespec.tv_sec),
                  bytes: dir ? 0 : s.st_blocks * 512, linked: !dir && s.st_nlink > 1)
    }
}

// Each job belongs to exactly one reader. Only the index actor merges completed
// jobs, after concurrentPerform returns. Readers never mutate the shared tree.
final class DirectoryRead: @unchecked Sendable {
    let path: String
    let id: Int
    let inode: ino_t
    private(set) var entries = [DirectoryEntry]()
    private(set) var skipped: UInt32 = 0
    private(set) var error: Int32 = 0

    init(path: String, id: Int, inode: ino_t) {
        self.path = path
        self.id = id
        self.inode = inode
    }

    func read(device: dev_t, bulk: Bool = true) {
        entries.removeAll(keepingCapacity: true)
        error = v_directory(path, device, inode, bulk, &skipped) { name, dir, inode, modified, bytes, linked in
            guard let name else { return false }
            self.entries.append(DirectoryEntry(String(cString: name), directory: dir, inode: inode,
                                               modified: modified, bytes: bytes, linked: linked))
            return true
        }
        if bulk && error == ENOTSUP { read(device: device, bulk: false) }
    }

    static func run(_ jobs: [DirectoryRead], device: dev_t, workers: Int) {
        let count = min(workers, jobs.count)
        if count == 1 { jobs.forEach { $0.read(device: device) }; return }
        DispatchQueue.concurrentPerform(iterations: count) { start in
            for i in stride(from: start, to: jobs.count, by: count) {
                jobs[i].read(device: device)
            }
        }
    }
}

// Only the actor touches the index. Paths are reconstructed on demand, so deep
// node_modules trees do not store the same path prefixes millions of times.
public actor DiskIndex {
    private struct Node {
        var name: String
        var bytes, modified: Int64
        var parent, next: Int32
        var first: Int32 = -1
        var files: Int32 // -1 for a regular file
        var denied = false
        var linked = false
        var isDir: Bool { files >= 0 }
    }
    private var nodes: [Node] = []
    private var hardLinks = Set<ino_t>()
    private var stats = ScanStats()
    private var device: dev_t = 0
    private var rootInode: ino_t = 0
    private var stale = false
    public nonisolated let root: String
    private let home: String = FileManager.default.homeDirectoryForCurrentUser.path
    private let homeName = FileManager.default.homeDirectoryForCurrentUser.lastPathComponent
    public init(root: URL) {
        self.root = root.physicalURL.path
    }

    public func scan(progress: @escaping @Sendable (ScanStats) -> Void = { _ in }) throws {
        nodes.removeAll()
        hardLinks.removeAll()
        stats = ScanStats()
        stale = false
        try walk(root, parent: -1, progress: progress)
        guard !nodes.isEmpty else { throw CocoaError(.fileReadNoPermission) }
        stats.bytes = nodes[0].bytes
    }

    private func append(_ entry: DirectoryEntry, parent: Int) -> Int {
        var bytes = entry.bytes
        if entry.linked && !hardLinks.insert(entry.inode).inserted { bytes = 0 }
        let id = nodes.count
        let next = parent >= 0 ? nodes[parent].first : -1
        nodes.append(Node(name: entry.name, bytes: bytes, modified: entry.modified,
                          parent: Int32(parent), next: next, files: entry.directory ? 0 : -1, linked: entry.linked))
        if parent >= 0 { nodes[parent].first = Int32(id) }
        stats.objects += 1
        stats.bytes += bytes
        return id
    }

    private func walk(_ path: String, parent: Int, progress: @escaping @Sendable (ScanStats) -> Void) throws {
        try Task.checkCancellation()
        var rootStat = stat()
        guard lstat(path, &rootStat) == 0 else {
            throw NSError(domain: NSPOSIXErrorDomain, code: Int(errno), userInfo: [NSFilePathErrorKey: path])
        }
        guard rootStat.st_mode & S_IFMT == S_IFDIR, rootStat.st_flags & UInt32(SF_DATALESS) == 0 else {
            throw CocoaError(.fileReadNoPermission)
        }
        if parent < 0 { device = rootStat.st_dev; rootInode = rootStat.st_ino }
        guard rootStat.st_dev == device else { return }

        let workers = min(8, max(1, ProcessInfo.processInfo.activeProcessorCount))
        let name = path == "/" ? "/" : (path as NSString).lastPathComponent
        let start = append(DirectoryEntry(name, stat: rootStat), parent: parent)
        var pending = [DirectoryRead(path: path, id: start, inode: rootStat.st_ino)]
        var lastUpdate = ProcessInfo.processInfo.systemUptime
        while !pending.isEmpty {
            try Task.checkCancellation()
            // Bounded LIFO batches keep path storage small even for very deep trees.
            let jobs = Array(pending.suffix(workers * 8))
            pending.removeLast(jobs.count)
            DirectoryRead.run(jobs, device: device, workers: workers)
            for job in jobs {
                stats.skipped += Int(job.skipped)
                if job.error != 0 {
                    if job.id == 0 {
                        throw NSError(domain: NSPOSIXErrorDomain, code: Int(job.error), userInfo: [NSFilePathErrorKey: path])
                    }
                    stats.skipped += 1
                    nodes[job.id].denied = true
                }
                guard nodes.count + job.entries.count < Int(Int32.max) else { throw CocoaError(.fileReadTooLarge) }
                for entry in job.entries {
                    let i = append(entry, parent: job.id)
                    if entry.directory {
                        let prefix = job.path == "/" ? "/" : job.path + "/"
                        pending.append(DirectoryRead(path: prefix + entry.name, id: i, inode: entry.inode))
                    }
                }
            }
            let time = ProcessInfo.processInfo.systemUptime
            if time - lastUpdate > 0.14 {
                lastUpdate = time
                stats.current = jobs.last?.path ?? path
                progress(stats)
            }
        }
        // Parents are allocated before their children. One reverse pass sums
        // every subtree, including incremental walks attached to an existing node.
        for i in (start..<nodes.count).reversed() {
            let p = Int(nodes[i].parent)
            if p < 0 { continue }
            let bytes = nodes[i].bytes, files = nodes[i].files
            nodes[p].bytes += bytes
            nodes[p].files += files < 0 ? 1 : files
        }
    }

    private func path(_ id: Int) -> String {
        if id == 0 { return root }
        var parts: [String] = []
        var cursor = id
        while cursor > 0 {
            parts.append(nodes[cursor].name)
            cursor = Int(nodes[cursor].parent)
        }
        let suffix = "/" + parts.reversed().joined(separator: "/")
        if root == "/" { return suffix }
        if root == Volume.dataURL.path {
            // Only show the short path where a firmlink actually exists.
            let first = parts.last ?? ""
            if ["Applications","Library","Users","private","opt"].contains(first) || suffix.hasPrefix("/usr/local/") { return suffix }
        }
        return root + suffix
    }

    private func item(_ id: Int) -> DiskItem {
        let n = nodes[id], full = path(id)
        return DiskItem(id: id, path: full, name: n.name, group: FileGroup.classify(full),
                        bytes: n.bytes, modified: n.modified, files: Int(max(0, n.files)),
                        isDirectory: n.isDir, denied: n.denied)
    }

    private func expandedInOverview(_ id: Int) -> Bool {
        let name = nodes[id].name
        guard name == "Users" || name == "Library" || name == "Applications" || name == homeName else { return false }
        return ["/Users", home, home + "/Library", "/Applications"].contains(path(id))
    }

    private func children(_ id: Int, flatten: Bool) -> [Int] {
        var ids: [Int] = []
        var i = Int(nodes[id].first)
        while i >= 0 {
            let n = nodes[i]
            if flatten && n.first >= 0 && expandedInOverview(i) {
                ids += children(i, flatten: true)
            } else { ids.append(i) }
            i = Int(n.next)
        }
        return ids
    }

    public func page(_ directory: Int = 0, query: String = "", overview: Bool = true,
                     largeFiles: Bool = false) throws -> DiskPage {
        guard !nodes.isEmpty else { throw CocoaError(.fileNoSuchFile) }
        var id = directory
        if id < 0 || id >= nodes.count || !nodes[id].isDir || nodes[id].name.isEmpty { id = 0 }
        var trail = [DiskItem]()
        var cursor = id
        while cursor >= 0 {
            trail.append(item(cursor))
            cursor = Int(nodes[cursor].parent)
        }
        let q = query.trimmingCharacters(in: .whitespacesAndNewlines).replacingOccurrences(of: "\\", with: "/")
        var ids = q.isEmpty && !largeFiles ? children(id, flatten: overview && id == 0)
            : try matches(q, largeFiles: largeFiles)
        let count = ids.count
        ids.sort { nodes[$0].bytes > nodes[$1].bytes }
        let limit = q.isEmpty && !largeFiles ? 10000 : 1000
        return DiskPage(rows: ids.prefix(limit).map(item), trail: trail.reversed(), total: count, stats: stats, needsRefresh: stale)
    }

    private func matches(_ q: String, largeFiles: Bool) throws -> [Int] {
        let usePath = q.contains("/")
        let glob = q.contains("*") || q.contains("?")
        let pattern = usePath && glob && !q.hasPrefix("/") ? "*" + q : q
        let leaf = q.split(separator: "/", omittingEmptySubsequences: false).last.map(String.init) ?? ""
        var ids = [Int]()
        try pattern.withCString { ptr in
            try leaf.withCString { end in
                for i in nodes.indices.dropFirst() {
                    if i % 4096 == 0 { try Task.checkCancellation() }
                    if largeFiles && (nodes[i].isDir || nodes[i].bytes < 100_000_000) { continue }
                    if nodes[i].name.isEmpty { continue }
                    if !leaf.isEmpty {
                        let hit = nodes[i].name.withCString { name in
                            glob ? fnmatch(end, name, FNM_CASEFOLD) == 0 : strcasestr(name, end) != nil
                        }
                        if !hit { continue }
                    }
                    if usePath {
                        let hit = path(i).withCString { name in
                            glob ? fnmatch(ptr, name, FNM_CASEFOLD) == 0 : strcasestr(name, ptr) != nil
                        }
                        if !hit { continue }
                    }
                    ids.append(i)
                }
            }
        }
        return ids
    }

    private func sameRoot() -> Bool {
        var rootStat = stat()
        return lstat(root, &rootStat) == 0 && rootStat.st_dev == device && rootStat.st_ino == rootInode
            && rootStat.st_mode & S_IFMT == S_IFDIR && rootStat.st_flags & UInt32(SF_DATALESS) == 0
    }

    // Manual refresh drains pending changes anywhere in this index and checks
    // the listings that make up the visible page. Keep all other subtrees intact.
    public func refresh(_ directory: Int, overview: Bool, changes: Set<String>, dropped: Bool = false) {
        guard !nodes.isEmpty, sameRoot() else { stale = true; return }
        if !changes.isEmpty || dropped { update(changes, dropped: dropped) }
        guard nodes.indices.contains(directory), nodes[directory].isDir, !nodes[directory].name.isEmpty else { return }
        var pending = [directory]
        var delta = Set<String>()
        while let id = pending.popLast() {
            if Task.isCancelled { return }
            let location = path(id)
            var s = stat()
            guard lstat(location, &s) == 0, s.st_mode & S_IFMT == S_IFDIR, s.st_dev == device,
                  s.st_flags & UInt32(SF_DATALESS) == 0 else {
                if id == 0 { stale = true } else { delta.insert(location) }
                continue
            }
            let listing = DirectoryRead(path: location, id: id, inode: s.st_ino)
            listing.read(device: device)
            // An incomplete listing is never proof that an indexed child disappeared.
            guard listing.error == 0 && listing.skipped == 0 else { stale = true; continue }
            nodes[id].modified = Int64(s.st_mtimespec.tv_sec)
            var old = [String: Int]()
            var cursor = Int(nodes[id].first)
            while cursor >= 0 {
                old[nodes[cursor].name] = cursor
                cursor = Int(nodes[cursor].next)
            }
            let prefix = location == "/" ? "/" : location + "/"
            for entry in listing.entries {
                guard let child = old.removeValue(forKey: entry.name) else {
                    delta.insert(prefix + entry.name)
                    continue
                }
                let existing = nodes[child]
                if entry.directory != existing.isDir || entry.modified != existing.modified ||
                    (!entry.directory && !existing.linked && entry.bytes != existing.bytes) {
                    delta.insert(prefix + entry.name)
                }
                if overview && directory == 0 && entry.directory && existing.isDir && expandedInOverview(child) {
                    pending.append(child)
                }
            }
            for name in old.keys { delta.insert(prefix + name) }
        }
        if !delta.isEmpty { update(delta) }
    }

    // FSEvents is advisory. Lost events, ambiguous links and oversized batches
    // leave a visible refresh request instead of forcing a costly recursive scan.
    public func update(_ paths: Set<String>, dropped: Bool = false) {
        guard !nodes.isEmpty else { return }
        guard sameRoot() else { stale = true; return }
        if dropped || paths.count > 4000 { stale = true }
        for changed in paths.prefix(4000).sorted() {
            if Task.isCancelled { return }
            let relative: String
            if changed == root { continue }
            if root == "/" { relative = changed }
            else if changed.hasPrefix(root + "/") { relative = String(changed.dropFirst(root.count)) }
            else if root == Volume.dataURL.path { relative = changed }
            else { continue }
            let components = relative.split(separator: "/")
            var parent = 0
            var path = root == "/" ? "" : root
            for (offset, component) in components.enumerated() {
                if component == "." || component == ".." { break }
                path += "/" + component
                var child = Int(nodes[parent].first), prev = -1
                while child >= 0 && nodes[child].name != component {
                    prev = child
                    child = Int(nodes[child].next)
                }
                var s = stat()
                let exists = lstat(path, &s) == 0
                if !exists && errno != ENOENT {
                    // Notifications also cover inaccessible directories that were never indexed.
                    if child >= 0 && !nodes[child].denied { stale = true }
                    break
                }
                let dir = s.st_mode & S_IFMT == S_IFDIR
                let valid = exists && s.st_dev == device && s.st_flags & UInt32(SF_DATALESS) == 0
                    && (dir || s.st_mode & S_IFMT == S_IFREG)
                if child >= 0 && (!valid || dir != nodes[child].isDir) {
                    let old = nodes[child]
                    if prev < 0 { nodes[parent].first = old.next }
                    else { nodes[prev].next = old.next }
                    propagate(parent, bytes: -old.bytes, files: -(old.isDir ? old.files : 1))
                    invalidate(child)
                    child = -1
                }
                if !valid { break }
                if child < 0 {
                    if dir {
                        let bytes = nodes[parent].bytes, files = nodes[parent].files
                        do { try walk(path, parent: parent, progress: { _ in }) }
                        catch { stale = true }
                        propagate(Int(nodes[parent].parent), bytes: nodes[parent].bytes - bytes,
                                  files: nodes[parent].files - files)
                    } else {
                        let i = append(DirectoryEntry(String(component), stat: s), parent: parent)
                        propagate(parent, bytes: nodes[i].bytes, files: 1)
                    }
                    break
                }
                if offset == components.count - 1 {
                    nodes[child].modified = Int64(s.st_mtimespec.tv_sec)
                    if !dir {
                        if nodes[child].linked || s.st_nlink > 1 { stale = true; break }
                        let delta = s.st_blocks * 512 - nodes[child].bytes
                        nodes[child].bytes += delta
                        propagate(parent, bytes: delta, files: 0)
                    }
                }
                if !dir || nodes[child].denied { break }
                parent = child
            }
        }
        stats.bytes = nodes[0].bytes
    }

    private func propagate(_ id: Int, bytes: Int64, files: Int32) {
        var i = id
        while i >= 0 {
            nodes[i].bytes += bytes
            nodes[i].files += files
            i = Int(nodes[i].parent)
        }
    }

    private func invalidate(_ id: Int) {
        if nodes[id].linked { stale = true }
        var child = Int(nodes[id].first)
        while child >= 0 {
            invalidate(child)
            child = Int(nodes[child].next)
        }
        nodes[id].name = ""
        stats.objects -= 1
    }
}
