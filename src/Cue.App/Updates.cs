using System.Reflection;
using System.Windows;
using Velopack;
using Velopack.Sources;

namespace Cue.App;

/// <summary>
/// Installer hooks and self-update from GitHub Releases (Velopack). An update found in the background is
/// downloaded quietly and installs the next time Cue starts; "Check now" can install it straight away.
/// </summary>
public static class Updates
{
    public const string RepositoryUrl = "https://github.com/soumyacodes007/cue";

    private static UpdateManager? _manager;

    /// <summary>Must run first in Main: Velopack calls the exe with special arguments while installing.</summary>
    public static void HandleInstallerEvents() => VelopackApp.Build().Run();

    private static UpdateManager Manager => _manager ??= new UpdateManager(new GithubSource(RepositoryUrl, accessToken: null, prerelease: false));

    public static string CurrentVersion
    {
        get
        {
            try
            {
                if (Manager.IsInstalled && Manager.CurrentVersion is { } v) return v.ToString();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Not installed with the installer (e.g. run from a build folder).
            }
            return Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";
        }
    }

    /// <summary>Looks for a newer release. Returns a line for the Settings page.</summary>
    /// <param name="interactive">Ask to restart and install now, rather than waiting for the next start.</param>
    public static async Task<string> CheckAndApplyAsync(bool interactive)
    {
        try
        {
            if (!Manager.IsInstalled) return $"Version {CurrentVersion} · updates work in the installed app";
            if (Manager.UpdatePendingRestart is { } pending)
                return Offer(pending, interactive, $"Version {pending.Version} is downloaded and installs when Cue restarts");

            var update = await Manager.CheckForUpdatesAsync();
            if (update is null) return $"Version {CurrentVersion} · up to date";

            await Manager.DownloadUpdatesAsync(update);
            return Offer(update.TargetFullRelease, interactive, $"Version {update.TargetFullRelease.Version} is ready and installs when Cue restarts");
        }
        catch (System.Net.Http.HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            // GitHub answers 404 for a private repository or one without releases.
            return $"Version {CurrentVersion} · no public releases to update from yet";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Error(ex);
            return $"Version {CurrentVersion} · couldn't check for updates ({ex.Message})";
        }
    }

    private static string Offer(VelopackAsset release, bool interactive, string status)
    {
        if (interactive && MessageBox.Show($"Cue {release.Version} is ready. Restart Cue now to install it?", "Cue update",
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            Manager.ApplyUpdatesAndRestart(release);
        }
        return status;
    }
}
