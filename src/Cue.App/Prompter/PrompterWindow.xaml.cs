using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Cue.Core.Settings;
using Cue.Windows;

namespace Cue.App.Prompter;

/// <summary>
/// The black pill under the camera. It never takes focus, can hide from screen capture, and turns clicks,
/// drags and scrolling into requests for the controller.
/// </summary>
public partial class PrompterWindow : Window
{
    private Point _pressedAt;
    private bool _pressed;
    private bool _hidden = true;
    private bool _clickThrough;

    public PrompterWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            OverlayWindow.MakeOverlay(Handle);
            OverlayWindow.SquareCorners(Handle);
            ApplyWindowFlags();
        };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(() => PlacementChanged?.Invoke(), System.Windows.Threading.DispatcherPriority.Background);
    }

    public nint Handle => new WindowInteropHelper(this).Handle;

    /// <summary>An action name from <see cref="HotkeyActions"/>, or "Open" / "ResetPosition".</summary>
    public event Action<string>? Command;

    /// <summary>Scrolling over the pill: positive is forward.</summary>
    public event Action<int>? Nudge;

    /// <summary>The user dragged the pill somewhere.</summary>
    public event Action? Dragged;

    /// <summary>The window changed size or scale and should be placed again.</summary>
    public event Action? PlacementChanged;

    public void ApplyLook(CueSettings s)
    {
        Width = s.PanelWidth;
        foreach (var view in new FrameworkElement[] { Script, Checklist })
        {
            if (view is ScriptView sv)
            {
                sv.FontSizePx = s.FontSize;
                sv.VisibleLines = s.Lines;
                sv.HighlightWords = s.HighlightWords;
                sv.Restyle("Segoe UI Variable Display");
            }
            else if (view is ChecklistView cv)
            {
                cv.FontSizePx = s.FontSize;
                cv.VisibleLines = s.Lines;
                cv.Restyle("Segoe UI Variable Display");
            }
        }
        Message.FontSize = Math.Max(13, s.FontSize * 0.7);
        PaceText.Visibility = s.ShowPace ? Visibility.Visible : Visibility.Collapsed;
        Dispatcher.BeginInvoke(() => PlacementChanged?.Invoke(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Square top corners when hanging from the top edge, round all over when floating lower.</summary>
    public void SetFloating(bool floating)
    {
        Shell.CornerRadius = floating ? new CornerRadius(20) : new CornerRadius(0, 0, 20, 20);
        Shell.BorderThickness = floating ? new Thickness(1) : new Thickness(1, 0, 1, 1);
        Shell.Padding = floating ? new Thickness(22, 10, 22, 14) : new Thickness(22, 6, 22, 14);
    }

    public void ShowScript() => Show(Script);
    public void ShowChecklist() => Show(Checklist);

    private void Show(FrameworkElement view)
    {
        Script.Visibility = view == Script ? Visibility.Visible : Visibility.Collapsed;
        Checklist.Visibility = view == Checklist ? Visibility.Visible : Visibility.Collapsed;
        Message.Visibility = Visibility.Collapsed;
    }

    /// <summary>Replaces the text with a message (loading, errors) until a view is shown again.</summary>
    public void ShowMessage(string text)
    {
        Message.Text = text;
        Message.Visibility = Visibility.Visible;
        Script.Visibility = Visibility.Collapsed;
        Checklist.Visibility = Visibility.Collapsed;
    }

    public void SetStatus(string status, bool listening)
    {
        StatusText.Text = status;
        LevelDot.Fill = listening ? (Brush)FindResource("CueAccent") : new SolidColorBrush(Color.FromRgb(0x6A, 0x6A, 0x72));
        PauseItem.Header = listening ? "Pause" : "Resume";
        if (!listening) SetLevel(0);
    }

    public void SetPace(string text) => PaceText.Text = text;

    public void SetLevel(float level)
    {
        var scale = 1 + level * 0.75;
        LevelScale.ScaleX = scale;
        LevelScale.ScaleY = scale;
    }

    public void SetHiddenFromRecordings(bool hidden)
    {
        _hidden = hidden;
        CaptureRing.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
        CaptureDot.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;
        ((FrameworkElement)CaptureRing.Parent).ToolTip = hidden ? "Hidden from screen recordings" : "Visible in screen recordings";
        HiddenItem.IsChecked = hidden;
        ApplyWindowFlags();
    }

    public void SetClickThrough(bool on)
    {
        _clickThrough = on;
        ClickThroughGlyph.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        ClickThroughItem.IsChecked = on;
        ApplyWindowFlags();
    }

    /// <summary>True if Windows accepted the capture setting.</summary>
    public bool CaptureSettingWorked { get; private set; } = true;

    private void ApplyWindowFlags()
    {
        if (Handle == 0) return;
        CaptureSettingWorked = OverlayWindow.SetHiddenFromCapture(Handle, _hidden);
        OverlayWindow.SetClickThrough(Handle, _clickThrough);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _pressed = true;
        _pressedAt = e.GetPosition(this);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_pressed || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(this) - _pressedAt;
        if (Math.Abs(delta.X) < 4 && Math.Abs(delta.Y) < 4) return;
        _pressed = false;
        try { DragMove(); } catch (InvalidOperationException) { return; }
        Dragged?.Invoke();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_pressed) return;
        _pressed = false;
        Command?.Invoke(HotkeyActions.StartPause);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        Nudge?.Invoke(e.Delta < 0 ? 1 : -1);
    }

    private void OnMenu(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string action }) Command?.Invoke(action);
    }
}
