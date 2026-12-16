using Cue.Core.Checklist;

namespace Cue.Judge;

/// <summary>
/// Asks the judge about the current talking point when the speaker pauses (or every few seconds while
/// they keep talking), never more than one question at a time, and only when something new was said.
/// Key-word matching in <see cref="ChecklistSession"/> keeps working regardless; this only adds paraphrase.
/// </summary>
public sealed class JudgeLoop : IDisposable
{
    private readonly ChecklistSession _session;
    private readonly ITopicJudge _judge;
    private readonly Action<Action> _post;
    private readonly Func<DateTimeOffset> _now;
    private readonly Timer? _timer;
    private readonly CancellationTokenSource _stop = new();

    private DateTimeOffset _lastSpeech;
    private DateTimeOffset _lastAsked;
    private DateTimeOffset _pausedUntil;
    private bool _dirty;
    private bool _asking;
    private bool _disposed;
    private string _lastTranscript = "";

    /// <param name="post">Runs an action on the thread that owns the session (the UI thread).</param>
    public JudgeLoop(ChecklistSession session, ITopicJudge judge, Action<Action> post, Func<DateTimeOffset>? now = null, bool startTimer = true)
    {
        _session = session;
        _judge = judge;
        _post = post;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _lastAsked = _now();
        if (startTimer) _timer = new Timer(_ => _post(Tick), null, 250, 250);
    }

    public TimeSpan Quiet { get; init; } = TimeSpan.FromSeconds(0.8);
    public TimeSpan MaxWait { get; init; } = TimeSpan.FromSeconds(4);
    public int MinWords { get; init; } = 4;

    /// <summary>Raised (on the session's thread) when the judge fails; it then rests for 30 seconds.</summary>
    public event Action<string>? Failed;

    /// <summary>The judge's latest verdict, for showing in the prompter.</summary>
    public event Action<bool>? Answered;

    /// <summary>Call whenever new speech reached the session.</summary>
    public void Heard()
    {
        _lastSpeech = _now();
        _dirty = true;
    }

    /// <summary>Checks whether it is time to ask; runs on the session's thread.</summary>
    internal void Tick()
    {
        if (_disposed || _asking || !_dirty || _session.IsFinished) return;
        var now = _now();
        if (now < _pausedUntil) return;
        if (now - _lastSpeech < Quiet && now - _lastAsked < MaxWait) return;
        if (_session.WordsSincePointBegan < MinWords) return;

        var transcript = _session.Transcript();
        if (transcript == _lastTranscript) { _dirty = false; return; }

        _dirty = false;
        _lastTranscript = transcript;
        _lastAsked = now;
        _ = AskAsync(_session.Position, transcript);
    }

    private async Task AskAsync(int index, string transcript)
    {
        _asking = true;
        var items = _session.Items;
        var question = new TopicQuestion(
            items[index],
            index > 0 ? items[index - 1] : null,
            index + 1 < items.Count ? items[index + 1] : null,
            transcript);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var covered = await _judge.CoversAsync(question, timeout.Token).ConfigureAwait(false);
            _post(() =>
            {
                _asking = false;
                if (covered is { } c)
                {
                    Answered?.Invoke(c);
                    _session.Judged(index, c);
                }
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !_stop.IsCancellationRequested)
        {
            _post(() =>
            {
                _asking = false;
                _pausedUntil = _now() + TimeSpan.FromSeconds(30);
                Failed?.Invoke(ex is OperationCanceledException ? "The AI judge took too long to answer." : ex.Message);
            });
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer?.Dispose();
        _stop.Cancel();
        _stop.Dispose();
    }
}
