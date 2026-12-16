using Cue.Core.Script;
using Cue.Core.Text;

namespace Cue.Core.Tests;

public class ScriptParserTests
{
    [Fact]
    public void Punctuation_stays_with_words()
    {
        var tokens = ScriptParser.Parse("Hello, world — \"quoted\" text.");
        Assert.Equal(["hello", "world", "quoted", "text"], tokens.Select(t => t.Key));
        Assert.Equal("world —", tokens[1].Text);
        Assert.Equal("\"quoted\"", tokens[2].Text);
        Assert.True(tokens[3].EndsSentence);
    }

    [Fact]
    public void Joined_words_split_but_draw_together()
    {
        var tokens = ScriptParser.Parse("a well-known and/or tool");
        Assert.Equal(["a", "well", "known", "and", "or", "tool"], tokens.Select(t => t.Key));
        Assert.False(tokens[1].SpaceAfter);
        Assert.True(tokens[2].SpaceAfter);
    }

    [Fact]
    public void Brackets_are_cues()
    {
        var tokens = ScriptParser.Parse("Welcome. [pause and smile] Today we ship.");
        Assert.Equal([false, true, true, true, false, false, false], tokens.Select(t => t.IsCue));
    }

    [Fact]
    public void Line_breaks_are_kept()
    {
        var tokens = ScriptParser.Parse("one two\nthree\n\n\nfour");
        Assert.Equal([0, 1, 2, 0], tokens.Select(t => t.BreaksAfter));
    }

    [Fact]
    public void Numbers_and_acronyms_have_spoken_starts()
    {
        var tokens = ScriptParser.Parse("In 2026 the 3rd AI");
        Assert.Contains("twenty", tokens[1].SpokenStarts);
        Assert.Contains("two", tokens[1].SpokenStarts);
        Assert.Equal(["third"], tokens[3].SpokenStarts);
        Assert.Equal(["a"], tokens[4].SpokenStarts);
    }
}

public class WordsTests
{
    [Theory]
    [InlineData("Don't,", "dont")]
    [InlineData("Café", "cafe")]
    [InlineData("&", "and")]
    [InlineData("50%", "50percent")]
    [InlineData("—", "")]
    public void Normalize(string input, string expected) => Assert.Equal(expected, Words.Normalize(input));

    [Theory]
    [InlineData("record", "recording", true)]
    [InlineData("teleprompter", "teleprompters", true)]
    [InlineData("recognition", "recognitoin", true)]
    [InlineData("cat", "car", false)]
    [InlineData("ship", "shop", false)]
    public void Similar(string a, string b, bool expected) => Assert.Equal(expected, Words.Similar(a, b));

    [Fact]
    public void Numbers_spell()
    {
        Assert.Equal("two thousand twenty six", Numbers.Spell(2026));
        Assert.Equal("twenty twenty six", Numbers.YearStyle(2026));
        Assert.Equal("nineteen oh five", Numbers.YearStyle(1905));
        Assert.Equal("one hundred forty two", Numbers.Spell(142));
        Assert.Equal("twenty first", Numbers.Ordinal("21st"));
        Assert.Equal("twelfth", Numbers.Ordinal("12th"));
    }
}

public class FollowerTests
{
    private const string Script =
        "Today I want to show you a teleprompter that follows your voice. " +
        "It highlights the next words you need to say. [pause] " +
        "When you skip a sentence it catches up on its own.";

    private static ScriptSession Session() => new(Script);

    [Fact]
    public void Follows_exact_reading()
    {
        var s = Session();
        s.Final("today i want to show you");
        Assert.Equal("a", s.Tokens[s.Position].Key);
    }

    [Fact]
    public void Ignores_fillers_and_small_mistakes()
    {
        var s = Session();
        s.Final("um so today uh i want to sho you a teleprompter");
        Assert.Equal("that", s.Tokens[s.Position].Key);
    }

    [Fact]
    public void Common_word_cannot_jump_ahead()
    {
        var s = Session();
        s.Final("today");
        var before = s.Position;
        s.Final("the");    // "the" appears later in the script; it must not pull the position there
        Assert.Equal(before, s.Position);
    }

    [Fact]
    public void Partials_can_be_revised_without_losing_place()
    {
        var s = Session();
        s.Partial("today i");
        s.Partial("today i want to");
        s.Partial("today i wanted to show");   // the recogniser revised a word
        Assert.Equal("you", s.Tokens[s.Position].Key);
        s.Final("today i want to show you");
        s.Partial("a teleprompter");
        Assert.Equal("that", s.Tokens[s.Position].Key);
    }

    [Fact]
    public void Position_never_moves_back_by_itself()
    {
        var s = Session();
        s.Partial("today i want to show you");
        var reached = s.Position;
        s.Partial("today i");
        Assert.Equal(reached, s.Position);
    }

    [Fact]
    public void Cues_are_skipped()
    {
        var s = Session();
        s.Final("today i want to show you a teleprompter that follows your voice");
        s.Final("it highlights the next words you need to say");
        Assert.Equal("when", s.Tokens[s.Position].Key);
    }

    [Fact]
    public void Three_words_in_a_row_resync_after_a_skipped_sentence()
    {
        var s = Session();
        s.Final("today i want to show you a teleprompter that follows your voice");
        s.Final("when you skip a sentence");
        Assert.Equal("it", s.Tokens[s.Position].Key);
    }

    [Fact]
    public void Distinctive_word_can_jump_a_few_words()
    {
        var s = Session();
        s.Final("today i want");
        s.Final("teleprompter");    // skipped "to show you a"
        Assert.Equal("that", s.Tokens[s.Position].Key);
    }

    [Fact]
    public void Sentence_jumps()
    {
        var s = Session();
        s.NextSentence();
        Assert.Equal("it", s.Tokens[s.Position].Key);
        s.NextSentence();
        Assert.Equal("when", s.Tokens[s.Position].Key);
        s.Nudge(2);
        Assert.Equal("skip", s.Tokens[s.Position].Key);
        s.PreviousSentence();
        Assert.Equal("when", s.Tokens[s.Position].Key);
        s.PreviousSentence();
        Assert.Equal("it", s.Tokens[s.Position].Key);
    }

    [Fact]
    public void Manual_jump_ignores_words_already_heard_in_the_utterance()
    {
        var s = Session();
        s.Partial("today i want to");
        s.NextSentence();
        var jumped = s.Position;
        s.Partial("today i want to show you");    // the same utterance keeps growing
        Assert.Equal(jumped, s.Position);
        s.Partial("today i want to show you it highlights");
        Assert.Equal("the", s.Tokens[s.Position].Key);
    }

    [Fact]
    public void Numbers_said_as_words_match()
    {
        var s = new ScriptSession("We launched in 2026 with 42 people.");
        s.Final("we launched in twenty twenty six with forty two people");
        Assert.True(s.IsFinished);
    }

    [Fact]
    public void Finishes_at_the_end()
    {
        var s = new ScriptSession("Short script.");
        s.Final("short script");
        Assert.True(s.IsFinished);
    }
}
