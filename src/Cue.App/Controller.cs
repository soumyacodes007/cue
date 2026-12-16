using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using Cue.App.Prompter;
using Cue.Core.Pacing;
using Cue.Core.Settings;
using Cue.Judge;
using Cue.Speech;
using Cue.Windows;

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
    private readonly Hotkeys _hotkeys = new();
    private readonly PaceMeter _pace;
    private readonly Stopwatch _talkClock = new();
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _paceTimer;

    private PrompterWindow? _pill;
    private StreamingRecognizer? _recognizer;
    private string? _recognizerModel;
    private Task<StreamingRecognizer>? _loading;
    private Presentation? _presentation;
    private JudgeLoop? _judge;
    private float _level;
    private bool _levelQueued;
    private string? _judgeNote;

    private readonly FileAudio? _file;

    /// <param name="audioFile">A WAV file to play in place of the microphone (Cue.exe --audio file.wav).</param>
    public Controller(Dispatcher ui, string? audioFile = null)
    {
        _ui = ui;
        _pace = new PaceMeter(() => _talkClock.Elapsed);
        Settings = _store.Load();
        _saveTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => SaveNow(), ui) { IsEnabled = false };
        _paceTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => UpdatePace(), ui) { IsEnabled = false };

        _hotkeys.Pressed += Run;
        _mic.Samples += samples => _recognizer?.Accept(samples);
        _mic.Level += OnLevel;
        if (audioFile is not null)
        {
            _file = new FileAudio(audioFile);
            _file.Samples += samples => _recognizer?.Accept(samples);
            _file.Level += OnLevel;
        }
        _mic.Lost += ex => _ui.BeginInvoke(() =>
        {
            Pause();
            _pill?.ShowMessage("The microphone stopped: " + ex.Message);
        });
    }

    public CueSettings Settings { get; }
    public CueState State { get; private set; } = CueState.Stopped;
    public ModelStore Models => _models;

    /// <summary>Speech model status for the main window: "Ready", "Downloading 40%", an error…</summary>
    public string SpeechStatus { get; private set; } = "";

    public event Action? StateChanged;
    public event Action? SpeechStatusChanged;
    public event Action? OpenRequested;

    /// <summary>Shortcuts another app owns, by action, with the reason.</summary>
    public IReadOnlyDictionary<string, string> HotkeyProblems { get; private set; } = new Dictionary<string, string>();

    public void Initialize()
    {
        ApplySettings();
        var model = SpeechModels.Find(Settings.SpeechModel);
        SetSpeechStatus(_models.IsInstalled(model) ? "Ready" : $"Not downloaded yet ({model.SizeText})");
        if (_models.IsInstalled(model)) _ = EnsureRecognizerAsync(); // warm up so Start is instant
    }

    // ---------- commands ----------

    public void Run(string action)
    {
        switch (action)
        {
            case HotkeyActions.StartPause: StartOrPause(); break;
            case HotkeyActions.Restart: Restart(); break;
            case HotkeyActions.Back: _presentation?.Back(); _pace.Reset(); break;
            case HotkeyActions.Forward: _presentation?.Forward(); _pace.Reset(); break;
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
                Settings.OffsetX = Settings.OffsetY = null;
                SettingsChanged();
                break;
            case "Open": OpenRequested?.Invoke(); break;
        }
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

    /// <summary>Starts presenting the current mode's text; an unchanged text resumes where it stopped.</summary>
    public async void Start()
    {
        if (State is CueState.Preparing or CueState.Listening) return;
        var text = Settings.Mode == CueMode.Checklist ? Settings.Checklist : Settings.Script;
        if (_presentation is null || _presentation.Mode != Settings.Mode || _presentation.Source != text)
            SetPresentation(Presentation.Create(Settings.Mode, text));
        if (_presentation!.IsEmpty)
        {
            OpenRequested?.Invoke();
            MessageBox.Show(Settings.Mode == CueMode.Checklist ? "Add a talking point or two first." : "Paste or import a script first.",
                "Cue", MessageBoxButton.OK, MessageBoxImage.Information);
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
            SetState(CueState.Stopped);
            _pill?.ShowMessage("Speech recognition could not start: " + ex.Message);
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
        try
        {
            if (_file is not null) _file.Start();
            else _mic.Start(Settings.Microphone);
        }
        catch (Exception ex)
        {
            SetState(CueState.Paused);
            _pill?.ShowMessage("No microphone could be opened: " + ex.Message);
            return;
        }
        _pace.Reset();
        _talkClock.Start();
        _paceTimer.Start();
        SetState(CueState.Listening);
    }

    public void Pause()
    {
        if (State is not (CueState.Listening or CueState.Finished)) return;
        _mic.Stop();
        _file?.Stop();
        _recognizer?.EndUtterance();
        _talkClock.Stop();
        _paceTimer.Stop();
        if (State == CueState.Listening) SetState(CueState.Paused);
    }

    public void Restart()
    {
        if (_presentation is null) { Start(); return; }
        _presentation.Restart();
        _file?.Rewind();
        _pace.Reset();
        if (State is CueState.Finished or CueState.Paused) Listen();
        else if (State == CueState.Stopped) Start();
    }

    public void Stop()
    {
        if (State == CueState.Stopped) return;
        Pause();
        SetState(CueState.Stopped);
        _pill?.Hide();
    }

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
            _recognizer?.Dispose();
            _recognizer = recognizer;
            _recognizerModel = model.Id;
            recognizer.PartialText += text => _ui.BeginInvoke(() => Heard(text, final: false));
            recognizer.FinalText += text => _ui.BeginInvoke(() => Heard(text, final: true));
            recognizer.Failed += ex => _ui.BeginInvoke(() =>
            {
                Pause();
                _pill?.ShowMessage("Speech recognition stopped: " + ex.Message);
            });
            SetSpeechStatus("Ready");
            return recognizer;
        }
        catch (Exception ex)
        {
            SetSpeechStatus("Failed: " + ex.Message);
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
                var text = $"Downloading the speech model {p * 100:0}% of {model.SizeText}";
                SetSpeechStatus(text);
                if (State == CueState.Preparing) _pill?.ShowMessage(text + "… (only once)");
            });
            await _models.InstallAsync(model, progress);
        }
        SetSpeechStatus("Loading…");
        if (State == CueState.Preparing) _pill?.ShowMessage("Loading speech recognition…");
        var folder = _models.FolderOf(model);
        return await Task.Run(() => StreamingRecognizer.Load(folder, model));
    }

    /// <summary>Downloads the chosen model now (from Settings) instead of on first Start.</summary>
    public async Task DownloadModelAsync()
    {
        try { await EnsureRecognizerAsync(); }
        catch (Exception) { /* status already shows the error */ }
    }

    private void Heard(string text, bool final)
    {
        if (_presentation is null || State != CueState.Listening) return;
        if (final) _presentation.HearFinal(text);
        else _presentation.HearPartial(text);
        _judge?.Heard();
    }

    private void OnLevel(float level)
    {
        _level = level;
        if (_levelQueued) return;
        _levelQueued = true;
        _ui.BeginInvoke(() =>
        {
            _levelQueued = false;
            if (State == CueState.Listening) _pill?.SetLevel(_level);
        }, DispatcherPriority.Render);
    }

    // ---------- presentation and pill ----------

    private void SetPresentation(Presentation presentation)
    {
        if (_presentation is not null) _presentation.Moved -= OnMoved;
        _judge?.Dispose();
        _judge = null;
        _presentation = presentation;
        presentation.Moved += OnMoved;
        _file?.Rewind();
        _pace.Reset();
        _talkClock.Reset();
        CreateJudge();
    }

    private void CreateJudge()
    {
        _judge?.Dispose();
        _judge = null;
        _judgeNote = null;
        if (_presentation is not ChecklistPresentation checklist || !Settings.JudgeEnabled) return;
        var key = Secrets.Unprotect(Settings.JudgeKeyProtected);
        if (key.Length == 0 && !IsLocal(Settings.JudgeBaseUrl))
        {
            _judgeNote = "AI judge needs a key";
            return;
        }
        var judge = new ChatTopicJudge(Http, Settings.JudgeBaseUrl, Settings.JudgeModel, key);
        _judge = new JudgeLoop(checklist.Session, judge, action => _ui.BeginInvoke(action));
        _judge.Failed += message =>
        {
            _judgeNote = "AI judge: " + Shorten(message, 60);
            UpdateStatus();
        };
        _judge.Answered += _ =>
        {
            if (_judgeNote is null) return;
            _judgeNote = null;
            UpdateStatus();
        };
    }

    internal static bool IsLocal(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.IsLoopback || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase));

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    private void OnMoved()
    {
        if (_presentation is null || _pill is null) return;
        switch (_presentation)
        {
            case ScriptPresentation s: _pill.Script.SetPosition(s.Session.Position); break;
            case ChecklistPresentation c: _pill.Checklist.SetPosition(c.Session.Position); break;
        }
        _pace.Record(_presentation.Done);
        UpdatePace();
        if (_presentation.IsFinished && State == CueState.Listening)
        {
            SetState(CueState.Finished);
            // Keep listening a moment so the last words land, then free the microphone.
            var timer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (t, _) =>
            {
                ((DispatcherTimer)t!).Stop();
                if (State == CueState.Finished) { _mic.Stop(); _file?.Stop(); _talkClock.Stop(); _paceTimer.Stop(); }
            }, _ui);
            timer.Start();
        }
        else if (!_presentation.IsFinished && State == CueState.Finished)
        {
            Listen();
        }
    }

    private void ShowPill()
    {
        if (_pill is null)
        {
            _pill = new PrompterWindow();
            _pill.Command += Run;
            _pill.Nudge += steps => { _presentation?.Nudge(steps); _pace.Reset(); };
            _pill.Dragged += OnDragged;
            _pill.PlacementChanged += Place;
            _pill.ApplyLook(Settings);
            _pill.SetHiddenFromRecordings(Settings.HideFromRecordings);
            _pill.SetClickThrough(Settings.ClickThrough);
        }
        ShowCurrentView();
        if (!_pill.IsVisible) _pill.Show();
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
        if (_pill is null || _pill.Handle == 0) return;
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
    }

    private void SetState(CueState state)
    {
        State = state;
        UpdateStatus();
        StateChanged?.Invoke();
    }

    private void UpdateStatus()
    {
        if (_pill is null) return;
        var keys = Settings.Hotkeys.TryGetValue(HotkeyActions.StartPause, out var k) && Shortcut.TryParse(k, out var g) ? g.Display() : "";
        var (status, listening) = State switch
        {
            CueState.Preparing => ("Getting ready…", false),
            CueState.Listening => ("Listening", true),
            CueState.Paused => ($"Paused · click or {keys}", false),
            CueState.Finished => ("Done · Ctrl+Alt+R to restart", false),
            _ => ("Stopped", false),
        };
        if (_presentation is ChecklistPresentation && State == CueState.Listening)
            status += _judgeNote is not null ? $" · {_judgeNote}" : _judge is not null ? " · AI" : " · key words";
        _pill.SetStatus(status, listening);
    }

    private void UpdatePace()
    {
        if (_pill is null || _presentation is null || !Settings.ShowPace) return;
        if (_presentation is ChecklistPresentation)
        {
            _pill.SetPace($"{_presentation.Done}/{_presentation.Total} · {PaceMeter.Format(_talkClock.Elapsed)}");
            return;
        }
        var left = _pace.TimeLeft(_presentation.Total - _presentation.Done);
        var wpm = _pace.WordsPerMinute;
        _pill.SetPace(wpm is { } w ? $"{w:0} wpm · {PaceMeter.Format(left)} left" : $"~{PaceMeter.Format(left)} left");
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
        HotkeyProblems = _hotkeys.Register(Settings.Hotkeys);
        if (_pill is not null)
        {
            _pill.ApplyLook(Settings);
            _pill.SetHiddenFromRecordings(Settings.HideFromRecordings);
            _pill.SetClickThrough(Settings.ClickThrough);
            Place();
            ShowCurrentView();
            UpdateStatus();
            UpdatePace();
        }
        if (_presentation is ChecklistPresentation) CreateJudge();
        if (State == CueState.Listening && _mic.IsRunning) _mic.Start(Settings.Microphone);
        StateChanged?.Invoke();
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
        catch (IOException) { /* try again on the next change */ }
    }

    private void SetSpeechStatus(string status)
    {
        SpeechStatus = status;
        SpeechStatusChanged?.Invoke();
    }

    public void Dispose()
    {
        SaveNow();
        _mic.Dispose();
        _file?.Dispose();
        _hotkeys.Dispose();
        _judge?.Dispose();
        _recognizer?.Dispose();
        _pill?.Close();
    }
}
