namespace Cue.Windows;

/// <summary>Window-level tricks for the prompter: kept out of screen capture, never steals focus, optional click-through.</summary>
public static class OverlayWindow
{
    /// <summary>
    /// Leaves the window out of screenshots, recordings and screen sharing while it stays visible on the
    /// display (Windows 10 2004 and later). Returns false if Windows refused.
    /// </summary>
    public static bool SetHiddenFromCapture(nint hwnd, bool hidden) =>
        Native.SetWindowDisplayAffinity(hwnd, hidden ? Native.WDA_EXCLUDEFROMCAPTURE : Native.WDA_NONE);

    public static bool IsHiddenFromCapture(nint hwnd) =>
        Native.GetWindowDisplayAffinity(hwnd, out var affinity) && affinity == Native.WDA_EXCLUDEFROMCAPTURE;

    /// <summary>No taskbar button, no Alt+Tab entry, and clicking it does not take focus from the app you present in.</summary>
    public static void MakeOverlay(nint hwnd)
    {
        var style = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        style |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
        style &= ~Native.WS_EX_APPWINDOW;
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (nint)style);
    }

    /// <summary>
    /// When on, the mouse passes straight through to whatever is underneath. Only works on a layered
    /// window (in WPF: AllowsTransparency="True"); adding WS_EX_LAYERED to any other window would blank it.
    /// </summary>
    public static void SetClickThrough(nint hwnd, bool on)
    {
        var style = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        if ((style & Native.WS_EX_LAYERED) == 0) return;
        style = on ? style | Native.WS_EX_TRANSPARENT : style & ~Native.WS_EX_TRANSPARENT;
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (nint)style);
    }

    /// <summary>Square corners (Windows 11 rounds every top-level window by default).</summary>
    public static void SquareCorners(nint hwnd)
    {
        var value = Native.DWMWCP_DONOTROUND;
        _ = Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref value, sizeof(int));
    }

    public static void BringToFront(nint hwnd) => Native.SetForegroundWindow(hwnd);
}
