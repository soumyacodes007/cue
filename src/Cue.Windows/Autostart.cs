using Microsoft.Win32;

namespace Cue.Windows;

/// <summary>Starts Cue when you sign in to Windows (the per-user Run key; no admin needed).</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsEnabled(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(name) is string;
    }

    /// <param name="command">The full command, e.g. "C:\…\Cue.exe" --hidden.</param>
    public static void Set(string name, bool enabled, string command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled) key.SetValue(name, command);
        else if (key.GetValue(name) is not null) key.DeleteValue(name, throwOnMissingValue: false);
    }
}
