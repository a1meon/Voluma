# Voluma

Windows 磁盘空间分析与存储管理工具。单文件，约 0.3 MB，无需安装。

## 功能

- **空间分析**：矩形树图加可排序表格，按应用、系统、游戏、开发与 AI、用户文件归类
- **极速索引**：直接读取 NTFS 主文件表，通过 USN 日志实时更新，全盘文件名搜索，支持 `*.mp4`、`文件夹\名称`
- **缓存迁移**：把应用缓存移到其他磁盘，原位置保留目录链接，可一键迁移和还原
- **写入防护**：开发工具缓存重定向；应用向系统盘新增内容时提醒
- **强制退出**：结束占用目录的应用
- **在线更新**：从 GitHub 发行版增量更新，只下载差异部分，更新后不留安装包
- **托盘常驻**：关闭窗口后保留在托盘，右键退出

## 系统要求

Windows 10 1903 或更高版本，64 位，.NET Framework 4.8（系统自带）。目前仅在 Windows 11 上测试过，仅有中文界面。

## 使用

从 [Releases](https://github.com/a1meon/Voluma/releases/latest) 下载 `Voluma.exe`，放到固定的文件夹后直接运行。

- 极速索引需要管理员权限；拒绝后仍可使用，读取和搜索较慢
- 程序未签名，Windows 可能提示“未知发布者”
- 写入提醒在写入之后发出，不会阻止写入
- 迁移后请勿删除存储目录或更改盘符；删除程序前先还原全部已迁移项目
- 所有分析在本机完成，不上传任何信息；仅检查和下载更新时访问 GitHub

数据保存在 `%LOCALAPPDATA%\Voluma`；在程序旁新建 `data` 文件夹可改为便携模式。识别结果可在数据目录的 `known.tsv` 中补充，每行：位置、名称、分类、说明、状态，以 Tab 分隔。

## 发布新版本

1. 修改 `src/Info.cs` 中的版本号，运行 `release.ps1`
2. 建立同版本的标签，如 `v2.3.0`，并推送
3. 新建发行版，上传 `dist/release` 中的全部文件，文件名不能改

`release.ps1` 会为最近 5 个版本生成差异补丁 `Voluma-<旧版本>.patch`。应用内更新优先下载补丁，没有对应补丁时下载完整的 `Voluma.exe`。

## 编译

需要 Visual Studio 2022 或 Build Tools 自带的 Roslyn 编译器：

```powershell
$env:CSC = 'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe'
.\build.ps1
```

输出为 `dist\Voluma.exe`。`tests` 中的界面测试会操作真实窗口，并假定项目位于 `D:\Voluma`。
