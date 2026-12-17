namespace DubStemMix.Core.Audio;

/// <summary>Output buffer sizes offered by the console, in frames at the engine sample rate.</summary>
public static class AudioBufferOptions
{
    public const int DefaultFrames = 512;

    public static IReadOnlyList<int> All { get; } = [256, 512, 1024];

    /// <summary>Keeps a valid size and maps legacy or invalid values to the closest offered size.</summary>
    public static int Normalize(int frames)
    {
        if (frames <= 0)
        {
            return DefaultFrames;
        }

        int best = DefaultFrames;
        int bestDistance = int.MaxValue;
        foreach (int option in All)
        {
            int distance = Math.Abs(option - frames);
            if (distance < bestDistance)
            {
                best = option;
                bestDistance = distance;
            }
        }

        return best;
    }

    public static double Milliseconds(int frames, int sampleRate) =>
        sampleRate <= 0 ? 0 : Normalize(frames) * 1000.0 / sampleRate;

    /// <summary>Latency requested from WASAPI shared mode: at least one 10 ms audio engine period.</summary>
    public static int WasapiLatencyMilliseconds(int frames, int sampleRate) =>
        Math.Max(10, (int)Math.Ceiling(Milliseconds(frames, sampleRate)));

    /// <summary>Total queue latency for WinMM (three buffers, each at least 20 ms).</summary>
    public static int WinOutLatencyMilliseconds(int frames, int sampleRate) =>
        Math.Max(60, (int)Math.Ceiling(Milliseconds(frames, sampleRate)) * 3);
}
