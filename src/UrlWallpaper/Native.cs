using System.Runtime.InteropServices;
using System.Text;

namespace UrlWallpaper;

public static class Native
{
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    public static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    public static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    public static extern IntPtr GetModuleHandle(string? lpModuleName);

    public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    public static extern IntPtr SetFocus(IntPtr hWnd);

    public const int WH_MOUSE_LL = 14;
    public const int WM_MOUSEWHEEL = 0x020A;
    public const int WM_HOTKEY = 0x0312;

    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_NOREPEAT = 0x4000;

    public static readonly IntPtr HWND_TOP = new(0);
    public static readonly IntPtr HWND_BOTTOM = new(1);

    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_NOZORDER = 0x0004;

    public readonly struct WorkerWResult
    {
        // The HWND that should become our WinForms window's native parent.
        public required IntPtr ParentHwnd { get; init; }
        // In the fallback case (no dedicated sibling WorkerW), the icon
        // layer we must stay directly behind - z-order insert-after target.
        public required IntPtr InsertAfterHwnd { get; init; }
    }

    /// <summary>
    /// Locates the correct desktop host window to parent the wallpaper into.
    /// Classic path: Progman spawns a dedicated sibling WorkerW behind the
    /// icons - parent into that, insert at the very bottom.
    /// Fallback (Windows builds with no separate WorkerW): parent directly
    /// under the WorkerW/Progman that hosts SHELLDLL_DefView, and insert
    /// immediately behind that icon view specifically, since Progman may
    /// have its own background-paint child below everything that a blanket
    /// HWND_BOTTOM would hide behind.
    /// </summary>
    public static WorkerWResult? FindWorkerW()
    {
        var progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return null;

        // Ask Progman to spawn the WorkerW behind the icons (undocumented
        // but stable message, used by every implementation of this trick).
        SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, 0, 1000, out _);

        IntPtr defViewHost = IntPtr.Zero;
        IntPtr shellView = IntPtr.Zero;
        IntPtr siblingWorkerW = IntPtr.Zero;

        EnumWindows((hWnd, _) =>
        {
            var sv = FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (sv != IntPtr.Zero)
            {
                defViewHost = hWnd;
                shellView = sv;
                // The true wallpaper WorkerW is the next top-level sibling
                // after the icon-hosting window, not a child of it.
                siblingWorkerW = FindWindowEx(IntPtr.Zero, hWnd, "WorkerW", null);
                return false;
            }
            return true;
        }, IntPtr.Zero);

        if (defViewHost == IntPtr.Zero) return null;

        if (siblingWorkerW != IntPtr.Zero)
        {
            return new WorkerWResult { ParentHwnd = siblingWorkerW, InsertAfterHwnd = IntPtr.Zero };
        }

        return new WorkerWResult { ParentHwnd = defViewHost, InsertAfterHwnd = shellView };
    }

    public static bool IsDesktopHierarchyWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return false;
        var sb = new StringBuilder(256);
        GetClassName(hWnd, sb, 256);
        return sb.ToString() is "Progman" or "WorkerW" or "SHELLDLL_DefView" or "SysListView32";
    }

    public static List<string> EnumerateDescendantClassNames(IntPtr root)
    {
        var names = new List<string>();
        if (root == IntPtr.Zero) return names;
        EnumChildWindows(root, (h, _) =>
        {
            var sb = new StringBuilder(256);
            GetClassName(h, sb, 256);
            names.Add(sb.ToString());
            return true;
        }, IntPtr.Zero);
        return names;
    }

    public static IntPtr FindDescendantByClass(IntPtr root, string className)
    {
        if (root == IntPtr.Zero) return IntPtr.Zero;
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(root, (h, _) =>
        {
            var sb = new StringBuilder(256);
            GetClassName(h, sb, 256);
            if (sb.ToString() == className)
            {
                found = h;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }
}
