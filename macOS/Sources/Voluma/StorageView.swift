import SwiftUI
import VolumaCore

struct StorageView: View {
    @ObservedObject var model: LibraryModel
    @ObservedObject var session: Session
    @FocusState private var focus: Bool
    @State private var confirmRebuild = false

    var body: some View {
        VStack(spacing: 14) {
            Header(title: "空间分析") {
                if model.page != nil {
                    search
                    Button { model.largeFiles.toggle() } label: {
                        Label("大文件", systemImage: "doc.text.magnifyingglass")
                    }.buttonStyle(ActionStyle(primary: model.largeFiles)).fixedSize()
                        .help("按占用空间列出索引中至少 100 MB 的文件")
                    LocationPopup(model: model, confirmRebuild: $confirmRebuild)
                    SquareButton(system: "arrow.clockwise", title: "刷新当前目录并同步变化 ⌘R") { model.refresh() }
                        .disabled(model.refreshing)
                } else if model.progress == nil {
                    Button { model.chooseFolder() } label: {
                        Label("选择文件夹", systemImage: "folder.badge.plus")
                    }.buttonStyle(ActionStyle())
                }
            }
            if let progress = model.progress {
                scanProgress(progress)
            } else if let page = model.page {
                breadcrumbs(page)
                HStack(alignment: .top, spacing: 15) {
                    VStack(spacing: 12) {
                        if !model.listing {
                            legend(page)
                        }
                        if model.rows.isEmpty {
                            EmptyMessage(icon: "magnifyingglass", title: model.searching ? "查找中…" : "没有匹配的项目",
                                         hint: model.largeFiles ? "只显示磁盘占用至少 100 MB 的文件。" :
                                            model.query.isEmpty ? "检查目录权限，或更改分类筛选。" : "试试文件名、*.mp4 或 文件夹/名称。")
                        } else {
                            GeometryReader { geo in
                                VStack(spacing: 14) {
                                    if !model.listing && !model.tiles.isEmpty {
                                        TreeMap(model: model)
                                            .frame(height: max(160, geo.size.height * 0.49))
                                    }
                                    FileList(model: model)
                                }
                            }
                        }
                    }.frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
                    if let item = model.selected {
                        Inspector(item: item, apps: session.apps, model: model) {
                            session.clean.show(item.path)
                            session.section = .clean
                        }
                        .frame(width: 238).id(item.id)
                    }
                }
                status(page)
            } else {
                Overview(model: model, monitor: session.monitor)
            }
        }
        .alert("完整重扫“\(model.rootName)”？", isPresented: $confirmRebuild) {
            Button("取消", role: .cancel) {}
            Button("完整重扫") { model.rebuild() }
        } message: {
            Text("将清空当前索引并重新遍历所选位置。日常同步变化使用 ⌘R 即可。")
        }
        .onChange(of: session.focusSearch) { _ in
            if model.page != nil { focus = true }
            else if model.progress == nil { model.chooseFolder() }
        }
        .onExitCommand {
            if !model.query.isEmpty { model.query = "" }
            else if model.selected != nil { model.selected = nil }
            else { model.up() }
        }
        .onDrop(of: [.fileURL], isTargeted: nil) { providers in
            guard let provider = providers.first else { return false }
            _ = provider.loadObject(ofClass: URL.self) { url, _ in
                guard let url, url.isFileURL else { return }
                DispatchQueue.main.async {
                    var directory: ObjCBool = false
                    if FileManager.default.fileExists(atPath: url.path, isDirectory: &directory) {
                        model.scan(directory.boolValue ? url : url.deletingLastPathComponent())
                    }
                }
            }
            return true
        }
    }

    private var search: some View {
        HStack(spacing: 8) {
            Image(systemName: "magnifyingglass").foregroundStyle(Color.subtle)
            TextField("搜索索引  ·  *.mp4 或路径", text: $model.query)
                .textFieldStyle(.plain).focused($focus)
            if model.query.isEmpty { Text("⌘F").muted(11) }
            else {
                Button { model.query = "" } label: { Image(systemName: "xmark.circle.fill") }.buttonStyle(.plain)
            }
        }.padding(.horizontal, 11).frame(minWidth: 195, maxWidth: 360).frame(height: 35)
            .background(Color.surface, in: RoundedRectangle(cornerRadius: 9))
            .overlay(RoundedRectangle(cornerRadius: 9).stroke(focus ? Color.action : .edge))
    }

    private func scanProgress(_ progress: ScanStats) -> some View {
        VStack(spacing: 20) {
            Spacer()
            ProgressView().controlSize(.large)
            Text("正在分析\(model.rootName)").font(.title2.weight(.semibold))
            Text("\(sizeText(progress.bytes))   ·   \(progress.objects.formatted()) 个项目")
                .font(.system(size: 19, design: .rounded)).monospacedDigit().foregroundStyle(Color.blueInk)
            Text(shortPath(progress.current)).muted().lineLimit(1).truncationMode(.middle).frame(maxWidth: 530)
            Button("停止扫描") { model.reset() }.buttonStyle(ActionStyle()).padding(.top, 10)
            Spacer()
        }.frame(maxWidth: .infinity)
    }

    private func breadcrumbs(_ page: DiskPage) -> some View {
        HStack(spacing: 9) {
            Button { model.up() } label: {
                Image(systemName: "chevron.left").frame(width: 22, height: 25)
            }.buttonStyle(.plain).disabled(page.trail.count <= 1 && model.filter == nil && !model.listing).help("返回上一级")
            if !model.listing {
                Button(model.rootName) { model.enter(0) }.buttonStyle(.plain).foregroundStyle(Color.blueInk)
                if page.trail.count > 4 {
                    ActionPopup(title: "上级目录", icon: "ellipsis", compact: true) {
                        ScrollView {
                            VStack(spacing: 3) {
                                ForEach(page.trail.dropFirst().dropLast(2)) { item in
                                    PopupAction(title: item.label, icon: "folder") { model.enter(item.id) }.help(item.path)
                                }
                            }
                        }.frame(height: min(315, CGFloat(page.trail.count - 3) * 39))
                    }
                }
                ForEach(page.trail.dropFirst().suffix(page.trail.count > 4 ? 2 : 3)) { item in
                    Image(systemName: "chevron.right").muted(10)
                    Button(item.label) { model.enter(item.id) }.buttonStyle(.plain).lineLimit(1).help(item.path)
                }
                Spacer(minLength: 4)
                if page.trail.count == 1 {
                    ChoiceStrip(label: "视图", selection: $model.overview, options: [
                        (true, "分类概览", "square.grid.2x2"), (false, "原始目录", "folder")
                    ]).frame(width: 254)
                }
                if let folder = page.trail.last {
                    Text(sizeText(folder.bytes)).font(.headline).monospacedDigit().padding(.leading, 6)
                }
            } else {
                Text(model.largeFiles ? "大文件 ≥ 100 MB" : "搜索结果").font(.headline)
                Text("\(page.total.formatted()) 项 · \(model.rootName)").muted()
                Spacer()
                Button("返回目录") { model.query = ""; model.largeFiles = false }.buttonStyle(.plain).foregroundStyle(Color.blueInk)
            }
        }.frame(height: 42)
    }

    private func legend(_ page: DiskPage) -> some View {
        let byType = Dictionary(grouping: page.rows, by: \.group).mapValues { $0.reduce(0) { $0 + $1.bytes } }
        return ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 15) {
                Button("全部") { model.filter = nil }.buttonStyle(.plain)
                    .foregroundStyle(model.filter == nil ? Color.blueInk : Color.subtle)
                ForEach(byType.keys.sorted { (byType[$0] ?? 0) > (byType[$1] ?? 0) }, id: \.self) { group in
                    Button { model.filter = model.filter == group ? nil : group } label: {
                        HStack(spacing: 6) {
                            GroupDot(color: group.color)
                            Text(group.rawValue)
                            if byType.count <= 4 && model.selected == nil { Text(sizeText(byType[group] ?? 0)).muted(11) }
                        }.opacity(model.filter == nil || model.filter == group ? 1 : 0.45)
                    }.buttonStyle(.plain).help("\(group.rawValue) · \(sizeText(byType[group] ?? 0))")
                }
            }.font(.system(size: 12))
        }.frame(height: 20)
    }

    private func status(_ page: DiskPage) -> some View {
        HStack(spacing: 7) {
            if model.refreshing {
                ProgressView().controlSize(.small)
                Text("正在同步变化")
            } else if page.needsRefresh {
                Button("部分变化未同步 · 完整重扫…") { confirmRebuild = true }.foregroundStyle(Color.caution).buttonStyle(.plain)
            } else {
                Circle().fill(model.live ? Color.mintInk : Color.subtle).frame(width: 6, height: 6)
                Text(model.live ? "实时更新" : "扫描快照")
            }
            Text("·  \(page.stats.objects.formatted()) 个索引项")
            if page.stats.skipped > 0 {
                Button("跳过 \(page.stats.skipped.formatted()) 项") { openPrivacy() }
                    .buttonStyle(.plain).foregroundStyle(Color.caution)
                    .help("部分项目无法访问或已消失。点按打开完全磁盘访问权限设置。")
            }
            Spacer()
            if let date = model.lastRefresh, !model.refreshing {
                Text("上次刷新 \(date, format: .dateTime.hour().minute().second())")
            }
            if page.total > page.rows.count {
                Text("仅列出最大的 \(page.rows.count) 项")
            } else {
                Text("\(model.rows.count.formatted()) 项")
            }
            if model.searching { ProgressView().controlSize(.small) }
        }.muted(11.5).frame(height: 19)
    }
}

struct Overview: View {
    @ObservedObject var model: LibraryModel
    @ObservedObject var monitor: Monitor
    private let fm = FileManager.default
    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            let volume = monitor.volume
            HStack(spacing: 30) {
                VolumeDial(fraction: volume.fraction)
                    .frame(minWidth: 190, idealWidth: 220, maxWidth: 244, minHeight: 188, maxHeight: 222)
                VStack(alignment: .leading, spacing: 13) {
                    Label(volume.name, systemImage: "internaldrive").font(.system(size: 15, weight: .medium))
                    HStack(alignment: .firstTextBaseline, spacing: 10) {
                        Text(sizeText(volume.free)).font(.system(size: 39, weight: .semibold, design: .rounded)).monospacedDigit()
                        Text("可用").muted(14)
                    }
                    Text("已用 \(sizeText(volume.used))    /    总容量 \(sizeText(volume.total))").muted(13)
                    Button { model.scan(Volume.dataURL) } label: {
                        Label("扫描本机数据卷", systemImage: "magnifyingglass")
                    }.buttonStyle(ActionStyle(primary: true)).padding(.top, 9)
                }
                Spacer(minLength: 0)
            }.padding(.horizontal, 17).frame(maxWidth: .infinity).panel(19)
            Text("快速扫描").font(.system(size: 15, weight: .semibold)).padding(.top, 3)
            VStack(spacing: 0) {
                location("个人文件夹", "homekit", fm.homeDirectoryForCurrentUser, .blueInk)
                Rule().padding(.leading, 65)
                location("应用程序", "square.grid.2x2", URL(fileURLWithPath: "/Applications"), Color(rgb: 0xbda4ff))
                Rule().padding(.leading, 65)
                location("下载", "arrow.down.circle", fm.homeDirectoryForCurrentUser.appendingPathComponent("Downloads"), .mintInk)
            }.panel(0)
            if let message = model.message {
                HStack {
                    Text(message).foregroundStyle(Color.caution).lineLimit(2)
                    Button("权限设置") { openPrivacy() }.buttonStyle(.plain).foregroundStyle(Color.blueInk)
                }
            }
            Spacer(minLength: 0)
            HStack(spacing: 7) {
                Image(systemName: "lock")
                Text("扫描只读取本机文件信息。也可以把文件夹拖入窗口。")
                Spacer()
                Button("访问权限") { openPrivacy() }.buttonStyle(.plain)
            }.muted(12)
        }
    }

    private func location(_ title: String, _ symbol: String, _ url: URL, _ color: Color) -> some View {
        Button { model.scan(url) } label: {
            HStack(spacing: 14) {
                Image(systemName: symbol).font(.system(size: 17)).foregroundStyle(color)
                    .frame(width: 34, height: 34).background(color.opacity(0.11), in: RoundedRectangle(cornerRadius: 9))
                Text(title).font(.system(size: 14, weight: .medium)).frame(width: 102, alignment: .leading)
                Text(url.path).muted(12).lineLimit(1).truncationMode(.middle)
                Spacer()
                Image(systemName: "chevron.right").muted()
            }.padding(.horizontal, 18).frame(minHeight: 51, idealHeight: 62, maxHeight: 70).contentShape(Rectangle())
        }.buttonStyle(.plain)
    }
}

struct VolumeDial: View {
    let fraction: Double
    var body: some View {
        ZStack {
            Canvas { ctx, size in
                let radius = min(size.width, size.height) * 0.46
                let center = CGPoint(x: size.width * 0.5, y: size.height * 0.55)
                for i in 0...89 {
                    let t = Double(i) / 89
                    let angle = Angle.degrees(140 + 260 * t).radians
                    let color = Color(red: 0.20 + t * 0.18, green: 0.47 + t * 0.30, blue: 0.99)
                    let unit = CGPoint(x: cos(angle), y: sin(angle))
                    var tick = Path()
                    tick.move(to: CGPoint(x: center.x + unit.x * (radius - 16), y: center.y + unit.y * (radius - 16)))
                    tick.addLine(to: CGPoint(x: center.x + unit.x * radius, y: center.y + unit.y * radius))
                    ctx.stroke(tick, with: .color(t < fraction ? color : Color.white.opacity(0.13)),
                               style: StrokeStyle(lineWidth: 2.8, lineCap: .round))
                }
            }
            VStack(spacing: 4) {
                Text("\(Int(fraction * 100))%").font(.system(size: 33, weight: .semibold, design: .rounded))
                Text("已使用").muted(12)
            }.offset(y: 9)
        }
    }
}
