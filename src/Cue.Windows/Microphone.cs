using NAudio.Wave;

namespace Cue.Windows;

/// <summary>Captures a microphone as 16 kHz mono floats, in 50 ms pieces, and reports how loud it is.</summary>
public sealed class Microphone : IDisposable
{
    public const int SampleRate = 16000;
    private WaveIn? _capture;
    private int _silentBuffers;

    /// <summary>Raised on a background thread with samples in -1..1.</summary>
    public event Action<float[]>? Samples;

    /// <summary>Loudness 0..1 on a speech-friendly scale; raised on a background thread.</summary>
    public event Action<float>? Level;

    /// <summary>Two seconds of exact digital silence: Windows is blocking the microphone or it is muted.</summary>
    public event Action? Blocked;

    /// <summary>The device went away or failed; recording has stopped.</summary>
    public event Action<Exception>? Lost;

    public bool IsRunning => _capture is not null;

    /// <summary>Input device names; the names Windows gives older drivers are cut at 31 characters.</summary>
    public static IReadOnlyList<string> Devices()
    {
        var names = new List<string>();
        try
        {
            for (var i = 0; i < WaveIn.DeviceCount; i++) names.Add(WaveIn.GetCapabilities(i).ProductName);
        }
        catch (Exception ex) when (ex is NAudio.MmException or InvalidOperationException)
        {
            // No audio subsystem (e.g. a server); the default device still gets a try at Start.
        }
        return names;
    }

    /// <summary>Starts the named device, or the Windows default when it is null or gone.</summary>
    public void Start(string? device = null)
    {
        Stop();
        _silentBuffers = 0;
        var index = -1;   // WAVE_MAPPER: the default recording device
        if (device is not null)
        {
            var devices = Devices();
            for (var i = 0; i < devices.Count; i++)
                if (devices[i] == device) index = i;
        }

        var capture = new WaveIn
        {
            DeviceNumber = index,
            WaveFormat = new WaveFormat(SampleRate, 16, 1),
            BufferMilliseconds = 50,
            NumberOfBuffers = 3,
        };
        capture.DataAvailable += OnData;
        capture.RecordingStopped += OnStopped;
        capture.StartRecording();
        _capture = capture;
    }

    public void Stop()
    {
        var capture = _capture;
        _capture = null;
        if (capture is null) return;
        capture.DataAvailable -= OnData;
        capture.RecordingStopped -= OnStopped;
        try { capture.StopRecording(); } catch (InvalidOperationException) { }
        capture.Dispose();
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        var count = e.BytesRecorded / 2;
        if (count == 0) return;
        var samples = new float[count];
        double sum = 0;
        var silent = true;
        for (var i = 0; i < count; i++)
        {
            var raw = BitConverter.ToInt16(e.Buffer, i * 2);
            if (raw != 0) silent = false;
            var s = raw / 32768f;
            samples[i] = s;
            sum += s * s;
        }

        // Real microphones always hiss a little. Exact digital silence for two seconds means Windows is
        // feeding zeros: microphone access is off for desktop apps, or the device is muted.
        if (silent)
        {
            _silentBuffers++;
            if (_silentBuffers == 40) Blocked?.Invoke();
        }
        else
        {
            _silentBuffers = 0;
        }

        Samples?.Invoke(samples);
        Level?.Invoke(ToLevel(Math.Sqrt(sum / count)));
    }

    /// <summary>RMS to 0..1: -55 dB (quiet room) is 0, -10 dB (loud speech) is 1.</summary>
    internal static float ToLevel(double rms)
    {
        if (rms <= 0) return 0;
        var db = 20 * Math.Log10(rms);
        return (float)Math.Clamp((db + 55) / 45, 0, 1);
    }

    private void OnStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is not null)
        {
            Stop();
            Lost?.Invoke(e.Exception);
        }
    }

    public void Dispose() => Stop();
}
