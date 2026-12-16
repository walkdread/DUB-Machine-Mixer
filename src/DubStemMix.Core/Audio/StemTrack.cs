using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DubStemMix.Core.Audio;

/// <summary>A loaded stem, decoded once at the engine sample rate and kept in 16-bit stereo memory.</summary>
public sealed class StemTrack
{
    internal short[] Data { get; }
    public string Path { get; }
    public string Name { get; }
    public int Strip { get; set; }
    public int SampleRate { get; }
    public int Frames { get; }
    public double Duration => Frames / (double)SampleRate;
    public long MemoryBytes => Data.LongLength * sizeof(short);

    internal StemTrack(string path, string name, int strip, int sampleRate, short[] data, int frames)
    {
        Path = path;
        Name = name;
        Strip = strip;
        SampleRate = sampleRate;
        Data = data;
        Frames = frames;
    }

    public void ReadFrame(long frame, out float left, out float right)
    {
        if (frame < 0 || frame >= Frames)
        {
            left = right = 0;
            return;
        }

        long index = frame * 2;
        left = Data[index] / 32768f;
        right = Data[index + 1] / 32768f;
    }
}

public static class StemLoader
{
    public const long DefaultMemoryBudget = 1_500_000_000;

    public static StemTrack Load(string path, string name, int strip, int engineSampleRate,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Stem not found", path);
        }

        ISampleProvider provider = OpenProvider(path, engineSampleRate, out IDisposable owner);
        try
        {
            WaveFormat format = provider.WaveFormat;
            if (format.Channels != 2)
            {
                throw new InvalidOperationException($"Unsupported channel count ({format.Channels}) in {path}");
            }

            long estimate = 0;
            if (provider is AudioFileReader reader && reader.TotalTime.TotalSeconds > 0)
            {
                estimate = (long)(reader.TotalTime.TotalSeconds * engineSampleRate);
            }

            int initial = (int)Math.Clamp(estimate, 1024, 60L * 60 * engineSampleRate);
            short[] data = new short[Math.Max(2048, initial * 2)];
            int frames = 0;
            float[] block = new float[4096 * 2];
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read = provider.Read(block, 0, block.Length);
                if (read <= 0)
                {
                    break;
                }

                int blockFrames = read / 2;
                int needed = (frames + blockFrames) * 2;
                if (needed > data.Length)
                {
                    int grown = Math.Max(needed, data.Length * 2);
                    Array.Resize(ref data, grown);
                }

                for (int i = 0; i < read; i++)
                {
                    float sample = block[i];
                    sample = sample > 1f ? 1f : sample < -1f ? -1f : sample;
                    data[frames * 2 + i] = (short)(sample * 32767f);
                }

                frames += blockFrames;
                if (data.LongLength * sizeof(short) > DefaultMemoryBudget)
                {
                    throw new InvalidOperationException(
                        $"The stems need more than {DefaultMemoryBudget / 1_000_000} MB of memory. " +
                        "Shorten the song or split fewer stems for this version.");
                }
            }

            if (frames == 0)
            {
                throw new InvalidDataException($"No audio could be read from {path}");
            }

            if (data.Length != frames * 2)
            {
                Array.Resize(ref data, frames * 2);
            }

            return new StemTrack(path, name, strip, engineSampleRate, data, frames);
        }
        finally
        {
            owner.Dispose();
        }
    }

    private static ISampleProvider OpenProvider(string path, int engineSampleRate, out IDisposable owner)
    {
        ISampleProvider source;
        try
        {
            var reader = new AudioFileReader(path);
            owner = reader;
            source = reader;
        }
        catch (Exception)
        {
            var media = new MediaFoundationReader(path);
            owner = media;
            source = new WaveToSampleProvider(media);
        }

        try
        {
            if (source.WaveFormat.Channels == 1)
            {
                source = new MonoToStereoSampleProvider(source);
            }
            else if (source.WaveFormat.Channels > 2)
            {
                source = new FirstTwoChannelsSampleProvider(source);
            }

            if (source.WaveFormat.SampleRate != engineSampleRate)
            {
                source = new WdlResamplingSampleProvider(source, engineSampleRate);
            }

            return source;
        }
        catch
        {
            owner.Dispose();
            throw;
        }
    }

    public static string NameFromFile(string path)
    {
        string name = System.IO.Path.GetFileNameWithoutExtension(path);
        name = name.Replace('_', ' ').Replace('-', ' ').Trim();
        name = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return name.ToUpperInvariant();
    }
}

/// <summary>Keeps the first two channels of a multichannel source, dropping the others.</summary>
internal sealed class FirstTwoChannelsSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly int _channels;
    private float[] _buffer = [];

    public FirstTwoChannelsSampleProvider(ISampleProvider source)
    {
        _source = source;
        _channels = source.WaveFormat.Channels;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 2);
    }

    public WaveFormat WaveFormat { get; }

    public int Read(float[] buffer, int offset, int count)
    {
        int frames = count / 2;
        int needed = frames * _channels;
        if (_buffer.Length < needed)
        {
            _buffer = new float[needed];
        }

        int read = _source.Read(_buffer, 0, needed);
        int readFrames = read / _channels;
        for (int frame = 0; frame < readFrames; frame++)
        {
            buffer[offset + frame * 2] = _buffer[frame * _channels];
            buffer[offset + frame * 2 + 1] = _buffer[frame * _channels + 1];
        }

        return readFrames * 2;
    }
}
