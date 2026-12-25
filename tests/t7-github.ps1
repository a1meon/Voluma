# 真实增量更新：下载线上的旧版本，在独立目录里升级到最新发行版，核对只取补丁、结果一致、无残留
param([ValidatePattern('^\d+\.\d+\.\d+$')][string]$From='2.3.0',[string]$SourceHash='')
. D:\Voluma\tests\ui.ps1; [Net.ServicePointManager]::SecurityProtocol='Tls12'; $b='https://github.com/a1meon/Voluma/releases'; $ErrorActionPreference='Stop'
$testDir=Get-Item -LiteralPath $PSScriptRoot
if($testDir.FullName -ne 'D:\Voluma\tests' -or ($testDir.Attributes -band 1024)){throw '测试目录异常'}
$t=Join-Path $testDir.FullName 'gh'
if(Test-Path -LiteralPath $t){ throw '已有同名测试目录，停止' }
$running=Get-Process -Name Voluma -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq 'D:\Voluma\Voluma.exe' }
$s=$null
try {
  New-Item -ItemType Directory "$t\d" -Force | Out-Null
$ProgressPreference='SilentlyContinue'; Invoke-WebRequest "$b/download/v$From/Voluma.exe" -OutFile "$t\Voluma.exe" -UseBasicParsing
if($SourceHash -and (Get-FileHash -LiteralPath "$t\Voluma.exe").Hash -ne $SourceHash){throw '旧版程序的校验值不符'}
if((Get-Item -LiteralPath "$t\Voluma.exe").VersionInfo.FileVersion -ne "$From.0"){ throw '下载的旧版版本号不符' }
Set-Content "$t\d\settings.txt" 'builtin=0',"cache=$t\cache","install=$t\apps",'alert=0' -Encoding UTF8; if($running){ $running | Stop-Process -ErrorAction Stop; Start-Sleep 1 }; $p=Start-Process "$t\Voluma.exe" "--data $t\d" -PassThru
  Attach $p.Id; Hit '^设置$'; Hit '^检查更新$'; Check '发现新版本，显示增量大小' (Wait-Text '^可更新到 .+增量 \d+ KB' 25); (El) | % { $_.Cached.Name } | sls '^可更新到' | select -First 1; Hit '^更新并重启$'; $ok=$p.WaitForExit(60000); Check '下载补丁并重启' $ok; Start-Sleep 3
  $n=Get-Process -Name Voluma -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$t\Voluma.exe" -and $_.MainWindowHandle -ne 0 } | select -First 1; Check '新版本已运行' ([bool]$n); if($n){ Attach $n.Id; Hit '^设置$'; Hit '^检查更新$'; Check '更新后为最新版本' (Wait-Text '^已是最新版本$' 25) }; $h=(Get-FileHash "$t\Voluma.exe").Hash; Check '与发行文件一致' ($h -eq (Get-FileHash D:\Voluma\dist\release\Voluma.exe).Hash); Check '目录只剩一个程序文件' (@(Get-ChildItem $t -File).Count -eq 1) }
finally {
  if($s -and !$s.HasExited){ Stop-Process -Id $s.Id -Force }
  Get-Process -Name Voluma -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$t\Voluma.exe" -and $_.MainWindowHandle -ne 0 } | Stop-Process -Force -ErrorAction SilentlyContinue
  Start-Sleep 2
  if($running -and $running.HasExited){ Start-Process -FilePath 'D:\Voluma\Voluma.exe' -ArgumentList '--tray' -WindowStyle Hidden }
  $dir=Get-Item -LiteralPath $t -Force
  if($dir.Parent.FullName -ne $testDir.FullName -or $dir.Name -ne 'gh' -or ($dir.Attributes -band 1024)){ throw '测试目录异常，停止清理' }
  if(Get-ChildItem -LiteralPath $dir.FullName -Recurse -Force | Where-Object { $_.Attributes -band 1024 }){ throw '测试目录含链接，停止清理' }
  Remove-Item -LiteralPath $dir.FullName -Recurse -Force
}
'GHDONE'
