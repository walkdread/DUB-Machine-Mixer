using System.Runtime.InteropServices;
using DubStemMix.Core.Audio;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DubStemMix.Core.Separation;

/// <summary>Any file NAudio reads is decoded to stereo Float32 at 44.1 kHz, the model's rate.</summary>
public static class AudioDecoder
{
    public const int ModelSampleRate = 44_100;

    public static StereoAudio Load(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Song not found", path);
        }

        ISampleProvider provider = OpenProvider(path, out IDisposable owner);
        try
        {
            WaveFormat format = provider.WaveFormat;
            if (format.Channels != 2)
            {
                throw new InvalidOperationException($"Could not convert {path} to stereo");
            }

            int capacity = 44_100;
            if (provider is AudioFileReader reader && reader.TotalTime.TotalSeconds > 0)
            {
                capacity = (int)Math.Clamp(reader.TotalTime.TotalSeconds * ModelSampleRate, 1024, int.MaxValue / 8);
            }

            var left = new float[capacity];
            var right = new float[capacity];
            int frames = 0;
            var block = new float[8192 * 2];
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read = provider.Read(block, 0, block.Length);
                if (read <= 0)
                {
                    break;
                }

                int blockFrames = read / 2;
                if (frames + blockFrames > left.Length)
                {
                    int grown = Math.Max(frames + blockFrames, left.Length * 2);
                    Array.Resize(ref left, grown);
                    Array.Resize(ref right, grown);
                }

                for (int i = 0; i < blockFrames; i++)
                {
                    left[frames + i] = block[i * 2];
                    right[frames + i] = block[i * 2 + 1];
                }

                frames += blockFrames;
            }

            if (frames == 0)
            {
                throw new InvalidDataException("The file has no audio");
            }

            if (left.Length != frames)
            {
                Array.Resize(ref left, frames);
                Array.Resize(ref right, frames);
            }

            return new StereoAudio(left, right, ModelSampleRate);
        }
        finally
        {
            owner.Dispose();
        }
    }

    private static ISampleProvider OpenProvider(string path, out IDisposable owner)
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

            if (source.WaveFormat.SampleRate != ModelSampleRate)
            {
                source = new WdlResamplingSampleProvider(source, ModelSampleRate);
            }

            return source;
        }
        catch
        {
            owner.Dispose();
            throw;
        }
    }
}

/// <summary>WAV Float32, 44.1 kHz, stereo: the audio is interleaved on disk, planar in memory.</summary>
public static class StemWriter
{
    public static void Write(StereoAudio audio, string path)
    {
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        int frames = audio.Frames;
        long dataBytes = (long)frames * 2 * sizeof(float);
        if (dataBytes > int.MaxValue - 36)
        {
            throw new InvalidOperationException("The stem is too long for a WAV file");
        }

        string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read,
            1 << 20, FileOptions.SequentialScan);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8.ToArray());
        writer.Write((int)(36 + dataBytes));
        writer.Write("WAVE"u8.ToArray());
        writer.Write("fmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)3);
        writer.Write((short)2);
        writer.Write(audio.SampleRate);
        writer.Write(audio.SampleRate * 2 * sizeof(float));
        writer.Write((short)(2 * sizeof(float)));
        writer.Write((short)32);
        writer.Write("data"u8.ToArray());
        writer.Write((int)dataBytes);

        const int chunkFrames = 1 << 14;
        var interleaved = new float[chunkFrames * 2];
        int offset = 0;
        while (offset < frames)
        {
            int count = Math.Min(chunkFrames, frames - offset);
            for (int i = 0; i < count; i++)
            {
                interleaved[i * 2] = audio.Left[offset + i];
                interleaved[i * 2 + 1] = audio.Right[offset + i];
            }

            writer.Write(MemoryMarshal.AsBytes(interleaved.AsSpan(0, count * 2)));
            offset += count;
        }
    }
}
