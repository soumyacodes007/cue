namespace Cue.Speech;

/// <summary>A downloadable streaming speech model.</summary>
/// <param name="Id">Folder name, and the name of the archive without .tar.bz2.</param>
/// <param name="Title">What Settings shows.</param>
/// <param name="Size">Archive size in bytes, for progress and the download prompt.</param>
/// <param name="Sha256">Hash of the archive; a download that does not match is thrown away.</param>
/// <param name="Encoder">File names inside the folder.</param>
public sealed record SpeechModel(
    string Id,
    string Title,
    string Language,
    long Size,
    string Sha256,
    string Encoder,
    string Decoder,
    string Joiner,
    string Tokens = "tokens.txt")
{
    public Uri Url => new($"https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/{Id}.tar.bz2");

    public IEnumerable<string> Files => [Encoder, Decoder, Joiner, Tokens];

    public string SizeText => $"{Size / 1_000_000} MB";
}

public static class SpeechModels
{
    /// <summary>Small and quick; the default.</summary>
    public static readonly SpeechModel EnglishFast = new(
        Id: "sherpa-onnx-streaming-zipformer-en-kroko-2025-08-06",
        Title: "English · fast (Kroko zipformer)",
        Language: "en",
        Size: 57_267_600,
        Sha256: "c8676e5ff9ac2a85296e53ee0fd4d5fb1db6770e7a7647166eeafe349ade6834",
        Encoder: "encoder.onnx",
        Decoder: "decoder.onnx",
        Joiner: "joiner.onnx");

    /// <summary>Larger and more accurate on hard audio.</summary>
    public static readonly SpeechModel EnglishAccurate = new(
        Id: "sherpa-onnx-nemo-streaming-fast-conformer-transducer-en-80ms-int8",
        Title: "English · accurate (NeMo FastConformer)",
        Language: "en",
        Size: 102_813_625,
        Sha256: "7bd33a914e93370a1ba9c2066d9e841bdcad8613fa2a00537c1ae15d851a14d8",
        Encoder: "encoder.int8.onnx",
        Decoder: "decoder.int8.onnx",
        Joiner: "joiner.int8.onnx");

    public static readonly IReadOnlyList<SpeechModel> All = [EnglishFast, EnglishAccurate];

    public static SpeechModel Default => EnglishFast;

    public static SpeechModel Find(string? id) => All.FirstOrDefault(m => m.Id == id) ?? Default;
}
