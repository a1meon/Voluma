import Foundation
import VolumaSystem

public enum JunkKind: String, Sendable {
    case cache = "应用缓存", temporary = "临时文件", reports = "诊断报告", logs = "日志", build = "Xcode 构建缓存"
    case web = "网页缓存", developer = "开发缓存"
}

public struct JunkUnit: Equatable, Sendable, Identifiable {
    public var id: String { path }
    public let path: String
    public let bytes: Int64
    public let files: Int
    fileprivate let fingerprint: Int
}

public struct JunkGroup: Identifiable, Sendable {
    public var id: String { root.path }
    public let kind: JunkKind
    public let name: String
    public let root: URL
    fileprivate let owner: URL?
    public let units: [JunkUnit]
    public let busy: Bool
    public var bytes: Int64 { units.reduce(0) { $0 + $1.bytes } }
    public var files: Int { units.reduce(0) { $0 + $1.files } }
}

public struct CleanReport: Sendable {
    public var moved = 0, skipped = 0
    public var bytes: Int64 = 0
}

public struct JunkScan: Sendable {
    public var groups: [JunkGroup] = []
    public var denied: Int = 0
    public var trashBytes: Int64?
}

// A plan is composed exclusively of immediate children of the approved roots.
// Never recursively delete anything. Revalidate and ask Finder to trash each unit.
public struct Cleaner: Sendable {
    static let webApps = ["Code", "Cursor", "Slack", "discord", "Figma", "Notion", "Claude", "Codex", "obsidian"]
    static let webParts = ["Cache/Cache_Data", "Code Cache", "GPUCache", "DawnWebGPUCache", "GrShaderCache"]
    static let developmentRoots = [(".cache/pip", "pip"), (".cache/uv", "uv"), (".npm/_cacache", "npm")]
    private let library: URL
    private let temporary: URL?
    private let bin: URL?
    private let cutoff: Int

    public init() {
        let fm = FileManager.default
        let home = fm.homeDirectoryForCurrentUser
        let temp = fm.temporaryDirectory.physicalURL
        self.init(library: home.appendingPathComponent("Library"),
                  temporary: temp.path.hasPrefix("/private/var/folders/") && temp.lastPathComponent == "T" ? temp : nil,
                  bin: home.appendingPathComponent(".Trash"))
    }

    init(library: URL, temporary: URL? = nil, bin: URL? = nil, now: Date = Date()) {
        self.library = library
        self.temporary = temporary
        self.bin = bin
        cutoff = Int(now.timeIntervalSince1970) - 7 * 86400
    }

    private func safeDirectory(_ url: URL) -> Bool {
        errno = 0
        var s = stat(), path = ""
        for component in url.path.split(separator: "/") {
            if component == ".." || component == "." { return false }
            path += "/" + component
            guard lstat(path, &s) == 0, s.st_mode & S_IFMT == S_IFDIR,
                  s.st_flags & UInt32(SF_DATALESS) == 0 else { return false }
        }
        return !path.isEmpty && s.st_uid == getuid()
    }

    private func measure(_ url: URL) -> JunkUnit? {
        var first = stat()
        guard lstat(url.path, &first) == 0 else { return nil }
        var hasher = Hasher(), files = 0, bytes: Int64 = 0
        let limit = cutoff
        func include(_ s: stat) -> Bool {
            let regular = s.st_mode & S_IFMT == S_IFREG
            guard s.st_uid == getuid(), s.st_dev == first.st_dev,
                  (regular ? s.st_nlink == 1 : s.st_mode & S_IFMT == S_IFDIR),
                  s.st_flags & UInt32(SF_DATALESS | UF_IMMUTABLE | SF_IMMUTABLE) == 0,
                  max(s.st_mtimespec.tv_sec, s.st_birthtimespec.tv_sec) < limit else { return false }
            hasher.combine(s.st_dev)
            hasher.combine(s.st_ino)
            hasher.combine(s.st_ctimespec.tv_sec)
            hasher.combine(s.st_ctimespec.tv_nsec)
            hasher.combine(s.st_size)
            if regular { bytes += s.st_blocks * 512; files += 1 }
            return true
        }
        if first.st_mode & S_IFMT == S_IFDIR {
            guard max(first.st_mtimespec.tv_sec, first.st_birthtimespec.tv_sec) < cutoff else { return nil }
            let result = v_walk(url.path) { event, _, _, name, info in
                if Task.isCancelled { return -2 }
                if Int(event) == V_END { return 0 }
                guard Int(event) == V_DIRECTORY || Int(event) == V_FILE,
                      let info, include(info.pointee) else { return -2 }
                hasher.combine(String(cString: name!))
                return 0
            }
            if result != 0 { return nil }
        } else if !include(first) { return nil }
        guard bytes > 0 else { return nil }
        return JunkUnit(path: url.path, bytes: bytes, files: files, fingerprint: hasher.finalize())
    }

    private func isBusy(_ root: URL, running: Set<String>, paths: [String]) -> Bool {
        let key = root.lastPathComponent.lowercased()
        if running.contains(where: { $0.lowercased() == key }) { return true }
        let exact = root.path, prefix = exact + "/"
        return paths.contains { $0 == exact || $0.hasPrefix(prefix) }
    }

    public func scan(running: Set<String>, scope: String? = nil) throws -> JunkScan {
        try scan(running: running, open: ProcessInfoRow.openFiles().values.flatMap { $0 }, scope: scope)
    }

    func scan(running: Set<String>, open: [String], scope: String? = nil) throws -> JunkScan {
        var result = JunkScan()
        func overlaps(_ root: URL) -> Bool {
            guard let scope else { return true }
            let path = root.path
            return path == scope || path.hasPrefix(scope + "/") || scope.hasPrefix(path + "/")
        }
        func list(_ root: URL) -> [URL] {
            guard overlaps(root) else { return [] }
            guard safeDirectory(root) else {
                if errno == EACCES || errno == EPERM { result.denied += 1 }
                return []
            }
            do { return try FileManager.default.contentsOfDirectory(at: root, includingPropertiesForKeys: nil) }
            catch { result.denied += 1; return [] }
        }
        func collect(_ root: URL, _ kind: JunkKind, name: String? = nil, owner: URL? = nil) throws {
            var units = [JunkUnit]()
            for child in list(root) {
                try Task.checkCancellation()
                // Never offer siblings or a larger unit enclosing the selection.
                if let scope, child.path != scope && !child.path.hasPrefix(scope + "/") { continue }
                if child.lastPathComponent.hasPrefix(".") { continue }
                if kind == .logs && !["log","gz","old"].contains(child.pathExtension.lowercased()) { continue }
                if kind == .reports && !["ips","crash","diag","hang","spin"].contains(child.pathExtension.lowercased()) { continue }
                if let unit = measure(child) { units.append(unit) }
            }
            if units.isEmpty { return }
            let busy = (kind == .cache || kind == .web || kind == .developer)
                && isBusy(owner ?? root, running: running, paths: open)
                || (kind == .build && running.contains("com.apple.dt.Xcode"))
            if !busy { units.removeAll { isBusy(URL(fileURLWithPath: $0.path), running: [], paths: open) } }
            if !units.isEmpty {
                result.groups.append(JunkGroup(kind: kind, name: name ?? kind.rawValue, root: root, owner: owner,
                                               units: units.sorted { $0.bytes > $1.bytes }, busy: busy))
            }
        }

        if let temporary { try collect(temporary, .temporary) }
        try collect(library.appendingPathComponent("Logs/DiagnosticReports"), .reports)
        try collect(library.appendingPathComponent("Logs"), .logs)
        try collect(library.appendingPathComponent("Developer/Xcode/DerivedData"), .build)
        for root in list(library.appendingPathComponent("Caches")) where !root.lastPathComponent.hasPrefix(".") {
            try collect(root, .cache, name: root.lastPathComponent)
        }
        // Only dedicated cache directories, never the app profile, Cookies,
        // IndexedDB, Local Storage or AI model stores.
        let support = library.appendingPathComponent("Application Support")
        for app in Self.webApps {
            let profile = support.appendingPathComponent(app)
            guard overlaps(profile) else { continue }
            let data = profile.appendingPathComponent("Cache/Cache_Data")
            guard safeDirectory(data) else { continue }
            for part in Self.webParts {
                try collect(profile.appendingPathComponent(part), .web, name: app + " · " + part, owner: profile)
            }
        }
        let home = library.deletingLastPathComponent()
        if library.lastPathComponent == "Library" {
            for (path, name) in Self.developmentRoots {
                try collect(home.appendingPathComponent(path), .developer, name: name)
            }
        }
        if scope == nil, let bin, safeDirectory(bin) {
            var bytes: Int64 = 0
            let status = v_walk(bin.path) { event, _, _, _, info in
                if Task.isCancelled || Int(event) == V_ERROR { return -2 }
                if Int(event) == V_FILE, let s = info?.pointee { bytes += s.st_blocks * 512 }
                return 0
            }
            if status == 0 { result.trashBytes = bytes }
        }
        try Task.checkCancellation()
        result.groups.sort { $0.bytes > $1.bytes }
        return result
    }

    public func trash(_ selected: [JunkGroup], running: Set<String>) -> CleanReport {
        execute(selected, running: running, open: ProcessInfoRow.openFiles().values.flatMap { $0 }) { url in
            try FileManager.default.trashItem(at: url, resultingItemURL: nil)
        }
    }

    func execute(_ selected: [JunkGroup], running: Set<String>, open: [String],
                 move: (URL) throws -> Void) -> CleanReport {
        var result = CleanReport()
        for group in selected {
            let root = group.root
            if group.busy || ([.cache, .web, .developer].contains(group.kind)
                && isBusy(group.owner ?? root, running: running, paths: open))
                || (group.kind == .build && running.contains("com.apple.dt.Xcode")) {
                result.skipped += group.units.count
                continue
            }
            for unit in group.units {
                let url = URL(fileURLWithPath: unit.path)
                guard !Task.isCancelled,
                      url.deletingLastPathComponent().path == root.path,
                      !isBusy(url, running: [], paths: open),
                      safeDirectory(root), measure(url) == unit, safeDirectory(root) else {
                    result.skipped += 1
                    continue
                }
                do {
                    try move(url)
                    result.moved += 1
                    result.bytes += unit.bytes
                } catch { result.skipped += 1 }
            }
        }
        return result
    }
}
