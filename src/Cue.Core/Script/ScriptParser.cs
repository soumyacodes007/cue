using Cue.Core.Text;

namespace Cue.Core.Script;

/// <summary>Turns script text into tokens. Text in [square brackets] becomes cues that never need to be said.</summary>
public static class ScriptParser
{
    private static readonly char[] Joiners = ['-', '–', '—', '/'];
    private static readonly char[] SentenceEnds = ['.', '!', '?', '…', ':'];
    private static readonly char[] Closers = ['"', '\'', '”', '’', ')', ']', '*', '_'];

    public static IReadOnlyList<ScriptToken> Parse(string script)
    {
        var tokens = new List<ScriptToken>();
        var pending = "";          // punctuation seen before any word, e.g. an opening quote
        var cue = false;

        foreach (var (chunk, breaks) in Chunks(script))
        {
            // Brackets switch cue mode; the brackets themselves stay visible.
            var startsCue = chunk.StartsWith('[');
            if (startsCue) cue = true;
            var isCue = cue;
            if (chunk.Contains(']')) cue = false;

            var parts = SplitJoined(chunk);
            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                var last = i == parts.Count - 1;
                var key = Words.Normalize(part);

                if (key.Length == 0)
                {
                    if (tokens.Count > 0 && pending.Length == 0)
                    {
                        // Punctuation on its own ("—", "...") rides along with the word before it.
                        var prev = tokens[^1];
                        tokens[^1] = prev with
                        {
                            Text = prev.Text + (prev.SpaceAfter ? " " : "") + part,
                            SpaceAfter = last,
                            EndsSentence = prev.EndsSentence || EndsSentence(part),
                            BreaksAfter = last ? Math.Max(prev.BreaksAfter, breaks) : prev.BreaksAfter,
                        };
                    }
                    else
                    {
                        pending += part + (last ? " " : "");
                    }
                    continue;
                }

                tokens.Add(new ScriptToken(
                    Text: pending + part,
                    Key: key,
                    SpokenStarts: Words.SpokenStarts(part, key),
                    SpaceAfter: last,
                    EndsSentence: EndsSentence(part),
                    IsCue: isCue,
                    BreaksAfter: last ? breaks : 0));
                pending = "";
            }
        }
        return tokens;
    }

    /// <summary>Whitespace-separated chunks with how many line breaks follow each (capped at 2).</summary>
    private static IEnumerable<(string Chunk, int Breaks)> Chunks(string script)
    {
        var text = script.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i >= text.Length) yield break;
            var start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
            var chunk = text[start..i];

            var breaks = 0;
            var j = i;
            while (j < text.Length && char.IsWhiteSpace(text[j]))
            {
                if (text[j] == '\n') breaks++;
                j++;
            }
            yield return (chunk, Math.Min(breaks, 2));
        }
    }

    /// <summary>"well-known" → ["well-", "known"]; the joiner stays with the first half.</summary>
    private static List<string> SplitJoined(string chunk)
    {
        var parts = new List<string>();
        var start = 0;
        for (var i = 0; i < chunk.Length; i++)
        {
            if (Array.IndexOf(Joiners, chunk[i]) < 0) continue;
            parts.Add(chunk[start..(i + 1)]);
            start = i + 1;
        }
        if (start < chunk.Length) parts.Add(chunk[start..]);
        return parts;
    }

    internal static bool EndsSentence(string part)
    {
        var end = part.Length;
        while (end > 0 && Array.IndexOf(Closers, part[end - 1]) >= 0) end--;
        return end > 0 && Array.IndexOf(SentenceEnds, part[end - 1]) >= 0;
    }
}
