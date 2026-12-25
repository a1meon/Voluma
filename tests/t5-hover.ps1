# 真实移动鼠标约 3 秒，检查悬浮框是否跟随；结束后鼠标放回原处
. D:\Voluma\tests\ui.ps1
Add-Type -ReferencedAssemblies System.Drawing @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text;
public static class H {
 public struct R { public int L,T,Rt,B; } public struct P { public int X,Y; } delegate bool CB(IntPtr h, IntPtr l);
 [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y); [DllImport("user32.dll")] public static extern bool GetCursorPos(out P p); [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(P p); [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out int pid); [DllImport("user32.dll")] static extern bool EnumWindows(CB c,IntPtr l); [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h); [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out R r);
 [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr a,int x,int y,int w,int c,uint f); public static void Top(IntPtr h,bool on){ SetWindowPos(h,new IntPtr(on?-1:-2),0,0,0,0,0x13); }
 public static R? Tip(int pid, IntPtr main){ R? o=null; EnumWindows((h,l)=>{ int p; GetWindowThreadProcessId(h,out p); R r; if(p==pid && h!=main && IsWindowVisible(h) && GetWindowRect(h,out r) && r.Rt-r.L>30 && r.Rt-r.L<700 && r.B-r.T>20 && r.B-r.T<200) o=r; return true; },IntPtr.Zero); return o; }
}
'@
[void][H]::SetProcessDPIAware(); Start-Process D:\Voluma\Voluma.exe; Start-Sleep 2; $p=Get-Process Voluma | ? { $_.MainWindowHandle -ne 0 } | select -First 1; Attach $p.Id; Hit '^空间分析$'; [void](Wait-Text '个文件　·　刚刚' 15)
$m=$root.FindFirst('Descendants',(New-Object Windows.Automation.PropertyCondition $A::NameProperty,'空间占用树图，数据与下方表格相同')); $q=$m.Current.BoundingRectangle; $o=New-Object H+P; [void][H]::GetCursorPos([ref]$o); $w=New-Object H+R; [void][H]::GetWindowRect($p.MainWindowHandle,[ref]$w)
Start-Sleep 2; [H]::Top($p.MainWindowHandle,$true); $n=0; $bad=0; $seen=@()
try { foreach($f in @(0.04,0.2),@(0.05,0.25),@(0.06,0.3),@(0.08,0.4),@(0.2,0.3),@(0.5,0.3),@(0.6,0.5),@(0.75,0.7),@(0.98,0.3),@(0.98,0.97)) {
  $x=[int]($q.X+$q.Width*$f[0]); $y=[int]($q.Y+$q.Height*$f[1]); [void][H]::SetCursorPos($x,$y); Start-Sleep -m 330; $pt=New-Object H+P; $pt.X=$x; $pt.Y=$y; $id=0; [void][H]::GetWindowThreadProcessId([H]::WindowFromPoint($pt),[ref]$id); if($id -ne $p.Id){ "鼠标处被别的窗口挡住"; continue }
  $c=New-Object H+P; [void][H]::GetCursorPos([ref]$c); if([math]::Abs($c.X-$x)+[math]::Abs($c.Y-$y) -gt 3){ "$($f -join ',') 鼠标被移到 $($c.X-$x),$($c.Y-$y)，此点作废"; continue }; $t=[H]::Tip($p.Id,$p.MainWindowHandle); $n++; if(-not $t){ $bad++; "无提示框 $($f -join ',')"; continue }; $dx=[math]::Max([math]::Max($t.L-$x,$x-$t.Rt),0); $dy=[math]::Max([math]::Max($t.T-$y,$y-$t.B),0); $in=$t.L -ge $w.L -and $t.Rt -le $w.Rt -and $t.B -le $w.B; "$($f -join ',') 距鼠标 $dx,$dy 在窗口内 $in"; if($dx -gt 45 -or $dy -gt 45 -or -not $in -or ($dx -eq 0 -and $dy -eq 0)){ $bad++ } }
  [void][H]::SetCursorPos($w.L+300,$w.T+20); Start-Sleep -m 300; Check '移出后消失' (-not [H]::Tip($p.Id,$p.MainWindowHandle)) } finally { [H]::Top($p.MainWindowHandle,$false); [void][H]::SetCursorPos($o.X,$o.Y) }
Check "悬浮框跟随鼠标 $($n-$bad)/$n" ($n -ge 6 -and $bad -eq 0); 'HOVERDONE'
