# 首次启动，全新数据目录
. D:\Voluma\tests\ui.ps1; $fd='D:\Voluma\tests\first'; if(Test-Path $fd){ throw '残留' }; New-Item -ItemType Directory $fd | Out-Null
$p=Start-Process D:\Voluma\Voluma.exe "--data $fd" -PassThru; Attach $p.Id
Check '初始设置' (Wait-Text '^初始设置$'); Press (Id 'AskYes') '开始使用'; $t=[Diagnostics.Stopwatch]::StartNew(); $ok=Wait-Text '个文件　·　刚刚' 30; Check "首次读取系统盘并显示，$([math]::Round($t.Elapsed.TotalSeconds,1)) 秒" $ok; Check '默认开启写入提醒' ((gc "$fd\settings.txt") -contains 'alert=2')
Hit '^关闭$'; Start-Sleep -m 500; $p.Refresh(); Check '关闭后仍在托盘' (-not $p.HasExited -and $p.MainWindowHandle -eq 0); if(Test-Path "$fd\error-log.txt"){ gc "$fd\error-log.txt" -TotalCount 5 }
$idx=@(Get-CimInstance Win32_Process -Filter "ParentProcessId>0 and Name='Voluma.exe'" | ? ProcessId -ne $p.Id).Count; Stop-Process -Id $p.Id -Force; Start-Sleep 2; Check "主程序结束后索引进程随之退出（之前 $idx 个）" (@(Get-Process Voluma -EA 0).Count -eq 0); Remove-Item $fd -Recurse -Force
