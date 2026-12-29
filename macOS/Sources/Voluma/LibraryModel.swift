import SwiftUI
import VolumaCore

enum Column: String, CaseIterable {
    case name = "名称", type = "类型", advice = "删除建议", size = "占用空间", files = "文件数", date = "修改时间"
}

@MainActor
final class LibraryModel: ObservableObject {
    @Published var root = Volume.dataURL
    @Published var page: DiskPage?
    @Published var progress: ScanStats?
    @Published var query = "" {
        didSet {
            if oldValue != query {
                selected = nil
                filter = nil
                load(debounce: true)
            }
        }
    }
    @Published var overview = true { didSet { if oldValue != overview { enter(0) } } }
    @Published var largeFiles = false {
        didSet {
            if largeFiles != oldValue { selected = nil; filter = nil; load() }
        }
    }
    var listing: Bool { largeFiles || !query.isEmpty }
    @Published var filter: FileGroup? { didSet { selected = nil; sortRows() } }
    @Published var column = Column.size
    @Published var descending = true
    @Published var rows = [DiskItem]()
    @Published var tiles = [DiskItem]()
    @Published var selected: DiskItem?
    @Published var message: String?
    @Published var live = false
    @Published var searching = false
    @Published private(set) var refreshing = false
    @Published private(set) var lastRefresh: Date?
    @Published var volume = Volume()

    private var folder = 0
    private var index: DiskIndex?
    private var scanTask: Task<Void, Never>?
    private var pageTask: Task<Void, Never>?
    private var updateTask: Task<Void, Never>?
    private var refreshTask: Task<Void, Never>?
    private var watcher: FileEvents?
    private var pending = Set<String>()
    private var lost = false

    var rootName: String {
        if root.path == Volume.dataURL.path { return "本机数据卷" }
        if root.path == NSHomeDirectory() { return "个人文件夹" }
        return root.lastPathComponent
    }

    func chooseFolder() {
        let panel = NSOpenPanel()
        panel.prompt = "扫描"
        panel.message = "选择要分析的文件夹或外接磁盘"
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.allowsMultipleSelection = false
        if panel.runModal() == .OK, let url = panel.url { scan(url) }
    }

    func reset() {
        scanTask?.cancel()
        pageTask?.cancel()
        updateTask?.cancel()
        updateTask = nil
        refreshTask?.cancel()
        refreshTask = nil
        lastRefresh = nil
        refreshing = false
        refreshAfterSearch = false
        watcher = nil
        index = nil
        pending.removeAll()
        lost = false
        live = false
        progress = nil
        page = nil
        selected = nil
        largeFiles = false
        query = ""
        filter = nil
        folder = 0
        searching = false
        message = nil
    }

    func scan(_ url: URL, rebuild: Bool = false) {
        let target = url.path == "/" ? Volume.dataURL : url
        if !rebuild && target.path == root.path && index != nil {
            refresh()
            return
        }
        reset()
        root = target
        volume = Volume(root)
        let tree = DiskIndex(root: root)
        index = tree
        progress = ScanStats()
        // Subscribe before the walk so changes made during it are not lost.
        let roots = [tree.root == Volume.dataURL.path ? "/" : tree.root]
        scanTask = Task(priority: .userInitiated) { [self, tree] in
            let stream = await FileEvents(roots: roots) { [weak self, weak tree] batch, dropped in
                guard let self, let tree, self.index === tree else { return }
                self.lost = self.lost || dropped
                for entry in batch {
                    if self.pending.count >= 4000 { self.lost = true; break }
                    self.pending.insert(entry.path)
                }
                self.flush()
            }
            guard !Task.isCancelled, index === tree else { return }
            watcher = stream
            live = watcher != nil
            do {
                try await tree.scan { [weak self] stats in
                    Task { @MainActor [weak self] in
                        if self?.index === tree && self?.progress != nil { self?.progress = stats }
                    }
                }
                guard !Task.isCancelled else { return }
                progress = nil
                load()
                flush()
            } catch {
                if !Task.isCancelled {
                    reset()
                    message = "无法读取该位置。\(error.localizedDescription)"
                }
            }
        }
    }

    func refresh() {
        guard let tree = index, progress == nil, !refreshing else { return }
        refreshing = true
        watcher?.flushPending()
        let current = folder, grouped = overview
        refreshTask = Task {
            guard !Task.isCancelled, index === tree else { return }
            let changes = pending, dropped = lost
            pending.removeAll()
            lost = false
            await tree.refresh(current, overview: grouped, changes: changes, dropped: dropped)
            guard !Task.isCancelled, index === tree else { return }
            volume = Volume(root)
            refreshing = false
            lastRefresh = Date()
            load()
        }
    }

    func rebuild() {
        guard progress == nil else { return }
        scan(root, rebuild: true)
    }

    private func flush() {
        guard let tree = index, progress == nil, updateTask == nil, !pending.isEmpty || lost else { return }
        updateTask = Task(priority: .utility) {
            try? await Task.sleep(nanoseconds: 650_000_000)
            guard !Task.isCancelled else { return }
            let changes = pending, dropped = lost
            pending.removeAll()
            lost = false
            guard !changes.isEmpty || dropped else { updateTask = nil; return }
            await tree.update(changes, dropped: dropped)
            guard !Task.isCancelled else { return }
            updateTask = nil
            if !searching { load() }
            else { refreshAfterSearch = true }
            flush()
        }
    }

    private var refreshAfterSearch = false

    func enter(_ id: Int) {
        selected = nil
        filter = nil
        folder = id
        largeFiles = false
        query = ""
        load()
    }

    func up() {
        if !query.isEmpty { query = ""; return }
        if largeFiles { largeFiles = false; return }
        if let trail = page?.trail, trail.count > 1 { enter(trail[trail.count - 2].id) }
        else { selected = nil; filter = nil }
    }

    func load(debounce: Bool = false) {
        guard let tree = index, progress == nil else { return }
        pageTask?.cancel()
        searching = true
        pageTask = Task {
            if debounce { try? await Task.sleep(nanoseconds: 160_000_000) }
            guard !Task.isCancelled else { return }
            do {
                let result = try await tree.page(folder, query: query, overview: overview, largeFiles: largeFiles)
                guard !Task.isCancelled else { return }
                page = result
                folder = result.trail.last?.id ?? 0
                if let sel = selected { selected = result.rows.first { $0.id == sel.id } }
                sortRows()
            } catch {
                if Task.isCancelled { return }
                message = error.localizedDescription
            }
            searching = false
            if refreshAfterSearch { refreshAfterSearch = false; load() }
        }
    }

    func sort(by next: Column) {
        descending = next == column ? !descending : next != .name && next != .type && next != .advice
        column = next
        sortRows()
    }

    private func sortRows() {
        let filtered = (page?.rows ?? []).filter { filter == nil || $0.group == filter }
        tiles = Array(filtered.prefix(110).filter { $0.bytes > 0 })
        if column == .size {
            rows = descending ? filtered : Array(filtered.reversed())
            return
        }
        if column == .advice {
            let groups = Dictionary(grouping: filtered, by: \.removalAdvice)
            let order = RemovalAdvice.allCases
            rows = (descending ? Array(order.reversed()) : order).flatMap { groups[$0] ?? [] }
            return
        }
        rows = filtered.sorted {
            let a = descending ? $1 : $0, b = descending ? $0 : $1
            switch column {
            case .name: return a.label.localizedStandardCompare(b.label) == .orderedAscending
            case .type: return a.group.rawValue < b.group.rawValue
            case .size: return a.bytes < b.bytes
            case .advice: return false // Grouped above to evaluate each path once.
            case .files: return a.files < b.files
            case .date: return a.modified < b.modified
            }
        }
    }
}

@MainActor
final class CleanModel: ObservableObject {
    @Published var result: JunkScan?
    @Published var busy = false
    @Published var moving = false
    @Published var selected = Set<String>()
    @Published var summary = ""
    @Published private(set) var scope: String?
    private var task: Task<Void, Never>?
    private var cleaner = Cleaner()
    var groups: [JunkGroup] { result?.groups ?? [] }

    func show(_ path: String?) {
        guard !moving else { return }
        cancel()
        scope = path
        start()
    }
    var available: [JunkGroup] { groups.filter { !$0.busy } }
    var choices: [JunkGroup] { available.filter { selected.contains($0.id) } }
    var selectedBytes: Int64 { choices.reduce(0) { $0 + $1.bytes } }

    private var running: Set<String> {
        Set(NSWorkspace.shared.runningApplications.flatMap { [$0.bundleIdentifier, $0.localizedName].compactMap { $0 } })
    }

    func start(preserve: Bool = false) {
        guard !busy else { return }
        if !preserve { summary = "" }
        selected.removeAll()
        result = nil
        busy = true
        cleaner = Cleaner()
        let active = running, operation = cleaner, path = scope
        let job = Task.detached(priority: .utility) { try operation.scan(running: active, scope: path) }
        task = Task {
            do {
                let scan = try await withTaskCancellationHandler(operation: { try await job.value }, onCancel: { job.cancel() })
                guard !Task.isCancelled else { return }
                result = scan
            } catch {
                guard !Task.isCancelled else { return }
                summary = error.localizedDescription
            }
            busy = false
        }
    }

    func cancel() {
        guard busy && !moving else { return }
        task?.cancel()
        busy = false
        summary = "扫描已停止"
    }

    func move() {
        guard !busy, !choices.isEmpty else { return }
        moving = true
        busy = true
        let active = running, operation = cleaner, plan = choices
        task = Task {
            let report = await Task.detached(priority: .utility) {
                operation.trash(plan, running: active)
            }.value
            summary = "已移至废纸篓 \(report.moved) 项，共 \(sizeText(report.bytes))"
            if report.skipped > 0 { summary += "，跳过 \(report.skipped) 项" }
            moving = false
            busy = false
            start(preserve: true)
        }
    }
}
