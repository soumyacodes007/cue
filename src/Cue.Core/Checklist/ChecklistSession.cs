using Cue.Core.Text;

namespace Cue.Core.Checklist;

/// <summary>
/// Walks through talking points as they are covered. Key words decide offline; an optional judge
/// (an AI model) can also tick the current point when the speaker paraphrases.
/// </summary>
public sealed class ChecklistSession
{
    private readonly IReadOnlyList<string>[] _keywords;
    private readonly List<string> _finalWords = [];     // finished utterances since the point began
    private List<string> _partialWords = [];            // the utterance in progress
    private int _ignoreWords;                           // words of the current utterance said before the point began

    public ChecklistSession(string text) : this(ChecklistParser.Parse(text)) { }

    public ChecklistSession(IReadOnlyList<string> items)
    {
        Items = items;
        _keywords = [.. items.Select(TopicMatcher.Keywords)];
    }

    public IReadOnlyList<string> Items { get; }

    /// <summary>Index of the current point; equals Items.Count when all are done.</summary>
    public int Position { get; private set; }

    public bool IsFinished => Position >= Items.Count;

    /// <summary>Raised when a point is ticked off, by speech, judge or hand.</summary>
    public event Action<int>? Ticked;
    public event Action? Moved;

    public IReadOnlyList<string> KeywordsOf(int index) => _keywords[index];

    /// <summary>What was said about the current point, most recent last, at most <paramref name="maxWords"/> words.</summary>
    public string Transcript(int maxWords = 80)
    {
        var all = _finalWords.Concat(Fresh(_partialWords)).ToList();
        return string.Join(' ', all.Skip(Math.Max(0, all.Count - maxWords)));
    }

    /// <summary>How many words were said since the current point began.</summary>
    public int WordsSincePointBegan => _finalWords.Count + Fresh(_partialWords).Count;

    public void Partial(string text) => Hear(Words.Split(text), final: false);

    public void Final(string text) => Hear(Words.Split(text), final: true);

    private void Hear(List<string> words, bool final)
    {
        _partialWords = words;
        if (!IsFinished)
        {
            var stems = _finalWords.Concat(Fresh(words)).Select(Stemmer.Stem).ToList();
            var coversThis = TopicMatcher.Covers(_keywords[Position], stems);
            var coversNext = Position + 1 < Items.Count && TopicMatcher.Covers(_keywords[Position + 1], stems);
            if (coversThis || coversNext)
            {
                Tick();
                if (final) EndUtterance(keep: false);
                return;
            }
        }
        if (final) EndUtterance(keep: true);
    }

    private void EndUtterance(bool keep)
    {
        if (keep) _finalWords.AddRange(Fresh(_partialWords));
        _partialWords = [];
        _ignoreWords = 0;
    }

    private List<string> Fresh(List<string> words) =>
        _ignoreWords >= words.Count ? [] : words.GetRange(_ignoreWords, words.Count - _ignoreWords);

    /// <summary>The judge's verdict on point <paramref name="index"/>; ignored if the speaker has moved on since.</summary>
    public void Judged(int index, bool covered)
    {
        if (covered && index == Position && !IsFinished) Tick();
    }

    /// <summary>Ticks the current point off and starts listening for the next one.</summary>
    public void Tick()
    {
        if (IsFinished) return;
        var done = Position;
        Position++;
        StartPoint();
        Ticked?.Invoke(done);
        Moved?.Invoke();
    }

    /// <summary>Brings back the last ticked point.</summary>
    public void Back()
    {
        if (Position == 0) return;
        Position--;
        StartPoint();
        Moved?.Invoke();
    }

    /// <summary>The recogniser was stopped mid-utterance (pause): keep what was said, start fresh.</summary>
    public void EndUtterance() => EndUtterance(keep: true);

    public void Restart()
    {
        Position = 0;
        StartPoint();
        Moved?.Invoke();
    }

    private void StartPoint()
    {
        _finalWords.Clear();
        _ignoreWords = _partialWords.Count;
    }
}
