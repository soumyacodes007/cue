using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cue.Core.Checklist;
using Cue.Core.Import;
using Cue.Core.Pacing;
using Cue.Core.Script;
using Cue.Core.Settings;
using Cue.Judge;
using Cue.Speech;
using Cue.Windows;
using Microsoft.Win32;

namespace Cue.App.Main;

/// <summary>A preset for the checklist AI.</summary>
public sealed record JudgeService(string Name, string BaseUrl, string Model, bool NeedsKey)
{
    public override string ToString() => Name;

    public static readonly JudgeService[] All =
    [
        new("Google Gemini", "https://generativelanguage.googleapis.com/v1beta/openai", "gemini-3.5-flash-lite", true),
        new("OpenRouter", "https://openrouter.ai/api/v1", "google/gemini-3.1-flash-lite", true),
        new("OpenAI", "https://api.openai.com/v1", "gpt-5-nano", true),
        new("Ollama (on this PC)", "http://localhost:11434/v1", "qwen3:4b", false),
        new("LM Studio (on this PC)", "http://localhost:1234/v1", "local-model", false),
        new("Other (OpenAI-compatible)", "", "", true),
    ];
}

/// <summary>A row in the shortcut list.</summary>
public sealed record ShortcutRow(string Action, string Description, string Keys, string Problem);

public partial class MainWindow : Window
{
    private readonly Controller _controller;
    private bool _loading = true;   // controls raise change events while the window is being built
    private bool _toldAboutTray;

    public MainWindow(Controller controller)
    {
        _controller = controller;
        InitializeComponent();
        LoadSettings();
        controller.StateChanged += OnStateChanged;
        controller.SpeechStatusChanged += () => Dispatcher.BeginInvoke(ShowSpeechStatus);
        OnStateChanged();
        ShowSpeechStatus();
    }

    private CueSettings S => _controller.Settings;

    /// <summary>Set by the app when it is really quitting, so closing is not turned into hiding.</summary>
    public bool Quitting { get; set; }

    /// <summary>Shown once, the first time the window is closed while Cue keeps running.</summary>
    public event Action? HiddenToTray;

    private void LoadSettings()
    {
        _loading = true;
        ScriptBox.Text = S.Script;
        ChecklistBox.Text = S.Checklist;
        Tabs.SelectedIndex = S.Mode == CueMode.Checklist ? 1 : 0;

        FontSizeSlider.Value = S.FontSize;
        WidthSlider.Value = S.PanelWidth;
        LinesSlider.Value = S.Lines;
        HighlightSlider.Value = S.HighlightWords;
        ShowPaceBox.IsChecked = S.ShowPace;
        HiddenBox.IsChecked = S.HideFromRecordings;
        ClickThroughBox.IsChecked = S.ClickThrough;
        UpdatesBox.IsChecked = S.CheckForUpdates;

        var monitors = Monitors.All();
        MonitorBox.ItemsSource = monitors.Select((m, i) => new ComboBoxItem { Content = m.Label(i + 1), Tag = m.Device }).ToList();
        MonitorBox.SelectedIndex = Math.Max(0, monitors.ToList().FindIndex(m => S.Monitor is null ? m.IsPrimary : m.Device == S.Monitor));

        var mics = new List<string> { "Windows default" };
        mics.AddRange(Microphone.Devices());
        MicBox.ItemsSource = mics;
        MicBox.SelectedIndex = S.Microphone is null ? 0 : Math.Max(0, mics.IndexOf(S.Microphone));

        ModelBox.ItemsSource = SpeechModels.All;
        ModelBox.SelectedItem = SpeechModels.Find(S.SpeechModel);

        JudgeBox.IsChecked = S.JudgeEnabled;
        ServiceBox.ItemsSource = JudgeService.All;
        ServiceBox.SelectedItem = JudgeService.All.FirstOrDefault(j => j.BaseUrl == S.JudgeBaseUrl) ?? JudgeService.All[^1];
        BaseUrlBox.Text = S.JudgeBaseUrl;
        ModelNameBox.Text = S.JudgeModel;
        KeyBox.Password = Secrets.Unprotect(S.JudgeKeyProtected);
        JudgePanel.IsEnabled = S.JudgeEnabled;

        VersionText.Text = "Version " + Updates.CurrentVersion;
        ShowShortcuts();
        UpdateTextInfo();
        _loading = false;
    }

    // ---------- start / stop ----------

    private void OnStart(object sender, RoutedEventArgs e) => _controller.StartOrPause();

    private void OnStop(object sender, RoutedEventArgs e) => _controller.Stop();

    private void OnStateChanged()
    {
        StartLabel.Text = _controller.State switch
        {
            CueState.Listening => "Pause",
            CueState.Paused => "Resume",
            CueState.Preparing => "Starting…",
            CueState.Finished => "Restart",
            _ => "Start",
        };
        StartKeys.Text = S.Hotkeys.TryGetValue(HotkeyActions.StartPause, out var k) && Shortcut.TryParse(k, out var g) ? g.Display() : "";
        StopButton.Visibility = _controller.State == CueState.Stopped ? Visibility.Collapsed : Visibility.Visible;
        ShowShortcuts();
    }

    private void ShowSpeechStatus()
    {
        ModelStatus.Text = _controller.SpeechStatus;
        var model = SpeechModels.Find(S.SpeechModel);
        DownloadButton.Visibility = _controller.Models.IsInstalled(model) ? Visibility.Collapsed : Visibility.Visible;
        Footer.Text = "Speech: " + _controller.SpeechStatus;
    }

    // ---------- script and checklist text ----------

    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || e.Source != Tabs) return;
        if (Tabs.SelectedItem == ScriptTab) S.Mode = CueMode.Script;
        else if (Tabs.SelectedItem == ChecklistTab) S.Mode = CueMode.Checklist;
        _controller.SaveSoon();
    }

    private void OnScriptChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        S.Script = ScriptBox.Text;
        UpdateTextInfo();
        _controller.SaveSoon();
    }

    private void OnChecklistChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        S.Checklist = ChecklistBox.Text;
        UpdateTextInfo();
        _controller.SaveSoon();
    }

    private void UpdateTextInfo()
    {
        var words = ScriptParser.Parse(ScriptBox.Text).Count(t => !t.IsCue);
        var minutes = TimeSpan.FromMinutes(words / 140.0);
        ScriptInfo.Text = words == 0 ? "Paste your script below, or import a .txt, .md or .docx file."
            : $"{words} words · about {PaceMeter.Format(minutes)} at 140 words a minute";

        var items = ChecklistParser.Parse(ChecklistBox.Text);
        ChecklistInfo.Text = items.Count == 0 ? "One talking point per line. Bullets and numbers are fine."
            : $"{items.Count} talking point{(items.Count == 1 ? "" : "s")}";
        ChecklistHint.Text = S.JudgeEnabled
            ? "Talk about each point in your own words. The AI model decides when you've covered one; key words count too."
            : "Talk about each point in your own words. A point ticks off once you've said its key words. Turn on the checklist AI in Settings to also catch paraphrases.";
    }

    private void OnImport(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = ScriptImporter.DialogFilter, Title = "Import a script" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var text = ScriptImporter.Read(dialog.FileName);
            if (Tabs.SelectedItem == ChecklistTab) ChecklistBox.Text = text;
            else ScriptBox.Text = text;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            MessageBox.Show(this, "Couldn't read that file: " + ex.Message, "Cue", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---------- settings ----------

    private void OnLookChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.FontSize = FontSizeSlider.Value;
        S.PanelWidth = WidthSlider.Value;
        S.Lines = (int)LinesSlider.Value;
        S.HighlightWords = (int)HighlightSlider.Value;
        S.ShowPace = ShowPaceBox.IsChecked == true;
        _controller.SettingsChanged();
    }

    private void OnBehaviourChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.HideFromRecordings = HiddenBox.IsChecked == true;
        S.ClickThrough = ClickThroughBox.IsChecked == true;
        S.CheckForUpdates = UpdatesBox.IsChecked == true;
        _controller.SettingsChanged();
    }

    /// <summary>Hotkeys and the pill's menu can change these too.</summary>
    public void RefreshToggles()
    {
        _loading = true;
        HiddenBox.IsChecked = S.HideFromRecordings;
        ClickThroughBox.IsChecked = S.ClickThrough;
        _loading = false;
    }

    private void OnMonitorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || MonitorBox.SelectedItem is not ComboBoxItem { Tag: string device }) return;
        var primary = Monitors.All().FirstOrDefault(m => m.IsPrimary)?.Device;
        S.Monitor = device == primary ? null : device;
        S.OffsetX = S.OffsetY = null;
        _controller.SettingsChanged();
    }

    private void OnResetPosition(object sender, RoutedEventArgs e) => _controller.Run("ResetPosition");

    private void OnMicChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        S.Microphone = MicBox.SelectedIndex <= 0 ? null : (string)MicBox.SelectedItem;
        _controller.SettingsChanged();
    }

    private void OnModelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ModelBox.SelectedItem is not SpeechModel model) return;
        S.SpeechModel = model.Id;
        _controller.SpeechModelChanged();
    }

    private async void OnDownload(object sender, RoutedEventArgs e)
    {
        DownloadButton.IsEnabled = false;
        await _controller.DownloadModelAsync();
        DownloadButton.IsEnabled = true;
        ShowSpeechStatus();
    }

    private void OnJudgeChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.JudgeEnabled = JudgeBox.IsChecked == true;
        S.JudgeBaseUrl = BaseUrlBox.Text.Trim();
        S.JudgeModel = ModelNameBox.Text.Trim();
        JudgePanel.IsEnabled = S.JudgeEnabled;
        UpdateTextInfo();
        _controller.SettingsChanged();
    }

    private void OnServiceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ServiceBox.SelectedItem is not JudgeService service || service.BaseUrl.Length == 0) return;
        BaseUrlBox.Text = service.BaseUrl;
        ModelNameBox.Text = service.Model;
        OnJudgeChanged(sender, e);
    }

    private void OnKeyChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.JudgeKeyProtected = Secrets.Protect(KeyBox.Password.Trim());
        _controller.SettingsChanged();
    }

    private async void OnTestJudge(object sender, RoutedEventArgs e)
    {
        OnKeyChanged(sender, e);
        OnJudgeChanged(sender, e);
        JudgeStatus.Foreground = (System.Windows.Media.Brush)FindResource("CueMuted");
        JudgeStatus.Text = "Asking…";
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            var judge = new ChatTopicJudge(http, S.JudgeBaseUrl, S.JudgeModel, KeyBox.Password.Trim());
            var yes = await judge.CoversAsync(new TopicQuestion(
                "Pricing", "Introductions", "Questions",
                "so what does it cost, it's ten dollars a month for a team, and there's a free plan for one person"), default);
            JudgeStatus.Foreground = (System.Windows.Media.Brush)FindResource(yes == true ? "CueGood" : "CueWarning");
            JudgeStatus.Text = yes switch
            {
                true => "Works: it recognised a paraphrased point.",
                false => "It answered, but judged a clear paraphrase as not covered. Try a stronger model.",
                null => "It answered with something other than yes or no. Try another model.",
            };
        }
        catch (Exception ex)
        {
            JudgeStatus.Foreground = (System.Windows.Media.Brush)FindResource("CueWarning");
            JudgeStatus.Text = "Failed: " + ex.Message;
        }
    }

    // ---------- shortcuts ----------

    private void ShowShortcuts()
    {
        ShortcutList.ItemsSource = CueSettings.DefaultHotkeys.Keys.Select(action =>
        {
            var keys = S.Hotkeys.TryGetValue(action, out var k) && Shortcut.TryParse(k, out var g) ? g.Display() : k ?? "";
            var problem = _controller.HotkeyProblems.TryGetValue(action, out var p) ? p : "";
            return new ShortcutRow(action, HotkeyActions.Describe(action), keys, problem);
        }).ToList();
    }

    private void OnShortcutKey(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox { Tag: string action }) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { Keyboard.ClearFocus(); return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;
        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.None) return;   // a global shortcut needs at least one modifier
        S.Hotkeys[action] = new Shortcut(modifiers, key).ToString();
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

    // ---------- updates ----------

    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        UpdateButton.IsEnabled = false;
        VersionText.Text = "Checking…";
        VersionText.Text = await Updates.CheckAndApplyAsync(interactive: true);
        UpdateButton.IsEnabled = true;
    }

    // ---------- closing ----------

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (Quitting) return;
        // Closing the window keeps Cue running in the tray, so hotkeys keep working.
        e.Cancel = true;
        Hide();
        if (!_toldAboutTray)
        {
            _toldAboutTray = true;
            HiddenToTray?.Invoke();
        }
    }
}
