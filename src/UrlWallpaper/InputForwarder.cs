using System.Runtime.InteropServices;

namespace UrlWallpaper;

/// <summary>
/// SHELLDLL_DefView (the icon layer) covers the entire desktop rectangle and
/// sits above our wallpaper in Z-order, so it swallows every mouse event
/// before it can reach our WebView2 content - even over "empty" desktop far
/// from any icon. Normal window hit-testing has no way around this.
///
/// The first approach here posted synthetic WM_MOUSEWHEEL messages straight
/// to Chromium's Chrome_RenderWidgetHostHWND. That reliably queued (PostMessage
/// returned true every time) but Chromium's renderer silently discarded them -
/// window.scrollY never moved. Modern Chromium's input pipeline doesn't treat
/// raw injected window messages as authoritative the way older engines did.
///
/// The fix: don't try to spoof OS input at all. We already own this WebView2
/// instance in-process, so just detect the wheel event globally (still need
/// the hook, since that's the only way to know the cursor is over blank
/// desktop) and call window.scrollBy() directly through the WebView2
/// scripting API - no OS security boundary to fight.
/// </summary>
public sealed class InputForwarder : IDisposable
{
    private readonly Native.LowLevelMouseProc _proc;
    private readonly Func<bool> _isDesktopReady;
    private readonly Action<int> _onWheelOverDesktop;
    private IntPtr _hookHandle = IntPtr.Zero;

    public InputForwarder(Func<bool> isDesktopReady, Action<int> onWheelOverDesktop)
    {
        _isDesktopReady = isDesktopReady;
        _onWheelOverDesktop = onWheelOverDesktop;
        _proc = HookCallback;
    }

    public void Install()
    {
        if (_hookHandle != IntPtr.Zero) return;
        var moduleHandle = Native.GetModuleHandle(null);
        _hookHandle = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _proc, moduleHandle, 0);
        Log.Write(_hookHandle == IntPtr.Zero
            ? "Mouse hook FAILED to install."
            : $"Mouse hook installed OK, handle=0x{_hookHandle:X}");
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0 && wParam.ToInt32() == Native.WM_MOUSEWHEEL)
            {
                var hookStruct = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
                var topmost = Native.WindowFromPoint(hookStruct.pt);
                var ready = _isDesktopReady();
                var isDesktop = Native.IsDesktopHierarchyWindow(topmost);
                var sb = new System.Text.StringBuilder(256);
                Native.GetClassName(topmost, sb, 256);
                Log.Write($"Wheel at ({hookStruct.pt.X},{hookStruct.pt.Y}) topmost=0x{topmost:X} class={sb} ready={ready} isDesktop={isDesktop}");

                if (isDesktop && ready)
                {
                    int delta = unchecked((short)(hookStruct.mouseData >> 16));
                    _onWheelOverDesktop(delta);
                }
            }
        }
        catch
        {
            // A hook callback must never throw back into the OS input
            // pipeline - that can freeze input system-wide.
        }

        return Native.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            Native.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }
}
