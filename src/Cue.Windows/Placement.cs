namespace Cue.Windows;

/// <summary>
/// Puts a window at the top centre of a monitor, plus an offset the user dragged it by. Offsets are in
/// device-independent pixels so they mean the same on displays with different scaling.
/// </summary>
public static class Placement
{
    public static void TopCentre(nint hwnd, Monitor monitor, double offsetX, double offsetY)
    {
        if (!Native.GetWindowRect(hwnd, out var rect)) return;
        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        var area = monitor.WorkArea;

        var x = area.X + (area.Width - width) / 2.0 + offsetX * monitor.Scale;
        var y = area.Y + offsetY * monitor.Scale;
        x = Math.Clamp(x, monitor.Bounds.X, monitor.Bounds.X + monitor.Bounds.Width - width);
        y = Math.Clamp(y, monitor.Bounds.Y, monitor.Bounds.Y + Math.Max(0, monitor.Bounds.Height - height));

        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, (int)Math.Round(x), (int)Math.Round(y), 0, 0,
            Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    /// <summary>
    /// Where the window is now, as the monitor it is on and its offset from that monitor's top centre.
    /// Offsets close to the top centre (within <paramref name="snapX"/> / <paramref name="snapY"/> DIPs) snap to zero.
    /// </summary>
    public static (Monitor Monitor, double OffsetX, double OffsetY) Measure(nint hwnd, double snapX = 40, double snapY = 24)
    {
        Native.GetWindowRect(hwnd, out var rect);
        var handle = Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST);
        var info = new Native.MonitorInfoEx { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.MonitorInfoEx>() };
        Native.GetMonitorInfo(handle, ref info);
        var monitor = Monitors.Find(info.Device);
        var area = monitor.WorkArea;

        var width = rect.Right - rect.Left;
        var offsetX = (rect.Left - (area.X + (area.Width - width) / 2.0)) / monitor.Scale;
        var offsetY = (rect.Top - area.Y) / monitor.Scale;
        if (Math.Abs(offsetX) < snapX) offsetX = 0;
        if (Math.Abs(offsetY) < snapY) offsetY = 0;
        return (monitor, Math.Round(offsetX), Math.Round(offsetY));
    }
}
