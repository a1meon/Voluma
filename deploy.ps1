# 本机更新：编译 → 停旧进程 → 各项测试 → 启动新版
param([switch]$Test)
& "$PSScriptRoot\build.ps1"; Get-Process Voluma -EA 0 | ? { $_.Path -eq "$PSScriptRoot\Voluma.exe" } | Stop-Process -Force -EA 0; Start-Sleep 2; Copy-Item "$PSScriptRoot\dist\Voluma.exe" "$PSScriptRoot\Voluma.exe" -Force
if ($Test) { foreach ($t in 't1-first','t2-batch') { "== $t"; & "$PSScriptRoot\tests\$t.ps1" }; Start-Process "$PSScriptRoot\Voluma.exe" "--data $PSScriptRoot\data --perf $PSScriptRoot\tests\perf.txt" -Wait; gc "$PSScriptRoot\tests\perf.txt" -Encoding UTF8 }
Start-Process "$PSScriptRoot\Voluma.exe"; if ($Test) { Start-Sleep 2; '== t3-main'; & "$PSScriptRoot\tests\t3-main.ps1"; '== t4-tray'; & "$PSScriptRoot\tests\t4-tray.ps1" }; 'ALLDONE'
