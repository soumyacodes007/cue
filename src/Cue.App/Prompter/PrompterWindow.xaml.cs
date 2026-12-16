using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Cue.Core.Settings;
using Cue.Windows;

namespace Cue.App.Prompter;

/// <summary>
/// The black pill under the camera. It never takes focus, can hide from screen capture, and turns clicks,
/// drags and scrolling into requests for the controller.
/// </summary>
public partial class PrompterWindow : Window
{
    private static readonly Duration In = new(TimeSpan.FromMilliseconds(240));
    private static readonly Duration Out = new(TimeSpan.FromMilliseconds(160));

    private Point _pressedAt;
    private bool _pressed;
    private bool _hidden = true;
    private bool _clickThrough;
    private bool _leaving;   // fading out; a Start during the fade must win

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
        SizeChanged += (_, e) => { if (e.WidthChanged) PlacementChanged?.Invoke(); };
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

    /// <summary>Shows the pill, sliding down from the top edge.</summary>
    public bool IsShown => IsVisible && !_leaving;

    public void Appear()
    {
        _leaving = false;
        Shell.BeginAnimation(OpacityProperty, null);
        Shell.Opacity = 0;
        Show();
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Shell.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, In) { EasingFunction = ease });
        Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-12, 0, In) { EasingFunction = ease });
    }

    /// <summary>Fades the pill out, then hides it.</summary>
    public void Disappear()
    {
        if (!IsVisible) return;
        _leaving = true;
        var fade = new DoubleAnimation(Shell.Opacity, 0, Out);
        fade.Completed += (_, _) =>
        {
            if (_leaving) Hide();
        };
        Shell.BeginAnimation(OpacityProperty, fade);
        Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -8, Out));
    }

    public void ApplyLook(CueSettings s)
    {
        if (Math.Abs(Width - s.PanelWidth) > 0.5) Width = s.PanelWidth;
        Script.FontSizePx = s.FontSize;
        Script.VisibleLines = s.Lines;
        Script.HighlightWords = s.HighlightWords;
        Script.Restyle();
        Checklist.FontSizePx = s.FontSize;
        Checklist.VisibleLines = s.Lines;
        Checklist.Restyle();
        PaceText.Visibility = s.ShowPace ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Square top corners when hanging from the top edge, round all over when floating lower.</summary>
    public void SetFloating(bool floating)
    {
        Shell.CornerRadius = floating ? new CornerRadius(22) : new CornerRadius(0, 0, 22, 22);
        Shell.BorderThickness = floating ? new Thickness(1) : new Thickness(1, 0, 1, 1);
        Shell.Padding = floating ? new Thickness(24, 12, 24, 16) : new Thickness(24, 7, 24, 16);
    }

    public void ShowScript() => Show(Script);
    public void ShowChecklist() => Show(Checklist);

    private void Show(FrameworkElement view)
    {
        Script.Visibility = view == Script ? Visibility.Visible : Visibility.Collapsed;
        Checklist.Visibility = view == Checklist ? Visibility.Visible : Visibility.Collapsed;
        Message.Visibility = Visibility.Collapsed;
    }

    /// <summary>Replaces the text with a message (downloading, loading) until a view is shown again.</summary>
    public void ShowMessage(string text)
    {
        Message.Text = text;
        Message.Visibility = Visibility.Visible;
        Script.Visibility = Visibility.Collapsed;
        Checklist.Visibility = Visibility.Collapsed;
    }

    /// <param name="hint">Quieter text after the status; a warning is shown in the warning colour.</param>
    public void SetStatus(string status, string hint, bool listening, bool warning)
    {
        StatusText.Text = status;
        HintText.Text = hint;
        HintText.Foreground = (Brush)FindResource(warning ? "Warning" : "Tertiary");
        HintText.ToolTip = hint.Length > 40 ? hint : null;
        Dot.Fill = (Brush)FindResource(listening ? "Ink" : "Tertiary");
        PauseItem.Header = listening ? "Pause" : "Resume";
        if (!listening) SetLevel(0);
    }

    public void SetPace(string text) => PaceText.Text = text;

    /// <summary>Pulses the listening dot with the voice: 0 is silence, 1 is loud.</summary>
    public void SetLevel(float level)
    {
        var scale = 1 + level * 0.8;
        DotScale.ScaleX = scale;
        DotScale.ScaleY = scale;
    }

    public void SetHiddenFromRecordings(bool hidden)
    {
        _hidden = hidden;
        PrivacyRing.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
        PrivacyDot.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;
        PrivacyText.Text = hidden ? "Hidden" : "In recordings";
        PrivacyText.Foreground = (Brush)FindResource(hidden ? "Secondary" : "Ink");
        HiddenItem.IsChecked = hidden;
        ApplyWindowFlags();
    }

    public void SetClickThrough(bool on)
    {
        _clickThrough = on;
        ClickThroughText.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        ClickThroughItem.IsChecked = on;
        ApplyWindowFlags();
    }

    private void ApplyWindowFlags()
    {
        if (Handle == 0) return;
        if (!OverlayWindow.SetHiddenFromCapture(Handle, _hidden) && _hidden)
            Log.Info("Windows refused to hide the prompter from capture (needs Windows 10 2004 or later).");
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
