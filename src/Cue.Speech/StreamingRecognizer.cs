using System.Threading.Channels;
using SherpaOnnx;

namespace Cue.Speech;

/// <summary>Something that turns 16 kHz mono audio into a running transcript.</summary>
public interface IRecognizer : IDisposable
{
    /// <summary>The utterance so far; may be revised by later partials. Raised on a background thread.</summary>
    event Action<string>? PartialText;

    /// <summary>The utterance is over (the speaker paused). Raised on a background thread.</summary>
    event Action<string>? FinalText;

    /// <summary>Queues samples in -1..1 at 16 kHz. Safe to call from the audio thread.</summary>
    void Accept(float[] samples);

    /// <summary>Ends the current utterance now, e.g. when pausing.</summary>
    void EndUtterance();
}

/// <summary>Offline streaming recognition with sherpa-onnx. Decoding runs on its own thread.</summary>
public sealed class StreamingRecognizer : IRecognizer
{
    public const int SampleRate = 16000;

    private readonly OnlineRecognizer _recognizer;
    private readonly Channel<object> _queue = Channel.CreateUnbounded<object>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    private OnlineStream _stream;
    private string _last = "";

    public event Action<string>? PartialText;
    public event Action<string>? FinalText;

    /// <summary>Raised if decoding fails; the recogniser stops.</summary>
    public event Action<Exception>? Failed;

    private StreamingRecognizer(OnlineRecognizer recognizer)
    {
        _recognizer = recognizer;
        _stream = recognizer.CreateStream();
        _worker = Task.Factory.StartNew(Run, TaskCreationOptions.LongRunning);
    }

    /// <summary>Loads a model from its folder. Takes a second or so; call off the UI thread.</summary>
    /// <param name="threads">One is best: these models decode 100 ms chunks far faster than real time on one
    /// thread, and more threads mostly add synchronisation (measured: 6.9% of a core with 1, 20.7% with 2).</param>
    public static StreamingRecognizer Load(string folder, SpeechModel model, int threads = 1)
    {
        var config = new OnlineRecognizerConfig();
        config.FeatConfig.SampleRate = SampleRate;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.Transducer.Encoder = Path.Combine(folder, model.Encoder);
        config.ModelConfig.Transducer.Decoder = Path.Combine(folder, model.Decoder);
        config.ModelConfig.Transducer.Joiner = Path.Combine(folder, model.Joiner);
        config.ModelConfig.Tokens = Path.Combine(folder, model.Tokens);
        config.ModelConfig.NumThreads = threads;
        config.ModelConfig.Provider = "cpu";
        config.ModelConfig.Debug = 0;
        config.DecodingMethod = "greedy_search";
        config.EnableEndpoint = 1;
        // A reader pausing between sentences ends an utterance; long runs are cut so partials stay short.
        config.Rule1MinTrailingSilence = 2.0f;
        config.Rule2MinTrailingSilence = 0.6f;
        config.Rule3MinUtteranceLength = 15f;
        return new StreamingRecognizer(new OnlineRecognizer(config));
    }

    public void Accept(float[] samples) => _queue.Writer.TryWrite(samples);

    public void EndUtterance() => _queue.Writer.TryWrite(EndMarker);

    private static readonly object EndMarker = new();

    private async Task Run()
    {
        try
        {
            await foreach (var item in _queue.Reader.ReadAllAsync(_stop.Token).ConfigureAwait(false))
            {
                if (item is TaskCompletionSource drained)
                {
                    drained.TrySetResult();
                    continue;
                }
                if (item is not float[] chunk)
                {
                    Finish();
                    continue;
                }
                _stream.AcceptWaveform(SampleRate, chunk);
                while (_recognizer.IsReady(_stream)) _recognizer.Decode(_stream);

                var text = _recognizer.GetResult(_stream).Text.Trim();
                if (text != _last)
                {
                    _last = text;
                    if (text.Length > 0) PartialText?.Invoke(text);
                }
                if (_recognizer.IsEndpoint(_stream)) Finish();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Failed?.Invoke(ex);
        }
    }

    private void Finish()
    {
        var text = _recognizer.GetResult(_stream).Text.Trim();
        if (text.Length > 0) FinalText?.Invoke(text);
        _recognizer.Reset(_stream);
        _last = "";
    }

    /// <summary>Waits until everything queued so far has been decoded (for tests and tools).</summary>
    public Task DrainAsync()
    {
        var drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_queue.Writer.TryWrite(drained)) drained.TrySetResult();
        return drained.Task;
    }

    public void Dispose()
    {
        _queue.Writer.TryComplete();
        _stop.Cancel();
        try { _worker.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        _stream.Dispose();
        _recognizer.Dispose();
        _stop.Dispose();
    }
}
