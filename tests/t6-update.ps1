# 更新全过程：本地模拟源，独立目录，不碰正式程序的文件
. D:\Voluma\tests\ui.ps1; $t='D:\Voluma\tests\upd'; if(Test-Path $t){ throw '残留' }; New-Item -ItemType Directory "$t\d" -Force | Out-Null; $env:VOLUMA_DEFINE='TEST'; $env:VOLUMA_SOURCE='http://127.0.0.1:8791/releases'
foreach($v in @('old','2.0.9'),@('new','2.9.9')){ (gc D:\Voluma\src\Info.cs -Encoding UTF8) -replace '"\d+\.\d+\.\d+\.0"',"`"$($v[1]).0`"" | Set-Content "$t\info.cs" -Encoding UTF8; $env:VOLUMA_INFO="$t\info.cs"; $env:VOLUMA_OUT="$t\$($v[0]).bin"; & D:\Voluma\build.ps1 }
Copy-Item "$t\old.bin" "$t\Voluma.exe"; Set-Content "$t\d\settings.txt" 'builtin=0',"cache=$t\cache","install=$t\apps",'alert=0','quiet=0' -Encoding UTF8; Set-Content "$t\mode" 'bad'
Get-Process Voluma -EA 0 | ? { $_.Path -eq 'D:\Voluma\Voluma.exe' } | Stop-Process -Force -EA 0; Start-Sleep 1
$s=Start-Process python "-I D:\Voluma\tests\update-server.py $t" -PassThru -WindowStyle Hidden; Start-Sleep 1; $p=Start-Process "$t\Voluma.exe" "--data $t\d" -PassThru; $h0=(Get-FileHash "$t\Voluma.exe").Hash
try {
  Attach $p.Id; Hit '^设置$'; Check '显示当前版本' (Wait-Text '^Voluma 2\.0\.9$' 5); Hit '^检查更新$'; Check '发现新版本' (Wait-Text '^可更新到 2\.9\.9$' 8)
  Hit '^更新并重启$'; Check '版本不符时拒绝' (Wait-Text '^更新失败：文件校验未通过' 8); Set-Content "$t\mode" 'cut'; Hit '^更新并重启$'; Check '下载中断时拒绝' (Wait-Text '^更新失败：(下载不完整|.*连接)' 35); Check '失败后程序未变且无残留' (((Get-FileHash "$t\Voluma.exe").Hash -eq $h0) -and -not (Test-Path "$t\Voluma.exe.new"))
  $ok=$false; for($i=0;$i -lt 60 -and -not $ok;$i++){ Start-Sleep 1; $ok=[bool](gc "$t\d\monitor-log.txt" -EA 0 -Encoding UTF8 | sls '2.9.9 可更新') }; Check '自动检查并提醒' $ok
  Set-Content "$t\mode" 'good'; Hit '^更新并重启$'; Check '旧进程退出' ($p.WaitForExit(15000)); Start-Sleep 3; $n=Get-Process Voluma -EA 0 | ? { $_.MainWindowHandle -ne 0 } | select -First 1; Check '新进程已启动' ([bool]$n)
  if($n){ Attach $n.Id; Hit '^设置$'; Check '已是新版本' (Wait-Text '^Voluma 2\.9\.9$' 6); Check '数据目录保留' (Wait-Text 'tests\\upd\\d$' 3); Hit '^检查更新$'; Check '显示已是最新' (Wait-Text '^已是最新版本$' 8) }
  Start-Sleep 3; Check '文件已替换，旧文件已清理' (((Get-FileHash "$t\Voluma.exe").Hash -eq (Get-FileHash "$t\new.bin").Hash) -and -not (Test-Path "$t\Voluma.old.exe")); if(Test-Path "$t\d\error-log.txt"){ gc "$t\d\error-log.txt" -TotalCount 5 }
} finally { Stop-Process -Id $s.Id -Force; Get-Process Voluma -EA 0 | ? { $_.MainWindowHandle -ne 0 } | Stop-Process -Force; Start-Sleep 2; Remove-Item $t -Recurse -Force; Remove-Item env:VOLUMA_* }
'UPDATEDONE'
