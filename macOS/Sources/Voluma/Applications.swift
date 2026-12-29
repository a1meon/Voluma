import AppKit
import VolumaCore
import SwiftUI

struct AppUsage: Identifiable {
    let application: NSRunningApplication
    let name: String
    let bytes: Int64
    let count: Int
    var id: pid_t { application.processIdentifier }
    var canQuit: Bool {
        application.activationPolicy == .regular && id != getpid() && id > 1 &&
        !["com.apple.finder", "com.apple.dock", "com.apple.loginwindow", "com.apple.systemuiserver"].contains(application.bundleIdentifier ?? "")
    }
}

struct QuitRequest: Identifiable {
    let target: AppUsage
    let force: Bool
    var id: pid_t { target.id }
    var title: String { (force ? "强制退出" : "退出") + "“\(target.name)”？" }
}

@MainActor
final class Applications: ObservableObject {
    @Published var memory = MemorySample()
    @Published var samples: [Double] = []
    @Published var apps: [AppUsage] = []
    @Published var request: QuitRequest?
    @Published var status = ""
    private var sampling = false

    private static func frontApps() -> [NSRunningApplication] {
        NSWorkspace.shared.runningApplications.filter { $0.activationPolicy == .regular && !$0.isTerminated && $0.processIdentifier > 1 }
    }

    private static func grouped(_ processes: [ProcessInfoRow], apps: [NSRunningApplication],
                                matching: Set<pid_t>? = nil) -> [AppUsage] {
        var byPID: [pid_t: ProcessInfoRow] = [:]
        for p in processes { byPID[p.pid] = p }
        let leaders = Set(apps.map(\.processIdentifier))
        var totals = [pid_t: (bytes: Int64, count: Int)]()
        var matched = Set<pid_t>()
        for p in processes {
            var pid = p.pid
            for _ in 0..<24 {
                if leaders.contains(pid) { break }
                guard let next = byPID[pid]?.parent, next != pid, next > 1 else { break }
                pid = next
            }
            if !leaders.contains(pid) { continue }
            let old = totals[pid] ?? (0, 0)
            totals[pid] = (old.0 + p.bytes, old.1 + 1)
            if matching?.contains(p.pid) == true { matched.insert(pid) }
        }
        return apps.compactMap { app in
            let pid = app.processIdentifier
            guard let values = totals[pid], matching == nil || matched.contains(pid) else { return nil }
            return AppUsage(application: app, name: app.localizedName ?? "PID \(pid)",
                            bytes: values.bytes, count: values.count)
        }.sorted { $0.bytes > $1.bytes }
    }

    func sample() async {
        guard !sampling else { return }
        sampling = true
        defer { sampling = false }
        let (m, processes) = await Task.detached(priority: .utility) { (MemorySample(), ProcessInfoRow.current()) }.value
        memory = m
        samples = Array((samples + [Double(m.used) / Double(max(1, m.total))]).suffix(60))
        apps = Self.grouped(processes, apps: Self.frontApps())
    }

    func holders(of url: URL) async -> [AppUsage] {
        let path = url.path
        let (processes, matching) = await Task.detached(priority: .utility) {
            let all = ProcessInfoRow.current()
            let prefix = path + "/"
            var matched = Set(all.filter { $0.executable.hasPrefix(prefix) || $0.executable == path }.map(\.pid))
            for (pid, paths) in ProcessInfoRow.openFiles() {
                if paths.contains(where: { $0 == path || $0.hasPrefix(prefix) }) { matched.insert(pid) }
            }
            return (all, matched)
        }.value
        return Self.grouped(processes, apps: Self.frontApps(), matching: matching)
    }

    func quit(_ request: QuitRequest) {
        let app = request.target.application
        guard request.target.canQuit, !app.isTerminated,
              let active = NSRunningApplication(processIdentifier: request.target.id),
              active == app, active.launchDate == app.launchDate else {
            status = "应用已退出或已重新启动，未执行操作"
            return
        }
        let ok = request.force ? app.forceTerminate() : app.terminate()
        status = ok ? "已向 \(request.target.name) 发送退出请求" : "无法退出 \(request.target.name)"
        Task {
            try? await Task.sleep(nanoseconds: 700_000_000)
            await sample()
        }
    }
}
