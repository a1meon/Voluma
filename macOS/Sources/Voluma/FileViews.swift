import SwiftUI
import VolumaCore

private extension RemovalAdvice {
    var tint: Color {
        switch self {
        case .installer: return .mintInk
        case .cache: return .blueInk
        case .system: return Color(rgb: 0xff8d85)
        case .personal, .cloud, .trash: return .caution
        case .uninstall, .managed, .tools: return Color(rgb: 0xbfafff)
        case .container, .denied: return .subtle
        }
    }

    var symbol: String {
        switch self {
        case .installer: return "checkmark.circle"
        case .cache: return "sparkles"
        case .personal, .trash: return "questionmark.circle"
        case .container: return "folder"
        case .uninstall: return "app"
        case .managed, .tools: return "switch.2"
        case .cloud: return "icloud"
        case .system, .denied: return "lock"
        }
    }
}

private struct AdviceLabel: View {
    let advice: RemovalAdvice
    var body: some View {
        HStack(spacing: 5) {
            Image(systemName: advice.symbol).font(.system(size: 11.5)).frame(width: 15)
            Text(advice.rawValue).font(.system(size: 12.5, weight: .medium))
        }
        .foregroundStyle(advice.tint).lineLimit(1).help(advice.detail)
        .accessibilityElement(children: .combine)
        .accessibilityLabel("删除建议，" + advice.rawValue)
    }
}

struct TreeMap: View {
    @ObservedObject var model: LibraryModel
    @State private var hovered: Int?

    var body: some View {
        GeometryReader { proxy in
            let weights = model.tiles.map(\.bytes)
            let other = max(0, model.rows.reduce(0) { $0 + $1.bytes } - weights.reduce(0, +))
            let rects = BlockLayout.rectangles(weights: other == 0 ? weights : weights + [other], size: proxy.size)
            ZStack(alignment: .topLeading) {
                ForEach(Array(rects.enumerated()), id: \.offset) { i, rect in
                    if rect.width > 3 && rect.height > 3 {
                        if i < model.tiles.count {
                            let item = model.tiles[i]
                            tile(item.label, item.bytes, item.group.color, item.id, rect)
                                .help("\(item.name) · \(sizeText(item.bytes))\n\(shortPath(item.path))\n\(item.removalAdvice.rawValue) · \(item.removalAdvice.detail)")
                                .fileActions(item, model: model)
                                .offset(x: rect.minX + 1.5, y: rect.minY + 1.5)
                        } else {
                            tile("其他项目", other, .subtle, -1, rect).help("其余项目，见下方列表")
                                .offset(x: rect.minX + 1.5, y: rect.minY + 1.5)
                        }
                    }
                }
            }
            .frame(width: proxy.size.width, height: proxy.size.height, alignment: .topLeading).clipped()
        }
    }

    private func tile(_ title: String, _ bytes: Int64, _ color: Color, _ id: Int, _ rect: CGRect) -> some View {
        let strong = hovered == id || model.selected?.id == id
        let large = rect.width > 155 && rect.height > 92
        let corner = min(7.0, rect.width / 5, rect.height / 5)
        let pad = large ? 13.0 : 7.0
        return ZStack(alignment: .topLeading) {
            RoundedRectangle(cornerRadius: corner)
                .fill(LinearGradient(colors: [color.opacity(strong ? 0.98 : 0.77), color.opacity(strong ? 0.69 : 0.48)],
                                     startPoint: .topLeading, endPoint: .bottomTrailing))
            if rect.width > 48 && rect.height > 24 {
                VStack(alignment: .leading, spacing: large ? 6 : 3) {
                    Text(title).font(.system(size: large ? 15 : 12, weight: .semibold))
                    if rect.width > 61 && rect.height > 47 {
                        Text(sizeText(bytes)).font(.system(size: large ? 14 : 11, design: .rounded))
                            .foregroundStyle(Color.white.opacity(0.85))
                    }
                }.lineLimit(1).padding(.horizontal, pad).padding(.top, large ? pad : 5)
            }
        }
        .frame(width: rect.width - 3, height: rect.height - 3, alignment: .topLeading).clipped()
        .overlay(RoundedRectangle(cornerRadius: corner).strokeBorder(.white.opacity(strong ? 0.95 : 0.12), lineWidth: strong ? 1.6 : 0.7))
        .contentShape(Rectangle())
        .onHover { hover in hovered = hover ? id : nil }
    }
}

private extension View {
    func fileActions(_ item: DiskItem, model: LibraryModel) -> some View {
        contentShape(Rectangle())
            .onTapGesture(count: 2) {
                if item.isDirectory { model.enter(item.id) } else { reveal(item.url) }
            }
            .onTapGesture { model.selected = item }
            .contextMenu {
                if item.isDirectory {
                    Button("展开") { model.enter(item.id) }.disabled(item.denied)
                }
                Button("在访达中显示") { reveal(item.url) }
                Button("打开") { NSWorkspace.shared.open(item.url) }
                Divider()
                Button("复制路径") { copy(item.path) }
                Button("复制名称") { copy(item.name) }
                Button("显示详细信息") { model.selected = item }
            }
    }
}

struct FileList: View {
    @ObservedObject var model: LibraryModel
    @State private var hovered: Int?

    var body: some View {
        GeometryReader { geo in
            let width = geo.size.width
            let parentSize = max(1, model.page?.trail.last?.bytes ?? 1)
            VStack(spacing: 0) {
                HStack(spacing: 11) {
                    head(.name).frame(maxWidth: .infinity, alignment: .leading)
                    if width > 650 { head(.type).frame(width: 89, alignment: .leading) }
                    head(.advice).frame(width: 94, alignment: .leading)
                    head(.size).frame(width: 86, alignment: .trailing)
                    if width > 560 && !model.listing { Text("占比").frame(width: 92, alignment: .leading) }
                    if width > 800 && !model.listing { head(.files).frame(width: 70, alignment: .trailing) }
                    if width > 740 || (width > 525 && model.listing) { head(.date).frame(width: 101, alignment: .trailing) }
                }.font(.system(size: 11.5, weight: .medium)).foregroundStyle(Color.subtle)
                    .padding(.horizontal, 14).frame(height: 33).background(Color.white.opacity(0.03))
                Rule()
                ScrollViewReader { proxy in
                    ScrollView {
                        LazyVStack(spacing: 0) {
                            ForEach(model.rows) { item in
                                line(item, width, parentSize).id(item.id)
                            }
                        }
                    }
                    .onChange(of: model.selected?.id) { id in
                        if let id { proxy.scrollTo(id) }
                    }.id("\(model.page?.trail.last?.id ?? 0)/\(model.query)/\(model.largeFiles)/\(model.filter?.rawValue ?? "")")
                }
            }
            .frame(width: geo.size.width, height: geo.size.height, alignment: .top)
            .background(Color.sidebar, in: RoundedRectangle(cornerRadius: 10))
            .clipShape(RoundedRectangle(cornerRadius: 10))
            .overlay(RoundedRectangle(cornerRadius: 10).strokeBorder(Color.edge))
        }
    }

    private func head(_ column: Column) -> some View {
        Button { model.sort(by: column) } label: {
            HStack(spacing: 4) {
                Text(column.rawValue)
                if model.column == column { Image(systemName: model.descending ? "arrow.down" : "arrow.up").font(.system(size: 10)) }
            }
        }.buttonStyle(.plain)
    }

    private func line(_ item: DiskItem, _ width: CGFloat, _ parentSize: Int64) -> some View {
        let on = model.selected?.id == item.id
        let fraction = Double(item.bytes) / Double(parentSize)
        return HStack(spacing: 11) {
            HStack(spacing: 9) {
                Image(systemName: item.denied ? "lock.fill" : item.isDirectory ? "folder.fill" : "doc.fill")
                    .foregroundStyle(item.group.color).frame(width: 16)
                VStack(alignment: .leading, spacing: 3) {
                    Text(item.label).font(.system(size: 13, weight: .medium)).truncationMode(.middle)
                    if model.listing {
                        Text(shortPath(item.path)).muted(11).truncationMode(.middle)
                    }
                }
            }.frame(maxWidth: .infinity, alignment: .leading)
            if width > 650 {
                HStack(spacing: 6) {
                    GroupDot(color: item.group.color)
                    Text(item.group.rawValue).muted(12)
                }.frame(width: 89, alignment: .leading)
            }
            AdviceLabel(advice: item.removalAdvice).frame(width: 94, alignment: .leading)
            Text(item.denied ? "无权限" : sizeText(item.bytes)).monospacedDigit().frame(width: 86, alignment: .trailing)
            if width > 560 && !model.listing {
                HStack(spacing: 3) {
                    Bar(fraction: fraction, color: item.group.color)
                    Text(String(format: "%.1f%%", 100 * fraction)).muted(11).monospacedDigit().frame(width: 45, alignment: .trailing)
                }.frame(width: 92)
            }
            if width > 800 && !model.listing {
                Text(item.isDirectory ? item.files.formatted() : "—").muted(12).frame(width: 70, alignment: .trailing)
            }
            if width > 740 || (width > 525 && model.listing) {
                Text(Date(timeIntervalSince1970: Double(item.modified)), format: .dateTime.year().month(.twoDigits).day(.twoDigits))
                    .muted(11.5).frame(width: 101, alignment: .trailing)
            }
        }.lineLimit(1).padding(.horizontal, 14).frame(height: !model.listing ? 35 : 49)
            .background(on ? Color.action.opacity(0.26) : Color.white.opacity(hovered == item.id ? 0.06 : 0))
            .onHover { active in hovered = active ? item.id : nil }
            .help("\(item.path)\n\(item.removalAdvice.detail)").fileActions(item, model: model)
    }
}

struct Inspector: View {
    let item: DiskItem
    @ObservedObject var apps: Applications
    @ObservedObject var model: LibraryModel
    let inspectCleanup: () -> Void
    @State private var holders = [AppUsage]()
    @State private var copied = false

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                HStack {
                    Image(nsImage: NSWorkspace.shared.icon(forFile: item.path)).resizable().frame(width: 35, height: 35)
                    Spacer()
                    Button { model.selected = nil } label: { Image(systemName: "xmark.circle.fill").foregroundStyle(Color.subtle) }
                        .buttonStyle(.plain).help("关闭详情")
                }
                Text(item.name).font(.headline).lineLimit(3).truncationMode(.middle).textSelection(.enabled)
                Text(sizeText(item.bytes)).font(.system(size: 24, weight: .medium, design: .rounded))
                let advice = item.removalAdvice
                VStack(alignment: .leading, spacing: 8) {
                    AdviceLabel(advice: advice)
                    Text(advice.detail).font(.system(size: 12)).lineSpacing(3).fixedSize(horizontal: false, vertical: true)
                        .foregroundStyle(Color.white.opacity(0.79))
                    if advice == .cache {
                        Button("检查可清理项", action: inspectCleanup).buttonStyle(ActionStyle(primary: true, compact: true))
                    }
                }
                .padding(11).frame(maxWidth: .infinity, alignment: .leading)
                .background(advice.tint.opacity(0.09), in: RoundedRectangle(cornerRadius: 9))
                Text(shortPath(item.path)).muted(11.5).textSelection(.enabled).lineLimit(6).truncationMode(.middle)
                Rule()
                LabeledContent("分类", value: item.group.rawValue)
                if item.isDirectory { LabeledContent("文件数", value: item.files.formatted()) }
                Rule()
                if item.denied {
                    Button("访问权限设置") { openPrivacy() }
                } else if item.isDirectory {
                    Button { model.enter(item.id) } label: { Text("展开").frame(maxWidth: .infinity) }
                        .buttonStyle(ActionStyle(primary: true, compact: true))
                }
                Button { reveal(item.url) } label: { Text("在访达中显示").frame(maxWidth: .infinity) }
                    .buttonStyle(ActionStyle(compact: true))
                Button { copy(item.path); copied = true } label: { Text(copied ? "已复制" : "复制路径").frame(maxWidth: .infinity) }
                    .buttonStyle(ActionStyle(compact: true))
                if !holders.isEmpty {
                    Rule()
                    Text("正在使用").muted()
                    ForEach(holders) { app in
                        HStack {
                            Text(app.name).lineLimit(1)
                            Spacer()
                            AppMenu(app: app, apps: apps)
                        }
                    }
                    if !apps.status.isEmpty { Text(apps.status).muted(11) }
                }
            }.padding(15).font(.system(size: 12))
        }.panel(0).task(id: apps.status) {
            try? await Task.sleep(nanoseconds: 260_000_000)
            if !Task.isCancelled { holders = await apps.holders(of: item.url) }
        }
    }
}
