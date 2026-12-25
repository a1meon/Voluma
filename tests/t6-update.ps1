# 更新全过程：本地模拟源，独立目录，不碰正式程序的文件
. D:\Voluma\tests\ui.ps1; $ErrorActionPreference='Stop'
$testDir=Get-Item -LiteralPath $PSScriptRoot
if($testDir.FullName -ne 'D:\Voluma\tests' -or ($testDir.Attributes -band 1024)){throw '测试目录异常'}
$t=Join-Path $testDir.FullName 'upd'
if(Test-Path -LiteralPath $t){ throw '已有同名测试目录，停止' }
$running=Get-Process -Name Voluma -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq 'D:\Voluma\Voluma.exe' }
$s=$null
try {
  New-Item -ItemType Directory "$t\d" -Force | Out-Null; $env:VOLUMA_DEFINE='TEST'; $env:VOLUMA_SOURCE='http://127.0.0.1:8791/releases'
foreach($v in @('old','2.0.9'),@('new','2.9.9')){ (gc D:\Voluma\src\Info.cs -Encoding UTF8) -replace '"\d+\.\d+\.\d+\.0"',"`"$($v[1]).0`"" | Set-Content "$t\info.cs" -Encoding UTF8; $env:VOLUMA_INFO="$t\info.cs"; $env:VOLUMA_OUT="$t\$($v[0]).bin"; & D:\Voluma\build.ps1 }
& $cli patch "$t\old.bin" "$t\new.bin" "$t\patch.bin"
if($LASTEXITCODE){throw '测试补丁生成失败'}
Copy-Item "$t\old.bin" "$t\Voluma.exe"; Set-Content "$t\d\settings.txt" 'builtin=0',"cache=$t\cache","install=$t\apps",'alert=0','quiet=0' -Encoding UTF8; Set-Content "$t\mode" 'bad'
if($running){ $running | Stop-Process -ErrorAction Stop; Start-Sleep 1 }
$s=Start-Process python "-I D:\Voluma\tests\update-server.py $t" -PassThru -WindowStyle Hidden; Start-Sleep 1; $p=Start-Process "$t\Voluma.exe" "--data $t\d" -PassThru; $h0=(Get-FileHash "$t\Voluma.exe").Hash
  Attach $p.Id; Hit '^设置$'; Check '显示当前版本' (Wait-Text '^Voluma 2\.0\.9$' 5); Hit '^检查更新$'; Check '发现新版本' (Wait-Text '^可更新到 2\.9\.9　·　完整 \d+' 8)
  Hit '^更新并重启$'; Check '版本不符时拒绝' (Wait-Text '^更新失败：文件校验未通过' 8); Set-Content "$t\mode" 'cut'; Hit '^更新并重启$'; Check '下载中断时拒绝' (Wait-Text '^更新失败：(下载不完整|.*连接)' 35); Check '失败后程序未变且无残留' (((Get-FileHash "$t\Voluma.exe").Hash -eq $h0) -and -not (Test-Path "$t\Voluma.exe.new"))
  $ok=$false; for($i=0;$i -lt 60 -and -not $ok;$i++){ Start-Sleep 1; $ok=[bool](gc "$t\d\monitor-log.txt" -EA 0 -Encoding UTF8 | sls '2.9.9 可更新') }; Check '自动检查并提醒' $ok
  Set-Content "$t\mode" 'delta'; Hit '^空间分析$'; Hit '^设置$'; Start-Sleep 1; Stop-Process -Id $p.Id -Force; Start-Sleep 2; $p=Start-Process "$t\Voluma.exe" "--data $t\d" -PassThru; Attach $p.Id; Hit '^设置$'; Hit '^检查更新$'; Check '显示增量大小' (Wait-Text '^可更新到 2\.9\.9　·　增量 \d+' 8); Hit '^更新并重启$'; Check '旧进程退出' ($p.WaitForExit(15000)); Start-Sleep 3; $n=Get-Process -Name Voluma -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$t\Voluma.exe" -and $_.MainWindowHandle -ne 0 } | select -First 1; Check '新进程已启动' ([bool]$n)
  if($n){ Attach $n.Id; Hit '^设置$'; Check '已是新版本' (Wait-Text '^Voluma 2\.9\.9$' 6); Check '数据目录保留' (Wait-Text 'tests\\upd\\d$' 3); Hit '^检查更新$'; Check '显示已是最新' (Wait-Text '^已是最新版本$' 8) }
  Start-Sleep 3; $left=@(Get-ChildItem $t -File | ? { $_.Name -match '^Voluma' }).Count; Check '程序目录只剩一个 Voluma.exe' ($left -eq 1); Check '只下载了补丁' (-not (gc "$t\log" | sls '^delta Voluma.exe') -and (gc "$t\log" | sls '^delta .*patch')); Check '文件已替换，旧文件已清理' (((Get-FileHash "$t\Voluma.exe").Hash -eq (Get-FileHash "$t\new.bin").Hash) -and -not (Test-Path "$t\Voluma.old.exe")); Get-Process -Name Voluma -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$t\Voluma.exe" -and $_.MainWindowHandle -ne 0 } | Stop-Process -Force; Start-Sleep 2; Copy-Item "$t\old.bin" "$t\Voluma.exe" -Force; Set-Content "$t\mode" 'broken'; $p=Start-Process "$t\Voluma.exe" "--data $t\d" -PassThru; Attach $p.Id; Hit '^设置$'; Hit '^检查更新$'; [void](Wait-Text '^可更新到' 8); Hit '^更新并重启$'; [void]$p.WaitForExit(15000); Start-Sleep 4
  Check '补丁损坏时改用完整程序' (((Get-FileHash "$t\Voluma.exe").Hash -eq (Get-FileHash "$t\new.bin").Hash) -and (gc "$t\log" | sls '^broken Voluma.exe')); Check '仍无残留' (@(Get-ChildItem $t -File | ? { $_.Name -match '^Voluma' }).Count -eq 1); if(Test-Path "$t\d\error-log.txt"){ gc "$t\d\error-log.txt" -TotalCount 5 }
}
finally {
  if($s -and !$s.HasExited){ Stop-Process -Id $s.Id -Force }
  Get-Process -Name Voluma -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$t\Voluma.exe" -and $_.MainWindowHandle -ne 0 } | Stop-Process -Force -ErrorAction SilentlyContinue
  Start-Sleep 2
  if($running -and $running.HasExited){ Start-Process -FilePath 'D:\Voluma\Voluma.exe' -ArgumentList '--tray' -WindowStyle Hidden }
  $dir=Get-Item -LiteralPath $t -Force
  if($dir.Parent.FullName -ne $testDir.FullName -or $dir.Name -ne 'upd' -or ($dir.Attributes -band 1024)){ throw '测试目录异常，停止清理' }
  if(Get-ChildItem -LiteralPath $dir.FullName -Recurse -Force | Where-Object { $_.Attributes -band 1024 }){ throw '测试目录含链接，停止清理' }
  Remove-Item -LiteralPath $dir.FullName -Recurse -Force
}
'UPDATEDONE'
