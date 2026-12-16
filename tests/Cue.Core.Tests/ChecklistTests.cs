using Cue.Core.Checklist;

namespace Cue.Core.Tests;

public class ChecklistTests
{
    [Fact]
    public void Parser_strips_markers()
    {
        var items = ChecklistParser.Parse("- [ ] Intro\n* Demo the app\n\n3. Pricing\n• [x] Questions\nPlain line");
        Assert.Equal(["Intro", "Demo the app", "Pricing", "Questions", "Plain line"], items);
    }

    [Theory]
    [InlineData("recordings", "record")]
    [InlineData("recorded", "record")]
    [InlineData("recording", "record")]
    [InlineData("hiding", "hid")]
    [InlineData("hide", "hid")]
    [InlineData("stopped", "stop")]
    [InlineData("falling", "fall")]
    [InlineData("studies", "studi")]
    [InlineData("study", "studi")]
    public void Stems(string word, string stem) => Assert.Equal(stem, Stemmer.Stem(word));

    [Fact]
    public void Keywords_drop_presenting_words()
    {
        Assert.Equal(["hid", "screen", "record"], TopicMatcher.Keywords("Show how to hide it from screen recordings"));
    }

    [Fact]
    public void Paraphrase_with_key_words_ticks()
    {
        var c = new ChecklistSession("Hide the window from screen recordings\nPricing and plans");
        c.Partial("so now i'm hiding it");
        Assert.Equal(0, c.Position);
        c.Partial("so now i'm hiding it so the screen recorder can't see it");
        Assert.Equal(1, c.Position);
    }

    [Fact]
    public void Moving_on_to_the_next_point_ticks_the_current_one()
    {
        var c = new ChecklistSession("Introduce the team\nPricing and plans\nQuestions");
        c.Final("let's look at pricing and the plans we offer");
        Assert.Equal(1, c.Position);
    }

    [Fact]
    public void Words_before_a_tick_do_not_count_for_the_next_point()
    {
        var c = new ChecklistSession("Pricing\nPricing tiers for teams");
        c.Partial("our pricing");
        Assert.Equal(1, c.Position);
        c.Partial("our pricing is simple");   // same utterance continues
        Assert.Equal(1, c.Position);
        c.Final("our pricing is simple, with tiers for teams");
        Assert.Equal(2, c.Position);
    }

    [Fact]
    public void Judge_ticks_only_the_current_point()
    {
        var c = new ChecklistSession("One\nTwo\nThree");
        c.Judged(1, true);
        Assert.Equal(0, c.Position);
        c.Judged(0, true);
        Assert.Equal(1, c.Position);
        c.Back();
        Assert.Equal(0, c.Position);
    }

    [Fact]
    public void Transcript_holds_what_was_said_for_the_point()
    {
        var c = new ChecklistSession("Alpha topic\nBeta topic");
        c.Final("hello everyone");
        c.Partial("welcome to");
        Assert.Equal("hello everyone welcome to", c.Transcript());
    }
}
