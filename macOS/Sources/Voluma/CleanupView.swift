import SwiftUI
import VolumaCore

struct CleanupView: View {
    @ObservedObject var model: CleanModel
    @State private var confirming = false
    @State private var expanded = Set<String>()

    var body: some View {
        VStack(spacing: 16) {
            Header(title: "垃圾清理") {
                if model.busy {
                    if !model.moving { Button("停止扫描") { model.cancel() }.buttonStyle(ActionStyle()) }
                } else {
                    Button { expanded = []; model.start() } label: {
                        Label(model.result == nil ? "开始扫描" : "重新扫描", systemImage: "arrow.clockwise")
                    }.buttonStyle(ActionStyle())
                }
            }
            if let scope = model.scope {
                HStack {
                    Image(systemName: "folder").foregroundStyle(Color.blueInk)
                    Text("仅显示  " + shortPath(scope)).lineLimit(1).truncationMode(.middle).help(scope)
                    Spacer()
                    Button("查看全部") { model.show(nil) }.buttonStyle(ActionStyle(compact: true)).disabled(model.moving)
                }
            }
            HStack(spacing: 15) {
                if model.busy { ProgressView().controlSize(.regular) }
                VStack(alignment: .leading, spacing: 8) {
                    if model.busy {
                        Text(model.moving ? "正在核验并移至废纸篓…" : "正在查找旧缓存和临时文件…").font(.headline)
                    } else if model.result != nil {
                        HStack(alignment: .firstTextBaseline, spacing: 9) {
                            Text(sizeText(model.selectedBytes)).font(.system(size: 27, weight: .semibold, design: .rounded))
                            Text("已选 \(model.selected.count) 组").muted(13)
                        }
                    } else {
                        Text("检查旧缓存和临时文件").font(.headline)
                    }
                    Text("仅列出至少 7 天未新建或修改的项目，自动跳过可识别的占用项。").muted(12)
                }
                Spacer()
                Button { confirming = true } label: {
                    Label("移至废纸篓", systemImage: "trash")
                }.buttonStyle(ActionStyle(primary: true)).disabled(model.busy || model.choices.isEmpty)
            }.panel(21)
            if !model.summary.isEmpty {
                Text(model.summary).foregroundStyle(Color.blueInk).frame(maxWidth: .infinity, alignment: .leading)
            }
            if let result = model.result {
                HStack {
                    Toggle("全选可清理项", isOn: Binding(get: {
                        !model.available.isEmpty && model.selected.count == model.available.count
                    }, set: { model.selected = $0 ? Set(model.available.map(\.id)) : [] }))
                        .toggleStyle(.checkbox).disabled(model.available.isEmpty)
                    Spacer()
                    Text("可选 \(sizeText(model.available.reduce(0) { $0 + $1.bytes }))").muted()
                    if result.denied > 0 {
                        Button("有 \(result.denied) 个位置无法读取") { openPrivacy() }
                            .buttonStyle(.plain).foregroundStyle(Color.caution)
                    }
                }
                if model.groups.isEmpty {
                    EmptyMessage(icon: "checkmark.circle", title: "没有找到符合条件的项目", hint: "最近修改过的内容会保留。")
                } else {
                    ScrollView {
                        LazyVStack(spacing: 0) {
                            ForEach(model.groups) { group in
                                groupRow(group)
                                Rule().padding(.leading, 50)
                            }
                        }
                    }.panel(0)
                }
            } else { Spacer() }
            HStack {
                Text("清空废纸篓后才会释放磁盘空间。").muted()
                Spacer()
                Button {
                    NSWorkspace.shared.open(URL(string: "trash://")!)
                } label: {
                    let amount = model.result?.trashBytes.map { "  ·  \(sizeText($0))" } ?? ""
                    Text("在访达中查看废纸篓" + amount)
                }.buttonStyle(.plain).foregroundStyle(Color.blueInk)
            }
        }
        .onAppear { if model.result == nil && !model.busy && model.summary.isEmpty { model.start() } }
        .alert("移至废纸篓？", isPresented: $confirming) {
            Button("取消", role: .cancel) {}
            Button("移至废纸篓", role: .destructive) { expanded = []; model.move() }
        } message: {
            let count = model.choices.reduce(0) { $0 + $1.units.count }
            Text("将重新检查 \(model.choices.count) 组共 \(count) 项（\(sizeText(model.selectedBytes))）。发生变化或正在占用的项目会跳过。你可以在清空废纸篓前恢复它们。")
        }
    }

    private func groupRow(_ group: JunkGroup) -> some View {
        VStack(spacing: 0) {
            HStack(spacing: 13) {
                Toggle(group.name, isOn: Binding(get: { model.selected.contains(group.id) }, set: { chosen in
                    if chosen { model.selected.insert(group.id) } else { model.selected.remove(group.id) }
                })).toggleStyle(.checkbox).labelsHidden().disabled(group.busy || model.busy)
                Button {
                    if expanded.contains(group.id) { expanded.remove(group.id) } else { expanded.insert(group.id) }
                } label: {
                    HStack(spacing: 10) {
                        Image(systemName: expanded.contains(group.id) ? "chevron.down" : "chevron.right")
                            .muted(10).frame(width: 12)
                        VStack(alignment: .leading, spacing: 4) {
                            Text(group.name).fontWeight(.medium)
                            Text(shortPath(group.root.path)).muted(11)
                        }.lineLimit(1).truncationMode(.middle)
                        Spacer()
                        Text(group.kind.rawValue).muted(12)
                        Text(group.busy ? "正在使用" : "可清理").font(.system(size: 12, weight: .medium))
                            .foregroundStyle(group.busy ? Color.caution : Color.mintInk)
                        Text(sizeText(group.bytes)).monospacedDigit().frame(width: 83, alignment: .trailing)
                    }.contentShape(Rectangle())
                }.buttonStyle(.plain)
                Button { reveal(group.root) } label: { Image(systemName: "folder").foregroundStyle(Color.blueInk) }
                    .buttonStyle(.plain).help("在访达中显示")
            }.padding(.horizontal, 16).frame(height: 57)
            if expanded.contains(group.id) {
                ForEach(group.units) { unit in
                    Button { reveal(URL(fileURLWithPath: unit.path)) } label: {
                        HStack {
                            Text((unit.path as NSString).lastPathComponent).lineLimit(1).truncationMode(.middle)
                            Spacer()
                            Text("\(unit.files) 个文件")
                            Text(sizeText(unit.bytes)).frame(width: 83, alignment: .trailing)
                        }.muted(12).padding(.leading, 70).padding(.trailing, 43).frame(height: 28).contentShape(Rectangle())
                    }.buttonStyle(.plain).help(unit.path)
                }
            }
        }
    }
}
