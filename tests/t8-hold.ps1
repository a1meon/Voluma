# 占用 800 MB 后闲置；收到信号后核对内容并写出结果
param($d)
$b=New-Object byte[] 800MB; $r=New-Object Random 7; $c=New-Object byte[] 1MB; $r.NextBytes($c); for($i=0;$i -lt 800;$i++){ [Buffer]::BlockCopy($c,0,$b,$i*1MB,1MB) }; Set-Content "$d\ready" 1
while(-not (Test-Path "$d\go")){ Start-Sleep -m 200 }; $s=[Security.Cryptography.SHA1]::Create(); $h=[BitConverter]::ToString($s.ComputeHash($b)); for($i=0;$i -lt 800;$i++){ [void]$s.TransformBlock($c,0,1MB,$null,0) }; [void]$s.TransformFinalBlock($c,0,0); Set-Content "$d\out" ($h -eq [BitConverter]::ToString($s.Hash))
