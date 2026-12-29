import Foundation

/// Guidance only. Cleanup eligibility is decided separately by Cleaner.
public enum RemovalAdvice: String, Sendable, CaseIterable {
    case installer = "按需可删"
    case cache = "可清旧项"
    case personal = "谨慎删除"
    case container = "勿整体删除"
    case uninstall = "按需卸载"
    case managed = "应用内管理"
    case tools = "工具内管理"
    case cloud = "注意同步"
    case trash = "检查后清空"
    case system = "请勿删除"
    case denied = "无法判断"

    public var detail: String {
        switch self {
        case .installer: return "下载的安装包。确认已完成安装、已推出磁盘映像，并且不需要留备份后，可移至废纸篓。"
        case .cache: return "这里只检查过期内容。请先退出相关应用，再核验哪些项目符合清理条件。保留原目录。"
        case .personal: return "可能是个人文件或项目资料。请先在访达中核对用途和备份，确定不再需要后再删除。"
        case .container: return "这个位置汇集了多种文件。请展开后逐项检查，保留文件夹本身。"
        case .uninstall: return "不再使用时，请按应用的卸载方式移除。不要单独删除应用包内部的文件。"
        case .managed: return "可能包含应用设置、项目、存档或媒体原件。请从对应应用中管理，避免直接删除。"
        case .tools: return "可能含开发环境、模型、凭据或历史记录。先用对应的开发工具确认用途，避免整批删除。"
        case .cloud: return "直接删除可能同步到其他设备。只需要释放本机空间时，请先查看云盘的移除下载选项。"
        case .trash: return "请先在访达中检查是否有要恢复的文件。清空废纸篓后无法从这里恢复。"
        case .system: return "系统、共享组件或受保护的目录，手动删除可能导致系统或应用异常。建议保留。"
        case .denied: return "无法读取完整内容，目前不能判断。请先确认访问权限和目录用途。"
        }
    }

    private static let home = FileManager.default.homeDirectoryForCurrentUser.path
    private static let temporary = FileManager.default.temporaryDirectory.physicalURL.path

    static func classify(_ path: String, isDirectory: Bool, denied: Bool) -> Self {
        if denied { return .denied }
        let dataPrefix = Volume.dataURL.path
        let local = path.hasPrefix(dataPrefix + "/") ? String(path.dropFirst(dataPrefix.count)) : path
        if local == "/" || local == "/Users" || local == home || local == "/Applications" { return .container }
        if temporary.hasPrefix("/private/var/folders/") && temporary.hasSuffix("/T") &&
            (local == temporary || local.hasPrefix(temporary + "/")) { return .cache }
        let lower = local.lowercased()
        if ["/system", "/library", "/usr", "/bin", "/sbin", "/private", "/var", "/etc", "/opt", "/cores",
            "/.spotlight-v100", "/.fseventsd", "/macos install data", "/.documentrevisions-v100"].contains(where: {
                lower == $0 || lower.hasPrefix($0 + "/")
            }) { return .system }
        let relative = local.hasPrefix(home + "/") ? String(local.dropFirst(home.count + 1)) : nil
        func inside(_ folder: String) -> Bool {
            guard let relative else { return false }
            return relative == folder || relative.hasPrefix(folder + "/")
        }
        if inside(".Trash") { return .trash }
        if inside("Library/CloudStorage") || inside("Library/Mobile Documents") { return .cloud }
        if inside("Library/Caches") { return .cache }
        if lower.contains(".app/") { return .system }
        if lower.hasSuffix(".app") && isDirectory { return .uninstall }
        if lower.hasPrefix("/applications/") || lower.contains("/steamapps/") ||
            lower.contains(".photoslibrary") || lower.contains(".fcpbundle") || lower.contains(".musiclibrary") { return .managed }
        guard let relative else {
            if local.hasPrefix("/Users/") { return .denied }
            return isDirectory ? .container : .personal
        }
        if inside("Library/Logs") || inside("Library/Developer/Xcode/DerivedData")
            || Cleaner.developmentRoots.contains(where: { inside($0.0) }) { return .cache }
        let support = "Library/Application Support/"
        if relative.hasPrefix(support) {
            let rest = String(relative.dropFirst(support.count))
            if let app = rest.split(separator: "/").first, Cleaner.webApps.contains(String(app)),
               Cleaner.webParts.contains(where: { inside(support + app + "/" + $0) }) { return .cache }
        }
        if inside("Library") || relative == "Applications" { return .managed }
        if relative.hasPrefix(".") || lower.contains("/.git/") || lower.hasSuffix("/.git") ||
            lower.contains("/node_modules/") || lower.hasSuffix("/node_modules") { return .tools }
        if isDirectory { return .container }
        if relative.hasPrefix("Downloads/") && (lower.hasSuffix(".dmg") || lower.hasSuffix(".pkg")) { return .installer }
        return .personal
    }
}

public extension DiskItem {
    var removalAdvice: RemovalAdvice {
        RemovalAdvice.classify(path, isDirectory: isDirectory, denied: denied)
    }
}
