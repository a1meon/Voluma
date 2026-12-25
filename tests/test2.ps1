# 用 D:\Voluma\tests\tmp2 下的假数据测试转向、监控和软件搬家
$ErrorActionPreference='Stop'; $t='D:\Voluma\tests\tmp2'; if(Test-Path $t){ throw "$t exists" }
New-Item -ItemType Directory "$t\app\data","$t\pf\OldApp","$t\home\.gradle" | Out-Null
Copy-Item "$PSScriptRoot\voluma-cli.exe" "$t\app"; $cli="$t\app\voluma-cli.exe"
Set-Content "$t\app\data\settings.txt" "builtin=0","cache=$t\cache","install=$t\inst","approots=$t\pf" -Encoding UTF8
Set-Content "$t\app\data\redirects.tsv" "maven`t$t\home\.m2`t","gradle`t$t\home\.gradle`t","programs`t$t\home\Programs`t`t{I}\UserPrograms" -Encoding UTF8
Set-Content "$t\home\.gradle\g.txt" 'keep'
function Check($n,$c){ if($c){"PASS $n"}else{"FAIL $n"} }
function Link($p){ [bool]((Get-Item $p).Attributes -band 'ReparsePoint') }
& $cli redirect | Out-Null
New-Item -ItemType Directory "$t\home\.m2\repository" | Out-Null; Set-Content "$t\home\.m2\repository\a.jar" 'jar'
$real=(Get-ChildItem "$t\cache" -Recurse -Filter a.jar).FullName; Check "maven write lands in cache: $real" ([bool]$real)
Check 'existing data kept' ((Link "$t\home\.gradle") -and (Get-Content "$t\home\.gradle\g.txt") -eq 'keep')
Set-Content "$t\home\Programs\x.exe" 'x'; Check 'user programs land in install root' (Test-Path "$t\inst\UserPrograms\x.exe")
Check 'redirect again is harmless' (-not ((& $cli redirect) -match 'fail=[1-9]'))
Check 'first watch silent' (-not (& $cli watch))
New-Item -ItemType Directory "$t\pf\NewApp","$t\pf\DrvApp" | Out-Null; Set-Content "$t\pf\NewApp\n.exe" 'n'; Set-Content "$t\pf\DrvApp\d.sys" 'd'
$w = & $cli watch; Check 'new apps reported' (($w -match 'NewApp') -and ($w -match 'DrvApp') -and -not ($w -match 'OldApp'))
Check 'reported once' (-not (& $cli watch))
& $cli appmove "$t\pf\NewApp" | Out-Null; Check 'app moved' ((Link "$t\pf\NewApp") -and (Test-Path "$t\inst\NewApp\n.exe") -and (Get-Content "$t\pf\NewApp\n.exe") -eq 'n')
& $cli appmove "$t\pf\DrvApp" | Out-Null; Check 'driver app refused' (-not (Link "$t\pf\DrvApp"))
& $cli appmove "$t\home" | Out-Null; Check 'outside Program Files refused' (-not (Link "$t\home"))
& $cli apprestore "$t\pf\NewApp" | Out-Null; Check 'app restored' (-not (Link "$t\pf\NewApp") -and (Get-Content "$t\pf\NewApp\n.exe") -eq 'n')
cmd /c rd /s /q $t
