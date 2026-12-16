namespace DubStemMix.Core.Tests;

internal sealed class TempDirectory : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(), "DubStemMixTests", Guid.NewGuid().ToString("N"));

    public TempDirectory() => Directory.CreateDirectory(Path);

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // A failed cleanup must not hide a test result.
        }
    }
}

internal static class TestAudio
{
    public static string WriteWav(string path, int sampleRate, int channels, double seconds,
        Func<int, int, float> sample)
    {
        int frames = Math.Max(1, (int)(seconds * sampleRate));
        int dataBytes = frames * channels * sizeof(short);
        using var writer = new BinaryWriter(File.Create(path));

        writer.Write("RIFF"u8.ToArray());
        writer.Write(36 + dataBytes);
        writer.Write("WAVE"u8.ToArray());
        writer.Write("fmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * sizeof(short));
        writer.Write((short)(channels * sizeof(short)));
        writer.Write((short)16);
        writer.Write("data"u8.ToArray());
        writer.Write(dataBytes);

        for (int frame = 0; frame < frames; frame++)
        {
            for (int channel = 0; channel < channels; channel++)
            {
                float value = Math.Clamp(sample(frame, channel), -1f, 1f);
                writer.Write((short)(value * short.MaxValue));
            }
        }

        return path;
    }

    public static string Sine(string path, int sampleRate = 48000, int channels = 2, double seconds = 0.25,
        double frequency = 220, float amplitude = 0.2f)
    {
        return WriteWav(path, sampleRate, channels, seconds, (frame, channel) =>
            amplitude * MathF.Sin((float)(2 * MathF.PI * frequency * frame / sampleRate)
                                  + (channel == 1 ? 0.3f : 0)));
    }
}
