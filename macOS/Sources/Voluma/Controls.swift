import SwiftUI
import VolumaCore

struct ChoiceStrip<Value: Hashable>: View {
    let label: String
    @Binding var selection: Value
    let options: [(Value, String, String?)]
    @State private var hover: Value?

    var body: some View {
        HStack(spacing: 3) {
            ForEach(options.indices, id: \.self) { i in
                let (value, text, symbol) = options[i]
                let current = selection == value
                Button { selection = value } label: {
                    HStack(spacing: 7) {
                        if let symbol { Image(systemName: symbol).font(.system(size: 14, weight: .medium)) }
                        Text(text).font(.system(size: 14, weight: current ? .semibold : .medium))
                    }
                    .foregroundStyle(current ? Color.white : hover == value ? Color.white.opacity(0.93) : Color.subtle)
                    .lineLimit(1).fixedSize().padding(.horizontal, 12)
                    .frame(maxWidth: .infinity).frame(height: 36)
                    .background(current ? Color.action.opacity(0.94) : Color.white.opacity(hover == value ? 0.065 : 0),
                                in: RoundedRectangle(cornerRadius: 8))
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel(text)
                .accessibilityAddTraits(current ? .isSelected : [])
                .onHover { hover = $0 ? value : nil }
            }
        }
        .padding(3)
        .background(Color.surface, in: RoundedRectangle(cornerRadius: 11))
        .overlay(RoundedRectangle(cornerRadius: 11).strokeBorder(Color.edge))
        .accessibilityElement(children: .contain)
        .accessibilityLabel(label)
    }
}

struct ActionPopup<Content: View>: View {
    let title: String
    let icon: String
    var compact = false
    var width: CGFloat = 245
    @ViewBuilder let content: () -> Content
    @State private var presented = false
    @State private var hover = false

    var body: some View {
        Button { presented.toggle() } label: {
            HStack(spacing: 8) {
                Image(systemName: icon).font(.system(size: compact ? 15 : 14, weight: .medium))
                    .foregroundStyle(presented || hover ? Color.blueInk : compact ? Color.subtle : .white)
                if !compact {
                    Text(title).font(.system(size: 13, weight: .medium))
                    Image(systemName: "chevron.down").font(.system(size: 10, weight: .semibold))
                        .foregroundStyle(Color.subtle).rotationEffect(.degrees(presented ? 180 : 0))
                }
            }
            .padding(.horizontal, compact ? 7 : 13).frame(height: compact ? 28 : 35).fixedSize()
            .background(presented ? Color.action.opacity(0.18) : Color.white.opacity(hover ? 0.115 : 0.055),
                        in: RoundedRectangle(cornerRadius: 8))
            .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(presented ? Color.action.opacity(0.65) : .edge))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain).help(title).accessibilityLabel(title)
        .onHover { hover = $0 }
        .popover(isPresented: $presented, arrowEdge: .bottom) {
            VStack(alignment: .leading, spacing: 3) {
                content()
            }
            .padding(8).frame(width: width)
            .background(Color.surface.ignoresSafeArea())
            .foregroundStyle(Color.white.opacity(0.93)).preferredColorScheme(.dark)
            .onExitCommand { presented = false }
        }
    }
}

struct PopupAction: View {
    let title: String
    let icon: String
    var selected = false
    var danger = false
    var shortcut: String?
    let action: () -> Void
    @Environment(\.dismiss) private var dismiss
    @Environment(\.isEnabled) private var enabled
    @State private var hover = false

    var body: some View {
        Button {
            dismiss()
            DispatchQueue.main.async { action() }
        } label: {
            HStack(spacing: 11) {
                Image(systemName: icon).frame(width: 18)
                    .foregroundStyle(danger ? Color.red : selected || hover ? Color.blueInk : .subtle)
                Text(title).font(.system(size: 13.5, weight: selected ? .semibold : .medium))
                    .lineLimit(1).truncationMode(.middle)
                    .foregroundStyle(danger ? Color(rgb: 0xff8981) : selected ? Color.blueInk : .white.opacity(0.9))
                Spacer(minLength: 4)
                if selected { Image(systemName: "checkmark").font(.system(size: 12, weight: .bold)).foregroundStyle(Color.blueInk) }
                if let shortcut { Text(shortcut).muted() }
            }
            .padding(.horizontal, 11).frame(height: 36)
            .background(selected ? Color.action.opacity(hover ? 0.29 : 0.18) : Color.white.opacity(hover ? 0.08 : 0),
                        in: RoundedRectangle(cornerRadius: 8))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain).opacity(enabled ? 1 : 0.4)
        .onHover { hover = $0 }
        .accessibilityLabel(title).accessibilityAddTraits(selected ? .isSelected : [])
    }
}

struct LocationPopup: View {
    @ObservedObject var model: LibraryModel
    @Binding var confirmRebuild: Bool
    private static let locations: [(String, String, URL)] = [
        ("本机数据卷", "internaldrive", Volume.dataURL),
        ("个人文件夹", "house", FileManager.default.homeDirectoryForCurrentUser),
        ("应用程序", "square.grid.2x2", URL(fileURLWithPath: "/Applications")),
        ("下载", "arrow.down.circle", FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Downloads"))
    ]

    var body: some View {
        ActionPopup(title: "切换位置", icon: "folder", width: 254) {
            Text("扫描位置").muted(11.5).padding(.horizontal, 11).padding(.vertical, 5)
            if !Self.locations.contains(where: { $0.2.path == model.root.path }) {
                location(model.rootName, "folder", model.root).help(model.root.path)
            }
            ForEach(Self.locations.indices, id: \.self) { index in
                let (title, symbol, url) = Self.locations[index]
                location(title, symbol, url)
            }
            PopupAction(title: "选择文件夹…", icon: "folder.badge.plus", shortcut: "⌘O") { model.chooseFolder() }
            Rule().padding(.vertical, 4)
            PopupAction(title: "刷新当前目录", icon: "arrow.clockwise", shortcut: "⌘R") { model.refresh() }
            PopupAction(title: "完整重扫…", icon: "arrow.triangle.2.circlepath") { confirmRebuild = true }
            PopupAction(title: "返回概览并释放索引", icon: "rectangle.portrait.and.arrow.right") { model.reset() }
        }
    }

    private func location(_ title: String, _ symbol: String, _ url: URL) -> some View {
        PopupAction(title: title, icon: symbol, selected: model.root.path == url.path) { model.scan(url) }
    }
}
