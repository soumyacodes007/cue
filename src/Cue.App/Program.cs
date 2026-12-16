using Cue.Windows;

namespace Cue.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        Updates.HandleInstallerEvents();

        App? app = null;
        using var instance = new SingleInstance("Cue", () => app?.Dispatcher.BeginInvoke(() => app.ShowMainWindow()));
        if (!instance.IsFirst) return 0;

        var audio = Array.IndexOf(args, "--audio") is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        try
        {
            app = new App { StartHidden = args.Contains("--hidden"), AudioFile = audio };
            app.InitializeComponent();
            return app.Run();
        }
        catch (Exception ex)
        {
            // Anything before the app's own error handler is attached would otherwise vanish silently.
            Log.Error(ex);
            System.Windows.MessageBox.Show($"Cue could not start: {ex.Message}\n\nDetails are in {Log.Path}", "Cue");
            return 1;
        }
    }
}
