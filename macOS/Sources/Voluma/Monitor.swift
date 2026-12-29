import SwiftUI
import UserNotifications
import VolumaCore

struct Notice: Identifiable {
    let id = UUID()
    let time = Date()
    let title: String
    let path: String
    let icon: String
}

@MainActor
final class Monitor: ObservableObject {
    @Published var mode = UserDefaults.standard.integer(forKey: "watchMode") {
        didSet {
            UserDefaults.standard.set(mode, forKey: "watchMode")
            configure()
        }
    }
    @Published var limit = UserDefaults.standard.integer(forKey: "limitMB") {
        didSet { UserDefaults.standard.set(limit, forKey: "limitMB") }
    }
    @Published var mutedUntil: Date?
    @Published var events: [Notice] = []
    @Published var volume = Volume()
    @Published var status = ""
    @Published var updateStatus = ""
    @Published var download: URL?
    @Published var checking = false
    private var lastSent = [String: Date]()
    private var stream: FileEvents?
    private var applications = Set<String>()
    private var task: Task<Void, Never>?
    private var notifiedLow = false
    private var token = UUID()
    private var tracker = GrowthTracker()
    private let home = FileManager.default.homeDirectoryForCurrentUser
    static var version: String { Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "开发版" }

    var limitMB: Int { limit > 0 ? limit : 1000 }

    func start() {
        guard task == nil else { return }
        configure()
        task = Task {
            while !Task.isCancelled {
                volume = Volume()
                if mode > 0 {
                    let current = installed()
                    for path in current.subtracting(applications) {
                        alert("发现新应用 · " + (path as NSString).lastPathComponent, path: path, icon: "app.badge")
                    }
                    applications = current
                    if volume.free < 15_000_000_000 && volume.total > 0 {
                        if !notifiedLow { alert("可用空间只剩 \(sizeText(volume.free))", path: home.path, icon: "internaldrive") }
                        notifiedLow = true
                    } else { notifiedLow = false }
                }
                let settings = UserDefaults.standard
                if settings.bool(forKey: "autoUpdate") && Date().timeIntervalSince1970 - settings.double(forKey: "lastCheck") > 86400 {
                    check()
                }
                try? await Task.sleep(nanoseconds: 30_000_000_000)
            }
        }
    }

    private func installed() -> Set<String> {
        let roots = [URL(fileURLWithPath: "/Applications"), home.appendingPathComponent("Applications")]
        return Set(roots.flatMap {
            (try? FileManager.default.contentsOfDirectory(at: $0, includingPropertiesForKeys: nil)) ?? []
        }.filter { $0.pathExtension == "app" }.map(\.path))
    }

    private func configure() {
        stream = nil
        status = ""
        notifiedLow = false
        token = UUID()
        let session = token
        guard mode > 0 else { return }
        applications = installed()
        Task {
            let allowed = (try? await UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound])) == true
            if !allowed && session == token { status = "系统通知未获授权，提醒仍会记录在这里" }
        }
        guard mode == 2 else { return }
        tracker = GrowthTracker()
        Task { [self] in
            let created = await FileEvents(roots: [home.path]) { [weak self] changes, lost in
                guard let self, session == self.token else { return }
                if lost { self.status = "部分文件变化未能记录，增长量可能偏低" }
                Task {
                    let alerts = await self.tracker.record(changes, threshold: Int64(self.limitMB) * 1_000_000)
                    guard session == self.token else { return }
                    for item in alerts {
                        self.alert("空间增长 \(sizeText(item.bytes))", path: item.path, icon: "arrow.up.right")
                    }
                }
            }
            guard session == token else { return }
            stream = created
            if stream == nil { status = "写入监听未能启动，仍会检查新应用和剩余空间" }
        }
    }

    private func alert(_ title: String, path: String, icon: String) {
        let key = icon + path
        let now = Date()
        if let last = lastSent[key], now.timeIntervalSince(last) < 3600 { return }
        lastSent[key] = now
        events.insert(Notice(title: title, path: path, icon: icon), at: 0)
        events = Array(events.prefix(50))
        if let until = mutedUntil, until > now { return }
        let content = UNMutableNotificationContent()
        content.title = title
        content.body = (path as NSString).abbreviatingWithTildeInPath
        UNUserNotificationCenter.current().add(UNNotificationRequest(identifier: UUID().uuidString, content: content, trigger: nil))
    }

    func check() {
        guard !checking else { return }
        checking = true
        download = nil
        updateStatus = "正在检查…"
        UserDefaults.standard.set(Date().timeIntervalSince1970, forKey: "lastCheck")
        Task {
            defer { checking = false }
            do {
                let release = try await Release.latest()
                download = release.newerDMG(than: Self.version)
                updateStatus = download == nil ? "暂未发现新版 Mac 安装包" : "可更新到 \(release.tag_name)"
            } catch {
                updateStatus = "检查失败，请稍后重试"
            }
        }
    }
}
