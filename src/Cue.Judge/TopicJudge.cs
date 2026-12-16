using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cue.Judge;

/// <summary>What the judge is asked about: the current point, its neighbours, and what was said.</summary>
public sealed record TopicQuestion(string Point, string? Previous, string? Next, string Transcript);

/// <summary>Decides whether a presenter has covered a talking point. Null means "could not tell".</summary>
public interface ITopicJudge
{
    Task<bool?> CoversAsync(TopicQuestion question, CancellationToken ct);
}

/// <summary>Asks any OpenAI-compatible chat API (Gemini, OpenRouter, OpenAI, Ollama, LM Studio).</summary>
public sealed class ChatTopicJudge : ITopicJudge
{
    private const string Instructions =
        "You watch a live talk and keep the speaker's checklist. Given the current talking point and what the " +
        "speaker said since it started, answer \"yes\" if they have covered it (in any words), said they are " +
        "done with it, or clearly moved on to the next point. Answer \"no\" if they are still getting to it or " +
        "talking about something else. Reply with the single word yes or no.";

    private readonly HttpClient _http;
    private readonly Uri _endpoint;
    private readonly string _model;
    private readonly string _apiKey;
    private bool _sendFastSetting = true;

    public ChatTopicJudge(HttpClient http, string baseUrl, string model, string apiKey)
    {
        _http = http;
        _endpoint = new Uri(baseUrl.TrimEnd('/') + "/chat/completions");
        _model = model;
        _apiKey = apiKey;
    }

    public async Task<bool?> CoversAsync(TopicQuestion question, CancellationToken ct)
    {
        using var response = await SendAsync(question, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.BadRequest && _sendFastSetting)
        {
            // Some models reject the "think less" setting; ask again without it, and stop sending it.
            _sendFastSetting = false;
            using var retry = await SendAsync(question, ct).ConfigureAwait(false);
            return await ReadAsync(retry, ct).ConfigureAwait(false);
        }
        return await ReadAsync(response, ct).ConfigureAwait(false);
    }

    private Task<HttpResponseMessage> SendAsync(TopicQuestion q, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = _model,
            ["temperature"] = 0,
            ["max_tokens"] = 200,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = Instructions },
                new JsonObject { ["role"] = "user", ["content"] = Prompt(q) },
            },
        };
        if (_sendFastSetting) body["reasoning_effort"] = "minimal";

        var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        if (_apiKey.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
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

    private static async Task<bool?> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new JudgeException((int)response.StatusCode, ErrorMessage(text) ?? response.ReasonPhrase ?? "request failed");
        return ParseAnswer(text);
    }

    internal static bool? ParseAnswer(string json)
    {
        try
        {
            var content = JsonNode.Parse(json)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>();
            if (content is null) return null;
            var word = new string([.. content.Trim().TakeWhile(char.IsLetter)]).ToLowerInvariant();
            return word switch { "yes" => true, "no" => false, _ => null };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ErrorMessage(string json)
    {
        try
        {
            var node = JsonNode.Parse(json);
            var error = node is JsonArray array ? array[0]?["error"] : node?["error"];
            return error?["message"]?.GetValue<string>() ?? error?.GetValue<string>();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}

public sealed class JudgeException(int status, string message) : Exception($"{status}: {message}")
{
    public int Status { get; } = status;
}
