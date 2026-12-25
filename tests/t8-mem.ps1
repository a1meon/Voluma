# 内存清理：真实窗口点一键清理，核对闲置程序被收回、没有程序被结束、数据完好
. D:\Voluma\tests\ui.ps1; $t='D:\Voluma\tests\memt'; if(Test-Path $t){ throw '残留' }; New-Item -ItemType Directory $t | Out-Null
$h=Start-Process powershell "-NoProfile -ExecutionPolicy Bypass -File D:\Voluma\tests\t8-hold.ps1 $t" -PassThru -WindowStyle Hidden
try {
  for($i=0;$i -lt 100 -and -not (Test-Path "$t\ready");$i++){ Start-Sleep -m 200 }
  Start-Process D:\Voluma\Voluma.exe; Start-Sleep 2; $p=Get-Process Voluma | ? { $_.MainWindowHandle -ne 0 } | select -First 1; Attach $p.Id; Check '索引就绪' (Wait-Text '个对象　·　实时' 25)
  Hit '^内存优化$'; Check '显示占用' (Wait-Text '^已用 .+可用 ' 5); Check '显示应用列表' (Wait-Text '^强制退出 .' 8)
  $pn=@{}; Get-CimInstance Win32_Process | % { $pn[[int]$_.ProcessId]="$($_.Name) 父=$($_.ParentProcessId) $($_.CreationDate.ToString('HH:mm:ss')) "+("$($_.CommandLine)" -replace '^(.{110}).*','$1') }; $ids=@(Get-Process | ? { $_.StartTime -lt (Get-Date).AddSeconds(-20) } | % Id); $w0=(Get-Process -Id $h.Id).WorkingSet64; $a0=(Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory
  $mod0=(Get-CimInstance Win32_PerfRawData_PerfOS_Memory).ModifiedPageListBytes; $sw=[Diagnostics.Stopwatch]::StartNew(); Hit '^一键优化$'; Check '显示清理结果' (Wait-Text '^(已释放 |没有可释放)' 15); "用时 $($sw.ElapsedMilliseconds) ms"
  (El) | % { $_.Cached.Name } | sls '^已释放|^没有可释放|^已用' | select -First 2; $w1=(Get-Process -Id $h.Id).WorkingSet64; $a1=(Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory; $mod1=(Get-CimInstance Win32_PerfRawData_PerfOS_Memory).ModifiedPageListBytes
  "闲置程序 $([int]($w0/1MB)) -> $([int]($w1/1MB)) MB；系统可用 $([int]($a0/1KB)) -> $([int]($a1/1KB)) MB；待写回 $([int]($mod0/1MB)) -> $([int]($mod1/1MB)) MB"
  Check '闲置内存已收回' ($w0 -gt 780MB -and $w1 -lt 200MB); $gone=@($ids | ? { -not (Get-Process -Id $_ -EA 0) }); "期间自行退出的进程 $($gone.Count) 个"; $gone | % { "  $($pn[$_])" }; Set-Content "$t\go" 1; for($i=0;$i -lt 100 -and -not (Test-Path "$t\out");$i++){ Start-Sleep -m 200 }; Check '被清理程序仍正常且数据完好' ((gc "$t\out" -EA 0) -eq 'True')
  Start-Sleep 12; "15 秒后系统可用 $([int]((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1KB)) MB"; Add-Type -AssemblyName System.Drawing; Add-Type 'using System;using System.Runtime.InteropServices;public class W{[DllImport("user32.dll")]public static extern bool PrintWindow(IntPtr h,IntPtr d,int f);[DllImport("user32.dll")]public static extern bool GetWindowRect(IntPtr h,int[] r);}'
  $p.Refresh(); $r=New-Object int[] 4; [void][W]::GetWindowRect($p.MainWindowHandle,$r); $bm=New-Object Drawing.Bitmap ($r[2]-$r[0]),($r[3]-$r[1]); $g=[Drawing.Graphics]::FromImage($bm); $dc=$g.GetHdc(); [void][W]::PrintWindow($p.MainWindowHandle,$dc,2); $g.ReleaseHdc($dc); $bm.Save('D:\Voluma\obj\mem.png')
  if(Test-Path D:\Voluma\data\error-log.txt){ gc D:\Voluma\data\error-log.txt -Tail 3 }
} finally { if(-not $h.HasExited){ $h.Kill() }; Start-Sleep 1; Remove-Item $t -Recurse -Force }
'MEMDONE'
