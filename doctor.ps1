<#
Diagnose "my live wallpaper is gone".

Only ONE app can own the desktop wallpaper layer. Every time this wallpaper has
vanished, the cause was another live-wallpaper app grabbing that layer first at
login -- not a bug in the embed. This script finds those squatters, evicts them,
and reports whether we are actually embedded.

    powershell -ExecutionPolicy Bypass -File doctor.ps1
    powershell -ExecutionPolicy Bypass -File doctor.ps1 -Fix
    powershell -ExecutionPolicy Bypass -File doctor.ps1 -Fix -RemoveAutostart

-Fix             kill the squatters now
-RemoveAutostart also delete their HKCU Run entries so they stop coming back at
                 boot (the values are printed first so you can restore them)
#>
param(
    [switch]$Fix,
    [switch]$RemoveAutostart
)

Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public class DoctorWin32 {
    [DllImport("user32.dll", CharSet=CharSet.Auto)]
    public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

    [DllImport("user32.dll", CharSet=CharSet.Auto)]
    public static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);

    [DllImport("user32.dll", CharSet=CharSet.Auto)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet=CharSet.Auto)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    public struct RECT { public int Left, Top, Right, Bottom; }
}
"@

$WINDOW_TITLE = "url-wallpaper-host"
$RUN_KEY = "HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run"

# Kill order matters for Lively: the watchdog respawns the player, so the
# watchdog has to die first or you evict it and it comes straight back.
$squatters = @(
    @{ Process = "Lively.Watchdog";        Label = "Lively Wallpaper (watchdog)" }
    @{ Process = "Lively.Player.WebView2"; Label = "Lively Wallpaper (player)" }
    @{ Process = "Lively";                 Label = "Lively Wallpaper" }
    @{ Process = "wallpaper32";            Label = "Wallpaper Engine" }
    @{ Process = "wallpaper64";            Label = "Wallpaper Engine" }
    # The parked C#/WebView2 rewrite of THIS tool (branch csharp-webview2-rewrite).
    # A stale Run entry kept launching it from a bin\Debug build and it fought
    # the Electron host for the same layer.
    @{ Process = "url-wallpaper";          Label = "url-wallpaper.exe (old C#/WebView2 build)" }
)

Write-Output "=== squatters on the desktop layer ==="
$found = @()
foreach ($s in $squatters) {
    $procs = Get-Process -Name $s.Process -ErrorAction SilentlyContinue
    foreach ($p in $procs) {
        Write-Output ("  RUNNING  {0}  (pid {1}, started {2})" -f $s.Label, $p.Id, $p.StartTime)
        $found += $p
    }
}
if ($found.Count -eq 0) { Write-Output "  none - the layer is ours" }

if ($Fix -and $found.Count -gt 0) {
    Write-Output ""
    Write-Output "=== evicting (watchdog first) ==="
    foreach ($p in $found) {
        try {
            Stop-Process -Id $p.Id -Force -ErrorAction Stop
            Write-Output ("  killed pid {0} ({1})" -f $p.Id, $p.ProcessName)
        } catch {
            Write-Output ("  could not kill pid {0}: {1}" -f $p.Id, $_.Exception.Message)
        }
        Start-Sleep -Milliseconds 400
    }
}

Write-Output ""
Write-Output "=== autostart entries that will re-take the layer at boot ==="
$run = Get-ItemProperty -Path $RUN_KEY -ErrorAction SilentlyContinue
$rivals = @()
if ($run) {
    foreach ($prop in $run.PSObject.Properties) {
        if ($prop.Name -like "PS*") { continue }
        # our own Electron entry is the one that SHOULD be there
        if ($prop.Value -like "*url-wallpaper\node_modules\electron*") { continue }
        if ($prop.Name -match "^(Lively|url-wallpaper)$" -or $prop.Value -match "Lively|Wallpaper Engine|wallpaper64|live-wallpaper") {
            Write-Output ("  {0} = {1}" -f $prop.Name, $prop.Value)
            $rivals += $prop.Name
        }
    }
}
if ($rivals.Count -eq 0) { Write-Output "  none" }

if ($RemoveAutostart -and $rivals.Count -gt 0) {
    Write-Output ""
    Write-Output "=== removing autostart entries (values above - re-add to restore) ==="
    foreach ($name in $rivals) {
        Remove-ItemProperty -Path $RUN_KEY -Name $name -ErrorAction SilentlyContinue
        Write-Output "  removed $name"
    }
}

Write-Output ""
Write-Output "=== are we embedded? ==="
# NOTE: do NOT use FindWindow here. Once the host is SetParent-ed into Progman
# it is a CHILD window, and FindWindow only walks top-level windows -- it
# returns 0 on a perfectly healthy wallpaper. Enumerate Progman's children.
# (Same reason running embed.ps1 by hand prints "could not find window" when
# everything is fine: that message means ALREADY EMBEDDED, not broken.)
$progman = [DoctorWin32]::FindWindow("Progman", [NullString]::Value)
if ($progman -eq [IntPtr]::Zero) {
    Write-Output "  ERROR: no Progman window - explorer.exe may be down"
    exit 1
}

$child = [IntPtr]::Zero
$host_ = [IntPtr]::Zero
do {
    $child = [DoctorWin32]::FindWindowEx($progman, $child, [NullString]::Value, [NullString]::Value)
    if ($child -ne [IntPtr]::Zero) {
        $title = New-Object System.Text.StringBuilder 256
        [DoctorWin32]::GetWindowText($child, $title, 256) | Out-Null
        $class = New-Object System.Text.StringBuilder 256
        [DoctorWin32]::GetClassName($child, $class, 256) | Out-Null
        Write-Output ("  child {0}  class={1}  title='{2}'" -f $child, $class.ToString(), $title.ToString())
        if ($title.ToString() -eq $WINDOW_TITLE) { $host_ = $child }
    }
} while ($child -ne [IntPtr]::Zero)

Write-Output ""
if ($host_ -ne [IntPtr]::Zero) {
    $r = New-Object DoctorWin32+RECT
    [DoctorWin32]::GetWindowRect($host_, [ref]$r) | Out-Null
    Write-Output ("OK: embedded as {0}, rect {1},{2}-{3},{4}" -f $host_, $r.Left, $r.Top, $r.Right, $r.Bottom)
} else {
    Write-Output "NOT EMBEDDED."
    Write-Output "  The app retries the embed a few times after launch, so if you just"
    Write-Output "  started it, wait a few seconds and re-run this."
    Write-Output "  Otherwise: evict the squatters (-Fix) and restart the wallpaper."
    exit 1
}
