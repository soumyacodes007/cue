using System.Diagnostics;
using System.Formats.Tar;
using System.Text;
using Cue.Core.Script;
using Cue.Speech;
using Xunit.Abstractions;

namespace Cue.Speech.Tests;

/// <summary>
/// Runs real models on a recording. Needs CUE_MODELS (a folder holding unpacked models) and
/// CUE_AUDIO (a folder with script.wav, 16 kHz mono 16-bit, and script.txt); does nothing otherwise.
/// </summary>
public class RecognizerTests(ITestOutputHelper output)
{
    private static readonly string? Models = Environment.GetEnvironmentVariable("CUE_MODELS");
    private static readonly string? Audio = Environment.GetEnvironmentVariable("CUE_AUDIO");

    public static TheoryData<string> ModelIds => [.. SpeechModels.All.Select(m => m.Id)];

    [Theory]
    [MemberData(nameof(ModelIds))]
    public async Task Follows_a_recorded_reading(string id)
    {
        if (Models is null || Audio is null) return;
        var model = SpeechModels.Find(id);
        var folder = Path.Combine(Models, model.Id);
        if (!Directory.Exists(folder)) return;

        var load = Stopwatch.StartNew();
        var threads = int.TryParse(Environment.GetEnvironmentVariable("CUE_THREADS"), out var t) ? t : 1;
        using var recognizer = StreamingRecognizer.Load(folder, model, threads);
        var cpuBefore = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
        load.Stop();

        var script = File.ReadAllText(Path.Combine(Audio, "script.txt"));
        var session = new ScriptSession(script);
        var transcript = new StringBuilder();
        var clock = Stopwatch.StartNew();

        recognizer.PartialText += text => session.Partial(text);
        recognizer.FinalText += text =>
        {
            session.Final(text);
            transcript.Append(text).Append(" | ");
        };

        var samples = Wav.Read(Path.Combine(Audio, "script.wav"));
        const int chunk = 1600;   // 100 ms, like the microphone
        for (var i = 0; i < samples.Length; i += chunk)
        {
            recognizer.Accept(samples[i..Math.Min(samples.Length, i + chunk)]);
            await recognizer.DrainAsync();
        }
        recognizer.Accept(new float[StreamingRecognizer.SampleRate]);   // a second of silence
        recognizer.EndUtterance();
        await recognizer.DrainAsync();
        clock.Stop();
        var cpu = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpuBefore;
        output.WriteLine($"threads {threads}: CPU time {cpu.TotalSeconds:0.00} s for {(double)samples.Length / StreamingRecognizer.SampleRate:0.0} s of audio = {100 * cpu.TotalSeconds / ((double)samples.Length / StreamingRecognizer.SampleRate):0.0}% of one core in real time");

        var spoken = session.Follower.SpokenWordsBefore(session.Position);
        var total = session.Follower.SpokenWordsBefore(session.Tokens.Count);
        output.WriteLine($"{model.Title}: load {load.ElapsedMilliseconds} ms, decode {clock.Elapsed.TotalSeconds:0.00} s for {(double)samples.Length / StreamingRecognizer.SampleRate:0.0} s of audio ({(double)samples.Length / StreamingRecognizer.SampleRate / clock.Elapsed.TotalSeconds:0}x real time)");
        output.WriteLine($"followed {spoken}/{total} words");
        output.WriteLine(transcript.ToString());
        Assert.True(session.IsFinished, $"stopped at word {spoken} of {total}");
    }

    [Fact]
    public void Unpacks_only_the_model_files()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var model = SpeechModels.Default;
            var archive = Path.Combine(root.FullName, "m.tar.bz2");
            using (var file = File.Create(archive))
            using (var bz = new ICSharpCode.SharpZipLib.BZip2.BZip2OutputStream(file))
            using (var tar = new TarWriter(bz, TarEntryFormat.Pax))
            {
                foreach (var name in model.Files.Append("test_wavs/0.wav").Append("../evil.txt"))
                {
                    var entry = new PaxTarEntry(TarEntryType.RegularFile, $"{model.Id}/{name}")
                    {
                        DataStream = new MemoryStream(Encoding.UTF8.GetBytes(name)),
                    };
                    tar.WriteEntry(entry);
                }
            }
            var store = new ModelStore(root.FullName);
            Assert.False(store.IsInstalled(model));
            store.Unpack(model, archive);
            Assert.True(store.IsInstalled(model));
            Assert.Equal(model.Files.Count() + 1, Directory.GetFiles(store.FolderOf(model)).Length);   // + marker
            Assert.False(File.Exists(Path.Combine(root.FullName, "evil.txt")));
        }
        finally
        {
            root.Delete(true);
        }
    }

}

internal static class Wav
{
    /// <summary>Reads a 16-bit PCM mono WAV into floats.</summary>
    public static float[] Read(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        reader.ReadBytes(12);
        while (true)
        {
            var id = Encoding.ASCII.GetString(reader.ReadBytes(4));
            var size = reader.ReadInt32();
            if (id != "data")
            {
                reader.ReadBytes(size);
                continue;
            }
            var samples = new float[size / 2];
            for (var i = 0; i < samples.Length; i++) samples[i] = reader.ReadInt16() / 32768f;
            return samples;
        }
    }
}
