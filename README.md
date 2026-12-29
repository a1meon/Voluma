# Voluma

Voluma 帮你在 Windows 和 macOS 上找出占用空间最多的文件，检查哪些缓存可以清理，查看各个应用的内存占用。扫描和分析都在本机完成。

| 平台 | 下载最新版 | 系统要求 | 安装方式 |
| --- | --- | --- | --- |
| Windows | **[下载 Voluma.exe](https://github.com/a1meon/Voluma/releases/latest/download/Voluma.exe)** | Windows 10（1903 起）或 Windows 11，64 位 | 保存到固定文件夹，直接运行 |
| macOS | **[下载 Voluma.dmg](https://github.com/a1meon/Voluma/releases/latest/download/Voluma.dmg)** | macOS 13 及以上，Apple 芯片和 Intel 通用 | 打开磁盘映像，将 Voluma 拖入“应用程序” |

[发行说明与历史版本](https://github.com/a1meon/Voluma/releases) · [Mac 使用指南](https://github.com/a1meon/Voluma/blob/f11fa5b958c038ad4ee90bb90e0a0f91fb9ce3e8/macOS/README.md) · [DMG 校验文件](https://github.com/a1meon/Voluma/releases/latest/download/Voluma.dmg.sha256) · [反馈问题](https://github.com/a1meon/Voluma/issues)

> [!IMPORTANT]
> Windows 版未签名，运行时可能提示“未知发布者”。Mac 版 2.4.0 使用本地签名，未经 Apple 公证，系统可能阻止首次打开。请先查看 [Mac 安装与校验说明](https://github.com/a1meon/Voluma/blob/f11fa5b958c038ad4ee90bb90e0a0f91fb9ce3e8/macOS/README.md#安装与校验)。

## 从空间分析开始

1. **找出大目录。** 选择磁盘或文件夹。树图中方块越大，占用空间越多。选中方块查看路径和用途，双击文件夹逐层展开。
2. **查找文件。** Windows 按 `Ctrl+F`，Mac 按 `⌘F`。输入 `*.mp4` 查找视频，也可以输入 `文件夹\名称` 按路径搜索。
3. **确认后再清理。** 先看列表中的处理建议，再到“垃圾清理”核对候选项。Windows 确认后会永久删除所选内容。Mac 会将所选内容移到废纸篓，清空前可以恢复。

## 两个平台的功能

| 功能 | Windows | macOS |
| --- | --- | --- |
| 空间分析 | 读取 NTFS 主文件表建立索引，跟踪 USN 变更日志 | 并发扫描目录，跟踪文件变化。`⌘R` 增量刷新并保留当前视图 |
| 文件查找 | 按类别、名称和路径查找，支持通配符 | 支持名称、路径和通配符搜索，可单独列出占用至少 100 MB 的文件 |
| 垃圾清理 | 超过 7 天未新建或修改的临时文件、更新安装包、崩溃转储、应用缓存和回收站 | 旧缓存、临时文件、诊断报告、日志和开发工具缓存 |
| 内存管理 | 查看应用排行，回收后台应用的闲置内存，可强制退出应用 | 查看应用排行、内存压力、压缩内存和交换空间，可退出或强制退出应用 |
| 写入提醒 | 监测应用对系统盘的新增写入，可重定向部分开发工具的缓存 | 提醒新安装的应用、低磁盘空间和个人文件夹的大量写入 |
| 缓存迁移与安装换盘 | 可迁移到其他磁盘，也可以逐项还原 | 不提供迁移和安装换盘 |
| 后台运行 | 系统托盘 | 菜单栏 |

写入提醒在变化发生后发出。文件分类和删除建议根据已知规则推断，处理个人文稿、项目资料或云端文件前请先确认用途和备份。

## Windows 使用说明

运行需要 .NET Framework 4.8。当前提供中文界面，Windows 版已在 Windows 11 上测试。启用 NTFS 极速索引需要管理员权限，拒绝授权后仍可使用普通扫描。

### 缓存迁移与安装换盘

- **已有缓存**可在“缓存迁移”中移到其他磁盘。原位置保留目录链接，应用仍可使用原路径。
- **新安装的应用**可在“设置 → 应用安装”中开启“自动安装到其他磁盘”。此功能默认关闭，需要管理员权限。目标盘须为另一块本机固定 NTFS 磁盘，剩余空间需超过 10 GB。
- **还原**可在对应页面逐项操作。关闭自动换盘会取消待迁移项目，已迁移的应用保持现状。删除 Voluma 前请先还原全部迁移项。迁移期间和还原前，请保留目标目录和盘符。

<details>
<summary>哪些安装目录会触发自动换盘？</summary>

Voluma 运行时会监控系统盘 `Program Files` 和 `Program Files (x86)` 下新建的顶层目录。安装开始前，程序会尝试把空目录连接到目标盘。已开始写入时，会等待目录大小稳定且文件解除占用后再尝试迁移。目标位置已有同名目录时会另取名称。

已有应用、部分系统和驱动目录、商店应用，以及安装在其他路径的应用不在覆盖范围内。手动创建的顶层目录也可能触发换盘。

</details>

### 便携模式与识别规则

数据默认保存在 `%LOCALAPPDATA%\Voluma`。在程序旁新建 `data` 文件夹即可启用便携模式。可在数据目录的 `known.tsv` 中补充识别规则，每行依次填写位置、名称、分类、说明和状态，各字段用 Tab 分隔。

## macOS 使用说明

- **扫描和刷新**　可先扫描“下载”，也可以拖入文件夹或选择外接磁盘。日常更新按 `⌘R`，需要从头扫描时选“切换位置 → 完整重扫…”。
- **清理缓存**　选中标有“可清旧项”的目录，点“检查可清理项”。程序只检查所选路径下的内容，默认不勾选。请先退出相关应用。
- **权限和常驻**　遇到受保护的目录，扫描会跳过并显示数量。可在“设置”中管理权限入口和登录时启动。关闭窗口后可从菜单栏重新打开，按 `⌘Q` 完全退出。

[查看 Mac 版的删除建议、快捷键和统计口径](https://github.com/a1meon/Voluma/blob/f11fa5b958c038ad4ee90bb90e0a0f91fb9ce3e8/macOS/README.md)

## 检查更新

应用检查更新时访问 GitHub。Windows 优先下载适用于当前版本的差分补丁，缺少对应补丁时下载完整 EXE。首次使用只需下载 `Voluma.exe`。Mac 通过浏览器下载新版 DMG。

## 从源码构建

**Windows** 使用 Visual Studio 2022 或 Build Tools 自带的 Roslyn 编译器。在仓库根目录打开 PowerShell，按实际安装路径设置 `CSC`。

```powershell
$env:CSC = 'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe'
.\build.ps1
```

输出为 `dist\Voluma.exe`。`tests` 中的界面测试会操作真实窗口，并假定项目位于 `D:\Voluma`。

**macOS** 使用 SwiftUI、AppKit 和 Swift Package Manager。[下载 Mac 版 2.4.0 对应的源码 ZIP](https://github.com/a1meon/Voluma/archive/80f9dcf06a990bba17861106c15effc150323e17.zip) 或 [浏览源码](https://github.com/a1meon/Voluma/tree/80f9dcf06a990bba17861106c15effc150323e17/macOS)。原 `v2.4.0` 标签只包含 Windows 代码。安装 Xcode 和命令行工具后，从解压出的仓库根目录运行以下命令。

```sh
swift test --package-path macOS
./macOS/build.sh
./macOS/verify.sh
```

输出位于 `macOS/dist/`，包含通用版应用、DMG 和 SHA-256 校验文件。[签名与公证说明](https://github.com/a1meon/Voluma/blob/f11fa5b958c038ad4ee90bb90e0a0f91fb9ce3e8/macOS/README.md#签名与公证)

### 发布新版本

1. 在包含两个平台源码的分支中，同步更新 `src/Info.cs` 的 `AssemblyVersion` 和 `AssemblyFileVersion`。
2. 在 Windows 运行 `.\release.ps1`，在 Mac 构建并验证 DMG。Windows 脚本会为最近最多 5 个支持增量更新的旧版本生成差分补丁。
3. 给构建所用的提交打上 `vX.Y.Z` 标签。将 `dist/release/` 中的全部文件、`macOS/dist/Voluma.dmg` 和 `macOS/dist/Voluma.dmg.sha256` 原样上传到同一个 GitHub Release。

[Build Voluma 工作流](https://github.com/a1meon/Voluma/blob/80f9dcf06a990bba17861106c15effc150323e17/.github/workflows/build-voluma.yml) 随 Mac 源码提供。将工作流合入默认分支后，可在 GitHub Actions 手动构建两个平台的产物。Mac 产物使用本地签名，工作流不会自动发布版本。
