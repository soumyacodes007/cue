using System.Net;
using System.Text;
using Cue.Core.Checklist;
using Cue.Judge;

namespace Cue.Core.Tests;

public class JudgeTests
{
    private sealed class FakeJudge(bool? answer) : ITopicJudge
    {
        public List<TopicQuestion> Asked { get; } = [];
        public Task<bool?> CoversAsync(TopicQuestion question, CancellationToken ct)
        {
            Asked.Add(question);
            return Task.FromResult(answer);
        }
    }

    private sealed class Clock
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public void Advance(double seconds) => Now = Now.AddSeconds(seconds);
    }

    private static async Task Settle() => await Task.Delay(20);

    [Fact]
    public async Task Asks_after_a_pause_and_ticks_the_point()
    {
        var session = new ChecklistSession("Welcome everyone\nThe roadmap for next year\nQuestions");
        var judge = new FakeJudge(true);
        var clock = new Clock();
        using var loop = new JudgeLoop(session, judge, a => a(), () => clock.Now, startTimer: false);

        session.Partial("hi folks great to have you all here");
        loop.Heard();
        loop.Tick();
        Assert.Empty(judge.Asked);           // still talking

        clock.Advance(1);
        loop.Tick();
        await Settle();
        var q = Assert.Single(judge.Asked);
        Assert.Equal("Welcome everyone", q.Point);
        Assert.Equal("The roadmap for next year", q.Next);
        Assert.Null(q.Previous);
        Assert.Equal(1, session.Position);
    }

    [Fact]
    public async Task Does_not_ask_twice_about_the_same_words_or_too_few_words()
    {
        var session = new ChecklistSession("Alpha\nBeta");
        var judge = new FakeJudge(false);
        var clock = new Clock();
        using var loop = new JudgeLoop(session, judge, a => a(), () => clock.Now, startTimer: false);

        session.Partial("so");
        loop.Heard();
        clock.Advance(2);
        loop.Tick();
        Assert.Empty(judge.Asked);           // one word is not enough

        session.Partial("so let me start with the first thing");
        loop.Heard();
        clock.Advance(2);
        loop.Tick();
        await Settle();
        loop.Heard();                        // nothing new was said
        clock.Advance(2);
        loop.Tick();
        await Settle();
        Assert.Single(judge.Asked);
        Assert.Equal(0, session.Position);
    }

    [Fact]
    public void Parses_answers()
    {
        static string Reply(string content) =>
            "{\"choices\":[{\"message\":{\"content\":" + System.Text.Json.JsonSerializer.Serialize(content) + "}}]}";
        Assert.True(ChatTopicJudge.ParseAnswer(Reply("Yes.")));
        Assert.False(ChatTopicJudge.ParseAnswer(Reply(" no")));
        Assert.Null(ChatTopicJudge.ParseAnswer(Reply("maybe")));
        Assert.Null(ChatTopicJudge.ParseAnswer("not json"));
    }

    [Fact]
    public async Task Drops_the_fast_setting_when_a_model_rejects_it()
    {
        var handler = new Handler();
        var judge = new ChatTopicJudge(new HttpClient(handler), "https://example.test/v1/", "m", "key");
        var answer = await judge.CoversAsync(new TopicQuestion("Point", null, null, "said"), default);
        Assert.True(answer);
        Assert.Equal(2, handler.Bodies.Count);
        Assert.Contains("reasoning_effort", handler.Bodies[0]);
        Assert.DoesNotContain("reasoning_effort", handler.Bodies[1]);
        Assert.Equal("https://example.test/v1/chat/completions", handler.Url);
        Assert.Equal("Bearer key", handler.Auth);
    }

    private sealed class Handler : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        public string? Url { get; private set; }
        public string? Auth { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Url = request.RequestUri!.ToString();
            Auth = request.Headers.Authorization?.ToString();
            var body = await request.Content!.ReadAsStringAsync(ct);
            Bodies.Add(body);
            if (body.Contains("reasoning_effort", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"error\":{\"message\":\"bad field\"}}") };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"yes\"}}]}", Encoding.UTF8, "application/json"),
            };
        }
    }
}
