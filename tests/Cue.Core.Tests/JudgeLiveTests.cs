using System.Diagnostics;
using Cue.Judge;
using Xunit.Abstractions;

namespace Cue.Core.Tests;

/// <summary>
/// Scores real models on labelled moments from a talk. Runs only when CUE_JUDGE_KEY_FILE points at a file
/// holding an API key; CUE_JUDGE_URL and CUE_JUDGE_MODELS (comma separated) choose the service and models.
/// </summary>
public class JudgeLiveTests(ITestOutputHelper output)
{
    private static readonly (TopicQuestion Q, bool Expected)[] Cases =
    [
        // Covered in other words
        (new("Pricing and plans", "Introductions", "Questions",
            "so what does it cost, it's ten dollars a month for a team and free for one person"), true),
        (new("Hide it from screen recordings", "Show how it follows your voice", "Pricing and plans",
            "and the best part is nobody watching your screen share can see it, it just doesn't show up"), true),
        (new("Our roadmap for next year", "Current results", "Q and A",
            "looking ahead, in the next twelve months we're going to ship the mobile app and open the api"), true),
        (new("Thank the team", null, "Demo",
            "before anything else, huge thanks to everyone who worked on this, you made it happen"), true),
        // Says they are done or moves on
        (new("Security model", "Architecture", "Pricing",
            "so that's how we keep your data safe. okay, now let's talk about what it costs"), true),
        (new("Customer story: Acme", "Problem", "Solution",
            "acme came to us with three weeks of backlog. they cut it to two days. anyway, let me show you how"), true),
        // Not yet: only announces the topic, or still on something else
        (new("Pricing and plans", "Introductions", "Questions",
            "we'll get to pricing in a minute, but first let me tell you a bit about who we are"), false),
        (new("Hide it from screen recordings", "Show how it follows your voice", "Pricing and plans",
            "as i speak the words light up and it rolls each line up like credits"), false),
        (new("Our roadmap for next year", "Current results", "Q and A",
            "this quarter revenue grew forty percent and churn dropped to two percent"), false),
        (new("Security model", "Architecture", "Pricing",
            "so the"), false),
        (new("Thank the team", null, "Demo",
            "hi everyone, can you all hear me okay, let me share my screen"), false),
        (new("Customer story: Acme", "Problem", "Solution",
            "the problem we kept hearing was that teams spend weeks on manual review"), false),
        // Tricky: same words, different meaning
        (new("Live demo", "Overview", "Questions",
            "i was going to do a live demo but let me first explain the three parts"), false),
        (new("Live demo", "Overview", "Questions",
            "okay here it is running, i click record, it hears me and the text moves along, that's the demo"), true),
    ];

    [Fact]
    public async Task Scores_models_on_labelled_moments()
    {
        var keyFile = Environment.GetEnvironmentVariable("CUE_JUDGE_KEY_FILE");
        if (keyFile is null || !File.Exists(keyFile)) return;
        var key = File.ReadAllText(keyFile).Trim();
        var url = Environment.GetEnvironmentVariable("CUE_JUDGE_URL") ?? "https://openrouter.ai/api/v1";
        var models = (Environment.GetEnvironmentVariable("CUE_JUDGE_MODELS") ?? "google/gemini-3.5-flash-lite").Split(',');
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

        foreach (var model in models)
        {
            var judge = new ChatTopicJudge(http, url, model.Trim(), key);
            var right = 0;
            var times = new List<double>();
            var notes = new List<string>();
            foreach (var (q, expected) in Cases)
            {
                var sw = Stopwatch.StartNew();
                bool? answer;
                try { answer = await judge.CoversAsync(q, default); }
                catch (Exception ex) { answer = null; notes.Add($"error: {ex.Message[..Math.Min(80, ex.Message.Length)]}"); }
                times.Add(sw.Elapsed.TotalMilliseconds);
                if (answer == expected) right++;
                else notes.Add($"wrong on \"{q.Point}\" ({(expected ? "yes" : "no")} expected, got {answer?.ToString() ?? "nothing"})");
            }
            times.Sort();
            output.WriteLine($"{model}: {right}/{Cases.Length} right, median {times[times.Count / 2]:0} ms, slowest {times[^1]:0} ms");
            foreach (var n in notes.Distinct()) output.WriteLine("   " + n);
        }
    }
}
