using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cue.Core.Settings;

public enum CueMode { Script, Checklist }

/// <summary>Everything Cue remembers between runs. Kept as JSON in the user's app-data folder.</summary>
public sealed class CueSettings
{
    // What to present
    public CueMode Mode { get; set; } = CueMode.Script;
    public string Script { get; set; } = "";
    public string Checklist { get; set; } = "";

    // How the prompter looks
    public double FontSize { get; set; } = 22;
    public double PanelWidth { get; set; } = 560;
    public int Lines { get; set; } = 3;
    public int HighlightWords { get; set; } = 6;
    public bool ShowPace { get; set; } = true;

    // Where it sits: null monitor = the primary one; null offset = top centre
    public string? Monitor { get; set; }
    public double? OffsetX { get; set; }
    public double? OffsetY { get; set; }

    // Behaviour
    public bool HideFromRecordings { get; set; } = true;
    public bool ClickThrough { get; set; }
    public string? Microphone { get; set; }
    public string SpeechModel { get; set; } = "";

    // Optional AI judge for checklist mode (any OpenAI-compatible chat API)
    public bool JudgeEnabled { get; set; }
    public string JudgeBaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta/openai";
    public string JudgeModel { get; set; } = "gemini-3.5-flash-lite";
    /// <summary>The API key, encrypted for this Windows user (DPAPI) and base64 encoded.</summary>
    public string JudgeKeyProtected { get; set; } = "";

    // Shortcuts, as "Ctrl+Alt+P"
    public Dictionary<string, string> Hotkeys { get; set; } = new(DefaultHotkeys);

    public bool CheckForUpdates { get; set; } = true;
    public bool StartWithWindows { get; set; }

    public static readonly IReadOnlyDictionary<string, string> DefaultHotkeys = new Dictionary<string, string>
    {
        [HotkeyActions.StartPause] = "Ctrl+Alt+P",
        [HotkeyActions.Restart] = "Ctrl+Alt+R",
        [HotkeyActions.Back] = "Ctrl+Alt+Left",
        [HotkeyActions.Forward] = "Ctrl+Alt+Right",
        [HotkeyActions.Stop] = "Ctrl+Alt+OemPeriod",
        [HotkeyActions.ToggleHidden] = "Ctrl+Alt+H",
        [HotkeyActions.ToggleClickThrough] = "Ctrl+Alt+T",
    };

    /// <summary>Fixes values that are out of range after hand editing or an old version.</summary>
    public CueSettings Normalized()
    {
        // Hand-edited or older files can hold nulls where the app expects values.
        Script ??= "";
        Checklist ??= "";
        SpeechModel ??= "";
        JudgeBaseUrl ??= "";
        JudgeModel ??= "";
        JudgeKeyProtected ??= "";
        Hotkeys ??= [];
        if (!Enum.IsDefined(Mode)) Mode = CueMode.Script;
        if (double.IsNaN(FontSize)) FontSize = 22;
        if (double.IsNaN(PanelWidth)) PanelWidth = 560;
        FontSize = Math.Clamp(FontSize, 12, 72);
        PanelWidth = Math.Clamp(PanelWidth, 280, 1600);
        Lines = Math.Clamp(Lines, 1, 6);
        HighlightWords = Math.Clamp(HighlightWords, 1, 20);
        foreach (var (action, keys) in DefaultHotkeys)
            Hotkeys.TryAdd(action, keys);
        return this;
    }
}

public static class HotkeyActions
{
    public const string StartPause = "StartPause";
    public const string Restart = "Restart";
    public const string Back = "Back";
    public const string Forward = "Forward";
    public const string Stop = "Stop";
    public const string ToggleHidden = "ToggleHidden";
    public const string ToggleClickThrough = "ToggleClickThrough";

    public static string Describe(string action) => action switch
    {
        StartPause => "Start · pause · resume",
        Restart => "Restart from the top",
        Back => "Previous sentence (checklist: bring back a point)",
        Forward => "Next sentence (checklist: tick off a point)",
        Stop => "Stop and hide",
        ToggleHidden => "Hide · show in recordings",
        ToggleClickThrough => "Click-through on · off",
        _ => action,
    };
}

/// <summary>Loads and saves settings, writing atomically so a crash never leaves half a file.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new TolerantEnumConverter<CueMode>(CueMode.Script) },
    };

    public SettingsStore(string path) => Path = path;

    public string Path { get; }

    public CueSettings Load()
    {
        try
        {
            if (File.Exists(Path))
                return (JsonSerializer.Deserialize<CueSettings>(File.ReadAllText(Path), Options) ?? new CueSettings()).Normalized();
        }
        catch (JsonException)
        {
            // A broken file is kept aside rather than lost.
            File.Copy(Path, Path + ".broken", overwrite: true);
        }
        return new CueSettings().Normalized();
    }

    public void Save(CueSettings settings)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options));
        File.Move(temp, Path, overwrite: true);
    }
}

/// <summary>Reads an enum by name or number; an unknown value becomes the fallback instead of failing the whole file.</summary>
internal sealed class TolerantEnumConverter<T>(T fallback) : JsonConverter<T> where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.String when Enum.TryParse<T>(reader.GetString(), ignoreCase: true, out var value) && Enum.IsDefined(value) => value,
        JsonTokenType.Number when reader.TryGetInt32(out var n) && Enum.IsDefined(typeof(T), n) => (T)Enum.ToObject(typeof(T), n),
        _ => fallback,
    };

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}
