using Cue.Core.Text;

namespace Cue.Core.Script;

/// <summary>One word of a script as shown on screen, with the keys used to recognise it when spoken.</summary>
/// <param name="Text">What is drawn, including attached punctuation ("world,").</param>
/// <param name="Key">The normalized word ("world"); empty never happens for a token.</param>
/// <param name="SpokenStarts">Other first words a speaker might say for it ("2026" → "twenty").</param>
/// <param name="SpaceAfter">Whether a space follows when drawn ("well-" in "well-known" has none).</param>
/// <param name="EndsSentence">Ends with . ! ? … or :, used for sentence jumps.</param>
/// <param name="IsCue">A stage direction in [brackets]: shown, never needs to be said.</param>
/// <param name="BreaksAfter">Line breaks after this word in the source: 0, 1 or 2 (a paragraph).</param>
public sealed record ScriptToken(
    string Text,
    string Key,
    string[] SpokenStarts,
    bool SpaceAfter,
    bool EndsSentence,
    bool IsCue,
    int BreaksAfter)
{
    public bool Matches(string spoken)
    {
        if (Text.Length == 0) return false;
        if (Words.Similar(Key, spoken)) return true;
        foreach (var start in SpokenStarts)
            if (start == spoken) return true;
        return false;
    }
}
