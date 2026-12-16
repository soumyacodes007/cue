using System.Reflection;

namespace Cue.App;

/// <summary>Installer hooks and self-update. Filled in with the installer.</summary>
public static class Updates
{
    public static string CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";

    public static void HandleInstallerEvents() { }

    public static Task<string> CheckAndApplyAsync(bool interactive) =>
        Task.FromResult("Version " + CurrentVersion);
}
