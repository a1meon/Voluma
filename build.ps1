# 编译 Voluma.exe（单文件）和测试用命令行 tests\voluma-cli.exe
$d = $PSScriptRoot; $csc = $env:CSC; if (-not $csc) { $csc = 'D:\DevTools\VS2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe' }; $fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$core = 'Core','Guard','Scan','Mft','Link','Quit','Explain','Cli' | % { "$d\src\$_.cs" }; $res = 'known','rules','redirects' | % { "/resource:$d\src\$_.tsv,$_.tsv" }
& $csc /nologo /unsafe /codepage:65001 /optimize /nowarn:0649,0169 /define:CLI /target:exe "/out:$d\tests\voluma-cli.exe" $res $core
if ($args -contains 'cli') { return }
& $csc /nologo /unsafe /codepage:65001 /optimize /nowarn:0649,0169 /target:winexe "/win32icon:$d\src\app.ico" "/win32manifest:$d\src\app.manifest" $res "/resource:$d\src\Ui.xaml,Ui.xaml" "/lib:$fw,$fw\WPF" /r:PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,System.Xaml.dll,UIAutomationTypes.dll,System.Windows.Forms.dll,System.Drawing.dll "/out:$d\dist\Voluma.exe" $core "$d\src\Info.cs" "$d\src\Treemap.cs" "$d\src\Ui.cs"
