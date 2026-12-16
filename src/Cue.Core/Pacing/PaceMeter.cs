namespace Cue.Core.Pacing;

/// <summary>
/// Speaking pace from how far the reader got over the last half minute, and the time left at that pace.
/// Pauses (time while paused) are not counted.
/// </summary>
public sealed class PaceMeter
{
    private readonly Queue<(TimeSpan At, int Words)> _samples = new();
    private readonly Func<TimeSpan> _clock;

    public PaceMeter(Func<TimeSpan> clock) => _clock = clock;

    /// <summary>The span pace is measured over.</summary>
    public TimeSpan Window { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Assumed pace before there is enough to measure; a typical presenter speaks about 140 wpm.</summary>
    public double DefaultWordsPerMinute { get; init; } = 140;

    /// <summary>Records that <paramref name="wordsSpoken"/> words of the script have been said in total.</summary>
    public void Record(int wordsSpoken)
    {
        var now = _clock();
        _samples.Enqueue((now, wordsSpoken));
        while (_samples.Count > 2 && now - _samples.Peek().At > Window) _samples.Dequeue();
    }

    /// <summary>Forget everything, e.g. after a jump or a pause, so the gap is not counted as slow speech.</summary>
    public void Reset() => _samples.Clear();

    /// <summary>Measured words per minute, or null until at least 5 seconds and 5 words have been seen.</summary>
    public double? WordsPerMinute
    {
        get
        {
            if (_samples.Count < 2) return null;
            var first = _samples.Peek();
            var last = _samples.Last();
            var minutes = (last.At - first.At).TotalMinutes;
            var words = last.Words - first.Words;
            if (minutes < 5.0 / 60 || words < 5) return null;
            return words / minutes;
        }
    }

    public TimeSpan TimeLeft(int wordsLeft)
    {
        var wpm = WordsPerMinute ?? DefaultWordsPerMinute;
        return TimeSpan.FromMinutes(wordsLeft / Math.Max(wpm, 40));
    }

    /// <summary>"2:05" or "1:02:05".</summary>
    public static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
}
