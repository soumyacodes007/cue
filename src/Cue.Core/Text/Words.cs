using System.Globalization;
using System.Text;

namespace Cue.Core.Text;

/// <summary>Turns written and spoken words into comparable keys.</summary>
public static class Words
{
    /// <summary>
    /// Lower-case letters and digits only: "Don't," → "dont", "Café" → "cafe", "&amp;" → "and".
    /// Returns an empty string for punctuation.
    /// </summary>
    public static string Normalize(string word)
    {
        if (word.Length == 0) return "";
        if (word == "&") return "and";
        if (word == "%") return "percent";

        var decomposed = word.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        }
        var key = sb.ToString();
        if (key.Length > 0 && word.EndsWith('%')) key += "percent";
        return key;
    }

    /// <summary>Splits recognizer output into normalized words, dropping empties.</summary>
    public static List<string> Split(string text)
    {
        var result = new List<string>();
        foreach (var piece in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var key = Normalize(piece);
            if (key.Length > 0) result.Add(key);
        }
        return result;
    }

    /// <summary>
    /// Other words a speaker might say first for a written token: "2026" → "two" / "twenty",
    /// "3rd" → "third", "AI" → "a". Empty when the token is an ordinary word.
    /// </summary>
    public static string[] SpokenStarts(string original, string key)
    {
        if (key.Length == 0) return [];

        if (key.All(char.IsAsciiDigit) && key.Length <= 9 && long.TryParse(key, out var n))
        {
            var starts = new HashSet<string> { FirstWord(Numbers.Spell(n)) };
            if (Numbers.YearStyle(n) is { } year) starts.Add(FirstWord(year));
            if (n == 0) starts.Add("oh");
            starts.Remove(key);
            return [.. starts];
        }

        if (Numbers.Ordinal(key) is { } ordinal) return [FirstWord(ordinal)];

        var letters = original.Where(char.IsLetter).ToArray();
        if (letters.Length is >= 2 and <= 5 && letters.All(char.IsUpper))
            return [char.ToLowerInvariant(letters[0]).ToString()];

        return [];
    }

    private static string FirstWord(string phrase)
    {
        var space = phrase.IndexOf(' ');
        return space < 0 ? phrase : phrase[..space];
    }

    /// <summary>Words that carry little meaning and must not move the prompter on their own.</summary>
    public static readonly HashSet<string> Stopwords =
    [
        "a", "an", "the", "and", "or", "but", "so", "to", "of", "in", "on", "at", "for", "with", "by",
        "is", "are", "was", "were", "be", "been", "am", "it", "its", "this", "that", "these", "those",
        "i", "you", "we", "they", "he", "she", "me", "my", "your", "our", "their", "us", "them", "his",
        "her", "as", "if", "then", "than", "do", "does", "did", "not", "no", "yes", "can", "will",
        "just", "up", "out", "what", "how", "here", "there", "now", "all", "im", "thats", "lets", "dont",
        "from", "into", "about", "has", "have", "had", "uh", "um", "oh", "ok", "okay", "like", "well",
        "really", "very", "some", "one", "get", "got",
    ];

    public static bool IsStopword(string key) => Stopwords.Contains(key);

    /// <summary>
    /// True when two keys are the same word heard imperfectly: equal, one a short extension of the
    /// other ("record" / "recording"), or within a small edit distance for longer words.
    /// </summary>
    public static bool Similar(string a, string b)
    {
        if (a == b) return true;
        var shorter = Math.Min(a.Length, b.Length);
        var longer = Math.Max(a.Length, b.Length);
        if (shorter >= 4 && longer - shorter <= 3 && (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal)))
            return true;
        if (longer >= 8) return EditDistance(a, b, 2) <= 2;
        if (longer >= 5) return EditDistance(a, b, 1) <= 1;
        return false;
    }

    /// <summary>Levenshtein distance, giving up early once it exceeds <paramref name="limit"/>.</summary>
    public static int EditDistance(string a, string b, int limit)
    {
        if (Math.Abs(a.Length - b.Length) > limit) return limit + 1;
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;

        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) previous[j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            var rowBest = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + cost);
                rowBest = Math.Min(rowBest, current[j]);
            }
            if (rowBest > limit) return limit + 1;
            (previous, current) = (current, previous);
        }
        return previous[b.Length];
    }
}
