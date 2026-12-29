import SwiftUI
import VolumaCore

enum SectionID: String, CaseIterable {
    case storage = "空间分析", clean = "垃圾清理", memory = "内存管理", activity = "写入提醒", settings = "设置"
    var symbol: String {
        switch self {
        case .storage: return "rectangle.split.2x1"
        case .clean: return "trash"
        case .memory: return "memorychip"
        case .activity: return "waveform.path.ecg"
        case .settings: return "gearshape"
        }
    }
}

@MainActor
final class Session: ObservableObject {
    @Published var section = SectionID.storage
    @Published var focusSearch = 0
    let library = LibraryModel()
    let clean = CleanModel()
    let apps = Applications()
    let monitor = Monitor()
    private var rest: Task<Void, Never>?

    func appear() {
        rest?.cancel()
        monitor.start()
    }

    func disappear() {
        rest?.cancel()
        rest = Task {
            try? await Task.sleep(nanoseconds: 60_000_000_000)
            if Task.isCancelled { return }
            library.reset()
            if !clean.moving { clean.cancel(); clean.result = nil }
        }
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }
    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        NSApp.activate(ignoringOtherApps: true)
    }
}

@main
struct VolumaApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    @StateObject private var session = Session()

    var body: some Scene {
        Window("Voluma", id: "main") {
            RootView(session: session, apps: session.apps)
                .preferredColorScheme(.dark)
        }
        .windowStyle(.hiddenTitleBar)
        .defaultSize(width: 1130, height: 755)
        .windowResizability(.contentMinSize)
        .commands {
            CommandGroup(replacing: .appSettings) {
                Button("设置…") { session.section = .settings }.keyboardShortcut(",")
            }
            CommandMenu("分析") {
                Button("选择文件夹…") {
                    session.section = .storage
                    session.library.chooseFolder()
                }.keyboardShortcut("o")
                Button(session.section == .clean ? "重新检查清理项" : "刷新当前目录") {
                    if session.section == .clean { session.clean.start() }
                    else { session.section = .storage; session.library.refresh() }
                }.keyboardShortcut("r")
                Button("搜索文件") { session.section = .storage; session.focusSearch += 1 }.keyboardShortcut("f")
                Divider()
                ForEach(Array(SectionID.allCases.prefix(4).enumerated()), id: \.offset) { i, section in
                    Button(section.rawValue) { session.section = section }.keyboardShortcut(KeyEquivalent(Character("\(i + 1)")))
                }
            }
        }

        MenuBarExtra("Voluma", systemImage: "rectangle.split.2x1.fill") {
            BarMenu(session: session, monitor: session.monitor)
        }
    }
}

struct BarMenu: View {
    @ObservedObject var session: Session
    @ObservedObject var monitor: Monitor
    @Environment(\.openWindow) private var open
    var body: some View {
        Text("可用空间  \(sizeText(monitor.volume.free))")
        Text("内存用量  \(memoryText(MemorySample().used))")
        Divider()
        ForEach(SectionID.allCases, id: \.self) { tab in
            Button(tab.rawValue) {
                session.section = tab
                open(id: "main")
                NSApp.activate(ignoringOtherApps: true)
            }
        }
        Divider()
        Button("退出 Voluma") { NSApp.terminate(nil) }.keyboardShortcut("q")
    }
}

struct RootView: View {
    @ObservedObject var session: Session
    @ObservedObject var apps: Applications

    var body: some View {
        HStack(spacing: 0) {
            Sidebar(session: session, monitor: session.monitor)
            Rectangle().fill(Color.edge).frame(width: 1)
            Group {
                switch session.section {
                case .storage: StorageView(model: session.library, session: session)
                case .clean: CleanupView(model: session.clean)
                case .memory: MemoryView(model: apps)
                case .activity: WatchView(monitor: session.monitor)
                case .settings: SettingsView(monitor: session.monitor)
                }
            }
            .padding(.horizontal, 25).padding(.bottom, 19).padding(.top, 24)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        }
        .frame(minWidth: 960, minHeight: 640)
        .background(Color.floor)
        .foregroundStyle(Color(rgb: 0xf0f2f6))
        .tint(Color.action)
        .ignoresSafeArea()
        .onAppear { session.appear() }
        .onDisappear { session.disappear() }
        .alert(item: $apps.request) { request in
            Alert(title: Text(request.title), message: Text(request.force ? "未保存的更改可能会丢失。" : "应用可能会提示你保存正在编辑的文稿。"),
                  primaryButton: .destructive(Text(request.force ? "强制退出" : "退出")) { apps.quit(request) },
                  secondaryButton: .cancel(Text("取消")))
        }
    }
}

struct Sidebar: View {
    @ObservedObject var session: Session
    @ObservedObject var monitor: Monitor
    @State private var hover: SectionID?
    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 10) {
                BrandMark().frame(width: 27, height: 27)
                Text("Voluma").font(.system(size: 22, weight: .semibold, design: .rounded))
            }.padding(.leading, 13).padding(.top, 44).padding(.bottom, 28)
            ForEach(SectionID.allCases.dropLast(), id: \.self) { section in row(section) }
            Spacer()
            if monitor.volume.total > 0 {
                VStack(alignment: .leading, spacing: 10) {
                    Label("本机存储", systemImage: "internaldrive").font(.system(size: 12, weight: .medium))
                    Bar(fraction: monitor.volume.fraction, color: monitor.volume.fraction > 0.92 ? .caution : .blueInk)
                    Text("\(sizeText(monitor.volume.free)) 可用").muted()
                }.padding(13)
            }
            Rule().padding(.horizontal, 12).padding(.vertical, 6)
            row(.settings)
        }.padding(.horizontal, 12).padding(.bottom, 17).frame(width: 182).background(Color.sidebar)
    }
    private func row(_ section: SectionID) -> some View {
        let current = session.section == section
        return Button { session.section = section } label: {
            HStack(spacing: 11) {
                Image(systemName: section.symbol).font(.system(size: 16)).frame(width: 21)
                Text(section.rawValue).font(.system(size: 14, weight: current ? .semibold : .regular))
                Spacer()
                if section == .activity && monitor.mode != 0 {
                    Circle().fill(Color.mintInk).frame(width: 6, height: 6)
                }
                if section == .settings && monitor.download != nil {
                    Circle().fill(Color.blueInk).frame(width: 6, height: 6)
                }
            }.padding(.horizontal, 13).frame(height: 41).contentShape(Rectangle())
                .foregroundStyle(current ? Color.blueInk : Color.white.opacity(0.77))
                .background(current ? Color.action.opacity(0.19) : .white.opacity(hover == section ? 0.055 : 0),
                            in: RoundedRectangle(cornerRadius: 9))
        }.buttonStyle(.plain).onHover { active in hover = active ? section : nil }
    }
}
