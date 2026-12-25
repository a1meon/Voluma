# 用无障碍接口点真实窗口的公共函数
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,WindowsBase
$A=[Windows.Automation.AutomationElement]; $cli='D:\Voluma\tests\voluma-cli.exe'
function Attach($id){ for($i=0;$i -lt 60;$i++){ $script:root=$A::RootElement.FindFirst('Children',(New-Object Windows.Automation.AndCondition (New-Object Windows.Automation.PropertyCondition $A::ProcessIdProperty,$id),(New-Object Windows.Automation.PropertyCondition $A::NameProperty,'Voluma'))); if($root -and $root.FindFirst('Descendants',(New-Object Windows.Automation.PropertyCondition $A::NameProperty,'缓存迁移'))){ Start-Sleep -m 300; return }; Start-Sleep -m 200 }; 'FAIL 没有窗口' }
$cr=New-Object Windows.Automation.CacheRequest; foreach($x in $A::NameProperty,$A::ControlTypeProperty,$A::IsOffscreenProperty){ $cr.Add($x) }
function El { $c=$cr.Activate(); try { ,$root.FindAll('Descendants',[Windows.Automation.Condition]::TrueCondition) } finally { $c.Dispose() } }
function Wait-Text($rx,$sec=12){ $t=[Diagnostics.Stopwatch]::StartNew(); do { foreach($e in (El)){ if($e.Cached.Name -match $rx -and -not $e.Cached.IsOffscreen){ return $true } }; Start-Sleep -m 150 } while($t.Elapsed.TotalSeconds -lt $sec); $false }
function Press($e,$n){ if(-not $e){ "FAIL 找不到 $n"; return }; $o=$null; if($e.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern,[ref]$o)){ $o.Invoke() } elseif($e.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern,[ref]$o)){ $o.Toggle() } else { $e.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() }; Start-Sleep -m 350 }
function Hit($rx){ Press ((El) | ? { $_.Cached.Name -match $rx -and $_.Cached.ControlType.ProgrammaticName -match 'Button|CheckBox|DataItem|ListItem|HeaderItem' } | select -First 1) $rx }
function Id($id){ $root.FindFirst('Descendants',(New-Object Windows.Automation.PropertyCondition $A::AutomationIdProperty,$id)) }
function Rows { @((El) | ? { $_.Cached.ControlType.ProgrammaticName -match 'DataItem|ListItem' } | % { $_.Cached.Name }) }
function Find($q){ (Id 'Find').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($q); Start-Sleep -m 700 }
function Check($n,$ok){ "$(if($ok){'PASS'}else{'FAIL'}) $n" }
