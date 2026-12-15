# 前台窗口探针：输出一行 JSON，供 pet-watch.mjs 调用。
# 每次调用都会重新编译 Add-Type（约 200-300ms），换来的是不依赖任何第三方模块。
#Requires -Version 5.1
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }

Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;

public static class PetWatchWin32 {
  [StructLayout(LayoutKind.Sequential)]
  public struct RECT { public int Left, Top, Right, Bottom; }
  [StructLayout(LayoutKind.Sequential)]
  public struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO li);
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
  [DllImport("kernel32.dll")] public static extern ulong GetTickCount64();

  public static string Title(IntPtr h) {
    var sb = new StringBuilder(1024);
    GetWindowText(h, sb, sb.Capacity);
    return sb.ToString();
  }
  public static ulong IdleMs() {
    var li = new LASTINPUTINFO();
    li.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
    if (!GetLastInputInfo(ref li)) return 0;
    ulong now = GetTickCount64();
    ulong last = li.dwTime;
    if (now < last) return 0;
    return now - last;
  }
}
'@

$h = [PetWatchWin32]::GetForegroundWindow()
if ($h -eq [IntPtr]::Zero) {
  [ordered]@{ ok = $false; reason = 'no-foreground-window' } | ConvertTo-Json -Compress
  exit 0
}

$title = [PetWatchWin32]::Title($h)
$procId = [uint32]0
[void][PetWatchWin32]::GetWindowThreadProcessId($h, [ref]$procId)

$exe = ''
$exePath = ''
try {
  $p = Get-Process -Id $procId -ErrorAction Stop
  $exe = $p.ProcessName
  $exePath = $p.Path
} catch { }

$rect = New-Object PetWatchWin32+RECT
$full = $false
if ([PetWatchWin32]::GetWindowRect($h, [ref]$rect)) {
  $sw = [PetWatchWin32]::GetSystemMetrics(0)
  $sh = [PetWatchWin32]::GetSystemMetrics(1)
  $w = $rect.Right - $rect.Left
  $hh = $rect.Bottom - $rect.Top
  $full = ($rect.Left -le 0 -and $rect.Top -le 0 -and $w -ge $sw -and $hh -ge $sh)
}

[ordered]@{
  ok         = $true
  pid        = [int]$procId
  exe        = $exe
  exePath    = $exePath
  title      = $title
  fullscreen = $full
  idleSec    = [int]([PetWatchWin32]::IdleMs() / 1000)
} | ConvertTo-Json -Compress
