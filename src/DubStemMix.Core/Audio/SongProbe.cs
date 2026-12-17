using NAudio.Wave;

namespace DubStemMix.Core.Audio;

/// <summary>Reads the duration of a song file without keeping it loaded.</summary>
public static class SongProbe
{
    public static double DurationSeconds(string path)
    {
        if (!File.Exists(path))
        {
            return 0;
        }

        try
        {
            using var reader = new AudioFileReader(path);
            if (reader.TotalTime.TotalSeconds > 0)
            {
                return reader.TotalTime.TotalSeconds;
            }
        }
        catch (Exception)
        {
            // Fall through to Media Foundation for formats NAudio's reader does not open directly.
        }

        try
        {
            using var reader = new MediaFoundationReader(path);
            return Math.Max(0, reader.TotalTime.TotalSeconds);
        }
        catch (Exception)
        {
            return 0;
        }
    }
}
