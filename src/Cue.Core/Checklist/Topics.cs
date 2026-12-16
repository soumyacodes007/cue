using System.Text.RegularExpressions;
using Cue.Core.Text;

namespace Cue.Core.Checklist;

/// <summary>One talking point per non-empty line; bullets, numbers and [ ] boxes are dropped.</summary>
public static partial class ChecklistParser
{
    [GeneratedRegex(@"^\s*(?:[-*+•–—]\s*)?(?:\[[ xX]?\]\s*)?(?:\d+[.)]\s*)?")]
    private static partial Regex Marker();

    public static IReadOnlyList<string> Parse(string text)
    {
        var items = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            line = Marker().Replace(line, "", 1).Trim();
            if (line.Length > 0) items.Add(line);
        }
        return items;
    }
}

/// <summary>
/// The offline way to tell whether speech covered a talking point: enough of the point's key words
/// (stemmed, so "recordings" meets "recording") must have been said.
/// </summary>
public static class TopicMatcher
{
    /// <summary>Words that describe presenting rather than the topic itself.</summary>
    private static readonly HashSet<string> PresentingWords =
    [
        "show", "demo", "demonstrate", "talk", "explain", "mention", "cover", "introduce", "present",
        "walk", "go", "use", "try", "make", "see", "look", "why", "when", "where", "thing", "part",
        "quick", "quickly", "briefly", "first", "next", "finally", "last", "also", "new", "way", "through",
        "discuss", "describe", "review", "recap", "overview", "intro", "outro", "point", "slide",
    ];

    public static IReadOnlyList<string> Keywords(string item)
    {
        var seen = new HashSet<string>();
        var result = new List<string>();
        foreach (var word in Words.Split(item))
        {
            if (Words.IsStopword(word) || PresentingWords.Contains(word)) continue;
            var stem = Stemmer.Stem(word);
            if (stem.Length < 2 || PresentingWords.Contains(stem)) continue;
            if (seen.Add(stem)) result.Add(stem);
        }
        return result;
    }

    /// <summary>How many key words must be heard: all of one or two, about half of more, never over four.</summary>
    public static int Needed(int keywordCount) =>
        keywordCount <= 2 ? keywordCount : Math.Clamp((keywordCount + 1) / 2, 2, 4);

    public static int Hits(IReadOnlyList<string> keywords, IEnumerable<string> heardStems)
    {
        var heard = heardStems as ICollection<string> ?? [.. heardStems];
        var hits = 0;
        foreach (var keyword in keywords)
        {
            foreach (var stem in heard)
            {
                if (keyword == stem || Words.Similar(keyword, stem))
                {
                    hits++;
                    break;
                }
            }
        }
        return hits;
    }

    public static bool Covers(IReadOnlyList<string> keywords, IEnumerable<string> heardStems) =>
        keywords.Count > 0 && Hits(keywords, heardStems) >= Needed(keywords.Count);
}
