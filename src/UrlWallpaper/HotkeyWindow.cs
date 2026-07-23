namespace UrlWallpaper;

/// <summary>
/// A message-only window whose sole job is to own the global hotkey
/// registration and turn WM_HOTKEY into a plain event. RegisterHotKey needs
/// a real HWND to deliver to, and the tray context is not itself a window.
/// </summary>
public sealed class HotkeyWindow : NativeWindow, IDisposable
{
    private const int HotkeyId = 0xB00B;

    public event Action? Pressed;

    public HotkeyWindow()
    {
        CreateHandle(new CreateParams());
    }

    public bool Register(uint modifiers, uint virtualKey)
    {
        var ok = Native.RegisterHotKey(Handle, HotkeyId, modifiers | Native.MOD_NOREPEAT, virtualKey);
        Log.Write(ok ? "Global hotkey registered." : "Global hotkey registration FAILED (already taken?).");
        return ok;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
        {
            Pressed?.Invoke();
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Native.UnregisterHotKey(Handle, HotkeyId);
        DestroyHandle();
    }
}
