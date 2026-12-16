namespace Cue.Core.Checklist;

/// <summary>
/// A small English stemmer: enough that "recordings", "recorded" and "recording" meet at "record",
/// and "hide" / "hiding" meet at "hid". Not linguistically exact; only used to compare words.
/// </summary>
public static class Stemmer
{
    private static readonly Dictionary<string, string> Irregular = new()
    {
        ["children"] = "child", ["people"] = "person", ["men"] = "man", ["women"] = "woman",
        ["mice"] = "mouse", ["feet"] = "foot", ["teeth"] = "tooth", ["data"] = "datum",
        ["went"] = "go", ["gone"] = "go", ["made"] = "mak", ["built"] = "build", ["shown"] = "show",
        ["better"] = "good", ["best"] = "good", ["ran"] = "run", ["wrote"] = "writ", ["written"] = "writ",
    };

    public static string Stem(string word)
    {
        if (word.Length <= 3) return word;
        if (Irregular.TryGetValue(word, out var known)) return known;

        var w = word;
        var stripped = false;

        if (w.EndsWith("ies", StringComparison.Ordinal) && w.Length > 4) { w = w[..^3] + "y"; }
        else if (w.EndsWith("sses", StringComparison.Ordinal)) { w = w[..^2]; }
        else if (EndsWithAny(w, "ches", "shes", "xes", "zes") && w.Length > 4) { w = w[..^2]; }
        else if (w.EndsWith('s') && !EndsWithAny(w, "ss", "us", "is") && w.Length > 3) { w = w[..^1]; }

        if (w.EndsWith("ingly", StringComparison.Ordinal) && w.Length > 7) { w = w[..^5]; stripped = true; }
        else if (w.EndsWith("ing", StringComparison.Ordinal) && w.Length > 5) { w = w[..^3]; stripped = true; }
        else if (w.EndsWith("ied", StringComparison.Ordinal) && w.Length > 4) { w = w[..^3] + "y"; }
        else if (w.EndsWith("ed", StringComparison.Ordinal) && w.Length > 4) { w = w[..^2]; stripped = true; }
        else if (w.EndsWith("ly", StringComparison.Ordinal) && w.Length > 5) { w = w[..^2]; }
        else if (w.EndsWith("ment", StringComparison.Ordinal) && w.Length > 7) { w = w[..^4]; }
        else if (w.EndsWith("ness", StringComparison.Ordinal) && w.Length > 7) { w = w[..^4]; }

        // "stopp" → "stop", but "fall" and "pass" keep their doubles.
        if (stripped && w.Length > 2 && w[^1] == w[^2] && !"lsz".Contains(w[^1], StringComparison.Ordinal) && !IsVowel(w[^1]))
            w = w[..^1];

        if (w.EndsWith('y') && w.Length > 3) w = w[..^1] + "i";
        if (w.EndsWith('e') && w.Length > 3) w = w[..^1];
        return w;
    }

    private static bool IsVowel(char c) => "aeiou".Contains(c, StringComparison.Ordinal);

    private static bool EndsWithAny(string w, params string[] endings)
    {
        foreach (var e in endings)
            if (w.EndsWith(e, StringComparison.Ordinal)) return true;
        return false;
    }
}
