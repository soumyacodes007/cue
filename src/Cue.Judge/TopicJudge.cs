using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Cue.Judge;

/// <summary>What the judge is asked about: the current point, its neighbours, and what was said.</summary>
public sealed record TopicQuestion(string Point, string? Previous, string? Next, string Transcript);

/// <summary>Decides whether a presenter has covered a talking point. Null means "could not tell".</summary>
public interface ITopicJudge
{
    Task<bool?> CoversAsync(TopicQuestion question, CancellationToken ct);
}

/// <summary>Asks any OpenAI-compatible chat API (Gemini, OpenRouter, OpenAI, Ollama, LM Studio).</summary>
public sealed partial class ChatTopicJudge : ITopicJudge
{
    private const string Instructions =
        "You watch a live talk and keep the speaker's checklist. Given the current talking point and what the " +
        "speaker said since it started, answer yes if they have covered it in any words, said they are done " +
        "with it, or clearly moved on to the next point. Answer no if they are still leading up to it, only " +
        "say they will get to it later, or are talking about something else. Reply with the single word yes or no.";

    private readonly HttpClient _http;
    private readonly Uri _endpoint;
    private readonly string _model;
    private readonly string _apiKey;
    private readonly JsonObject[] _ladder;
    private int _rung;

    public ChatTopicJudge(HttpClient http, string baseUrl, string model, string apiKey)
    {
        _http = http;
        _endpoint = new Uri(baseUrl.Trim().TrimEnd('/') + "/chat/completions");
        _model = model.Trim();
        _apiKey = apiKey.Trim();
        _ladder = FastSettings(_endpoint);
    }

    /// <summary>
    /// Ways to ask a model not to think before answering, most effective first. Services and models accept
    /// different ones; a setting a model rejects is dropped for the next, and the last rung lets it think.
    /// </summary>
    internal static JsonObject[] FastSettings(Uri endpoint)
    {
        var host = endpoint.Host;
        if (host.EndsWith("openrouter.ai", StringComparison.OrdinalIgnoreCase))
            return [new() { ["reasoning"] = new JsonObject { ["effort"] = "none" } },
                    new() { ["reasoning"] = new JsonObject { ["effort"] = "minimal" } },
                    []];
        if (endpoint.IsLoopback)
            return [new() { ["reasoning_effort"] = "none" }, []];
        return [new() { ["reasoning_effort"] = "minimal" }, []];
    }

    private bool LastRung => _rung >= _ladder.Length - 1;

    public async Task<bool?> CoversAsync(TopicQuestion question, CancellationToken ct)
    {
        while (true)
        {
            using var response = await SendAsync(question, ct).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.BadRequest && !LastRung)
            {
                _rung++;   // the model rejected this setting; it won't accept it next time either
                continue;
            }
            if (!response.IsSuccessStatusCode)
                throw new JudgeException((int)response.StatusCode, ErrorMessage(text) ?? response.ReasonPhrase ?? "request failed");

            var (answer, ranOut) = ParseReply(text);
            if (answer is null && ranOut && !LastRung)
            {
                _rung++;   // it spent its tokens thinking; ask in a way that leaves room to answer
                continue;
            }
            return answer;
        }
    }

    private Task<HttpResponseMessage> SendAsync(TopicQuestion q, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = _model,
            ["temperature"] = 0,
            // Thinking off needs a word; the last rung lets the model think, so it needs room.
            ["max_tokens"] = LastRung ? 1024 : 200,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = Instructions },
                new JsonObject { ["role"] = "user", ["content"] = Prompt(q) },
            },
        };
        foreach (var (name, value) in _ladder[_rung]) body[name] = value?.DeepClone();

        var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        if (_apiKey.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        request.Headers.TryAddWithoutValidation("X-Title", "Cue teleprompter");
        return _http.SendAsync(request, ct);
    }

    internal static string Prompt(TopicQuestion q)
    {
        var sb = new StringBuilder();
        if (q.Previous is not null) sb.Append("Previous point (done): ").AppendLine(q.Previous);
        sb.Append("Current point: ").AppendLine(q.Point);
        if (q.Next is not null) sb.Append("Next point: ").AppendLine(q.Next);
        sb.Append("Said since the current point started: \"").Append(q.Transcript).AppendLine("\"");
        sb.Append("Covered?");
        return sb.ToString();
    }

    [GeneratedRegex(@"\b(yes|no)\b", RegexOptions.IgnoreCase)]
    private static partial Regex YesNo();

    /// <summary>The first yes or no in the reply ("**Yes.**" counts), and whether the model ran out of tokens.</summary>
    internal static (bool? Answer, bool RanOut) ParseReply(string json)
    {
        try
        {
            var choice = JsonNode.Parse(json)?["choices"]?[0];
            var ranOut = choice?["finish_reason"]?.GetValue<string>() == "length";
            var content = choice?["message"]?["content"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(content)) return (null, ranOut);
            var match = YesNo().Match(content);
            return (match.Success ? match.Value.Equals("yes", StringComparison.OrdinalIgnoreCase) : null, ranOut);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return (null, false);
        }
    }

    internal static bool? ParseAnswer(string json) => ParseReply(json).Answer;

    private static string? ErrorMessage(string json)
    {
        try
        {
            var node = JsonNode.Parse(json);
            var error = node is JsonArray array ? array[0]?["error"] : node?["error"];
            return error is JsonValue v ? v.GetValue<string>() : error?["message"]?.GetValue<string>();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}

public sealed class JudgeException(int status, string message) : Exception(Describe(status, message))
{
    public int Status { get; } = status;

    private static string Describe(int status, string message) => status switch
    {
        401 or 403 => "the API key was refused (" + message + ")",
        402 => "the account has no credit left (" + message + ")",
        404 => "the model or address was not found (" + message + ")",
        429 => "rate limited; trying again shortly",
        _ => $"{status}: {message}",
    };
}
