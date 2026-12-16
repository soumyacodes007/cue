namespace Cue.Core.Text;

/// <summary>English number names, so "42" in a script matches a spoken "forty two".</summary>
public static class Numbers
{
    private static readonly string[] Ones =
    [
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
        "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen",
    ];

    private static readonly string[] Tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    private static readonly (long Value, string Name)[] Scales =
    [
        (1_000_000_000, "billion"), (1_000_000, "million"), (1_000, "thousand"),
    ];

    /// <summary>"2026" → "two thousand twenty six".</summary>
    public static string Spell(long n)
    {
        if (n < 0) return "minus " + Spell(-n);
        if (n < 20) return Ones[n];
        if (n < 100) return n % 10 == 0 ? Tens[n / 10] : Tens[n / 10] + " " + Ones[n % 10];
        if (n < 1000)
        {
            var rest = n % 100;
            return Ones[n / 100] + " hundred" + (rest == 0 ? "" : " " + Spell(rest));
        }
        foreach (var (value, name) in Scales)
        {
            if (n < value) continue;
            var rest = n % value;
            return Spell(n / value) + " " + name + (rest == 0 ? "" : " " + Spell(rest));
        }
        return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>"1999" → "nineteen ninety nine", "2026" → "twenty twenty six"; null when not year-like.</summary>
    public static string? YearStyle(long n)
    {
        if (n is < 1100 or > 2099) return null;
        var high = n / 100;
        var low = n % 100;
        if (low == 0) return Spell(high) + " hundred";
        return Spell(high) + " " + (low < 10 ? "oh " + Spell(low) : Spell(low));
    }

    /// <summary>"3rd" → "third", "21st" → "twenty first"; null when the key is not an ordinal.</summary>
    public static string? Ordinal(string key)
    {
        if (key.Length < 3) return null;
        var suffix = key[^2..];
        if (suffix is not ("st" or "nd" or "rd" or "th")) return null;
        var digits = key[..^2];
        if (digits.Length == 0 || !digits.All(char.IsAsciiDigit) || digits.Length > 9) return null;

        var spelled = Spell(long.Parse(digits, System.Globalization.CultureInfo.InvariantCulture));
        var space = spelled.LastIndexOf(' ');
        var head = space < 0 ? "" : spelled[..(space + 1)];
        var last = space < 0 ? spelled : spelled[(space + 1)..];
        return head + OrdinalOf(last);
    }

    private static string OrdinalOf(string word) => word switch
    {
        "one" => "first",
        "two" => "second",
        "three" => "third",
        "five" => "fifth",
        "eight" => "eighth",
        "nine" => "ninth",
        "twelve" => "twelfth",
        _ when word.EndsWith('y') => word[..^1] + "ieth",
        _ => word + "th",
    };
}
