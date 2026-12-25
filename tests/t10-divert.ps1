# 安装自动换盘：把 Program Files 指到自建文件夹，模拟各种安装程序
. D:\Voluma\tests\ui.ps1
$ErrorActionPreference='Stop'
$tests=Get-Item -LiteralPath $PSScriptRoot
if($tests.FullName -ne 'D:\Voluma\tests' -or ($tests.Attributes -band 1024)){ throw '测试根目录异常' }
$t=Join-Path $tests.FullName ('iv-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $t | Out-Null
$running=Get-Process -Name Voluma -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq 'D:\Voluma\Voluma.exe' }
$p=$busy=$null
try {
  $pf="$t\PF"; $ap="$t\Apps"; New-Item -ItemType Directory $pf,$ap,"$t\d","$pf\OldApp" | Out-Null; Set-Content "$pf\OldApp\old.txt" 1
Add-Type @'
using System; using System.IO; using System.Diagnostics; using System.Runtime.InteropServices;
public class Sim {
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool CreateDirectoryW(string p, IntPtr s);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateFileW(string n, uint a, uint s, IntPtr p, uint c, uint f, IntPtr t);
 [DllImport("kernel32.dll")] static extern bool WriteFile(IntPtr h, byte[] b, int n, out int w, IntPtr o); [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
 public static bool Install(string dir, int us) { string f = dir + "\\app.exe", g = dir + "\\data\\a.bin", e = dir + "\\data"; var b = new byte[4096]; b[7] = 9; int w; if (!CreateDirectoryW(dir, IntPtr.Zero)) return false; var t = Stopwatch.StartNew(); while (t.ElapsedTicks * 1000000 / Stopwatch.Frequency < us) { } var h = CreateFileW(f, 0x40000000, 0, IntPtr.Zero, 1, 0, IntPtr.Zero); if (h == (IntPtr)(-1)) return false; bool ok = WriteFile(h, b, 4096, out w, IntPtr.Zero); CloseHandle(h); if (!CreateDirectoryW(e, IntPtr.Zero)) return false; File.WriteAllBytes(g, b); return ok; }
}
'@
Set-Content "$t\d\settings.txt" 'builtin=0',"cache=$t\cache","install=$ap","approots=$pf",'alert=0','update=0' -Encoding UTF8; if($running){ $running | Stop-Process -ErrorAction Stop; Start-Sleep 1 }; Copy-Item D:\Voluma\dist\Voluma.exe "$t\Voluma.exe"; $p=Start-Process "$t\Voluma.exe" "--data $t\d" -PassThru
function Linked($n){ (Test-Path "$pf\$n") -and ((Get-Item "$pf\$n" -Force).Attributes -band 1024) }
function Batch($tag,$us,$count){ $okN=0; $lk=0; for($i=0;$i -lt $count;$i++){ if([Sim]::Install("$pf\$tag$i",$us)){ $okN++ }; Start-Sleep -m 15 }; Start-Sleep -m 200; for($i=0;$i -lt $count;$i++){ if((Linked "$tag$i") -and (Test-Path "$ap\$tag$i\data\a.bin")){ $lk++ } }; "  $tag 间隔 $us 微秒：安装成功 $okN/$count，当场换盘 $lk/$count"; $script:r=@($okN,$lk) }
  Attach $p.Id; Check '首页是空间分析' (Id 'NavDisk').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected; Check '索引就绪' (Wait-Text '个对象　·　实时' 25)
  $nav=@((El) | Where-Object { $_.Cached.ControlType.ProgrammaticName -match 'RadioButton' -and $_.Cached.Name -in '空间分析','缓存迁移','写入防护','应用安装','垃圾清理','内存优化' } | ForEach-Object { $_.Cached.Name })
  Check '空间分析第一，垃圾清理紧邻内存优化上方' (($nav -join '|') -eq '空间分析|缓存迁移|写入防护|应用安装|垃圾清理|内存优化')
  Hit '^设置$'
  $sw=(El) | ? { $_.Cached.Name -eq '自动安装到其他磁盘' -and $_.Cached.ControlType.ProgrammaticName -match 'CheckBox' } | select -First 1; Check '默认关闭' ($sw.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'Off'); [void][Sim]::Install("$pf\Before",20000); Start-Sleep -m 300; Check '关闭时不换盘' (-not (Linked 'Before'))
  Press $sw '开关'; Start-Sleep 1; Check '设置已保存' ((gc "$t\d\settings.txt") -contains 'divert=1')
  Batch 'Tight' 0 20; $tight=$r; Batch 'Inno' 1000 20; $innoResults=$r; Batch 'Slow' 20000 10; $slowResults=$r; Check '全部安装均未出错' ($tight[0]+$innoResults[0]+$slowResults[0] -eq 50); Check '间隔 1 毫秒以上当场换盘不低于九成' ($innoResults[1] -ge 18 -and $slowResults[1] -ge 9)
  [void][Sim]::Install("$pf\Microsoft Test",20000); New-Item -ItemType Directory "$pf\OldApp\v2" | Out-Null; Set-Content "$pf\OldApp\v2\x" 1; New-Item -ItemType Directory "$pf\新建文件夹" | Out-Null; Start-Sleep -m 300; Check '系统组件、已有应用、手动新建文件夹不受影响' (-not (Linked 'Microsoft Test') -and -not (Linked 'OldApp') -and -not (Linked 'OldApp\v2') -and -not (Linked '新建文件夹'))
  New-Item -ItemType Directory -Path "$ap\Taken","$t\untouched","$ap\Occupied" | Out-Null
  Set-Content -LiteralPath "$ap\Occupied\data.txt" -Value 'original'
  New-Item -ItemType Junction -Path "$ap\Foreign" -Target "$t\untouched" | Out-Null
  $acl=(Get-Acl -LiteralPath "$ap\Taken").Sddl
  [void][Sim]::Install("$pf\Taken",20000)
  [void][Sim]::Install("$pf\Foreign",20000)
  [void][Sim]::Install("$pf\RestoreMe",20000)
  [void][Sim]::Install("$pf\Occupied",20000)
  New-Item -ItemType Directory -Path "$ap\DelayTaken","$t\DelayTaken" | Out-Null
  Set-Content -LiteralPath "$t\DelayTaken\app.exe" -Value 'later'
  Move-Item -LiteralPath "$t\DelayTaken" -Destination "$pf\DelayTaken"
  Start-Sleep -Milliseconds 400
  Check '同名空目录权限和内容均未改变' ((Get-Acl -LiteralPath "$ap\Taken").Sddl -eq $acl -and !(Get-ChildItem -LiteralPath "$ap\Taken") -and (Test-Path -LiteralPath "$ap\Taken (2)\app.exe"))
  Check '同名链接的目标未被写入' (!(Get-ChildItem -LiteralPath "$t\untouched") -and (Test-Path -LiteralPath "$ap\Foreign (2)\app.exe"))
  # 肯定赶不上：先建好内容再改名进来
  New-Item -ItemType Directory "$t\Late" | Out-Null; [IO.File]::WriteAllBytes("$t\Late\a.bin",(New-Object byte[] 3MB)); Move-Item "$t\Late" "$pf\Late"; $busy=[IO.File]::Open("$pf\Late\a.bin",'Open','Read','Read')
  New-Item -ItemType Directory "$pf\Cancelled" | Out-Null; Start-Sleep -m 400; $c0=Linked 'Cancelled'; [IO.Directory]::Delete("$pf\Cancelled")
  Start-Sleep 36; Check '应用使用中时不迁移' (-not (Linked 'Late') -and (Test-Path "$pf\Late\a.bin")); $busy.Dispose(); $ok=$false; for($i=0;$i -lt 60 -and -not $ok;$i++){ Start-Sleep 1; $ok=(Linked 'Late') -and (Get-Item "$ap\Late\a.bin" -EA 0).Length -eq 3MB }; Check "没赶上的装完后自动迁移，$i 秒" $ok; if(-not $ok){ '  待处理：'; gc "$t\d\divert.txt" -EA 0; gc "$t\d\monitor-log.txt" -Encoding UTF8 -Tail 25 }
  $m=gc "$t\d\moved.tsv" -Encoding UTF8; Check '已记录，可还原' (@($m | sls '\\Inno\d').Count -ge 18); Check '取消安装后不留空目录' ($c0 -and -not (Test-Path "$ap\Cancelled") -and -not ($m | sls 'Cancelled')); Check '目标权限与 Program Files 一致' ((Get-Acl "$ap\Inno0").AreAccessRulesProtected)
  Check '同名非空目录内容保留' ((Get-Content -LiteralPath "$ap\Occupied\data.txt") -eq 'original' -and (Test-Path -LiteralPath "$ap\Occupied (2)\app.exe"))
  Check '延后迁移也避开同名目录' (!(Get-ChildItem -LiteralPath "$ap\DelayTaken") -and (Get-Content -LiteralPath "$ap\DelayTaken (2)\app.exe") -eq 'later')
  $missing=@(0..19 | Where-Object { !(Linked "Tight$_") -or !(Test-Path -LiteralPath "$ap\Tight$_\data\a.bin") })
  Check '零间隔安装最终全部换盘且文件完整' ($missing.Count -eq 0)
  Hit '^应用安装$'
  Check '安装页显示已开启' (Wait-Text '^自动安装到其他磁盘　已开启$' 6)
  Check '安装页提供还原按钮' ([bool]((El) | Where-Object { $_.Cached.Name -eq '还原 RestoreMe' }))
  Hit '^还原 RestoreMe$'
  if(-not (Wait-Text '^请先关闭应用' 5)){ throw '未显示还原确认' }
  Press (Id 'AskYes') '还原'
  for($i=0;$i -lt 20 -and (Linked 'RestoreMe');$i++){ Start-Sleep 1 }
  Start-Sleep 3
  Check '开关开启时仍可还原且不会再次迁走' (!(Linked 'RestoreMe') -and (Test-Path -LiteralPath "$pf\RestoreMe\app.exe") -and !(Test-Path -LiteralPath "$ap\RestoreMe") -and !((Get-Content -LiteralPath "$t\d\divert.txt" -ErrorAction SilentlyContinue) -match 'RestoreMe'))
  New-Item -ItemType Directory -Path "$t\Pending" | Out-Null
  Set-Content -LiteralPath "$t\Pending\app.exe" -Value 'pending'
  Move-Item -LiteralPath "$t\Pending" -Destination "$pf\Pending"
  Start-Sleep 4
  Check '未完成的迁移已排队' ([bool]((Get-Content -LiteralPath "$t\d\divert.txt") -match 'Pending'))
  Hit '^设置$'; Hit '^自动安装到其他磁盘$'; Start-Sleep 1; [void][Sim]::Install("$pf\After",20000); Start-Sleep -m 300; Check '关闭后立即停止' (-not (Linked 'After') -and ((gc "$t\d\settings.txt") -contains 'divert=0'))
  Check '关闭后取消排队' (!((Get-Content -LiteralPath "$t\d\divert.txt") -match 'Pending') -and !(Linked 'Pending'))
  if(Test-Path "$t\d\error-log.txt"){ Get-Content -LiteralPath "$t\d\error-log.txt"; throw '应用运行时异常' }
} finally {
  if($p -and -not $p.HasExited){ $p.Kill(); [void]$p.WaitForExit(5000) }
  if($busy){ $busy.Dispose() }
  Start-Sleep 2
  if($running -and $running.HasExited){ Start-Process -FilePath 'D:\Voluma\Voluma.exe' -ArgumentList '--tray' -WindowStyle Hidden }
  $dir=Get-Item -LiteralPath $t -Force
  if($dir.Parent.FullName -ne $tests.FullName -or $dir.Name -notmatch '^iv-[0-9a-f]{32}$' -or ($dir.Attributes -band 1024)){ throw '测试目录异常，停止清理' }
  foreach($folder in $pf,$ap){
    $parent=Get-Item -LiteralPath $folder -Force
    if($parent.Parent.FullName -ne $dir.FullName -or ($parent.Attributes -band 1024)){ throw '链接父目录异常' }
    foreach($child in Get-ChildItem -LiteralPath $folder -Directory -Force){
      if($child.Attributes -band 1024){ [IO.Directory]::Delete($child.FullName) }
    }
  }
  if(Get-ChildItem -LiteralPath $dir.FullName -Recurse -Force | Where-Object { $_.Attributes -band 1024 }){ throw '测试目录仍含链接，停止清理' }
  Remove-Item -LiteralPath $dir.FullName -Recurse -Force
}
'DIVERTDONE'
