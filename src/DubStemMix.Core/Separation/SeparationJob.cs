using System.Text.Json;
using System.Text.Json.Serialization;

namespace DubStemMix.Core.Separation;

/// <summary>What a separated song leaves on disk: the four WAVs and a manifest.</summary>
public sealed record SeparationResult(
    string Folder,
    IReadOnlyDictionary<StemKind, string> Stems,
    bool Reused);

/// <summary>Written last in a stems folder; a matching manifest and four files mean no recompute.</summary>
public sealed class StemManifest
{
    public const string FileName = "stems.json";

    public string Source { get; set; } = string.Empty;
    public string Fingerprint { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public DateTimeOffset Created { get; set; }
}

/// <summary>
/// One song from file to four stems: decode, one network at a time, each stem written as soon as its
/// network is done, manifest last. Runs off the UI thread; cancellation is checked between chunks.
/// </summary>
public static class SeparationJob
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Folder name for a source file: "&lt;title&gt; [fingerprint]", so a re-split lands in the same place.</summary>
    public static string FolderFor(string source, string fingerprint, string outputRoot)
    {
        string title = Path.GetFileNameWithoutExtension(source);
        char[] invalid = Path.GetInvalidFileNameChars();
        string clean = new string(title.Select(character =>
            invalid.Contains(character) || character == '/' ? '-' : character).ToArray()).Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(clean))
        {
            clean = "song";
        }

        string print = fingerprint.Length >= 8 ? fingerprint[..8] : fingerprint;
        return Path.Combine(outputRoot, $"{clean} [{print}]");
    }

    public static string Fingerprint(string source, CancellationToken cancellationToken = default) =>
        FileHash.Sha256(source, cancellationToken);

    /// <summary>Stems already computed for this file with the current model, if the manifest and the four files are there.</summary>
    public static SeparationResult? ExistingResult(string source, string fingerprint, string outputRoot)
    {
        string folder = FolderFor(source, fingerprint, outputRoot);
        string manifestPath = Path.Combine(folder, StemManifest.FileName);
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        try
        {
            StemManifest? manifest = JsonSerializer.Deserialize<StemManifest>(
                File.ReadAllText(manifestPath), JsonOptions);
            if (manifest is null
                || !string.Equals(manifest.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(manifest.Model, ModelCatalog.Id, StringComparison.Ordinal))
            {
                return null;
            }

            var stems = new Dictionary<StemKind, string>();
            foreach (StemKind stem in StemKinds.All)
            {
                string path = Path.Combine(folder, stem.FileName());
                if (!File.Exists(path))
                {
                    return null;
                }

                stems[stem] = path;
            }

            return new SeparationResult(folder, stems, Reused: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static Task<SeparationResult> RunAsync(
        string source,
        string outputRoot,
        Func<IStemSeparator> separatorFactory,
        Action<SeparationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputRoot);
        ArgumentNullException.ThrowIfNull(separatorFactory);
        return Task.Run(() => Run(source, outputRoot, separatorFactory, progress, cancellationToken), cancellationToken);
    }

    private static SeparationResult Run(
        string source,
        string outputRoot,
        Func<IStemSeparator> separatorFactory,
        Action<SeparationProgress>? progress,
        CancellationToken cancellationToken)
    {
        string fingerprint = FileHash.Sha256(source, cancellationToken);
        SeparationResult? existing = ExistingResult(source, fingerprint, outputRoot);
        if (existing is not null)
        {
            return existing;
        }

        string folder = FolderFor(source, fingerprint, outputRoot);
        Directory.CreateDirectory(outputRoot);
        StereoAudio mix = AudioDecoder.Load(source, cancellationToken);
        string temporary = Path.Combine(outputRoot, "." + Path.GetFileName(folder) + ".tmp");
        if (Directory.Exists(temporary))
        {
            Directory.Delete(temporary, recursive: true);
        }

        Directory.CreateDirectory(temporary);
        try
        {
            IStemSeparator separator = separatorFactory();
            var stems = new Dictionary<StemKind, string>();
            foreach (StemKind stem in StemKinds.All)
            {
                cancellationToken.ThrowIfCancellationRequested();
                StereoAudio separated = separator.Separate(stem, mix,
                    (chunk, count) => progress?.Invoke(new SeparationProgress(stem, chunk, count)),
                    cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                string path = Path.Combine(temporary, stem.FileName());
                StemWriter.Write(separated, path);
                stems[stem] = path;
            }

            var manifest = new StemManifest
            {
                Source = Path.GetFullPath(source),
                Fingerprint = fingerprint,
                Model = ModelCatalog.Id,
                Created = DateTimeOffset.UtcNow,
            };
            File.WriteAllText(Path.Combine(temporary, StemManifest.FileName),
                JsonSerializer.Serialize(manifest, JsonOptions));

            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }

            Directory.Move(temporary, folder);
            var finalStems = stems.ToDictionary(pair => pair.Key,
                pair => Path.Combine(folder, pair.Key.FileName()));
            return new SeparationResult(folder, finalStems, Reused: false);
        }
        catch
        {
            // A cancelled or failed job leaves nothing behind.
            TryDeleteDirectory(temporary);
            throw;
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best effort: the next run replaces the temporary folder.
        }
        catch (UnauthorizedAccessException)
        {
            // Same.
        }
    }
}
