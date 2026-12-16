using System.Windows;
using System.Windows.Controls;

namespace Cue.App.Main;

/// <summary>A small "−  3  +" control for whole numbers.</summary>
public sealed class Stepper : StackPanel
{
    private readonly TextBlock _value;
    private readonly Button _down;
    private readonly Button _up;
    private int _current;

    public Stepper()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        _down = MakeButton("−", -1);
        _up = MakeButton("+", 1);
        _value = new TextBlock
        {
            MinWidth = 34,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeights.Medium,
            FontSize = 13,
        };
        _value.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        Children.Add(_down);
        Children.Add(_value);
        Children.Add(_up);
        Refresh();
    }

    public int Minimum { get; set; } = 1;
    public int Maximum { get; set; } = 10;

    public int Value
    {
        get => _current;
        set
        {
            _current = Math.Clamp(value, Minimum, Maximum);
            Refresh();
        }
    }

    public event Action<int>? ValueChanged;

    private Button MakeButton(string text, int delta)
    {
        var button = new Button { Content = text, Width = 28, Height = 26, Padding = new Thickness(0), FontSize = 14 };
        button.SetResourceReference(StyleProperty, "SecondaryButton");
        button.Click += (_, _) =>
        {
            var next = Math.Clamp(_current + delta, Minimum, Maximum);
            if (next == _current) return;
            _current = next;
            Refresh();
            ValueChanged?.Invoke(_current);
        };
        return button;
    }

    private void Refresh()
    {
        _value.Text = _current.ToString(System.Globalization.CultureInfo.CurrentCulture);
        _down.IsEnabled = _current > Minimum;
        _up.IsEnabled = _current < Maximum;
    }
}
