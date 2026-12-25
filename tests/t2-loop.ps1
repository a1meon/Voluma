# 一键迁移连跑 5 遍，检查是否稳定
1..5 | % { "== 第 $_ 遍"; & D:\Voluma\tests\t2-batch.ps1 | ? { $true }; Start-Sleep 1 }; 'LOOPDONE'
