import SwiftUI
import VolumaCore

struct AppMenu: View {
    let app: AppUsage
    @ObservedObject var apps: Applications
    var body: some View {
        ActionPopup(title: "管理 " + app.name, icon: "ellipsis", compact: true, width: 212) {
            Text(app.name).muted().lineLimit(1).padding(.horizontal, 11).padding(.vertical, 5)
            PopupAction(title: "切换到应用", icon: "macwindow") { app.application.activate(options: [.activateAllWindows]) }
            if let url = app.application.bundleURL {
                PopupAction(title: "在访达中显示", icon: "folder") { reveal(url) }
            }
            Rule().padding(.vertical, 4)
            PopupAction(title: "退出…", icon: "power") {
                apps.request = QuitRequest(target: app, force: false)
            }.disabled(!app.canQuit)
            PopupAction(title: "强制退出…", icon: "xmark.octagon", danger: true) {
                apps.request = QuitRequest(target: app, force: true)
            }.disabled(!app.canQuit)
        }
    }
}

struct MemoryView: View {
    @ObservedObject var model: Applications
    @State private var query = ""

    private var pressure: (String, Color) {
        switch model.memory.pressure {
        case 1: return ("正常", .mintInk)
        case 2: return ("偏高", .caution)
        case 4: return ("很高", .red)
        default: return ("未知", .subtle)
        }
    }

    var body: some View {
        VStack(spacing: 18) {
            Header(title: "内存管理") {
                Button { NSWorkspace.shared.open(URL(fileURLWithPath: "/System/Applications/Utilities/Activity Monitor.app")) } label: {
                    Label("活动监视器", systemImage: "waveform.path.ecg")
                }.buttonStyle(ActionStyle())
            }
            let m = model.memory
            HStack(alignment: .top, spacing: 24) {
                VStack(alignment: .leading, spacing: 13) {
                    HStack {
                        Text("已使用内存（估算）").muted(13)
                        Spacer()
                        GroupDot(color: pressure.1)
                        Text("内存压力\(pressure.0)").font(.system(size: 12)).foregroundStyle(pressure.1)
                    }
                    HStack(alignment: .firstTextBaseline, spacing: 8) {
                        Text(memoryText(m.used)).font(.system(size: 31, weight: .semibold, design: .rounded)).monospacedDigit()
                        Text("/  \(memoryText(m.total))").muted(14)
                    }
                    Sparkline(values: model.samples, tint: pressure.1).frame(height: 54).help("最近两分钟的已使用内存，每两秒采样")
                }
                Rectangle().fill(Color.edge).frame(width: 1, height: 133)
                VStack(spacing: 15) {
                    metric("联动内存", m.wired)
                    metric("已压缩", m.compressed)
                    metric("交换空间", m.swap)
                }.frame(width: 201).padding(.vertical, 14)
            }.panel(21)
            HStack {
                Text("运行中的应用").font(.system(size: 15, weight: .semibold))
                Text("\(model.apps.count)").muted()
                Spacer()
                if !model.status.isEmpty { Text(model.status).muted().lineLimit(1) }
                TextField("筛选应用", text: $query).textFieldStyle(.roundedBorder).frame(width: 160)
            }
            let results = model.apps.filter { query.isEmpty || $0.name.localizedCaseInsensitiveContains(query) }
            ScrollView {
                LazyVStack(spacing: 0) {
                    ForEach(results) { app in
                        HStack(spacing: 13) {
                            if let icon = app.application.icon {
                                Image(nsImage: icon).resizable().frame(width: 27, height: 27)
                            }
                            Text(app.name).font(.system(size: 13, weight: .medium)).lineLimit(1)
                            Spacer()
                            Text("\(app.count) 个进程").muted().frame(width: 87, alignment: .trailing)
                            Bar(fraction: Double(app.bytes) / Double(max(model.apps.first?.bytes ?? 1, 1)), color: .blueInk)
                                .frame(width: 112)
                            Text(memoryText(app.bytes)).monospacedDigit().frame(width: 90, alignment: .trailing)
                            AppMenu(app: app, apps: model)
                        }.padding(.horizontal, 16).frame(height: 46)
                        Rule().padding(.leading, 56)
                    }
                }
            }.panel(0)
            .overlay {
                if results.isEmpty { Text(model.apps.isEmpty ? "正在读取应用…" : "没有匹配的应用").muted() }
            }
            Text("每 2 秒刷新。按应用合计可读取的进程内存，可能与活动监视器略有差异。")
                .muted().frame(maxWidth: .infinity, alignment: .leading)
        }
        .task {
            while !Task.isCancelled {
                await model.sample()
                try? await Task.sleep(nanoseconds: 2_000_000_000)
            }
        }
    }

    private func metric(_ key: String, _ bytes: Int64) -> some View {
        HStack {
            Text(key).muted(13)
            Spacer()
            Text(memoryText(bytes)).monospacedDigit().fontWeight(.medium)
        }
    }
}

struct Sparkline: View {
    let values: [Double]
    let tint: Color
    var body: some View {
        Canvas { context, size in
            for i in 0...3 {
                let y = Double(i) * size.height / 3
                var guide = Path()
                guide.move(to: CGPoint(x: 0, y: y))
                guide.addLine(to: CGPoint(x: size.width, y: y))
                context.stroke(guide, with: .color(.edge), lineWidth: 0.7)
            }
            guard !values.isEmpty else { return }
            var line = Path()
            let start = size.width * Double(60 - values.count) / 60
            for (i, v) in values.enumerated() {
                let p = CGPoint(x: start + Double(i) * size.width / 60, y: size.height * (1 - v))
                if i == 0 { line.move(to: p) } else { line.addLine(to: p) }
            }
            line.addLine(to: CGPoint(x: size.width, y: size.height * (1 - (values.last ?? 0))))
            context.stroke(line, with: .color(tint), lineWidth: 1.8)
            line.addLine(to: CGPoint(x: size.width, y: size.height))
            line.addLine(to: CGPoint(x: start, y: size.height))
            line.closeSubpath()
            context.fill(line, with: .linearGradient(Gradient(colors: [tint.opacity(0.42), tint.opacity(0.03)]),
                                                     startPoint: .zero, endPoint: CGPoint(x: 0, y: size.height)))
        }
    }
}
