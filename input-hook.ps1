# Forwards desktop mouse-wheel input to the wallpaper window.
#
# An embedded wallpaper receives no input at all: once the window is parented
# under Progman/WorkerW, the SHELLDLL_DefView icon layer owns every wheel event
# and the page can never be scrolled by hand. This helper installs a low-level
# mouse hook (WH_MOUSE_LL), and whenever the wheel turns WHILE THE CURSOR IS
# OVER THE DESKTOP it prints the delta on stdout. main.js reads those lines and
# replays them into the page as real mouseWheel input events.
#
# Wheel over any normal app window is ignored and passes through untouched --
# we never swallow the event, we only observe it (CallNextHookEx always runs).

Add-Type -AssemblyName System.Windows.Forms

Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public class WheelHook {
    public delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    public static extern IntPtr GetModuleHandle(string lpModuleName);

    [DllImport("user32.dll")]
    public static extern IntPtr WindowFromPoint(POINT p);

    [DllImport("user32.dll")]
    public static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSLLHOOKSTRUCT {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }
}
"@

$WH_MOUSE_LL   = 14
$WM_MOUSEWHEEL = 0x020A
$GA_ROOT       = 2

function Get-RootClass([IntPtr]$hWnd) {
    if ($hWnd -eq [IntPtr]::Zero) { return "" }
    $root = [WheelHook]::GetAncestor($hWnd, $GA_ROOT)
    if ($root -eq [IntPtr]::Zero) { $root = $hWnd }
    $sb = New-Object System.Text.StringBuilder 128
    [WheelHook]::GetClassName($root, $sb, 128) | Out-Null
    return $sb.ToString()
}

# Keep the delegate in a script-scope variable: if it is collected the hook
# callback becomes a dangling pointer and the process dies on the next wheel.
$script:callback = [WheelHook+HookProc] {
    param($nCode, $wParam, $lParam)

    if ($nCode -ge 0 -and ([int]$wParam) -eq $WM_MOUSEWHEEL) {
        $data = [Runtime.InteropServices.Marshal]::PtrToStructure($lParam, [Type][WheelHook+MSLLHOOKSTRUCT])
        # High word of mouseData is the SIGNED wheel delta (+/-120 per notch).
        # Convert two's complement BY HAND: [short] is not a PowerShell type
        # accelerator at all, and [int16] range-checks instead of reinterpreting
        # the bits, so scroll-down (65416) threw and emitted an empty delta.
        # Scroll-up happened to work, which is exactly how this hides.
        $raw = ($data.mouseData -shr 16) -band 0xFFFF
        if ($raw -ge 0x8000) { $raw = $raw - 0x10000 }
        $delta = [int]$raw
        $cls = Get-RootClass ([WheelHook]::WindowFromPoint($data.pt))
        # Only the desktop layer. Progman = classic desktop, WorkerW = the
        # wallpaper layer our window may be parented into.
        if ($cls -eq "Progman" -or $cls -eq "WorkerW") {
            [Console]::Out.WriteLine("$delta $($data.pt.X) $($data.pt.Y)")
            [Console]::Out.Flush()
        }
    }

    return [WheelHook]::CallNextHookEx([IntPtr]::Zero, $nCode, $wParam, $lParam)
}

$hMod = [WheelHook]::GetModuleHandle([NullString]::Value)
$hook = [WheelHook]::SetWindowsHookEx($WH_MOUSE_LL, $script:callback, $hMod, 0)
if ($hook -eq [IntPtr]::Zero) {
    [Console]::Error.WriteLine("ERROR: SetWindowsHookEx failed ($([Runtime.InteropServices.Marshal]::GetLastWin32Error()))")
    exit 1
}

[Console]::Out.WriteLine("READY")
[Console]::Out.Flush()

# A low-level hook only fires on a thread that pumps messages.
[System.Windows.Forms.Application]::Run()
