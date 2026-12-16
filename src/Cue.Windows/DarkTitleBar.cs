namespace Cue.Windows;

/// <summary>Paints the native title bar to match a dark window (Windows 10 20H1+; colours need Windows 11).</summary>
public static class DarkTitleBar
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_TEXT_COLOR = 36;

    public static void Apply(nint hwnd, byte r, byte g, byte b)
    {
        if (hwnd == 0) return;
        var on = 1;
        _ = Native.DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
        var caption = r | (g << 8) | (b << 16);
        _ = Native.DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
        var border = 0x2E2A2A;   // the hairline colour
        _ = Native.DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, sizeof(int));
        var text = 0xD4D4D4;
        _ = Native.DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref text, sizeof(int));
    }
}
