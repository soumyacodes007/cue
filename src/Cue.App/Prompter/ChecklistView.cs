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
    private static readonly Brush Bright = Freeze(new SolidColorBrush(Colors.White));
    private static readonly Brush Dim = Freeze(new SolidColorBrush(Color.FromRgb(0x7C, 0x7C, 0x84)));
    private static readonly Brush Done = Freeze(new SolidColorBrush(Color.FromRgb(0x5A, 0x5A, 0x62)));
    private static readonly Brush Accent = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xB8, 0x4D)));

    private IReadOnlyList<string> _items = [];
    private readonly List<(double Top, double Height)> _rows = [];
    private double _layoutWidth = -1;
    private Typeface _typeface = new("Segoe UI");
    private double _offset;          // pixels scrolled, animated
    private TimeSpan _lastFrame;
    private bool _animating;

    public int Position { get; private set; }
    public int VisibleLines { get; set; } = 3;
    public double FontSizePx { get; set; } = 22;

    private double LineHeight => Math.Round(FontSizePx * 1.38);
    private double Gap => Math.Round(FontSizePx * 0.35);
    private double MarkWidth => FontSizePx * 1.1;

    public void SetItems(IReadOnlyList<string> items, int position)
    {
        _items = items;
        _layoutWidth = -1;
        Position = position;
        EnsureLayout();
        _offset = TopOf(position);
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

    public void Restyle(string fontFamily)
    {
        _typeface = new Typeface(new FontFamily(fontFamily + ", Segoe UI"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
        _layoutWidth = -1;
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, LineHeight * VisibleLines);

    private FormattedText Text(int index, Brush brush)
    {
        var text = new FormattedText(_items[index], CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _typeface,
            FontSizePx, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = Math.Max(40, ActualWidth - MarkWidth),
            LineHeight = LineHeight,
            Trimming = TextTrimming.CharacterEllipsis,
            MaxLineCount = 3,
        };
        return text;
    }

    private void EnsureLayout()
    {
        if (ActualWidth <= 0 || Math.Abs(ActualWidth - _layoutWidth) < 0.5 && _rows.Count == _items.Count) return;
        _layoutWidth = ActualWidth;
        _rows.Clear();
        double top = 0;
        for (var i = 0; i < _items.Count; i++)
        {
            var height = Math.Max(LineHeight, Text(i, Bright).Height);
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
        var height = ActualHeight;
        drawingContext.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, height)));

        if (Position >= _items.Count && !_animating)
        {
            var done = new FormattedText("All points covered ✓", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                _typeface, FontSizePx, Accent, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            drawingContext.DrawText(done, new Point(0, 0));
        }

        for (var i = 0; i < _rows.Count; i++)
        {
            var y = _rows[i].Top - _offset;
            if (y + _rows[i].Height <= 0 || y >= height) continue;

            var opacity = y < 0 ? Math.Max(0, 1 + y / _rows[i].Height) : 1.0;
            if (y > height - LineHeight * 1.2) opacity *= 0.55;
            drawingContext.PushOpacity(opacity);

            var brush = i < Position ? Done : i == Position ? Bright : Dim;
            var mark = i < Position ? "✓" : i == Position ? "›" : "·";
            var markText = new FormattedText(mark, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _typeface,
                FontSizePx, i < Position || i == Position ? Accent : Dim, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var shift = (LineHeight - FontSizePx * 1.2) / 2;
            drawingContext.DrawText(markText, new Point(0, y + shift));
            drawingContext.DrawText(Text(i, brush), new Point(MarkWidth, y));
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
