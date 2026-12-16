using System.Windows;

namespace Cue.Windows;

/// <summary>A display, with its bounds in physical pixels and its scale.</summary>
public sealed record Monitor(string Device, string Name, bool IsPrimary, Int32Rect Bounds, Int32Rect WorkArea, double Scale)
{
    /// <summary>"Display 2 · 3840 × 2160 · main". Driver names ("Generic PnP Monitor") say little, so they are left out.</summary>
    public string Label(int number) =>
        $"Display {number} · {Bounds.Width} × {Bounds.Height}{(IsPrimary ? " · main" : "")}";
}

public static class Monitors
{
    public static IReadOnlyList<Monitor> All()
    {
        var list = new List<Monitor>();
        Native.EnumDisplayMonitors(0, 0, (handle, _, ref _, _) =>
        {
            var info = new Native.MonitorInfoEx { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.MonitorInfoEx>() };
            if (!Native.GetMonitorInfo(handle, ref info)) return true;
            var scale = Native.GetDpiForMonitor(handle, Native.MDT_EFFECTIVE_DPI, out var dpi, out _) == 0 ? dpi / 96.0 : 1.0;
            list.Add(new Monitor(
                info.Device,
                FriendlyName(info.Device),
                (info.Flags & Native.MONITORINFOF_PRIMARY) != 0,
                ToRect(info.Monitor),
                ToRect(info.Work),
                scale));
            return true;
        }, 0);
        return [.. list.OrderByDescending(m => m.IsPrimary).ThenBy(m => m.Bounds.X)];
    }

    /// <summary>The monitor with this device name, or the primary one.</summary>
    public static Monitor Find(string? device)
    {
        var all = All();
        return all.FirstOrDefault(m => m.Device == device) ?? all.FirstOrDefault(m => m.IsPrimary) ?? all[0];
    }

    private static Int32Rect ToRect(Native.Rect r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);

    private static string FriendlyName(string device)
    {
        var info = new Native.DisplayDevice { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.DisplayDevice>() };
        return Native.EnumDisplayDevices(device, 0, ref info, 0) && !string.IsNullOrWhiteSpace(info.DeviceString)
            ? info.DeviceString
            : device.TrimStart('\\', '.');
    }
}
