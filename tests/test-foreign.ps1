# 模拟别人的电脑：虚拟一块磁盘，放各种典型内容，检查识别结果
$t='D:\Voluma\tests\fake'; $x='X:'; if((Test-Path $t) -or (Test-Path "$x\")){ throw '残留' }
function Big($p,$mb=120){ $f="$t\$p"; New-Item -ItemType Directory (Split-Path $f) -Force | Out-Null; $s=[IO.File]::Create($f); $s.SetLength($mb*1MB); $s.Close() }
function Small($p,$c='x'){ $f="$t\$p"; New-Item -ItemType Directory (Split-Path $f) -Force | Out-Null; Set-Content -LiteralPath $f $c }
Big 'MyChat\WeChat Files\wxid_a\FileStorage\v.mp4'
Small 'Projects3D\Shooter\Shooter.uproject'; Big 'Projects3D\Shooter\Content\m.uasset'
Big 'UnityStuff\Assets\a.fbx'; Small 'UnityStuff\ProjectSettings\p.asset'
Small 'SteamLibrary\steamapps\appmanifest_1.acf' '"name" "Hollow Test"  "installdir" "HT"'; Big 'SteamLibrary\steamapps\common\HT\data.pak'
Small 'Games\IndieX\UnityPlayer.dll'; Big 'Games\IndieX\data.assets'
Small 'py\pyvenv.cfg'; Big 'py\Lib\torch.pyd'
Small 'code\shop\package.json'; Big 'code\shop\node_modules\big.js'
Big 'vm\win11.vhdx'; Big 'Movies\a.mkv'; Big 'LLM\qwen.gguf'; Big 'camera\DCIM\1.jpg'; Big 'BaiduNetdiskDownload\x.zip'; Big 'zzz\blob.xyz'
subst $x $t; New-Item -ItemType Directory 'D:\Voluma\tests\fakedata' -Force | Out-Null
try { $c='D:\Voluma\tests\voluma-cli.exe'; & $c scan X --data D:\Voluma\tests\fakedata; $o=(& $c disk X 0 --data D:\Voluma\tests\fakedata) } finally { subst $x /d }
$cat=''; $r=@{}; foreach($l in $o){ if($l -match '^### (.+?)  '){ $cat=$matches[1] } elseif($l -match 'GB  (.+?) \| (.*?) \| '){ $r[$matches[1]]="$cat | $($matches[2])" } }
function Check($n,$k,$w){ if($r[$k] -like $w){"PASS $n → $($r[$k])"}else{"FAIL $n → $($r[$k])"} }
Check 微信 '微信聊天文件' '用户文件*'; Check Unreal工程 'Projects3D' '*Unreal 工程'; Check Unity工程 'UnityStuff' '*Unity 工程'; Check Steam游戏 'Hollow Test' '游戏 | Steam*'; Check 普通游戏 'IndieX' '游戏*'
Check Python环境 'py' '*Python 虚拟环境'; Check 代码项目 'code' '*代码项目'; Check 虚拟机 'vm' '*虚拟机磁盘'; Check 视频 'Movies' '用户文件*视频*'; Check AI模型 'LLM' '开发与 AI*'; Check 相机 'camera' '*相机*'; Check 网盘 '百度网盘下载' '用户文件*'; Check 未知内容如实显示 'zzz' '用户文件 | 文件夹'
$o | ? { $_ -match '^识别|zzz' }
cmd /c rd /s /q $t; cmd /c rd /s /q D:\Voluma\tests\fakedata
