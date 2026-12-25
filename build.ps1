# 编译 Voluma.exe（单文件）和测试用命令行 tests\voluma-cli.exe
$ErrorActionPreference = 'Stop'
$d = $PSScriptRoot; $csc = $env:CSC; if (-not $csc) { $csc = 'D:\DevTools\VS2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe' }; $fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$core = 'Core','Guard','Scan','Mft','Link','Quit','Explain','Mem','Junk','Divert','Patch','Cli' | % { "$d\src\$_.cs" }; $res = 'known','rules','redirects' | % { "/resource:$d\src\$_.tsv,$_.tsv" }
& $csc /nologo /deterministic /unsafe /codepage:65001 /optimize /nowarn:0649,0169 /define:CLI /target:exe "/out:$d\tests\voluma-cli.exe" $res $core
if ($LASTEXITCODE) { throw "命令行工具编译失败，退出码 $LASTEXITCODE" }
if ($args -contains 'cli') { return }
if (!$env:VOLUMA_OUT) { [void][IO.Directory]::CreateDirectory("$d\dist") }
& $csc /nologo /deterministic /unsafe /codepage:65001 /optimize /nowarn:0649,0169 /target:winexe "/win32icon:$d\src\app.ico" "/win32manifest:$d\src\app.manifest" $res "/resource:$d\src\Ui.xaml,Ui.xaml" "/lib:$fw,$fw\WPF" /r:PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,System.Xaml.dll,UIAutomationTypes.dll,System.Windows.Forms.dll,System.Drawing.dll $(if ($env:VOLUMA_DEFINE) { "/define:$env:VOLUMA_DEFINE" }) "/out:$(if ($env:VOLUMA_OUT) { $env:VOLUMA_OUT } else { "$d\dist\Voluma.exe" })" $core "$(if ($env:VOLUMA_INFO) { $env:VOLUMA_INFO } else { "$d\src\Info.cs" })" "$d\src\Update.cs" "$d\src\Treemap.cs" "$d\src\Ui.cs"
if ($LASTEXITCODE) { throw "Voluma 编译失败，退出码 $LASTEXITCODE" }
