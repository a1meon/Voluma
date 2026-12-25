# 垃圾清理：把临时目录和应用数据目录指到自建文件夹，核对删了什么、留了什么。清单里出现自建以外的已勾选项目时中止。
. D:\Voluma\tests\ui.ps1; $ErrorActionPreference='Stop'
$tests=(Get-Item -LiteralPath $PSScriptRoot).FullName
if($tests -ne 'D:\Voluma\tests' -or ((Get-Item -LiteralPath $tests).Attributes -band 1024)){ throw '测试目录异常' }
$t=Join-Path $tests ('jk-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $t | Out-Null
$k1=$k2=$p=$null
$running=Get-Process -Name Voluma -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq 'D:\Voluma\Voluma.exe' }
$e0=$env:TEMP,$env:TMP,$env:LOCALAPPDATA,$env:APPDATA
try {
$L="$t\Local"; $R="$t\Roaming"; $tempDir="$L\Temp"; $old=(Get-Date).AddDays(-30)
function F($p,$mb){ New-Item -ItemType Directory (Split-Path $p) -Force | Out-Null; [IO.File]::WriteAllBytes($p,(New-Object byte[] ($mb*1MB))) }
function Age($p){ $l=@(Get-ChildItem -LiteralPath $p -Recurse -Force -EA 0 | ? { -not ($_.Attributes -band 1024) }) + (Get-Item -LiteralPath $p -Force); foreach($i in ($l | sort { $_.FullName.Length } -Descending)){ $ro=$i.Attributes -band 1; if($ro){ $i.Attributes='Normal' }; $i.CreationTime=$old; $i.LastWriteTime=$old; if($ro){ $i.Attributes='ReadOnly' } } }
F "$t\victim\keep.bin" 1; F "$tempDir\old1\sub\a.bin" 3; F "$tempDir\ro.tmp" 1; (Get-Item "$tempDir\ro.tmp").Attributes='ReadOnly'; F "$tempDir\mixed\a.bin" 1; F "$tempDir\mixed\deep\new.bin" 1; F "$tempDir\extracted\a.bin" 1; F "$tempDir\fresh.tmp" 1; F "$tempDir\inner\a.bin" 1; New-Item -ItemType Junction -Path "$tempDir\inner\j","$tempDir\toplink" -Target "$t\victim" | Out-Null; F "$tempDir\locked\a.bin" 1; F "$tempDir\locked\b.bin" 1
Age "$tempDir\old1"; Age "$tempDir\ro.tmp"; Age "$tempDir\mixed\a.bin"; Age "$tempDir\inner"; $j=Get-Item "$tempDir\inner\j" -Force; $j.CreationTime=$old; $j.LastWriteTime=$old; (Get-Item "$tempDir\inner").LastWriteTime=$old; (Get-Item "$t\victim").CreationTime=$old; Age "$tempDir\locked"; (Get-Item "$tempDir\extracted\a.bin").LastWriteTime=$old; (Get-Item "$tempDir\extracted").LastWriteTime=$old
F "$R\TestApp\Cache\Cache_Data\data_1" 60; F "$R\TestApp\Local Storage\db" 1; F "$R\TestApp\Cookies" 1; F "$R\BusyApp\Cache\Cache_Data\index" 60; F "$L\CrashDumps\x.dmp" 2; F "$L\D3DSCache\s.bin" 2
$k1=[IO.File]::Open("$tempDir\locked\a.bin",'Open','Read','None'); $k2=[IO.File]::Open("$R\BusyApp\Cache\Cache_Data\index",'Open','Read','Read'); New-Item -ItemType Directory "$t\d" | Out-Null; Set-Content "$t\d\settings.txt" 'builtin=0',"cache=$t\cache","install=$t\apps",'alert=0','update=0' -Encoding UTF8
if($running){ $running | Stop-Process -ErrorAction Stop; Start-Sleep 1 }; $env:TEMP=$tempDir; $env:TMP=$tempDir; $env:LOCALAPPDATA=$L; $env:APPDATA=$R; Copy-Item D:\Voluma\dist\Voluma.exe "$t\Voluma.exe"
$p=Start-Process "$t\Voluma.exe" "--data $t\d" -PassThru; $env:TEMP,$env:TMP,$env:LOCALAPPDATA,$env:APPDATA=$e0
function Boxes { @((El) | ? { $_.Cached.Name -match '^选择 ' }) }
  Attach $p.Id; Hit '^垃圾清理$'; if(-not (Wait-Text '^已选 \d+ 项' 25)){ throw '垃圾清理扫描未完成' }; 'PASS 垃圾清理页'; foreach($b in Boxes){ if($b.Cached.Name -match '系统|更新|回收站'){ $q=$b.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern); if($q.Current.ToggleState -eq 'On'){ $q.Toggle() } } }; Start-Sleep -m 400
  $st=@{}; foreach($b in Boxes){ $st[$b.Cached.Name -replace '^选择 ']="$($b.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState) $($b.Current.IsEnabled)" }; $st.GetEnumerator() | % { "  $($_.Key) = $($_.Value)" }
  Check '使用中的应用不可勾选' ($st['BusyApp'] -eq 'Off False'); Check '着色器缓存默认不勾选' ($st['显卡着色器缓存'] -eq 'Off True'); $on=@($st.Keys | ? { $st[$_] -match '^On' }); $extra=@($on | ? { $_ -notin '临时文件','应用崩溃转储与错误报告','TestApp' }); if($extra -or $on.Count -ne 3){ throw "勾选项不符，已中止：$($on -join '、')" }
  Hit '^一键清理$'; Check '删除前确认' (Wait-Text '^永久删除，无法恢复$' 4); Press (Id 'AskNo') '取消'; Start-Sleep -m 500; Check '取消后未删除' ((Test-Path "$tempDir\old1\sub\a.bin") -and (Test-Path "$R\TestApp\Cache\Cache_Data\data_1"))
  Hit '^一键清理$'; [void](Wait-Text '^永久删除，无法恢复$' 4); Press (Id 'AskYes') '清理'; Check '显示清理结果' (Wait-Text '已清理 \d+ MB' 15); (El) | % { $_.Cached.Name } | sls '已清理' | select -First 1
  Check '旧临时文件已删除（含只读）' (-not (Test-Path "$tempDir\old1") -and -not (Test-Path "$tempDir\ro.tmp")); Check '含新文件的旧文件夹保留' ((Test-Path "$tempDir\mixed\a.bin") -and (Test-Path "$tempDir\mixed\deep\new.bin")); Check '新解压的旧文件保留' (Test-Path "$tempDir\extracted\a.bin"); Check '新文件保留' (Test-Path "$tempDir\fresh.tmp")
  Check '链接指向的内容未受影响' ((Get-Item "$t\victim\keep.bin").Length -eq 1MB); Check '锁定的文件跳过' ((Test-Path "$tempDir\locked\a.bin") -and -not (Test-Path "$tempDir\locked\b.bin")); Check '应用缓存已清空，登录与数据保留' (-not (Test-Path "$R\TestApp\Cache\Cache_Data\data_1") -and (Test-Path "$R\TestApp\Cookies") -and (Test-Path "$R\TestApp\Local Storage\db"))
  Check '使用中的应用缓存保留' (Test-Path "$R\BusyApp\Cache\Cache_Data\index"); Check '未勾选的保留' (Test-Path "$L\D3DSCache\s.bin"); Check '崩溃转储已删除' (-not (Test-Path "$L\CrashDumps\x.dmp"))
  $o="$t\d\elev.txt"; Start-Process "$t\Voluma.exe" "junk none `"$o`" --data $t\d" -Verb RunAs -WindowStyle Hidden -Wait; Check '提权清理通道可用，且不接受其他名称' ((gc $o) -eq '0|0|0'); if(Test-Path "$t\d\error-log.txt"){ gc "$t\d\error-log.txt" }
} finally {
  $env:TEMP,$env:TMP,$env:LOCALAPPDATA,$env:APPDATA=$e0
  if($k1){ $k1.Dispose() }; if($k2){ $k2.Dispose() }
  if($p -and -not $p.HasExited){ $p.Kill(); [void]$p.WaitForExit(5000) }
  if($running -and $running.HasExited){ Start-Process -FilePath 'D:\Voluma\Voluma.exe' -ArgumentList '--tray' -WindowStyle Hidden }
  Start-Sleep 2
  $dir=Get-Item -LiteralPath $t -Force
  if($dir.Parent.FullName -ne $tests -or $dir.Name -notmatch '^jk-[0-9a-f]{32}$' -or ($dir.Attributes -band 1024)){ throw '测试目录异常，停止清理' }
  foreach($link in "$tempDir\inner\j","$tempDir\toplink"){
    if((Get-Item -LiteralPath $link -Force -ErrorAction SilentlyContinue).Attributes -band 1024){ [IO.Directory]::Delete($link) }
  }
  if(Get-ChildItem -LiteralPath $dir.FullName -Recurse -Force | Where-Object { $_.Attributes -band 1024 }){ throw '测试目录仍含链接，停止清理' }
  Remove-Item -LiteralPath $dir.FullName -Recurse -Force
}
'JUNKDONE'
