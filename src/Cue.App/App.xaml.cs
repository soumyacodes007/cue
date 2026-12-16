using System.Windows;
using Cue.App.Main;

namespace Cue.App;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "Disposed in Quit; the app object lives as long as the process.")]
public partial class App : Application
{
    private Controller? _controller;
    private MainWindow? _window;
    private Tray? _tray;

    /// <summary>Started with --hidden (e.g. at sign-in): only the tray icon shows.</summary>
    public bool StartHidden { get; init; }

    /// <summary>--audio file.wav: play a recording instead of listening to the microphone.</summary>
    public string? AudioFile { get; init; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error(args.Exception);
            MessageBox.Show("Something went wrong: " + args.Exception.Message + "\n\nDetails are in " + Log.Path, "Cue", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Error(args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) => { Log.Error(args.Exception); args.SetObserved(); };

        _controller = new Controller(Dispatcher, AudioFile);
        _window = new MainWindow(_controller);
        _tray = new Tray(_controller, ShowMainWindow, Quit);
        _controller.OpenRequested += ShowMainWindow;
        _controller.StateChanged += () => _window.RefreshToggles();
        _window.HiddenToTray += () => _tray.Notify("Cue is still running", "Your shortcuts keep working. Open Cue from the tray icon.");
        _controller.Initialize();

        if (!StartHidden) _window.Show();
        if (_controller.Settings.CheckForUpdates) _ = Updates.CheckAndApplyAsync(interactive: false);
    }

    public void ShowMainWindow()
    {
        if (_window is null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void Quit()
    {
        if (_window is not null) _window.Quitting = true;
        _controller?.Dispose();
        _tray?.Dispose();
        _window?.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _controller?.SaveNow();
        base.OnExit(e);
    }
}
