using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Cue.Core.Script;

namespace Cue.App.Prompter;

/// <summary>
/// Draws the script as wrapped lines. The line holding the next word sits at the top, nearest the camera;
/// the next few words are bright and everything else is dim. Lines roll up smoothly as you read.
/// </summary>
public sealed class ScriptView : FrameworkElement
{
    private static readonly Brush Bright = Freeze(new SolidColorBrush(Colors.White));
    private static readonly Brush Dim = Freeze(new SolidColorBrush(Color.FromRgb(0x7C, 0x7C, 0x84)));
    private static readonly Brush Said = Freeze(new SolidColorBrush(Color.FromRgb(0x5A, 0x5A, 0x62)));
    private static readonly Brush CueBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xC9, 0x9A, 0x50)));

    private IReadOnlyList<ScriptToken> _tokens = [];
    private readonly List<(int Start, int End)> _lines = [];
    private readonly Dictionary<(int Token, Brush Brush), FormattedText> _texts = [];
    private double[] _widths = [];
    private double _layoutWidth = -1;
    private Typeface _typeface = new("Segoe UI");
    private double _offset;          // the line shown at the top, animated (fractional while rolling)
    private TimeSpan _lastFrame;
    private bool _animating;

    public int Position { get; private set; }
    public int HighlightWords { get; set; } = 6;
    public int VisibleLines { get; set; } = 3;
    public double FontSizePx { get; set; } = 22;

    public double LineHeight => Math.Round(FontSizePx * 1.38);

    public void SetScript(IReadOnlyList<ScriptToken> tokens, int position)
    {
        _tokens = tokens;
        _texts.Clear();
        _layoutWidth = -1;
        Position = position;
        EnsureLayout();
        _offset = LineOf(position);
        InvalidateVisual();
    }

    public void SetPosition(int position)
    {
        Position = position;
        StartAnimation();
        InvalidateVisual();
    }

    /// <summary>Font, size or line count changed.</summary>
    public void Restyle(string fontFamily)
    {
        _typeface = new Typeface(new FontFamily(fontFamily + ", Segoe UI"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
        _texts.Clear();
        _layoutWidth = -1;
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, LineHeight * VisibleLines);

    private void EnsureLayout()
    {
        var width = ActualWidth > 0 ? ActualWidth : Width;
        if (double.IsNaN(width) || width <= 0) return;
        if (Math.Abs(width - _layoutWidth) < 0.5 && _widths.Length == _tokens.Count) return;
        _layoutWidth = width;

        _widths = new double[_tokens.Count];
        var space = Text(" ", Bright).WidthIncludingTrailingWhitespace;
        for (var i = 0; i < _tokens.Count; i++)
            _widths[i] = Text(_tokens[i].Text, Bright).WidthIncludingTrailingWhitespace + (_tokens[i].SpaceAfter ? space : 0);

        _lines.Clear();
        var start = 0;
        double x = 0;
        for (var i = 0; i < _tokens.Count; i++)
        {
            if (x > 0 && x + _widths[i] - (_tokens[i].SpaceAfter ? space : 0) > width)
            {
                _lines.Add((start, i));
                start = i;
                x = 0;
            }
            x += _widths[i];
            if (_tokens[i].BreaksAfter > 0)
            {
                _lines.Add((start, i + 1));
                start = i + 1;
                x = 0;
            }
        }
        if (start < _tokens.Count) _lines.Add((start, _tokens.Count));
    }

    private int LineOf(int position)
    {
        if (_lines.Count == 0) return 0;
        for (var i = 0; i < _lines.Count; i++)
            if (position < _lines[i].End) return i;
        return _lines.Count - 1;
    }

    private void StartAnimation()
    {
        if (_animating) return;
        _animating = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        var dt = _lastFrame == TimeSpan.Zero ? 1.0 / 60 : Math.Min(0.1, (now - _lastFrame).TotalSeconds);
        _lastFrame = now;

        var target = (double)LineOf(Position);
        _offset += (target - _offset) * (1 - Math.Exp(-dt * 10));
        if (Math.Abs(target - _offset) < 0.002)
        {
            _offset = target;
            _animating = false;
            CompositionTarget.Rendering -= OnFrame;
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        EnsureLayout();
        if (_lines.Count == 0) return;
        if (!_animating && Math.Abs(_offset - LineOf(Position)) > 0.001) StartAnimation();

        var height = ActualHeight;
        var lineHeight = LineHeight;
        drawingContext.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, height)));

        var first = Math.Max(0, (int)Math.Floor(_offset) - 1);
        var last = Math.Min(_lines.Count - 1, (int)Math.Ceiling(_offset) + VisibleLines);
        var baselineShift = (lineHeight - FontSizePx * 1.2) / 2;

        for (var line = first; line <= last; line++)
        {
            var y = (line - _offset) * lineHeight;
            if (y <= -lineHeight || y >= height) continue;

            // Lines rolling off the top fade out; the last row fades to hint that more is coming.
            var opacity = 1.0;
            if (y < 0) opacity = Math.Max(0, 1 + y / lineHeight);
            var row = y / lineHeight;
            if (VisibleLines > 1 && row > VisibleLines - 1.5) opacity *= Math.Clamp(VisibleLines - row - 0.45, 0.3, 1);

            drawingContext.PushOpacity(opacity);
            double x = 0;
            var (start, end) = _lines[line];
            for (var i = start; i < end; i++)
            {
                drawingContext.DrawText(TokenText(i, BrushFor(i)), new Point(x, y + baselineShift));
                x += _widths[i];
            }
            drawingContext.Pop();
        }
        drawingContext.Pop();
    }

    private Brush BrushFor(int index)
    {
        if (_tokens[index].IsCue) return CueBrush;
        if (index < Position) return Said;
        // Count spoken words (not cues) from the position.
        var ahead = 0;
        for (var i = Position; i < index; i++)
            if (!_tokens[i].IsCue) ahead++;
        return ahead < HighlightWords ? Bright : Dim;
    }

    /// <summary>A word drawn in a colour, cached because only a handful of lines change per frame.</summary>
    private FormattedText TokenText(int index, Brush brush)
    {
        if (!_texts.TryGetValue((index, brush), out var text))
        {
            text = Text(_tokens[index].Text, brush);
            _texts[(index, brush)] = text;
        }
        return text;
    }

    private FormattedText Text(string text, Brush brush) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _typeface, FontSizePx, brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }
}
