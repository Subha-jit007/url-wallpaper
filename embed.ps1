param(
    [Parameter(Mandatory=$true)]
    [string]$WindowTitle
)

Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public class WallpaperWin32 {
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

    [DllImport("user32.dll")]
    public static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);

    [DllImport("user32.dll")]
    public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int nIndex);

    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

    public static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const int SW_SHOW = 5;
}
"@

function Find-HwndByTitle($title) {
    $script:found = [IntPtr]::Zero
    $script:targetTitle = $title
    $callback = {
        param($hWnd, $lParam)
        $sb = New-Object System.Text.StringBuilder 256
        [WallpaperWin32]::GetWindowText($hWnd, $sb, 256) | Out-Null
        if ($sb.ToString() -eq $script:targetTitle) {
            $script:found = $hWnd
            return $false
        }
        return $true
    }
    [WallpaperWin32]::EnumWindows($callback, [IntPtr]::Zero) | Out-Null
    return $script:found
}

# 1. Ask Progman to spawn the wallpaper WorkerW behind the desktop icons.
#    0x052C is undocumented; both wParam forms are sent so it works across Win10/Win11 builds.
# NOTE: [NullString]::Value, not $null — PowerShell marshals $null to "" for a
# [string] parameter, and FindWindow("Progman", "") matches only an empty-titled
# window, so this silently returned 0 and killed the 0x052C spawn + fallback.
$progman = [WallpaperWin32]::FindWindow("Progman", [NullString]::Value)
$dummy = [IntPtr]::Zero
[WallpaperWin32]::SendMessageTimeout($progman, 0x052C, [IntPtr]::Zero, [IntPtr]::Zero, 0, 1000, [ref]$dummy) | Out-Null
[WallpaperWin32]::SendMessageTimeout($progman, 0x052C, [IntPtr]0xD, [IntPtr]0x1, 0, 1000, [ref]$dummy) | Out-Null

Start-Sleep -Milliseconds 400

# 2. Locate the layers.
#    - $defViewHost : the window that OWNS the desktop icons (has a SHELLDLL_DefView child)
#    - $wallpaperWorkerW : a TOP-LEVEL "WorkerW" that has NO SHELLDLL_DefView child.
#      That empty WorkerW is painted BEHIND the icons -> parenting into it keeps icons on top.
#      It is NOT simply "the first WorkerW with no DefView child": this machine
#      has a dozen top-level WorkerWs (133x38 placeholders owned by explorer,
#      ShellHost, RuntimeBroker...). Picking the first one embedded us into
#      ShellHost's placeholder and nothing ever showed. The real wallpaper layer
#      is the WorkerW that sits IMMEDIATELY AFTER the DefView host in z-order.
$script:defViewHost = [IntPtr]::Zero
$script:wallpaperWorkerW = [IntPtr]::Zero

$script:defView = [IntPtr]::Zero

$enumCallback = {
    param($hWnd, $lParam)
    $shellView = [WallpaperWin32]::FindWindowEx($hWnd, [IntPtr]::Zero, "SHELLDLL_DefView", [NullString]::Value)
    if ($shellView -ne [IntPtr]::Zero -and $script:defViewHost -eq [IntPtr]::Zero) {
        $script:defViewHost = $hWnd
        $script:defView = $shellView
        # sibling WorkerW directly after the icon host = the empty wallpaper layer
        $script:wallpaperWorkerW = [WallpaperWin32]::FindWindowEx([IntPtr]::Zero, $hWnd, "WorkerW", [NullString]::Value)
        return $false
    }
    return $true
}
[WallpaperWin32]::EnumWindows($enumCallback, [IntPtr]::Zero) | Out-Null

# Sanity-check the candidate: a genuine wallpaper WorkerW covers the screen.
# Reject the tiny placeholder WorkerWs so we fall through to the Progman path.
if ($script:wallpaperWorkerW -ne [IntPtr]::Zero) {
    $wr = New-Object WallpaperWin32+RECT
    [WallpaperWin32]::GetWindowRect($script:wallpaperWorkerW, [ref]$wr) | Out-Null
    if (($wr.Right - $wr.Left) -lt ([WallpaperWin32]::GetSystemMetrics(0) / 2)) {
        $script:wallpaperWorkerW = [IntPtr]::Zero
    }
}

Start-Sleep -Milliseconds 200
$ourWindow = Find-HwndByTitle $WindowTitle
if ($ourWindow -eq [IntPtr]::Zero) {
    Write-Output "ERROR: could not find window titled '$WindowTitle'"
    exit 1
}

# Pick the parent that keeps icons visible.
$parent = [IntPtr]::Zero
$mode = ""
if ($script:wallpaperWorkerW -ne [IntPtr]::Zero) {
    $parent = $script:wallpaperWorkerW ; $mode = "WorkerW (behind icons)"
}
elseif ($progman -ne [IntPtr]::Zero) {
    # No dedicated wallpaper WorkerW on this build: icons live directly under Progman.
    # Parent into Progman (NOT the DefView host) and drop to the bottom of the z-order,
    # so the SHELLDLL_DefView icon layer stays above us.
    $parent = $progman ; $mode = "Progman fallback (behind icons)"
}
else {
    Write-Output "ERROR: could not locate a wallpaper host window"
    exit 1
}

[WallpaperWin32]::SetParent($ourWindow, $parent) | Out-Null

# Size to the full primary screen (SM_CXSCREEN=0, SM_CYSCREEN=1). The empty
# WorkerW's own rect is unreliable (can report a tiny placeholder size), so we
# never trust it for sizing.
$w = [WallpaperWin32]::GetSystemMetrics(0)
$h = [WallpaperWin32]::GetSystemMetrics(1)
if ($w -le 0 -or $h -le 0) { $w = 1920 ; $h = 1080 }
[WallpaperWin32]::MoveWindow($ourWindow, 0, 0, $w, $h, $true) | Out-Null

# Z-order: get under the icons WITHOUT getting under the static-wallpaper layer.
# HWND_BOTTOM alone was wrong on the Progman path: Progman also owns an opaque
# full-screen child that paints the classic wallpaper bitmap, so bottom-most
# meant permanently hidden behind it. Insert directly BELOW SHELLDLL_DefView
# instead -> icons stay on top, static wallpaper stays underneath us.
$zAnchor = [WallpaperWin32]::HWND_BOTTOM
if ($script:defView -ne [IntPtr]::Zero -and $parent -eq $progman) {
    $zAnchor = $script:defView
}
[WallpaperWin32]::SetWindowPos($ourWindow, $zAnchor, 0, 0, 0, 0,
    ([WallpaperWin32]::SWP_NOSIZE -bor [WallpaperWin32]::SWP_NOMOVE -bor [WallpaperWin32]::SWP_NOACTIVATE)) | Out-Null
[WallpaperWin32]::ShowWindow($ourWindow, [WallpaperWin32]::SW_SHOW) | Out-Null

Write-Output "OK: embedded '$WindowTitle' into $mode ($w x $h)"
