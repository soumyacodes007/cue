using System.Windows.Input;
using System.Windows.Interop;

namespace Cue.Windows;

/// <summary>A key with modifiers, written like "Ctrl+Alt+P".</summary>
public readonly record struct KeyGesture(ModifierKeys Modifiers, Key Key)
{
    public static bool TryParse(string? text, out KeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var modifiers = ModifierKeys.None;
        Key? key = null;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control": modifiers |= ModifierKeys.Control; break;
                case "alt": modifiers |= ModifierKeys.Alt; break;
                case "shift": modifiers |= ModifierKeys.Shift; break;
                case "win" or "windows": modifiers |= ModifierKeys.Windows; break;
                case ".": key = Key.OemPeriod; break;
                case ",": key = Key.OemComma; break;
                default:
                    if (key is not null) return false;
                    if (Enum.TryParse<Key>(raw, ignoreCase: true, out var parsed)) key = parsed;
                    else if (raw.Length == 1 && char.IsAsciiDigit(raw[0])) key = Key.D0 + (raw[0] - '0');
                    else return false;
                    break;
            }
        }
        if (key is null || modifiers == ModifierKeys.None) return false;
        gesture = new KeyGesture(modifiers, key.Value);
        return true;
    }

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(Key.ToString());
        return string.Join('+', parts);
    }

    /// <summary>How it reads to a person: "Ctrl+Alt+." rather than "Ctrl+Alt+OemPeriod".</summary>
    public string Display() => ToString()
        .Replace("OemPeriod", ".", StringComparison.Ordinal)
        .Replace("OemComma", ",", StringComparison.Ordinal)
        .Replace("Left", "←", StringComparison.Ordinal)
        .Replace("Right", "→", StringComparison.Ordinal)
        .Replace("Up", "↑", StringComparison.Ordinal)
        .Replace("Down", "↓", StringComparison.Ordinal);
}

/// <summary>System-wide shortcuts that work while another app has focus.</summary>
public sealed class Hotkeys : IDisposable
{
    private readonly HwndSource _window;
    private readonly Dictionary<int, string> _actions = [];
    private int _nextId = 1;

    public Hotkeys()
    {
        // A message-only window: never shown, only receives WM_HOTKEY.
        _window = new HwndSource(new HwndSourceParameters("CueHotkeys") { ParentWindow = new nint(-3), WindowStyle = 0 });
        _window.AddHook(Hook);
    }

    /// <summary>Raised on the UI thread with the action name.</summary>
    public event Action<string>? Pressed;

    /// <summary>
    /// Replaces all shortcuts. Returns the actions whose keys could not be registered, usually because
    /// another app already owns them, with the reason.
    /// </summary>
    public IReadOnlyDictionary<string, string> Register(IReadOnlyDictionary<string, string> bindings)
    {
        Clear();
        var failed = new Dictionary<string, string>();
        foreach (var (action, text) in bindings)
        {
            if (!KeyGesture.TryParse(text, out var gesture))
            {
                failed[action] = $"\"{text}\" is not a shortcut";
                continue;
            }
            var id = _nextId++;
            var vk = (uint)KeyInterop.VirtualKeyFromKey(gesture.Key);
            if (Native.RegisterHotKey(_window.Handle, id, Modifiers(gesture.Modifiers) | Native.MOD_NOREPEAT, vk))
                _actions[id] = action;
            else
                failed[action] = $"{gesture.Display()} is used by another app";
        }
        return failed;
    }

    private static uint Modifiers(ModifierKeys m) =>
        (m.HasFlag(ModifierKeys.Control) ? Native.MOD_CONTROL : 0) |
        (m.HasFlag(ModifierKeys.Alt) ? Native.MOD_ALT : 0) |
        (m.HasFlag(ModifierKeys.Shift) ? Native.MOD_SHIFT : 0) |
        (m.HasFlag(ModifierKeys.Windows) ? Native.MOD_WIN : 0);

    private nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY && _actions.TryGetValue((int)wParam, out var action))
        {
            handled = true;
            Pressed?.Invoke(action);
        }
        return 0;
    }

    private void Clear()
    {
        foreach (var id in _actions.Keys) Native.UnregisterHotKey(_window.Handle, id);
        _actions.Clear();
    }

    public void Dispose()
    {
        Clear();
        _window.RemoveHook(Hook);
        _window.Dispose();
    }
}
