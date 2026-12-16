using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Cue.Core.Checklist;
using Cue.Core.Import;
using Cue.Core.Script;
using Cue.Core.Settings;
using Cue.Judge;
using Cue.Speech;
using Cue.Windows;
using Microsoft.Win32;

namespace Cue.App.Main;

/// <summary>A preset for the checklist AI.</summary>
public sealed record JudgeService(string Name, string BaseUrl, string Model, string? KeyPage)
{
    public override string ToString() => Name;

    public static readonly JudgeService[] All =
    [
        new("OpenRouter", "https://openrouter.ai/api/v1", "google/gemini-3.1-flash-lite", "https://openrouter.ai/settings/keys"),
        new("Google Gemini", "https://generativelanguage.googleapis.com/v1beta/openai", "gemini-3.5-flash-lite", "https://aistudio.google.com/apikey"),
        new("OpenAI", "https://api.openai.com/v1", "gpt-5-nano", "https://platform.openai.com/api-keys"),
        new("Ollama (on this PC)", "http://localhost:11434/v1", "qwen3:4b", null),
        new("LM Studio (on this PC)", "http://localhost:1234/v1", "local-model", null),
        new("Other (OpenAI-compatible)", "", "", null),
    ];

    public static JudgeService For(string baseUrl) =>
        All.FirstOrDefault(s => s.BaseUrl.Length > 0 && string.Equals(s.BaseUrl, baseUrl.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)) ?? All[^1];
}

/// <summary>A row in the shortcut list.</summary>
public sealed record ShortcutRow(string Action, string Description, string Keys, string Problem);

public partial class MainWindow : Window
{
    private readonly Controller _controller;
    private readonly DispatcherTimer _statsTimer;
    private bool _loading = true;   // controls raise change events while the window is being built
    private bool _toldAboutTray;
    private string? _recording;     // the shortcut being recorded

    public MainWindow(Controller controller)
    {
        _controller = controller;
        InitializeComponent();
        _statsTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => UpdateStats(), Dispatcher) { IsEnabled = false };
        LinesStepper.ValueChanged += _ => OnLook(this, new RoutedEventArgs());
        HighlightStepper.ValueChanged += _ => OnLook(this, new RoutedEventArgs());
        LoadSettings();

        controller.StateChanged += () => Dispatcher.BeginInvoke(OnStateChanged);
        controller.ProgressChanged += () => Dispatcher.BeginInvoke(UpdateStats);
        controller.SpeechStatusChanged += () => Dispatcher.BeginInvoke(ShowSpeechStatus);
        controller.Notice += message => Dispatcher.BeginInvoke(() => ShowNotice(message));
        SourceInitialized += (_, _) => DarkTitleBar.Apply(new WindowInteropHelper(this).Handle, 0x0B, 0x0B, 0x0C);
        OnStateChanged();
        ShowSpeechStatus();
    }

    private CueSettings S => _controller.Settings;

    /// <summary>Set by the app when it is really quitting, so closing is not turned into hiding.</summary>
    public bool Quitting { get; set; }

    /// <summary>Raised the first time the window is closed while Cue keeps running.</summary>
    public event Action? HiddenToTray;

    private void LoadSettings()
    {
        _loading = true;
        ScriptBox.Text = S.Script;
        ChecklistBox.Text = S.Checklist;
        (S.Mode == CueMode.Checklist ? ChecklistTab : ScriptTab).IsChecked = true;

        FontSizeSlider.Value = S.FontSize;
        WidthSlider.Value = S.PanelWidth;
        LinesStepper.Value = S.Lines;
        HighlightStepper.Value = S.HighlightWords;
        ShowPaceBox.IsChecked = S.ShowPace;
        HiddenBox.IsChecked = S.HideFromRecordings;
        ClickThroughBox.IsChecked = S.ClickThrough;
        UpdatesBox.IsChecked = S.CheckForUpdates;
        AutostartBox.IsChecked = S.StartWithWindows;
        LoadMonitors();

        var mics = new List<string> { "Windows default" };
        mics.AddRange(Microphone.Devices());
        MicBox.ItemsSource = mics;
        MicBox.SelectedIndex = S.Microphone is null ? 0 : Math.Max(0, mics.IndexOf(S.Microphone));

        ModelBox.ItemsSource = SpeechModels.All;
        ModelBox.SelectedItem = SpeechModels.Find(S.SpeechModel);

        JudgeBox.IsChecked = S.JudgeEnabled;
        ServiceBox.ItemsSource = JudgeService.All;
        ServiceBox.SelectedItem = JudgeService.For(S.JudgeBaseUrl);
        BaseUrlBox.Text = S.JudgeBaseUrl;
        ModelNameBox.Text = S.JudgeModel;
        KeyBox.Password = Secrets.Unprotect(S.JudgeKeyProtected);
        UpdateJudgePanel();

        VersionText.Text = $"Version {Updates.CurrentVersion}. New versions install the next time Cue starts.";
        ShowShortcuts();
        UpdateStats();
        _loading = false;
    }

    private void LoadMonitors()
    {
        var monitors = Monitors.All();
        MonitorBox.ItemsSource = monitors.Select((m, i) => new ComboBoxItem { Content = m.Label(i + 1), Tag = m.Device }).ToList();
        MonitorBox.SelectedIndex = Math.Max(0, monitors.ToList().FindIndex(m => S.Monitor is null ? m.IsPrimary : m.Device == S.Monitor));
    }

    // ---------- tabs ----------

    private void OnTab(object sender, RoutedEventArgs e)
    {
        var settings = SettingsTab.IsChecked == true;
        SettingsPane.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        EditorPane.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
        if (settings)
        {
            var wasLoading = _loading;
            _loading = true;
            LoadMonitors();   // displays may have changed since
            _loading = wasLoading;
            return;
        }
        var checklist = ChecklistTab.IsChecked == true;
        ScriptBox.Visibility = checklist ? Visibility.Collapsed : Visibility.Visible;
        ChecklistBox.Visibility = checklist ? Visibility.Visible : Visibility.Collapsed;
        HideNotice();
        if (!_loading)
        {
            S.Mode = checklist ? CueMode.Checklist : CueMode.Script;
            _controller.SaveSoon();
        }
        OnStateChanged();
    }

    private CueMode ShownMode => ChecklistTab.IsChecked == true ? CueMode.Checklist : CueMode.Script;

    // ---------- presenting ----------

    private void OnPrimary(object sender, RoutedEventArgs e)
    {
        HideNotice();
        if (_controller.PresentingMode == ShownMode)
        {
            _controller.StartOrPause();
            return;
        }
        if (_controller.IsPresenting) _controller.Stop();
        _controller.Start(ShownMode);
    }

    private void OnRestart(object sender, RoutedEventArgs e) => _controller.Restart();

    private void OnStop(object sender, RoutedEventArgs e) => _controller.Stop();

    private void OnStateChanged()
    {
        var here = _controller.PresentingMode == ShownMode;
        PrimaryLabel.Text = !here ? "Start" : _controller.State switch
        {
            CueState.Listening => "Pause",
            CueState.Paused => "Resume",
            CueState.Preparing => "Starting…",
            CueState.Finished => "Again",
            _ => "Start",
        };
        PrimaryKeys.Text = KeysFor(HotkeyActions.StartPause);
        System.Windows.Automation.AutomationProperties.SetName(PrimaryButton, PrimaryLabel.Text);   // screen readers
        StopButton.Visibility = here ? Visibility.Visible : Visibility.Collapsed;
        RestartButton.Visibility = here && _controller.State != CueState.Preparing ? Visibility.Visible : Visibility.Collapsed;
        ImportButton.Visibility = here ? Visibility.Collapsed : Visibility.Visible;

        var wasLoading = _loading;
        _loading = true;
        HiddenBox.IsChecked = S.HideFromRecordings;
        ClickThroughBox.IsChecked = S.ClickThrough;
        _loading = wasLoading;
        if (_recording is null) ShowShortcuts();
        UpdateStats();
    }

    private string KeysFor(string action) =>
        S.Hotkeys.TryGetValue(action, out var k) && Shortcut.TryParse(k, out var g) ? g.Display() : "";

    private void UpdateStats()
    {
        _statsTimer.Stop();
        if (_controller.PresentingMode == ShownMode)
        {
            Stats.Text = _controller.Progress;
            return;
        }
        if (ShownMode == CueMode.Checklist)
        {
            var count = ChecklistParser.Parse(ChecklistBox.Text).Count;
            Stats.Text = count == 1 ? "1 point" : $"{count} points";
        }
        else
        {
            var words = ScriptParser.Parse(ScriptBox.Text).Count(t => !t.IsCue);
            var minutes = Math.Max(1, (int)Math.Round(words / 140.0));
            Stats.Text = words == 0 ? "0 words" : $"{words} words · ~{minutes} min";
        }
    }

    // ---------- editing ----------

    private void OnScriptChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        S.Script = ScriptBox.Text;
        TextEdited();
    }

    private void OnChecklistChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        S.Checklist = ChecklistBox.Text;
        TextEdited();
    }

    private void TextEdited()
    {
        HideNotice();
        _controller.SaveSoon();
        // Counting words on every keystroke is wasteful on long scripts; wait for a pause in typing.
        _statsTimer.Stop();
        _statsTimer.Start();
    }

    private void OnImport(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = ScriptImporter.DialogFilter, Title = "Import a script" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var text = ScriptImporter.Read(dialog.FileName);
            var box = ShownMode == CueMode.Checklist ? ChecklistBox : ScriptBox;
            box.Text = text;
            box.CaretIndex = 0;
            box.ScrollToHome();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            ShowNotice("Couldn't read that file: " + ex.Message);
        }
    }

    private void ShowNotice(string message)
    {
        NoticeText.Text = message;
        NoticeBar.Visibility = Visibility.Visible;
    }

    private void HideNotice() => NoticeBar.Visibility = Visibility.Collapsed;

    private void OnCloseNotice(object sender, RoutedEventArgs e) => HideNotice();

    // ---------- settings ----------

    private void OnLook(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.FontSize = FontSizeSlider.Value;
        S.PanelWidth = WidthSlider.Value;
        S.Lines = LinesStepper.Value;
        S.HighlightWords = HighlightStepper.Value;
        S.ShowPace = ShowPaceBox.IsChecked == true;
        _controller.SettingsChanged();
    }

    private void OnBehaviour(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.HideFromRecordings = HiddenBox.IsChecked == true;
        S.ClickThrough = ClickThroughBox.IsChecked == true;
        S.CheckForUpdates = UpdatesBox.IsChecked == true;
        S.StartWithWindows = AutostartBox.IsChecked == true;
        _controller.SettingsChanged();
    }

    private void OnMonitor(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || MonitorBox.SelectedItem is not ComboBoxItem { Tag: string device }) return;
        var primary = Monitors.All().FirstOrDefault(m => m.IsPrimary)?.Device;
        S.Monitor = device == primary ? null : device;
        S.OffsetX = S.OffsetY = null;
        _controller.SettingsChanged();
    }

    private void OnRecentre(object sender, RoutedEventArgs e)
    {
        _controller.Run("ResetPosition");
        _loading = true;
        LoadMonitors();
        _loading = false;
    }

    private void OnMic(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        S.Microphone = MicBox.SelectedIndex <= 0 ? null : (string)MicBox.SelectedItem;
        _controller.SettingsChanged();
    }

    private void OnModel(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ModelBox.SelectedItem is not SpeechModel model) return;
        S.SpeechModel = model.Id;
        _controller.SpeechModelChanged();
    }

    private void ShowSpeechStatus()
    {
        var model = SpeechModels.Find(S.SpeechModel);
        var installed = _controller.Models.IsInstalled(model);
        var status = _controller.SpeechStatus;
        ModelStatus.Text = status == "Ready" ? "Ready. Runs on this PC; your voice never leaves it." : status;
        DownloadButton.Visibility = installed || status.StartsWith("Downloading", StringComparison.Ordinal) || status.StartsWith("Loading", StringComparison.Ordinal)
            ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void OnDownload(object sender, RoutedEventArgs e)
    {
        DownloadButton.IsEnabled = false;
        await _controller.DownloadModelAsync();
        DownloadButton.IsEnabled = true;
        ShowSpeechStatus();
    }

    private void UpdateJudgePanel()
    {
        JudgePanel.IsEnabled = JudgeBox.IsChecked == true;
        JudgePanel.Opacity = JudgePanel.IsEnabled ? 1 : 0.45;
        KeyLink.IsEnabled = ServiceBox.SelectedItem is JudgeService { KeyPage: not null };
    }

    private void OnJudge(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.JudgeEnabled = JudgeBox.IsChecked == true;
        S.JudgeBaseUrl = BaseUrlBox.Text.Trim();
        S.JudgeModel = ModelNameBox.Text.Trim();
        UpdateJudgePanel();
        _controller.SettingsChanged();
    }

    private void OnService(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ServiceBox.SelectedItem is not JudgeService service) return;
        if (service.BaseUrl.Length > 0)
        {
            BaseUrlBox.Text = service.BaseUrl;
            ModelNameBox.Text = service.Model;
        }
        OnJudge(sender, e);
    }

    private void OnKey(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.JudgeKeyProtected = Secrets.Protect(KeyBox.Password.Trim());
        _controller.SettingsChanged();
    }

    private void OnGetKey(object sender, RoutedEventArgs e)
    {
        if (ServiceBox.SelectedItem is JudgeService { KeyPage: { } page }) OpenUrl(page);
    }

    private async void OnTestJudge(object sender, RoutedEventArgs e)
    {
        OnKey(sender, e);
        OnJudge(sender, e);
        JudgeStatus.Foreground = (System.Windows.Media.Brush)FindResource("Secondary");
        JudgeStatus.Text = "Asking…";
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            var judge = new ChatTopicJudge(http, S.JudgeBaseUrl, S.JudgeModel, KeyBox.Password);
            var watch = Stopwatch.StartNew();
            // A paraphrase that shares no key words with the point, then one that only announces it.
            var yes = await judge.CoversAsync(new TopicQuestion("Pricing", "Introductions", "Questions",
                "so what does it cost, it's ten dollars a month for a team and free for one person"), default);
            var no = await judge.CoversAsync(new TopicQuestion("Pricing", "Introductions", "Questions",
                "we'll get to what it costs in a minute, first a bit about us"), default);
            var ms = watch.ElapsedMilliseconds / 2;
            var good = yes == true && no == false;
            JudgeStatus.Foreground = (System.Windows.Media.Brush)FindResource(good ? "Good" : "Warning");
            JudgeStatus.Text = good
                ? $"Works. It answered both test cases correctly, in about {ms} ms each."
                : yes is null || no is null
                    ? "It answered with something other than yes or no. Try another model."
                    : "It answered, but got one of two easy cases wrong. Try a stronger model.";
        }
        catch (Exception ex)
        {
            JudgeStatus.Foreground = (System.Windows.Media.Brush)FindResource("Warning");
            JudgeStatus.Text = ex is TaskCanceledException ? "No answer within 30 seconds." : "Failed: " + ex.Message;
        }
    }

    // ---------- shortcuts ----------

    private void ShowShortcuts()
    {
        ShortcutList.ItemsSource = CueSettings.DefaultHotkeys.Keys.Select(action =>
        {
            var keys = action == _recording ? "Press keys…" : KeysFor(action);
            var problem = _controller.HotkeyProblems.TryGetValue(action, out var p) ? p : "";
            return new ShortcutRow(action, HotkeyActions.Describe(action), keys.Length == 0 ? "None" : keys, problem);
        }).ToList();
    }

    private void OnShortcutClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string action }) return;
        _recording = action;
        ShowShortcuts();
        // The list was rebuilt; focus the new keycap for this action so it receives the keys.
        Dispatcher.BeginInvoke(() =>
        {
            foreach (var button in FindKeycaps())
                if (button.Tag as string == action) button.Focus();
        }, DispatcherPriority.Loaded);
    }

    private IEnumerable<Button> FindKeycaps()
    {
        for (var i = 0; i < ShortcutList.Items.Count; i++)
        {
            if (ShortcutList.ItemContainerGenerator.ContainerFromIndex(i) is not ContentPresenter presenter) continue;
            presenter.ApplyTemplate();
            if (System.Windows.Media.VisualTreeHelper.GetChildrenCount(presenter) == 0) continue;
            if (System.Windows.Media.VisualTreeHelper.GetChild(presenter, 0) is Grid grid)
                foreach (var child in grid.Children)
                    if (child is Button b) yield return b;
        }
    }

    private void OnShortcutBlur(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_recording is null || sender is not Button { Tag: string action } || action != _recording) return;
        _recording = null;
        ShowShortcuts();
    }

    private void OnShortcutKey(object sender, KeyEventArgs e)
    {
        if (sender is not Button { Tag: string action } || _recording != action) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { _recording = null; ShowShortcuts(); Keyboard.ClearFocus(); return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;
        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.None) return;   // a global shortcut needs at least one modifier
        S.Hotkeys[action] = new Shortcut(modifiers, key).ToString();
        _recording = null;
        _controller.SettingsChanged();
        ShowShortcuts();
        Keyboard.ClearFocus();
    }

    private void OnResetShortcuts(object sender, RoutedEventArgs e)
    {
        S.Hotkeys = new Dictionary<string, string>(CueSettings.DefaultHotkeys);
        _controller.SettingsChanged();
        ShowShortcuts();
    }

    // ---------- app ----------

    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        UpdateButton.IsEnabled = false;
        VersionText.Text = "Checking…";
        VersionText.Text = await Updates.CheckAndApplyAsync(interactive: true);
        UpdateButton.IsEnabled = true;
    }

    private void OnOpenLogs(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Controller.DataFolder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Controller.DataFolder}\"") { UseShellExecute = true });
    }

    private static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    // ---------- closing ----------

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (Quitting) return;
        // Closing the window keeps Cue running in the tray, so the shortcuts keep working.
        e.Cancel = true;
        _controller.SaveNow();
        Hide();
        if (!_toldAboutTray)
        {
            _toldAboutTray = true;
            HiddenToTray?.Invoke();
        }
    }
}
