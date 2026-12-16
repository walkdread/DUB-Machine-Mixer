using System.Net;
using System.Net.Http.Headers;

namespace DubStemMix.Core.Separation;

/// <summary>One htdemucs_ft ONNX network: pinned file name, size and SHA-256.</summary>
public sealed record ModelFile(StemKind Stem, string Name, long Bytes, string Sha256)
{
    public Uri Url { get; } =
        new($"https://huggingface.co/{ModelCatalog.Repository}/resolve/{ModelCatalog.Revision}/{Name}");
}

/// <summary>The htdemucs_ft ONNX exports: pinned revision, sizes and hashes. Never bundled.</summary>
public static class ModelCatalog
{
    public const string Name = "htdemucs_ft";
    public const string Revision = "8616370ed541bc183dbe15fb0d54d5f49918f47e";
    public const string Repository = "StemSplitio/htdemucs-ft-onnx";

    public static string ShortRevision => Revision[..8];

    /// <summary>Identifies the model in stem manifests: changing it invalidates every cached separation.</summary>
    public static string Id => $"{Name}@{ShortRevision}";

    public static IReadOnlyList<ModelFile> Files { get; } =
    [
        new(StemKind.Drums, "htdemucs_ft_drums_fp16weights.onnx", 165_612_636,
            "047764dff888cfb87da917013377d4ec7a134f7419cbe486d9c339aa17975ddd"),
        new(StemKind.Bass, "htdemucs_ft_bass_fp16weights.onnx", 165_612_636,
            "b533037176b14b2df31c92a5d5b3d5660d0811b9b360d3db761964768b079961"),
        new(StemKind.Other, "htdemucs_ft_other_fp16weights.onnx", 165_612_636,
            "b739171a7057b3107bb0711c6222d4a619b41b13a8f04026431d30f32ad2bd71"),
        new(StemKind.Vocals, "htdemucs_ft_vocals_fp16weights.onnx", 165_612_636,
            "0cbe651f535415c9d26a7bb614f7d322dd5a080fa0298f2e50f478030a994dce"),
    ];

    public static long TotalBytes => Files.Sum(file => file.Bytes);

    /// <summary>Shown before any download and wherever the models are managed.</summary>
    public static string LicenseNotice =>
        "Weights: htdemucs_ft by Meta (Demucs), ONNX export by StemSplitio (Hugging Face, " +
        $"revision {ShortRevision}). The export is published under MIT, but Meta's original weights " +
        "carry no explicit license and were trained on MUSDB18-HQ (\"educational purposes only\"). " +
        "DubStemMix downloads them on your request and never redistributes them.";
}

/// <summary>How many of the four networks are present with their expected size.</summary>
public readonly record struct ModelStoreStatus(int Ready, int Total)
{
    public bool IsReady => Total > 0 && Ready == Total;
    public bool IsMissing => Ready == 0;
    public bool IsPartial => Ready > 0 && Ready < Total;
}

/// <summary>A separation failed with a message that can be shown to the player.</summary>
public sealed class SeparationException : Exception
{
    public SeparationException(string message)
        : base(message)
    {
    }

    public SeparationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Where the model files live and how they get there: explicit download, resume from a partial file,
/// size and SHA-256 check, atomic move. Files present in the directory are considered verified.
/// </summary>
public sealed class ModelStore
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    private readonly IReadOnlyList<ModelFile> _files;
    private readonly long _totalBytes;

    public ModelStore(string directory, IReadOnlyList<ModelFile>? files = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory = directory;
        _files = files ?? ModelCatalog.Files;
        _totalBytes = _files.Sum(file => file.Bytes);
    }

    public string Directory { get; }
    public IReadOnlyList<ModelFile> Files => _files;
    public long TotalBytes => _totalBytes;

    /// <summary>%LOCALAPPDATA%\DubStemMix\Models\htdemucs_ft\&lt;short revision&gt;.</summary>
    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DubStemMix", "Models", ModelCatalog.Name, ModelCatalog.ShortRevision);

    public ModelStoreStatus Status => new(_files.Count(IsPresent), _files.Count);

    public bool IsReady => Status.IsReady;

    public string PathFor(StemKind stem)
    {
        ModelFile? file = _files.FirstOrDefault(item => item.Stem == stem);
        if (file is null)
        {
            throw new SeparationException($"No model is configured for {stem.Label()}");
        }

        return Path.Combine(Directory, file.Name);
    }

    public bool IsPresent(ModelFile file) => IsPresent(file.Name, file.Bytes);

    public void Delete()
    {
        if (System.IO.Directory.Exists(Directory))
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
    }

    /// <summary>
    /// Downloads the missing files one after the other. <paramref name="progress"/> receives the bytes
    /// received so far over the total of the catalog; files already present count as received.
    /// </summary>
    public async Task DownloadAsync(Action<long, long>? progress = null, CancellationToken cancellationToken = default)
    {
        System.IO.Directory.CreateDirectory(Directory);
        long done = _files.Where(IsPresent).Sum(file => file.Bytes);
        progress?.Invoke(done, _totalBytes);
        foreach (ModelFile file in _files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsPresent(file))
            {
                continue;
            }

            string final = Path.Combine(Directory, file.Name);
            string part = final + ".part";
            long baseBytes = done;
            await DownloadFileAsync(file.Url, part, file.Bytes,
                received => progress?.Invoke(baseBytes + received, _totalBytes),
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            string hash = FileHash.Sha256(part, cancellationToken);
            if (!string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(part);
                throw new SeparationException($"{file.Name} did not match its checksum and was discarded");
            }

            File.Move(part, final, overwrite: true);
            done += file.Bytes;
            progress?.Invoke(done, _totalBytes);
        }
    }

    private bool IsPresent(string name, long bytes)
    {
        string path = Path.Combine(Directory, name);
        var info = new FileInfo(path);
        return info.Exists && info.Length == bytes;
    }

    private static async Task DownloadFileAsync(Uri url, string destination, long expectedBytes,
        Action<long> onProgress, CancellationToken cancellationToken)
    {
        long existing = 0;
        var info = new FileInfo(destination);
        if (info.Exists)
        {
            existing = info.Length;
            if (existing >= expectedBytes)
            {
                if (existing == expectedBytes)
                {
                    onProgress(existing);
                    return;
                }

                TryDelete(destination);
                existing = 0;
            }
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (existing > 0)
        {
            request.Headers.Range = new RangeHeaderValue(existing, null);
        }

        using HttpResponseMessage response = await Http.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK && response.StatusCode != HttpStatusCode.PartialContent)
        {
            throw new SeparationException($"The model server answered {(int)response.StatusCode}");
        }

        if (response.StatusCode == HttpStatusCode.OK && existing > 0)
        {
            // The server ignored the range request: start over.
            TryDelete(destination);
            existing = 0;
        }

        var mode = existing > 0 ? FileMode.Append : FileMode.Create;
        await using var output = new FileStream(destination, mode, FileAccess.Write, FileShare.Read,
            1 << 20, useAsync: true);
        await using Stream input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[1 << 20];
        long received = existing;
        long lastReport = Environment.TickCount64;
        while (true)
        {
            int read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            received += read;
            if (Environment.TickCount64 - lastReport >= 200)
            {
                lastReport = Environment.TickCount64;
                onProgress(received);
            }
        }

        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        onProgress(received);
        if (received != expectedBytes)
        {
            throw new SeparationException($"{Path.GetFileName(destination)} came back incomplete");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // A leftover partial file is harmless; the next attempt resumes or replaces it.
        }
        catch (UnauthorizedAccessException)
        {
            // Same.
        }
    }
}
