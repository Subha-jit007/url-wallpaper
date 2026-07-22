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
    public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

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

    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

    public const uint GW_HWNDNEXT = 2;
    public static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOACTIVATE = 0x0010;
}
"@

function Find-HwndByTitle($title) {
    $found = [IntPtr]::Zero
    $callback = {
        param($hWnd, $lParam)
        $sb = New-Object System.Text.StringBuilder 256
        [WallpaperWin32]::GetWindowText($hWnd, $sb, 256) | Out-Null
        if ($sb.ToString() -eq $using:title) {
            $script:found = $hWnd
            return $false
        }
        return $true
    }
    [WallpaperWin32]::EnumWindows($callback, [IntPtr]::Zero) | Out-Null
    return $script:found
}

# 1. Ask Progman to spawn a WorkerW behind the desktop icons
$progman = [WallpaperWin32]::FindWindow("Progman", $null)
$result = [IntPtr]::Zero
[WallpaperWin32]::SendMessageTimeout($progman, 0x052C, [IntPtr]::Zero, [IntPtr]::Zero, 0, 1000, [ref]$result) | Out-Null

# 2. Find the WorkerW that hosts icons (has a SHELLDLL_DefView child), then take its sibling WorkerW (the true wallpaper layer)
$targetWorkerW = [IntPtr]::Zero
$defViewHost = [IntPtr]::Zero
$enumCallback = {
    param($hWnd, $lParam)
    $shellView = [WallpaperWin32]::FindWindowEx($hWnd, [IntPtr]::Zero, "SHELLDLL_DefView", $null)
    if ($shellView -ne [IntPtr]::Zero) {
        $script:defViewHost = $hWnd
        $script:targetWorkerW = [WallpaperWin32]::FindWindowEx([IntPtr]::Zero, $hWnd, "WorkerW", $null)
    }
    return $true
}
[WallpaperWin32]::EnumWindows($enumCallback, [IntPtr]::Zero) | Out-Null

Start-Sleep -Milliseconds 300
$ourWindow = Find-HwndByTitle $WindowTitle
if ($ourWindow -eq [IntPtr]::Zero) {
    Write-Output "ERROR: could not find window titled '$WindowTitle'"
    exit 1
}

if ($targetWorkerW -ne [IntPtr]::Zero) {
    # classic path: a dedicated WorkerW sits behind the icons
    [WallpaperWin32]::SetParent($ourWindow, $targetWorkerW) | Out-Null
    $rect = New-Object WallpaperWin32+RECT
    [WallpaperWin32]::GetWindowRect($targetWorkerW, [ref]$rect) | Out-Null
    $w = $rect.Right - $rect.Left
    $h = $rect.Bottom - $rect.Top
    [WallpaperWin32]::MoveWindow($ourWindow, 0, 0, $w, $h, $true) | Out-Null
    Write-Output "OK: embedded window '$WindowTitle' into WorkerW ($w x $h)"
}
elseif ($defViewHost -ne [IntPtr]::Zero) {
    # newer Windows builds: no separate WorkerW, icons live directly in Progman.
    # Parent under Progman and push our window to the bottom of the z-order.
    [WallpaperWin32]::SetParent($ourWindow, $defViewHost) | Out-Null
    $rect = New-Object WallpaperWin32+RECT
    [WallpaperWin32]::GetWindowRect($defViewHost, [ref]$rect) | Out-Null
    $w = $rect.Right - $rect.Left
    $h = $rect.Bottom - $rect.Top
    [WallpaperWin32]::MoveWindow($ourWindow, 0, 0, $w, $h, $true) | Out-Null
    [WallpaperWin32]::SetWindowPos($ourWindow, [WallpaperWin32]::HWND_BOTTOM, 0, 0, 0, 0, ([WallpaperWin32]::SWP_NOSIZE -bor [WallpaperWin32]::SWP_NOMOVE -bor [WallpaperWin32]::SWP_NOACTIVATE)) | Out-Null
    Write-Output "OK: embedded window '$WindowTitle' into Progman fallback ($w x $h)"
}
else {
    Write-Output "ERROR: could not locate desktop icon host window"
    exit 1
}
