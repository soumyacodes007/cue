using System.IO;
using System.Text;

namespace Cue.App;

/// <summary>
/// Plays a 16 kHz mono 16-bit WAV file into the recogniser in real time, in place of the microphone.
/// For trying Cue without speaking and for recording demos: Cue.exe --audio reading.wav
/// </summary>
public sealed class FileAudio : IDisposable
{
    private readonly float[] _samples;
    private CancellationTokenSource? _run;
    private int _offset;

    public FileAudio(string path) => _samples = Read(path);

    public event Action<float[]>? Samples;
    public event Action<float>? Level;

    public bool IsRunning => _run is not null;

    public void Start()
    {
        Stop();
        var run = new CancellationTokenSource();
        _run = run;
        _ = Task.Run(async () =>
        {
            const int chunk = 800;   // 50 ms
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var sent = 0;
            while (!run.IsCancellationRequested)
            {
                var piece = new float[chunk];
                for (var i = 0; i < chunk; i++)
                    piece[i] = _offset < _samples.Length ? _samples[_offset++] : 0f;   // silence after the end
                Samples?.Invoke(piece);
                Level?.Invoke(Rms(piece));
                sent += chunk;
                var due = TimeSpan.FromSeconds(sent / 16000.0) - clock.Elapsed;
                if (due > TimeSpan.Zero)
                {
                    try { await Task.Delay(due, run.Token); }
                    catch (OperationCanceledException) { break; }
                }
            }
        });
    }

    /// <summary>Plays from the beginning again next time.</summary>
    public void Rewind() => _offset = 0;

    public void Stop()
    {
        _run?.Cancel();
        _run?.Dispose();
        _run = null;
    }

    public void Dispose() => Stop();

    private static float Rms(float[] s)
    {
        double sum = 0;
        foreach (var v in s) sum += v * v;
        var rms = Math.Sqrt(sum / s.Length);
        return rms <= 0 ? 0 : (float)Math.Clamp((20 * Math.Log10(rms) + 55) / 45, 0, 1);
    }

    private static float[] Read(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        reader.ReadBytes(12);
        while (true)
        {
            var id = Encoding.ASCII.GetString(reader.ReadBytes(4));
            var size = reader.ReadInt32();
            if (id != "data") { reader.ReadBytes(size); continue; }
            var samples = new float[size / 2];
            for (var i = 0; i < samples.Length; i++) samples[i] = reader.ReadInt16() / 32768f;
            return samples;
        }
    }
}
