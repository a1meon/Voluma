import SwiftUI
import VolumaCore

func memoryText(_ n: Int64) -> String { sizeText(n, base: 1024) }

func sizeText(_ n: Int64, base: Int64 = 1000) -> String {
    guard n >= 0 else { return "—" }
    if n < base { return "\(n) B" }
    let units = ["KB", "MB", "GB", "TB", "PB"]
    var value = Double(n) / Double(base), i = 0
    while value >= Double(base) && i < units.count - 1 { value /= Double(base); i += 1 }
    return String(format: value >= 100 ? "%.0f %@" : "%.1f %@", value, units[i])
}

func shortPath(_ path: String) -> String { (path as NSString).abbreviatingWithTildeInPath }

func copy(_ text: String) {
    NSPasteboard.general.clearContents()
    NSPasteboard.general.setString(text, forType: .string)
}

func reveal(_ url: URL) { NSWorkspace.shared.activateFileViewerSelecting([url]) }

func openPrivacy() {
    NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_AllFiles")!)
}

extension Color {
    init(rgb: UInt32) {
        self.init(.sRGB, red: Double((rgb >> 16) & 255) / 255, green: Double((rgb >> 8) & 255) / 255,
                  blue: Double(rgb & 255) / 255, opacity: 1)
    }
    static let floor = Color(rgb: 0x101216)
    static let sidebar = Color(rgb: 0x171A1F)
    static let surface = Color(rgb: 0x1a1d23)
    static let edge = Color.white.opacity(0.085)
    static let subtle = Color(rgb: 0x9da6b5)
    static let blueInk = Color(rgb: 0x84b8ff)
    static let action = Color(rgb: 0x3478ef)
    static let mintInk = Color(rgb: 0x66d9b1)
    static let caution = Color(rgb: 0xffbe78)
}

extension FileGroup {
    var color: Color {
        switch self {
        case .apps: return Color(rgb: 0x528df4)
        case .appData: return Color(rgb: 0x9579ed)
        case .developer: return Color(rgb: 0x36baa6)
        case .media: return Color(rgb: 0xe88b53)
        case .games: return Color(rgb: 0xd5679b)
        case .files: return Color(rgb: 0x409ec8)
        case .system: return Color(rgb: 0x808ba2)
        }
    }
}

struct ActionStyle: ButtonStyle {
    var primary = false
    var compact = false
    @Environment(\.isEnabled) var enabled
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: compact ? 12 : 13, weight: .medium))
            .padding(.horizontal, compact ? 10 : 15)
            .frame(height: compact ? 29 : 35)
            .foregroundStyle(Color.white.opacity(primary ? 1 : 0.9))
            .background(primary ? Color.action : Color.white.opacity(0.065), in: RoundedRectangle(cornerRadius: 8))
            .overlay(RoundedRectangle(cornerRadius: 8).stroke(.white.opacity(0.09)))
            .opacity(enabled ? (configuration.isPressed ? 0.7 : 1) : 0.36)
            .contentShape(Rectangle())
    }
}

struct SquareButton: View {
    let system: String
    let title: String
    let action: () -> Void
    var body: some View {
        Button(action: action) {
            Image(systemName: system).frame(width: 15).accessibilityLabel(title)
        }.buttonStyle(ActionStyle()).help(title)
    }
}

struct Panel: ViewModifier {
    var inset: CGFloat = 18
    func body(content: Content) -> some View {
        content.padding(inset)
            .background(Color.surface, in: RoundedRectangle(cornerRadius: 14))
            .overlay(RoundedRectangle(cornerRadius: 14).stroke(Color.edge))
    }
}
extension View {
    func panel(_ inset: CGFloat = 18) -> some View { modifier(Panel(inset: inset)) }
    func muted(_ size: CGFloat = 12) -> some View { font(.system(size: size)).foregroundStyle(Color.subtle) }
}

struct BrandMark: View {
    var body: some View {
        GeometryReader { g in
            let d = g.size.width
            HStack(spacing: d * 0.09) {
                RoundedRectangle(cornerRadius: d * 0.12)
                    .fill(LinearGradient(colors: [Color(rgb: 0x5da9ff), Color(rgb: 0x296ee8)], startPoint: .top, endPoint: .bottom))
                    .frame(width: d * 0.55)
                VStack(spacing: d * 0.09) {
                    RoundedRectangle(cornerRadius: d * 0.095).fill(Color(rgb: 0xadd3ff))
                    RoundedRectangle(cornerRadius: d * 0.095).fill(Color(rgb: 0x649ff5))
                }
            }
        }.aspectRatio(1, contentMode: .fit)
    }
}

struct Rule: View {
    var body: some View { Rectangle().fill(Color.edge).frame(height: 1) }
}

struct Bar: View {
    let fraction: Double
    let color: Color
    var body: some View {
        GeometryReader { proxy in
            ZStack(alignment: .leading) {
                Capsule().fill(Color.white.opacity(0.085))
                Capsule().fill(color).frame(width: max(0, min(1, fraction)) * proxy.size.width)
            }
        }.frame(height: 5)
    }
}

struct EmptyMessage: View {
    let icon: String
    let title: String
    let hint: String
    var body: some View {
        VStack(spacing: 12) {
            Image(systemName: icon).font(.system(size: 31, weight: .light)).foregroundStyle(Color.blueInk)
            Text(title).font(.system(size: 17, weight: .semibold))
            Text(hint).muted(13).multilineTextAlignment(.center)
        }.frame(maxWidth: .infinity, maxHeight: .infinity).padding(24)
    }
}

struct Header<Trailing: View>: View {
    let title: String
    @ViewBuilder let trailing: () -> Trailing
    var body: some View {
        HStack(spacing: 10) {
            Text(title).font(.system(size: 22, weight: .semibold)).fixedSize()
            Spacer(minLength: 6)
            trailing()
        }.frame(height: 52)
    }
}

struct GroupDot: View {
    let color: Color
    var body: some View { RoundedRectangle(cornerRadius: 2.5).fill(color).frame(width: 8, height: 8) }
}
