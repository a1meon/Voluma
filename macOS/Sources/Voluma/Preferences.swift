import SwiftUI
import VolumaCore
import ServiceManagement

struct WatchView: View {
    @ObservedObject var monitor: Monitor
    var body: some View {
        VStack(spacing: 18) {
            Header(title: "写入提醒") {
                if monitor.mode > 0 {
                    let muted = (monitor.mutedUntil ?? .distantPast) > Date()
                    Button(muted ? "恢复通知" : "静音 1 小时") {
                        monitor.mutedUntil = muted ? nil : Date().addingTimeInterval(3600)
                    }.buttonStyle(ActionStyle())
                }
            }
            VStack(alignment: .leading, spacing: 17) {
                HStack {
                    Text("提醒范围").fontWeight(.medium)
                    Spacer()
                    ChoiceStrip(label: "提醒范围", selection: $monitor.mode, options: [
                        (0, "关闭", nil), (1, "新应用", nil), (2, "新应用与大量写入", nil)
                    ]).frame(width: 374)
                }
                if monitor.mode == 2 {
                    HStack {
                        Text("10 分钟内的增长量").fontWeight(.medium)
                        Spacer()
                        ChoiceStrip(label: "阈值", selection: Binding(get: { monitor.limitMB }, set: { monitor.limit = $0 }),
                                    options: [(200, "200 MB", nil), (1000, "1 GB", nil), (5000, "5 GB", nil), (10000, "10 GB", nil)])
                            .frame(width: 374)
                    }
                }
                Rule()
                Text("开启后每 30 秒检查应用程序目录，并在可用空间低于 15 GB 时提醒。大量写入按个人文件夹内观察到的磁盘占用增长估算，同一位置每小时最多通知一次。")
                    .muted(12).lineSpacing(4).fixedSize(horizontal: false, vertical: true)
                if !monitor.status.isEmpty { Text(monitor.status).foregroundStyle(Color.caution) }
            }.panel(21)
            HStack {
                Text("本次运行记录").font(.headline)
                Spacer()
                if !monitor.events.isEmpty {
                    Button("清除记录") { monitor.events.removeAll() }.buttonStyle(.plain).foregroundStyle(Color.blueInk)
                }
            }
            if monitor.events.isEmpty {
                EmptyMessage(icon: monitor.mode > 0 ? "bell" : "bell.slash", title: monitor.mode > 0 ? "暂时没有提醒" : "写入提醒已关闭",
                             hint: "提醒只记录已发生的变化，不会阻止写入或移动文件。")
            } else {
                ScrollView {
                    LazyVStack(spacing: 0) {
                        ForEach(monitor.events) { note in
                            HStack(spacing: 13) {
                                Image(systemName: note.icon).foregroundStyle(Color.blueInk)
                                VStack(alignment: .leading, spacing: 4) {
                                    Text(note.title)
                                    Text(shortPath(note.path)).muted().lineLimit(1).truncationMode(.middle)
                                }
                                Spacer()
                                Text(note.time, style: .time).muted()
                                Button("定位") { reveal(URL(fileURLWithPath: note.path)) }.buttonStyle(ActionStyle(compact: true))
                            }.padding(14)
                            Rule()
                        }
                    }
                }.panel(0)
            }
        }
    }
}

struct SettingsView: View {
    @ObservedObject var monitor: Monitor
    @AppStorage("autoUpdate") private var autoUpdate = false
    @State private var startup = SMAppService.mainApp.status == .enabled
    @State private var warning = ""

    var body: some View {
        VStack(spacing: 16) {
            Header(title: "设置") { }
            ScrollView {
                VStack(alignment: .leading, spacing: 20) {
                    Text("通用").font(.headline)
                    VStack(spacing: 17) {
                        HStack {
                            VStack(alignment: .leading, spacing: 6) {
                                Text("登录时启动")
                                Text("关闭窗口后仍可从菜单栏打开，按 ⌘Q 完全退出。").muted()
                            }
                            Spacer()
                            Toggle("登录时启动", isOn: Binding(get: { startup }, set: { value in
                                Task {
                                    do {
                                        if value { try SMAppService.mainApp.register() }
                                        else { try await SMAppService.mainApp.unregister() }
                                        warning = SMAppService.mainApp.status == .requiresApproval ? "请在“系统设置 → 通用 → 登录项”中允许 Voluma。" : ""
                                    } catch { warning = "无法更改登录项。请将 Voluma 移入应用程序文件夹后重试。" }
                                    startup = SMAppService.mainApp.status == .enabled
                                }
                            })).labelsHidden().toggleStyle(.switch)
                        }
                        if !warning.isEmpty { Text(warning).foregroundStyle(Color.caution) }
                        Rule()
                        HStack {
                            VStack(alignment: .leading, spacing: 6) {
                                Text("完全磁盘访问权限")
                                Text("可选。未授权时，扫描会跳过受保护的位置。").muted()
                            }
                            Spacer()
                            Button("打开系统设置") { openPrivacy() }.buttonStyle(ActionStyle(compact: true))
                        }
                    }.panel()
                    Text("版本与更新").font(.headline)
                    VStack(spacing: 16) {
                        HStack(spacing: 14) {
                            BrandMark().frame(width: 37, height: 37)
                            VStack(alignment: .leading, spacing: 5) {
                                Text("Voluma \(Monitor.version)").font(.headline)
                                Text(monitor.updateStatus.isEmpty ? "macOS 版" : monitor.updateStatus).muted()
                            }
                            Spacer()
                            if let url = monitor.download {
                                Button("下载 DMG") { NSWorkspace.shared.open(url) }.buttonStyle(ActionStyle(primary: true, compact: true))
                            }
                            Button("检查更新") { monitor.check() }.buttonStyle(ActionStyle(compact: true)).disabled(monitor.checking)
                        }
                        Rule()
                        HStack {
                            Text("每天自动检查更新")
                            Spacer()
                            Toggle("每天自动检查更新", isOn: $autoUpdate).toggleStyle(.switch).labelsHidden()
                        }
                    }.panel()
                    Text("文件索引和提醒记录保存在本机内存中。检查更新时会访问 GitHub，不会上传扫描结果。").muted()
                    Link("查看 GitHub 项目 ↗", destination: URL(string: "https://github.com/a1meon/Voluma")!)
                        .foregroundStyle(Color.blueInk)
                }.padding(2)
            }
        }
    }
}
