using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DubStemMix.Core.Models;

namespace DubStemMix.Core.Projects;

/// <summary>
/// A file reference stored twice, so a project survives being moved: absolute path and path relative
/// to the document. The relative path is tried first, then the absolute one.
/// </summary>
public sealed class FileReference : IEquatable<FileReference>
{
    public string Path { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;

    public FileReference()
    {
    }

    public FileReference(string path, string relativeToDocument)
    {
        Path = System.IO.Path.GetFullPath(path);
        RelativePath = RelativePathFrom(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(relativeToDocument))
                                        ?? Directory.GetCurrentDirectory(), Path);
    }

    [JsonIgnore]
    public string FileName => System.IO.Path.GetFileName(Path.Replace('\\', '/'));

    public string? Resolve(string documentPath)
    {
        // The relative path wins when it exists: moving a project folder keeps its stems together even
        // if the files are still lying around at their old absolute location.
        if (!string.IsNullOrWhiteSpace(RelativePath))
        {
            string folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(documentPath))
                            ?? Directory.GetCurrentDirectory();
            string candidate = System.IO.Path.GetFullPath(
                System.IO.Path.Combine(folder, RelativePath.Replace('/', System.IO.Path.DirectorySeparatorChar)));
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return File.Exists(Path) ? Path : null;
    }

    public static string RelativePathFrom(string folder, string file)
    {
        string relative = System.IO.Path.GetRelativePath(
            System.IO.Path.GetFullPath(folder),
            System.IO.Path.GetFullPath(file));
        return relative.Replace('\\', '/');
    }

    public bool Equals(FileReference? other) =>
        other is not null && string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase);

    public override bool Equals(object? obj) => Equals(obj as FileReference);

    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Path);
}

/// <summary>
/// One song (.dubstem): which stems sit on which strips, and the effect settings.
/// Fader, send and mute positions are deliberately not stored: the physical console is the truth.
/// </summary>
public sealed class Project
{
    public const string FileExtension = "dubstem";

    public int Version { get; set; } = 1;
    public string Title { get; set; } = string.Empty;
    public double Duration { get; set; }
    public double? Bpm { get; set; }
    public bool DelaySync { get; set; }
    public bool Loop { get; set; } = true;
    public List<StemEntry> Stems { get; set; } = [];
    public List<FileReference> Pool { get; set; } = [];

    /// <summary>Normalized effect values, keyed by <see cref="FXParameter"/> name.</summary>
    public Dictionary<string, double> Fx { get; set; } = [];

    public Dictionary<string, JsonElement>? Slots { get; set; }
    public Dictionary<string, string>? StripNames { get; set; }
    public List<int>? Keep { get; set; }
    public string? ReverbModel { get; set; }
    public string? ThrowTarget { get; set; }
    public string? Bus3Model { get; set; }
    public Dictionary<string, string>? BusSends { get; set; }
    public Dictionary<string, JsonElement>? Inserts { get; set; }

    /// <summary>Keys written by a newer version are kept so saving does not lose them.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public sealed class StemEntry
    {
        public FileReference File { get; set; } = new();
        public int Strip { get; set; }
    }

    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static Project Load(string path)
    {
        Project project = JsonSerializer.Deserialize<Project>(File.ReadAllText(path), JsonOptions)
                          ?? throw new InvalidDataException($"The project is empty: {path}");
        project.ApplyFxDefaults();
        return project;
    }

    public void Save(string path)
    {
        string? folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
    }

    public void ApplyFxDefaults()
    {
        foreach (FXParameter parameter in Enum.GetValues<FXParameter>())
        {
            Fx.TryAdd(parameter.ToString(), parameter.DefaultValue());
        }
    }

    public double GetFx(FXParameter parameter) =>
        Fx.TryGetValue(parameter.ToString(), out double value) ? Math.Clamp(value, 0, 1) : parameter.DefaultValue();

    public void SetFx(FXParameter parameter, double value) => Fx[parameter.ToString()] = Math.Clamp(value, 0, 1);

    public string StripName(int strip, string fallback)
    {
        return StripNames is not null
               && StripNames.TryGetValue(strip.ToString(CultureInfo.InvariantCulture), out string? name)
               && !string.IsNullOrWhiteSpace(name)
            ? name
            : fallback;
    }

    public string EffectiveReverbModel => ReverbModel is "spring" ? "spring" : "plate";

    public string EffectiveBus3Model => Bus3Model ?? "phaser";

    /// <summary>The project a fresh launch starts from: factory effects, buses standing on their own, no mute or solo.</summary>
    public static Project NewProject()
    {
        var project = new Project();
        project.ApplyFxDefaults();
        return project;
    }

    public static Project Separated(string title, IReadOnlyList<(string Url, string Name)> stems,
        string original, double duration, double? bpm, string document)
    {
        var project = NewProject();
        project.Title = title;
        project.Duration = duration;
        project.Bpm = bpm;
        for (int i = 0; i < stems.Count; i++)
        {
            project.Stems.Add(new StemEntry
            {
                File = new FileReference(stems[i].Url, document),
                Strip = i,
            });
            project.StripNames ??= [];
            project.StripNames[i.ToString(CultureInfo.InvariantCulture)] = stems[i].Name;
        }

        project.Pool.Add(new FileReference(original, document));
        return project;
    }
}

/// <summary>One line of a setlist (.dubset).</summary>
public sealed class SetlistSong
{
    public string Path { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public int? Color { get; set; }
    public string? Tag { get; set; }

    public string? Resolve(string setlistPath)
    {
        var reference = new FileReference { Path = Path, RelativePath = RelativePath };
        return reference.Resolve(setlistPath);
    }
}

public sealed class Setlist
{
    public const string FileExtension = "dubset";

    public int Version { get; set; } = 1;
    public string Name { get; set; } = string.Empty;
    public List<SetlistSong> Projects { get; set; } = [];
    public Project? Rack { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public static Setlist Load(string path) =>
        JsonSerializer.Deserialize<Setlist>(File.ReadAllText(path), Project.JsonOptions)
        ?? throw new InvalidDataException($"The setlist is empty: {path}");

    public void Save(string path) =>
        File.WriteAllText(path, JsonSerializer.Serialize(this, Project.JsonOptions));

    public bool Add(string documentPath, int? index = null)
    {
        string full = System.IO.Path.GetFullPath(documentPath);
        if (Projects.Any(song => string.Equals(song.Resolve(full) ?? song.Path, full, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var reference = new FileReference(full, full);
        var song = new SetlistSong { Path = reference.Path, RelativePath = reference.RelativePath };
        Projects.Insert(Math.Clamp(index ?? Projects.Count, 0, Projects.Count), song);
        return true;
    }
}
