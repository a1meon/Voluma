# 准备发行版附件到 dist\release：Voluma.exe 和各旧版本的差异补丁。旧版程序临时从 GitHub 下载，用完即删。
$ErrorActionPreference = 'Stop'; [Net.ServicePointManager]::SecurityProtocol = 'Tls12'; $d = $PSScriptRoot; $o = "$d\dist\release"; $repo = 'https://github.com/a1meon/Voluma'
& "$d\build.ps1"; $now = [version]((Get-Item "$d\dist\Voluma.exe").VersionInfo.FileVersion -replace '\.0$', '')
if (Test-Path $o) { Remove-Item $o -Recurse -Force }; New-Item -ItemType Directory $o | Out-Null; Copy-Item "$d\dist\Voluma.exe" $o
# 2.2.0 起支持增量更新；只为最近 5 个版本生成补丁
$tags = git ls-remote --tags --refs $repo | % { ($_ -split '/v')[-1] } | ? { $_ -match '^\d+\.\d+\.\d+$' } | % { [version]$_ } | ? { $_ -ge [version]'2.2.0' -and $_ -lt $now } | sort -Descending | select -First 5
foreach ($v in $tags) { $t = "$o\old.tmp"; try { Invoke-WebRequest "$repo/releases/download/v$v/Voluma.exe" -OutFile $t -UseBasicParsing; & "$d\tests\voluma-cli.exe" patch $t "$o\Voluma.exe" "$o\Voluma-$v.patch" | Out-Null; if ($LASTEXITCODE) { throw "补丁生成失败：$v" } } finally { Remove-Item $t -EA 0 } }
Get-ChildItem $o | select Name, Length; (Get-FileHash "$o\Voluma.exe").Hash.ToLower()
