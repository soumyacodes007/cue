using System.Formats.Tar;
using System.Security.Cryptography;
using ICSharpCode.SharpZipLib.BZip2;

namespace Cue.Speech;

/// <summary>Keeps speech models on disk: downloads, checks the hash, unpacks only the files a model needs.</summary>
public sealed class ModelStore
{
    private const string Marker = ".complete";
    private readonly HttpClient _http;

    public ModelStore(string root, HttpClient? http = null)
    {
        Root = root;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
    }

    public string Root { get; }

    public string FolderOf(SpeechModel model) => Path.Combine(Root, model.Id);

    /// <summary>
    /// True when every file is there with the size it had when unpacked. A truncated or damaged model would
    /// otherwise reach the native recogniser, which does not fail gracefully.
    /// </summary>
    public bool IsInstalled(SpeechModel model)
    {
        var folder = FolderOf(model);
        var marker = Path.Combine(folder, Marker);
        if (!File.Exists(marker)) return false;
        var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in File.ReadLines(marker))
        {
            var parts = line.Split('\t');
            if (parts.Length == 2 && long.TryParse(parts[1], out var size)) sizes[parts[0]] = size;
        }
        foreach (var name in model.Files)
        {
            var file = new FileInfo(Path.Combine(folder, name));
            if (!file.Exists || file.Length == 0) return false;
            if (sizes.TryGetValue(name, out var expected) && file.Length != expected) return false;
        }
        return true;
    }

    /// <summary>Downloads and unpacks <paramref name="model"/> unless it is already there.</summary>
    /// <param name="progress">0 to 1 while downloading; unpacking is quick and reported as 1.</param>
    public async Task InstallAsync(SpeechModel model, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (IsInstalled(model)) return;
        Directory.CreateDirectory(Root);
        var archive = Path.Combine(Root, model.Id + ".tar.bz2.part");
        try
        {
            await DownloadAsync(model, archive, progress, ct).ConfigureAwait(false);
            await Task.Run(() => Unpack(model, archive), ct).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(archive);
        }
        progress?.Report(1);
    }

    private async Task DownloadAsync(SpeechModel model, string path, IProgress<double>? progress, CancellationToken ct)
    {
        using var response = await _http.GetAsync(model.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? model.Size;

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var file = File.Create(path))
        {
            var buffer = new byte[1 << 16];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                sha.AppendData(buffer, 0, read);
                done += read;
                progress?.Report(Math.Min(0.99, (double)done / total));
            }
        }

        var hash = Convert.ToHexStringLower(sha.GetHashAndReset());
        if (!string.Equals(hash, model.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"The downloaded speech model is damaged (hash {hash[..12]}…). Try again.");
    }

    /// <summary>Extracts just the model's own files (no samples, no paths outside the folder).</summary>
    internal void Unpack(SpeechModel model, string archive)
    {
        var folder = FolderOf(model);
        var staging = folder + ".unpacking";
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);

        var wanted = model.Files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        using (var file = File.OpenRead(archive))
        using (var bz = new BZip2InputStream(file))
        using (var tar = new TarReader(bz))
        {
            while (tar.GetNextEntry() is { } entry)
            {
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) continue;
                var name = Path.GetFileName(entry.Name);
                if (!wanted.Contains(name) || entry.DataStream is null) continue;
                using var output = File.Create(Path.Combine(staging, name));
                entry.DataStream.CopyTo(output);
            }
        }

        var missing = model.Files.Where(f => !File.Exists(Path.Combine(staging, f))).ToList();
        if (missing.Count > 0)
            throw new InvalidDataException("The speech model archive is missing " + string.Join(", ", missing) + ".");

        // The marker lists each file with its size, checked by IsInstalled.
        File.WriteAllLines(Path.Combine(staging, Marker),
            model.Files.Select(f => $"{f}\t{new FileInfo(Path.Combine(staging, f)).Length}"));
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Directory.Move(staging, folder);
    }
}
