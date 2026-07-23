using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace UrlWallpaper;

/// <summary>
/// The wallpaper surface. Critically, this window is created as a WS_CHILD
/// of the desktop's WorkerW/Progman host from the very first native
/// CreateWindowEx call - never as a top-level window that gets reparented
/// afterward. Reparenting an already-top-level Chromium/WebView2 surface via
/// SetParent leaves its compositor swap chain bound to the old top-level
/// context and it silently stops painting even though Win32 still reports
/// it as visible. Being born as a child avoids that failure mode entirely.
/// </summary>
public sealed class WallpaperForm : Form
{
    private const int WS_CHILD = 0x40000000;
    private const int WS_VISIBLE = 0x10000000;
    private const int WS_CLIPCHILDREN = 0x02000000;

    private readonly IntPtr _parentHwnd;
    private readonly IntPtr _insertAfterHwnd;
    private readonly Native.RECT _bounds;
    private WebView2? _webView;
    private string _currentUrl;

    public WallpaperForm(Native.WorkerWResult host, string initialUrl)
    {
        _parentHwnd = host.ParentHwnd;
        _insertAfterHwnd = host.InsertAfterHwnd;
        _currentUrl = initialUrl;
        Native.GetWindowRect(host.ParentHwnd, out _bounds);

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        Bounds = new Rectangle(0, 0, _bounds.Width, _bounds.Height);
        BackColor = Color.Black;

        // Form.TopLevel defaults to true and silently overrides whatever
        // CreateParams.Parent/Style report - without this, the window stays
        // a normal top-level Form regardless of the WS_CHILD style we set,
        // which is exactly what was happening above.
        TopLevel = false;

        Load += (_, _) => _ = InitWebViewAsync();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style = WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN;
            cp.Parent = _parentHwnd;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        // Fallback case only: sit directly behind the icon layer, not a
        // blanket bottom-of-Z-order. Progman can host its own background-
        // paint child below everything, and going all the way to the
        // bottom would end up hidden behind that instead of above it.
        if (_insertAfterHwnd != IntPtr.Zero)
        {
            Native.SetWindowPos(Handle, _insertAfterHwnd, 0, 0, 0, 0,
                Native.SWP_NOSIZE | Native.SWP_NOMOVE | Native.SWP_NOACTIVATE);
        }
    }

    private async Task InitWebViewAsync()
    {
        _webView = new WebView2 { Dock = DockStyle.Fill };
        Controls.Add(_webView);

        var userDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "url-wallpaper", "WebView2");
        Directory.CreateDirectory(userDataFolder);

        var env = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder);
        await _webView.EnsureCoreWebView2Async(env);

        _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
        _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
        _webView.CoreWebView2.Settings.AreDevToolsEnabled = false;
        _webView.CoreWebView2.Navigate(_currentUrl);
    }

    public void NavigateTo(string url)
    {
        _currentUrl = url;
        _webView?.CoreWebView2?.Navigate(url);
    }

    public void Reload() => _webView?.CoreWebView2?.Reload();

    public bool IsReadyForInput => _webView?.CoreWebView2 is not null;

    /// <summary>
    /// Scrolls the page directly through the WebView2 scripting API rather
    /// than injecting Win32 input messages, which Chromium's renderer
    /// silently ignores when they arrive as raw posted messages instead of
    /// through its own trusted input path. delta follows the Win32
    /// WM_MOUSEWHEEL convention: +120 per notch away from the user.
    /// </summary>
    public void ScrollBy(int delta)
    {
        if (_webView?.CoreWebView2 is null) return;
        var pixels = -(delta / 120.0) * 100;
        var p = pixels.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _ = _webView.CoreWebView2.ExecuteScriptAsync($"window.scrollBy(0, {p});");
    }

    /// <summary>
    /// True when this build can offer interact mode. It relies on our window
    /// and the icon layer being siblings under the same parent so a plain
    /// Z-order swap puts us in front. On the classic path (a dedicated
    /// WorkerW behind the icons) there is no such sibling relationship, so
    /// the swap is not possible and the feature reports unavailable.
    /// </summary>
    public bool SupportsInteractiveMode => _insertAfterHwnd != IntPtr.Zero;

    public bool IsInteractive { get; private set; }

    /// <summary>
    /// Raises the wallpaper above the desktop icon layer so it receives real
    /// mouse and touch input directly from the OS - the only approach that
    /// works for precision touchpads, whose scroll gestures go through
    /// Direct Manipulation and never surface as WM_MOUSEWHEEL for a
    /// low-level hook to forward. Deliberately a Z-order change only:
    /// re-parenting would strand Chromium's compositor swap chain and the
    /// window would stop painting entirely.
    /// </summary>
    public void SetInteractive(bool interactive)
    {
        if (!SupportsInteractiveMode || Handle == IntPtr.Zero) return;

        var insertAfter = interactive ? Native.HWND_TOP : _insertAfterHwnd;
        Native.SetWindowPos(Handle, insertAfter, 0, 0, 0, 0,
            Native.SWP_NOSIZE | Native.SWP_NOMOVE | Native.SWP_NOACTIVATE);

        if (interactive) Native.SetFocus(Handle);
        IsInteractive = interactive;
    }

    /// <summary>
    /// The actual Chromium input-handling window nested inside the WebView2
    /// control - PostMessage needs this specific descendant, not the
    /// WinForms control's own handle, for injected input to be honored.
    /// </summary>
    public IntPtr GetRenderWidgetHandle() =>
        _webView is null ? IntPtr.Zero : Native.FindDescendantByClass(_webView.Handle, "Chrome_RenderWidgetHostHWND");

    public void RepositionToParent()
    {
        Native.GetWindowRect(_parentHwnd, out var rect);
        Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, rect.Width, rect.Height,
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }
}
