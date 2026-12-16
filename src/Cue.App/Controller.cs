using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows.Threading;
using Cue.App.Prompter;
using Cue.Core.Pacing;
using Cue.Core.Settings;
using Cue.Judge;
using Cue.Speech;
using Cue.Windows;
using Microsoft.Win32;

namespace Cue.App;

public enum CueState { Stopped, Preparing, Listening, Paused, Finished }

/// <summary>
/// Runs a presentation: the microphone feeds the recogniser, the recogniser moves the presentation,
/// and the pill shows where you are. Everything here runs on the UI thread.
/// </summary>
public sealed class Controller : IDisposable
{
    public static readonly string DataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cue");

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(30) };

    private readonly Dispatcher _ui;
    private readonly SettingsStore _store = new(Path.Combine(DataFolder, "settings.json"));
    private readonly ModelStore _models = new(Path.Combine(DataFolder, "models"), Http);
    private readonly Microphone _mic = new();
    private readonly FileAudio? _file;
    private readonly Hotkeys _hotkeys = new();
    private readonly PaceMeter _pace;
    private readonly Stopwatch _talkClock = new();
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _paceTimer;
    private readonly DispatcherTimer _finishTimer;

    private PrompterWindow? _pill;
    private StreamingRecognizer? _recognizer;
    private string? _recognizerModel;
    private Task<StreamingRecognizer>? _loading;
    private Presentation? _presentation;
    private JudgeLoop? _judge;
    private float _level;
    private bool _levelQueued;
    private float _levelShown;
    private long _levelAt;
    private string? _note;            // a problem worth showing in the pill's status line

    // What was last applied, so a slider drag doesn't re-register hotkeys or restart the microphone.
    private string? _appliedHotkeys;
    private string? _appliedJudge;
    private string? _appliedMic;

    /// <param name="audioFile">A WAV file to play in place of the microphone (Cue.exe --audio file.wav).</param>
    public Controller(Dispatcher ui, string? audioFile = null)
    {
        _ui = ui;
        _pace = new PaceMeter(() => _talkClock.Elapsed);
        Settings = _store.Load();
        _saveTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => SaveNow(), ui) { IsEnabled = false };
        _paceTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => UpdatePace(), ui) { IsEnabled = false };
        _finishTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => FreeMicAfterFinish(), ui) { IsEnabled = false };

        _hotkeys.Pressed += Run;
        _mic.Samples += samples => _recognizer?.Accept(samples);
        _mic.Level += OnLevel;
        _mic.Blocked += () => _ui.BeginInvoke(() => SetNote("No sound from the microphone · check Windows microphone access"));
        _mic.Lost += ex => _ui.BeginInvoke(() =>
        {
            Log.Error(ex);
            Pause();
            SetNote("The microphone stopped · " + ex.Message);
        });
        if (audioFile is not null)
        {
            _file = new FileAudio(audioFile);
            _file.Samples += samples => _recognizer?.Accept(samples);
            _file.Level += OnLevel;
        }

        // Sleeping drops the audio device; monitors come and go.
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    public CueSettings Settings { get; }
    public CueState State { get; private set; } = CueState.Stopped;
    public ModelStore Models => _models;
    public bool IsPresenting => State is not CueState.Stopped;
    public CueMode? PresentingMode => IsPresenting ? _presentation?.Mode : null;

    /// <summary>Speech model status for the main window: "Ready", "Downloading 40%", an error…</summary>
    public string SpeechStatus { get; private set; } = "";

    /// <summary>"42% read" or "3 of 7 covered" while presenting.</summary>
    public string Progress => _presentation is null || !IsPresenting ? ""
        : _presentation is ChecklistPresentation ? $"{_presentation.Done} of {_presentation.Total} covered"
        : $"{(_presentation.Total == 0 ? 0 : 100 * _presentation.Done / _presentation.Total)}% read";

    public event Action? StateChanged;
    public event Action? ProgressChanged;
    public event Action? SpeechStatusChanged;
    public event Action? OpenRequested;

    /// <summary>Something the person should read in the main window (e.g. "paste a script first").</summary>
    public event Action<string>? Notice;

    /// <summary>Shortcuts another app owns, by action, with the reason.</summary>
    public IReadOnlyDictionary<string, string> HotkeyProblems { get; private set; } = new Dictionary<string, string>();

    public void Initialize()
    {
        ApplySettings();
        var model = SpeechModels.Find(Settings.SpeechModel);
        SetSpeechStatus(_models.IsInstalled(model) ? "Ready" : $"Not downloaded yet ({model.SizeText})");
        if (_models.IsInstalled(model)) _ = WarmUpAsync();
    }

    /// <summary>Loads the recogniser in the background so the first Start is instant.</summary>
    private async Task WarmUpAsync()
    {
        try { await EnsureRecognizerAsync(); }
        catch (Exception ex) { Log.Error(ex); }
    }

    // ---------- commands ----------

    public void Run(string action)
    {
        switch (action)
        {
            case HotkeyActions.StartPause: StartOrPause(); break;
            case HotkeyActions.Restart: Restart(); break;
            case HotkeyActions.Back: Move(p => p.Back()); break;
            case HotkeyActions.Forward: Move(p => p.Forward()); break;
            case HotkeyActions.Stop: Stop(); break;
            case HotkeyActions.ToggleHidden:
                Settings.HideFromRecordings = !Settings.HideFromRecordings;
                SettingsChanged();
                break;
            case HotkeyActions.ToggleClickThrough:
                Settings.ClickThrough = !Settings.ClickThrough;
                SettingsChanged();
                break;
            case "ResetPosition":
                Settings.Monitor = null;
                Settings.OffsetX = Settings.OffsetY = null;
                SettingsChanged();
                break;
            case "Open": OpenRequested?.Invoke(); break;
        }
    }

    private void Move(Action<Presentation> move)
    {
        if (_presentation is null || !IsPresenting) return;
        move(_presentation);
        _pace.Reset();
    }

    public void StartOrPause()
    {
        switch (State)
        {
            case CueState.Stopped: Start(); break;
            case CueState.Listening: Pause(); break;
            case CueState.Paused: Listen(); break;
            case CueState.Finished: Restart(); break;
        }
    }

    /// <summary>Starts presenting; an unchanged text resumes where it stopped.</summary>
    /// <param name="mode">Script or checklist; null uses the mode last shown in the main window.</param>
    public async void Start(CueMode? mode = null)
    {
        if (State is CueState.Preparing or CueState.Listening) return;
        if (mode is { } m && m != Settings.Mode)
        {
            Settings.Mode = m;
            SaveSoon();
        }
        var text = Settings.Mode == CueMode.Checklist ? Settings.Checklist : Settings.Script;
        if (_presentation is null || _presentation.Mode != Settings.Mode || _presentation.Source != text)
            SetPresentation(Presentation.Create(Settings.Mode, text));
        if (_presentation!.IsEmpty)
        {
            OpenRequested?.Invoke();
            Notice?.Invoke(Settings.Mode == CueMode.Checklist
                ? "Add a talking point or two first, one per line."
                : "Paste or import a script first. Text in [brackets] alone has nothing to follow.");
            return;
        }

        ShowPill();
        SetState(CueState.Preparing);
        try
        {
            await EnsureRecognizerAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            SetState(CueState.Stopped);
            _pill?.ShowMessage("Speech recognition could not start · " + ex.Message);
            Notice?.Invoke("Speech recognition could not start: " + ex.Message);
            return;
        }
        if (State != CueState.Preparing) return;   // stopped while loading
        ShowCurrentView();
        if (_presentation.IsFinished) _presentation.Restart();
        Listen();
    }

    private void Listen()
    {
        if (_presentation is null || _recognizer is null) return;
        _finishTimer.Stop();
        try
        {
            if (_file is not null) _file.Start();
            else _mic.Start(Settings.Microphone);
            _appliedMic = Settings.Microphone;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            SetState(CueState.Paused);
            SetNote("No microphone could be opened · " + ex.Message);
            return;
        }
        _note = null;
        _pace.Reset();
        _talkClock.Start();
        _paceTimer.Start();
        SetState(CueState.Listening);
    }

    public void Pause()
    {
        if (State is not (CueState.Listening or CueState.Finished)) return;
        StopListening();
        if (State == CueState.Listening) SetState(CueState.Paused);
    }

    private void StopListening()
    {
        _finishTimer.Stop();
        _mic.Stop();
        _file?.Stop();
        _recognizer?.EndUtterance();
        _presentation?.EndUtterance();   // its final may arrive after we stop listening
        _talkClock.Stop();
        _paceTimer.Stop();
        _pill?.SetLevel(0);
    }

    public void Restart()
    {
        if (_presentation is null || State == CueState.Stopped) { Start(); return; }
        _presentation.Restart();
        _file?.Rewind();
        _pace.Reset();
        if (State is CueState.Finished or CueState.Paused) Listen();
    }

    public void Stop()
    {
        if (State == CueState.Stopped) return;
        StopListening();
        SetState(CueState.Stopped);
        _pill?.Disappear();
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) _ui.BeginInvoke(Pause);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        _ui.BeginInvoke(Place, DispatcherPriority.Background);

    // ---------- speech ----------

    private async Task<StreamingRecognizer> EnsureRecognizerAsync()
    {
        var model = SpeechModels.Find(Settings.SpeechModel);
        if (_recognizer is not null && _recognizerModel == model.Id) return _recognizer;
        if (_loading is not null) return await _loading;

        _loading = LoadAsync(model);
        try
        {
            var recognizer = await _loading;
            var old = _recognizer;
            _recognizer = recognizer;
            _recognizerModel = model.Id;
            old?.Dispose();
            recognizer.PartialText += text => _ui.BeginInvoke(() => Heard(recognizer, text, final: false));
            recognizer.FinalText += text => _ui.BeginInvoke(() => Heard(recognizer, text, final: true));
            recognizer.Failed += ex => _ui.BeginInvoke(() =>
            {
                Log.Error(ex);
                Pause();
                SetNote("Speech recognition stopped · " + ex.Message);
            });
            SetSpeechStatus("Ready");
            return recognizer;
        }
        catch (Exception ex)
        {
            SetSpeechStatus("Failed · " + ex.Message);
            throw;
        }
        finally
        {
            _loading = null;
        }
    }

    private async Task<StreamingRecognizer> LoadAsync(SpeechModel model)
    {
        if (!_models.IsInstalled(model))
        {
            var progress = new Progress<double>(p =>
            {
                SetSpeechStatus($"Downloading {p * 100:0}% of {model.SizeText}");
                if (State == CueState.Preparing) _pill?.ShowMessage($"Downloading speech recognition · {p * 100:0}% of {model.SizeText}, only once");
            });
            var watch = Stopwatch.StartNew();
            await _models.InstallAsync(model, progress);
            Log.Info($"Downloaded {model.Id} in {watch.Elapsed.TotalSeconds:0} s");
        }
        SetSpeechStatus("Loading…");
        if (State == CueState.Preparing) _pill?.ShowMessage("Loading speech recognition…");
        var folder = _models.FolderOf(model);
        var load = Stopwatch.StartNew();
        var recognizer = await Task.Run(() => StreamingRecognizer.Load(folder, model));
        Log.Info($"Loaded {model.Id} in {load.ElapsedMilliseconds} ms");
        return recognizer;
    }

    /// <summary>Downloads the chosen model now (from Settings) instead of on first Start.</summary>
    public async Task DownloadModelAsync()
    {
        try { await EnsureRecognizerAsync(); }
        catch (Exception ex) { Log.Error(ex); /* the status line shows it */ }
    }

    private void Heard(StreamingRecognizer from, string text, bool final)
    {
        // Ignore a replaced recogniser, and anything heard while not listening.
        if (from != _recognizer || _presentation is null || State != CueState.Listening) return;
        if (final) _presentation.HearFinal(text);
        else _presentation.HearPartial(text);
        _judge?.Heard();
    }

    /// <summary>
    /// Moves the listening dot with the voice. The pill is a layered window, so every change redraws the
    /// whole of it: only visible changes go through, at most about 15 times a second.
    /// </summary>
    private void OnLevel(float level)
    {
        _level = level;
        var now = Environment.TickCount64;
        if (_levelQueued || now - _levelAt < 66 || Math.Abs(level - _levelShown) < 0.06) return;
        _levelQueued = true;
        _levelAt = now;
        _ui.BeginInvoke(() =>
        {
            _levelQueued = false;
            _levelShown = _level;
            if (State == CueState.Listening) _pill?.SetLevel(_level);
        }, DispatcherPriority.Render);
    }

    // ---------- presentation and pill ----------

    private void SetPresentation(Presentation presentation)
    {
        if (_presentation is not null) _presentation.Moved -= OnMoved;
        _presentation = presentation;
        presentation.Moved += OnMoved;
        _file?.Rewind();
        _pace.Reset();
        _talkClock.Reset();
        _appliedJudge = null;
        CreateJudge();
    }

    private string JudgeSignature() =>
        $"{_presentation?.GetHashCode()}|{Settings.JudgeEnabled}|{Settings.JudgeBaseUrl}|{Settings.JudgeModel}|{Settings.JudgeKeyProtected}";

    private void CreateJudge()
    {
        var signature = JudgeSignature();
        if (signature == _appliedJudge) return;
        _appliedJudge = signature;

        _judge?.Dispose();
        _judge = null;
        if (_presentation is not ChecklistPresentation checklist || !Settings.JudgeEnabled) return;
        var key = Secrets.Unprotect(Settings.JudgeKeyProtected);
        if (key.Length == 0 && !IsLocal(Settings.JudgeBaseUrl))
        {
            SetNote("Checklist AI needs an API key");
            return;
        }
        if (!Uri.TryCreate(Settings.JudgeBaseUrl, UriKind.Absolute, out _))
        {
            SetNote("Checklist AI address is not a web address");
            return;
        }
        var judge = new ChatTopicJudge(Http, Settings.JudgeBaseUrl, Settings.JudgeModel, key);
        _judge = new JudgeLoop(checklist.Session, judge, action => _ui.BeginInvoke(action));
        _judge.Failed += message =>
        {
            Log.Info("Checklist AI: " + message);
            SetNote("Checklist AI · " + Shorten(message, 70));
        };
        _judge.Answered += _ =>
        {
            if (_note?.StartsWith("Checklist AI", StringComparison.Ordinal) == true) SetNote(null);
        };
    }

    internal static bool IsLocal(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.IsLoopback || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase));

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    private void OnMoved()
    {
        if (_presentation is null) return;
        if (_pill is not null)
        {
            switch (_presentation)
            {
                case ScriptPresentation s: _pill.Script.SetPosition(s.Session.Position); break;
                case ChecklistPresentation c: _pill.Checklist.SetPosition(c.Session.Position); break;
            }
        }
        _pace.Record(_presentation.Done);
        UpdatePace();
        ProgressChanged?.Invoke();

        if (_presentation.IsFinished && State == CueState.Listening)
        {
            SetState(CueState.Finished);
            _finishTimer.Start();   // keep listening a moment so the last words land, then free the microphone
        }
        else if (!_presentation.IsFinished && State == CueState.Finished)
        {
            Listen();
        }
    }

    private void FreeMicAfterFinish()
    {
        _finishTimer.Stop();
        if (State == CueState.Finished) StopListening();
    }

    private void ShowPill()
    {
        if (_pill is null)
        {
            _pill = new PrompterWindow();
            _pill.Command += Run;
            _pill.Nudge += steps => Move(p => p.Nudge(steps));
            _pill.Dragged += OnDragged;
            _pill.PlacementChanged += Place;
            _pill.ApplyLook(Settings);
            _pill.SetHiddenFromRecordings(Settings.HideFromRecordings);
            _pill.SetClickThrough(Settings.ClickThrough);
        }
        ShowCurrentView();
        if (!_pill.IsShown) _pill.Appear();
        Place();
        UpdateStatus();
        UpdatePace();
    }

    private void ShowCurrentView()
    {
        if (_pill is null || _presentation is null) return;
        switch (_presentation)
        {
            case ScriptPresentation s:
                _pill.Script.SetScript(s.Session.Tokens, s.Session.Position);
                _pill.ShowScript();
                break;
            case ChecklistPresentation c:
                _pill.Checklist.SetItems(c.Session.Items, c.Session.Position);
                _pill.ShowChecklist();
                break;
        }
    }

    private void Place()
    {
        if (_pill is null || _pill.Handle == 0 || !_pill.IsVisible) return;
        var monitor = Monitors.Find(Settings.Monitor);
        _pill.SetFloating((Settings.OffsetY ?? 0) > 0);
        Placement.TopCentre(_pill.Handle, monitor, Settings.OffsetX ?? 0, Settings.OffsetY ?? 0);
    }

    private void OnDragged()
    {
        if (_pill is null) return;
        var (monitor, x, y) = Placement.Measure(_pill.Handle);
        Settings.Monitor = monitor.IsPrimary ? null : monitor.Device;
        Settings.OffsetX = x == 0 ? null : x;
        Settings.OffsetY = y == 0 ? null : y;
        Place();   // snaps to the top centre when close, and fixes the corners
        SaveSoon();
        StateChanged?.Invoke();
    }

    private void SetState(CueState state)
    {
        if (State != state) Log.Info($"{State} -> {state}");
        State = state;
        UpdateStatus();
        StateChanged?.Invoke();
        ProgressChanged?.Invoke();
    }

    private void SetNote(string? note)
    {
        _note = note;
        UpdateStatus();
    }

    private string Keys(string action) =>
        Settings.Hotkeys.TryGetValue(action, out var k) && Shortcut.TryParse(k, out var g) ? g.Display() : "";

    private void UpdateStatus()
    {
        if (_pill is null) return;
        var status = State switch
        {
            CueState.Preparing => "Getting ready",
            CueState.Listening => "Listening",
            CueState.Paused => "Paused",
            CueState.Finished => "Done",
            _ => "Stopped",
        };
        var hint = State switch
        {
            CueState.Paused => $"Click or {Keys(HotkeyActions.StartPause)} to resume",
            CueState.Finished => $"{Keys(HotkeyActions.Restart)} to start over",
            CueState.Listening when _presentation is ChecklistPresentation && _judge is null => "Key words",
            _ => "",
        };
        _pill.SetStatus(status, _note ?? hint, State == CueState.Listening, _note is not null);
    }

    private void UpdatePace()
    {
        if (_pill is null || _presentation is null) return;
        if (!Settings.ShowPace) { _pill.SetPace(""); return; }
        if (_presentation is ChecklistPresentation)
        {
            _pill.SetPace($"{_presentation.Done}/{_presentation.Total} · {PaceMeter.Format(_talkClock.Elapsed)}");
            return;
        }
        var left = _pace.TimeLeft(_presentation.Total - _presentation.Done);
        var wpm = _pace.WordsPerMinute;
        _pill.SetPace(wpm is { } w ? $"{w:0} wpm · {PaceMeter.Format(left)} left" : $"{PaceMeter.Format(left)} left");
    }

    // ---------- settings ----------

    /// <summary>Call after changing <see cref="Settings"/>; applies and saves.</summary>
    public void SettingsChanged()
    {
        ApplySettings();
        SaveSoon();
    }

    private void ApplySettings()
    {
        Settings.Normalized();

        var hotkeys = string.Join(';', Settings.Hotkeys.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value));
        if (hotkeys != _appliedHotkeys)
        {
            _appliedHotkeys = hotkeys;
            HotkeyProblems = _hotkeys.Register(Settings.Hotkeys);
        }

        if (_pill is not null)
        {
            _pill.ApplyLook(Settings);
            _pill.SetHiddenFromRecordings(Settings.HideFromRecordings);
            _pill.SetClickThrough(Settings.ClickThrough);
            Place();
            UpdateStatus();
            UpdatePace();
        }
        CreateJudge();
        if (State == CueState.Listening && _file is null && Settings.Microphone != _appliedMic)
        {
            try
            {
                _mic.Start(Settings.Microphone);
                _appliedMic = Settings.Microphone;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                Pause();
                SetNote("That microphone could not be opened · " + ex.Message);
            }
        }
        ApplyAutostart();
        StateChanged?.Invoke();
    }

    private void ApplyAutostart()
    {
        try
        {
            if (Autostart.IsEnabled("Cue") == Settings.StartWithWindows) return;
            Autostart.Set("Cue", Settings.StartWithWindows, $"\"{LauncherPath()}\" --hidden");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Error(ex);
        }
    }

    /// <summary>The exe that survives updates: the installer's launcher if installed, else this exe.</summary>
    private static string LauncherPath()
    {
        var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Cue.exe");
        var folder = Path.GetDirectoryName(exe)!;
        var parent = Path.GetDirectoryName(folder);
        if (Path.GetFileName(folder).Equals("current", StringComparison.OrdinalIgnoreCase) && parent is not null &&
            File.Exists(Path.Combine(parent, "Update.exe")) && File.Exists(Path.Combine(parent, "Cue.exe")))
            return Path.Combine(parent, "Cue.exe");
        return exe;
    }

    /// <summary>Picks up a different speech model on the next Start.</summary>
    public void SpeechModelChanged()
    {
        var model = SpeechModels.Find(Settings.SpeechModel);
        SetSpeechStatus(_models.IsInstalled(model) ? "Ready" : $"Not downloaded yet ({model.SizeText})");
        SaveSoon();
    }

    public void SaveSoon()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void SaveNow()
    {
        _saveTimer.Stop();
        try { _store.Save(Settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error(ex);   // tried again on the next change
        }
    }

    private void SetSpeechStatus(string status)
    {
        SpeechStatus = status;
        SpeechStatusChanged?.Invoke();
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SaveNow();
        _mic.Dispose();
        _file?.Dispose();
        _hotkeys.Dispose();
        _judge?.Dispose();
        _recognizer?.Dispose();
        _pill?.Close();
    }
}
