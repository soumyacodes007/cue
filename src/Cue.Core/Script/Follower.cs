using Cue.Core.Text;

namespace Cue.Core.Script;

/// <summary>
/// Lines recognised speech up with the script. Positions are token indexes; the position is always the
/// next word to say. Cue tokens are skipped over and never need to be heard.
/// </summary>
public sealed class Follower
{
    private readonly IReadOnlyList<ScriptToken> _tokens;

    private readonly int[] _spokenBefore;   // prefix counts of spoken (non-cue) words

    public Follower(IReadOnlyList<ScriptToken> tokens)
    {
        _tokens = tokens;
        _spokenBefore = new int[tokens.Count + 1];
        for (var i = 0; i < tokens.Count; i++)
            _spokenBefore[i + 1] = _spokenBefore[i] + (tokens[i].IsCue ? 0 : 1);
    }

    public IReadOnlyList<ScriptToken> Tokens => _tokens;

    /// <summary>How many upcoming spoken words one heard word may jump to.</summary>
    public int Lookahead { get; init; } = 8;

    /// <summary>How far three heard words in a row may re-sync, e.g. after skipping a sentence.</summary>
    public int ResyncWindow { get; init; } = 40;

    /// <summary>The position after hearing <paramref name="heard"/>, starting from <paramref name="start"/>.</summary>
    public int Advance(int start, IReadOnlyList<string> heard)
    {
        var position = SkipCues(Math.Clamp(start, 0, _tokens.Count));
        var recent = new Queue<string>(3);

        foreach (var word in heard)
        {
            if (word.Length == 0) continue;
            if (position >= _tokens.Count) break;

            recent.Enqueue(word);
            if (recent.Count > 3) recent.Dequeue();

            if (Nearby(word, position) is { } hit)
                position = SkipCues(hit + 1);
            else if (recent.Count == 3 && Run([.. recent], position) is { } end)
                position = SkipCues(end + 1);
        }
        return position;
    }

    /// <summary>The nearest upcoming token that <paramref name="word"/> could be, if the jump is believable.</summary>
    internal int? Nearby(string word, int position)
    {
        var skipped = 0;
        for (var i = position; i < _tokens.Count && skipped < Lookahead; i++)
        {
            if (_tokens[i].IsCue) continue;
            if (_tokens[i].Matches(word))
            {
                if (skipped == 0) return i;
                // A common word could be anywhere; it may only confirm the very next word.
                if (Words.IsStopword(word)) return null;
                // Skipping a word or two happens all the time; longer jumps need a distinctive word.
                if (skipped <= 2 || word.Length >= 5) return i;
                return null;
            }
            skipped++;
        }
        return null;
    }

    /// <summary>Where three heard words match three script words in a row, ahead of the position.</summary>
    internal int? Run(string[] recent, int position)
    {
        if (recent.All(Words.IsStopword)) return null;

        var spoken = new List<int>(ResyncWindow);
        for (var i = position; i < _tokens.Count && spoken.Count < ResyncWindow; i++)
            if (!_tokens[i].IsCue) spoken.Add(i);

        for (var k = 2; k < spoken.Count; k++)
        {
            if (_tokens[spoken[k - 2]].Matches(recent[0]) &&
                _tokens[spoken[k - 1]].Matches(recent[1]) &&
                _tokens[spoken[k]].Matches(recent[2]))
                return spoken[k];
        }
        return null;
    }

    public int SkipCues(int position)
    {
        while (position < _tokens.Count && _tokens[position].IsCue) position++;
        return position;
    }

    /// <summary>The first word of the next sentence.</summary>
    public int NextSentence(int position)
    {
        for (var i = Math.Max(position, 0); i < _tokens.Count; i++)
            if (_tokens[i].EndsSentence) return SkipCues(i + 1);
        return _tokens.Count;
    }

    /// <summary>The first word of the sentence before the one at <paramref name="position"/>, or of this one if mid-way.</summary>
    public int PreviousSentence(int position)
    {
        var start = SentenceStart(position);
        if (start < position) return start;

        // Already at a sentence start: step back over any cues to the end of the sentence before.
        var i = start - 1;
        while (i >= 0 && _tokens[i].IsCue) i--;
        return i < 0 ? SkipCues(0) : SentenceStart(i);
    }

    private int SentenceStart(int position)
    {
        if (position <= 0) return SkipCues(0);
        var i = Math.Min(position, _tokens.Count) - 1;
        while (i >= 0 && !_tokens[i].EndsSentence) i--;
        return SkipCues(i + 1);
    }

    /// <summary>How many words still need to be said from <paramref name="position"/>.</summary>
    public int SpokenWordsLeft(int position) => SpokenWords - SpokenWordsBefore(position);

    /// <summary>Words that need saying (cues not counted) before <paramref name="position"/>.</summary>
    public int SpokenWordsBefore(int position) => _spokenBefore[Math.Clamp(position, 0, _tokens.Count)];

    /// <summary>All the words in the script that need saying.</summary>
    public int SpokenWords => _spokenBefore[_tokens.Count];
}
