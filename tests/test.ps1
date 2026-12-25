# 只用 D:\Voluma\tests\tmp1 下的假数据测试搬迁、搬回和失败恢复
$ErrorActionPreference='Stop'; $t='D:\Voluma\tests\tmp1'
if(Test-Path $t){ throw "$t exists" }
New-Item -ItemType Directory "$t\app\data","$t\src" | Out-Null
Copy-Item "$PSScriptRoot\voluma-cli.exe" "$t\app"
Set-Content "$t\app\data\settings.txt" "builtin=0","cache=$t\cache","install=D:\Program Files" -Encoding UTF8
$names='ok dir','locked','linked','running'
Set-Content "$t\app\data\rules.tsv" ($names | % { "$_`t$t\src\$_`t" + $(if($_ -eq 'running'){'explorer'}) }) -Encoding UTF8
foreach($n in $names){ New-Item -ItemType Directory "$t\src\$n\sub\empty" -Force | Out-Null; Set-Content "$t\src\$n\sub\a.txt" "data-$n" }
$long = "\\?\$t\src\ok dir\" + ((1..6 | % { 'x'*50 }) -join '\'); cmd /c mkdir $long 2>$null; [IO.File]::WriteAllText("$long\deep.txt",'deep')
Set-ItemProperty "$t\src\ok dir\sub\a.txt" IsReadOnly $true
cmd /c mklink /J "$t\src\linked\j" "$t\app" | Out-Null
$cli="$t\app\voluma-cli.exe"; $fs=[IO.File]::Open("$t\src\locked\sub\a.txt",'Open','Read','Read')
if(@(& $cli list).Count -ne 5){ throw '内置规则没有关闭，停止' }; & $cli move all; $fs.Close()
function Check($n,$c){ if($c){"PASS $n"}else{"FAIL $n"} }
function Link($p){ [bool]((Get-Item $p).Attributes -band 'ReparsePoint') }
Check 'moved + junction' (Link "$t\src\ok dir")
Check 'read via old path' ((Get-Content "$t\src\ok dir\sub\a.txt") -eq 'data-ok dir')
Check 'long path kept' ([IO.File]::Exists("$long\deep.txt"))
Check 'no leftover' (-not (Get-ChildItem "$t\src" -Filter '*.~moving'))
foreach($n in 'locked','linked','running'){ Check "$n untouched" (-not (Link "$t\src\$n") -and (Get-Content "$t\src\$n\sub\a.txt") -eq "data-$n") }
& $cli restore 0
Check 'restored' (-not (Link "$t\src\ok dir") -and (Get-Content "$t\src\ok dir\sub\a.txt") -eq 'data-ok dir' -and [IO.File]::Exists("$long\deep.txt") -and (Test-Path "$t\src\ok dir\sub\empty"))
cmd /c rmdir "$t\src\linked\j"; cmd /c rd /s /q "\\?\$t"
