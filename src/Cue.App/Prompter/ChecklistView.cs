using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Cue.App.Prompter;

/// <summary>
/// Draws talking points: the current one bright at the top, the next ones dim below. A point that is
/// ticked off gets a check mark and rolls away.
/// </summary>
public sealed class ChecklistView : FrameworkElement
{
    private static readonly Brush Bright = Freeze(new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF5)));
    private static readonly Brush Ahead = Freeze(new SolidColorBrush(Color.FromRgb(0x74, 0x74, 0x7B)));
    private static readonly Brush Done = Freeze(new SolidColorBrush(Color.FromRgb(0x48, 0x48, 0x4E)));

    private IReadOnlyList<string> _items = [];
    private readonly List<(double Top, double Height)> _rows = [];
    private double _layoutWidth = -1;
    private readonly Typeface _typeface = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
    private double _offset;          // pixels scrolled, animated
    private bool _snap = true;
    private TimeSpan _lastFrame;
    private bool _animating;

    public int Position { get; private set; }
    public int VisibleLines { get; set; } = 3;
    public double FontSizePx { get; set; } = 22;

    private double LineHeight => Math.Round(FontSizePx * 1.36);
    private double Gap => Math.Round(FontSizePx * 0.3);
    private double MarkWidth => Math.Round(FontSizePx * 1.05);

    public void SetItems(IReadOnlyList<string> items, int position)
    {
        _items = items;
        _layoutWidth = -1;
        Position = position;
        _snap = true;
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void SetPosition(int position)
    {
        Position = position;
        if (!_animating)
        {
            _animating = true;
            _lastFrame = TimeSpan.Zero;
            CompositionTarget.Rendering += OnFrame;
        }
        InvalidateVisual();
    }

    public void Restyle()
    {
        _layoutWidth = -1;
        _snap = true;
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, LineHeight * VisibleLines);

    private FormattedText Text(string text, Brush brush, double maxWidth = 0, int maxLines = 3)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _typeface,
            FontSizePx, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            LineHeight = LineHeight,
            Trimming = TextTrimming.CharacterEllipsis,
            MaxLineCount = maxLines,
        };
        if (maxWidth > 0) formatted.MaxTextWidth = maxWidth;
        return formatted;
    }

    private double TextWidth => Math.Max(40, ActualWidth - MarkWidth);

    private void EnsureLayout()
    {
        if (ActualWidth <= 0 || (Math.Abs(ActualWidth - _layoutWidth) < 0.5 && _rows.Count == _items.Count)) return;
        _layoutWidth = ActualWidth;
        _rows.Clear();
        double top = 0;
        foreach (var item in _items)
        {
            var height = Math.Max(LineHeight, Text(item, Bright, TextWidth).Height);
            _rows.Add((top, height));
            top += height + Gap;
        }
    }

    private double TopOf(int index)
    {
        if (_rows.Count == 0) return 0;
        if (index >= _rows.Count) return _rows[^1].Top + _rows[^1].Height + Gap;
        return _rows[index].Top;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        if (!IsVisible)
        {
            _animating = false;
            CompositionTarget.Rendering -= OnFrame;
            return;
        }
        var now = ((RenderingEventArgs)e).RenderingTime;
        var dt = _lastFrame == TimeSpan.Zero ? 1.0 / 60 : Math.Min(0.1, (now - _lastFrame).TotalSeconds);
        _lastFrame = now;
        var target = TopOf(Position);
        _offset += (target - _offset) * (1 - Math.Exp(-dt * 9));
        if (Math.Abs(target - _offset) < 0.3)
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
        if (_snap && _rows.Count > 0)
        {
            _offset = TopOf(Position);
            _snap = false;
        }
        var height = ActualHeight;
        drawingContext.PushClip(new RectangleGeometry(new Rect(-4, 0, ActualWidth + 8, height)));

        if (Position >= _items.Count && Math.Abs(_offset - TopOf(Position)) < 1)
            drawingContext.DrawText(Text("All points covered", Bright), new Point(MarkWidth, 0));

        var shift = (LineHeight - FontSizePx * 1.33) / 2;
        for (var i = 0; i < _rows.Count; i++)
        {
            var y = _rows[i].Top - _offset;
            if (y + _rows[i].Height <= 0 || y >= height) continue;

            var opacity = y < 0 ? Math.Max(0, 1 + y / _rows[i].Height) : 1.0;
            if (y > height - LineHeight * 1.2) opacity *= 0.5;
            drawingContext.PushOpacity(opacity);

            var brush = i < Position ? Done : i == Position ? Bright : Ahead;
            var mark = i < Position ? "✓" : i == Position ? "›" : "·";
            drawingContext.DrawText(Text(mark, i == Position ? Bright : Done), new Point(0, y + shift));
            drawingContext.DrawText(Text(_items[i], brush, TextWidth), new Point(MarkWidth, y));
            drawingContext.Pop();
        }
        drawingContext.Pop();
    }

    private static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }
}
