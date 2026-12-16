using Cue.Core.Text;

namespace Cue.Core.Script;

/// <summary>
/// Follows a reader through a script from a streaming recogniser. The recogniser sends a growing
/// partial transcript for the current utterance, which it may revise, then a final one. Every partial
/// is re-read from where the utterance began, so revisions never leave the position stranded, and the
/// position never moves back on its own.
/// </summary>
public sealed class ScriptSession
{
    private int _utteranceStart;   // position when the current utterance began
    private int _ignoreWords;      // words of the current utterance heard before a manual jump
    private int _heard;            // words in the latest transcript of the current utterance

    public ScriptSession(string script) : this(ScriptParser.Parse(script)) { }

    public ScriptSession(IReadOnlyList<ScriptToken> tokens)
    {
        Follower = new Follower(tokens);
        Position = Follower.SkipCues(0);
        _utteranceStart = Position;
    }

    public Follower Follower { get; }
    public IReadOnlyList<ScriptToken> Tokens => Follower.Tokens;

    /// <summary>Index of the next word to say; equals Tokens.Count when finished.</summary>
    public int Position { get; private set; }

    public bool IsFinished => Position >= Tokens.Count;

    public event Action? Moved;

    public void Partial(string text) => Hear(Words.Split(text), final: false);

    public void Final(string text) => Hear(Words.Split(text), final: true);

    private void Hear(List<string> words, bool final)
    {
        _heard = words.Count;
        var fresh = _ignoreWords >= words.Count ? [] : words.GetRange(_ignoreWords, words.Count - _ignoreWords);
        var reached = Follower.Advance(_utteranceStart, fresh);
        var moved = reached > Position;
        if (moved) Position = reached;

        if (final)
        {
            _utteranceStart = Position;
            _ignoreWords = 0;
            _heard = 0;
        }
        if (moved) Moved?.Invoke();
    }

    /// <summary>Puts the position somewhere by hand; words already heard in this utterance are ignored.</summary>
    public void JumpTo(int position)
    {
        Position = Follower.SkipCues(Math.Clamp(position, 0, Tokens.Count));
        _utteranceStart = Position;
        _ignoreWords = _heard;
        Moved?.Invoke();
    }

    public void NextSentence() => JumpTo(Follower.NextSentence(Position));

    public void PreviousSentence() => JumpTo(Follower.PreviousSentence(Position));

    /// <summary>Moves by single spoken words (scrolling over the prompter).</summary>
    public void Nudge(int words)
    {
        var position = Position;
        var step = Math.Sign(words);
        for (var n = 0; n < Math.Abs(words); n++)
        {
            position += step;
            while (position > 0 && position < Tokens.Count && Tokens[position].IsCue) position += step;
        }
        JumpTo(position);
    }

    public void Restart() => JumpTo(0);

    /// <summary>
    /// The recogniser was stopped mid-utterance (pause): whatever it heard is settled, and the next words
    /// start a new utterance from the current position.
    /// </summary>
    public void EndUtterance()
    {
        _utteranceStart = Position;
        _ignoreWords = 0;
        _heard = 0;
    }
}
