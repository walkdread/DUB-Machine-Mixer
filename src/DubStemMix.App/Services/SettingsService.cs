using System.IO;
using System.Text.Json;
using DubStemMix.Core.Audio;

namespace DubStemMix.App.Services;

public sealed class RecentProject
{
    public string Path { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
}

public sealed class AppSettings
{
    public string? LastProjectFolder { get; set; }
    public string? LastStemFolder { get; set; }
    public string? RecordingsFolder { get; set; }
    public string? StemsFolder { get; set; }
    public List<RecentProject> RecentProjects { get; set; } = [];
    public string? OutputDeviceId { get; set; }
    public string? OutputDeviceName { get; set; }
    public string? InputDeviceId { get; set; }
    public string? InputDeviceName { get; set; }
    public int AudioBufferFrames { get; set; } = AudioBufferOptions.DefaultFrames;
    public string? LastLibraryPath { get; set; }
}

public static class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DubStemMix");

    public static string SettingsPath => Path.Combine(Folder, "settings.json");

    public static string DefaultRecordingsFolder
    {
        get
        {
            string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            if (string.IsNullOrWhiteSpace(music))
            {
                music = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            }

            return Path.Combine(music, "DubStemMix Recordings");
        }
    }

    /// <summary>
    /// Used when Music/Documents are protected (for example by Controlled Folder Access) or otherwise
    /// unwritable. LocalApplicationData is always available to the current user.
    /// </summary>
    public static string FallbackRecordingsFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DubStemMix", "Recordings");

    /// <summary>Default folder for separated stems: %USERPROFILE%\Music\DubStemMix\Stems.</summary>
    public static string DefaultStemsFolder
    {
        get
        {
            string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            if (string.IsNullOrWhiteSpace(music))
            {
                music = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            }

            return Path.Combine(music, "DubStemMix", "Stems");
        }
    }

    public static string FallbackStemsFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DubStemMix", "Stems");

    /// <summary>Returns the first recording folder that can actually be created, preferring the user's choice.</summary>
    public static string ResolveRecordingsFolder(string? preferred) =>
        ResolveWritableFolder(preferred, DefaultRecordingsFolder, FallbackRecordingsFolder);

    /// <summary>Returns the first stems folder that can actually be created, preferring the user's choice.</summary>
    public static string ResolveStemsFolder(string? preferred) =>
        ResolveWritableFolder(preferred, DefaultStemsFolder, FallbackStemsFolder);

    private static string ResolveWritableFolder(string? preferred, string defaultFolder, string fallback)
    {
        string[] candidates =
        [
            preferred ?? string.Empty,
            defaultFolder,
            fallback,
        ];
        foreach (string candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            try
            {
                Directory.CreateDirectory(candidate);
                return candidate;
            }
            catch
            {
                // Try the next candidate.
            }
        }

        return fallback;
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), JsonOptions)
                       ?? new AppSettings();
            }
        }
        catch
        {
            // Corrupt settings fall back to factory defaults.
        }

        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch
        {
            // Settings are a convenience: never fail an operation because they cannot be written.
        }
    }

    public static void AddRecent(AppSettings settings, string path, string title, string detail)
    {
        settings.RecentProjects.RemoveAll(project =>
            string.Equals(project.Path, path, StringComparison.OrdinalIgnoreCase));
        settings.RecentProjects.Insert(0, new RecentProject { Path = path, Title = title, Detail = detail });
        if (settings.RecentProjects.Count > 8)
        {
            settings.RecentProjects.RemoveRange(8, settings.RecentProjects.Count - 8);
        }
    }
}
